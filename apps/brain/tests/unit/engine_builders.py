"""Small builders for engine inputs (pure tests, no DB, no network). Amoxicillin numbers from the fixtures."""

from __future__ import annotations

from datetime import UTC, date, datetime
from decimal import Decimal
from typing import Any
from uuid import UUID

from brain.ports import AnomalyFinding, BranchStock, RiskInputs

PRODUCT = UUID("b3f1c2a0-4e51-4a2e-9d3e-000000000001")
OTHER_PRODUCT = UUID("b3f1c2a0-4e51-4a2e-9d3e-000000000002")
BRANCH = UUID("d0000000-0000-4000-8000-0000000000b1")
OTHER_BRANCH = UUID("d0000000-0000-4000-8000-0000000000b2")
FORECAST = UUID("a1000000-0000-4000-8000-000000000001")
ANOMALY = UUID("a2000000-0000-4000-8000-000000000001")
AS_OF = datetime(2026, 12, 6, 10, 0, tzinfo=UTC)


def stock(
    available: str = "40",
    reorder_point: str | None = "60",
    branch: UUID = BRANCH,
    product: UUID = PRODUCT,
) -> BranchStock:
    return BranchStock(
        branch_id=branch,
        product_id=product,
        available=Decimal(available),
        current_reorder_point=None if reorder_point is None else Decimal(reorder_point),
        as_of=AS_OF,
    )


def anomaly(severity: str = "high") -> AnomalyFinding:
    return AnomalyFinding(
        branch_id=BRANCH,
        product_id=PRODUCT,
        observation_date=date(2026, 12, 5),
        anomaly_type="demand_spike",
        detection_method="zscore",
        expected_value=Decimal("24"),
        observed_value=Decimal("120"),
        zscore=Decimal("5.1"),
        score=Decimal("0.95"),
        severity=severity,  # type: ignore[arg-type]
        reasons=[],
    )


def risk_inputs(**overrides: Any) -> RiskInputs:
    values: dict[str, Any] = {
        "product_id": PRODUCT,
        "branch_id": BRANCH,
        "supplier_id": None,
        "stock": stock(),
        "lead_time_days": 5,
        "lead_time_source": "configured",
        "forecast_id": FORECAST,
        "forecast_confidence": "high",
        "demand_per_day": Decimal("24"),
        "demand_over_lead_time": Decimal("120"),
        "demand_over_lead_time_upper": Decimal("150"),
        "worst_open_anomaly": None,
        "anomaly_event_id": None,
        "data_stale": False,
    }
    values.update(overrides)
    return RiskInputs(**values)
