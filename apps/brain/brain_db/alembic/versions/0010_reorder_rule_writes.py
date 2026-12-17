"""executions record the ERP reorder rule they wrote (D-52)

Revision ID: 0010_reorder_rule_writes
Revises: 0009_branch_grain

An approved upsert_reorder_rule proposal is executed with PUT /api/v1/canonical/configuration/reorder-rules and its
execution keeps the reorder rule id the ERP returned. Widens ck_action_execution__ref_type; no row can fail. The
downgrade keeps every row: it refuses, changing nothing, while an execution records a reorder rule.
"""
from brain.db.migrations_util import run_ddl

revision = "0010_reorder_rule_writes"
down_revision = "0009_branch_grain"
branch_labels = None
depends_on = None


def upgrade() -> None:
    run_ddl("0010_reorder_rule_writes.sql")


def downgrade() -> None:
    run_ddl("0010_reorder_rule_writes.down.sql")
