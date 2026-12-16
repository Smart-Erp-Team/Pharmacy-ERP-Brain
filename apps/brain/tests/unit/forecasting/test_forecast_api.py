from __future__ import annotations

import json
from collections.abc import Generator
from datetime import UTC, date, datetime, timedelta
from decimal import Decimal
from pathlib import Path
from uuid import UUID, uuid4

from fastapi.testclient import TestClient
from forecasting.helpers import BRANCH_A, BRANCH_B, PROD_A, TENANT_ID
from forecasting.test_vertical_slice import TENANT_B, InMemoryForecastStore, _make_ctx
from jsonschema import Draft202012Validator  # type: ignore[import-untyped]
from referencing import Registry, Resource

from brain.api.main import app
from brain.api.routers.forecasts import get_forecast_read_service, get_request_context
from brain.forecasting.queries import ForecastReadService
from brain.ports import ForecastPoint, RunContext

AI_OUTPUT = Path(__file__).resolve().parents[5] / "contracts" / "ai-output"


def _validator(rel_schema_path: str) -> Draft202012Validator:
    resources = [
        (p.as_uri(), Resource.from_contents(json.loads(p.read_text(encoding="utf-8"))))
        for p in (AI_OUTPUT / "schemas").rglob("*.json")
    ]
    registry = Registry().with_resources(resources)
    uri = (AI_OUTPUT / "schemas" / rel_schema_path).as_uri()
    return Draft202012Validator(
        {"$schema": "https://json-schema.org/draft/2020-12/schema", "$ref": uri},
        registry=registry,
    )


FORECAST_VALIDATOR = _validator("brain/forecast.schema.json")
ERROR_VALIDATOR = _validator("common/error.schema.json")


def _seed_forecast(
    store: InMemoryForecastStore,
    ctx: RunContext,
    *,
    branch_id: UUID,
    product_id: UUID,
    origin_date: date,
    feature_set_version: int | None,
    model_version: str,
) -> None:
    run_id = store.create_run(
        ctx,
        trigger="nightly",
        products_requested=1,
        feature_set_version=feature_set_version,
        rule_config_id=None,
        config_snapshot={},
    )
    model_id = store.register_model(
        ctx,
        scope="product",
        product_id=product_id,
        shared_model_id=None,
        model_family="lightgbm" if feature_set_version is not None else "seasonal_naive",
        model_version=model_version,
        training_run_id=run_id,
        feature_set_version=feature_set_version,
        trained_at=ctx.now_utc,
        train_data_start=origin_date - timedelta(days=60),
        train_data_end=origin_date,
        hyperparameters={},
        backtest_wape=Decimal("0.12000"),
        baseline_wape=Decimal("0.20000"),
        metrics={},
        status="validated",
        validated_at=ctx.now_utc,
    )
    points = [
        ForecastPoint(
            target_date=origin_date + timedelta(days=step),
            predicted_demand=Decimal("20.000"),
            confidence_low=Decimal("14.000"),
            confidence_high=Decimal("26.000"),
        )
        for step in range(1, 4)
    ]
    store.insert_forecast(
        ctx,
        branch_id=branch_id,
        product_id=product_id,
        model_id=model_id,
        job_run_id=ctx.run_id,
        origin_date=origin_date,
        generated_at=datetime(2026, 11, 1, 0, 5, tzinfo=UTC),
        horizon_days=3,
        trigger="nightly",
        forecast_confidence="high" if feature_set_version is not None else "low",
        cold_start=False,
        history_days=90,
        interval_method="backtest_residual",
        interval_coverage=Decimal("0.800"),
        feature_set_version=feature_set_version,
        inputs_max_updated_at=ctx.now_utc,
        quality_flags=(),
        factors=(),
        points=points,
    )


def _client_with_ctx(
    ctx: RunContext, store: InMemoryForecastStore
) -> Generator[TestClient, None, None]:
    app.dependency_overrides[get_request_context] = lambda: ctx
    app.dependency_overrides[get_forecast_read_service] = lambda: ForecastReadService(store)
    try:
        yield TestClient(app)
    finally:
        app.dependency_overrides.clear()


def test_forecast_endpoint_fails_closed_without_auth() -> None:
    app.dependency_overrides.clear()
    client = TestClient(app)
    resp = client.get(f"/api/v1/brain/forecasts/{PROD_A}?branch_id={BRANCH_A}")
    assert resp.status_code == 401
    assert list(ERROR_VALIDATOR.iter_errors(resp.json())) == []
    assert resp.json()["error"]["code"] == "UNAUTHORIZED"


def test_forecast_endpoint_400_on_missing_or_invalid_uuids() -> None:
    store = InMemoryForecastStore()
    ctx = _make_ctx(TENANT_ID)
    for client in _client_with_ctx(ctx, store):
        # Missing branch_id -> 400 common/error.schema.json
        r_missing = client.get(f"/api/v1/brain/forecasts/{PROD_A}")
        assert r_missing.status_code == 400
        assert list(ERROR_VALIDATOR.iter_errors(r_missing.json())) == []
        assert r_missing.json()["error"]["code"] == "VALIDATION_ERROR"

        # Malformed branch_id -> 400
        r_bad_branch = client.get(f"/api/v1/brain/forecasts/{PROD_A}?branch_id=not-a-uuid")
        assert r_bad_branch.status_code == 400
        assert list(ERROR_VALIDATOR.iter_errors(r_bad_branch.json())) == []

        # Malformed product_id -> 400
        r_bad_prod = client.get(f"/api/v1/brain/forecasts/not-a-uuid?branch_id={BRANCH_A}")
        assert r_bad_prod.status_code == 400
        assert list(ERROR_VALIDATOR.iter_errors(r_bad_prod.json())) == []


def test_forecast_endpoint_200_404_tenant_isolation_and_stale_flag() -> None:
    store = InMemoryForecastStore()
    today = date(2026, 11, 1)
    ctx_a = _make_ctx(TENANT_ID, business_today=today)
    ctx_b = _make_ctx(TENANT_B, business_today=today)

    # Seed LightGBM forecast for (BRANCH_A, PROD_A) and seasonal_naive for (BRANCH_B, PROD_A)
    _seed_forecast(
        store,
        ctx_a,
        branch_id=BRANCH_A,
        product_id=PROD_A,
        origin_date=date(2026, 10, 31),
        feature_set_version=1,
        model_version="lgbm-shared-2026-10-31",
    )
    _seed_forecast(
        store,
        ctx_a,
        branch_id=BRANCH_B,
        product_id=PROD_A,
        origin_date=date(2026, 10, 28),  # stale (< today - 1)
        feature_set_version=None,
        model_version="seasonal-naive-2026-10-28",
    )

    for client in _client_with_ctx(ctx_a, store):
        # LightGBM fresh forecast -> 200 matching forecast.schema.json
        r_lgb = client.get(f"/api/v1/brain/forecasts/{PROD_A}?branch_id={BRANCH_A}")
        assert r_lgb.status_code == 200
        body_lgb = r_lgb.json()
        assert list(FORECAST_VALIDATOR.iter_errors(body_lgb)) == []
        assert body_lgb["branch_id"] == str(BRANCH_A)
        assert body_lgb["feature_set_version"] == 1
        assert "stale_inputs" not in body_lgb["quality_flags"]

        # Seasonal naive stale forecast -> 200 with feature_set_version=null & stale_inputs flag
        r_sn = client.get(f"/api/v1/brain/forecasts/{PROD_A}?branch_id={BRANCH_B}")
        assert r_sn.status_code == 200
        body_sn = r_sn.json()
        assert list(FORECAST_VALIDATOR.iter_errors(body_sn)) == []
        assert body_sn["feature_set_version"] is None
        assert "stale_inputs" in body_sn["quality_flags"]

        # Unknown product -> 404 common/error.schema.json
        r_404 = client.get(f"/api/v1/brain/forecasts/{uuid4()}?branch_id={BRANCH_A}")
        assert r_404.status_code == 404
        assert list(ERROR_VALIDATOR.iter_errors(r_404.json())) == []
        assert r_404.json()["error"]["code"] == "NOT_FOUND"

    # Cross-tenant isolation: Tenant B requesting Tenant A's (BRANCH_A, PROD_A) gets 404!
    for client_b in _client_with_ctx(ctx_b, store):
        r_cross = client_b.get(f"/api/v1/brain/forecasts/{PROD_A}?branch_id={BRANCH_A}")
        assert r_cross.status_code == 404
        assert list(ERROR_VALIDATOR.iter_errors(r_cross.json())) == []
