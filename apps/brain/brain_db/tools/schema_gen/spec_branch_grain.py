"""Branch as the base grain (D-56), applied by migration 0009. Hand-maintained, reviewed with the decision log.

spec_ingest.py and spec_intel.py stay frozen at the shape migrations 0002/0003 create, so those revisions are never
rewritten. gen_core.apply_branch_grain() applies this delta to copies of them; models.py, the docs and the ERDs
describe the result, and 0009 (up and down) is generated as the difference. Same precedent as spec_privileges.py
and migration 0008.

The branch is the ERP branch id: no Brain branch table, no foreign key, never inferred. Names of keys and indexes
are kept; only their column lists change.
"""

TABLES = [
    "ingest.sales_fact", "ingest.sales_day_coverage", "feat.feature_daily", "intel.forecast",
    "intel.anomaly_event", "intel.risk_assessment", "intel.recommendation",
]

# Inserted right after tenant_id in every table above (models, docs, ERDs); appended physically by ALTER TABLE.
BRANCH_COL = dict(
    name="branch_id", typ="UUID",
    desc="ERP branch id (Canonical `branch_id`, D-56). External reference owned by the ERP; not a foreign key and "
         "not validated by the Brain.",
)
EXAMPLE_BRANCH = "d0000000-0000-4000-8000-0000000000b1"

# Primary keys and UNIQUE constraints: name -> column list after 0009.
KEY_REWRITES = {
    "uq_sales_fact__tenant_product_date": ["tenant_id", "branch_id", "product_id", "sales_date"],
    "pk_sales_day_coverage": ["tenant_id", "branch_id", "business_date"],
    "pk_feature_daily": ["tenant_id", "branch_id", "product_id", "feature_date"],
    "uq_forecast__run_product_model": ["tenant_id", "branch_id", "product_id", "model_id", "job_run_id"],
    "uq_anomaly_event__natural_key": ["tenant_id", "branch_id", "product_id", "observation_date", "anomaly_type",
                                      "detection_method"],
}

# Indexes (unique or not, partial predicates unchanged): name -> column list after 0009.
INDEX_REWRITES = {
    "ix_sales_day_coverage__tenant_status_date": ["tenant_id", "branch_id", "status", "business_date"],
    "ix_forecast__tenant_product_generated": ["tenant_id", "branch_id", "product_id", "generated_at"],
    "ix_anomaly_event__tenant_product_date": ["tenant_id", "branch_id", "product_id", "observation_date"],
    "uq_risk_assessment__current": ["tenant_id", "branch_id", "product_id", "risk_type"],
    "ix_risk_assessment__product_history": ["tenant_id", "branch_id", "product_id", "calculated_at"],
    "uq_recommendation__active": ["tenant_id", "branch_id", "product_id", "recommendation_type"],
    "ix_recommendation__tenant_product_generated": ["tenant_id", "branch_id", "product_id", "generated_at"],
}

# CHECK constraints: name -> expression after 0009. A reorder rule per branch and product is a recommendation (D-52).
CHECK_REWRITES = {
    "ck_recommendation__type":
        "recommendation_type IN ('create_purchase_order','review_anomaly','upsert_reorder_rule')",
}

# Table text after 0009. `purpose` is the table comment (part of the schema); the rest is documentation only.
TEXT = {
    "ingest.sales_fact": dict(
        purpose="Daily sales per branch and product (branch x product x business day), copied from the polled "
                "Canonical `DailySalesTotal`. The only persisted sales data in the Brain; aggregate, not per-sale-line. "
                "Every write is an absolute upsert keyed (tenant, branch, product, date) that keeps the newest ERP "
                "`updated_at` (D-25), so re-reading a row is always harmless. Branch grain since 0009 (D-56).",
        access="Upsert by (tenant_id, branch_id, product_id, sales_date) `... DO UPDATE ... WHERE "
               "EXCLUDED.source_updated_at >= sales_fact.source_updated_at`; range scans by date; per-branch, "
               "per-product history scans via the unique index.",
        migration="Additive columns only. Grain is branch-level since 0009 (D-56): one row per (tenant, branch, "
                  "product, business date); branch_id is the ERP branch id, not a foreign key. 0009 refuses to "
                  "upgrade a table that holds rows (no branch is inferred): re-ingest after upgrading.",
    ),
    "ingest.sales_day_coverage": dict(
        purpose="Per (tenant, branch, day) statement of whether that branch's Brain sales data for the day is "
                "authoritative. Lets the feature job distinguish a TRUE zero-sales day from a MISSING day (source "
                "rule: never treat missing days as zero silently). One branch's day can be complete while another's "
                "is open (D-56).",
        access="Range read by date for a tenant and branch; upsert per branch and day.",
        migration="Additive; tiny table. Branch-level since 0009 (D-56): primary key (tenant_id, branch_id, "
                  "business_date).",
    ),
    "feat.feature_daily": dict(
        purpose="One wide, typed feature row per (tenant, branch, product, day). Single table serving training, "
                "backtesting, anomaly scoring and inference through `FeatureStore.get_features(branch_id, product_id, "
                "date)`. Feature row for day d uses information from days < d only plus known-in-advance calendar data.",
        access="Point read (tenant, branch, product, date) for get_features; range read per branch and product for "
               "training; per-date scan across branches and products.",
        migration="Wide-table additive columns + bump `feature_set_version` + full recompute. Never repurpose a "
                  "column. Dropping a column only after every validated model that used it is retired. Branch-level "
                  "since 0009 (D-56): primary key (tenant_id, branch_id, product_id, feature_date).",
    ),
    "intel.forecast": dict(
        purpose="Header of ONE forecast generation for one branch and product by one model at one origin date. Daily "
                "values are in `forecast_point`. Never overwritten: each generation is kept so accuracy can be "
                "evaluated by lead time and audited. The model is the product's (model_registry stays per product); "
                "the forecast carries its branch (D-56).",
        access="Latest per branch and product; range by generated_at for evaluation; point by id.",
        migration="Depends on model_registry. Unique key includes job_run_id so a retried nightly job cannot "
                  "duplicate. Branch-level since 0009 (D-56): unique (tenant_id, branch_id, product_id, model_id, "
                  "job_run_id).",
    ),
    "intel.anomaly_event": dict(
        purpose="A detected unusual observation (an unexplained deviation, NOT a confirmed incident) for a branch, "
                "product and day, with expected vs observed, score, severity, structured reasons and provenance. "
                "Re-detection updates the same row (natural key tenant, branch, product, day, type, method; D-56).",
        access="Upsert by natural key; list by branch, product and date; list open by severity.",
        migration="Depends on rule_config, model_registry, forecast. Branch-level since 0009 (D-56).",
    ),
    "intel.risk_assessment": dict(
        purpose="Deterministic risk result per branch, product and risk type (stockout_risk, unusual_demand) with the "
                "exact inputs and rule version used (D-52). Versions are kept: a changed outcome inserts a new row "
                "and supersedes the old one, so recommendations keep pointing at the calculation they were based on.",
        access="Current row by (tenant, branch, product, risk_type); current list by severity; history per branch "
               "and product.",
        migration="Depends on forecast, anomaly_event, rule_config. Self FK added with ALTER TABLE. Branch-level "
                  "since 0009 (D-52, D-56): one current row per (tenant, branch, product, risk type).",
    ),
    "intel.recommendation": dict(
        purpose="Deterministic, structured suggestion derived from a risk for one branch and product, such as a "
                "reorder rule (`upsert_reorder_rule`, D-52). Separate from any ERP transaction: a recommendation is "
                "never an executed ERP change.",
        access="Active row by (tenant, branch, product, type); history by branch and product; by risk id.",
        migration="Depends on risk_assessment, forecast, rule_config. Branch-level since 0009 (D-52, D-56): one "
                  "active row per (tenant, branch, product, type); type `upsert_reorder_rule` added.",
    ),
}
