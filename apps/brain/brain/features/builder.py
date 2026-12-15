"""Pure, deterministic feature construction for ``feat.feature_daily``.

No database, HTTP, clock, random state, or pandas dependency belongs here. The same
builder is used by incremental, nightly, backfill, training and inference paths.
"""

from __future__ import annotations

from collections import defaultdict
from collections.abc import Mapping, Sequence, Set
from dataclasses import dataclass
from datetime import date, datetime, timedelta
from decimal import ROUND_HALF_UP, Decimal, InvalidOperation
from typing import Literal
from uuid import UUID

from brain.ports import CalendarFlags, DailyObservation, SeriesKey

FEATURE_SET_VERSION = 1
COMPUTE_MODES = ("incremental", "nightly_full", "backfill")
FEATURE_COLUMNS = (
    "tenant_id",
    "branch_id",
    "product_id",
    "feature_date",
    "feature_set_version",
    "y_units",
    "y_status",
    "is_outlier",
    "history_days",
    "n_obs_7",
    "n_obs_28",
    "lag_1",
    "lag_7",
    "lag_14",
    "lag_28",
    "roll_mean_7",
    "roll_mean_14",
    "roll_mean_28",
    "roll_std_7",
    "roll_std_28",
    "dow",
    "month",
    "day_of_month",
    "week_of_year",
    "is_holiday",
    "is_ramadan",
    "is_flu_season",
    "is_promotion",
    "computed_at",
    "compute_mode",
    "inputs_max_updated_at",
)
MODEL_INPUT_COLUMNS = (
    "lag_1",
    "lag_7",
    "lag_14",
    "lag_28",
    "roll_mean_7",
    "roll_mean_14",
    "roll_mean_28",
    "roll_std_7",
    "roll_std_28",
    "n_obs_7",
    "n_obs_28",
    "history_days",
    "dow",
    "month",
    "day_of_month",
    "week_of_year",
    "is_holiday",
    "is_ramadan",
    "is_flu_season",
    "is_promotion",
)
LABEL_COLUMNS = ("y_units", "y_status", "is_outlier")
assert set(MODEL_INPUT_COLUMNS).isdisjoint(LABEL_COLUMNS)


@dataclass(frozen=True, slots=True)
class FeatureBuildSettings:
    feature_set_version: int = FEATURE_SET_VERSION
    min_obs_7: int = 5
    min_obs_14: int = 10
    min_obs_28: int = 21

    def __post_init__(self) -> None:
        if not 1 <= self.feature_set_version <= 32767:
            raise ValueError("feature_set_version must fit a positive SMALLINT")
        if not (
            1 <= self.min_obs_7 <= 7 and 1 <= self.min_obs_14 <= 14 and 1 <= self.min_obs_28 <= 28
        ):
            raise ValueError("rolling observation thresholds must fit their windows")


def _decimal(value: Decimal | int | float | str | None) -> Decimal | None:
    if value is None:
        return None
    try:
        result = value if isinstance(value, Decimal) else Decimal(str(value))
    except (InvalidOperation, ValueError) as exc:
        raise ValueError(f"invalid sales quantity: {value!r}") from exc
    if not result.is_finite():
        raise ValueError("sales quantities must be finite")
    return max(result, Decimal("0"))


def _quantize(value: Decimal | None, places: str) -> Decimal | None:
    return None if value is None else value.quantize(Decimal(places), rounding=ROUND_HALF_UP)


class DailyFeatureBuilder:
    """Build the contract-defined wide feature row for each requested series (branch, product) and date.

    A series never reads another branch's days: history is grouped by ``SeriesKey`` (D-56).
    """

    def __init__(self, settings: FeatureBuildSettings | None = None) -> None:
        self.settings = settings or FeatureBuildSettings()
        self.feature_set_version = self.settings.feature_set_version

    def build(
        self,
        history: Sequence[DailyObservation],
        calendar: Mapping[date, CalendarFlags],
        series: Sequence[SeriesKey],
        dates: Sequence[date],
        *,
        tenant_id: UUID,
        business_today: date,
        computed_at: datetime,
        compute_mode: Literal["incremental", "nightly_full", "backfill"],
        outlier_keys: Set[tuple[SeriesKey, date]] | None = None,
        history_days_by_key: Mapping[tuple[SeriesKey, date], int] | None = None,
    ) -> list[dict[str, object]]:
        """Build rows. ``outlier_keys`` is an explicit upstream mark; no undocumented threshold is invented."""
        if computed_at.tzinfo is None or computed_at.utcoffset() is None:
            raise ValueError("computed_at must be timezone-aware")
        if compute_mode not in COMPUTE_MODES:
            raise ValueError(f"unsupported compute_mode: {compute_mode}")
        keys = tuple(dict.fromkeys(SeriesKey(*key) for key in series))
        target_dates = tuple(sorted(set(dates)))
        if not keys or not target_dates:
            return []

        wanted = set(keys)
        by_series: dict[SeriesKey, dict[date, DailyObservation]] = defaultdict(dict)
        for item in history:
            key = SeriesKey(item.branch_id, item.product_id)
            if key not in wanted:
                continue
            if item.business_date in by_series[key]:
                raise ValueError(
                    f"duplicate observation for {item.branch_id}/{item.product_id}/{item.business_date}"
                )
            by_series[key][item.business_date] = item

        marked_outliers = outlier_keys or set()
        rows: list[dict[str, object]] = []
        for key in keys:
            observations = by_series[key]
            for feature_date in target_dates:
                prior = [
                    observations.get(feature_date - timedelta(days=offset))
                    for offset in range(1, 29)
                ]
                complete_values: dict[int, Decimal] = {}
                for offset, observation in enumerate(prior, start=1):
                    if observation is not None and observation.status in (
                        "observed",
                        "zero_filled",
                    ):
                        value = _decimal(observation.y_units)
                        if value is None:
                            raise ValueError("complete observations must have y_units")
                        complete_values[offset] = value

                def lag(
                    offset: int,
                    _observations=observations,
                    _feature_date=feature_date,
                ) -> Decimal | None:
                    observation = _observations.get(_feature_date - timedelta(days=offset))

                    if observation is None or observation.status not in ("observed", "zero_filled"):
                        return None

                    y_units: Decimal | None = observation.y_units
                    return y_units

                values_7 = [complete_values[d] for d in range(1, 8) if d in complete_values]
                values_14 = [complete_values[d] for d in range(1, 15) if d in complete_values]
                values_28 = [complete_values[d] for d in range(1, 29) if d in complete_values]
                n_obs_7, n_obs_28 = len(values_7), len(values_28)

                def mean(values: list[Decimal], minimum: int) -> Decimal | None:
                    if len(values) < minimum:
                        return None
                    return _quantize(sum(values, Decimal("0")) / Decimal(len(values)), "0.0001")

                def sample_std(values: list[Decimal], minimum: int) -> Decimal | None:
                    count = len(values)
                    if count < max(2, minimum):
                        return None
                    total = sum(values, Decimal("0"))
                    squares = sum((value * value for value in values), Decimal("0"))
                    centered_sum = squares - (total * total / Decimal(count))
                    variance = max(centered_sum, Decimal("0")) / Decimal(count - 1)
                    return _quantize(variance.sqrt(), "0.0001")

                label = observations.get(feature_date)
                if feature_date > business_today:
                    y_status, y_units = "future", None
                elif feature_date == business_today:
                    y_status, y_units = "open", None
                elif label is None or label.status in ("missing", "open", "future"):
                    y_status, y_units = "missing", None
                elif label.status == "zero_filled":
                    y_status, y_units = "zero_filled", Decimal("0.000")
                elif label.status == "observed":
                    y_status, y_units = "observed", _quantize(_decimal(label.y_units), "0.001")
                    if y_units is None:
                        raise ValueError("observed label must have y_units")
                else:
                    raise ValueError(f"unknown observation status: {label.status}")

                history_days = (history_days_by_key or {}).get(
                    (key, feature_date),
                    sum(
                        1
                        for day, obs in observations.items()
                        if day < feature_date and obs.status in ("observed", "zero_filled")
                    ),
                )
                input_timestamps = [
                    obs.updated_at
                    for offset, obs in enumerate(prior, start=1)
                    if obs is not None
                    and obs.status in ("observed", "zero_filled")
                    and obs.updated_at is not None
                ]
                if any(
                    timestamp.tzinfo is None or timestamp.utcoffset() is None
                    for timestamp in input_timestamps
                ):
                    raise ValueError("observation updated_at must be timezone-aware")
                if history_days < 0:
                    raise ValueError("history_days must be non-negative")
                flags = calendar.get(feature_date)
                rows.append(
                    {
                        "tenant_id": tenant_id,
                        "branch_id": key.branch_id,
                        "product_id": key.product_id,
                        "feature_date": feature_date,
                        "feature_set_version": self.feature_set_version,
                        "y_units": y_units,
                        "y_status": y_status,
                        "is_outlier": (key, feature_date) in marked_outliers,
                        "history_days": history_days,
                        "n_obs_7": n_obs_7,
                        "n_obs_28": n_obs_28,
                        "lag_1": lag(1),
                        "lag_7": lag(7),
                        "lag_14": lag(14),
                        "lag_28": lag(28),
                        "roll_mean_7": mean(values_7, self.settings.min_obs_7),
                        "roll_mean_14": mean(values_14, self.settings.min_obs_14),
                        "roll_mean_28": mean(values_28, self.settings.min_obs_28),
                        "roll_std_7": sample_std(values_7, self.settings.min_obs_7),
                        "roll_std_28": sample_std(values_28, self.settings.min_obs_28),
                        "dow": feature_date.weekday(),
                        "month": feature_date.month,
                        "day_of_month": feature_date.day,
                        "week_of_year": feature_date.isocalendar().week,
                        "is_holiday": flags.is_holiday if flags else False,
                        "is_ramadan": flags.is_ramadan if flags else False,
                        "is_flu_season": flags.is_flu_season if flags else False,
                        "is_promotion": None,
                        "computed_at": computed_at,
                        "compute_mode": compute_mode,
                        "inputs_max_updated_at": max(input_timestamps)
                        if input_timestamps
                        else None,
                    }
                )
        return rows
