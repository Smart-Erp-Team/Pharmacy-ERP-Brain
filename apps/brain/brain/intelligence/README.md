# Risk and reorder-rule step

`step.py` wires the pure engines (`brain/risk`, BB-13, and `brain/recommendation`, BB-14) to real inputs and saves
their results per (tenant, branch, product) (D-52 to D-55). `run.py` runs it once for one tenant:

```bash
python -m brain.intelligence.run --tenant <uuid>     # BRAIN_WORKER_DB_URL and BRAIN_ERP_* set
```

| Input | Source |
|---|---|
| Demand | latest `intel.forecast` of the series (origin at most 2 days old): mean and total over the lead time, upper from `confidence_high` |
| Stock | live ERP `GET /api/v1/canonical/inventory?branch_id=`, locations of the branch summed (`ingestion/canonical_stock.py`) |
| Lead time | `platform.default_lead_time_days` (D-54); unset gives `LEAD_TIME_UNKNOWN` |
| Sigma | `feat.feature_daily.roll_std_28` of the day after the forecast origin |
| Freshness | `DATA_STALE` when no sales poll succeeded within 3 x `sales_poll_interval_seconds`: risks are saved, no reorder rule is suggested |
| Anomalies | none until BB-12 exists |

Saving follows the table specification: an unchanged risk (same severity, forecast and rule set, cover within 10
percent) only refreshes `last_confirmed_at`; otherwise a new version supersedes the current one. A suggested reorder
rule becomes the active `upsert_reorder_rule` recommendation (payload = the PUT `/canonical/configuration/reorder-rules`
arguments) and supersedes the previous one; it expires after `recommendation_ttl_hours`. Series that cannot be
assessed are counted by reason code in the JSON summary. `brain_db/tests/integration/test_risk_reco_step.py` covers
the whole path on PostgreSQL 16.

Note: `uq_risk_assessment__current` / `uq_recommendation__active` plus the immediate self foreign keys on
`superseded_by_id` mean a new version is inserted marked superseded by itself, the old row then points at it, and the
new row becomes current, all in one transaction. Making those foreign keys `DEFERRABLE` would remove that step.
