# Persistence Layer (`PharmacyERP.Infrastructure/Persistence`)

Contains Entity Framework Core 10 database access, PostgreSQL RLS enforcement, immutability triggers, and development seeding:

- **`Database/`:** `PharmacyDbContext.cs` (Wave 0 clean root applying global tenant query filters and `DeleteBehavior.Restrict`) + 6 module partials (`.Identity.cs`, `.Catalog.cs`, `.Inventory.cs`, `.Integration.cs`, `.Sales.cs`, `.Purchasing.cs`) and `DesignTimePharmacyDbContextFactory.cs`.
- **`Configurations/`:** 38 `IEntityTypeConfiguration<TEntity>` classes across `Identity/`, `Catalog/`, `Inventory/`, `Integration/`, `Sales/`, and `Purchasing/`.
- **`Migrations/`:** 9 cumulative EF Core migrations (`Stage1InitialSchemaAndSecurity` through `AddStage3AuditSqlHardening`) + `PharmacyDbContextModelSnapshot`.
- **`Repositories/` & `UoW/`:** `GenericRepository<T>`, module repositories (`Identity/`, `Catalog/`, `Inventory/`, `Integration/`, `Sales/`, `Purchasing/`, `Sync/`, `Dashboard/`), and `UnitOfWork` (transaction-local `set_config('app.organization_id', ..., true)`).
- **`Interceptors/`:** `TenantRlsConnectionInterceptor` (fails fast if any command runs outside an active transaction or without bound tenant/system-bypass context).
- **`Security/` & `Triggers/`:** `provision_db_roles.sql`, `DatabaseRoleSecuritySql`, `DatabaseSecurityStartupCheck`, `RlsAndAuditProtectionSql` (`38/38` `ENABLE` + `FORCE ROW LEVEL SECURITY`), `InventoryLedgerImmutabilitySql`, `SalesImmutabilityAndSourceConstraintSql`, `PurchasingImmutabilityAndSourceConstraintSql` (`21` total PostgreSQL triggers), and `BranchLocalNodePurgeSql` (`integration.fn_purge_branch_local_node_data` covering all `38` tables).
- **`Seeding/`:** `DevDatabaseSeeder`, `DevDatabaseSeeder.MedCareRichExpansion`, `DevDatabaseSeeder.Stage3`, and `DevSeedConstants` (idempotent `MEDCARE`, `ALNOUR`, and `GREENLEAF` Development seed across Stage 1–3).
