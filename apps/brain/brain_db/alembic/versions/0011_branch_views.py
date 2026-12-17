"""insight and alert views carry branch_id (D-56)

Revision ID: 0011_branch_views
Revises: 0010_reorder_rule_writes

intel.v_insight_current and intel.v_alert_open gain a trailing branch_id column, so a reader can keep one branch's
rows apart. Views only: no row changes. The downgrade drops and rebuilds both views as 0003/0005/0007 left them.
"""
from brain.db.migrations_util import run_ddl

revision = "0011_branch_views"
down_revision = "0010_reorder_rule_writes"
branch_labels = None
depends_on = None


def upgrade() -> None:
    run_ddl("0011_branch_views.sql")


def downgrade() -> None:
    run_ddl("0011_branch_views.down.sql")
