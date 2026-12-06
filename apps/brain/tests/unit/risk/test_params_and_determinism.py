"""Invalid parameters, determinism and independence from the caller's decimal context (BB-13)."""

from __future__ import annotations

from collections.abc import Mapping
from decimal import ROUND_DOWN, Decimal, localcontext
from typing import Any

import pytest
from brain.db.contracts_jsonb import RiskRuleParams
from engine_builders import ANOMALY, anomaly, risk_inputs, stock
from risk_helpers import ENGINE, PARAMS, stockout

from brain.ports import ConfigInvalid, RiskInputs
from brain.risk import StockoutRiskEngine


def _confidence(high: float) -> dict[str, float]:
    return {"low": 0.4, "medium": 0.7, "high": high}


@pytest.mark.parametrize(
    "params",
    [
        {"confidence_by_forecast": _confidence(1.5)},
        {"confidence_by_forecast": _confidence(-0.1)},
        {"margin_days": -1},
        {"bound_policy": "mean"},
    ],
    ids=["confidence-1.5", "confidence--0.1", "margin--1", "bound-mean"],
)
def test_invalid_params_mapping_raises_config_invalid(params: Mapping[str, Any]) -> None:
    with pytest.raises(ConfigInvalid) as raised:
        ENGINE.assess(risk_inputs(), params)
    assert raised.value.detail_code == "RISK_PARAMS_INVALID"


@pytest.mark.parametrize("high", [1.5, -0.1])
def test_out_of_range_confidence_in_params_object_raises_config_invalid(high: float) -> None:
    params = RiskRuleParams.model_validate({"confidence_by_forecast": _confidence(high)})
    with pytest.raises(ConfigInvalid) as raised:
        ENGINE.assess(risk_inputs(), params)
    assert raised.value.detail_code == "RISK_PARAMS_INVALID"


def test_params_accepted_as_rule_config_mapping() -> None:
    params: Mapping[str, Any] = {"margin_days": 2, "bound_policy": "median"}
    result = stockout(risk_inputs(), params)
    assert result is not None
    assert result.severity == "high"
    assert result == stockout(risk_inputs(), RiskRuleParams.model_validate(params))


def test_params_of_wrong_type_raise_type_error() -> None:
    with pytest.raises(TypeError):
        ENGINE.assess(risk_inputs(), 42)


_CASES: dict[str, RiskInputs] = {
    "amoxicillin": risk_inputs(),
    "huge-cover": risk_inputs(stock=stock(available="1000000000")),
    "upper-policy": risk_inputs(),
    "with-anomaly": risk_inputs(worst_open_anomaly=anomaly("high"), anomaly_event_id=ANOMALY),
}


@pytest.mark.parametrize("name", sorted(_CASES))
def test_same_inputs_give_equal_results_100_times(name: str) -> None:
    inputs = _CASES[name]
    first = ENGINE.assess(inputs, PARAMS)
    for _ in range(100):
        assert StockoutRiskEngine().assess(inputs, PARAMS) == first


@pytest.mark.parametrize("name", sorted(_CASES))
def test_results_do_not_depend_on_the_callers_decimal_context(name: str) -> None:
    inputs = _CASES[name]
    params = RiskRuleParams(bound_policy="upper") if name == "upper-policy" else PARAMS
    expected = ENGINE.assess(inputs, params)
    with localcontext() as ctx:
        ctx.prec = 3
        ctx.rounding = ROUND_DOWN
        got = ENGINE.assess(inputs, params)
        # The engine must not change the caller's context either.
        assert (ctx.prec, ctx.rounding) == (3, ROUND_DOWN)
    assert got == expected
    assert all(isinstance(r.confidence, Decimal) for r in got)
