"""Verifying ERP access tokens for the Brain API (BB-15, D-34, D-37).

The ERP signs RS256 tokens with a key published at ``GET /.well-known/jwks.json`` (rotating ``kid``), issuer
``PharmacyERP`` and audience ``PharmacyERP.Api``. Claims used here::

    sub              ERP user id
    organization_id  the tenant (there is no tenant_id claim)
    roles            ["Admin" | "Pharmacist" | "Cashier"]
    branch_scope     "ALL" | "ASSIGNED"
    branch_ids       branches an ASSIGNED user may see

The ERP issues no ``brain:*`` scopes, so they are derived from the role (``ROLE_SCOPES``). A Cashier can read
insights but never approve. A user with ``branch_scope = ASSIGNED`` only ever sees their branches (BOLA guard).
The tenant must be ``active`` in ``ingest.tenant_registry``, otherwise 403 TENANT_NOT_ACTIVE (D-46).
"""

from __future__ import annotations

import threading
import time
from collections.abc import Callable, Mapping
from dataclasses import dataclass
from datetime import UTC, datetime
from functools import lru_cache
from typing import Any, Literal
from uuid import UUID, uuid4
from zoneinfo import ZoneInfo, ZoneInfoNotFoundError

import httpx
import jwt
from pydantic import Field
from pydantic_settings import BaseSettings, SettingsConfigDict

from brain.ports import RunContext

BrainScope = Literal["brain:read", "agent:approve", "brain:admin"]

ROLE_SCOPES: Mapping[str, frozenset[str]] = {
    "Admin": frozenset({"brain:read", "agent:approve", "brain:admin"}),
    "Pharmacist": frozenset({"brain:read", "agent:approve"}),
    "Cashier": frozenset({"brain:read"}),
}


class AuthSettings(BaseSettings):
    model_config = SettingsConfigDict(env_file=".env", env_file_encoding="utf-8", extra="ignore")

    jwt_jwks_url: str | None = None
    jwt_public_key: str | None = Field(
        default=None, repr=False
    )  # PEM text or a file path (offline/tests)
    jwt_issuer: str = "PharmacyERP"
    jwt_audience: str = "PharmacyERP.Api"
    jwt_leeway_seconds: int = 30
    jwks_cache_seconds: int = 300


class AuthError(Exception):
    """401 (bad or missing token) or 403 (valid token, not allowed)."""

    def __init__(self, status: Literal[401, 403], issue: str) -> None:
        super().__init__(issue)
        self.status = status
        self.issue = issue


@dataclass(frozen=True, slots=True)
class Principal:
    tenant_id: UUID
    user_id: UUID
    role: str
    scopes: frozenset[str]
    branch_scope: Literal["ALL", "ASSIGNED"]
    branch_ids: frozenset[UUID]

    def can_see_branch(self, branch_id: UUID) -> bool:
        return self.branch_scope == "ALL" or branch_id in self.branch_ids

    def visible_branches(self) -> frozenset[UUID] | None:
        """None = every branch of the organization."""
        return None if self.branch_scope == "ALL" else self.branch_ids


@dataclass(frozen=True, slots=True)
class AuthContext:
    principal: Principal
    ctx: RunContext


class JwksKeySource:
    """Signing keys by ``kid`` from the ERP JWKS URL, cached; an unknown ``kid`` refreshes at most every 30 s."""

    def __init__(
        self,
        url: str,
        *,
        client: httpx.Client | None = None,
        cache_seconds: int = 300,
        clock: Callable[[], float] = time.monotonic,
    ) -> None:
        self._url = url
        self._client = client or httpx.Client(timeout=5.0)
        self._cache_seconds = cache_seconds
        self._clock = clock
        self._keys: dict[str, Any] = {}
        self._fetched_at = float("-inf")
        self._lock = threading.Lock()

    def key(self, kid: str | None) -> Any:
        with self._lock:
            now = self._clock()
            stale = now - self._fetched_at > self._cache_seconds
            unknown = kid not in self._keys and now - self._fetched_at > 30
            if stale or unknown:
                self._refresh(now)
            if kid is None and len(self._keys) == 1:
                return next(iter(self._keys.values()))
            if kid not in self._keys:
                raise AuthError(401, "unknown_signing_key")
            return self._keys[kid]

    def _refresh(self, now: float) -> None:
        try:
            response = self._client.get(self._url)
            response.raise_for_status()
            document = response.json()
            keys = {}
            for jwk in document.get("keys", []):
                if jwk.get("kty") == "RSA" and jwk.get("use", "sig") == "sig":
                    keys[jwk.get("kid")] = jwt.PyJWK.from_dict(jwk, algorithm="RS256").key
        except (httpx.HTTPError, ValueError, jwt.PyJWKError):
            if not self._keys:
                raise AuthError(401, "signing_keys_unavailable") from None
            self._fetched_at = now  # keep the last good keys; do not retry on every request
            return
        self._keys = keys
        self._fetched_at = now


class TokenVerifier:
    def __init__(self, settings: AuthSettings, keys: JwksKeySource | None = None) -> None:
        self._settings = settings
        self._keys = keys
        self._static_key: str | None = None
        if keys is None and settings.jwt_public_key:
            pem = settings.jwt_public_key
            if not pem.lstrip().startswith("-----BEGIN"):
                with open(pem, encoding="utf-8") as handle:
                    pem = handle.read()
            self._static_key = pem
        if keys is None and self._static_key is None and settings.jwt_jwks_url:
            self._keys = JwksKeySource(
                settings.jwt_jwks_url, cache_seconds=settings.jwks_cache_seconds
            )

    def principal(self, token: str) -> Principal:
        try:
            header = jwt.get_unverified_header(token)
        except jwt.PyJWTError:
            raise AuthError(401, "malformed_token") from None
        if header.get("alg") != "RS256":
            raise AuthError(401, "unsupported_algorithm")
        if self._keys is not None:
            key: Any = self._keys.key(header.get("kid"))
        elif self._static_key is not None:
            key = self._static_key
        else:
            raise AuthError(401, "token_verification_not_configured")
        try:
            claims = jwt.decode(
                token,
                key,
                algorithms=["RS256"],
                audience=self._settings.jwt_audience,
                issuer=self._settings.jwt_issuer,
                leeway=self._settings.jwt_leeway_seconds,
                options={"require": ["exp", "iss", "aud", "sub"]},
            )
        except jwt.ExpiredSignatureError:
            raise AuthError(401, "token_expired") from None
        except jwt.PyJWTError:
            raise AuthError(401, "invalid_token") from None
        return principal_from_claims(claims)


def principal_from_claims(claims: Mapping[str, Any]) -> Principal:
    try:
        tenant = UUID(str(claims["organization_id"]))
        user = UUID(str(claims["sub"]))
    except (KeyError, ValueError):
        raise AuthError(401, "missing_identity_claims") from None
    roles = claims.get("roles") or []
    if isinstance(roles, str):
        roles = [roles]
    scopes: set[str] = set()
    role = ""
    for name in roles:
        if name in ROLE_SCOPES:
            scopes |= ROLE_SCOPES[name]
            role = role or str(name)
    scope_claim = claims.get("branch_scope")
    if scope_claim not in ("ALL", "ASSIGNED"):
        raise AuthError(401, "missing_branch_scope")
    try:
        branches = frozenset(UUID(str(b)) for b in claims.get("branch_ids") or [])
    except ValueError:
        raise AuthError(401, "invalid_branch_ids") from None
    return Principal(tenant, user, role, frozenset(scopes), scope_claim, branches)


def bearer_token(authorization: str | None) -> str:
    if not authorization:
        raise AuthError(401, "missing_token")
    scheme, _, token = authorization.partition(" ")
    if scheme.lower() != "bearer" or not token.strip():
        raise AuthError(401, "missing_token")
    return token.strip()


def request_context(principal: Principal, timezone: str | None) -> RunContext:
    try:
        tz = ZoneInfo(timezone or "UTC")
    except ZoneInfoNotFoundError:
        tz = ZoneInfo("UTC")
    now = datetime.now(UTC)
    return RunContext(
        tenant_id=principal.tenant_id,
        run_id=uuid4(),
        trace_id=uuid4().hex,
        now_utc=now,
        business_today=now.astimezone(tz).date(),
        actor_id=f"user:{principal.user_id}",
    )


@lru_cache(maxsize=1)
def default_verifier() -> TokenVerifier:
    return TokenVerifier(AuthSettings())
