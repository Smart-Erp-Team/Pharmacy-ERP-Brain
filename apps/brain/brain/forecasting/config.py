"""Validated forecasting configuration derived from `intel.rule_config(rule_set='forecast')`.

All business thresholds come from `ForecastRuleParams` (OD-16); no silent fallback defaults are
invented for invalid `rule_config` payloads.
"""

from __future__ import annotations

from collections.abc import Mapping
from dataclasses import dataclass, field
from decimal import Decimal

from brain.db.contracts_jsonb import ForecastRuleParams, TrainingConfigSnapshot
from pydantic import ValidationError

from brain.ports import ConfigInvalid

SUPPORTED_MODEL_FAMILIES: frozenset[str] = frozenset({"seasonal_naive", "lightgbm"})
_PARAMS_INVALID = "FORECAST_PARAMS_INVALID"


def parse_forecast_params(params: object) -> ForecastRuleParams:
    """Validate active `forecast` rule_config params. Invalid config raises ConfigInvalid."""
    if isinstance(params, ForecastRuleParams):
        parsed = params
    elif isinstance(params, Mapping):
        try:
            parsed = ForecastRuleParams.model_validate(dict(params))
        except ValidationError as exc:
            raise ConfigInvalid(
                f"forecast rule_config params are invalid: {exc.error_count()} error(s)",
                detail_code=_PARAMS_INVALID,
            ) from exc
    else:
        raise TypeError(
            "forecast params must be ForecastRuleParams or a mapping parsed from rule_config"
        )

    if not parsed.candidates:
        raise ConfigInvalid(
            "forecast candidates list must not be empty",
            detail_code=_PARAMS_INVALID,
        )
    unknown = sorted(set(parsed.candidates) - SUPPORTED_MODEL_FAMILIES)
    if unknown:
        raise ConfigInvalid(
            f"unsupported forecast candidate families (D-20/D-32): {', '.join(unknown)}",
            detail_code=_PARAMS_INVALID,
        )
    return parsed


@dataclass(frozen=True, slots=True)
class ForecastingConfig:
    """Runtime forecasting configuration wrapping validated `ForecastRuleParams`."""

    rules: ForecastRuleParams = field(default_factory=ForecastRuleParams)
    # OQ-8: optional product-specific LightGBM disabled by default; requires >= 180 complete days.
    enable_product_specific: bool = False
    min_product_specific_days: int = 180
    # OQ-7: mature product at a newly opened branch uses shared LightGBM when >= 7 days, else naive.
    new_branch_min_history_days: int = 7
    # OQ-4: keep clamped y_units = 0 days in training/WAPE by default.
    exclude_outliers_from_training: bool = False
    # Weekly seasonal period for pharmacy demand.
    seasonal_period_days: int = 7
    # Minimum backtest residuals required before emitting empirical residual intervals (OQ-2 Option B).
    min_residual_samples: int = 4
    # Qualitative confidence thresholds (low / medium / high).
    high_confidence_max_wape: Decimal = Decimal("0.15")
    high_confidence_min_history_days: int = 84
    medium_confidence_max_wape: Decimal = Decimal("0.35")

    def __post_init__(self) -> None:
        parse_forecast_params(self.rules)
        if self.min_product_specific_days < self.min_history_days:
            raise ConfigInvalid(
                "min_product_specific_days must be >= min_history_weeks_per_sku * 7",
                detail_code=_PARAMS_INVALID,
            )
        if not 1 <= self.new_branch_min_history_days <= self.min_history_days:
            raise ConfigInvalid(
                "new_branch_min_history_days must be between 1 and min_history_days",
                detail_code=_PARAMS_INVALID,
            )
        if self.seasonal_period_days < 1:
            raise ConfigInvalid(
                "seasonal_period_days must be >= 1",
                detail_code=_PARAMS_INVALID,
            )
        if self.min_residual_samples < 1:
            raise ConfigInvalid(
                "min_residual_samples must be >= 1",
                detail_code=_PARAMS_INVALID,
            )
        if self.high_confidence_max_wape < 0 or (
            self.medium_confidence_max_wape < self.high_confidence_max_wape
        ):
            raise ConfigInvalid(
                "confidence WAPE thresholds must satisfy 0 <= high <= medium",
                detail_code=_PARAMS_INVALID,
            )

    @classmethod
    def from_rule_params(
        cls,
        params: object,
        *,
        enable_product_specific: bool = False,
        min_product_specific_days: int = 180,
        new_branch_min_history_days: int = 7,
        exclude_outliers_from_training: bool = False,
    ) -> ForecastingConfig:
        """Build a validated ForecastingConfig from `intel.rule_config.params`."""
        return cls(
            rules=parse_forecast_params(params),
            enable_product_specific=enable_product_specific,
            min_product_specific_days=min_product_specific_days,
            new_branch_min_history_days=new_branch_min_history_days,
            exclude_outliers_from_training=exclude_outliers_from_training,
        )

    @property
    def min_history_days(self) -> int:
        return self.rules.min_history_weeks_per_sku * 7

    @property
    def horizon_days(self) -> int:
        return self.rules.horizon_days

    @property
    def backtest_weeks(self) -> int:
        return self.rules.backtest_weeks

    @property
    def must_beat_baseline_margin(self) -> Decimal:
        return Decimal(str(self.rules.must_beat_baseline_margin))

    @property
    def interval_method(self) -> str:
        return self.rules.interval_method

    @property
    def interval_coverage(self) -> float:
        return self.rules.interval_coverage

    @property
    def degradation_wape_factor(self) -> Decimal:
        return Decimal(str(self.rules.degradation_wape_factor))


def build_training_config_snapshot(config: ForecastingConfig) -> TrainingConfigSnapshot:
    """Create the immutable JSONB snapshot stored in `intel.training_run.config_snapshot`."""
    return TrainingConfigSnapshot(
        candidates=list(config.rules.candidates),
        backtest_weeks=config.rules.backtest_weeks,
        min_history_weeks_per_sku=config.rules.min_history_weeks_per_sku,
        must_beat_baseline_margin=config.rules.must_beat_baseline_margin,
        extra={
            "horizon_days": config.rules.horizon_days,
            "interval_method": config.rules.interval_method,
            "interval_coverage": config.rules.interval_coverage,
            "enable_product_specific": config.enable_product_specific,
            "min_product_specific_days": config.min_product_specific_days,
            "new_branch_min_history_days": config.new_branch_min_history_days,
            "exclude_outliers_from_training": config.exclude_outliers_from_training,
        },
    )
