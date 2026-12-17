"""ERP reorder-rule writes recorded on executions (D-52), applied by migration 0010. Hand-maintained.

An approved `upsert_reorder_rule` proposal is executed with PUT /api/v1/canonical/configuration/reorder-rules. The
ERP answers with the id of the reorder rule it created or updated, which the execution row keeps as its external
reference. Until 0010 the only reference type allowed was `purchase_order` (ERP Stage 3).

Same precedent as spec_branch_grain.py: the frozen definitions (spec_agent.py) are never rewritten; gen_core applies
this delta to copies, and 0010 (up and down) is generated as the difference.
"""

TABLE = "agent.action_execution"

CHECK_REWRITES = {
    "ck_action_execution__ref_type":
        "external_ref_type IS NULL OR external_ref_type IN ('purchase_order','reorder_rule')",
}

COLUMN_DESC = {
    "external_ref_type": "Kind of ERP object written: reorder_rule (D-52) or purchase_order (ERP Stage 3).",
    "external_ref_id": "ERP id of that object (the reorder rule id returned by the ERP, or the purchase order id).",
}
