-- 0010_reorder_rule_writes downgrade: back to purchase_order as the only external reference type.
ALTER TABLE agent.action_execution NO FORCE ROW LEVEL SECURITY;
DO $do$ BEGIN
  IF EXISTS (SELECT 1 FROM agent.action_execution WHERE NOT (external_ref_type IS NULL OR external_ref_type IN ('purchase_order'))) THEN
    RAISE EXCEPTION USING ERRCODE = 'check_violation', MESSAGE = '0010_reorder_rule_writes downgrade: agent.action_execution has rows with external_ref_type reorder_rule, which the 0009 check ck_action_execution__ref_type rejects; executed reorder-rule writes are an audit record and are never removed by a migration';
  END IF;
END $do$;
ALTER TABLE agent.action_execution FORCE ROW LEVEL SECURITY;
ALTER TABLE agent.action_execution DROP CONSTRAINT ck_action_execution__ref_type;
ALTER TABLE agent.action_execution ADD CONSTRAINT ck_action_execution__ref_type CHECK (external_ref_type IS NULL OR external_ref_type IN ('purchase_order'));
COMMENT ON COLUMN agent.action_execution.external_ref_type IS 'Kind of ERP object created (purchase_order).';
COMMENT ON COLUMN agent.action_execution.external_ref_id IS 'ERP identifier/number of the created object (e.g. PO #1234).';
