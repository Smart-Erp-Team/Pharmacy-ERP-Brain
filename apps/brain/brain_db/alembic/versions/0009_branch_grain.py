"""branch as the base grain of sales, coverage, features, forecasts, anomalies, risk and recommendations (D-56)

Revision ID: 0009_branch_grain
Revises: 0008_least_privilege

Additive on purpose: 0001-0008 keep their original DDL and 0009 adds branch_id and widens the keys, so fresh
databases and databases already at 0008 end in the same state. The upgrade refuses to run while any of the seven
tables holds rows, because no branch is inferred: re-ingest after upgrading.
"""
from brain.db.migrations_util import guard_destructive_downgrade, run_ddl

revision = "0009_branch_grain"
down_revision = "0008_least_privilege"
branch_labels = None
depends_on = None


def upgrade() -> None:
    run_ddl("0009_branch_grain.sql")


def downgrade() -> None:
    guard_destructive_downgrade()
    # Drops branch_id and restores the 0008 keys. Refuses, changing nothing, if two branches would merge under a 0008
    # key or a recommendation has a type the 0008 check rejects.
    run_ddl("0009_branch_grain.down.sql")
