"""Proposals from recommendations and human decisions on them (D-09, D-10, D-18, D-43, D-44, D-52).

The database guards every step (agent.guard_proposal_transition, guard_approval_insert, guard_execution): a decision
needs the proposal's arguments hash, an approval is valid 24 h, an execution needs the latest approval round, and a
failed proposal is only re-approved after an attempt whose outcome is unknown. This module follows the same rules so
callers get a clear 409 instead of a database error, and the database stays the last line of defence.

An approval runs in two short transactions around the ERP call, so no connection is held while the ERP answers:
``begin_decision`` (lock, record the decision, open the attempt) and ``finish_execution`` (record the outcome).
"""

from __future__ import annotations

import json
from collections.abc import Mapping
from dataclasses import dataclass
from datetime import UTC, datetime
from decimal import Decimal, InvalidOperation
from typing import Any, Literal
from uuid import UUID, uuid4

from sqlalchemy import text
from sqlalchemy.engine import RowMapping
from sqlalchemy.exc import IntegrityError
from sqlalchemy.orm import Session

from brain.actions.erp_writer import WriteOutcome
from brain.actions.hashing import JcsHasher
from brain.api.auth import Principal
from brain.ports import RunContext

TOOL_VERSION = "1.0"
POLICY_VERSION = "static-policy@1"
LIVE = ("pending", "approved", "executing")
ARGUMENT_KEYS = (
    "branch_id",
    "product_id",
    "reorder_point_base",
    "reorder_quantity_base",
    "max_quantity_base",
)
HASHER = JcsHasher()

_PROPOSAL_COLUMNS = """p.id, p.tool_name, p.tool_version, p.arguments, p.arguments_sha256, p.proposed_by, p.reason,
    p.recommendation_id, p.risk_assessment_id, p.idempotency_key, p.status, p.created_at, p.expires_at,
    p.expires_at <= now() AS past_expiry"""


class ProposalError(Exception):
    def __init__(self, status: int, code: str, issue: str, message: str) -> None:
        super().__init__(message)
        self.status = status
        self.code = code
        self.issue = issue
        self.message = message


@dataclass(frozen=True, slots=True)
class Execute:
    """Send the write: the attempt is open (proposal executing, execution started)."""

    proposal_id: UUID
    execution_id: UUID
    attempt_no: int
    idempotency_key: UUID
    arguments: Mapping[str, Any]


@dataclass(frozen=True, slots=True)
class Done:
    """Nothing to send: a rejection (result None) or the stored result of an earlier attempt."""

    result: dict[str, Any] | None


def _instant(value: datetime) -> str:
    return value.astimezone(UTC).isoformat().replace("+00:00", "Z")


def _actor(principal: Principal) -> str:
    return f"user:{principal.user_id}"


def _quantity(value: Any) -> int | float | None:
    if value is None:
        return None
    try:
        number = Decimal(str(value))
    except InvalidOperation:
        raise ProposalError(
            409,
            "CONFLICT",
            "INVALID_RECOMMENDATION",
            "the recommendation holds an invalid quantity",
        ) from None
    return int(number) if number == number.to_integral_value() else float(number)


def arguments_from_payload(payload: Mapping[str, Any]) -> dict[str, Any]:
    """upsert_reorder_rule_args.schema.json from the stored recommendation payload (decimal strings -> numbers)."""
    return {
        "branch_id": str(payload["branch_id"]),
        "product_id": str(payload["product_id"]),
        "reorder_point_base": _quantity(payload["reorder_point_base"]),
        "reorder_quantity_base": _quantity(payload["reorder_quantity_base"]),
        "max_quantity_base": _quantity(payload.get("max_quantity_base")),
    }


def reason_text(row: RowMapping, arguments: Mapping[str, Any]) -> str:
    """Templated, never from the LLM (D-18); at most 500 characters."""
    parts = []
    if row["severity"] is not None:
        parts.append(f"{str(row['severity']).capitalize()} stockout risk at this branch")
        if row["days_of_cover"] is not None and row["lead_time_days"] is not None:
            parts[-1] += (
                f": stock covers {_quantity(row['days_of_cover'])} days and a delivery takes "
                f"{int(row['lead_time_days'])} days"
            )
    parts.append(
        f"Set the reorder point to {arguments['reorder_point_base']} and the reorder quantity to "
        f"{arguments['reorder_quantity_base']} (base units)"
    )
    return (". ".join(parts) + ".")[:500]


def proposal_wire(row: RowMapping) -> dict[str, Any]:
    status = row["status"]
    if status == "pending" and row["past_expiry"]:
        status = "expired"  # shown as expired before the expiry job marks it
    return {
        "id": str(row["id"]),
        "tool_name": row["tool_name"],
        "tool_version": row["tool_version"],
        "arguments": row["arguments"],
        "arguments_sha256": row["arguments_sha256"],
        "proposed_by": row["proposed_by"],
        "reason": row["reason"],
        "recommendation_id": str(row["recommendation_id"]) if row["recommendation_id"] else None,
        "risk_assessment_id": str(row["risk_assessment_id"]) if row["risk_assessment_id"] else None,
        "idempotency_key": str(row["idempotency_key"]),
        "status": status,
        "created_at": _instant(row["created_at"]),
        "expires_at": _instant(row["expires_at"]),
    }


def _branch_of(arguments: Mapping[str, Any]) -> UUID | None:
    try:
        return UUID(str(arguments.get("branch_id")))
    except ValueError:
        return None


def _check_branch(principal: Principal, branch_id: UUID | None) -> None:
    if branch_id is not None and not principal.can_see_branch(branch_id):
        raise ProposalError(
            403, "FORBIDDEN", "branch_not_assigned", "this account may not see that branch"
        )


def _live_proposal(session: Session, tenant: UUID, recommendation_id: UUID) -> RowMapping | None:
    return (
        session.execute(
            text(
                f"SELECT {_PROPOSAL_COLUMNS} FROM agent.action_proposal p WHERE p.tenant_id = :t "
                "AND p.recommendation_id = :r AND p.status IN ('pending','approved','executing') FOR UPDATE"
            ),
            {"t": tenant, "r": recommendation_id},
        )
        .mappings()
        .first()
    )


def create_from_recommendation(
    session: Session, ctx: RunContext, principal: Principal, recommendation_id: UUID
) -> tuple[dict[str, Any], bool]:
    """(proposal, created). Returns the live proposal of this recommendation when there is one (idempotent)."""
    rec = (
        session.execute(
            text("""
            SELECT r.id, r.branch_id, r.recommendation_type, r.status, r.payload, r.risk_assessment_id,
                   r.expires_at <= now() AS past_expiry, a.severity, a.days_of_cover, a.lead_time_days
              FROM intel.recommendation r
              LEFT JOIN intel.risk_assessment a ON a.tenant_id = r.tenant_id AND a.id = r.risk_assessment_id
             WHERE r.tenant_id = :t AND r.id = :id"""),
            {"t": ctx.tenant_id, "id": recommendation_id},
        )
        .mappings()
        .first()
    )
    if rec is None:
        raise ProposalError(404, "NOT_FOUND", "recommendation_not_found", "no such recommendation")
    _check_branch(principal, rec["branch_id"])
    live = _live_proposal(session, ctx.tenant_id, recommendation_id)
    if live is not None and not (live["status"] == "pending" and live["past_expiry"]):
        return proposal_wire(live), False
    if live is not None:  # pending past its deadline: close it so a new one can be made
        session.execute(
            text(
                "UPDATE agent.action_proposal SET status = 'expired', row_version = row_version + 1 "
                "WHERE tenant_id = :t AND id = :id"
            ),
            {"t": ctx.tenant_id, "id": live["id"]},
        )
    if rec["status"] != "active" or rec["past_expiry"]:
        raise ProposalError(
            409, "CONFLICT", "RECOMMENDATION_NOT_ACTIVE", "the recommendation is no longer active"
        )
    if rec["recommendation_type"] != "upsert_reorder_rule":
        raise ProposalError(
            422,
            "VALIDATION_ERROR",
            "TOOL_NOT_AVAILABLE",
            "only reorder-rule recommendations can be sent to the ERP until purchasing exists (ERP Stage 3)",
        )
    arguments = arguments_from_payload(rec["payload"] or {})
    proposal_id = uuid4()
    params = {
        "id": proposal_id,
        "t": ctx.tenant_id,
        "actor": _actor(principal),
        "args": HASHER.canonical_json(arguments),
        "sha": HASHER.sha256(arguments),
        "policy": POLICY_VERSION,
        "reason": reason_text(rec, arguments),
        "rec": recommendation_id,
        "risk": rec["risk_assessment_id"],
        "trace": ctx.trace_id,
        "version": TOOL_VERSION,
    }
    try:
        with session.begin_nested():
            session.execute(
                text("""
                INSERT INTO agent.action_proposal (id, tenant_id, requested_by_actor_id, proposed_by, tool_name,
                       tool_version, arguments, arguments_sha256, policy_version, reason, recommendation_id,
                       risk_assessment_id, idempotency_key, expires_at, trace_id)
                VALUES (:id, :t, :actor, 'rules', 'upsert_reorder_rule', :version, CAST(:args AS jsonb), :sha,
                        :policy, :reason, :rec, :risk, :id, now() + interval '24 hours', :trace)"""),
                params,
            )
    except (
        IntegrityError
    ):  # a concurrent call created it first (one live proposal per recommendation, D-30)
        live = _live_proposal(session, ctx.tenant_id, recommendation_id)
        if live is None:
            raise
        return proposal_wire(live), False
    row = get_row(session, ctx.tenant_id, proposal_id)
    assert row is not None
    return proposal_wire(row), True


def get_row(
    session: Session, tenant: UUID, proposal_id: UUID, *, lock: bool = False
) -> RowMapping | None:
    sql = f"SELECT {_PROPOSAL_COLUMNS} FROM agent.action_proposal p WHERE p.tenant_id = :t AND p.id = :id"
    return (
        session.execute(
            text(sql + (" FOR UPDATE" if lock else "")), {"t": tenant, "id": proposal_id}
        )
        .mappings()
        .first()
    )


def get_proposal(
    session: Session, ctx: RunContext, principal: Principal, proposal_id: UUID
) -> dict[str, Any]:
    row = get_row(session, ctx.tenant_id, proposal_id)
    if row is None or not _visible(principal, row["arguments"]):
        raise ProposalError(404, "NOT_FOUND", "proposal_not_found", "no such proposal")
    return proposal_wire(row)


def _visible(principal: Principal, arguments: Mapping[str, Any]) -> bool:
    """An ASSIGNED user sees only proposals for their branches; one without a branch only users of every branch."""
    branch = _branch_of(arguments)
    if principal.visible_branches() is None:
        return True
    return branch is not None and principal.can_see_branch(branch)


def list_proposals(
    session: Session, ctx: RunContext, principal: Principal, status: str, limit: int
) -> list[dict[str, Any]]:
    sql = f"SELECT {_PROPOSAL_COLUMNS} FROM agent.action_proposal p WHERE p.tenant_id = :t"
    params: dict[str, Any] = {"t": ctx.tenant_id, "limit": limit}
    if status == "pending":
        sql += " AND p.status = 'pending' AND p.expires_at > now()"
    elif status == "expired":
        sql += " AND (p.status = 'expired' OR (p.status = 'pending' AND p.expires_at <= now()))"
    else:
        sql += " AND p.status = :status"
        params["status"] = status
    visible = principal.visible_branches()
    if visible is not None:
        sql += " AND p.arguments->>'branch_id' = ANY(CAST(:branches AS text[]))"
        params["branches"] = [str(b) for b in visible]
    sql += " ORDER BY p.created_at DESC LIMIT :limit"
    return [proposal_wire(r) for r in session.execute(text(sql), params).mappings().all()]


def _latest(session: Session, tenant: UUID, proposal_id: UUID) -> tuple[Any, Any]:
    approval = (
        session.execute(
            text(
                "SELECT id, approval_round, decision FROM agent.action_approval WHERE tenant_id = :t "
                "AND proposal_id = :p ORDER BY approval_round DESC LIMIT 1"
            ),
            {"t": tenant, "p": proposal_id},
        )
        .mappings()
        .first()
    )
    execution = (
        session.execute(
            text(
                "SELECT id, attempt_no, status, outcome_certainty, error_code, completed_at "
                "FROM agent.action_execution WHERE tenant_id = :t AND proposal_id = :p "
                "ORDER BY attempt_no DESC LIMIT 1"
            ),
            {"t": tenant, "p": proposal_id},
        )
        .mappings()
        .first()
    )
    return approval, execution


def result_wire(proposal_id: UUID, execution: RowMapping) -> dict[str, Any]:
    if execution["status"] == "succeeded":
        outcome = "succeeded"
    elif execution["outcome_certainty"] == "unknown":
        outcome = "uncertain"
    else:
        outcome = "failed"
    return {
        "proposal_id": str(proposal_id),
        "attempt_no": int(execution["attempt_no"]),
        "outcome": outcome,
        "purchase_order_id": None,  # reorder rules create no purchase order (D-52)
        "error_code": execution["error_code"],
        "completed_at": _instant(execution["completed_at"]),
    }


def _conflict(issue: str, message: str) -> ProposalError:
    return ProposalError(409, "CONFLICT", issue, message)


def begin_decision(
    session: Session,
    ctx: RunContext,
    principal: Principal,
    proposal_id: UUID,
    *,
    decision: Literal["approved", "rejected"],
    seen_sha256: str,
    reason_code: str | None,
) -> Execute | Done:
    row = get_row(session, ctx.tenant_id, proposal_id, lock=True)
    if row is None or not _visible(principal, row["arguments"]):
        raise ProposalError(404, "NOT_FOUND", "proposal_not_found", "no such proposal")
    if seen_sha256 != row["arguments_sha256"]:
        raise _conflict("HASH_MISMATCH", "the proposal changed since it was shown; reload it")
    approval, execution = _latest(session, ctx.tenant_id, proposal_id)
    status = row["status"]

    if decision == "rejected":
        if status == "rejected":
            return Done(None)
        if status != "pending":
            raise _conflict("ALREADY_DECIDED", f"the proposal is {status}")
        if row["past_expiry"]:
            raise _conflict("PROPOSAL_EXPIRED", "the proposal expired")
        _record(session, ctx, principal, row, 1, "rejected", reason_code)
        _move(session, ctx.tenant_id, proposal_id, "rejected")
        return Done(None)

    if status == "pending":
        if row["past_expiry"]:
            raise _conflict("PROPOSAL_EXPIRED", "the proposal expired; create a new one")
        round_no = 1
    elif (
        status == "failed" and execution is not None and execution["outcome_certainty"] == "unknown"
    ):
        round_no = (
            int(approval["approval_round"]) + 1
        )  # D-43: a new human decision, same body and key
    elif status in ("succeeded", "failed") and execution is not None:
        return Done(
            result_wire(proposal_id, execution)
        )  # the same decision again: stored result, no new call
    elif status == "executing":
        raise _conflict("EXECUTION_IN_PROGRESS", "the ERP write is in progress")
    else:
        raise _conflict("ALREADY_DECIDED", f"the proposal is {status}")

    approval_id = _record(session, ctx, principal, row, round_no, "approved", reason_code)
    _move(session, ctx.tenant_id, proposal_id, "approved")
    _move(session, ctx.tenant_id, proposal_id, "executing")
    attempt_no = (int(execution["attempt_no"]) if execution is not None else 0) + 1
    execution_id: UUID = session.execute(
        text("""
        INSERT INTO agent.action_execution (tenant_id, proposal_id, approval_id, attempt_no, arguments_sha256,
               idempotency_key, on_behalf_of_actor_id, trace_id)
        VALUES (:t, :p, :a, :n, :sha, :key, :actor, :trace) RETURNING id"""),
        {
            "t": ctx.tenant_id,
            "p": proposal_id,
            "a": approval_id,
            "n": attempt_no,
            "sha": row["arguments_sha256"],
            "key": row["idempotency_key"],
            "actor": _actor(principal),
            "trace": ctx.trace_id,
        },
    ).scalar_one()
    return Execute(proposal_id, execution_id, attempt_no, row["idempotency_key"], row["arguments"])


def _record(
    session: Session,
    ctx: RunContext,
    principal: Principal,
    row: RowMapping,
    round_no: int,
    decision: str,
    reason_code: str | None,
) -> UUID:
    return session.execute(
        text("""
        INSERT INTO agent.action_approval (tenant_id, proposal_id, approval_round, decision, decided_by_actor_id,
               decider_scopes, arguments_sha256, reason_code, trace_id)
        VALUES (:t, :p, :round, :decision, :actor, :scopes, :sha, :reason, :trace) RETURNING id"""),
        {
            "t": ctx.tenant_id,
            "p": row["id"],
            "round": round_no,
            "decision": decision,
            "actor": _actor(principal),
            "scopes": sorted(principal.scopes),
            "sha": row["arguments_sha256"],
            "reason": reason_code,
            "trace": ctx.trace_id,
        },
    ).scalar_one()


def _move(session: Session, tenant: UUID, proposal_id: UUID, status: str) -> None:
    session.execute(
        text(
            "UPDATE agent.action_proposal SET status = :s, row_version = row_version + 1 "
            "WHERE tenant_id = :t AND id = :id"
        ),
        {"s": status, "t": tenant, "id": proposal_id},
    )


def finish_execution(
    session: Session, ctx: RunContext, step: Execute, outcome: WriteOutcome
) -> dict[str, Any]:
    succeeded = outcome.status == "succeeded"
    execution = (
        session.execute(
            text("""
            UPDATE agent.action_execution
               SET status = :status, outcome_certainty = :certainty, completed_at = now(), duration_ms = :ms,
                   canonical_http_status = :http, external_ref_type = :ref_type, external_ref_id = :ref_id,
                   error_code = :code, error_message = :message, result = CAST(:result AS jsonb)
             WHERE tenant_id = :t AND id = :id
            RETURNING attempt_no, status, outcome_certainty, error_code, completed_at"""),
            {
                "status": outcome.status,
                "certainty": outcome.certainty,
                "ms": outcome.duration_ms,
                "http": outcome.http_status,
                "ref_type": "reorder_rule" if succeeded else None,
                "ref_id": outcome.external_ref_id,
                "code": None if succeeded else outcome.error_code,
                "message": outcome.error_message,
                "result": json.dumps(outcome.result) if outcome.result is not None else None,
                "t": ctx.tenant_id,
                "id": step.execution_id,
            },
        )
        .mappings()
        .one()
    )
    _move(session, ctx.tenant_id, step.proposal_id, "succeeded" if succeeded else "failed")
    return result_wire(step.proposal_id, execution)
