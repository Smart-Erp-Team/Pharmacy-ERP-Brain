"""Idempotently provision the MedCare development tenant in brain_db (N-01, D-46, D-51).

Runs inside the Brain runtime image (with ``/app/brain_db/python`` on ``PYTHONPATH``) using
the non-superuser migration owner (``BRAIN_DB_MIGRATION_URL``). ``FORCE ROW LEVEL SECURITY``
still binds the owner, so every statement runs inside a single transaction with transaction-local
``app.tenant_id``, ``app.actor_id``, and ``app.trace_id`` set.

Safe to re-run on every ``docker compose up``:
- If the tenant is already ``active`` (or ``suspended``), exits 0 without modifying any rows.
- If missing or still in ``provisioning``, validates all 5 strict ``RULE_SET_MODELS`` from
  ``brain.db.contracts_jsonb``, ensures credentials and active rule configs exist, and activates.
"""

from __future__ import annotations

import hashlib
import json
import os
import sys
from uuid import UUID, uuid4

from sqlalchemy import create_engine, text

from brain.db.contracts_jsonb import RULE_SET_MODELS

DEFAULT_TENANT_ID = "11111111-1111-4111-8111-111111111101"
DEFAULT_TENANT_LABEL = "MedCare Pharmacy"
DEFAULT_CREDENTIAL_REF = "canonical/medcare-dev"
DEFAULT_ACTOR = "ops:docker-dev"
DEFAULT_TIMEZONE = "Africa/Cairo"


def _build_rule_sets(timezone: str) -> list[tuple[str, str, dict[str, object]]]:
    raw_sets: list[tuple[str, str, dict[str, object]]] = [
        (
            "platform",
            "platform-config@1.0.0",
            {
                "business_timezone": timezone,
                "inventory_freshness_seconds": 900,
                "supplier_freshness_seconds": 86400,
                "product_freshness_seconds": 86400,
                "reconcile_lookback_days": 7,
                "feature_overlap_minutes": 5,
                "sales_poll_interval_seconds": 300,
                "poll_overlap_seconds": 120,
                "poll_history_start_date": "2024-01-01",
                "intel_window_minutes": 60,
                "end_of_day_run_local_time": "02:00",
                "inventory_source": "none",
                "default_lead_time_days": 3,
            },
        ),
        (
            "anomaly",
            "anomaly-rules@1.0.0",
            {
                "zscore_threshold": 4,
                "severity_high_score": 0.9,
                "severity_medium_score": 0.7,
                "min_history_days": 28,
                "isolation_forest_enabled": False,
            },
        ),
        (
            "risk",
            "risk-rules@1.0.0",
            {
                "margin_days": 2,
                "bound_policy": "median",
                "upgrade_on_high_anomaly": True,
                "confidence_by_forecast": {"low": 0.4, "medium": 0.7, "high": 0.9},
            },
        ),
        (
            "recommendation",
            "recommendation-rules@1.0.0",
            {
                "safety_stock_days": 1,
                "recommendation_ttl_hours": 24,
                "quantity_rounding": "ceil",
                "suppress_if_open_po": False,
                "service_level_z": 1.65,
                "review_period_days": 0,
                "order_cycle_days": 7,
                "min_change_ratio": 0.10,
            },
        ),
        (
            "forecast",
            "forecast-rules@1.0.0",
            {
                "min_history_weeks_per_sku": 8,
                "backtest_weeks": 4,
                "candidates": ["seasonal_naive", "lightgbm"],
                "must_beat_baseline_margin": 0.05,
                "interval_method": "quantile",
                "interval_coverage": 0.8,
                "max_gap_days_ffill": 3,
                "horizon_days": 14,
                "degradation_wape_factor": 1.5,
            },
        ),
    ]
    validated: list[tuple[str, str, dict[str, object]]] = []
    for rule_set, version_label, params in raw_sets:
        model = RULE_SET_MODELS[rule_set].model_validate(params)
        validated.append((rule_set, version_label, model.model_dump(mode="json")))
    return validated


def main() -> int:
    db_url = os.environ.get("BRAIN_DB_MIGRATION_URL")
    if not db_url:
        print("ERROR: BRAIN_DB_MIGRATION_URL is not set", file=sys.stderr)
        return 1

    tenant_id = UUID(os.environ.get("BRAIN_DEV_TENANT_ID", DEFAULT_TENANT_ID))
    display_label = os.environ.get("BRAIN_DEV_TENANT_LABEL", DEFAULT_TENANT_LABEL)
    credential_ref = os.environ.get("BRAIN_DEV_CREDENTIAL_REF", DEFAULT_CREDENTIAL_REF)
    credential_sha256 = hashlib.sha256(credential_ref.encode("utf-8")).hexdigest()
    actor = os.environ.get("BRAIN_DEV_PROVISIONED_BY", DEFAULT_ACTOR)
    timezone = os.environ.get("BRAIN_DEV_TIMEZONE", DEFAULT_TIMEZONE)
    trace_id = uuid4().hex

    rule_sets = _build_rule_sets(timezone)

    engine = create_engine(db_url, pool_pre_ping=True)
    try:
        with engine.begin() as conn:
            conn.execute(
                text(
                    "SELECT set_config('app.tenant_id', :tenant, true), "
                    "       set_config('app.actor_id', :actor, true), "
                    "       set_config('app.trace_id', :trace, true)"
                ),
                {"tenant": str(tenant_id), "actor": actor, "trace": trace_id},
            )

            existing = conn.execute(
                text(
                    "SELECT status, credential_validated_at "
                    "FROM ingest.tenant_registry "
                    "WHERE tenant_id = :t"
                ),
                {"t": tenant_id},
            ).fetchone()

            if existing is not None:
                status, validated_at = existing[0], existing[1]
                if status == "active":
                    print(f"tenant {tenant_id} ({display_label}) already active; skipping")
                    return 0
                if status == "suspended":
                    print(f"tenant {tenant_id} ({display_label}) is suspended; skipping")
                    return 0
            else:
                conn.execute(
                    text(
                        "INSERT INTO ingest.tenant_registry "
                        "(tenant_id, display_label, status, provisioned_by) "
                        "VALUES (:t, :label, 'provisioning', :actor)"
                    ),
                    {"t": tenant_id, "label": display_label, "actor": actor},
                )
                validated_at = None

            if validated_at is None:
                conn.execute(
                    text(
                        "UPDATE ingest.tenant_registry "
                        "SET credential_ref = :ref, "
                        "    credential_sha256 = :sha, "
                        "    credential_validated_at = now() "
                        "WHERE tenant_id = :t"
                    ),
                    {"t": tenant_id, "ref": credential_ref, "sha": credential_sha256},
                )

            for rule_set, version_label, params in rule_sets:
                has_active = conn.execute(
                    text(
                        "SELECT 1 FROM intel.rule_config "
                        "WHERE tenant_id = :t AND rule_set = :rs AND is_active = true "
                        "LIMIT 1"
                    ),
                    {"t": tenant_id, "rs": rule_set},
                ).fetchone()
                if has_active is not None:
                    continue

                next_version = conn.execute(
                    text(
                        "SELECT COALESCE(MAX(version), 0) + 1 FROM intel.rule_config "
                        "WHERE tenant_id = :t AND rule_set = :rs"
                    ),
                    {"t": tenant_id, "rs": rule_set},
                ).scalar_one()
                label = version_label if next_version == 1 else f"{rule_set}-config@v{next_version}"
                conn.execute(
                    text(
                        "INSERT INTO intel.rule_config "
                        "(tenant_id, rule_set, version, version_label, params, is_active, created_by) "
                        "VALUES (:t, :rs, :v, :label, CAST(:params AS jsonb), true, :actor)"
                    ),
                    {
                        "t": tenant_id,
                        "rs": rule_set,
                        "v": next_version,
                        "label": label,
                        "params": json.dumps(params),
                        "actor": actor,
                    },
                )

            conn.execute(
                text("UPDATE ingest.tenant_registry SET status = 'active' WHERE tenant_id = :t"),
                {"t": tenant_id},
            )
    finally:
        engine.dispose()

    print(f"provisioned and activated dev tenant {tenant_id} ({display_label})")
    return 0


if __name__ == "__main__":
    sys.exit(main())
