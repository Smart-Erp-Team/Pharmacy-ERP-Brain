# الدليل الهندسي الشامل للمشروع — PharmacyERP Backend (`Project Complete Guide`)

> **هدف هذا الملف:** هذا هو **المرجع التعليمي والهندسي الكامل** لكل سطر كود وكل قرار معماري وأمني تم بناؤه في **`apps/erp-backend/`** عبر **Stage 1** و**Stage 2** (بما في ذلك المبيعات والمرتجعات وردود النقدية المؤجلة ومحرك المزامنة والتفعيل الذاتي لفرع `LocalNode` وحزمة `Full-History Bootstrap` وإعادة التعيين الآمنة للإنتاج `/local-node/reset` وتحسينات `UX Hardening`) و**Stage 3 (المشتريات والموردين والاستلام الميداني ومرتجعات الموردين والـ Canonical Purchasing)**، مكتوب بتسلسل منطقي مبسّط ورسومات توضيحية دقيقة، بحيث أي عضو في الفريق يقرأه من الأول للآخر يفهم **إحنا بنينا إيه، وليه بنيناه بالطريقة دي، وإيه المشكلة اللي كل جزء بيحلها**، ويكون جاهز للتشغيل والتكامل مع الـ Frontend والـ AI Brain أو التوسع لـ **Stage 4+ (SaaS / Billing)** بثقة كاملة.

---

## بطاقة الحالة الحالية للمشروع (Live Verified Snapshot — Stage 1 + Stage 2 + Stage 3 As-Built)

| المعيار | الحالة الفعلية المؤكدة في الكود |
| :--- | :--- |
| **الـ Tech Stack** | `.NET 10.0` · `ASP.NET Core` · `EF Core 10.0.13` · `Npgsql 10.0.3` · `Swashbuckle 10.3.0` · `PostgreSQL 18.6` |
| **المعمارية** | `Wave 0 Clean-Root Onion Architecture` (`4` مشاريع أساسية + `2` مشاريع اختبارات) |
| **قاعدة البيانات** | قاعدة بيانات موحّدة (`erp_db` على `Cloud` + قاعدة محلية لكل فرع `BranchLocal`) · **`6` Schemas** (`identity`, `catalog`, `inventory`, `integration`, `sales`, `purchasing`) · **`38` جدول Tenant-Bound** · **`9` Migrations موحّدة** |
| **الحماية والعزل والـ Triggers** | `ENABLE + FORCE ROW LEVEL SECURITY` على **الـ `38` جدول بالكامل** + أقل صلاحيات (`erp_app` بـ `NOSUPERUSER NOBYPASSRLS`) + `DatabaseSecurityStartupCheck` + **`21` PostgreSQL Triggers** لمنع التلاعب بالدفتر والفواتير والمرتجعات ومدفوعات الموردين وسجل التدقيق + `fn_purge_branch_local_node_data` (`38` جدول) |
| **الـ API Endpoints** | **`107` Live HTTP Endpoints** (`26` Controller بإجمالي `106` Action + `GET /.well-known/jwks.json`) عبر `84` مسار في `contracts/openapi.v1.json` · **`225` OpenAPI Schemas** · **`12` Authorization Policies** · نظام ثنائي التشغيل (`Cloud` / `BranchLocal`) مع `stage: 3` Canonical Capabilities |
| **حالة البناء (Build)** | **`0 Error(s), 0 Warning(s)`** |
| **الاختبارات الآلية** | **`2,734` Test Methods** (`2,417` Unit Tests + `317` Integration Tests على PostgreSQL حقيقي، `0 Failed`, `0 Skipped`) + مطابقة كاملة للعقود عبر `ContractsArtifactSyncTests` |
| **اختبارات الأداء والتحمّل** | **Stage 1 (`09_`):** `100,000` طلب (`0` HTTP `500`) · **Stage 2 (`16_`):** `13,851` طلب (`542.65 req/s`, **`GO`**) · **Stage 3 Final Benchmark (`18_` — `2026-12-13`):** **`3,466+` طلب HTTP** عبر `6` سيناريوهات حقيقية (سباقات استلام وتوزيع تكاليف، سباق سداد الموردين، سباق مرتجعات الموردين، `AI Draft PO`، دورة مزامنة `Ops 4..6` وتصفير العقدة، وقراءات `< 51ms p95` على `+50K` صف) بـ **`GO` (`0 P0`, `0 P1`, `0` HTTP `500`, `0` Deadlocks, `0/591` فروقات دفترية)** |

---

## خريطة قراءة الدليل (الفهرس المتسلسل)

1. **[الفصل 1: الصورة الكبيرة — إحنا بنبني إيه أصلاً؟](#الفصل-1-الصورة-الكبيرة--إحنا-بنبني-إيه-أصلاً)**
2. **[الفصل 2: المعمارية وتنظيم المشروع — من أول سطر كود (Onion + Wave 0)](#الفصل-2-المعمارية-وتنظيم-المشروع--من-أول-سطر-كود-onion--wave-0)**
3. **[الفصل 3: رحلة الـ HTTP Request من الباب للداتابيز (Middleware Pipeline & Dual Runtime)](#الفصل-3-رحلة-الـ-http-request-من-الباب-للداتابيز-middleware-pipeline--dual-runtime)**
4. **[الفصل 4: قاعدة البيانات وعزل الصيدليات — Multi-Tenancy & PostgreSQL RLS](#الفصل-4-قاعدة-البيانات-وعزل-الصيدليات--multi-tenancy--postgresql-rls)**
5. **[الفصل 5: موديول Identity & Auth (الهوية، الفروع، الحظر 5 دقائق، وتغيير كلمة المرور)](#الفصل-5-موديول-identity--auth-الهوية-الفروع-الحظر-5-دقائق-وتغيير-كلمة-المرور)**
6. **[الفصل 6: موديول Catalog & Multi-UOM + Egyptian GS1 Barcode](#الفصل-6-موديول-catalog--multi-uom--egyptian-gs1-barcode)**
7. **[الفصل 7: موديول Inventory & Immutable Ledger (المخزون، الدفتر، والفلاتر السيرفرية)](#الفصل-7-موديول-inventory--immutable-ledger-المخزون-الدفتر-والفلاتر-السيرفرية)**
8. **[الفصل 8: موديول Sales, FEFO Checkout, Returns & Deferred Cash Refunds (Stage 2)](#الفصل-8-موديول-sales-fefo-checkout-returns--deferred-cash-refunds-stage-2)**
9. **[الفصل 9: محرك المزامنة الأوفلاين، التفعيل الذاتي للفرع `LocalNode`، وIntegration & Dashboard](#الفصل-9-محرك-المزامنة-الأوفلاين-التفعيل-الذاتي-للفرع-localnode-وintegration--dashboard)**
10. **[الفصل 10: الاختبارات، رحلة الـ Audit، ونتائج الأداء النهائية (Stage 1 + Stage 2 + Stage 3)](#الفصل-10-الاختبارات-رحلة-الـ-audit-ونتائج-الأداء-النهائية-stage-1--stage-2--stage-3)**
11. **[الفصل 11: موديول المشتريات الكامل (`Stage 3: Purchasing`) + جاهزية ما بعد المرحلة الثالثة](#الفصل-11-موديول-المشتريات-الكامل-stage-3-purchasing--جاهزية-ما-بعد-المرحلة-الثالثة)**
12. **[الفصل 12: آلية عمل الـ AI وإدارة المراحل (`Stage 3, 4, 5+`) عبر `.agent/`](#الفصل-12-آلية-عمل-الـ-ai-وإدارة-المراحل-stage-3-4-5-عبر-agent)**

---

# الفصل 1: الصورة الكبيرة — إحنا بنبني إيه أصلاً؟

قبل ما ندخل في أي كود، لازم نسأل السؤال الأهم: **ليه مشروع `PharmacyERP` مش مجرد تطبيق CRUD عادي؟**

لأن نظام صيدليات حقيقي (Enterprise Multi-Tenant Pharmacy ERP) بيواجه **7 تحديات حقيقية في أرض الواقع**، وكل قرار هندسي في **Stage 1 وStage 2 وStage 3** اتعمل عشان يحل تحدي منهم:

| # | التحدي الحقيقي في الصيدليات | الحل الهندسي الموجود فعلياً في الكود |
| :---: | :--- | :--- |
| **1** | **أكثر من سلسلة صيدليات على نفس السيرفر (`Multi-Tenancy`):** ممنوع صيدلية A تشوف دواء أو فاتورة أو رصيد أو أمر شراء لصيدلية B حتى لو مبرمج نسي `WHERE`! | عزل من **5 طبقات دفاع** آخرها `PostgreSQL FORCE ROW LEVEL SECURITY` على **38/38 جدول** مع دور `erp_app` (`NOSUPERUSER NOBYPASSRLS`). |
| **2** | **انقطاع الإنترنت في الفروع (`Offline-First / Dual Runtime`):** الكاشير والصيدلي في الفرع لازم يبيعوا ويستلموا بضاعة ويعالجوا مرتجعات حتى لو الإنترنت مقطوع. | نفس الكود يشتغل بوضع **`Cloud`** (إدارة مركزية + موردين وأوامر شراء + مدفوعات + مزامنة + Canonical) ووضع **`BranchLocal`** (POS + مخزون + مرتجعات + استلام أوامر شراء + مرتجعات موردين + `LocalNode` تفعيل وإعادة تعيين آمنة) مع طابور `SYNC_OUTBOX` / `SYNC_INBOX`. |
| **3** | **الدواء ليه تشغيلة وتاريخ صلاحية (`Batch / FEFO / GS1`):** لازم نبيع الأقرب للانتهاء أولاً (`FEFO`) ونمنع استلام دواء قرب ينتهي أو بيع المنتهي، ونقرأ باركود الدواء المصري ثنائي الأبعاد (`GS1 DataMatrix`). | `InventoryBatch` بمعرّف حتمي (`Deterministic UUIDv5`) + `NON-LOT` + `FefoAllocationService` + فحص `min_remaining_shelf_days` عند الاستلام (`422 EXPIRY_POLICY_VIOLATION`) + `Gs1BarcodeParser`. |
| **4** | **وحدات القياس المتعددة ومتوسط التكلفة (`Multi-UOM & WAC`):** الصيدلية تشتري بالعلبة (`BOX`) مع تكلفة شحن إضافية وتبيع بالشريط (`STRIP`) أو القرص (`TAB`) أو ترجع أي كمية. | توحيد كل حركات الدفتر على **وحدة الأساس (`Base UOM`)** بدقة `numeric(18,4)`، توزيع نسبي للتكاليف الإضافية بباقي السنت الحتمي، وتحديث المتوسط المرجح للتكلفة (`WAC`) تلقائياً عند `PURCHASE_RECEIPT`. |
| **5** | **الرقابة المالية والدوائية (`Immutability & Separation of Duties`):** ممنوع حذف أو تعديل فاتورة صادرة أو حركة مخزون `POSTED` أو سداد مورد أو سجل تدقيق، ولازم فصل المهام في الاعتماد. | `21` PostgreSQL Trigger + `REVOKE UPDATE/DELETE` على `erp_app` + عكس الحركات عبر `REVERSAL` + قيود اعتماد المرتجع + `Admin`-only لاعتماد أوامر الشراء والمدفوعات. |
| **6** | **تأجيل رد النقدية عند المرتجع (`Deferred Cash Refunds`):** أحياناً المريض يرجّع دواءً الآن ويستلم المبلغ لاحقاً أو عبر نقطة الكاشير. | دعم `issue_cash_refund = false` على `POST /sales-returns` ثم التسوية لاحقاً عبر `POST /sales-returns/{id}/refund` بضمان Trigger واحد-الاتجاه (`NOT_REFUNDED -> REFUNDED`). |
| **7** | **التكامل مع الذكاء الاصطناعي (`AI Brain`) والـ Frontend:** منع تكرار العمليات عند ضعف الشبكة، وتوحيد واجهات القراءة واقتراح مسودات الشراء بدون تجاوز البشر. | `IdempotencyRecord` (`44` body + `3` header-only = `47`)، `38` حدث `OutboxEvent`، `7` واجهات قراءة Canonical موحدة على `CanonicalOutboxCursor`، و`3` كتابات AI مراقبة (`configuration/*` و`purchase-orders/drafts` بوضع `DRAFT` فقط). |

## الرسم المعماري العام للمنظومة (`Cloud :5001` ↔ `BranchLocal :5002`)

```mermaid
flowchart LR
    FE["Frontend Web / POS\n(apps/erp-frontend)"]
    BRAIN["AI Brain Service\n(apps/brain)"]

    subgraph CLOUD["Cloud Hub (ERP_RUNTIME_MODE=Cloud)"]
        C_API["PharmacyERP.Api (107 Endpoints Contract)\n- Org, Branch, Employee, User, Catalog & Supplier Admin\n- Cloud PO Lifecycle (DRAFT/APPROVE/ORDER/CANCEL) & Cash Payments\n- Full-History Sync Engine (/api/v1/sync/*, Ops 0..6)\n- 7 Canonical Reads + 3 AI Writes (stage: 3)"]
        C_DB[("Cloud PostgreSQL (erp_db)\n6 Schemas · 38 FORCE RLS Tables\nRole: erp_app (NOBYPASSRLS)")]
        C_API --> C_DB
    end

    subgraph BRANCH["BranchLocal Edge Node (ERP_RUNTIME_MODE=BranchLocal)"]
        B_API["PharmacyERP.Api\n- /api/v1/local-node/{status,activate,sync-now,reset (Prod AdminOnly)}\n- Branch Auth (24h Token, ASSIGNED Scope)\n- POS Orders, FEFO Checkout, Sales Returns & Refunds\n- Inventory Adjustments, PO Receiving, Cancel-Remaining & Vendor Returns"]
        B_DB[("Branch PostgreSQL\nSame 9-Migration Schema + SYNC_OUTBOX (Ops 0..6)")]
        B_API --> B_DB
    end

    FE -- "Cloud Requests (JWT + Idempotency-Key)" --> C_API
    FE -- "POS & Branch Requests (JWT + Idempotency-Key)" --> B_API
    BRAIN -- "Canonical APIs (CanonicalReader / JWKS)" --> C_API
    B_API <-- "POST /branch-enrollment & /sync/operations\nGET /sync/bootstrap (8 collections) & /sync/changes" --> C_API
```

---

# الفصل 2: المعمارية وتنظيم المشروع — من أول سطر كود (`Onion + Wave 0`)

## 2.1 الطبقات الأربع متحدة المركز

الاعتمادية (`Dependency`) تمشي **للداخل فقط**: `Domain` ← `Application` ← `Infrastructure` ← `Api`.

```mermaid
flowchart TD
    API["PharmacyERP.Api\n(26 Controllers / 106 Actions + JWKS = 107 Ops, 12 Policies, Middlewares)"]
    INFRA["PharmacyERP.Infrastructure\n(PharmacyDbContext + 6 Partials, 38 Configs, 9 Migrations, RLS, 21 Triggers, Workers, LocalNode)"]
    APP["PharmacyERP.Application\n(9 Feature Slices, Services, DTOs, Static Validators, Interfaces, Result<T>)"]
    DOM["PharmacyERP.Domain\n(38 Entities, 28 Enums, Address, DeterministicBatchIdGenerator, 8 Exception Files)"]

    API --> APP
    API --> INFRA
    INFRA --> APP
    INFRA --> DOM
    APP --> DOM
```

### دور كل طبقة في الكود الحي:
1. **`PharmacyERP.Domain`:** `38` كيان عبر `6` Schemas (`Identity`, `Catalog`, `Inventory`, `Integration`, `Sales`, `Purchasing`)، مع `28` Enum، و`Address` و`DeterministicBatchIdGenerator`، و`8` ملفات استثناءات (`DomainException` + `7` موديولات)، و**صفر** اعتماد على EF Core أو ASP.NET Core.
2. **`PharmacyERP.Application`:** `9` حزم ميزات (`Identity`, `Catalog`, `Inventory`, `Integration`, `Sales`, `Purchasing`, `Sync`, `Dashboard`, `LocalNode`) + `Common` (`Result<T>`, `PagedResult<T>`, `ApiErrorEnvelopeDto`, `CanonicalJsonHasher`, `CanonicalOutboxCursor`, واجهات Cross-Module). التحقق (`Validation`) مكتوب يدوياً بـ Static Validators سريعة بدون `FluentValidation`.
3. **`PharmacyERP.Infrastructure`:** `PharmacyDbContext` (مع `6` Partial Classes)، `38` ملف `IEntityTypeConfiguration<T>`، `9` Migrations، `UnitOfWork`، `TenantRlsConnectionInterceptor`، `DatabaseSecurityStartupCheck`، `JwksKeyProvider`، `UserSecurityStampValidator`، `BranchSyncAuthenticator`، `CanonicalReaderServiceTokenValidator`، `BranchNodeStateStore` (مشفر بـ DataProtection)، وWorkers الخلفية (`OutboxPublisherWorker`, `BranchSyncBackgroundWorker`)، و`DevDatabaseSeeder` (+ `.Stage3.cs`).
4. **`PharmacyERP.Api`:** `26` Controller (موزعة على `32` ملف `.cs` باستخدام Partial Controllers للمبيعات والمرتجعات وأوامر الشراء)، `ApiResultMapper`، `[AllowHeaderIdempotencyKey]` (`47` عملية)، و`12` سياسة صلاحيات.

## 2.2 استراتيجية "Wave 0 Clean Root Files"
- **`src/PharmacyERP.Api/Program.cs`** يظل ثابتاً لا يُلمس — التسجيلات تتم في `DependencyInjection.cs` والملفات الموديولية (`DependencyInjection.Sales.cs`, `DependencyInjection.Stage2.cs`, `DependencyInjection.Purchasing.cs`, إلخ)، والـ Pipeline في `MiddlewareExtensions.cs`، و`GET /.well-known/jwks.json` عبر `JwksEndpointStartupFilter`.
- **`src/PharmacyERP.Infrastructure/Persistence/Database/PharmacyDbContext.cs`** يظل ثابتاً لا يُلمس — مجموعات `DbSet<T>` تضاف في Partial Classes (`.Identity.cs`, `.Catalog.cs`, `.Inventory.cs`, `.Integration.cs`, `.Sales.cs`, `.Purchasing.cs`)، والـ `OnModelCreating` يكتشف كل الـ Configurations تلقائياً ويفرض Global Tenant Filter و`DeleteBehavior.Restrict`.

## 2.3 نمط `Result<T>` وأكواد الأخطاء (`12` `ErrorCode` + `INTERNAL_SERVER_ERROR`)

كل الأخطاء المتوقعة ترجع عبر `Result` / `Result<T>` وتُحوّل عبر `ApiResultMapper` إلى `ApiErrorEnvelopeDto` بـ **`snake_case`** وأرقام JSON أصلية وEnums نصية فقط (`allowIntegerValues: false`):

| `ErrorCode` | HTTP Status | متى يُستخدم؟ |
| :--- | :---: | :--- |
| `MALFORMED_REQUEST` | `400` | JSON مكسور نحوياً، جسم فارغ، أو غياب `Idempotency-Key` في Header وBody معاً |
| `UNAUTHORIZED` | `401` | توكن مفقود/منتهي/مسحوب (`SecurityStamp`)، بيانات دخول غلط، أو `X-Branch-Enrollment-Token` غير صالح |
| `FORBIDDEN` | `403` | رفض الدور/السياسة، حساب غير نشط أو مقفول (`5` دقائق مع `Retry-After`)، أو عدم تطابق `organization_id` في `/canonical/*` |
| `FORBIDDEN_BRANCH` | `403` | الفرع خارج صلاحيات المستخدم أو خارج الفرع المفعّل على `BranchLocal` |
| `NOT_FOUND` | `404` | الكيان غير موجود (أو مخفي بـ `FORCE RLS`)، أو المسار غير متاح في وضع التشغيل الحالي (`Cloud` vs `BranchLocal`) |
| `CONFLICT` | `409` | تكرار Unique Key، قفل UOM/Lot-Tracking التاريخي، تضارب `row_version`، `LocalNode` غير مفعّل/السحابة غير متاحة، أو `40001`/`40P01`/`23505` |
| `INVALID_STATE_TRANSITION` | `409` | `OPENING_BALANCE`/`REVERSAL` غير صالح، تعديل طلب ليس `DRAFT`، تسوية مرتجع `REFUNDED` بالفعل، أو Sync Retry خارج رأس الطابور |
| `OUT_OF_STOCK` | `409` | سحب مخزون يتجاوز المتاح أو نقص FEFO عند إتمام البيع (`CompleteOrderAsync`) |
| `IDEMPOTENCY_MISMATCH` | `409` | إعادة استخدام `Idempotency-Key` بحمولة مختلفة |
| `SYNC_CURSOR_EXPIRED` | `409` | مؤشر `GET /api/v1/sync/changes` أقدم من نافذة الاحتفاظ في `OUTBOX_EVENT` (يتطلب إعادة تهيئة بـ `bootstrap`) |
| `VALIDATION_ERROR` | `422` | فشل تحقق الحقول، Enum رقمي، Pagination، أو قواعد النطاق (`details[].field` بـ `snake_case`) |
| `EXPIRY_POLICY_VIOLATION` | `422` | مخالفة الصلاحية (مثل `RESTOCK` لتشغيلة منتهية/محجوزة، أو في Stage 3 مدة صلاحية التوريد) |
| `INTERNAL_SERVER_ERROR` | `500` | خطأ خادم غير متوقع يلتقطه `ExceptionHandlingMiddleware` |

---

# الفصل 3: رحلة الـ HTTP Request (`Middleware Pipeline & Dual Runtime`)

```mermaid
flowchart TD
    REQ["Incoming HTTP Request"] --> JWKS["0. JwksEndpointMiddleware (IStartupFilter)\nGET /.well-known/jwks.json"]
    JWKS --> DEVLOG["1-2. Swagger (Dev) + DevRequestErrorLogMiddleware\n(Captures >=400 & Exceptions to logs/dev-requests.log)"]
    DEVLOG --> EX["3. ExceptionHandlingMiddleware -> ApiErrorEnvelopeDto"]
    EX --> TRACE["4. TraceparentMiddleware (W3C traceparent + X-Trace-Id)"]
    TRACE --> CORS["5. UseCors (DefaultCorsPolicy - Preflight OPTIONS)"]
    CORS --> MODE["6. RuntimeModeGuardMiddleware\n(Cloud vs BranchLocal -> 404 NOT_FOUND)"]
    MODE --> HTTPS["7. UseHttpsRedirection"]
    HTTPS --> AUTH["8. UseAuthentication\n(RS256 JWT + SecurityStamp + CanonicalReaderValidator)"]
    AUTH --> TENANT["9. TenantResolutionMiddleware (organization_id -> ITenantContext)"]
    TENANT --> AUTHZ["10. UseAuthorization (12 Policies + Unified 401/403 Envelope)"]
    AUTHZ --> CTRL["11. AllowHeaderIdempotencyKey + Thin Controller -> Service -> UoW + RLS"]
```

### خريطة `RuntimeModeGuardMiddleware` الحية (`Cloud` vs `BranchLocal`)

- **متاح دائماً في الوضعين:** `GET /api/v1/canonical/capabilities`, `GET /.well-known/jwks.json`, `POST /api/v1/auth/{login,refresh,logout}`, `GET /api/v1/auth/me`, وجميع استعلامات `GET` للكتالوج والفروع والمستخدمين والموظفين والمخزون والمبيعات والفواتير والمرتجعات والموردين وأوامر الشراء ومدفوعات الموردين ومرتجعات الموردين ولوحة التحكم (`/dashboard/overview`).
- **`Cloud`-Only (يرجع `404` على `BranchLocal`):**
  - كل العمليات على: `/api/v1/organizations*`, `/api/v1/canonical/*` (ما عدا `/capabilities`), `/api/v1/branch-enrollment*`, `/api/v1/sync*`.
  - عمليات الكتابة (غير `GET/HEAD/OPTIONS`) على: `/api/v1/auth/change-password`, `/api/v1/product-categories*`, `/api/v1/products*`, `/api/v1/inventory/locations*`, `*/reorder-rule`, `/api/v1/branches*`, `/api/v1/users*`, `/api/v1/employees*`, `/api/v1/suppliers*` (بما فيها `PUT/DELETE .../products/*`), `/api/v1/supplier-payments*`, ومسارات دورة حياة الشراء السحابية (`/api/v1/purchase-orders`, `PATCH`, `cancel`, `approve`, `order`).
- **`BranchLocal`-Only (يرجع `404` على `Cloud`):**
  - كل العمليات على: `/api/v1/local-node` و`/api/v1/local-node/*`.
  - عمليات الكتابة (غير `GET/HEAD/OPTIONS`) على: `/api/v1/inventory/adjustments`, `/api/v1/sales-orders*`, `/api/v1/sales-returns*` (بما فيها `/refund`), `POST /api/v1/purchase-orders/*/receive`, `POST /api/v1/purchase-orders/*/cancel-remaining`, و`/api/v1/vendor-returns*`.

---

# الفصل 4: قاعدة البيانات وعزل الصيدليات — `Multi-Tenancy`, `FORCE RLS` & `Triggers`

## 4.1 جدار الحماية ذو الـ 5 طبقات
1. **Layer 1 (`TenantResolutionMiddleware`):** استخراج `organization_id` حصرياً من JWT موقّع (أو من بيانات `LocalNode` المفعّل محلياً).
2. **Layer 2 (`EF Core Global Query Filter`):** تطبيق فلتر `OrganizationId` أوتوماتيكياً على كل الـ 38 كيان.
3. **Layer 3 (`UnitOfWork` Transaction-Local):** تنفيذ `SELECT set_config('app.organization_id', @orgId, true)` (`is_local = true`) في كل معاملة قراءة أو كتابة.
4. **Layer 4 (`TenantRlsConnectionInterceptor`):** رفض أي أمر SQL يخرج بدون Transaction نشطة أو بدون Tenant/SystemBypass.
5. **Layer 5 (`PostgreSQL FORCE RLS` + `erp_app` + `DatabaseSecurityStartupCheck`):** تفعيل `ENABLE` و`FORCE ROW LEVEL SECURITY` على **38/38 جدول** ومنع التشغيل لو المستخدم `SUPERUSER` أو `BYPASSRLS`.

## 4.2 الخريطة التراكمية لقاعدة البيانات (`6 Schemas · 38 Tables`)

| الـ Schema | الجداول الحية (`38` جدول) | عدد الجداول |
| :--- | :--- | :---: |
| **`identity`** | `ORGANIZATION`, `BRANCH`, `EMPLOYEE`, `USER_ACCOUNT`, `USER_BRANCH_ACCESS`, `BRANCH_ENROLLMENT`, `USER_REFRESH_TOKEN` | **7** |
| **`catalog`** | `PRODUCT_CATEGORY`, `PRODUCT`, `PRODUCT_UOM`, `PRODUCT_REORDER_RULE` | **4** |
| **`inventory`** | `INVENTORY_LOCATION`, `INVENTORY_BATCH`, `STOCK_BALANCE`, `INVENTORY_TXN`, `INVENTORY_TXN_LINE` | **5** |
| **`integration`** | `OUTBOX_EVENT_CURSOR`, `OUTBOX_EVENT`, `IDEMPOTENCY_RECORD`, `AUDIT_LOG`, `SYNC_OUTBOX`, `SYNC_INBOX`, `SYNC_BRANCH_CURSOR` | **7** |
| **`sales`** | `SALES_ORDER`, `SALES_ORDER_LINE`, `SALES_INVOICE`, `SALES_INVOICE_LINE`, `SALES_PAYMENT`, `SALES_RETURN`, `SALES_RETURN_LINE`, `SALES_REFUND` | **8** |
| **`purchasing`** | `SUPPLIER`, `SUPPLIER_PRODUCT`, `PURCHASE_ORDER`, `PURCHASE_ORDER_LINE`, `SUPPLIER_PAYMENT`, `VENDOR_RETURN`, `VENDOR_RETURN_LINE` | **7** |

### الـ `9` EF Core Migrations الموحدة:
1. `20261121210049_Stage1InitialSchemaAndSecurity`: إنشاء الـ 4 Schemas الأولى و20 جدول + RLS + Triggers المخزون و`AUDIT_LOG`.
2. `20261121213818_AddUserSecurityStamp`: إضافة `security_stamp` وفهارس الأداء.
3. `20261130224645_Stage2SalesAndOfflineSync`: إنشاء schema `sales` (8 جداول) + جداول المزامنة (3 جداول) + أعمدة `runtime_credential_hash`/`runtime_credential_expires_at` على `BRANCH_ENROLLMENT` + ربط FKs المبيعات على `INVENTORY_TXN`/`LINE` + Stage 2 RLS (31/31) والـ Triggers.
4. `20261205230937_Stage2GlobalAuditHardening`: إضافة FKs من `PRODUCT_CATEGORY`/`IDEMPOTENCY_RECORD`/`AUDIT_LOG` إلى `ORGANIZATION` + فهارس أداء + Triggers حماية الإدراج بعد Commit (`xmin`) على سطور الفواتير والمرتجعات + منع حذف `SYNC_INBOX`.
5. `20261207154334_Stage2UxHardeningAndDeferredRefund`: إضافة `SETTLE_SALES_RETURN_REFUND` إلى `CK_SYNC_OUTBOX_operation_type` + تحديث Trigger المرتجعات للسماح بـ `NOT_REFUNDED -> REFUNDED` فقط + صلاحية عمودية `GRANT UPDATE (refund_status, refund_amount)` لـ `erp_app`.
6. `20261207214232_Stage3PurchasingAndSync`: إنشاء schema `purchasing` (أول 6 جداول: `SUPPLIER`, `PURCHASE_ORDER`, `PURCHASE_ORDER_LINE`, `SUPPLIER_PAYMENT`, `VENDOR_RETURN`, `VENDOR_RETURN_LINE`)، وتفعيل FKs المشتريات على `INVENTORY_TXN`/`LINE`، وRLS + Triggers المرحلة الثالثة.
7. `20261207233400_Stage3SupplierCatalogAndReceivingMetadata`: إضافة جدول `purchasing."SUPPLIER_PRODUCT"` (`38` جدول)، و`min_remaining_shelf_days` على `PURCHASE_ORDER_LINE`، و`supplier_invoice_no` على `INVENTORY_TXN`.
8. `20261209180759_AddBranchLocalNodePurgeFunction`: إضافة الدالة المؤمّنة `integration.fn_purge_branch_local_node_data(uuid, uuid)` (`SECURITY DEFINER`) لإعادة تعيين `BranchLocal` بأمان في الإنتاج.
9. `20261213162728_AddStage3AuditSqlHardening`: تقوية SQL من مخرجات مراجعة Stage 3 (`17_`): تشديد Triggers ملكية رؤوس المشتريات/المرتجعات على `INVENTORY_TXN` و`VENDOR_RETURN`، وتغطية كل الـ `38` جدولاً في `fn_purge_branch_local_node_data`.

### الـ `21` PostgreSQL Triggers لحماية النزاهة المالية والمحاسبية:
1. `trg_audit_log_immutable` (`integration."AUDIT_LOG"` — يمنع `UPDATE` و`DELETE`).
2. `trg_prevent_posted_inventory_txn_mutation` و`trg_prevent_posted_inventory_txn_line_mutation` (حماية دفتر المخزون `POSTED`).
3. `trg_prevent_sales_invoice_mutation` (يسمح فقط بتحديث أعمدة التسوية `paid_amount`, `refunded_amount`, `payment_status`, `updated_at` على الفاتورة).
4. `trg_prevent_sales_invoice_line_mutation`, `trg_prevent_sales_payment_mutation`, `trg_prevent_sales_refund_mutation` (Append-Only بالكامل).
5. `trg_prevent_posted_sales_return_mutation` و`trg_prevent_posted_sales_return_line_mutation` (حماية المرتجع `POSTED` مع استثناء التحول أحادي الاتجاه `NOT_REFUNDED -> REFUNDED` على `refund_status`/`refund_amount`).
6. `trg_prevent_sync_inbox_result_code_mutation` (تثبيت `result_code` بمجرد تعيينه ومنع `DELETE` على `SYNC_INBOX`).
7. `trg_prevent_post_commit_sales_invoice_line_insert` و`trg_prevent_post_commit_sales_return_line_insert` (فحص `xmin` لمنع حقن سطور إضافية بعد `COMMIT`).
8. `trg_verify_txn_line_source_ownership` (`CONSTRAINT TRIGGER DEFERRABLE INITIALLY DEFERRED` للتحقق من تطابق سطور المخزون مع رأس وخط المصدر في المبيعات/المرتجعات).
9. *(Stage 3 — `PurchasingImmutabilityAndSourceConstraintSql` — 8 Triggers):* `trg_prevent_supplier_payment_mutation`, `trg_prevent_posted_vendor_return_mutation`, `trg_prevent_posted_vendor_return_line_mutation`, `trg_prevent_post_commit_vendor_return_line_insert`, `trg_verify_purchasing_txn_header_source_ownership`, `trg_verify_purchasing_txn_line_source_ownership`, `trg_verify_vendor_return_header_po_ownership`, و`trg_verify_vendor_return_line_source_ownership`.

---

# الفصل 5: موديول `Identity & Auth` (الهوية، الحظر 5 دقائق، وتغيير كلمة المرور)

- **RS256 JWT + JWKS:** مفتاح 3072-bit RSA عبر `GET /.well-known/jwks.json`. مدة التوكن **`15 دقيقة`** على `Cloud` و**`24 ساعة`** على `BranchLocal` (مع تقييد الفرع تلقائياً إلى `ASSIGNED` و`[ENROLLED_BRANCH_ID]` وإسقاط `sync:retry`). Refresh Token صالح 30 يوماً مع كشف إعادة الاستخدام وقتل العائلة بالكامل.
- **الحظر الأمني (`5` محاولات / `5` دقائق — `Prompt A`):** عند إدخال 5 كلمات مرور خاطئة متتالية (أو المحاولة أثناء الحظر)، يرجع `POST /api/v1/auth/login` كود **`403 FORBIDDEN`** مع HTTP Header **`Retry-After: <seconds>`** و`error.details[]` (`lockout_end`, `retry_after_seconds`) ليعرض الـ Frontend عداد تنازلي `MM:SS`.
- **تغيير كلمة المرور الذاتي (`POST /api/v1/auth/change-password` — `Cloud`-only):** يتيح لأي مستخدم مصادق عليه تغيير كلمة مروره (بالتحقق من `current_password` وكلمة جديدة `>= 12` حرف مختلفة)، ويدوّر `SecurityStamp` ويسحب كل Refresh Tokens فوراً.
- **نقل الموظف وتعطيله التلقائي (`PATCH /api/v1/employees/{id}`):** تغيير `branch_id` ينقل فرعه الأساسي في `USER_BRANCH_ACCESS` مع الحفاظ على فروعه الإضافية وتدوير `SecurityStamp`؛ وتعطيل الموظف (`is_active: false`) يعطل `UserAccount` المرتبط تلقائياً (بينما إعادة تفعيل الموظف لا تعيد تفعيل الحساب تلقائياً). كما يرفض `POST /employees` تاريخ تعيين مستقبلي (`hired_on > orgBusinessDate`).
- **إنشاء مستخدم (`POST /api/v1/users`):** يشترط عند `branch_scope = ASSIGNED` أن تشمل `branch_ids` فرع الموظف الأساسي (`employee.branch_id`).
- **الـ `scopes[]` المغلقة (`IdentityScopeCatalog.cs`):**
  - `Admin` (`ALL`, `Cloud`): `["user:admin", "inventory:read", "inventory:write", "sales:read", "sales:write", "return:read", "return:write", "purchasing:read", "purchasing:write", "purchasing:admin", "sync:retry"]`
  - `Admin` (`ASSIGNED` أو `BranchLocal`): نفس القائمة بدون `"sync:retry"` (ويحتفظ بـ `"purchasing:admin"`)
  - `Pharmacist`: `["inventory:read", "inventory:write", "sales:read", "sales:write", "return:read", "return:write", "purchasing:read", "purchasing:write"]` *(تكافؤ كامل في المبيعات والمرتجعات وتشغيل المشتريات/الاستلام ومرتجعات الموردين، بدون `purchasing:admin`)*
  - `Cashier`: `["inventory:read", "sales:read", "sales:write", "return:read", "return:write"]` *(ممنوع من كل عمليات المشتريات والموردين)*
- **الـ `12` سياسة صلاحيات (`AuthorizationPoliciesExtensions.cs`):** `AdminOnly`, `OrgAdminOnly`, `PlatformProvisionerOnly`, `PosCashierOrAdmin`, `SalesReadAccess`, `SalesReturnWriteAccess`, `SyncAdminOnly`, `CanonicalRead`, `PurchasingReadAccess`, `PurchasingOperationsAccess`, `PurchasingAdminAccess`, و`CanonicalDraftPoWrite`.

---

# الفصل 6: موديول `Catalog & Multi-UOM` + الباركود المصري (`GS1 DataMatrix`)

- **التصنيفات والمنتجات ووحدات القياس:** تصنيف شجري مع فحص الحلقات، فهرسة فريدة لـ `sku` و`barcode` غير الفارغ، `ProductUom` بوحدة أساس واحدة نشطة (`is_base = true, conversion_to_base = 1`)، وحماية `IProductInventoryUsageChecker` و`INonLotBatchInitializer` عبر حدود الموديولات.
- **محلل الباركود المصري (`GET /api/v1/products/resolve-barcode` + `GET /api/v1/products?search=`):**
  - `Gs1BarcodeParser` يقرأ رموز **`GS1_DATAMATRIX`** (بما فيها بادئات الماسحات `]d2`, `]C1`, `]E0`, `]Q3` وفاصل `FNC1/\u001D` أو الأقواس `(01)(17)(10)(21)`)، **`GTIN_14`**، **`EAN_13`**، و**`RAW`**.
  - يستخرج تلقائياً `gtin14`، `ean13`، رقم التشغيلة `batch_number` (`AI 10`)، تاريخ الصلاحية `expires_on` (`AI 17` مع معالجة نهاية الشهر عند `YYMM00`)، والرقم التسلسلي (`AI 21`)، ويطابق المنتج والتشغيلة إن وجدت — وحتى لو المنتج غير مسجل يرجّع `200 OK` بالحقول المستخرجة لملء فورم الإضافة تلقائياً!
  - البحث العادي في `GET /api/v1/products?search=` يطبّق نفس الاستخراج الذكي تلقائياً إذا لُصق باركود GS1 في مربع البحث.

---

# الفصل 7: موديول `Inventory & Immutable Ledger` (المخزون، الدفتر، والفلاتر السيرفرية)

- **المواقع والتشغيلات والأرصدة:** `INVENTORY_LOCATION` (`SELLABLE`, `QUARANTINE`, `DAMAGED`, `SCRAP` — كتابتها على `Cloud` فقط لضمان المزامنة الموحّدة)، `INVENTORY_BATCH` بمعرّف UUIDv5 حتمي، و`STOCK_BALANCE` بحماية مزدوجة (`ORDER BY location_id, batch_id FOR UPDATE` + `row_version`).
- **دفتر الحركات (`INVENTORY_TXN` / `INVENTORY_TXN_LINE`):** يدعم 9 أنواع (`OPENING_BALANCE`, `ADJUSTMENT_IN`, `ADJUSTMENT_OUT`, `SALE_ISSUE`, `SALES_RETURN_IN`, `PURCHASE_RECEIPT`, `VENDOR_RETURN_OUT`, `SCRAP_OUT`, `REVERSAL`) مع تطبيع وحدة الأساس، تسوية `AwayFromZero` إلى 4 منازل عشرية، وحفظ ثنائي الخطوة (`DRAFT` → `SaveChangesAsync` → `POSTED`)، وإلغاء ذري عبر `REVERSAL` (`BranchLocal`-only لـ `Admin` و`Pharmacist`).
- **الفلاتر السيرفرية قبل الترقيم (`Prompt C`):**
  - `GET /api/v1/inventory/balances`: يدعم `search` (`ILIKE` على الاسم/SKU/الباركود/العلمي/الشركة/التشغيلة) و`stock_status` (`IN_STOCK`, `LOW_STOCK`, `OUT_OF_STOCK`, `NEAR_EXPIRY`, `EXPIRED`) محسوبة في SQL بتوقيت المنظمة `Organization.TimeZoneId` قبل `CountAsync` و`Skip/Take`.
  - `GET /api/v1/inventory/batches`: يدعم `search` سيرفري على رقم التشغيلة وبيانات المنتج قبل الترقيم.

---

# الفصل 8: موديول `Sales`, `FEFO Checkout`, `Returns` & `Deferred Refunds` (`Stage 2`)

```mermaid
erDiagram
    BRANCH ||--o{ SALES_ORDER : "serves"
    SALES_ORDER ||--|{ SALES_ORDER_LINE : "contains"
    SALES_ORDER ||--o| SALES_INVOICE : "completes_as"
    SALES_ORDER ||--o| INVENTORY_TXN : "sale_issue"
    SALES_INVOICE ||--|{ SALES_INVOICE_LINE : "contains"
    SALES_INVOICE ||--o{ SALES_PAYMENT : "paid_by"
    SALES_INVOICE ||--o{ SALES_RETURN : "returned_against"
    SALES_INVOICE ||--o{ SALES_REFUND : "settlement"
    SALES_RETURN ||--|{ SALES_RETURN_LINE : "contains"
    SALES_RETURN ||--o{ SALES_REFUND : "refunds"
    SALES_RETURN ||--o{ INVENTORY_TXN : "return_and_scrap"
```

### 1. مسودة الكاشير والصيدلي وإتمام البيع (`SalesOrderDraftService` & `SalesCheckoutService`)
- متاح على `BranchLocal` لكلٍ من `Cashier`, `Pharmacist`, و`Admin` (`PosCashierOrAdmin`).
- المسودة (`DRAFT`) لا تحجز رصيداً (`POST /sales-orders`, `PUT /sales-orders/{id}/lines`, `POST /sales-orders/{id}/cancel`).
- **`POST /api/v1/sales-orders/{id}/complete`:** يقفل الطلب (`FOR UPDATE`)، يتحقق من الكتالوج والوحدات، يوزع الكميات بالـ **FEFO (`FefoAllocationService`)** من مواقع `SELLABLE` والتشغيلات `AVAILABLE` غير المنتهية (`ExpiresOn == null || ExpiresOn > orgBusinessDate`، بتفضيل التشغيلات ذات التاريخ قبل `NON-LOT`)، ينشئ `SALES_INVOICE` (`ISSUED`) + `SALES_PAYMENT` (`CASH`, `change_amount`) + `SALE_ISSUE` `INVENTORY_TXN`، ويكتب `AUDIT_LOG` + `OUTBOX_EVENT` (`sales.order.completed`) + `SYNC_OUTBOX` ذرياً (مع 3 محاولات إعادة عند تعارض التزامن). عند نقص المخزون يرجع **`409 OUT_OF_STOCK`** بكل السطور الناقصة.

### 2. المرتجعات وردود النقدية المؤجلة (`SalesReturnService`)
- **`POST /api/v1/sales-returns` (`BranchLocal`-only, `SalesReturnWriteAccess`):**
  - يتحقق من نافذة **`14` يوم** بتوقيت المنظمة (`Organization.TimeZoneId`) ومن أن `approved_by_employee_id` (المتوفر اختياره عبر `GET /api/v1/sales-returns/eligible-approvers`) هو `Admin` أو `Pharmacist` نشط بالفرع ومختلف عن المستلم (`Separation of Duties`).
  - يدعم الإدخال بالوحدة (`entered_uom_id` + `entered_qty`) أو بـ `quantity_base` (بشكل متبادل الإقصاء).
  - السيرفر يعيد تفكيك الكمية على شرائح التشغيلات والتكلفة الأصلية من `SALE_ISSUE` مع خصم المرتجعات السابقة بدقة.
  - **التصرفات الثلاثة (`ReturnDisposition`):**
    - **`RESTOCK`:** يرفض التشغيلات المنتهية/المحجوزة (`422 EXPIRY_POLICY_VIOLATION`) ويعيد الصالح للرف الأصلي أو `MAIN-SELLABLE`.
    - **`QUARANTINE`:** يودع الكمية في `MAIN-QUARANTINE`.
    - **`SCRAP`:** يسجّل حركتين ذريتين: `SALES_RETURN_IN` إلى `MAIN-SCRAP` ثم `SCRAP_OUT` لإعدام الرصيد فوراً إلى صفر.
- **رد النقدية الفوري أو المؤجل (`POST /api/v1/sales-returns/{id}/refund`):**
  - إرسال `issue_cash_refund = false` يسجّل مرتجعاً `POSTED` بحالة `NOT_REFUNDED` و`refund_amount = 0` (مع حماية `GA-001` التي تمنع المرتجعات اللاحقة من امتصاص رصيد غير مدفوع).
  - لاحقاً على `BranchLocal`، يقوم `SettleDeferredRefundAsync` بقفل `SALES_INVOICE` ثم `SALES_RETURN` (`FOR UPDATE`)، إصدار `SalesRefund` (`CASH`)، نقل المرتجع من `NOT_REFUNDED -> REFUNDED`، تحديث `refunded_amount` / `payment_status` في الفاتورة، وإرسال `SETTLE_SALES_RETURN_REFUND` إلى `SYNC_OUTBOX`.

### 3. ملخص الفواتير ولوحة التحكم (`SalesInvoicesSummary` & `DashboardOverview`)
- `GET /api/v1/sales-invoices/summary`: يرجع مؤشرات المبيعات الإجمالية والصافية والضرائب والخصومات والمرتجعات والمبالغ المعلقة للرد (`pending_refund_returns_count`, `pending_refund_amount`).
- `GET /api/v1/dashboard/overview`: يرجع مؤشرات اليوم والشهر بتوقيت المنظمة، المسودات المفتوحة، المرتجعات المعلقة للرد، المنتجات النشطة، النواقص، نفاذ المخزون، التشغيلات القريبة من الانتهاء والمنتهية، وعدد عمليات `SYNC_OUTBOX` المعلقة على `BranchLocal`.

---

# الفصل 9: محرك المزامنة الأوفلاين، التفعيل الذاتي للفرع `LocalNode`، و`Integration`

## 9.1 دورة التفعيل الذاتي والمزامنة (`BranchLocal` ↔ `Cloud`)

```mermaid
sequenceDiagram
    participant Admin as Cloud Admin
    participant Cloud as Cloud API (:5001)
    participant Local as BranchLocal API (:5002)
    participant Store as IBranchNodeStateStore (Encrypted)
    participant Worker as BranchSyncBackgroundWorker

    Admin->>Cloud: POST /api/v1/branches/{id}/enrollment-tokens (Idempotency-Key Header)
    Cloud-->>Admin: 201 Created (15-min one-time token)
    Admin->>Local: POST /api/v1/local-node/activate { token, cloud_base_url }
    Local->>Cloud: POST /api/v1/branch-enrollment { token }
    Cloud-->>Local: runtime_credential (24h) + initial_sync_cursor
    Local->>Store: Encrypt & Persist State + Refresh RuntimeModeProvider
    Local->>Cloud: GET /api/v1/sync/bootstrap (X-Branch-Enrollment-Token)
    Cloud-->>Local: RepeatableRead Full-History Snapshot (8 Collections + FK Closure)
    Local->>Worker: Apply Bootstrap + Wake Sync Worker
```

- **الدفع (`Push`: `POST /api/v1/sync/operations`):** يعتمد على توكن الفرع `X-Branch-Enrollment-Token` (ويرفض أي Bearer JWT). `SyncPushService` يعالج العمليات بالترتيب الصارم `branch_sequence` داخل معاملة مستقلة تقفل `SYNC_BRANCH_CURSOR` (`FOR UPDATE`)، وتتحقق من `operation_id` و`SHA-256` للحمولة، وتطبّق الحقائق المحاسبية الدقيقة عبر `SyncOperationApplier` لكل **الـ `7` عمليات (`SyncOperationType` `0..6`)**: `COMPLETE_SALES_ORDER`, `POST_SALES_RETURN`, `POST_INVENTORY_ADJUSTMENT`, `SETTLE_SALES_RETURN_REFUND`, `RECEIVE_PURCHASE_ORDER`, `CANCEL_REMAINING_PURCHASE_ORDER`, و`POST_VENDOR_RETURN`، وتنسخ سجل `AUDIT_LOG` الأصلي بـ `LogWithIdAsync`.
- **سياسة التعارض (`SyncConflictClassifier` & `SyncRetryService`):** الأخطاء الحتمية (`23503`, `23505`, `23514`, `DomainException`) تُسجل في `SYNC_INBOX` كـ `CONFLICT` وتوقف تقدم المؤشر عند رأس الطابور حتى يعيدها مشرف السحابة بـ `POST /api/v1/sync/operations/{operationId}/retry` (`SyncAdminOnly`: `Admin` + `sync:retry`)؛ أما الأعطال المؤقتة (`40001`, `40P01`, شبكة) فتتراجع للخلفية بـ Exponential Backoff.
- **السحب (`Pull`: `GET /api/v1/sync/bootstrap` & `/changes`):**
  - `Full-History Bootstrap`: يرجع لقطة `RepeatableRead` متكاملة لـ `8` مجموعات (الهوية والفروع والمستخدمين، الكتالوج والوحدات، المواقع والمخزون والتشغيلات، طلبات/فواتير/مدفوعات/مرتجعات المبيعات مع إغلاق الاعتماديات عبر الفروع، الموردين، وأوامر الشراء ومرتجعات الموردين) — مع استثناء `SUPPLIER_PRODUCT` السحابي.
  - `Delta Changes`: يسحب التغييرات من السحابة بعد مؤشر `OUTBOX_EVENT` مع تصفية أصداء نفس الفرع، ولو رجع `409 SYNC_CURSOR_EXPIRED` يعيد العامل سحب `bootstrap` تلقائياً.
- **نقاط التحكم المحلية الآمنة للإنتاج (`/api/v1/local-node/*` — `BranchLocal`-only):** `GET status` (عام)، `POST activate` (عام)، `POST sync-now` (`Admin,Pharmacist`)، و**`POST reset` (`AdminOnly`, مفعّل في كل البيئات بما فيها `Production`)**: يصرف طابور `SYNC_OUTBOX` تلقائياً (حتى `10` دورات)، وإذا بقي أي سجل غير متزامن أو تعذر الوصول للسحابة يرفض بـ `409 CONFLICT` (`pending_outbox_count`)، وإلا ينفّذ تفريغاً ذرياً للـ `38` جدولاً عبر `integration.fn_purge_branch_local_node_data(uuid, uuid)`، يفرّغ كاش `SecurityStamp`، ويمسح حالة التفعيل.

## 9.2 الواجهات الموحدة (`Canonical APIs`) والعقود الآلية (`OpenAPI`)
- جميع القراءات الـ `7` (`products`, `inventory`, `sales`, `orders`, `returns`, `suppliers`, `purchase-orders`) موحّدة على `CanonicalOutboxCursor` + `PagedResult<T>` وتحت سياسة `CanonicalRead` (`Admin`, `Pharmacist`, `CanonicalReader`).
- `GET /api/v1/canonical/capabilities` يرجع **`stage: 3`** مع `supported_reads` (`7`) و`supported_writes` (`3`: `configuration.products`, `configuration.reorder-rules`, `purchase-orders.drafts`) على `Cloud`.
- كتابات الـ AI ترجع `CanonicalWriteResultDto` بـ `status = "succeeded"` وتسجّل `AuditActorType.AI_ASSISTED` + `source_prompt_id` (و`POST /api/v1/canonical/purchase-orders/drafts` محصور على إنشاء `DRAFT` PO فقط تحت `CanonicalDraftPoWrite`).
- **`ContractsArtifactSyncTests.cs`** يثبت آلياً مطابقة `/swagger/v1/swagger.json` لـ `apps/erp-backend/contracts/openapi.v1.json` (كل الـ **`107` Endpoints** across `84` مسارات، `225` Schema، `24` Enum نصي، الـ `18` رد `201 + Location`, `stage: 3` capabilities) ومطابقته مع حزمة الجذر `../../contracts/openapi.erp.yaml`.

---

# الفصل 10: الاختبارات، رحلة الـ `Audit`، ونتائج الأداء النهائية (`Stage 1 + Stage 2 + Stage 3`)

## 10.1 الاختبارات الآلية (`2,734` Test Methods — `0 Warnings, 0 Failed, 0 Skipped`)
- **`PharmacyERP.UnitTests`:** **`2,417` أسلوب اختبار** تغطي الـ Domain، المبيعات، المرتجعات، المشتريات (الموردين، الكتالوج، دورة PO، الاستلام وتوزيع التكاليف الإضافية بباقي السنت، المدفوعات، مرتجعات الموردين، Canonical Stage 3)، المزامنة، `Gs1BarcodeParser`، `Dashboard`، `LocalNode`، التحقق، `CanonicalJsonHasher`، والـ Middlewares.
- **`PharmacyERP.IntegrationTests`:** **`317` أسلوب اختبار** على PostgreSQL حقيقي عبر `ThrowawayPostgresDatabaseProvisioner` بدور `erp_it_app` و`FORCE RLS` على **`38` جدول**، تغطي العزل، التزامن، الـ Triggers الـ `21`، `Sales`، `Purchasing` (`Suppliers`, `SupplierProducts`, `PurchaseOrders`, `Receiving`, `Payments`, `VendorReturns`, `CanonicalPurchasing`)، `Sync` (`Ops 0..6` و`Full-History Bootstrap`)، `LocalNode` (`Production Decommission Reset`)، و`ContractsArtifactSyncTests`.

## 10.2 حصاد مراجعات الـ Audit ونتائج الأداء النهائية (`17_` & `18_STAGE3_FINAL_BENCHMARK_REPORT.md`)
- **Stage 1 (`01_`..`11_`):** إغلاق فجوات الـ Superuser، تصعيد الصلاحيات، تدوير `SecurityStamp`، منع `ABBA Deadlock`، توحيد `snake_case` و`D-01..D-06`، واجتياز `100,000` طلب محاكاة إنتاجية Dual-Host (`0` HTTP `500`، `0/240` فروقات دفترية).
- **Stage 2 (`12_`..`16_` + `STAGE2_FULL_HISTORY_BOOTSTRAP_AND_NODE_RESET_HANDOFF.md`):** معالجة `GA-001..048`، تفعيل `Full-History Bootstrap` + `POST /local-node/reset` الآمن للإنتاج، واجتياز `13,851` طلب HTTP (`542.65 req/s`, **`GO`**, `0/713` فروقات).
- **Stage 3 Multi-Agent Audit (`17_STAGE3_MULTI_AGENT_AUDIT_FINDINGS.md`):** رصد `22` ملاحظة (`S3A-001`..`S3A-022`) أُغلقت بالكامل (**`22/22 [FIXED]`**) في المراجعة النهائية وMigration `AddStage3AuditSqlHardening`.
- **النتيجة النهائية في `18_STAGE3_FINAL_BENCHMARK_REPORT.md` (`2026-12-13` — قرار `GO`):**
  - **`3,466+` طلب HTTP** عبر `6` سيناريوهات فعلية (`0 P0`, `0 P1`, **`0` HTTP `500`**, **`0` Deadlocks `40P01`**, **`0` تسرب RLS/فروع**, **`0 / 591` فروقات دفترية/رصيد**):
  - **Scenario 1 (`BranchLocal` Receiving Races & Idempotency):** سباق 16 عامل ضد شحن زائد + توزيع تكاليف بباقي السنت + `20` إعادة إرسال بنفس `Idempotency-Key` + رفض صلاحية (`422`) بدقة `100%` (`p95 <= 179.40ms`).
  - **Scenario 2 (`Cloud` Supplier Payment Races):** سباق 16 عامل سداد متنافس ضد أمر شراء واحد عبر `FOR UPDATE` — تسلسل نظيف وصفر مدفوعات زائدة (`p95 = 75.56ms`).
  - **Scenario 3 (`BranchLocal` Vendor Return `POST` Races):** سباق 16 عامل على رصيد مستلم واحد (`p95 = 48.35ms` مع رفض الزائد بـ `409`).
  - **Scenario 4 (`POST /api/v1/canonical/purchase-orders/drafts` Mixed Load + Rehydration):** إنشاء مسودات AI متزامن (`p95 = 115.69ms`) مع حفظ `AI_ASSISTED` في سجل التدقيق وإعادة المزامنة.
  - **Scenario 5 (End-to-End 2-DB Enrollment + Sync `Ops 4..6` + Node Reset):** تطابق كامل بين الفرع والسحابة عبر العمليات `4`, `5`, و`6`، ثم تصفير وإعادة تفعيل العقدة بنجاح.
  - **Scenario 6 (16-Worker Read SLA on `50K+` Seeded Purchasing Rows after `ANALYZE`):** كل المسارات الـ `11` المقروءة حققت **`p95 = 16.02ms–50.36ms`** (أقل من سقف `150ms`، مع `0` Sequential Scans).

---

# الفصل 11: موديول المشتريات الكامل (`Stage 3: Purchasing`) + جاهزية ما بعد المرحلة الثالثة

اكتمل بناء وتشغيل **Stage 3 (المشتريات)** عبر schema `purchasing` (**`7` جداول:** `SUPPLIER`, `SUPPLIER_PRODUCT`, `PURCHASE_ORDER`, `PURCHASE_ORDER_LINE`, `SUPPLIER_PAYMENT`, `VENDOR_RETURN`, `VENDOR_RETURN_LINE`) وبإجمالي **`31` Endpoint حي** (`28` Purchasing + `3` Canonical Purchasing):
- **الموردون وكتالوج التوريد (`SuppliersController`, `SupplierProductsController`):** إدارة الموردين والربط بمنتجات التوريد وتكلفة كل وحدة ومهلة التوريد (`SUPPLIER_PRODUCT` سحابي فقط). `Admin` يكتب على `Cloud`؛ `Pharmacist` يقرأ في الوضعين؛ `Cashier` مرفوض (`403`).
- **دورة أمر الشراء السباعية (`PurchaseOrdersController*`):** `DRAFT` → `APPROVED` (`Admin` فقط عبر `/approve`) → `ORDERED` (`Cloud`) → `PARTIALLY_RECEIVED` / `RECEIVED` / `CLOSED` (`BranchLocal` via `/receive` & `/cancel-remaining`) أو `CANCELLED`.
- **الاستلام أحادي الخطوة (`PurchaseReceivingService`):** يفحص `min_remaining_shelf_days` (`422 EXPIRY_POLICY_VIOLATION` إلا باستثناء `Admin`)، ينشئ تشغيلات UUIDv5، يوزع `additional_costs` نسبياً على القيم الصافية المقبولة مع إسناد باقي السنت لأول سطر، يحدّث متوسط التكلفة المرجح (`WAC` 4 منازل عشرية)، ويكتب حركة `PURCHASE_RECEIPT` و`SYNC_OUTBOX` (`RECEIVE_PURCHASE_ORDER`).
- **مدفوعات الموردين النقدية ومرتجعات الموردين:** `POST /api/v1/supplier-payments` (`Cloud`-only, `Admin`-only, Append-Only, `CASH`) و`VendorReturnsController` (`BranchLocal`-only, `Admin/Pharmacist`, حركة `VENDOR_RETURN_OUT` ومزامنة `POST_VENDOR_RETURN`).

### خطوة التوسع القادمة (`Post-Stage 3 / Stage 4+`):
الأساس الفعلي (Stage 1 + Stage 2 + Stage 3) مكتمل بـ `107` Endpoints و`38` جدولاً محمياً بـ `FORCE RLS`. التوسعات المستقبلية المخططة في `Blueprint v1.2` §13.2 هي إضافات أعلى النواة فقط: حفظ مفاتيح RSA/JWKS الدائمة عبر KMS (`T-01`)، منظومة اشتراكات وباقات `billing` عبر `PlatformProvisionerOnly`، وحزمة تثبيت آلي أحادية النقرة لفروع `BranchLocal`.

---

# الفصل 12: آلية عمل الـ AI وإدارة المراحل (`Stage 3, 4, 5+`) عبر `.agent/`

منظومة `.agent/` داخل `apps/erp-backend/` معمّمة الآن لتدعم **Stage 3, Stage 4, Stage 5 وما بعدها** بدون تقييد بمرحلة واحدة:

1. **القواعد الدائمة (`.agent/rules/`):**
   - `00-backend-guardrails.md` + `audit-guidelines.md`: العزل داخل `apps/erp-backend/` و`contracts/` المشترك، حماية Wave 0 (`Program.cs`, `PharmacyDbContext.cs`, `ERP-Backend-Blueprint-v1.1.md`)، Zero Contract Drift، حماية الأسس المكتملة (`Stage 1..N-1`)، ومنع التسرب لأي مرحلة مستقبلية غير مبدوءة (`> N`).
   - `.agent/hooks/pre-tool-guard.ps1`: حارس آلي (`PreToolUse`) يمنع تعديل ملفات Wave 0، ملفات الأسرار، أو أي مسار خارج النطاق أو أي أمر تدميري.
2. **المهارات المتخصصة (`.agent/skills/`):**
   - `pharmacy-stage1-baseline`: حماية الأساسيات والعقود المشتركة عبر المراحل.
   - `pharmacy-backend-engineering`: المرجع الهندسي القياسي (`Domain/EF/RLS/UoW/API/Tests`).
   - `backend-security-audit`, `performance-concurrency-guard`, `architecture-unifier`: قوائم مراجعة متخصصة.
   - `triage-api-logs`: فرز أخطاء `logs/dev-requests.log` وإصلاحها باختبارات Regression.
3. **خطوط الإنتاج والمراجعة الآلية (Skills + Scripts):**
   - `execute-stage-task` + `scripts/check-preflight.ps1` + `scripts/verify-task.ps1`: يعمل مع أي فرع مرحلة `stage<N>-dev` وفروع مهام `stage<N>/<dev>/<task-id>-<slug>` (ويدعم `-BaseBranch` و`-Full` و`-BootCheck`).
   - `review-stage-task` و`stage-final-audit`: مراجعة مستقلة وتوليد تقارير التسليم تحت `docs/<stage>-reports/<developer-name>-<stage>-report.md`.

### أوامر التشغيل والتحقق السريعة:
```powershell
# 1. تهيئة قاعدة البيانات المحلية (مرة واحدة بعد git pull)
powershell -ExecutionPolicy Bypass -File .\setup-local-db.ps1

# 2. تشغيل بيئة العرض الثنائية (Cloud :5001 + BranchLocal :5002)
powershell -ExecutionPolicy Bypass -File .\start-dual-demo.ps1

# 3. التحقق الكامل قبل أي PR (Wave 0 + Build 0 Warnings + Migrations Sync + 2,734 Tests + Contracts)
powershell -ExecutionPolicy Bypass -File .\.agent\skills\execute-stage-task\scripts\verify-task.ps1 -Full
```
