"""Read endpoints for the frontend (BB-15): insights, recommendations, job status and health.

Shapes follow ``contracts/ai-output/openapi/brain.openapi.yaml`` and the schemas under ``schemas/brain``. Every
query runs in the caller's tenant transaction (RLS) and, for an ASSIGNED user, only over their branches. An extra
optional ``branch_id`` filter on the lists lets the frontend's branch selector narrow the result (D-56).
"""

from __future__ import annotations

from collections.abc import Mapping
from datetime import UTC, datetime, timedelta
from decimal import Decimal
from typing import Annotated, Any, Literal, cast
from uuid import UUID

from fastapi import APIRouter, Depends, Query
from fastapi.responses import JSONResponse
from sqlalchemy import text
from sqlalchemy.engine import Engine
from sqlalchemy.exc import SQLAlchemyError

from brain.api.auth import AuthContext
from brain.api.deps import forbid_branch, get_app_engine, get_optional_engine, require
from brain.api.errors import BrainAPIError
from brain.config import get_settings

router = APIRouter(prefix="/api/v1/brain", tags=["insights"])

CONTRACT_VERSION = "1.4"
# An insight is "stale" when the hourly window has not confirmed it for three runs.
STALE_AFTER = timedelta(hours=3)
JOB_NAMES = (
    "sales_poll",
    "intel_window",
    "end_of_day",
    "sales_reconcile",
    "feature_nightly_full",
    "training",
    "forecast_inference",
    "evaluation",
    "proposal_expiry",
)
_INT_FIELDS = {"lead_time_days", "order_cycle_days", "pack_multiple", "review_period_days"}
_NUMBER_FIELDS = {
    "demand_per_day",
    "sigma_daily",
    "service_level_z",
    "safety_stock",
    "available",
    "current_reorder_point",
    "reorder_point",
    "reorder_quantity",
    "change_ratio",
    "min_change_ratio",
    "forecast_demand",
    "target",
    "open_po_qty",
    "raw_quantity",
    "reorder_point_base",
    "reorder_quantity_base",
    "max_quantity_base",
}


def _instant(value: datetime) -> str:
    return value.astimezone(UTC).isoformat().replace("+00:00", "Z")


def _number(value: Any) -> Any:
    if value is None or isinstance(value, bool):
        return value
    if isinstance(value, (int, float)):
        return value
    try:
        number = Decimal(str(value))
    except ArithmeticError:
        return value
    return int(number) if number == number.to_integral_value() else float(number)


def _numbers(obj: Mapping[str, Any]) -> dict[str, Any]:
    """Stored JSON keeps decimals as strings; the wire contract uses JSON numbers."""
    out: dict[str, Any] = {}
    for key, value in obj.items():
        if key in _INT_FIELDS and value is not None:
            out[key] = int(Decimal(str(value)))
        elif key in _NUMBER_FIELDS:
            out[key] = _number(value)
        else:
            out[key] = value
    return out


def _session(engine: Engine, auth: AuthContext) -> Any:
    from brain.db.session import TenantContext, unit_of_work

    return unit_of_work(engine, cast(TenantContext, auth.ctx))


def _branch_filter(auth: AuthContext, branch_id: UUID | None) -> tuple[str, dict[str, Any]]:
    forbid_branch(auth.principal, branch_id, auth.ctx.trace_id)
    if branch_id is not None:
        return " AND {a}.branch_id = :branch_id", {"branch_id": branch_id}
    visible = auth.principal.visible_branches()
    if visible is None:
        return "", {}
    return " AND {a}.branch_id = ANY(CAST(:branches AS uuid[]))", {"branches": list(visible)}


def recommendation_wire(row: Mapping[str, Any]) -> dict[str, Any]:
    payload = row["payload"] or {}
    reorder_rule = None
    if row["recommendation_type"] == "upsert_reorder_rule":
        keys = ("branch_id", "product_id", "reorder_point_base", "reorder_quantity_base")
        reorder_rule = _numbers({k: payload.get(k) for k in keys})
        reorder_rule["max_quantity_base"] = _number(payload.get("max_quantity_base"))
    suggested = payload.get("suggested_quantity")
    calculation = row["calculation"]
    return {
        "id": str(row["id"]),
        "recommendation_type": row["recommendation_type"],
        "status": row["status"],
        "product_id": str(row["product_id"]),
        "branch_id": str(row["branch_id"]),
        "supplier_id": str(row["supplier_id"]) if row["supplier_id"] else None,
        "suggested_quantity": _number(suggested) if suggested is not None else None,
        "reorder_rule": reorder_rule,
        "calculation": _numbers(calculation) if calculation else None,
        "generated_at": _instant(row["generated_at"]),
        "expires_at": _instant(row["expires_at"]),
    }


def insight_wire(
    row: Mapping[str, Any], reco: dict[str, Any] | None, now: datetime
) -> dict[str, Any]:
    severity = row["severity"]
    cover = row["days_of_cover"]
    lead = int(row["lead_time_days"]) if row["lead_time_days"] is not None else None
    stale = row["last_confirmed_at"] < now - STALE_AFTER
    factors: list[dict[str, str]] = []
    if row["risk_type"] == "stockout_risk" and cover is not None and lead is not None:
        factors.append(
            {
                "code": "cover_below_lead_time" if severity == "high" else f"cover_{severity}",
                "text": f"{_number(cover)} days of stock left at this branch; "
                f"a new delivery takes {lead} days.",
            }
        )
    if stale:
        factors.append(
            {"code": "data_stale", "text": "This assessment has not been refreshed recently."}
        )
    level = {"high": "High", "medium": "Medium", "low": "Low"}[severity]
    explanation = (
        f"{level} stockout risk: stock covers about {_number(cover)} days and a delivery takes {lead} days."
        if row["risk_type"] == "stockout_risk" and cover is not None and lead is not None
        else f"{level} {row['risk_type'].replace('_', ' ')}."
    )
    return {
        "id": str(row["id"]),
        "insight_type": row["risk_type"],
        "entity_type": "product",
        "entity_id": str(row["product_id"]),
        "branch_id": str(row["branch_id"]),
        "severity": severity,
        "confidence": float(row["confidence"] or 0),
        "generated_at": _instant(row["calculated_at"]),
        "data_as_of": _instant(row["inventory_as_of"] or row["calculated_at"]),
        "freshness": "stale" if stale else "fresh",
        "metrics": {
            "available": _number(row["input_available_quantity"]),
            "demand_per_day": _number(row["demand_per_day"]),
            "days_of_cover": _number(cover),
            "lead_time_days": lead,
        },
        "factors": factors,
        "explanation": {"text": explanation, "source": "template"},
        "recommendation": reco,
        "unavailable_reasons": ["DATA_STALE"] if stale else [],
        "sources": {
            "rule_version": row["rule_version"],
            "forecast_id": str(row["forecast_id"]) if row["forecast_id"] else None,
            "model_version": row["model_version"],
            "anomaly_event_id": str(row["anomaly_event_id"]) if row["anomaly_event_id"] else None,
        },
    }


def _unavailable(auth: AuthContext) -> BrainAPIError:
    return BrainAPIError(
        status_code=503,
        code="DEPENDENCY_UNAVAILABLE",
        message="the Brain database is unavailable",
        trace_id=auth.ctx.trace_id,
    )


_RECO_COLUMNS = """r.id, r.recommendation_type, r.status, r.product_id, r.branch_id, r.supplier_id, r.payload,
                   r.calculation, r.generated_at, r.expires_at, r.risk_assessment_id"""


@router.get("/insights", operation_id="listInsights")
def list_insights(
    auth: Annotated[AuthContext, Depends(require("brain:read"))],
    engine: Annotated[Engine, Depends(get_app_engine)],
    entity_type: Annotated[Literal["product"] | None, Query()] = None,
    entity_id: Annotated[UUID | None, Query()] = None,
    severity: Annotated[Literal["low", "medium", "high"] | None, Query()] = None,
    branch_id: Annotated[UUID | None, Query()] = None,
) -> JSONResponse:
    where, params = _branch_filter(auth, branch_id)
    # An unusual-demand insight lasts as long as its anomaly is open (retracted or reviewed -> hidden, BB-12).
    sql = """
        SELECT a.id, a.product_id, a.branch_id, a.risk_type, a.severity, a.confidence, a.days_of_cover,
               a.lead_time_days, a.input_available_quantity, a.demand_per_day, a.inventory_as_of,
               a.calculated_at, a.last_confirmed_at, a.rule_version, a.forecast_id, a.anomaly_event_id,
               m.model_version
          FROM intel.risk_assessment a
          LEFT JOIN intel.forecast f ON f.tenant_id = a.tenant_id AND f.id = a.forecast_id
          LEFT JOIN intel.model_registry m ON m.tenant_id = f.tenant_id AND m.id = f.model_id
          LEFT JOIN intel.anomaly_event ev ON ev.tenant_id = a.tenant_id AND ev.id = a.anomaly_event_id
         WHERE a.tenant_id = :t AND a.superseded_at IS NULL
           AND (a.risk_type <> 'unusual_demand' OR ev.status = 'open')""" + where.format(a="a")
    params["t"] = auth.ctx.tenant_id
    if entity_id is not None:
        sql += " AND a.product_id = :product"
        params["product"] = entity_id
    if severity is not None:
        sql += " AND a.severity = :severity"
        params["severity"] = severity
    sql += """ ORDER BY CASE a.severity WHEN 'high' THEN 0 WHEN 'medium' THEN 1 ELSE 2 END,
                        a.days_of_cover NULLS LAST, a.calculated_at DESC LIMIT 500"""
    try:
        with _session(engine, auth) as session:
            rows = session.execute(text(sql), params).mappings().all()
            ids = [row["id"] for row in rows]
            recos = (
                session.execute(
                    text(
                        f"SELECT {_RECO_COLUMNS} FROM intel.recommendation r WHERE r.tenant_id = :t "
                        "AND r.status = 'active' AND r.expires_at > :now "
                        "AND r.risk_assessment_id = ANY(CAST(:ids AS uuid[]))"
                    ),
                    {"t": auth.ctx.tenant_id, "now": auth.ctx.now_utc, "ids": ids},
                )
                .mappings()
                .all()
                if ids
                else []
            )
    except SQLAlchemyError:
        raise _unavailable(auth) from None
    by_risk = {r["risk_assessment_id"]: recommendation_wire(r) for r in recos}
    items = [insight_wire(row, by_risk.get(row["id"]), auth.ctx.now_utc) for row in rows]
    return JSONResponse({"items": items})


@router.get("/recommendations", operation_id="listRecommendations")
def list_recommendations(
    auth: Annotated[AuthContext, Depends(require("brain:read"))],
    engine: Annotated[Engine, Depends(get_app_engine)],
    status: Annotated[Literal["active", "dismissed", "superseded", "expired"], Query()] = "active",
    product_id: Annotated[UUID | None, Query()] = None,
    branch_id: Annotated[UUID | None, Query()] = None,
    limit: Annotated[int, Query(ge=1, le=200)] = 50,
) -> JSONResponse:
    where, params = _branch_filter(auth, branch_id)
    sql = (
        f"SELECT {_RECO_COLUMNS} FROM intel.recommendation r WHERE r.tenant_id = :t"
        + where.format(a="r")
    )
    params.update({"t": auth.ctx.tenant_id, "limit": limit, "now": auth.ctx.now_utc})
    if status == "active":  # an active row past its expiry is shown as expired, never as active
        sql += " AND r.status = 'active' AND r.expires_at > :now"
    elif status == "expired":
        sql += " AND (r.status = 'expired' OR (r.status = 'active' AND r.expires_at <= :now))"
    else:
        sql += " AND r.status = :status"
        params["status"] = status
    if product_id is not None:
        sql += " AND r.product_id = :product"
        params["product"] = product_id
    sql += " ORDER BY r.generated_at DESC LIMIT :limit"
    try:
        with _session(engine, auth) as session:
            rows = session.execute(text(sql), params).mappings().all()
    except SQLAlchemyError:
        raise _unavailable(auth) from None
    items = []
    for row in rows:
        wire = recommendation_wire(row)
        if status == "expired":
            wire["status"] = "expired"
        items.append(wire)
    return JSONResponse({"items": items})


@router.get("/admin/jobs", operation_id="listJobStatus")
def list_job_status(
    auth: Annotated[AuthContext, Depends(require("brain:admin"))],
    engine: Annotated[Engine, Depends(get_app_engine)],
) -> JSONResponse:
    try:
        with _session(engine, auth) as session:
            rows = (
                session.execute(
                    text("""
                SELECT resource, last_status, last_started_at, last_finished_at, last_error_code,
                       consecutive_failures
                  FROM ingest.sync_checkpoint
                 WHERE tenant_id = :t AND resource = ANY(:jobs)
                 ORDER BY resource"""),
                    {"t": auth.ctx.tenant_id, "jobs": list(JOB_NAMES)},
                )
                .mappings()
                .all()
            )
    except SQLAlchemyError:
        raise _unavailable(auth) from None
    items = [
        {
            "job": r["resource"],
            "last_status": r["last_status"],
            "last_started_at": _instant(r["last_started_at"]) if r["last_started_at"] else None,
            "last_finished_at": _instant(r["last_finished_at"]) if r["last_finished_at"] else None,
            "last_error_code": r["last_error_code"],
            "consecutive_failures": r["consecutive_failures"],
        }
        for r in rows
    ]
    return JSONResponse({"items": items})


@router.get("/health", operation_id="getHealth")
def health(engine: Annotated[Engine | None, Depends(get_optional_engine)]) -> JSONResponse:
    """No auth (Docker healthcheck). Never returns hostnames, secrets or row data."""
    database = "down"
    if engine is not None:
        try:
            with engine.connect() as connection:
                connection.execute(text("SELECT 1"))
            database = "ok"
        except (SQLAlchemyError, RuntimeError, ValueError):
            database = "down"
    body = {
        "status": "ok" if database == "ok" else "down",
        "version": get_settings().app_version,
        "contract_version": CONTRACT_VERSION,
        "checks": {"database": database, "canonical": "unknown", "llm": "disabled"},
    }
    return JSONResponse(body, status_code=200 if database == "ok" else 503)
