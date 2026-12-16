"""Forecasting-specific exceptions extending the Brain error hierarchy (`brain.ports`)."""

from __future__ import annotations

from brain.ports import BrainError


class ForecastingError(BrainError):
    """Base exception for forecasting domain failures."""


class ArtifactIntegrityError(ForecastingError):
    """Saved model artifact failed SHA-256 verification, path containment, or format checks."""

    code = "INTERNAL_ERROR"
    http_status = 500

    def __init__(self, message: str) -> None:
        super().__init__(message, detail_code="ARTIFACT_INTEGRITY_ERROR")


class ArtifactNotFoundError(ForecastingError):
    """Expected model artifact does not exist or is not supported by an artifact-less model."""

    code = "NOT_FOUND"
    http_status = 404

    def __init__(self, message: str) -> None:
        super().__init__(message, detail_code="ARTIFACT_NOT_FOUND")


class InsufficientHistoryError(ForecastingError):
    """Series or product does not have enough complete history for the requested operation."""

    code = "VALIDATION_ERROR"
    http_status = 422

    def __init__(self, message: str) -> None:
        super().__init__(message, detail_code="INSUFFICIENT_HISTORY")


class UnknownModelFamilyError(ForecastingError):
    """Requested forecasting model family is not registered or is disallowed (e.g. D-32)."""

    code = "VALIDATION_ERROR"
    http_status = 422

    def __init__(self, message: str) -> None:
        super().__init__(message, detail_code="UNKNOWN_MODEL_FAMILY")


class InvalidForecastPointError(ForecastingError):
    """Generated forecast point violates non-negativity, finiteness, or interval ordering rules."""

    code = "INTERNAL_ERROR"
    http_status = 500

    def __init__(self, message: str) -> None:
        super().__init__(message, detail_code="INVALID_FORECAST_POINT")
