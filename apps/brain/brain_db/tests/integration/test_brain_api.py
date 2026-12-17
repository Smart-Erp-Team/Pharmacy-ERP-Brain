"""The Brain API over a real PostgreSQL 16 with ERP-signed tokens (BB-15, D-56). Hand-written.

Risk and reorder-rule rows come from `brain.intelligence.run` (stock from an in-memory ERP), forecasts are written
directly. Requests carry RS256 tokens shaped like the ERP's (organization_id, roles, branch_scope, branch_ids) and
run as `brain_app` under RLS. Every response is checked against the contract schemas in contracts/ai-output.
"""
import json
from datetime import UTC, datetime, timedelta
from pathlib import Path
from uuid import UUID, uuid4

import jwt
import pytest
from cryptography.hazmat.primitives import serialization
from cryptography.hazmat.primitives.asymmetric import rsa
from fastapi.testclient import TestClient
from jsonschema import Draft202012Validator
from referencing import Registry, Resource
from sqlalchemy import text

from brain.api.auth import AuthSettings, TokenVerifier
from brain.api.deps import get_app_engine, get_optional_engine, get_verifier
from brain.api.main import app
from brain.db.session import unit_of_work
from brain.intelligence.run import run as run_step
from harness import A, B, ctx
from ingestion.run import IngestionRunSettings
from integration.test_risk_reco_step import add_forecast, set_lead_time
from tests.ingestion.fake_erp import FakeErp

B1 = UUID("e2000000-0000-4000-8000-000000000001")   # low stock: high risk and a reorder rule
B2 = UUID("e2000000-0000-4000-8000-000000000002")   # plenty of stock: low risk
P1 = UUID("e3000000-0000-4000-8000-000000000001")
UNKNOWN_ORG = UUID("0f000000-0000-4000-8000-00000000000f")
KEY = rsa.generate_private_key(public_exponent=65537, key_size=2048)
OTHER_KEY = rsa.generate_private_key(public_exponent=65537, key_size=2048)
SCHEMAS = Path(__file__).resolve().parents[5] / "contracts" / "ai-output" / "schemas"


def validator(name):
    registry = Registry().with_resources(
        (p.as_uri(), Resource.from_contents(json.loads(p.read_text(encoding="utf-8")))) for p in SCHEMAS.rglob("*.json"))
    return Draft202012Validator({"$ref": (SCHEMAS / name).as_uri()}, registry=registry)


V = {name: validator(f"{name}.schema.json") for name in (
    "brain/insight_list", "brain/recommendation_list", "brain/job_status_list", "brain/health", "brain/forecast",
    "brain/action_proposal", "brain/proposal_list", "brain/action_result", "common/error")}


def valid(name, body):
    errors = [f"{list(e.path)}: {e.message}" for e in V[name].iter_errors(body)]
    assert errors == [], errors
    return body


def bearer(org=A, roles=("Pharmacist",), scope="ALL", branches=(), key=KEY):
    now = datetime.now(UTC)
    claims = {"sub": str(uuid4()), "organization_id": str(org), "roles": list(roles), "branch_scope": scope,
              "branch_ids": [str(b) for b in branches], "iss": "PharmacyERP", "aud": "PharmacyERP.Api",
              "iat": now, "exp": now + timedelta(minutes=15)}
    return {"Authorization": "Bearer " + jwt.encode(claims, key, algorithm="RS256", headers={"kid": "k1"})}


def seed(worker, prov):
    """Risk and reorder-rule rows for tenant A (B1 high with a rule, B2 low); returns the ERP and the token key."""
    erp = FakeErp()
    erp.add_stock(B1, P1, "40", reorder_point="60")     # 40 / 24 a day: under 2 days of cover, lead time 5
    erp.add_stock(B2, P1, "400", reorder_point="18")
    yesterday = datetime.now(UTC).date() - timedelta(days=1)
    add_forecast(worker, B1, "24", origin=yesterday)
    add_forecast(worker, B2, "3", origin=yesterday)
    set_lead_time(prov, 5)
    with unit_of_work(worker, ctx(A, actor="system:sales_poll")) as s:
        s.execute(text("INSERT INTO ingest.sync_checkpoint (tenant_id, resource, last_status, last_started_at, "
                       "last_finished_at) VALUES (:t, 'sales_poll', 'succeeded', now() - interval '3 minutes', now())"),
                  {"t": A})
    settings = IngestionRunSettings(brain_worker_db_url="unused", brain_erp_base_url="http://erp.test",
                                    brain_erp_token=erp.token)
    summary = run_step(A, settings=settings, engine=worker, http_client=erp.client())
    assert summary["risks_saved"] == 2, summary
    assert summary["recommendations_saved"] >= 1
    pem = KEY.public_key().public_bytes(serialization.Encoding.PEM,
                                        serialization.PublicFormat.SubjectPublicKeyInfo).decode()
    return erp, pem


@pytest.fixture(scope="module")
def api(two_tenants, engine_for):
    worker, prov, app_engine = engine_for("brain_worker"), engine_for("brain_provisioner"), engine_for("brain_app")
    _, pem = seed(worker, prov)
    app.dependency_overrides[get_verifier] = lambda: TokenVerifier(AuthSettings(jwt_public_key=pem))
    app.dependency_overrides[get_app_engine] = lambda: app_engine
    app.dependency_overrides[get_optional_engine] = lambda: app_engine
    try:
        yield TestClient(app)
    finally:
        app.dependency_overrides.clear()
        worker.dispose()
        prov.dispose()
        app_engine.dispose()


def test_insights_are_listed_per_branch_with_their_reorder_rule(api):
    body = valid("brain/insight_list", api.get("/api/v1/brain/insights", headers=bearer()).json())
    items = {UUID(i["branch_id"]): i for i in body["items"]}
    assert set(items) == {B1, B2}
    assert body["items"][0]["branch_id"] == str(B1)          # high risk first
    high = items[B1]
    assert (high["severity"], high["insight_type"], high["freshness"]) == ("high", "stockout_risk", "fresh")
    assert high["metrics"] == {"available": 40, "demand_per_day": 24, "days_of_cover": 1.67, "lead_time_days": 5}
    assert high["recommendation"]["recommendation_type"] == "upsert_reorder_rule"
    assert high["recommendation"]["reorder_rule"]["branch_id"] == str(B1)
    assert high["sources"]["model_version"].startswith("test-")
    assert items[B2]["severity"] == "low" and items[B2]["recommendation"] is None

    only_b2 = valid("brain/insight_list", api.get(f"/api/v1/brain/insights?branch_id={B2}", headers=bearer()).json())
    assert [i["branch_id"] for i in only_b2["items"]] == [str(B2)]
    high_only = api.get("/api/v1/brain/insights?severity=high", headers=bearer()).json()
    assert [i["branch_id"] for i in high_only["items"]] == [str(B1)]


def test_an_assigned_user_never_sees_other_branches(api):
    mine = bearer(scope="ASSIGNED", branches=[B2])
    body = valid("brain/insight_list", api.get("/api/v1/brain/insights", headers=mine).json())
    assert [i["branch_id"] for i in body["items"]] == [str(B2)]
    recos = valid("brain/recommendation_list", api.get("/api/v1/brain/recommendations", headers=mine).json())
    assert all(r["branch_id"] == str(B2) for r in recos["items"])
    for path in (f"/api/v1/brain/insights?branch_id={B1}", f"/api/v1/brain/recommendations?branch_id={B1}",
                 f"/api/v1/brain/forecasts/{P1}?branch_id={B1}"):
        resp = api.get(path, headers=mine)
        assert resp.status_code == 403, path
        assert valid("common/error", resp.json())["error"]["code"] == "FORBIDDEN"


def test_tenants_are_isolated_and_unknown_organizations_refused(api):
    other = valid("brain/insight_list", api.get("/api/v1/brain/insights", headers=bearer(org=B)).json())
    assert other["items"] == []                                # RLS: tenant B has no risk rows
    unknown = api.get("/api/v1/brain/insights", headers=bearer(org=UNKNOWN_ORG))
    assert unknown.status_code == 403
    assert valid("common/error", unknown.json())["error"]["details"] == [{"issue": "TENANT_NOT_ACTIVE"}]
    forged = api.get("/api/v1/brain/insights", headers=bearer(key=OTHER_KEY))
    assert forged.status_code == 401 and valid("common/error", forged.json())["error"]["code"] == "UNAUTHORIZED"


def test_recommendations_by_status(api):
    active = valid("brain/recommendation_list", api.get("/api/v1/brain/recommendations", headers=bearer()).json())
    assert active["items"] and {r["status"] for r in active["items"]} == {"active"}
    assert {r["branch_id"] for r in active["items"]} == {str(B1)}
    expired = valid("brain/recommendation_list",
                    api.get("/api/v1/brain/recommendations?status=expired", headers=bearer()).json())
    assert expired["items"] == []
    bad = api.get("/api/v1/brain/recommendations?status=whatever", headers=bearer())
    assert bad.status_code == 400 and valid("common/error", bad.json())["error"]["code"] == "VALIDATION_ERROR"


def test_job_status_needs_the_admin_role(api):
    denied = api.get("/api/v1/brain/admin/jobs", headers=bearer(roles=("Pharmacist",)))
    assert denied.status_code == 403
    assert valid("common/error", denied.json())["error"]["details"] == [{"issue": "missing_scope:brain:admin"}]
    body = valid("brain/job_status_list", api.get("/api/v1/brain/admin/jobs", headers=bearer(roles=("Admin",))).json())
    assert {j["job"]: j["last_status"] for j in body["items"]}["sales_poll"] == "succeeded"


def test_forecast_and_health_through_the_real_database(api):
    forecast = api.get(f"/api/v1/brain/forecasts/{P1}?branch_id={B1}", headers=bearer(roles=("Cashier",)))
    assert forecast.status_code == 200, forecast.text
    assert len(valid("brain/forecast", forecast.json())["points"]) == 14
    health = api.get("/api/v1/brain/health")
    assert health.status_code == 200 and valid("brain/health", health.json())["checks"]["database"] == "ok"
