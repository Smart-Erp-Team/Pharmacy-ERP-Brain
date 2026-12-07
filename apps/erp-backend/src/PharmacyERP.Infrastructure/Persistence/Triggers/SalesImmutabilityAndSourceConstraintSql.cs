namespace PharmacyERP.Infrastructure.Persistence.Triggers;

/// <summary>
/// PostgreSQL trigger functions and triggers enforcing Stage 2 financial document immutability,
/// terminal sync inbox result-code and delete immutability, post-commit sales line insert protection,
/// and deferred inventory transaction source-line ownership integrity across Sales and Inventory tables.
/// </summary>
public static class SalesImmutabilityAndSourceConstraintSql
{
    /// <summary>
    /// Creates all 7 Stage 2 trigger functions and 10 triggers idempotently.
    /// </summary>
    public const string CreateFunctionsAndTriggersSql = @"
CREATE OR REPLACE FUNCTION sales.fn_prevent_sales_invoice_mutation()
RETURNS TRIGGER AS $$
BEGIN
    IF (TG_OP = 'DELETE') THEN
        RAISE EXCEPTION 'sales.SALES_INVOICE is immutable. DELETE operations are strictly forbidden.';
    ELSIF (TG_OP = 'UPDATE') THEN
        -- Only settlement projection columns (paid_amount, refunded_amount, payment_status, updated_at)
        -- may be updated after invoice issuance; all financial snapshot columns are immutable.
        IF NEW.invoice_id IS DISTINCT FROM OLD.invoice_id
           OR NEW.organization_id IS DISTINCT FROM OLD.organization_id
           OR NEW.branch_id IS DISTINCT FROM OLD.branch_id
           OR NEW.sales_order_id IS DISTINCT FROM OLD.sales_order_id
           OR NEW.invoice_no IS DISTINCT FROM OLD.invoice_no
           OR NEW.status IS DISTINCT FROM OLD.status
           OR NEW.currency_code IS DISTINCT FROM OLD.currency_code
           OR NEW.subtotal IS DISTINCT FROM OLD.subtotal
           OR NEW.discount_total IS DISTINCT FROM OLD.discount_total
           OR NEW.tax_total IS DISTINCT FROM OLD.tax_total
           OR NEW.grand_total IS DISTINCT FROM OLD.grand_total
           OR NEW.issued_at IS DISTINCT FROM OLD.issued_at
           OR NEW.created_at IS DISTINCT FROM OLD.created_at THEN
            RAISE EXCEPTION 'sales.SALES_INVOICE financial snapshot columns are immutable. Only settlement projection columns may be updated.';
        END IF;

        RETURN NEW;
    END IF;

    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE OR REPLACE FUNCTION sales.fn_prevent_immutable_sales_record_mutation()
RETURNS TRIGGER AS $$
BEGIN
    RAISE EXCEPTION '%.% is immutable. % operations are strictly forbidden.', TG_TABLE_SCHEMA, TG_TABLE_NAME, TG_OP;
END;
$$ LANGUAGE plpgsql;

CREATE OR REPLACE FUNCTION sales.fn_prevent_posted_sales_return_mutation()
RETURNS TRIGGER AS $$
DECLARE
    parent_status VARCHAR(20);
    target_status VARCHAR(20);
BEGIN
    IF TG_TABLE_NAME = 'SALES_RETURN' THEN
        IF OLD.status = 'POSTED' THEN
            -- Allow strictly the one-way deferred refund settlement transition (NOT_REFUNDED -> REFUNDED)
            -- updating only refund_status and refund_amount while keeping all other columns immutable.
            IF TG_OP = 'UPDATE'
               AND OLD.refund_status = 'NOT_REFUNDED'
               AND NEW.refund_status = 'REFUNDED'
               AND NEW.refund_amount > 0
               AND NEW.return_id IS NOT DISTINCT FROM OLD.return_id
               AND NEW.organization_id IS NOT DISTINCT FROM OLD.organization_id
               AND NEW.invoice_id IS NOT DISTINCT FROM OLD.invoice_id
               AND NEW.branch_id IS NOT DISTINCT FROM OLD.branch_id
               AND NEW.received_by_employee_id IS NOT DISTINCT FROM OLD.received_by_employee_id
               AND NEW.approved_by_employee_id IS NOT DISTINCT FROM OLD.approved_by_employee_id
               AND NEW.return_no IS NOT DISTINCT FROM OLD.return_no
               AND NEW.status IS NOT DISTINCT FROM OLD.status
               AND NEW.reason_code IS NOT DISTINCT FROM OLD.reason_code
               AND NEW.idempotency_key IS NOT DISTINCT FROM OLD.idempotency_key
               AND NEW.received_at IS NOT DISTINCT FROM OLD.received_at THEN
                RETURN NEW;
            END IF;

            RAISE EXCEPTION 'sales.SALES_RETURN % is POSTED and immutable. % operations are strictly forbidden.', OLD.return_id, TG_OP;
        END IF;
    ELSIF TG_TABLE_NAME = 'SALES_RETURN_LINE' THEN
        SELECT status INTO parent_status
        FROM sales.""SALES_RETURN""
        WHERE organization_id = OLD.organization_id
          AND return_id = OLD.return_id;

        IF parent_status = 'POSTED' THEN
            RAISE EXCEPTION 'sales.SALES_RETURN_LINE for POSTED sales return % is immutable. % operations are strictly forbidden.', OLD.return_id, TG_OP;
        END IF;

        IF TG_OP = 'UPDATE' AND (NEW.return_id IS DISTINCT FROM OLD.return_id OR NEW.organization_id IS DISTINCT FROM OLD.organization_id) THEN
            SELECT status INTO target_status
            FROM sales.""SALES_RETURN""
            WHERE organization_id = NEW.organization_id
              AND return_id = NEW.return_id;

            IF target_status = 'POSTED' THEN
                RAISE EXCEPTION 'Cannot reassign sales.SALES_RETURN_LINE to POSTED sales return %.', NEW.return_id;
            END IF;
        END IF;
    END IF;

    IF TG_OP = 'DELETE' THEN
        RETURN OLD;
    END IF;

    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE OR REPLACE FUNCTION integration.fn_prevent_sync_inbox_result_code_mutation()
RETURNS TRIGGER AS $$
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'integration.SYNC_INBOX is immutable. DELETE operations are strictly forbidden.';
    END IF;

    -- Allow initial NULL -> terminal transition, but forbid mutating or clearing a terminal result_code.
    IF OLD.result_code IS NOT NULL AND NEW.result_code IS DISTINCT FROM OLD.result_code THEN
        RAISE EXCEPTION 'integration.SYNC_INBOX.result_code is terminal once set and cannot be changed from % to %.', OLD.result_code, NEW.result_code;
    END IF;

    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE OR REPLACE FUNCTION sales.fn_prevent_post_commit_sales_invoice_line_insert()
RETURNS TRIGGER AS $$
DECLARE
    parent_xmin BIGINT;
BEGIN
    SELECT xmin::text::bigint INTO parent_xmin
    FROM sales.""SALES_INVOICE""
    WHERE organization_id = NEW.organization_id
      AND invoice_id = NEW.invoice_id;

    IF NOT FOUND OR parent_xmin IS DISTINCT FROM NEW.xmin::text::bigint THEN
        RAISE EXCEPTION 'Cannot insert sales.SALES_INVOICE_LINE into an already-committed SALES_INVOICE %.', NEW.invoice_id;
    END IF;

    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE OR REPLACE FUNCTION sales.fn_prevent_post_commit_sales_return_line_insert()
RETURNS TRIGGER AS $$
DECLARE
    parent_status VARCHAR(20);
    parent_xmin BIGINT;
BEGIN
    SELECT status, xmin::text::bigint INTO parent_status, parent_xmin
    FROM sales.""SALES_RETURN""
    WHERE organization_id = NEW.organization_id
      AND return_id = NEW.return_id;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Parent sales.SALES_RETURN % was not found for SALES_RETURN_LINE %.', NEW.return_id, NEW.return_line_id;
    END IF;

    IF parent_status = 'POSTED' AND parent_xmin IS DISTINCT FROM NEW.xmin::text::bigint THEN
        RAISE EXCEPTION 'Cannot insert sales.SALES_RETURN_LINE into an already-committed POSTED SALES_RETURN %.', NEW.return_id;
    END IF;

    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE OR REPLACE FUNCTION inventory.fn_verify_txn_line_source_ownership()
RETURNS TRIGGER AS $$
DECLARE
    parent_txn_type VARCHAR(30);
    parent_sales_order_id UUID;
    parent_sales_return_id UUID;
    expected_sales_order_id UUID;
    expected_sales_return_id UUID;
BEGIN
    IF NEW.sales_order_line_id IS NOT NULL THEN
        SELECT transaction_type, sales_order_id
        INTO parent_txn_type, parent_sales_order_id
        FROM inventory.""INVENTORY_TXN""
        WHERE organization_id = NEW.organization_id
          AND inventory_txn_id = NEW.inventory_txn_id;

        IF NOT FOUND THEN
            RAISE EXCEPTION 'Parent inventory transaction % was not found for sales_order_line_id %.', NEW.inventory_txn_id, NEW.sales_order_line_id;
        END IF;

        SELECT sales_order_id
        INTO expected_sales_order_id
        FROM sales.""SALES_ORDER_LINE""
        WHERE organization_id = NEW.organization_id
          AND order_line_id = NEW.sales_order_line_id;

        IF NOT FOUND THEN
            RAISE EXCEPTION 'Referenced sales order line % was not found for inventory transaction line %.', NEW.sales_order_line_id, NEW.inventory_txn_line_id;
        END IF;

        IF parent_txn_type IS DISTINCT FROM 'SALE_ISSUE' OR parent_sales_order_id IS DISTINCT FROM expected_sales_order_id THEN
            RAISE EXCEPTION 'Inventory transaction line % references sales_order_line_id % (sales_order_id=%) which does not match parent transaction % (transaction_type=%, sales_order_id=%).',
                NEW.inventory_txn_line_id, NEW.sales_order_line_id, expected_sales_order_id, NEW.inventory_txn_id, parent_txn_type, parent_sales_order_id;
        END IF;
    END IF;

    IF NEW.sales_return_line_id IS NOT NULL THEN
        SELECT transaction_type, sales_return_id
        INTO parent_txn_type, parent_sales_return_id
        FROM inventory.""INVENTORY_TXN""
        WHERE organization_id = NEW.organization_id
          AND inventory_txn_id = NEW.inventory_txn_id;

        IF NOT FOUND THEN
            RAISE EXCEPTION 'Parent inventory transaction % was not found for sales_return_line_id %.', NEW.inventory_txn_id, NEW.sales_return_line_id;
        END IF;

        SELECT return_id
        INTO expected_sales_return_id
        FROM sales.""SALES_RETURN_LINE""
        WHERE organization_id = NEW.organization_id
          AND return_line_id = NEW.sales_return_line_id;

        IF NOT FOUND THEN
            RAISE EXCEPTION 'Referenced sales return line % was not found for inventory transaction line %.', NEW.sales_return_line_id, NEW.inventory_txn_line_id;
        END IF;

        IF parent_txn_type IS NULL
           OR parent_txn_type NOT IN ('SALES_RETURN_IN', 'SCRAP_OUT')
           OR parent_sales_return_id IS DISTINCT FROM expected_sales_return_id THEN
            RAISE EXCEPTION 'Inventory transaction line % references sales_return_line_id % (sales_return_id=%) which does not match parent transaction % (transaction_type=%, sales_return_id=%).',
                NEW.inventory_txn_line_id, NEW.sales_return_line_id, expected_sales_return_id, NEW.inventory_txn_id, parent_txn_type, parent_sales_return_id;
        END IF;
    END IF;

    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS trg_prevent_sales_invoice_mutation ON sales.""SALES_INVOICE"";
CREATE TRIGGER trg_prevent_sales_invoice_mutation
BEFORE UPDATE OR DELETE ON sales.""SALES_INVOICE""
FOR EACH ROW EXECUTE FUNCTION sales.fn_prevent_sales_invoice_mutation();

DROP TRIGGER IF EXISTS trg_prevent_sales_invoice_line_mutation ON sales.""SALES_INVOICE_LINE"";
CREATE TRIGGER trg_prevent_sales_invoice_line_mutation
BEFORE UPDATE OR DELETE ON sales.""SALES_INVOICE_LINE""
FOR EACH ROW EXECUTE FUNCTION sales.fn_prevent_immutable_sales_record_mutation();

DROP TRIGGER IF EXISTS trg_prevent_sales_payment_mutation ON sales.""SALES_PAYMENT"";
CREATE TRIGGER trg_prevent_sales_payment_mutation
BEFORE UPDATE OR DELETE ON sales.""SALES_PAYMENT""
FOR EACH ROW EXECUTE FUNCTION sales.fn_prevent_immutable_sales_record_mutation();

DROP TRIGGER IF EXISTS trg_prevent_sales_refund_mutation ON sales.""SALES_REFUND"";
CREATE TRIGGER trg_prevent_sales_refund_mutation
BEFORE UPDATE OR DELETE ON sales.""SALES_REFUND""
FOR EACH ROW EXECUTE FUNCTION sales.fn_prevent_immutable_sales_record_mutation();

DROP TRIGGER IF EXISTS trg_prevent_posted_sales_return_mutation ON sales.""SALES_RETURN"";
CREATE TRIGGER trg_prevent_posted_sales_return_mutation
BEFORE UPDATE OR DELETE ON sales.""SALES_RETURN""
FOR EACH ROW EXECUTE FUNCTION sales.fn_prevent_posted_sales_return_mutation();

-- BEFORE UPDATE OR DELETE only (not INSERT) so SalesReturn.CreatePosted can persist header + lines in one transaction.
DROP TRIGGER IF EXISTS trg_prevent_posted_sales_return_line_mutation ON sales.""SALES_RETURN_LINE"";
CREATE TRIGGER trg_prevent_posted_sales_return_line_mutation
BEFORE UPDATE OR DELETE ON sales.""SALES_RETURN_LINE""
FOR EACH ROW EXECUTE FUNCTION sales.fn_prevent_posted_sales_return_mutation();

DROP TRIGGER IF EXISTS trg_prevent_sync_inbox_result_code_mutation ON integration.""SYNC_INBOX"";
CREATE TRIGGER trg_prevent_sync_inbox_result_code_mutation
BEFORE UPDATE OR DELETE ON integration.""SYNC_INBOX""
FOR EACH ROW EXECUTE FUNCTION integration.fn_prevent_sync_inbox_result_code_mutation();

-- Immediate AFTER INSERT triggers compare parent/child xmin at row-insert time (before any subsequent
-- settlement projection UPDATE on the parent in the same transaction) so committed headers cannot
-- receive extra lines after COMMIT (GA-017).
DROP TRIGGER IF EXISTS trg_prevent_post_commit_sales_invoice_line_insert ON sales.""SALES_INVOICE_LINE"";
CREATE TRIGGER trg_prevent_post_commit_sales_invoice_line_insert
AFTER INSERT ON sales.""SALES_INVOICE_LINE""
FOR EACH ROW EXECUTE FUNCTION sales.fn_prevent_post_commit_sales_invoice_line_insert();

DROP TRIGGER IF EXISTS trg_prevent_post_commit_sales_return_line_insert ON sales.""SALES_RETURN_LINE"";
CREATE TRIGGER trg_prevent_post_commit_sales_return_line_insert
AFTER INSERT ON sales.""SALES_RETURN_LINE""
FOR EACH ROW EXECUTE FUNCTION sales.fn_prevent_post_commit_sales_return_line_insert();

-- Deferred constraint trigger verifies parent transaction / source line ownership at COMMIT
-- regardless of EF Core statement ordering within the transaction.
DROP TRIGGER IF EXISTS trg_verify_txn_line_source_ownership ON inventory.""INVENTORY_TXN_LINE"";
CREATE CONSTRAINT TRIGGER trg_verify_txn_line_source_ownership
AFTER INSERT OR UPDATE ON inventory.""INVENTORY_TXN_LINE""
DEFERRABLE INITIALLY DEFERRED
FOR EACH ROW EXECUTE FUNCTION inventory.fn_verify_txn_line_source_ownership();
";

    /// <summary>
    /// Drops all 10 Stage 2 triggers first, then drops all 7 Stage 2 trigger functions.
    /// </summary>
    public const string DropFunctionsAndTriggersSql = @"
DROP TRIGGER IF EXISTS trg_verify_txn_line_source_ownership ON inventory.""INVENTORY_TXN_LINE"";
DROP TRIGGER IF EXISTS trg_prevent_post_commit_sales_return_line_insert ON sales.""SALES_RETURN_LINE"";
DROP TRIGGER IF EXISTS trg_prevent_post_commit_sales_invoice_line_insert ON sales.""SALES_INVOICE_LINE"";
DROP TRIGGER IF EXISTS trg_prevent_sync_inbox_result_code_mutation ON integration.""SYNC_INBOX"";
DROP TRIGGER IF EXISTS trg_prevent_posted_sales_return_line_mutation ON sales.""SALES_RETURN_LINE"";
DROP TRIGGER IF EXISTS trg_prevent_posted_sales_return_mutation ON sales.""SALES_RETURN"";
DROP TRIGGER IF EXISTS trg_prevent_sales_refund_mutation ON sales.""SALES_REFUND"";
DROP TRIGGER IF EXISTS trg_prevent_sales_payment_mutation ON sales.""SALES_PAYMENT"";
DROP TRIGGER IF EXISTS trg_prevent_sales_invoice_line_mutation ON sales.""SALES_INVOICE_LINE"";
DROP TRIGGER IF EXISTS trg_prevent_sales_invoice_mutation ON sales.""SALES_INVOICE"";

DROP FUNCTION IF EXISTS inventory.fn_verify_txn_line_source_ownership();
DROP FUNCTION IF EXISTS sales.fn_prevent_post_commit_sales_return_line_insert();
DROP FUNCTION IF EXISTS sales.fn_prevent_post_commit_sales_invoice_line_insert();
DROP FUNCTION IF EXISTS integration.fn_prevent_sync_inbox_result_code_mutation();
DROP FUNCTION IF EXISTS sales.fn_prevent_posted_sales_return_mutation();
DROP FUNCTION IF EXISTS sales.fn_prevent_immutable_sales_record_mutation();
DROP FUNCTION IF EXISTS sales.fn_prevent_sales_invoice_mutation();
";
}
