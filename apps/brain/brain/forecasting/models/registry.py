"""Extensible registry of forecasting model families (D-20, D-32).

New model families register here with their `ForecastModelSpec` and factory callable so backtest,
trainer, and forecaster code never hard-codes model constructors.
"""

from __future__ import annotations

from collections.abc import Callable, Sequence
from dataclasses import dataclass
from typing import Any

from brain.db.contracts_jsonb import FEATURE_SET_VERSION

from brain.forecasting.errors import UnknownModelFamilyError
from brain.forecasting.models.base import ForecastModelSpec, SeriesForecastModel
from brain.forecasting.models.lightgbm import LightGBMForecastModel
from brain.forecasting.models.seasonal_naive import SeasonalNaiveModel
from brain.forecasting.types import ModelFamily

ModelFactory = Callable[..., SeriesForecastModel]


@dataclass(frozen=True, slots=True)
class ModelFamilyEntry:
    spec: ForecastModelSpec
    factory: ModelFactory


class ModelFamilyRegistry:
    """In-memory factory registry mapping model family names to specs and constructors."""

    def __init__(self) -> None:
        self._entries: dict[str, ModelFamilyEntry] = {}

    def register(self, spec: ForecastModelSpec, factory: ModelFactory) -> None:
        self._entries[spec.family] = ModelFamilyEntry(spec=spec, factory=factory)

    def has_family(self, family: str) -> bool:
        return family in self._entries

    def supported_families(self) -> tuple[ModelFamily, ...]:
        return tuple(entry.spec.family for entry in self._entries.values())

    def get_spec(self, family: str) -> ForecastModelSpec:
        entry = self._entries.get(family)
        if entry is None:
            raise UnknownModelFamilyError(f"forecasting model family is not registered: {family!r}")
        return entry.spec

    def create(self, family: str, **kwargs: Any) -> SeriesForecastModel:
        entry = self._entries.get(family)
        if entry is None:
            raise UnknownModelFamilyError(f"forecasting model family is not registered: {family!r}")
        return entry.factory(**kwargs)

    def validate_candidates(self, candidates: Sequence[str]) -> tuple[ModelFamily, ...]:
        validated: list[ModelFamily] = []
        for name in candidates:
            spec = self.get_spec(name)
            if spec.family not in validated:
                validated.append(spec.family)
        return tuple(validated)


def build_default_registry() -> ModelFamilyRegistry:
    """Return a registry populated with all currently implemented model families."""
    registry = ModelFamilyRegistry()
    registry.register(
        ForecastModelSpec(
            family="seasonal_naive",
            requires_features=False,
            requires_artifact=False,
            supported_artifact_formats=(),
            default_feature_set_version=None,
        ),
        SeasonalNaiveModel,
    )
    registry.register(
        ForecastModelSpec(
            family="lightgbm",
            requires_features=True,
            requires_artifact=True,
            supported_artifact_formats=("lightgbm_txt",),
            default_feature_set_version=FEATURE_SET_VERSION,
        ),
        LightGBMForecastModel,
    )
    return registry


DEFAULT_MODEL_REGISTRY = build_default_registry()
