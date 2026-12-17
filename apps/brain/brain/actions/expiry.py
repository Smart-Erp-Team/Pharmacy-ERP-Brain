"""The ``proposal_expiry`` step (BRAIN_CONTRACTS.md 3 and 5.1), run at the end of every ``intel_window``.

* pending proposals past ``expires_at``        -> ``expired`` (D-10)
* active recommendations past ``expires_at``   -> ``expired``
* attempts still ``started`` after ``ABANDONED_AFTER`` (the API process stopped during the ERP call) -> the
  attempt fails with an unknown outcome and the proposal moves ``executing`` -> ``failed``. A person can then
  approve again, which resends the same body with the same Idempotency-Key, so the ERP never writes twice (D-43).
  The worker never calls the ERP itself: it holds no approver token.

Every transition is also guarded by the database (brain_worker may only expire, or complete an execution, D-45).
"""

from __future__ import annotations

from datetime import timedelta
from typing import cast
from uuid import UUID

from sqlalchemy import text
from sqlalchemy.engine import Engine

from brain.worker_context import tenant_runtime

ABANDONED_AFTER = timedelta(minutes=15)


def run(tenant: UUID, *, engine: Engine) -> dict[str, int]:
    from brain.db.session import TenantContext, unit_of_work

    runtime = tenant_runtime(engine, tenant, "system:proposal_expiry")
    with unit_of_work(engine, cast(TenantContext, runtime.ctx)) as session:
        proposals = getattr(
            session.execute(
                text("""
            UPDATE agent.action_proposal SET status = 'expired', row_version = row_version + 1
             WHERE tenant_id = :t AND status = 'pending' AND expires_at <= now()"""),
                {"t": tenant},
            ),
            "rowcount",
            0,
        )
        recommendations = getattr(
            session.execute(
                text("""
            UPDATE intel.recommendation SET status = 'expired'
             WHERE tenant_id = :t AND status = 'active' AND expires_at <= now()"""),
                {"t": tenant},
            ),
            "rowcount",
            0,
        )
        stuck: list[UUID] = list(
            session.execute(
                text("""
                UPDATE agent.action_execution
                   SET status = 'failed', outcome_certainty = 'unknown', completed_at = now(),
                       error_code = 'ATTEMPT_ABANDONED',
                       error_message = 'the Brain stopped before the ERP answered; approve again to resend'
                 WHERE tenant_id = :t AND status = 'started' AND started_at <= now() - CAST(:after AS interval)
                RETURNING proposal_id"""),
                {"t": tenant, "after": f"{int(ABANDONED_AFTER.total_seconds())} seconds"},
            )
            .scalars()
            .all()
        )
        if stuck:
            session.execute(
                text("""
                UPDATE agent.action_proposal SET status = 'failed', row_version = row_version + 1
                 WHERE tenant_id = :t AND status = 'executing' AND id = ANY(CAST(:ids AS uuid[]))"""),
                {"t": tenant, "ids": list(stuck)},
            )
    return {
        "proposals_expired": int(proposals or 0),
        "recommendations_expired": int(recommendations or 0),
        "attempts_abandoned": len(stuck),
    }
