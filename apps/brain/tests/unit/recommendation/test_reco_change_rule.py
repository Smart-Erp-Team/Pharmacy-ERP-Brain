"""When to leave the branch's reorder rule alone (BB-14, D-55).

A rule is suggested only when the branch has no comparable rule or the new reorder point moves by at least
min_change_ratio. The decision uses the exact ratio; the calculation records it to four decimals. Only the
reorder point is compared: the ERP's current reorder quantity is not an input.

Amoxicillin: new reorder point 144, minimum change 0.10 unless stated.
"""

from __future__ import annotations

from dataclasses import dataclass, field
from decimal import Decimal
from typing import Any

import pytest
from brain.db.contracts_jsonb import RecommendationRuleParams, ReorderRuleCalculation
from engine_builders import stock
from reco_helpers import ENGINE, PARAMS, product, rec_inputs

UNCHANGED = "RULE_UNCHANGED"
SUGGEST = "upsert_reorder_rule"


@dataclass(frozen=True)
class Row:
    name: str
    current: str | None
    outcome: str
    change_ratio: str | None
    overrides: dict[str, Any] = field(default_factory=dict)
    params: RecommendationRuleParams = field(default_factory=lambda: PARAMS)


ROWS = [
    # Rows the engine already decided this way before BB-14 hardening.
    Row("no-current-rule", None, SUGGEST, None),
    Row("identical", "144", UNCHANGED, "0.0000"),
    Row("6.7-percent", "135", UNCHANGED, "0.0667"),
    Row("20-percent", "120", SUGGEST, "0.2000"),
    Row("exactly-10-percent", "160", SUGGEST, "0.1000"),
    Row("current-0-new-above-0", "0", SUGGEST, None),
    Row("140-percent", "60", SUGGEST, "1.4000"),
    Row(
        "custom-min-change-5-percent",
        "135",
        SUGGEST,
        "0.0667",
        params=RecommendationRuleParams(min_change_ratio=0.05),
    ),
    # New behaviour.
    Row("just-below-10-percent-shown-as-0.1000", "159.995", UNCHANGED, "0.1000"),
    Row(
        "current-0-new-0",
        "0",
        UNCHANGED,
        None,
        overrides={"lead_time_days": 0, "sigma_daily": Decimal("0")},
    ),
    Row(
        "only-quantity-differs", "144", UNCHANGED, "0.0000", overrides={"product": product(pack=50)}
    ),
]


def _run(row: Row) -> Any:
    inputs = rec_inputs(stock=stock(reorder_point=row.current), **row.overrides)
    return ENGINE.recommend(inputs, row.params)


@pytest.mark.parametrize("row", ROWS, ids=lambda r: r.name)
def test_suggest_only_when_the_reorder_point_moves_enough(row: Row) -> None:
    result = _run(row)
    if row.outcome == SUGGEST:
        assert result.recommendation_type == SUGGEST
        assert result.reorder_rule is not None
        assert result.unavailable_reasons == []
    else:
        assert result.recommendation_type is None
        assert result.reorder_rule is None
        assert result.unavailable_reasons == [UNCHANGED]


@pytest.mark.parametrize("row", ROWS, ids=lambda r: r.name)
def test_change_ratio_is_recorded_to_four_decimals(row: Row) -> None:
    calc = _run(row).calculation
    assert calc is not None
    ratio = calc["change_ratio"]
    if row.change_ratio is None:
        assert ratio is None
    else:
        assert isinstance(ratio, Decimal)
        assert str(ratio) == row.change_ratio


@pytest.mark.parametrize("row", [r for r in ROWS if r.outcome == UNCHANGED], ids=lambda r: r.name)
def test_unchanged_result_keeps_the_full_calculation(row: Row) -> None:
    result = _run(row)
    calc = result.calculation
    assert calc is not None
    ReorderRuleCalculation.model_validate(calc)
    assert calc["current_reorder_point"] == (None if row.current is None else Decimal(row.current))
    assert calc["min_change_ratio"] == Decimal(str(row.params.min_change_ratio))
    assert [rule["rule"] for rule in calc["rules"]] == ["safety_stock"]


def test_a_new_reorder_quantity_alone_does_not_trigger_a_suggestion() -> None:
    result = _run(
        Row("pack-50", "144", UNCHANGED, "0.0000", overrides={"product": product(pack=50)})
    )
    assert result.unavailable_reasons == [UNCHANGED]
    assert result.calculation is not None
    assert result.calculation["reorder_point"] == Decimal("144")
    assert result.calculation["reorder_quantity"] == Decimal("200")  # 24 * 7 = 168 -> pack 50
