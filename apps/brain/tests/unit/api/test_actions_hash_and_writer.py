"""Arguments hash (RFC 8785, D-13) and the ERP reorder-rule writer's outcomes (D-43, D-52)."""

from __future__ import annotations

import json
from pathlib import Path
from uuid import UUID

import httpx
import pytest

from brain.actions.erp_writer import PATH, ReorderRuleWriter, request_body
from brain.actions.hashing import JcsHasher

VECTORS = (
    Path(__file__).resolve().parents[5]
    / "contracts"
    / "ai-output"
    / "fixtures"
    / "hash"
    / "golden_vectors.json"
)
PROPOSAL = UUID("0d000000-0000-4000-8000-000000000001")
ARGS = {
    "branch_id": "0c000000-0000-4000-8000-000000000001",
    "product_id": "0e000000-0000-4000-8000-000000000001",
    "reorder_point_base": 72,
    "reorder_quantity_base": 168.5,
    "max_quantity_base": None,
}


@pytest.mark.parametrize("vector", json.loads(VECTORS.read_text(encoding="utf-8"))["vectors"])
def test_hash_matches_the_golden_vectors(vector: dict) -> None:
    hasher = JcsHasher()
    assert hasher.canonical_json(vector["arguments"]) == vector["canonical_json"]
    assert hasher.sha256(vector["arguments"]) == vector["sha256"]


@pytest.mark.parametrize(
    ("value", "text"),
    [
        (72.0, "72"),
        (0.1, "0.1"),
        (1e21, "1e+21"),
        (1e-7, "1e-7"),
        (-0.0, "0"),
        (123456.789, "123456.789"),
    ],
)
def test_numbers_are_written_as_ecmascript_does(value: float, text: str) -> None:
    assert JcsHasher().canonical_json({"n": value}) == '{"n":' + text + "}"


def test_key_order_and_strings() -> None:
    assert (
        JcsHasher().canonical_json({"b": "é\n", "a": [True, None]})
        == '{"a":[true,null],"b":"é\\n"}'
    )


def writer(handler) -> ReorderRuleWriter:  # type: ignore[no-untyped-def]
    return ReorderRuleWriter(
        httpx.Client(base_url="http://erp.test", transport=httpx.MockTransport(handler))
    )


def write(handler):  # type: ignore[no-untyped-def]
    return writer(handler).write(
        approver_token="approver-token",
        proposal_id=PROPOSAL,
        idempotency_key=PROPOSAL,
        arguments=ARGS,
    )


def test_success_sends_the_approver_token_key_and_a_stable_body() -> None:
    seen: list[httpx.Request] = []

    def ok(request: httpx.Request) -> httpx.Response:
        seen.append(request)
        return httpx.Response(200, json={"target_entity_id": str(PROPOSAL), "status": "Succeeded"})

    outcome = write(ok)
    assert (outcome.status, outcome.certainty, outcome.external_ref_id) == (
        "succeeded",
        "definitive",
        str(PROPOSAL),
    )
    request = seen[0]
    assert (request.method, request.url.path) == ("PUT", PATH)
    assert request.headers["authorization"] == "Bearer approver-token"
    assert request.headers["idempotency-key"] == str(PROPOSAL)
    assert json.loads(request.content) == request_body(PROPOSAL, PROPOSAL, ARGS)
    assert json.loads(request.content)["source_prompt_id"] == f"brain-proposal-{PROPOSAL}"


@pytest.mark.parametrize(
    ("status", "certainty", "code"),
    [
        (403, "definitive", "FORBIDDEN_BRANCH"),
        (409, "definitive", "FORBIDDEN_BRANCH"),
        (503, "unknown", "FORBIDDEN_BRANCH"),
    ],
)
def test_error_answers(status: int, certainty: str, code: str) -> None:
    outcome = write(
        lambda r: httpx.Response(status, json={"error": {"code": code, "message": "no"}})
    )
    assert (outcome.status, outcome.certainty, outcome.error_code, outcome.http_status) == (
        "failed",
        certainty,
        code,
        status,
    )


def test_timeout_and_unreadable_answers_are_unknown() -> None:
    def timeout(request: httpx.Request) -> httpx.Response:
        raise httpx.ReadTimeout("slow", request=request)

    assert (write(timeout).certainty, write(timeout).error_code) == ("unknown", "TIMEOUT")
    unreadable = write(lambda r: httpx.Response(200, text="not json"))
    assert (unreadable.status, unreadable.certainty) == ("failed", "unknown")
