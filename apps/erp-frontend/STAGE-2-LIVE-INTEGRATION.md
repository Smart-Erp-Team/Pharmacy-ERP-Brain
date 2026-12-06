# Stage 2 Live Integration & QA Readiness (`apps/erp-frontend`)

**المرجع:** `STAGE-2-FRONTEND-PLAN.md` (Wave 5) · `contracts/FRONTEND.md` (§§8–9) · `contracts/openapi.erp.yaml`

---

## Deliverable A — MSW Frontend Sign-off (Waves 0–4)

تم إغلاق تنفيذ واجهة Stage 2 (العمليات `#1–#11` وبوابة التفعيل `GET /canonical/capabilities`) والتحقق منها بالكامل على **MSW** عبر الموجات 0–4:

| التحقق (Cwd: `apps/erp-frontend`) | النطاق | الحالة |
|---|---|---|
| `tsc -b` & `npm run build` | الأنواع الصارمة + حزمة الإنتاج | PASS |
| `npx tsc -p tsconfig.e2e.json --noEmit` | أنواع اختبارات Playwright E2E | PASS |
| `npm run lint` | ESLint + Prettier rules | PASS |
| Stage 2 Vitest Suites | `permissions`, `capabilities`, `stageGate`, `posSessionStorage`, `cartStore`, `salesNormalizers`, `salesKeys`, `salesOrdersApi/hooks`, `salesInvoicesApi/hooks`, `salesReturnsApi/hooks`, شاشات الطلبات/الفواتير/المرتجعات + Checkout | PASS |
| Stage 2 Playwright E2E (MSW) | `stage2-pos-checkout.spec.ts` (3) + `stage2-returns.spec.ts` (2) + `stage2-rbac-runtime.spec.ts` (4) | **9 / 9 PASS** |

---

## Deliverable B — Live Backend QA Readiness & Deferred Scenarios

### 1. Local Backend Inspection Result (`apps/erp-backend/`)
تم فحص نسخة الباك المحلية (قراءة فقط):
- `CanonicalCapabilitiesService.cs`: يُرجع **`Stage: 1`** ثابتة، و`SupportedReads` على Cloud هي `["products", "inventory"]` فقط.
- `SalesOrdersController.cs` و`SalesReturnsController.cs`: هياكل `partial class` فارغة (13 سطرًا بدون endpoints).
- لا يوجد `SalesInvoicesController` ولا `SyncController` ولا endpoints قراءة Canonical لـ Stage 2 (`sales` / `orders` / `returns`).
- **النتيجة:** المستودع المحلي للباك لا يزال على **Stage 1**؛ تفعيل الاختبار الحي يتطلب بيئة QA منشورة تدعم `stage: 2`.

### 2. Prerequisites to Request from Backend Owners
قبل بدء جلسة Live QA (`VITE_ENABLE_MSW=false`) يُطلب من فريق الباك:
1. عنوانا **`Cloud` API** و**`BranchLocal` API** (`/api/v1`) مرتبطان **بنفس منظمة QA**.
2. رقم نسخة الباك / **commit hash** المنشور على كل بيئة وقت الاختبار.
3. حسابات QA للأدوار الثلاثة: `Admin` (`ALL` و`ASSIGNED`)، `Pharmacist`، و`Cashier` مع كلمة مرور صالحة لكل منها.
4. رصيد مخزون فعلي كافٍ على فرع الاختبار (شامل منتجات بوحدتي بيع نشطتين + دفعات FEFO).

### 3. Deferred Scenarios Table
| Scenario | Owner | Reason | Impact |
|---|---|---|---|
| **Offline `BranchLocal` checkout → `Cloud` sync dedupe** (`#12/#14/#15`) | Backend (`AH-12` worker) + QA | المزامنة تعمل بين خدمة الفرع والـ Cloud عبر `X-Branch-Enrollment-Token` ولا يديرها المتصفح؛ الباك المحلي على Stage 1 | لا يمكن إثبات وصول العملية من `BranchLocal` إلى `Cloud` مرة واحدة بدون تكرار إلا على بيئتي QA منشورتين |
| **Real concurrency race on last stock** | Backend + QA | MSW يحاكي `409 OUT_OF_STOCK` أحادي الخيط؛ السباق الحقيقي على آخر رصيد مع rollback في قاعدة البيانات يتطلب طلبين متزامنين ضد باك حي | التحقق النهائي من قفل المخزون/FEFO تحت التزامن مؤجل لبيئة QA الحية |
| **14/15-day Organization TZ boundary** (`POST /sales-returns`) | Backend + QA | حساب نافذة اليوم 14 شاملةً بتوقيت المنظمة (`business_date`) يتم على السيرفر؛ الباك المحلي لا ينفذ `SalesReturnsController` بعد | التحقق من قبول اليوم 14 ورفض اليوم 15 بتوقيت المنظمة مؤجل للباك الحي |
| **24h enrollment token expiry** (`X-Branch-Enrollment-Token`) | Backend (`AH-12` / Identity) | انتهاء اعتماد التشغيل بعد 24 ساعة وإعادة الاعتماد يخصان عامل الفرع المحلي وليس متصفح ERP | مؤجل لاختبار التكامل بين خدمة الفرع والـ Cloud |

---

## Sync (#12–15) & Canonical (#16–18) Boundary Audit

### 1. Frontend `src/` Grep Audit Results
تم فحص `apps/erp-frontend/src/` بالكامل:
- **Zero** استدعاءات من المتصفح لمسارات `/sync/operations` أو `/sync/bootstrap` أو `/sync/changes` أو `/canonical/sales` أو `/canonical/orders` أو `/canonical/returns`.
- **Zero** تخزين أو إرسال لهيدر `X-Branch-Enrollment-Token` للمزامنة في كود المتصفح (الموجود فقط هو مسار Stage 1 العام `POST /branch-enrollment` في `src/features/branches/api/branchesApi.ts`).
- **Zero** مؤقتات أو عمال مزامنة في المتصفح (`setInterval` موجود فقط لعدّاد رمز التسجيل في `EnrollmentTokenModal.tsx`، و`setupWorker` خاص بـ MSW في `src/mocks/browser.ts`).
- جاهزية الأنواع والصلاحيات محصورة في `canRetrySync` (`src/lib/auth/permissions.ts`) و`RetrySyncOperationRequest` (`src/types/api.ts`) مع اختبارات وحدة فقط، و**بدون أي زر UI غير معتمد**.

### 2. `#13` Admin Sync Retry (`POST /api/v1/sync/operations/{operationId}/retry`) — Product-Decision Gate
- **الصلاحية:** `Cloud` فقط + `Admin` + `branch_scope === 'ALL'` + scope `sync:retry`.
- **عقد OpenAPI:** يطلب `operationId` في المسار وجسم `{ reason }` بطول `3..500` حرف، ولا يصرّح بهيدر `Idempotency-Key` (على عكس كتابات POS الخمس).
- **قرار المنتج المطلوب قبل أي UI:** لا يوجد endpoint في Stage 2 لسرد عمليات التعارض وجلب `operationId`؛ لذا يبقى زر `retry` الإداري معلّقًا حتى يعتمد المنتج مصدر `operationId` وسياسة الهيدر لهذا المسار.

### 3. Canonical Feeds (`#16–18`) & Stage 1→2 Transition Checks
- المسارات `GET /canonical/sales|orders|returns`: **`Cloud`-only**، قراءة فقط بدون PII، متاحة لـ `Admin | Pharmacist | CanonicalReader` (`403` لـ `Cashier` أو `organization_id` مخالف).
- الترقيم: `cursor` معتم (Base64Url `CanonicalOutboxCursor`، يرجع `422` عند التلف) و`limit` ضمن `1..1000` (الافتراضي `100`).
- **تحوّل Stage 1 → Stage 2 (`FRONTEND.md §9`):** تتوحّد قراءتا `products` و`inventory` على `OUTBOX_EVENT.event_sequence` (`string? cursor` + `PagedResult<T>`)، وتتحوّل نتيجة كتابات الإعداد من `status: "APPLIED"` إلى `status: "succeeded"`.

---

## Live QA Runbook (`VITE_ENABLE_MSW=false`)

> **مهم:** أوقف MSW بالكامل (`VITE_ENABLE_MSW=false`) ولا تعتمد على service worker أو mock session. لا تحفظ كلمات المرور أو التوكنات في أي ملف أو سجل.

### 1. تشغيل سكريبت الفحص الحي (`tests/e2e/stage2-live-smoke.mjs`)
من داخل `d:\University\Project\Pharmacy-ERP-Brain\apps\erp-frontend`:

**أولًا — فحص بيئة `Cloud`:**
```powershell
$env:LIVE_API_BASE_URL = "https://<cloud-qa-host>/api/v1"
$env:LIVE_ORG_CODE = "<QA_ORG_CODE>"
$env:LIVE_USERNAME = "<QA_USERNAME>"
$env:LIVE_PASSWORD = "<QA_PASSWORD>"
$env:LIVE_EXPECTED_RUNTIME = "Cloud"
node tests/e2e/stage2-live-smoke.mjs
```

**ثانيًا — فحص بيئة `BranchLocal`:**
```powershell
$env:LIVE_API_BASE_URL = "http://<branch-local-host>/api/v1"
$env:LIVE_ORG_CODE = "<QA_ORG_CODE>"
$env:LIVE_USERNAME = "<QA_USERNAME>"
$env:LIVE_PASSWORD = "<QA_PASSWORD>"
$env:LIVE_EXPECTED_RUNTIME = "BranchLocal"
node tests/e2e/stage2-live-smoke.mjs
```

### 2. تشغيل التطبيق يدويًا ضد الباك الحي
```powershell
$env:VITE_ENABLE_MSW = "false"
$env:VITE_API_BASE_URL = "http://<branch-local-host>/api/v1"
npm run dev
```

### 3. قالب سجل التحقق اليدوي (Live QA Log Template)
| البند | القيمة المسجلة |
|---|---|
| **Backend Version / Commit** | `<commit-or-tag>` |
| **Runtime Mode** | `Cloud` / `BranchLocal` |
| **User / Role / Branch Scope** | `<username> / <role> / <ALL|ASSIGNED>` |
| **Active Branch ID** | `<branch-uuid>` |
| **Created Sales Order ID** | `<order-uuid>` |
| **Created Sales Invoice ID** | `<invoice-uuid>` |
| **Created Sales Return ID** | `<return-uuid>` |
| **Smoke & Manual QA Result** | `PASS` / `FAIL` + ملاحظات |
