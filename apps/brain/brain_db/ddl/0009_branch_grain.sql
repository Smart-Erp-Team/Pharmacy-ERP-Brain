-- 0009_branch_grain (D-56): branch is the base grain of sales, coverage, features, forecasts, anomalies, risk
-- and recommendations. Additive: 0001-0008 unchanged. branch_id is the ERP branch id (no table, no foreign key).
-- Refuses to run while any of the seven tables holds rows: no branch is inferred; re-ingest after upgrading.
-- FORCE row-level security also binds the owner, so it is lifted for the emptiness check and restored at once;
-- a refusal rolls back the whole revision.
DO $do$
DECLARE nonempty text[] := ARRAY[]::text[];
BEGIN
  ALTER TABLE ingest.sales_fact NO FORCE ROW LEVEL SECURITY;
  ALTER TABLE ingest.sales_day_coverage NO FORCE ROW LEVEL SECURITY;
  ALTER TABLE feat.feature_daily NO FORCE ROW LEVEL SECURITY;
  ALTER TABLE intel.forecast NO FORCE ROW LEVEL SECURITY;
  ALTER TABLE intel.anomaly_event NO FORCE ROW LEVEL SECURITY;
  ALTER TABLE intel.risk_assessment NO FORCE ROW LEVEL SECURITY;
  ALTER TABLE intel.recommendation NO FORCE ROW LEVEL SECURITY;
  IF EXISTS (SELECT 1 FROM ingest.sales_fact) THEN nonempty := nonempty || 'ingest.sales_fact'::text; END IF;
  IF EXISTS (SELECT 1 FROM ingest.sales_day_coverage) THEN nonempty := nonempty || 'ingest.sales_day_coverage'::text; END IF;
  IF EXISTS (SELECT 1 FROM feat.feature_daily) THEN nonempty := nonempty || 'feat.feature_daily'::text; END IF;
  IF EXISTS (SELECT 1 FROM intel.forecast) THEN nonempty := nonempty || 'intel.forecast'::text; END IF;
  IF EXISTS (SELECT 1 FROM intel.anomaly_event) THEN nonempty := nonempty || 'intel.anomaly_event'::text; END IF;
  IF EXISTS (SELECT 1 FROM intel.risk_assessment) THEN nonempty := nonempty || 'intel.risk_assessment'::text; END IF;
  IF EXISTS (SELECT 1 FROM intel.recommendation) THEN nonempty := nonempty || 'intel.recommendation'::text; END IF;
  ALTER TABLE ingest.sales_fact FORCE ROW LEVEL SECURITY;
  ALTER TABLE ingest.sales_day_coverage FORCE ROW LEVEL SECURITY;
  ALTER TABLE feat.feature_daily FORCE ROW LEVEL SECURITY;
  ALTER TABLE intel.forecast FORCE ROW LEVEL SECURITY;
  ALTER TABLE intel.anomaly_event FORCE ROW LEVEL SECURITY;
  ALTER TABLE intel.risk_assessment FORCE ROW LEVEL SECURITY;
  ALTER TABLE intel.recommendation FORCE ROW LEVEL SECURITY;
  IF cardinality(nonempty) > 0 THEN
    RAISE EXCEPTION USING ERRCODE = 'check_violation', MESSAGE = '0009_branch_grain: tables hold rows, re-ingest after upgrading (no branch is inferred, D-56): ' || array_to_string(nonempty, ', ');
  END IF;
END $do$;

-- ---- ingest.sales_fact ----
ALTER TABLE ingest.sales_fact DROP CONSTRAINT uq_sales_fact__tenant_product_date;
ALTER TABLE ingest.sales_fact ADD COLUMN branch_id UUID NOT NULL;
COMMENT ON COLUMN ingest.sales_fact.branch_id IS 'ERP branch id (Canonical `branch_id`, D-56). External reference owned by the ERP; not a foreign key and not validated by the Brain.';
ALTER TABLE ingest.sales_fact ADD CONSTRAINT uq_sales_fact__tenant_product_date UNIQUE (tenant_id, branch_id, product_id, sales_date);
COMMENT ON TABLE ingest.sales_fact IS 'Daily sales per branch and product (branch x product x business day), copied from the polled Canonical `DailySalesTotal`. The only persisted sales data in the Brain; aggregate, not per-sale-line. Every write is an absolute upsert keyed (tenant, branch, product, date) that keeps the newest ERP `updated_at` (D-25), so re-reading a row is always harmless. Branch grain since 0009 (D-56).';

-- ---- ingest.sales_day_coverage ----
ALTER TABLE ingest.sales_day_coverage DROP CONSTRAINT pk_sales_day_coverage;
DROP INDEX ingest.ix_sales_day_coverage__tenant_status_date;
ALTER TABLE ingest.sales_day_coverage ADD COLUMN branch_id UUID NOT NULL;
COMMENT ON COLUMN ingest.sales_day_coverage.branch_id IS 'ERP branch id (Canonical `branch_id`, D-56). External reference owned by the ERP; not a foreign key and not validated by the Brain.';
ALTER TABLE ingest.sales_day_coverage ADD CONSTRAINT pk_sales_day_coverage PRIMARY KEY (tenant_id, branch_id, business_date);
CREATE INDEX ix_sales_day_coverage__tenant_status_date ON ingest.sales_day_coverage (tenant_id, branch_id, status, business_date);
COMMENT ON TABLE ingest.sales_day_coverage IS 'Per (tenant, branch, day) statement of whether that branch''s Brain sales data for the day is authoritative. Lets the feature job distinguish a TRUE zero-sales day from a MISSING day (source rule: never treat missing days as zero silently). One branch''s day can be complete while another''s is open (D-56).';

-- ---- feat.feature_daily ----
ALTER TABLE feat.feature_daily DROP CONSTRAINT pk_feature_daily;
ALTER TABLE feat.feature_daily ADD COLUMN branch_id UUID NOT NULL;
COMMENT ON COLUMN feat.feature_daily.branch_id IS 'ERP branch id (Canonical `branch_id`, D-56). External reference owned by the ERP; not a foreign key and not validated by the Brain.';
ALTER TABLE feat.feature_daily ADD CONSTRAINT pk_feature_daily PRIMARY KEY (tenant_id, branch_id, product_id, feature_date);
COMMENT ON TABLE feat.feature_daily IS 'One wide, typed feature row per (tenant, branch, product, day). Single table serving training, backtesting, anomaly scoring and inference through `FeatureStore.get_features(branch_id, product_id, date)`. Feature row for day d uses information from days < d only plus known-in-advance calendar data.';

-- ---- intel.forecast ----
ALTER TABLE intel.forecast DROP CONSTRAINT uq_forecast__run_product_model;
DROP INDEX intel.ix_forecast__tenant_product_generated;
ALTER TABLE intel.forecast ADD COLUMN branch_id UUID NOT NULL;
COMMENT ON COLUMN intel.forecast.branch_id IS 'ERP branch id (Canonical `branch_id`, D-56). External reference owned by the ERP; not a foreign key and not validated by the Brain.';
ALTER TABLE intel.forecast ADD CONSTRAINT uq_forecast__run_product_model UNIQUE (tenant_id, branch_id, product_id, model_id, job_run_id);
CREATE INDEX ix_forecast__tenant_product_generated ON intel.forecast (tenant_id, branch_id, product_id, generated_at);
COMMENT ON TABLE intel.forecast IS 'Header of ONE forecast generation for one branch and product by one model at one origin date. Daily values are in `forecast_point`. Never overwritten: each generation is kept so accuracy can be evaluated by lead time and audited. The model is the product''s (model_registry stays per product); the forecast carries its branch (D-56).';

-- ---- intel.anomaly_event ----
ALTER TABLE intel.anomaly_event DROP CONSTRAINT uq_anomaly_event__natural_key;
DROP INDEX intel.ix_anomaly_event__tenant_product_date;
ALTER TABLE intel.anomaly_event ADD COLUMN branch_id UUID NOT NULL;
COMMENT ON COLUMN intel.anomaly_event.branch_id IS 'ERP branch id (Canonical `branch_id`, D-56). External reference owned by the ERP; not a foreign key and not validated by the Brain.';
ALTER TABLE intel.anomaly_event ADD CONSTRAINT uq_anomaly_event__natural_key UNIQUE (tenant_id, branch_id, product_id, observation_date, anomaly_type, detection_method);
CREATE INDEX ix_anomaly_event__tenant_product_date ON intel.anomaly_event (tenant_id, branch_id, product_id, observation_date);
COMMENT ON TABLE intel.anomaly_event IS 'A detected unusual observation (an unexplained deviation, NOT a confirmed incident) for a branch, product and day, with expected vs observed, score, severity, structured reasons and provenance. Re-detection updates the same row (natural key tenant, branch, product, day, type, method; D-56).';

-- ---- intel.risk_assessment ----
DROP INDEX intel.uq_risk_assessment__current;
DROP INDEX intel.ix_risk_assessment__product_history;
ALTER TABLE intel.risk_assessment ADD COLUMN branch_id UUID NOT NULL;
COMMENT ON COLUMN intel.risk_assessment.branch_id IS 'ERP branch id (Canonical `branch_id`, D-56). External reference owned by the ERP; not a foreign key and not validated by the Brain.';
CREATE UNIQUE INDEX uq_risk_assessment__current ON intel.risk_assessment (tenant_id, branch_id, product_id, risk_type) WHERE superseded_at IS NULL;
CREATE INDEX ix_risk_assessment__product_history ON intel.risk_assessment (tenant_id, branch_id, product_id, calculated_at);
COMMENT ON TABLE intel.risk_assessment IS 'Deterministic risk result per branch, product and risk type (stockout_risk, unusual_demand) with the exact inputs and rule version used (D-52). Versions are kept: a changed outcome inserts a new row and supersedes the old one, so recommendations keep pointing at the calculation they were based on.';

-- ---- intel.recommendation ----
DROP INDEX intel.uq_recommendation__active;
DROP INDEX intel.ix_recommendation__tenant_product_generated;
ALTER TABLE intel.recommendation DROP CONSTRAINT ck_recommendation__type;
ALTER TABLE intel.recommendation ADD COLUMN branch_id UUID NOT NULL;
COMMENT ON COLUMN intel.recommendation.branch_id IS 'ERP branch id (Canonical `branch_id`, D-56). External reference owned by the ERP; not a foreign key and not validated by the Brain.';
CREATE UNIQUE INDEX uq_recommendation__active ON intel.recommendation (tenant_id, branch_id, product_id, recommendation_type) WHERE status = 'active';
CREATE INDEX ix_recommendation__tenant_product_generated ON intel.recommendation (tenant_id, branch_id, product_id, generated_at);
ALTER TABLE intel.recommendation ADD CONSTRAINT ck_recommendation__type CHECK (recommendation_type IN ('create_purchase_order','review_anomaly','upsert_reorder_rule'));
COMMENT ON TABLE intel.recommendation IS 'Deterministic, structured suggestion derived from a risk for one branch and product, such as a reorder rule (`upsert_reorder_rule`, D-52). Separate from any ERP transaction: a recommendation is never an executed ERP change.';
