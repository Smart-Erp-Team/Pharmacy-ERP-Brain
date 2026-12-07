"""Reorder-rule engine: configuration errors, determinism and exact decimals (BB-14, D-55)."""

from __future__ import annotations

from collections.abc import Mapping
from decimal import ROUND_DOWN, Decimal, localcontext
from typing import Any

import pytest
from brain.db.contracts_jsonb import RecommendationRuleParams
from reco_helpers import ENGINE, PARAMS, rec_inputs

from brain.ports import ConfigInvalid, RecommendationInputs
from brain.recommendation import ReorderRuleEngine


@pytest.mark.parametrize(
    "params",
    [
        {"service_level_z": -1},
        {"safety_stock_days": -1},
        {"order_cycle_days": 0},
        {"min_change_ratio": 1.5},
        {"reorder_everything": True},
    ],
    ids=["z--1", "safety-days--1", "order-cycle-0", "min-change-1.5", "unknown-key"],
)
def test_invalid_params_mapping_raises_config_invalid(params: Mapping[str, Any]) -> None:
    with pytest.raises(ConfigInvalid) as raised:
        ENGINE.recommend(rec_inputs(), params)
    assert raised.value.detail_code == "RECOMMENDATION_PARAMS_INVALID"


def test_params_of_wrong_type_raise_type_error() -> None:
    with pytest.raises(TypeError):
        ENGINE.recommend(rec_inputs(), 42)


def test_params_accepted_as_rule_config_mapping() -> None:
    mapping: Mapping[str, Any] = {"order_cycle_days": 14, "min_change_ratio": 0.1}
    result = ENGINE.recommend(rec_inputs(), mapping)
    assert result.reorder_rule is not None
    assert result.reorder_rule.reorder_quantity_base == Decimal("340")  # 24 * 14 = 336 -> pack 10
    assert result == ENGINE.recommend(
        rec_inputs(), RecommendationRuleParams.model_validate(mapping)
    )


def test_empty_rule_version_raises_config_invalid() -> None:
    with pytest.raises(ConfigInvalid) as raised:
        ReorderRuleEngine("")
    assert raised.value.detail_code == "RECOMMENDATION_PARAMS_INVALID"


_CASES: dict[str, tuple[RecommendationInputs, RecommendationRuleParams]] = {
    "fallback": (rec_inputs(), PARAMS),
    "sigma": (rec_inputs(sigma_daily=Decimal("6.3")), PARAMS),
    "sigma-custom-params": (
        rec_inputs(sigma_daily=Decimal("6.3")),
        RecommendationRuleParams(service_level_z=2.33, order_cycle_days=10),
    ),
    "missing-stock": (rec_inputs(stock=None), PARAMS),
}


@pytest.mark.parametrize("name", sorted(_CASES))
def test_same_inputs_give_equal_results_100_times(name: str) -> None:
    inputs, params = _CASES[name]
    first = ENGINE.recommend(inputs, params)
    for _ in range(100):
        assert ReorderRuleEngine("recommendation-rules@1.1.0").recommend(inputs, params) == first


@pytest.mark.parametrize("name", sorted(_CASES))
def test_results_do_not_depend_on_the_callers_decimal_context(name: str) -> None:
    inputs, params = _CASES[name]
    expected = ENGINE.recommend(inputs, params)
    with localcontext() as ctx:
        ctx.prec = 3
        ctx.rounding = ROUND_DOWN
        got = ENGINE.recommend(inputs, params)
        # The engine must not change the caller's context either.
        assert (ctx.prec, ctx.rounding) == (3, ROUND_DOWN)
    assert got == expected


def test_sigma_safety_stock_is_exact_under_a_low_precision_caller() -> None:
    # ceil(1.65 * 6.3 * sqrt(5)) = ceil(23.24...) = 24; at 3 digits rounding down it would be 23.
    with localcontext() as ctx:
        ctx.prec = 3
        ctx.rounding = ROUND_DOWN
        result = ENGINE.recommend(rec_inputs(sigma_daily=Decimal("6.3")), PARAMS)
    assert result.calculation is not None
    assert result.calculation["safety_stock"] == Decimal("24")


def _floats(value: object) -> list[object]:
    if isinstance(value, float):
        return [value]
    if isinstance(value, Mapping):
        return [f for v in value.values() for f in _floats(v)]
    if isinstance(value, list | tuple):
        return [f for v in value for f in _floats(v)]
    return []


@pytest.mark.parametrize("name", ["fallback", "sigma", "sigma-custom-params"])
def test_no_float_in_the_calculation(name: str) -> None:
    inputs, params = _CASES[name]
    result = ENGINE.recommend(inputs, params)
    assert result.calculation is not None
    assert _floats(result.calculation) == []
