"""The schedule (which jobs are due) and the runner's pure parts: error codes and the job_run JSON line."""

from __future__ import annotations

from datetime import UTC, datetime, timedelta
from uuid import uuid4
from zoneinfo import ZoneInfo

from brain.jobs.runner import JobRunner, error_code
from brain.jobs.schedule import due_jobs, end_of_day_moment
from brain.ports import DependencyUnavailable, JobName, JobResult, Unauthorized
from tests.contract.test_ai_output_fixtures import _validator

CAIRO = ZoneInfo("Africa/Cairo")
PLATFORM = {
    "sales_poll_interval_seconds": 300,
    "intel_window_minutes": 60,
    "end_of_day_run_local_time": "02:00",
}
NOW = datetime(2026, 12, 17, 12, 0, tzinfo=UTC)  # 14:00 in Cairo


def test_a_new_tenant_polls_and_closes_the_day_at_once():
    assert due_jobs(NOW, CAIRO, PLATFORM, {}) == [JobName.SALES_POLL, JobName.END_OF_DAY]


def test_intervals_are_measured_from_the_last_start():
    eod_done = end_of_day_moment(NOW, CAIRO, "02:00") + timedelta(minutes=5)
    last = {
        JobName.SALES_POLL: NOW - timedelta(seconds=299),
        JobName.INTEL_WINDOW: NOW - timedelta(minutes=59),
        JobName.END_OF_DAY: eod_done,
    }
    assert due_jobs(NOW, CAIRO, PLATFORM, last) == []
    last[JobName.SALES_POLL] = NOW - timedelta(seconds=300)
    last[JobName.INTEL_WINDOW] = NOW - timedelta(minutes=60)
    assert due_jobs(NOW, CAIRO, PLATFORM, last) == [JobName.SALES_POLL, JobName.INTEL_WINDOW]


def test_end_of_day_runs_once_after_the_local_time_and_replaces_the_window():
    moment = end_of_day_moment(NOW, CAIRO, "02:00")
    assert moment == datetime(2026, 12, 17, 2, 0, tzinfo=CAIRO)
    before_midnight = datetime(2026, 12, 16, 23, 0, tzinfo=UTC)  # 01:00 on the 17th in Cairo
    assert end_of_day_moment(before_midnight, CAIRO, "02:00") == datetime(
        2026, 12, 16, 2, 0, tzinfo=CAIRO
    )
    last = {
        JobName.SALES_POLL: NOW,
        JobName.INTEL_WINDOW: NOW - timedelta(hours=3),
        JobName.END_OF_DAY: moment - timedelta(minutes=1),
    }  # yesterday's run
    assert due_jobs(NOW, CAIRO, PLATFORM, last) == [JobName.END_OF_DAY]


def test_error_codes_are_stable_and_never_carry_messages():
    assert error_code(DependencyUnavailable("erp down at http://x")) == "DEPENDENCY_UNAVAILABLE"
    assert error_code(Unauthorized("x")) == "UNAUTHORIZED"
    assert error_code(RuntimeError("SELECT secret")) == "INTERNAL_ERROR"


def test_the_job_run_line_matches_the_contract():
    start = NOW
    step = JobResult(
        uuid4(), JobName.TRAINING, "schedule", "partial", start, start, {"products_trained": 2}
    )
    result = JobResult(
        uuid4(),
        JobName.END_OF_DAY,
        "schedule",
        "partial",
        start,
        start + timedelta(minutes=3),
        {"steps_succeeded": 5},
        None,
        (step,),
    )
    document = JobRunner.as_json(result)
    errors = list(_validator("schemas/brain/job_run.schema.json").iter_errors(document))
    assert errors == [], [e.message for e in errors]
    assert document["started_at"].endswith("Z")
    failed = JobRunner.as_json(
        JobResult(
            uuid4(),
            JobName.SALES_POLL,
            "run_now",
            "failed",
            start,
            start,
            {},
            "DEPENDENCY_UNAVAILABLE",
        )
    )
    assert list(_validator("schemas/brain/job_run.schema.json").iter_errors(failed)) == []
