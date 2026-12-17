"""Shared request dependencies: the database engine, the verified caller and scope checks (BB-15).

Every business endpoint depends on ``require(scope)``. It verifies the ERP token (``brain.api.auth``), checks that
the token's organization is an active Brain tenant (403 TENANT_NOT_ACTIVE otherwise, D-46) and that the role grants
the scope (403), and builds the request's ``RunContext`` in the tenant's business timezone.
"""

from __future__ import annotations

from collections.abc import Callable
from functools import lru_cache
from typing import Annotated
from uuid import uuid4

from fastapi import Depends, Header
from sqlalchemy import text
from sqlalchemy.engine import Engine
from sqlalchemy.exc import SQLAlchemyError

from brain.api.auth import (
    AuthContext,
    AuthError,
    BrainScope,
    Principal,
    TokenVerifier,
    bearer_token,
    default_verifier,
    request_context,
)
from brain.api.errors import BrainAPIError
from brain.config import get_settings


@lru_cache(maxsize=1)
def _engine(url: str) -> Engine:
    from brain.db.session import create_brain_engine

    # One pool per process. Requests never hold a connection across an outbound call (guide 9.8).
    return create_brain_engine(
        url, role="brain_app", pool_size=10, max_overflow=10, connect_args={"connect_timeout": 2}
    )


def get_app_engine() -> Engine:
    settings = get_settings()
    if settings.brain_db_url is None:
        raise BrainAPIError(
            status_code=503,
            code="DEPENDENCY_UNAVAILABLE",
            message="the Brain database is not configured",
            trace_id=uuid4().hex,
        )
    try:
        return _engine(settings.brain_db_url.get_secret_value())
    except (RuntimeError, ValueError, SQLAlchemyError):
        raise BrainAPIError(
            status_code=503,
            code="DEPENDENCY_UNAVAILABLE",
            message="the Brain database is unavailable",
            trace_id=uuid4().hex,
        ) from None


def get_optional_engine() -> Engine | None:
    """For the health check: None instead of an error when the database is not configured."""
    try:
        return get_app_engine()
    except BrainAPIError:
        return None


def get_verifier() -> TokenVerifier:
    return default_verifier()


def _auth_error(exc: AuthError) -> BrainAPIError:
    return BrainAPIError(
        status_code=exc.status,
        code="UNAUTHORIZED" if exc.status == 401 else "FORBIDDEN",
        message="a valid ERP access token is required"
        if exc.status == 401
        else "this account may not do that",
        trace_id=uuid4().hex,
        details=[{"issue": exc.issue}],
    )


def get_principal(
    verifier: Annotated[TokenVerifier, Depends(get_verifier)],
    authorization: Annotated[str | None, Header()] = None,
) -> Principal:
    """401 for a missing or bad token, decided before the database is touched."""
    try:
        return verifier.principal(bearer_token(authorization))
    except AuthError as exc:
        raise _auth_error(exc) from None


def get_bearer(authorization: Annotated[str | None, Header()] = None) -> str:
    """The caller's raw ERP token, forwarded on writes so the ERP checks and audits the approver (D-52)."""
    try:
        return bearer_token(authorization)
    except AuthError as exc:
        raise _auth_error(exc) from None


def get_auth(
    principal: Annotated[Principal, Depends(get_principal)],
    engine: Annotated[Engine, Depends(get_app_engine)],
) -> AuthContext:
    from brain.db.session import unit_of_work

    probe = request_context(principal, None)
    try:
        with unit_of_work(engine, probe) as session:  # RLS: only this tenant's rows are visible
            status = session.execute(
                text("SELECT status FROM ingest.tenant_registry WHERE tenant_id = :t"),
                {"t": principal.tenant_id},
            ).scalar()
            timezone = session.execute(
                text(
                    "SELECT params->>'business_timezone' FROM intel.rule_config "
                    "WHERE tenant_id = :t AND rule_set = 'platform' AND is_active"
                ),
                {"t": principal.tenant_id},
            ).scalar()
    except SQLAlchemyError:
        raise BrainAPIError(
            status_code=503,
            code="DEPENDENCY_UNAVAILABLE",
            message="the Brain database is unavailable",
            trace_id=probe.trace_id,
        ) from None
    if status != "active":
        raise _auth_error(AuthError(403, "TENANT_NOT_ACTIVE"))
    return AuthContext(principal, request_context(principal, timezone))


def require(scope: BrainScope) -> Callable[[AuthContext], AuthContext]:
    def check(auth: Annotated[AuthContext, Depends(get_auth)]) -> AuthContext:
        if scope not in auth.principal.scopes:
            raise _auth_error(AuthError(403, f"missing_scope:{scope}"))
        return auth

    return check


def forbid_branch(principal: Principal, branch_id: object, trace_id: str) -> None:
    """403 when an ASSIGNED user asks for a branch outside their branch_ids (BOLA guard)."""
    from uuid import UUID

    if isinstance(branch_id, UUID) and not principal.can_see_branch(branch_id):
        raise BrainAPIError(
            status_code=403,
            code="FORBIDDEN",
            message="this account may not see that branch",
            trace_id=trace_id,
            details=[{"field": "branch_id", "issue": "branch_not_assigned"}],
        )
