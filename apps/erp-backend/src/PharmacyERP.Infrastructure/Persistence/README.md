# Persistence Layer (`PharmacyERP.Infrastructure/Persistence`)

Contains Entity Framework Core 10 database access, PostgreSQL RLS enforcement, immutability triggers, and development seeding:

- **`Database/`:** `PharmacyDbContext.cs` (Wave 0 clean root applying global tenant query filters and `DeleteBehavior.Restrict`) + 5 module partials (`.Identity.cs`, `.Catalog.cs`, `.Inventory.cs`, `.Integration.cs`, `.Sales.cs`) and `DesignTimePharmacyDbContextFactory.cs`.
- **`Configurations/`:** 31 `IEntityTypeConfiguration<TEntity>` classes across `Identity/`, `Catalog/`, `Inventory/`, `Integration/`, and `Sales/`.
- **`Migrations/`:** 5 cumulative EF Core migrations (`Stage1InitialSchemaAndSecurity` through `Stage2UxHardeningAndDeferredRefund`) + `PharmacyDbContextModelSnapshot`.
- **`Repositories/` & `UoW/`:** `GenericRepository<T>`, module repositories (`Identity/`, `Catalog/`, `Inventory/`, `Integration/`, `Sales/`, `Sync/`, `Dashboard/`), and `UnitOfWork` (transaction-local `set_config('app.organization_id', ..., true)`).
- **`Interceptors/`:** `TenantRlsConnectionInterceptor` (fails fast if any command runs outside an active transaction or without bound tenant/system-bypass context).
- **`Security/` & `Triggers/`:** `provision_db_roles.sql`, `DatabaseRoleSecuritySql`, `DatabaseSecurityStartupCheck`, `RlsAndAuditProtectionSql` (`31/31` `ENABLE` + `FORCE ROW LEVEL SECURITY`), `InventoryLedgerImmutabilitySql`, and `SalesImmutabilityAndSourceConstraintSql` (`13` total PostgreSQL triggers).
- **`Seeding/`:** `DevDatabaseSeeder`, `DevDatabaseSeeder.MedCareRichExpansion`, and `DevSeedConstants` (idempotent `MEDCARE`, `ALNOUR`, and `GREENLEAF` Development seed).
