# الدليل الهندسي الشامل للمشروع — PharmacyERP Backend (`Project Complete Guide`)

> **هدف هذا الملف:** هذا هو **المرجع التعليمي والهندسي الكامل** لكل سطر كود وكل قرار معماري وأمني تم بناؤه في **`apps/erp-backend/`** عبر **Stage 1** و**Stage 2** (بما في ذلك المبيعات والمرتجعات وردود النقدية المؤجلة ومحرك المزامنة والتفعيل الذاتي لفرع `LocalNode` وحزمة تحسينات تجربة الاستخدام `UX Hardening Prompts A/B/C`)، مكتوب بتسلسل منطقي مبسّط ورسومات توضيحية دقيقة، بحيث أي عضو في الفريق يقرأه من الأول للآخر يفهم **إحنا بنينا إيه، وليه بنيناه بالطريقة دي، وإيه المشكلة اللي كل جزء بيحلها**، ويكون جاهز يدخل على **Stage 3 (المشتريات)** وما بعدها بثقة كاملة.

---

## بطاقة الحالة الحالية للمشروع (Live Verified Snapshot — Stage 1 + Stage 2)

| المعيار | الحالة الفعلية المؤكدة في الكود |
| :--- | :--- |
| **الـ Tech Stack** | `.NET 10.0` · `ASP.NET Core` · `EF Core 10.0.13` · `Npgsql 10.0.3` · `Swashbuckle 10.3.0` · `PostgreSQL 18.6` |
| **المعمارية** | `Wave 0 Clean-Root Onion Architecture` (`4` مشاريع أساسية + `2` مشاريع اختبارات) |
| **قاعدة البيانات** | قاعدة بيانات موحّدة (`erp_db` على `Cloud` + قاعدة محلية لكل فرع `BranchLocal`) · **`5` Schemas** (`identity`, `catalog`, `inventory`, `integration`, `sales`) · **`31` جدول Tenant-Bound** · **`5` Migrations موحّدة** |
| **الحماية والعزل والـ Triggers** | `ENABLE + FORCE ROW LEVEL SECURITY` على **الـ `31` جدول بالكامل** + أقل صلاحيات (`erp_app` بـ `NOSUPERUSER NOBYPASSRLS`) + `DatabaseSecurityStartupCheck` + **`13` PostgreSQL Triggers** لمنع التلاعب بالدفتر والفواتير والمرتجعات وسجل التدقيق |
| **الـ API Endpoints** | **`76` Live HTTP Endpoints** (`20` Controller بإجمالي `75` Action + `GET /.well-known/jwks.json`) عبر `61` مسار في `contracts/openapi.v1.json` · **`156` OpenAPI Schemas** · نظام ثنائي التشغيل (`Cloud` / `BranchLocal`) مع تفعيل ذاتي عبر `/api/v1/local-node/*` |
| **حالة البناء (Build)** | **`0 Error(s), 0 Warning(s)`** |
| **الاختبارات الآلية** | **`1,167` Test Methods** (`989` Unit Tests + `178` Integration Tests على PostgreSQL حقيقي، أكثر من `2,058` حالة منفذة، `0 Failed`, `0 Skipped`) + مطابقة كاملة للعقود عبر `ContractsArtifactSyncTests` |
| **اختبارات الأداء والتحمّل** | **Stage 1 (`05_` و`09_`):** `126,645` طلب سعة + محاكاة إنتاجية `100,000` طلب (`0` HTTP `500`) · **Stage 2 Final Benchmark (`16_`):** **`13,851` طلب HTTP** عبر `5` سيناريوهات (حمل مختلط `542.65 req/s`، قراءات `< 150ms p95`، سباق FEFO، سباق Deferred Refund، ومزامنة `LocalNode`) بـ **`GO` (`0 P0`, `0 P1`, `0` HTTP `500`, `0` تسرب RLS, `0/713` فروقات دفترية)** |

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
10. **[الفصل 10: الاختبارات، رحلة الـ Audit، ونتائج الأداء النهائية (Stage 1 + Stage 2)](#الفصل-10-الاختبارات-رحلة-الـ-audit-ونتائج-الأداء-النهائية-stage-1--stage-2)**
11. **[الفصل 11: الجسر إلى المرحلة الثالثة (`Stage 3: Purchasing`) وما بعدها](#الفصل-11-الجسر-إلى-المرحلة-الثالثة-stage-3-purchasing-وما-بعدها)**
12. **[الفصل 12: آلية عمل الـ AI وإدارة المراحل (`Stage 3, 4, 5+`) عبر `.agent/`](#الفصل-12-آلية-عمل-الـ-ai-وإدارة-المراحل-stage-3-4-5-عبر-agent)**

---

# الفصل 1: الصورة الكبيرة — إحنا بنبني إيه أصلاً؟

قبل ما ندخل في أي كود، لازم نسأل السؤال الأهم: **ليه مشروع `PharmacyERP` مش مجرد تطبيق CRUD عادي؟**

لأن نظام صيدليات حقيقي (Enterprise Multi-Tenant Pharmacy ERP) بيواجه **7 تحديات حقيقية في أرض الواقع**، وكل قرار هندسي في Stage 1 وStage 2 اتعمل عشان يحل تحدي منهم:

| # | التحدي الحقيقي في الصيدليات | الحل الهندسي الموجود فعلياً في الكود |
| :---: | :--- | :--- |
| **1** | **أكثر من سلسلة صيدليات على نفس السيرفر (`Multi-Tenancy`):** ممنوع صيدلية A تشوف دواء أو فاتورة أو رصيد صيدلية B حتى لو مبرمج نسي `WHERE`! | عزل من **5 طبقات دفاع** آخرها `PostgreSQL FORCE ROW LEVEL SECURITY` على **31/31 جدول** مع دور `erp_app` (`NOSUPERUSER NOBYPASSRLS`). |
| **2** | **انقطاع الإنترنت في الفروع (`Offline-First / Dual Runtime`):** الكاشير والصيدلي في الفرع لازم يبيعوا ويقبلوا مرتجعات حتى لو الإنترنت مقطوع. | نفس الكود يشتغل بوضع **`Cloud`** (إدارة مركزية + مزامنة + Canonical) ووضع **`BranchLocal`** (POS + مخزون + مرتجعات + `LocalNode` تفعيل ذاتي) مع طابور `SYNC_OUTBOX` / `SYNC_INBOX`. |
| **3** | **الدواء ليه تشغيلة وتاريخ صلاحية (`Batch / FEFO / GS1`):** لازم نبيع الأقرب للانتهاء أولاً (`FEFO`) ونمنع بيع المنتهي، وكمان نقرأ باركود الدواء المصري ثنائي الأبعاد (`GS1 DataMatrix`). | `InventoryBatch` بمعرّف حتمي (`Deterministic UUIDv5`) + `NON-LOT` للأجهزة + `FefoAllocationService` + `Gs1BarcodeParser` (`GET /api/v1/products/resolve-barcode`). |
| **4** | **وحدات القياس المتعددة (`Multi-UOM`):** الصيدلية تشتري بالعلبة (`BOX`) وتبيع بالشريط (`STRIP`) أو القرص (`TAB`) أو تعالج المرتجع بأي وحدة. | توحيد كل حركات الدفتر على **وحدة الأساس (`Base UOM`)** بدقة `numeric(18,4)` ومعامل تحويل `numeric(18,6)`، مع دعم الإدخال بالوحدة في المبيعات والمرتجعات (`entered_uom_id` + `entered_qty`). |
| **5** | **الرقابة المالية والدوائية (`Immutability & Separation of Duties`):** ممنوع حذف أو تعديل فاتورة صادرة أو حركة مخزون `POSTED` أو سجل تدقيق، ولازم فصل المهام في اعتماد المرتجعات. | `13` PostgreSQL Trigger + `REVOKE UPDATE/DELETE` على `erp_app` + عكس الحركات عبر `REVERSAL` + قيود اعتماد المرتجع (`approved_by_employee_id <> received_by_employee_id`). |
| **6** | **تأجيل رد النقدية عند المرتجع (`Deferred Cash Refunds`):** أحياناً المريض يرجّع دواءً الآن ويستلم المبلغ لاحقاً أو عبر نقطة الكاشير. | دعم `issue_cash_refund = false` على `POST /sales-returns` ثم التسوية لاحقاً عبر `POST /sales-returns/{id}/refund` بضمان Trigger واحد-الاتجاه (`NOT_REFUNDED -> REFUNDED`). |
| **7** | **التكامل مع الذكاء الاصطناعي (`AI Brain`) والـ Frontend:** منع تكرار العمليات عند ضعف الشبكة، وتوحيد واجهات القراءة بدون تسريب كلمات سر أو جداول داخلية. | `IdempotencyRecord` (`27` body + `2` header-only)، `OutboxEvent`، `5` واجهات قراءة Canonical موحدة على `CanonicalOutboxCursor`، وتوكنات خدمة `CanonicalReader`. |

## الرسم المعماري العام للمنظومة (`Cloud :5001` ↔ `BranchLocal :5002`)

```mermaid
flowchart LR
    FE["Frontend Web / POS\n(apps/erp-frontend)"]
    BRAIN["AI Brain Service\n(apps/brain)"]

    subgraph CLOUD["Cloud Hub (ERP_RUNTIME_MODE=Cloud)"]
        C_API["PharmacyERP.Api (76 Endpoints Contract)\n- Org, Branch, Employee, User & Catalog Admin\n- POST /auth/change-password & /branch-enrollment\n- Sync Engine (/api/v1/sync/*)\n- 5 Canonical Reads + 2 AI Config Writes"]
        C_DB[("Cloud PostgreSQL (erp_db)\n5 Schemas · 31 FORCE RLS Tables\nRole: erp_app (NOBYPASSRLS)")]
        C_API --> C_DB
    end

    subgraph BRANCH["BranchLocal Edge Node (ERP_RUNTIME_MODE=BranchLocal)"]
        B_API["PharmacyERP.Api\n- /api/v1/local-node/{status,activate,sync-now,reset}\n- Branch Auth (24h Token, ASSIGNED Scope)\n- POS Orders, FEFO Checkout, Returns & Refunds\n- Inventory Adjustments & Ledger"]
        B_DB[("Branch PostgreSQL\nSame 5-Migration Schema + SYNC_OUTBOX")]
        B_API --> B_DB
    end

    FE -- "Cloud Requests (JWT + Idempotency-Key)" --> C_API
    FE -- "POS & Branch Requests (JWT + Idempotency-Key)" --> B_API
    BRAIN -- "Canonical APIs (CanonicalReader / JWKS)" --> C_API
    B_API <-- "POST /branch-enrollment & /sync/operations\nGET /sync/bootstrap & /sync/changes" --> C_API
```

---

# الفصل 2: المعمارية وتنظيم المشروع — من أول سطر كود (`Onion + Wave 0`)

## 2.1 الطبقات الأربع متحدة المركز

الاعتمادية (`Dependency`) تمشي **للداخل فقط**: `Domain` ← `Application` ← `Infrastructure` ← `Api`.

```mermaid
flowchart TD
    API["PharmacyERP.Api\n(20 Controllers / 75 Actions + JWKS, Middlewares, Auth Policies, Filters)"]
    INFRA["PharmacyERP.Infrastructure\n(PharmacyDbContext + 5 Partials, 31 Configs, 5 Migrations, RLS, 13 Triggers, Workers, LocalNode)"]
    APP["PharmacyERP.Application\n(8 Feature Slices, Services, DTOs, Static Validators, Interfaces, Result<T>)"]
    DOM["PharmacyERP.Domain\n(31 Entities, 24 Enums, Address, DeterministicBatchIdGenerator, 6 DomainException Files)"]

    API --> APP
    API --> INFRA
    INFRA --> APP
    INFRA --> DOM
    APP --> DOM
```

### دور كل طبقة في الكود الحي:
1. **`PharmacyERP.Domain`:** `31` كيان عبر `5` Schemas (`Identity`, `Catalog`, `Inventory`, `Integration`, `Sales`) + مجلد `Purchasing` محجوز لـ Stage 3، مع `24` Enum، و`Address` و`DeterministicBatchIdGenerator`، و**صفر** اعتماد على EF Core أو ASP.NET Core.
2. **`PharmacyERP.Application`:** حزم الميزات (`Identity`, `Catalog`, `Inventory`, `Integration`, `Sales`, `Sync`, `Dashboard`, `LocalNode`) + `Common` (`Result<T>`, `PagedResult<T>`, `ApiErrorEnvelopeDto`, `CanonicalJsonHasher`, `CanonicalOutboxCursor`, واجهات Cross-Module). التحقق (`Validation`) مكتوب يدوياً بـ Static Validators سريعة بدون `FluentValidation`.
3. **`PharmacyERP.Infrastructure`:** `PharmacyDbContext` (مع 5 Partial Classes)، `31` ملف `IEntityTypeConfiguration<T>`، `5` Migrations، `UnitOfWork`، `TenantRlsConnectionInterceptor`، `DatabaseSecurityStartupCheck`، `JwksKeyProvider`، `UserSecurityStampValidator`، `BranchSyncAuthenticator`، `CanonicalReaderServiceTokenValidator`، `BranchNodeStateStore` (مشفر بـ DataProtection)، وWorkers الخلفية (`OutboxPublisherWorker`, `BranchSyncBackgroundWorker`)، و`DevDatabaseSeeder`.
4. **`PharmacyERP.Api`:** `20` Controller (موزعة على 24 ملف `.cs` باستخدام Partial Controllers للمبيعات والمرتجعات)، `ApiResultMapper`، `[AllowHeaderIdempotencyKey]`، و`8` سياسات صلاحيات.

## 2.2 استراتيجية "Wave 0 Clean Root Files"
- **`src/PharmacyERP.Api/Program.cs`** يظل ثابتاً لا يُلمس — التسجيلات تتم في `DependencyInjection.cs` والملفات الموديولية (`DependencyInjection.Sales.cs`, `DependencyInjection.Stage2.cs`, إلخ)، والـ Pipeline في `MiddlewareExtensions.cs`، و`GET /.well-known/jwks.json` عبر `JwksEndpointStartupFilter`.
- **`src/PharmacyERP.Infrastructure/Persistence/Database/PharmacyDbContext.cs`** يظل ثابتاً لا يُلمس — مجموعات `DbSet<T>` تضاف في Partial Classes (`.Identity.cs`, `.Catalog.cs`, `.Inventory.cs`, `.Integration.cs`, `.Sales.cs`, ومستقبلاً `.Purchasing.cs`)، والـ `OnModelCreating` يكتشف كل الـ Configurations تلقائياً ويفرض Global Tenant Filter و`DeleteBehavior.Restrict`.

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
    TENANT --> AUTHZ["10. UseAuthorization (8 Policies + Unified 401/403 Envelope)"]
    AUTHZ --> CTRL["11. AllowHeaderIdempotencyKey + Thin Controller -> Service -> UoW + RLS"]
```

### خريطة `RuntimeModeGuardMiddleware` الحية (`Cloud` vs `BranchLocal`)

- **متاح دائماً في الوضعين:** `GET /api/v1/canonical/capabilities`, `GET /.well-known/jwks.json`, `POST /api/v1/auth/{login,refresh,logout}`, `GET /api/v1/auth/me`, وجميع استعلامات `GET` للكتالوج والفروع والمستخدمين والموظفين والمخزون والمبيعات والفواتير والمرتجعات ولوحة التحكم (`/dashboard/overview`).
- **`Cloud`-Only (يرجع `404` على `BranchLocal`):**
  - كل العمليات على: `/api/v1/organizations*`, `/api/v1/canonical/*` (ما عدا `/capabilities`), `/api/v1/branch-enrollment*`, `/api/v1/sync*`.
  - عمليات الكتابة (غير `GET/HEAD/OPTIONS`) على: `/api/v1/auth/change-password`, `/api/v1/product-categories*`, `/api/v1/products*`, `/api/v1/inventory/locations*`, `*/reorder-rule`, `/api/v1/branches*`, `/api/v1/users*`, `/api/v1/employees*`.
- **`BranchLocal`-Only (يرجع `404` على `Cloud`):**
  - كل العمليات على: `/api/v1/local-node` و`/api/v1/local-node/*`.
  - عمليات الكتابة (غير `GET/HEAD/OPTIONS`) على: `/api/v1/inventory/adjustments`, `/api/v1/sales-orders*`, `/api/v1/sales-returns*` (بما فيها `/refund`).

---

# الفصل 4: قاعدة البيانات وعزل الصيدليات — `Multi-Tenancy`, `FORCE RLS` & `Triggers`

## 4.1 جدار الحماية ذو الـ 5 طبقات
1. **Layer 1 (`TenantResolutionMiddleware`):** استخراج `organization_id` حصرياً من JWT موقّع (أو من بيانات `LocalNode` المفعّل محلياً).
2. **Layer 2 (`EF Core Global Query Filter`):** تطبيق فلتر `OrganizationId` أوتوماتيكياً على كل الـ 31 كيان.
3. **Layer 3 (`UnitOfWork` Transaction-Local):** تنفيذ `SELECT set_config('app.organization_id', @orgId, true)` (`is_local = true`) في كل معاملة قراءة أو كتابة.
4. **Layer 4 (`TenantRlsConnectionInterceptor`):** رفض أي أمر SQL يخرج بدون Transaction نشطة أو بدون Tenant/SystemBypass.
5. **Layer 5 (`PostgreSQL FORCE RLS` + `erp_app` + `DatabaseSecurityStartupCheck`):** تفعيل `ENABLE` و`FORCE ROW LEVEL SECURITY` على **31/31 جدول** ومنع التشغيل لو المستخدم `SUPERUSER` أو `BYPASSRLS`.

## 4.2 الخريطة التراكمية لقاعدة البيانات (`5 Schemas · 31 Tables`)

| الـ Schema | الجداول الحية (`31` جدول) | عدد الجداول |
| :--- | :--- | :---: |
| **`identity`** | `ORGANIZATION`, `BRANCH`, `EMPLOYEE`, `USER_ACCOUNT`, `USER_BRANCH_ACCESS`, `BRANCH_ENROLLMENT`, `USER_REFRESH_TOKEN` | **7** |
| **`catalog`** | `PRODUCT_CATEGORY`, `PRODUCT`, `PRODUCT_UOM`, `PRODUCT_REORDER_RULE` | **4** |
| **`inventory`** | `INVENTORY_LOCATION`, `INVENTORY_BATCH`, `STOCK_BALANCE`, `INVENTORY_TXN`, `INVENTORY_TXN_LINE` | **5** |
| **`integration`** | `OUTBOX_EVENT_CURSOR`, `OUTBOX_EVENT`, `IDEMPOTENCY_RECORD`, `AUDIT_LOG`, `SYNC_OUTBOX`, `SYNC_INBOX`, `SYNC_BRANCH_CURSOR` | **7** |
| **`sales`** | `SALES_ORDER`, `SALES_ORDER_LINE`, `SALES_INVOICE`, `SALES_INVOICE_LINE`, `SALES_PAYMENT`, `SALES_RETURN`, `SALES_RETURN_LINE`, `SALES_REFUND` | **8** |

### الـ `5` EF Core Migrations الموحدة:
1. `20261121210049_Stage1InitialSchemaAndSecurity`: إنشاء الـ 4 Schemas الأولى و20 جدول + RLS + Triggers المخزون و`AUDIT_LOG`.
2. `20261121213818_AddUserSecurityStamp`: إضافة `security_stamp` وفهارس الأداء.
3. `20261130224645_Stage2SalesAndOfflineSync`: إنشاء schema `sales` (8 جداول) + جداول المزامنة (3 جداول) + أعمدة `runtime_credential_hash`/`runtime_credential_expires_at` على `BRANCH_ENROLLMENT` + ربط FKs المبيعات على `INVENTORY_TXN`/`LINE` + Stage 2 RLS (31/31) والـ Triggers.
4. `20261205230937_Stage2GlobalAuditHardening`: إضافة FKs من `PRODUCT_CATEGORY`/`IDEMPOTENCY_RECORD`/`AUDIT_LOG` إلى `ORGANIZATION` + فهارس أداء + Triggers حماية الإدراج بعد Commit (`xmin`) على سطور الفواتير والمرتجعات + منع حذف `SYNC_INBOX`.
5. `20261207154334_Stage2UxHardeningAndDeferredRefund`: إضافة `SETTLE_SALES_RETURN_REFUND` إلى `CK_SYNC_OUTBOX_operation_type` + تحديث Trigger المرتجعات للسماح بـ `NOT_REFUNDED -> REFUNDED` فقط + صلاحية عمودية `GRANT UPDATE (refund_status, refund_amount)` لـ `erp_app`.

### الـ `13` PostgreSQL Triggers لحماية النزاهة المالية والمحاسبية:
1. `trg_audit_log_immutable` (`integration."AUDIT_LOG"` — يمنع `UPDATE` و`DELETE`).
2. `trg_prevent_posted_inventory_txn_mutation` و`trg_prevent_posted_inventory_txn_line_mutation` (حماية دفتر المخزون `POSTED`).
3. `trg_prevent_sales_invoice_mutation` (يسمح فقط بتحديث أعمدة التسوية `paid_amount`, `refunded_amount`, `payment_status`, `updated_at` على الفاتورة).
4. `trg_prevent_sales_invoice_line_mutation`, `trg_prevent_sales_payment_mutation`, `trg_prevent_sales_refund_mutation` (Append-Only بالكامل).
5. `trg_prevent_posted_sales_return_mutation` و`trg_prevent_posted_sales_return_line_mutation` (حماية المرتجع `POSTED` مع استثناء التحول أحادي الاتجاه `NOT_REFUNDED -> REFUNDED` على `refund_status`/`refund_amount`).
6. `trg_prevent_sync_inbox_result_code_mutation` (تثبيت `result_code` بمجرد تعيينه ومنع `DELETE` على `SYNC_INBOX`).
7. `trg_prevent_post_commit_sales_invoice_line_insert` و`trg_prevent_post_commit_sales_return_line_insert` (فحص `xmin` لمنع حقن سطور إضافية بعد `COMMIT`).
8. `trg_verify_txn_line_source_ownership` (`CONSTRAINT TRIGGER DEFERRABLE INITIALLY DEFERRED` للتحقق من تطابق سطور المخزون مع رأس وخط المصدر في المبيعات/المرتجعات).

---

# الفصل 5: موديول `Identity & Auth` (الهوية، الحظر 5 دقائق، وتغيير كلمة المرور)

- **RS256 JWT + JWKS:** مفتاح 3072-bit RSA عبر `GET /.well-known/jwks.json`. مدة التوكن **`15 دقيقة`** على `Cloud` و**`24 ساعة`** على `BranchLocal` (مع تقييد الفرع تلقائياً إلى `ASSIGNED` و`[ENROLLED_BRANCH_ID]` وإسقاط `sync:retry`). Refresh Token صالح 30 يوماً مع كشف إعادة الاستخدام وقتل العائلة بالكامل.
- **الحظر الأمني (`5` محاولات / `5` دقائق — `Prompt A`):** عند إدخال 5 كلمات مرور خاطئة متتالية (أو المحاولة أثناء الحظر)، يرجع `POST /api/v1/auth/login` كود **`403 FORBIDDEN`** مع HTTP Header **`Retry-After: <seconds>`** و`error.details[]` (`lockout_end`, `retry_after_seconds`) ليعرض الـ Frontend عداد تنازلي `MM:SS`.
- **تغيير كلمة المرور الذاتي (`POST /api/v1/auth/change-password` — `Cloud`-only):** يتيح لأي مستخدم مصادق عليه تغيير كلمة مروره (بالتحقق من `current_password` وكلمة جديدة `>= 12` حرف مختلفة)، ويدوّر `SecurityStamp` ويسحب كل Refresh Tokens فوراً.
- **نقل الموظف وتعطيله التلقائي (`PATCH /api/v1/employees/{id}`):** تغيير `branch_id` ينقل فرعه الأساسي في `USER_BRANCH_ACCESS` مع الحفاظ على فروعه الإضافية وتدوير `SecurityStamp`؛ وتعطيل الموظف (`is_active: false`) يعطل `UserAccount` المرتبط تلقائياً (بينما إعادة تفعيل الموظف لا تعيد تفعيل الحساب تلقائياً). كما يرفض `POST /employees` تاريخ تعيين مستقبلي (`hired_on > orgBusinessDate`).
- **إنشاء مستخدم (`POST /api/v1/users`):** يشترط عند `branch_scope = ASSIGNED` أن تشمل `branch_ids` فرع الموظف الأساسي (`employee.branch_id`).
- **الـ `scopes[]` المغلقة (`IdentityScopeCatalog.cs`):**
  - `Admin` (`ALL`, `Cloud`): `["user:admin", "inventory:read", "inventory:write", "sales:read", "sales:write", "return:read", "return:write", "sync:retry"]`
  - `Admin` (`ASSIGNED` أو `BranchLocal`): نفس القائمة بدون `"sync:retry"`
  - `Pharmacist`: `["inventory:read", "inventory:write", "sales:read", "sales:write", "return:read", "return:write"]` *(تكافؤ كامل في المبيعات والمرتجعات مع `Cashier`)*
  - `Cashier`: `["inventory:read", "sales:read", "sales:write", "return:read", "return:write"]`
- **الـ `8` سياسات صلاحيات (`AuthorizationPoliciesExtensions.cs`):** `AdminOnly`, `OrgAdminOnly`, `PlatformProvisionerOnly`, `PosCashierOrAdmin`, `SalesReadAccess`, `SalesReturnWriteAccess`, `SyncAdminOnly`, و`CanonicalRead` (تدعم `Admin`, `Pharmacist`, و`CanonicalReader` service tokens).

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
    BRANCH ||--o{ SALES_ORDER : serves
    SALES_ORDER ||--|{ SALES_ORDER_LINE : contains
    SALES_ORDER ||--o| SALES_INVOICE : completes_as
    SALES_ORDER ||--o| INVENTORY_TXN : sale_issue
    SALES_INVOICE ||--|{ SALES_INVOICE_LINE : contains
    SALES_INVOICE ||--o{ SALES_PAYMENT : paid_by
    SALES_INVOICE ||--o{ SALES_RETURN : returned_against
    SALES_INVOICE ||--o{ SALES_REFUND : settlement
    SALES_RETURN ||--|{ SALES_RETURN_LINE : contains
    SALES_RETURN ||--o{ SALES_REFUND : refunds
    SALES_RETURN ||--o{ INVENTORY_TXN : return_and_scrap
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
    Cloud-->>Local: RepeatableRead Snapshot (Identity, Catalog, UOMs, Reorder, Locations — Zero Stock!)
    Local->>Worker: Apply Bootstrap + Wake Sync Worker
```

- **الدفع (`Push`: `POST /api/v1/sync/operations`):** يعتمد على توكن الفرع `X-Branch-Enrollment-Token` (ويرفض أي Bearer JWT). `SyncPushService` يعالج العمليات بالترتيب الصارم `branch_sequence` داخل معاملة مستقلة تقفل `SYNC_BRANCH_CURSOR` (`FOR UPDATE`)، وتتحقق من `operation_id` و`SHA-256` للحمولة، وتطبّق الحقائق المحاسبية الدقيقة عبر `SyncOperationApplier` لـ `POST_INVENTORY_ADJUSTMENT`, `COMPLETE_SALES_ORDER`, `POST_SALES_RETURN`, و`SETTLE_SALES_RETURN_REFUND` وتنسخ سجل `AUDIT_LOG` الأصلي بـ `LogWithIdAsync`.
- **سياسة التعارض (`SyncConflictClassifier` & `SyncRetryService`):** الأخطاء الحتمية (`23503`, `23505`, `23514`, `DomainException`) تُسجل في `SYNC_INBOX` كـ `CONFLICT` وتوقف تقدم المؤشر عند رأس الطابور حتى يعيدها مشرف السحابة بـ `POST /api/v1/sync/operations/{operationId}/retry` (`SyncAdminOnly`: `Admin` + `sync:retry`)؛ أما الأعطال المؤقتة (`40001`, `40P01`, شبكة) فتتراجع للخلفية بـ Exponential Backoff.
- **السحب (`Pull`: `GET /api/v1/sync/bootstrap` & `/changes`):** يسحب التغييرات من السحابة بعد مؤشر `OUTBOX_EVENT` مع تصفية أصداء نفس الفرع، ولو رجع `409 SYNC_CURSOR_EXPIRED` يعيد العامل سحب `bootstrap` تلقائياً.
- **نقاط التحكم المحلية (`/api/v1/local-node/*` — `BranchLocal`-only):** `GET status` (عام)، `POST activate` (عام)، `POST sync-now` (`Admin,Pharmacist`)، و`POST reset` (`Development`-only لإعادة تعيين العقدة).

## 9.2 الواجهات الموحدة (`Canonical APIs`) والعقود الآلية (`OpenAPI`)
- جميع القراءات الـ 5 (`products`, `inventory`, `sales`, `orders`, `returns`) أصبحت موحّدة على `CanonicalOutboxCursor` + `PagedResult<T>` وتحت سياسة `CanonicalRead` (`Admin`, `Pharmacist`, `CanonicalReader`).
- كتابات الـ AI (`configuration/products`, `configuration/reorder-rules`) ترجع `CanonicalWriteResultDto` بـ `status = "succeeded"` وتسجّل `AuditActorType.AI_ASSISTED` + `source_prompt_id`.
- **`ContractsArtifactSyncTests.cs`** يثبت آلياً مطابقة `/swagger/v1/swagger.json` لـ `apps/erp-backend/contracts/openapi.v1.json` (كل الـ `76` Endpoint، `156` Schema، `20` Enum نصي، الـ `13` رد `201 + Location`) ومطابقته مع حزمة الجذر `../../contracts/openapi.erp.yaml`.

---

# الفصل 10: الاختبارات، رحلة الـ `Audit`، ونتائج الأداء النهائية

## 10.1 الاختبارات الآلية (`1,167` Test Methods — `0 Warnings, 0 Failed, 0 Skipped`)
- **`PharmacyERP.UnitTests`:** **`989` أسلوب اختبار** (`1,775+` حالة منفذة) تغطي الـ Domain، المبيعات، المرتجعات، المزامنة، `Gs1BarcodeParser`، `Dashboard`، `LocalNode`، التحقق، `CanonicalJsonHasher`، والـ Middlewares.
- **`PharmacyERP.IntegrationTests`:** **`178` أسلوب اختبار** (`283+` حالة منفذة) على PostgreSQL حقيقي عبر `ThrowawayPostgresDatabaseProvisioner` بدور `erp_it_app` و`FORCE RLS` على 31 جدول، تغطي العزل، التزامن، الـ Triggers الـ 13، `Sales`، `Sync`، `LocalNode`، و`ContractsArtifactSyncTests`.

## 10.2 حصاد مراجعات الـ Audit ونتائج الأداء (`16_STAGE2_FINAL_BENCHMARK_REPORT.md`)
- **Stage 1 (`01_`..`11_`):** إغلاق فجوات الـ Superuser، تصعيد الصلاحيات، تدوير `SecurityStamp`، منع `ABBA Deadlock`، توحيد `snake_case` و`D-01..D-06`، واجتياز `126,645` طلب سعة + `100,000` طلب محاكاة إنتاجية Dual-Host (`0` HTTP `500`، `0/240` فروقات دفترية).
- **Stage 2 (`12_`..`16_`):** معالجة `GA-001..048` (حماية رصيد المرتجع غير المدفوع، تفعيل `xmin` Triggers، حماية `SYNC_INBOX`، تفعيل `LocalNode`، وتحسينات `BENCH-001/002` التي خفضت `/canonical/inventory` من `4,825ms` إلى `58–103ms p95` و`/inventory/balances` إلى `40–103ms p95`).
- **النتيجة النهائية في `16_STAGE2_FINAL_BENCHMARK_REPORT.md` (`2026-12-07` — قرار `GO`):**
  - **`13,851` طلب HTTP** عبر `5` سيناريوهات (`0 P0`, `0 P1`, **`0` HTTP `500`**, **`0` Deadlocks `40P01`**, **`0` تسرب RLS**, **`0 / 713` فروقات دفترية**):
  - **Scenario 1 (حمل مختلط 15 عامل، Cloud + 4 BranchLocal):** `12,071` طلب، **`542.65 req/s`** (`p50=3.20ms`, `p95=85.93ms`).
  - **Scenario 2 (قراءات صافية 12 عامل):** `1,440` طلب، `251.87 req/s` (`p95=109.85ms` — كل المسارات `< 150ms p95`).
  - **Scenario 3 (سباق 16 عامل FEFO على 5 وحدات):** `5` نجاح (`200`) + `11` رفض (`409 OUT_OF_STOCK`)، الرصيد النهائي `0.0000`.
  - **Scenario 4 (سباق Deferred Refund + `GA-001` + `GA-004`):** فائز واحد فقط في كل موجة مع سقف استرداد دقيق (`96.00`).
  - **Scenario 5 (تفعيل ذاتي + مزامنة تحت الضغط بين قاعدتين):** `291/291` `/sync/bootstrap` (`p95=31.40ms`), تفعيل `LocalNode` (`684.37ms`), ومزامنة `4/4` عمليات (بما فيها `SETTLE_SALES_RETURN_REFUND`) بصفر فروقات على السحابة.

---

# الفصل 11: الجسر إلى المرحلة الثالثة (`Stage 3: Purchasing`) وما بعدها

الأساس جاهز بالكامل لاستقبال **Stage 3 (المشتريات والموردين)** عبر schema `purchasing` (`6` جداول: `SUPPLIER`, `PURCHASE_ORDER`, `PURCHASE_ORDER_LINE`, `SUPPLIER_PAYMENT`, `VENDOR_RETURN`, `VENDOR_RETURN_LINE`)، حيث تم تجهيز الأعمدة والقيم مسبقاً:
- أعمدة `purchase_order_id`, `vendor_return_id`, `purchase_order_line_id`, `vendor_return_line_id` محجوزة بالفعل في `INVENTORY_TXN` و`INVENTORY_TXN_LINE`.
- قيم `PURCHASE_RECEIPT`, `VENDOR_RETURN_OUT` موجودة في `InventoryTransactionType`، وقيم `RECEIVE_PURCHASE_ORDER`, `CANCEL_REMAINING_PURCHASE_ORDER`, `POST_VENDOR_RETURN` موجودة في `SyncOperationType` والـ DB `CHECK`.
- كود الخطأ `EXPIRY_POLICY_VIOLATION` (`422`) وكائن القيمة `Address` (`ComplexProperty`) والواجهات المشتركة `INonLotBatchInitializer` و`IProductInventoryUsageChecker` جاهزة للاستخدام المباشر.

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

# 3. التحقق الكامل قبل أي PR (Wave 0 + Build 0 Warnings + Migrations Sync + 1,167 Tests + Contracts)
powershell -ExecutionPolicy Bypass -File .\.agent\skills\execute-stage-task\scripts\verify-task.ps1 -Full
```
