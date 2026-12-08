"""PostgreSQL page writer for ingest.sales_fact and ingest.sales_day_coverage.

The caller supplies a SQLAlchemy session factory connected to brain_db. Every transaction
sets app.tenant_id locally; no tenant default is ever used. Sales and coverage are per ERP
branch (D-56): coverage is stated for each listed branch, and a row of an unlisted branch
refuses the whole page before any SQL runs.
"""

from __future__ import annotations

from collections.abc import Callable
from datetime import date, datetime
from uuid import UUID

from sqlalchemy import text
from sqlalchemy.orm import Session

from brain.ports import DailySalesRow, RunContext


class PostgresSalesPageWriter:
    def __init__(self, session_factory: Callable[[], Session]) -> None:
        self._session_factory = session_factory

    def persist_page(
        self,
        ctx: RunContext,
        rows: tuple[DailySalesRow, ...],
        *,
        source_mode: str,
        branch_ids: tuple[UUID, ...],
        final_watermark: datetime | None = None,
        incomplete_dates: tuple[date, ...] = (),
        rejected_rows: int = 0,
        coverage_from: date | None = None,
        coverage_to: date | None = None,
        final_page: bool = False,
    ) -> int:
        if source_mode not in {"poll", "reconcile", "backfill"}:
            raise ValueError("invalid_source_mode")
        if ctx.tenant_id is None:
            raise ValueError("tenant_id_required")
        now = ctx.now_utc
        if now.tzinfo is None or now.utcoffset() is None:
            raise ValueError("now_utc_must_be_timezone_aware")
        if (
            not ctx.actor_id
            or not isinstance(ctx.trace_id, str)
            or len(ctx.trace_id) != 32
            or any(char not in "0123456789abcdef" for char in ctx.trace_id)
        ):
            raise ValueError("verified_actor_and_trace_required")
        listed = set(branch_ids)
        if any(row.branch_id not in listed for row in rows):
            raise ValueError("row_branch_not_listed")
        # Coverage statements cross their dates with these branches; none listed, no coverage written.
        branches = list(dict.fromkeys(branch_ids))
        changed = 0
        with self._session_factory() as session, session.begin():
            session.execute(
                text(
                    "SELECT set_config('app.tenant_id', :tenant_id, true), "
                    "set_config('app.actor_id', :actor_id, true), "
                    "set_config('app.trace_id', :trace_id, true)"
                ),
                {
                    "tenant_id": str(ctx.tenant_id),
                    "actor_id": ctx.actor_id,
                    "trace_id": ctx.trace_id,
                },
            )
            for row in rows:
                if row.units_sold < 0 or row.units_returned < 0:
                    raise ValueError("sales_units_must_be_nonnegative")
                if row.net_units != row.units_sold - row.units_returned:
                    raise ValueError("net_units_mismatch")
                result = session.execute(
                    text("""
                        INSERT INTO ingest.sales_fact
                            (tenant_id, branch_id, product_id, sales_date, units_sold,
                             units_returned, net_units, day_status, is_complete,
                             source_updated_at, source_mode, polled_at)
                        VALUES
                            (:tenant_id, :branch_id, :product_id, :sales_date, :units_sold,
                             :units_returned, :net_units, :day_status, :is_complete,
                             :source_updated_at, :source_mode, :polled_at)
                        ON CONFLICT (tenant_id, branch_id, product_id, sales_date) DO UPDATE SET
                            units_sold = EXCLUDED.units_sold,
                            units_returned = EXCLUDED.units_returned,
                            net_units = EXCLUDED.net_units,
                            day_status = EXCLUDED.day_status,
                            is_complete = EXCLUDED.is_complete,
                            source_updated_at = EXCLUDED.source_updated_at,
                            source_mode = EXCLUDED.source_mode,
                            polled_at = EXCLUDED.polled_at
                        WHERE EXCLUDED.source_updated_at >= ingest.sales_fact.source_updated_at
                        RETURNING 1
                    """),
                    {
                        "tenant_id": ctx.tenant_id,
                        "branch_id": row.branch_id,
                        "product_id": row.product_id,
                        "sales_date": row.business_date,
                        "units_sold": row.units_sold,
                        "units_returned": row.units_returned,
                        "net_units": row.net_units,
                        "day_status": row.day_status,
                        "is_complete": row.complete,
                        "source_updated_at": row.source_updated_at,
                        "source_mode": source_mode,
                        "polled_at": now,
                    },
                )
                changed += len(result.fetchall())

            # Poll coverage is explicitly open until a reconcile/backfill verifies the day.
            if (
                source_mode == "poll"
                and branches
                and coverage_from is not None
                and coverage_to is not None
            ):
                session.execute(
                    text("""
                        INSERT INTO ingest.sales_day_coverage
                            (tenant_id, branch_id, business_date, status)
                        SELECT :tenant_id, listed.branch_id, generated_day::date, 'open'
                          FROM unnest(CAST(:branch_ids AS uuid[])) AS listed(branch_id)
                         CROSS JOIN generate_series(:coverage_from, :coverage_to, interval '1 day')
                               AS generated_days(generated_day)
                        ON CONFLICT (tenant_id, branch_id, business_date) DO NOTHING
                    """),
                    {
                        "tenant_id": ctx.tenant_id,
                        "branch_ids": branches,
                        "coverage_from": coverage_from,
                        "coverage_to": coverage_to,
                    },
                )

            # Rejected source rows make the returned coverage range non-authoritative.
            # Conservatively mark the range as a gap because the rejected row's date may be unknown.
            if (
                final_page
                and rejected_rows > 0
                and branches
                and coverage_from is not None
                and coverage_to is not None
            ):
                session.execute(
                    text("""
                        INSERT INTO ingest.sales_day_coverage
                            (tenant_id, branch_id, business_date, status, verified_via,
                             verified_at, gap_reason)
                        SELECT :tenant_id, listed.branch_id, generated_day::date, 'gap',
                               :verified_via, :verified_at, 'validation_failures'
                          FROM unnest(CAST(:branch_ids AS uuid[])) AS listed(branch_id)
                         CROSS JOIN generate_series(:coverage_from, :coverage_to, interval '1 day')
                               AS generated_days(generated_day)
                        ON CONFLICT (tenant_id, branch_id, business_date) DO UPDATE SET
                            status = 'gap', verified_via = EXCLUDED.verified_via,
                            verified_at = EXCLUDED.verified_at, gap_reason = 'validation_failures'
                    """),
                    {
                        "tenant_id": ctx.tenant_id,
                        "branch_ids": branches,
                        "coverage_from": coverage_from,
                        "coverage_to": coverage_to,
                        "verified_via": source_mode
                        if source_mode in {"reconcile", "backfill"}
                        else None,
                        "verified_at": now if source_mode in {"reconcile", "backfill"} else None,
                    },
                )

            # Explicitly record incomplete days. Never silently treat missing days as zero.
            for business_date in sorted(set(incomplete_dates)) if branches else ():
                session.execute(
                    text("""
                        INSERT INTO ingest.sales_day_coverage
                            (tenant_id, branch_id, business_date, status, verified_via,
                             verified_at, gap_reason)
                        SELECT :tenant_id, listed.branch_id, :business_date, 'gap',
                               :verified_via, :verified_at, 'erp_incomplete'
                          FROM unnest(CAST(:branch_ids AS uuid[])) AS listed(branch_id)
                        ON CONFLICT (tenant_id, branch_id, business_date) DO UPDATE SET
                            status = 'gap',
                            verified_via = EXCLUDED.verified_via,
                            verified_at = EXCLUDED.verified_at,
                            gap_reason = 'erp_incomplete'
                    """),
                    {
                        "tenant_id": ctx.tenant_id,
                        "branch_ids": branches,
                        "business_date": business_date,
                        "verified_via": source_mode
                        if source_mode in {"reconcile", "backfill"}
                        else None,
                        "verified_at": now if source_mode in {"reconcile", "backfill"} else None,
                    },
                )

            # A complete coverage range is only promoted on the final page of a full read.
            # Dates reported incomplete on this final page remain gaps.
            if (
                final_page
                and source_mode in {"reconcile", "backfill"}
                and rejected_rows == 0
                and branches
                and coverage_from is not None
                and coverage_to is not None
            ):
                incomplete = set(incomplete_dates)
                current = coverage_from
                while current <= coverage_to:
                    if current not in incomplete:
                        session.execute(
                            text("""
                                INSERT INTO ingest.sales_day_coverage
                                    (tenant_id, branch_id, business_date, status, verified_via,
                                     verified_at, gap_reason)
                                SELECT :tenant_id, listed.branch_id, :business_date, 'complete',
                                       :verified_via, :verified_at, NULL
                                  FROM unnest(CAST(:branch_ids AS uuid[])) AS listed(branch_id)
                                ON CONFLICT (tenant_id, branch_id, business_date) DO UPDATE SET
                                    status = 'complete',
                                    verified_via = EXCLUDED.verified_via,
                                    verified_at = EXCLUDED.verified_at,
                                    gap_reason = NULL
                            """),
                            {
                                "tenant_id": ctx.tenant_id,
                                "branch_ids": branches,
                                "business_date": current,
                                "verified_via": source_mode
                                if source_mode in {"reconcile", "backfill"}
                                else None,
                                "verified_at": now
                                if source_mode in {"reconcile", "backfill"}
                                else None,
                            },
                        )
                    current = date.fromordinal(current.toordinal() + 1)

            # Atomic with the final page's sales writes: poll watermark moves only when
            # every page has been read and the last page is being committed.
            if final_watermark is not None:
                session.execute(
                    text("""
                        INSERT INTO ingest.sync_checkpoint
                            (tenant_id, resource, high_watermark, last_status, updated_at)
                        VALUES (:tenant_id, 'sales_poll', :watermark, 'running', :now)
                        ON CONFLICT (tenant_id, resource) DO UPDATE SET
                            high_watermark = GREATEST(
                                COALESCE(ingest.sync_checkpoint.high_watermark, EXCLUDED.high_watermark),
                                EXCLUDED.high_watermark
                            ),
                            updated_at = EXCLUDED.updated_at
                    """),
                    {"tenant_id": ctx.tenant_id, "watermark": final_watermark, "now": now},
                )
        return changed
