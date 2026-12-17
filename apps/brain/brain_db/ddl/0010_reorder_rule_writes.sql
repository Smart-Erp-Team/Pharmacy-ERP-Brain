-- 0010_reorder_rule_writes (D-52): an approved upsert_reorder_rule proposal is executed against the ERP and its
-- execution keeps the reorder rule id the ERP returned (external_ref_type reorder_rule). Widens one check.
ALTER TABLE agent.action_execution DROP CONSTRAINT ck_action_execution__ref_type;
ALTER TABLE agent.action_execution ADD CONSTRAINT ck_action_execution__ref_type CHECK (external_ref_type IS NULL OR external_ref_type IN ('purchase_order','reorder_rule'));
COMMENT ON COLUMN agent.action_execution.external_ref_type IS 'Kind of ERP object written: reorder_rule (D-52) or purchase_order (ERP Stage 3).';
COMMENT ON COLUMN agent.action_execution.external_ref_id IS 'ERP id of that object (the reorder rule id returned by the ERP, or the purchase order id).';
