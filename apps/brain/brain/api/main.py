"""FastAPI application entry point.

This first slice intentionally exposes operational endpoints only. Business endpoints are added
when their contracts and use cases are implemented; no placeholder business responses are returned.
"""

from functools import lru_cache
from uuid import uuid4

from fastapi import FastAPI, Request
from fastapi.exceptions import RequestValidationError
from fastapi.responses import JSONResponse
from sqlalchemy import text
from sqlalchemy.exc import SQLAlchemyError

from brain.api.errors import BrainAPIError
from brain.api.routers.forecasts import router as forecasts_router
from brain.api.routers.insights import router as insights_router
from brain.api.routers.proposals import router as proposals_router
from brain.config import get_settings

settings = get_settings()


@lru_cache(maxsize=1)
def _database_engine(url: str):
    """Create one least-privilege runtime engine; the DB module rejects unsafe logins."""
    from brain.db.session import create_brain_engine

    return create_brain_engine(
        url,
        role="brain_app",
        pool_size=1,
        max_overflow=0,
        connect_args={"connect_timeout": 2},
    )


app = FastAPI(
    title=settings.app_name,
    version=settings.app_version,
    description="AI intelligence service for Pharmacy ERP.",
    docs_url="/docs" if settings.app_env != "production" else None,
    redoc_url="/redoc" if settings.app_env != "production" else None,
    openapi_url="/openapi.json" if settings.app_env != "production" else None,
)


@app.exception_handler(BrainAPIError)
def _handle_brain_api_error(_request: Request, exc: BrainAPIError) -> JSONResponse:
    return JSONResponse(
        status_code=exc.status_code,
        content={
            "error": {
                "code": exc.code,
                "message": exc.message,
                "details": exc.details,
                "trace_id": exc.trace_id,
            }
        },
    )


@app.exception_handler(RequestValidationError)
def _handle_validation_error(_request: Request, exc: RequestValidationError) -> JSONResponse:
    """Bad query or path values are 400 VALIDATION_ERROR in the contract's error shape, not FastAPI's 422."""
    details = [
        {"field": str(err.get("loc", ("",))[-1]), "issue": str(err.get("type", "invalid"))}
        for err in exc.errors()
    ]
    return JSONResponse(
        status_code=400,
        content={
            "error": {
                "code": "VALIDATION_ERROR",
                "message": "the request has invalid parameters",
                "details": details,
                "trace_id": uuid4().hex,
            }
        },
    )


app.include_router(forecasts_router)
app.include_router(insights_router)
app.include_router(proposals_router)


@app.get("/health/live", tags=["health"], summary="Liveness probe")
def liveness() -> dict[str, str]:
    """Return success when the process can serve HTTP requests."""
    return {"status": "ok"}


@app.get("/health/ready", tags=["health"], summary="Readiness probe")
def readiness() -> JSONResponse:
    """Do not claim readiness until required runtime configuration is present."""
    if settings.brain_db_url is None:
        return JSONResponse(
            status_code=503,
            content={"status": "not_ready", "reason": "database_not_configured"},
        )
    try:
        url = settings.brain_db_url.get_secret_value()
        with _database_engine(url).connect() as connection:
            connection.execute(text("SELECT 1"))
    except (SQLAlchemyError, RuntimeError, ValueError, KeyError):
        # Do not leak DSNs, credentials, SQL details, or database topology in health responses.
        return JSONResponse(
            status_code=503,
            content={"status": "not_ready", "reason": "database_unavailable"},
        )
    return JSONResponse(status_code=200, content={"status": "ok"})


@app.get(f"{settings.api_prefix}/system/info", tags=["system"], summary="Service metadata")
def system_info() -> dict[str, str]:
    """Expose non-sensitive service metadata for local diagnostics."""
    return {
        "name": settings.app_name,
        "version": settings.app_version,
        "environment": settings.app_env,
    }
