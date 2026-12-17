"""Approving a reorder-rule recommendation writes it to the ERP once (D-09, D-43, D-52). Hand-written.

PostgreSQL 16 with the database guards on proposals, approvals and executions; an in-memory ERP that replays writes by
Idempotency-Key like the real one. Requests carry RS256 tokens shaped like the ERP's and run as `brain_app`.
"""
from uuid import UUID

import pytest
from fastapi.testclient import TestClient
from sqlalchemy import text

from brain.actions.erp_writer import ReorderRuleWriter
from brain.actions.hashing import JcsHasher
from brain.api.auth import AuthSettings, TokenVerifier
from brain.api.deps import get_app_engine, get_optional_engine, get_verifier
from brain.api.main import app
from brain.api.routers.proposals import get_reorder_rule_writer
from brain.db.session import unit_of_work
from harness import A, ctx
from integration.test_brain_api import B1, B2, P1, bearer, seed, valid

PATHS = "/api/v1/brain"


@pytest.fixture(scope="module")
def api(two_tenants, engine_for):
    worker, prov, app_engine = engine_for("brain_worker"), engine_for("brain_provisioner"), engine_for("brain_app")
    erp, pem = seed(worker, prov)
    app.dependency_overrides[get_verifier] = lambda: TokenVerifier(AuthSettings(jwt_public_key=pem))
    app.dependency_overrides[get_app_engine] = lambda: app_engine
    app.dependency_overrides[get_optional_engine] = lambda: app_engine
    app.dependency_overrides[get_reorder_rule_writer] = lambda: ReorderRuleWriter(erp.client())
    try:
        yield TestClient(app), erp, worker
    finally:
        app.dependency_overrides.clear()
        worker.dispose()
        prov.dispose()
        app_engine.dispose()


PHARMACIST = bearer(roles=("Pharmacist",))


def recommendation_id(client):
    items = client.get(f"{PATHS}/recommendations?branch_id={B1}", headers=PHARMACIST).json()["items"]
    assert len(items) == 1
    return items[0]["id"]


def decide(client, proposal, decision, headers=PHARMACIST, sha=None):
    return client.post(f"{PATHS}/proposals/{proposal['id']}/decision", headers=headers,
                       json={"decision": decision, "seen_arguments_sha256": sha or proposal["arguments_sha256"]})


def rows(worker, sql, **params):
    with unit_of_work(worker, ctx(A, actor="system:test")) as s:
        return s.execute(text(sql), params).mappings().all()


def test_only_approvers_may_propose_and_only_for_their_branches(api):
    client, _, _ = api
    rec = recommendation_id(client)
    cashier = client.post(f"{PATHS}/recommendations/{rec}/proposal", headers=bearer(roles=("Cashier",)))
    assert cashier.status_code == 403
    assert valid("common/error", cashier.json())["error"]["details"] == [{"issue": "missing_scope:agent:approve"}]
    other_branch = client.post(f"{PATHS}/recommendations/{rec}/proposal",
                               headers=bearer(scope="ASSIGNED", branches=[B2]))
    assert other_branch.status_code == 403


def test_a_proposal_copies_the_reorder_rule_and_is_idempotent(api):
    client, _, _ = api
    rec = recommendation_id(client)
    first = client.post(f"{PATHS}/recommendations/{rec}/proposal", headers=PHARMACIST)
    assert first.status_code == 201, first.text
    proposal = valid("brain/action_proposal", first.json())
    assert (proposal["tool_name"], proposal["status"], proposal["proposed_by"]) == ("upsert_reorder_rule", "pending", "rules")
    assert proposal["arguments"]["branch_id"] == str(B1) and proposal["arguments"]["product_id"] == str(P1)
    assert proposal["arguments_sha256"] == JcsHasher().sha256(proposal["arguments"])
    assert proposal["idempotency_key"] == proposal["id"] and "stockout risk" in proposal["reason"]
    again = client.post(f"{PATHS}/recommendations/{rec}/proposal", headers=PHARMACIST)
    assert again.status_code == 200 and again.json()["id"] == proposal["id"]

    listed = client.get(f"{PATHS}/proposals", headers=PHARMACIST).json()["items"]
    assert listed[0]["id"] == proposal["id"]  # newest first (the other one is the fixture's placeholder)
    valid("brain/proposal_list", {"items": [p for p in listed if p["tool_name"] == "upsert_reorder_rule"]})
    assigned = bearer(scope="ASSIGNED", branches=[B2])
    assert client.get(f"{PATHS}/proposals", headers=assigned).json()["items"] == []
    assert client.get(f"{PATHS}/proposals/{proposal['id']}", headers=assigned).status_code == 404
    assert decide(client, proposal, "approved", headers=assigned).status_code == 404


def test_a_stale_hash_is_refused(api):
    client, erp, _ = api
    proposal = client.get(f"{PATHS}/proposals", headers=PHARMACIST).json()["items"][0]
    resp = decide(client, proposal, "approved", sha="0" * 64)
    assert resp.status_code == 409
    assert valid("common/error", resp.json())["error"]["details"] == [{"issue": "HASH_MISMATCH"}]
    assert erp.write_tokens == []


def test_approval_writes_the_rule_once_even_when_the_answer_is_lost(api):
    client, erp, worker = api
    proposal = client.get(f"{PATHS}/proposals", headers=PHARMACIST).json()["items"][0]
    token = PHARMACIST["Authorization"].removeprefix("Bearer ")

    erp.write_fail_next = [0]  # the ERP applies the rule but the answer never arrives
    lost = decide(client, proposal, "approved")
    assert lost.status_code == 200
    assert valid("brain/action_result", lost.json())["outcome"] == "uncertain"
    assert (lost.json()["attempt_no"], lost.json()["error_code"]) == (1, "TIMEOUT")
    assert client.get(f"{PATHS}/proposals/{proposal['id']}", headers=PHARMACIST).json()["status"] == "failed"

    retried = decide(client, proposal, "approved")  # a new human decision (D-43): same body, same key
    assert valid("brain/action_result", retried.json())["outcome"] == "succeeded"
    assert retried.json()["attempt_no"] == 2 and retried.json()["purchase_order_id"] is None
    assert erp.writes_applied == 1 and erp.write_tokens == [token, token]
    rule = erp.reorder_rules[(str(B1), str(P1))]
    assert rule["reorder_point_base"] == proposal["arguments"]["reorder_point_base"]

    calls = len(erp.write_tokens)
    repeat = decide(client, proposal, "approved")  # the same decision again: stored result, no ERP call
    assert repeat.status_code == 200 and repeat.json() == retried.json() and len(erp.write_tokens) == calls
    assert decide(client, proposal, "rejected").status_code == 409

    executions = rows(worker, """
        SELECT e.attempt_no, e.status, e.outcome_certainty, e.external_ref_type, e.external_ref_id, e.on_behalf_of_actor_id,
               a.approval_round
          FROM agent.action_execution e JOIN agent.action_approval a ON a.tenant_id = e.tenant_id AND a.id = e.approval_id
         WHERE e.proposal_id = :p ORDER BY e.attempt_no""", p=UUID(proposal["id"]))
    assert [(e["attempt_no"], e["status"], e["outcome_certainty"], e["approval_round"]) for e in executions] == [
        (1, "failed", "unknown", 1), (2, "succeeded", "definitive", 2)]
    assert executions[1]["external_ref_type"] == "reorder_rule"
    assert executions[1]["external_ref_id"] == rule["reorder_rule_id"]
    assert executions[1]["on_behalf_of_actor_id"].startswith("user:")


def test_a_definitive_erp_refusal_is_stored_and_a_rejection_never_calls_the_erp(api):
    client, erp, _ = api
    rec = recommendation_id(client)
    second = client.post(f"{PATHS}/recommendations/{rec}/proposal", headers=PHARMACIST).json()
    erp.write_fail_next = [403]
    refused = decide(client, second, "approved")
    assert (refused.json()["outcome"], refused.json()["error_code"]) == ("failed", "UNAVAILABLE")
    calls = len(erp.write_tokens)
    assert decide(client, second, "approved").json() == refused.json() and len(erp.write_tokens) == calls

    third = client.post(f"{PATHS}/recommendations/{rec}/proposal", headers=PHARMACIST).json()
    rejected = decide(client, third, "rejected")
    assert rejected.status_code == 204 and decide(client, third, "rejected").status_code == 204
    assert decide(client, third, "approved").status_code == 409
    assert len(erp.write_tokens) == calls
    assert client.get(f"{PATHS}/proposals?status=rejected", headers=PHARMACIST).json()["items"][0]["id"] == third["id"]


def test_a_bad_decision_body_is_a_validation_error(api):
    client, _, _ = api
    proposal = client.get(f"{PATHS}/proposals?status=rejected", headers=PHARMACIST).json()["items"][0]
    resp = client.post(f"{PATHS}/proposals/{proposal['id']}/decision", headers=PHARMACIST,
                       json={"decision": "maybe", "seen_arguments_sha256": proposal["arguments_sha256"]})
    assert resp.status_code == 400 and valid("common/error", resp.json())["error"]["code"] == "VALIDATION_ERROR"


def test_proposal_expiry_closes_old_proposals_and_abandoned_attempts(api, engine_for, monkeypatch):
    from datetime import timedelta
    from uuid import uuid4

    from brain.actions import expiry
    from brain.actions import proposals as svc
    from brain.api.auth import principal_from_claims

    client, erp, worker = api
    app_engine = engine_for("brain_app")
    rec = recommendation_id(client)
    proposal = client.post(f"{PATHS}/recommendations/{rec}/proposal", headers=PHARMACIST).json()
    user = principal_from_claims({"sub": str(uuid4()), "organization_id": str(A), "roles": ["Pharmacist"],
                                  "branch_scope": "ALL"})
    with unit_of_work(app_engine, ctx(A, actor="user:test")) as s:   # the API stops right after opening the attempt
        step = svc.begin_decision(s, ctx(A), user, UUID(proposal["id"]), decision="approved",
                                  seen_sha256=proposal["arguments_sha256"], reason_code=None)
        assert isinstance(step, svc.Execute)
        old = uuid4()
        s.execute(text("""
            INSERT INTO agent.action_proposal (id, tenant_id, proposed_by, tool_name, tool_version, arguments,
                   arguments_sha256, policy_version, reason, idempotency_key, created_at, expires_at, trace_id)
            VALUES (:id, :t, 'rules', 'upsert_reorder_rule', '1.0', '{}', :sha, 'static-policy@1', 'old', :id,
                    now() - interval '2 days', now() - interval '1 day', :trace)"""),
                  {"id": old, "t": A, "sha": JcsHasher().sha256({}), "trace": "0" * 32})
    with unit_of_work(worker, ctx(A, actor="system:test")) as s:
        s.execute(text("UPDATE intel.recommendation SET expires_at = generated_at + interval '1 millisecond' WHERE id = :r"),
                  {"r": UUID(rec)})
    assert client.get(f"{PATHS}/proposals/{proposal['id']}", headers=PHARMACIST).json()["status"] == "executing"
    assert decide(client, proposal, "approved").status_code == 409            # in progress: never sent twice

    monkeypatch.setattr(expiry, "ABANDONED_AFTER", timedelta(0))
    assert expiry.run(A, engine=worker) == {"proposals_expired": 1, "recommendations_expired": 1,
                                            "attempts_abandoned": 1}
    assert expiry.run(A, engine=worker) == {"proposals_expired": 0, "recommendations_expired": 0,
                                            "attempts_abandoned": 0}
    assert client.get(f"{PATHS}/proposals/{old}", headers=PHARMACIST).json()["status"] == "expired"
    assert client.get(f"{PATHS}/proposals/{proposal['id']}", headers=PHARMACIST).json()["status"] == "failed"
    assert client.get(f"{PATHS}/recommendations?status=expired", headers=PHARMACIST).json()["items"][0]["id"] == rec

    applied = erp.writes_applied
    again = decide(client, proposal, "approved")                                  # a person approves again
    assert (again.json()["outcome"], again.json()["attempt_no"]) == ("succeeded", 2)
    assert erp.writes_applied == applied + 1
    app_engine.dispose()
