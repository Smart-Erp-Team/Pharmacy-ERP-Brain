"""Proposals and human decisions (BB-15, D-52): turn a reorder-rule recommendation into a proposal, approve or reject
it, and on approval write the reorder rule to the ERP with the approver's own token.

Shapes follow ``brain.openapi.yaml`` (createProposalFromRecommendation, listProposals, getProposal, decideProposal) and
the schemas action_proposal, proposal_list, approval_request and action_result.
"""

from __future__ import annotations

from functools import lru_cache
from typing import Annotated, Literal
from uuid import UUID

from fastapi import APIRouter, Depends, Path, Query, Response
from fastapi.responses import JSONResponse
from pydantic import BaseModel, ConfigDict, Field
from sqlalchemy.engine import Engine
from sqlalchemy.exc import SQLAlchemyError

from brain.actions import proposals as svc
from brain.actions.erp_writer import ErpWriteSettings, ReorderRuleWriter, default_client
from brain.api.auth import AuthContext
from brain.api.deps import get_app_engine, get_bearer, require
from brain.api.errors import BrainAPIError

router = APIRouter(prefix="/api/v1/brain", tags=["proposals"])

ProposalStatus = Literal[
    "pending", "approved", "rejected", "expired", "cancelled", "executing", "succeeded", "failed"
]


class ApprovalRequest(BaseModel):
    """approval_request.schema.json. The approver comes from the token, never from the body."""

    model_config = ConfigDict(extra="forbid")

    decision: Literal["approved", "rejected"]
    seen_arguments_sha256: Annotated[str, Field(pattern=r"^[0-9a-f]{64}$")]
    reason_code: (
        Literal["too_much", "wrong_supplier", "not_needed", "stock_arriving", "other"] | None
    ) = None


@lru_cache(maxsize=1)
def _writer() -> ReorderRuleWriter | None:
    client = default_client(ErpWriteSettings())
    return ReorderRuleWriter(client) if client is not None else None


def get_reorder_rule_writer() -> ReorderRuleWriter | None:
    return _writer()


def _session(engine: Engine, auth: AuthContext):  # type: ignore[no-untyped-def]
    from typing import cast

    from brain.db.session import TenantContext, unit_of_work

    return unit_of_work(engine, cast(TenantContext, auth.ctx))


def _api_error(exc: svc.ProposalError, auth: AuthContext) -> BrainAPIError:
    return BrainAPIError(
        status_code=exc.status,
        code=exc.code,  # type: ignore[arg-type]
        message=exc.message,
        trace_id=auth.ctx.trace_id,
        details=[{"issue": exc.issue}],
    )


def _unavailable(
    auth: AuthContext, what: str = "the Brain database is unavailable"
) -> BrainAPIError:
    return BrainAPIError(
        status_code=503, code="DEPENDENCY_UNAVAILABLE", message=what, trace_id=auth.ctx.trace_id
    )


@router.post(
    "/recommendations/{recommendation_id}/proposal", operation_id="createProposalFromRecommendation"
)
def create_proposal(
    recommendation_id: Annotated[UUID, Path()],
    auth: Annotated[AuthContext, Depends(require("agent:approve"))],
    engine: Annotated[Engine, Depends(get_app_engine)],
) -> JSONResponse:
    try:
        with _session(engine, auth) as session:
            body, created = svc.create_from_recommendation(
                session, auth.ctx, auth.principal, recommendation_id
            )
    except svc.ProposalError as exc:
        raise _api_error(exc, auth) from None
    except SQLAlchemyError:
        raise _unavailable(auth) from None
    return JSONResponse(body, status_code=201 if created else 200)


@router.get("/proposals", operation_id="listProposals")
def list_proposals(
    auth: Annotated[AuthContext, Depends(require("brain:read"))],
    engine: Annotated[Engine, Depends(get_app_engine)],
    status: Annotated[ProposalStatus, Query()] = "pending",
    limit: Annotated[int, Query(ge=1, le=200)] = 50,
) -> JSONResponse:
    try:
        with _session(engine, auth) as session:
            items = svc.list_proposals(session, auth.ctx, auth.principal, status, limit)
    except SQLAlchemyError:
        raise _unavailable(auth) from None
    return JSONResponse({"items": items})


@router.get("/proposals/{proposal_id}", operation_id="getProposal")
def get_proposal(
    proposal_id: Annotated[UUID, Path()],
    auth: Annotated[AuthContext, Depends(require("brain:read"))],
    engine: Annotated[Engine, Depends(get_app_engine)],
) -> JSONResponse:
    try:
        with _session(engine, auth) as session:
            body = svc.get_proposal(session, auth.ctx, auth.principal, proposal_id)
    except svc.ProposalError as exc:
        raise _api_error(exc, auth) from None
    except SQLAlchemyError:
        raise _unavailable(auth) from None
    return JSONResponse(body)


@router.post(
    "/proposals/{proposal_id}/decision", operation_id="decideProposal", response_model=None
)
def decide_proposal(
    proposal_id: Annotated[UUID, Path()],
    request: ApprovalRequest,
    auth: Annotated[AuthContext, Depends(require("agent:approve"))],
    token: Annotated[str, Depends(get_bearer)],
    engine: Annotated[Engine, Depends(get_app_engine)],
    writer: Annotated[ReorderRuleWriter | None, Depends(get_reorder_rule_writer)],
) -> Response:
    if request.decision == "approved" and writer is None:
        raise _unavailable(auth, "the ERP write endpoint is not configured")
    try:
        with _session(engine, auth) as session:  # 1: record the decision and open the attempt
            step = svc.begin_decision(
                session,
                auth.ctx,
                auth.principal,
                proposal_id,
                decision=request.decision,
                seen_sha256=request.seen_arguments_sha256,
                reason_code=request.reason_code,
            )
    except svc.ProposalError as exc:
        raise _api_error(exc, auth) from None
    except SQLAlchemyError:
        raise _unavailable(auth) from None
    if isinstance(step, svc.Done):
        if step.result is None:
            return Response(status_code=204)
        return JSONResponse(step.result)
    assert writer is not None
    outcome = writer.write(  # 2: the ERP call, no database connection held
        approver_token=token,
        proposal_id=step.proposal_id,
        idempotency_key=step.idempotency_key,
        arguments=step.arguments,
    )
    try:
        with _session(engine, auth) as session:  # 3: record the outcome
            result = svc.finish_execution(session, auth.ctx, step, outcome)
    except SQLAlchemyError:
        # The ERP may have applied the write; the attempt stays open (executing) and is never sent twice.
        raise _unavailable(auth) from None
    return JSONResponse(result)
