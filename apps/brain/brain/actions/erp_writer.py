"""Writes an approved reorder rule to the ERP (D-52): PUT /api/v1/canonical/configuration/reorder-rules.

The call carries the approver's own ERP token, so the ERP applies its own checks (role Admin or Pharmacist, branch
access) and audits the change as theirs (AI_ASSISTED). Every attempt of one proposal sends the same body with the
proposal's idempotency key, so a retry after an unknown outcome returns the stored ERP result instead of writing twice
(D-09, D-43). No database connection is held during the call.
"""

from __future__ import annotations

import time
from collections.abc import Mapping
from dataclasses import dataclass
from typing import Any, Literal
from uuid import UUID

import httpx
from pydantic_settings import BaseSettings, SettingsConfigDict

PATH = "/api/v1/canonical/configuration/reorder-rules"


class ErpWriteSettings(BaseSettings):
    model_config = SettingsConfigDict(env_file=".env", env_file_encoding="utf-8", extra="ignore")

    brain_erp_base_url: str | None = None
    brain_erp_write_timeout_seconds: float = 10.0


@dataclass(frozen=True, slots=True)
class WriteOutcome:
    """certainty = unknown when the ERP may or may not have applied the write (timeout, 5xx, network)."""

    status: Literal["succeeded", "failed"]
    certainty: Literal["definitive", "unknown"]
    http_status: int | None
    external_ref_id: str | None
    error_code: str | None
    error_message: str | None
    result: dict[str, Any] | None
    duration_ms: int


def request_body(
    proposal_id: UUID, idempotency_key: UUID, arguments: Mapping[str, Any]
) -> dict[str, Any]:
    """The same body on every attempt: request_id and source_prompt_id derive from the proposal, never from time."""
    return {
        **arguments,
        "is_active": True,
        "request_id": str(proposal_id),
        "source_prompt_id": f"brain-proposal-{proposal_id}",
        "idempotency_key": str(idempotency_key),
    }


def _error(response: httpx.Response) -> tuple[str, str | None]:
    try:
        body = response.json()
        error = body.get("error") or {}
        code = str(error.get("code") or f"HTTP_{response.status_code}")
        message = error.get("message")
        return code, str(message)[:500] if message else None
    except (ValueError, AttributeError):
        return f"HTTP_{response.status_code}", None


class ReorderRuleWriter:
    def __init__(self, client: httpx.Client) -> None:
        self._client = client

    def write(
        self,
        *,
        approver_token: str,
        proposal_id: UUID,
        idempotency_key: UUID,
        arguments: Mapping[str, Any],
    ) -> WriteOutcome:
        started = time.monotonic()

        def took() -> int:
            return int((time.monotonic() - started) * 1000)

        try:
            response = self._client.put(
                PATH,
                json=request_body(proposal_id, idempotency_key, arguments),
                headers={
                    "Authorization": f"Bearer {approver_token}",
                    "Idempotency-Key": str(idempotency_key),
                },
            )
        except httpx.TimeoutException:
            return WriteOutcome("failed", "unknown", None, None, "TIMEOUT", None, None, took())
        except httpx.HTTPError:
            return WriteOutcome(
                "failed", "unknown", None, None, "DEPENDENCY_UNAVAILABLE", None, None, took()
            )
        if response.status_code >= 500:
            code, message = _error(response)
            return WriteOutcome(
                "failed", "unknown", response.status_code, None, code, message, None, took()
            )
        if response.status_code >= 400:
            code, message = _error(response)
            return WriteOutcome(
                "failed", "definitive", response.status_code, None, code, message, None, took()
            )
        try:
            result = response.json()
            target = str(UUID(str(result["target_entity_id"])))
        except (ValueError, KeyError, TypeError):
            # 2xx without a readable result: the write probably happened; only a retry with the same key can tell.
            return WriteOutcome(
                "failed",
                "unknown",
                response.status_code,
                None,
                "UNREADABLE_RESPONSE",
                None,
                None,
                took(),
            )
        return WriteOutcome(
            "succeeded",
            "definitive",
            response.status_code,
            target,
            None,
            None,
            dict(result),
            took(),
        )


def default_client(settings: ErpWriteSettings) -> httpx.Client | None:
    if not settings.brain_erp_base_url:
        return None
    return httpx.Client(
        base_url=settings.brain_erp_base_url,
        timeout=httpx.Timeout(settings.brain_erp_write_timeout_seconds, connect=3.0),
    )
