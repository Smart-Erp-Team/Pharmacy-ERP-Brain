namespace PharmacyERP.Infrastructure.Persistence.Configurations.Inventory;

public class InventoryTxnConfiguration : IEntityTypeConfiguration<InventoryTxn>
{
    public void Configure(EntityTypeBuilder<InventoryTxn> builder)
    {
        builder.ToTable("INVENTORY_TXN", "inventory");

        builder.HasKey(x => x.InventoryTxnId);

        // Column Mappings
        builder.Property(x => x.InventoryTxnId).HasColumnName("inventory_txn_id");
        builder.Property(x => x.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(x => x.TransactionNo).HasColumnName("transaction_no").HasMaxLength(40).IsRequired();
        builder.Property(x => x.TransactionType)
            .HasColumnName("transaction_type")
            .HasConversion<string>()
            .HasMaxLength(30)
            .IsRequired();
        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(x => x.ReasonCode).HasColumnName("reason_code").HasMaxLength(40);
        builder.Property(x => x.Note).HasColumnName("note").HasMaxLength(500);
        builder.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(100).IsRequired();
        builder.Property(x => x.CreatedByEmployeeId).HasColumnName("created_by_employee_id").IsRequired();
        builder.Property(x => x.ReversesInventoryTxnId).HasColumnName("reverses_inventory_txn_id");

        builder.Property(x => x.SalesOrderId).HasColumnName("sales_order_id");
        builder.Property(x => x.SalesReturnId).HasColumnName("sales_return_id");
        builder.Property(x => x.PurchaseOrderId).HasColumnName("purchase_order_id");
        builder.Property(x => x.VendorReturnId).HasColumnName("vendor_return_id");
        builder.Property(x => x.SupplierInvoiceNo).HasColumnName("supplier_invoice_no").HasColumnType("varchar(60)").HasMaxLength(60);

        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(x => x.PostedAt).HasColumnName("posted_at").HasColumnType("timestamptz");

        // Alternate Keys
        builder.HasAlternateKey(x => new { x.OrganizationId, x.InventoryTxnId, x.BranchId });
        builder.HasAlternateKey(x => new { x.OrganizationId, x.InventoryTxnId });

        // Unique & Query Indexes
        builder.HasIndex(x => new { x.OrganizationId, x.BranchId, x.TransactionNo }).IsUnique();
        builder.HasIndex(x => new { x.OrganizationId, x.BranchId, x.TransactionType, x.IdempotencyKey }).IsUnique();
        builder.HasIndex(x => new { x.OrganizationId, x.BranchId, x.PostedAt, x.InventoryTxnId });

        // Partial unique indexes enforce at-most-one ledger posting per sales order or sales return movement type.
        builder.HasIndex(x => new { x.OrganizationId, x.SalesOrderId }, "IX_INVENTORY_TXN_org_sales_order_sale_issue")
            .IsUnique()
            .HasFilter("transaction_type = 'SALE_ISSUE' AND sales_order_id IS NOT NULL");

        builder.HasIndex(x => new { x.OrganizationId, x.SalesReturnId }, "IX_INVENTORY_TXN_org_sales_return_in")
            .IsUnique()
            .HasFilter("transaction_type = 'SALES_RETURN_IN' AND sales_return_id IS NOT NULL");

        builder.HasIndex(x => new { x.OrganizationId, x.SalesReturnId }, "IX_INVENTORY_TXN_org_sales_return_scrap_out")
            .IsUnique()
            .HasFilter("transaction_type = 'SCRAP_OUT' AND sales_return_id IS NOT NULL");

        // Enforce at-most-one VENDOR_RETURN_OUT ledger posting per vendor return; do not restrict multiple PURCHASE_RECEIPT postings per PO.
        builder.HasIndex(x => new { x.OrganizationId, x.VendorReturnId }, "IX_INVENTORY_TXN_org_vendor_return_out")
            .IsUnique()
            .HasFilter("transaction_type = 'VENDOR_RETURN_OUT' AND vendor_return_id IS NOT NULL");

        builder.HasIndex(x => new { x.OrganizationId, x.ReversesInventoryTxnId }, "IX_INVENTORY_TXN_org_reverses_txn")
            .IsUnique()
            .HasFilter("reverses_inventory_txn_id IS NOT NULL AND status <> 'CANCELLED'");

        // Check Constraints
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_INVENTORY_TXN_status", "status IN ('DRAFT', 'POSTED', 'CANCELLED')");
            t.HasCheckConstraint("CK_INVENTORY_TXN_type", "transaction_type IN ('OPENING_BALANCE', 'ADJUSTMENT_IN', 'ADJUSTMENT_OUT', 'SALE_ISSUE', 'SALES_RETURN_IN', 'PURCHASE_RECEIPT', 'VENDOR_RETURN_OUT', 'SCRAP_OUT', 'REVERSAL')");
            t.HasCheckConstraint(
                "CK_INVENTORY_TXN_source_links",
                "(transaction_type = 'SALE_ISSUE' AND sales_order_id IS NOT NULL AND sales_return_id IS NULL AND purchase_order_id IS NULL AND vendor_return_id IS NULL) " +
                "OR (transaction_type IN ('SALES_RETURN_IN', 'SCRAP_OUT') AND sales_return_id IS NOT NULL AND sales_order_id IS NULL AND purchase_order_id IS NULL AND vendor_return_id IS NULL) " +
                "OR (transaction_type = 'PURCHASE_RECEIPT' AND purchase_order_id IS NOT NULL AND sales_order_id IS NULL AND sales_return_id IS NULL AND vendor_return_id IS NULL) " +
                "OR (transaction_type = 'VENDOR_RETURN_OUT' AND vendor_return_id IS NOT NULL AND sales_order_id IS NULL AND sales_return_id IS NULL AND purchase_order_id IS NULL) " +
                "OR (transaction_type IN ('OPENING_BALANCE', 'ADJUSTMENT_IN', 'ADJUSTMENT_OUT', 'REVERSAL') AND sales_order_id IS NULL AND sales_return_id IS NULL AND purchase_order_id IS NULL AND vendor_return_id IS NULL)");
        });

        // Composite Foreign Keys
        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.BranchId })
            .HasPrincipalKey(x => new { x.OrganizationId, x.BranchId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Employee>()
            .WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.CreatedByEmployeeId })
            .HasPrincipalKey(x => new { x.OrganizationId, x.EmployeeId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.ReversesInventoryTxn)
            .WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.ReversesInventoryTxnId })
            .HasPrincipalKey(x => new { x.OrganizationId, x.InventoryTxnId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SalesOrder>()
            .WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.BranchId, x.SalesOrderId })
            .HasPrincipalKey(x => new { x.OrganizationId, x.BranchId, x.SalesOrderId })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SalesReturn>()
            .WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.BranchId, x.SalesReturnId })
            .HasPrincipalKey(x => new { x.OrganizationId, x.BranchId, x.ReturnId })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<PurchaseOrder>()
            .WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.BranchId, x.PurchaseOrderId })
            .HasPrincipalKey(x => new { x.OrganizationId, x.BranchId, x.PurchaseOrderId })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<VendorReturn>()
            .WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.BranchId, x.VendorReturnId })
            .HasPrincipalKey(x => new { x.OrganizationId, x.BranchId, x.VendorReturnId })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
    }
}