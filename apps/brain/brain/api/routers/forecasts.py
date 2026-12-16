"""Read-only HTTP router for `GET /api/v1/brain/forecasts/{product_id}?branch_id=<uuid>`.

Matches `contracts/ai-output/openapi/brain.openapi.yaml` (v1.4, D-56), `forecast.schema.json`,
and `common/error.schema.json`:
* Tenant identity comes ONLY from the verified `RunContext` dependency (`get_request_context`,
  fail-closed `401 UNAUTHORIZED` until BB-15 JWT/JWKS middleware is wired). Never accepts
  `tenant_id` from path, query, or body.
* Missing or malformed `branch_id` query parameter (or malformed `product_id`) returns `400`
  with `common/error.schema.json`.
* Unknown `(tenant_id, branch_id, product_id)` or no validated forecast returns `404 NOT_FOUND`.
* Stale forecast (`origin_date < ctx.business_today - 1`) appends `"stale_inputs"` in the HTTP
  response `quality_flags` without mutating the immutable database row.
"""

from __future__ import annotations

from collections.abc import Generator
from datetime import timedelta
from typing import Annotated, Any, cast
from uuid import UUID, uuid4

from brain.db.session import TenantContext, create_brain_engine, unit_of_work
from fastapi import APIRouter, Depends, Query
from fastapi.responses import JSONResponse
from sqlalchemy.engine import Engine
from sqlalchemy.exc import SQLAlchemyError

from brain.config import get_settings
from brain.forecasting.queries import ForecastReadService
from brain.forecasting.repositories import ForecastRepository
from brain.ports import ErrorCode, RunContext

router = APIRouter(prefix="/api/v1/brain", tags=["forecasts"])


class BrainAPIError(Exception):
    """Structured API error rendered verbatim as `common/error.schema.json`."""

    def __init__(
        self,
        *,
        status_code: int,
        code: ErrorCode,
        message: str,
        trace_id: str,
        details: list[dict[str, str]] | None = None,
    ) -> None:
        super().__init__(message)
        self.status_code = status_code
        self.code: ErrorCode = code
        self.message = message
        self.trace_id = trace_id
        self.details = details or []


def _error_response(
    *,
    status_code: int,
    code: ErrorCode,
    message: str,
    trace_id: str,
    details: list[dict[str, str]] | None = None,
) -> JSONResponse:
    return JSONResponse(
        status_code=status_code,
        content={
            "error": {
                "code": code,
                "message": message,
                "details": details or [],
                "trace_id": trace_id,
            }
        },
    )


def _parse_uuid(raw: str | None, *, field_name: str, trace_id: str) -> UUID | JSONResponse:
    if raw is None or not raw.strip():
        return _error_response(
            status_code=400,
            code="VALIDATION_ERROR",
            message=f"{field_name} query/path parameter is required and must be a valid UUID",
            trace_id=trace_id,
            details=[{"field": field_name, "issue": "missing_required_uuid"}],
        )
    try:
        return UUID(raw)
    except ValueError:
        return _error_response(
            status_code=400,
            code="VALIDATION_ERROR",
            message=f"{field_name} must be a valid UUID",
            trace_id=trace_id,
            details=[{"field": field_name, "issue": "invalid_uuid"}],
        )


def get_request_context() -> RunContext:
    """Verified tenant RunContext dependency (replaced by BB-15 JWT/JWKS middleware).

    Fails closed with `401 UNAUTHORIZED` when unconfigured so no endpoint can run without a
    verified tenant identity (D-34).
    """
    raise BrainAPIError(
        status_code=401,
        code="UNAUTHORIZED",
        message="verified authentication context is required",
        trace_id=uuid4().hex,
    )


def _create_app_engine() -> Engine:
    settings = get_settings()
    if settings.brain_db_url is None:
        raise RuntimeError("BRAIN_DB_URL is not configured")
    return create_brain_engine(
        settings.brain_db_url.get_secret_value(),
        role="brain_app",
        pool_size=2,
        max_overflow=2,
        connect_args={"connect_timeout": 2},
    )


def get_forecast_read_service(
    ctx: Annotated[RunContext, Depends(get_request_context)],
) -> Generator[ForecastReadService, None, None]:
    """Yield a tenant-scoped read-only `ForecastReadService` bound to `brain_app` RLS session."""
    try:
        engine = _create_app_engine()
    except (RuntimeError, ValueError, SQLAlchemyError):
        raise BrainAPIError(
            status_code=503,
            code="DEPENDENCY_UNAVAILABLE",
            message="forecast database is unavailable",
            trace_id=ctx.trace_id,
        ) from None

    with unit_of_work(engine, cast(TenantContext, ctx)) as session:
        yield ForecastReadService(ForecastRepository(session))


@router.get(
    "/forecasts/{product_id}",
    operation_id="getLatestForecast",
    summary="Latest validated forecast generation for one branch and product (D-56)",
)
def get_latest_forecast(
    product_id: str,
    ctx: Annotated[RunContext, Depends(get_request_context)],
    read_service: Annotated[ForecastReadService, Depends(get_forecast_read_service)],
    branch_id: Annotated[str | None, Query()] = None,
) -> JSONResponse:
    """Return the latest validated forecast matching `forecast.schema.json` (v1.4)."""
    parsed_product = _parse_uuid(product_id, field_name="product_id", trace_id=ctx.trace_id)
    if isinstance(parsed_product, JSONResponse):
        return parsed_product

    parsed_branch = _parse_uuid(branch_id, field_name="branch_id", trace_id=ctx.trace_id)
    if isinstance(parsed_branch, JSONResponse):
        return parsed_branch

    forecast = read_service.get_latest_forecast(
        ctx,
        branch_id=parsed_branch,
        product_id=parsed_product,
    )
    if forecast is None:
        return _error_response(
            status_code=404,
            code="NOT_FOUND",
            message="no validated forecast exists for this branch and product",
            trace_id=ctx.trace_id,
        )

    body: dict[str, Any] = forecast.to_wire_dict()
    if forecast.origin_date < ctx.business_today - timedelta(days=1):
        flags: list[str] = list(body["quality_flags"])
        if "stale_inputs" not in flags:
            flags.append("stale_inputs")
        body["quality_flags"] = flags

    return JSONResponse(status_code=200, content=body)
