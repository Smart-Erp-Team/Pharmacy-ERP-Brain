"""Which jobs are due for one tenant (BRAIN_CONTRACTS.md section 5.1). Pure, so it is unit-tested without a clock.

* ``sales_poll``   every ``platform.sales_poll_interval_seconds`` (default 300)
* ``intel_window`` every ``platform.intel_window_minutes`` (default 60)
* ``end_of_day``   once a day, at ``platform.end_of_day_run_local_time`` (default 02:00) in the tenant's timezone

"Every" is measured from the last start, so a slow run does not make the next one start at once. When
``end_of_day`` is due, ``intel_window`` is not run on the same tick: end_of_day runs it for all products.
"""

from __future__ import annotations

from collections.abc import Mapping
from datetime import datetime, time, timedelta
from typing import Any
from zoneinfo import ZoneInfo

from brain.ports import JobName


def end_of_day_moment(now: datetime, tz: ZoneInfo, local_time: str) -> datetime:
    """The most recent scheduled end_of_day start at or before ``now``."""
    hour, minute = (int(p) for p in local_time.split(":"))
    local_now = now.astimezone(tz)
    today = datetime.combine(local_now.date(), time(hour, minute), tzinfo=tz)
    return today if today <= local_now else today - timedelta(days=1)


def due_jobs(
    now: datetime,
    tz: ZoneInfo,
    platform: Mapping[str, Any],
    last_started: Mapping[JobName, datetime | None],
) -> list[JobName]:
    """Jobs to run now, in order. ``last_started`` comes from ``ingest.sync_checkpoint``."""
    poll_every = timedelta(seconds=int(platform.get("sales_poll_interval_seconds", 300)))
    window_every = timedelta(minutes=int(platform.get("intel_window_minutes", 60)))
    eod_at = end_of_day_moment(now, tz, str(platform.get("end_of_day_run_local_time", "02:00")))

    def every(job: JobName, interval: timedelta) -> bool:
        last = last_started.get(job)
        return last is None or now - last >= interval

    due: list[JobName] = []
    if every(JobName.SALES_POLL, poll_every):
        due.append(JobName.SALES_POLL)
    last_eod = last_started.get(JobName.END_OF_DAY)
    if last_eod is None or last_eod < eod_at:
        due.append(JobName.END_OF_DAY)
    elif every(JobName.INTEL_WINDOW, window_every):
        due.append(JobName.INTEL_WINDOW)
    return due
