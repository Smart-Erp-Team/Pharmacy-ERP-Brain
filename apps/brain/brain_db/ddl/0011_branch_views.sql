-- 0011_branch_views (D-56): the insight and alert projections carry branch_id, so a reader can keep one branch's rows
-- apart from another's. The column is appended (CREATE OR REPLACE VIEW keeps the existing grants); no row changes.
CREATE OR REPLACE VIEW intel.v_insight_current WITH (security_invoker = true) AS
SELECT r.tenant_id, r.id AS insight_id, r.product_id, r.supplier_id, r.risk_type, r.severity, r.confidence,
       r.days_of_cover, r.lead_time_days, r.demand_over_lead_time, r.demand_over_lead_time_upper,
       r.input_available_quantity, r.inventory_as_of, r.rule_version, r.calculated_at, r.last_confirmed_at,
       r.forecast_id, r.anomaly_event_id,
       rec.id AS recommendation_id, rec.recommendation_type, rec.payload AS recommendation_payload,
       rec.expires_at AS recommendation_expires_at,
       r.branch_id
  FROM intel.risk_assessment r
  LEFT JOIN intel.recommendation rec
    ON rec.tenant_id = r.tenant_id AND rec.risk_assessment_id = r.id AND rec.status = 'active'
 WHERE r.superseded_at IS NULL;
COMMENT ON VIEW intel.v_insight_current IS 'Insight projection per branch (D-56): current risk assessment plus its active recommendation. insight_id = risk_assessment.id (OD-06).';

CREATE OR REPLACE VIEW intel.v_alert_open WITH (security_invoker = true) AS
SELECT a.tenant_id, 'anomaly'::text AS alert_kind, a.id AS source_id, a.product_id, a.severity, a.first_detected_at AS raised_at,
       a.branch_id
  FROM intel.anomaly_event a WHERE a.status = 'open'
UNION ALL
SELECT r.tenant_id, 'risk'::text, r.id, r.product_id, r.severity, r.calculated_at, r.branch_id
  FROM intel.risk_assessment r WHERE r.superseded_at IS NULL AND r.severity IN ('medium','high');
COMMENT ON VIEW intel.v_alert_open IS 'Alert projection per branch (D-56): open anomaly signals plus current medium/high risks (AlertBadge).';
