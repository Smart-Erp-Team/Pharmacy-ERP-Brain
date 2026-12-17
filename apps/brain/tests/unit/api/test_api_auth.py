"""ERP token checks for the Brain API (BB-15): signature, issuer, audience, expiry, key rotation and role scopes."""

from __future__ import annotations

import json
from collections.abc import Iterator
from datetime import UTC, datetime, timedelta
from typing import Any
from uuid import UUID

import httpx
import jwt
import pytest
from cryptography.hazmat.primitives import serialization
from cryptography.hazmat.primitives.asymmetric import rsa
from fastapi.testclient import TestClient

from brain.api.auth import (
    AuthError,
    AuthSettings,
    JwksKeySource,
    TokenVerifier,
    bearer_token,
    principal_from_claims,
)
from brain.api.deps import get_verifier
from brain.api.main import app

ORG = UUID("0a000000-0000-4000-8000-000000000001")
USER = UUID("0b000000-0000-4000-8000-000000000001")
BRANCH_1 = UUID("0c000000-0000-4000-8000-000000000001")
BRANCH_2 = UUID("0c000000-0000-4000-8000-000000000002")


def _key() -> rsa.RSAPrivateKey:
    return rsa.generate_private_key(public_exponent=65537, key_size=2048)


KEY_1, KEY_2 = _key(), _key()


def _jwk(key: rsa.RSAPrivateKey, kid: str) -> dict[str, Any]:
    jwk = json.loads(jwt.algorithms.RSAAlgorithm.to_jwk(key.public_key()))
    return {**jwk, "kid": kid, "use": "sig", "alg": "RS256"}


def _pem(key: rsa.RSAPrivateKey) -> str:
    return (
        key.public_key()
        .public_bytes(serialization.Encoding.PEM, serialization.PublicFormat.SubjectPublicKeyInfo)
        .decode()
    )


def token(
    key: rsa.RSAPrivateKey = KEY_1,
    kid: str = "k1",
    *,
    expires_in: timedelta = timedelta(minutes=15),
    **claims: Any,
) -> str:
    now = datetime.now(UTC)
    body: dict[str, Any] = {
        "sub": str(USER),
        "organization_id": str(ORG),
        "roles": ["Pharmacist"],
        "branch_scope": "ALL",
        "branch_ids": [],
        "iss": "PharmacyERP",
        "aud": "PharmacyERP.Api",
        "iat": now,
        "exp": now + expires_in,
    }
    body.update(claims)
    return jwt.encode(body, key, algorithm="RS256", headers={"kid": kid})


class FakeJwks:
    def __init__(self, *keys: tuple[rsa.RSAPrivateKey, str]) -> None:
        self.keys = list(keys)
        self.calls = 0
        self.down = False

    def client(self) -> httpx.Client:
        def handle(request: httpx.Request) -> httpx.Response:
            self.calls += 1
            if self.down:
                return httpx.Response(503)
            return httpx.Response(200, json={"keys": [_jwk(k, kid) for k, kid in self.keys]})

        return httpx.Client(transport=httpx.MockTransport(handle))


class Clock:
    def __init__(self) -> None:
        self.now = 1000.0

    def __call__(self) -> float:
        return self.now


def verifier(jwks: FakeJwks, clock: Clock | None = None) -> TokenVerifier:
    source = JwksKeySource(
        "http://erp.test/.well-known/jwks.json", client=jwks.client(), clock=clock or Clock()
    )
    return TokenVerifier(AuthSettings(), keys=source)


def test_a_valid_erp_token_gives_the_tenant_user_and_role_scopes() -> None:
    who = verifier(FakeJwks((KEY_1, "k1"))).principal(token())
    assert (who.tenant_id, who.user_id, who.role) == (ORG, USER, "Pharmacist")
    assert who.scopes == {"brain:read", "agent:approve"}
    assert who.visible_branches() is None


@pytest.mark.parametrize(
    ("bad", "issue"),
    [
        (lambda: token(expires_in=timedelta(minutes=-5)), "token_expired"),
        (lambda: token(aud="SomethingElse"), "invalid_token"),
        (lambda: token(iss="NotTheErp"), "invalid_token"),
        (lambda: token(KEY_2, "k1"), "invalid_token"),  # signed with a key the ERP never published
        (lambda: token(kid="k9"), "unknown_signing_key"),
        (
            lambda: jwt.encode({"sub": str(USER)}, "a-shared-secret-of-32-bytes-long!!", "HS256"),
            "unsupported_algorithm",
        ),
        (lambda: "not.a.jwt", "malformed_token"),
        (lambda: token(organization_id=None), "missing_identity_claims"),
        (lambda: token(branch_scope=None), "missing_branch_scope"),
    ],
)
def test_bad_tokens_are_refused_with_401(bad: Any, issue: str) -> None:
    with pytest.raises(AuthError) as caught:
        verifier(FakeJwks((KEY_1, "k1"))).principal(bad())
    assert (caught.value.status, caught.value.issue) == (401, issue)


def test_key_rotation_refreshes_the_cached_keys_once() -> None:
    jwks, clock = FakeJwks((KEY_1, "k1")), Clock()
    check = verifier(jwks, clock)
    check.principal(token())
    check.principal(token())
    assert jwks.calls == 1  # cached

    jwks.keys.append((KEY_2, "k2"))  # the ERP rotates: new kid
    clock.now += 31
    assert check.principal(token(KEY_2, "k2")).user_id == USER
    assert jwks.calls == 2

    with pytest.raises(
        AuthError
    ):  # an unknown kid does not hammer the ERP: at most one refresh per 30 s
        check.principal(token(kid="k9"))
    assert jwks.calls == 2


def test_last_good_keys_are_kept_when_the_erp_is_down() -> None:
    jwks, clock = FakeJwks((KEY_1, "k1")), Clock()
    check = verifier(jwks, clock)
    check.principal(token())
    jwks.down = True
    clock.now += 301  # cache expired, refresh fails
    assert check.principal(token()).tenant_id == ORG

    cold = verifier(jwks)  # never fetched: nothing to fall back on
    with pytest.raises(AuthError) as caught:
        cold.principal(token())
    assert caught.value.issue == "signing_keys_unavailable"


def test_a_static_public_key_can_replace_the_jwks_url() -> None:
    check = TokenVerifier(AuthSettings(jwt_public_key=_pem(KEY_1)))
    assert check.principal(token()).tenant_id == ORG
    nothing = TokenVerifier(AuthSettings(jwt_public_key=None, jwt_jwks_url=None))
    with pytest.raises(AuthError) as caught:
        nothing.principal(token())
    assert caught.value.issue == "token_verification_not_configured"


def test_roles_map_to_brain_scopes() -> None:
    def scopes(*roles: str) -> frozenset[str]:
        claims = {"sub": str(USER), "organization_id": str(ORG), "branch_scope": "ALL"}
        return principal_from_claims({**claims, "roles": list(roles)}).scopes

    assert scopes("Admin") == {"brain:read", "agent:approve", "brain:admin"}
    assert scopes("Cashier") == {"brain:read"}  # a cashier reads but never approves
    assert scopes("Unknown") == frozenset()
    assert scopes("Cashier", "Pharmacist") == {"brain:read", "agent:approve"}


def test_an_assigned_user_only_sees_their_branches() -> None:
    who = principal_from_claims(
        {
            "sub": str(USER),
            "organization_id": str(ORG),
            "roles": "Pharmacist",
            "branch_scope": "ASSIGNED",
            "branch_ids": [str(BRANCH_1)],
        }
    )
    assert who.can_see_branch(BRANCH_1) and not who.can_see_branch(BRANCH_2)
    assert who.visible_branches() == {BRANCH_1}


@pytest.mark.parametrize("header", [None, "", "Basic abc", "Bearer ", "bearer"])
def test_missing_bearer_token(header: str | None) -> None:
    with pytest.raises(AuthError) as caught:
        bearer_token(header)
    assert caught.value.issue == "missing_token"


@pytest.fixture
def client() -> Iterator[TestClient]:
    app.dependency_overrides[get_verifier] = lambda: TokenVerifier(
        AuthSettings(jwt_public_key=_pem(KEY_1))
    )
    try:
        yield TestClient(app)
    finally:
        app.dependency_overrides.clear()


@pytest.mark.parametrize(
    "path", ["/api/v1/brain/insights", "/api/v1/brain/recommendations", "/api/v1/brain/admin/jobs"]
)
def test_endpoints_refuse_a_bad_token_before_touching_the_database(
    client: TestClient, path: str
) -> None:
    for headers in ({}, {"Authorization": f"Bearer {token(KEY_2)}"}):
        resp = client.get(path, headers=headers)
        assert resp.status_code == 401
        body = resp.json()["error"]
        assert body["code"] == "UNAUTHORIZED" and len(body["trace_id"]) == 32
