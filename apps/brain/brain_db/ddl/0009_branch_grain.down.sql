-- 0009_branch_grain downgrade: back to the 0008 grain. Branch values are dropped; branches are never merged.
ALTER TABLE ingest.sales_fact NO FORCE ROW LEVEL SECURITY;
ALTER TABLE ingest.sales_day_coverage NO FORCE ROW LEVEL SECURITY;
ALTER TABLE feat.feature_daily NO FORCE ROW LEVEL SECURITY;
ALTER TABLE intel.forecast NO FORCE ROW LEVEL SECURITY;
ALTER TABLE intel.anomaly_event NO FORCE ROW LEVEL SECURITY;
ALTER TABLE intel.risk_assessment NO FORCE ROW LEVEL SECURITY;
ALTER TABLE intel.recommendation NO FORCE ROW LEVEL SECURITY;
DO $do$ BEGIN
  IF EXISTS (SELECT 1 FROM ingest.sales_fact GROUP BY tenant_id, product_id, sales_date HAVING count(*) > 1) THEN
    RAISE EXCEPTION USING ERRCODE = 'check_violation', MESSAGE = '0009_branch_grain downgrade: ingest.sales_fact has rows of several branches under the 0008 key uq_sales_fact__tenant_product_date (tenant_id, product_id, sales_date); downgrading would merge branches (D-56)';
  END IF;
  IF EXISTS (SELECT 1 FROM ingest.sales_day_coverage GROUP BY tenant_id, business_date HAVING count(*) > 1) THEN
    RAISE EXCEPTION USING ERRCODE = 'check_violation', MESSAGE = '0009_branch_grain downgrade: ingest.sales_day_coverage has rows of several branches under the 0008 key pk_sales_day_coverage (tenant_id, business_date); downgrading would merge branches (D-56)';
  END IF;
  IF EXISTS (SELECT 1 FROM feat.feature_daily GROUP BY tenant_id, product_id, feature_date HAVING count(*) > 1) THEN
    RAISE EXCEPTION USING ERRCODE = 'check_violation', MESSAGE = '0009_branch_grain downgrade: feat.feature_daily has rows of several branches under the 0008 key pk_feature_daily (tenant_id, product_id, feature_date); downgrading would merge branches (D-56)';
  END IF;
  IF EXISTS (SELECT 1 FROM intel.forecast GROUP BY tenant_id, product_id, model_id, job_run_id HAVING count(*) > 1) THEN
    RAISE EXCEPTION USING ERRCODE = 'check_violation', MESSAGE = '0009_branch_grain downgrade: intel.forecast has rows of several branches under the 0008 key uq_forecast__run_product_model (tenant_id, product_id, model_id, job_run_id); downgrading would merge branches (D-56)';
  END IF;
  IF EXISTS (SELECT 1 FROM intel.anomaly_event GROUP BY tenant_id, product_id, observation_date, anomaly_type, detection_method HAVING count(*) > 1) THEN
    RAISE EXCEPTION USING ERRCODE = 'check_violation', MESSAGE = '0009_branch_grain downgrade: intel.anomaly_event has rows of several branches under the 0008 key uq_anomaly_event__natural_key (tenant_id, product_id, observation_date, anomaly_type, detection_method); downgrading would merge branches (D-56)';
  END IF;
  IF EXISTS (SELECT 1 FROM intel.risk_assessment WHERE superseded_at IS NULL GROUP BY tenant_id, product_id, risk_type HAVING count(*) > 1) THEN
    RAISE EXCEPTION USING ERRCODE = 'check_violation', MESSAGE = '0009_branch_grain downgrade: intel.risk_assessment has rows of several branches under the 0008 key uq_risk_assessment__current (tenant_id, product_id, risk_type); downgrading would merge branches (D-56)';
  END IF;
  IF EXISTS (SELECT 1 FROM intel.recommendation WHERE status = 'active' GROUP BY tenant_id, product_id, recommendation_type HAVING count(*) > 1) THEN
    RAISE EXCEPTION USING ERRCODE = 'check_violation', MESSAGE = '0009_branch_grain downgrade: intel.recommendation has rows of several branches under the 0008 key uq_recommendation__active (tenant_id, product_id, recommendation_type); downgrading would merge branches (D-56)';
  END IF;
  IF EXISTS (SELECT 1 FROM intel.recommendation WHERE NOT (recommendation_type IN ('create_purchase_order','review_anomaly'))) THEN
    RAISE EXCEPTION USING ERRCODE = 'check_violation', MESSAGE = '0009_branch_grain downgrade: intel.recommendation has rows of type upsert_reorder_rule, which the 0008 check ck_recommendation__type rejects; remove them first';
  END IF;
END $do$;

-- ---- ingest.sales_fact ----
ALTER TABLE ingest.sales_fact DROP CONSTRAINT uq_sales_fact__tenant_product_date;
ALTER TABLE ingest.sales_fact DROP COLUMN branch_id;
ALTER TABLE ingest.sales_fact ADD CONSTRAINT uq_sales_fact__tenant_product_date UNIQUE (tenant_id, product_id, sales_date);
COMMENT ON TABLE ingest.sales_fact IS 'Daily sales per product (product x business day), copied from the polled Canonical `DailySalesTotal`. The only persisted sales data in the Brain; aggregate, not per-sale-line. Every write is an absolute upsert keyed (tenant, product, date) that keeps the newest ERP `updated_at` (D-25), so re-reading a row is always harmless.';

-- ---- ingest.sales_day_coverage ----
ALTER TABLE ingest.sales_day_coverage DROP CONSTRAINT pk_sales_day_coverage;
DROP INDEX ingest.ix_sales_day_coverage__tenant_status_date;
ALTER TABLE ingest.sales_day_coverage DROP COLUMN branch_id;
ALTER TABLE ingest.sales_day_coverage ADD CONSTRAINT pk_sales_day_coverage PRIMARY KEY (tenant_id, business_date);
CREATE INDEX ix_sales_day_coverage__tenant_status_date ON ingest.sales_day_coverage (tenant_id, status, business_date);
COMMENT ON TABLE ingest.sales_day_coverage IS 'Per tenant-day statement of whether Brain sales data for that day is authoritative. Lets the feature job distinguish a TRUE zero-sales day from a MISSING day (source rule: never treat missing days as zero silently).';

-- ---- feat.feature_daily ----
ALTER TABLE feat.feature_daily DROP CONSTRAINT pk_feature_daily;
ALTER TABLE feat.feature_daily DROP COLUMN branch_id;
ALTER TABLE feat.feature_daily ADD CONSTRAINT pk_feature_daily PRIMARY KEY (tenant_id, product_id, feature_date);
COMMENT ON TABLE feat.feature_daily IS 'One wide, typed feature row per (tenant, product, day). Single table serving training, backtesting, anomaly scoring and inference through `FeatureStore.get_features(product_id, date)`. Feature row for day d uses information from days < d only plus known-in-advance calendar data.';

-- ---- intel.forecast ----
ALTER TABLE intel.forecast DROP CONSTRAINT uq_forecast__run_product_model;
DROP INDEX intel.ix_forecast__tenant_product_generated;
ALTER TABLE intel.forecast DROP COLUMN branch_id;
ALTER TABLE intel.forecast ADD CONSTRAINT uq_forecast__run_product_model UNIQUE (tenant_id, product_id, model_id, job_run_id);
CREATE INDEX ix_forecast__tenant_product_generated ON intel.forecast (tenant_id, product_id, generated_at);
COMMENT ON TABLE intel.forecast IS 'Header of ONE forecast generation for one product by one model at one origin date. Daily values are in `forecast_point`. Never overwritten: each generation is kept so accuracy can be evaluated by lead time and audited.';

-- ---- intel.anomaly_event ----
ALTER TABLE intel.anomaly_event DROP CONSTRAINT uq_anomaly_event__natural_key;
DROP INDEX intel.ix_anomaly_event__tenant_product_date;
ALTER TABLE intel.anomaly_event DROP COLUMN branch_id;
ALTER TABLE intel.anomaly_event ADD CONSTRAINT uq_anomaly_event__natural_key UNIQUE (tenant_id, product_id, observation_date, anomaly_type, detection_method);
CREATE INDEX ix_anomaly_event__tenant_product_date ON intel.anomaly_event (tenant_id, product_id, observation_date);
COMMENT ON TABLE intel.anomaly_event IS 'A detected unusual observation (an unexplained deviation, NOT a confirmed incident) for a product-day, with expected vs observed, score, severity, structured reasons and provenance. Re-detection updates the same row.';

-- ---- intel.risk_assessment ----
DROP INDEX intel.uq_risk_assessment__current;
DROP INDEX intel.ix_risk_assessment__product_history;
ALTER TABLE intel.risk_assessment DROP COLUMN branch_id;
CREATE UNIQUE INDEX uq_risk_assessment__current ON intel.risk_assessment (tenant_id, product_id, risk_type) WHERE superseded_at IS NULL;
CREATE INDEX ix_risk_assessment__product_history ON intel.risk_assessment (tenant_id, product_id, calculated_at);
COMMENT ON TABLE intel.risk_assessment IS 'Deterministic risk result per product and risk type (stockout_risk, unusual_demand) with the exact inputs and rule version used. Versions are kept: a changed outcome inserts a new row and supersedes the old one, so recommendations keep pointing at the calculation they were based on.';

-- ---- intel.recommendation ----
DROP INDEX intel.uq_recommendation__active;
DROP INDEX intel.ix_recommendation__tenant_product_generated;
ALTER TABLE intel.recommendation DROP CONSTRAINT ck_recommendation__type;
ALTER TABLE intel.recommendation DROP COLUMN branch_id;
CREATE UNIQUE INDEX uq_recommendation__active ON intel.recommendation (tenant_id, product_id, recommendation_type) WHERE status = 'active';
CREATE INDEX ix_recommendation__tenant_product_generated ON intel.recommendation (tenant_id, product_id, generated_at);
ALTER TABLE intel.recommendation ADD CONSTRAINT ck_recommendation__type CHECK (recommendation_type IN ('create_purchase_order','review_anomaly'));
COMMENT ON TABLE intel.recommendation IS 'Deterministic, structured suggestion derived from a risk (e.g. order 100 units from supplier X). Separate from any ERP transaction: a recommendation is never an executed purchase order.';

ALTER TABLE ingest.sales_fact FORCE ROW LEVEL SECURITY;
ALTER TABLE ingest.sales_day_coverage FORCE ROW LEVEL SECURITY;
ALTER TABLE feat.feature_daily FORCE ROW LEVEL SECURITY;
ALTER TABLE intel.forecast FORCE ROW LEVEL SECURITY;
ALTER TABLE intel.anomaly_event FORCE ROW LEVEL SECURITY;
ALTER TABLE intel.risk_assessment FORCE ROW LEVEL SECURITY;
ALTER TABLE intel.recommendation FORCE ROW LEVEL SECURITY;
