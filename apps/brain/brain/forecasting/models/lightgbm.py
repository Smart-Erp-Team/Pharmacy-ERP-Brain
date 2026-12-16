"""Global/product LightGBM demand forecasting model (D-20, D-31, D-33, OQ-1, OQ-2B, OQ-8).

Design invariants:
* Trains strictly on the 20 ordered `MODEL_INPUT_COLUMNS` (`FEATURE_SET_VERSION = 1`).
  Label columns (`y_units`, `y_status`, `is_outlier`) are physically excluded.
* Uses deterministic CPU settings (`random_state=42`, `deterministic=True`, `force_col_wise=True`,
  `num_threads=1`) so identical training rows produce bit-for-bit identical models.
* Multi-horizon inference uses recursive 1-step forecasting via `DailyFeatureBuilder` (OQ-1).
* Uncertainty bounds use backtest residual statistics (`interval_method='backtest_residual'`, OQ-2B).
* Artifacts serialize strictly to LightGBM native text (`artifact_format='lightgbm_txt'`, D-33/OD-13).
  Never uses pickle or joblib.
"""

from __future__ import annotations

import hmac
import os
from collections.abc import Mapping, Sequence
from dataclasses import dataclass
from datetime import date
from decimal import Decimal
from pathlib import Path
from typing import Any, Literal
from uuid import UUID, uuid4

import lightgbm as lgb
import numpy as np
from brain.db.contracts_jsonb import FEATURE_SET_VERSION, MODEL_INPUT_COLUMNS, FeatureVector

from brain.forecasting.artifacts import (
    ArtifactStore,
    StoredArtifact,
    compute_bytes_sha256,
    validate_sha256_hex,
)
from brain.forecasting.errors import (
    ArtifactIntegrityError,
    ArtifactNotFoundError,
    InsufficientHistoryError,
)
from brain.forecasting.metrics import build_forecast_point
from brain.forecasting.models.base import feature_row_to_model_inputs, predict_recursive_1step
from brain.forecasting.types import IntervalMethod, ResidualQuantiles, SeriesInferenceContext
from brain.ports import ForecastPoint

_FEATURE_NAMES: tuple[str, ...] = tuple(MODEL_INPUT_COLUMNS)
_MIN_TRAIN_ROWS = 2


@dataclass(frozen=True, slots=True)
class LightGBMHyperparameters:
    """Deterministic CPU hyperparameters for LightGBM point forecasting."""

    objective: str = "regression"
    learning_rate: float = 0.05
    num_leaves: int = 31
    min_data_in_leaf: int = 10
    feature_fraction: float = 0.9
    bagging_fraction: float = 0.9
    bagging_freq: int = 1
    num_boost_round: int = 120
    max_bin: int = 255
    random_state: int = 42
    num_threads: int = 1

    def __post_init__(self) -> None:
        if self.learning_rate <= 0:
            raise ValueError("learning_rate must be > 0")
        if self.num_leaves < 2:
            raise ValueError("num_leaves must be >= 2")
        if self.min_data_in_leaf < 1:
            raise ValueError("min_data_in_leaf must be >= 1")
        if not 0 < self.feature_fraction <= 1:
            raise ValueError("feature_fraction must be in (0, 1]")
        if not 0 < self.bagging_fraction <= 1:
            raise ValueError("bagging_fraction must be in (0, 1]")
        if self.num_boost_round < 1:
            raise ValueError("num_boost_round must be >= 1")
        if self.num_threads < 1:
            raise ValueError("num_threads must be >= 1")

    def to_lgb_params(self, *, n_samples: int) -> dict[str, Any]:
        """Build LightGBM training parameter dict with strict determinism enabled."""
        effective_min_leaf = min(self.min_data_in_leaf, max(1, n_samples // 4))
        return {
            "objective": self.objective,
            "metric": "l1",
            "learning_rate": self.learning_rate,
            "num_leaves": self.num_leaves,
            "min_data_in_leaf": effective_min_leaf,
            "feature_fraction": self.feature_fraction,
            "bagging_fraction": self.bagging_fraction,
            "bagging_freq": self.bagging_freq,
            "max_bin": self.max_bin,
            "seed": self.random_state,
            "feature_fraction_seed": self.random_state,
            "bagging_seed": self.random_state,
            "data_random_seed": self.random_state,
            "deterministic": True,
            "force_col_wise": True,
            "num_threads": self.num_threads,
            "verbose": -1,
        }

    def to_dict(self) -> dict[str, Any]:
        """Serialize hyperparameters for `intel.model_registry.hyperparameters` JSONB."""
        return {
            "objective": self.objective,
            "learning_rate": self.learning_rate,
            "num_leaves": self.num_leaves,
            "min_data_in_leaf": self.min_data_in_leaf,
            "feature_fraction": self.feature_fraction,
            "bagging_fraction": self.bagging_fraction,
            "bagging_freq": self.bagging_freq,
            "num_boost_round": self.num_boost_round,
            "max_bin": self.max_bin,
            "random_state": self.random_state,
            "num_threads": self.num_threads,
        }


def _row_to_feature_array(row: FeatureVector | Mapping[str, object]) -> list[float]:
    if isinstance(row, FeatureVector):
        raw_vec = row.model_inputs()
    else:
        raw_vec = feature_row_to_model_inputs(row)
    return [float("nan") if val is None else float(val) for val in raw_vec]


def _extract_label(row: FeatureVector | Mapping[str, object]) -> float | None:
    if isinstance(row, FeatureVector):
        if row.y_status not in ("observed", "zero_filled") or row.y_units is None:
            return None
        return max(0.0, float(row.y_units))
    raw_status = row.get("y_status")
    if raw_status is not None and raw_status not in ("observed", "zero_filled"):
        return None
    raw_y = row.get("y_units")
    if raw_y is None or isinstance(raw_y, bool):
        return None
    if isinstance(raw_y, (int, float, Decimal)):
        return max(0.0, float(raw_y))
    return max(0.0, float(str(raw_y)))


class LightGBMForecastModel:
    """Global or product-specific 1-step LightGBM forecaster with safe `.txt` serialization."""

    family: Literal["seasonal_naive", "lightgbm"] = "lightgbm"
    feature_set_version: int | None = FEATURE_SET_VERSION
    artifact_format: Literal["lightgbm_txt"] = "lightgbm_txt"

    def __init__(
        self,
        *,
        hyperparameters: LightGBMHyperparameters | None = None,
        residual_quantiles: ResidualQuantiles | None = None,
        booster: lgb.Booster | None = None,
    ) -> None:
        self.hyperparameters = hyperparameters or LightGBMHyperparameters()
        self._residual_quantiles = residual_quantiles
        self._booster: lgb.Booster | None = booster

    @property
    def is_fitted(self) -> bool:
        return self._booster is not None

    @property
    def residual_quantiles(self) -> ResidualQuantiles | None:
        return self._residual_quantiles

    def set_residual_quantiles(self, quantiles: ResidualQuantiles | None) -> None:
        self._residual_quantiles = quantiles

    def fit(self, training_rows: Sequence[Mapping[str, object]]) -> None:
        """Fit a deterministic LightGBM booster from mapping rows (`brain.ports.ForecastModel`)."""
        self.fit_vectors(training_rows)

    def fit_vectors(self, training_rows: Sequence[FeatureVector | Mapping[str, object]]) -> None:
        """Fit a deterministic LightGBM booster from `FeatureVector`s or feature-row mappings."""
        x_rows: list[list[float]] = []
        y_vals: list[float] = []

        for row in training_rows:
            y = _extract_label(row)
            if y is None:
                continue
            x_rows.append(_row_to_feature_array(row))
            y_vals.append(y)

        if len(y_vals) < _MIN_TRAIN_ROWS:
            raise InsufficientHistoryError(
                f"LightGBM requires at least {_MIN_TRAIN_ROWS} complete training rows, "
                f"got {len(y_vals)}"
            )

        x_matrix = np.asarray(x_rows, dtype=np.float64)
        y_array = np.asarray(y_vals, dtype=np.float64)
        params = self.hyperparameters.to_lgb_params(n_samples=len(y_vals))
        dataset = lgb.Dataset(
            x_matrix,
            label=y_array,
            feature_name=list(_FEATURE_NAMES),
            free_raw_data=True,
        )
        self._booster = lgb.train(
            params,
            dataset,
            num_boost_round=self.hyperparameters.num_boost_round,
        )

    def _require_booster(self) -> lgb.Booster:
        if self._booster is None:
            raise RuntimeError("LightGBMForecastModel must be fitted or loaded before prediction")
        return self._booster

    def predict_one(self, inputs: Sequence[float | None]) -> Decimal:
        """Predict 1-step daily demand from an ordered 20-element `MODEL_INPUT_COLUMNS` vector."""
        if len(inputs) != len(_FEATURE_NAMES):
            raise ValueError(
                f"expected {len(_FEATURE_NAMES)} features in MODEL_INPUT_COLUMNS order, "
                f"got {len(inputs)}"
            )
        booster = self._require_booster()
        row = np.asarray(
            [[float("nan") if v is None else float(v) for v in inputs]],
            dtype=np.float64,
        )
        pred = float(booster.predict(row)[0])
        return Decimal(str(max(0.0, pred)))

    def predict(self, feature_rows: Sequence[Mapping[str, object]]) -> list[ForecastPoint]:
        """`brain.ports.ForecastModel.predict`: vectorized scoring on feature-row mappings."""
        if not feature_rows:
            return []
        booster = self._require_booster()
        x_rows = [_row_to_feature_array(row) for row in feature_rows]
        x_matrix = np.asarray(x_rows, dtype=np.float64)
        raw_preds = booster.predict(x_matrix)

        interval_method: IntervalMethod = (
            "backtest_residual" if self._residual_quantiles is not None else "none"
        )
        points: list[ForecastPoint] = []
        for idx, (row, raw_val) in enumerate(zip(feature_rows, raw_preds, strict=True), start=1):
            target_raw = row.get("target_date") or row.get("feature_date")
            if not isinstance(target_raw, date):
                raise ValueError(
                    "each feature_row must include a date under target_date or feature_date"
                )
            points.append(
                build_forecast_point(
                    target_date=target_raw,
                    predicted=max(0.0, float(raw_val)),
                    horizon_step=idx,
                    residual_quantiles=self._residual_quantiles,
                    interval_method=interval_method,
                )
            )
        return points

    def predict_series(self, context: SeriesInferenceContext) -> list[ForecastPoint]:
        """Forecast `context.horizon_days` via recursive 1-step `DailyFeatureBuilder` (OQ-1)."""
        self._require_booster()
        effective_quantiles = (
            context.residual_quantiles
            if context.residual_quantiles is not None
            else self._residual_quantiles
        )
        effective_ctx = SeriesInferenceContext(
            series_key=context.series_key,
            origin_date=context.origin_date,
            horizon_days=context.horizon_days,
            history_days=context.history_days,
            trailing_observations=context.trailing_observations,
            calendar=context.calendar,
            origin_features=context.origin_features,
            residual_quantiles=effective_quantiles,
            interval_method=context.interval_method,
            interval_coverage=context.interval_coverage,
        )
        return predict_recursive_1step(
            effective_ctx,
            self.predict_one,
            feature_set_version=FEATURE_SET_VERSION,
        )

    def to_model_text(self) -> str:
        """Export the booster as LightGBM native UTF-8 text (never pickle/joblib)."""
        booster = self._require_booster()
        return str(booster.model_to_string())

    @classmethod
    def from_model_text(
        cls,
        model_text: str,
        *,
        hyperparameters: LightGBMHyperparameters | None = None,
        residual_quantiles: ResidualQuantiles | None = None,
    ) -> LightGBMForecastModel:
        """Load and validate a LightGBM booster from native UTF-8 text."""
        if not model_text or not model_text.strip():
            raise ArtifactIntegrityError("LightGBM model text is empty")
        try:
            booster = lgb.Booster(model_str=model_text)
        except Exception as exc:
            raise ArtifactIntegrityError(
                f"failed to parse LightGBM native text artifact: {exc}"
            ) from exc

        actual_features = tuple(booster.feature_name())
        if actual_features != _FEATURE_NAMES:
            raise ArtifactIntegrityError(
                f"LightGBM artifact feature_name mismatch: expected {_FEATURE_NAMES}, "
                f"got {actual_features}"
            )
        return cls(
            hyperparameters=hyperparameters,
            residual_quantiles=residual_quantiles,
            booster=booster,
        )

    def save_to_store(
        self,
        store: ArtifactStore,
        tenant_id: UUID,
        filename: str,
    ) -> StoredArtifact:
        """Atomically persist native `.txt` artifact through a tenant-scoped `ArtifactStore`."""
        payload = self.to_model_text().encode("utf-8")
        return store.write(
            tenant_id,
            filename,
            payload,
            artifact_format="lightgbm_txt",
        )

    @classmethod
    def load_from_store(
        cls,
        store: ArtifactStore,
        tenant_id: UUID,
        relative_path: str,
        expected_sha256: str,
        *,
        hyperparameters: LightGBMHyperparameters | None = None,
        residual_quantiles: ResidualQuantiles | None = None,
    ) -> LightGBMForecastModel:
        """Verify SHA-256 via `ArtifactStore` and deserialize a LightGBM native `.txt` model."""
        payload = store.read_verified(tenant_id, relative_path, expected_sha256)
        try:
            model_text = payload.decode("utf-8")
        except UnicodeDecodeError as exc:
            raise ArtifactIntegrityError(
                f"LightGBM text artifact {relative_path!r} is not valid UTF-8"
            ) from exc
        return cls.from_model_text(
            model_text,
            hyperparameters=hyperparameters,
            residual_quantiles=residual_quantiles,
        )

    def save(self, path: str) -> str:
        """`brain.ports.ForecastModel.save`: atomic native `.txt` write returning SHA-256 hex."""
        target = Path(path)
        if not target.name.endswith(".txt"):
            raise ArtifactIntegrityError(
                f"LightGBM native text artifact path must end with '.txt', got {path!r}"
            )
        payload = self.to_model_text().encode("utf-8")
        target.parent.mkdir(parents=True, exist_ok=True)
        tmp_path = target.parent / f".tmp-{uuid4().hex}"
        try:
            with open(tmp_path, "wb") as handle:
                handle.write(payload)
                handle.flush()
                os.fsync(handle.fileno())
            os.replace(tmp_path, target)
        except Exception:
            if tmp_path.exists():
                tmp_path.unlink(missing_ok=True)
            raise
        return compute_bytes_sha256(payload)

    @classmethod
    def load(cls, path: str, expected_sha256: str) -> LightGBMForecastModel:
        """`brain.ports.ForecastModel.load`: verify SHA-256 and load native `.txt` model."""
        expected = validate_sha256_hex(expected_sha256)
        target = Path(path)
        if not target.exists() or not target.is_file():
            raise ArtifactNotFoundError(f"LightGBM artifact not found: {path!r}")
        payload = target.read_bytes()
        actual = compute_bytes_sha256(payload)
        if not hmac.compare_digest(actual, expected):
            raise ArtifactIntegrityError(
                f"SHA-256 mismatch for {path!r}: expected {expected}, got {actual}"
            )
        try:
            text = payload.decode("utf-8")
        except UnicodeDecodeError as exc:
            raise ArtifactIntegrityError(f"artifact {path!r} is not valid UTF-8") from exc
        return cls.from_model_text(text)
