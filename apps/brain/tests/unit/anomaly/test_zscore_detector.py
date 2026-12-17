"""Z-score anomaly detector (BB-12, D-40): spikes and drops per branch and product, history of complete days only."""

from __future__ import annotations

from datetime import date, timedelta
from decimal import Decimal
from uuid import UUID

import pytest
from brain.db.contracts_jsonb import AnomalyRuleParams

from brain.anomaly.detector import ZScoreAnomalyDetector, score_for, severity_for
from brain.ports import AnomalyInput, DailyObservation

BRANCH = UUID("0c000000-0000-4000-8000-000000000001")
PRODUCT = UUID("0e000000-0000-4000-8000-000000000001")
DAY = date(2026, 12, 16)
PATTERN = [
    8,
    12,
    10,
    9,
    11,
    10,
    10,
]  # mean 10, sample std ~1.29 -> spread uses the noise floor sqrt(10)


def history(
    days: int = 28, status: str = "observed", values: list[int] = PATTERN
) -> list[DailyObservation]:
    return [
        DailyObservation(
            BRANCH,
            PRODUCT,
            DAY - timedelta(days=i + 1),
            Decimal(values[i % len(values)]) if status in ("observed", "zero_filled") else None,
            status,
        )  # type: ignore[arg-type]
        for i in range(days)
    ]


def item(
    observed: str, hist: list[DailyObservation] | None = None, expected: str | None = None
) -> AnomalyInput:
    return AnomalyInput(
        BRANCH,
        PRODUCT,
        DAY,
        Decimal(observed),
        hist if hist is not None else history(),
        Decimal(expected) if expected else None,
        None,
    )


DETECT = ZScoreAnomalyDetector().detect
P = AnomalyRuleParams()


def test_a_spike_is_found_with_its_score_and_severity() -> None:
    [finding] = DETECT(item("40"), P, "closed_day")  # z = (40 - 10) / sqrt(10) = 9.49
    assert (finding.anomaly_type, finding.detection_method) == ("demand_spike", "zscore")
    assert finding.zscore == Decimal("9.4868") and finding.expected_value == Decimal("10.000")
    assert finding.score == score_for(9.4868, 4) and finding.severity == "high"
    assert finding.reasons[0]["code"] == "zscore_gt_threshold"
    assert finding.reasons[1]["code"] == "expected_from_history"


def test_small_moves_are_not_anomalies() -> None:
    assert DETECT(item("20"), P, "closed_day") == []  # z = 3.16 < 4


def test_a_drop_counts_only_on_a_closed_day() -> None:
    quiet = history(values=[30, 32, 28, 30])
    [drop] = DETECT(item("0", quiet), P, "closed_day")  # z = -30 / sqrt(30) = -5.48
    assert drop.anomaly_type == "demand_drop" and drop.severity == "medium"
    assert (
        DETECT(item("0", quiet), P, "intraday") == []
    )  # an open day always looks like a drop (D-40)


def test_the_forecast_is_the_expectation_when_there_is_one() -> None:
    assert DETECT(item("40", expected="38"), P, "closed_day") == []
    [finding] = DETECT(item("60", expected="38"), P, "intraday")
    assert finding.reasons[1] == {"code": "expected_from_forecast", "value": 38.0}
    assert finding.reasons[-1] == {"code": "day_still_open"}


def test_missing_and_open_days_are_never_zeros() -> None:
    short = history(days=20) + history(days=30, status="missing")
    assert DETECT(item("40", short), P, "closed_day") == []  # 20 complete days < 28
    with_zeros = history(days=20) + history(days=10, status="zero_filled", values=[0])
    assert DETECT(item("40", with_zeros), P, "closed_day")  # true zeros do count


def test_a_constant_seller_is_not_flagged_for_a_small_change() -> None:
    assert DETECT(item("5", history(values=[3])), P, "closed_day") == []


@pytest.mark.parametrize(("z", "severity"), [(4.0, "low"), (4.9, "medium"), (9.3, "high")])
def test_severity_bands(z: float, severity: str) -> None:
    assert severity_for(score_for(z, 4), P) == severity
