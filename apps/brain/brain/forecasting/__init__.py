"""ERP Brain Forecasting package (Phase 1 — Pure Foundation, Metrics & Baseline).

Phase 1 provides pure, deterministic, branch-isolated (D-56) building blocks with zero database,
HTTP, or external ML library dependencies:
* Configuration validation (`config.py`) and domain errors (`errors.py`)
* Immutable forecasting types (`types.py`)
* WAPE / MAE / sMAPE / bias / backtest residual quantiles (`metrics.py`)
* Leak-free dataset builder & rolling-origin fold generator (`dataset.py`)
* Extensible model registry, recursive 1-step helper & Seasonal Naive baseline (`models/`)
* Rolling-origin backtesting (`backtest.py`), model selection (`selection.py`), explainability (`explainability.py`)
"""

from brain.forecasting.artifacts import (
    ALLOWED_ARTIFACT_FORMATS,
    ArtifactFormat,
    ArtifactStore,
    LocalFilesystemArtifactStore,
    StoredArtifact,
    compute_bytes_sha256,
)
from brain.forecasting.backtest import (
    evaluate_candidate_folds,
    evaluate_product_lightgbm_backtest,
    evaluate_seasonal_naive_backtest,
    evaluate_shared_lightgbm_backtest,
)
from brain.forecasting.config import (
    SUPPORTED_MODEL_FAMILIES,
    ForecastingConfig,
    build_training_config_snapshot,
    parse_forecast_params,
)
from brain.forecasting.data_access import ForecastDataReader, ForecastDataReaderPort
from brain.forecasting.dataset import (
    build_training_dataset,
    classify_series_eligibility,
    feature_rows_to_observations,
    filter_training_rows,
    generate_rolling_origin_folds,
)
from brain.forecasting.errors import (
    ArtifactIntegrityError,
    ArtifactNotFoundError,
    ForecastingError,
    InsufficientHistoryError,
    InvalidForecastPointError,
    UnknownModelFamilyError,
)
from brain.forecasting.evaluation import (
    PostDeployEvaluationResult,
    PostDeployEvaluator,
    evaluate_model_drift,
)
from brain.forecasting.explainability import build_forecast_factors
from brain.forecasting.forecaster import TenantForecaster
from brain.forecasting.jobs import (
    EvaluationJob,
    ForecastInferenceJob,
    ForecastInferenceJobResult,
    ForecastingEndOfDayResult,
    TrainingJob,
    run_forecasting_eod_steps,
)
from brain.forecasting.metrics import (
    assess_forecast_confidence,
    build_forecast_point,
    compute_bias,
    compute_mae,
    compute_residual_quantiles,
    compute_smape,
    compute_volume_weighted_wape,
    compute_wape,
)
from brain.forecasting.models import (
    DEFAULT_MODEL_REGISTRY,
    ForecastModelSpec,
    LightGBMForecastModel,
    LightGBMHyperparameters,
    ModelFamilyRegistry,
    SeasonalNaiveModel,
    SeriesForecastModel,
    predict_recursive_1step,
)
from brain.forecasting.queries import ForecastReadService
from brain.forecasting.repositories import (
    ForecastRepository,
    ForecastRepositoryPort,
    ModelEvaluationRepository,
    ModelEvaluationRepositoryPort,
    ModelRegistryRepository,
    ModelRegistryRepositoryPort,
    TrainingRunRepository,
    TrainingRunRepositoryPort,
)
from brain.forecasting.selection import (
    resolve_series_inference_routing,
    select_all_models,
    select_product_model,
)
from brain.forecasting.trainer import TenantTrainer
from brain.forecasting.types import (
    CandidateBacktestResult,
    FoldSplit,
    ForecastLeadTimeSummary,
    IntervalMethod,
    ModelDriftReport,
    ModelFamily,
    ModelSelectionDecision,
    ProductTrainingGroup,
    QualityFlag,
    RealizedForecastPair,
    RegisteredModelRecord,
    ResidualQuantiles,
    SeriesEligibility,
    SeriesFoldResult,
    SeriesInferenceContext,
    SeriesInferenceRouting,
    SeriesTrainingData,
    StoredForecast,
    TrainingDataset,
    validate_forecast_points,
)

__all__ = [
    "ALLOWED_ARTIFACT_FORMATS",
    "DEFAULT_MODEL_REGISTRY",
    "SUPPORTED_MODEL_FAMILIES",
    "ArtifactFormat",
    "ArtifactIntegrityError",
    "ArtifactNotFoundError",
    "ArtifactStore",
    "CandidateBacktestResult",
    "EvaluationJob",
    "FoldSplit",
    "ForecastDataReader",
    "ForecastDataReaderPort",
    "ForecastInferenceJob",
    "ForecastInferenceJobResult",
    "ForecastLeadTimeSummary",
    "ForecastModelSpec",
    "ForecastReadService",
    "ForecastRepository",
    "ForecastRepositoryPort",
    "ForecastingConfig",
    "ForecastingEndOfDayResult",
    "ForecastingError",
    "InsufficientHistoryError",
    "IntervalMethod",
    "InvalidForecastPointError",
    "LightGBMForecastModel",
    "LightGBMHyperparameters",
    "LocalFilesystemArtifactStore",
    "ModelDriftReport",
    "ModelEvaluationRepository",
    "ModelEvaluationRepositoryPort",
    "ModelFamily",
    "ModelFamilyRegistry",
    "ModelRegistryRepository",
    "ModelRegistryRepositoryPort",
    "ModelSelectionDecision",
    "PostDeployEvaluationResult",
    "PostDeployEvaluator",
    "ProductTrainingGroup",
    "QualityFlag",
    "RealizedForecastPair",
    "RegisteredModelRecord",
    "ResidualQuantiles",
    "SeasonalNaiveModel",
    "SeriesEligibility",
    "SeriesFoldResult",
    "SeriesForecastModel",
    "SeriesInferenceContext",
    "SeriesInferenceRouting",
    "SeriesTrainingData",
    "StoredArtifact",
    "StoredForecast",
    "TenantForecaster",
    "TenantTrainer",
    "TrainingDataset",
    "TrainingJob",
    "TrainingRunRepository",
    "TrainingRunRepositoryPort",
    "UnknownModelFamilyError",
    "assess_forecast_confidence",
    "build_forecast_factors",
    "build_forecast_point",
    "build_training_config_snapshot",
    "build_training_dataset",
    "classify_series_eligibility",
    "compute_bias",
    "compute_bytes_sha256",
    "compute_mae",
    "compute_residual_quantiles",
    "compute_smape",
    "compute_volume_weighted_wape",
    "compute_wape",
    "evaluate_candidate_folds",
    "evaluate_model_drift",
    "evaluate_product_lightgbm_backtest",
    "evaluate_seasonal_naive_backtest",
    "evaluate_shared_lightgbm_backtest",
    "feature_rows_to_observations",
    "filter_training_rows",
    "generate_rolling_origin_folds",
    "parse_forecast_params",
    "predict_recursive_1step",
    "resolve_series_inference_routing",
    "run_forecasting_eod_steps",
    "select_all_models",
    "select_product_model",
    "validate_forecast_points",
]
