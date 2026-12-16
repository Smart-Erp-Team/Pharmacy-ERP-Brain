namespace PharmacyERP.Infrastructure.Persistence.Triggers;

/// <summary>
/// PostgreSQL trigger functions and triggers enforcing Stage 3 purchasing financial immutability
/// (<c>SUPPLIER_PAYMENT</c> append-only, <c>POSTED</c> <c>VENDOR_RETURN</c> &amp; <c>VENDOR_RETURN_LINE</c> immutability,
/// post-commit line insert protection) and deferred cross-document source-ownership constraints across
/// <c>INVENTORY_TXN_LINE</c> and <c>VENDOR_RETURN_LINE</c>.
/// </summary>
public static class PurchasingImmutabilityAndSourceConstraintSql
{
    /// <summary>
    /// Creates all 7 Stage 3 trigger functions and 8 triggers idempotently.
    /// </summary>
    public const string CreateFunctionsAndTriggersSql = @"
CREATE OR REPLACE FUNCTION purchasing.fn_prevent_supplier_payment_mutation()
RETURNS TRIGGER AS $$
BEGIN
    RAISE EXCEPTION 'purchasing.SUPPLIER_PAYMENT is append-only and immutable. % operations are strictly forbidden.', TG_OP;
END;
$$ LANGUAGE plpgsql;

CREATE OR REPLACE FUNCTION purchasing.fn_prevent_posted_vendor_return_mutation()
RETURNS TRIGGER AS $$
DECLARE
    parent_status VARCHAR(20);
    target_status VARCHAR(20);
BEGIN
    IF TG_TABLE_NAME = 'VENDOR_RETURN' THEN
        IF OLD.status = 'POSTED' THEN
            RAISE EXCEPTION 'purchasing.VENDOR_RETURN % is POSTED and immutable. % operations are strictly forbidden.', OLD.vendor_return_id, TG_OP;
        END IF;
    ELSIF TG_TABLE_NAME = 'VENDOR_RETURN_LINE' THEN
        SELECT status INTO parent_status
        FROM purchasing.""VENDOR_RETURN""
        WHERE organization_id = OLD.organization_id
          AND vendor_return_id = OLD.vendor_return_id;

        IF parent_status = 'POSTED' THEN
            RAISE EXCEPTION 'purchasing.VENDOR_RETURN_LINE for POSTED vendor return % is immutable. % operations are strictly forbidden.', OLD.vendor_return_id, TG_OP;
        END IF;

        IF TG_OP = 'UPDATE' AND (NEW.vendor_return_id IS DISTINCT FROM OLD.vendor_return_id OR NEW.organization_id IS DISTINCT FROM OLD.organization_id) THEN
            SELECT status INTO target_status
            FROM purchasing.""VENDOR_RETURN""
            WHERE organization_id = NEW.organization_id
              AND vendor_return_id = NEW.vendor_return_id;

            IF target_status = 'POSTED' THEN
                RAISE EXCEPTION 'Cannot reassign purchasing.VENDOR_RETURN_LINE to POSTED vendor return %.', NEW.vendor_return_id;
            END IF;
        END IF;
    END IF;

    IF TG_OP = 'DELETE' THEN
        RETURN OLD;
    END IF;

    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE OR REPLACE FUNCTION purchasing.fn_prevent_post_commit_vendor_return_line_insert()
RETURNS TRIGGER AS $$
DECLARE
    parent_status VARCHAR(20);
    parent_xmin BIGINT;
BEGIN
    SELECT status, xmin::text::bigint INTO parent_status, parent_xmin
    FROM purchasing.""VENDOR_RETURN""
    WHERE organization_id = NEW.organization_id
      AND vendor_return_id = NEW.vendor_return_id;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Parent purchasing.VENDOR_RETURN % was not found for VENDOR_RETURN_LINE %.', NEW.vendor_return_id, NEW.vendor_return_line_id;
    END IF;

    -- Allow lines inserted within the same transaction that created/posted the VENDOR_RETURN (matching xmin),
    -- while blocking post-commit inserts into an already-committed POSTED VENDOR_RETURN (GA-017).
    IF parent_status = 'POSTED' AND parent_xmin IS DISTINCT FROM NEW.xmin::text::bigint THEN
        RAISE EXCEPTION 'Cannot insert purchasing.VENDOR_RETURN_LINE into an already-committed POSTED VENDOR_RETURN %.', NEW.vendor_return_id;
    END IF;

    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE OR REPLACE FUNCTION inventory.fn_verify_purchasing_txn_line_source_ownership()
RETURNS TRIGGER AS $$
DECLARE
    parent_txn_type VARCHAR(30);
    parent_purchase_order_id UUID;
    parent_vendor_return_id UUID;
    expected_purchase_order_id UUID;
    expected_vendor_return_id UUID;
BEGIN
    IF NEW.purchase_order_line_id IS NOT NULL THEN
        SELECT transaction_type, purchase_order_id
        INTO parent_txn_type, parent_purchase_order_id
        FROM inventory.""INVENTORY_TXN""
        WHERE organization_id = NEW.organization_id
          AND inventory_txn_id = NEW.inventory_txn_id;

        IF NOT FOUND THEN
            RAISE EXCEPTION 'Parent inventory transaction % was not found for purchase_order_line_id %.', NEW.inventory_txn_id, NEW.purchase_order_line_id;
        END IF;

        SELECT purchase_order_id
        INTO expected_purchase_order_id
        FROM purchasing.""PURCHASE_ORDER_LINE""
        WHERE organization_id = NEW.organization_id
          AND po_line_id = NEW.purchase_order_line_id;

        IF NOT FOUND THEN
            RAISE EXCEPTION 'Referenced purchase order line % was not found for inventory transaction line %.', NEW.purchase_order_line_id, NEW.inventory_txn_line_id;
        END IF;

        IF parent_txn_type IS DISTINCT FROM 'PURCHASE_RECEIPT' OR parent_purchase_order_id IS DISTINCT FROM expected_purchase_order_id THEN
            RAISE EXCEPTION 'Inventory transaction line % references purchase_order_line_id % (purchase_order_id=%) which does not match parent transaction % (transaction_type=%, purchase_order_id=%).',
                NEW.inventory_txn_line_id, NEW.purchase_order_line_id, expected_purchase_order_id, NEW.inventory_txn_id, parent_txn_type, parent_purchase_order_id;
        END IF;
    END IF;

    IF NEW.vendor_return_line_id IS NOT NULL THEN
        SELECT transaction_type, vendor_return_id
        INTO parent_txn_type, parent_vendor_return_id
        FROM inventory.""INVENTORY_TXN""
        WHERE organization_id = NEW.organization_id
          AND inventory_txn_id = NEW.inventory_txn_id;

        IF NOT FOUND THEN
            RAISE EXCEPTION 'Parent inventory transaction % was not found for vendor_return_line_id %.', NEW.inventory_txn_id, NEW.vendor_return_line_id;
        END IF;

        SELECT vendor_return_id
        INTO expected_vendor_return_id
        FROM purchasing.""VENDOR_RETURN_LINE""
        WHERE organization_id = NEW.organization_id
          AND vendor_return_line_id = NEW.vendor_return_line_id;

        IF NOT FOUND THEN
            RAISE EXCEPTION 'Referenced vendor return line % was not found for inventory transaction line %.', NEW.vendor_return_line_id, NEW.inventory_txn_line_id;
        END IF;

        IF parent_txn_type IS DISTINCT FROM 'VENDOR_RETURN_OUT' OR parent_vendor_return_id IS DISTINCT FROM expected_vendor_return_id THEN
            RAISE EXCEPTION 'Inventory transaction line % references vendor_return_line_id % (vendor_return_id=%) which does not match parent transaction % (transaction_type=%, vendor_return_id=%).',
                NEW.inventory_txn_line_id, NEW.vendor_return_line_id, expected_vendor_return_id, NEW.inventory_txn_id, parent_txn_type, parent_vendor_return_id;
        END IF;
    END IF;

    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE OR REPLACE FUNCTION purchasing.fn_verify_vendor_return_line_po_ownership()
RETURNS TRIGGER AS $$
DECLARE
    parent_org_id UUID;
    parent_supplier_id UUID;
    parent_branch_id UUID;
    po_org_id UUID;
    po_supplier_id UUID;
    po_branch_id UUID;
BEGIN
    SELECT organization_id, supplier_id, branch_id
    INTO parent_org_id, parent_supplier_id, parent_branch_id
    FROM purchasing.""VENDOR_RETURN""
    WHERE organization_id = NEW.organization_id
      AND vendor_return_id = NEW.vendor_return_id;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Parent purchasing.VENDOR_RETURN % was not found for VENDOR_RETURN_LINE %.', NEW.vendor_return_id, NEW.vendor_return_line_id;
    END IF;

    SELECT po.organization_id, po.supplier_id, po.branch_id
    INTO po_org_id, po_supplier_id, po_branch_id
    FROM purchasing.""PURCHASE_ORDER_LINE"" pol
    INNER JOIN purchasing.""PURCHASE_ORDER"" po
        ON po.organization_id = pol.organization_id
       AND po.purchase_order_id = pol.purchase_order_id
    WHERE pol.organization_id = NEW.organization_id
      AND pol.po_line_id = NEW.purchase_order_line_id;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Referenced purchasing.PURCHASE_ORDER_LINE % was not found for VENDOR_RETURN_LINE %.', NEW.purchase_order_line_id, NEW.vendor_return_line_id;
    END IF;

    IF po_org_id IS DISTINCT FROM parent_org_id
       OR po_supplier_id IS DISTINCT FROM parent_supplier_id
       OR po_branch_id IS DISTINCT FROM parent_branch_id THEN
        RAISE EXCEPTION 'Vendor return line % references purchase_order_line_id % whose purchase order (org=%, supplier=%, branch=%) does not match parent vendor return % (org=%, supplier=%, branch=%).',
            NEW.vendor_return_line_id, NEW.purchase_order_line_id, po_org_id, po_supplier_id, po_branch_id, NEW.vendor_return_id, parent_org_id, parent_supplier_id, parent_branch_id;
    END IF;

    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE OR REPLACE FUNCTION inventory.fn_verify_purchasing_txn_header_source_ownership()
RETURNS TRIGGER AS $$
DECLARE
    mismatched_line_id UUID;
BEGIN
    SELECT line.inventory_txn_line_id
    INTO mismatched_line_id
    FROM inventory.""INVENTORY_TXN_LINE"" line
    LEFT JOIN purchasing.""PURCHASE_ORDER_LINE"" pol
        ON pol.organization_id = line.organization_id
       AND pol.po_line_id = line.purchase_order_line_id
    LEFT JOIN purchasing.""VENDOR_RETURN_LINE"" vrl
        ON vrl.organization_id = line.organization_id
       AND vrl.vendor_return_line_id = line.vendor_return_line_id
    WHERE line.organization_id = NEW.organization_id
      AND line.inventory_txn_id = NEW.inventory_txn_id
      AND (
          (line.purchase_order_line_id IS NOT NULL AND (
              NEW.transaction_type IS DISTINCT FROM 'PURCHASE_RECEIPT'
              OR pol.po_line_id IS NULL
              OR NEW.purchase_order_id IS DISTINCT FROM pol.purchase_order_id))
          OR
          (line.vendor_return_line_id IS NOT NULL AND (
              NEW.transaction_type IS DISTINCT FROM 'VENDOR_RETURN_OUT'
              OR vrl.vendor_return_line_id IS NULL
              OR NEW.vendor_return_id IS DISTINCT FROM vrl.vendor_return_id))
      )
    LIMIT 1;

    IF FOUND THEN
        RAISE EXCEPTION 'Inventory transaction % update invalidates purchasing source ownership on child line %.',
            NEW.inventory_txn_id, mismatched_line_id;
    END IF;

    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE OR REPLACE FUNCTION purchasing.fn_verify_vendor_return_header_po_ownership()
RETURNS TRIGGER AS $$
DECLARE
    mismatched_line_id UUID;
BEGIN
    SELECT vrl.vendor_return_line_id
    INTO mismatched_line_id
    FROM purchasing.""VENDOR_RETURN_LINE"" vrl
    LEFT JOIN purchasing.""PURCHASE_ORDER_LINE"" pol
        ON pol.organization_id = vrl.organization_id
       AND pol.po_line_id = vrl.purchase_order_line_id
    LEFT JOIN purchasing.""PURCHASE_ORDER"" po
        ON po.organization_id = pol.organization_id
       AND po.purchase_order_id = pol.purchase_order_id
    WHERE vrl.organization_id = NEW.organization_id
      AND vrl.vendor_return_id = NEW.vendor_return_id
      AND (
          po.purchase_order_id IS NULL
          OR po.organization_id IS DISTINCT FROM NEW.organization_id
          OR po.supplier_id IS DISTINCT FROM NEW.supplier_id
          OR po.branch_id IS DISTINCT FROM NEW.branch_id
      )
    LIMIT 1;

    IF FOUND THEN
        RAISE EXCEPTION 'Vendor return % header update invalidates purchase order ownership on child line %.',
            NEW.vendor_return_id, mismatched_line_id;
    END IF;

    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS trg_prevent_supplier_payment_mutation ON purchasing.""SUPPLIER_PAYMENT"";
CREATE TRIGGER trg_prevent_supplier_payment_mutation
BEFORE UPDATE OR DELETE ON purchasing.""SUPPLIER_PAYMENT""
FOR EACH ROW EXECUTE FUNCTION purchasing.fn_prevent_supplier_payment_mutation();

DROP TRIGGER IF EXISTS trg_prevent_posted_vendor_return_mutation ON purchasing.""VENDOR_RETURN"";
CREATE TRIGGER trg_prevent_posted_vendor_return_mutation
BEFORE UPDATE OR DELETE ON purchasing.""VENDOR_RETURN""
FOR EACH ROW EXECUTE FUNCTION purchasing.fn_prevent_posted_vendor_return_mutation();

DROP TRIGGER IF EXISTS trg_prevent_posted_vendor_return_line_mutation ON purchasing.""VENDOR_RETURN_LINE"";
CREATE TRIGGER trg_prevent_posted_vendor_return_line_mutation
BEFORE UPDATE OR DELETE ON purchasing.""VENDOR_RETURN_LINE""
FOR EACH ROW EXECUTE FUNCTION purchasing.fn_prevent_posted_vendor_return_mutation();

DROP TRIGGER IF EXISTS trg_prevent_post_commit_vendor_return_line_insert ON purchasing.""VENDOR_RETURN_LINE"";
CREATE TRIGGER trg_prevent_post_commit_vendor_return_line_insert
AFTER INSERT ON purchasing.""VENDOR_RETURN_LINE""
FOR EACH ROW EXECUTE FUNCTION purchasing.fn_prevent_post_commit_vendor_return_line_insert();

DROP TRIGGER IF EXISTS trg_verify_purchasing_txn_line_source_ownership ON inventory.""INVENTORY_TXN_LINE"";
CREATE CONSTRAINT TRIGGER trg_verify_purchasing_txn_line_source_ownership
AFTER INSERT OR UPDATE ON inventory.""INVENTORY_TXN_LINE""
DEFERRABLE INITIALLY DEFERRED
FOR EACH ROW EXECUTE FUNCTION inventory.fn_verify_purchasing_txn_line_source_ownership();

DROP TRIGGER IF EXISTS trg_verify_vendor_return_line_po_ownership ON purchasing.""VENDOR_RETURN_LINE"";
CREATE CONSTRAINT TRIGGER trg_verify_vendor_return_line_po_ownership
AFTER INSERT OR UPDATE ON purchasing.""VENDOR_RETURN_LINE""
DEFERRABLE INITIALLY DEFERRED
FOR EACH ROW EXECUTE FUNCTION purchasing.fn_verify_vendor_return_line_po_ownership();

DROP TRIGGER IF EXISTS trg_verify_purchasing_txn_header_source_ownership ON inventory.""INVENTORY_TXN"";
CREATE CONSTRAINT TRIGGER trg_verify_purchasing_txn_header_source_ownership
AFTER UPDATE OF transaction_type, purchase_order_id, vendor_return_id ON inventory.""INVENTORY_TXN""
DEFERRABLE INITIALLY DEFERRED
FOR EACH ROW EXECUTE FUNCTION inventory.fn_verify_purchasing_txn_header_source_ownership();

DROP TRIGGER IF EXISTS trg_verify_vendor_return_header_po_ownership ON purchasing.""VENDOR_RETURN"";
CREATE CONSTRAINT TRIGGER trg_verify_vendor_return_header_po_ownership
AFTER UPDATE OF organization_id, supplier_id, branch_id ON purchasing.""VENDOR_RETURN""
DEFERRABLE INITIALLY DEFERRED
FOR EACH ROW EXECUTE FUNCTION purchasing.fn_verify_vendor_return_header_po_ownership();
";

    /// <summary>
    /// Drops all 8 Stage 3 triggers first, then drops all 7 Stage 3 trigger functions.
    /// </summary>
    public const string DropFunctionsAndTriggersSql = @"
DROP TRIGGER IF EXISTS trg_verify_vendor_return_header_po_ownership ON purchasing.""VENDOR_RETURN"";
DROP TRIGGER IF EXISTS trg_verify_purchasing_txn_header_source_ownership ON inventory.""INVENTORY_TXN"";
DROP TRIGGER IF EXISTS trg_verify_vendor_return_line_po_ownership ON purchasing.""VENDOR_RETURN_LINE"";
DROP TRIGGER IF EXISTS trg_verify_purchasing_txn_line_source_ownership ON inventory.""INVENTORY_TXN_LINE"";
DROP TRIGGER IF EXISTS trg_prevent_post_commit_vendor_return_line_insert ON purchasing.""VENDOR_RETURN_LINE"";
DROP TRIGGER IF EXISTS trg_prevent_posted_vendor_return_line_mutation ON purchasing.""VENDOR_RETURN_LINE"";
DROP TRIGGER IF EXISTS trg_prevent_posted_vendor_return_mutation ON purchasing.""VENDOR_RETURN"";
DROP TRIGGER IF EXISTS trg_prevent_supplier_payment_mutation ON purchasing.""SUPPLIER_PAYMENT"";

DROP FUNCTION IF EXISTS purchasing.fn_verify_vendor_return_header_po_ownership();
DROP FUNCTION IF EXISTS inventory.fn_verify_purchasing_txn_header_source_ownership();
DROP FUNCTION IF EXISTS purchasing.fn_verify_vendor_return_line_po_ownership();
DROP FUNCTION IF EXISTS inventory.fn_verify_purchasing_txn_line_source_ownership();
DROP FUNCTION IF EXISTS purchasing.fn_prevent_post_commit_vendor_return_line_insert();
DROP FUNCTION IF EXISTS purchasing.fn_prevent_posted_vendor_return_mutation();
DROP FUNCTION IF EXISTS purchasing.fn_prevent_supplier_payment_mutation();
";
}
