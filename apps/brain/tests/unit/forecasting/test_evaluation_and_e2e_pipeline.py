from __future__ import annotations

from datetime import UTC, date, datetime, timedelta
from decimal import Decimal
from pathlib import Path
from uuid import UUID, uuid4

from brain.db.contracts_jsonb import (
    FeatureVector,
    RecommendationRuleParams,
    RiskRuleParams,
)
from forecasting.helpers import BRANCH_A, BRANCH_B, PROD_A, TENANT_ID, make_feature_row, make_obs
from forecasting.test_vertical_slice import InMemoryForecastStore, _make_ctx

from brain.features.builder import DailyFeatureBuilder
from brain.forecasting.artifacts import LocalFilesystemArtifactStore
from brain.forecasting.evaluation import (
    PostDeployEvaluationResult,
    PostDeployEvaluator,
    evaluate_model_drift,
)
from brain.forecasting.forecaster import TenantForecaster
from brain.forecasting.jobs import ForecastInferenceJobResult, run_forecasting_eod_steps
from brain.forecasting.models import LightGBMHyperparameters
from brain.forecasting.queries import ForecastReadService
from brain.forecasting.trainer import TenantTrainer
from brain.ports import (
    BranchStock,
    CalendarFlags,
    ForecastPoint,
    ProductInfo,
    SeriesKey,
    TrainingRequest,
    TrainingResult,
)
from brain.recommendation.engine import ReorderRuleEngine
from brain.risk.engine import StockoutRiskEngine

_FAST_HP = LightGBMHyperparameters(
    learning_rate=0.1,
    num_leaves=15,
    min_data_in_leaf=5,
    num_boost_round=40,
    random_state=42,
    num_threads=1,
)


def _seed_forecast_and_actuals(
    store: InMemoryForecastStore,
    *,
    origin_date: date,
    predicted_units: Decimal,
    actual_units_a: float,
    actual_units_b: float,
    backtest_wape: Decimal,
) -> UUID:
    ctx = _make_ctx(TENANT_ID, business_today=origin_date + timedelta(days=8))
    run_id = store.create_run(
        ctx,
        trigger="nightly",
        products_requested=1,
        feature_set_version=1,
        rule_config_id=None,
        config_snapshot={},
    )
    model_id = store.register_model(
        ctx,
        scope="product",
        product_id=PROD_A,
        shared_model_id=None,
        model_family="lightgbm",
        model_version=f"lgbm-eval-{uuid4().hex[:6]}",
        training_run_id=run_id,
        feature_set_version=1,
        trained_at=ctx.now_utc,
        train_data_start=origin_date - timedelta(days=60),
        train_data_end=origin_date,
        hyperparameters={},
        backtest_wape=backtest_wape,
        baseline_wape=Decimal("0.25000"),
        metrics={},
        status="validated",
        validated_at=ctx.now_utc,
    )
    pts = [
        ForecastPoint(
            target_date=origin_date + timedelta(days=step),
            predicted_demand=predicted_units,
            confidence_low=max(Decimal("0"), predicted_units - Decimal("2")),
            confidence_high=predicted_units + Decimal("2"),
        )
        for step in range(1, 8)
    ]
    for branch_id, actual_val in ((BRANCH_A, actual_units_a), (BRANCH_B, actual_units_b)):
        store.insert_forecast(
            ctx,
            branch_id=branch_id,
            product_id=PROD_A,
            model_id=model_id,
            job_run_id=ctx.run_id,
            origin_date=origin_date,
            generated_at=ctx.now_utc,
            horizon_days=7,
            trigger="nightly",
            forecast_confidence="high",
            cold_start=False,
            history_days=90,
            interval_method="backtest_residual",
            interval_coverage=Decimal("0.800"),
            feature_set_version=1,
            inputs_max_updated_at=ctx.now_utc,
            quality_flags=(),
            factors=(),
            points=pts,
        )
        store.seed_features(
            TENANT_ID,
            [
                make_feature_row(
                    feature_date=origin_date + timedelta(days=step),
                    y_units=actual_val,
                    branch_id=branch_id,
                    product_id=PROD_A,
                )
                for step in range(1, 8)
            ],
        )
    return model_id


def test_phase6_post_deploy_evaluation_detects_drift_and_is_idempotent() -> None:
    store = InMemoryForecastStore()
    origin = date(2026, 10, 24)
    # Forecast=10, realized=20 across both branches -> WAPE=0.50 > 1.5 * 0.10 -> degraded!
    model_id = _seed_forecast_and_actuals(
        store,
        origin_date=origin,
        predicted_units=Decimal("10.000"),
        actual_units_a=20.0,
        actual_units_b=20.0,
        backtest_wape=Decimal("0.10000"),
    )

    eval_ctx = _make_ctx(TENANT_ID, business_today=origin + timedelta(days=8))
    evaluator = PostDeployEvaluator(
        data_reader=store,
        evaluation_repo=store,
        model_registry_repo=store,
        window_days=7,
        min_obs=5,
    )
    res = evaluator.evaluate(eval_ctx)
    assert res.status == "succeeded"
    assert res.models_evaluated == 1
    assert res.evaluations_written == 1
    assert res.models_degraded == 1
    assert res.degraded_model_ids == (model_id,)
    assert res.reports[0].branches_evaluated == 2
    assert res.reports[0].wape == Decimal("0.500000")
    assert store.models[(TENANT_ID, model_id)]["status"] == "degraded"

    # Once degraded, ForecastReadService stops serving its forecasts immediately
    reader = ForecastReadService(store)
    assert reader.get_latest_forecast(eval_ctx, branch_id=BRANCH_A, product_id=PROD_A) is None

    # Re-running evaluation after model is already degraded writes zero duplicate rows
    replay = evaluator.evaluate(eval_ctx)
    assert replay.evaluations_written == 0
    assert len(store.evaluations) == 1


def test_phase6_evaluation_does_not_degrade_healthy_or_under_observed_models() -> None:
    store = InMemoryForecastStore()
    origin = date(2026, 10, 24)
    # Forecast=10, realized=11 -> WAPE = 1/11 = 0.0909 <= 1.5 * 0.10 -> healthy!
    model_id = _seed_forecast_and_actuals(
        store,
        origin_date=origin,
        predicted_units=Decimal("10.000"),
        actual_units_a=11.0,
        actual_units_b=11.0,
        backtest_wape=Decimal("0.10000"),
    )

    eval_ctx = _make_ctx(TENANT_ID, business_today=origin + timedelta(days=8))
    evaluator = PostDeployEvaluator(
        data_reader=store,
        evaluation_repo=store,
        model_registry_repo=store,
    )
    res1 = evaluator.evaluate(eval_ctx)
    assert res1.models_degraded == 0
    assert res1.evaluations_written == 1
    assert store.models[(TENANT_ID, model_id)]["status"] == "validated"

    # Idempotent re-run on same window for still-validated model adds zero duplicates!
    res2 = evaluator.evaluate(eval_ctx)
    assert res2.models_evaluated == 1
    assert res2.evaluations_written == 0
    assert len(store.evaluations) == 1

    # Pure guard: fewer than min_obs never degrades
    empty_report = evaluate_model_drift(
        model_id,
        [],
        window_start=origin + timedelta(days=1),
        window_end=origin + timedelta(days=7),
        degradation_wape_factor=Decimal("1.5"),
        min_obs=5,
    )
    assert empty_report.is_degraded is False
    assert empty_report.reason == "no_realized_observations"


def test_phase7_eod_dag_order_and_upstream_short_circuit_gate() -> None:
    events: list[str] = []
    ctx = _make_ctx(TENANT_ID)

    def _train(_c) -> TrainingResult:
        events.append("training")
        return TrainingResult(uuid4(), "succeeded", 1, 1, 0, 0, ())

    def _infer(_c) -> ForecastInferenceJobResult:
        events.append("forecast_inference")
        return ForecastInferenceJobResult("succeeded", date(2026, 10, 31), 2, 0, ())

    def _intel(_c) -> None:
        events.append("intel_window")

    def _eval(_c) -> PostDeployEvaluationResult:
        events.append("evaluation")
        return PostDeployEvaluator(
            data_reader=InMemoryForecastStore(),
            evaluation_repo=InMemoryForecastStore(),
            model_registry_repo=InMemoryForecastStore(),
        ).evaluate(ctx)

    # Normal EOD: training -> forecast_inference -> intel_window -> evaluation
    ok_res = run_forecasting_eod_steps(
        ctx,
        train_step=_train,
        inference_step=_infer,
        evaluation_step=_eval,
        upstream_features_ok=True,
        after_inference_hook=_intel,
    )
    assert ok_res.training_skipped is False
    assert events == ["training", "forecast_inference", "intel_window", "evaluation"]

    # Upstream failure gate: skips training, keeps yesterday's models for inference + eval
    events.clear()
    gated_res = run_forecasting_eod_steps(
        ctx,
        train_step=_train,
        inference_step=_infer,
        evaluation_step=_eval,
        upstream_features_ok=False,
        after_inference_hook=_intel,
    )
    assert gated_res.training_skipped is True
    assert gated_res.training is None
    assert events == ["forecast_inference", "intel_window", "evaluation"]


def test_phase7_end_to_end_amoxicillin_features_forecast_risk_recommendation(
    tmp_path: Path,
) -> None:
    """Full vertical slice: DailyFeatureBuilder -> LightGBM Train -> Forecast -> Risk -> Recommendation."""
    amox_id = PROD_A
    start = date(2026, 6, 1)
    num_days = 112
    cutoff = start + timedelta(days=num_days - 1)
    business_today = cutoff + timedelta(days=1)
    now_utc = datetime(2026, 9, 21, 2, 0, tzinfo=UTC)

    # 1. Build real branch observations & calendar flags (flu-driven Amoxicillin demand)
    observations = []
    calendar: dict[date, CalendarFlags] = {}
    for i in range(num_days):
        day = start + timedelta(days=i)
        is_flu = ((i // 7) % 2) == 1
        calendar[day] = CalendarFlags(day, is_holiday=False, is_ramadan=False, is_flu_season=is_flu)
        observations.append(
            make_obs(day, 30 if is_flu else 10, branch_id=BRANCH_A, product_id=amox_id)
        )
        observations.append(
            make_obs(day, 15 if is_flu else 5, branch_id=BRANCH_B, product_id=amox_id)
        )
    for step in range(1, 15):
        fday = cutoff + timedelta(days=step)
        is_flu = (((num_days - 1 + step) // 7) % 2) == 1
        calendar[fday] = CalendarFlags(
            fday, is_holiday=False, is_ramadan=False, is_flu_season=is_flu
        )

    # 2. Run REAL DailyFeatureBuilder (brain/features/builder.py) for both branches
    builder = DailyFeatureBuilder()
    all_dates = [start + timedelta(days=i) for i in range(num_days)] + [business_today]
    built_dicts = builder.build(
        history=observations,
        calendar=calendar,
        series=[SeriesKey(BRANCH_A, amox_id), SeriesKey(BRANCH_B, amox_id)],
        dates=all_dates,
        tenant_id=TENANT_ID,
        business_today=business_today,
        computed_at=now_utc,
        compute_mode="nightly_full",
    )
    feature_vectors = [
        FeatureVector.model_validate(
            {
                k: v
                for k, v in row.items()
                if k not in ("computed_at", "compute_mode", "inputs_max_updated_at")
            }
        )
        for row in built_dicts
    ]

    store = InMemoryForecastStore()
    store.seed_features(TENANT_ID, feature_vectors)
    store.calendar_by_tenant[TENANT_ID] = calendar
    artifact_store = LocalFilesystemArtifactStore(tmp_path)
    ctx = _make_ctx(TENANT_ID, business_today=business_today)

    # 3. Train & select model (LightGBM beats seasonal_naive on flu-driven Amoxicillin!)
    trainer = TenantTrainer(
        data_reader=store,
        training_run_repo=store,
        model_registry_repo=store,
        evaluation_repo=store,
        artifact_store=artifact_store,
        hyperparameters=_FAST_HP,
    )
    train_res = trainer.train(ctx, TrainingRequest(cutoff, [amox_id], "nightly"))
    assert train_res.status == "succeeded"
    assert train_res.products_trained == 1
    assert store.get_latest_validated_models(ctx)[amox_id].model_family == "lightgbm"

    # 4. Generate 14-day forecasts per branch
    forecaster = TenantForecaster(
        data_reader=store,
        model_registry_repo=store,
        forecast_repo=store,
        artifact_store=artifact_store,
    )
    forecasts, failed = forecaster.forecast_series_records(ctx, origin_date=cutoff)
    assert failed == {}
    assert len(forecasts) == 2

    # 5. Wire into REAL StockoutRiskEngine & ReorderRuleEngine via ForecastReadService
    reader = ForecastReadService(store)
    risk_engine = StockoutRiskEngine()
    reco_engine = ReorderRuleEngine(rule_version="recommendation-rules@1.0.0")
    amox_product = ProductInfo(
        product_id=amox_id,
        sku="AMOX-500",
        name="Amoxicillin 500mg",
        active=True,
        unit="box",
        preferred_supplier_id=None,
        pack_multiple=10,
        max_order_qty=None,
        source_updated_at=now_utc,
    )

    # Branch A has low stock (20 boxes) with 5-day lead time -> HIGH stockout risk + reorder rule!
    stock_a = BranchStock(
        branch_id=BRANCH_A,
        product_id=amox_id,
        available=Decimal("20"),
        current_reorder_point=None,
        as_of=now_utc,
    )
    risk_inputs_a = reader.build_risk_inputs(
        ctx,
        branch_id=BRANCH_A,
        product_id=amox_id,
        stock=stock_a,
        lead_time_days=5,
    )
    assert risk_inputs_a.forecast_id is not None
    assert risk_inputs_a.demand_per_day is not None and risk_inputs_a.demand_per_day > 0
    risks_a = risk_engine.assess(risk_inputs_a, RiskRuleParams())
    assert len(risks_a) == 1
    assert risks_a[0].risk_type == "stockout_risk"
    assert risks_a[0].severity == "high"

    reco_inputs_a = reader.build_recommendation_inputs(
        ctx,
        risk=risks_a[0],
        risk_assessment_id=uuid4(),
        product=amox_product,
        stock=stock_a,
        lead_time_days=5,
    )
    assert reco_inputs_a.sigma_daily is None  # OQ-3: skipped for now
    reco_a = reco_engine.recommend(reco_inputs_a, RecommendationRuleParams())
    assert reco_a.recommendation_type == "upsert_reorder_rule"
    assert reco_a.reorder_rule is not None
    assert reco_a.reorder_rule.branch_id == BRANCH_A
    assert reco_a.reorder_rule.reorder_point_base > 0
    assert reco_a.reorder_rule.reorder_quantity_base > 0

    # Branch B has ample stock (500 boxes) -> LOW stockout risk
    stock_b = BranchStock(
        branch_id=BRANCH_B,
        product_id=amox_id,
        available=Decimal("500"),
        current_reorder_point=None,
        as_of=now_utc,
    )
    risk_inputs_b = reader.build_risk_inputs(
        ctx,
        branch_id=BRANCH_B,
        product_id=amox_id,
        stock=stock_b,
        lead_time_days=5,
    )
    risks_b = risk_engine.assess(risk_inputs_b, RiskRuleParams())
    assert len(risks_b) == 1
    assert risks_b[0].severity == "low"

    # Anomaly input builder carries Branch A's expected_units and forecast_id
    anom_in = reader.build_anomaly_input(
        ctx,
        branch_id=BRANCH_A,
        product_id=amox_id,
        observation_date=business_today,
        observed_units=Decimal("80"),
        history=observations[-28:],
    )
    assert anom_in.forecast_id is not None
    assert anom_in.expected_units is not None
