"""The risk step uses the supplier's lead time when the ERP serves it (ERP Stage 3, D-54). Hand-written.

Branch B1 holds 100 units and sells 24 a day: 4.17 days of cover. With the tenant's configured lead time of 5 days the
risk is high; with the preferred supplier's 2 days it is low. A Stage 2 ERP (no supplier feed) keeps the configured one.
"""
from datetime import UTC, datetime, timedelta
from uuid import UUID

import pytest
from sqlalchemy import text

from brain.db.session import unit_of_work
from brain.intelligence.run import run as run_step
from harness import A, ctx
from ingestion.run import IngestionRunSettings
from integration.test_risk_reco_step import P1, add_forecast, set_lead_time
from tests.ingestion.fake_erp import FakeErp

B1 = UUID("e5000000-0000-4000-8000-000000000001")


@pytest.fixture(scope="module")
def setup(two_tenants, engine_for):
    worker, prov = engine_for("brain_worker"), engine_for("brain_provisioner")
    add_forecast(worker, B1, "24", origin=datetime.now(UTC).date() - timedelta(days=1))
    set_lead_time(prov, 5)
    yield worker
    worker.dispose()
    prov.dispose()


def current(worker):
    with unit_of_work(worker, ctx(A)) as s:
        return s.execute(text("""
            SELECT severity, lead_time_days, supplier_id FROM intel.risk_assessment
             WHERE branch_id = :b AND product_id = :p AND risk_type = 'stockout_risk' AND superseded_at IS NULL"""),
            {"b": B1, "p": P1}).mappings().one()


def run(worker, erp):
    settings = IngestionRunSettings(brain_worker_db_url="unused", brain_erp_base_url="http://erp.test",
                                    brain_erp_token=erp.token)
    return run_step(A, settings=settings, engine=worker, http_client=erp.client())


def test_stage_2_keeps_the_configured_lead_time(setup):
    erp = FakeErp()
    erp.add_stock(B1, P1, "100")
    summary = run(setup, erp)
    assert (summary["supplier_feed_unavailable"], summary["supplier_lead_times"]) == (1, 0)
    assert dict(current(setup)) == {"severity": "high", "lead_time_days": 5, "supplier_id": None}


def test_stage_3_uses_the_preferred_suppliers_lead_time(setup):
    erp = FakeErp()
    erp.add_stock(B1, P1, "100")
    erp.add_supplier(P1, 9, preferred=False)
    supplier = erp.add_supplier(P1, 2, preferred=True)
    summary = run(setup, erp)
    assert (summary["supplier_feed_unavailable"], summary["supplier_lead_times"]) == (0, 1)
    assert dict(current(setup)) == {"severity": "low", "lead_time_days": 2, "supplier_id": supplier}
