from __future__ import annotations

from datetime import date, timedelta
from decimal import Decimal
from pathlib import Path
from uuid import UUID

from brain.db.contracts_jsonb import FEATURE_SET_VERSION, FeatureVector
from forecasting.helpers import (
    BRANCH_A,
    BRANCH_B,
    PROD_A,
    PROD_B,
    PROD_C,
    TENANT_ID,
    make_feature_row,
    make_weekly_series_rows,
)
from forecasting.test_vertical_slice import TENANT_B, InMemoryForecastStore, _make_ctx

from brain.forecasting.artifacts import LocalFilesystemArtifactStore
from brain.forecasting.config import ForecastingConfig
from brain.forecasting.forecaster import TenantForecaster
from brain.forecasting.models import LightGBMHyperparameters
from brain.forecasting.trainer import TenantTrainer
from brain.ports import CalendarFlags, SeriesKey, TrainingRequest

BRANCH_C = UUID("d0000000-0000-4000-8000-0000000000b3")

_FAST_HP = LightGBMHyperparameters(
    learning_rate=0.1,
    num_leaves=15,
    min_data_in_leaf=5,
    num_boost_round=40,
    random_state=42,
    num_threads=1,
)


def _flu_wave_rows(
    *,
    start: date,
    num_days: int,
    branch_id: UUID,
    product_id: UUID,
    tenant_id: UUID = TENANT_ID,
    base: float = 10.0,
    uplift: float = 20.0,
) -> tuple[list[FeatureVector], dict[date, CalendarFlags]]:
    rows: list[FeatureVector] = []
    cal: dict[date, CalendarFlags] = {}
    values: dict[date, float] = {}
    for i in range(num_days):
        day = start + timedelta(days=i)
        is_flu = ((i // 7) % 2) == 1
        cal[day] = CalendarFlags(day, is_holiday=False, is_ramadan=False, is_flu_season=is_flu)
        y = base + (uplift if is_flu else 0.0)
        values[day] = y
        prev_7 = [
            values[day - timedelta(days=k)]
            for k in range(1, 8)
            if (day - timedelta(days=k)) in values
        ]
        prev_28 = [
            values[day - timedelta(days=k)]
            for k in range(1, 29)
            if (day - timedelta(days=k)) in values
        ]
        rows.append(
            make_feature_row(
                feature_date=day,
                y_units=y,
                branch_id=branch_id,
                product_id=product_id,
                tenant_id=tenant_id,
                history_days=i,
                lag_1=values.get(day - timedelta(days=1)),
                lag_7=values.get(day - timedelta(days=7)),
                lag_14=values.get(day - timedelta(days=14)),
                lag_28=values.get(day - timedelta(days=28)),
                roll_mean_7=sum(prev_7) / len(prev_7) if len(prev_7) >= 5 else None,
                roll_mean_14=sum(prev_28[:14]) / len(prev_28[:14]) if len(prev_28) >= 10 else None,
                roll_mean_28=sum(prev_28) / len(prev_28) if len(prev_28) >= 21 else None,
                n_obs_7=len(prev_7),
                n_obs_28=len(prev_28),
                is_flu_season=is_flu,
            )
        )
    return rows, cal


def test_phase4_and_phase5_shared_lgbm_training_routing_and_fallbacks(tmp_path: Path) -> None:
    artifact_store = LocalFilesystemArtifactStore(tmp_path)
    store = InMemoryForecastStore()
    start = date(2026, 6, 1)
    num_days = 112
    cutoff = start + timedelta(days=num_days - 1)

    # PROD_A: calendar-driven demand -> shared LightGBM beats seasonal_naive
    rows_a1, cal = _flu_wave_rows(
        start=start, num_days=num_days, branch_id=BRANCH_A, product_id=PROD_A
    )
    # Branch B: newly opened branch (14d, 7 <= 14 < 56) -> OQ-7 Option A uses shared LightGBM + cold_start
    rows_a2, _ = _flu_wave_rows(
        start=cutoff - timedelta(days=13), num_days=14, branch_id=BRANCH_B, product_id=PROD_A
    )
    # Branch C: brand-new branch (3d < 7) -> OQ-7 fallback to seasonal_naive
    rows_a3, _ = _flu_wave_rows(
        start=cutoff - timedelta(days=2), num_days=3, branch_id=BRANCH_C, product_id=PROD_A
    )
    # PROD_B: exact weekly demand -> seasonal_naive has WAPE = 0 and wins (LightGBM rejected)
    rows_b1 = make_weekly_series_rows(
        start_date=start,
        num_days=num_days,
        weekly_pattern=(10, 12, 14, 16, 20, 8, 6),
        branch_id=BRANCH_A,
        product_id=PROD_B,
    )

    store.seed_features(TENANT_ID, rows_a1 + rows_a2 + rows_a3 + rows_b1)
    # Provide future calendar for 14-day inference horizon too
    for step in range(1, 15):
        fday = cutoff + timedelta(days=step)
        is_flu = (((num_days - 1 + step) // 7) % 2) == 1
        cal[fday] = CalendarFlags(fday, is_holiday=False, is_ramadan=False, is_flu_season=is_flu)
    store.calendar_by_tenant[TENANT_ID] = cal

    # --- Phase 4: Train ---
    trainer = TenantTrainer(
        data_reader=store,
        training_run_repo=store,
        model_registry_repo=store,
        evaluation_repo=store,
        artifact_store=artifact_store,
        hyperparameters=_FAST_HP,
    )
    train_res = trainer.train(
        _make_ctx(TENANT_ID, business_today=cutoff + timedelta(days=1)),
        TrainingRequest(
            cutoff_date=cutoff, product_ids=[PROD_A, PROD_B, PROD_C], trigger="nightly"
        ),
    )
    assert train_res.status == "succeeded"
    assert train_res.products_trained == 2
    assert train_res.products_skipped == 1

    # Verify registry state: 1 validated shared LightGBM + PROD_A linked to it + PROD_B seasonal_naive + rejected LGBM audit
    validated = store.get_latest_validated_models(_make_ctx(TENANT_ID))
    assert validated[PROD_A].model_family == "lightgbm"
    assert validated[PROD_A].shared_model_id is not None
    artifact_path = validated[PROD_A].effective_artifact_path
    assert artifact_path is not None
    assert artifact_path.startswith(f"models/{TENANT_ID}/")
    assert validated[PROD_A].feature_set_version == FEATURE_SET_VERSION

    assert validated[PROD_B].model_family == "seasonal_naive"
    assert validated[PROD_B].feature_set_version is None

    rejected_lgbms = [
        r
        for (tid, _), r in store.models.items()
        if tid == TENANT_ID and r["product_id"] == PROD_B and r["status"] == "rejected"
    ]
    assert len(rejected_lgbms) == 1

    # --- Phase 5: Multi-Step Recursive Inference + OQ-7 Branch Routing ---
    forecaster = TenantForecaster(
        data_reader=store,
        model_registry_repo=store,
        forecast_repo=store,
        artifact_store=artifact_store,
    )
    records, failed = forecaster.forecast_series_records(
        _make_ctx(TENANT_ID, business_today=cutoff + timedelta(days=1)),
        origin_date=cutoff,
    )
    assert failed == {}
    by_series = {SeriesKey(r.branch_id, r.product_id): r for r in records}
    assert set(by_series.keys()) == {
        SeriesKey(BRANCH_A, PROD_A),
        SeriesKey(BRANCH_B, PROD_A),
        SeriesKey(BRANCH_C, PROD_A),
        SeriesKey(BRANCH_A, PROD_B),
    }

    # Mature branch A -> LightGBM, feature_set_version=1, cold_start=False
    fc_a1 = by_series[SeriesKey(BRANCH_A, PROD_A)]
    assert fc_a1.feature_set_version == FEATURE_SET_VERSION
    assert fc_a1.cold_start is False
    assert fc_a1.quality_flags == ()
    assert len(fc_a1.points) == 14
    for pt in fc_a1.points:
        assert Decimal("0") <= pt.confidence_low <= pt.predicted_demand <= pt.confidence_high

    # New branch B (14d) -> OQ-7 Option A: shared LightGBM + cold_start flag + low confidence
    fc_a2 = by_series[SeriesKey(BRANCH_B, PROD_A)]
    assert fc_a2.feature_set_version == FEATURE_SET_VERSION
    assert fc_a2.cold_start is True
    assert fc_a2.quality_flags == ("cold_start",)
    assert fc_a2.forecast_confidence == "low"

    # Brand-new branch C (3d < 7) -> OQ-7 fallback to seasonal_naive
    fc_a3 = by_series[SeriesKey(BRANCH_C, PROD_A)]
    assert fc_a3.feature_set_version is None
    assert fc_a3.cold_start is True
    assert set(fc_a3.quality_flags) == {"cold_start", "fallback_model"}
    assert fc_a3.forecast_confidence == "low"

    # --- Fail-closed fallback 1: tampered artifact on disk ---
    artifact_disk_path = tmp_path / artifact_path
    artifact_disk_path.write_bytes(b"corrupted-by-tampering")

    tampered_records, tampered_failed = forecaster.forecast_series_records(
        _make_ctx(TENANT_ID, business_today=cutoff + timedelta(days=1)),
        origin_date=cutoff,
        product_ids=[PROD_A],
    )
    assert tampered_failed == {}
    tampered_a1 = [r for r in tampered_records if r.branch_id == BRANCH_A][0]
    assert tampered_a1.feature_set_version is None
    assert "fallback_model" in tampered_a1.quality_flags
    assert tampered_a1.forecast_confidence == "low"


def test_phase5_feature_set_mismatch_falls_back_cleanly(tmp_path: Path) -> None:
    artifact_store = LocalFilesystemArtifactStore(tmp_path)
    store = InMemoryForecastStore()
    start = date(2026, 6, 1)
    num_days = 112
    cutoff = start + timedelta(days=num_days - 1)
    rows, cal = _flu_wave_rows(
        start=start, num_days=num_days, branch_id=BRANCH_A, product_id=PROD_A
    )
    store.seed_features(TENANT_ID, rows)
    store.calendar_by_tenant[TENANT_ID] = cal

    trainer = TenantTrainer(
        data_reader=store,
        training_run_repo=store,
        model_registry_repo=store,
        evaluation_repo=store,
        artifact_store=artifact_store,
        hyperparameters=_FAST_HP,
    )
    trainer.train(_make_ctx(TENANT_ID), TrainingRequest(cutoff, [PROD_A], "nightly"))

    # Inject a v2 feature row for origin_date + 1 -> must fail closed for LightGBM and fall back!
    store.seed_features(
        TENANT_ID,
        [
            make_feature_row(
                feature_date=cutoff + timedelta(days=1),
                y_units=None,
                y_status="future",
                branch_id=BRANCH_A,
                product_id=PROD_A,
                feature_set_version=2,
            )
        ],
    )
    forecaster = TenantForecaster(
        data_reader=store,
        model_registry_repo=store,
        forecast_repo=store,
        artifact_store=artifact_store,
    )
    records, failed = forecaster.forecast_series_records(
        _make_ctx(TENANT_ID), origin_date=cutoff, product_ids=[PROD_A]
    )
    assert failed == {}
    assert len(records) == 1
    assert records[0].feature_set_version is None
    assert "fallback_model" in records[0].quality_flags
    assert records[0].forecast_confidence == "low"


def test_phase4_two_tenant_artifact_isolation(tmp_path: Path) -> None:
    artifact_store = LocalFilesystemArtifactStore(tmp_path)
    store = InMemoryForecastStore()
    start = date(2026, 6, 1)
    num_days = 112
    cutoff = start + timedelta(days=num_days - 1)

    for tenant_id, uplift in ((TENANT_ID, 20.0), (TENANT_B, 50.0)):
        rows, cal = _flu_wave_rows(
            start=start,
            num_days=num_days,
            branch_id=BRANCH_A,
            product_id=PROD_A,
            tenant_id=tenant_id,
            uplift=uplift,
        )
        store.seed_features(tenant_id, rows)
        store.calendar_by_tenant[tenant_id] = cal

    trainer = TenantTrainer(
        data_reader=store,
        training_run_repo=store,
        model_registry_repo=store,
        evaluation_repo=store,
        artifact_store=artifact_store,
        hyperparameters=_FAST_HP,
    )
    trainer.train(_make_ctx(TENANT_ID), TrainingRequest(cutoff, [PROD_A], "nightly"))
    trainer.train(_make_ctx(TENANT_B), TrainingRequest(cutoff, [PROD_A], "nightly"))

    val_a = store.get_latest_validated_models(_make_ctx(TENANT_ID))[PROD_A]
    val_b = store.get_latest_validated_models(_make_ctx(TENANT_B))[PROD_A]
    assert val_a.effective_artifact_path is not None
    assert val_b.effective_artifact_path is not None
    assert val_a.effective_artifact_path.startswith(f"models/{TENANT_ID}/")
    assert val_b.effective_artifact_path.startswith(f"models/{TENANT_B}/")
    assert val_a.effective_artifact_path != val_b.effective_artifact_path


def test_phase4_optional_product_specific_lightgbm_toggle(tmp_path: Path) -> None:
    artifact_store = LocalFilesystemArtifactStore(tmp_path)
    cfg = ForecastingConfig.from_rule_params(
        {"interval_method": "backtest_residual", "horizon_days": 14, "backtest_weeks": 4},
        enable_product_specific=True,
        min_product_specific_days=180,
    )
    store = InMemoryForecastStore(config=cfg)
    start = date(2026, 3, 1)
    num_days = 190
    cutoff = start + timedelta(days=num_days - 1)

    # PROD_A has opposite flu response from PROD_B so a product-specific model beats shared!
    rows_a, cal = _flu_wave_rows(
        start=start,
        num_days=num_days,
        branch_id=BRANCH_A,
        product_id=PROD_A,
        base=10.0,
        uplift=30.0,
    )
    rows_b, _ = _flu_wave_rows(
        start=start,
        num_days=num_days,
        branch_id=BRANCH_A,
        product_id=PROD_B,
        base=40.0,
        uplift=-30.0,
    )
    store.seed_features(TENANT_ID, rows_a + rows_b)
    store.calendar_by_tenant[TENANT_ID] = cal

    trainer = TenantTrainer(
        data_reader=store,
        training_run_repo=store,
        model_registry_repo=store,
        evaluation_repo=store,
        artifact_store=artifact_store,
        hyperparameters=_FAST_HP,
    )
    res = trainer.train(_make_ctx(TENANT_ID), TrainingRequest(cutoff, [PROD_A, PROD_B], "nightly"))
    assert res.status == "succeeded"
    assert res.products_trained == 2
