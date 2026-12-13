# Pharmacy ERP Backend-Only Master Specification (v1.2 — Stage 1, Stage 2 & Stage 3 As-Built Reconciled)

**Document Version:** `v1.2` (Reconciled against Live Stage 1 + Stage 2 + Dual-Runtime LocalNode + Full-History Bootstrap + Stage 3 Purchasing Codebase & Contracts)  
**Historical Baseline (Frozen, Untouched):** `apps/erp-backend/_audit_docs/01_master_spec/ERP-Backend-Blueprint-v1.1.md`  
**Verification Date:** `2026-12-13`  
**Verification Basis:** Direct line-by-line inspection of the live `apps/erp-backend/` solution (`PharmacyERP.Domain`, `PharmacyERP.Application`, `PharmacyERP.Infrastructure`, `PharmacyERP.Api`, `PharmacyERP.UnitTests`, `PharmacyERP.IntegrationTests`), all 9 cumulative Stage 1+2+3 EF Core migrations, PostgreSQL RLS/trigger/grant SQL scripts (including `PurchasingImmutabilityAndSourceConstraintSql.cs` and `BranchLocalNodePurgeSql.cs`), `apps/erp-backend/contracts/openapi.v1.json`, `apps/erp-backend/contracts/schemas/*.json`, `apps/erp-backend/contracts/README.md`, repo-root `../../contracts/openapi.erp.yaml`, `ContractsArtifactSyncTests.cs`, `DevDatabaseSeeder*.cs`, `16_STAGE2_FINAL_BENCHMARK_REPORT.md`, `17_STAGE3_MULTI_AGENT_AUDIT_FINDINGS.md`, and `18_STAGE3_FINAL_BENCHMARK_REPORT.md`.

### Live As-Built Verification Snapshot (Stage 1 + Stage 2 + Stage 3 Complete)

| Dimension | Verified Live Codebase (Stage 1 + Stage 2 + Stage 3 Purchasing) |
| --- | --- |
| **Runtime & Framework** | `.NET 10.0` (`net10.0`), ASP.NET Core, EF Core `10.0.13`, Npgsql `10.0.3`, Swashbuckle `10.3.0` |
| **Database Schemas** | **6 live schemas**: `identity`, `catalog`, `inventory`, `integration`, `sales`, `purchasing` |
| **Physical Tables & FORCE RLS** | **38 live tables** (`20` Stage 1 + `11` Stage 2 + `7` Stage 3 incl. `SUPPLIER_PRODUCT`) — **38/38** protected by `ENABLE` + `FORCE ROW LEVEL SECURITY` |
| **EF Core Migrations** | **9 cumulative migrations** (`Stage1InitialSchemaAndSecurity`, `AddUserSecurityStamp`, `Stage2SalesAndOfflineSync`, `Stage2GlobalAuditHardening`, `Stage2UxHardeningAndDeferredRefund`, `Stage3PurchasingAndSync`, `Stage3SupplierCatalogAndReceivingMetadata`, `AddBranchLocalNodePurgeFunction`, `AddStage3AuditSqlHardening`) — 100% synced with `PharmacyDbContextModelSnapshot` |
| **Live HTTP Endpoints** | **107 live operations** (`106` controller actions across `26` controllers + `GET /.well-known/jwks.json`) across `84` OpenAPI path items (`48` Stage 1 + `28` Stage 2 [`24` Core + `4` `LocalNode`] + `31` Stage 3 [`28` Purchasing + `3` Canonical]) |
| **OpenAPI & Wire Schemas** | OpenAPI `3.0.4`, **`225` component schemas**, `24` wire enums (`28` Domain enums total), `Bearer` JWT + `X-Branch-Enrollment-Token` (sync), strict `snake_case`, string-only enums, native JSON numbers |
| **Error Codes** | **12** `ErrorCode` enum values (incl. `EXPIRY_POLICY_VIOLATION` & `SYNC_CURSOR_EXPIRED`) + `"INTERNAL_SERVER_ERROR"` (`13` codes in `api-error-envelope.schema.json`) |
| **Verification Proof** | `0 Error(s), 0 Warning(s)` (`verify-task.ps1 -Full`); **2,734 / 2,734** executed tests (`2,417` Unit + `317` Integration, `0 Failed, 0 Skipped`) including `ContractsArtifactSyncTests`, `Stage3RlsAndTriggersTests`, `Stage3AuditRegressionTests`, and `Stage3AuditRegressionIntegrationTests`; Stage 1 **`100,000`-req** pass, Stage 2 **`13,851`-req** benchmark **`GO`**, and Stage 3 **`3,466+`-req** real-PostgreSQL benchmark **`GO`** (`0 P0`, `0 P1`, `0` 5xx, `0` deadlocks, `0 / 591` ledger mismatches, `100%` Cloud/BranchLocal WAC & ledger parity) |

---

## Table of Contents

- [1. Document Overview & Architectural Baseline](#1-document-overview-architectural-baseline)
  - [1.1 Note on Scope and Hierarchy of Authority](#11-note-on-scope-and-hierarchy-of-authority)
  - [1.2 Integrated MVP Contract](#12-integrated-mvp-contract)
  - [1.3 Architectural Principles](#13-architectural-principles)
  - [1.4 Fixed Technology Stack](#14-fixed-technology-stack)
  - [1.5 Backend MVP Scope](#15-backend-mvp-scope)
- [2. System & Component Architecture](#2-system-component-architecture)
  - [2.1 Distributed System Architecture (Cloud & Branch-Local POS)](#21-distributed-system-architecture-cloud-branch-local-pos)
  - [2.2 ERP Backend Modular Monolith Structure](#22-erp-backend-modular-monolith-structure)
  - [2.3 Onion Architecture Solution Layout & Layer Responsibilities](#23-onion-architecture-solution-layout-layer-responsibilities)
  - [2.4 Integration Architecture & The Canonical Model](#24-integration-architecture-the-canonical-model)
  - [2.5 Canonical Adapter Capabilities and Controls](#25-canonical-adapter-capabilities-and-controls)
  - [2.6 Canonical Reads and Incremental Change Feeds](#26-canonical-reads-and-incremental-change-feeds)
  - [2.7 Approved Canonical Write Boundary](#27-approved-canonical-write-boundary)
- [3. Data Architecture & Persistence Model](#3-data-architecture-persistence-model)
  - [3.1 Core Data Architecture & Storage Boundaries](#31-core-data-architecture-storage-boundaries)
  - [3.2 Database Deployment Topology: Cloud erp_db vs. Branch-Local Databases](#32-database-deployment-topology-cloud-erp_db-vs-branch-local-databases)
  - [3.3 Shared Database Conventions, Identifiers & Data Types](#33-shared-database-conventions-identifiers-data-types)
  - [3.4 Address Value Object Specification](#34-address-value-object-specification)
  - [3.5 Single DbContext, EF Core Rules & Repositories](#35-single-dbcontext-ef-core-rules-repositories)
  - [3.6 Conceptual ERP Domain Model & ERD Overview](#36-conceptual-erp-domain-model-erd-overview)
- [4. Branch Offline Operation & Data Synchronization](#4-branch-offline-operation-data-synchronization)
  - [4.1 Offline POS Architecture & Execution Model](#41-offline-pos-architecture-execution-model)
  - [4.2 Durable Operation Queues: SYNC_OUTBOX and SYNC_INBOX](#42-durable-operation-queues-sync_outbox-and-sync_inbox)
    - [4.2.1 Conditional Serialized-Text Payload Protocol](#421-conditional-serialized-text-payload-protocol)
  - [4.3 Synchronization Flow, Delta Feeds & Conflict Policy](#43-synchronization-flow-delta-feeds-conflict-policy)
  - [4.4 Synchronization Endpoints & Data Contracts](#44-synchronization-endpoints-data-contracts)
- [5. Stage 1 Specification — Organization, Identity, Catalog & Inventory Ledger (As-Built)](#5-stage-1-specification-organization-identity-catalog-inventory-ledger)
  - [5.1 Stage Purpose & Tenant Root](#51-stage-purpose-tenant-root)
  - [5.2 Database Schema & ERD (Verified Live Stage 1 Core + Hardening)](#52-database-schema-erd)
  - [5.3 Exact Fields, Constraints, Indexes, RLS, Triggers & Grants](#53-exact-fields-constraints-indexes-navigation-properties)
  - [5.4 Product Reorder Rule Specification](#54-product-reorder-rule-specification)
  - [5.5 Stage 1 Business Rules, Invariants & Cross-Module Contracts](#55-stage-1-business-rules-invariants)
  - [5.6 Stage 1 API Request/Response DTO Contracts](#56-stage-1-api-requestresponse-dto-contracts)
  - [5.7 Stage 1 Canonical Integration Contract](#57-stage-1-canonical-integration-contract)
  - [5.8 Stage 1 Core API Endpoints (48 Baseline Operations)](#58-stage-1-api-endpoints)
  - [5.9 Stage 1 Domain Functional Breakdown](#59-stage-1-domain-functional-breakdown)
- [6. Stage 2 Specification — POS Sales, Invoicing, Returns, Deferred Refunds, Sync, Dashboard & LocalNode (As-Built)](#6-stage-2-specification-cashier-pos-sales-invoicing-payments-returns)
  - [6.1 Stage Purpose & Operational Scope](#61-stage-purpose-cashier-only-scope)
  - [6.2 Database Schema & ERD (Verified Live Stage 2)](#62-database-schema-erd)
  - [6.3 Persisted Fields, Constraints & Navigation Properties](#63-persisted-fields-constraints-navigation-properties)
  - [6.4 Sale, Stock, Cash Payment, Return, Deferred Refund & LocalNode Rules](#64-sale-stock-cash-payment-and-return-business-rules)
  - [6.5 Stage 2 API Request/Response DTO Contracts](#65-stage-2-api-requestresponse-dto-contracts)
  - [6.6 Stage 2 Canonical Integration Contract](#66-stage-2-canonical-integration-contract)
  - [6.7 Stage 2 API Endpoints & Controller Conventions (All 28 Stage 2 Operations)](#67-stage-2-api-endpoints-controller-conventions)
  - [6.8 Stage 2 Domain Functional Breakdown](#68-stage-2-domain-functional-breakdown)
- [7. Stage 3 Specification — Purchasing Cycle, One-Step PO Receiving, Supplier Payments & Vendor Returns (Verified Live As-Built)](#7-stage-3-specification-purchasing-cycle-one-step-po-receiving-supplier-payments)
  - [7.1 Stage Purpose & Purchasing Scope](#71-stage-purpose-purchasing-scope)
  - [7.2 Database Schema & ERD (Verified Live Stage 3)](#72-database-schema-erd)
  - [7.3 Exact Fields, Constraints, Indexes, RLS & Triggers](#73-exact-fields-constraints-navigation-properties)
  - [7.4 Purchase Value Rules & Landed Cost Allocation](#74-purchase-value-rules-landed-cost-allocation)
  - [7.5 Onion Architecture Implementation (Domain, Infrastructure, Application, API)](#75-onion-architecture-implementation-domain-infrastructure-application-api)
  - [7.6 Business Logic, Concurrency, Shelf-Life & Dual-Runtime Sync](#76-business-logic-edge-cases)
  - [7.7 Stage 3 API Request/Response DTO Contracts](#77-stage-3-api-requestresponse-dto-contracts)
  - [7.8 Stage 3 Canonical Purchase Order & Supplier Contract](#78-stage-3-canonical-purchase-order-contract)
  - [7.9 Stage 3 API Endpoints Contract (All 31 Stage 3 Operations)](#79-stage-3-api-endpoints-contract)
  - [7.10 Stage 3 Domain Functional Breakdown](#710-stage-3-domain-functional-breakdown)
- [8. Cross-Cutting Backend Contracts & Interfaces](#8-cross-cutting-backend-contracts-interfaces)
  - [8.1 ERP Internal Application Query/Command & Cross-Module Interfaces](#81-erp-internal-application-querycommand-interfaces)
  - [8.2 Canonical HTTP API Specifications & Staged Endpoints](#82-canonical-http-api-specifications-staged-endpoints)
  - [8.3 Canonical Draft Purchase Order Command](#83-canonical-draft-purchase-order-command)
  - [8.4 ERP Eventing & Transactional Outbox Contract](#84-erp-eventing-transactional-outbox-contract)
  - [8.5 Authentication & JWT Token Claims Contract](#85-authentication-jwt-token-claims-contract)
  - [8.6 Standard API Error Contract & Validation Envelopes](#86-standard-api-error-contract-validation-envelopes)
  - [8.7 Observability, Distributed Tracing, W3C Traceparent & Dev Error Logging](#87-observability-distributed-tracing-w3c-traceparent)
  - [8.8 ERP API Consumer Contract](#88-erp-api-consumer-contract)
  - [8.9 Consolidated Cross-Stage Rules](#89-consolidated-cross-stage-rules)
- [9. Security, Governance & Audit Architecture](#9-security-governance-audit-architecture)
  - [9.1 Security Architecture & Controls](#91-security-architecture-controls)
  - [9.2 AI Write Restrictions & Policy Engine Boundary](#92-ai-write-restrictions-policy-engine-boundary)
  - [9.3 System of Record Audit Logging (integration.AUDIT_LOG)](#93-system-of-record-audit-logging-integrationaudit_log)
- [10. Testing, Quality Verification & Release Gates](#10-testing-quality-verification-release-gates)
  - [10.1 Backend Testing Strategy & Verified Stage 1 Results](#101-backend-testing-strategy)
  - [10.2 Development Phases & Cumulative ERD Dependency Rules](#102-development-phases-cumulative-erd-dependency-rules)
  - [10.3 Backend Critical Path Analysis](#103-backend-critical-path-analysis)
  - [10.4 Cross-Stage Release Checklist & Verification Gates](#104-cross-stage-release-checklist-verification-gates)
  - [10.5 Application Service Design Rule](#105-application-service-design-rule)
- [11. Deployment, Infrastructure & Operational Baseline](#11-deployment-infrastructure-operational-baseline)
  - [11.1 Container & Service Deployment Architecture](#111-container-service-deployment-architecture)
  - [11.2 Cloud and Branch-Local Delivery Baseline](#112-cloud-and-branch-local-delivery-baseline)
  - [11.3 Backend Repository Structure & Artifact Layout](#113-backend-repository-structure-artifact-layout)
- [12. Risks and Open Architectural Decisions](#12-risks-and-open-architectural-decisions)
  - [12.1 Technical Risks and Mitigations](#121-technical-risks-and-mitigations)
  - [12.2 Open & Resolved Architectural Decisions](#122-open-architectural-decisions)
- [13. Scope Review, Deferred Material & Planned Platform Extensions](#13-scope-review-deferred-material)
  - [13.1 Pending Product or Architecture Decisions](#131-pending-product-or-architecture-decisions)
  - [13.2 Planned Platform Extensions (Post-Stage 3 / SaaS Readiness)](#132-planned-platform-extensions-post-stage-3-saas-readiness)

---

<a id="1-document-overview-architectural-baseline"></a>
## 1. Document Overview & Architectural Baseline

<a id="11-note-on-scope-and-hierarchy-of-authority"></a>
### 1.1 Note on Scope and Hierarchy of Authority

This document (`ERP-Backend-Blueprint-v1.2.md`) is the **code-verified Master Specification** for the Pharmacy ERP Backend (`apps/erp-backend/`). It supersedes `ERP-Backend-Blueprint-v1.1.md` as the operational reference for Stage 1, Stage 2, and Stage 3 while leaving `v1.1` untouched as the frozen pre-implementation historical baseline.

**Authority Hierarchy:**
1. **Stage 1, Stage 2 & Stage 3 (Implemented & Verified Live Baseline):** Every table, column, constraint, index, PostgreSQL RLS policy, trigger, role grant, middleware, auth policy, DTO, wire format, `ErrorCode`, HTTP endpoint, and cross-module interface in Sections 1–11 reflects the **verified live C# codebase** (Stage 1 Core, Stage 2 Sales/Returns/Sync, Dual-Runtime `LocalNode` Self-Enrollment, UX Hardening, Full-History Bootstrap + Production-Safe Admin Node Reset, and Stage 3 Purchasing) and generated **`apps/erp-backend/contracts/openapi.v1.json`** (asserted automatically by `ContractsArtifactSyncTests`).
2. **Post-Stage 3 Extensions (Planned Roadmap):** Section 13.2 documents future SaaS and installer packaging extensions built on top of the completed 3-stage MVP core.

The backend ERD and API are released across three cumulative, live-verified stages:
- **Stage 1 (Implemented & Verified):** Organization, Identity, Auth/JWKS, Catalog, UOMs, Reorder Rules, Inventory Ledger, Stock Balances, Core Integration (Outbox/Audit/Idempotency), and Stage 1 Canonical API (`48` baseline operations, `20` RLS tables).
- **Stage 2 (Implemented & Verified + UX Hardening + Full-History Bootstrap & Reset):** POS Sales Orders, Invoices, Cash Payments, Sales Returns (`RESTOCK`/`QUARANTINE`/`SCRAP`), Deferred Cash Refunds, `BranchLocal <-> Cloud` Sync (`SYNC_OUTBOX`, `SYNC_INBOX`, `SYNC_BRANCH_CURSOR`), Self-Enrolling `LocalNode` with full-history bootstrap hydration & production-safe `AdminOnly` decommission reset, Workspace Dashboard Overview, GS1 Barcode Resolution, Self-Service Password Change, `Pharmacist` POS write parity, and Stage 2 Canonical Read APIs + unified `CanonicalOutboxCursor` (`+28` operations -> `76` cumulative, `31` RLS tables).
- **Stage 3 (Implemented & Verified — Purchasing):** Suppliers, Supplier Product Catalog (`SUPPLIER_PRODUCT`), Purchase Orders (7-state lifecycle + proportional landed-cost allocation + margin alerts), One-Step `BranchLocal` Partial Receiving & Cancel-Remaining, Supplier Cash Payments, Vendor Returns (`VENDOR_RETURN_OUT`), Stage 3 Offline Sync (`SyncOperationType` `4..6` + Stage 3 bootstrap hydration), and Stage 3 Canonical APIs (`GET /canonical/suppliers`, `GET /canonical/purchase-orders`, `POST /canonical/purchase-orders/drafts`) (`+31` operations -> **`107` live total**, `+7` RLS tables -> **`38` RLS tables** across **`6` schemas**).

<a id="12-integrated-mvp-contract"></a>
### 1.2 Integrated MVP Contract

| Area | Backend requirement & live status |
| --- | --- |
| Delivery model | Three cumulative backend ERD/API stages — **all three complete and verified** (`2,734 / 2,734` executed test cases, **`107` live HTTP operations**, **`38` `FORCE RLS` tables** across **`6` schemas**). |
| .NET backend | One `.NET 10.0` modular-monolith codebase (`PharmacyERP.sln`) and single `PharmacyDbContext`, deployed as `Cloud` ERP API or `BranchLocal` runtime via `ERP_RUNTIME_MODE` (with dynamic self-enrollment via `IBranchNodeStateStore`). |
| Database | Shared cloud PostgreSQL `erp_db` stores multiple organizations; branch-local PostgreSQL uses the same logical ERP schema and **9 cumulative Stage 1+2+3 EF migrations**. Live schemas (**6**): `identity`, `catalog`, `inventory`, `integration`, `sales`, `purchasing` (`38` tables). |
| Organization scope | Each pharmacy owner is an Organization/tenant. Every tenant-owned row carries non-null `organization_id`; branch operations are scoped by `branch_id`. Tenant context comes strictly from authenticated JWT claims (`ITenantContext`), never from an untrusted request field. Enforced in depth by EF Global Query Filters + PostgreSQL `ENABLE` and `FORCE ROW LEVEL SECURITY` on all **`38` live tables**. |
| POS & Purchasing scope *(Live S2/S3)* | Retail POS walk-in sales operated by `Cashier`, `Pharmacist`, and `Admin` (`PosCashierOrAdmin`). Purchasing (`suppliers`, `supplier-products`, `purchase-orders`, `supplier-payments`, `vendor-returns`) enforces tiered `PurchasingReadAccess`/`PurchasingOperationsAccess` (`Admin,Pharmacist`) and `PurchasingAdminAccess` (`Admin` only), strictly denying `Cashier` (`403 FORBIDDEN`). |
| Offline operation *(Live S2/S3)* | Branch-local API executes adjustments, POS sales, returns, deferred refunds, PO receiving/cancel-remaining, and vendor returns offline, staging immutable facts into `SYNC_OUTBOX` (all **7** `SyncOperationType` values `1..7` live). `BranchSyncBackgroundWorker` + `POST /api/v1/local-node/sync-now` push to `POST /api/v1/sync/operations` (`SYNC_INBOX` deduplicates by `operation_id` and enforces contiguous `branch_sequence`) and pull `/sync/bootstrap` & `/sync/changes`. `GET /api/v1/sync/bootstrap` hydrates full branch operational history, stock balances, and Stage 3 suppliers/POs/payments/vendor returns onto fresh/replacement `BranchLocal` nodes, and `POST /api/v1/local-node/reset` provides production-safe `AdminOnly` decommission with auto-drain & atomic 38-table purge. |
| Inventory source of truth | Append-only `inventory."INVENTORY_TXN"` / `inventory."INVENTORY_TXN_LINE"` (trigger-enforced `POSTED` immutability + deferred Sales & Purchasing source-line/header ownership triggers) are authoritative; `inventory."STOCK_BALANCE"` is a concurrency-safe (`row_version` + ordered `FOR UPDATE`) projection. |
| Canonical boundary | Cloud .NET Canonical HTTP API (`/api/v1/canonical/*`) is the external ERP boundary. Live Stage 3 (`stage: 3`) exposes `capabilities` (both runtimes), **7** `CanonicalOutboxCursor` reads (`products`, `inventory`, `sales`, `orders`, `returns`, `suppliers`, `purchase-orders` under `CanonicalRead` supporting `Admin`, `Pharmacist`, and `CanonicalReader` service tokens), plus **3** approved writes (`configuration/products`, `configuration/reorder-rules`, `purchase-orders/drafts` with `AI_ASSISTED` audit + `source_prompt_id`). |
| Wire contract | Global `snake_case` JSON (`JsonNamingPolicy.SnakeCaseLower`), `snake_case` `[FromQuery]` parameters, string-only enums (`allowIntegerValues: false`), native JSON numbers for decimals (`D-01`), uniform `ApiErrorEnvelopeDto`, `18` `201 Created + Location` endpoints, and `Idempotency-Key` header-or-body support (`[AllowHeaderIdempotencyKey]` on `44` body-bearing endpoints + `3` header-only = `47` idempotent endpoints). |

<a id="13-architectural-principles"></a>
### 1.3 Architectural Principles

| # | Principle | Live Backend Implementation |
| --- | --- | --- |
| 1 | ERP is the system of record | `.NET 10.0` Application services own identity, inventory, FEFO allocation, pricing/tax, totals, refunds, and state transitions; all expected business errors flow through `Result` / `Result<T>` and `ApiResultMapper`. |
| 2 | Canonical contracts separate ERP data from external consumers | Consumers use versioned `/api/v1/canonical/*` DTOs verified by `ContractsArtifactSyncTests`; never pharmacy table names or direct SQL. |
| 3 | Stock is ledger-backed | Every posted stock change writes immutable `INVENTORY_TXN` / `INVENTORY_TXN_LINE` rows protected by PostgreSQL triggers (`trg_prevent_posted_inventory_txn_mutation`, `trg_prevent_posted_inventory_txn_line_mutation`, `trg_verify_txn_line_source_ownership`); `STOCK_BALANCE` updates atomically under ordered `FOR UPDATE` locks. |
| 4 | Documents keep historical snapshots | Ledger lines store base-UOM normalized quantities, conversion snapshots, and unit-cost snapshots; invoice, return, and planned PO lines retain price, tax, discount, and cost snapshots. |
| 5 | Restricted writes require approval | Canonical writes validate authenticated `Admin`/`Pharmacist` actor, tenant/branch access, `request_id`, `source_prompt_id`, idempotency hash, and record `AuditActorType.AI_ASSISTED` in `integration."AUDIT_LOG"`. |
| 6 | Organization and branch scope are explicit | Every tenant table carries `organization_id` with composite FKs (`DeleteBehavior.Restrict`), `FORCE ROW LEVEL SECURITY`, and explicit Application-level `_currentUser.CanAccessBranch(branchId)` checks. |
| 7 | Use a modular monolith | One API host, one `PharmacyDbContext` (Wave 0 clean root + 5 per-module partial classes), and one transaction boundary (`IUnitOfWork`). |
| 8 | Freeze contracts before parallel implementation | `apps/erp-backend/contracts/openapi.v1.json`, `contracts/schemas/*.json`, `contracts/README.md`, and root `../../contracts/openapi.erp.yaml` are enforced automatically in tests by `ContractsArtifactSyncTests`. |
| 9 | Minimize sensitive data | Canonical responses omit credentials and unnecessary PII; `GET /api/v1/employees*` is restricted to `AdminOnly`, `GET /api/v1/inventory/transactions` to `Admin,Pharmacist` (`D-06`), and `GET /api/v1/canonical/*` to `Admin,Pharmacist,CanonicalReader`. |
| 10 | Keep persistence ownership separate | `erp_db` (via least-privilege `erp_app` role verified at startup by `DatabaseSecurityStartupCheck`) is the sole ERP system of record. |

<a id="14-fixed-technology-stack"></a>
### 1.4 Fixed Technology Stack

Exact verified versions from the live `.csproj` files and `Dockerfile`:

| Area | Live Verified Technology & Version | Backend Role |
| --- | --- | --- |
| **Runtime & SDK** | `.NET 10.0` (`net10.0`, `<Nullable>enable</Nullable>`, `<ImplicitUsings>enable</ImplicitUsings>`) | Modular monolith host (`PharmacyERP.Api`), Domain, Application, Infrastructure |
| **ORM & Persistence** | `Microsoft.EntityFrameworkCore` `10.0.13`, `Microsoft.EntityFrameworkCore.Tools` `10.0.13`, `Npgsql.EntityFrameworkCore.PostgreSQL` `10.0.3` | Single `PharmacyDbContext`, `38` `IEntityTypeConfiguration<T>` classes, `9` cumulative Stage 1+2+3 migrations |
| **Database** | PostgreSQL (verified on PostgreSQL `18.6`) — shared cloud `erp_db` and branch-local DB; least-privilege roles `erp_migrator` & `erp_app` | Multi-tenant persistence across `6` schemas with `ENABLE` + `FORCE ROW LEVEL SECURITY` (`38/38` tables) and `21` immutability/ownership triggers + `fn_purge_branch_local_node_data` |
| **Auth & Cryptography** | `Microsoft.AspNetCore.Authentication.JwtBearer` `10.0.14`, `System.IdentityModel.Tokens.Jwt` `8.19.2`, `System.Security.Cryptography.Pkcs` `9.0.21`, ASP.NET Core `PasswordHasher<UserAccount>`, ASP.NET Core DataProtection | RS256 asymmetric JWT issuance & validation, `GET /.well-known/jwks.json`, PBKDF2 password hashing, `IUserSecurityStampValidator`, encrypted `IBranchNodeStateStore` |
| **OpenAPI / Docs** | `Swashbuckle.AspNetCore.Swagger` / `SwaggerGen` / `SwaggerUI` `10.3.0`, `Microsoft.Extensions.ApiDescription.Server` `10.0.13` | Live `/swagger/v1/swagger.json` & deterministic `contracts/openapi.v1.json` snapshot (`84` paths, `107` ops, `225` schemas) |
| **Validation** | Hand-written static Application validators (`IReadOnlyList<ApiErrorDetailDto>`) + ASP.NET Core DataAnnotations & custom `InvalidModelStateResponseFactory` | Zero-reflection, strict `snake_case` field-path `422 VALIDATION_ERROR` responses *(Note: `FluentValidation` is NOT installed)* |
| **Testing** | `xUnit` `2.9.3`, `xunit.runner.visualstudio` `3.1.4`, `Microsoft.NET.Test.Sdk` `17.14.1`, `Moq` `4.21.0`, `Microsoft.AspNetCore.Mvc.Testing` `10.0.13`, `Microsoft.EntityFrameworkCore.InMemory` `10.0.13`, `coverlet.collector` `6.0.4` | Unit tests + real PostgreSQL integration tests via `CustomWebApplicationFactory` & `ThrowawayPostgresDatabaseProvisioner` *(Note: `Testcontainers` is NOT referenced in `.csproj`)* |
| **Containerization** | Multi-stage `Dockerfile`: `mcr.microsoft.com/dotnet/sdk:10.0` (build) → `mcr.microsoft.com/dotnet/aspnet:10.0` (final, port `8080`) | Cloud & BranchLocal container delivery |
| **Background Workers & Caching** | In-process `OutboxPublisherWorker` + `LoggingOutboxEventDispatcher`, `BranchSyncBackgroundWorker`, `IMemoryCache` (30s security-stamp cache). Redis is **not** wired (`IOutboxEventDispatcher` provides the pluggable seam). | Transactional outbox publication, offline branch push/pull sync, and fast JWT security-stamp validation |

MediatR and external message brokers are intentionally omitted; simple explicit Application service interfaces and `IUnitOfWork` transactions are used throughout.

<a id="15-backend-mvp-scope"></a>
### 1.5 Backend MVP Scope

The backend ERD and API are delivered in three cumulative stages:
1. **Stage 1 (Implemented & Verified):** Organization-scoped identity, RS256 auth/JWKS, branch enrollment, catalog/UOMs, reorder rules, inventory locations/batches/balances/ledger, append-only audit/idempotency/outbox, and Stage 1 Canonical API (`48` baseline operations, `20` RLS tables).
2. **Stage 2 (Implemented & Verified + UX Hardening):** POS orders (`Cashier`/`Pharmacist`/`Admin`), invoices, cash payments, sales returns (`RESTOCK`/`QUARANTINE`/`SCRAP` + unit-based return lines + eligible approvers), deferred cash refunds (`POST /sales-returns/{id}/refund`), `BranchLocal <-> Cloud` synchronization (`SYNC_OUTBOX`, `SYNC_INBOX`, `SYNC_BRANCH_CURSOR`), self-enrolling `LocalNode` (`/api/v1/local-node/*`), full-history `BranchLocal` bootstrap hydration, production-safe Admin-only node decommission/reset, workspace dashboard overview, GS1 DataMatrix barcode resolution, self-service password change, server-side inventory filters, and Stage 2 Canonical Read APIs + unified `CanonicalOutboxCursor` (`+28` operations → `76` live operations, `31` RLS tables).
3. **Stage 3 (Implemented & Verified):** Suppliers, supplier product catalog (`SUPPLIER_PRODUCT`), purchase orders (`DRAFT -> APPROVED -> ORDERED -> PARTIALLY_RECEIVED -> RECEIVED / CLOSED`, `CANCELLED`), one-step `BranchLocal` partial receiving (`PURCHASE_RECEIPT`, shelf-life validation, pro-rata landed cost, 4dp `AwayFromZero` WAC), supplier cash payments (`SUPPLIER_PAYMENT`), vendor returns (`VENDOR_RETURN_OUT`), Stage 3 sync (`SyncOperationType` `4..6`), and Stage 3 Canonical APIs (`+31` operations → **`107` live operations**, `+7` RLS tables → **`38` tables** across `6` schemas).

Future and explicitly deferred capabilities (including post-Stage 3 SaaS subscriptions and OS installer packaging) are documented in §13.

---

<a id="2-system-component-architecture"></a>
## 2. System & Component Architecture

<a id="21-distributed-system-architecture-cloud-branch-local-pos"></a>
### 2.1 Distributed System Architecture (Cloud & Branch-Local POS)

```mermaid
flowchart TB
  subgraph Branch["Each Pharmacy Branch — ERP_RUNTIME_MODE=BranchLocal"]
    POS["Branch POS / Frontend Client"]
    LOCALAPI["Branch-Local .NET 10.0 API\n(Self-Enrolled via /api/v1/local-node/activate or ENROLLED_BRANCH_ID)"]
    LOCALDB[("Branch-Local PostgreSQL\n38 FORCE RLS tables + SYNC_OUTBOX")]
    POS --> LOCALAPI
    LOCALAPI --> LOCALDB
  end
  subgraph Cloud["Cloud ERP — ERP_RUNTIME_MODE=Cloud (Multi-Tenant)"]
    CLOUDAPI[".NET 10.0 ERP API\n107 Live Endpoints (26 Controllers + JWKS)"]
    CLOUDDB[("Shared PostgreSQL erp_db\nFORCE RLS on all 38 tables")]
    CANON["Canonical HTTP API\n/api/v1/canonical/*"]
    JWKS["JWKS Endpoint\nGET /.well-known/jwks.json"]
    CLOUDAPI --> CLOUDDB
    CANON --> CLOUDAPI
    JWKS --> CLOUDAPI
  end
  LOCALAPI -->|"POST /api/v1/branch-enrollment\nPOST /api/v1/sync/operations"| CLOUDAPI
  CLOUDAPI -->|"GET /api/v1/sync/bootstrap & /changes"| LOCALAPI
```

#### Live Dual-Runtime Architecture (`RuntimeModeProvider` & `RuntimeModeGuardMiddleware`)

Each deployment reads runtime state via singleton `RuntimeModeProvider` (`src/PharmacyERP.Infrastructure/Services/Context/RuntimeModeProvider.cs`):
- `ERP_RUNTIME_MODE`: parsed case-insensitively into `ErpRuntimeMode` (`Cloud` [default] or `BranchLocal`).
- `ENROLLED_BRANCH_ID`: optional static `Guid?`; when unset on `BranchLocal`, `RuntimeModeProvider` reads the enrolled branch dynamically from the DataProtection-encrypted `IBranchNodeStateStore` and supports `RefreshFromStore()` on `/api/v1/local-node/activate` and `/reset` without restarting the process.

`RuntimeModeGuardMiddleware` (`src/PharmacyERP.Api/Middleware/RuntimeModeGuardMiddleware.cs`) enforces runtime route ownership on every request and returns **`404 NOT_FOUND`** (`ApiErrorEnvelopeDto`) when a route is unavailable in the active runtime:

| Active Runtime | Exempted Path | Blocked Requests (`404 NOT_FOUND`) | Allowed Requests |
| --- | --- | --- | --- |
| **`ErpRuntimeMode.Cloud`** | `/api/v1/canonical/capabilities` | **All HTTP methods** on:<br>- `/api/v1/local-node` and `/api/v1/local-node/*`<br>**Non-`GET`/`HEAD`/`OPTIONS` (writes)** starting with:<br>- `/api/v1/inventory/adjustments`<br>- `/api/v1/sales-orders`<br>- `/api/v1/sales-returns`<br>- `/api/v1/vendor-returns`<br>- `/api/v1/purchase-orders/{id}/receive` & `/cancel-remaining`<br>Message: `"Branch-local inventory and sales mutations are forbidden on the Cloud runtime."` | All `GET`/`HEAD`/`OPTIONS` endpoints (including `/dashboard/overview`, `/products/resolve-barcode`, `/sales-orders*`, `/sales-invoices*`, `/sales-returns*`, `/suppliers*`, `/purchase-orders*`, `/supplier-payments*`, `/vendor-returns*`), Auth/JWKS (incl. `POST /auth/change-password`), Org/Branch/Employee/User admin, Catalog/UOM/Reorder/Location writes, Cloud Purchasing master/order/payment writes (`/suppliers*`, `/purchase-orders` create/patch/cancel/approve/order, `/supplier-payments`), Canonical reads (`7`) & AI config/draft writes (`3`), Branch Enrollment issuance & redemption, and Sync ingestion/retry/bootstrap/changes. |
| **`ErpRuntimeMode.BranchLocal`** | `/api/v1/canonical/capabilities` *(returns `stage: 3`, `supported_reads: []`, `supported_writes: []`)* | **All HTTP methods** starting with:<br>- `/api/v1/organizations`<br>- `/api/v1/canonical/` *(except `/capabilities`)*<br>- `/api/v1/branch-enrollment`<br>- `/api/v1/sync`<br>**Non-`GET`/`HEAD`/`OPTIONS` (writes)** where path:<br>- equals `/api/v1/auth/change-password`<br>- starts with `/api/v1/product-categories`, `/api/v1/products`, `/api/v1/inventory/locations`, `/api/v1/branches`, `/api/v1/users`, `/api/v1/employees`, `/api/v1/suppliers`, `/api/v1/supplier-payments`<br>- ends with `/reorder-rule`<br>- targets `/api/v1/purchase-orders*` except `/receive` and `/cancel-remaining`<br>Message: `"Cloud-only endpoints are not available on the BranchLocal runtime."` | `GET /.well-known/jwks.json`, `GET /api/v1/canonical/capabilities`, `/api/v1/local-node/*`, `/api/v1/auth/login`, `/refresh`, `/logout`, `/me` (scoped to enrolled branch with `24h` JWT & forced `branch_scope = ASSIGNED`), read-only `GET` on catalog/branches/users/employees/reorder-rules/inventory/sales/dashboard/purchasing, and `BranchLocal` operational writes (`POST /inventory/adjustments`, `/sales-orders*`, `/sales-returns*`, `/sales-returns/{id}/refund`, `POST /purchase-orders/{id}/receive`, `POST /purchase-orders/{id}/cancel-remaining`, and `/vendor-returns*`). |

In addition to middleware enforcement, Application services perform defense-in-depth `IRuntimeModeProvider.CurrentMode` checks returning `ErrorCode.NOT_FOUND`.

<a id="22-erp-backend-modular-monolith-structure"></a>
### 2.2 ERP Backend Modular Monolith Structure

The live solution follows **Wave 0 Clean-Root Onion Architecture**:

```text
apps/erp-backend/
├── PharmacyERP.sln / PharmacyERP.slnx
├── Dockerfile
├── setup-local-db.ps1 / start-dual-demo.ps1 / provision-demo-org.ps1
├── contracts/
│   ├── openapi.v1.json                              (Live OpenAPI 3.0.4 — 84 paths, 107 ops, 225 schemas)
│   ├── README.md                                    (Authoritative Stage 1 + Stage 2 + Stage 3 wire handbook)
│   └── schemas/
│       ├── api-error-envelope.schema.json           (Draft 2020-12 — 13 error codes)
│       └── canonical-capabilities.schema.json       (Draft 2020-12 — Stage 3 capabilities)
├── src/
│   ├── PharmacyERP.Domain/                          (Zero external NuGet dependencies)
│   │   ├── Entities/{Identity,Catalog,Inventory,Integration,Sales,Purchasing}  (38 entities)
│   │   ├── Enums/                                   (28 domain enums)
│   │   ├── Exceptions/                              (DomainException + 7 module exception files)
│   │   └── ValueObjects/                            (Address, DeterministicBatchIdGenerator)
│   ├── PharmacyERP.Application/                     (Depends only on Domain + DI.Abstractions)
│   │   ├── DependencyInjection.cs                   (AddApplicationServices + modular stage extensions)
│   │   ├── Common/{Constants,DTOs,Exceptions,Interfaces,Utilities}
│   │   └── Features/{Identity,Catalog,Inventory,Integration,Sales,Sync,Dashboard,LocalNode,Purchasing}
│   ├── PharmacyERP.Infrastructure/                  (Depends on Domain + Application)
│   │   ├── DependencyInjection.cs                   (AddInfrastructureServices + modular stage extensions)
│   │   ├── Auth/                                    (JwksKeyProvider, JwtTokenGenerator, PasswordHasherService, TenantUserStore, UserSecurityStampValidator, BranchSyncAuthenticator, CanonicalReaderServiceTokenValidator)
│   │   ├── BackgroundServices/                      (OutboxPublisherWorker, LoggingOutboxEventDispatcher, BranchSyncBackgroundWorker)
│   │   ├── Persistence/
│   │   │   ├── Database/                            (PharmacyDbContext.cs + 6 partial classes + DesignTimeFactory)
│   │   │   ├── Configurations/{Identity,Catalog,Inventory,Integration,Sales,Purchasing}  (38 IEntityTypeConfiguration<T>)
│   │   │   ├── Interceptors/                        (TenantRlsConnectionInterceptor)
│   │   │   ├── Migrations/                          (9 cumulative Stage 1+2+3 migrations + ModelSnapshot)
│   │   │   ├── Repositories/{Identity,Catalog,Inventory,Integration,Sales,Sync,Dashboard,Purchasing} + GenericRepository
│   │   │   ├── Security/                            (DatabaseRoleSecuritySql, DatabaseSecurityStartupCheck, provision_db_roles.sql)
│   │   │   ├── Seeding/                             (DevDatabaseSeeder, DevDatabaseSeeder.MedCareRichExpansion, DevDatabaseSeeder.Stage3, DevSeedConstants)
│   │   │   ├── Triggers/                            (RlsAndAuditProtectionSql, InventoryLedgerImmutabilitySql, SalesImmutabilityAndSourceConstraintSql, PurchasingImmutabilityAndSourceConstraintSql, BranchLocalNodePurgeSql)
│   │   │   └── UoW/                                 (UnitOfWork)
│   │   └── Services/                                (Context/, LocalNode/, Sync/)
│   └── PharmacyERP.Api/                             (Depends on Application + Infrastructure)
│       ├── Program.cs                               (Wave 0 clean root — untouched)
│       ├── DependencyInjection.cs                   (AddApiServices: CORS, JSON, JWT, Policies, Swagger)
│       ├── Auth/                                    (12 Authorization policies, JwksEndpointExtensions, ApiErrorAuthorizationMiddlewareResultHandler)
│       ├── Common/                                  (ApiResultMapper)
│       ├── Controllers/                             (26 controller classes across 32 .cs files — 106 actions)
│       ├── Filters/                                 (AllowHeaderIdempotencyKeyAttribute)
│       ├── Logging/                                 (DevRequestErrorLogWriter)
│       ├── Middleware/                              (MiddlewareExtensions + 5 middlewares)
│       └── Swagger/                                 (IdempotencyKeyHeaderOperationFilter, Stage1OpenApiDocumentFilter)
└── tests/
    ├── PharmacyERP.UnitTests/                       (2,417 executed unit tests)
    └── PharmacyERP.IntegrationTests/                (317 executed PostgreSQL + API + Contract tests)
```

#### Wave 0 Clean-Root Rules (Frozen)
- `src/PharmacyERP.Api/Program.cs` stays untouched: DI registrations live in `DependencyInjection.cs` (and modular `Extensions/*.cs` / `DependencyInjection.*.cs` files), middleware ordering lives in `MiddlewareExtensions.cs`, and `GET /.well-known/jwks.json` is registered via `IStartupFilter` (`JwksEndpointStartupFilter`).
- `src/PharmacyERP.Infrastructure/Persistence/Database/PharmacyDbContext.cs` stays minimal and untouched: module `DbSet<T>` properties live strictly in partial classes (`PharmacyDbContext.Identity.cs`, `.Catalog.cs`, `.Inventory.cs`, `.Integration.cs`, `.Sales.cs`, and `.Purchasing.cs`).

<a id="23-onion-architecture-solution-layout-layer-responsibilities"></a>
### 2.3 Onion Architecture Solution Layout & Layer Responsibilities

**Strict Inward Dependency Rule:** `Domain` ← `Application` ← `Infrastructure` ← `Api`.
- **`PharmacyERP.Domain`:** 38 entities across 6 schemas, `Address` & `DeterministicBatchIdGenerator` value objects, 28 enums, and typed domain exceptions (`DomainException` + 7 module files). Zero EF Core, Npgsql, or ASP.NET Core dependencies.
- **`PharmacyERP.Application`:** Feature use cases (`Identity`, `Catalog`, `Inventory`, `Integration`, `Sales`, `Sync`, `Dashboard`, `LocalNode`, `Purchasing`), DTOs, hand-written static validators, context/persistence/integration/cross-module interfaces, `Result`/`Result<T>`, `PagedResult<T>`, `ApiErrorEnvelopeDto`, `CanonicalJsonHasher`, and `CanonicalOutboxCursor`.
- **`PharmacyERP.Infrastructure`:** Single `PharmacyDbContext` (with 6 partials), 38 entity configurations, 9 cumulative Stage 1+2+3 migrations, repositories, `UnitOfWork`, `TenantRlsConnectionInterceptor`, `DatabaseSecurityStartupCheck`, RS256 JWT/JWKS/security-stamp/sync/service-token auth, `OutboxPublisherWorker`, `BranchSyncBackgroundWorker`, DataProtection `BranchNodeStateStore`, and `DevDatabaseSeeder` (incl. `DevDatabaseSeeder.Stage3.cs`).
- **`PharmacyERP.Api`:** 26 controller classes (106 actions), `ApiResultMapper`, `[AllowHeaderIdempotencyKey]`, 12 authorization policies, OpenAPI filters, and the HTTP middleware pipeline.

#### Exact Live HTTP Middleware Pipeline Order (`Program.cs` + `MiddlewareExtensions.cs`)

| Order | Component | Scope / Condition | Live Responsibility |
| :---: | --- | --- | --- |
| **0** | `JwksEndpointMiddleware` | Always (prepended via `IStartupFilter`) | Serves `GET /.well-known/jwks.json` (`200 OK`, `application/jwk-set+json`) before auth or tenant resolution. |
| **1** | `UseSwagger()` & `UseSwaggerUI()` | `IsDevelopment()` only | Serves `/swagger/v1/swagger.json` and Swagger UI (`"Pharmacy ERP API v1"`). |
| *(boot)* | `DevDatabaseSeeder.SeedAsync()` | `IsDevelopment()` && `!TestServer` && `DatabaseSecurityStartupCheck` registered && `DevSeed:Enabled == true` | Idempotently seeds 3 dev tenants (`MEDCARE`, `ALNOUR`, `GREENLEAF`) with Stage 1 + Stage 2 + Rich Expansion + Stage 3 Purchasing data (`6` suppliers, `18` supplier-products, `11` POs across all 7 statuses, receipts, supplier payments, and vendor returns). |
| **2** | `DevRequestErrorLogMiddleware` | `IsDevelopment()` && `!TestServer` | Buffers response body; writes structured JSONL diagnostics (truncated to `2000` body / `4000` stack chars) to `logs/dev-requests.log` for any status `>= 400` or caught exception. |
| **3** | `ExceptionHandlingMiddleware` | Always | Maps unhandled exceptions (`ValidationException`, `AppException`, `DomainException`, `DbUpdateConcurrencyException`, `PostgresException` `40001`/`40P01`/`23505`, `JsonException`, `UnauthorizedAccessException`, `KeyNotFoundException`, fallback `500`) into `ApiErrorEnvelopeDto`. |
| **4** | `TraceparentMiddleware` | Always | Propagates `traceparent` / `X-Trace-Id` or generates W3C `00-<32hex>-<16hex>-01`; populates `HttpContext.Items["TraceId"]`, `HttpContext.TraceIdentifier`, and response headers `traceparent` & `X-Trace-Id`. |
| **5** | `UseCors("DefaultCorsPolicy")` | Always | Reads `Cors:AllowedOrigins` (wildcard `*` allows any origin with credentials; explicit list restricts origins). |
| **6** | `RuntimeModeGuardMiddleware` | Always | Enforces `Cloud` vs `BranchLocal` route boundaries (`404 NOT_FOUND` on disallowed route; `/api/v1/canonical/capabilities` always exempted). |
| **7** | `UseHttpsRedirection()` | Always | Enforces HTTPS redirection when configured. |
| **8** | `UseAuthentication()` | Always | Validates RS256 Bearer JWT via `JwksKeyProvider`, checks `iss`/`aud`/`exp`/`RS256`, validates `CanonicalReader` service tokens via `CanonicalReaderServiceTokenValidator`, and validates user `security_stamp` + `IsActive` via `IUserSecurityStampValidator` (exempting `PlatformProvisioner` and `CanonicalReader` service tokens). |
| **9** | `TenantResolutionMiddleware` | Always | Binds `ITenantContext.SetTenant(organization_id)` from authenticated JWT claim; if unbound, enables `AllowSystemBypass()` **strictly** for `/api/v1/auth/login`, `/api/v1/auth/refresh`, `/api/v1/branch-enrollment`, `/api/v1/organizations`, and `/api/v1/canonical/capabilities`. *(Note: `/api/v1/sync/*` authenticates `X-Branch-Enrollment-Token` inside the application service; `/api/v1/local-node/*` binds from `IBranchNodeStateStore` or `RuntimeModeProvider`.)* |
| **10** | `UseAuthorization()` | Always | Enforces `[Authorize]` / roles / 12 policies (`AdminOnly`, `OrgAdminOnly`, `PlatformProvisionerOnly`, `PosCashierOrAdmin`, `SalesReadAccess`, `SalesReturnWriteAccess`, `SyncAdminOnly`, `CanonicalRead`, `PurchasingReadAccess`, `PurchasingOperationsAccess`, `PurchasingAdminAccess`, `CanonicalDraftPoWrite`), formatting `401`/`403` via `ApiErrorAuthorizationMiddlewareResultHandler` as `ApiErrorEnvelopeDto`. |
| **11** | `MapControllers()` | Always | Dispatches to 26 controllers / 106 actions (`AllowHeaderIdempotencyKeyAttribute` at `Order = -3000` runs before `ModelStateInvalidFilter` at `-2000`). |

<a id="24-integration-architecture-the-canonical-model"></a>
### 2.4 Integration Architecture & The Canonical Model

The Canonical API (`/api/v1/canonical/*`) provides external consumers (such as the AI/Brain service) a versioned, ERP-agnostic HTTP boundary. Physical pharmacy tables and database credentials remain strictly backend-owned.

| Canonical Entity | Stage | Core Meaning & Live/Planned Mapping |
| --- | :---: | --- |
| **Capabilities** (`CanonicalCapabilitiesDto`) | **Live (S1/S2/S3)** | Reports `stage` (`3`), `runtime_mode` (`"Cloud"` / `"BranchLocal"`), `supported_reads`, and `supported_writes`. Public (`[AllowAnonymous]`) on both runtimes. |
| **Product** (`CanonicalProductDto`, `schema: "canonical.Product"`, `version: "1.0"`) | **Live (S1/S2)** | Maps `catalog."PRODUCT"`, `"PRODUCT_CATEGORY"`, `"PRODUCT_UOM"`: SKU, barcode, name, category, base UOM, `tax_rate`, `lot_tracking_required`, active state, `supported_conversions[]`, `updated_at`. |
| **InventoryItem** (`CanonicalInventoryItemDto`, `schema: "canonical.InventoryItem"`, `version: "1.0"`) | **Live (S1/S2)** | Maps `inventory."STOCK_BALANCE"` + `"INVENTORY_LOCATION"` + `"INVENTORY_BATCH"` + `catalog."PRODUCT_REORDER_RULE"`: grouped by `(organization_id, branch_id, product_id, location_id)` with `quantity_on_hand_base`, `available_quantity_base`, `average_unit_cost_base`, `reorder_point_base`, `lots[]`, `updated_at`. Intentionally omits `reserved_quantity`. |
| **Sale / SaleLine** (`CanonicalSaleDto`, `schema: "canonical.Sale"`) | **Live (S2)** | Posted `sales."SALES_INVOICE"` & `"SALES_INVOICE_LINE"` linked to completed `SALES_ORDER` (`paid_amount`, `refunded_amount`, `payment_status`, line snapshots). |
| **SalesOrder** (`CanonicalSalesOrderDto`, `schema: "canonical.SalesOrder"`) | **Live (S2)** | Non-PII POS order lifecycle (`sales."SALES_ORDER"` / `"SALES_ORDER_LINE"`). |
| **SaleReturn / SaleReturnLine** (`CanonicalSaleReturnDto`, `schema: "canonical.SaleReturn"`) | **Live (S2)** | Posted `sales."SALES_RETURN"`, `"SALES_RETURN_LINE"`, and `"SALES_REFUND"` (`refund_status`, `refund_amount`, line `disposition`). |
| **Supplier / SupplierProduct** (`CanonicalSupplierDto`, `schema: "canonical.Supplier"`, `version: "1.0"`) | **Live (S3)** | Non-PII `purchasing."SUPPLIER"` + embedded `purchasing."SUPPLIER_PRODUCT"` catalog entries (`products[]`). Excludes contact email, phone, address, and tax registration number. |
| **PurchaseOrder / Line** (`CanonicalPurchaseOrderDto`, `schema: "canonical.PurchaseOrder"`, `version: "1.0"`) | **Live (S3)** | `purchasing."PURCHASE_ORDER"` & `"PURCHASE_ORDER_LINE"` (ordered/received/remaining base quantities and unit costs). |

<a id="25-canonical-adapter-capabilities-and-controls"></a>
### 2.5 Canonical Adapter Capabilities and Controls

In live Stage 3 code (`CanonicalCapabilitiesService.cs`):
- On **`Cloud`**: `stage = 3`, `runtime_mode = "Cloud"`, `supported_reads = ["products", "inventory", "sales", "orders", "returns", "suppliers", "purchase-orders"]`, `supported_writes = ["configuration.products", "configuration.reorder-rules", "purchase-orders.drafts"]`.
- On **`BranchLocal`**: `stage = 3`, `runtime_mode = "BranchLocal"`, `supported_reads = []`, `supported_writes = []`.

All **7** live canonical read feeds require `[Authorize(Policy = "CanonicalRead")]`, permitting authenticated `Admin`, `Pharmacist`, and read-only `.NET`-issued `CanonicalReader` service tokens (`token_type="service"`, exclusive role `CanonicalReader`, `canonical:read` scope, `exp - iat <= 3600s`, no `:write`/`:admin`/`sync:retry` scopes, validated by `CanonicalReaderServiceTokenValidator`). `Cashier` and `PlatformProvisioner` are denied `403 FORBIDDEN`.

<a id="26-canonical-reads-and-incremental-change-feeds"></a>
### 2.6 Canonical Reads and Incremental Change Feeds

- **Unified Outbox Cursor Contract (Live in Stage 2 + Stage 3):** All **7** canonical read endpoints (`GET /api/v1/canonical/products`, `/inventory`, `/sales`, `/orders`, `/returns`, `/suppliers`, `/purchase-orders`) are unified onto `CanonicalOutboxCursor` + `PagedResult<T>`:
  - `OUTBOX_EVENT` and row-locked `OUTBOX_EVENT_CURSOR` are **live and gap-free** on every write.
  - Each feed supports `updated_since?` (convenience filter) and opaque Base64Url `cursor?` (`CanonicalOutboxCursor` bound to committed `OUTBOX_EVENT.event_sequence` / keyset tie-breaker), returning `PagedResult<T>` (`items`, `page`, `page_size`, `total_count`, `next_cursor`).

<a id="27-approved-canonical-write-boundary"></a>
### 2.7 Approved Canonical Write Boundary

Live Stage 1–3 exposes **three** allow-listed, Cloud-only canonical commands (`CanonicalReader` service tokens are explicitly excluded from all writes):
1. `POST /api/v1/canonical/configuration/products` (`Admin,Pharmacist`) — actions: `CreateProduct`, `UpdateProduct`, `AddUom`, `UpdateUom`, `DeactivateUom`.
2. `PUT /api/v1/canonical/configuration/reorder-rules` (`Admin,Pharmacist`) — upserts a branch-scoped product reorder rule (`CanAccessBranch(branch_id)` verified).
3. `POST /api/v1/canonical/purchase-orders/drafts` (`CanonicalDraftPoWrite`: `Admin,Pharmacist`) — creates a `DRAFT`-only purchase order (`PurchaseOrderCreatedByType.AI_ASSISTED`, resolving default supplier-product UOM/cost when omitted and enforcing branch access).

**Live Enforcement:**
- All three require non-empty `request_id`, non-empty `source_prompt_id` (`<= 100` chars), and `Idempotency-Key` (header or body via `[AllowHeaderIdempotencyKey]`).
- All three execute inside a tenant-bound `IUnitOfWork` transaction, claim idempotency via `IIdempotencyService`, invoke domain invariants, emit `OUTBOX_EVENT`, and log `integration."AUDIT_LOG"` with **`AuditActorType.AI_ASSISTED`**, authenticated `actor_user_id`, `actor_employee_id`, `source_prompt_id`, and `before_data`/`after_data` snapshots.
- Configuration commands return `CanonicalWriteResultDto` with **`status = "succeeded"`** (`CanonicalWriteStatuses.Succeeded`); `POST /api/v1/canonical/purchase-orders/drafts` returns `201 Created` (`Location: /api/v1/purchase-orders/{id}`) with `CanonicalDraftPurchaseOrderResponse` (`write_result` + `purchase_order`).
- **Strictly Forbidden for AI:** raw SQL, stock-balance edits, inventory adjustments/postings, cashier sales, invoices, payments, returns, receipts, PO approval/ordering, or supplier transmission.

---

<a id="3-data-architecture-persistence-model"></a>
## 3. Data Architecture & Persistence Model

<a id="31-core-data-architecture-storage-boundaries"></a>
### 3.1 Core Data Architecture & Storage Boundaries

| Store / Boundary | Live Stage 1 + Stage 2 Implementation | Owner | Backend Rule |
| --- | --- | --- | --- |
| **ERP System of Record** | Shared cloud PostgreSQL `erp_db` + per-branch local PostgreSQL database; identical logical schemas & **9 cumulative Stage 1+2+3 EF Core migrations** via `PharmacyDbContext`. | `.NET 10.0` / EF Core `10.0.13` | Cloud consolidates organization master/read data, suppliers, POs, supplier payments, and ingested branch operations; BranchLocal owns branch stock ledger, POS checkout, sales returns, deferred refunds, PO receiving/cancel-remaining, and vendor returns. |
| **ERP Integration Boundary** | Versioned `/api/v1/canonical/*` HTTP API guarded by `ContractsArtifactSyncTests`. | `.NET` Integration | Zero external direct DB credentials or internal table access. |
| **ERP Event, Sync & Audit Plumbing** | `integration."OUTBOX_EVENT_CURSOR"`, `"OUTBOX_EVENT"`, `"IDEMPOTENCY_RECORD"`, `"AUDIT_LOG"`, `"SYNC_OUTBOX"`, `"SYNC_INBOX"`, `"SYNC_BRANCH_CURSOR"` + `OutboxPublisherWorker` & `BranchSyncBackgroundWorker`. | `.NET` Infrastructure | Written atomically inside the business `IUnitOfWork` transaction; never exposed directly to external consumers. |
| **Local Node Runtime State** | DataProtection-encrypted `IBranchNodeStateStore` storing `runtime_credential`, `organization_id`, `branch_id`, `cloud_base_url`, and `last_bootstrap_at` on `BranchLocal` hosts. | `.NET` Infrastructure | Credentials are encrypted at rest and never logged or exposed via HTTP. |
| **Diagnostics & Backups** | Structured console logging + Dev-only `DevRequestErrorLogMiddleware` (`logs/dev-requests.log`); off-host `erp_db` backups. | Operations | Never log passwords, JWTs, refresh tokens, `runtime_credential`, RSA private keys, or DB connection strings. |

<a id="32-database-deployment-topology-cloud-erp_db-vs-branch-local-databases"></a>
### 3.2 Database Deployment Topology: Cloud erp_db vs. Branch-Local Databases

Both Cloud `erp_db` and BranchLocal PostgreSQL databases run the same single `PharmacyDbContext` and 9-migration Stage 1+2+3 EF Core chain:

| PostgreSQL Schema | Live Stage 1 Tables (`20` Tables) | Live Stage 2 Tables (`+11` Tables = `31`) | Live Stage 3 Tables (`+7` Tables = `38` Live) |
| --- | --- | --- | --- |
| **`identity`** | `ORGANIZATION`, `BRANCH`, `EMPLOYEE`, `USER_ACCOUNT`, `USER_BRANCH_ACCESS`, `USER_REFRESH_TOKEN`, `BRANCH_ENROLLMENT` (**7**) | *(Extends `BRANCH_ENROLLMENT` with `runtime_credential_hash`, `runtime_credential_expires_at`)* | — |
| **`catalog`** | `PRODUCT_CATEGORY`, `PRODUCT`, `PRODUCT_UOM`, `PRODUCT_REORDER_RULE` (**4**) | — | — |
| **`inventory`** | `INVENTORY_LOCATION`, `INVENTORY_BATCH`, `STOCK_BALANCE`, `INVENTORY_TXN`, `INVENTORY_TXN_LINE` (**5**) | *(Activates Sales FKs, partial unique indexes, source-link `CHECK`, & deferred source-line ownership trigger on `INVENTORY_TXN` / `INVENTORY_TXN_LINE`)* | *(Activates Purchasing FKs, `supplier_invoice_no` on `INVENTORY_TXN`, `IX_INVENTORY_TXN_org_vendor_return_out`, & deferred purchasing source-line/header ownership triggers)* |
| **`integration`** | `OUTBOX_EVENT_CURSOR`, `OUTBOX_EVENT`, `IDEMPOTENCY_RECORD`, `AUDIT_LOG` (**4**) | `SYNC_OUTBOX`, `SYNC_INBOX`, `SYNC_BRANCH_CURSOR` (**3**) | *(Activates `SyncOperationType` values `4..6` & Stage 3 bootstrap collections)* |
| **`sales`** | — | `SALES_ORDER`, `SALES_ORDER_LINE`, `SALES_INVOICE`, `SALES_INVOICE_LINE`, `SALES_PAYMENT`, `SALES_RETURN`, `SALES_RETURN_LINE`, `SALES_REFUND` (**8**) | — |
| **`purchasing`** | — | — | `SUPPLIER`, `SUPPLIER_PRODUCT`, `PURCHASE_ORDER`, `PURCHASE_ORDER_LINE`, `SUPPLIER_PAYMENT`, `VENDOR_RETURN`, `VENDOR_RETURN_LINE` (**7**) |

All physical table names are quoted UPPER_SNAKE_CASE inside lowercase PostgreSQL schemas (e.g., `identity."USER_ACCOUNT"`, `sales."SALES_INVOICE"`), and all columns are lowercase `snake_case`.

<a id="33-shared-database-conventions-identifiers-data-types"></a>
### 3.3 Shared Database Conventions, Identifiers & Data Types

Verified against all **9 cumulative Stage 1+2+3 migrations** (`Stage1InitialSchemaAndSecurity` through `AddStage3AuditSqlHardening`):
- **Primary & Alternate Keys:** `uuid` PKs (`ValueGeneratedNever` on all domain-generated IDs). Every tenant-owned single-PK table referenced by composite FKs defines explicit `HasAlternateKey(e => new { e.OrganizationId, ... })` so every cross-table reference is tenant-locked at the PostgreSQL FK constraint level.
- **Delete Behavior:** `PharmacyDbContext.OnModelCreating` globally enforces `DeleteBehavior.Restrict` (`ON DELETE RESTRICT`) across **every** foreign key in the model.
- **Exact Numeric & Date/Time Types:**
  - Quantities & unit costs: `numeric(18,4)` (`MidpointRounding.AwayFromZero` at persistence boundaries).
  - UOM conversion factors: `numeric(18,6)`.
  - Tax rates: `numeric(9,4)` (fractional `0.0000`–`1.0000`, default `0`).
  - Money totals *(Live Stage 2 / Planned Stage 3)*: `numeric(18,2)`.
  - Currency: `char(3)` (default `'EGP'`).
  - Timestamps: `timestamptz` (UTC). Calendar dates: `date` (`DateOnly`).
  - Enums: stored as `varchar` strings matching exact C# enum names and enforced via PostgreSQL `CHECK` constraints.
  - JSON payloads/audit snapshots: `jsonb`. Token hashes: `bytea` (32-byte SHA-256). Payload hashes: `char(64)` (fixed-length lowercase hex SHA-256).
- **Soft Deactivation:** Master tables (`ORGANIZATION`, `BRANCH`, `EMPLOYEE`, `USER_ACCOUNT`, `PRODUCT_CATEGORY`, `PRODUCT`, `PRODUCT_UOM`, `PRODUCT_REORDER_RULE`, `INVENTORY_LOCATION`, `SUPPLIER`, `SUPPLIER_PRODUCT`) use `is_active boolean` (`is_active` is filtered explicitly in list queries, never in EF global query filters, so historical documents resolve deactivated master rows).

<a id="34-address-value-object-specification"></a>
### 3.4 Address Value Object Specification

`Address` (`src/PharmacyERP.Domain/ValueObjects/Address.cs`) is a `sealed record` mapped via **EF Core `ComplexProperty`** (Approved Stage 1 Decision `A-01`, replacing `OwnsOne` to avoid owned-entity shadow keys while generating identical flat PostgreSQL columns):

```text
address_line1        varchar(200) NOT NULL
address_line2        varchar(200) NULL
address_city         varchar(100) NOT NULL
address_region       varchar(100) NULL
address_postal_code  varchar(20)  NULL
address_country_code char(2)      NOT NULL   (trimmed, uppercased, 2 ASCII letters)
```

Live owners: `identity."ORGANIZATION"`, `identity."BRANCH"`, `identity."EMPLOYEE"`, and `purchasing."SUPPLIER"`. Because EF Core InMemory cannot map `ComplexProperty`, real PostgreSQL integration tests verify all `Address` persistence.

<a id="35-single-dbcontext-ef-core-rules-repositories"></a>
### 3.5 Single DbContext, EF Core Rules & Repositories

Verified across `PharmacyDbContext.cs` (plus **6** partial files), `UnitOfWork.cs`, `TenantRlsConnectionInterceptor.cs`, `DatabaseSecurityStartupCheck.cs`, `RlsAndAuditProtectionSql.cs`, `InventoryLedgerImmutabilitySql.cs`, `SalesImmutabilityAndSourceConstraintSql.cs`, `PurchasingImmutabilityAndSourceConstraintSql.cs`, `BranchLocalNodePurgeSql.cs`, and `DatabaseRoleSecuritySql.cs`:

1. **Single `PharmacyDbContext` & Partial Split:** `PharmacyDbContext.cs` discovers all **38** `IEntityTypeConfiguration<T>` classes via `ApplyConfigurationsFromAssembly`, sets `DeleteBehavior.Restrict` on all FKs, and applies a dynamic global query filter to every entity with `Guid OrganizationId`:
   ```csharp
   _tenantContext.IsSystemBypassEnabled
       || EF.Property<Guid>(e, "OrganizationId") == _tenantContext.OrganizationId
   ```
2. **PostgreSQL `ENABLE` + `FORCE ROW LEVEL SECURITY` (All 38 Live Tables):** Every Stage 1 (`20`), Stage 2 (`11`), and Stage 3 (`7`) table enforces `tenant_isolation_policy` for both `USING` and `WITH CHECK`:
   ```sql
   COALESCE(current_setting('app.system_bypass', true), 'false') = 'true'
   OR organization_id = NULLIF(current_setting('app.organization_id', true), '')::uuid
   ```
3. **Explicit Transactions for ALL Reads and Writes (`UnitOfWork` + `TenantRlsConnectionInterceptor`):**
   - `UnitOfWork.BeginTransactionAsync()` starts a PostgreSQL transaction (supporting optional `IsolationLevel`, e.g., `RepeatableRead` for `/sync/bootstrap`) and sets transaction-local config (`is_local = true`):
     - If `IsTenantBound && OrganizationId.HasValue` → `SELECT set_config('app.organization_id', {orgId}, true);`
     - Else if `IsSystemBypassAllowed` → `SELECT set_config('app.system_bypass', 'true', true);`
   - **Reads** run `BeginTransactionAsync` → query → `RollbackTransactionAsync(CancellationToken.None)` (which also clears `ChangeTracker`).
   - **Writes** run `BeginTransactionAsync` → idempotency check + mutations + audit + outbox + sync outbox (on `BranchLocal`) + idempotency persist → `CommitTransactionAsync` (auto-rolls back on exception).
   - `TenantRlsConnectionInterceptor` intercepts sync/async `Reader`, `NonQuery`, and `Scalar` commands and throws `InvalidOperationException` if `command.Transaction == null` or `UnauthorizedAccessException` if neither tenant-bound nor system-bypass-enabled.
   - `TenantContext.SetTenant(orgId)` atomically clears `IsSystemBypassAllowed`/`IsSystemBypassEnabled` to `false`; `AllowSystemBypass()` is a no-op once a tenant is bound.
4. **Least-Privilege Roles & Startup Enforcement (`DatabaseSecurityStartupCheck`):**
   - `erp_migrator` owns all **6** schemas (`identity`, `catalog`, `inventory`, `integration`, `sales`, `purchasing`) and runs EF migrations; `erp_app` has `LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEROLE NOCREATEDB`, `USAGE` on all 6 schemas, `SELECT, INSERT` ONLY on `integration."AUDIT_LOG"`, `SELECT, INSERT, UPDATE` (no `DELETE`) on `integration."SYNC_INBOX"`, `SELECT, INSERT` ONLY (no `UPDATE`/`DELETE`) on `sales."SALES_INVOICE_LINE"`, `"SALES_PAYMENT"`, `"SALES_REFUND"`, `"SALES_RETURN_LINE"`, and `purchasing."SUPPLIER_PAYMENT"`, `SELECT, INSERT, UPDATE` (no `DELETE`) on `sales."SALES_INVOICE"`, and `SELECT, INSERT` + column-level `UPDATE (refund_status, refund_amount)` on `sales."SALES_RETURN"`.
   - `DatabaseSecurityStartupCheck` (`IHostedService`) runs at startup on relational databases and aborts startup with `InvalidOperationException` if `current_user` has `rolsuper = true` or `rolbypassrls = true`, OR if any model entity with `OrganizationId` lacks `relrowsecurity = true AND relforcerowsecurity = true`.
   - `integration.fn_purge_branch_local_node_data(uuid, uuid)` is deployed as an `erp_migrator`-owned `SECURITY DEFINER` function (`SET search_path = pg_catalog, public`) with `REVOKE ALL FROM PUBLIC` and `GRANT EXECUTE TO erp_app`. It enables Admin-authorized `BranchLocal` decommission resets to atomically `TRUNCATE` all **38** local ERP tables (safely bypassing append-only immutability triggers) only after re-verifying four SQL safety guards (`ERRCODE = 'P0001'`):
     1. non-null/non-empty `p_organization_id` AND `0` pending rows in `integration."SYNC_OUTBOX"` (`synced_at IS NULL`),
     2. `0` rows in `integration."SYNC_INBOX"` (Cloud hub protection),
     3. `0` rows in `identity."BRANCH_ENROLLMENT"` (Cloud hub protection),
     4. `<= 1` row in `identity."ORGANIZATION"`, and if `1`, its `organization_id` must match `p_organization_id` (multi-tenant Cloud hub protection).
5. **Migrations (9 Cumulative, 100% Synced):**
   - `20261121210049_Stage1InitialSchemaAndSecurity`: creates 4 schemas, 20 Stage 1 tables, constraints, indexes, RLS policies, `AUDIT_LOG` trigger, `INVENTORY_TXN`/`INVENTORY_TXN_LINE` triggers, and `erp_app` grants.
   - `20261121213818_AddUserSecurityStamp`: adds `identity."USER_ACCOUNT".security_stamp uuid NOT NULL DEFAULT gen_random_uuid()` and 6 tuned/partial indexes.
   - `20261130224645_Stage2SalesAndOfflineSync`: creates `sales` schema + 8 `SALES_*` tables + 3 `SYNC_*` tables, adds `BRANCH_ENROLLMENT.runtime_credential_hash` / `runtime_credential_expires_at`, activates Sales composite FKs + partial unique indexes + `CK_INVENTORY_TXN_source_links` + `CK_INVENTORY_TXN_LINE_single_source_line` on `inventory`, applies Stage 2 RLS (31/31) and 7 trigger functions / 10 triggers.
   - `20261205230937_Stage2GlobalAuditHardening`: adds tenant FKs from `PRODUCT_CATEGORY`, `IDEMPOTENCY_RECORD`, and `AUDIT_LOG` to `ORGANIZATION`, adds `IX_IDEMPOTENCY_RECORD_global_org_create`, adds `IX_SALES_RETURN_org_received_at_return_id`, `IX_SALES_ORDER_org_branch_created_at_order_id`, `IX_INVENTORY_TXN_LINE_org_branch_loc_batch`, `IX_INVENTORY_TXN_org_reverses_txn`, plus post-commit `xmin` line-insert triggers (`trg_prevent_post_commit_sales_invoice_line_insert`, `trg_prevent_post_commit_sales_return_line_insert`) and `SYNC_INBOX` `DELETE` immutability.
   - `20261207154334_Stage2UxHardeningAndDeferredRefund`: adds `'SETTLE_SALES_RETURN_REFUND'` to `CK_SYNC_OUTBOX_operation_type`, updates `fn_prevent_posted_sales_return_mutation` to permit strictly one-way `NOT_REFUNDED -> REFUNDED` settlement on `refund_status`/`refund_amount`, and grants `erp_app` column-level `UPDATE (refund_status, refund_amount)` on `sales."SALES_RETURN"`.
   - `20261207214232_Stage3PurchasingAndSync`: creates `purchasing` schema + 6 core purchasing tables (`SUPPLIER`, `PURCHASE_ORDER`, `PURCHASE_ORDER_LINE`, `SUPPLIER_PAYMENT`, `VENDOR_RETURN`, `VENDOR_RETURN_LINE`), activates Stage 3 composite FKs on `INVENTORY_TXN` & `INVENTORY_TXN_LINE`, adds `IX_INVENTORY_TXN_org_vendor_return_out`, applies Stage 3 RLS (`37/37`), purchasing immutability/deferred ownership triggers, and `erp_app` grants (`REVOKE UPDATE, DELETE ON purchasing."SUPPLIER_PAYMENT"`).
   - `20261207233400_Stage3SupplierCatalogAndReceivingMetadata`: adds `inventory."INVENTORY_TXN".supplier_invoice_no varchar(60)` and `purchasing."SUPPLIER_PRODUCT"` (`38/38` `FORCE RLS` + `erp_app` grants).
   - `20261209180759_AddBranchLocalNodePurgeFunction`: creates `integration.fn_purge_branch_local_node_data(uuid, uuid)` (`SECURITY DEFINER`, `erp_migrator`-owned) with 4 Cloud-hub & pending-outbox safety guards, `REVOKE ALL FROM PUBLIC`, and `GRANT EXECUTE TO erp_app` (atomically truncating all 38 tables across 6 schemas).
   - `20261213162728_AddStage3AuditSqlHardening`: adds parent `AFTER UPDATE` deferred source-ownership triggers (`trg_verify_purchasing_txn_header_source_ownership`, `trg_verify_vendor_return_header_po_ownership`) and refreshes `integration.fn_purge_branch_local_node_data(uuid, uuid)` for all 38 tables.

<a id="36-conceptual-erp-domain-model-erd-overview"></a>
### 3.6 Conceptual ERP Domain Model & ERD Overview

```mermaid
erDiagram
  ORGANIZATION ||--o{ BRANCH : "owns [S1]"
  ORGANIZATION ||--o{ PRODUCT_CATEGORY : "scopes [S1/S2]"
  ORGANIZATION ||--o{ IDEMPOTENCY_RECORD : "scopes [S1/S2]"
  ORGANIZATION ||--o{ AUDIT_LOG : "scopes [S1/S2]"
  ORGANIZATION ||--|| OUTBOX_EVENT_CURSOR : "sequences [S1]"
  OUTBOX_EVENT_CURSOR ||--o{ OUTBOX_EVENT : "allocates [S1]"
  BRANCH ||--o{ EMPLOYEE : "employs [S1]"
  EMPLOYEE ||--o| USER_ACCOUNT : "login [S1]"
  USER_ACCOUNT ||--o{ USER_BRANCH_ACCESS : "branch_scope [S1]"
  USER_ACCOUNT ||--o{ USER_REFRESH_TOKEN : "refreshes [S1]"
  BRANCH ||--o{ BRANCH_ENROLLMENT : "enrolls [S1]"
  BRANCH ||--o| SYNC_BRANCH_CURSOR : "cursor [S2]"
  BRANCH ||--o{ SYNC_OUTBOX : "queues [S2]"
  BRANCH ||--o{ SYNC_INBOX : "ingests [S2]"
  PRODUCT_CATEGORY o|--o{ PRODUCT_CATEGORY : "parent [S1]"
  PRODUCT_CATEGORY ||--o{ PRODUCT : "groups [S1]"
  PRODUCT ||--|{ PRODUCT_UOM : "units [S1]"
  PRODUCT ||--o{ PRODUCT_REORDER_RULE : "threshold [S1]"
  BRANCH ||--o{ PRODUCT_REORDER_RULE : "branch_threshold [S1]"
  BRANCH ||--o{ INVENTORY_LOCATION : "has [S1]"
  PRODUCT ||--o{ INVENTORY_BATCH : "lots [S1]"
  INVENTORY_LOCATION ||--o{ STOCK_BALANCE : "holds [S1]"
  INVENTORY_BATCH ||--o{ STOCK_BALANCE : "balance [S1]"
  BRANCH ||--o{ INVENTORY_TXN : "ledger [S1]"
  INVENTORY_TXN ||--|{ INVENTORY_TXN_LINE : "contains [S1]"
  INVENTORY_TXN ||--o| INVENTORY_TXN : "reverses [S1]"
  BRANCH ||--o{ SALES_ORDER : "serves [S2]"
  SALES_ORDER ||--|{ SALES_ORDER_LINE : "contains [S2]"
  SALES_ORDER ||--o| SALES_INVOICE : "completes_as [S2]"
  SALES_ORDER ||--o| INVENTORY_TXN : "sale_issue [S2]"
  SALES_INVOICE ||--|{ SALES_INVOICE_LINE : "contains [S2]"
  SALES_INVOICE ||--o{ SALES_PAYMENT : "paid_by [S2]"
  SALES_INVOICE ||--o{ SALES_RETURN : "returned_against [S2]"
  SALES_INVOICE ||--o{ SALES_REFUND : "refund_settlement [S2]"
  SALES_RETURN ||--|{ SALES_RETURN_LINE : "contains [S2]"
  SALES_RETURN ||--o{ SALES_REFUND : "may_refund [S2]"
  SALES_RETURN ||--o{ INVENTORY_TXN : "return_ledger [S2]"
  ORGANIZATION ||--o{ SUPPLIER : "scopes [S3]"
  SUPPLIER ||--o{ SUPPLIER_PRODUCT : "catalog [S3]"
  PRODUCT ||--o{ SUPPLIER_PRODUCT : "sourced_by [S3]"
  PRODUCT_UOM ||--o{ SUPPLIER_PRODUCT : "default_uom [S3]"
  SUPPLIER ||--o{ PURCHASE_ORDER : "supplies [S3]"
  BRANCH ||--o{ PURCHASE_ORDER : "receives_at [S3]"
  PURCHASE_ORDER ||--|{ PURCHASE_ORDER_LINE : "contains [S3]"
  PURCHASE_ORDER ||--o{ SUPPLIER_PAYMENT : "paid_by [S3]"
  PURCHASE_ORDER ||--o{ INVENTORY_TXN : "purchase_receipt [S3]"
  PURCHASE_ORDER_LINE ||--o{ INVENTORY_TXN_LINE : "receipt_line [S3]"
  SUPPLIER ||--o{ VENDOR_RETURN : "supplier [S3]"
  BRANCH ||--o{ VENDOR_RETURN : "returns_from [S3]"
  VENDOR_RETURN ||--|{ VENDOR_RETURN_LINE : "contains [S3]"
  PURCHASE_ORDER_LINE ||--o{ VENDOR_RETURN_LINE : "source_po_line [S3]"
  VENDOR_RETURN ||--o| INVENTORY_TXN : "vendor_return_out [S3]"
  VENDOR_RETURN_LINE ||--o{ INVENTORY_TXN_LINE : "return_out_line [S3]"
```
*(All **38 tables** across `identity` [7], `catalog` [4], `inventory` [5], `integration` [7], `sales` [8], and `purchasing` [7] are live and verified `[S1]`/`[S2]`/`[S3]`.)*

---

<a id="4-branch-offline-operation-data-synchronization"></a>
## 4. Branch Offline Operation & Data Synchronization

> **[Stage 2 & Stage 3 As-Built Implementation Status — Live]**
> Offline synchronization (`integration."SYNC_OUTBOX"`, `integration."SYNC_INBOX"`, `integration."SYNC_BRANCH_CURSOR"`, `/api/v1/sync/*`, and `/api/v1/local-node/*`) is **implemented and verified** across Stage 2 and Stage 3:
> 1. **Self-Enrolling LocalNode & Credential Persistence:** `identity."BRANCH_ENROLLMENT"` includes `runtime_credential_hash` and `runtime_credential_expires_at` (`bytea` / `timestamptz`). On `BranchLocal`, `POST /api/v1/local-node/activate` redeems the one-time Cloud enrollment token, persists encrypted credentials in `IBranchNodeStateStore`, refreshes `RuntimeModeProvider` in-memory without restart, pulls `GET /api/v1/sync/bootstrap`, and wakes `BranchSyncBackgroundWorker`.
> 2. **Audit Fact ID Replication:** `IAuditLogger.LogWithIdAsync(...)` preserves exact branch-generated `audit_log_id` values inside `SyncAuditFactDto`, replicated verbatim by Cloud `SyncOperationApplier`.
> 3. **All 7 Closed `SyncOperationType` Values Live:** Stage 2 executes `COMPLETE_SALES_ORDER` (`1`), `POST_SALES_RETURN` (`2`), `POST_INVENTORY_ADJUSTMENT` (`3`), and `SETTLE_SALES_RETURN_REFUND` (`7`); Stage 3 executes `RECEIVE_PURCHASE_ORDER` (`4`), `CANCEL_REMAINING_PURCHASE_ORDER` (`5`), and `POST_VENDOR_RETURN` (`6`).
> 4. **Full-History Branch Bootstrap & Production-Safe Admin Decommission:** `GET /api/v1/sync/bootstrap` (`RepeatableRead` snapshot) hydrates fresh/replacement `BranchLocal` devices with master data, branch `INVENTORY_BATCH`, branch `STOCK_BALANCE`, complete branch operational history (`SALES_ORDER`, `SALES_INVOICE`, `SALES_PAYMENT`, `SALES_RETURN`, `SALES_REFUND`, topologically sorted `INVENTORY_TXN` with child lines, plus historical/transferred employees and sold-out batches for FK closure), **plus Stage 3 Purchasing snapshots** (`SUPPLIER` org-wide, `PURCHASE_ORDER` + lines, `SUPPLIER_PAYMENT`, and `VENDOR_RETURN` + lines branch-scoped; `SUPPLIER_PRODUCT` remains Cloud-only). `POST /api/v1/local-node/reset` is a production-enabled `AdminOnly` decommission workflow that holds `IBranchSyncCycleRunner`'s lifecycle lock, auto-drains pending `SYNC_OUTBOX` entries (up to 10 sync cycles), hard-blocks with `409 CONFLICT` if unsynced operations remain (including TOCTOU `ERRCODE = 'P0001'` mapping), atomically purges all **38** local tables via `integration.fn_purge_branch_local_node_data`, invalidates cached user security stamps, clears the encrypted node state file, and transitions the node back to unenrolled live without restart.

<a id="41-offline-pos-architecture-execution-model"></a>
### 4.1 Offline POS & Branch Purchasing Architecture

Each pharmacy branch operates a POS & branch-receiving node equipped with a branch-local PostgreSQL ERP database and branch-local `.NET 10.0` API runtime (`ERP_RUNTIME_MODE=BranchLocal`, enrolled dynamically via `/api/v1/local-node/activate` or statically bound via `ENROLLED_BRANCH_ID`):
- **Cashier & Pharmacist Continuity:** If Internet connectivity is lost, Cashiers, Pharmacists, and Admins continue scanning products (incl. Egyptian GS1 DataMatrix), calculating totals, creating POS orders, taking cash payments, issuing receipts, posting returns, and settling deferred cash refunds; Pharmacists and Admins additionally continue posting stock adjustments, receiving ordered POs (`PURCHASE_RECEIPT`), cancelling remaining PO quantities, and posting vendor returns (`VENDOR_RETURN_OUT`) against local stock.
- **Local Transaction Atomicity:** Each posted local operation (`COMPLETE_SALES_ORDER`, `POST_SALES_RETURN`, `POST_INVENTORY_ADJUSTMENT`, `RECEIVE_PURCHASE_ORDER`, `CANCEL_REMAINING_PURCHASE_ORDER`, `POST_VENDOR_RETURN`, `SETTLE_SALES_RETURN_REFUND`) and its corresponding `SYNC_OUTBOX` row (with `FOR UPDATE`-allocated `branch_sequence`) commit together in one `IUnitOfWork` transaction.
- **No Direct Cloud Dependency:** Offline mutations never perform synchronous calls to Cloud.
- **Brain Isolation:** External consumers never connect to branch-local databases or sync tables; authorized consolidated reads use the Cloud Canonical API (`/api/v1/canonical/*`).

<a id="42-durable-operation-queues-sync_outbox-and-sync_inbox"></a>
### 4.2 Durable Operation Queues: SYNC_OUTBOX and SYNC_INBOX

Branch offline synchronization uses an asynchronous, durable outbox/inbox pattern (`SyncOutboxWriter`, `BranchSyncBackgroundWorker`, `SyncPushService`, `SyncOperationApplier`, `SyncConflictClassifier`, `SyncPullService`, `SyncRetryService`):

```text
Branch Action -> Local ERP Transaction -> Business Rows + AUDIT_LOG + OUTBOX_EVENT + SYNC_OUTBOX (FOR UPDATE cursor) -> Commit
 |
 (BranchSyncBackgroundWorker or POST /api/v1/local-node/sync-now)
 |
 POST /api/v1/sync/operations  [X-Branch-Enrollment-Token]
 |
 v
Cloud ERP API -> Validate Enrollment + Sequence + SHA-256 Hash -> SYNC_INBOX (Deduplicate) -> Apply Exact Fact to erp_db -> Mark Synced
```

#### Schema Definitions (Verified Live in `integration`):

##### `integration."SYNC_OUTBOX"` *(Live Stage 2 — Branch-Local & Cloud Schema)*
- `operation_id`: `uuid` PK (`ValueGeneratedNever`)
- `organization_id`: `uuid` NOT NULL FK; `branch_id`: `uuid` NOT NULL FK → `identity."BRANCH"(organization_id, branch_id)`
- `operation_type`: `varchar(50)` (`COMPLETE_SALES_ORDER`, `POST_SALES_RETURN`, `POST_INVENTORY_ADJUSTMENT`, `RECEIVE_PURCHASE_ORDER`, `CANCEL_REMAINING_PURCHASE_ORDER`, `POST_VENDOR_RETURN`, `SETTLE_SALES_RETURN_REFUND`)
- `aggregate_id`: `uuid` (e.g., `sales_order_id`, `return_id`, `inventory_txn_id`)
- `branch_sequence`: `bigint` (`> 0`, unique `(organization_id, branch_id, branch_sequence)`)
- `payload_version`: `int` (`> 0`); `payload_hash`: `char(64)` (SHA-256 hex via `SyncCanonicalJson` / `CanonicalJsonHasher`)
- `payload`: `jsonb` (versioned typed operation DTO); `created_at`: `timestamptz`; `synced_at`: `timestamptz` NULL; `retry_count`: `int` (`>= 0`); `last_error`: `varchar(500)` NULL.
- Partial index: `IX_SYNC_OUTBOX_pending_org_branch_seq` `(organization_id, branch_id, branch_sequence) WHERE synced_at IS NULL`.

##### `integration."SYNC_INBOX"` *(Live Stage 2 — Cloud Database)*
- `operation_id`: `uuid` PK; `organization_id`: `uuid` NOT NULL FK; `branch_id`: `uuid` NOT NULL FK → `identity."BRANCH"`
- `processing_status`: `varchar(30)` (`RECEIVED`, `APPLIED`, `CONFLICT`, `FAILED`)
- `received_at`: `timestamptz`; `branch_sequence`: `bigint` (`> 0`, unique `(organization_id, branch_id, branch_sequence)`)
- `payload_version`: `int` (`> 0`); `payload_hash`: `char(64)`; `payload`: `jsonb` NOT NULL
- `result_code`: nullable `varchar(30)` (`APPLIED`, `CONFLICT`, `FAILED`) — protected by `trg_prevent_sync_inbox_result_code_mutation` (`BEFORE UPDATE OR DELETE`, terminal once non-null, `DELETE` forbidden) + `REVOKE DELETE` from `erp_app`.

##### `integration."IDEMPOTENCY_RECORD"` *(Live Stage 1 + Hardened Stage 2)*
- `idempotency_record_id` `uuid` PK, `organization_id` `uuid` NOT NULL FK → `identity."ORGANIZATION"`, `branch_id` `uuid` NULL FK → `identity."BRANCH"`, `operation_scope` `varchar(100)`, `idempotency_key` `varchar(100)`, `payload_hash` `char(64)`, `response_body` `jsonb`, `created_at` `timestamptz`.
- Partial unique indexes: `(organization_id, branch_id, operation_scope, idempotency_key) WHERE branch_id IS NOT NULL`, `(organization_id, operation_scope, idempotency_key) WHERE branch_id IS NULL`, and `IX_IDEMPOTENCY_RECORD_global_org_create` `(operation_scope, idempotency_key) WHERE operation_scope = 'identity.organization.create'`.

##### `integration."SYNC_BRANCH_CURSOR"` *(Live Stage 2)*
- Composite PK `(organization_id, branch_id)` FK → `identity."BRANCH"`
- `last_issued_sequence`: `bigint NOT NULL DEFAULT 0` (branch-owned)
- `last_applied_sequence`: `bigint NOT NULL DEFAULT 0` (cloud-owned)
- `last_applied_cloud_cursor`: `varchar(500) NOT NULL DEFAULT ''` (last scanned committed cloud `OUTBOX_EVENT.event_sequence`)

<a id="421-conditional-serialized-text-payload-protocol"></a>
### 4.2.1 Conditional Serialized-Text Payload Protocol

The active synchronization contract uses `payload jsonb` plus a SHA-256 hash computed via `SyncCanonicalJson` / `CanonicalJsonHasher` (verifying both raw JSON element hash and typed DTO hash parity). Any future serialized-text (`payload_text`) envelope protocol remains deferred pending mixed-version interoperability and byte-for-byte retry testing.

<a id="43-synchronization-flow-delta-feeds-conflict-policy"></a>
### 4.3 Synchronization Flow, Delta Feeds & Conflict Policy

1. **Local Commit & Queueing:** Each posted local operation and its `SYNC_OUTBOX` entry commit together (`SyncOutboxWriter` is a no-op returning `null` in `Cloud`).
2. **Push Synchronization (Branch → Cloud):** `BranchSyncBackgroundWorker` (or manual `POST /api/v1/local-node/sync-now`) sends pending operations in ascending `branch_sequence` order to `POST /api/v1/sync/operations` authenticated with `X-Branch-Enrollment-Token` (requests carrying a Bearer JWT are rejected).
3. **Cloud Deduplication & Application:** `SyncPushService` processes each operation in its own `IUnitOfWork` transaction locking `SYNC_BRANCH_CURSOR` (`FOR UPDATE`), deduplicates `operation_id`, rejects sequence gaps (`SYNC_SEQUENCE_GAP`) and blocked queue heads (`QUEUE_HEAD_BLOCKED`), verifies payload version and SHA-256 hash parity, and calls `SyncOperationApplier` to replicate exact ledger facts, UUIDv5 batches, ordered `(LocationId, BatchId)` stock locks, `AUDIT_LOG`, and Cloud `OUTBOX_EVENT` without rerunning FEFO.
4. **Deterministic Conflict vs Transient Error Policy (`SyncConflictClassifier`):**
   - Deterministic constraint/domain errors (PostgreSQL `23503`, `23505`, `23514`, `23502`, `22P02`, `22001`, `22003`, `P0001`, `DomainException`) roll back business changes and persist `SYNC_INBOX` (`processing_status = CONFLICT`, immutable `result_code = CONFLICT`) at the queue head without advancing `last_applied_sequence`.
   - Transient errors (`40001`, `40P01`, `55P03`, `57014`, `53300`, `08*`, `DbUpdateConcurrencyException`, `TimeoutException`) propagate for backoff retry without poisoning `SYNC_INBOX`.
   - Note: `SYNC_OUTBOX` retains failed/conflicted rows in place (`RetryCount` + `LastError`); there is no separate DLQ table.
5. **Head-of-Line Conflict Retry:** `POST /api/v1/sync/operations/{operationId}/retry` (`Cloud`-only, `SyncAdminOnly`: `Admin` + `sync:retry` scope + audited reason) verifies `LastAppliedSequence + 1` head-of-line `CONFLICT`, validates stored payload SHA-256 integrity, transitions `CONFLICT -> RECEIVED`, re-applies the exact fact, and advances `last_applied_sequence` on success.
6. **Pull Synchronization (Cloud → Branch):**
   - `GET /api/v1/sync/bootstrap` (`RepeatableRead` snapshot capturing `CloudHighWaterEventSequence` first) delivers org/branch identity (including historical/transferred employees referenced by past branch documents), catalog/UOM/price/tax/reorder-rule/location reference data, branch `INVENTORY_BATCH` (stocked batches + historical return/ledger batches + org `NON-LOT` batches), branch `STOCK_BALANCE`, complete branch operational history (`SALES_ORDER`, `SALES_INVOICE`, `SALES_PAYMENT`, `SALES_RETURN`, `SALES_REFUND`, topologically sorted `INVENTORY_TXN` + child lines), Stage 3 purchasing data (`SUPPLIER` org-wide; `PURCHASE_ORDER` + lines, `SUPPLIER_PAYMENT`, and `VENDOR_RETURN` + lines branch-scoped; `SUPPLIER_PRODUCT` remains Cloud-only), and sync cursor watermarks.
   - `BranchSyncApplier.ApplyBootstrapAsync` hydrates `STOCK_BALANCE`, sales/ledger history, and purchasing data before `INVENTORY_TXN` (complying with `xmin` line-insert, `SALES_INVOICE`, `SALES_RETURN`, `VENDOR_RETURN`, and `POSTED` `INVENTORY_TXN` triggers), and aligns local `SyncBranchCursor.LastIssuedSequence` up to Cloud's `LastAppliedSequence` **strictly when `pending_outbox_count == 0`** (`SYNC_OUTBOX.synced_at IS NULL`) so in-flight offline mutations are never overwritten.
   - Incremental `GET /api/v1/sync/changes` (`limit` `1..200`, default `100`) delivers master-data, supplier, Cloud PO lifecycle, and supplier-payment deltas, filters out same-branch `inventory.*`/`sales.*`/`purchasing.po.received`/`purchasing.po.remaining_cancelled`/`purchasing.vendor_return.posted` echoes, and returns `409 SYNC_CURSOR_EXPIRED` when purged (triggering automatic bootstrap resnapshot in `BranchSyncBackgroundWorker`).

<a id="44-synchronization-endpoints-data-contracts"></a>
### 4.4 Synchronization Endpoints & Data Contracts *(Live Stage 2 + Stage 3)*

| Method and Route | Auth / Runtime | Purpose | Request / Query (`snake_case`) | Response |
| --- | --- | --- | --- | --- |
| `POST /api/v1/sync/operations` | `X-Branch-Enrollment-Token` / **Cloud** | Ordered batch ingestion of branch operations (`SyncOperationType` `1..7`) | `SyncOperationBatchRequest` (`organization_id`, `branch_id`, `operations[]`) | `SyncBatchIngestResponse` (`results[]` with `APPLIED` / `ALREADY_APPLIED` / `CONFLICT` / `FAILED`, `expected_next_sequence`, `highest_applied_sequence`) |
| `POST /api/v1/sync/operations/{operationId:guid}/retry` | `SyncAdminOnly` (`Admin` + `sync:retry`) / **Cloud** | Retry conflicting head-of-line operation | `RetrySyncOperationRequest` (`reason`) | `RetrySyncOperationResponse` (advances cursor only on success) |
| `GET /api/v1/sync/bootstrap` | `X-Branch-Enrollment-Token` / **Cloud** | Full branch bootstrap snapshot & cursor (`RepeatableRead`) | Query: `branch_id` | `SyncBootstrapResponse` (master data, `inventory_batches`, `stock_balances`, `sales_*`, `inventory_txns`, `suppliers`, `purchase_orders`, `supplier_payments`, `vendor_returns`, and initial cursors) |
| `GET /api/v1/sync/changes` | `X-Branch-Enrollment-Token` / **Cloud** | Delta feed after committed `OUTBOX_EVENT` cursor | Query: `branch_id`, `since_cursor?`, `limit` (`1..200`, default `100`) | `SyncChangesResponse` (changes + `next_cursor` + `has_more`; `409 SYNC_CURSOR_EXPIRED` if purged) |

---

<a id="5-stage-1-specification-organization-identity-catalog-inventory-ledger"></a>
## 5. Stage 1 Specification — Organization, Identity, Catalog & Inventory Ledger (As-Built)

<a id="51-stage-purpose-tenant-root"></a>
### 5.1 Stage Purpose & Tenant Root

Stage 1 is **implemented, verified, and frozen on `main`**. It establishes the multi-tenant root (`identity."ORGANIZATION"`), branch hierarchy, employee/user identity with RS256 JWT + JWKS + security-stamp revocation, branch runtime enrollment, product categories, multi-UOM catalog, branch reorder rules, inventory locations, deterministic UUIDv5 batches, concurrency-safe stock balances, append-only immutable inventory ledger, transactional outbox, idempotency store, append-only audit log, and Stage 1 Canonical API.

<a id="52-database-schema-erd"></a>
### 5.2 Database Schema & ERD (Verified Live Stage 1 Core + Hardening)

All **20 core tables** across the 4 Stage 1 PostgreSQL schemas (`identity`, `catalog`, `inventory`, `integration`), verified directly against `PharmacyDbContext.*.cs`, all 20 `IEntityTypeConfiguration<T>` classes, and all 6 cumulative Stage 1+2 migrations (including Stage 2 `BRANCH_ENROLLMENT` credential columns, `Stage2GlobalAuditHardening` `ORGANIZATION` FKs, and active Sales ledger FKs shown in §6.2):

```mermaid
erDiagram
  ORGANIZATION ||--o{ BRANCH : "owns (org_id)"
  ORGANIZATION ||--o{ PRODUCT_CATEGORY : "scopes (org_id)"
  ORGANIZATION ||--o{ IDEMPOTENCY_RECORD : "scopes (org_id)"
  ORGANIZATION ||--o{ AUDIT_LOG : "scopes (org_id)"
  ORGANIZATION ||--|| OUTBOX_EVENT_CURSOR : "sequences (org_id)"
  OUTBOX_EVENT_CURSOR ||--o{ OUTBOX_EVENT : "allocates (org_id)"

  BRANCH ||--o{ EMPLOYEE : "employs (org_id, branch_id)"
  BRANCH ||--o{ USER_BRANCH_ACCESS : "scopes (org_id, branch_id)"
  BRANCH ||--o{ BRANCH_ENROLLMENT : "enrolls (org_id, branch_id)"
  BRANCH ||--o{ PRODUCT_REORDER_RULE : "threshold (org_id, branch_id)"
  BRANCH ||--o{ INVENTORY_LOCATION : "has (org_id, branch_id)"
  BRANCH ||--o{ INVENTORY_TXN : "records (org_id, branch_id)"
  BRANCH ||--o{ OUTBOX_EVENT : "optional_scope"
  BRANCH ||--o{ IDEMPOTENCY_RECORD : "optional_scope"
  BRANCH ||--o{ AUDIT_LOG : "optional_scope"

  EMPLOYEE ||--o| USER_ACCOUNT : "login (org_id, employee_id)"
  EMPLOYEE ||--o{ INVENTORY_TXN : "created_by (org_id, employee_id)"
  EMPLOYEE ||--o{ AUDIT_LOG : "actor_employee (optional)"

  USER_ACCOUNT ||--o{ USER_BRANCH_ACCESS : "branch_access (org_id, user_id)"
  USER_ACCOUNT ||--o{ USER_REFRESH_TOKEN : "refreshes (org_id, user_id)"
  USER_ACCOUNT ||--o{ AUDIT_LOG : "actor_user (optional)"

  PRODUCT_CATEGORY o|--o{ PRODUCT_CATEGORY : "parent (org_id, parent_category_id)"
  PRODUCT_CATEGORY ||--o{ PRODUCT : "groups (org_id, category_id)"
  PRODUCT ||--|{ PRODUCT_UOM : "units (org_id, product_id)"
  PRODUCT ||--o{ PRODUCT_REORDER_RULE : "reorder_policy (org_id, product_id)"
  PRODUCT ||--o{ INVENTORY_BATCH : "batches (org_id, product_id)"

  INVENTORY_LOCATION ||--o{ STOCK_BALANCE : "holds (org_id, location_id)"
  INVENTORY_BATCH ||--o{ STOCK_BALANCE : "counted_in (org_id, batch_id)"
  INVENTORY_LOCATION ||--o{ INVENTORY_TXN_LINE : "at_location (org_id, branch_id, location_id)"
  INVENTORY_BATCH ||--o{ INVENTORY_TXN_LINE : "batch (org_id, product_id, batch_id)"
  PRODUCT_UOM ||--o{ INVENTORY_TXN_LINE : "uom (org_id, product_id, product_uom_id)"
  INVENTORY_TXN ||--|{ INVENTORY_TXN_LINE : "contains (org_id, txn_id, branch_id)"
  INVENTORY_TXN ||--o| INVENTORY_TXN : "reverses (org_id, reverses_txn_id)"

  ORGANIZATION {
    uuid organization_id PK
    varchar_30 organization_code UK
    varchar_150 name
    char_3 base_currency
    varchar_64 time_zone_id
    varchar_200 address_line1
    varchar_200 address_line2
    varchar_100 address_city
    varchar_100 address_region
    varchar_20 address_postal_code
    char_2 address_country_code
    boolean is_active
    timestamptz created_at
    timestamptz updated_at
  }
  BRANCH {
    uuid branch_id PK
    uuid organization_id FK
    varchar_30 branch_code UK
    varchar_150 name
    varchar_200 address_line1
    varchar_200 address_line2
    varchar_100 address_city
    varchar_100 address_region
    varchar_20 address_postal_code
    char_2 address_country_code
    boolean is_active
    timestamptz created_at
    timestamptz updated_at
  }
  EMPLOYEE {
    uuid employee_id PK
    uuid organization_id FK
    uuid branch_id FK
    varchar_30 employee_no UK
    varchar_150 full_name
    varchar_254 email
    varchar_30 phone
    varchar_80 job_title
    varchar_200 address_line1
    varchar_200 address_line2
    varchar_100 address_city
    varchar_100 address_region
    varchar_20 address_postal_code
    char_2 address_country_code
    date hired_on
    boolean is_active
    timestamptz created_at
    timestamptz updated_at
  }
  USER_ACCOUNT {
    uuid user_id PK
    uuid organization_id FK
    uuid employee_id FK
    varchar_80 username
    varchar_80 normalized_username UK
    varchar_500 password_hash
    uuid security_stamp
    varchar_30 role
    varchar_10 branch_scope
    boolean is_active
    integer access_failed_count
    timestamptz lockout_end
    timestamptz last_login_at
    timestamptz created_at
    timestamptz updated_at
  }
  USER_BRANCH_ACCESS {
    uuid organization_id PK
    uuid user_id PK
    uuid branch_id PK
  }
  BRANCH_ENROLLMENT {
    uuid enrollment_id PK
    uuid organization_id FK
    uuid branch_id FK
    bytea token_hash UK
    timestamptz expires_at
    timestamptz used_at
    timestamptz created_at
    bytea runtime_credential_hash UK
    timestamptz runtime_credential_expires_at
  }
  USER_REFRESH_TOKEN {
    uuid refresh_token_id PK
    uuid organization_id FK
    uuid user_id FK
    bytea token_hash UK
    uuid token_family_id
    timestamptz issued_at
    timestamptz expires_at
    timestamptz consumed_at
    timestamptz revoked_at
    timestamptz created_at
  }
  PRODUCT_CATEGORY {
    uuid category_id PK
    uuid organization_id FK
    uuid parent_category_id FK
    varchar_30 code UK
    varchar_100 name
    varchar_250 description
    boolean is_active
    timestamptz created_at
    timestamptz updated_at
  }
  PRODUCT {
    uuid product_id PK
    uuid organization_id FK
    uuid category_id FK
    varchar_40 sku UK
    varchar_80 barcode UK
    varchar_180 name
    varchar_180 generic_name
    varchar_180 brand_name
    varchar_20 base_uom_code
    numeric_9_4 tax_rate
    varchar_300 image_url
    boolean lot_tracking_required
    integer expiry_alert_days
    boolean is_active
    timestamptz created_at
    timestamptz updated_at
  }
  PRODUCT_UOM {
    uuid product_uom_id PK
    uuid organization_id FK
    uuid product_id FK
    varchar_20 uom_code UK
    varchar_50 display_name
    numeric_18_6 conversion_to_base
    numeric_18_4 sale_unit_price
    boolean is_base
    boolean is_sellable
    boolean is_purchasable
    boolean is_active
    timestamptz created_at
    timestamptz updated_at
  }
  PRODUCT_REORDER_RULE {
    uuid reorder_rule_id PK
    uuid organization_id FK
    uuid product_id FK
    uuid branch_id FK
    numeric_18_4 reorder_point_base
    numeric_18_4 reorder_quantity_base
    numeric_18_4 max_quantity_base
    boolean is_active
    timestamptz created_at
    timestamptz updated_at
  }
  INVENTORY_LOCATION {
    uuid location_id PK
    uuid organization_id FK
    uuid branch_id FK
    varchar_30 location_code UK
    varchar_100 name
    varchar_25 location_type
    boolean is_sellable
    boolean is_active
    timestamptz created_at
    timestamptz updated_at
  }
  INVENTORY_BATCH {
    uuid batch_id PK
    uuid organization_id FK
    uuid product_id FK
    varchar_80 batch_number UK
    date manufactured_on
    date expires_on
    varchar_25 quality_status
    timestamptz created_at
    timestamptz updated_at
  }
  STOCK_BALANCE {
    uuid organization_id PK
    uuid location_id PK
    uuid batch_id PK
    numeric_18_4 on_hand_qty_base
    numeric_18_4 average_unit_cost
    bigint row_version
    timestamptz updated_at
  }
  INVENTORY_TXN {
    uuid inventory_txn_id PK
    uuid organization_id FK
    uuid branch_id FK
    varchar_40 transaction_no UK
    varchar_30 transaction_type
    varchar_20 status
    varchar_40 reason_code
    varchar_500 note
    varchar_100 idempotency_key UK
    uuid created_by_employee_id FK
    uuid reverses_inventory_txn_id FK
    uuid sales_order_id FK
    uuid sales_return_id FK
    uuid purchase_order_id FK
    uuid vendor_return_id FK
    varchar_60 supplier_invoice_no
    timestamptz created_at
    timestamptz posted_at
  }
  INVENTORY_TXN_LINE {
    uuid inventory_txn_line_id PK
    uuid organization_id FK
    uuid inventory_txn_id FK
    uuid branch_id FK
    uuid product_id FK
    uuid location_id FK
    uuid batch_id FK
    uuid product_uom_id FK
    numeric_18_4 entered_qty
    numeric_18_6 conversion_snapshot
    numeric_18_4 quantity_delta_base
    numeric_18_4 unit_cost_base
    uuid sales_order_line_id FK
    uuid sales_return_line_id FK
    uuid purchase_order_line_id FK
    uuid vendor_return_line_id FK
  }
  OUTBOX_EVENT_CURSOR {
    uuid organization_id PK
    bigint last_event_sequence
    timestamptz updated_at
  }
  OUTBOX_EVENT {
    uuid event_id PK
    uuid organization_id FK
    uuid branch_id FK
    bigint event_sequence UK
    varchar_80 event_type
    varchar_20 schema_version
    jsonb payload
    timestamptz occurred_at
    timestamptz published_at
    integer attempt_count
    varchar_500 last_error
    varchar_100 trace_id
  }
  IDEMPOTENCY_RECORD {
    uuid idempotency_record_id PK
    uuid organization_id FK
    uuid branch_id FK
    varchar_100 operation_scope
    varchar_100 idempotency_key
    char_64 payload_hash
    jsonb response_body
    timestamptz created_at
  }
  AUDIT_LOG {
    uuid audit_log_id PK
    uuid organization_id FK
    uuid branch_id FK
    uuid actor_user_id FK
    uuid actor_employee_id FK
    varchar_20 actor_type
    varchar_80 action
    varchar_63 entity_schema
    varchar_100 entity_name
    uuid entity_id
    varchar_100 source_prompt_id
    jsonb before_data
    jsonb after_data
    varchar_100 trace_id
    timestamptz created_at
  }
```

<a id="53-exact-fields-constraints-indexes-navigation-properties"></a>
### 5.3 Exact Fields, Constraints, Indexes, RLS, Triggers & Grants

Every row below is **physically verified** against all 20 core `IEntityTypeConfiguration<T>` classes and all 6 cumulative Stage 1+2 migrations. All 20 tables enforce `ENABLE ROW LEVEL SECURITY` + `FORCE ROW LEVEL SECURITY` (`tenant_isolation_policy`), and all FKs use `DeleteBehavior.Restrict`.

| # | Physical Table | Exact Columns & PostgreSQL Types | PK, Alternate Keys & Composite FKs | Check Constraints & Unique / Query Indexes |
| :-: | --- | --- | --- | --- |
| 1 | `identity."ORGANIZATION"` | `organization_id uuid`, `organization_code varchar(30)`, `name varchar(150)`, `base_currency char(3) DEFAULT 'EGP'`, `time_zone_id varchar(64)`, `address_line1 varchar(200)`, `address_line2 varchar(200) NULL`, `address_city varchar(100)`, `address_region varchar(100) NULL`, `address_postal_code varchar(20) NULL`, `address_country_code char(2)`, `is_active boolean DEFAULT true`, `created_at timestamptz`, `updated_at timestamptz` | **PK:** `(organization_id)` | **Unique:** `(organization_code)`<br>**Indexes:** `(name)`, `(is_active)` |
| 2 | `identity."BRANCH"` | `branch_id uuid`, `organization_id uuid`, `branch_code varchar(30)`, `name varchar(150)`, 6 `address_*` columns, `is_active boolean`, `created_at timestamptz`, `updated_at timestamptz` | **PK:** `(branch_id)`<br>**AK:** `(organization_id, branch_id)`<br>**FK:** `(organization_id)` → `ORGANIZATION(organization_id)` | **Unique:** `(organization_id, branch_code)`<br>**Index:** `(organization_id, is_active, name)` |
| 3 | `identity."EMPLOYEE"` | `employee_id uuid`, `organization_id uuid`, `branch_id uuid`, `employee_no varchar(30)`, `full_name varchar(150)`, `email varchar(254) NULL`, `phone varchar(30) NULL`, `job_title varchar(80)`, 6 `address_*` columns, `hired_on date`, `is_active boolean`, `created_at timestamptz`, `updated_at timestamptz` | **PK:** `(employee_id)`<br>**AKs:** `(organization_id, branch_id, employee_id)`, `(organization_id, employee_id)`<br>**FK:** `(organization_id, branch_id)` → `BRANCH` | **Unique:** `(organization_id, branch_id, employee_no)`<br>**Indexes:** `(organization_id, full_name)`, `(organization_id, email)`, `(organization_id, phone)`, `(organization_id, branch_id, is_active)` |
| 4 | `identity."USER_ACCOUNT"` | `user_id uuid`, `organization_id uuid`, `employee_id uuid`, `username varchar(80)`, `normalized_username varchar(80)`, `password_hash varchar(500)`, **`security_stamp uuid DEFAULT gen_random_uuid()`**, `role varchar(30)`, `branch_scope varchar(10)`, `is_active boolean`, `access_failed_count integer DEFAULT 0`, `lockout_end timestamptz NULL`, `last_login_at timestamptz NULL`, `created_at timestamptz`, `updated_at timestamptz` | **PK:** `(user_id)`<br>**AK:** `(organization_id, user_id)`<br>**FK:** `(organization_id, employee_id)` → `EMPLOYEE` | **Checks:** `role IN ('Admin','Pharmacist','Cashier')`; `branch_scope IN ('ALL','ASSIGNED')`; `branch_scope <> 'ALL' OR role = 'Admin'`<br>**Unique:** `(organization_id, normalized_username)`, `(organization_id, employee_id)`<br>**Index:** `(organization_id, role, is_active)` |
| 5 | `identity."USER_BRANCH_ACCESS"` | `organization_id uuid`, `user_id uuid`, `branch_id uuid` | **PK:** `(organization_id, user_id, branch_id)`<br>**FKs:** `(organization_id, user_id)` → `USER_ACCOUNT`; `(organization_id, branch_id)` → `BRANCH` | **Index:** `(organization_id, branch_id, user_id)` |
| 6 | `identity."USER_REFRESH_TOKEN"` | `refresh_token_id uuid`, `organization_id uuid`, `user_id uuid`, `token_hash bytea`, `token_family_id uuid`, `issued_at timestamptz`, `expires_at timestamptz`, `consumed_at timestamptz NULL`, `revoked_at timestamptz NULL`, `created_at timestamptz` | **PK:** `(refresh_token_id)`<br>**FK:** `(organization_id, user_id)` → `USER_ACCOUNT` | **Check:** `expires_at > issued_at`<br>**Unique:** `(token_hash)`<br>**Partial Indexes (Migration 2):** `IX_USER_REFRESH_TOKEN_active_user` `(organization_id, user_id, expires_at) WHERE revoked_at IS NULL`; `IX_USER_REFRESH_TOKEN_active_family` `(organization_id, token_family_id, expires_at) WHERE revoked_at IS NULL` |
| 7 | `identity."BRANCH_ENROLLMENT"` | `enrollment_id uuid`, `organization_id uuid`, `branch_id uuid`, `token_hash bytea`, `expires_at timestamptz`, `used_at timestamptz NULL`, `created_at timestamptz`, `runtime_credential_hash bytea NULL`, `runtime_credential_expires_at timestamptz NULL` | **PK:** `(enrollment_id)`<br>**FK:** `(organization_id, branch_id)` → `BRANCH` | **Unique:** `(token_hash)`; partial `(runtime_credential_hash) WHERE runtime_credential_hash IS NOT NULL`<br>**Index:** `(organization_id, branch_id, expires_at)` |
| 8 | `catalog."PRODUCT_CATEGORY"` | `category_id uuid`, `organization_id uuid`, `parent_category_id uuid NULL`, `code varchar(30)`, `name varchar(100)`, `description varchar(250) NULL`, `is_active boolean`, `created_at timestamptz`, `updated_at timestamptz` | **PK:** `(category_id)`<br>**AK:** `(organization_id, category_id)`<br>**FKs:** `(organization_id)` → `ORGANIZATION`; `(organization_id, parent_category_id)` → `PRODUCT_CATEGORY` (optional) | **Check:** `parent_category_id IS NULL OR parent_category_id <> category_id`<br>**Unique:** `(organization_id, code)`<br>**Indexes:** `(organization_id, parent_category_id, is_active)`, `(organization_id, name)` |
| 9 | `catalog."PRODUCT"` | `product_id uuid`, `organization_id uuid`, `category_id uuid`, `sku varchar(40)`, `barcode varchar(80) NULL`, `name varchar(180)`, `generic_name varchar(180) NULL`, `brand_name varchar(180) NULL`, `base_uom_code varchar(20)`, `tax_rate numeric(9,4) DEFAULT 0`, `image_url varchar(300) NULL`, `lot_tracking_required boolean`, `expiry_alert_days integer`, `is_active boolean`, `created_at timestamptz`, `updated_at timestamptz` | **PK:** `(product_id)`<br>**AK:** `(organization_id, product_id)`<br>**FK:** `(organization_id, category_id)` → `PRODUCT_CATEGORY` | **Checks:** `tax_rate >= 0 AND tax_rate <= 1`; `expiry_alert_days >= 0`<br>**Unique:** `(organization_id, sku)`; partial `(organization_id, barcode) WHERE barcode IS NOT NULL`<br>**Indexes:** `(organization_id, category_id, is_active)`, `(organization_id, name)`, `(organization_id, generic_name)`, `(organization_id, updated_at, product_id)` |
| 10 | `catalog."PRODUCT_UOM"` | `product_uom_id uuid`, `organization_id uuid`, `product_id uuid`, `uom_code varchar(20)`, `display_name varchar(50)`, `conversion_to_base numeric(18,6)`, `sale_unit_price numeric(18,4) NULL`, `is_base boolean`, `is_sellable boolean`, `is_purchasable boolean`, `is_active boolean`, `created_at timestamptz`, `updated_at timestamptz` | **PK:** `(product_uom_id)`<br>**AK:** `(organization_id, product_id, product_uom_id)`<br>**FK:** `(organization_id, product_id)` → `PRODUCT` | **Checks:** `conversion_to_base > 0`; `NOT is_base OR conversion_to_base = 1`; `NOT is_sellable OR (sale_unit_price IS NOT NULL AND sale_unit_price >= 0)`<br>**Unique:** `(organization_id, product_id, uom_code)`; partial `(organization_id, product_id) WHERE is_base = true AND is_active = true` |
| 11 | `catalog."PRODUCT_REORDER_RULE"` | `reorder_rule_id uuid`, `organization_id uuid`, `product_id uuid`, `branch_id uuid`, `reorder_point_base numeric(18,4)`, `reorder_quantity_base numeric(18,4)`, `max_quantity_base numeric(18,4) NULL`, `is_active boolean`, `created_at timestamptz`, `updated_at timestamptz` | **PK:** `(reorder_rule_id)`<br>**AK:** `(organization_id, reorder_rule_id)`<br>**FKs:** `(organization_id, product_id)` → `PRODUCT`; `(organization_id, branch_id)` → `BRANCH` | **Checks:** `reorder_point_base >= 0 AND reorder_quantity_base >= 0`; `max_quantity_base IS NULL OR max_quantity_base >= reorder_point_base`<br>**Unique:** `(organization_id, product_id, branch_id)`<br>**Index:** `(organization_id, branch_id, is_active)` |
| 12 | `inventory."INVENTORY_LOCATION"` | `location_id uuid`, `organization_id uuid`, `branch_id uuid`, `location_code varchar(30)`, `name varchar(100)`, `location_type varchar(25)`, `is_sellable boolean`, `is_active boolean`, `created_at timestamptz`, `updated_at timestamptz` | **PK:** `(location_id)`<br>**AKs:** `(organization_id, branch_id, location_id)`, `(organization_id, location_id)`<br>**FK:** `(organization_id, branch_id)` → `BRANCH` | **Checks:** `location_type IN ('SELLABLE','QUARANTINE','DAMAGED','SCRAP')`; `NOT is_sellable OR location_type = 'SELLABLE'`<br>**Unique:** `(organization_id, branch_id, location_code)`<br>**FEFO Index:** `(organization_id, branch_id, is_sellable, location_id)` |
| 13 | `inventory."INVENTORY_BATCH"` | `batch_id uuid` (UUIDv5), `organization_id uuid`, `product_id uuid`, `batch_number varchar(80)`, `manufactured_on date NULL`, `expires_on date NULL`, `quality_status varchar(25)`, `created_at timestamptz`, `updated_at timestamptz` | **PK:** `(batch_id)`<br>**AKs:** `(organization_id, product_id, batch_id)`, `(organization_id, batch_id)`<br>**FK:** `(organization_id, product_id)` → `PRODUCT` | **Checks:** `quality_status IN ('AVAILABLE','QUARANTINED','EXPIRED','RECALLED')`; `manufactured_on IS NULL OR expires_on IS NULL OR manufactured_on <= expires_on`<br>**Partial Uniques:** `(organization_id, product_id, batch_number, expires_on) WHERE expires_on IS NOT NULL`; `(organization_id, product_id, batch_number) WHERE expires_on IS NULL`<br>**Indexes:** FEFO `(organization_id, product_id, quality_status, expires_on, batch_id)`; Migration 2 `(organization_id, expires_on, batch_number) WHERE expires_on IS NOT NULL` |
| 14 | `inventory."STOCK_BALANCE"` | `organization_id uuid`, `location_id uuid`, `batch_id uuid`, `on_hand_qty_base numeric(18,4)`, `average_unit_cost numeric(18,4)`, `row_version bigint` (concurrency token), `updated_at timestamptz` | **PK:** `(organization_id, location_id, batch_id)`<br>**FKs:** `(organization_id, location_id)` → `INVENTORY_LOCATION`; `(organization_id, batch_id)` → `INVENTORY_BATCH` | **Checks:** `on_hand_qty_base >= 0`; `average_unit_cost >= 0`<br>**Indexes:** `(organization_id, batch_id, location_id)` (reconciliation); Migration 2 `(organization_id, updated_at)` |
| 15 | `inventory."INVENTORY_TXN"` | `inventory_txn_id uuid`, `organization_id uuid`, `branch_id uuid`, `transaction_no varchar(40)`, `transaction_type varchar(30)`, `status varchar(20)`, `reason_code varchar(40) NULL`, `note varchar(500) NULL`, `idempotency_key varchar(100)`, `created_by_employee_id uuid`, `reverses_inventory_txn_id uuid NULL`, `sales_order_id uuid NULL`, `sales_return_id uuid NULL`, `purchase_order_id uuid NULL`, `vendor_return_id uuid NULL`, **`supplier_invoice_no varchar(60) NULL`**, `created_at timestamptz`, `posted_at timestamptz NULL` | **PK:** `(inventory_txn_id)`<br>**AKs:** `(organization_id, inventory_txn_id, branch_id)`, `(organization_id, inventory_txn_id)`<br>**FKs:** `(organization_id, branch_id)` → `BRANCH`; `(organization_id, created_by_employee_id)` → `EMPLOYEE`; `(organization_id, reverses_inventory_txn_id)` → `INVENTORY_TXN`; `(organization_id, branch_id, sales_order_id)` → `SALES_ORDER`; `(organization_id, branch_id, sales_return_id)` → `SALES_RETURN`; `(organization_id, branch_id, purchase_order_id)` → `PURCHASE_ORDER`; `(organization_id, branch_id, vendor_return_id)` → `VENDOR_RETURN` | **Checks:** `status IN ('DRAFT','POSTED','CANCELLED')`; `transaction_type` 9-value set; `CK_INVENTORY_TXN_source_links`<br>**Unique:** `(organization_id, branch_id, transaction_no)`; `(organization_id, branch_id, transaction_type, idempotency_key)`; partial uniques on `sales_order_id` (`SALE_ISSUE`), `sales_return_id` (`SALES_RETURN_IN` / `SCRAP_OUT`), `vendor_return_id` (`VENDOR_RETURN_OUT`), `reverses_inventory_txn_id` (`status <> 'CANCELLED'`) *(explicitly NO unique index on `purchase_order_id`)*<br>**Indexes:** `(organization_id, branch_id, posted_at, inventory_txn_id)` + FK indexes |
| 16 | `inventory."INVENTORY_TXN_LINE"` | `inventory_txn_line_id uuid`, `organization_id uuid`, `inventory_txn_id uuid`, `branch_id uuid`, `product_id uuid`, `location_id uuid`, `batch_id uuid`, `product_uom_id uuid`, `entered_qty numeric(18,4)`, `conversion_snapshot numeric(18,6)`, `quantity_delta_base numeric(18,4)`, `unit_cost_base numeric(18,4)`, `sales_order_line_id uuid NULL`, `sales_return_line_id uuid NULL`, `purchase_order_line_id uuid NULL`, `vendor_return_line_id uuid NULL` | **PK:** `(inventory_txn_line_id)`<br>**FKs:** `(organization_id, inventory_txn_id, branch_id)` → `INVENTORY_TXN`; `(organization_id, branch_id, location_id)` → `INVENTORY_LOCATION`; `(organization_id, product_id, batch_id)` → `INVENTORY_BATCH`; `(organization_id, product_id, product_uom_id)` → `PRODUCT_UOM`; `(organization_id, sales_order_line_id, product_id)` → `SALES_ORDER_LINE`; `(organization_id, sales_return_line_id, branch_id, product_id, batch_id, location_id)` → `SALES_RETURN_LINE`; `(organization_id, purchase_order_line_id, product_id)` → `PURCHASE_ORDER_LINE`; `(organization_id, vendor_return_line_id, branch_id, product_id, batch_id, location_id)` → `VENDOR_RETURN_LINE` | **Checks:** `entered_qty > 0 AND conversion_snapshot > 0 AND quantity_delta_base <> 0 AND unit_cost_base >= 0`; `abs(quantity_delta_base) = round(entered_qty * conversion_snapshot, 4)`; `CK_INVENTORY_TXN_LINE_single_source_line`<br>**Indexes:** `(organization_id, branch_id, product_id, inventory_txn_id)`, `IX_INVENTORY_TXN_LINE_org_branch_loc_batch` `(organization_id, branch_id, location_id, batch_id)` + FK indexes |
| 17 | `integration."OUTBOX_EVENT_CURSOR"` | `organization_id uuid`, `last_event_sequence bigint DEFAULT 0`, `updated_at timestamptz` | **PK:** `(organization_id)`<br>**FK:** `(organization_id)` → `ORGANIZATION` | **Check:** `last_event_sequence >= 0` |
| 18 | `integration."OUTBOX_EVENT"` | `event_id uuid`, `organization_id uuid`, `branch_id uuid NULL`, `event_sequence bigint`, `event_type varchar(80)`, `schema_version varchar(20)`, `payload jsonb`, `occurred_at timestamptz`, `published_at timestamptz NULL`, `attempt_count integer DEFAULT 0`, `last_error varchar(500) NULL`, `trace_id varchar(100)` | **PK:** `(event_id)`<br>**FKs:** `(organization_id)` → `OUTBOX_EVENT_CURSOR`; `(organization_id, branch_id)` → `BRANCH` (optional) | **Check:** `attempt_count >= 0`<br>**Unique:** `(organization_id, event_sequence)`<br>**Indexes:** partial `IX_OUTBOX_EVENT_pending_org_seq` `(organization_id, event_sequence) WHERE published_at IS NULL`; `(organization_id, branch_id, event_sequence)` |
| 19 | `integration."IDEMPOTENCY_RECORD"` | `idempotency_record_id uuid`, `organization_id uuid`, `branch_id uuid NULL`, `operation_scope varchar(100)`, `idempotency_key varchar(100)`, `payload_hash char(64)`, `response_body jsonb`, `created_at timestamptz` | **PK:** `(idempotency_record_id)`<br>**FKs:** `(organization_id)` → `ORGANIZATION`; `(organization_id, branch_id)` → `BRANCH` (optional) | **Partial Uniques:** `(organization_id, branch_id, operation_scope, idempotency_key) WHERE branch_id IS NOT NULL`; `(organization_id, operation_scope, idempotency_key) WHERE branch_id IS NULL`; `IX_IDEMPOTENCY_RECORD_global_org_create` `(operation_scope, idempotency_key) WHERE operation_scope = 'identity.organization.create'` |
| 20 | `integration."AUDIT_LOG"` | `audit_log_id uuid`, `organization_id uuid`, `branch_id uuid NULL`, `actor_user_id uuid NULL`, `actor_employee_id uuid NULL`, `actor_type varchar(20)`, `action varchar(80)`, `entity_schema varchar(63)`, `entity_name varchar(100)`, `entity_id uuid`, `source_prompt_id varchar(100) NULL`, `before_data jsonb NULL`, `after_data jsonb NULL`, `trace_id varchar(100)`, `created_at timestamptz` | **PK:** `(audit_log_id)`<br>**FKs:** `(organization_id)` → `ORGANIZATION`; optional `(organization_id, branch_id)` → `BRANCH`; `(organization_id, actor_user_id)` → `USER_ACCOUNT`; `(organization_id, actor_employee_id)` → `EMPLOYEE` | **Check:** `actor_type IN ('USER','SYSTEM','AI_ASSISTED')`<br>**Indexes:** `(organization_id, created_at)`, `(organization_id, branch_id, created_at)`, `(organization_id, entity_schema, entity_name, entity_id)`, `(organization_id, actor_user_id, created_at)`, `(organization_id, actor_employee_id)` |

#### Verified PostgreSQL Immutability Triggers & Role Grants
1. **`trg_audit_log_immutable`** (`integration.prevent_audit_log_mutation()`, `BEFORE UPDATE OR DELETE FOR EACH ROW` on `integration."AUDIT_LOG"`): unconditionally rejects `UPDATE`/`DELETE`. Reinforced by `REVOKE ALL ON integration."AUDIT_LOG" FROM erp_app; GRANT SELECT, INSERT ON integration."AUDIT_LOG" TO erp_app;`.
2. **`trg_prevent_posted_inventory_txn_mutation`** (`inventory.fn_prevent_posted_inventory_txn_mutation()`, `BEFORE UPDATE OR DELETE FOR EACH ROW` on `inventory."INVENTORY_TXN"`): rejects `UPDATE` or `DELETE` whenever `OLD.status = 'POSTED'`; allows `DRAFT` mutations (`RETURN OLD` on `DELETE`, `RETURN NEW` on `UPDATE`).
3. **`trg_prevent_posted_inventory_txn_line_mutation`** (`inventory.fn_prevent_posted_inventory_txn_line_mutation()`, `BEFORE INSERT OR UPDATE OR DELETE FOR EACH ROW` on `inventory."INVENTORY_TXN_LINE"`): checks parent `inventory."INVENTORY_TXN".status`; rejects `INSERT`, `UPDATE`, or `DELETE` if `parent_status = 'POSTED'`. *(Services therefore persist `DRAFT` header + lines via `SaveChangesAsync`, then transition to `POSTED` and commit within the same transaction.)*
4. **Least-Privilege `erp_app` Grants (`DatabaseRoleSecuritySql.GenerateAppRoleGrantsSql()`):** `USAGE` on all 4 schemas; `SELECT, INSERT, UPDATE, DELETE` on all `identity`, `catalog`, `inventory` tables and on `integration."OUTBOX_EVENT_CURSOR"`, `"OUTBOX_EVENT"`, `"IDEMPOTENCY_RECORD"`; `SELECT, INSERT` ONLY on `integration."AUDIT_LOG"`.

<a id="54-product-reorder-rule-specification"></a>
### 5.4 Product Reorder Rule Specification

`catalog."PRODUCT_REORDER_RULE"` stores an optional per-branch replenishment threshold (`reorder_point_base >= 0`, `reorder_quantity_base >= 0`, optional `max_quantity_base >= reorder_point_base`, `is_active`). Upserts (`ReorderRuleService` and `CanonicalCatalogService`) verify branch/product existence and `CanAccessBranch(branchId)`, acquire a lock via `IProductReorderRuleRepository.AcquireUpsertLockAsync(orgId, branchId, productId)` before reading/upserting, emit `catalog.reorderrule.created`/`updated` outbox events, and log audit records. It never modifies stock or creates purchase orders automatically.

<a id="55-stage-1-business-rules-invariants"></a>
### 5.5 Stage 1 Business Rules, Invariants & Cross-Module Contracts

#### Protected Stage 1 Cross-Module Contracts (`Application/Common/Interfaces/CrossModule/`)
- **`IBranchDefaultLocationSeeder.SeedDefaultLocationsAsync(organizationId, branchId, ct)`** (`BranchDefaultLocationSeeder`): invoked atomically inside `OrganizationProvisioningService` and `BranchService.CreateAsync` to idempotently seed `MAIN-SELLABLE` (`SELLABLE`, `is_sellable = true`), `MAIN-QUARANTINE` (`QUARANTINE`, `is_sellable = false`), and `MAIN-SCRAP` (`SCRAP`, `is_sellable = false`).
- **`INonLotBatchInitializer.EnsureNonLotBatchExistsAsync(organizationId, productId, ct)`** (`NonLotBatchInitializer`, also implementing legacy `INonLotBatchInitializer2.EnsureNonLotBatchCreatedAsync`): invoked inside `ProductService` and `CanonicalCatalogService` whenever a product is created with `lot_tracking_required = false` or toggled `true → false`. *(New Stage 2/3 code must inject only `INonLotBatchInitializer`, ignoring `*2`.)*
- **`IProductInventoryUsageChecker`** (`HasAnyStockOrPostedHistoryForProductAsync`, `HasAnyStockOrDocumentReferenceForUomAsync`, implemented by `ProductInventoryUsageChecker`, which also implements legacy `IProductInventoryUsageChecker2.HasInventoryUsageAsync`): returns `true` if any `STOCK_BALANCE` has `on_hand_qty_base > 0` OR any `POSTED` `INVENTORY_TXN_LINE` references the product (and UOM when specified). Fail-closed `TemporaryProductInventoryUsageChecker` (`TryAddScoped`) is overridden by `Infrastructure/DependencyInjection.cs`. *(New Stage 2/3 code must inject only `IProductInventoryUsageChecker`.)*

#### Live Domain & Application Invariants
1. **Anonymous Discovery vs. Tenant-Bound Transactions (`A-04`):** `AuthService` (`login`, `refresh`), `BranchService.RedeemEnrollmentAsync`, and `OrganizationProvisioningService` run a short read-only discovery transaction under `ITenantContext.AllowSystemBypass()`, roll back, call `ITenantContext.SetTenant(orgId)` (which clears bypass), and then execute the tenant-bound transaction under `FORCE RLS`.
2. **Identity, Lockout, Refresh Rotation & Security Stamp:**
   - Passwords require minimum length `12` (`[MinLength(12)]`), hashed with ASP.NET Core `PasswordHasher<UserAccount>`.
   - `5` failed logins lock the account for **`5` minutes** (`LockoutDuration = TimeSpan.FromMinutes(5)`), returning `403 FORBIDDEN` with `Retry-After` HTTP header and `error.details[]` (`lockout_end`, `retry_after_seconds`). (`AccessFailedCount` resets only on successful login or password reset.)
   - `POST /api/v1/auth/change-password` (`Cloud`-only, `[Authorize]`, `[AllowHeaderIdempotencyKey]`) lets any authenticated user change their own password (requiring `current_password` and `new_password >= 12` distinct from current), rotating `SecurityStamp` and revoking all refresh tokens.
   - `EmployeeService.CreateAsync` rejects future `hired_on > orgBusinessDate` (`422 VALIDATION_ERROR`). `EmployeeService.UpdateAsync` supports home-branch transfer (`branch_id`), updating `USER_BRANCH_ACCESS` while preserving extra assigned branches and revoking sessions; setting `is_active = false` automatically deactivates the linked `UserAccount` (reactivating an employee does **not** auto-reactivate the user account).
   - `UserService.CreateAsync` (`ASSIGNED`) enforces that `branch_ids` includes the employee's home `branch_id`.
   - Refresh tokens are 32 random bytes (Base64Url), stored as 32-byte SHA-256 hashes, valid for **`30` days**, rotated on each refresh inside the same `token_family_id`. Reusing an already-consumed token revokes the entire token family and commits the revocation before returning `401 UNAUTHORIZED`.
   - `UserAccount.SecurityStamp` rotates on password reset, session revocation, deactivation/reactivation, and role/scope/branch changes; `UserSecurityStampValidator` caches `(IsActive, SecurityStamp)` for `30s` and immediately evicts on mutation so revoked access tokens fail `401 UNAUTHORIZED` immediately.
   - `UserManagementAuthorizer` enforces hierarchical RBAC: `OrgAdmin` (`Admin` + `ALL`) manages all users except self-changing own `role`/`branch_scope`/`is_active`; `Assigned Admin` (`Admin` + `ASSIGNED`) cannot create/manage `Admin`/`ALL` users, must pass an explicit authorized `branch_id` on list, and can only manage users whose branches are a subset of caller's `AuthorizedBranchIds`.
   - Branch enrollment tokens expire in **`15` minutes** (single-use, SHA-256 hashed); redeeming yields a 32-byte random `runtime_credential` with **`24`-hour** `credential_expiry` and real `initial_sync_cursor` from `OUTBOX_EVENT_CURSOR`.
3. **Catalog & Multi-UOM Rules:**
   - `tax_rate` must be in `[0.0, 1.0]`; `expiry_alert_days >= 0`; org-wide unique `sku` and non-null `barcode`.
   - Every product has **exactly one** active base UOM (`is_base = true`, `conversion_to_base = 1`, `uom_code == product.base_uom_code`).
   - Sellable UOMs require `sale_unit_price >= 0`; setting `is_sellable = false` while omitting `sale_unit_price` on `PATCH` clears `sale_unit_price` to `null`.
   - Changing `lot_tracking_required`, `base_uom_code`, or a UOM's `conversion_to_base` is blocked (`409 CONFLICT`) once stock or posted ledger history exists. `ChangeBaseUom` requires an existing active target UOM with `conversion_to_base == 1m` (`A-08`) and executes a two-phase `BeginBaseUomChange` → `SaveChangesAsync` → `ChangeBaseUom` swap to satisfy the partial unique index.
4. **Deterministic UUIDv5 Batches & `NON-LOT` Handling (`DeterministicBatchIdGenerator`):**
   - RFC 4122 DNS namespace `6ba7b810-9dad-11d1-80b4-00c04fd430c8`, SHA-1 UUIDv5 over exact canonical UTF-8 JSON:
     `{"organization_id":"{orgId:d}","product_id":"{productId:d}","batch_number":<exactJson>,"expires_on":"yyyy-MM-dd"|null}`
     (`batch_number` is never trimmed or case-folded; `UnsafeRelaxedJsonEscaping`).
   - Lot-tracked products (`lot_tracking_required = true`) reject blank/`"NON-LOT"` batch numbers and require `expires_on`. Non-lot products (`false`) enforce `NON-LOT` with `expires_on = null`, `manufactured_on = null`.
5. **Inventory Ledger, Multi-UOM Normalization, WAC & Concurrency (`InventoryAdjustmentService`):**
   - BranchLocal-only (`Cloud` → `404 NOT_FOUND`); allowed roles: **`Admin` and `Pharmacist`** (including `OPENING_BALANCE`; `Cashier` → `403 FORBIDDEN`).
   - Supported Stage 1 adjustment types: `OPENING_BALANCE`, `ADJUSTMENT_IN`, `ADJUSTMENT_OUT`, `REVERSAL`.
   - Every ledger line is normalized to the product's active base UOM: `quantityBase = Round(enteredQty * conversionFactor, 4, AwayFromZero)`, `unitCostBase = Round(unitCostEntered / conversionFactor, 4, AwayFromZero)`, persisted with `product_uom_id = baseProductUomId`, `entered_qty = quantityBase`, `conversion_snapshot = 1`. *(Optional `IProductUomRepository? = null` fallback uses `1m` for isolated unit tests.)*
   - `OPENING_BALANCE` requires zero current balance, zero prior ledger history for `(location_id, batch_id)`, and no duplicate `(location_id, batch_id)` lines in the request (`409 INVALID_STATE_TRANSITION`).
   - Incoming lines update location-and-batch weighted-average cost (`StockBalance.ApplyIncomingStock`, rounded to 4 decimals `AwayFromZero`) and increment `row_version`. Outgoing lines check `on_hand_qty_base >= qty` (`409 OUT_OF_STOCK`), leave `average_unit_cost` unchanged, and increment `row_version`.
   - `REVERSAL` targets an existing same-branch `POSTED` non-reversal transaction not yet reversed (`409 INVALID_STATE_TRANSITION`), omits request `lines`, negates original lines using original cost snapshots for inbound legs and current balance cost for outbound legs, and links `reverses_inventory_txn_id`.
   - All lines are sorted deterministically by `(LocationId, BatchId)` and locked in one set-based batch (`INSERT ... ON CONFLICT DO NOTHING` + `SELECT ... ORDER BY location_id, batch_id FOR UPDATE OF sb`), with up to `3` automatic retries on `DbUpdateConcurrencyException` or PostgreSQL `40001`/`40P01`.
6. **Timezone Expiry Eligibility (`InventoryQueryService` & `CanonicalInventoryService`):**
   - Business date is derived from `Organization.TimeZoneId` via `IDateTimeProvider.GetOrganizationBusinessDate` (falling back to `"UTC"` if missing).
   - `available_qty_base = on_hand_qty_base` only when `location.is_sellable && location.is_active && batch.quality_status == AVAILABLE && (batch.expires_on == null || batch.expires_on > businessDate)`; otherwise `0`. *(Expiring on or before the business date is ineligible.)*
7. **Live Implementation Notes (Verified As-Built Nuances):**
   - `InventoryLocationService.UpdateAsync` allows `is_active = false` without checking existing stock balances or default-location status (tracked as a hardening item in §12.1).
   - `InventoryQueryService.GetProductSummaryAsync` rounds `weighted_average_unit_cost_base` with `Math.Round(..., 4)` (default `ToEven`), whereas `StockBalance.ApplyIncomingStock` and `CanonicalInventoryService` use `MidpointRounding.AwayFromZero`.

<a id="56-stage-1-api-requestresponse-dto-contracts"></a>
### 5.6 Stage 1 API Request/Response DTO Contracts

All JSON properties serialize via global `JsonNamingPolicy.SnakeCaseLower`, string-only enums (`allowIntegerValues: false`), native JSON numbers for decimals (`D-01`), and explicit `null` values (`JsonIgnoreCondition.Never`).

| DTO Pair / Resource | Exact Wire Fields (`snake_case`) & Key Live Notes |
| --- | --- |
| **`LoginRequest` → `LoginResponse`** | Req: `organization_code`, `username`, `password` *(no `idempotency_key`)*.<br>Res: `access_token`, `access_token_expires_at`, `refresh_token`, `user` (`CurrentUserDto`), `token_type` (`"Bearer"`), `issuer`, `audience`, `key_id`. |
| **`CurrentUserDto`** (`GET /auth/me`) | `user_id`, `employee_id`, `organization_id`, `username`, `role`, `branch_scope`, `branch_ids[]`, `scopes[]`, `runtime_mode` (`"Cloud"` \| `"BranchLocal"`). |
| **`RefreshTokenRequest` / `LogoutRequest`** | `refresh_token` (`POST /auth/refresh` → `LoginResponse`; `POST /auth/logout` → `204 No Content`). |
| **`CreateOrganizationRequest` → `OrganizationDto`** | Req: `organization_code`, `name`, `base_currency` (`"EGP"`), `time_zone_id` (`"Africa/Cairo"`), `address` (`AddressDto`), `initial_branch` (`CreateBranchRequest`), `initial_employee` (`CreateEmployeeRequest`), `initial_admin` (`CreateUserRequest`), `idempotency_key?`.<br>Res: `organization_id`, `organization_code`, `name`, `base_currency`, `time_zone_id`, `initial_branch_id`, `initial_employee_id`, `initial_admin_user_id`, `enrollment_setup_state` (`"PENDING"`). |
| **`AddressDto`** | `line1`, `line2?`, `city`, `region?`, `postal_code?`, `country_code` (2 chars). |
| **`Create/UpdateBranchRequest` → `BranchDto`** | Req: `branch_code`, `name`, `address`, `is_active?`, `idempotency_key?`.<br>Res: `branch_id`, `organization_id`, `branch_code`, `name`, `address`, `is_active`, `created_at`, `updated_at`. |
| **Enrollment DTOs** | `EnrollmentTokenResponse`: `token`, `expires_at`.<br>`RedeemBranchEnrollmentRequest`: `token` → `RedeemBranchEnrollmentResponse`: `organization_id`, `branch_id`, `runtime_credential`, `initial_sync_cursor` (`int64`), `credential_expiry`. |
| **`Create/UpdateEmployeeRequest` → `EmployeeDto`** | Req: `branch_id`, `employee_no`, `full_name`, `email?`, `phone?`, `job_title`, `address`, `hired_on`, `is_active?`, `idempotency_key?`.<br>Res: `employee_id`, `organization_id`, `branch_id`, `employee_no`, `full_name`, `email`, `phone`, `job_title`, `address`, `hired_on`, `is_active`, `created_at`, `updated_at`. |
| **`Create/UpdateUserRequest`, `ResetPasswordRequest` → `UserDto`** | Req: `employee_id`, `username`, `password` (`>=12`), `role`, `branch_scope`, `branch_ids[]`, `is_active?`, `idempotency_key?`; `ResetPasswordRequest`: `new_password` (`>=12`), `idempotency_key?`.<br>Res: `user_id`, `employee_id`, `organization_id`, `username`, `role`, `branch_scope`, `is_active`, `branch_ids[]`, `last_login_at`, `lockout_end`, `access_failed_count`. |
| **`Create/UpdateProductCategoryRequest` → `ProductCategoryDto`** | Req: `parent_category_id?`, `code`, `name`, `description?`, `is_active?`, `idempotency_key?`.<br>Res: `category_id`, `organization_id`, `parent_category_id`, `code`, `name`, `description`, `is_active`, `created_at`, `updated_at`. |
| **`Create/UpdateProductRequest` → `ProductDto`** | Req: `category_id`, `sku`, `barcode?`, `name`, `generic_name?`, `brand_name?`, `base_uom_code`, `tax_rate`, `image_url?`, `lot_tracking_required`, `expiry_alert_days`, `uoms[]` (`CreateProductUomItemRequest`), `is_active?`, `idempotency_key?`.<br>Res: all fields + `product_id`, `organization_id`, `uoms[]` (`ProductUomDto`), `created_at`, `updated_at`. |
| **`Create/UpdateProductUomRequest` → `ProductUomDto`** | Req: `uom_code`, `display_name`, `conversion_to_base`, `sale_unit_price?`, `is_base`, `is_sellable`, `is_purchasable`, `is_active?`, `idempotency_key?`.<br>Res: `product_uom_id`, `product_id`, `uom_code`, `display_name`, `conversion_to_base`, `sale_unit_price`, `is_base`, `is_sellable`, `is_purchasable`, `is_active`, `updated_at`. |
| **`UpsertReorderRuleRequest` → `ReorderRuleDto`** | Req: `reorder_point_base`, `reorder_quantity_base`, `max_quantity_base?`, `is_active`, `idempotency_key?`.<br>Res: `reorder_rule_id`, `organization_id`, `branch_id`, `product_id`, `reorder_point_base`, `reorder_quantity_base`, `max_quantity_base`, `is_active`, `updated_at`. |
| **`Create/UpdateInventoryLocationRequest` → `InventoryLocationDto`** | Req: `branch_id`, `location_code`, `name`, `location_type`, `is_sellable`, `is_active?`, `idempotency_key?`.<br>Res: `location_id`, `organization_id`, `branch_id`, `location_code`, `name`, `location_type`, `is_sellable`, `is_active`, `updated_at`. |
| **`InventoryBatchDto`** | `batch_id`, `organization_id`, `product_id`, `batch_number`, `manufactured_on`, `expires_on`, `quality_status`, `updated_at`. |
| **`StockBalanceDto` & `InventorySummaryDto`** | `StockBalanceDto`: `organization_id`, `branch_id`, `product_id`, `product_sku`, `product_name`, `base_uom_code`, `location_id`, `location_code`, `location_type`, `is_location_sellable`, `batch_id`, `batch_number`, `manufactured_on`, `expires_on`, `quality_status`, `on_hand_qty_base`, `available_qty_base`, `average_unit_cost`, `updated_at`, `row_version`.<br>`InventorySummaryDto`: `organization_id`, `branch_id`, `product_id`, `base_uom_code`, `total_on_hand_qty_base`, `total_available_qty_base`, `weighted_average_unit_cost_base`, `locations_and_lots[]`. |
| **`CreateInventoryAdjustmentRequest` → `InventoryTxnDto`** | Req: `branch_id`, `transaction_type`, `reason_code?`, `note?`, `reverses_inventory_txn_id?`, `lines?[]` (`product_id`, `product_uom_id`, `location_id`, `batch_number?`, `manufactured_on?`, `expires_on?`, `entered_qty`, `unit_cost_entered?`), `idempotency_key?`.<br>Res: `inventory_txn_id`, `organization_id`, `branch_id`, `transaction_no`, `transaction_type`, `status`, `reason_code`, `note`, `idempotency_key`, `created_by_employee_id`, `reverses_inventory_txn_id`, `posted_at`, `lines[]` (`inventory_txn_line_id`, `product_id`, `location_id`, `batch_id`, `batch_number`, `product_uom_id`, `entered_qty`, `conversion_snapshot`, `quantity_delta_base`, `unit_cost_base`). |
| **`PagedResult<T>` & `ApiErrorEnvelopeDto`** | `PagedResult<T>`: `items[]`, `page`, `page_size`, `total_count`, `next_cursor`.<br>`ApiErrorEnvelopeDto`: `{ "error": { "code", "message", "details": [{ "field", "issue" }], "trace_id" } }`. |

<a id="57-stage-1-canonical-integration-contract"></a>
### 5.7 Stage 1 Canonical Integration Contract

Verified directly against `CanonicalCapabilitiesController`, `CanonicalCatalogController`, `CanonicalInventoryController`, and `contracts/schemas/canonical-capabilities.schema.json`:
- **`GET /api/v1/canonical/capabilities`** (`[AllowAnonymous]`, Cloud & BranchLocal): returns `CanonicalCapabilitiesDto` (`stage: 2`, `runtime_mode`, `supported_reads`, `supported_writes`).
- **`GET /api/v1/canonical/products`** (`CanonicalRead`: `Admin,Pharmacist,CanonicalReader`, Cloud only): query `updated_since?`, `cursor?` (unified `CanonicalOutboxCursor`), `limit` (default `50`, clamped `1..1000`); returns `PagedResult<CanonicalProductDto>`.
- **`GET /api/v1/canonical/inventory`** (`CanonicalRead`: `Admin,Pharmacist,CanonicalReader`, Cloud only): query `organization_id?` (if supplied and `!= tenantOrgId` → **`403 FORBIDDEN`**), `branch_id` (required; verifies branch exists `404` then `CanAccessBranch` `403 FORBIDDEN_BRANCH`), `product_id?`, `updated_since?`, `cursor?` (unified `CanonicalOutboxCursor`), `limit` (default `100`, clamped `1..1000`); returns `PagedResult<CanonicalInventoryItemDto>`. **`reserved_quantity` is intentionally omitted.**
- **`POST /api/v1/canonical/configuration/products`** (`Admin,Pharmacist`, Cloud only, `[AllowHeaderIdempotencyKey]`): `CanonicalProductConfigurationRequest` → `CanonicalWriteResultDto` (`status: "succeeded"`). Returns `201 Created` + `Location` for `CreateProduct`/`AddUom`, `200 OK` otherwise. Records `AuditActorType.AI_ASSISTED` + `source_prompt_id`.
- **`PUT /api/v1/canonical/configuration/reorder-rules`** (`Admin,Pharmacist`, Cloud only, `[AllowHeaderIdempotencyKey]`): `CanonicalReorderRuleConfigurationRequest` → `200 OK` `CanonicalWriteResultDto` (`status: "succeeded"`). Records `AuditActorType.AI_ASSISTED` + `source_prompt_id`.

<a id="58-stage-1-api-endpoints"></a>
### 5.8 Stage 1 Core API Endpoints (48 Baseline Operations)

Verified 100% against the live controllers, `JwksEndpointMiddleware`, `RuntimeModeGuardMiddleware`, and `contracts/openapi.v1.json` (**48 baseline operations** across 35 path templates; see §6.7 for the **28 Stage 2 operations** totaling **76 live HTTP operations**):

*(Idempotency legend: **H/B** = `[AllowHeaderIdempotencyKey]` accepts HTTP header `Idempotency-Key` or JSON body `idempotency_key`, header takes precedence; **Header** = required HTTP header only, no body; **No** = exempt. Runtime legend: **Both** = Cloud & BranchLocal; **Cloud** = Cloud only [`404` on BranchLocal]; **BranchLocal** = BranchLocal only [`404` on Cloud].)*

| # | Verb & Exact Route | Auth / Policy | Idemp. | Runtime | Query Params (`snake_case`) | Request → Success Response | Declared Status Codes |
| :-: | --- | --- | :-: | :-: | --- | --- | --- |
| 1 | `GET /.well-known/jwks.json` | Public (`IStartupFilter`) | No | Both | — | — → `JwksDocument` (`200`, `application/jwk-set+json`) | `200` |
| 2 | `POST /api/v1/auth/login` | `[AllowAnonymous]` | No | Both | — | `LoginRequest` → `LoginResponse` (`200`) | `200, 400, 401, 403, 422` |
| 3 | `POST /api/v1/auth/refresh` | `[AllowAnonymous]` | No | Both | — | `RefreshTokenRequest` → `LoginResponse` (`200`) | `200, 400, 401, 403, 422` |
| 4 | `POST /api/v1/auth/logout` | `[Authorize]` | No | Both | — | `LogoutRequest` → `204 No Content` | `204, 400, 401, 422` |
| 5 | `GET /api/v1/auth/me` | `[Authorize]` | No | Both | — | — → `CurrentUserDto` (`200`) | `200, 401` |
| 6 | `POST /api/v1/organizations` | `PlatformProvisionerOnly` | H/B | Cloud | — | `CreateOrganizationRequest` → `OrganizationDto` (`201` + `Location`) | `201, 400, 401, 403, 404, 409, 422` |
| 7 | `GET /api/v1/branches` | `[Authorize]` | No | Both | `include_inactive=false`, `search?`, `page=1`, `page_size=25` | — → `PagedResult<BranchDto>` (`200`) | `200, 401, 422` |
| 8 | `POST /api/v1/branches` | `OrgAdminOnly` | H/B | Cloud | — | `CreateBranchRequest` → `BranchDto` (`201` + `Location`) | `201, 400, 401, 403, 404, 409, 422` |
| 9 | `GET /api/v1/branches/{id:guid}` | `[Authorize]` | No | Both | — | — → `BranchDto` (`200`) | `200, 401, 403, 404` |
| 10 | `PATCH /api/v1/branches/{id:guid}` | `AdminOnly` | H/B | Cloud | — | `UpdateBranchRequest` → `BranchDto` (`200`) | `200, 400, 401, 403, 404, 409, 422` |
| 11 | `POST /api/v1/branches/{branchId:guid}/enrollment-tokens` | `AdminOnly` | Header | Cloud | — | — → `EnrollmentTokenResponse` (`201` + `Location`) | `201, 400, 401, 403, 404, 409, 422` |
| 12 | `POST /api/v1/branch-enrollment` | `[AllowAnonymous]` | No | Cloud | — | `RedeemBranchEnrollmentRequest` → `RedeemBranchEnrollmentResponse` (`200`) | `200, 400, 401, 404, 422` |
| 13 | `GET /api/v1/employees` | `AdminOnly` | No | Both | `branch_id?`, `include_inactive=false`, `search?`, `page=1`, `page_size=25` | — → `PagedResult<EmployeeDto>` (`200`) | `200, 401, 403, 422` |
| 14 | `POST /api/v1/employees` | `AdminOnly` | H/B | Cloud | — | `CreateEmployeeRequest` → `EmployeeDto` (`201` + `Location`) | `201, 400, 401, 403, 404, 409, 422` |
| 15 | `GET /api/v1/employees/{id:guid}` | `AdminOnly` | No | Both | — | — → `EmployeeDto` (`200`) | `200, 401, 403, 404` |
| 16 | `PATCH /api/v1/employees/{id:guid}` | `AdminOnly` | H/B | Cloud | — | `UpdateEmployeeRequest` → `EmployeeDto` (`200`) | `200, 400, 401, 403, 404, 409, 422` |
| 17 | `GET /api/v1/users` | `AdminOnly` | No | Both | `branch_id?`, `role?`, `include_inactive=false`, `page=1`, `page_size=25` | — → `PagedResult<UserDto>` (`200`) | `200, 401, 403, 422` |
| 18 | `POST /api/v1/users` | `AdminOnly` | H/B | Cloud | — | `CreateUserRequest` → `UserDto` (`201` + `Location`) | `201, 400, 401, 403, 404, 409, 422` |
| 19 | `GET /api/v1/users/{id:guid}` | `AdminOnly` | No | Both | — | — → `UserDto` (`200`) | `200, 401, 403, 404` |
| 20 | `PATCH /api/v1/users/{id:guid}` | `AdminOnly` | H/B | Cloud | — | `UpdateUserRequest` → `UserDto` (`200`) | `200, 400, 401, 403, 404, 409, 422` |
| 21 | `POST /api/v1/users/{id:guid}/password-reset` | `AdminOnly` | H/B | Cloud | — | `ResetPasswordRequest` → `204 No Content` | `204, 400, 401, 403, 404, 409, 422` |
| 22 | `POST /api/v1/users/{id:guid}/revoke-sessions` | `AdminOnly` | Header | Cloud | — | — → `204 No Content` | `204, 400, 401, 403, 404, 409, 422` |
| 23 | `GET /api/v1/product-categories` | `Admin,Pharmacist,Cashier` | No | Both | `parent_category_id?`, `include_inactive=false`, `search?`, `page=1`, `page_size=25` | — → `PagedResult<ProductCategoryDto>` (`200`) | `200, 401, 403, 422` |
| 24 | `POST /api/v1/product-categories` | `Admin,Pharmacist` | H/B | Cloud | — | `CreateProductCategoryRequest` → `ProductCategoryDto` (`201` + `Location`) | `201, 400, 401, 403, 404, 409, 422` |
| 25 | `GET /api/v1/product-categories/{id:guid}` | `Admin,Pharmacist,Cashier` | No | Both | — | — → `ProductCategoryDto` (`200`) | `200, 401, 403, 404` |
| 26 | `PATCH /api/v1/product-categories/{id:guid}` | `Admin,Pharmacist` | H/B | Cloud | — | `UpdateProductCategoryRequest` → `ProductCategoryDto` (`200`) | `200, 400, 401, 403, 404, 409, 422` |
| 27 | `GET /api/v1/products` | `Admin,Pharmacist,Cashier` | No | Both | `category_id?`, `include_inactive=false`, `search?`, `page=1`, `page_size=25` | — → `PagedResult<ProductDto>` (`200`) | `200, 401, 403, 422` |
| 28 | `POST /api/v1/products` | `Admin,Pharmacist` | H/B | Cloud | — | `CreateProductRequest` → `ProductDto` (`201` + `Location`) | `201, 400, 401, 403, 404, 409, 422` |
| 29 | `GET /api/v1/products/{id:guid}` | `Admin,Pharmacist,Cashier` | No | Both | — | — → `ProductDto` (`200`) | `200, 401, 403, 404` |
| 30 | `PATCH /api/v1/products/{id:guid}` | `Admin,Pharmacist` | H/B | Cloud | — | `UpdateProductRequest` → `ProductDto` (`200`) | `200, 400, 401, 403, 404, 409, 422` |
| 31 | `GET /api/v1/products/{id:guid}/uoms` | `Admin,Pharmacist,Cashier` | No | Both | `include_inactive=false` | — → `IReadOnlyList<ProductUomDto>` (`200`) | `200, 401, 403, 404` |
| 32 | `POST /api/v1/products/{id:guid}/uoms` | `Admin,Pharmacist` | H/B | Cloud | — | `CreateProductUomRequest` → `ProductUomDto` (`201` + `Location`) | `201, 400, 401, 403, 404, 409, 422` |
| 33 | `PATCH /api/v1/products/{id:guid}/uoms/{uomId:guid}` | `Admin,Pharmacist` | H/B | Cloud | — | `UpdateProductUomRequest` → `ProductUomDto` (`200`) | `200, 400, 401, 403, 404, 409, 422` |
| 34 | `GET /api/v1/branches/{branchId:guid}/products/{productId:guid}/reorder-rule` | `Admin,Pharmacist,Cashier` | No | Both | — | — → `ReorderRuleDto` (`200`) | `200, 401, 403, 404` |
| 35 | `PUT /api/v1/branches/{branchId:guid}/products/{productId:guid}/reorder-rule` | `Admin,Pharmacist` | H/B | Cloud | — | `UpsertReorderRuleRequest` → `ReorderRuleDto` (`200`) | `200, 400, 401, 403, 404, 409, 422` |
| 36 | `GET /api/v1/inventory/locations` | `Admin,Pharmacist,Cashier` | No | Both | `branch_id` (req), `is_sellable?`, `include_inactive=false`, `page=1`, `page_size=25` | — → `PagedResult<InventoryLocationDto>` (`200`) | `200, 401, 403, 422` |
| 37 | `POST /api/v1/inventory/locations` | `Admin,Pharmacist` | H/B | **Cloud** | — | `CreateInventoryLocationRequest` → `InventoryLocationDto` (`201` + `Location`) | `201, 400, 401, 403, 409, 422` |
| 38 | `PATCH /api/v1/inventory/locations/{id:guid}` | `Admin,Pharmacist` | H/B | **Cloud** | — | `UpdateInventoryLocationRequest` → `InventoryLocationDto` (`200`) | `200, 400, 401, 403, 404, 409, 422` |
| 39 | `GET /api/v1/inventory/batches` | `Admin,Pharmacist,Cashier` | No | Both | `product_id?`, `status?`, `expiring_before?`, `search?`, `page=1`, `page_size=25` | — → `PagedResult<InventoryBatchDto>` (`200`) | `200, 401, 403, 422` |
| 40 | `GET /api/v1/inventory/balances` | `Admin,Pharmacist,Cashier` | No | Both | `branch_id` (req), `product_id?`, `location_id?`, `batch_id?`, `search?`, `stock_status?`, `page=1`, `page_size=25` | — → `PagedResult<StockBalanceDto>` (`200`) | `200, 401, 403, 422` |
| 41 | `GET /api/v1/inventory/summary` | `Admin,Pharmacist,Cashier` | No | Both | `branch_id` (req), `product_id` (req) | — → `InventorySummaryDto` (`200`) | `200, 401, 403, 422` |
| 42 | `GET /api/v1/inventory/transactions` | `Admin,Pharmacist` | No | Both | `branch_id` (req), `type?`, `product_id?`, `from_date?`, `to_date?`, `page=1`, `page_size=25` | — → `PagedResult<InventoryTxnDto>` (`200`) | `200, 401, 403, 422` |
| 43 | `POST /api/v1/inventory/adjustments` | `Admin,Pharmacist` | H/B | **BranchLocal** | — | `CreateInventoryAdjustmentRequest` → `InventoryTxnDto` (`201` + `Location`) | `201, 400, 401, 403, 404, 409, 422` |
| 44 | `GET /api/v1/canonical/capabilities` | `[AllowAnonymous]` | No | Both | — | — → `CanonicalCapabilitiesDto` (`200`) | `200` |
| 45 | `GET /api/v1/canonical/products` | `CanonicalRead` | No | Cloud | `updated_since?`, `cursor?`, `limit=50` | — → `PagedResult<CanonicalProductDto>` (`200`) | `200, 401, 403, 404, 422` |
| 46 | `POST /api/v1/canonical/configuration/products` | `Admin,Pharmacist` | H/B | Cloud | — | `CanonicalProductConfigurationRequest` → `CanonicalWriteResultDto` (`201` Create/AddUom; `200` others) | `200, 201, 400, 401, 403, 404, 409, 422` |
| 47 | `PUT /api/v1/canonical/configuration/reorder-rules` | `Admin,Pharmacist` | H/B | Cloud | — | `CanonicalReorderRuleConfigurationRequest` → `CanonicalWriteResultDto` (`200`) | `200, 400, 401, 403, 404, 409, 422` |
| 48 | `GET /api/v1/canonical/inventory` | `CanonicalRead` | No | Cloud | `organization_id?`, `branch_id` (req), `product_id?`, `updated_since?`, `cursor?`, `limit=100` | — → `PagedResult<CanonicalInventoryItemDto>` (`200`) | `200, 401, 403, 404, 422` |

*(Baseline count: 17 `H/B` + 2 `Header` = 19 idempotent baseline write endpoints; 11 `201 Created + Location` endpoints; see §6.7 for all 28 Stage 2 additions totaling 76 live operations across 20 controllers + JWKS.)*

<a id="59-stage-1-domain-functional-breakdown"></a>
### 5.9 Stage 1 Domain Functional Breakdown

| Functional Area | Verified Live Backend Modules | Status |
| --- | --- | :---: |
| **Organization, Branch & Identity Foundation** | `OrganizationProvisioningService`, `AuthService`, `BranchService`, `EmployeeService`, `UserService`, `UserManagementAuthorizer`, `JwksKeyProvider`, `JwtTokenGenerator`, `UserSecurityStampValidator`, `TenantUserStore`, `PasswordHasherService` | **Complete & Verified** |
| **Product Catalog & Unit Conversion** | `ProductCategoryService`, `ProductService`, `ProductUomService`, `ReorderRuleService`, `CanonicalCatalogService`, hand-written static validators | **Complete & Verified** |
| **Inventory Ledger & Stock Balances** | `InventoryLocationService`, `InventoryQueryService`, `InventoryAdjustmentService`, `CanonicalInventoryService`, `BranchDefaultLocationSeeder`, `NonLotBatchInitializer`, `ProductInventoryUsageChecker`, `DeterministicBatchIdGenerator`, `InventoryLedgerImmutabilitySql` | **Complete & Verified** |
| **Security, Persistence & Integration** | `PharmacyDbContext` (4 partials), 2 cumulative migrations, `UnitOfWork`, `TenantRlsConnectionInterceptor`, `RlsAndAuditProtectionSql`, `DatabaseRoleSecuritySql`, `DatabaseSecurityStartupCheck`, `IdempotencyService`, `OutboxService`, `OutboxPublisherWorker`, `AuditLogger`, `CanonicalCapabilitiesService`, `ContractsArtifactSyncTests` | **Complete & Verified** |

---
<a id="6-stage-2-specification-cashier-pos-sales-invoicing-payments-returns"></a>
## 6. Stage 2 Specification — POS Sales, Invoicing, Returns, Deferred Refunds, Sync, Dashboard & LocalNode (As-Built)

> **[Stage 2 As-Built Verification Note]**
> Stage 2 (Sales, Returns, Offline Sync, `LocalNode` Self-Enrollment, and UX Hardening Prompts A/B/C) is **implemented, verified, and passing** (`48` Stage 1 + `28` Stage 2 = **`76` live HTTP operations** across `20` controllers + JWKS; `31/31` RLS tables across `5` schemas; `6` cumulative Stage 1+2 EF migrations; `1,167+` test methods). It builds additively on Stage 1 with:
> 1. **Active Ledger Links & Triggers:** Composite FKs on `inventory."INVENTORY_TXN"` (`sales_order_id`, `sales_return_id`) and `inventory."INVENTORY_TXN_LINE"` (`sales_order_line_id`, `sales_return_line_id`), partial unique indexes, `CK_INVENTORY_TXN_source_links`, `CK_INVENTORY_TXN_LINE_single_source_line`, and `SalesImmutabilityAndSourceConstraintSql` (7 trigger functions / 10 triggers).
> 2. **Live Stage 1 Hooks Reused:** `IProductUomRepository.GetActiveBaseUomsByProductIdsAsync`, `IOrganizationRepository.GetByIdAsync`, `StockBalanceRepository.GetOrCreateForUpdateBatchAsync`, `INonLotBatchInitializer`, and `IProductInventoryUsageChecker`.
> 3. **Wave 0 & Modular DI:** `Program.cs` and `PharmacyDbContext.cs` remain untouched; Stage 2 `DbSet<T>`s live in `PharmacyDbContext.Sales.cs` and `PharmacyDbContext.Integration.cs`, and services register via `DependencyInjection.Sales.cs` / `DependencyInjection.Stage2.cs`.
> 4. **Auth, Scopes & Canonical Unification:** `IdentityScopeCatalog` grants `Pharmacist` full POS parity (`sales:write`, `return:read`, `return:write`) alongside `Cashier` and `Admin`; `CanonicalReader` service tokens support scheduled read ingestion; all 5 canonical feeds use `CanonicalOutboxCursor` + `PagedResult<T>`; `CanonicalCapabilitiesService` reports `stage: 2`.

<a id="61-stage-purpose-cashier-only-scope"></a>
### 6.1 Stage Purpose & Operational Scope

Deliver retail POS orders, immutable invoices, cash payments, sales returns (`RESTOCK`, `QUARANTINE`, `SCRAP`), deferred cash refunds, branch-local/cloud synchronization, self-enrolling `LocalNode` activation, workspace dashboard KPIs, Egyptian GS1 DataMatrix barcode resolution, and server-side inventory filtering. Each branch runs a `BranchLocal` PostgreSQL database and `.NET 10.0` API runtime. The MVP has no `CUSTOMER`, e-commerce, delivery, reservation, or `POS_TERMINAL` table. A draft order does not reserve stock.

<a id="62-database-schema-erd"></a>
### 6.2 Database Schema & ERD (Verified Live Stage 2)

All **11 Stage 2 tables** (`8` in `sales`, `3` in `integration`) and their exact EF Core composite foreign keys into Stage 1 tables, verified directly against `Configurations/Sales/*.cs`, `Configurations/Integration/Sync*.cs`, and migrations `Stage2SalesAndOfflineSync`, `Stage2GlobalAuditHardening`, and `Stage2UxHardeningAndDeferredRefund`:

```mermaid
erDiagram
    BRANCH ||--o{ SALES_ORDER : "serves (org_id, branch_id)"
    EMPLOYEE ||--o{ SALES_ORDER : "creates (org_id, employee_id)"
    SALES_ORDER ||--|{ SALES_ORDER_LINE : "contains (org_id, sales_order_id)"
    PRODUCT ||--o{ SALES_ORDER_LINE : "sold (org_id, product_id)"
    PRODUCT_UOM ||--o{ SALES_ORDER_LINE : "entered_as (org_id, product_id, product_uom_id)"

    SALES_ORDER ||--o| SALES_INVOICE : "completes_as (org_id, branch_id, sales_order_id)"
    BRANCH ||--o{ SALES_INVOICE : "issues (org_id, branch_id)"
    SALES_INVOICE ||--|{ SALES_INVOICE_LINE : "contains (org_id, invoice_id)"
    SALES_ORDER_LINE ||--o| SALES_INVOICE_LINE : "source_line (org_id, order_line_id, product_id)"
    PRODUCT_UOM ||--o{ SALES_INVOICE_LINE : "sold_uom (org_id, product_id, product_uom_id)"
    SALES_INVOICE ||--o{ SALES_PAYMENT : "paid_by (org_id, branch_id, invoice_id)"
    EMPLOYEE ||--o{ SALES_PAYMENT : "receives (org_id, received_by_employee_id)"

    SALES_INVOICE ||--o{ SALES_RETURN : "returned_against (org_id, branch_id, invoice_id)"
    EMPLOYEE ||--o{ SALES_RETURN : "receives (org_id, received_by_employee_id)"
    EMPLOYEE |o--o{ SALES_RETURN : "approves_opt (org_id, approved_by_employee_id)"
    SALES_RETURN ||--|{ SALES_RETURN_LINE : "contains (org_id, return_id, branch_id, invoice_id)"
    SALES_INVOICE_LINE ||--o{ SALES_RETURN_LINE : "orig_line (org_id, invoice_id, invoice_line_id, product_id)"
    INVENTORY_BATCH ||--o{ SALES_RETURN_LINE : "batch (org_id, product_id, batch_id)"
    INVENTORY_LOCATION ||--o{ SALES_RETURN_LINE : "dest_loc (org_id, branch_id, destination_location_id)"
    SALES_RETURN ||--o{ SALES_REFUND : "refunds (org_id, return_id, branch_id, invoice_id)"
    SALES_INVOICE ||--o{ SALES_REFUND : "settlement (org_id, branch_id, invoice_id)"
    EMPLOYEE ||--o{ SALES_REFUND : "processed_by (org_id, processed_by_employee_id)"

    SALES_ORDER ||--o| INVENTORY_TXN : "sale_issue (org_id, branch_id, sales_order_id)"
    SALES_ORDER_LINE ||--o{ INVENTORY_TXN_LINE : "sale_source (org_id, sales_order_line_id, product_id)"
    SALES_RETURN ||--o{ INVENTORY_TXN : "return_ledger (org_id, branch_id, sales_return_id)"
    SALES_RETURN_LINE ||--o{ INVENTORY_TXN_LINE : "return_source (org_id, return_line_id, branch_id, prod, batch, loc)"
    INVENTORY_TXN ||--|{ INVENTORY_TXN_LINE : "contains (org_id, txn_id, branch_id)"

    BRANCH ||--o{ SYNC_OUTBOX : "queues (org_id, branch_id)"
    BRANCH ||--o{ SYNC_INBOX : "ingests (org_id, branch_id)"
    BRANCH ||--o| SYNC_BRANCH_CURSOR : "cursor (org_id, branch_id)"

    SALES_ORDER {
        uuid sales_order_id PK
        uuid organization_id FK
        uuid branch_id FK
        uuid created_by_employee_id FK
        varchar_40 order_no UK
        varchar_20 channel
        varchar_20 order_status
        char_3 currency_code
        varchar_100 idempotency_key UK
        timestamptz created_at
        timestamptz completed_at
    }
    SALES_ORDER_LINE {
        uuid order_line_id PK
        uuid organization_id FK
        uuid sales_order_id FK
        uuid product_id FK
        uuid product_uom_id FK
        numeric_18_4 entered_qty
        numeric_18_6 conversion_snapshot
        numeric_18_4 quantity_base
        numeric_18_4 unit_price_snapshot
        numeric_18_2 discount_amount
        numeric_9_4 tax_rate_snapshot
        numeric_18_2 tax_amount_snapshot
        numeric_18_2 line_total
        timestamptz created_at
        timestamptz updated_at
    }
    SALES_INVOICE {
        uuid invoice_id PK
        uuid organization_id FK
        uuid branch_id FK
        uuid sales_order_id FK
        varchar_40 invoice_no UK
        varchar_20 status
        char_3 currency_code
        numeric_18_2 subtotal
        numeric_18_2 discount_total
        numeric_18_2 tax_total
        numeric_18_2 grand_total
        numeric_18_2 paid_amount
        numeric_18_2 refunded_amount
        varchar_30 payment_status
        timestamptz issued_at
        timestamptz created_at
        timestamptz updated_at
    }
    SALES_INVOICE_LINE {
        uuid invoice_line_id PK
        uuid organization_id FK
        uuid invoice_id FK
        uuid source_order_line_id FK
        uuid product_id FK
        uuid product_uom_id FK
        numeric_18_4 entered_qty
        numeric_18_6 conversion_snapshot
        numeric_18_4 quantity_base
        numeric_18_4 unit_price_snapshot
        numeric_18_2 discount_amount
        numeric_9_4 tax_rate_snapshot
        numeric_18_2 tax_amount
        numeric_18_2 net_amount
        numeric_18_2 line_total
        numeric_18_4 unit_cost_snapshot
    }
    SALES_PAYMENT {
        uuid payment_id PK
        uuid organization_id FK
        uuid branch_id FK
        uuid invoice_id FK
        uuid received_by_employee_id FK
        numeric_18_2 amount_due
        numeric_18_2 cash_tendered_amount
        numeric_18_2 change_amount
        varchar_20 method
        varchar_100 idempotency_key UK
        timestamptz paid_at
        varchar_500 note
    }
    SALES_RETURN {
        uuid return_id PK
        uuid organization_id FK
        uuid invoice_id FK
        uuid branch_id FK
        uuid received_by_employee_id FK
        uuid approved_by_employee_id FK
        varchar_40 return_no UK
        varchar_20 status
        varchar_40 reason_code
        numeric_18_2 refund_amount
        varchar_30 refund_status
        varchar_100 idempotency_key UK
        timestamptz received_at
    }
    SALES_RETURN_LINE {
        uuid return_line_id PK
        uuid organization_id FK
        uuid return_id FK
        uuid invoice_id FK
        uuid branch_id FK
        uuid invoice_line_id FK
        uuid product_id FK
        uuid batch_id FK
        uuid destination_location_id FK
        numeric_18_4 quantity_base
        numeric_18_2 refund_amount
        varchar_20 disposition
    }
    SALES_REFUND {
        uuid refund_id PK
        uuid organization_id FK
        uuid branch_id FK
        uuid sales_return_id FK
        uuid invoice_id FK
        uuid processed_by_employee_id FK
        numeric_18_2 amount
        varchar_20 method
        varchar_100 idempotency_key UK
        timestamptz refunded_at
    }
    SYNC_OUTBOX {
        uuid operation_id PK
        uuid organization_id FK
        uuid branch_id FK
        varchar_50 operation_type
        uuid aggregate_id
        bigint branch_sequence UK
        integer payload_version
        char_64 payload_hash
        jsonb payload
        timestamptz created_at
        timestamptz synced_at
        integer retry_count
        varchar_500 last_error
    }
    SYNC_INBOX {
        uuid operation_id PK
        uuid organization_id FK
        uuid branch_id FK
        varchar_30 processing_status
        bigint branch_sequence UK
        integer payload_version
        char_64 payload_hash
        jsonb payload
        varchar_30 result_code
        timestamptz received_at
    }
    SYNC_BRANCH_CURSOR {
        uuid organization_id PK
        uuid branch_id PK
        bigint last_issued_sequence
        bigint last_applied_sequence
        varchar_500 last_applied_cloud_cursor
    }
```

<a id="63-persisted-fields-constraints-navigation-properties"></a>
### 6.3 Persisted Fields, Constraints & Navigation Properties

All 11 Stage 2 rows contain `organization_id` and enforce `ENABLE` + `FORCE ROW LEVEL SECURITY` + `DeleteBehavior.Restrict`. Monetary totals use `numeric(18,2)`, unit prices/costs `numeric(18,4)`, tax rates `numeric(9,4)`, quantities `numeric(18,4)`, conversion snapshots `numeric(18,6)`, timestamps UTC `timestamptz`.

| Table | Verified Live Fields, Keys, Indexes & Triggers |
| --- | --- |
| `sales."SALES_ORDER"` | `sales_order_id`, `organization_id`, `branch_id`, `created_by_employee_id`, `order_no`, `channel = 'POS'`, `order_status` (`DRAFT`/`COMPLETED`/`CANCELLED`), `currency_code`, `idempotency_key`, `created_at`/`completed_at`. Unique `(organization_id, branch_id, order_no)`, `(organization_id, branch_id, idempotency_key)`; AKs `(organization_id, sales_order_id)`, `(organization_id, branch_id, sales_order_id)`. |
| `sales."SALES_ORDER_LINE"` | `order_line_id`, `organization_id`, `sales_order_id`, `product_id`, `product_uom_id`, `entered_qty`, `conversion_snapshot`, `quantity_base`, `unit_price_snapshot`, `discount_amount`, `tax_rate_snapshot`, `tax_amount_snapshot`, `line_total`, `created_at`, `updated_at`. AK `(organization_id, order_line_id, product_id)`. Editable only while `DRAFT`. |
| `sales."SALES_INVOICE"` | `invoice_id`, `organization_id`, `branch_id`, `sales_order_id`, `invoice_no`, `status` (`ISSUED`), `currency_code`, `subtotal`, `discount_total`, `tax_total`, `grand_total`, `paid_amount`, `refunded_amount`, `payment_status` (`PAID`/`PARTIALLY_REFUNDED`/`REFUNDED`), `issued_at`, `created_at`, `updated_at`. Unique `(organization_id, branch_id, invoice_no)`, `(organization_id, sales_order_id)`; AKs `(organization_id, invoice_id)`, `(organization_id, branch_id, invoice_id)`. Trigger `trg_prevent_sales_invoice_mutation` allows only settlement projection columns (`paid_amount`, `refunded_amount`, `payment_status`, `updated_at`). |
| `sales."SALES_INVOICE_LINE"` | `invoice_line_id`, `organization_id`, `invoice_id`, `source_order_line_id`, `product_id`, `product_uom_id`, `entered_qty`, `conversion_snapshot`, `quantity_base`, `unit_price_snapshot`, `discount_amount`, `tax_rate_snapshot`, `tax_amount`, `net_amount`, `line_total = net_amount + tax_amount`, `unit_cost_snapshot`. Unique `(organization_id, source_order_line_id)`; AK `(organization_id, invoice_id, invoice_line_id, product_id)`. Append-only via `trg_prevent_sales_invoice_line_mutation` + `trg_prevent_post_commit_sales_invoice_line_insert` (`xmin`) + `REVOKE UPDATE, DELETE`. |
| `sales."SALES_PAYMENT"` | `payment_id`, `organization_id`, `branch_id`, `invoice_id`, `received_by_employee_id`, `amount_due > 0`, `cash_tendered_amount >= amount_due`, `change_amount = cash_tendered_amount - amount_due`, `method = 'CASH'`, `idempotency_key`, `paid_at`, `note varchar(500) NULL`. Unique `(organization_id, branch_id, idempotency_key)`. Append-only via `trg_prevent_sales_payment_mutation` + `REVOKE UPDATE, DELETE`. |
| `sales."SALES_RETURN"` | `return_id`, `organization_id`, `invoice_id`, `branch_id`, `received_by_employee_id`, `approved_by_employee_id NULL` (`CK_SALES_RETURN_distinct_approver`), `return_no`, `status` (`DRAFT`/`POSTED`/`CANCELLED`), `reason_code`, `refund_amount`, `refund_status` (`NOT_REFUNDED`/`PARTIALLY_REFUNDED`/`REFUNDED`), `idempotency_key`, `received_at`. Unique `(organization_id, branch_id, return_no)`, `(organization_id, branch_id, idempotency_key)`; AKs `(organization_id, return_id, branch_id, invoice_id)`, `(organization_id, branch_id, return_id)`. Trigger `trg_prevent_posted_sales_return_mutation` permits strictly `NOT_REFUNDED -> REFUNDED` (`refund_amount > 0`) + column-level `GRANT UPDATE (refund_status, refund_amount)`. |
| `sales."SALES_RETURN_LINE"` | `return_line_id`, `organization_id`, `return_id`, `invoice_id`, `branch_id`, `invoice_line_id`, `product_id`, `batch_id`, `destination_location_id`, `quantity_base`, `refund_amount`, `disposition` (`RESTOCK`/`QUARANTINE`/`SCRAP`). AK `(organization_id, return_line_id, branch_id, product_id, batch_id, destination_location_id)`. Append-only once `POSTED` via `trg_prevent_posted_sales_return_line_mutation` + `trg_prevent_post_commit_sales_return_line_insert` + `REVOKE UPDATE, DELETE`. |
| `sales."SALES_REFUND"` | `refund_id`, `organization_id`, `branch_id`, `sales_return_id`, `invoice_id`, `processed_by_employee_id`, `amount > 0`, `method = 'CASH'`, `idempotency_key`, `refunded_at`. Unique `(organization_id, branch_id, idempotency_key)`; composite FKs to `SALES_RETURN` & `SALES_INVOICE`. Append-only via `trg_prevent_sales_refund_mutation` + `REVOKE UPDATE, DELETE`. |
| `inventory."INVENTORY_TXN"` & `"INVENTORY_TXN_LINE"` *(Stage 2 Live)* | Active composite FKs on `sales_order_id`, `sales_return_id`, `sales_order_line_id`, `sales_return_line_id`; partial unique indexes (`SALE_ISSUE` per order; `SALES_RETURN_IN` & `SCRAP_OUT` per return); `CK_INVENTORY_TXN_source_links`, `CK_INVENTORY_TXN_LINE_single_source_line`; deferred `trg_verify_txn_line_source_ownership` constraint trigger. |
| `integration."SYNC_OUTBOX"`, `"SYNC_INBOX"`, `"SYNC_BRANCH_CURSOR"` | Durable offline sync queues and per-branch sequence/cloud-feed cursor (see §4.2). |

<a id="64-sale-stock-cash-payment-and-return-business-rules"></a>
### 6.4 Sale, Stock, Cash Payment, Return, Deferred Refund & LocalNode Rules

- **POS Orders & Checkout:** `SalesOrder` drafts do not reserve stock. `Cashier`, `Pharmacist`, and `Admin` (`PosCashierOrAdmin`) can create, edit, cancel, and complete POS orders on `BranchLocal`. `CompleteOrderAsync` (with 3-attempt concurrency retry) locks `SALES_ORDER` (`FOR UPDATE`), allocates sellable `AVAILABLE` non-expired stock via `FefoAllocationService` (dated batches before `NON-LOT`, earliest `ExpiresOn`), deducts stock, creates `DRAFT` `SALE_ISSUE` txn, issues immutable `SalesInvoice` + `CASH` `SalesPayment`, flushes `SaveChangesAsync`, posts `SALE_ISSUE`, and records `AUDIT_LOG`, `OUTBOX_EVENT` (`sales.order.completed`), `SYNC_OUTBOX`, and `IDEMPOTENCY_RECORD`. Shortages return `409 OUT_OF_STOCK` listing all short lines.
- **Sales Returns (`RESTOCK`, `QUARANTINE`, `SCRAP`):** Returns occur on `BranchLocal` at the original invoice's branch within `14` days (`Organization.TimeZoneId`). Lines accept either `entered_uom_id` + `entered_qty` (unit mode) or `quantity_base` (legacy mode). Server allocates returned quantities back across original `SALE_ISSUE` batch/cost slices without double-counting multi-location same-batch sales. `RESTOCK` validates `batch.IsEligibleForSale(businessDate)` (`422 EXPIRY_POLICY_VIOLATION` if expired/quarantined/recalled) and routes to original sellable shelf or `MAIN-SELLABLE`; `QUARANTINE` routes to `MAIN-QUARANTINE`; `SCRAP` posts `SALES_RETURN_IN` into `MAIN-SCRAP` followed by `SCRAP_OUT` leaving zero ending balance.
- **Separation of Duties & Deferred Cash Refunds:** `approved_by_employee_id` (when provided; queryable via `GET /api/v1/sales-returns/eligible-approvers`) must be an active `Admin`/`Pharmacist` at the branch and distinct from `received_by_employee_id`. Posting with `issue_cash_refund = false` creates a `POSTED` return with `RefundStatus = NOT_REFUNDED` and `RefundAmount = 0` (`GA-001` prevents later returns from absorbing non-refunded quantities). `POST /api/v1/sales-returns/{id}/refund` (`BranchLocal`-only) locks `SALES_INVOICE` then `SALES_RETURN`, transitions `NOT_REFUNDED -> REFUNDED`, creates `SalesRefund`, updates invoice `RefundedAmount` / `PaymentStatus`, and stages `SETTLE_SALES_RETURN_REFUND` to `SYNC_OUTBOX`.
- **Self-Enrolling LocalNode & UX Hardening:** `POST /api/v1/local-node/activate` redeems a Cloud enrollment token, stores encrypted `RuntimeCredential` via `IBranchNodeStateStore`, refreshes `RuntimeModeProvider`, applies `GET /api/v1/sync/bootstrap` (hydrating master data plus full branch stock balances and sales/returns/ledger history so offline POS sales and offline returns against historical invoices work immediately on fresh or replacement terminals), and starts syncing. `POST /api/v1/local-node/reset` is `BranchLocal`-only, `AdminOnly`, enabled in **all environments including `Production`**, auto-drains up to `10` sync cycles for pending `SYNC_OUTBOX` entries, blocks with `409 CONFLICT` (`details[].field = "pending_outbox_count"`) if any unsynced operation remains, purges all local tables atomically via `integration.fn_purge_branch_local_node_data`, evicts cached user security stamps, deletes the encrypted state file, and refreshes `RuntimeModeProvider` without restart. `GET /api/v1/products/resolve-barcode` parses Egyptian GS1 DataMatrix (`]d2`/`]C1`/`]E0`/`]Q3`, AI `01`/`17`/`10`/`21`, `YYMM00` month-end expiry), `GTIN_14`, `EAN_13`, and `RAW`. `GET /api/v1/dashboard/overview` and `GET /api/v1/sales-invoices/summary` provide live KPIs; `/api/v1/inventory/balances` (`search`, `stock_status`) and `/batches` (`search`) filter server-side before pagination.

<a id="65-stage-2-api-requestresponse-dto-contracts"></a>
### 6.5 Stage 2 API Request/Response DTO Contracts

All Stage 2 DTOs follow `snake_case`, string-only enums, native JSON numbers (`D-01`), optional trailing `string? IdempotencyKey = null` + `[AllowHeaderIdempotencyKey]`, and `PagedResult<T>` (`page=1, page_size=25, 1..200`):
- **Sales & Returns:** `CreateSalesOrderRequest`, `UpdateSalesOrderLinesRequest`, `SalesOrderLineRequest`, `SalesOrderDto`, `SalesOrderSummaryDto`, `CompleteSalesOrderRequest`, `CompleteSalesOrderResultDto`, `SalesInvoiceDto`, `SalesInvoicesSummaryDto`, `CreateSalesReturnRequest`, `SalesReturnLineRequest`, `SettleSalesReturnRefundRequest`, `SalesReturnDto`, `EligibleReturnApproverDto`.
- **Sync, LocalNode, Dashboard, Auth & Barcode:** `SyncOperationBatchRequest`, `SyncBatchIngestResponse`, `RetrySyncOperationRequest`, `SyncBootstrapResponse` (including 8 branch inventory/history arrays backed by 12 `Bootstrap*` DTOs: `BootstrapInventoryBatchDto`, `BootstrapStockBalanceDto`, `BootstrapSalesOrderDto`/`BootstrapSalesOrderLineDto`, `BootstrapSalesInvoiceDto`/`BootstrapSalesInvoiceLineDto`, `BootstrapSalesPaymentDto`, `BootstrapSalesReturnDto`/`BootstrapSalesReturnLineDto`, `BootstrapSalesRefundDto`, `BootstrapInventoryTxnDto`/`BootstrapInventoryTxnLineDto`), `SyncChangesResponse`, `LocalNodeStatusDto`, `ActivateLocalNodeRequest`, `ActivateLocalNodeResponse` (including 8 additive `*_synced` counters: `inventory_batches_synced`, `stock_balances_synced`, `sales_orders_synced`, `sales_invoices_synced`, `sales_payments_synced`, `sales_returns_synced`, `sales_refunds_synced`, `inventory_txns_synced`), `LocalNodeSyncNowResponse`, `LocalNodeResetResponse` (including 2 additive fields: `synced_operations_count`, `local_data_cleared`), `DashboardOverviewDto`, `ChangePasswordRequest`, `ResolvedBarcodeDto`.

<a id="66-stage-2-canonical-integration-contract"></a>
### 6.6 Stage 2 Canonical Integration Contract

- **`GET /api/v1/canonical/sales`** (`CanonicalSaleDto`): posted cashier-sale history (`organization_id`, `invoice_id`, `order_id`, `branch_id`, `issued_at`, `currency`, totals, `paid_amount`, `refunded_amount`, `payment_status`, base-UOM lines).
- **`GET /api/v1/canonical/orders`** (`CanonicalSalesOrderDto`): non-PII POS order lifecycle.
- **`GET /api/v1/canonical/returns`** (`CanonicalSaleReturnDto`): posted sales returns/refunds with original invoice/line references, `disposition`, `refund_status`, and `refund_amount`.
- In `CanonicalOutboxCursor` sequence mode (`m: "seq"`), `sales.return.refund_settled` refreshes `paid_amount`/`refunded_amount`/`payment_status` on `/api/v1/canonical/sales` and `refund_status`/`refund_amount` on `/api/v1/canonical/returns`; because `SALES_RETURN` has no separate `updated_at` column, sequence-mode returns consumers should omit `updated_since` while tailing that feed.
- **Unified Policy & Cursor:** All 5 canonical reads (`products`, `inventory`, `sales`, `orders`, `returns`) require `CanonicalRead` (`Admin`, `Pharmacist`, or `.NET` `CanonicalReader` service token) and use `CanonicalOutboxCursor` + `PagedResult<T>`.

<a id="67-stage-2-api-endpoints-controller-conventions"></a>
### 6.7 Stage 2 API Endpoints & Controller Conventions (All 28 Stage 2 Operations)

*(Combined with the 48 Stage 1 operations in §5.8 = **76 total live HTTP operations** across **20 controllers + JWKS**.)*

| # | Verb & Exact Route | Auth / Policy | Idemp. | Runtime | Purpose |
| :-: | --- | --- | :-: | :-: | --- |
| 49 | `POST /api/v1/auth/change-password` | `[Authorize]` | H/B | **Cloud** | Self-service password change (rotates `security_stamp` & revokes refresh tokens) |
| 50 | `GET /api/v1/products/resolve-barcode` | `Admin,Pharmacist,Cashier` | No | Both | Parse GS1 DataMatrix / GTIN-14 / EAN-13 / RAW & match product/batch |
| 51 | `POST /api/v1/sales-orders` | `PosCashierOrAdmin` | H/B | **BranchLocal** | Create POS `DRAFT` order with lines (`201 Created` + `Location`) |
| 52 | `GET /api/v1/sales-orders` | `SalesReadAccess` | No | Both | List orders (`branch_id?`, `status?`, `from_date?`, `to_date?`, `page`, `page_size`) |
| 53 | `GET /api/v1/sales-orders/{id:guid}` | `SalesReadAccess` | No | Both | Order & line details |
| 54 | `PUT /api/v1/sales-orders/{id:guid}/lines` | `PosCashierOrAdmin` | H/B | **BranchLocal** | Replace draft line set (`DRAFT` only) |
| 55 | `POST /api/v1/sales-orders/{id:guid}/cancel` | `PosCashierOrAdmin` | H/B | **BranchLocal** | Cancel a `DRAFT` order |
| 56 | `POST /api/v1/sales-orders/{id:guid}/complete` | `PosCashierOrAdmin` | H/B | **BranchLocal** | Atomic invoice + `CASH` payment + FEFO `SALE_ISSUE` + audit + outbox + sync |
| 57 | `GET /api/v1/sales-invoices` | `SalesReadAccess` | No | Both | Search invoices (`branch_id?`, `invoice_no?`, `payment_status?`, dates, pagination) |
| 58 | `GET /api/v1/sales-invoices/summary` | `SalesReadAccess` | No | Both | Financial KPI aggregate summary (`SalesInvoicesSummaryDto`) |
| 59 | `GET /api/v1/sales-invoices/{id:guid}` | `SalesReadAccess` | No | Both | Invoice details, lines, payments, and refund summary |
| 60 | `GET /api/v1/sales-returns` | `SalesReadAccess` | No | Both | Search returns (`branch_id?`, `invoice_id?`, `from_date?`, `to_date?`, pagination) |
| 61 | `GET /api/v1/sales-returns/{id:guid}` | `SalesReadAccess` | No | Both | Return lines, stock movements, and refund settlement details |
| 62 | `GET /api/v1/sales-returns/eligible-approvers` | `SalesReadAccess` | No | Both | Active `Admin`/`Pharmacist` approvers at `branch_id` excluding caller |
| 63 | `POST /api/v1/sales-returns` | `SalesReturnWriteAccess` | H/B | **BranchLocal** | Post return (`RESTOCK`/`QUARANTINE`/`SCRAP`) & optional immediate/deferred refund (`201` + `Location`) |
| 64 | `POST /api/v1/sales-returns/{id:guid}/refund` | `SalesReturnWriteAccess` | H/B | **BranchLocal** | Settle deferred `CASH` refund for `POSTED` `NOT_REFUNDED` return |
| 65 | `GET /api/v1/dashboard/overview` | `Admin,Pharmacist,Cashier` | No | Both | Live sales, draft, refund, stock & expiry KPIs (`DashboardOverviewDto`) |
| 66 | `POST /api/v1/sync/operations` | `X-Branch-Enrollment-Token` | Per-op | **Cloud** | Ordered batch ingestion of branch operations |
| 67 | `POST /api/v1/sync/operations/{operationId:guid}/retry` | `SyncAdminOnly` | Head-of-line | **Cloud** | Retry immutable conflicting head operation (`Admin` + `sync:retry` + reason) |
| 68 | `GET /api/v1/sync/bootstrap` | `X-Branch-Enrollment-Token` | No | **Cloud** | Full branch bootstrap snapshot (`RepeatableRead`): master data, batches, stock balances, sales/returns/ledger history, & cursors |
| 69 | `GET /api/v1/sync/changes` | `X-Branch-Enrollment-Token` | No | **Cloud** | Outbox-cursor delta feed for enrolled branch (`limit` `1..200`) |
| 70 | `GET /api/v1/canonical/sales` | `CanonicalRead` | No | **Cloud** | Canonical read: posted sales (`CanonicalOutboxCursor`) |
| 71 | `GET /api/v1/canonical/orders` | `CanonicalRead` | No | **Cloud** | Canonical read: non-PII POS order lifecycle (`CanonicalOutboxCursor`) |
| 72 | `GET /api/v1/canonical/returns` | `CanonicalRead` | No | **Cloud** | Canonical read: posted sales returns/refunds (`CanonicalOutboxCursor`) |
| 73 | `GET /api/v1/local-node/status` | `[AllowAnonymous]` | No | **BranchLocal** | Enrollment status, branch metadata, and `pending_outbox_count` |
| 74 | `POST /api/v1/local-node/activate` | `[AllowAnonymous]` | No | **BranchLocal** | Self-enroll node with Cloud token, store encrypted credential, & pull bootstrap |
| 75 | `POST /api/v1/local-node/sync-now` | `Admin,Pharmacist` | No | **BranchLocal** | Trigger immediate push/pull sync cycle |
| 76 | `POST /api/v1/local-node/reset` | `AdminOnly` | No | **BranchLocal** | Production-safe Admin decommission: auto-drains `SYNC_OUTBOX` (up to 10 cycles), blocks `409` if unsynced remain, purges local DB via SQL guard function, evicts security stamps, & clears node binding |

<a id="68-stage-2-domain-functional-breakdown"></a>
### 6.8 Stage 2 Domain Functional Breakdown

| Functional Area | Verified Live Backend Modules | Status |
| --- | --- | :---: |
| Sales Order, Checkout & Invoice Lifecycle | `SalesOrderDraftService`, `SalesCheckoutService`, `FefoAllocationService`, `SalesInvoiceQueryService`, `SalesImmutabilityAndSourceConstraintSql` | **Complete & Verified** |
| Sales Returns & Deferred Refunds | `SalesReturnService`, `SalesReturnPolicyEvaluator`, `SalesReturnAllocationAndRefundCalculator`, `SalesReturnQueryService` | **Complete & Verified** |
| Branch Offline Sync & LocalNode | `SyncOutboxWriter`, `SyncPushService`, `SyncOperationApplier`, `SyncConflictClassifier`, `SyncPullService`, `SyncRetryService`, `BranchSyncBackgroundWorker`, `BranchSyncAuthenticator`, `BranchSyncApplier`, `LocalNodeActivationService`, `BranchNodeStateStore`, `BranchLocalNodePurgeSql` | **Complete & Verified** |
| UX Hardening, Dashboard & Canonical Unification | `DashboardOverviewService`, `Gs1BarcodeParser`, `CanonicalStage2Service`, `CanonicalReaderServiceTokenValidator`, `CanonicalOutboxCursor`, `IdentityScopeCatalog`, `AuthService` (5-min lockout + change-password) | **Complete & Verified** |

---

<a id="7-stage-3-specification-purchasing-cycle-one-step-po-receiving-supplier-payments"></a>
## 7. Stage 3 Specification — Purchasing Cycle, One-Step PO Receiving, Supplier Payments & Vendor Returns (Verified Live As-Built)

> **[Stage 3 As-Built Verification Note — Live]**
> Stage 3 (Purchasing) is **implemented, verified, audited (`17_STAGE3_MULTI_AGENT_AUDIT_FINDINGS.md`, `22/22` `[FIXED]`), and benchmarked (`18_STAGE3_FINAL_BENCHMARK_REPORT.md`, `GO`)**:
> 1. **Database & Migrations:** Adds the `purchasing` schema (`7` tables: `SUPPLIER`, `SUPPLIER_PRODUCT`, `PURCHASE_ORDER`, `PURCHASE_ORDER_LINE`, `SUPPLIER_PAYMENT`, `VENDOR_RETURN`, `VENDOR_RETURN_LINE`) across `2` additive schema migrations (`Stage3PurchasingAndSync`, `Stage3SupplierCatalogAndReceivingMetadata`) plus `AddStage3AuditSqlHardening` (`9` cumulative migrations total), bringing total tenant-bound `ENABLE` + `FORCE ROW LEVEL SECURITY` tables to **`38 / 38`** across **`6` schemas** and adding `supplier_invoice_no` + active composite FKs to `INVENTORY_TXN` / `INVENTORY_TXN_LINE`.
> 2. **Immutability, Grants & Deferred Ownership Triggers (`PurchasingImmutabilityAndSourceConstraintSql`):** `SUPPLIER_PAYMENT` is strictly append-only (`REVOKE UPDATE, DELETE` from `erp_app` + `trg_prevent_supplier_payment_mutation`). `POSTED` `VENDOR_RETURN` / `VENDOR_RETURN_LINE` rows are immutable (`trg_prevent_posted_vendor_return_mutation`, `trg_prevent_posted_vendor_return_line_mutation`, and `xmin` post-commit `trg_prevent_post_commit_vendor_return_line_insert`). Four `DEFERRABLE INITIALLY DEFERRED` constraint triggers (`trg_verify_purchasing_txn_line_source_ownership`, `trg_verify_purchasing_txn_header_source_ownership`, `trg_verify_vendor_return_line_po_ownership`, `trg_verify_vendor_return_header_po_ownership`) verify cross-table tenant, branch, supplier, and PO ownership (`21` total PostgreSQL triggers across Stage 1–3).
> 3. **Cross-Module Hooks & Sync Integration:** `Address` is mapped via `ComplexProperty` (`A-01`) on `SUPPLIER`; `ErrorCode.EXPIRY_POLICY_VIOLATION` (`422`) enforces receiving shelf-life; one-step receiving hooks into `DeterministicBatchIdGenerator`, `StockBalance.ApplyIncomingStock` (4dp `AwayFromZero` WAC), `Organization.TimeZoneId`, `INonLotBatchInitializer`, `IProductInventoryUsageChecker` (including `SUPPLIER_PRODUCT`), `SyncOutboxWriter` (`SyncOperationType` `4..6`), `SyncOperationApplier`, and `SyncPullService` / `BranchSyncApplier` (`SUPPLIER`, `PURCHASE_ORDER`, `SUPPLIER_PAYMENT`, `VENDOR_RETURN`; `SUPPLIER_PRODUCT` remains Cloud-only).
> 4. **Endpoints & Wave 0:** Adds **31 live HTTP endpoints** (`28` Purchasing + `3` Canonical Purchasing) across `6` new controller classes (`SuppliersController`, `SupplierProductsController`, `PurchaseOrdersController` [3 partials], `SupplierPaymentsController`, `VendorReturnsController`, `CanonicalPurchasingController`), totaling **`107` live HTTP endpoints** across `84` paths and `225` OpenAPI schemas (`Program.cs` and `PharmacyDbContext.cs` remain untouched; `PharmacyDbContext.Purchasing.cs` holds Stage 3 `DbSet<T>`s).

<a id="71-stage-purpose-purchasing-scope"></a>
### 7.1 Stage Purpose & Purchasing Scope

Delivers supplier records, supplier-product catalog pricing (`SUPPLIER_PRODUCT`), purchase orders and lines (including Cloud margin alerts against current sellable unit price), one-step partial receiving on `BranchLocal` that directly posts accepted units to `inventory."INVENTORY_TXN"` (`PURCHASE_RECEIPT`) and updates 4-decimal `AwayFromZero` batch/location WAC, remaining-quantity closure (`cancel-remaining` -> `CLOSED`), append-only cash supplier payments (`SUPPLIER_PAYMENT`), vendor returns (`VENDOR_RETURN_OUT`), Stage 3 offline synchronization, and Stage 3 Canonical reads plus governed AI-assisted `DRAFT` PO creation. No separate Goods Receipt module is needed.

<a id="72-database-schema-erd"></a>
### 7.2 Database Schema & ERD (Verified Live Stage 3)

All **7 Stage 3 tables** in `purchasing` and their exact EF Core composite foreign keys into Stage 1 tables (`ORGANIZATION`, `BRANCH`, `EMPLOYEE`, `PRODUCT`, `PRODUCT_UOM`, `INVENTORY_LOCATION`, `INVENTORY_BATCH`, `INVENTORY_TXN`, `INVENTORY_TXN_LINE`), verified directly against `Configurations/Purchasing/*.cs`, `Configurations/Inventory/InventoryTxn*Configuration.cs`, and migrations `Stage3PurchasingAndSync`, `Stage3SupplierCatalogAndReceivingMetadata`, and `AddStage3AuditSqlHardening`:

```mermaid
erDiagram
  ORGANIZATION ||--o{ SUPPLIER : "scopes (org_id)"
  ORGANIZATION ||--o{ PURCHASE_ORDER : "scopes (org_id)"
  SUPPLIER ||--o{ SUPPLIER_PRODUCT : "catalog (org_id, supplier_id)"
  PRODUCT ||--o{ SUPPLIER_PRODUCT : "product (org_id, product_id)"
  PRODUCT_UOM ||--o{ SUPPLIER_PRODUCT : "default_uom (org_id, product_id, default_product_uom_id)"
  SUPPLIER ||--o{ PURCHASE_ORDER : "supplies (org_id, supplier_id)"
  BRANCH ||--o{ PURCHASE_ORDER : "destination (org_id, branch_id)"
  EMPLOYEE ||--o{ PURCHASE_ORDER : "created_by (org_id, created_by_employee_id)"
  PURCHASE_ORDER ||--|{ PURCHASE_ORDER_LINE : "contains (org_id, purchase_order_id)"
  PRODUCT ||--o{ PURCHASE_ORDER_LINE : "product (org_id, product_id)"
  PRODUCT_UOM ||--o{ PURCHASE_ORDER_LINE : "uom (org_id, product_id, product_uom_id)"
  PURCHASE_ORDER ||--o{ SUPPLIER_PAYMENT : "paid_by (org_id, po_id, supplier_id)"
  SUPPLIER ||--o{ SUPPLIER_PAYMENT : "payee (org_id, supplier_id)"
  EMPLOYEE ||--o{ SUPPLIER_PAYMENT : "recorded_by (org_id, recorded_by_employee_id)"
  SUPPLIER ||--o{ VENDOR_RETURN : "returns_to (org_id, supplier_id)"
  BRANCH ||--o{ VENDOR_RETURN : "returns_from (org_id, branch_id)"
  EMPLOYEE ||--o{ VENDOR_RETURN : "created_by (org_id, created_by_employee_id)"
  VENDOR_RETURN ||--|{ VENDOR_RETURN_LINE : "contains (org_id, vendor_return_id, branch_id)"
  PURCHASE_ORDER_LINE ||--o{ VENDOR_RETURN_LINE : "source_line (org_id, po_line_id, product_id)"
  PRODUCT ||--o{ VENDOR_RETURN_LINE : "product (org_id, product_id)"
  INVENTORY_BATCH ||--o{ VENDOR_RETURN_LINE : "returned_lot (org_id, product_id, batch_id)"
  INVENTORY_LOCATION ||--o{ VENDOR_RETURN_LINE : "from_location (org_id, branch_id, location_id)"
  PURCHASE_ORDER ||--o{ INVENTORY_TXN : "receipt_source (org_id, branch_id, purchase_order_id)"
  VENDOR_RETURN ||--o| INVENTORY_TXN : "return_source (org_id, branch_id, vendor_return_id)"
  INVENTORY_TXN ||--|{ INVENTORY_TXN_LINE : "lines (org_id, txn_id, branch_id)"
  PURCHASE_ORDER_LINE ||--o{ INVENTORY_TXN_LINE : "received_line (org_id, po_line_id, product_id)"
  VENDOR_RETURN_LINE ||--o{ INVENTORY_TXN_LINE : "returned_line (org_id, vr_line_id, branch, prod, batch, loc)"

  SUPPLIER {
    uuid supplier_id PK
    uuid organization_id FK
    varchar_30 supplier_code UK
    varchar_180 legal_name
    varchar_60 tax_registration_number
    varchar_254 contact_email
    varchar_30 phone
    varchar_200 address_line1
    varchar_200 address_line2
    varchar_100 address_city
    varchar_100 address_region
    varchar_20 address_postal_code
    char_2 address_country_code
    integer default_lead_time_days
    boolean is_active
    bigint row_version
    timestamptz created_at
    timestamptz updated_at
  }
  SUPPLIER_PRODUCT {
    uuid supplier_product_id PK
    uuid organization_id FK
    uuid supplier_id FK
    uuid product_id FK
    uuid default_product_uom_id FK
    numeric_18_4 unit_cost_entered
    numeric_18_4 last_purchased_unit_cost
    timestamptz last_purchased_at
    varchar_60 supplier_sku
    integer lead_time_days_override
    boolean is_preferred
    boolean is_active
    bigint row_version
    timestamptz created_at
    timestamptz updated_at
  }
  PURCHASE_ORDER {
    uuid purchase_order_id PK
    uuid organization_id FK
    uuid supplier_id FK
    uuid branch_id FK
    uuid created_by_employee_id FK
    varchar_40 po_no UK
    varchar_30 status
    date expected_on
    char_3 currency_code
    numeric_18_2 subtotal
    numeric_18_2 tax_total
    numeric_18_2 additional_costs
    numeric_18_2 total_amount
    numeric_18_2 paid_amount
    varchar_30 payment_status
    varchar_20 created_by_type
    varchar_100 idempotency_key UK
    timestamptz ordered_at
    bigint row_version
    timestamptz created_at
    timestamptz updated_at
  }
  PURCHASE_ORDER_LINE {
    uuid po_line_id PK
    uuid organization_id FK
    uuid purchase_order_id FK
    uuid product_id FK
    uuid product_uom_id FK
    numeric_18_4 entered_ordered_qty
    numeric_18_6 conversion_snapshot
    numeric_18_4 ordered_qty_base
    numeric_18_4 received_qty_base
    numeric_18_4 rejected_qty_base
    numeric_18_4 cancelled_qty_base
    numeric_18_4 unit_cost_entered
    numeric_18_4 unit_cost_base
    numeric_18_2 discount_amount
    numeric_9_4 tax_rate_snapshot
    numeric_18_2 tax_amount
    numeric_18_2 line_total
    numeric_18_2 allocated_additional_cost
    integer min_remaining_shelf_days
  }
  SUPPLIER_PAYMENT {
    uuid supplier_payment_id PK
    uuid organization_id FK
    uuid supplier_id FK
    uuid purchase_order_id FK
    uuid recorded_by_employee_id FK
    numeric_18_2 amount
    char_3 currency_code
    varchar_20 method
    varchar_100 payment_reference
    varchar_100 idempotency_key UK
    timestamptz paid_at
    varchar_250 note
  }
  VENDOR_RETURN {
    uuid vendor_return_id PK
    uuid organization_id FK
    uuid supplier_id FK
    uuid branch_id FK
    uuid created_by_employee_id FK
    varchar_40 return_no UK
    varchar_20 status
    varchar_40 reason_code
    varchar_500 note
    varchar_100 idempotency_key UK
    bigint row_version
    timestamptz created_at
    timestamptz posted_at
  }
  VENDOR_RETURN_LINE {
    uuid vendor_return_line_id PK
    uuid organization_id FK
    uuid vendor_return_id FK
    uuid branch_id FK
    uuid purchase_order_line_id FK
    uuid product_id FK
    uuid batch_id FK
    uuid location_id FK
    numeric_18_4 quantity_base
    numeric_18_4 unit_cost_snapshot
    varchar_40 reason_code
  }
```

<a id="73-exact-fields-constraints-navigation-properties"></a>
### 7.3 Exact Fields, Constraints, Indexes, RLS & Triggers

All 7 `purchasing` tables carry `organization_id`, enforce `ENABLE` + `FORCE ROW LEVEL SECURITY` (`tenant_isolation_policy`), and use `DeleteBehavior.Restrict`:

| Table | Verified Live Columns, Keys, Indexes, Checks & Triggers |
| --- | --- |
| `purchasing."SUPPLIER"` | `supplier_id uuid PK`, `organization_id uuid FK -> ORGANIZATION`, `supplier_code varchar(30)`, `legal_name varchar(180)`, `tax_registration_number varchar(60) NULL`, `contact_email varchar(254) NULL`, `phone varchar(30) NULL`, 6 `address_*` columns (`ComplexProperty`), `default_lead_time_days int`, `is_active bool`, `row_version bigint` (concurrency token), `created_at`/`updated_at timestamptz`. **AK:** `(organization_id, supplier_id)`. **Unique:** `(organization_id, supplier_code)`; partial `(organization_id, tax_registration_number) WHERE tax_registration_number IS NOT NULL`. **Index:** `(organization_id, is_active, legal_name)`. **Check:** `default_lead_time_days >= 0`. |
| `purchasing."SUPPLIER_PRODUCT"` | `supplier_product_id uuid PK`, `organization_id uuid`, `supplier_id uuid`, `product_id uuid`, `default_product_uom_id uuid`, `unit_cost_entered numeric(18,4)`, `last_purchased_unit_cost numeric(18,4) NULL`, `last_purchased_at timestamptz NULL`, `supplier_sku varchar(60) NULL`, `lead_time_days_override int NULL`, `is_preferred bool`, `is_active bool`, `row_version bigint`, `created_at`/`updated_at timestamptz`. **FKs:** `SUPPLIER`, `PRODUCT`, `PRODUCT_UOM`. **Unique:** `(organization_id, supplier_id, product_id)`. **Indexes:** `(organization_id, product_id, is_active, is_preferred)`, `(organization_id, product_id, default_product_uom_id)`. **Checks:** `unit_cost_entered >= 0`, `last_purchased_unit_cost IS NULL OR last_purchased_unit_cost >= 0`, `lead_time_days_override IS NULL OR lead_time_days_override >= 0`. *(Cloud-only; not replicated to BranchLocal sync.)* |
| `purchasing."PURCHASE_ORDER"` | `purchase_order_id uuid PK`, `organization_id`, `supplier_id`, `branch_id`, `created_by_employee_id`, `po_no varchar(40)`, `status varchar(30)`, `expected_on date NULL`, `currency_code char(3)`, `subtotal`/`tax_total`/`additional_costs`/`total_amount`/`paid_amount numeric(18,2)`, `payment_status varchar(30)`, `created_by_type varchar(20)`, `idempotency_key varchar(100)`, `ordered_at timestamptz NULL`, `row_version bigint`, `created_at`/`updated_at timestamptz`. **AKs:** `(organization_id, purchase_order_id)`, `(organization_id, purchase_order_id, supplier_id)`, `(organization_id, branch_id, purchase_order_id)`. **FKs:** `SUPPLIER`, `BRANCH`, `EMPLOYEE`. **Unique:** `(organization_id, po_no)`, `(organization_id, idempotency_key)`. **Indexes:** `(organization_id, branch_id, status, created_at)`, `(organization_id, supplier_id, status)`, `(organization_id, updated_at, purchase_order_id)`. **Checks:** 7-value `status`, 3-value `payment_status`, `created_by_type IN ('USER','AI_ASSISTED')`, `subtotal >= 0 AND tax_total >= 0 AND additional_costs >= 0 AND total_amount >= 0 AND paid_amount >= 0 AND paid_amount <= total_amount`. |
| `purchasing."PURCHASE_ORDER_LINE"` | `po_line_id uuid PK`, `organization_id`, `purchase_order_id`, `product_id`, `product_uom_id`, `entered_ordered_qty numeric(18,4)`, `conversion_snapshot numeric(18,6)`, `ordered_qty_base`/`received_qty_base`/`rejected_qty_base`/`cancelled_qty_base numeric(18,4)`, `unit_cost_entered`/`unit_cost_base numeric(18,4)`, `discount_amount`/`tax_amount`/`line_total`/`allocated_additional_cost numeric(18,2)`, `tax_rate_snapshot numeric(9,4)`, `min_remaining_shelf_days int`. **AKs:** `(organization_id, po_line_id, product_id)`, `(organization_id, purchase_order_id, po_line_id)`. **FKs:** `PURCHASE_ORDER`, `PRODUCT`, `PRODUCT_UOM`. **Checks:** positive ordered qty/conversion, `received_qty_base + cancelled_qty_base <= ordered_qty_base`, non-negative amounts, `0 <= tax_rate_snapshot <= 1`, `min_remaining_shelf_days >= 0`. |
| `purchasing."SUPPLIER_PAYMENT"` | `supplier_payment_id uuid PK`, `organization_id`, `supplier_id`, `purchase_order_id`, `recorded_by_employee_id`, `amount numeric(18,2)`, `currency_code char(3)`, `method varchar(20)` (`CASH`), `payment_reference varchar(100) NULL`, `idempotency_key varchar(100)`, `paid_at timestamptz`, `note varchar(250) NULL`. **AK:** `(organization_id, supplier_payment_id)`. **FKs:** `(organization_id, purchase_order_id, supplier_id) -> PURCHASE_ORDER`, `SUPPLIER`, `EMPLOYEE`. **Unique:** `(organization_id, idempotency_key)`. **Checks:** `amount > 0`, `method IN ('CASH')`. **Immutability:** `trg_prevent_supplier_payment_mutation` + `REVOKE UPDATE, DELETE` from `erp_app`. |
| `purchasing."VENDOR_RETURN"` | `vendor_return_id uuid PK`, `organization_id`, `supplier_id`, `branch_id`, `created_by_employee_id`, `return_no varchar(40)`, `status varchar(20)` (`DRAFT`/`POSTED`/`CANCELLED`), `reason_code varchar(40)`, `note varchar(500) NULL`, `idempotency_key varchar(100)`, `row_version bigint`, `created_at`/`posted_at timestamptz`. **AKs:** `(organization_id, vendor_return_id, branch_id)`, `(organization_id, vendor_return_id)`. **FKs:** `SUPPLIER`, `BRANCH`, `EMPLOYEE`. **Unique:** `(organization_id, branch_id, return_no)`, `(organization_id, branch_id, idempotency_key)`. **Triggers:** `trg_prevent_posted_vendor_return_mutation`, deferred `trg_verify_vendor_return_header_po_ownership`. |
| `purchasing."VENDOR_RETURN_LINE"` | `vendor_return_line_id uuid PK`, `organization_id`, `vendor_return_id`, `branch_id`, `purchase_order_line_id`, `product_id`, `batch_id`, `location_id`, `quantity_base numeric(18,4)`, `unit_cost_snapshot numeric(18,4)`, `reason_code varchar(40)`. **AKs:** `(organization_id, vendor_return_line_id, product_id)`, `(organization_id, vendor_return_line_id, branch_id, product_id, batch_id, location_id)`. **FKs:** `VENDOR_RETURN`, `INVENTORY_LOCATION`, `PURCHASE_ORDER_LINE`, `PRODUCT`, `INVENTORY_BATCH`. **Checks:** `quantity_base > 0 AND unit_cost_snapshot >= 0`. **Triggers:** `trg_prevent_posted_vendor_return_line_mutation`, `trg_prevent_post_commit_vendor_return_line_insert` (`xmin`), deferred `trg_verify_vendor_return_line_po_ownership`. |

<a id="74-purchase-value-rules-landed-cost-allocation"></a>
### 7.4 Purchase Value Rules & Landed Cost Allocation

Verified in `PurchaseOrder.ApplyLinesAndTotals`, `PurchaseOrderFinancialCalculator.cs`, `PurchasingPricingHelper.cs`, and `PurchaseReceivingService.cs`:
- Server calculates PO totals from line snapshots: `line_total` is net of line discount (excluding tax); `subtotal = sum(line_total)`, `tax_total = sum(line_tax)`, `total_amount = subtotal + tax_total + additional_costs`.
- At PO creation/update, `additional_costs` are allocated once across positive-weight lines in proportion to ordered line net value, rounded to cents (`MidpointRounding.AwayFromZero`). Zero-cost bonus lines (`LineTotal == 0` when `Subtotal > 0`) receive `0.00`, and the rounding residual cent (`AdditionalCosts - allocatedSoFar`) is assigned strictly to the final positive-weight line in ascending `po_line_id` order (`S3A-014`/`S3-BENCH-002`).
- On each partial receipt, `allocated_additional_cost` is released pro rata to accepted units only, rounded to 2 decimal places (`AwayFromZero`) with final-acceptance residual cleanup; `incomingUnitCostBase` is rounded to 4 decimals (`AwayFromZero`) and applied identically in both `PurchaseReceivingService` (BranchLocal) and `SyncOperationApplier` (Cloud) in deterministic `(LocationId, BatchId, InventoryTxnLineId)` order (`S3A-003`). Rejected and cancelled units receive zero inventory cost allocation.
- `PurchasingPricingHelper.ResolveCurrentSellingPriceBase` resolves the current sellable unit price (`IsActive && IsSellable && SaleUnitPrice.HasValue && ConversionToBase > 0`, preferring `IsBase`, then lowest `ConversionToBase`, then `ProductUomId`, rounded 4dp `AwayFromZero`) uniformly across repository reads, PO services, and receiving (`S3A-004`).

<a id="75-onion-architecture-implementation-domain-infrastructure-application-api"></a>
### 7.5 Onion Architecture Implementation (Domain, Infrastructure, Application, API)

- **Domain (`Entities/Purchasing/` + `PurchasingDomainException.cs`):** `Supplier`, `SupplierProduct`, `PurchaseOrder`, `PurchaseOrderLine`, `SupplierPayment`, `VendorReturn`, `VendorReturnLine` + all 11 typed `PurchasingDomainException` subclasses (`SupplierInactiveException`, `DuplicateSupplierCodeException`, `InvalidPoTransitionException`, `OverReceiptException`, `ExpiredGoodsException`, `InsufficientRemainingShelfLifeException`, `BatchProductMismatchException`, `PaymentExceedsOutstandingException`, `SupplierMismatchException`, `VendorReturnExceedsReceivedQuantityException`, `PurchaseOrderClosedException`).
- **Infrastructure (`Persistence/Configurations/Purchasing/`, `Repositories/Purchasing/`, `Triggers/PurchasingImmutabilityAndSourceConstraintSql.cs`):** `PharmacyDbContext.Purchasing.cs`, 7 `IEntityTypeConfiguration<T>` classes, 6 Purchasing repositories + `SyncPurchasingFactRepository`, 3 Stage 3 migrations + `AddBranchLocalNodePurgeFunction`.
- **Application (`Features/Purchasing/` + `Features/Integration/` + `Features/Sync/`):** `SupplierService`, `SupplierProductService`, `PurchaseOrderService`, `PurchaseReceivingService`, `SupplierPaymentService`, `VendorReturnService`, `CanonicalStage3Service`, static validators (`SupplierAndPurchaseOrderValidators`, `PurchaseReceivingAndVendorReturnValidators`, `SupplierPaymentAndCanonicalPurchasingValidators`), and Stage 3 sync handlers in `SyncOperationApplier` / `BranchSyncApplier`.
- **API (`Controllers/`):** `SuppliersController`, `SupplierProductsController`, `PurchaseOrdersController` (base + `.Orders.cs` + `.Receiving.cs`), `SupplierPaymentsController`, `VendorReturnsController`, and `CanonicalPurchasingController`.

<a id="76-business-logic-edge-cases"></a>
### 7.6 Business Logic, Concurrency, Shelf-Life & Dual-Runtime Sync

- **PO State Machine & Financial Settlement:** `DRAFT → APPROVED → ORDERED → PARTIALLY_RECEIVED → RECEIVED / CLOSED` (or `CANCELLED` while `DRAFT`/`APPROVED` with `paid_amount = 0`). `Approve` requires `PurchasingAdminAccess` (`Admin` only); `Order` requires `PurchasingOperationsAccess` (`Admin`/`Pharmacist`). After `ORDERED`, `POST /receive` and `POST /cancel-remaining` execute strictly on `BranchLocal` (`SyncOperationType` `4`, `5`), transitioning to `CLOSED` when cancelled remaining. `EffectivePayableAmount` adjusts for cancelled line quantities, and `RecalculatePaymentStatus()` transitions `CLOSED` POs to `PAID` once `PaidAmount >= EffectivePayableAmount` (`S3A-014`).
- **Shelf-Life, Non-Lot & Costing:** Lot-tracked PO lines default `min_remaining_shelf_days = 90` (`expires_on >= received_on + min_remaining_shelf_days` evaluated in `Organization.TimeZoneId`, `manufactured_on <= received_on` and `< expires_on`). Expired lots are unconditionally blocked (`422 EXPIRY_POLICY_VIOLATION`); insufficient remaining shelf-life returns `422 EXPIRY_POLICY_VIOLATION` unless `Admin` supplies `override_reason` (`Pharmacist` override returns `403 FORBIDDEN`). Non-lot products enforce `NON-LOT` (`expires_on = null`, `min_remaining_shelf_days = 0`). Accepted quantity $q$ at 4dp rounded incoming cost $c$ updates location-and-batch weighted average (`StockBalance.ApplyIncomingStock`):
  $$\text{New Cost} = \text{Round}_{4,\text{AwayFromZero}}\!\left(\frac{(\text{Current On-Hand Qty}_{\text{org,loc,batch}} \times \text{Current Avg Cost}_{\text{org,loc,batch}}) + (q \times c)}{\text{Current On-Hand Qty}_{\text{org,loc,batch}} + q}\right)$$
- **Payments, Vendor Returns & Locking Order:** Supplier cash payments (`POST /api/v1/supplier-payments`, `Cloud`-only, `PurchasingAdminAccess`) lock `PURCHASE_ORDER` (`FOR UPDATE`) and cap at `EffectiveOutstandingAmount`. Vendor returns (`BranchLocal`-only, `PurchasingOperationsAccess`) lock `VENDOR_RETURN` -> `PURCHASE_ORDER_LINE` (`po_line_id ASC` `FOR UPDATE`) -> `(LocationId ASC, BatchId ASC)` `StockBalance`, verify cumulative tuple returnability (`received - already_posted_returned`), and post negative `VENDOR_RETURN_OUT` ledger lines (`SyncOperationType.POST_VENDOR_RETURN = 6`).

<a id="77-stage-3-api-requestresponse-dto-contracts"></a>
### 7.7 Stage 3 API Request/Response DTO Contracts

All Stage 3 DTOs follow `snake_case`, string-only enums (`PurchaseOrderStatus`, `PurchaseOrderPaymentStatus`, `PurchaseOrderCreatedByType`, `VendorReturnStatus`, `PaymentMethod`), native JSON numbers (`D-01`), optional trailing `string? IdempotencyKey = null` + `[AllowHeaderIdempotencyKey]` (header-only on `DELETE /suppliers/{id}/products/{productId}`), and `PagedResult<T>` (`page=1, page_size=25, 1..200`):
- **Suppliers & Catalog:** `CreateSupplierRequest`, `SupplierPatchRequest`, `SupplierStatusPatchRequest`, `SupplierDto`, `UpsertSupplierProductRequest`, `SupplierProductDto`, `ProductSupplierOptionDto`.
- **Purchase Orders & Receiving:** `PurchaseOrderLineRequest`, `CreatePurchaseOrderRequest`, `PurchaseOrderPatchRequest`, `ApprovePurchaseOrderRequest`, `OrderPurchaseOrderRequest`, `CancelPurchaseOrderRequest`, `PurchaseOrderLineDto`, `PurchaseOrderSummaryItemDto`, `PurchaseOrderSummaryDto`, `PurchaseOrderDto`, `ReceiveLineRequest`, `ReceivePurchaseOrderRequest`, `ReceiveLineDto`, `PurchaseReceiptResultDto`, `CancelPurchaseOrderRemainingRequest`, `CancelRemainingPurchaseOrderResultDto`.
- **Payments & Vendor Returns:** `RecordSupplierPaymentRequest`, `SupplierPaymentDto`, `VendorReturnLineRequest`, `CreateVendorReturnRequest`, `VendorReturnPatchRequest`, `CancelVendorReturnRequest`, `PostVendorReturnRequest`, `VendorReturnLineDto`, `VendorReturnSummaryDto`, `VendorReturnDto`.
- **Stage 3 Canonical & Sync:** `CanonicalSupplierProductDto`, `CanonicalSupplierDto`, `CanonicalPurchaseOrderLineDto`, `CanonicalPurchaseOrderDto`, `CanonicalDraftPurchaseOrderLineRequest`, `CanonicalDraftPurchaseOrderRequest`, `CanonicalDraftPurchaseOrderResponse`, `BootstrapSupplierDto`, `BootstrapPurchaseOrderDto`/`BootstrapPurchaseOrderLineDto`, `BootstrapSupplierPaymentDto`, `BootstrapVendorReturnDto`/`BootstrapVendorReturnLineDto`.

<a id="78-stage-3-canonical-purchase-order-contract"></a>
### 7.8 Stage 3 Canonical Purchase Order & Supplier Contract

Live on `Cloud` (`GET /api/v1/canonical/capabilities` returns `stage: 3`):
- `GET /api/v1/canonical/suppliers` (`CanonicalRead` — `Admin,Pharmacist,CanonicalReader`): `CanonicalOutboxCursor`-paginated `CanonicalSupplierDto` excluding supplier PII (`contact_email`, `phone`, `address_*`, `tax_registration_number`) and embedding `products[]` (`CanonicalSupplierProductDto`).
- `GET /api/v1/canonical/purchase-orders` (`CanonicalRead` — `Admin,Pharmacist,CanonicalReader`): `CanonicalOutboxCursor`-paginated `CanonicalPurchaseOrderDto` (`branch_id?`, `status?`, `organization_id?`, `updated_since?`, `cursor?`, `limit`).
- `POST /api/v1/canonical/purchase-orders/drafts` (`CanonicalDraftPoWrite` — `Admin,Pharmacist`; `CanonicalReader` strictly `403 FORBIDDEN`): creates a **`DRAFT`-only** PO with `PurchaseOrderCreatedByType.AI_ASSISTED`, `AuditActorType.AI_ASSISTED`, and mandatory `source_prompt_id` (`201 Created` + `Location: /api/v1/purchase-orders/{id}`); never approves, orders, receives, pays, or transmits to suppliers.

<a id="79-stage-3-api-endpoints-contract"></a>
### 7.9 Stage 3 API Endpoints Contract (All 31 Stage 3 Operations)

*(Combined with 48 Stage 1 + 28 Stage 2 = **107 total live HTTP operations** across **26 controllers + JWKS**; `Cashier` receives **`403 FORBIDDEN`** on all 31 Stage 3 endpoints.)*

| # | Verb & Exact Route | Policy / Roles | Idemp. | Runtime | Request → Success Response |
| :-: | --- | --- | :-: | :-: | --- |
| 77 | `GET /api/v1/suppliers` | `PurchasingReadAccess` (`Admin,Pharmacist`) | No | Both | `search?`, `is_active?`, `page`, `page_size` → `200` `PagedResult<SupplierDto>` |
| 78 | `POST /api/v1/suppliers` | `PurchasingAdminAccess` (`Admin`) | H/B | **Cloud** | `CreateSupplierRequest` → `201` `SupplierDto` + `Location` |
| 79 | `GET /api/v1/suppliers/{id:guid}` | `PurchasingReadAccess` | No | Both | — → `200` `SupplierDto` |
| 80 | `PATCH /api/v1/suppliers/{id:guid}` | `PurchasingAdminAccess` (`Admin`) | H/B | **Cloud** | `SupplierPatchRequest` → `200` `SupplierDto` |
| 81 | `PATCH /api/v1/suppliers/{id:guid}/status` | `PurchasingAdminAccess` (`Admin`) | H/B | **Cloud** | `SupplierStatusPatchRequest` → `200` `SupplierDto` |
| 82 | `GET /api/v1/suppliers/{id:guid}/products` | `PurchasingReadAccess` | No | Both | `search?`, `is_active?`, `is_preferred?`, `page`, `page_size` → `200` `PagedResult<SupplierProductDto>` |
| 83 | `PUT /api/v1/suppliers/{id:guid}/products/{productId:guid}` | `PurchasingAdminAccess` (`Admin`) | H/B | **Cloud** | `UpsertSupplierProductRequest` → `200` `SupplierProductDto` |
| 84 | `DELETE /api/v1/suppliers/{id:guid}/products/{productId:guid}` | `PurchasingAdminAccess` (`Admin`) | **Header** | **Cloud** | Header-only `Idempotency-Key` → `204 No Content` |
| 85 | `GET /api/v1/products/{id:guid}/suppliers` | `PurchasingReadAccess` | No | Both | — → `200` `ProductSupplierOptionDto[]` |
| 86 | `GET /api/v1/purchase-orders` | `PurchasingReadAccess` + branch | No | Both | `branch_id?`, `supplier_id?`, `status?`, `payment_status?`, `receivable_only?`, `search?`, `from_date?`, `to_date?`, `page`, `page_size` → `200` `PagedResult<PurchaseOrderSummaryItemDto>` |
| 87 | `GET /api/v1/purchase-orders/summary` | `PurchasingReadAccess` + branch | No | Both | `branch_id?`, `supplier_id?` → `200` `PurchaseOrderSummaryDto` |
| 88 | `GET /api/v1/purchase-orders/{id:guid}` | `PurchasingReadAccess` + branch | No | Both | — → `200` `PurchaseOrderDto` |
| 89 | `POST /api/v1/purchase-orders` | `PurchasingOperationsAccess` (`Admin,Pharmacist`) + branch | H/B | **Cloud** | `CreatePurchaseOrderRequest` → `201` `PurchaseOrderDto` + `Location` |
| 90 | `PATCH /api/v1/purchase-orders/{id:guid}` | `PurchasingOperationsAccess` + branch | H/B | **Cloud** | `PurchaseOrderPatchRequest` (`DRAFT` only) → `200` `PurchaseOrderDto` |
| 91 | `POST /api/v1/purchase-orders/{id:guid}/cancel` | `PurchasingOperationsAccess` + branch | H/B | **Cloud** | `CancelPurchaseOrderRequest` (`DRAFT`/`APPROVED`, `paid = 0`) → `200` `PurchaseOrderDto` |
| 92 | `POST /api/v1/purchase-orders/{id:guid}/approve` | `PurchasingAdminAccess` (`Admin`) + branch | H/B | **Cloud** | `ApprovePurchaseOrderRequest` (`DRAFT` -> `APPROVED`) → `200` `PurchaseOrderDto` |
| 93 | `POST /api/v1/purchase-orders/{id:guid}/order` | `PurchasingOperationsAccess` + branch | H/B | **Cloud** | `OrderPurchaseOrderRequest` (`APPROVED` -> `ORDERED`) → `200` `PurchaseOrderDto` |
| 94 | `POST /api/v1/purchase-orders/{id:guid}/receive` | `PurchasingOperationsAccess` *(override: `Admin`)* + branch | H/B | **BranchLocal** | `ReceivePurchaseOrderRequest` → `200` `PurchaseReceiptResultDto` |
| 95 | `POST /api/v1/purchase-orders/{id:guid}/cancel-remaining` | `PurchasingOperationsAccess` + branch | H/B | **BranchLocal** | `CancelPurchaseOrderRemainingRequest` (`ORDERED`/`PARTIALLY_RECEIVED` -> `CLOSED`) → `200` `CancelRemainingPurchaseOrderResultDto` |
| 96 | `GET /api/v1/supplier-payments` | `PurchasingReadAccess` + branch | No | Both | `supplier_id?`, `purchase_order_id?`, `from_date?`, `to_date?`, `page`, `page_size` → `200` `PagedResult<SupplierPaymentDto>` |
| 97 | `POST /api/v1/supplier-payments` | `PurchasingAdminAccess` (`Admin`) + branch | H/B | **Cloud** | `RecordSupplierPaymentRequest` (`CASH`) → `201` `SupplierPaymentDto` + `Location` |
| 98 | `GET /api/v1/supplier-payments/{id:guid}` | `PurchasingReadAccess` + branch | No | Both | — → `200` `SupplierPaymentDto` |
| 99 | `GET /api/v1/vendor-returns` | `PurchasingReadAccess` + branch | No | Both | `branch_id?`, `supplier_id?`, `status?`, `from_date?`, `to_date?`, `page`, `page_size` → `200` `PagedResult<VendorReturnSummaryDto>` |
| 100 | `GET /api/v1/vendor-returns/{id:guid}` | `PurchasingReadAccess` + branch | No | Both | — → `200` `VendorReturnDto` |
| 101 | `POST /api/v1/vendor-returns` | `PurchasingOperationsAccess` + branch | H/B | **BranchLocal** | `CreateVendorReturnRequest` → `201` `VendorReturnDto` + `Location` |
| 102 | `PATCH /api/v1/vendor-returns/{id:guid}` | `PurchasingOperationsAccess` + branch | H/B | **BranchLocal** | `VendorReturnPatchRequest` (`DRAFT` only) → `200` `VendorReturnDto` |
| 103 | `POST /api/v1/vendor-returns/{id:guid}/cancel` | `PurchasingOperationsAccess` + branch | H/B | **BranchLocal** | `CancelVendorReturnRequest` (`DRAFT` only) → `200` `VendorReturnDto` |
| 104 | `POST /api/v1/vendor-returns/{id:guid}/post` | `PurchasingOperationsAccess` + branch | H/B | **BranchLocal** | `PostVendorReturnRequest` (`DRAFT` -> `POSTED` + `VENDOR_RETURN_OUT`) → `200` `VendorReturnDto` |
| 105 | `GET /api/v1/canonical/suppliers` | `CanonicalRead` (`Admin,Pharmacist,CanonicalReader`) | No | **Cloud** | `organization_id?`, `updated_since?`, `cursor?`, `limit` → `200` `PagedResult<CanonicalSupplierDto>` |
| 106 | `GET /api/v1/canonical/purchase-orders` | `CanonicalRead` + branch | No | **Cloud** | `organization_id?`, `branch_id?`, `status?`, `updated_since?`, `cursor?`, `limit` → `200` `PagedResult<CanonicalPurchaseOrderDto>` |
| 107 | `POST /api/v1/canonical/purchase-orders/drafts` | `CanonicalDraftPoWrite` (`Admin,Pharmacist`) | H/B | **Cloud** | `CanonicalDraftPurchaseOrderRequest` → `201` `CanonicalDraftPurchaseOrderResponse` + `Location` |

<a id="710-stage-3-domain-functional-breakdown"></a>
### 7.10 Stage 3 Domain Functional Breakdown

| Functional Area | Verified Live Backend Modules | Status |
| --- | --- | :---: |
| **Suppliers, Supplier Catalog & Cloud POs** | `SupplierService`, `SupplierProductService`, `PurchaseOrderService`, `PurchaseOrderFinancialCalculator`, `PurchasingPricingHelper`, `SupplierRepository`, `SupplierProductRepository`, `PurchaseOrderRepository` | **Complete & Verified** |
| **One-Step Receiving & Costing** | `PurchaseReceivingService`, `PurchaseReceivingRepository`, `DeterministicBatchIdGenerator`, `StockBalance.ApplyIncomingStock`, `PURCHASE_RECEIPT` ledger & pro-rata landed cost | **Complete & Verified** |
| **Supplier Payments & Vendor Returns** | `SupplierPaymentService`, `SupplierPaymentRepository`, `VendorReturnService`, `VendorReturnRepository`, `VENDOR_RETURN_OUT` ledger & `FOR UPDATE` serialization | **Complete & Verified** |
| **Stage 3 Sync, Canonical & Security** | `CanonicalStage3Service`, `SyncOperationApplier` (ops `4..6`), `SyncPurchasingFactRepository`, `BranchSyncApplier`, `PurchasingImmutabilityAndSourceConstraintSql` (8 triggers / `38/38` `FORCE RLS`), `ContractsArtifactSyncTests` (`107` ops) | **Complete & Verified** |

---

<a id="8-cross-cutting-backend-contracts-interfaces"></a>
## 8. Cross-Cutting Backend Contracts & Interfaces

<a id="81-erp-internal-application-querycommand-interfaces"></a>
### 8.1 ERP Internal Application Query/Command & Cross-Module Interfaces

Exact verified live interfaces in `src/PharmacyERP.Application/`:

- **Context (`Common/Interfaces/Context/`):** `ICurrentUser`, `ITenantContext`, `IDateTimeProvider`, `IRuntimeModeProvider`
- **Persistence (`Common/Interfaces/Persistence/`):** `IUnitOfWork`, `IGenericRepository<T>`
- **Integration (`Common/Interfaces/Integration/`):** `IAuditLogger`, `IIdempotencyService`, `IOutboxService`, `IOutboxEventDispatcher`, `ISyncOutboxWriter`
- **Cross-Module (`Common/Interfaces/CrossModule/`):**
  - `IBranchDefaultLocationSeeder` (`SeedDefaultLocationsAsync`)
  - `INonLotBatchInitializer` (`EnsureNonLotBatchExistsAsync`) *(legacy alias: `INonLotBatchInitializer2`)*
  - `IProductInventoryUsageChecker` (`HasAnyStockOrPostedHistoryForProductAsync`, `HasAnyStockOrDocumentReferenceForUomAsync`) *(legacy alias: `IProductInventoryUsageChecker2`)*
- **Feature Application Services:**
  - Identity: `IOrganizationProvisioningService`, `IAuthService`, `IBranchService`, `IEmployeeService`, `IUserService`, `IUserManagementAuthorizer`
  - Catalog: `IProductCategoryService`, `IProductService`, `IProductUomService`, `IReorderRuleService`, `ICanonicalCatalogService`, `IBarcodeResolutionService`
  - Inventory: `IInventoryLocationService`, `IInventoryQueryService`, `IInventoryAdjustmentService`, `ICanonicalInventoryService`
  - Integration: `ICanonicalCapabilitiesService`, `ICanonicalStage2Service`, `ICanonicalStage3Service`, `ICanonicalServiceTokenGenerator`
  - Sales: `ISalesOrderDraftService`, `ISalesCheckoutService`, `IFefoAllocationService`, `ISalesInvoiceQueryService`, `ISalesReturnService`, `ISalesReturnPolicyEvaluator`, `ISalesReturnAllocationAndRefundCalculator`, `ISalesReturnQueryService`
  - Purchasing: `ISupplierService`, `ISupplierProductService`, `IPurchaseOrderService`, `IPurchaseReceivingService`, `ISupplierPaymentService`, `IVendorReturnService`
  - Sync & LocalNode: `ISyncPushService`, `ISyncPullService`, `ISyncRetryService`, `ISyncOperationApplier`, `ISyncConflictClassifier`, `IBranchSyncService`, `IBranchSyncAuthenticator`, `IBranchNodeStateStore`, `ILocalNodeActivationService`
  - Dashboard: `IDashboardOverviewService`
- **Feature Repositories & Auth Adapters:**
  - Identity: `IOrganizationRepository`, `IBranchRepository`, `IEmployeeRepository`, `IUserAccountRepository`, `IBranchEnrollmentRepository`, `IUserRefreshTokenRepository`, `IJwtTokenGenerator`, `IPasswordHasherService`, `IUserSecurityStampValidator`, `ICanonicalReaderServiceTokenValidator`
  - Catalog: `IProductCategoryRepository`, `IProductRepository`, `IProductUomRepository`, `IProductReorderRuleRepository`
  - Inventory: `IInventoryLocationRepository`, `IInventoryBatchRepository`, `IStockBalanceRepository`, `IInventoryTxnRepository`
  - Integration: `IIdempotencyRepository`, `IOutboxRepository`, `IAuditLogRepository`
  - Sales, Sync & Dashboard: `ISalesOrderRepository`, `ISalesInvoiceRepository`, `ISalesReturnRepository`, `ISyncOutboxRepository`, `ISyncInboxRepository`, `ISyncBranchCursorRepository`, `ISyncSalesFactRepository`, `ISyncPurchasingFactRepository`, `ISyncSnapshotRepository`, `IDashboardOverviewRepository`
  - Purchasing: `ISupplierRepository`, `ISupplierProductRepository`, `IPurchaseOrderRepository`, `IPurchaseReceivingRepository`, `ISupplierPaymentRepository`, `IVendorReturnRepository`

<a id="82-canonical-http-api-specifications-staged-endpoints"></a>
### 8.2 Canonical HTTP API Specifications & Staged Endpoints

All endpoints are versioned under `/api/v1/` with `apps/erp-backend/contracts/openapi.v1.json` as the live-verified Stage 1 + Stage 2 + Stage 3 snapshot (`84` paths, `107` operations, `225` schemas).

| Stage | Status | Canonical Endpoints |
| :-: | :-: | --- |
| **1** | **Live** | `GET /api/v1/canonical/capabilities`, `GET /api/v1/canonical/products`, `GET /api/v1/canonical/inventory`, `POST /api/v1/canonical/configuration/products`, `PUT /api/v1/canonical/configuration/reorder-rules` |
| **2** | **Live** | `GET /api/v1/canonical/sales`, `GET /api/v1/canonical/orders`, `GET /api/v1/canonical/returns` *(no Stage 2 canonical writes; unified `CanonicalOutboxCursor` + `PagedResult<T>`, `CanonicalRead` policy supporting `CanonicalReader` service tokens, `CanonicalWriteResultDto.status = "succeeded"`)* |
| **3** | **Live** | `GET /api/v1/canonical/suppliers`, `GET /api/v1/canonical/purchase-orders`, `POST /api/v1/canonical/purchase-orders/drafts` *(`Cloud`-only; `stage = 3` in `/canonical/capabilities`; `CanonicalRead` for the 2 reads, `CanonicalDraftPoWrite` (`Admin,Pharmacist`) for the draft PO command)* |

#### Live Stage 1 `CanonicalInventoryItemDto` JSON Wire Shape (Verified)

```json
{
  "schema": "canonical.InventoryItem",
  "version": "1.0",
  "organization_id": "11111111-1111-4111-8111-000000000001",
  "branch_id": "11111111-2222-4111-8111-000000000001",
  "product_id": "11111111-5555-4111-8111-000000000001",
  "location_id": "11111111-6666-4111-8111-000000000001",
  "base_uom_code": "TAB",
  "quantity_on_hand_base": 240,
  "available_quantity_base": 240,
  "average_unit_cost_base": 1.25,
  "reorder_point_base": 60,
  "lots": [
    {
      "batch_id": "a7f2c900-1234-5678-9abc-def012345678",
      "batch_number": "BATCH-01",
      "quantity_on_hand_base": 240,
      "available_quantity_base": 240,
      "manufactured_on": "2026-01-01",
      "expires_on": "2027-08-31",
      "quality_status": "AVAILABLE"
    }
  ],
  "updated_at": "2026-11-25T12:00:00+00:00"
}
```

<a id="83-canonical-draft-purchase-order-command"></a>
### 8.3 Canonical Draft Purchase Order Command *(Verified Live As-Built)*

`POST /api/v1/canonical/purchase-orders/drafts` (`CanonicalDraftPoWrite`, `Cloud`-only, `[AllowHeaderIdempotencyKey]`) is implemented live in `CanonicalPurchasingController` + `CanonicalStage3Service` (`CreateDraftPurchaseOrderAsync`) and returns **`201 Created`** (`Location: /api/v1/purchase-orders/{po_id}`) with `CanonicalDraftPurchaseOrderResponse` (`CanonicalWriteResultDto` + created `PurchaseOrderDto`):
- **Typed Request (`CanonicalDraftPurchaseOrderRequest`):** `request_id`, `source_prompt_id` (required non-empty; persisted on `AUDIT_LOG.source_prompt_id`), `idempotency_key?` (header/body), `organization_id?` (validated against `ITenantContext.OrganizationId`, `403` on mismatch), `branch_id`, `supplier_id`, `expected_delivery_date?`, `currency_code?`, `payment_terms_days?`, `notes?`, `lines[]` (`product_id`, `product_uom_id`, `ordered_qty`, `unit_price?`, `discount_percent?`, `tax_rate?`).
- **Automated Pricing & Tax Resolution (`PurchasingPricingHelper`):** When `unit_price` is omitted, `.NET` resolves unit cost in priority order: explicit `SUPPLIER_PRODUCT.last_purchase_price` → `PRODUCT.default_cost_price` → `STOCK_BALANCE` weighted average (else `422 VALIDATION_ERROR`). Tax defaults from active `PRODUCT.tax_rate_percent` when omitted.
- **Zero-Bypass Guarantees:** Validates branch scope (`CanAccessBranch`), active branch & active supplier, duplicate/non-positive/non-sellable lines; forces `PurchaseOrder.Status = DRAFT` (AI cannot approve/order/receive/pay); persists `AuditActorType.AI_ASSISTED` (`action = "PO_DRAFT_AI_CREATED"`) + Outbox event `purchasing.po.created`; the resulting draft PO appears identically in `GET /api/v1/purchase-orders*` for human pharmacist/admin review, editing, and approval.

<a id="84-erp-eventing-transactional-outbox-contract"></a>
### 8.4 ERP Eventing & Transactional Outbox Contract

Verified live implementation (`OutboxService.cs`, `OutboxPublisherWorker.cs`, `LoggingOutboxEventDispatcher.cs`):
- **Atomic Sequencing:** Within the active `IUnitOfWork` transaction, `OutboxService.EnqueueAsync` row-locks `integration."OUTBOX_EVENT_CURSOR"` (`SELECT ... FOR UPDATE`), calls `cursor.AllocateNextSequence(now)`, and inserts `OutboxEvent` (`schema_version = "1.0"`, compact JSON `payload`, `_currentUser.TraceId`, `occurred_at = now`). Rollback reverts both the business rows and the sequence increment—guaranteeing zero gaps.
- **Background Worker (`OutboxPublisherWorker`):** Enabled by default (`Outbox:WorkerEnabled = true`), polls every `5` seconds (`BatchSize = 50`, `MaxPublishAttempts = 10`) under `AllowSystemBypass()` using `FOR UPDATE SKIP LOCKED` ordered by `(organization_id ASC, event_sequence ASC)` against the partial index `IX_OUTBOX_EVENT_pending_org_seq`. Dispatches via `IOutboxEventDispatcher` (live default: `LoggingOutboxEventDispatcher`), calling `MarkPublished(now)` or `RecordPublishFailure(error)` (truncating `last_error` to `500` chars).
- **All 38 Live Emitted Outbox Event Types:**
  - *Identity (11):* `identity.organization.created`, `identity.branch.created`, `identity.branch.updated`, `identity.branch.enrollment_issued`, `identity.branch.enrolled`, `identity.employee.created`, `identity.employee.updated`, `identity.user.created`, `identity.user.updated`, `identity.user.password_reset`, `identity.user.sessions_revoked`
  - *Catalog (8):* `catalog.category.created`, `catalog.category.updated`, `catalog.product.created`, `catalog.product.updated`, `catalog.uom.created`, `catalog.uom.updated`, `catalog.reorderrule.created`, `catalog.reorderrule.updated`
  - *Inventory (3):* `inventory.location.created`, `inventory.location.updated`, `inventory.adjustment.posted`
  - *Sales (3):* `sales.order.completed`, `sales.return.posted`, `sales.return.refund_settled`
  - *Purchasing (13):* `purchasing.supplier.created`, `purchasing.supplier.updated`, `purchasing.supplier_product.upserted`, `purchasing.supplier_product.deleted`, `purchasing.po.created`, `purchasing.po.updated`, `purchasing.po.approved`, `purchasing.po.ordered`, `purchasing.po.cancelled`, `purchasing.po.received`, `purchasing.po.remaining_cancelled`, `purchasing.supplier_payment.recorded`, `purchasing.vendor_return.posted`

<a id="85-authentication-jwt-token-claims-contract"></a>
### 8.5 Authentication & JWT Token Claims Contract

Verified directly against `JwksKeyProvider.cs`, `JwtTokenGenerator.cs`, `IdentityScopeCatalog.cs`, `AuthService.cs`, `UserSecurityStampValidator.cs`, `CanonicalReaderServiceTokenValidator.cs`, `Api/DependencyInjection.cs`, and `AuthorizationPoliciesExtensions.cs`:

- **Signing Algorithm & JWKS:** Asymmetric **RS256** (`RSA.Create(3072)` in `JwksKeyProvider`, `ValidAlgorithms = [RS256]`, `ClockSkew = 30s`). Public key published at anonymous `GET /.well-known/jwks.json` (`application/jwk-set+json`) via `JwksEndpointStartupFilter`. *(Process-scoped RSA key in Dev; persistent KMS/secret-store key rotation tracked as `T-01` before multi-instance production.)*
- **Token Lifetimes:** Access token = **`15 minutes`** (`Cloud`) / **`24 hours`** (`BranchLocal`); Refresh token = **`30 days`** (single-use rotating token family, SHA-256 hashed in `identity."USER_REFRESH_TOKEN"`).
- **BranchLocal Token Pinning:** On `BranchLocal`, `JwtTokenGenerator` requires the enrolled branch ID (from `RuntimeModeProvider` / `IBranchNodeStateStore`), rejects unauthorized users, pins `branch_ids = [enrolledBranchId]`, and downgrades `branch_scope` to `"ASSIGNED"` even for org-wide Admins.
- **Exact 13 JWT Payload Claims Emitted:**

```json
{
  "iss": "PharmacyERP",
  "aud": "PharmacyERP.Api",
  "sub": "550e8400-e29b-41d4-a716-446655440000",
  "employee_id": "550e8400-e29b-41d4-a716-446655440010",
  "username": "pharmacist.main",
  "roles": ["Pharmacist"],
  "organization_id": "550e8400-e29b-41d4-a716-446655440001",
  "branch_scope": "ASSIGNED",
  "branch_ids": ["550e8400-e29b-41d4-a716-446655440002"],
  "scopes": ["inventory:read", "inventory:write", "sales:read", "sales:write", "return:read", "return:write", "purchasing:read", "purchasing:write"],
  "security_stamp": "9a1f2c30-4567-489a-bcde-0123456789ab",
  "iat": 1764000000,
  "exp": 1764000900
}
```

- **Exact Closed `scopes[]` Emitted by Role (`IdentityScopeCatalog.cs`):**
  - `Admin` (`ALL`, `Cloud`): `["user:admin", "inventory:read", "inventory:write", "sales:read", "sales:write", "return:read", "return:write", "purchasing:read", "purchasing:write", "purchasing:admin", "sync:retry"]`
  - `Admin` (`ASSIGNED` or `BranchLocal`): `["user:admin", "inventory:read", "inventory:write", "sales:read", "sales:write", "return:read", "return:write", "purchasing:read", "purchasing:write", "purchasing:admin"]`
  - `Pharmacist`: `["inventory:read", "inventory:write", "sales:read", "sales:write", "return:read", "return:write", "purchasing:read", "purchasing:write"]` *(full POS sales/return parity + Stage 3 Purchasing operations; no `purchasing:admin`)*
  - `Cashier`: `["inventory:read", "sales:read", "sales:write", "return:read", "return:write"]` *(strictly excluded from all Purchasing scopes)*
- **Live Security-Stamp & Service-Token Validation (`JwtBearerEvents.OnTokenValidated`):**
  - Deployment-only `PlatformProvisioner` tokens (`roles: ["PlatformProvisioner"]` with blank `organization_id` and `sub`) bypass user-table lookup and can only reach `PlatformProvisionerOnly`.
  - Read-only `CanonicalReader` service tokens (`token_type = "service"`, exclusive role `"CanonicalReader"`, non-empty `organization_id`, `branch_scope` `ALL` or `ASSIGNED` with >=1 branch, `canonical:read` scope without write/admin/sync scopes, `exp - iat <= 3600s`) are validated by `CanonicalReaderServiceTokenValidator` and can only reach `CanonicalRead` GET endpoints.
  - All tenant user tokens must carry valid `Guid` claims `organization_id`, `sub`, and `security_stamp`, verified via `IUserSecurityStampValidator.ValidateAsync` (`IMemoryCache` `30s` TTL, immediately evicted on password change/reset, deactivation, role/scope/branch update, or revoke-sessions).
- **Exact 12 Authorization Policies (`AuthorizationPoliciesExtensions.cs`):**
  - `AdminOnly`: authenticated + role `Admin`
  - `OrgAdminOnly`: authenticated + role `Admin` + claim `branch_scope = ALL`
  - `PlatformProvisionerOnly`: authenticated + role `PlatformProvisioner`
  - `PosCashierOrAdmin`: authenticated + roles `Cashier`, `Pharmacist`, `Admin`
  - `SalesReadAccess`: authenticated + roles `Admin`, `Pharmacist`, `Cashier`
  - `SalesReturnWriteAccess`: authenticated + roles `Cashier`, `Pharmacist`, `Admin`
  - `SyncAdminOnly`: authenticated + role `Admin` + scope `sync:retry`
  - `CanonicalRead`: authenticated + roles `Admin`, `Pharmacist`, `CanonicalReader`
  - `PurchasingReadAccess`: authenticated + roles `Admin`, `Pharmacist`
  - `PurchasingOperationsAccess`: authenticated + roles `Admin`, `Pharmacist`
  - `PurchasingAdminAccess`: authenticated + role `Admin`
  - `CanonicalDraftPoWrite`: authenticated + roles `Admin`, `Pharmacist`

<a id="86-standard-api-error-contract-validation-envelopes"></a>
### 8.6 Standard API Error Contract & Validation Envelopes

Every error response (controller `Result` failure, `[Authorize]` `401`/`403`, `RuntimeModeGuardMiddleware` `404`, `InvalidModelStateResponseFactory` `400`/`422`, and `ExceptionHandlingMiddleware`) returns `ApiErrorEnvelopeDto`:

```json
{
  "error": {
    "code": "OUT_OF_STOCK",
    "message": "The requested quantity is not currently available.",
    "details": [{ "field": "lines[0].entered_qty", "issue": "available quantity is 3" }],
    "trace_id": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"
  }
}
```

#### Exact Verified ErrorCode Table (`Domain/Enums/ErrorCode.cs` + `ApiResultMapper.cs` + `ExceptionHandlingMiddleware.cs` + `api-error-envelope.schema.json`)

| Code (`12` Enum Members + `1` Fallback) | HTTP Status | Trigger Sources |
| --- | :---: | --- |
| `MALFORMED_REQUEST` | **400** | Broken JSON syntax (`JsonException`/`JsonReaderException`), root `$` / empty body, or missing `Idempotency-Key` (`details: [{ "field": "Idempotency-Key", ... }]`). |
| `UNAUTHORIZED` | **401** | Missing/invalid/expired/revoked JWT (`WWW-Authenticate: Bearer`), failed `security_stamp` check, invalid login/refresh/enrollment/`X-Branch-Enrollment-Token` credentials, refresh-token reuse. |
| `FORBIDDEN` | **403** | Role/policy denial, inactive/locked login account (5-min lockout w/ `Retry-After`), hierarchical user-management violation, `UnauthorizedAccessException`, or `/canonical/*` `organization_id` mismatch. |
| `FORBIDDEN_BRANCH` | **403** | Target `branch_id` outside caller's `branch_scope`/`AuthorizedBranchIds` (or `BranchLocal` login/refresh outside enrolled branch). |
| `NOT_FOUND` | **404** | Missing entity (including cross-tenant entities hidden by `FORCE RLS`), `KeyNotFoundException`, or route blocked by `RuntimeModeGuardMiddleware` / runtime service guard. |
| `CONFLICT` | **409** | Duplicate unique keys, historical UOM/lot-tracking lock, base UOM deactivation, `DbUpdateConcurrencyException`, `LocalNode` not enrolled/Cloud unreachable, `POST /api/v1/local-node/reset` blocked with `pending_outbox_count > 0` after auto-sync drain, or PostgreSQL `40001` / `40P01` / `23505`. |
| `INVALID_STATE_TRANSITION` | **409** | Invalid `OPENING_BALANCE`/`REVERSAL`, mutating non-`DRAFT` sales order, settling already-`REFUNDED` return, or invalid sync retry state. |
| `OUT_OF_STOCK` | **409** | Outgoing adjustment/reversal exceeding `on_hand_qty_base`, or Stage 2 FEFO shortage during `CompleteOrderAsync`. |
| `IDEMPOTENCY_MISMATCH` | **409** | Same `Idempotency-Key` reused with a different `CanonicalJsonHasher` SHA-256 payload hash (or duplicate `operation_id`/`branch_sequence` mismatch). |
| `SYNC_CURSOR_EXPIRED` | **409** | `GET /api/v1/sync/changes` `since_cursor` precedes retained `OUTBOX_EVENT` floor (triggers bootstrap resnapshot). |
| `VALIDATION_ERROR` | **422** | Valid JSON failing type conversion, integer enum value (`allowIntegerValues: false`), DataAnnotations, static Application validators, `ValidationException`, or other `DomainException`. `details[].field` is normalized to `snake_case`. |
| `EXPIRY_POLICY_VIOLATION` | **422** | Expiry or shelf-life policy violation (e.g., `RESTOCK` on expired/quarantined/recalled batch, or Stage 3 receiving shelf life). |
| `"INTERNAL_SERVER_ERROR"` *(string fallback)* | **500** | Unhandled server exception caught by `ExceptionHandlingMiddleware`. |

<a id="87-observability-distributed-tracing-w3c-traceparent"></a>
### 8.7 Observability, Distributed Tracing, W3C Traceparent & Dev Error Logging

- **`TraceparentMiddleware`:** Accepts incoming `traceparent` or `X-Trace-Id` (or generates W3C `00-<32hex>-<16hex>-01`), propagates it to `HttpContext.Items["TraceId"]`, `HttpContext.TraceIdentifier`, `ICurrentUser.TraceId`, `OUTBOX_EVENT.trace_id`, `AUDIT_LOG.trace_id`, `ApiErrorBodyDto.trace_id`, and both `traceparent` & `X-Trace-Id` response headers.
- **`DevRequestErrorLogMiddleware` + `FileDevRequestErrorLogWriter` (Development, Non-Test Hosts):** Buffers responses and appends thread-safe JSONL entries to `logs/dev-requests.log` (or `DevRequestErrorLog:FilePath`) for every HTTP status `>= 400` or caught exception (including `RuntimeMode`, `OrganizationId`, `BranchId`, `UserId`, `Role`, `BranchScope`, `DurationMs`, `PostgresException.SqlState`, response body truncated at `2000` chars, stack trace truncated at `4000` chars). Never logs authorization headers, tokens, or passwords.

<a id="88-erp-api-consumer-contract"></a>
### 8.8 ERP API Consumer Contract

- **Strict `snake_case` Wire Format:** All JSON request/response properties, `[FromQuery]` parameters, and `ApiErrorDetailDto.field` values use `snake_case`.
- **String-Only Enums & Native JSON Decimals (`D-01`):** Enums serialize/deserialize strictly by exact C# member name (integers rejected with `422`); all money, quantity, cost, tax, and conversion values use native JSON numbers.
- **Uniform Offset Pagination (`D-02`, `D-03`):** All standard ERP lists (including `GET /api/v1/inventory/balances`) accept `page = 1`, `page_size = 25` (`1..200`, `422` out-of-range) and return `PagedResult<T>`. Unpaginated array/singleton endpoints include `GET /api/v1/products/{id}/uoms`, `GET /api/v1/products/{id}/suppliers`, `GET /api/v1/purchase-orders/summary`, `GET /api/v1/sales-returns/eligible-approvers`, `GET /api/v1/sales-invoices/summary`, `GET /api/v1/dashboard/overview`, `GET /api/v1/products/resolve-barcode`, and `GET /api/v1/local-node/status`.
- **Idempotency Protocol (`[AllowHeaderIdempotencyKey]`):** All **44** body-bearing mutating commands accept `Idempotency-Key` via HTTP header or body `idempotency_key` (trimmed header takes precedence); **3** header-only commands (`enrollment-tokens`, `revoke-sessions`, and `DELETE /api/v1/suppliers/{id}/products/{productId}`) require the HTTP `Idempotency-Key` header (**47** idempotent operations total); blank in both returns `400 MALFORMED_REQUEST`; `> 100` chars returns `422 VALIDATION_ERROR`.
- **Idempotency Payload Hashing (`CanonicalJsonHasher`):** Compact canonical JSON (`WhenWritingNull`, `UnsafeRelaxedJsonEscaping`, recursively ordinal-sorted object keys, normalized decimals stripping trailing zeros via `/ 1.000000000000000000000000000000000m` `"G29"` so `10.0` == `10.00`), hashed with SHA-256 lowercase 64-char hex.

<a id="89-consolidated-cross-stage-rules"></a>
### 8.9 Consolidated Cross-Stage Rules

All Stage 1, Stage 2, and Stage 3 cross-stage rules from Blueprint `v1.1` §8.9 are **physically verified** in migrations, EF configurations, triggers, and PostgreSQL integration tests across all **`38` tables**:
- **Verified in Stage 1, Stage 2 & Stage 3:** Organization-aware composite Alternate Keys and `DeleteBehavior.Restrict` FKs across all **38 tables**; `FORCE ROW LEVEL SECURITY` on all **38 tables**; `ComplexProperty` prefixed `address_*` columns (`A-01`); `USER_ACCOUNT` sole account store with `SecurityStamp` and `5`-minute lockout; `USER_REFRESH_TOKEN` rotation & family reuse revocation; deterministic UUIDv5 `INVENTORY_BATCH` IDs + partial unique indexes; `NON-LOT` sentinel batch; base-UOM normalized `INVENTORY_TXN_LINE` with active Stage 3 FKs (`purchase_order_line_id`, `vendor_return_line_id`, `supplier_invoice_no`); `POSTED` ledger + Stage 2 & Stage 3 financial document immutability & deferred source-line ownership triggers (**`21` PostgreSQL triggers total** + `AUDIT_LOG`); location-and-batch 4-decimal `AwayFromZero` WAC + Stage 3 cent-residual landed cost allocation; `Organization.TimeZoneId` business-date expiry, 14-day sales return window, and receiving shelf-life validation (`422 EXPIRY_POLICY_VIOLATION`); closed `SUPPLIER_PAYMENT.method = 'CASH'` and PO 7-state lifecycle; `SYNC_OUTBOX`/`SYNC_INBOX` atomic deduplication across all **`7` `SyncOperationType`s (`0..6`)** and head-of-line conflict blocking; full-history branch bootstrap (`8` collections); production-safe `AdminOnly` `POST /api/v1/local-node/reset` (`fn_purge_branch_local_node_data` covering all 38 tables); and row-locked `OUTBOX_EVENT_CURSOR`.

---
<a id="9-security-governance-audit-architecture"></a>
## 9. Security, Governance & Audit Architecture

<a id="91-security-architecture-controls"></a>
### 9.1 Security Architecture & Controls

| Area | Live Stage 1 + Stage 2 + Stage 3 Implementation |
| --- | --- |
| **Authentication** | RS256 asymmetric JWTs issued by `JwtTokenGenerator` (`JwksKeyProvider` 3072-bit RSA + `GET /.well-known/jwks.json`). Sole account table `identity."USER_ACCOUNT"` via `PasswordHasherService` (PBKDF2) + `TenantUserStore`. Refresh tokens hashed (`bytea` SHA-256), rotating per family with full-family reuse revocation (`30`-day TTL). |
| **Immediate Session Revocation** | `UserAccount.SecurityStamp` (`uuid`) verified on every authenticated user request in `JwtBearerEvents.OnTokenValidated` via `UserSecurityStampValidator` (`30s` `IMemoryCache`, immediately evicted on password change/reset, home-branch transfer, deactivation, role/scope/branch update, or `POST /users/{id}/revoke-sessions`). |
| **Multi-Tenancy & PostgreSQL RLS** | Global EF query filter (`OrganizationId`) + `ENABLE` and `FORCE ROW LEVEL SECURITY` (`tenant_isolation_policy`) on all **`38/38` live tables**. `UnitOfWork` binds transaction-local `set_config('app.organization_id', ..., true)`. `TenantRlsConnectionInterceptor` rejects commands without an active transaction or tenant context. `DatabaseSecurityStartupCheck` aborts startup if the DB user is `SUPERUSER`/`BYPASSRLS` or any tenant table lacks `FORCE RLS`. |
| **Least-Privilege DB Roles & Immutability** | `erp_migrator` owns all **6 schemas** and executes all **9 EF migrations**; runtime `erp_app` has `NOSUPERUSER NOBYPASSRLS NOCREATEROLE NOCREATEDB`, `SELECT, INSERT` ONLY on `AUDIT_LOG`, `SALES_INVOICE_LINE`, `SALES_PAYMENT`, `SALES_REFUND`, `SALES_RETURN_LINE`, and `SUPPLIER_PAYMENT`, `SELECT, INSERT, UPDATE` (no `DELETE`) on `SYNC_INBOX` and `SALES_INVOICE`, and column-level `UPDATE (refund_status, refund_amount)` on `SALES_RETURN` — backed by **`21` PostgreSQL immutability & deferred ownership triggers** (including `SUPPLIER_PAYMENT` append-only, `POSTED` `VENDOR_RETURN`/`VENDOR_RETURN_LINE` immutability, and deferred source-line ownership triggers on `INVENTORY_TXN`, `INVENTORY_TXN_LINE`, `VENDOR_RETURN`, and `VENDOR_RETURN_LINE`). `integration.fn_purge_branch_local_node_data(uuid, uuid)` is `SECURITY DEFINER`, `erp_migrator`-owned, with `REVOKE ALL FROM PUBLIC`, `GRANT EXECUTE TO erp_app`, and Cloud-hub & pending-outbox safety guards across all **38 tables**. |
| **Role Hierarchy & Branch Scope** | `OrgAdminOnly` (`Admin` + `branch_scope=ALL`) required for `POST /api/v1/branches` and toggling `Branch.IsActive`. `SyncAdminOnly` (`Admin` + `sync:retry` on `Cloud`) required for sync conflict retry. `PurchasingAdminAccess` (`Admin`) required for supplier/catalog writes, PO approval, and supplier payments (plus configurable receiving override `Admin`). `UserManagementAuthorizer` prevents self-escalation/self-deactivation and restricts `ASSIGNED` Admins. `BranchLocal` pins every JWT to the enrolled branch and `branch_scope = ASSIGNED`. |
| **Lockout & Secrets Hygiene** | `5` failed logins trigger **`5`-minute** lockout (returning `403 FORBIDDEN` + `Retry-After` + `error.details[]`). `PlatformProvisionerOnly` and `CanonicalReader` service tokens cannot mutate tenant business data. Connection strings, passwords, private RSA keys, JWTs, refresh tokens, and `runtime_credential` are never logged. |

#### Verified Role & Endpoint-Group Authorization Matrix (All 107 Live Operations Across Stage 1–3)

*(All rows additionally enforce tenant isolation, branch access `CanAccessBranch`, and `ERP_RUNTIME_MODE` guards.)*

| Endpoint Group | `PlatformProvisioner` | `CanonicalReader` | `Admin` (`ALL`) | `Admin` (`ASSIGNED`) | `Pharmacist` | `Cashier` |
| --- | :-: | :-: | :-: | :-: | :-: | :-: |
| `POST /api/v1/organizations` *(S1)* | **Allow** | Deny | Deny | Deny | Deny | Deny |
| `POST /api/v1/branches` *(S1)* | Deny | Deny | **Allow** | Deny (`OrgAdminOnly`) | Deny | Deny |
| `PATCH /api/v1/branches/{id}` & `enrollment-tokens` *(S1)* | Deny | Deny | **Allow** | Authorized branches (`is_active` toggle denied) | Deny | Deny |
| `GET /api/v1/branches` & `/{id}` *(S1, D-06)* | Deny | Deny | **Allow** (all) | Authorized branches | Authorized branches | Authorized branches |
| `GET/POST/PATCH /api/v1/employees` *(S1, D-06)* | Deny | Deny | **Allow** | Authorized branches | **Deny** | **Deny** |
| `/api/v1/users*` *(S1)* | Deny | Deny | **Allow** (except own role/scope/active) | Non-Admin/non-ALL users in authorized branches | Deny | Deny |
| `POST /api/v1/auth/change-password` *(S2, Cloud)* | Deny | Deny | **Allow** (self) | **Allow** (self) | **Allow** (self) | **Allow** (self) |
| Catalog/Category/UOM/Reorder Reads + `resolve-barcode` *(S1/S2)* | Deny | Deny | **Allow** | **Allow** | **Allow** | **Allow** |
| Catalog/Category/UOM/Reorder Writes *(S1, Cloud)* | Deny | Deny | **Allow** | **Allow** (branch-checked for reorder) | **Allow** (branch-checked for reorder) | Deny |
| `GET /inventory/locations`, `/batches`, `/balances`, `/summary` *(S1/S2)* | Deny | Deny | **Allow** | Authorized branches | Authorized branches | Authorized branches |
| `GET /api/v1/inventory/transactions` *(S1, D-06)* | Deny | Deny | **Allow** | Authorized branches | Authorized branches | **Deny** *(protects `unit_cost_base`)* |
| `POST/PATCH /inventory/locations` (Cloud) & `POST /inventory/adjustments` (BranchLocal) *(S1)* | Deny | Deny | **Allow** | Authorized branches | Authorized branches | Deny |
| `GET /api/v1/dashboard/overview` *(S2)* | Deny | Deny | **Allow** | Authorized branches | Authorized branches | Authorized branches |
| `GET /canonical/{products,inventory,sales,orders,returns,suppliers,purchase-orders}` *(S1–S3, Cloud)* | Deny | **Allow** (scoped) | **Allow** | Authorized branches | Authorized branches | **Deny** |
| `POST /canonical/configuration/products`, `PUT .../reorder-rules` *(S1, Cloud)* | Deny | **Deny** | **Allow** | Authorized branches | Authorized branches | Deny |
| `POST /api/v1/canonical/purchase-orders/drafts` *(S3, Cloud, `CanonicalDraftPoWrite`)* | Deny | **Deny** | **Allow** | Authorized branches | Authorized branches | **Deny** |
| POS Orders / Checkout / Invoices / Returns / Deferred Refunds *(Live S2)* | Deny | Deny | **Allow** | Authorized branches | **Allow** (full POS & return parity; no self-approve) | **Allow** (no self-approve) |
| `POST /api/v1/local-node/sync-now` *(Live S2, BranchLocal)* | Deny | Deny | **Allow** | Authorized branch | **Allow** | **Deny** |
| `POST /api/v1/local-node/reset` *(Live S2, BranchLocal, Prod-enabled)* | Deny | Deny | **Allow** | Authorized branch (`AdminOnly`) | **Deny** | **Deny** |
| Sync Retry `POST /sync/operations/{id}/retry` *(Live S2, Cloud)* | Deny | Deny | **Allow** (`sync:retry` + reason) | Deny | Deny | Deny |
| Suppliers, Supplier-Products, `GET .../suppliers` Reads *(S3, Both)* | Deny | Deny | **Allow** | **Allow** | **Allow** | **Deny** |
| Suppliers & Supplier-Products Writes *(S3, Cloud, `PurchasingAdminAccess`)* | Deny | Deny | **Allow** | **Allow** | **Deny** | **Deny** |
| Purchase Orders Reads & Summary *(S3, Both)* | Deny | Deny | **Allow** | Authorized branches | Authorized branches | **Deny** |
| PO Create (`POST`), Draft Edit (`PATCH`), Cancel, Order *(S3, Cloud, `PurchasingOperationsAccess`)* | Deny | Deny | **Allow** | Authorized branches | Authorized branches | **Deny** |
| PO Approve `POST /purchase-orders/{id}/approve` *(S3, Cloud, `PurchasingAdminAccess`)* | Deny | Deny | **Allow** | Authorized branches | **Deny** | **Deny** |
| PO Receive & Cancel-Remaining *(S3, BranchLocal, `PurchasingOperationsAccess`)* | Deny | Deny | **Allow** | Authorized branch | **Allow** *(unless `RequireAdminOverrideForReceiving`)* | **Deny** |
| Supplier Payments `GET` *(S3, Both)* / `POST` *(S3, Cloud, `PurchasingAdminAccess`)* | Deny | Deny | **Allow** | Authorized branches | `GET` **Allow** / `POST` **Deny** | **Deny** |
| Vendor Returns `GET` *(Both)* / Create, Patch, Cancel, Post *(S3, BranchLocal, `PurchasingOperationsAccess`)* | Deny | Deny | **Allow** | Authorized branches | Authorized branch | **Deny** |

<a id="92-ai-write-restrictions-policy-engine-boundary"></a>
### 9.2 AI Write Restrictions & Policy Engine Boundary

- Every AI-assisted write flows through an allow-listed typed Canonical command (`POST /api/v1/canonical/configuration/products` and `PUT /api/v1/canonical/configuration/reorder-rules` in Stage 1; `POST /api/v1/canonical/purchase-orders/drafts` in Stage 3).
- `AuditLog` domain constructor (`src/PharmacyERP.Domain/Entities/Integration/AuditLog.cs`) strictly enforces that `AuditActorType.AI_ASSISTED` **MUST** supply both non-null `actor_user_id` (from authenticated JWT) and non-whitespace `source_prompt_id` (else throws `MissingSourcePromptIdException`).
- Strictly disallowed for AI: raw SQL, stock-balance writes, inventory adjustment/posting, cashier sales, invoices, payments, returns, receipts, or supplier transmissions.

<a id="93-system-of-record-audit-logging-integrationaudit_log"></a>
### 9.3 System of Record Audit Logging (integration.AUDIT_LOG)

Verified physical table `integration."AUDIT_LOG"` (§5.3 table #20): `audit_log_id uuid PK`, `organization_id uuid`, `branch_id uuid NULL`, `actor_user_id uuid NULL`, `actor_employee_id uuid NULL`, `actor_type varchar(20)` (`USER` \| `SYSTEM` \| `AI_ASSISTED`), `action varchar(80)`, `entity_schema varchar(63)`, `entity_name varchar(100)`, `entity_id uuid`, `source_prompt_id varchar(100) NULL`, `before_data jsonb NULL`, `after_data jsonb NULL`, `trace_id varchar(100)`, `created_at timestamptz`.

Protected by two independent layers:
1. PostgreSQL trigger `trg_audit_log_immutable` (`BEFORE UPDATE OR DELETE FOR EACH ROW`) raising an exception on any mutation.
2. PostgreSQL least-privilege grants (`REVOKE ALL` + `GRANT SELECT, INSERT` for `erp_app`).

---

<a id="10-testing-quality-verification-release-gates"></a>
## 10. Testing, Quality Verification & Release Gates

<a id="101-backend-testing-strategy"></a>
### 10.1 Backend Testing Strategy & Verified Results

| Layer | Live Tooling & Test Suites | Verified Coverage |
| --- | --- | --- |
| **Unit Tests** (`tests/PharmacyERP.UnitTests/`) | `xUnit 2.9.3`, `Moq 4.21.0`, EF Core InMemory `10.0.13` (**`2,417` test methods** covering Stage 1 + Stage 2 + Stage 3) | Domain invariants across all 6 schemas (`Identity`, `Catalog`, `Inventory`, `Integration`, `Sales`, `Purchasing` incl. `PurchaseOrderFinancialCalculator` & `SupplierProduct`), Application services (POS checkout, FEFO, returns, deferred refunds, suppliers/catalog, PO lifecycle, one-step receiving, supplier payments, vendor returns, canonical Stage 3 draft PO, sync push/pull/retry, dashboard, GS1 barcode parser, local-node activation & reset), `SyncPullServiceFullHistoryTests`, `LocalNodeResetAutoSyncTests`, validators, `CanonicalJsonHasher`, middlewares, EF configurations, JWT/security-stamp/service tokens, `TenantContext`, `UnitOfWork`. |
| **Integration & Contract Tests** (`tests/PharmacyERP.IntegrationTests/`) | `Microsoft.AspNetCore.Mvc.Testing 10.0.13` (`CustomWebApplicationFactory`) + `ThrowawayPostgresDatabaseProvisioner` on live PostgreSQL with `erp_it_app` inheriting `erp_app` & `FORCE RLS` (**`317` test methods**) | `ContractsArtifactSyncTests` (live Swagger tree-equal to `contracts/openapi.v1.json`, `84` paths, `107` ops, `225` schemas, `24` wire enums, `18` `201+Location` endpoints, `stage: 3` capabilities, `api-error-envelope.schema.json`, `canonical-capabilities.schema.json`, and root `../../contracts/openapi.erp.yaml` parity), `IdentityEndpointsTests`, `CatalogEndpointsTests`, `InventoryEndpointsTests`, `SalesEndpointsTests`, `SyncEndpointsTests`, `LocalNodeEndpointsTests`, `SuppliersEndpointsTests`, `SupplierProductsEndpointsTests`, `PurchaseOrdersEndpointsTests`, `PurchaseReceivingEndpointsTests`, `SupplierPaymentsEndpointsTests`, `VendorReturnsEndpointsTests`, `CanonicalPurchasingEndpointsTests`, `BranchSyncApplierBootstrapInventoryIntegrationTests`, `BranchBootstrapFullHistoryIntegrationTests`, `SyncAndLocalNodeProductionDecommissionTests`, `TenantRlsIsolationTests`, `IdempotencyAndOutboxAtomicityTests`, `InventoryConcurrencyAndImmutabilityTests`. |
| **Compilation Gate** | `dotnet build PharmacyERP.sln --no-restore` | **0 Error(s), 0 C# compiler warnings** across all 6 projects (`net10.0`) *(note: NuGetAudit may emit transitive `NU1903` for `Microsoft.Bcl.Cryptography 10.0.2` / `GHSA-jhxf-6qff-p2jg` in offline/strict zero-warning runs)* |
| **Total Automated Suite** | `dotnet test PharmacyERP.sln --no-build` | **`2,734 / 2,734` test methods (`2,417` Unit + `317` Integration, `0` Failed, `0` Skipped)** verified cleanly against live PostgreSQL. |

#### Verified Stage 3 Multi-Agent Audit & Final Benchmark (`17_STAGE3_MULTI_AGENT_AUDIT_FINDINGS.md` & `18_STAGE3_FINAL_BENCHMARK_REPORT.md` — `2026-12-13`)

- **Multi-Agent Security, Concurrency & Contract Audit (`17_STAGE3_MULTI_AGENT_AUDIT_FINDINGS.md`):** Identified **`22` findings** (`S3A-001`..`S3A-022`), all **`22/22 [FIXED]`**, culminating in `20261213162728_AddStage3AuditSqlHardening` (bringing `FORCE RLS` to `38/38` tables, triggers to `21`, `erp_app` `REVOKE UPDATE, DELETE` on `SUPPLIER_PAYMENT`, deferred source-ownership triggers on `INVENTORY_TXN` & `VENDOR_RETURN`, and `fn_purge_branch_local_node_data` coverage to all `38` tables).
- **Stage 3 Final Production Benchmark (`18_STAGE3_FINAL_BENCHMARK_REPORT.md`):** Executed against live Stage 3 Cloud + BranchLocal binaries on PostgreSQL with `erp_it_app` (`NOSUPERUSER NOBYPASSRLS`, `FORCE RLS` on `38/38` tables) — **`GO` Readiness Verdict**, **`0 P0`**, **`0 P1`**, **`3,466+` HTTP requests**, **`0` `5xx`**, **`0` `40P01` deadlocks**, **`0` cross-tenant/branch leaks**, **`0 / 591` ledger reconciliation mismatches**:
  - **Scenario 1 (Concurrent `BranchLocal` Receiving Races & Idempotency):** 16-worker overshipment contention + concurrent landed-cost cent-residual allocation + `20` identical `Idempotency-Key` retries + expiry rejection (`422`) — exact residual allocation and zero overshipment (`p95 <= 179.40ms`).
  - **Scenario 2 (Concurrent Cloud Supplier Payment Races):** 16-worker competing `POST /api/v1/supplier-payments` against single PO balance — strict serialization via `FOR UPDATE`, exact `payment_status` progression, `0` overpayments (`p95 = 75.56ms`).
  - **Scenario 3 (Concurrent `BranchLocal` Vendor Return `POST` Races):** 16-worker oversell contention on received stock & receipt lines — strict `FOR UPDATE` serialization (`409` on exhausted stock, `p95 = 48.35ms`).
  - **Scenario 4 (`POST /api/v1/canonical/purchase-orders/drafts` Mixed Load + Sync Rehydration):** Parallel AI-draft creations + sync rehydration (`p95 = 115.69ms`, `AUDIT_LOG.actor_type = AI_ASSISTED` preserved).
  - **Scenario 5 (End-to-End 2-DB Self-Enrollment, Sync Round-Trip `Ops 4..6` & Node Reset):** Verified `SUPPLIER_PAYMENT_RECORDED` (`4`), `PURCHASE_RECEIPT_POSTED` (`5`), `VENDOR_RETURN_POSTED` (`6`), idempotent reset re-activation, and full 38-table purge.
  - **Scenario 6 (16-Worker Read SLA on `50K+` Seeded Purchasing Rows after `ANALYZE`):** All **`11` Stage 3 read endpoints** passed `< 150ms` `p95` (`16.02ms–50.36ms`, `0` sequential scans on large tables).

#### Historical Stage 2 Final Benchmark (`16_STAGE2_FINAL_BENCHMARK_REPORT.md` — `2026-12-07`)
- **`GO` Readiness Verdict** across **`13,851` live HTTP requests** (`0` `5xx`, `0` deadlocks, `0 / 713` ledger mismatches, `542.65 req/s` mixed load, `251.87 req/s` pure read SLA).

#### Historical Stage 1 Stress Benchmark (`09_STAGE1_100K_PRODUCTION_BENCHMARK_REPORT.md`)
- **`100,000` live HTTP requests** @ 48 virtual clients (`270.52 req/s`, `0` HTTP `500`s, `0 / 240` ledger mismatches across `7,311` `POSTED` txns, `0` sequence gaps across `11,320` `OUTBOX_EVENT` rows, `0` idempotency replay divergences across `3,000` concurrent replays).

<a id="102-development-phases-cumulative-erd-dependency-rules"></a>
### 10.2 Development Phases & Cumulative ERD Dependency Rules

- **Phase 0–2 (Stage 1 — COMPLETE & VERIFIED):** Contracts, Wave 0 foundation, Identity, Catalog, Inventory Ledger, Integration, `48` baseline operations, `20` RLS tables, `2` migrations, `100K` benchmark passed.
- **Phase 3 (Stage 2 + UX Hardening + Full-History Bootstrap & Node Reset — COMPLETE & VERIFIED):** POS orders (`Cashier`/`Pharmacist`/`Admin`), invoices, cash payments, sales returns/deferred refunds, offline sync, `LocalNode` self-enrollment, full-history branch bootstrap hydration, production-safe `AdminOnly` node reset, dashboard overview, GS1 barcode resolution, Stage 2 canonical reads & unified `CanonicalOutboxCursor` (`76` cumulative ops, `31` RLS tables, `5` Stage 1+2 migrations + Stage 3 `fn_purge` upgrade, `13,851`-req benchmark **`GO`**).
- **Phase 4–5 (Stage 3 & Final Consolidation — COMPLETE & VERIFIED):** Suppliers (`SUPPLIER`), supplier catalog (`SUPPLIER_PRODUCT`), 7-state Purchase Orders (`DRAFT`..`CLOSED`), one-step receiving with pro-rata landed costs & WAC, cash supplier payments, vendor returns, `SyncOperationType` `4..6`, Stage 3 canonical API (`stage: 3`), **`38` `FORCE RLS` tables**, **`107` live HTTP operations**, **`9` cumulative migrations**, **`21` PostgreSQL triggers**, **`2,734/2,734` passing tests**, and `18_STAGE3_FINAL_BENCHMARK_REPORT.md` **`GO`**.

**Backend ERD Dependency Rule:** Stage 1, Stage 2, and Stage 3 form the unified live cumulative schema (**`38` tables across `6` schemas** via **`9` additive migrations** in `src/PharmacyERP.Infrastructure/Persistence/Migrations/`).

<a id="103-backend-critical-path-analysis"></a>
### 10.3 Backend Critical Path Analysis

All three MVP stages (**Stage 1 Foundation**, **Stage 2 POS Sales & Offline Sync**, and **Stage 3 Purchasing, Receiving, Payments & Vendor Returns**) plus Unified Contract Synchronization (`ContractsArtifactSyncTests`, `contracts/openapi.v1.json`, `../../contracts/openapi.erp.yaml`) are **100% implemented, security-audited, benchmarked (`GO`), and verified against live PostgreSQL**. Remaining roadmap items are strictly post-Stage 3 production platform extensions (§13.2: persistent KMS/PEM JWKS rotation `T-01`, SaaS billing/subscriptions, and OS/Docker `BranchLocal` 1-click installer packaging).

<a id="104-cross-stage-release-checklist-verification-gates"></a>
### 10.4 Cross-Stage Release Checklist & Verification Gates

| Gate | Status | Acceptance Criteria |
| --- | :-: | --- |
| **Stage 1** | **PASSED & VERIFIED** | Clean `erp_db` migration succeeds; `0` build warnings; `ContractsArtifactSyncTests` green; `FORCE RLS` verified on all `20` core tables; `100K` stress benchmark passed (`0` errors, `0` ledger mismatches). |
| **Stage 2** | **PASSED & VERIFIED** | Draft orders do not reserve stock; checkout atomically posts invoice/payment/FEFO stock/outbox/sync; 14-day return policy, unit-based lines & deferred refunds traceable; `LocalNode` self-enrollment, full-history bootstrap, production-safe `AdminOnly` reset & offline sync deduplicate & block on conflicts; `31` RLS tables & `76` cumulative ops verified; `13,851`-req benchmark **`GO`**. |
| **Stage 3** | **PASSED & VERIFIED** | PO totals/payments/landed costs reconcile with exact cent-residual allocation; one-step partial receiving posts `PURCHASE_RECEIPT` ledger & WAC; `422 EXPIRY_POLICY_VIOLATION` enforced; vendor returns cap at available received stock & `FOR UPDATE` serialize; AI draft PO visible in normal PO API; `38/38` `FORCE RLS` tables, `21` triggers, `9` migrations, `107` ops (`ContractsArtifactSyncTests`), `2,734/2,734` tests (`dotnet test PharmacyERP.sln`), and `3,466+`-req benchmark **`GO`**. |

<a id="105-application-service-design-rule"></a>
### 10.5 Application Service Design Rule

Every Application write service explicitly injects `IUnitOfWork`, `ITenantContext`, `ICurrentUser`, `IDateTimeProvider`, `IAuditLogger`, `IIdempotencyService`, and `IOutboxService` via constructor DI, returns `Result` / `Result<T>` for all expected business outcomes, executes every **read** inside `BeginTransactionAsync` → query → `RollbackTransactionAsync(CancellationToken.None)`, and executes every **write** inside `BeginTransactionAsync` → idempotency check → mutations + audit + outbox + idempotency persist → `CommitTransactionAsync`.

---

<a id="11-deployment-infrastructure-operational-baseline"></a>
## 11. Deployment, Infrastructure & Operational Baseline

<a id="111-container-service-deployment-architecture"></a>
### 11.1 Container & Service Deployment Architecture

```mermaid
flowchart TB
  subgraph Cloud["Cloud ERP (ERP_RUNTIME_MODE=Cloud)"]
    NGINX["HTTPS Reverse Proxy"] --> ERPAPI[".NET 10.0 PharmacyERP.Api (:5001 / :8080)"]
    ERPAPI --> ERPDB[("Shared PostgreSQL erp_db\nerp_app / FORCE RLS (38 tables)")]
  end
  subgraph Branch["Each Branch (ERP_RUNTIME_MODE=BranchLocal)"]
    POS["Branch POS / Web Client"] --> LOCALAPI[".NET 10.0 PharmacyERP.Api (:5002 / :8080)\nSelf-Enrolled LocalNode"]
    LOCALAPI --> LOCALDB[("Branch-Local PostgreSQL\nSame 9-Migration Chain")]
  end
  LOCALAPI <-->|"POST /local-node/activate -> /branch-enrollment\nPOST /sync/operations & GET /sync/{bootstrap,changes}"| ERPAPI
```

`apps/erp-backend/Dockerfile` builds a multi-stage `.NET 10.0` container (`mcr.microsoft.com/dotnet/sdk:10.0` → `mcr.microsoft.com/dotnet/aspnet:10.0`, `EXPOSE 8080`, `ENTRYPOINT ["dotnet", "PharmacyERP.Api.dll"]`).

<a id="112-cloud-and-branch-local-delivery-baseline"></a>
### 11.2 Cloud and Branch-Local Delivery Baseline

**Verified Configuration Keys & Environment Variables:**
- `ConnectionStrings:DefaultConnection` *(required at startup — empty value throws `InvalidOperationException`)*: runtime connection using least-privilege `erp_app`.
- `ERP_MIGRATOR_CONNECTION`: design-time / EF migration connection using `erp_migrator` (`DesignTimePharmacyDbContextFactory.cs`).
- `ERP_RUNTIME_MODE`: `Cloud` (default) or `BranchLocal`.
- `ENROLLED_BRANCH_ID`: optional static `Guid` override; when omitted on `BranchLocal`, `RuntimeModeProvider` reads from encrypted `IBranchNodeStateStore` populated by `POST /api/v1/local-node/activate`.
- `Sync:CloudBaseUrl`: default Cloud hub URL used by `LocalNodeActivationService` and `BranchSyncBackgroundWorker`.
- `Jwt:Issuer` (default `"PharmacyERP"`), `Jwt:Audience` (default `"PharmacyERP.Api"`).
- `Outbox:WorkerEnabled`: `bool` (default `true`).
- `Cors:AllowedOrigins`: string array (default `["*"]`).
- `DevSeed:Enabled`: `bool` (`true` on Cloud Dev; `false` on BranchLocal demo so local DB hydrates via `/sync/bootstrap`).
- `DevRequestErrorLog:FilePath`: optional override for Development JSONL error log (defaults to `apps/erp-backend/logs/dev-requests.log`).

Local onboarding and dual-node demo startup are automated via `apps/erp-backend/setup-local-db.ps1`, `apps/erp-backend/start-dual-demo.ps1`, `apps/erp-backend/provision-demo-org.ps1`, and `src/PharmacyERP.Infrastructure/Persistence/Security/provision_db_roles.sql`.

<a id="113-backend-repository-structure-artifact-layout"></a>
### 11.3 Backend Repository Structure & Artifact Layout

Verified live layout inside `apps/erp-backend/`:

```text
apps/erp-backend/
├── PharmacyERP.sln / PharmacyERP.slnx
├── Dockerfile
├── setup-local-db.ps1 / start-dual-demo.ps1 / provision-demo-org.ps1
├── README.md / PROJECT-COMPLETE-GUIDE.md / FRONTEND_TEST_DATA_GUIDE.md
├── contracts/
│   ├── openapi.v1.json                              (OpenAPI 3.0.4 — 84 paths, 107 ops, 225 schemas)
│   ├── README.md                                    (Authoritative live wire contract)
│   └── schemas/                                     (Synced w/ ../../contracts/schemas/{...,purchasing.json})
│       ├── api-error-envelope.schema.json
│       └── canonical-capabilities.schema.json
├── src/
│   ├── PharmacyERP.Domain/                          (38 entities, 28 enums, 2 value objects)
│   ├── PharmacyERP.Application/                     (Identity, Catalog, Inventory, Integration, Sales, Purchasing, Sync, Dashboard, LocalNode)
│   ├── PharmacyERP.Infrastructure/                  (6 DbContext partials, 38 configs, 9 migrations, 2 workers)
│   └── PharmacyERP.Api/                             (26 controllers / 106 actions + JWKS = 107 HTTP operations)
├── tests/
│   ├── PharmacyERP.UnitTests/                       (2,417 test methods)
│   └── PharmacyERP.IntegrationTests/                (317 test methods)
├── docs/                                            (Stage task specs & per-developer reports)
├── logs/
│   └── dev-requests.log                             (Dev-only JSONL error diagnostics)
└── _audit_docs/
    ├── 01_master_spec/
    │   ├── ERP-Backend-Blueprint-v1.1.md            (Frozen historical baseline — untouched)
    │   └── ERP-Backend-Blueprint-v1.2.md            (This code-verified Master Specification)
    ├── 02_planned_tasks/                            (Historical Stage 1 task specs)
    ├── 03_actual_docs/                              (Stage 1 as-built developer decision logs)
    ├── 04_audit_reports/                            (Stage 1, Stage 2 & Stage 3 audits/benchmarks, 15_FRONTEND_INTEGRATION_HANDOFF_STAGE2_FINAL.md, STAGE2_FULL_HISTORY_BOOTSTRAP_AND_NODE_RESET_HANDOFF.md, 17_STAGE3_MULTI_AGENT_AUDIT_FINDINGS.md, 18_STAGE3_FINAL_BENCHMARK_REPORT.md)
    └── STAGE1_APPROVED_BASELINE.md
```

---

<a id="12-risks-and-open-architectural-decisions"></a>
## 12. Risks and Open Architectural Decisions

<a id="121-technical-risks-and-mitigations"></a>
### 12.1 Technical Risks and Mitigations

| Risk / Live Stage 1 Tracked Item | Severity | Mitigation / Tracked Resolution |
| --- | :-: | --- |
| **`T-01`: Ephemeral In-Memory RSA Key (`JwksKeyProvider`)** | High (Prod) | Stage 1 generates a process-scoped 3072-bit RSA key on boot. Before production or multi-instance horizontal scaling, load persistent keys from host secret store/KMS with overlapping `kid` rotation and compromised-`kid` revocation. |
| **`T-02`: Dual Cross-Module Interfaces (`I*` + `I*2`) & Empty Utility Stubs** | Low | `INonLotBatchInitializer2`, `IProductInventoryUsageChecker2`, and 0-byte placeholder files (`IdentityRoles.cs`, `ApiFieldPathNormalizer.cs`, `CanonicalFeedCursor.cs`) remain for Stage 1 compatibility. Stage 2/3 code must inject only `INonLotBatchInitializer` and `IProductInventoryUsageChecker`. |
| **`T-03` / `API-DIFF-011` / `API-DIFF-012` / `DTO-DIFF-034`** | **Resolved (Stage 2)** | All 5 canonical read endpoints now use `CanonicalOutboxCursor` + `PagedResult<T>`; `CanonicalReader` service tokens are validated by `CanonicalReaderServiceTokenValidator`; `CanonicalWriteResultDto.status` emits `"succeeded"` (`CanonicalWriteStatuses.Succeeded`). |
| **`T-04`: `UnitOfWork`-Only RLS Binding Discipline** | Medium | `TenantRlsConnectionInterceptor` enforces active transaction + bound tenant, relying on `UnitOfWork.BeginTransactionAsync` to run `set_config`. All services must use `IUnitOfWork` (never raw `DbContext.Database.BeginTransactionAsync`). |
| **Inventory Location Deactivation Guard** | Low-Med | Live `InventoryLocationService.UpdateAsync` allows `is_active = false` without checking existing non-zero stock or default-location status. Add stock/default-location guard if business operations require blocking deactivation of stocked locations. |
| **Contract Drift** | High (Mitigated) | Eliminated by `ContractsArtifactSyncTests` running inside `dotnet test`, asserting exact tree equality with `contracts/openapi.v1.json`, JSON schemas, and root `../../contracts/openapi.erp.yaml` on every PR. |
| **Branch Offline Sync Edge Cases & Device Loss** *(Stage 2 Mitigated)* | High | Mitigated via contiguous `branch_sequence`, immutable `SYNC_INBOX` conflict head + `trg_prevent_sync_inbox_result_code_mutation`, `SyncCanonicalJson` SHA-256 verification, encrypted `IBranchNodeStateStore`, and rehearsed branch-local backups. |

<a id="122-open-architectural-decisions"></a>
### 12.2 Open & Resolved Architectural Decisions

#### Resolved & Locked in Stage 1 (`11_STAGE1_CONTRACT_ALIGNMENT_DECISIONS.md` & `STAGE1_APPROVED_BASELINE.md`)

| ID | Topic | Locked Decision |
| :-: | --- | --- |
| **`D-01`** | Decimal wire format | Native JSON `number` across all endpoints. |
| **`D-02`** | Standard ERP list pagination | Offset pagination (`page = 1`, `page_size = 25`, `1..200`, `422` invalid) returning `PagedResult<T>` with `total_count`. |
| **`D-03`** | `GET /api/v1/inventory/balances` | Paginated via `PagedResult<StockBalanceDto>` with additive `row_version` (`GET /products/{id}/uoms` remains raw `ProductUomDto[]`). |
| **`D-04`** | `LoginResponse` metadata | Returns `access_token`, `access_token_expires_at`, `refresh_token`, `user: CurrentUserDto`, plus `token_type`, `issuer`, `audience`, `key_id`. |
| **`D-05`** | `GET /api/v1/auth/me` & runtime discovery | Flat `CurrentUserDto` with additive `runtime_mode` (`"Cloud"` \| `"BranchLocal"`), alongside public `GET /api/v1/canonical/capabilities`. |
| **`D-06`** | Stage 1 RBAC boundaries | `GET /inventory/transactions` & `GET /canonical/inventory` → `Admin,Pharmacist`; `GET /employees*` → `AdminOnly`; `GET /branches*` → `[Authorize]` (scoped to `AuthorizedBranchIds`). |
| **`A-01`..`A-10`** | Approved Stage 1 design adjustments | `ComplexProperty` `Address` (`A-01`), `IStartupFilter` JWKS (`A-02`), explicit read transactions (`A-03`), hardened `app.system_bypass` (`A-04`), 24h `BranchLocal` JWT (`A-05`), public `/canonical/capabilities` (`A-06`), fail-closed fallback usage checker (`A-07`), conservative `ChangeBaseUom` (`A-08`), `[AllowHeaderIdempotencyKey]` (`A-09`), `CanonicalJsonHasher` (`A-10`). |

#### Remaining Open Deployment / Product Decisions

| Decision | Options | Recommendation | Impact |
| --- | --- | --- | --- |
| Cloud hosting target | AWS / Azure / GCP / DigitalOcean / single VM | Provider-agnostic Docker Compose / managed PostgreSQL | Low — deployment scripts only |
| Persistent RSA/JWKS key store (`T-01`) | KMS / Key Vault / encrypted mounted PEM | Managed KMS or encrypted volume with `kid` overlap | High before multi-instance prod |
| Outbox transport beyond Stage 1 | Keep `LoggingOutboxEventDispatcher` vs Redis Streams / message broker | Plug into existing `IOutboxEventDispatcher` only when event consumers require push delivery | Low — clean DI seam already exists |
| Regulatory / controlled-substance rules | Generic retail pharmacy inventory vs prescription/controlled-drug tracking | Generic retail pharmacy inventory for MVP | Low-Medium |

---

<a id="13-scope-review-deferred-material"></a>
## 13. Scope Review, Deferred Material & Planned Platform Extensions

Deferred capabilities remain outside the core 3-stage MVP: multi-terminal/HA POS per branch, cashier shifts & cash-drawer reconciliation, supplier invoice matching, vendor-return supplier credit accounting, controlled-drug/prescription workflows, third-party ERP connector marketplaces, double-entry general ledger, inter-branch stock transfers, and Brain-internal prompts/models/storage. *(Note: `SUPPLIER_PRODUCT` sourcing links, lead times, and preferred-supplier catalog management WERE delivered live in Stage 3.)*

<a id="131-pending-product-or-architecture-decisions"></a>
### 13.1 Pending Product or Architecture Decisions

Proposals `P-01` through `P-08` from Blueprint `v1.1` remain **unapproved simplifications**. Specifically, **`P-01` through `P-07` were explicitly rejected in `STAGE1_APPROVED_BASELINE.md` §1.2 and remain implemented and enforced in Stage 1**:
- **`P-01` (Retained):** `integration."OUTBOX_EVENT"` and `integration."OUTBOX_EVENT_CURSOR"` remain mandatory and live.
- **`P-02` (Retained):** `identity."BRANCH_ENROLLMENT"` remains mandatory and live (extended with `runtime_credential_hash` in Stage 2).
- **`P-03` (Retained):** `inventory."INVENTORY_TXN".status` (`DRAFT`/`POSTED`/`CANCELLED`) remains mandatory and enforced by immutability triggers.
- **`P-04` (Retained):** `product_uom_id`, `entered_qty`, and `conversion_snapshot` on `inventory."INVENTORY_TXN_LINE"` remain mandatory and live.
- **`P-05` (Retained):** `REVERSAL` transaction type and `reverses_inventory_txn_id` self-FK remain mandatory and live.
- **`P-06` (Retained):** Case-sensitive, untrimmed `batch_number` with deterministic UUIDv5 remains mandatory and live.
- **`P-07` (Retained):** `catalog."PRODUCT".base_uom_code` synchronized with `catalog."PRODUCT_UOM".is_base` remains mandatory and live.
- **`P-08` (Verified Live in Stage 2 & Stage 3):** `SALES_REFUND.invoice_id` and `SUPPLIER_PAYMENT.supplier_id` remain required composite FK columns unless separately approved.

<a id="132-planned-platform-extensions-post-stage-3-saas-readiness"></a>
### 13.2 Planned Platform Extensions (Post-Stage 3 / SaaS Readiness)

The following planned platform extensions sit **above** the 3-stage Pharmacy ERP core without breaking Stage 1–3 invariants, schema keys, or RLS boundaries. Future implementation prompts should bind directly to the live hooks listed below:

#### Extension 1: Self-Service SaaS Subscriptions, Plans & Automated Tenant Provisioning
- **Goal:** Replace manual deployment-only tenant creation with self-service pharmacy onboarding, subscription plan tiers (branch/user seat limits, Brain AI feature entitlements), billing webhooks (Stripe/Paymob/Fawry), trial expiry, and automated tenant suspension/reactivation.
- **Exact Live Integration Hooks in `apps/erp-backend/`:**
  1. **Provisioning Entry Point:** Automate invocation of `POST /api/v1/organizations` (or `IOrganizationProvisioningService.ProvisionOrganizationAsync`) using a dedicated internal `PlatformProvisioner` service identity (`AuthorizationPoliciesExtensions.PlatformProvisionerOnly`), preserving idempotent atomic creation of `ORGANIZATION` + `OUTBOX_EVENT_CURSOR` + initial `BRANCH` + default `INVENTORY_LOCATION`s + founding `EMPLOYEE` & `Admin` (`ALL`).
  2. **Tenant Lifecycle & Enforcement:** Hook subscription suspension/reactivation into `identity."ORGANIZATION".is_active` (`Organization.Deactivate()` + additive `Reactivate()`), which `AuthService.LoginAsync` already enforces via `GetActiveByCodeAsync`, plus an additive subscription-entitlement guard on `BranchService.CreateAsync` (max branches) and `UserService.CreateAsync` (max seats).
  3. **Schema & RLS Isolation:** Place billing/plan tables in a new `billing` schema (`SUBSCRIPTION_PLAN`, `ORGANIZATION_SUBSCRIPTION`, `SUBSCRIPTION_INVOICE`, `BILLING_WEBHOOK_EVENT`) using `PharmacyDbContext.Billing.cs` and tenant-scoped `organization_id` + `FORCE ROW LEVEL SECURITY` (keeping platform-global plan catalog read-only to `erp_app`).
  4. **Audit & Events:** Leverage `OUTBOX_EVENT` (`identity.organization.created`) and `AUDIT_LOG` (`AuditActorType.SYSTEM`) for billing lifecycle reconciliation.

#### Extension 2: Automated `BranchLocal` Installer Bundle *(Runtime Self-Enrollment Live in Stage 2)*
- **Status:** In-app **Self-Enrolling `LocalNode`** (`GET /api/v1/local-node/status`, `POST /api/v1/local-node/activate`, `POST /api/v1/local-node/sync-now`, `POST /api/v1/local-node/reset`) is **live in Stage 2** (`LocalNodeActivationService`, DataProtection-encrypted `IBranchNodeStateStore`, dynamic `RuntimeModeProvider` refresh, automatic full-history `GET /api/v1/sync/bootstrap` hydration, and production-safe `AdminOnly` decommission reset via `POST /api/v1/local-node/reset`).
- **Remaining Post-Stage 3 Scope:** OS/Docker 1-click installer packaging (`provision_db_roles.sql` + EF migration runner), KMS/PEM persistent RS256 key provisioning (`T-01`), and automated scheduled credential rotation/encrypted disaster-recovery backup orchestration.
