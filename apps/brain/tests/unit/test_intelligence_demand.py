"""Demand over the lead time from a stored forecast (risk and reorder-rule step)."""

from datetime import date
from decimal import Decimal
from uuid import uuid4

from brain.intelligence.step import LatestForecast, demand_over


def forecast(values, upper=None):
    return LatestForecast(
        uuid4(),
        date(2026, 12, 14),
        "high",
        tuple(Decimal(v) for v in values),
        tuple(Decimal(v) for v in (upper or values)),
    )


def test_mean_and_total_over_the_first_lead_time_days():
    per_day, total, high = demand_over(
        forecast(["10", "20", "30", "100"], ["12", "24", "36", "120"]), 3
    )
    assert (per_day, total, high) == (Decimal("20"), Decimal("60"), Decimal("72"))


def test_lead_time_beyond_the_horizon_extends_the_mean():
    per_day, total, _ = demand_over(forecast(["4", "6"]), 10)
    assert (per_day, total) == (Decimal("5"), Decimal("50"))
