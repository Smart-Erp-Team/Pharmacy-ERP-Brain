"""The API error type, rendered as ``contracts/ai-output/schemas/common/error.schema.json``."""

from __future__ import annotations

from brain.ports import ErrorCode


class BrainAPIError(Exception):
    """Structured API error rendered verbatim as `common/error.schema.json`."""

    def __init__(
        self,
        *,
        status_code: int,
        code: ErrorCode,
        message: str,
        trace_id: str,
        details: list[dict[str, str]] | None = None,
    ) -> None:
        super().__init__(message)
        self.status_code = status_code
        self.code: ErrorCode = code
        self.message = message
        self.trace_id = trace_id
        self.details = details or []
