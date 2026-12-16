# خطة تنفيذ تحديثات ERP Frontend بعد Stage 2

**تاريخ المراجعة** 12 ديسمبر 2026 · **فرع التنفيذ** `stage3/omar_mashhour` · **نقطة المقارنة الحالية** `1db9d72` · **مرجع خطة Stage 2 الأصلي** `feat/erp-frontend-integration` عند `3bf12c2`

> **تعليمات لكل من ينفذ أي Wave**  
> افحص السلوك الموجود أولًا، ثم عدّل الجزء الناقص فقط. لو المهمة متنفذة، اختبرها وسجّل دليلها. لو متنفذة جزئيًا، كمّل نفس المسار. أنشئ ملفًا أو Hook أو Component جديدًا فقط لو فيه مسؤولية فعلية ملهاش مكان مناسب في الموجود. أسماء الملفات في الخطة أماكن تبدأ منها المراجعة، وليست قائمة ملفات مطلوب إنشاؤها.

## ترتيب التنفيذ

[ملف التسليم 15](./15_FRONTEND_INTEGRATION_HANDOFF_STAGE2_FINAL.md) يحدد نطاق التغييرات ومواصفاتها في الأقسام `1–12.16` والقسم 13. **اتبع ترتيب الموجات العشر هنا.** تبدأ الخطة بحماية بيانات الفرع وعمليات البيع، ثم تعالج دقة البيانات والصلاحيات، وبعدها تنتقل إلى الواجهة المشتركة والشاشات التي تستخدمها. أرقام الأقسام داخل التفاصيل تشير إلى ملف 15. [جدول المطابقة](#coverage) يربط بنود القسم 13 بالموجات الجديدة.

| الموجة | نطاق العمل | مرجع ملف 15 | سبب الترتيب |
| --- | --- | --- | --- |
| [1](#wave-1) | التفعيل وإلغاء ربط الجهاز | 1–6، 9.2–9.3، 10.2 | أغلق مسار المسح غير الآمن وطابق الفرونت مع العقد قبل الاعتماد على البيانات الجديدة. |
| [2](#wave-2) | رد الأموال وعكس المخزون والمسودات | 7.1، 9.4–9.5، 12.16.1 | احمِ العمليات المالية من إعادة التنفيذ وامنع العكس غير المسموح. |
| [3](#wave-3) | المزامنة ودقة المخزون والأداء | 7.2–7.3، 9.1 | تأكد من صحة البيانات بعد المزامنة قبل إعادة تصميم عرضها. |
| [4](#wave-4) | المسح بالباركود والمرتجعات وصلاحيات الفروع | 9.6، 10.1، 10.3–10.5 | ثبّت قواعد التشغيل ومصادر أسماء الفروع قبل تغيير الشريط العلوي. |
| [5](#wave-5) | الخط والهوية والمكوّنات المشتركة | 12.1، 12.4–12.6، 12.10، 12.12.2 و12.12.4، 12.14–12.16 | وحّد الأزرار والنوافذ والنسخ والبحث قبل ربطها بالشاشات. |
| [6](#wave-6) | الإشعارات والأخطاء والتعافي | 5.1، 12.13، 12.15.2 | وحّد إشعارات الجلسة والنماذج باستخدام مكوّنات العرض والنسخ الجاهزة. |
| [7](#wave-7) | التنقل والصلاحيات وحالة الاتصال | 12.1–12.3، 12.12.3، 12.14.3، 12.15.5 | طبّق قواعد الفروع والـ Runtime دون تعطيل الوصول أو تبديل الفرع. |
| [8](#wave-8) | الكتالوج والمخزون وعرض البيانات | 12.7–12.8، 12.10–12.11، 12.14.4، 12.16.2–3 و12.16.5–6 | اربط المؤشرات الصحيحة بالمكوّنات، ووحّد البحث والروابط والمعرّفات. |
| [9](#wave-9) | إلغاء الطلب والدفع والطباعة | 12.9، 12.12.1، 12.16.4 | اختبر مسار الكاشير كاملًا بعد استقرار المبالغ والنسخ وتنسيق المستندات. |
| [10](#wave-10) | الصفحة العامة ومسار الدخول | 11.1–11.4 | استفد من الهوية والتوجيه المستقرين مع إبقاء تشغيل أجهزة الفروع سريعًا. |

افتح **تفاصيل التنفيذ** داخل كل موجة. تضم القيم والنصوص ومسارات الملفات وحالات الاختبار المطلوبة. نفّذ البنود المشتركة مرة واحدة، وتحقّق من تكاملها عند انتقالها بين موجتين. مثلًا، تضيف دعم التركيز في النافذة المشتركة في Wave 5، ثم تستخدمه عند فتح الدفع في Wave 9. إذا وجدت وظيفة مكافئة، وثّق موضعها ووسّعها عند الحاجة حتى لو اقترح المثال الإنجليزي ملفًا جديدًا.

**عند تداخل التعليمات** — يسري فلتر آخر 14 يومًا واختصار `Ctrl+B` وفق §13. يظهر مرجع الدعم للمستخدم مع `5xx` فقط. يشمل Toggle الصغير الصفوف الستة. لمقاسات إجراءات الصفوف اتبع §§12.14.4 و12.15.4، وللجدول §12.14.2.7. راجع اختبارات §12.11 مع التعديلات المعنية. يعاد التحقق من التكامل بعد آخر موجة. بقي اقتراحا §7.4 اختياريين في نهاية الخطة.

اقرأ [MEMORY](./MEMORY.md) و[STRUCTURE](./STRUCTURE.md) و[DESIGN](./DESIGN.md) وحالة `git status -sb`. تحقّق من أي تغييرات بعد نقطة المقارنة قبل افتراض أن مشكلة ما ما زالت قائمة.

### التوافق مع Stage 3

هذه المراجعة تخص استمرار عمل شاشات Stage 1 وStage 2 أثناء دمج المشتريات. لا تضف شاشات أو مسارات مشتريات ضمن الخطة. احتفظ بالموجات العشر، ونفّذ بنود التوافق داخل الموجة المعنية.

| ما راجعناه في 12 ديسمبر | أثره على التنفيذ |
| --- | --- |
| فرع التنفيذ يطابق `origin/stage3-dev` عند `1db9d72`. شجرة الفرونت في `origin/main` عند `4ab7257` تطابق مرجع الخطة الأصلي. | حافظ على تغييرات الملفات الستة الموضحة في 1.4. لا تستبدلها بنسخة الفرع القديم. |
| ملف `contracts/openapi.erp.yaml` فيه 76 عملية. عقد الباك إند المحلي فيه نفس العمليات والتعريفات القديمة و8 عمليات إضافية للاستلام وإلغاء المتبقي ومرتجعات الموردين. | ولّد الأنواع من YAML المعتمد فقط. [معاينة المشتريات](../../contracts/STAGE3_CONTRACT_PREVIEW.md) تصف هدف 107 عمليات عند `AH3-05`. أعد مقارنة العقود عند نشرها ولا تفترض تفعيلها كلها الآن. |
| في `1db9d72` تعلن `CanonicalCapabilitiesService` المرحلة 2 رغم أن `IdentityScopeCatalog` يرسل صلاحيات مشتريات. | اختبر هذا المزيج صراحةً، إلى جانب Stage 2 التقليدية وStage 3. لا تستنتج رقم المرحلة من الصلاحيات. |
| الفرع `origin/stage3/ahmed-salah-branch` عند `bdbccf6` يحتوي على رد المرحلة 3 ودعم إضافي لمزامنة المشتريات. لم يندمج في نقطة المقارنة. | استخدمه لإعداد حالات الاختبار في 3.1 و4.3. راجع التنفيذ المدمج والرد الفعلي قبل اعتبار التكامل متاحًا. |

**فحص نسخة المشروع المحلية**

- [ ] اعتمد على النسخة المحلية في كل موجة دون الاتصال بالمستودع البعيد. من جذر المشروع راجع `git status -sb` و`git rev-parse --short HEAD`، وافحص التغييرات المحلية منذ نقطة المقارنة باستخدام `git diff --stat 1db9d72 -- apps/erp-frontend contracts apps/erp-backend`.
- [ ] راجع `GET /api/v1/canonical/capabilities` في بيئة الاختبار المتاحة لكل من Cloud وBranchLocal. إذا أعلن أيٌّ منهما `stage: 3` أو وصل تغيير المرحلة إلى الباك إند المستهدف قبل Wave 4، قدّم **بند 4.3 فقط** مع اختباراته قبل أعمال الموجة الحالية. سجّل تنفيذه مرة واحدة ثم أعد التحقق عند الوصول إلى Wave 4. عند غياب الخادم استخدم MSW وسجّل أن التحقق الحي معلّق.
- [ ] الموجات 1 و2 و3 و4 و6 و7 و8 تتضمن الفحوص الإضافية أدناه. في Wave 5 حافظ على استثناء `expected_on`. تستمر Wave 9 وWave 10 بنطاقهما الحالي مع اختبار عدم تراجع البيع والدخول.

### قواعد تنفيذ ثابتة

- **التزم بهدف الموجة الحالية.** تتبّع المسار من الشاشة إلى الـ Hook والـ API والـ Normalizer والـ Cache والاختبار. غيّر الطبقات المتأثرة فقط. متعيدش كتابة شاشة كاملة عشان تعديل شرط أو حقل.
- **أعد استخدام الموجود.** حافظ على `apiClient`، ومصدر الجلسة في `authStore`، وبيانات السيرفر في TanStack Query، ومحاولات البيع في `posSessionStorage`. تجنب تكرار الـ Query Keys والـ Stores والـ API Clients. لو منطق قائم محتاج مشاركة، انقله أو وسّع واجهته مع الحفاظ على المستهلكين الحاليين.
- **احترم حدود المشروع.** اتبع اتجاهات الاستيراد في `STRUCTURE.md`. مرّر المسارات للـ Features من الـ Router. لا تستورد من ملفات داخلية لميزة أخرى. احتفظ بـ TypeScript الصارم وتجنب `any` والتحويلات غير الآمنة، وحافظ على حد 150 سطرًا لملفات الواجهة المعدلة قدر الإمكان.
- **راجع العقد الفعلي.** مصدر التوليد هو [OpenAPI](../../contracts/openapi.erp.yaml). قارن عند التعارض مع [عقد الباك إند](../erp-backend/contracts/openapi.v1.json) والتنفيذ الفعلي. لا تعدّل العقود أو الباك إند ضمن إصلاحات الفرونت، ولا تعدّل `src/types/generated/` يدويًا. سجّل ما يحتاج الفريق الآخر بوضوح.
- **حافظ على جودة الواجهة في كل تعديلات §12.** استخدم متغيرات `@theme` من `src/styles/main.css` في Tailwind v4 والتزم بـ `STRUCTURE.md` دون تغيير عقد الباك إند. حافظ على كامل دعم إمكانية الوصول وتغطية اختبارات Vitest. حدّث الاختبارات المتأثرة بدل تعطيلها، وتحقق من لوحة المفاتيح والتركيز والأسماء المقروءة لقارئ الشاشة.
- **اختبر السلوك.** عدّل اختبارات السلوك القديم لما تتغير القاعدة، وحافظ على اختبارات الصلاحيات والحالات السلبية. استخدم MSW لمحاكاة الفشل. لا تختبر المسح على جهاز فرع حقيقي أو بيانات تشغيلية.
- **أغلق كل موجة بدليل.** شغّل الاختبارات المتأثرة أولًا، ثم الأوامر التالية من `apps/erp-frontend`. راجع `git diff` و`git status -sb` وتأكد من عدم دخول تعديلات جانبية. سجّل الفشل أو الاختبار غير المنفّذ صراحةً.

```bash
npm run build
npm run lint
npm run test
```

**صيغة تسليم كل موجة** — ما كان موجودًا، وما تم تعديله، وأي إضافة احتاجت سببًا مستقلًا، والملفات المتأثرة، ونتائج الاختبارات، والبنود المتبقية. لا تُعلّم بندًا كمكتمل لمجرد وجود اسمه في الكود.

---

## Wave 1

### التفعيل وإلغاء ربط الجهاز

**التركيز الأساسي** — منع أي مسح غير مقصود، والحفاظ على الجلسة والعمليات المعلقة عند الفشل. هذه أول أولوية بعد تحديث `9b76042`.

**مرجع التسليم** — الأقسام 1–6 و9.2 و9.3 و10.2.  
**ابدأ من** `localNodeApi.ts` و`localNodeNormalizers.ts` و`useLocalNode.ts` و`client.ts` و`authStore.ts` و`LocalNodeBootGuard.tsx` وصفحة التفعيل و`NodeRuntimeControl.tsx` و`localNodeHandlers.ts`.

**ترتيب العمل داخل الموجة** — ابدأ بإزالة أزرار المسح العامة والمباشرة في 1.2، ثم ولّد الأنواع وحدّث التحويل والاختبارات معًا. أكمل إعدادات الجهاز المحمية والتوجيه في 1.2 و1.3، واختبر الموجة كوحدة واحدة قبل إتاحتها.

### 1.1 — تحديث الأنواع والتفعيل

- [x] ولّد الأنواع بأمر `npm run codegen:paths && npm run format` كما هو محدد في `package.json`، وتحقق من `src/types/generated/api-paths.ts`. راجع فرق التنسيق ولا تضم تغييرات على ملفات غير مرتبطة. حدّث الـ Normalizers والـ MSW والاختبارات في نفس التعديل. في مراجعة النسخة السابقة، التوليد وحده أظهر خطأين في `localNodeNormalizers.ts` لأن الأنواع المطبّعة تستخدم `Required<>`.
- [x] أضف للعدادات السبعة الموجودة العدادات الثمانية التالية، وتحقق أنها أعداد صحيحة غير سالبة. اختبر الصفر والقيمة المفقودة والسالبة والنوع الخطأ. أضف `synced_operations_count` و`local_data_cleared` لرد المسح مع التحقق من النوع.
- [x] حدّث الوصف وبطاقة نجاح التفعيل لتوضيح تحميل المخزون والتاريخ وعرض العدادات. احتفظ بحالة الانتظار الحالية. يتولى الباك إند `GET /sync/bootstrap` داخليًا، فلا تضف طلب Bootstrap من المتصفح أو تخزين بيانات اعتماد المزامنة فيه.

| بيانات المخزون | بيانات المبيعات |
| --- | --- |
| `inventory_batches_synced` | `sales_orders_synced` و`sales_invoices_synced` |
| `stock_balances_synced` | `sales_payments_synced` و`sales_returns_synced` |
| `inventory_txns_synced` | `sales_refunds_synced` |

- [x] في `ActivateBranchPage.tsx` و`ActivateLocalNodeSuccessCard.tsx` اعرض نتائج المخزون والمبيعات بعد التفعيل. عدّادا المسح يخصان نتيجة المسح وحدها. اختبر أن الفواتير التاريخية المؤهلة تسمح ببدء مرتجع محلي دون الاتصال بـ Cloud.

- [x] طبّق `requireNonNegativeInteger` و`requireBoolean` في `normalizeActivateLocalNodeResponse` و`normalizeLocalNodeResetResponse`. غطِّ قيم `ActivateLocalNodeResponse` و`LocalNodeResetResponse` في اختبارات التحويل والمحاكاة. لا ترسل `X-Branch-Enrollment-Token` من الواجهة. عند وجود عمليات غير متزامنة، لا تعتبر عدادات اللقطة وحدها إثباتًا لتطبيق كل صف على الجهاز.

<details>
<summary>تفاصيل التنفيذ 1.1 — أمثلة الردود وأسماء الحقول وسيناريوهات التفعيل (§§2–4)</summary>

##### `200 OK` Response (`LocalNodeResetResponse`)

```json
{
  "reset": true,
  "is_enrolled": false,
  "message": "Local node decommissioned: pending offline operations verified synced, local branch data purged, and node enrollment binding cleared.",
  "synced_operations_count": 3,
  "local_data_cleared": true
}
```

_This example assumes no statically configured `ENROLLED_BRANCH_ID`. When that setting remains present, the successful response can have `is_enrolled: true` and a message noting that static enrollment remains configured._

_(New additive fields: `synced_operations_count: number`, `local_data_cleared: boolean`.)_

##### `409 Conflict` Response (`ApiErrorEnvelopeDto`)

```json
{
  "error": {
    "code": "CONFLICT",
    "message": "Cannot reset local node while 2 pending offline operation(s) remain unsynced. Cloud ERP could not be reached to drain pending operations.",
    "details": [
      {
        "field": "pending_outbox_count",
        "issue": "2 unsynced offline operation(s) remain in SYNC_OUTBOX."
      }
    ],
    "trace_id": "00-..."
  }
}
```

##### Updated `200 OK` Response Example

```json
{
  "organization_id": "11111111-1111-4111-8111-000000000001",
  "organization_code": "MEDCARE",
  "branch_id": "11111111-2222-4111-8111-000000000001",
  "branch_code": "BR-01",
  "branch_name": "Main Branch",
  "cloud_base_url": "http://localhost:5001",
  "credential_expires_at": "2026-12-10T18:00:00Z",
  "bootstrap_applied": true,
  "synced_at": "2026-12-09T18:00:00Z",
  "employees_synced": 6,
  "users_synced": 5,
  "categories_synced": 12,
  "products_synced": 118,
  "product_uoms_synced": 280,
  "locations_synced": 3,
  "reorder_rules_synced": 144,
  "inventory_batches_synced": 42,
  "stock_balances_synced": 48,
  "sales_orders_synced": 20,
  "sales_invoices_synced": 13,
  "sales_payments_synced": 13,
  "sales_returns_synced": 5,
  "sales_refunds_synced": 4,
  "inventory_txns_synced": 56
}
```

Immediately after `POST /api/v1/local-node/activate` succeeds on a new or replacement branch device:

- **Inventory pages** (`/api/v1/inventory/balances`, `/batches`, `/summary`, `/transactions`) immediately show the branch's real on-hand stock, expiry dates, and historical ledger transactions instead of starting at `0`.
- **Sales & Returns pages** (`/api/v1/sales-orders`, `/api/v1/sales-invoices`, `/api/v1/sales-invoices/summary`, `/api/v1/sales-returns`, `/api/v1/dashboard/overview`) immediately show the branch's full historical orders, invoices, payments, returns, and refunds.
- **Offline Returns on Historical Invoices:** Cashiers/Pharmacists/Admins can immediately process offline `POST /api/v1/sales-returns` against historical invoices hydrated from Cloud (within the 14-day return window).

</details>

### 1.2 — مسار المسح والصلاحيات

- [x] أزل `ActivateLocalNodeDevResetBar` من صفحة التفعيل وأزل زر `Reset Local Node` المباشر من الـ Topbar. عند ارتباط الجهاز، اعرض ملخص الفرع ورابط الدخول وإرشادًا للوصول لإعدادات الجهاز بحساب Admin.
- [x] أزل `VITE_ENABLE_LOCAL_NODE_RESET` من صفحة التفعيل و`Dockerfile` و[Compose المحلي](../../infrastructure/docker-compose.local.yml) بالتنسيق مع مالك البنية التحتية. حافظ على إعدادات الخدمات الأخرى.
- [x] أتح إعدادات الجهاز للمستخدم المخوّل في `BranchLocal` فقط، بما في ذلك Production. تحقّق من دور Admin ووصوله للفرع. حافظ على `Sync Now` للـ Admin والـ Pharmacist. أعد استخدام `apiClient` الذي يضيف Bearer بالفعل، وأرسل `POST /api/v1/local-node/reset` بلا Body.
- [x] اعرض في الشريط حالة الفرع مثل `BranchLocal: MED-DT` وعدّاد `Pending Sync: N`. داخل إعدادات الـ Admin، ضمّن زر `Sync Now` في بطاقة الحالة مع الفرع وCloud URL وآخر Bootstrap والعدد الحالي للعمليات المعلقة من `status`. استخدم مسار المزامنة نفسه في الموضعين.
- [x] في نافذة التأكيد، وضّح محاولة المزامنة أولًا، ثم مسح البيانات المحلية وإنهاء الجلسات عند النجاح. اشترط كتابة `branch_code` الصحيح، وعطّل التنفيذ إذا تعذّر التحقق من الكود. امنع الإغلاق والضغط المتكرر أثناء الطلب.

- [x] اجعل المدخل من `Terminal Settings` في الشريط، وافصل بطاقة الحالة عن منطقة الخطر `Unlink & Wipe Branch Terminal`. أزل استدعاء `ActivateLocalNodeDevResetBar.tsx` من صفحة التفعيل. احتفظ بتفعيل الجهاز غير المرتبط بتوكن المرة الواحدة وبزر `Continue to sign in` للجهاز المرتبط.

| النتيجة | السلوك المطلوب |
| --- | --- |
| `200` | استخدم الرد الفعلي وعدد العمليات وحالة المسح. أعد استخدام `resetSession()` لتنظيف الجلسة وPOS والكاش، ثم حدّث حالة العقدة فورًا وأعد التحقق في الخلفية. انتقل إلى `/activate-branch` باستخدام `replace` بلا وميض Login. |
| `is_enrolled: true` مع نجاح المسح | وضّح استمرار الربط الثابت عبر `ENROLLED_BRANCH_ID`. لا تعرض أن الجهاز انفصل ولا تعيد استخدام بيانات فرع قديمة على أنها مؤكدة. |
| `401` | استخدم التجديد الموجود للجلسة الحقيقية فقط. لا تطلق إشعار انتهاء جلسة لزائر بلا Tokens. وحّد إشعار الانتهاء عند تزامن عدة طلبات. |
| `403` أو `404` | ميّز رفض الصلاحية أو الفرع عن عدم إتاحة العملية على Cloud. |
| `409 CONFLICT` | أبقِ الجلسة والـ Modal مفتوحتين. اعرض `error.message` وتفصيل `pending_outbox_count` من `details[].issue`، وحدّث العدد من `status` عند الحاجة. أتح إعادة المحاولة بعد حل السبب. |
| انقطاع أو Timeout | اعتبر النتيجة غير مؤكدة. أعد فحص حالة الجهاز قبل إعادة المحاولة. لا تفترض الفشل أو النجاح ولا تكرر المسح تلقائيًا. |

- [x] قبل تنظيف الجلسة، افحص وجود Access أو Refresh Token للعقدة النشطة. لا ترسل `notifySessionEnd('expired')` لزائر بلا جلسة. عند النجاح امسح Tokens الخاصة بـ `branchLocal` وحدها، ثم املأ `localNodeKeys.status('branchLocal')` فورًا بـ `is_enrolled: res.is_enrolled` و`pending_outbox_count: 0` مع بقية حقول الحالة الصحيحة قبل إعادة الجلب. استخدم `res.message` للربط الثابت، وأظهر عدد العمليات المتزامنة عند وجودها.
- [x] عند نجاح المسح وفك الربط فعليًا، اعرض `toast.success` مرة واحدة قبل الانتقال. لو `res.synced_operations_count > 0` استخدم `Synced ${res.synced_operations_count} operation(s) and unlinked terminal.` ولو العدد صفر استخدم `Local branch data cleared and terminal unlinked.` عند استمرار الربط الثابت اعرض `res.message` بدل رسالتي فك الربط.

### 1.3 — بدء التشغيل والمهل

- [x] عدّل `LocalNodeBootGuard` لانتظار الحالة على BranchLocal قبل تركيب الصفحات، مع Retry وSwitch to Cloud عند تعذر الاتصال. حافظ على تخطي الطلب في Cloud وعلى صفحة التفعيل خارج أي حلقة توجيه.
- [ ] خصّص مهلة كل من `activate` و`reset` و`sync-now` حسب القياس وحدود السيرفر. المهلة العامة 15 ثانية قد لا تكفي. المسح قد ينفذ 10 دورات، ومهلة 30 ثانية تخص طلب Cloud منفردًا. لا تعتبر 120 ثانية سقفًا مضمونًا. لو تعذّر تحديد سقف كلي، سجّل الحاجة لآلية متابعة من الباك إند.
- [x] حدّث MSW ليحاكي الأدوار والتعارض والمزامنة الناجحة والربط الثابت. استبدل اختبار `ActivateBranchPage.test.tsx` الذي يتوقع مسحًا عامًا باختبار يمنعه.

- [x] اختبر في MSW طلب المسح بلا JWT (`401`)، ومن `Pharmacist` أو `Cashier` (`403 FORBIDDEN`)، ومن Admin خارج نطاق الفرع (`403 FORBIDDEN_BRANCH`)، وعلى Cloud (`404 NOT_FOUND`). تحقّق من إخفاء إعدادات المسح عن غير المخوّلين وإتاحتها للمسؤول المخوّل في Production على الفرع المحلي.
- [x] اختبر `409` عند تعارض أو تعذّر الوصول مع بقاء عمليات، ثم `200` بعد تفريغها، ونجاح المسح مع عدّاد صفر ومع الربط الثابت. تحقّق من الجلسة والبيانات والإشعار والتوجيه في كل حالة. لا تغيّر `nginx.conf` لمهلة API ما دام يقدم ملفات ثابتة فقط.

<details>
<summary>تفاصيل التنفيذ 1.2 و1.3 — طلب المسح وحدود المهلة (§§2 و4 و5.3)</summary>

- **Method & Path:** `POST /api/v1/local-node/reset`
- **Required Header:** `Authorization: Bearer <admin_access_token>`
- **Request Body:** None (empty)
- **Possible Status Codes:**
  - `200 OK` — Decommission succeeded; local DB & binding cleared.
  - `401 Unauthorized` — Missing or invalid JWT, or an expired access token when no valid refresh flow can re-authenticate the request.
  - `403 Forbidden` — Caller is not an `Admin` or lacks access to the enrolled branch (`FORBIDDEN` / `FORBIDDEN_BRANCH`).
  - `404 Not Found` — Running on `Cloud` runtime.
  - `409 Conflict` — Unsynced offline operations remain in `SYNC_OUTBOX` after auto-sync attempt.

- **Note on Activation Duration:** Because full branch history is downloaded during `/api/v1/local-node/activate`, ensure the frontend HTTP timeout on the activation request is generous (recommended `>= 60s`) and keep the loading spinner active until the response returns.

- **Required Fix:** Set explicit per-request timeouts in `src/lib/api/localNodeApi.ts` based on bounded server work. A fixed `120_000ms` is not a safe upper bound for reset: up to 10 drain cycles can each make Cloud requests subject to the effective `BranchSyncWorkerOptions.HttpTimeout` (30 seconds by default), plus local processing. Give reset a documented server-side overall time bound and set the client timeout above that bound with processing margin; if the work cannot be bounded, use a job/progress flow instead of assuming a two-minute request is sufficient. Choose activation's timeout from measured or bounded full-history bootstrap duration; do not treat two minutes as guaranteed for an unbounded history. Keep `/sync-now` aligned with its own server-side execution bound (the current 60-second suggestion is only a starting point).

</details>

<details>
<summary>تفاصيل التنفيذ 1.2 و1.3 — نصوص التأكيد، التنبيه ومحاولات الاسترداد (§§5.1، 6، 9.2)</summary>

1. **Remove `ActivateLocalNodeDevResetBar`** from `/activate-branch` completely. When `isEnrolled === true`, show a helper note under **"Continue to sign in"**: _"To unlink or move this terminal to another branch, sign in as an Admin and open **Local Node & Sync Settings**."_
  2. **Fix false "Session Expired" toast in `src/lib/api/client.ts` & `src/App.tsx`:**
     - In `client.ts` (`endExpiredSession` / 401 handler), only call `notifySessionEnd('expired')` if a local session actually existed (`Boolean(tokenStorage.getAccessToken(activeNode) || tokenStorage.getRefreshToken(activeNode))`). If the user was already unauthenticated, reject the error cleanly without firing "Your session has expired".
     - After migrating `App.tsx` to `sonner` (§12.13), pass `{ id: 'session-expired' }` to `toast.error('Your session has expired. Please sign in again.')` so concurrent `401`s update the same toast.

1. **Pre-check summary inside modal:** Show current `pending_outbox_count` from `GET /api/v1/local-node/status` and clearly state:
   - _"Pending offline operations will be synced to Cloud first."_
   - _"If Cloud cannot be reached or a sync conflict exists, reset will be blocked and no local data will be lost."_
   - _"Once synced, all local branch data on this terminal will be wiped and all users will be signed out."_
2. **Typed confirmation guard:** Require the Admin to type the bound `branch_code` (e.g., `MED-DT`) to enable the red **"Sync & Unlink Terminal"** button.
3. **In-flight loading state:** Disable modal close/buttons and display _"Syncing pending operations & clearing local terminal data..."_.
4. **Error handling (`409 CONFLICT`):** Keep the Admin logged in and keep the modal open with a danger `<Alert>` displaying `error.message` and the remaining `pending_outbox_count` (with a **"Retry Sync & Reset"** button).

1. In `LocalNodeBootGuard.tsx`, while `activeNode === 'branchLocal' && statusQuery.isPending`, render a lightweight centered loading state (`Checking BranchLocal node status...`) instead of `{children}`; if `statusQuery.isError`, show a recoverable `"Cannot reach BranchLocal service"` screen with a `Retry` button and `Switch to Cloud Hub` fallback.
  2. In `useResetLocalNodeMutation.onSuccess(res)`: after `resetSession()`, seed the cleared cache immediately with `is_enrolled: res.is_enrolled` (`pending_outbox_count: 0`) via `queryClient.setQueryData(localNodeKeys.status('branchLocal'), ...)` (and still invalidate in the background) so `LocalNodeBootGuard` routes directly to `/activate-branch` with zero flash to `/login`.

</details>

### 1.4 — الحفاظ على تغييرات الفريق واختبار الجهاز مع المشتريات

- [x] حافظ على قبول `purchasing:read` و`purchasing:write` و`purchasing:admin` في `src/lib/api/normalizers.ts` و`src/types/generated/common.ts`، وعلى رفض الصلاحيات المجهولة. راجع `contracts/schemas/common.json`. أمر `codegen:paths` يولّد `api-paths.ts` فقط. لا تعدّل `common.ts` يدويًا.
- [x] حافظ على استدعاء `getExpectedRolePermissions` من `src/mocks/salesSeed.ts`، وعلى تغطية `src/lib/api/normalizers.test.ts` و`src/test/permissions.test.ts` و`src/test/contract-fixtures.test.ts`. وسّع الموجود في 4.3 ولا تكرر مصفوفة الصلاحيات داخل الموك.
- [x] اختبر تسجيل الدخول وتجديد الجلسة واستعادتها في `authStore.test.ts` مع `stage: 2` بالرد القديم وبرد يحتوي صلاحيات مشتريات حسب الدور. تحقّق من استخدام `user.scopes` الفعلية بعد التجديد، ومن بقاء مسح الجهاز مقصورًا على Admin المخوّل في BranchLocal.
- [x] اختبر التفعيل بالحقول المعتمدة في 1.1 دون اشتراط عدادات مشتريات إضافية أو استدعاء Bootstrap من المتصفح. سجّل أي حقول جديدة للمراجعة عند تعديل عقد التفعيل.
- [x] اختبر في MSW عدادًا يشمل عمليات مشتريات معلقة، ثم فشل تفريغها مع `409` وبقاء الجلسة والبيانات، ثم نجاح التفريغ والمسح مع `200`. وضّح أن المسح يشمل بيانات المشتريات المحلية. تحقّق من تنظيف الكاش ومنع ظهور بيانات الفرع السابق. فحص حذف صفوف الموردين والطلبات والمدفوعات والمرتجعات مسؤولية اختبار الباك إند في بيئة معزولة.

**دليل الإتمام** — اختبر الدور والـ Runtime، والضغط المكرر، والمهلة، ونجاح المسح بحالتي الربط، ورفضه مع بقاء المستخدم وبياناته، وتفعيل جهاز جديد ثم قراءة المخزون والفواتير. استخدم `localNodeNormalizers.test.ts` و`apiClientRefresh.test.ts` و`AppShell.test.tsx` و`stage2-branch-local.spec.ts` وما يرتبط بها.

**قبل إغلاق Wave 1**

- [x] تحقّق من الحقول العشرة، وجرّب إلغاء الربط دون عمليات معلقة، وبعد مزامنتها، وعند تعذّر تفريغها. اربط كل حالة بالنتيجة المتوقعة للجلسة والبيانات ومسار التوجيه.
- [x] شغّل `npm run build` و`npm run lint` و`npm run test`. سجّل نتائج الثلاثة وأي اختبار تعذّر تشغيله في سجل التسليم.

---

## Wave 2

### رد الأموال وعكس المخزون والمسودات

**التركيز الأساسي** — استعادة نتيجة العملية المالية بعد انقطاع الرد، ومنع عرض إجراء عكس غير صالح.

**مرجع التسليم** — 7.1 و9.4 و9.5 و12.16.1.  
**ابدأ من** `useSalesReturns.ts` و`SettleRefundModal.tsx` و`posSessionStorage.ts` و`useSalesOrders.ts` و`useAdjustmentForm.ts` و`LedgerTxnDetailModal.tsx`.

### 2.1 — التسوية والطلبات

- [x] طبّق على تسوية الـ Refund نمط حفظ المحاولة المستخدم في إنشاء المرتجع وإتمام البيع. مرّر معرّف الفرع الفعلي إلى العملية واربط المفتاح بالفرع ونوع العملية و`returnId` وتوقيع المحتوى. لا تستبدل محاولة مجهولة النتيجة بطلب مختلف.
- [x] أعد نفس `Idempotency-Key` عند إعادة نفس الطلب بعد انقطاع أو مهلة أو `5xx` أو Refresh في نفس الجلسة. امسح المحاولة عند النجاح أو الرفض النهائي المؤكد فقط، مع الحفاظ على حمايات التعارض الموجودة.
- [x] حدّث عدّاد `open_draft_orders_count` في Dashboard بعد إنشاء وإلغاء Draft عبر `invalidateDashboardOverviewQueries` الموجود. احتفظ بتحديثات تفاصيل الطلب والقوائم وإتمام البيع.

- [x] استخدم نطاق `sales-returns:settle-refund` في `useSettleSalesReturnRefundMutation`.

### 2.2 — ضوابط العكس وتحميل السجل

- [x] اجمع شرط العكس في مكان مشترك بين القائمة ونافذة التفاصيل. اشترط صلاحية الكتابة و`POSTED` وحركة يدوية من `OPENING_BALANCE` أو `ADJUSTMENT_IN` أو `ADJUSTMENT_OUT`. استبعد المعكوس سابقًا، وامنع عكس البيع `SALE_ISSUE` والمرتجع `SALES_RETURN_IN` والسكراب `SCRAP_OUT` والمشتريات وحركة العكس نفسها. اشرح مسار تصحيح المبيعات المناسب.
- [x] لا تحمّل تاريخ الحركات عند فتح تسوية عادية. فعّل استعلام الأهداف عند اختيار `REVERSAL` فقط باستخدام صفحات أو فلتر النوع. لا تعتبر غياب حركة العكس من الصفحة الحالية دليلًا على عدم حدوثها. تعامل مع رفض السيرفر `409 INVALID_STATE_TRANSITION` وحدّث النتائج.
- [x] اختبر في `AdjustmentsAndLedger.test.tsx` حركتي `PURCHASE_RECEIPT` و`VENDOR_RETURN_OUT` بحالة `POSTED` لمستخدم يحق له إجراء تسويات. يجب ظهورهما في السجل وغيابهما من قائمة أهداف العكس ومنع زر `Reverse transaction` في التفاصيل. حافظ على إمكانية عكس حركة يدوية مؤهلة. استخدم الأنواع المعروفة في `catalogInventoryNormalizers.ts` و`useLedgerHistoryState.ts`.

- [x] طبّق قائمة السماح `OPENING_BALANCE | ADJUSTMENT_IN | ADJUSTMENT_OUT` بشرط `isManuallyReversibleTxnType` مشترك في `inventoryAdjustmentSchema.ts` أو في موضع مشترك مناسب. افحص `reverses_inventory_txn_id` للحركات المعكوسة، وعدّل شرح عدم قابلية العكس في نافذة التفاصيل.

<details>
<summary>تفاصيل التنفيذ 2.1 و2.2 — شرط العكس ومفتاح المحاولة وتحديث المسودات (§§7.1 و9.4–9.5 و12.16.1)</summary>

  1. Enable the reversal transactions query **only** when `shouldLoadLookups && transactionType === 'REVERSAL'`.
  2. Filter `reversibleTransactions` strictly to manual adjustment types (`OPENING_BALANCE`, `ADJUSTMENT_IN`, `ADJUSTMENT_OUT`) and exclude any transaction whose `inventory_txn_id` is already referenced by an existing `REVERSAL`'s `reverses_inventory_txn_id`.
  3. Prefer paginated/recent loading (e.g., last `50` transactions or filtered by `type`) instead of unbounded `fetchAllPages`.

  - Export a single shared predicate `isManuallyReversibleTxnType(type)` in `src/features/inventory/hooks/useAdjustmentForm.ts` (or `inventoryAdjustmentSchema.ts`) permitting ONLY `'OPENING_BALANCE' | 'ADJUSTMENT_IN' | 'ADJUSTMENT_OUT'` — used by **both** `useAdjustmentForm.ts` (§7.1) and `LedgerTxnDetailModal.tsx`.
  - When `txn.status === 'POSTED'` and `!isManuallyReversibleTxnType(txn.transaction_type)` (e.g., `SALE_ISSUE`), hide `Reverse transaction` and adjust the info `<Alert>` copy to note that sales/return movements are corrected via **Sales Returns**, not manual inventory reversals.

- **Required Fix:** Reuse `posSessionStorage` (scope `{ branchId, operation: 'sales-returns:settle-refund', entityId: returnId, signature }`) or `getStableAttemptKey` inside `useSettleSalesReturnRefundMutation`, clearing the stored attempt only on `200 OK` or definitive non-retryable `4xx` rejection.

- **Required Fix:** Call `invalidateDashboardOverviewQueries(queryClient)` inside `onSuccess` of both `useCreateSalesOrderMutation` and `useCancelSalesOrderMutation`.

</details>

**دليل الإتمام** — اختبر ضياع الرد بعد نجاح التسوية ثم إعادة المحاولة بنفس المفتاح واسترجاع النتيجة دون تسوية ثانية. اختبر تغيّر المحتوى والفرع، وتحديث عدد المسودات فورًا، وكل أنواع الحركات من المدخلين. تحقّق من غياب طلبات سجل العكس عند فتح `ADJUSTMENT_IN`.

**قبل إغلاق Wave 2**

- [x] اختبر التسوية في `SettleRefundModal.test.tsx` و`stage2-returns.spec.ts`، واختبر العكس في `AdjustmentsAndLedger.test.tsx`. تأكّد من بقاء استعادة محاولة الدفع في `stage2-checkout-recovery.spec.ts` سليمة.
- [x] شغّل `npm run build` و`npm run lint` و`npm run test`. سجّل نتائج الثلاثة وأي اختبار تعذّر تشغيله في سجل التسليم.

---

## Wave 3

### المزامنة ودقة المخزون والأداء

**التركيز الأساسي** — عرض أرقام صحيحة للفرع كله، مع تقليل الطلبات والحفاظ على معنى كل مؤشر.

**مرجع التسليم** — 7.2 و7.3 و9.1.  
**ابدأ من** `useLocalNode.ts` و`useInventoryBranchState.ts` و`useInventoryQueries.ts` و`StockOverviewKpiCards.tsx` و`useDashboardOverview.ts` و`StockBalanceProductRow.tsx`.

### 3.1 — ما يتجدد بعد المزامنة

- [x] بعد نجاح `POST /api/v1/local-node/sync-now` حدّث دائمًا `localNodeKeys.all` و`DASHBOARD_OVERVIEW_QUERY_KEY`. لتغطية §7.3 و§9.1 معًا، عند `res.pull_pages_applied > 0 || res.bootstrap_applied || res.synced_operations_count > 0` نفّذ `invalidateQueries` لكل مجالات القراءة للفرع، بما فيها المنتجات والوحدات وقواعد إعادة الطلب والمخزون والمبيعات والفروع والموظفون والمستخدمون. لو تغيّرت صلاحيات الجلسة، استخدم مسار تحديث المستخدم الحالي أيضًا.

- [x] اختبر طرفي شرط §13 `pull_pages_applied > 0 || bootstrap_applied` كلًّا على حدة، ثم اختبر رفع عمليات فقط وفق §7.3، وأخيرًا نجاح المزامنة بلا تغييرات. تحقّق من تحديث كل المجالات في كل حالة من الثلاث الأولى، ومن تحديث الحالة والـ Dashboard حتى في الرابعة، دون إعادة تحميل الصفحة.
- [x] اختبر عدّاد العمليات وحالات الانتظار والفشل وإعادة المحاولة مع `RECEIVE_PURCHASE_ORDER` و`CANCEL_REMAINING_PURCHASE_ORDER` و`POST_VENDOR_RETURN`. هذه عمليات يتعامل معها الباك إند. اعتمد على رد `sync-now` و`status` في الواجهة، دون اشتراط وصول نوع العملية للمتصفح أو بناء آلية إعادة إرسال محلية.
- [x] تحقّق من تحديث أرصدة المخزون والسجل والمنتجات والـ Dashboard بعد نجاح المزامنة وفق الشرط السابق. إذا وُجدت مفاتيح استعلام للموردين وأوامر الشراء والمرتجعات والمدفوعات، شملها بالتحديث وفق نطاق المؤسسة والفرع. تجنّب إنشاء مفاتيح أو Hooks لواجهات غير موجودة.
- [ ] في `1db9d72` توجد عمليات تصدر من الفرع، بينما تطبيق هذه العمليات في `SyncOperationApplier` على Cloud ضمن التغييرات المنتظرة. اختبر الفشل والنجاح بـ MSW الآن. بعد الدمج، تحقّق في بيئة معزولة من مزامنة الموردين وأوامر الشراء، والفشل ثم الاستئناف بلا تكرار، وتحديث العداد وحماية المسح في 1.4. سجّل نتيجة الاختبار الحي منفصلة. **تم اختبار MSW، والتحقق الحي بعد الدمج معلّق.**

### 3.2 — مصادر أرقام المخزون وعدد الطلبات

- [x] أوقف تقديم أول 200 رصيد أو تشغيلة باعتبارها إجمالي الفرع. استخدم مؤشرات `dashboard/overview` المطابقة، و`stock_status` للمعاينات مع الحفاظ على صفحات الأرصدة الحالية. شارك قراءة الـ Dashboard وفق حدود `STRUCTURE.md` دون تكرار الـ API أو استيراد Hook داخلي بين ميزتين.
- [x] أزل طلب `GET /products/{id}` لكل منتج في Overview وBalances. استخدم اسم المنتج وSKU والوحدة والموقع والتشغيلة من `StockBalanceDto`. اجلب التفاصيل الناقصة عند الحاجة فقط، مثل `expiry_alert_days` عند التوسيع. احتفظ بطلب ملخص المنتج المرتبط بفتح الصف.
- [x] حافظ على إظهار المعزول والمسحوب، وراعِ تاريخ المؤسسة وحدود الصلاحية والكمية. فرّق بين صفوف الأرصدة وعدد التشغيلات الفريدة. قد يضم فلتر الصلاحية صفوفًا بصفر مخزون بينما عداد Dashboard يشترط كمية موجبة.

- [x] في `useSyncLocalNodeMutation` راجع `pull_pages_applied` و`bootstrap_applied` و`synced_operations_count`. استخدم `useDashboardOverviewQuery(branchId)` لمؤشرات السيرفر و`useInventoryBalancesQuery` بفلاتر `EXPIRED` و`NEAR_EXPIRY` لمعاينة التنبيهات، و`LOW_STOCK` و`OUT_OF_STOCK` عند الانتقال للتفاصيل. اختبر عدم تحميل تفاصيل المنتجات جماعيًا في التبويبين.

- [x] راجع `useStockOverviewData` و`useStockBalancesState` و`useBalanceProductDetails` معًا.

<details>
<summary>تفاصيل التنفيذ 3.2 — مؤشرات السيرفر وحقول الأرصدة (§7.2)</summary>

  - `GET /api/v1/dashboard/overview?branch_id={id}` already returns **exact server-side SQL KPI counts** (`active_products_count`, `low_stock_count`, `out_of_stock_count`, `near_expiry_batches_count`, `expired_batches_count`) with zero 200-row truncation.
  - `GET /api/v1/inventory/balances?branch_id={id}&stock_status=EXPIRED|NEAR_EXPIRY|LOW_STOCK|OUT_OF_STOCK` already evaluates `expiry_alert_days` and `PRODUCT_REORDER_RULE` **server-side** and returns `product_sku`, `product_name`, `base_uom_code`, `location_code`, `batch_number`, `expires_on`, and `quality_status` directly on every `StockBalanceDto` row.
- **Recommended Fix:** Power Stock Overview KPI cards from `useDashboardOverviewQuery(branchId)` and power the Stock Alerts preview table from `useInventoryBalancesQuery({ branch_id, stock_status: 'NEAR_EXPIRY' | 'EXPIRED' })` — eliminating up to 200 N+1 `GET /products/{id}` calls per view.

</details>

**قرار مهم قبل استبدال مؤشرات المخزون** — `active_products_count` يحسب المنتجات النشطة في كتالوج المؤسسة. لا تعرضه تحت عنوان عدد المنتجات ذات المخزون في الفرع. إجمالي الوحدات المتاحة والمواقع النشطة والتشغيلات المعزولة أو المسحوبة لها تعريفات مختلفة أيضًا. استخدم مؤشرًا مطابقًا بعنوان صحيح، أو احتفظ بمصدر دقيق للمؤشر، أو سجّل احتياجًا لتجميع من الباك إند. لا تُخفِ تحذير النتيجة الجزئية قبل توفير بديل صحيح.

**دليل الإتمام** — جرّب فرعًا بأكثر من 200 رصيد ومنتج مكرر في أكثر من موقع. قارن المؤشرات بالبيانات المرجعية وسجّل عدد الطلبات قبل وبعد بكاش فارغ. غيّر سعرًا وصلاحية ثم نفّذ Sync Now وتحقق من تحديث الشاشة دون Reload ومن عدم اختلاط بيانات فرعين.

**قبل إغلاق Wave 3**

- [x] سجّل عدد طلبات تفاصيل المنتج عند فتح القائمة ثم توسيع صف واحد. راجع `inventory-branch-sync.spec.ts` و`inventory-read.spec.ts`، وحدّد مصدر كل رقم معروض ووحدة عدّه ونطاق الفرع.
- [x] شغّل `npm run build` و`npm run lint` و`npm run test`. سجّل نتائج الثلاثة وأي اختبار تعذّر تشغيله في سجل التسليم.

---

## Wave 4

### المسح بالباركود والمرتجعات وصلاحيات الفروع

**التركيز الأساسي** — منع أخطاء التشغيل قبل إرسال الطلب، والحفاظ على اختيار الفرع الصحيح قبل تعديل الـ Topbar.

**مرجع التسليم** — 9.6 و10.1 و10.3–10.5 مع تجهيز اعتماد 12.2.  
**ابدأ من** `usePosStagingQueue.ts` و`PosStagingQueueRow.tsx` و`ReturnInvoicePicker.tsx` و`useSalesInvoicesFilters.ts` و`SalesInvoiceDetailPage.tsx` ونماذج المستخدم و`normalizers.ts` و`types/api.ts`.

### 4.1 — الباركود ونافذة المرتجع

- [x] وسّع اكتشاف GS1 ليقبل اختلاف حالة الأحرف ثم وحّد البادئة فقط إلى `]d2` أو `]C1` أو `]E0` أو `]Q3` قبل الإرسال. حافظ على باقي الباركود وفواصل FNC1 والبحث النصي والإدخال اليدوي. اعرض تحذيرًا واضحًا عند انتهاء صلاحية العبوة في تاريخ العمل أو قبله، واحتفظ بقرار FEFO لدى السيرفر.
- [x] انقل نمط البحث المؤجّل الموجود في الفواتير إلى اختيار فاتورة المرتجع عبر `invoice_no`. أعد الصفحة للأولى عند تغيير البحث أو الفرع أو الفلتر. أتح فلتر آخر 14 يومًا وإلغاءه، ونبّه للفواتير الأقدم في منتقي الفواتير والتفاصيل.
- [x] احسب نافذة المرتجع حسب تاريخ المؤسسة، واليوم الرابع عشر مشمول. راجع تحويل `from_date` الحالي إلى UTC عند حدود منتصف الليل. لو توقيت المؤسسة غير متاح، اجعل التنبيه إرشاديًا ولا تمنع فاتورة اعتمادًا على ساعة الجهاز وحدها. عالج `422` على `invoice_id`.

- [x] راجع `SalesInvoiceDetailHeader.tsx` و`ReturnInvoicePicker.tsx` لوسم `Outside 14-day return window`، وتحذير `Exp YYYY-MM-DD` في صف المسح. استخدم `from_date` لفلتر آخر 14 يومًا.

### 4.2 — أسماء الفروع ونطاق المستخدم

- [x] اجعل جلب أسماء الفروع متاحًا للقارئ المصرح له في قائمة الفواتير والتفاصيل والمرتجعات، مستقلًا عن إظهار فلتر الفرع. راجع مستخدمي `ASSIGNED` بأكثر من فرع في الطلبات والفواتير والمرتجعات والمستخدمين. وفّر وسيلة لاختيار فرع مسموح قبل إزالة الاختيار العام من هذه الصفحات.
- [x] أعد استخدام قفل الفرع الأساسي في Create User داخل Edit User عند `ASSIGNED`. استخرج الفرع من موظف الحساب المستهدف، وثبّت الاختيار في النموذج والطلب، وحافظ على قيود تعديل الحساب الشخصي. راجع سلوك PATCH مع الباك إند، فالرفض الصريح مثبت في الإنشاء وحده ضمن المراجعة.

- [x] أبقِ `useAllBranchesQuery` مفعّلًا عند `canRead` في القائمة والتفاصيل، مع بقاء التحكم في الاختيار عبر `showBranchFilter`.

- [x] اتبع نمط `CreateUserFormModal.tsx` من خلال `useUsersPageState.ts` و`employeesById` حتى `EditUserFormModal.tsx` و`EditUserFormFields` و`UserFormFields`. مرّر `lockedBranchIds` عند نطاق `ASSIGNED` ووجود فرع أساسي.

### 4.3 — توافق المرحلة الثالثة

- [x] وسّع `ErpStage` و`ERP_STAGES` ورسالة التحقق لقبول 1 و2 و3، واعرض المرحلة ديناميكيًا، وفي Wave 7 اقصر ظهورها على التطوير. حافظ على `StageGate` بحد أدنى 2 للمبيعات. غيّر اختباري `normalizers.test.ts` و`capabilities.test.tsx` اللذين يرفضان 3 حاليًا مع بقاء رفض القيم غير الصالحة. هذا استعداد للمرحلة التالية ولا يفعّل وظائف مشتريات جديدة.

- [x] استخدم `ERP_STAGES = [1, 2, 3]` ورسالة `must be 1, 2, or 3`، واعرض `Stage ${stage}` للمرحلة 2 فما فوق. راجع ظهور روابط المبيعات وحارس الدخول معًا.
- [x] في `salesSeed.ts` حدّث `readEnvDefaultCapabilities` لقبول `VITE_MSW_STAGE=3` كرقم أو نص مع الحفاظ على السلوك الافتراضي الحالي. راجع `parseCapabilitiesOverride` و`buildCapabilitiesDto` و`getMockCapabilities`. اختبر أولوية تجاوز الجلسة، وإزالته لاستعادة الإعداد، ورفض القيم غير المدعومة دون تحويلها تلقائيًا إلى المرحلة الثالثة.
- [x] وسّع `getExpectedRolePermissions` في `src/lib/auth/permissions.ts` لحالات الموك والاختبار وفق الجدول أدناه. حافظ على `STAGE2_ROLE_PERMISSIONS` واستخدم ردًا اختباريًا صريحًا لمحاكاة المرحلة الانتقالية. في الجلسة الحقيقية استخدم ما منحه الخادم فعلًا، وتحقق من الدور والـ Runtime ونطاق الفرع وفق الإجراء.

| السيناريو | `supported_reads` و`supported_writes` | ما يجب إثباته |
| --- | --- | --- |
| Stage 1 | حافظ على القيم الموجودة | لا تتاح المبيعات المحمية بحد أدنى 2 ولا تضاف صلاحيات مشتريات. |
| Stage 2 التقليدية | Cloud يعيد 5 قراءات وكتابتين | استمر في دعم الرد القديم وصلاحياته دون فرض صلاحيات مشتريات. |
| Stage 2 الانتقالية | استمر بنفس القدرات رغم وصول صلاحيات المشتريات | يقبل الدخول والتجديد الصلاحيات حسب الدور وتظل المرحلة المعروضة 2. |
| Stage 3 على Cloud | احتفظ بقراءات `products` و`inventory` و`sales` و`orders` و`returns` وأضف `suppliers` و`purchase-orders`. احتفظ بكتابتي `configuration.products` و`configuration.reorder-rules` وأضف `purchase-orders.drafts`. | 7 قراءات و3 كتابات وفق الرد المتوقع. تحقّق من إتاحة مسارات المبيعات المخوّلة فقط. |
| Stage 3 على BranchLocal | `supported_reads: []` و`supported_writes: []` | فراغ قوائم Canonical لا يمنع البيع المحلي المصرّح به. |

**الصلاحيات الإضافية المتوقعة في الرد الانتقالي وStage 3**

| الدور | `purchasing:read` | `purchasing:write` | `purchasing:admin` |
| --- | --- | --- | --- |
| Admin | نعم | نعم | نعم |
| Pharmacist | نعم | نعم | لا |
| Cashier | لا | لا | لا |

- [x] أبقِ `sync:retry` حصرًا لـ Admin في Cloud بنطاق `ALL`. اختبر Admin بنطاق `ASSIGNED` وBranchLocal، وPharmacist وCashier. لا تمنح صلاحية جديدة عبر الدور في جلسة فعلية.
- [x] قارن القيم النصية نفسها مع `CanonicalCapabilitiesService`. يستخدم الموك الحالي مثلًا `canonical.products` و`canonical.configuration.reorder_rules` بينما ترجع الخدمة `products` و`configuration.reorder-rules`. حاكِ رد الخدمة الفعلي للمرحلتين 2 و3 في الاختبارات مع المحافظة على التوافق مع القيم القديمة. لا تجعل قبول الجلسة معتمدًا على قائمة مغلقة لأسماء القدرات.
- [x] نفّذ الحالات في `normalizers.test.ts` و`capabilities.test.tsx` و`permissions.test.ts` و`salesHandlers.test.ts` و`stageGate.test.tsx` واختبارات التنقل القائمة. استخدم قيمة غير مدعومة مثل `4` بدل `3` في اختبار الرفض، وتحقق من رفض النص `"3"` في رد API العددي حتى مع قبول نص متغير البيئة. اختبر المراحل الثلاث بلا فقد صلاحيات البيع والمرتجعات.

<details>
<summary>تفاصيل التنفيذ 4.1–4.3 — الفلاتر ونطاق المستخدم والمرحلة (§§9.6 و10.1 و10.3–10.5)</summary>

  1. **Symbology Prefix Case & `]Q3` Support (`usePosStagingQueue.ts`):** `isBarcodeLikeQuery()` checks `trimmed.startsWith(']e0')` (case-sensitive lowercase) and omits `]Q3`, whereas the backend `Gs1BarcodeParser` supports `]d2`, `]C1`, `]E0`, and `]Q3`. Make symbology prefix matching case-insensitive (`/^](?:d2|c1|e0|q3)/i.test(trimmed)`).
  2. **Proactive Expired-Scan Warning in POS Queue (`usePosStagingQueue.ts`):** When a scanned GS1 DataMatrix carries an `expires_on` date `<= today`, highlight the `Exp YYYY-MM-DD` badge in danger red so the cashier does not physically hand an expired pack to a customer (even though backend FEFO deducts eligible stock).
  3. **14-Day Return Window Hint on Historical Invoices:** Now that `BranchLocal` hydrates **all** historical branch invoices from Cloud (potentially older than 14 days), show a subtle `"Outside 14-day return window"` badge/disabled tooltip on invoices older than 14 days (computed as a UI hint while keeping the backend's `Organization.TimeZoneId` check authoritative) so cashiers don't fill out the full return form before hitting `422`.

  1. Expand `ErpStage` to `1 | 2 | 3` and update `ERP_STAGES = [1, 2, 3] as const` (with message `'must be 1, 2, or 3'`) in `src/lib/api/normalizers.ts`.
  2. In `src/layouts/NodeRuntimeControl.tsx`, replace `stage === 2` with `(capabilitiesQuery.data?.stage ?? 0) >= 2` and render `Stage ${capabilitiesQuery.data.stage}`.

- **Required Fix:** Add a debounced `invoice_no` search `<Input>` (already supported natively by `GET /api/v1/sales-invoices?invoice_no=...`) and, as required by §13, a toggle/default filter `"Last 14 days (returnable window)"` passing `from_date` = `today - 14 days` so returnable invoices appear immediately at the top.

- **Required Fix:** If Section 12.2 is implemented, enable the branch-name lookup query for readers in `SalesInvoiceDetailPage.tsx` and `useSalesInvoicesFilters.ts`, while keeping the branch filter dropdown gated on `showBranchFilter`. Recheck request sharing after the Topbar change; a detail page may then make its own branch-directory request.

- **Required Fix:** Resolve the target user's employee `branch_id` (already loaded in `useUsersPageState.ts`'s `employeesById`) and pass `lockedBranchIds={currentValues.branch_scope === 'ASSIGNED' && homeBranchId ? [homeBranchId] : undefined}` to `EditUserFormFields` / `UserFormFields`.

</details>

**دليل الإتمام** — اختبر قارئ الباركود والإدخال اليدوي، وأمس واليوم والغد، وأيام المرتجع 13 و14 و15. افتح رابط فاتورة مباشرة بكاش فارغ. جرّب `ALL` و`ASSIGNED` بفرع واحد وبعدة فروع. تحقق من استمرار المبيعات على Stage 3.

**قبل إغلاق Wave 4**

- [x] أثبت أن اسم الفرع يظهر في رابط فاتورة مباشر دون الاستعانة بكاش الـ Topbar. راجع `rbac-matrix.spec.ts` و`stage2-rbac-runtime.spec.ts`، وأعد اختبار هذا المسار بعد تغيير الشريط في Wave 7.
- [x] شغّل `npm run build` و`npm run lint` و`npm run test`. سجّل نتائج الثلاثة وأي اختبار تعذّر تشغيله في سجل التسليم.

---

## Wave 5

### الخط والهوية والمكوّنات المشتركة

**التركيز الأساسي** — تحديث العناصر الموجودة دون إعادة بناء صفحاتها. جهّز الشعار والنسخ قبل استخدامهما في صفحات الخطأ والشريط والمبيعات. حافظ على السلوك الافتراضي للمكوّنات التي لم تنتقل بعد.

**ابدأ من** `src/styles/main.css` و`src/components/ui/` و`src/main.tsx` و`index.html` ومكوّنات البحث والجداول الحالية.

### 5.1 — الخط المحلي والهوية والنسخ

- [x] ثبّت `@fontsource-variable/inter` واستورده قبل الأنماط في `src/main.tsx` وتحقق من توافق اسم عائلة الخط مع `--font-sans`. اختبر فتح الفرع من دون تحميل خط من CDN.
- [x] اضبط `public/favicon.svg` وعنوان البداية `ForgeERP — Pharmacy Operations` وعنوان `document.title` لكل مسار، بما فيه التفاصيل. حافظ على تمرير المسارات من الراوتر عند استخدام الروابط.

- [x] عدّل قيم Body وBody Small وCaption وMicro إلى 13 و12 و11 و10.5 بكسل وRadius صغير إلى 7. أضف `--text-metric` الآن لتطبيقه على كروت Wave 8.

- [x] وحّد شعار ForgeERP في القائمة والدخول والصفحة العامة عند تنفيذ Wave 10 وأيقونة المتصفح. أصلح مرجع favicon المفقود وغيّر العنوان الافتراضي `erp-frontend` وعنوان كل مسار.

- [x] أعد استخدام عناصر النسخ الحالية إن أمكن لتقديم زر نسخ مشترك للأرقام والمعرّفات مع تأكيد النجاح ومعالجة فشل النسخ.

<details>
<summary>تفاصيل التنفيذ 5.1 — الخط والعناوين والشعار والنسخ (§§12.1 و12.10.3 و12.12.2 و12.15.1)</summary>

2. **Browser Tab Identity (`index.html` Favicon + Dynamic `document.title`):**
   - **Files:** `apps/erp-frontend/index.html`, `public/favicon.svg`, `src/layouts/Topbar.tsx`.
   - Replace any default Vite icon/title in `index.html` with the new **ForgeERP SVG favicon** and default `<title>ForgeERP — Pharmacy Operations</title>`.
   - Update `document.title` inside `Topbar.tsx` (or `AppShell.tsx`) via `useEffect` whenever the active route changes (e.g., `Sales Invoices · ForgeERP`, `Inventory · ForgeERP`, `Overview · ForgeERP`).

1. Install `@fontsource-variable/inter` (or `@fontsource/inter` weights 400/500/600/700) in `apps/erp-frontend/package.json`.
  2. Import `'@fontsource-variable/inter'` at the top of `src/main.tsx` (before `./styles/main.css`).
  3. Update `index.html` `<title>` from `erp-frontend` to `ForgeERP — Pharmacy Operations` (pairing with §12.12 dynamic route titles and `/favicon.svg`).

- **New:** `src/components/ui/ForgeErpLogo.tsx` (reusable brand mark for Sidebar, LoginPage, LandingPage)

1. **Replace the Primitive `F` Box with a Clean SVG Brand Mark (`ForgeErpLogo.tsx`):**
   - Render a crisp `32x32` (and optional `40x40` for auth/landing) rounded-lg (`rounded-[8px]`) SVG mark with a subtle vertical gradient (`#2563eb` → `#4f46e5` / `--color-ai` accent), containing a clean **medical cross + precision pharmacy shield/capsule geometry** and a tiny AI spark dot.
   - Pair with crisp typography: `ForgeERP` (`text-[15px] font-bold tracking-tight text-white`) and subtitle `Pharmacy Suite` (`text-[11px] text-sidebar-muted`). When collapsed to mini-rail, render ONLY the centered `32x32` mark.

3. **One-Click Copy Button on Long Document Numbers & SKUs:**
   - Long generated IDs (`INV-20261209201601-4DB4431BB2A4`, `POS-...`, `RET-...`) are hard to select manually.
   - Add a tiny reusable `CopyButton` (`src/components/ui/CopyButton.tsx`, `14px` `Copy` icon swapping to green `Check` for `1.5s`, `aria-label="Copy {label}"`) next to Invoice No, Order No, Return No, and Product SKU in detail headers (and optionally compact table cells with `font-mono text-[11px]`).

</details>

### 5.2 — المكوّنات وأحجام النوافذ والجداول والحقول

- [x] وحّد أنماط Button والروابط التي تعمل كأزرار، مع `xs|sm|md|icon`. حسّن Card وSelect وTabs وBadge وTable وPagination وEmptyState. طبّق `tabular-nums` للأرقام، و`cursor-pointer` للتفاعل، واقصر `select-none` على عناصر التحكم حتى تظل البيانات قابلة للنسخ.
- [x] وسّع Modal بالأحجام `sm|md|lg|xl` مع الحفاظ على الحجم الافتراضي. استخدم الأكبر لتفاصيل Ledger والنماذج الواسعة. قدّم `data-autofocus` إذا كان الهدف متاحًا، مع الحفاظ على حصر التركيز وEscape وإعادته عند الإغلاق.
- [x] أضف مسحًا اختياريًا للبحث والفلاتر وإعادة التركيز، وإظهار كلمة المرور وإخفاءها. استبدل زر `Clear search` اليدوي في `CatalogProductPicker` بدل تكراره. طبّق المسح على البحث والباركود المناسبين دون حقول الكميات والأسعار. اختصار `/` يركز البحث الأساسي فقط خارج الحقول القابلة للتحرير ودون تعطيل الماسح.
- [x] صغّر Toggle في صفوف المنتجات والوحدات والفروع والموظفين والمستخدمين والمواقع. أخفِ النص بصريًا مع إبقاء الاسم المقروء لقارئ الشاشة. انقل مفتاح الموقع إلى خانة الحالة، ووحّد أزرار الصفوف والروابط في سطر واحد ومحاذاة عمود الإجراءات.
- [x] وحّد قيود التاريخ في فلاتر الطلبات والفواتير والمرتجعات والسجل بحيث `From ≤ To ≤ Today`. راجع حد تاريخ التعيين الموجود وطبّقه على التصنيع. اسمح بالتواريخ المستقبلية للصلاحية و`expiring_before` والتوريدات. استفد من أدوات التاريخ الحالية مع التفريق بين تاريخ الجهاز وتاريخ المؤسسة.

- [x] استخدم `hideLabel` و`size="sm"` في الصفوف **الستة**. حافظ على تسميات قارئ الشاشة. انقل زر الموقع إلى خانة الحالة واستخدم `buttonVariants` لروابط الإجراءات. لا تعمّم إخفاء التسميات على النماذج والفلاتر.
- [x] أضف إمكانية `data-autofocus` للمكوّن المشترك فقط هنا. اربطها بمبلغ الدفع في Wave 9. حدّث `Pagination` و`EmptyState` في موضعهما واحفظ `Page 1` و`Page 2`. لا تضف زرًا ثانيًا إلى `CatalogProductPicker.tsx`.

<details>
<summary>تفاصيل التنفيذ 5.2 — مقاسات الخطوط والأزرار والتفاعل والجداول (§12.14.1–2 و12.16.2)</summary>

- **Why:** Tailwind CSS v4 resets `<button>` cursor to `default`, and none of the chrome components currently apply `select-none`, causing drag/double-click interactions to highlight navigation labels and buttons.
- **Exact Changes:**
  - Add `select-none` to:
    - `src/layouts/Sidebar.tsx` (`<aside>`, adding `select-text` only on the user's username/email if copyable)
    - `src/layouts/Topbar.tsx` (`<header>`)
    - `src/components/ui/Button.tsx`
    - `src/components/ui/Badge.tsx` (also add `whitespace-nowrap`)
    - `src/components/ui/Tabs.tsx` (`role="tablist"` & tab buttons)
    - `src/components/ui/Table.tsx` (`TableHead` `<th>`)
  - Keep all business data (`TableCell`, SKU/barcode/invoice numbers, descriptions, form inputs, `Alert` bodies) **fully selectable**.
  - Add `cursor-pointer` (paired with existing `disabled:cursor-not-allowed`) to interactive buttons across `Button.tsx`, `Tabs.tsx`, `TableHead` sort button, `Modal.tsx` close button, and `Toggle.tsx`.

1. **`src/styles/main.css` (`@theme` tokens):**
   - Lift overly tiny desktop type tokens slightly for crisp 1080p/1440p legibility:
     - `--text-body: 13px;` (up from `12px`)
     - `--text-body-sm: 12px;` (up from `10px`)
     - `--text-caption: 11px;` (up from `9px`)
     - `--text-micro: 10.5px;` (up from `8px`, making uppercase table headers crisp instead of blurry)
   - Soften control corners slightly: `--radius-sm: 7px;` (up from `6px`).
2. **`src/components/ui/Button.tsx` (Introduce `size` Hierarchy & Tactile Depth):**
   - Add optional `size?: 'xs' | 'sm' | 'md' | 'icon'` (default `'md'`, keeping 100% backward compatibility):
     - `'md'` (page CTAs & modal footers): `h-9 px-3.5 text-[13px] gap-2`
     - `'sm'` (card headers & filter bars): `h-8 px-2.5 text-[12px] gap-1.5`
     - `'xs'` (compact table row actions): `h-7 px-2 text-[12px] gap-1`
     - `'icon'` (compact square icon-only actions like category edit): `h-7 w-7 px-0`
   - Upgrade variant styling with subtle depth & active feedback (`transition-all active:scale-[0.98] disabled:active:scale-100`):
     - `primary`: `bg-primary text-white shadow-xs hover:bg-primary-hover`
     - `secondary`: `border border-border-strong/90 bg-surface text-text shadow-xs hover:bg-background`
     - `ghost`: `text-text-secondary hover:bg-background hover:text-text`
     - `danger`: `bg-danger text-white shadow-xs hover:brightness-95`
3. **`src/components/ui/Card.tsx`:** Refine `CardHeader` spacing to `px-5 py-3.5` and align header actions cleanly (`items-center`).
4. **`src/components/ui/Input.tsx` & `src/components/ui/Select.tsx`:** Add subtle `shadow-[0_1px_2px_rgba(16,24,40,0.03)]` and hover border refinement (`hover:border-text-muted/70`) on enabled controls.
5. **`src/components/ui/Modal.tsx`:** Add `backdrop-blur-[2px]` on the overlay scrim and subtle `bg-background/50 rounded-b-lg` on the footer bar for clear visual separation between scrollable body and action buttons.
6. **`src/components/ui/Tabs.tsx`:** Add `border border-border/70` to the tablist container and `cursor-pointer` on tab buttons so the segmented control feels crisp.
7. **`src/components/ui/Table.tsx`:** Apply `px-3.5 py-2.5` cell padding, `border-b border-border bg-background/80` header row, `hover:bg-primary-soft/25 transition-colors` on body rows, and `tabular-nums` when `numeric` is set (consolidating §12.10).

1. Add a dedicated metric token in `src/styles/main.css` (`@theme`) matching `DESIGN.md §2.3`'s 23px desktop value; use a responsive 20px value at widths `<=1250px`:
     ```css
     --text-metric: 23px;
     --text-metric--line-height: 1.2;
     --text-metric--font-weight: 700;
     --text-metric--letter-spacing: -0.02em;
     ```
     Add a `max-width: 1250px` token override for `--text-metric: 20px`.

4. **`Pagination.tsx` & `EmptyState.tsx` Micro-Polish:**
   - In `src/components/ui/Pagination.tsx`: add `select-none`, `tabular-nums` on summary and page counter, refine Prev/Next buttons to `h-8 w-8 cursor-pointer shadow-xs transition-colors`, and preserve `Page {safePage}`. There is no `Pagination.test.tsx`; `SalesInvoicesPage.test.tsx`, `SalesReturnsPage.test.tsx`, and `ProductsPage.test.tsx` currently assert labels such as `Page 1` and `Page 2`.
   - In `src/components/ui/EmptyState.tsx`: upgrade spacing to `py-12 px-6` and icon container to `h-12 w-12 rounded-xl border border-border bg-background/80 shadow-xs`.

</details>

<details>
<summary>تفاصيل التنفيذ 5.2 — توزيع أحجام النوافذ والإجراءات والروابط (§12.15.3–4 و12.14.4)</summary>

- Add optional `size?: 'sm' | 'md' | 'lg' | 'xl'` (default `'md'` = `max-w-lg` for 100% backward compatibility):
    - `'sm'`: `max-w-md` (`448px`) — confirmation modals (`EmployeeDeactivateConfirmModal`, `RevokeSessionsModal`, `CancelOrderModal`, `ResetPasswordModal`)
    - `'md'`: `max-w-lg` (`512px`) — standard modals (`CategoryFormModal`, `LocationFormModal`, `EnrollmentTokenModal`, `SettleRefundModal`, `CashCheckoutModal`)
    - `'lg'`: `max-w-2xl` (`672px`) — multi-column forms (`CreateProductModal`, `EditProductModal`, `ProductUomFormBody`, `BranchFormModal`, `EmployeeFormModal`, `UserFormModalShell`, LocalNode Decommission Modal)
    - `'xl'`: `max-w-4xl` (`896px`) — tabular detail dialogs (`LedgerTxnDetailModal`)

- **Verified Defect:** Thirteen components manually copy-paste slightly inconsistent Tailwind button classes onto React Router `<Link>` elements (`ActivateLocalNodeEnrolledCard`, `ActivateLocalNodeSuccessCard`, `BranchEnrollmentPage`, `StageGate`, `SalesInvoiceDetailHeader`, `SalesInvoiceErrorState`, `SalesInvoicesHeader`, `SalesOrderDetailPage`, `OrderDetailStateView`, `SalesReturnDetailPage`, `CheckoutModalFooter`, `ForbiddenPage`, `NotFoundPage`), and row actions across tables mix 4 incompatible visual styles (huge bordered `secondary` buttons in `Products`/`Branches`/`Employees`/`Users`/`Locations`/`Ledger`, custom bordered `<Link>` in `SalesInvoiceRow`, bare text `<Link>` in `OrdersTableRow`, mixed button + text link in `SalesReturnTableRow`).
- **Required Fix:**
  1. Extract a pure helper `buttonVariants({ variant, size, fullWidth, className })` into `src/components/ui/buttonStyles.ts` (separate `.ts` file to satisfy `eslint-plugin-react-refresh`), used by both `Button.tsx` and styled `<Link>` CTAs across the 13 files above.
  2. Standardize **all table row actions** on compact single-line horizontal controls (`flex items-center justify-end gap-1 whitespace-nowrap`) with right-aligned `Actions` `<TableHead>`:
     - `ProductTableRow`, `ProductUomTableRow`, `BranchTableRow`, `EmployeeTableRow`, `LocationTableRow`, `LedgerTxnTableRow`, `ReturnInvoicePickerRow`: use `<Button variant="ghost" size="xs">` (or `variant="secondary" size="xs"` for primary row triggers like `Select invoice` / `Settle Cash Refund`).
     - `UserTableRow.tsx`: replace the 3 wrapping full-size `secondary` buttons (`Edit`, `Reset password`, `Revoke sessions`) with compact single-row `<Button variant="ghost" size="xs">` controls (giving `Revoke sessions` a subtle `text-danger hover:bg-danger-soft hover:text-danger` hover tone) while keeping all 3 accessible button names verbatim for `UsersPage.test.tsx`.
     - `SalesInvoiceRow`, `OrdersTableRow`, `SalesReturnTableRow`: style `<Link>` actions with `buttonVariants({ variant: 'ghost', size: 'xs' })` so every table in the ERP shares one clean visual language.
     - Move `LocationTableRow.tsx`'s `<Toggle>` cleanly into the `Status` cell beside the `Active`/`Inactive` `<Badge>` (matching `ProductTableRow`, `ProductUomTableRow`, `BranchTableRow`, `EmployeeTableRow`, `UserTableRow`) and apply `hideLabel size="sm"` across all **6** table rows (reconciling §12.4).

1. **Clear Primary vs. Secondary Hierarchy:**
   - Page CTA `Add product` (`ProductsCatalogView.tsx`): keep `<Button variant="primary" size="md">`.
   - Card header action `Add category` (`CategoryTreePanel.tsx`): switch to `<Button variant="secondary" size="sm">` so it is visually subordinate to `Add product`.
2. **Single-Row Compact Table Actions (`ProductTableRow.tsx` + sibling table rows in §12.4):**
   - Replace the stacked `flex-wrap` full-size `secondary` buttons in `ProductTableRow.tsx` (and `BranchTableRow.tsx`, `EmployeeTableRow.tsx`, `UserTableRow.tsx`) with compact inline buttons inside `flex items-center justify-end gap-1 whitespace-nowrap`:
     - `<Button variant="ghost" size="xs" leadingIcon={<Eye className="h-3.5 w-3.5" aria-hidden="true" />}>View</Button>`
     - `<Button variant="ghost" size="xs" leadingIcon={<Pencil className="h-3.5 w-3.5" aria-hidden="true" />}>Edit</Button>`
   - Right-align the `Actions` `<TableHead>` column so row buttons align cleanly along the right edge without ever wrapping onto two rows.

</details>

<details>
<summary>تفاصيل التنفيذ 5.2 — حقول الإدخال والمفاتيح المختصرة والصفوف الستة (§§12.4–12.6 و12.12.4)</summary>

1. **Extend `src/components/ui/Toggle.tsx`:**
   - Add two optional props:
     - `hideLabel?: boolean` (default `false`, preserving all form & filter bar toggles like `"Include inactive"` in `ProductsFilterBar.tsx`!).
     - `size?: 'sm' | 'md'` (default `'md'`; `'sm'` = `h-5 w-9` track with `h-4 w-4` thumb for compact table cells).
   - When `hideLabel === true`:
     - Render `<span id={labelId} className="sr-only">{label}</span>` (NEVER omit the element — keeping `aria-labelledby={labelId}` intact ensures 100% of existing Vitest tests using `getByRole('switch', { name: 'Toggle status for ...' })` continue to pass!).
     - Add `title={checked ? 'Active — click to deactivate' : 'Inactive — click to activate'}` on the `<button>` for clean mouse hover feedback.
     - Remove outer `justify-between gap-4` wrapper spacing when `hideLabel === true` so the switch sits cleanly inline.

- `ProductTableRow.tsx` · `ProductUomTableRow.tsx` · `BranchTableRow.tsx` · `EmployeeTableRow.tsx` · `UserTableRow.tsx` · `LocationTableRow.tsx`.

- Pass `hideLabel size="sm"` to `<Toggle />` inside the Status cell (right beside the `Active`/`Inactive` `<Badge>`) in all six table-row components. Keep adjacent row action buttons compact with `Button size="xs"` as specified in §12.14.4 and §12.15.4.
   - Change the Actions cell wrapper from `flex flex-wrap items-center gap-2` to `flex items-center justify-end gap-1.5 whitespace-nowrap` with compact button sizing (`min-h-8 px-2.5 text-[12px]`) so `View` and `Edit` sit cleanly side-by-side on a single crisp row!

- **DO add inline `×` clear button (`clearable`)** on **every Search Bar and Filter Input** (high-frequency clear & re-search workflows).
- **DO NOT add `×` clear buttons** to regular data-entry form inputs (names, addresses, quantities, prices, passwords) — it creates visual noise, disrupts `Tab` order, and causes accidental data loss.
- **DO add a Password Reveal (`Eye` / `EyeOff`) toggle** automatically on `type="password"` inputs (huge UX improvement for 12-character passwords on Login, Change Password, Create User, Reset Password, and future Sign-Up).

1. Add optional props to `InputProps`:
   ```ts
   clearable?: boolean;
   onClear?: () => void;
   clearLabel?: string; // Default: "Clear input"
   showPasswordToggle?: boolean; // Defaults to true when type === 'password'
   ```
2. **Inline Clear Button Logic:**
   - Shown when `clearable && typeof rest.value === 'string' && rest.value.length > 0 && !rest.disabled && !rest.readOnly`.
   - Renders an absolute right-aligned `<button type="button" tabIndex={-1} aria-label={clearLabel ?? 'Clear search'}>` with `<X className="h-3.5 w-3.5" />` (`text-text-muted hover:text-text hover:bg-background rounded-full p-1`).
   - On click: calls `onClear?.()` and refocuses the `<input>` cleanly via a merged ref (`inputRef.current?.focus()`).
   - Automatically adds `pr-8` padding when active so text never overlaps the `×` icon.
   - In `CatalogProductPicker.tsx`, replace the existing manual `Clear search` button with this input affordance; do not render both buttons. Keep the accessible name `Clear search` and preserve the existing behavior that clears and refocuses the input.
3. **Password Visibility Toggle Logic:**
   - When `type === 'password' && showPasswordToggle !== false`: toggle internal `isPasswordVisible` state between `'password'` and `'text'`, rendering a right-aligned `<button type="button" aria-label={isPasswordVisible ? 'Hide password' : 'Show password'}>` with `Eye` / `EyeOff` (`16px`) and adding `pr-9`.
4. **Wire `clearable` + `onClear` Across All Search & Filter Inputs:**
   - `ProductsFilterBar.tsx` (`searchTerm` -> `onClear={() => onSearchChange('')}`)
   - `StockBalancesFilterBar.tsx` (`search` -> `onClear={() => onSearchChange('')}`)
   - `InvoicesFilterBar.tsx` (`invoiceNo` -> `onClear={() => onInvoiceNoChange('')}`)
   - `SalesReturnsFilterBar.tsx` (`invoiceId` -> `onClear={() => onInvoiceIdChange('')}`)
   - `BranchesFilterBar.tsx` (`searchTerm` -> `onClear={() => onSearchChange('')}`)
   - `EmployeesFilterBar.tsx` (`searchTerm` -> `onClear={() => onSearchChange('')}`)
   - `UsersFilterBar.tsx` (`searchTerm` -> `onClear={() => onSearchChange('')}`)
   - `CatalogProductPicker.tsx` / `AdjustmentBarcodeScanBar.tsx` (search / manual barcode inputs)

4. **Quick Search Focus Shortcut (`/`):**
   - In `src/components/ui/Input.tsx` (or primary filter search bars), allow focusing the page's primary search input when pressing `/` while focus is outside any editable field (`INPUT`/`TEXTAREA`/`SELECT`/`contenteditable`), pairing cleanly with `Ctrl+B` (Sidebar toggle) and the existing `F2` POS checkout shortcut.

5. **Prevent Duplicate Clear Button in `CatalogProductPicker.tsx` (Reconciling §12.5):**
   - `src/features/sales/components/orders/CatalogProductPicker.tsx` (around line 46) already renders a manual `<Button aria-label="Clear search">` overlaid on `<Input>`. When adding `clearable` to `Input.tsx` (§12.5), **replace** that manual button with `<Input clearable clearLabel="Clear search" onClear={picker.resetAndFocusSearch} ... />` (keeping `aria-label="Clear search"` identical for `SalesOrdersPage.test.tsx:1103`) so two `×` buttons never stack on top of each other.

**قيود التاريخ** — راجع `InvoicesFilterBar.tsx` و`OrdersFilterBar.tsx` و`SalesReturnsFilterBar.tsx` و`LedgerHistoryTab.tsx`. اجعل حد البداية الأعلى `max={toDate && toDate < today ? toDate : today}`، والنهاية `min={fromDate || undefined}` و`max={today}`. في `EmployeeFormFields.tsx` و`AdjustmentLineRow.tsx` طبّق `max={today}` على `hired_on` و`manufactured_on`. اترك `expires_on` وفلتر `expiring_before` و`expected_on` في Stage 3 دون حد أعلى لليوم. يمكن استخدام `min={manufacturedOn || undefined}` على `expires_on` لمنع انتهاء الصلاحية قبل التصنيع.

**Shared helper:** Create a small `getTodayLocalIsoDate()` helper (e.g., in `src/lib/api/salesDateRange.ts` or `src/lib/dateUtils.ts`, reusing the exact `YYYY-MM-DD` formatter already in `employeeSchema.ts` / `useInventoryBranchState.ts`) so all 4 filter bars and forms stay consistent without duplicating date formatting logic.

</details>

**دليل الإتمام** — اختبر أحجام النوافذ وTab وEscape والعودة للعنصر السابق وإظهار كلمة المرور والمسح وإعادة التركيز. تحقّق من وجود زر مسح واحد واسم مفهوم لكل Switch. راجع التخطيط عند 1180 و1250 وعلى شاشة واسعة، وجرّب تحميل الخط بدون اتصال خارجي.

**قبل إغلاق Wave 5**

- [x] راجع `Toggle.test.tsx` و`Input.test.tsx` و`Modal.test.tsx`. حافظ على اسم المفتاح رغم إخفاء التسمية، ومنع تكرار زر المسح. اختبر النسخ وفشله والتواريخ المسموحة ودعم لوحة المفاتيح.
- [x] شغّل `npm run build` و`npm run lint` و`npm run test`. سجّل نتائج الثلاثة وأي اختبار تعذّر تشغيله في سجل التسليم.

---

## Wave 6

### الإشعارات والأخطاء والتعافي

**التركيز الأساسي** — اعرض الخطأ مرة واحدة في مكانه الصحيح، وحافظ على الجلسة السليمة، وقدّم مسار عودة عند تعطل العرض. استخدم الـ Alert والنسخ والهوية من Wave 5.

**ابدأ من** `App.tsx` و`client.ts` و`ToastHost.tsx` و`router.tsx` و`ProtectedRoute.tsx`. راجع §5.1 و§12.13 و§12.15.2.

### 6.1 — تعطل العرض ومسارات الاسترداد

- [x] عالج أخطاء عرض React وأخطاء المسارات عبر Error Boundary و`errorElement` بواجهة إعادة تحميل وعودة آمنة دون تفاصيل تقنية في Production. استبدل روابط إعادة التحميل في Forbidden وNotFound بروابط SPA. وحّد شاشة الانتظار مع النظام البصري.

<details>
<summary>تفاصيل التنفيذ 6.1 — التعافي من الأعطال ومسارات التطبيق (§12.15.2)</summary>

1. Create `src/features/errors/pages/RouteErrorPage.tsx` (using `Card`, `Alert variant="danger"`, `Reload page` button, and `<Link to={PATHS.HOME}>Back to overview</Link>`, showing technical error detail ONLY under `import.meta.env.DEV`), and wire `errorElement: <RouteErrorPage />` on the root route(s) in `src/routes/router.tsx`.
  2. Wrap `<RouterProvider>` in `src/App.tsx` with a lightweight `AppErrorBoundary` class component (`src/components/ui/AppErrorBoundary.tsx`) as a final safety net outside the router.
  3. Replace `<a href={homePath}>` with `<Link to={homePath}>` in both `ForbiddenPage.tsx` and `NotFoundPage.tsx` (updating `routingGuards.test.tsx` / `appRouter.test.tsx` only if any assertion inspects `href` behavior, noting `<Link>` still renders `<a href>` with `role="link"`).
  4. Re-style `ProtectedRoute.tsx`'s `isInitializing` splash using design-system tokens (`bg-background text-text`, `<ForgeErpLogo />`, `Loader` in `text-primary`, preserving `data-testid="loading-spinner"` and `'Loading session...'`).

</details>

### 6.2 — الإشعارات ومعالجة أخطاء الطلبات

- [x] انقل الإشعارات من `react-toastify` إلى `sonner` طبقًا للتسليم، مع نقطة استدعاء موحدة ومضيف واحد أسفل اليمين. راجع استدعاءات `warn` و`isActive` و`update` ومعرّفات إشعارات الدخول وانتهاء الجلسة. احذف الاعتماد القديم وCSS بعد ترحيل التطبيق والاختبارات.
- [x] وحّد صياغة الأخطاء. اعرض أخطاء `4xx` المفهومة بلا Trace، واحتفظ بالمعرف داخل الخطأ. احتفظ بتصنيف الرد غير المتوقع داخليًا. لأخطاء `5xx` فقط اعرض مرجع دعم مختصرًا عند توفره مع نسخ القيمة كاملة في Alert أو Toast.
- [x] راجع مواضع التكرار الـ14 المفصّلة في 12.13 داخل الفروع والموظفين والمخزون والمنتجات والمستخدمين. اكتفِ برسالة داخل النموذج عند الفشل، واحتفظ بإشعارات النجاح والإجراءات التي ليس لها مكان خطأ داخل الشاشة. راجع الـ20 ملفًا التي تلحق Trace أو Ref بالنص.
- [x] حدّث اختبارات الرسائل والترحيل، واختبر `matchMedia` في jsdom قبل إضافة أي Polyfill. حافظ على منع تكرار إشعار انتهاء الجلسة من Wave 1.

- [x] طبّق `supportRef` في `Alert.tsx` ونسخ المرجع الكامل، ووحّد إخطارات الدخول والانتهاء باستخدام `id` ثابت. حدّث الأقسام 1 و2 و5 من `STRUCTURE.md` لتوضيح مسارات `lib/toast.ts` و`lib/api/errorFormatting.ts` وحدود الاستيراد. راجع `package.json` وملف القفل.
- [x] التزم بقاعدة العرض النهائية في §13 عند اختلافها عن التصنيف الأوسع في §12.13.2. لا يظهر مرجع الدعم لمجرد غياب HTTP status أو وجود `INVALID_RESPONSE`. لا تغيّر `trace_id` الخام على الخطأ.
- [x] اختبر `409 CONFLICT` عند تعديل منتج أو وحدة مستخدمة في المشتريات. راجع `catalogErrorMapper.ts` وأعد استخدام ربط الأخطاء الموجود. اربط الرسالة بالحقل عند توفر `details[].field`، واحتفظ بالتنبيه العام داخل النموذج للـ `409` حتى عند غياب التفاصيل. حافظ على المدخلات، وتجنب تكرار Toast أو إظهار مرجع دعم أو افتراض أن السبب هو المخزون وحده. في 8.4 اختبر الحالات بالحقول الفعلية.

<details>
<summary>تفاصيل التنفيذ 6.2 — إعدادات Sonner والترحيل والاختبارات الشرطية (§12.13.1)</summary>

- **Packages (`package.json`):** Install `sonner` (`npm install sonner`) and remove `react-toastify` (`npm uninstall react-toastify`).
- **Toast Host (`src/components/ui/ToastHost.tsx` — exports ONLY the `ToastHost` component to satisfy `eslint-plugin-react-refresh`):**
  - Replace `ToastContainer` + `ReactToastify.css` with `sonner`'s `<Toaster />`:
    - `position="bottom-right"` (never covers the Topbar, page headers, or modal close buttons)
    - `theme="light"`, `richColors`, `closeButton`, `visibleToasts={4}`, `duration={4000}`, `offset={20}`, `gap={10}`
    - Style `toastOptions.classNames` using `src/styles/main.css` tokens (`font-sans rounded-[10px] border border-border bg-surface text-text shadow-md text-[13px]`, `title: 'font-semibold text-[13px] leading-snug'`, `description: 'text-[12px] text-text-secondary leading-snug'`).
- **Centralized Toast Wrapper (`src/lib/toast.ts`):**
  - Create a thin, pure-TypeScript wrapper around `sonner` (`toast.success`, `toast.info`, `toast.warning`, `toast.error`, `toast.dismiss`) so `sonner` is imported in only two files (`ToastHost.tsx` and `src/lib/toast.ts`):
    - Standardizes durations (`success`: `3500ms`, `info`: `4000ms`, `warning`: `5000ms`, `error`: `6000ms`).
    - Supports `{ id?: string; description?: string; supportRef?: string }`: when `supportRef` is provided (for `5xx` only per §13), renders a subtle `description` (`Support ref: <shortRef>`) with a one-click `Copy ref` action copying the full `trace_id` to clipboard.
  - Update `STRUCTURE.md` (§1, §2, and §5 `layouts` row) to register `lib/toast.ts` and `lib/api/errorFormatting.ts`.
- **Migration Notes Across the 42 Existing `react-toastify` Import Statements:**
  - Replace `import { toast } from 'react-toastify'` with `import { toast } from '.../lib/toast'` across all 31 app files and 10 test files (the 42nd import statement is the separate CSS import in `ToastHost.tsx`, which the Sonner host removes).
  - Replace `toast.warn(...)` with `toast.warning(...)` in `src/features/inventory/hooks/useAdjustmentForm.ts` and `src/features/sales/hooks/usePosStagingQueue.ts`.
  - Simplify `showDeduplicatedLoginError` in `src/features/auth/hooks/useLoginForm.ts`: replace `toast.isActive` / `toast.update` / `{ toastId: LOGIN_ERROR_TOAST_ID }` with `toast.error(message, { id: LOGIN_ERROR_TOAST_ID })` (`sonner` updates an active toast with the same `id` automatically).
  - Update `src/App.tsx` session-expired toast to `toast.error('Your session has expired. Please sign in again.', { id: 'session-expired' })` (reconciling §5.1).
  - **Vitest / `jsdom` Guard (`vitest.config.ts`):** Because `vitest.config.ts` currently has no `setupFiles`, verify `<ToastHost />` tests under `jsdom`; if `sonner` invokes `window.matchMedia`, add a lightweight `src/test/setup.ts` polyfill (only when `typeof window !== 'undefined' && !window.matchMedia`) and register `setupFiles: ['./src/test/setup.ts']` in `vitest.config.ts`.

</details>

<details>
<summary>تفاصيل التنفيذ 6.2 — توحيد رسائل 20 ملفًا ومعالجة التكرار في 14 موضعًا (§12.13.2–3)</summary>

Create `src/lib/api/errorFormatting.ts` (importable from every layer per `STRUCTURE.md` §5) as the **single source of truth** for turning `ApiClientError` into user-facing strings:

- **`isServerOrUnexpectedApiError(error: ApiClientError): boolean`:**
  - Returns `true` ONLY when `error.status === undefined || error.status >= 500 || error.code === 'INTERNAL_ERROR' || error.code === 'INVALID_RESPONSE' || error.code === 'UNKNOWN_ERROR'`.
- **`formatApiErrorMessage(error: unknown, fallback: string): string`:**
  - For **`4xx` business, validation, auth, permission, not-found, and conflict errors** (`400`, `401`, `403`, `404`, `409`, `422`, `429`): return **`error.message` cleanly with ZERO `(Trace: ...)` or `(Ref: ...)` suffix**.
  - Never expose raw W3C `traceparent` strings inside normal user error messages (keep `ApiClientError.trace_id` intact on the error object for logging/telemetry and `normalizers.test.ts` / `apiClientRefresh.test.ts`).
- **`getServerSupportTraceId(error: unknown): string | undefined` & `formatShortSupportRef(traceId: string): string`:**
  - Returns `error.trace_id` ONLY when `error instanceof ApiClientError && isServerOrUnexpectedApiError(error) && error.trace_id`.
  - For 55-character W3C `traceparent` values (`00-<32hex>-<16hex>-01`), `formatShortSupportRef` displays a compact 8-character hex code (e.g., `e60b3f41`), while the optional `Copy` button copies the full `trace_id` for backend log lookup. Short non-W3C IDs (`<= 20` chars) display as-is.
- **`supportRef?: string` Prop on `src/components/ui/Alert.tsx`:**
  - When passed (only on `5xx` per §13), render a subtle muted footer line (`Support ref: <code>` + `CopyButton` for full trace) cleanly separated from the main error message.
- **Consolidate All 20 Files Currently Appending `(Trace: ...)` / `(Ref: ...)`:**
  - `src/features/auth/hooks/useLoginForm.ts`, `src/features/auth/schemas/changePasswordSchema.ts`
  - `src/features/branches/schemas/activateLocalNodeSchema.ts`, `src/features/branches/schemas/branchErrorMapper.ts`
  - `src/features/employees/schemas/employeeErrorMapper.ts`
  - `src/features/inventory/hooks/useInventoryBranchState.ts`, `src/features/inventory/hooks/useLedgerHistoryState.ts`, `src/features/inventory/schemas/inventoryErrorMapper.ts`
  - `src/features/products/components/ProductDetailsView.tsx`, `src/features/products/components/ProductsCatalogView.tsx`, `src/features/products/hooks/useProductsPageState.ts`, `src/features/products/hooks/useProductUomsTab.ts`, `src/features/products/schemas/catalogErrorMapper.ts`
  - `src/features/sales/schemas/checkoutErrorMapper.ts`, `src/features/sales/schemas/salesOrderErrorMapper.ts`, `src/features/sales/schemas/salesReturnErrorMapper.ts`, `src/features/sales/schemas/settleRefundSchema.ts`
  - `src/features/users/components/RevokeSessionsModal.tsx`, `src/features/users/hooks/useUsersPageState.ts`, `src/features/users/schemas/userErrorMapper.ts`

Standardize every mutation on the rule already followed by `sales` modals (`CancelOrderModal`, `CashCheckoutModal`, `SettleRefundModal`, `OrderLinesEditor`, `PosCartPanel`) and `ActivateLocalNodeForm`:

- **Inside a Form or Modal that renders an inline `<Alert>` (`submitError` / `copyError` / `deactivateError` / `scanFeedback`):**
  - On **error**: show **ONLY** field-level errors + the inline `<Alert>` inside the modal/form. **Remove the redundant `toast.error(...)` / `toast.warn(...)` call** from the listed 14 file-level touchpoints (some have multiple call sites):
    1. `src/features/branches/components/BranchFormModal.tsx` (submit error)
    2. `src/features/branches/components/EnrollmentTokenModal.tsx` (clipboard copy error)
    3. `src/features/branches/hooks/useBranchesPageState.ts` (enrollment token modal error)
    4. `src/features/employees/hooks/useEmployeeForm.ts` (create & edit submit errors)
    5. `src/features/employees/hooks/useEmployeesPageState.ts` (deactivate confirmation modal error)
    6. `src/features/inventory/hooks/useAdjustmentForm.ts` (submit error + barcode scan feedback already shown in `scanFeedback`)
    7. `src/features/inventory/hooks/useInventoryBranchState.ts` (location create & edit modal submit errors)
    8. `src/features/products/hooks/useProductsPageState.ts` (category, create product, & edit product modal submit errors)
    9. `src/features/products/hooks/useProductUomForm.ts` (UOM modal submit error)
    10. `src/features/products/hooks/useReorderRuleForm.ts` (reorder rule form submit error)
    11. `src/features/users/components/CreateUserFormModal.tsx`
    12. `src/features/users/components/EditUserFormModal.tsx`
    13. `src/features/users/components/ResetPasswordModal.tsx`
    14. `src/features/users/components/RevokeSessionsModal.tsx`
  - On **success**: keep `toast.success(...)` (since the modal closes and the user needs confirmation).
- **Inline Actions WITHOUT a Modal/Banner (Keep `toast.error` / `toast.warning`):**
  - Keep toasts for table-row active/inactive toggles (`useProductsPageState`, `useBranchesPageState`, `useEmployeesPageState`, `useUsersPageState`, `useInventoryBranchState`, `useProductUomsTab`), `Sync Now` (`NodeRuntimeControl`, `DashboardOperationsSection`), POS barcode scan (`usePosStagingQueue`), login errors (`useLoginForm`), and expired-session redirect (`App.tsx`).

</details>

<details>
<summary>تفاصيل التنفيذ 6.2 — اختبارات الترحيل و4xx و5xx (§12.13.4)</summary>

- **10 test files importing `react-toastify`:** Switch toast imports to `src/lib/toast`; migrate `toast.dismiss()` calls in the test files that use them.
- **11 test suites asserting `(Trace: ...)` on `4xx` errors:** Update assertions to expect clean messages **without** `(Trace: ...)` (`branchSchema.test.ts`, `employeeSchema.test.ts`, `EmployeesPage.test.tsx`, `inventorySchemas.test.ts`, `catalogSchemas.test.ts`, `ProductDetailsView.test.tsx` 409 case, `SettleRefundModal.test.tsx` 409 case, `SalesOrdersPage.test.tsx` 409 case, `checkoutSchema.test.ts` 409 cases, `salesOrderSchema.test.ts` 4xx cases, `userSchema.test.ts` 4xx cases).
- **6 test suites asserting `5xx` trace visibility:** Update to verify the clean error message + `Support ref` display (`AdjustmentsAndLedger.test.tsx`, `CategoryAndProductList.test.tsx`, `ProductDetailsView.test.tsx` 500 cases, `SalesOrdersPage.test.tsx` 500 case, `checkoutSchema.test.ts` 500 case, `UsersPage.test.tsx` 500 cases).
- **Add new unit tests:** `src/lib/api/errorFormatting.test.ts` covering `4xx` trace stripping, `5xx` short W3C `traceparent` extraction, and fallback messages.

</details>

**دليل الإتمام** — اختبر `401` متزامنة، و`409` داخل Modal، و`500` بمرجع دعم، وخطأ عرض متعمّدًا في الاختبار.

**قبل إغلاق Wave 6**

- [x] تأكد من غياب الاعتماد القديم من التطبيق والاختبارات. افحص رسالة واحدة فقط عند فشل النموذج، ونسخ مرجع الدعم الكامل عند خطأ سيرفر، والرجوع من صفحات الخطأ دون إعادة تحميل غير مقصودة.
- [x] شغّل `npm run build` و`npm run lint` و`npm run test`. سجّل نتائج الثلاثة وأي اختبار تعذّر تشغيله في سجل التسليم.

---

## Wave 7

### التنقل والصلاحيات وحالة الاتصال

**التركيز الأساسي** — احفظ اختيار الفرع الصحيح لكل دور عند تغيير الشريط، وأبقِ إجراءات الجهاز والمزامنة متاحة حسب الصلاحيات. تأكد من أن القوائم لا تعتمد على تحميل بيانات غير مقصودة من صفحة أخرى.

**ابدأ من** `App.tsx` و`router.tsx` و`ProtectedRoute.tsx` و`ToastHost.tsx` و`AppShell.tsx` و`Sidebar.tsx` و`Topbar.tsx` و`navItems.ts` و`NodeRuntimeControl.tsx`.

### 7.1 — القائمة الجانبية والشريط وأذونات الظهور

- [x] اجعل Sidebar قابلة للطي بين العرضين `248px ↔ 68px` مع ضبط هامش المحتوى وحفظ التفضيل بأمان، وزر واضح و`Ctrl+B` خارج الإدخال. أضف أيقونات وأسماء متاحة في الوضع المصغر وصورة بالأحرف الأولى ودور المستخدم، واحذف تكرار معلومات الفرع والـ Runtime.
- [x] قسّم القائمة إلى `Workspace` و`Catalog & Inventory` و`Sales & POS` و`Organization & Identity`، مع تحسين حالة العنصر النشط والحفاظ على صلاحيات كل رابط.
- [x] ثبّت الـ Topbar وقلّل ازدحامه واعرض حالة الجهاز والعمليات المعلقة والمزامنة والتبديل والإعدادات حسب الصلاحيات. اقصر `BranchContextControl` على Overview بعد اجتياز فحوص تعدد الفروع في Wave 4. أعد التمرير لأعلى عند تغيير مسار الصفحة.
- [x] اعرض مؤشر اتصال مناسب لكل Runtime. أحداث المتصفح `online/offline` لا تثبت وصول Cloud ولا سلامة الخادم المحلي. افصل حالة الاتصال عن حالة المزامنة ولا تعطل البيع المحلي لمجرد انقطاع الإنترنت.

- [x] افصل تبويب التسويات عن قراءة الـ Ledger. اعرض التبويب وإجراء العكس عند `canWriteAdjustments` فقط. أخفِ رابط تغيير كلمة المرور على BranchLocal، واحتفظ برسالة المسار المباشر وصفحات القراءة المشروعة.
- [x] طبّق مصفوفة 4.3 على اختبارات التنقل والدخول المباشر. حافظ على شرط `stage >= minStage` الموجود في `StageGate.tsx` والمنطق المكافئ في `navItems.ts`. تحقق أن المبيعات والفواتير والمرتجعات تظل متاحة للمخوّل على المرحلتين 2 و3. ظهور صلاحيات المشتريات وحده لا يفتح رابطًا جديدًا أو يتجاوز نطاق الفرع.
- [x] اختبر في `NodeRuntimeControl.tsx` ظهور رقم المرحلة الفعلي من 2 فأعلى في التطوير فقط، وبقاء `Sync Now` و`Terminal Settings` حسب ضوابط 1.2. أعد فحص الشريط والقائمة والمسارات بعد تبديل العقدة أو تجديد صلاحيات المستخدم. غطِّ Admin وPharmacist وCashier في `navItems.test.ts` و`AppShell.test.tsx` و`routingGuards.test.tsx`.

- [x] اخفِ رقم المرحلة خارج التطوير. لا تمرر `onRequestReversal` عند غياب الكتابة. راجع الشاشات التي تعتمد على أسماء الفروع عند إخفاء اختيار الفرع العام خارج Overview، خصوصًا مع `ASSIGNED` متعدد الفروع.
- [x] وحّد استخدام `ForgeErpLogo.tsx` في Login وSidebar وLanding عند تنفيذ Wave 10. اختبر `useOnlineStatus.ts` وأحداث الاتصال على العقدتين، وراجع عرض الشريط عند 1180 بكسل مع اسم فرع طويل.

<details>
<summary>تفاصيل التنفيذ 7.1 — الحفظ والاختصار والأيقونات وحالات القائمة (§§12.1 و12.14.3)</summary>

- **Modified:** `src/layouts/AppShell.tsx`, `src/layouts/Sidebar.tsx`, `src/layouts/Topbar.tsx`, `src/layouts/navItems.ts`

2. **Collapsible Mini Icon Rail (`248px` Expanded ↔ `68px` Collapsed):**
   - Persist preference in `localStorage` under `'erp_sidebar_collapsed'` (wrapped in `try/catch` with `typeof window !== 'undefined'` guard for Vitest/SSR safety; default `false` = expanded).
   - Lift state cleanly inside `AppShell.tsx` (e.g., via a lightweight `useSidebarState` hook in `src/layouts/`), driving BOTH:
     - `Sidebar` width: `w-[248px]` (expanded) vs `w-[68px]` (collapsed) with `transition-[width] duration-200 ease-out`.
     - Main shell margin: `ml-[248px]` (expanded) vs `ml-[68px]` (collapsed) with `transition-[margin-left] duration-200 ease-out` — giving `+180px` extra horizontal breathing room for dense data tables (`Sales Invoices`, `Inventory Balances`, `Products`, `Users`)!
   - **Toggle Button Placement (Best Practice — Matches Linear / Shopify / Stripe):**
     - Place a clean icon button (`PanelLeftClose` when expanded / `PanelLeftOpen` or `Menu` when collapsed, `aria-label="Collapse sidebar"` / `"Expand sidebar"`, `aria-expanded={!isCollapsed}`, `title="Toggle sidebar (Ctrl+B)"`) at the **far left of `Topbar.tsx`** immediately before the page title (with a `Ctrl+B` keyboard shortcut when focus is not inside an editable input).
3. **Modernized Sidebar Navigation Hierarchy & Icons (`navItems.ts` + `Sidebar.tsx`):**
   - Attach a semantic `lucide-react` icon identifier to every `NavItem` in `navItems.ts` (`LayoutDashboard` Overview, `Package` Products, `Boxes` Inventory, `ShoppingCart` Sales Orders, `Receipt` Sales Invoices, `RotateCcw` Sales Returns, `Building2` Branches, `Users` Employees, `ShieldCheck` User Accounts).
   - **Remove Redundant Clutter from Sidebar:** Delete the bright white `• Cloud` badge and `All branches` text block currently sitting under the logo in `Sidebar.tsx` — it visually clashes with the dark `#101827` rail and duplicates information already shown in `Topbar.tsx`.
   - **Refined Active & Hover States:**
     - Expanded row: `flex items-center gap-2.5 rounded-md px-2.5 py-2 text-[13px] font-medium` (up from cramped `12px` `py-1.5`). Use the refined dark-rail active pill from §12.14.3 (`bg-white/10`, white text, subtle ring, and a left primary accent bar); inactive uses `text-sidebar-muted hover:bg-white/6 hover:text-white`.
     - Use the domain-split `NAV_GROUPS` defined in §12.14.3 (`Workspace`, `Catalog & Inventory`, `Sales & POS`, and `Organization & Identity`) instead of a single overloaded `Operations` group.
     - Collapsed mini-rail row: centered icon (`h-10 w-10 mx-auto justify-center`) with native `title={item.label}` + `aria-label={item.label}`; group titles turn into subtle horizontal dividers (`border-t border-white/10 mx-3 my-2`).
   - **Modernized User Footer Card:**
     - Show a circular initials avatar (`w-8 h-8 rounded-full bg-primary/20 text-blue-300 font-semibold`, e.g., `AD` for `admin@medcare.test`), truncated username (`truncate`), and a subtle role pill.
     - Collapsed mode shows the avatar + stacked icon buttons (`KeyRound` when on Cloud + `LogOut` with `title` tooltips).

1. **Split the Overloaded `Operations` Group into Two Pharmacy Domains (`src/layouts/navItems.ts`):**
   - **`Workspace`:** `Overview`
   - **`Catalog & Inventory`:** `Products`, `Inventory`
   - **`Sales & POS`:** `Sales Orders`, `Sales Invoices`, `Sales Returns`
   - **`Organization & Identity`:** `Branches`, `Employees`, `User Accounts`
   - _(Naturally separates back-office catalog/stock management from cashier POS workflows, and leaves clean space for future `Purchasing` and `AI Intelligence` groups.)_
   - **Test to Update:** Update the expected group-title arrays in `src/layouts/navItems.test.ts` (lines 140–161) to reflect `'Catalog & Inventory'` and `'Sales & POS'`.
2. **Refined Active Indicator & Visual Rhythm (`src/layouts/Sidebar.tsx`):**
   - Replace the harsh flat `#2563eb` active block with a refined modern dark-rail pill:
     - Active link: `relative bg-white/10 text-white font-semibold ring-1 ring-white/10 before:absolute before:left-0 before:top-1.5 before:bottom-1.5 before:w-[3px] before:rounded-r-full before:bg-primary` with icon colored `text-blue-400`.
     - Inactive link: `text-sidebar-muted hover:bg-white/6 hover:text-white` with icon `text-sidebar-muted/80 group-hover:text-white`.
   - Keep the group headings crisp (`text-[10px] font-semibold tracking-[0.08em] text-sidebar-muted/70 uppercase`) with consistent `gap-0.5` between items and `gap-5` between groups.
   - Remove the bright white `• Cloud` badge and `All branches` text block from the top of `Sidebar.tsx` (matching §12.1).

</details>

<details>
<summary>تفاصيل التنفيذ 7.1 — توزيع الشريط والتبويبات والروابط المباشرة (§§12.2–12.3 و12.15.5)</summary>

- `src/layouts/Topbar.tsx`, `src/layouts/BranchContextControl.tsx`, `src/layouts/NodeRuntimeControl.tsx`

1. **Show `BranchContextControl` ONLY on Overview (`/`):**
   - Currently, `BranchContextControl` renders `"All branches"` in the Topbar on EVERY page, conflicting with page-level branch selectors inside `Inventory`, `Sales Invoices`, `Sales Orders`, `Sales Returns`, `Employees`, and `Users`.
   - In `Topbar.tsx`, render `<BranchContextControl />` **only when `location.pathname === PATHS.HOME`**.
   - On all other routes, omit `BranchContextControl` from the Topbar so each operational screen owns its single authoritative branch selector (note: on `BranchLocal`, `NodeRuntimeControl` already displays the bound terminal badge `MED-DT — Downtown Flagship` clearly).
   - _(Update `AppShell.test.tsx` if any test asserts `BranchContextControl` on a non-HOME route.)_
2. **Hide Developer `Stage 2` Badge Outside Development:**
   - In `NodeRuntimeControl.tsx`, gate the `Stage 2` (or `Stage ${stage}`) pill behind `import.meta.env.DEV` so production pharmacy operators never see internal engineering milestone labels.
3. **Unified Right-Side Context Cluster (`Topbar.tsx`):**
   - Left side: `[Sidebar Toggle Button]` + `[Vertical hairline divider]` + `[Current Page Title]`.
   - Right side: `[BranchContextControl (Overview only)]` + `[Clean Organization & Runtime Pill: e.g., MEDCARE · Cloud Hub or MED-DT · BranchLocal + Pending Sync counter]` + `[Sync Now button (BranchLocal Admin/Pharmacist)]` + `[Switch Node button]`.

- Screens with **meaningful read-only value** in the secondary runtime (`Products`, `Inventory Balances`, `Inventory Ledger`, `Sales Invoices`, `Sales Orders`, `Sales Returns`, `Branches`, `Employees`, `Users`) MUST stay visible in navigation with write actions hidden/read-only.
- Tabs or navigation items that are **100% blocked with zero read utility** in the active runtime MUST be **hidden from navigation** to eliminate dead ends, while keeping their route-level notice card intact ONLY as a direct-URL fallback!

1. **`src/features/inventory/components/InventoryBranchWorkspace.tsx`:**
   - Currently: `visibleTabs` adds `'Stock Adjustments & Opening Balance'` whenever `branchState.canReadLedger` is true — showing an empty Cloud-blocked dead-end tab on `Cloud`.
   - **Fix:** Gate `'Stock Adjustments & Opening Balance'` strictly on **`branchState.canWriteAdjustments`** (which already requires `runtime === 'BranchLocal' && hasAnyRole(['Admin', 'Pharmacist']) && can('inventory:write')`).
   - Also pass `onRequestReversal` to `LedgerHistoryTab` ONLY when `branchState.canWriteAdjustments` is `true` so Cloud ledger modals never attempt to switch to a hidden tab.
   - _(Keep `CloudAdjustmentsBanner.tsx` available if ever rendered via fallback, and update `InventoryPage.test.tsx` to assert 4 tabs on Cloud and 5 tabs on BranchLocal for Admin/Pharmacist!)_
2. **`src/layouts/Sidebar.tsx`:**
   - Currently: renders the `Change password` `<NavLink>` on both `Cloud` and `BranchLocal`, even though `POST /api/v1/auth/change-password` is strictly Cloud-only (`404` on BranchLocal).
   - **Fix:** Render the `Change password` link in `Sidebar.tsx` **only when `runtime === 'Cloud'`** (keep `/change-password` route and its `"Cloud Hub connection required"` fallback card in `ChangePasswordPage.tsx` intact for direct URL visits, and update `AppShell.test.tsx` accordingly).

1. Make `Topbar.tsx` sticky: `sticky top-0 z-10 border-b border-border bg-surface/95 backdrop-blur-sm h-[64px] px-6`.
  2. In `NodeRuntimeControl.tsx`, use `size="sm"` on `Sync Now` and `Switch` buttons, truncate overly long branch names gracefully (`max-w-[200px] truncate` with full `title`), and separate context metadata from action buttons with a subtle hairline divider (`h-5 w-px bg-border`).
  3. In `AppShell.tsx`, add a `useEffect` on `location.pathname` calling `window.scrollTo({ top: 0, behavior: 'instant' })` (guarded for `typeof window !== 'undefined'`).
  4. In `LoginPage.tsx`, replace the generic `ShieldCheck` box with `<ForgeErpLogo size="lg" />` so brand identity is identical across Landing, Login, Sidebar, and Favicon.

</details>

<details>
<summary>تفاصيل التنفيذ 7.1 — الاتصال في كل وضع تشغيل (§12.12.3)</summary>

3. **Live Offline / Connectivity Indicator (`src/hooks/useOnlineStatus.ts`):**
   - **Files:** New `src/hooks/useOnlineStatus.ts` (+ `.test.ts`), `src/layouts/NodeRuntimeControl.tsx`.
   - Pure browser hook listening to `window` `'online'` / `'offline'` events (defaulting to `navigator.onLine ?? true`).
   - Only when `isOnline === false`, render a subtle high-clarity status badge in the Topbar:
     - On **`BranchLocal`**: amber/info badge `"Offline · Local POS Active"` (reassuring cashiers that sales continue normally and queue to local outbox).
     - On **`Cloud`**: danger badge `"Offline · Check Connection"`.

</details>

**دليل الإتمام** — راجع `navItems.test.ts` و`AppShell.test.tsx` و`routingGuards.test.tsx`، وتأكد من ثبات الطي بعد Refresh وصحة التنقل واختيار الفرع بالكيبورد.

**قبل إغلاق Wave 7**

- [x] راجع `InventoryPage.test.tsx`. تحقق من أربعة تبويبات على Cloud وخمسة على BranchLocal للـ Admin والـ Pharmacist المخولين، واختبر Cashier مستقلًا. أخفِ Change password على الفرع دون تعطيل رسالة الرابط المباشر. اختبر `layout-a11y.spec.ts` وتبديل الفرع وحالة الاتصال والشريط الضيق.
- [x] شغّل `npm run build` و`npm run lint` و`npm run test`. سجّل نتائج الثلاثة وأي اختبار تعذّر تشغيله في سجل التسليم.

---

## Wave 8

### الكتالوج والمخزون وعرض البيانات

**التركيز الأساسي** — اعرض نتائج Wave 3 بطريقة واضحة مع تثبيت هوية الفرع وروابط المستندات. افصل تنسيق العرض عن حساب الكميات والمبالغ.

**ابدأ من** `useProductsPageState.ts` و`ProductsPage.tsx` وشجرة التصنيفات وصفوف الأرصدة وملخصات المبيعات ونماذج الإلغاء والدفع الحالية.

### 8.1 — شجرة الفئات وتفاصيل المنتج

- [x] **الكتالوج** — فعّل طي الفئات وتوسيعها فرديًا وجماعيًا مع إظهار عدد الأبناء ومسارات التدرج وفتح آباء الفئة المختارة. ابدأ بالشجرة مفتوحة. حافظ على اسم زر التعديل وأولوية إضافة المنتج فوق إضافة الفئة.
- [x] **تفاصيل المنتج** — اربط الاختيار الحالي بـ `?productId=...` حتى يعمل الرابط المباشر وRefresh وBack. حافظ على فلاتر القائمة والصفحة عند الرجوع، واختبر منتجًا خارج الصفحة الحالية ومعرّفًا غير صالح.

<details>
<summary>تفاصيل التنفيذ 8.1 — سلوك الشجرة وزر التعديل وسجل المتصفح (§§12.7 و12.14.4 و12.16.5)</summary>

1. **Expand / Collapse State Management (`CategoryTreePanel.tsx`):**
   - Maintain `collapsedIds: ReadonlySet<string>` in `CategoryTreePanel.tsx` (**empty by default = expanded on initial load** so 100% of existing Vitest tests inspecting nested category nodes continue to pass without breaking, while giving users full expand/collapse control!).
   - Auto-expand ancestors whenever `selectedCategoryId` points to a node inside a collapsed parent so the active filter is always visible.
   - When at least one category has children, render a subtle toolbar link in `CardHeader` (or right under the header border): **"Collapse all"** / **"Expand all"** (`Button variant="ghost"` compact `text-[11px]`).
2. **Per-Node Tree Affordances (`CategoryTreeNode.tsx`):**
   - If `children.length > 0`: render a crisp `24x24` icon button on the left of the folder icon (`ChevronDown` when expanded, `ChevronRight` when collapsed, `aria-expanded={!isCollapsed}`, `aria-label={isCollapsed ? 'Expand ' + category.name : 'Collapse ' + category.name}`). Clicking the chevron toggles collapse **without** changing the selected product filter (`e.stopPropagation()`).
   - If `children.length === 0`: render a fixed `w-6 shrink-0` alignment spacer so leaf icons align neatly with sibling parent icons.
   - Swap `<Folder>` for `<FolderOpen>` when a parent node is expanded; render a subtle child-count pill (`<span className="rounded-full bg-background px-1.5 py-0.5 text-[10px] font-semibold text-text-muted tabular-nums">{children.length}</span>`) next to parent names.
   - **Visual Hierarchy Polish:**
     - Style category codes as subtle monospace pills (`rounded bg-background border border-border px-1.5 py-0.5 font-mono text-[10px] text-text-secondary`).
     - Clamp long descriptions cleanly (`line-clamp-1`) with full text on `title={category.description}`.
     - Wrap nested `<ul>` in a vertical guide line (`ml-3 border-l border-border/80 pl-2 mt-1 flex flex-col gap-1`) instead of bare padding.
     - Keep the row `Edit` pencil button subtle (`opacity-60 group-hover:opacity-100 focus-visible:opacity-100` on a `group` row wrapper, `h-7 w-7`) so it does not compete visually with category titles.

3. **Polished Category Row & Edit Pencil Button (`CategoryTreeNode.tsx` — extends §12.7):**
   - Change the row wrapper from `items-start` to `group flex items-center justify-between gap-2 rounded-md border px-2.5 py-2 transition-colors` so the edit button aligns cleanly with the category title instead of floating in whitespace.
   - Replace the oversized `h-9 w-9` bare pencil button with:
     ```tsx
       <Button
         type="button"
         variant="ghost"
         size="icon"
         aria-label={`Edit ${category.name}`}
         title={`Edit ${category.name}`}
         onClick={() => onEditCategory(category)}
         className="shrink-0 border border-transparent text-text-muted opacity-60 transition-all group-hover:opacity-100 focus-visible:opacity-100 hover:border-border hover:bg-surface hover:text-text hover:shadow-xs"
       >
         <Pencil aria-hidden="true" className="h-3.5 w-3.5" />
       </Button>
     ```
   - **Critical Test Preservation:** Keep ``aria-label={`Edit ${category.name}`}`` verbatim so all existing `CategoryAndProductList.test.tsx` assertions (`Edit Level Zero`, `Edit Dermatology`, `Edit Truncated Parent Child`, `Edit Cyclic Self`) continue passing untouched.

- **Low-Risk Fix:** Sync `selectedProductId` with URL query param `?productId=<id>` via `useSearchParams` (pushing a history entry when opening a product so browser Back returns cleanly to the list, and removing `productId` on `onBack`). Update `ProductsPage.test.tsx` to cover direct detail links and browser Back while preserving the existing route.

</details>

### 8.2 — المخزون والمؤشرات والمبالغ

- [x] **الأرصدة** — اعرض ملخص الفرع الموجود في ثلاث قيم للكمية الفعلية والمتاحة ومتوسط التكلفة المرجح مع Skeleton وRetry. أخفِ `row_version` بصريًا فقط، وميّز المنتهي والقريب من الانتهاء بلون ونص. اعرض التكلفة بدقة من منزلتين إلى أربع دون تعديل القيمة المخزنة.
- [x] **المؤشرات والمبالغ** — طبّق Metric على Dashboard وملخصي الفواتير والمرتجعات وStock Overview. وضّح الكروت القابلة للنقر وصغّر Refresh وSync Now. وحّد عرض العملة مثل `EGP 16,154.06` مع مراجعة دقة الفواتير وقيم السالب والصفر. استفد من `Intl.NumberFormat` المستخدم بالفعل. لا تغيّر حسابات السيرفر أو دقة الكميات والتكلفة.

<details>
<summary>تفاصيل التنفيذ 8.2 — القيم المجمّعة والخطوط ودقة التكلفة (§§12.8 و12.10.2 و12.16.2)</summary>

1. **3-KPI Summary Strip (`StockBalanceProductRow.tsx`):**
   - Wrap the expanded panel inside a clean structured container (`rounded-md border border-border bg-surface p-3.5 shadow-xs`).
   - Replace the raw `<p>` with a structured **`Branch Totals`** header + 3-column mini-KPI strip (`grid grid-cols-1 gap-3 sm:grid-cols-3 border-b border-border pb-3 mb-3`):
     - **Total On-Hand:** `{formatNumericDisplay(summary.data.total_on_hand_qty_base)}` + subtle `{baseUomCode}` suffix (`text-[15px] font-bold text-text tabular-nums`).
     - **Total Available:** `{formatNumericDisplay(summary.data.total_available_qty_base)}` + `{baseUomCode}` (`text-success` when `> 0`, `text-danger` when `0`).
     - **Weighted Avg Cost:** `{formatNumericDisplay(summary.data.weighted_average_unit_cost_base, { minDecimals: 2, maxDecimals: 4 })}` (`text-[15px] font-bold text-text tabular-nums`).
   - Replace `'Loading branch totals…'` with `<Skeleton className="h-14 w-full mb-3" />` and replace the bare retry `<button>` with `<Alert variant="warning">` + `<Button variant="secondary" onClick={...}>Retry branch totals</Button>`.
   - _(Preserve `aria-label="Branch totals"` on the container and update any text-exact assertion in `BalancesAndLocations.test.tsx` to match the structured KPI labels.)_
2. **Cleaner, Safer Batch Table (`StockBalanceBatchTable.tsx`):**
   - **Remove visible `v{balance.row_version}`** from the Batch cell (internal concurrency token confuses pharmacy operators; if useful for support debugging, attach ``title={`Batch record v${balance.row_version}`}`` on the batch number `<span>` instead).
   - **Highlight Risky Lots Immediately:** Apply `bg-danger-soft/40` on rows where `isExpired === true` and `bg-warning-soft/40` on rows where `isNearing === true` (keeping `bg-surface` on healthy rows) so pharmacists spot expiring/expired stock instantly.
   - **Consistent Cost Precision:** Format `average_unit_cost` with minimum 2 decimal places (`78` → `78.00`, while preserving up to 4 decimals like `1.2575` when present).
   - Wrap `<Table>` inside `rounded-sm border border-border overflow-hidden`.

2. Apply `text-metric font-bold tabular-nums tracking-tight` to primary KPI values in:
     - `src/features/dashboard/components/DashboardKpiTile.tsx`
     - `src/features/sales/components/invoices/SalesInvoicesSummaryBar.tsx`
     - `src/features/sales/components/returns/SalesReturnsSummaryBar.tsx`
     - `src/features/inventory/components/StockOverviewKpiCards.tsx`
  3. On clickable `<DashboardKpiTile to={...}>` cards, add subtle interactive lift (`transition-all duration-150 group-hover:border-primary/40 group-hover:shadow-md group-hover:-translate-y-0.5`) so staff immediately recognize clickable alert/drill-down cards.
  4. Use `Button size="sm"` for the `Refresh` action in `DashboardPage.tsx` and the inline `Sync Now` action inside `DashboardOperationsSection.tsx`.

2. **Thousands-Separated Money Formatting (`EGP 16,154.06` instead of `EGP 16154.06`):**
   - Currently `SalesInvoicesSummaryBar`, `DashboardSalesSection`, and `SalesInvoicesTable` print ungrouped figures like `EGP 16154.06` and `EGP 2392.80`.
   - Standardize currency formatters (`dashboardFormatters.ts`, `invoiceFormatters.ts`, `salesOrderSchema.ts`, `returnDisplay.ts`) on `Intl.NumberFormat('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })` so `16154.06` displays cleanly as **`EGP 16,154.06`** (update affected unit-test formatted string expectations cleanly).

</details>

### 8.3 — المعرّفات والفلاتر والنصوص

- [x] استخدم زر النسخ المشترك من Wave 5 في تفاصيل المستندات والمنتجات. ثبّت روابط المعرّفات الكاملة ونصوصها المختصرة قبل إضافة الطباعة.

- [x] **المراجع والنسخ** — اعرض اسم الفرع في المرتجع مع بديل مختصر عند تعذر القراءة. اختصر معرّفات المرتجع والـ Refund وأظهر رقم حركة المخزون المقروء في الإيصال. حافظ على المعرّفات الكاملة في الروابط والنسخ، وأتح نسخ أرقام الطلب والفاتورة والمرتجع وSKU. وضّح أن فلتر Invoice ID يتطلب UUID كاملًا.
- [x] **الفلاتر والنصوص** — وحّد `Clear filters` في المنتجات والطلبات والفواتير والمرتجعات والفروع والموظفين والمستخدمين، مع العودة للقيم الافتراضية. حسّن رسالة نطاق الموظفين وحالة الفواتير الفارغة. استبدل نص `"Stage 1"` القديم في التنبؤات بصياغة أمينة عن حالة ربط AI. طابق عناوين الأقسام مع القائمة الجديدة.

- [x] راجع `ProductsFilterBar.tsx` و`OrdersFilterBar.tsx` و`InvoicesFilterBar.tsx` و`SalesReturnsFilterBar.tsx` و`BranchesFilterBar.tsx` و`EmployeesFilterBar.tsx` و`UsersFilterBar.tsx`. أكمل الربط بخصائص `hasActiveFilters` و`onResetFilters` حيث تنقص. اختبر النسخ والروابط بعد إخفاء المعرفات.

<details>
<summary>تفاصيل التنفيذ 8.3 — المواضع الخمسة للمعرّفات وقواعد اختصارها واختبارها (§12.16.3)</summary>

| Screen / File | Current Raw UUID Leak | Required Fix (Zero Backend Changes)                                                                                                                                                                                                                                                                                          |
| :--- | :--- | :--- |
| `src/features/sales/pages/SalesReturnDetailPage.tsx` & `SalesReturnHeaderCard.tsx` | Renders `<dt>Branch ID</dt>` with raw 36-char `detail.branch_id` UUID. | Query cached `useAllBranchesQuery({ include_inactive: false }, { enabled: canRead })` in `SalesReturnDetailPage.tsx`, resolve the branch code and name from the directory, pass that label to `SalesReturnHeaderCard.tsx`, and label the field **`Branch`** (falling back to compact `Branch <8-chars>` only if lookup is unavailable).   |
| `src/features/sales/components/invoices/SalesInvoiceRefundsCard.tsx` | Link text renders full 36-char `refund.sales_return_id` UUID (since `SalesInvoiceRefundSummaryDto` omits `return_no`). | Display a compact reference `Return #${refund.sales_return_id.slice(0, 8).toUpperCase()}` with the full ID in `title` or a copy control. `SalesInvoicesPage.test.tsx:363` currently expects the full UUID as the link's accessible name; update that assertion to expect the compact label while separately verifying the full UUID remains in the link destination. |
| `src/features/sales/components/returns/SalesReturnRefundsCard.tsx` | `Refund ID` column displays raw 36-char `refund.refund_id` UUID. | Display `#${refund.refund_id.slice(0, 8).toUpperCase()}` with `title={refund.refund_id}` and a `<CopyButton value={refund.refund_id} label="refund ID" />`. No current `SalesReturnsPage.test.tsx` assertion was found for the raw refund ID text; add coverage for the compact display and copy action. |
| `src/features/sales/components/checkout/CheckoutReceiptView.tsx` | Prints raw `result.inventory_txn_id` UUID directly beneath the human-readable `result.inventory_txn_no` (`TXN-...`).   | Show `result.inventory_txn_no` cleanly with `<CopyButton />`, and move `result.inventory_txn_id` to `title={result.inventory_txn_id}` (keeping receipt clean for both screen and thermal print). `SalesOrderCheckout.test.tsx` currently checks the human-readable `TXN-...` number and does not assert the raw UUID text. |
| `src/features/sales/components/returns/SalesReturnsFilterBar.tsx` | `Invoice ID` filter expects UUID with no clear button or helper text. | Wire `clearable` + `onClear` on the `Invoice ID` `<Input>` and add concise hint `"Filter by exact invoice UUID (or open directly from an invoice detail page)."`                                                                                                                                                             |

</details>

<details>
<summary>تفاصيل التنفيذ 8.3 — الفلاتر والنسخ والعناوين والنصوص (§§12.10 و12.16.6)</summary>

1. **Standardize Filter Bars & `Clear filters` Across Every List Screen:**
   - Currently, `InvoicesFilterBar` uses `variant="secondary"` + `<X>`, `OrdersFilterBar` uses `variant="ghost"` + `<X>`, `SalesReturnsFilterBar` uses `variant="ghost"` + `<RotateCcw>`, `ProductsFilterBar` uses `variant="secondary"` (no icon), and `BranchesFilterBar`, `EmployeesFilterBar`, and `UsersFilterBar` have **no** `Clear filters` button at all.
   - **Standard:** Use one consistent pattern across all 7 filter bars: a subtle `Button variant="ghost"` with `<X className="h-3.5 w-3.5" />` (`Clear filters`), visible/enabled whenever any filter differs from default, and wire `hasActiveFilters` + `onResetFilters` into `BranchesFilterBar`, `EmployeesFilterBar`, and `UsersFilterBar`.

3. **One-Click Copy Button on Long Document Numbers & SKUs:**
   - Long generated IDs (`INV-20261209201601-4DB4431BB2A4`, `POS-...`, `RET-...`) are hard to select manually.
   - Add a tiny reusable `CopyButton` (`src/components/ui/CopyButton.tsx`, `14px` `Copy` icon swapping to green `Check` for `1.5s`, `aria-label="Copy {label}"`) next to Invoice No, Order No, Return No, and Product SKU in detail headers (and optionally compact table cells with `font-mono text-[11px]`).

1. **Unstyled Raw `<p>` Fragments Found in Live Code:**
   - `src/features/users/components/CreateUserFormModal.tsx` (line 116): replace bare `{!isOrgAdmin && <p>Employees in your assigned branches</p>}` with a subtle styled scope pill/banner (`className="text-body-sm text-text-secondary rounded-md border border-border bg-background px-3 py-2"`). No current `UsersPage.test.tsx` assertion was found for this exact sentence.
   - `src/features/sales/components/returns/ReturnInvoicePicker.tsx` (line 114): replace bare `{invoices.length === 0 && <p>No invoices on this page.</p>}` with `<EmptyState title="No invoices on this page" description="Use the pagination controls to return to an earlier page." />`.
2. **Stale Stage 1 Copy (`src/features/products/components/ProductForecastTab.tsx`, line 63):**
   - Update `"are not populated in Stage 1."` to `"will appear automatically once AI Brain telemetry is connected."` No exact assertion for this Stage 1 sentence was found in `ProductDetailsView.test.tsx`.
3. **Align `PageHeading` Eyebrows with Updated Sidebar Groups (§12.14):**
   - `Workspace`: `DashboardPage.tsx` (`Overview`)
   - `Catalog & Inventory`: `ProductsCatalogView.tsx`, `ProductDetailsHeader.tsx` (`Catalog & Inventory · Product Details`), `InventoryPage.tsx`
   - `Sales & POS`: `SalesOrdersPage.tsx`, `SalesOrderDetailPage.tsx`, `SalesInvoicesHeader.tsx`, `SalesInvoiceDetailHeader.tsx`, `SalesReturnsPage.tsx`, `SalesReturnDetailPage.tsx`
   - `Organization & Identity`: `BranchesPage.tsx` (currently `"Administration"` — unify to `"Organization & Identity"`), `EmployeesPage.tsx`, `UsersPage.tsx`
   - The current page tests do not assert these exact eyebrow strings. The separate `navItems.test.ts` does assert the sidebar group name `Operations`; update that expected group list for §12.14.3.

</details>

### 8.4 — أثر المشتريات على تعديل المنتج ووحدات القياس

وسّع الباك إند `ProductInventoryUsageChecker`. قد يرفض التعديل حتى عند غياب رصيد أو حركة مخزون سابقة. قرار المنع النهائي للخادم.

| موضع التعديل | ما يتحقق منه الخادم بالإضافة للقواعد السابقة |
| --- | --- |
| `lot_tracking_required` و`base_uom_code` في `EditProductFormFields.tsx` | ارتباط المنتج بأمر شراء أو مرتجع مورد غير ملغي، أو ربط نشط بكتالوج مورد. |
| `conversion_to_base` في `ProductUomFormFields.tsx` | استخدام الوحدة المعنية في أمر غير ملغي، أو مرتجع غير ملغي حسب الوحدة الأساسية أو سطر الشراء المرتبط، أو تعيينها وحدة افتراضية لربط مورد نشط. |

- [x] حدّث النصوص الإرشادية التي تحصر المنع في المخزون والمستندات المرحلة. لا تقفل كل الوحدات لمجرد استخدام إحداها ولا تضف استعلام مشتريات لتخمين قرار الباك إند.
- [x] وسّع حالات `productHandlers.ts` و`productHandlers.test.ts` لتغطية `409 CONFLICT` مع مرجع مشتريات فقط، وحالات أمر أو مرتجع ملغي وربط مورد غير نشط مع غياب أي مانع آخر. أبقِ اختبارات المخزون والمبيعات والقيود المستقلة للوحدة الأساسية.
- [x] اختبر في `CategoryAndProductList.test.tsx` و`ProductDetailsView.test.tsx` نص المساعدة، وحفظ المدخلات ومعالجة الخطأ وفق Wave 6، ونجاح تعديل مسموح به دون ظهور رسالة نجاح عند رفض الطلب.

**قبل إغلاق Wave 8**

- [x] اختبر `CategoryAndProductList.test.tsx` و`ProductsPage.test.tsx` و`BalancesAndLocations.test.tsx` و`SalesInvoicesPage.test.tsx` و`SalesReturnsPage.test.tsx` و`DashboardPage.test.tsx`. تحقق من روابط المنتجات والفلاتر، ومطابقة المبالغ قبل التنسيق وبعده وتفاصيل التشغيلات والنسخ وحالات التحميل والإعادة.
- [x] شغّل `npm run build` و`npm run lint` و`npm run test`. سجّل نتائج الثلاثة وأي اختبار تعذّر تشغيله في سجل التسليم.

---

## Wave 9

### إلغاء الطلب والدفع والطباعة

**التركيز الأساسي** — تقليل خطوات الكاشير مع حماية استعادة الدفع من Wave 2 والحفاظ على دقة المستندات من Wave 8.

**ابدأ من** `CancelOrderModal.tsx` و`salesOrderSchema.ts` و`CheckoutFormBody.tsx` و`CheckoutReceiptView.tsx` وترويسة الفاتورة والمرتجع. راجع §§12.9 و12.12.1 و12.16.4.

### 9.1 — إلغاء المسودة وسرعة الدفع

- [x] **إلغاء الطلب** — استخدم قائمة الأسباب المحددة في 12.9 مع اختيار فارغ يرسل `{}`، و`OTHER` يتطلب نصًا بعد التشذيب بحد 500 حرف وعدّاد. حافظ على إرسال `reason` وحده ضمن بيانات السبب واربط أخطاء `422` بالحقل المناسب.
- [x] **الدفع** — احتفظ بـ `F2` و`Exact Amount` واستعادة المحاولة المعلقة. ركّز حقل المدفوع عند الفتح. لمبالغ EGP اقترح أقرب مضاعف عشرة أعلى من الإجمالي ثم القيم المناسبة من 20 و50 و100 و200، دون تكرار وبحد أقصى أربعة اقتراحات. ثبّت عرض أرقام الإجمالي والباقي والسلة والصفوف.

- [x] طبّق `data-autofocus` على `Cash Tendered (Paid Amount)`. لا تضف فئة 500 جنيه. تأكد من عدم تكرار القيم وغياب أي اقتراح أقل من الإجمالي أو مساوٍ له بخلاف `Exact Amount`. احتفظ بالتحقق قبل الإرسال.

<details>
<summary>تفاصيل التنفيذ 9.1 — قيم أسباب الإلغاء الستة والسبب المخصص والطلب الناتج (§12.9)</summary>

`POST /api/v1/sales-orders/{id}/cancel` accepts optional `CancelSalesOrderRequest { reason?: string }` (max `500` chars). Converting the freeform textarea to a curated dropdown + `"Other"` mirrors the proven pattern already built in `CreateSalesReturnForm.tsx` and produces cleaner audit analytics.

1. **Update `src/features/sales/schemas/salesOrderSchema.ts`:**
   - Export `CANCEL_ORDER_REASON_OTHER = 'OTHER' as const` and `CANCEL_ORDER_REASON_OPTIONS`:
     ```ts
     export const CANCEL_ORDER_REASON_OPTIONS = [
       { value: "", label: "No reason specified (optional)" },
       { value: "Customer changed mind", label: "Customer changed mind" },
       {
         value: "Customer left before checkout",
         label: "Customer left before checkout",
       },
       { value: "Duplicate draft order", label: "Duplicate draft order" },
       { value: "Item out of stock", label: "Item out of stock" },
       {
         value: "Price or coverage discrepancy",
         label: "Price or coverage discrepancy",
       },
       {
         value: "Wrong product or unit selected",
         label: "Wrong product or unit selected",
       },
       { value: "OTHER", label: "Other (specify below)" },
     ] as const;
     ```
   - Update `cancelSalesOrderFormSchema`:
     - `reason_choice: z.string()` (default `''`)
     - `custom_reason: z.string().max(500, 'Cancellation reason cannot exceed 500 characters.')` (default `''`)
     - `.superRefine(...)`: when `reason_choice === 'OTHER'` and `custom_reason.trim().length === 0`, attach inline validation error on `custom_reason`: `'Please enter a cancellation reason.'`.
   - Update `toCancelSalesOrderPayload(values)`:
     - If `values.reason_choice === ''` → return `{}` (omits `reason`).
     - If `values.reason_choice === 'OTHER'` → return `{ reason: values.custom_reason.trim() }`.
     - Otherwise → return `{ reason: values.reason_choice }`.
2. **Update `src/features/sales/components/orders/CancelOrderModal.tsx`:**
   - Render `<Select label="Cancellation reason (optional)" options={CANCEL_ORDER_REASON_OPTIONS} ... />`.
   - When `reasonChoice === 'OTHER'`: conditionally render `<Textarea label="Specify cancellation reason" placeholder="Describe why this draft order is being cancelled..." maxLength={500} ... />` with a live right-aligned `N/500` character counter (matching `SettleRefundModal.tsx`).
   - Map any backend `422` error on field `'reason'` onto `custom_reason` (when `'OTHER'`) or top-level banner.

</details>

<details>
<summary>تفاصيل التنفيذ 9.1 — التركيز وفئات الدفع وتنسيق الأرقام (§12.16.4)</summary>

1. **Opt-In `data-autofocus` Support in `src/components/ui/Modal.tsx`:**
   - Currently, `Modal.tsx` focuses `focusable[0]` on open — which is **always** the top-right `Close dialog` (`×`) button in `<header>` rather than the primary form input!
   - Update initial focus selection in `Modal.tsx` to check `dialog?.querySelector<HTMLElement>('[data-autofocus]:not([disabled])')` **first**, falling back to `firstFocusable ?? dialog` so all existing `Modal.test.tsx` Tab-trap tests continue passing 100% untouched.
   - Add `data-autofocus` to the **`Cash Tendered (Paid Amount)`** `<Input>` in `src/features/sales/components/checkout/CheckoutFormBody.tsx` so opening checkout via `F2` immediately lets the cashier type the cash amount and hit `Enter`.
2. **Smart Banknote Quick-Cash Chips (`CheckoutFormBody.tsx`):**
   - Alongside the existing **`Exact Amount`** button (keep exact accessible name matching `/Exact Amount/i` for `SalesOrderCheckout.test.tsx`!), render up to 3–4 smart quick-cash chips (`Button variant="secondary" size="xs"`) computed dynamically from `grandTotal` using standard EGP banknote denominations:
     - Next multiple of `10` (if `> grandTotal`), then the next standard Egyptian banknote amounts among `20`, `50`, `100`, and `200` (strictly deduplicated, strictly `> grandTotal`, capped at 4 chips). Do not include a `500` EGP note; the Central Bank of Egypt's [current denominations list](https://www.cbe.org.eg/en/banknote/printing-house/current-denominations) includes notes up to `200` EGP.
   - Add `tabular-nums` to all monetary readouts in `CheckoutTotalsSummary.tsx`, `CheckoutChangePreviewBox.tsx`, `OrderDetailSummaryCard.tsx`, `PosCartSummaryFooter.tsx`, and `PosStagingQueueRow.tsx` so totals never jitter horizontally as digits change.

</details>

### 9.2 — مستندات الطباعة

- [x] **الطباعة** — أتح الطباعة للإيصال والفاتورة والمرتجع. اخفِ أدوات التنقل والأزرار فقط، وحافظ على عنوان المستند والأرقام والإجماليات. راجع معاينة A4 والحراري مع مستند طويل.

<details>
<summary>تفاصيل التنفيذ 9.2 — الطباعة للإيصال والفاتورة والمرتجع (§12.12.1)</summary>

1. **Printable POS Receipts & Invoices (`@media print`):**
   - **Files:** `src/styles/main.css`, `src/features/sales/components/checkout/CheckoutReceiptView.tsx`, `src/features/sales/components/invoices/SalesInvoiceDetailHeader.tsx`, `src/features/sales/components/returns/SalesReturnHeaderCard.tsx`.
   - Add a clean **"Print Receipt"** / **"Print Invoice"** `Button variant="secondary"` (`Printer` icon) triggering `window.print()`.
   - Add `@media print` utility rules in `src/styles/main.css` that hide `<aside>` (Sidebar), `<header>` (Topbar), buttons, and `.no-print` toolbars, reset `margin-left: 0` on the main container, and render clean black-on-white borders/totals so receipts print cleanly on both A4 and thermal printers.

</details>

**دليل الإتمام** — جرّب دورة بحث وفتح منتج ورجوع، ثم بيع نقدي ودفع دقيق ومبلغ أكبر وإلغاء مسودة ومرتجع وطباعة. حدّث اختبارات `CategoryAndProductList` و`BalancesAndLocations` و`SalesOrdersPage` و`SalesOrderCheckout` و`SalesInvoicesPage` و`SalesReturnsPage` والـ Dashboard بحسب التغييرات.

**قبل إغلاق Wave 9**

- [x] اختبر أسباب الإلغاء وأزرار الدفع وأسماء عناصر التحكم. راجع `stage2-pos-checkout.spec.ts` و`stage2-checkout-recovery.spec.ts` و`stage2-returns.spec.ts`. تحقق من عنوان المستند والبنود والإجمالي في معاينة إيصال وفاتورة ومرتجع، على A4 ومقاس حراري.
- [x] شغّل `npm run build` و`npm run lint` و`npm run test`. سجّل نتائج الثلاثة وأي اختبار تعذّر تشغيله في سجل التسليم.

---

## Wave 10

### الصفحة العامة ومسار الدخول

**التركيز الأساسي** — إظهار الصفحة العامة لزائر Cloud فقط مع الحفاظ على سرعة فتح أجهزة الفروع ومسارات العودة بعد الدخول.

**مرجع التسليم** — 11.1–11.4.  
**ابدأ من** `router.tsx` و`ProtectedRoute` و`LocalNodeBootGuard` و`LoginPage.tsx` و`LoginNodeSwitcher` و`authStore.initialize`. استخدم نفس حالة الجلسة وآلية تبديل الجهاز دون مسار دخول موازٍ.

| حالة الدخول إلى `/` | النتيجة |
| --- | --- |
| التهيئة مستمرة | انتظار انتهاء فحص الجلسة |
| المستخدم مسجّل | حارس الجهاز ثم AppShell وDashboard |
| فشل استعادة الجلسة للمستخدم غير المسجّل | Session Recovery |
| زائر BranchLocal | فحص الحالة ثم Activation لغير المفعّل أو Login للمفعّل |
| زائر Cloud | Landing Page عامة |

- [x] نظّم واجهة الصفحة تحت `src/features/landing/*` واعزل قرار الدخول عند `/` عن حماية بقية المسارات. حافظ على `state.from` عند فتح `/inventory` أو رابط داخلي محمي ثم العودة إليه بعد الدخول. اعرض رابط العودة للرئيسية من Login على Cloud فقط.
- [x] استخدم الهوية والمكوّنات المشتركة من Wave 5 والتنقل من Wave 7 لتقديم شريط تنقل ومقدمة وست بطاقات قدرات وشرح Cloud وBranchLocal والمزامنة ونافذة تعريف بالانضمام وتذييل. اجعل الصفحة العامة متجاوبة مع الهاتف واللوحي والكمبيوتر، وميّز قدرات AI المخططة عن المتاحة فعليًا.
- [x] اربط تسجيل الدخول وتفعيل الجهاز بالمسارات الحالية، وانتظر تبديل العقدة قبل التوجيه. لا تُنشئ تسجيل مؤسسة عامًا أو استعادة كلمة سر بالبريد. `POST /organizations` محمي بـ `PlatformProvisioner`. لا تضع بيانات اعتماده في الواجهة أو `VITE_*`.
- [x] تجنب تحميل مكتبات ثقيلة للزائر. لا تطلب `auth/me` أو Dashboard أو الفروع أو حالة الجهاز لمجرد فتح الرئيسية العامة على Cloud بلا جلسة.

- [x] طبّق حالات `RootEntryRoute.tsx` داخل بنية التوجيه الحالية مع `homePath` و`loginPath` و`activateBranchPath`. حافظ على الحماية والعودة للمسار المطلوب. اربط `Back to home` بصفحة الدخول على Cloud فقط.
- [x] طبّق الأقسام الستة بأسمائها ونصوصها وتخطيطها في 11.3، وتحقق من عمل روابط الأقسام والأزرار. تجنّب الأرقام الوهمية أو عرض قدرات مخطط لها على أنها متاحة. استخدم نفس الشعار والهوية في الصفحة وLogin وSidebar.

<details>
<summary>تفاصيل التنفيذ 10.1 — حدود الحسابات وشجرة المسارات ومسؤوليات ملفات الصفحة (§§11.1–11.2)</summary>

1. **Self-Service Organization Sign-Up (`DEFERRED`):** `POST /api/v1/organizations` is protected by `PlatformProvisionerOnly` at both controller (`OrganizationsController.cs`) and service (`OrganizationProvisioningService.cs`) layers.
   - **NEVER** store or bundle a `PlatformProvisioner` JWT in `VITE_*` env vars or frontend code (`STRUCTURE.md` §6: all `VITE_*` variables are public in the browser bundle).
   - **DO NOT** build a fake registration form that calls `/api/v1/organizations` directly. Keep the public **"Get Started / Request Onboarding"** CTA cleanly wired to an honest onboarding info modal (ready to be swapped for a SaaS billing + public signup flow in a future backend stage).
2. **Forgot Password (`NOT SUPPORTED`):** The backend exposes only `POST /auth/login`, `/auth/refresh`, `/auth/logout`, `/auth/change-password` (authenticated, Cloud-only), `GET /auth/me`, and Admin-only `POST /users/{id}/password-reset`. There is no `/auth/forgot-password` endpoint or email service.
   - **DO NOT** add a Forgot Password route or modal.
   - Optionally add a single muted helper line below the Sign-in button in `LoginForm.tsx`: _"Forgot your password? Contact your pharmacy administrator to reset your account."_

| User / Node State | Behavior at `/` |
| --- | --- |
| `isInitializing === true` | Render centered loading state (`Loading session...`, matching `ProtectedRoute`). |
| `isAuthenticated === true` | Render `<LocalNodeBootGuard><AppShell /></LocalNodeBootGuard>` with `<DashboardPage />` at `/` (preserves `PATHS.HOME`, `navItems.ts`, `resolveRedirectPath`, and all authenticated links). |
| `!isAuthenticated && initError` | Render `<SessionRecovery initError={initError} />`. |
| `!isAuthenticated && activeNode === 'branchLocal'` | Bypass marketing page completely: wrap with `<LocalNodeBootGuard>` -> redirects to `/activate-branch` if `is_enrolled === false`, or `<Navigate to={PATHS.LOGIN} replace />` if enrolled.   |
| `!isAuthenticated && activeNode === 'cloud'` | Render `<LandingPage />` (public SaaS home screen). |

- Visiting any protected sub-route (`/inventory`, `/products`, `/sales-orders`, `/users`, etc.) while unauthenticated **MUST** still redirect directly to `/login` with `state={{ from: location }}` via `ProtectedRoute`, so post-login redirect returns to the requested screen.
- Add a clean `"← Back to home"` link at the bottom of `LoginPage.tsx` (visible when `activeNode === 'cloud'`) pointing to `PATHS.HOME` (`/`).

1. **Create `src/routes/RootEntryRoute.tsx`:**
   - Implements the 5-row state table above using `useAuthStore` (never duplicating auth logic).
   - For `activeNode === 'branchLocal'` when unauthenticated, delegates to `<LocalNodeBootGuard><Navigate to={PATHS.LOGIN} replace /></LocalNodeBootGuard>`.
2. **Update `src/routes/router.tsx`:**
   - Split `/` out of the `<ProtectedRoute>` parent route (or mount `<RootEntryRoute />` on `path: PATHS.HOME`), keeping all child workspace routes (`/products`, `/inventory`, `/sales-*`, `/branches`, `/employees`, `/users`, `/change-password`, `/forbidden`, `*`) under `<LocalNodeBootGuard><ProtectedRoute><AppShell /></ProtectedRoute></LocalNodeBootGuard>`.
   - Pass route paths into `<LandingPage loginPath={PATHS.LOGIN} activateBranchPath={PATHS.ACTIVATE_BRANCH} />` as props (NEVER import `routes/paths` inside `features/landing/`, obeying `STRUCTURE.md` §5 import direction rules).
   - Update `src/features/auth/pages/LoginPage.tsx` to accept optional `homePath?: string` from `router.tsx` and render the subtle `"Back to home"` link on Cloud.
3. **Create Feature Module `src/features/landing/`:**
   - `src/features/landing/pages/LandingPage.tsx` (page orchestrator)
   - `src/features/landing/components/LandingNavbar.tsx`
   - `src/features/landing/components/LandingHeroSection.tsx`
   - `src/features/landing/components/LandingCapabilitiesSection.tsx`
   - `src/features/landing/components/LandingArchitectureSection.tsx`
   - `src/features/landing/components/LandingOnboardingModal.tsx`
   - `src/features/landing/components/LandingFooter.tsx`
   - `src/features/landing/pages/LandingPage.test.tsx`

</details>

<details>
<summary>تفاصيل التنفيذ 10.2 — نصوص الصفحة وأزرارها والألوان والتخطيط والبطاقات الست (§11.3)</summary>

> Keep public marketing and AI-readiness statements strictly aligned with capabilities already shipped in the backend before external publication. Label roadmap features as planned, not currently available.

Must adhere strictly to `src/styles/main.css` Tailwind v4 `@theme` tokens (`--color-primary: #2563eb`, `--color-ai: #6d5bd0`, `--color-sidebar: #101827`, `--color-background: #f6f7f9`, `--color-surface: #ffffff`, `--color-text: #172033`, `Inter` font) and reuse `components/ui/` primitives (`Button`, `Badge`, `Card`, `Modal`, `Alert`). Unlike the `min-w-[1180px]` workspace shell, the **public landing page must be responsive** (mobile, tablet, and desktop `max-w-6xl mx-auto px-6`).

##### Section-by-Section Layout:

1. **Top Navigation Bar (`LandingNavbar.tsx`):**
   - Sticky translucent white surface (`bg-surface/90 backdrop-blur border-b border-border`), height `64px`.
   - **Left:** ForgeERP brand mark (`F` blue badge + `ForgeERP` title + subtle `"Pharmacy Operations"` tag).
   - **Center (desktop):** Anchor links (`Capabilities`, `Offline POS`, `AI Readiness`).
   - **Right Actions:**
     - Secondary button: **Activate Terminal** (switches `activeNode` to `'branchLocal'` via `useAuth().switchNode('branchLocal')` and navigates to `activateBranchPath`).
     - Primary button: **Sign in** (navigates to `loginPath`).

2. **Hero Section (`LandingHeroSection.tsx`):**
   - Clean 2-column split on desktop (`lg:grid-cols-12`, centered single column on mobile) over `bg-background` with subtle blue/AI-purple radial accent glow.
   - **Left Copy:**
     - Eyebrow badge (`Badge variant="info"`): `Multi-Branch Pharmacy ERP · Cloud + Offline POS`
     - Headline: **Run every pharmacy branch smoothly — online or offline.**
     - Subheadline: _Centralized catalog, FEFO batch & expiry tracking, atomic cashier POS, returns, and resilient branch-local synchronization built for modern pharmacy chains._
     - Primary CTA row:
       1. **Sign in to Cloud Hub** (`Button variant="primary"`, navigates to `loginPath`).
       2. **Get Started / New Organization** (`Button variant="secondary"`, opens `LandingOnboardingModal`).
       3. Inline subtle link: **Setting up a branch POS device? Activate Branch Terminal →** (switches to `branchLocal` and navigates to `activateBranchPath`).
   - **Right Visual (Honest Architectural Preview Card — NO Fake Revenue Numbers):**
     - A crisp UI preview card styled with `bg-sidebar` (`#101827`) header + `bg-surface` body showcasing the real 3-pillar operational flow using `Badge` + `lucide-react` icons:
       - **Cloud Hub:** Multi-tenant RLS isolation, Catalog & multi-UOM pricing, Reorder policies, Staff RBAC.
       - **BranchLocal POS:** Offline-first checkout, FEFO lot allocation, Egyptian GS1 DataMatrix scanning, Full-history sync.
       - **AI Brain Ready (`variant="ai"`):** Canonical API feeds & human-in-the-loop draft PO governance.

3. **Core Capabilities Grid (`LandingCapabilitiesSection.tsx`, `id="capabilities"`):**
   - 6 crisp `Card` tiles (`grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-5`) highlighting **strictly verified live capabilities** (zero fabricated claims):
     1. **FEFO Batch & Expiry Control:** Lot-level tracking, near-expiry alerts, quarantine/scrap dispositions, and non-lot support.
     2. **Offline-First Cashier POS:** Continue selling, scanning GS1 DataMatrix barcodes, and processing returns even when Internet drops.
     3. **Multi-UOM Catalog & Pricing:** Seamless Box / Strip / Tablet conversions with server-authoritative pricing and tax snapshots.
     4. **Multi-Branch & Role Governance:** Strict Admin, Pharmacist, and Cashier RBAC with branch-scoped access and instant session revocation.
     5. **Immutable Audit & Stock Ledger:** Append-only inventory transactions, weighted-average costing, and tamper-resistant audit logs.
     6. **AI-Ready Canonical Layer (`variant="ai"`):** Built-in canonical feeds and human-approved recommendation boundaries for demand forecasting.

4. **How Dual-Runtime Works (`LandingArchitectureSection.tsx`, `id="offline-pos"`):**
   - Clean 3-step horizontal flow card explaining the real deployment workflow:
     1. **1. Manage in Cloud Hub** — Configure branches, staff, products, units, and reorder thresholds centrally.
     2. **2. Activate Branch Terminals** — Issue a 15-minute single-use token to bind each branch POS and hydrate its full stock & sales history.
     3. **3. Sell Offline & Auto-Sync** — Process sales and returns locally at full speed; queued outbox operations sync automatically to Cloud.

5. **SaaS Onboarding Modal (`LandingOnboardingModal.tsx`):**
   - Triggered by **"Get Started / New Organization"**.
   - Shows a clear `Alert variant="info"` explaining that **self-service SaaS subscription & instant pharmacy provisioning is coming soon** (currently provisioned by platform onboarding).
   - Offers two clear next actions inside the modal:
     - **Already have an Organization Code? Sign in →** (`loginPath`)
     - **Setting up an enrolled branch PC? Activate Terminal →** (switches to `branchLocal` + `activateBranchPath`)
   - **Future-Ready Seam:** Keep `LandingOnboardingModal` isolated as a standalone component so when the backend adds public SaaS signup + billing, replacing the modal body with a multi-step signup/checkout flow touches only this component.

6. **Footer (`LandingFooter.tsx`):**
   - Minimal 1-row footer: `ForgeERP · Multi-Tenant Pharmacy Operations Platform`, plus quick links (`Sign in`, `Activate Branch Terminal`).

</details>

<details>
<summary>تفاصيل التنفيذ 10.3 — اختبارات الدخول والأداء في المتصفح (§11.4)</summary>

1. **Zero Extra Network Calls on Public Cloud Load:** `LandingPage` must NOT trigger `GET /auth/me`, `GET /dashboard/overview`, `GET /branches`, or `GET /local-node/status` while unauthenticated on `cloud` (`LocalNodeBootGuard` already skips `GET /local-node/status` when `activeNode === 'cloud'`).
2. **Code-Splitting (Optional Recommended):** Lazy-load `LandingPage` or keep it lightweight with only `lucide-react` icons and `components/ui/` primitives (zero heavy chart libraries like `recharts` imported into the public landing bundle).
3. **Required Tests (`LandingPage.test.tsx` + Router Guard Updates):**
   - Unauthenticated visitor at `/` on `cloud` sees `<LandingPage />` (`Sign in to Cloud Hub`, `Get Started / New Organization`, `Activate Terminal`) with zero `/local-node/status` calls.
   - Clicking **Get Started / New Organization** opens `LandingOnboardingModal` cleanly and closes on Escape / Cancel.
   - Clicking **Activate Terminal** switches `activeNode` to `'branchLocal'` and navigates to `/activate-branch`.
   - Unauthenticated visitor at `/` on `branchLocal` does NOT see `<LandingPage />`; redirects to `/activate-branch` (unenrolled) or `/login` (enrolled).
   - Authenticated user at `/` renders `<AppShell>` + `<DashboardPage />`.
   - Unauthenticated visitor at `/inventory` still redirects to `/login` with `state.from.pathname === '/inventory'`.
   - Update affected assertions in `src/test/routingGuards.test.tsx` and `src/test/appRouter.test.tsx` to match the new Cloud `/` behavior.

</details>

**دليل الإتمام** — اختبر الحالات الخمس والروابط المباشرة وفتح نافذة الانضمام وإغلاقها بـ Escape، والتبديل للتفعيل والرجوع للدخول، وراقب عدد الطلبات. حدّث `routingGuards.test.tsx` و`appRouter.test.tsx` وأضف تغطية الصفحة العامة حيث تناسب بنية الاختبارات.

**قبل إغلاق Wave 10**

- [x] سجّل نتيجة `LandingPage.test.tsx` و`routingGuards.test.tsx` و`appRouter.test.tsx`، وعدد طلبات الزائر العام، ونتيجة الدخول عبر رابط محمي.
- [x] تحقّق من أن صفحة الفرع المتعذر الوصول إليه تحتفظ بخيارات التعافي الخاصة بـ Wave 1. تأكد من عمل `AppErrorBoundary` و`errorElement` مع مسار الجذر العام والمحمِي، ومن عدم ظهور صفحة التسويق لجهاز الفرع.
- [x] شغّل `npm run build` و`npm run lint` و`npm run test`. سجّل نتائج الثلاثة وأي اختبار تعذّر تشغيله في سجل التسليم.

---

## التحقق النهائي بعد الموجات العشر

**اختبارات إضافية للمشروع** — تتبّع النتائج هنا بصورة مستقلة عن متطلبات §13. لا تؤجّل فحص أي موجة إلى النهاية.

**ابدأ من** اختبارات Vitest وملفات `tests/e2e/` الحالية، ثم وثائق الفرونت.

- [ ] أعد تشغيل فحوص كل موجة، ثم `npx tsc -p tsconfig.e2e.json --noEmit` و`npm run test:e2e` في بيئة اختبار معزولة. افصل نتيجة MSW عن الاختبار مع Backend حقيقي. راجع خصوصًا `stage2-branch-local` و`stage2-checkout-recovery` و`stage2-returns` و`stage2-rbac-runtime` و`stage2-final-integration` و`layout-a11y`.
- [ ] غطِّ Cloud وBranchLocal مع Admin وPharmacist وCashier ونطاقات الفروع المسموحة، وحالات الفرع المفعّل وغير المفعّل وغير المتاح. اختبر الانتقال بين العقدتين دون تسرب بيانات أو صلاحيات، وعودة الاتصال بعد العمل المحلي.
- [ ] راجع التكامل على بيانات اختبار قابلة للاستبدال عند توفر الباك إند. تأكد من تحميل تاريخ جهاز جديد وحماية البيانات المعلقة في إعادة الـ Bootstrap، ومن إمكانية بيع ومرتجع ومزامنة وتسوية دون تكرار. إن لم تتوفر البيئة، سجّل السيناريوهات غير المتحقق منها.
- [ ] أعد اختبار مصفوفة 4.3 على نسخة الدمج النهائية، وسجّل الـ Commit والمرحلة والـ Runtime المتاحة. راجع 1.4 و3.1 مع عمليات المشتريات المعلقة، و2.2 لحركات الاستلام والإرجاع، و6.2 و8.4 لتعارضات المنتج والوحدة، و7.1 للصلاحيات. ميّز نجاح المحاكاة عن الاختبارات الحية التي تنتظر الدمج.
- [ ] راجع `STRUCTURE.md` و`DESIGN.md` مقابل ما نُفذ فعليًا، وحدّث `MEMORY.md` و`PROGRESS-OMAR.md` بالنتائج الحقيقية والـ Commit المتحقق منه. لا تنقل أرقام اختبارات سابقة بوصفها نتائج حالية. راجع الملفات الجديدة غير المتتبعة مع التغييرات المتتبعة.

<details>
<summary>تفاصيل الاختبارات المشتركة — راجع نتيجة كل اختبار في موجته (§12.11)</summary>

- `AppShell.test.tsx`: verify sidebar collapse/expand toggle (`localStorage` persistence), `BranchContextControl` visible only on `/`, and `Change password` hidden on `BranchLocal`.
- `InventoryPage.test.tsx` & `BalancesAndLocations.test.tsx`: verify `Stock Adjustments & Opening Balance` tab is hidden on `Cloud` (4 tabs) and visible on `BranchLocal` (5 tabs), structured 3-KPI expanded `Branch totals` strip renders cleanly, and `v{row_version}` is removed from visible batch text.
- `Toggle.test.tsx`: verify `hideLabel` keeps the `sr-only` accessible name (`getByRole('switch', { name })`). Add `Input.test.tsx` (none currently exists) to verify `clearable` clears and refocuses the input, and password visibility toggles.
- `CategoryAndProductList.test.tsx`: verify parent category chevron collapses/expands children, `"Collapse all"` / `"Expand all"` works, and auto-expand reveals selected child.
- `SalesOrdersPage.test.tsx`: verify `CancelOrderModal` curated reason dropdown (`""` omits reason, preset sends exact string, `"OTHER"` requires & sends custom reason).
- `SalesInvoicesPage.test.tsx` & `DashboardPage.test.tsx`: verify `max={today}` on historical date inputs (`From <= To <= today`) and grouped currency formatting (`EGP 16,154.06`).

</details>

### مسار اختياري — تحسينات المزامنة بعد استقرار الأساس

**مرجع التسليم** — 7.4. لا يتوقف إغلاق إصلاحات التوافق على هذين الاقتراحين.

- [ ] **هوية الفرع عند Login** — بعد Wave 1 استخدم بيانات `localNodeKeys.status` الموجودة لعرض كود الفرع واسمه على BranchLocal، مع إبراز `Activate branch device` عندما تكون الحالة غير مفعّلة، دون طلب مكرر أو ظهور البيانات على Cloud. حافظ على تحويل الجهاز غير المفعّل لصفحة التفعيل.
- [ ] **إعادة محاولة التعارض** — بعد Wave 3 أعد استخدام `canRetrySync` مع Cloud وAdmin و`ALL` و`sync:retry` ونطاق الفرع. عند توفر `operationId` مؤكد، استخدم `POST /api/v1/sync/operations/{operationId}/retry` مع سبب من 3 إلى 500 حرف. لا تفترض وجود Endpoint لسرد التعارضات. سجّل الحاجة لمصدر موثوق للمعرّفات قبل تقديم شاشة قائمة كاملة.

<details>
<summary>تفاصيل الاقتراحين الاختياريين (§7.4)</summary>

1. **Bound Branch Indicator on `BranchLocal` Login Card (`src/features/auth/pages/LoginPage.tsx`):** When `activeNode === 'branchLocal'`, query anonymous `GET /api/v1/local-node/status` and display a subtle status pill on the Sign-in card (e.g., `Terminal: MED-DT — MedCare Downtown`) so staff immediately know which branch they are signing into (and if `is_enrolled === false`, highlight **"Activate branch device"** as the primary action).
2. **Cloud Sync Conflict Admin Screen (Stage 2 Backend Already Live):** `NodeRuntimeControl.tsx` currently displays a toast telling Admins to _"resolve head-of-line operation from Cloud Sync Admin"_, and the backend already exposes `POST /api/v1/sync/operations/{operationId}/retry` (`SyncAdminOnly`: `Admin` + `sync:retry`, `reason` body). Adding a lightweight Sync Conflict Retry panel on `Cloud` for Org Admins closes the end-to-end conflict recovery loop.

</details>

**دليل الإتمام عند التنفيذ** — تحقق من إخفاء الإجراءات عن غير المخوّلين، وعدم تقديم رابط لشاشة غير متاحة، وصحة السبب والمعرّف والنتيجة عند النجاح أو استمرار التعارض.

<a id="coverage"></a>

## جدول مطابقة ملف التسليم

يُقرأ كل صف باعتباره إحالة لموضع التنفيذ، وليس مهمة إضافية. صفوف الملخص تشمل الموجات التي تتقاسم نفس البند. ترقيم السطور يخص [نسخة ملف 15 التي روجعت](./15_FRONTEND_INTEGRATION_HANDOFF_STAGE2_FINAL.md).

| المجموعة في §13 | سطر ملف 15 | المطلب | الموجة الحالية |
| --- | --- | --- | --- |
| 1 | 1292 | التوليد والحقول العشرة | [1](#wave-1) |
| 1 | 1293 | صلاحيات المسح وبدء التشغيل والمهل | [1](#wave-1) |
| 1 | 1294 | إزالة زر التفعيل العام وعلم البناء | [1](#wave-1) |
| 1 | 1295 | إعدادات الجهاز والتأكيد والتعارض وتنظيف الجلسة | [1](#wave-1) |
| 1 | 1296 | منع انتهاء الجلسة الوهمي ومهل الطلبات | [1](#wave-1)، [6](#wave-6) |
| 1 | 1297 | انتظار حالة الجهاز والتعافي من فشل الاتصال | [1](#wave-1) |
| 1 | 1298 | صحة العمليات والكاش والمجالات | [2](#wave-2)، [3](#wave-3)، [4](#wave-4) |
| 1 | 1299 | دعم المرحلة الثالثة ورقمها في الشريط | [4](#wave-4)، [7](#wave-7) |
| 1 | 1300 | تحديث Dashboard بعد المسودات والكاش بعد المزامنة | [2](#wave-2)، [3](#wave-3) |
| 1 | 1301 | ثبات مفتاح تسوية المرتجع | [2](#wave-2) |
| 1 | 1302 | العكس اليدوي في النموذج ونافذة السجل | [2](#wave-2) |
| 1 | 1303 | إلغاء حد 200 من المؤشرات وطلبات تفاصيل المنتجات الجماعية | [3](#wave-3) |
| 1 | 1304 | GS1 والصلاحية والبحث ونافذة المرتجع والفرع الأساسي وأسماء الفروع | [4](#wave-4)، [7](#wave-7) |
| 2 | 1308 | توجيه الجذر والصفحة العامة ورابط العودة | [10](#wave-10) |
| 2 | 1309 | حالات الدخول والاختبارات وطلبات الشبكة | [10](#wave-10) |
| 3 | 1313 | الخط والأيقونة والعناوين واستعادة الشاشة بعد الخطأ | [5](#wave-5)، [6](#wave-6) |
| 3 | 1314 | Sonner وتنسيق الأخطاء والتغطية الاختبارية | [6](#wave-6) |
| 3 | 1315 | مكوّنات الواجهة والتنقل | [5](#wave-5)، [7](#wave-7)، [9](#wave-9) |
| 3 | 1316 | تحديد النص والمؤشر وأحجام الخط والزوايا | [5](#wave-5) |
| 3 | 1317 | الأزرار والنوافذ والإدخال والتبديل والجدول والتنقل بين الصفحات | [5](#wave-5)، [9](#wave-9) |
| 3 | 1318 | الهوية والتنقل والصلاحيات والاتصال والتواريخ والطباعة | [4](#wave-4)، [5](#wave-5)، [7](#wave-7)، [9](#wave-9)، [10](#wave-10) |
| 4 | 1322 | شجرة الفئات ورابط المنتج | [8](#wave-8) |
| 4 | 1323 | ملخص الرصيد والتشغيلات | [8](#wave-8) |
| 4 | 1324 | أرقام المؤشرات في الشاشات الأربع | [5](#wave-5)، [8](#wave-8) |
| 4 | 1325 | سبب الإلغاء والدفع السريع والتركيز | [9](#wave-9) |
| 4 | 1326 | المعرّفات والنصوص والفلاتر والنسخ والعملة | [5](#wave-5)، [8](#wave-8)، [9](#wave-9) |

**البنود خارج الملخص** — أمثلة الردود موجودة في 1.1. قوائم التأكد في §8 ونهاية §9 و§10 تتبع الموجات 1–4. خريطة الملفات في §12.11 موزّعة على المهام ومراجعة الاختبارات المشتركة أعلاه. اقتراحا §7.4 موجودان في المسار الاختياري. أي اعتماد على فريق آخر يُسجّل في الموجة المعنية ولا يُخفى عند الإغلاق.

## ملاحظات لفريق الباك إند والكونتراكت

| المسألة | المطلوب من الفريق المعني | أثرها على التنفيذ |
| --- | --- | --- |
| توثيق Reset وBootstrap | تصحيح [FRONTEND.md](../../contracts/FRONTEND.md) خصوصًا 8.1 و8.6 و8.8، و[README للعقود](../../contracts/README.md) و[README للباك إند](../erp-backend/contracts/README.md) وأوصاف Bootstrap داخل YAML | Wave 1 تعتمد على حقول الرد الجديدة وAdmin للـ Reset رغم بقاء وصف قديم |
| تعريف الوصول العام | مراجعة إضافة `security: []` صراحة على `status` و`activate` بما يوافق `AllowAnonymous`، مع بقاء Reset محميًا | منع التباس أدوات توليد العملاء |
| مدة العمليات وحالة الجهاز | تحديد سقف إجمالي أو طريقة متابعة للعمليات الطويلة، وتوضيح استرداد الحالة بعد انقطاع التفعيل | تجنب إعادة استخدام توكن تفعيل مستهلك أو تكرار المسح |
| تفاصيل التعارض | تأكيد إمكان إتاحة عدد معلّق رقمي في خطأ Reset ومصدر معرّفات عمليات Sync المتعارضة | استخدم تفاصيل الخطأ النصية و`status` حاليًا، واترك قائمة التعارضات معلّقة حتى يتوفر مصدرها |
| مؤشرات المخزون | الاتفاق على تعريف كل مؤشر ونطاق الفرع والتجميع عند الحاجة | لا تبدّل معنى الأرقام لتقليل الطلبات |
| ثبات قواعد المستخدم والباركود | تأكيد فرض الفرع الأساسي في PATCH وتوحيد صيغ GS1 المقبولة | احتفظ بحماية الواجهة واختبر التوافق مع الخادم |
| تفعيل Stage 3 | راجع بعد الدمج تطابق YAML مع عقد الباك إند ورد القدرات وصلاحيات الجلسة، ودعم Cloud للعمليات الثلاث من 3.1 | سجّل الفروق المتبقية وتاريخ التحقق. لا تفترض أن اكتمال المزامنة أو نشر الـ107 عمليات شرط لتنفيذ إصلاحات Stage 2. |

## سجل التسليم

### مراجعة Wave 1 · تفعيل أجهزة الفروع وإلغاء الربط · 13 ديسمبر 2026

**القرار · APPROVED WITH LIMITATIONS لنطاق الفرونت.** لا يشمل اعتماد النشر على جهاز فرع حقيقي. يغطي الجدول 25 بندًا صريحًا في الموجة، بما فيها البنود الفرعية والأمثلة المطوية وشروط الإغلاق. حسبنا كل مربع مرة واحدة، وضممنا شروط الأخطاء والتفاصيل المطوية للبند المسؤول عنها.

قبل المراجعة، 11 بندًا مكتملًا منها 3 موجودة ومتحقق منها، و11 جزئية، و2 منفذة خطأ، وبند خارجي محجوب. بعد المراجعة وإزالة الفلاج من Compose بموافقة عمر، 24 بندًا مكتملًا وواحد جزئي لحدود الخادم. لا توجد ميزة كاملة مفقودة. عولجت 12 فجوة وظيفية أو اختبارية ضمن الفرونت. التحقق الحي منفصل عن عدّ البنود.

<details>
<summary>مطابقة المتطلبات قبل المراجعة وبعدها وأدلة الاختبار</summary>

| المتطلب | قبل | الملاحظة | الإجراء | بعد | الدليل |
| --- | --- | --- | --- | --- | --- |
| 1.1 أ · توليد الأنواع من YAML | Already Implemented and Verified | لا فرق يدوي مطلوب | إعادة مقارنة الناتج المنسق | Already Implemented and Verified | codegen:paths وapi-paths.ts |
| 1.1 ب · 7 عدادات أصلية و8 جديدة وحقلا المسح | Partially Implemented | الأعداد الأكبر من int32 مقبولة | تطبيق حد 2147483647 مع الصفر والسالب والكسور والنوع والمفقود | Fully Implemented | requireNonNegativeInteger وlocalNodeNormalizers.test |
| 1.1 ج · وصف التفعيل وانتظار اللقطة | Incorrectly Implemented | إشعار نجاح المزامنة حتى عند bootstrap_applied=false وإمكان تغيير العقدة أثناء الانتظار | رسالة شرطية وقفل التبديل والإرسال المكرر وإزالة النسخة المحلية للرد | Fully Implemented | ActivateLocalNodeForm وActivateBranchPage.test |
| 1.1 د · عرض التاريخ وبدء مرتجع محلي | Fully Implemented | الدليل السابق على MSW فقط | تأكيد أن قراءة المخزون عبر عامل المحاكاة بعد التفعيل ومراجعة المرتجع | Fully Implemented | stage2-branch-local وstage2-returns |
| 1.1 هـ · صحة بيانات اللقطة بلا Bootstrap من المتصفح | Partially Implemented | تاريخ عشوائي أو بدون منطقة زمنية يُقبل | فحص تواريخ التفعيل والحالة، وعرض تحذير بشأن العمليات المعلقة | Fully Implemented | checkedTimestamp واختبار منع bootstrap ورأس التسجيل |
| 1.2 أ · إزالة المسح المباشر من التفعيل والشريط | Fully Implemented | ملف قديم غير مستورد | ترك الملف بقرار عمر وإدراجه في قائمة محلية | Fully Implemented | git grep وActivateBranchPage.test وحزمة الإنتاج |
| 1.2 ب · إزالة الفلاج | Blocked | متبقٍ في Compose خارج الفرونت | أزيل من الصفحة وDockerfile وCompose المحلي بموافقة عمر | Fully Implemented | فحص YAML ومقارنة الخدمات الأربع وتعريف الفرونت الأساسي |
| 1.2 ج · Admin محلي مخوّل وطلب فارغ وBearer | Partially Implemented | لم تكن المؤسسة مطابقة صراحة ولم تُراجع صلاحية المزامنة على الفرع | ربط الأزرار بالمؤسسة والفرع والدور والعقدة | Fully Implemented | NodeRuntimeControl وAppShell.test وlocalNodeHandlers.test |
| 1.2 د · بطاقة الحالة وSync Now | Partially Implemented | إمكان عرض بيانات قديمة عند فتح الإعدادات | طلب حالة حديثة والمشاركة في نفس مفتاح Query ومسار المزامنة | Fully Implemented | verifyOnMount وuseSyncLocalNodeMutation |
| 1.2 هـ · كود التأكيد ورفض التكرار والإغلاق | Partially Implemented | التأكيد غير مرتبط بتغيّر المستخدم والكود ولا توضيح لغيابه | إعادة ضبط النافذة عند تغير الهوية ومنع الزر حتى التحقق وإتاحة إعادة الفحص | Fully Implemented | TerminalSettings وAppShell.test وEscape وShift+Tab |
| 1.2 و · فصل الخطر عن حالة الجهاز والدخول | Fully Implemented | لا نقص وظيفي | فحص بصري ومسار الدخول وتوجيه المسؤول | Fully Implemented | ActivateLocalNodeEnrolledCard وTerminalSettings |
| 1.2 ز · 401 وعزل الجلسة والكاش | Incorrectly Implemented | تجديد مشترك بين العقدتين وإمكان إحياء جلسة مُسحت | تجديد لكل عقدة وجيل جلسة، منع إعادة الطلب بعد التبديل، اختبار POS وكاش التطبيق | Fully Implemented | client وtokenStorage وapiClientRefresh.test وuseLocalNode.test |
| 1.2 ح · رسالة واحدة قبل الانتقال حسب نتيجة المسح | Partially Implemented | رسالة الربط الثابت قد تكرر ENROLLED_BRANCH_ID | احترام رسالة الخادم وإضافة التوضيح عند غيابه فقط والعدد عند وجوده | Fully Implemented | resetSummary وAppShell.test |
| 1.3 أ · Boot Guard وRetry وCloud وغياب حلقة التوجيه | Partially Implemented | قبول runtime غير محلي من status وإمكان توقف طلب محلي مع انقطاع الإنترنت | رفض Cloud على المسار المحلي، واستمرار طلبات الجهاز دون إنترنت | Fully Implemented | LocalNodeBootGuard وappRouter.test وlocalNodeNormalizers.test |
| 1.3 ب · حدود الانتظار والمصالحة | Partially Implemented | لم يحدد الخادم سقفًا كليًا | اختبار مهلة المسح وطلب حالة جديد بلا إعادة تلقائية. توثيق الحاجة لحد أو متابعة | Partially Implemented | localNodeApi وuseLocalNode.test وLocalNodeActivationService |
| 1.3 ج · بدائل MSW للتعارض والربط الثابت | Fully Implemented | لا نقص في حالات المسح الأساسية | تدقيق صلاحيات المؤسسة والمزامنة في المحاكاة | Fully Implemented | localNodeHandlers وlocalNodeHandlers.test |
| 1.3 د · 401 و403 و404 وإخفاء الأزرار | Partially Implemented | تغطية الخادم الوهمي أقوى من تغطية رسائل الشاشة | اختبارات واجهة للأكواد ودور بلا فرع، وفحص وجود المدخل في الإنتاج | Fully Implemented | AppShell.test وlocalNodeHandlers.test وdist |
| 1.3 هـ · 409 ثم 200 والعداد الصفري والربط الثابت | Partially Implemented | رد 200 دون تأكيد المسح لم يُختبر | منع إعلان النجاح عند local_data_cleared=false والتحقق من بقاء الجلسة | Fully Implemented | AppShell.test وuseResetLocalNodeMutation |
| 1.4 أ · قبول صلاحيات المشتريات الثلاث ورفض المجهولة | Already Implemented and Verified | لا نقص | الحفاظ على common.ts وnormalizers.ts | Already Implemented and Verified | normalizers.test وcontract-fixtures.test |
| 1.4 ب · مصدر واحد لصلاحيات الأدوار | Already Implemented and Verified | لا نقص | الحفاظ على getExpectedRolePermissions | Already Implemented and Verified | salesSeed.ts وpermissions.test |
| 1.4 ج · دخول واستعادة وتجديد Stage 2 مع الصلاحيات وبدونها | Fully Implemented | اختبار التدوير قائم على حساب المسؤول | إعادة التحقق من تبدّل scopes الفعلية وأدوار الجهاز | Fully Implemented | authStore.test وAppShell.test |
| 1.4 د · تفعيل دون حقول مشتريات إضافية | Fully Implemented | لا نقص | فحص الردين وعدم إضافة DTO مشتريات | Fully Implemented | ActivateLocalNodeResponse وlocalNodeHandlers.test |
| 1.4 هـ · طابور مختلط ومنع ظهور الفرع السابق | Partially Implemented | الاختبار لم يزرع بيانات من الفرع السابق في كاش التطبيق الحقيقي | زرع سجل ومحاولة POS، وفحص حذفهما بعد النجاح وبقاء البيانات عند فشل الشبكة | Fully Implemented | useLocalNode.test وAppShell.test. العداد مجمّع فقط |
| إغلاق أ · الحقول العشرة وحالات التفريغ والتنقل | Fully Implemented | الدليل السابق محلي | إعادة فحص الانتقال بلا وميض دخول ومنع الطلب المتكرر | Fully Implemented | stage2-branch-local وAppShell.test |
| إغلاق ب · البناء والفحوص وسجل التسليم | Fully Implemented | نتائج التشغيل السابق غير كافية بعد التعديل | إعادة الفحوص وتسجيل أرقام هذه المراجعة | Fully Implemented | نتائج التحقق أدناه |

</details>

<details>
<summary>مراجعة الملفات وتحديد نطاق التغيير</summary>

المرجع المحلي `5bf7d70` أضاف وثيقتي 15 و16 فقط مقارنة بـ `1db9d72`. عند بدء المراجعة كان الفرق 26 ملفًا متتبعًا وملفين جديدين. في النهاية 28 ملفًا متتبعًا وملفان جديدان وملف محلي متجاهل. لا حذف ولا تغييرات مرحّلة. كل المسارات أدناه نسبية إلى `apps/erp-frontend`.

| الملف | قبل المراجعة | النتيجة | الإجراء الإضافي |
| --- | --- | --- | --- |
| `.gitignore` | لا تعديل في بداية المراجعة | طلب عمر إبقاء قائمة محلية | استثناء /UNUSED-COMPONENTS.md فقط |
| `16_FRONTEND_STAGE2_EXECUTION_WAVES.md` | قائمة الإنجاز وتسليم أولي | الأرقام القديمة لا تغطي الإصلاحات الجديدة | سجل المراجعة وجدولا المطابقة والملفات |
| `Dockerfile` | إزالة ARG وENV للزر القديم | صحيح | أزيل الإعداد المقابل من Compose المحلي لاحقًا |
| `src/App.tsx` | toastId ثابت لانتهاء الجلسة | مناسب لـ React Toastify | اختبارات التزامن والجلسة، دون إدخال Sonner |
| `src/components/ui/Modal.tsx` | منع الإغلاق أثناء الطلب ومعالجة Escape والتركيز | راجعنا مستهلكي Modal في الفروع والموظفين والمخزون والمنتجات والمبيعات والمستخدمين | اختبار لوحة المفاتيح في Chromium |
| `src/features/branches/components/ActivateLocalNodeEnrolledCard.tsx` | إرشاد المسؤول بعد رابط الدخول | مسار عام بلا مسح | لا تغيير |
| `src/features/branches/components/ActivateLocalNodeForm.tsx` | تحديث نص الانتظار | التأكيد لم يفرق بين تطبيق اللقطة وعدمه | تحديث الوصف وإشعار شرطي وقفل متزامن للإرسال ومعالجة submit داخل الحدث |
| `src/features/branches/components/ActivateLocalNodeSuccessCard.tsx` | ثمانية عدادات وتحذير اللقطة | عنوان يوحي بتطبيق كل الصفوف | عنوان محايد وتحذير عند عدم التطبيق |
| `src/features/branches/pages/ActivateBranchPage.tsx` | إزالة المسح والفلاج | نسخة ثانية من بيانات التفعيل وإمكان التبديل أثناء الطلب | قراءة نتيجة mutation بشرط تطابق الفرع والمؤسسة، وتعطيل التبديل |
| `src/features/branches/pages/ActivateBranchPage.test.tsx` | منع المسح والتحقق من العدادات حسب أسمائها | نقص اختبار الانتظار | محاولة إرسال مزدوج وتغيير العقدة أثناء الرد المعلّق |
| `src/layouts/AppShell.test.tsx` | سيناريوهات صلاحيات وتعارض ومسح وشبكة | نقص في حالات 403 و404 والبيانات الناقصة | تحقق من الرسائل والكود الغائب واستمرار الجلسة ونتيجة غير مؤكدة |
| `src/layouts/NodeRuntimeControl.tsx` | استبدال المسح بإعدادات | صلاحية المزامنة وهوية التأكيد بحاجة لتدقيق | توحيد عزل المؤسسة والفرع، إعادة تحديد الهوية ومنع التبديل أثناء المزامنة |
| `src/layouts/TerminalSettings.tsx` | جديد، نافذة التأكيد وبطاقة الحالة | إمكان تأكيد بيانات مخزنة | اشتراط قراءة حديثة، إتاحة إعادة الفحص، وضوح التحذير والتفاف النصوص |
| `src/layouts/terminalMessages.ts` | جديد، تنسيق نتائج المسح والأخطاء | احتمال تكرار تفسير الربط الثابت | احترام نص الخادم وتجميع رسائل المزامنة |
| `src/lib/api/client.ts` | منع إشعار الانتهاء بلا جلسة | تجديد واحد مشترك وإمكان إعادة طلب على عقدة أخرى | مطابقة العقدة وجيل الجلسة وعزل التجديد ومنع إعادة الطلب المتأخر |
| `src/lib/api/localNodeApi.ts` | مهل مستقلة للعمليات الثلاث | مهل تشغيلية ولا يوجد حد كلي موثق | لا تغيير، متابعة مع الباك إند |
| `src/lib/api/localNodeNormalizers.ts` | فحص الحقول العشرة | غياب حد int32 وفحص التاريخ ونمط الجهاز | حد أعلى وتواريخ بمنطقة زمنية ورفض Cloud |
| `src/lib/api/localNodeNormalizers.test.ts` | فحص العداد ونوع الحقول | حالات حدودية ناقصة | اختبار الحد الأعلى والتجاوُز والتواريخ والنمط |
| `src/lib/api/useLocalNode.test.tsx` | عزل الرموز وحالة الكاش والمهلة | كاش الاختبار مختلف عن الذي ينظفه resetSession | استخدام عميل التطبيق في اختبار التنظيف وزرع محاولة POS وبيانات سابقة |
| `src/lib/api/useLocalNode.ts` | تنظيف الجلسة وتغذية الحالة وفحصها بعد الفشل | تنظيف مكرر وتوقف محتمل دون إنترنت | فحص عند فتح الإعدادات وتشغيل محلي وتحديد retry وتنظيف العقدة المقصودة |
| `src/lib/auth/tokenStorage.ts` | بدون تغيير سابق | لا يمكن تمييز جلسة مُسحت قبل وصول رد التجديد | عداد في الذاكرة لكل عقدة دون تخزين إضافي للرموز |
| `src/mocks/localNodeHandlers.test.ts` | اختبارات الحالات وإصلاح أسماء الحسابات | تستخدم حسابات معروفة | إعادة تشغيلها |
| `src/mocks/localNodeHandlers.ts` | بيانات التفعيل ومسار Admin والتعارض والربط الثابت | مطابقة المؤسسة والفرع غير مكتملة | مواءمة صلاحيات المزامنة والمسح |
| `src/routes/LocalNodeBootGuard.tsx` | انتظار الحالة وشاشة التعافي والتحويل | تم التحقق من بدء التشغيل وفصل Cloud | تحقق إضافي في طبقة استقبال البيانات |
| `src/test/apiClientRefresh.test.ts` | فصل الضيف عن صاحب رمز الوصول | نقص تزامن الإلغاء والتبديل | اختبارات 401 متأخر وتجديد بعد المسح وإنهاء متزامن |
| `src/test/appRouter.test.tsx` | انتظار الحالة واختبار مساري التعافي | التوقعات السابقة للصلاحيات محفوظة | إعادة تشغيلها |
| `src/test/authStore.test.ts` | استعادة وتدوير الصلاحيات القديمة والموسعة | يغطي تبدل صلاحيات المسؤول | إعادة التشغيل مع اختبارات الأدوار |
| `src/types/generated/api-paths.ts` | ناتج مولد تلقائيًا | تطابق الناتج مع إعادة التوليد في الذاكرة | لا تعديل يدوي |
| `tests/e2e/helpers/authContext.ts` | قبول صلاحيات مشتريات معروفة | يحتفظ بفلتر المجهول | إعادة تشغيل اختبارات المتصفح |
| `tests/e2e/stage2-branch-local.spec.ts` | اختبار صلاحيات ودورة ربط على MSW | التركيز ومصدر استجابة المخزون غير مثبتين | فحص Shift+Tab وEscape وعودة التركيز ومصدر الاستجابة |
| `UNUSED-COMPONENTS.md` | ملف محلي جديد متجاهل | قرار الحذف متروك لعمر | إدراج ActivateLocalNodeDevResetBar.tsx فقط |

</details>

**الأولويات**

- Critical — لم يظهر خلل بهذه الدرجة في الفحوص المنفذة.
- High — 4 بنود تخص عزل الجلسات، واشتراط صلاحية المؤسسة والفرع، وتحديث حالة الجهاز قبل التأكيد، وربط التأكيد بالهوية. تقلل الإصلاحات احتمال تكرار طلب في سياق مختلف، أو استخدام كود قديم. الباك إند يظل صاحب قرار التفويض.
- Medium — 7 بنود تخص حدود العدادات، وحالة التفعيل، والتواريخ، وإتاحة الخدمة المحلية، ورسائل الرفض، ونجاح HTTP دون تأكيد المسح، ودليل تنظيف الكاش ومحاولات البيع.
- Low — إزالة تكرار شرح الربط الثابت في إشعار النجاح. ملف الزر القديم باقٍ للمراجعة اليدوية بقرار عمر.

**حدود الإثبات**

- تطابقت الطرق وحالات HTTP للمسارات الأربعة و5 مخططات بيانات للجهاز بين YAML وJSON المحلي. أعيد التوليد في الذاكرة للمقارنة بعد التنسيق باستثناء ترويسة CLI. حقول الرد ليست مدرجة في required في OpenAPI، لكنها جزء من DTO الفعلي وتتطلب الموجة رفض غيابها. راجع `contracts/openapi.erp.yaml` عند الأسطر 7184 و11766 و11837 و`LocalNodeDtos.cs`.
- وثيقة `contracts/FRONTEND.md` عند 240 و289 تصف المسح كعملية عامة للتطوير. التنفيذ الفعلي في `LocalNodeController.cs` عند 91 والعقد المحدث يقصرانه على المسؤول. لم تُعدّل الوثيقة ولا العقود.
- الباك إند المحلي يعلن Stage 2 في `CanonicalCapabilitiesService.cs` عند 17. رُفض الاتصال المحلي على 5001 و5002. لم يُختبر مسح فعلي أو تفريغ قاعدة بيانات أو إعادة تنزيل التاريخ من Cloud. تستخدم اختبارات المتصفح فواتير مزروعة في MSW، وعدّاد الطابور مجمع بلا أنواع عمليات في استجابة status. لم تُنشأ واجهات مشتريات.
- أُزيل إعداد الفرونت الوحيد من `infrastructure/docker-compose.local.yml` بموافقة عمر بعد المراجعة. بقي تعريف الخدمة في الملف الأساسي، وتطابقت إعدادات باقي الخدمات. لم يُشغّل Docker. يحتاج الخادم لحد زمني شامل أو متابعة حالة عملية طويلة. لا تعطي مهلة HTTP ضمانًا لوقت اكتمال العمل.

**التحقق النهائي**

| الفحص | النتيجة | الدليل |
| --- | --- | --- |
| Build | نجح | tsc -b وVite. حجم ملف JS الرئيسي 1307.53 kB قبل الضغط. تحذير 500 kB لا يمنع البناء. ظهر مدخل الإعدادات وغاب الزر القديم والفلاج في الحزمة. |
| Lint | نجح | عولج اعتراض react-hooks/refs بنقل handleSubmit لحدث الإرسال. لم تعطل أي قاعدة. |
| Vitest | 868/868 | 86 ملفًا، تشمل اختبارات الوحدة والتكامل. قبلها 207/207 مستهدفة في 14 ملفًا. الأعداد متداخلة. لا قياس جديد لنسبة تغطية الأسطر. |
| التكامل الحي | غير متاح | لا يوجد خادم مستجيب. لم نجر مسح جهاز فعلي. |
| E2E | 15/15 | Chromium وMSW، ملفات stage2-branch-local وstage2-returns وstage2-rbac-runtime وlayout-a11y وauth-session. نجح فحص TypeScript لاختبارات E2E. |
| الفحص البصري | نجح ضمن النطاق | شريط بارتفاع 66 بكسل عند عرض 1180 مع التفاف بعض التسميات. لم يحدث تجاوز أفقي داخل نافذة التأكيد عند عرض 390. عاد التركيز بعد Escape. حد عرض التطبيق نفسه 1180. |
| المعمارية | اجتاز الفحص ضمن النطاق | TanStack Query لبيانات الخادم، reuse لـ authStore وPOS والـ Modal. ملفات واجهة الإنتاج المعدلة 149 سطرًا كحد أقصى. لم يُضف اعتماد جديد. |
| Git | نظيف من أخطاء diff --check | Prettier نجح للملفات البرمجية الـ27، لا تعديلات جانبية في العقود أو الباك إند أو البنية التحتية. تحذيرات Git محلية بشأن LF وCRLF. |

### تسليم Wave 1 الأولي — 13 ديسمبر 2026

- الفرع `stage3/omar_mashhour` عند `5bf7d70`. الفرق عن `1db9d72` قبل تغييرات التنفيذ اقتصر على وثيقتي 15 و16. لم نغيّر العقود أو الباك إند أو إعدادات البنية التحتية.
- أعدنا استخدام `apiClient` و`useLocalNode` و`resetSession` و`Modal` ومفاتيح الكاش. تغيّرت صفحة التفعيل وبطاقاتها، شريط الجهاز وحارس بدء التشغيل، معالجة انتهاء الجلسة، محوّلات الردود، MSW والاختبارات. أضفنا `TerminalSettings.tsx` لعزل تأكيد المسح و`terminalMessages.ts` لتمييز نتائج العملية. تولّد `api-paths.ts` من YAML. بقيت مصفوفة الصلاحيات و`common.ts` كما هي.
- تحقّقنا من الحقول العشرة ومن منع المسح العام، وصلاحيات المستخدم والفرع، والطلب الفارغ المصرح به، ومنع التكرار. في `409` تبقى الجلسة والنافذة والبيانات. بعد انقطاع الرد نعيد فحص الحالة دون إعادة المسح. مع `200` نُنهي الجلسة المحلية وننتقل للتفعيل مع رسالة مختلفة للربط الثابت. اختبرنا عداد العمليات المعلّقة المجمع دون افتراض وجود واجهات مشتريات.
- نجح البناء وLint وفحص TypeScript للمتصفح وPrettier للملفات المتأثرة. نجحت اختبارات Vitest كاملة بالمهل الأصلية بعد تصحيح مستخدم الصيدلي وإعادة التشغيل منفردًا. نجح اختبارا Chromium في `stage2-branch-local.spec.ts` مع MSW، بما فيهما التفعيل وقراءة المخزون وبدء مرتجع تاريخي. فحصنا وجود الإعدادات المحمية وغياب زر المسح العام في حزمة الإنتاج. ظهر تحذير حجم الحزمة.
- كان بند Compose معلقًا وقت التسليم الأولي، ثم أُنجز بموافقة عمر. لم ترد خدمتا Cloud وBranchLocal على فحص capabilities محليًا. يظل اختبار التكامل الحي وحذف بيانات المشتريات في بيئة معزولة معلّقين. لم يُجرَ مسح حقيقي.
- مهل الانتظار التشغيلية للواجهة 180 ثانية للتفعيل و90 للمزامنة و930 للمسح، بناءً على مهلة 30 ثانية لطلب Cloud وحتى 10 دورات للتفريغ. نحتاج من الباك إند حدًا كليًا موثقًا أو آلية متابعة للعملية، فهذه القيم لا تضمن اكتمالها.


### مراجعة Wave 2 · رد الأموال وعكس المخزون والمسودات · 13 ديسمبر 2026

**القرار · APPROVED WITH LIMITATIONS لنطاق الفرونت.** راجعنا 10 بنود رئيسية بتفاصيلها المطوية. 5 كانت مكتملة و5 جزئية، وأصلحنا 9 مشكلات في السلوك والتغطية. اكتملت البنود العشرة محليًا. يظل التحقق مع الخادمين الحقيقيين معلّقًا.

قارنّا العمل غير المسجّل بـ `f718d5e`، وهو آخر تسليم لـ Wave 1. كان الفرق قبل المراجعة 22 ملفًا متتبّعًا، بزيادة 786 سطرًا وحذف 187 سطرًا. بعد المراجعة شمل 28 ملفًا متتبّعًا داخل الفرونت بما فيها هذا السجل. لا ملفات جديدة أو محذوفة أو تغييرات staged أو ملفات غير متتبّعة ضمن الفرق. لم نغيّر العقود أو الباك إند أو الملفات المولّدة. بقي العمل داخل Wave 2.

#### مطابقة بنود Wave 2

| المتطلب | قبل | المشكلة | الإصلاح أو ما احتفظنا به | بعد | دليل التحقق |
| --- | --- | --- | --- | --- | --- |
| 2.1 أ · فرع المرتجع والعملية والمعرّف وتوقيع الطلب | جزئي | إمكانية إرسال طلبين أو إرسال طلب بلا حفظ مضمون | منع الكتابة فوق محاولة معلقة والتحقق من حفظها، ومشاركة الطلب وتحديثاته بين الاستدعاءات المتزامنة في النافذة نفسها | مكتمل | `useSalesReturns.test.tsx` طلب واحد مع نفس البيانات ورفض تغيير الملاحظة أو المفتاح. `SettleRefundModal.test.tsx` صفر طلبات عند فشل الحفظ أو تلف السجل |
| 2.1 ب · إعادة نفس المفتاح وحذف المحاولة عند الحسم | جزئي | تغيير الفرع يمحو المحاولة وقد يمر رد 200 بلا إيصال مطابق | احتفاظ مقيّد بتبديل الفرع، وتحقق من حالة المرتجع والإيصال ومعرّفاته ومبلغه وطريقته ومفتاحه قبل المسح | مكتمل | ضياع الرد بعد الصرف و202 وإيصال مفقود أو غير مطابق، ثم مفتاح ثابت وإيصال واحد. شملت الاختبارات 503 و403 و404 وتعارض 409 ورفض 422 وانتهاء الجلسة |
| 2.1 ج · عدد المسودات بعد الإنشاء والإلغاء | مكتمل | دليل الاختبار الأول استخدم مفتاحًا مصطنعًا | أبقينا `invalidateDashboardOverviewQueries` مع القوائم والتفاصيل وإتمام البيع، واختبرنا الصفحة الفعلية | موجود ومختبر | `appRouter.test.tsx` عرضت بطاقة الفرع 1 ثم 2 ثم 1 مع نفس QueryClient. `useSalesOrders.test.tsx` يثبت إبطال الكاش في العمليتين |
| 2.1 د · نطاق المفتاح | مكتمل | لا خلل في قيمة النطاق | ثبّتنا `sales-returns:settle-refund` في موضع واحد للاسترجاع والتنظيف مع `branchId` و`returnId` | موجود ومختبر | `authStore.test.ts` فرع آخر ثم كل الفروع ثم الفرع الأصلي، من دون تسريب أو استبدال المفتاح |
| 2.2 أ · أهلية موحدة للمدخلين | جزئي | الاعتماد على بيانات سابقة أو صلاحية عامة عند تغيّر الفرع | `useReversalEligibility` مع التحقق من الفرع والصلاحية وBranchLocal وPOSTED، وإعادة اشتقاق المرتجع من البيانات الحالية | مكتمل | المستخدم للقراءة فقط لا يرى زر العكس ولا يطلب تاريخه. الفرع خارج النطاق محجوب. تصحيح المبيعات عبر Sales Returns |
| 2.2 ب · التحميل عند الطلب وتعارض 409 | جزئي | تعذّر مغادرة مسار العكس عند فشل السجل، والاختبار الأول لم يحتج صفحة عكس ثانية | العودة للتسوية العادية أو إعادة المحاولة. آخر 50 حركة مع كل صفحات النوع REVERSAL فقط، ومسح الهدف وإبطال القائمتين عند التعارض | مكتمل | صفر طلبات سجل في ADJUSTMENT_IN وADJUSTMENT_OUT. جلب الصفحة الثانية المفلترة، استبعاد الأصل، تعافٍ من 503 و409 INVALID_STATE_TRANSITION |
| 2.2 ج · التوافق مع حركات الشراء | مكتمل | لا خلل | أبقينا PURCHASE_RECEIPT وVENDOR_RETURN_OUT في السجل فقط | موجود ومختبر | `AdjustmentsAndLedger.test.tsx` كلتاهما POSTED لمستخدم يملك الكتابة، بلا زر أو خيار، مع بقاء الحركات اليدوية المؤهلة |
| 2.2 د · قائمة السماح ومراجع العكس | مكتمل | لا خلل | `isManuallyReversibleTxnType` يسمح فقط بـ OPENING_BALANCE وADJUSTMENT_IN وADJUSTMENT_OUT، مع فحص `reverses_inventory_txn_id` | موجود ومختبر | اختبار الأنواع التسعة، بما فيها SALE_ISSUE وSALES_RETURN_IN وSCRAP_OUT وREVERSAL، مع DRAFT وCANCELLED والمعكوس سابقًا من المدخلين |
| دليل الإتمام · الاسترداد والعكس والدفع | جزئي | نقص في فحص التركيز والحالات السلبية والتزامن | أضفنا الاختبارات وفحصنا التركيز في Chromium | مكتمل | ملفات الاختبار الأربعة المطلوبة نجحت. `stage2-returns.spec.ts` يحاكي انقطاع الطلب قبل التنفيذ ثم Reload. اختبار النافذة يحاكي ضياع الرد بعد التنفيذ. `stage2-checkout-recovery.spec.ts` نجح دون تعديل |
| الإغلاق · Build وLint وTest وتسجيل القيود | مكتمل | لا نقص في السجل الأولي | أعدنا التشغيل على النسخة النهائية | موجود ومختبر | النتائج المستقلة أدناه |

#### المشكلات التي أصلحتها المراجعة

- **Critical** — لا توجد مشكلة مؤكدة بهذه الدرجة.
- **High · 5** — ضياع المحاولة بتغيير الفرع، وإمكان إرسال تسوية دون حفظ آمن أو استبدال سجل تالف، وقبول إيصال غير مطابق، وتكرار الطلب وتحديث الكاش عند التزامن، وإمكانية استخدام هدف قديم بعد تغيّر البيانات أو نطاق الفرع. غطّى الإصلاح دورة حياة المحاولة والتحقق من الاستجابة وشرط إتاحة الإجراء.
- **Medium · 4** — احتجاز المستخدم عند تعذّر تحميل سجل العكس، وفقد التركيز بعد الخطأ أو فتح نموذج العكس، واختبار العداد بمفتاح يختلف عن مفتاح الصفحة، وعدم إثبات عبور صفحة التاريخ المفلتر. أضفنا مسار رجوع وأعدنا التركيز، واستبدلنا اختبار العداد باختبار الصفحة، ووضعنا المرجع الحاسم بعد 200 حركة عكس.
- **Low** — لا عيب آخر مؤكد داخل النطاق. تحذير حجم الحزمة قائم من قبل المراجعة.

<details>
<summary>تغييرات الملفات الـ28 وأسبابها</summary>

| الملف بالنسبة إلى مجلد الفرونت | قبل المراجعة | النتيجة | التعديل الإضافي |
| --- | --- | --- | --- |
| `16_FRONTEND_STAGE2_EXECUTION_WAVES.md` | سجل التنفيذ الأولي | احتاج توثيق أدلة المراجعة | نتيجة مستقلة وتحديث صف الموجة |
| `src/features/dashboard/pages/DashboardPage.test.tsx` | ضبط إجمالي المسودات من 3 إلى 2 | مسودة لكل فرع في بيانات الاختبار | دون تغيير |
| `src/features/inventory/components/AdjustmentFormHeader.tsx` | حذف الخيار الاحتياطي للهدف القديم وشرح حد 50 | فقدان التركيز بعد التحميل | تركيز اختيار أصل الحركة |
| `src/features/inventory/components/AdjustmentsAndLedger.test.tsx` | الأنواع والتعارض وعدم جلب السجل | لم يثبت الصفحة الثانية أو تعافي 503 | تغطية 200 حركة إضافية وصفحة ثانية وصلاحية قراءة فقط وفرع غير مسموح والرجوع والتركيز |
| `src/features/inventory/components/LedgerTxnDetailModal.tsx` | توحيد شرط أهلية العكس ورسالة المبيعات وإعادة الفحص | يخفي الإجراء إذا لم تثبت الأهلية | دون تغيير |
| `src/features/inventory/components/StockAdjustmentsTab.tsx` | لم يتغير | التعطل عند فشل التحميل | زر رجوع مشروط مع الحفاظ على إعادة المحاولة |
| `src/features/inventory/hooks/useAdjustmentForm.ts` | استعلام 50 هدفًا عند الطلب ورفض القيم غير المؤهلة وتحديث 409 | يلزم فحص الفرع ومسار رجوع | تقييد القراءة والكتابة بالفرع والعودة إلى ADJUSTMENT_IN |
| `src/features/inventory/hooks/useInventoryQueries.ts` | أهلية موحدة مع فهرس مراجع REVERSAL | يقرأ الصفحات المفلترة ويتوقف عند الخطأ | دون تغيير |
| `src/features/inventory/hooks/useLedgerHistoryState.ts` | لم يتغير | الصلاحية العامة وحدها لا تثبت إتاحة الحركة الحالية | تحقق من الفرع ومن تطابق الحركة المحددة |
| `src/features/sales/api/salesReturnsApi.ts` | اشتراط HTTP 200 | رد ناقص قد يبدو ناجحًا | فحص ربط الإيصال بالمرتجع والفاتورة والفرع والمبلغ والطريقة والمفتاح بعد التطبيع |
| `src/features/sales/components/returns/SalesReturnsHistoryCard.tsx` | تمرير فرع المرتجع | احتمال الاحتفاظ بعنصر سابق | إعادة اشتقاق الهدف من أحدث قائمة وصلاحيات وبيئة التشغيل |
| `src/features/sales/components/returns/SettleRefundModal.test.tsx` | محاكاة المهلة و202 وإعادة فتح النافذة | نقص في الرد الناقص والتخزين | إيصال مفقود وغير مطابق وفشل الحفظ وتلف السجل والتركيز |
| `src/features/sales/components/returns/SettleRefundModal.tsx` | استرجاع الملاحظة وحمايتها وتضمين الفرع | الإغلاق أثناء الإرسال وفقدان التركيز عند الخطأ | حماية الإغلاق وتركيز الملاحظة |
| `src/features/sales/hooks/useSalesOrders.test.tsx` | استعلام اختبار يدوي للعداد | يختلف مفتاحه عن الصفحة | نقل إثبات العرض للراوتر وتأكيد إبطال الكاش للعمليتين |
| `src/features/sales/hooks/useSalesOrders.ts` | إبطال كاش Dashboard مع القوائم | التفاصيل والإتمام محفوظان | دون تغيير |
| `src/features/sales/hooks/useSalesReturns.test.tsx` | عزل المحاولات والمحتوى وحالات الخطأ | نقص في التزامن | إثبات طلب واحد وتحديث واحد للعداد ورفض المحتوى المتعارض |
| `src/features/sales/hooks/useSalesReturns.ts` | مشاركة آلية الحفظ وحسم الرفض | طلبات متزامنة وتحديثات مكررة محتملة | تجميع الاستدعاءات المتطابقة داخل النافذة، وفحص الفرع قبل المسح |
| `src/features/sales/pages/SalesReturnDetailPage.tsx` | ربط النافذة بمعرّف المسار وحالة المرتجع | كان فحص الفرع ناقصًا | تقييد الإجراء بفرع مصرح به |
| `src/features/sales/schemas/settleRefundSchema.ts` | تمرير الفرع واستخدام الرد في رسالة النجاح | خطأ التخزين عام | رسالة محددة عند تعذّر حفظ المحاولة أو قراءة سجلها |
| `src/lib/api/catalogInventoryNormalizers.ts` | قائمة الأنواع اليدوية المشتركة | مطابقة الأنواع التسعة | دون تغيير |
| `src/lib/api/posSessionStorage.ts` | لم يتغير | الكتابة الاحتياطية في الذاكرة لا تصمد بعد التحديث | كتابة وقراءة مؤكدة للتسوية وحماية السجل التالف واستثناء المحاولات عند اختيار الفرع فقط |
| `src/mocks/dashboardHandlers.ts` | استخدام عداد المسودات من بيانات المبيعات | يراعي نطاق الفروع | دون تغيير |
| `src/mocks/inventoryHandlers.ts` | استخدام قائمة السماح المشتركة | رفض غير اليدوي قبل العكس | دون تغيير |
| `src/mocks/salesHandlers.ts` | حساب المسودات الحالية وتصفية الفرع | العدّ يعتمد على حالة DRAFT | دون تغيير |
| `src/stores/authStore.ts` | لم يتغير | تبديل الفرع يمسح محاولة غير محسومة | الاحتفاظ بمحاولات الرد فقط عند الاختيار الصريح للفرع |
| `src/test/appRouter.test.tsx` | لم يتغير | لم يُختبر رقم البطاقة الفعلية | استعمال راوتر التطبيق وعمليتي الإنشاء والإلغاء على نفس الكاش |
| `src/test/authStore.test.ts` | لم يتغير | لم تُختبر العودة إلى الفرع بعد التبديل | التحقق من العزل والاستعادة ثم المسح بإنهاء الجلسة |
| `tests/e2e/stage2-returns.spec.ts` | توسيع سيناريو المرتجع بانقطاع الطلب وإعادة التحميل وEnter | المفتاح نفسه وصف نقدي واحد | دون تغيير |

</details>

#### أدلة التحقق والقيود

| الفحص | النتيجة | الدليل |
| --- | --- | --- |
| Build | ناجح | `npm run build` شغّل TypeScript وVite. حجم ملف JS الرئيسي 1,312.14 kB قبل gzip و391.52 kB بعده، مع تحذير حد 500 kB |
| Lint والتنسيق | ناجح | `npm run lint`، وPrettier لـ27 ملف TypeScript وTSX، و`tsc --noEmit -p tsconfig.e2e.json` |
| Unit وIntegration | ناجح | 188/188 مستهدفًا في 15 ملفًا ثم 884/884 في 86 ملفًا بـ `npm run test`. الأعداد متداخلة. في المجموعة المستهدفة 13 حالة وحدة في ملفّي التخزين والسلة، و175 حالة في 13 ملفًا تستخدم MSW وتشمل اختبارات تكامل الواجهات والـ Hooks والراوتر. لم نقس نسبة تغطية الأسطر لغياب مزود التغطية محليًا |
| E2E | ناجح | 14/14 في Chromium باستخدام MSW و7 ملفات لاختبار المرتجعات واستعادة الدفع وPOS والصلاحيات وقراءة المخزون وكتابته وعزل الفروع |
| الفحص البصري | ناجح في النطاق المفحوص | بطاقة المسودات وتفاصيل الحركة ونموذج العكس ونافذة الخطأ عند 1180×800، وإعادة فتح التسوية عند 1440×900. لا تجاوز أفقي في العناصر الخمسة أو أخطاء صفحة غير معالجة. فحصنا Enter وEscape وعودة التركيز |
| المعمارية والتراجع | ناجح | إعادة استخدام عميل API وTanStack Query وZustand وطبقة التخزين والتطبيع والـ Modal. أقصى طول لملفات TSX المعدلة خارج الاختبارات 150 سطرًا، ومواصفة E2E بطول 149 سطرًا. لا `any` أو تعطيل اختبارات مضاف. راجعنا مستهلكي الإنشاء والإلغاء والسجل والتفاصيل وتبديل الفرع والخروج |
| Git | ناجح | `git diff --check` نظيف. لا تغييرات خارج النطاق، ولا Commit أو Push |

**كيف تحقّقنا من الإصلاحات** — قبل الإصلاح أخفقت ست حالات جديدة في تشغيل محدد، منها حالتان لإيصال غير صالح. بعد الإصلاح نجحت كلها. ورث تشغيل مؤقت لـ Vitest عناوين خادم Playwright فتعثّرت 7 حالات، وظهر 16 خطأ تنسيق في اختبار أثناء تحريره. عزلنا إعدادات التشغيل ونسقنا الملف وأعدنا الفحص. تعثّر فتح المتصفح الأول عند تحميل بيئة التطوير الباردة، ثم نجح الفحص البصري بمهلة تنقل أطول في أداة الفحص المؤقتة فقط. لم نغيّر مهل اختبارات المشروع.

**العقود** — تطابقت 10 تعريفات ذات صلة بين `contracts/openapi.erp.yaml` و`apps/erp-backend/contracts/openapi.v1.json`، وراجعنا طرق ومعاملات وأكواد 7 عمليات. شملت قراءة Dashboard والحركات والطلبات وإنشاء تسوية المخزون والطلب وإلغاء الطلب وتسوية رد الأموال. طلب التسوية نقدي، الملاحظة اختيارية حتى 500 حرف والمفتاح حتى 100 في `Idempotency-Key`. تقتصر الكتابة على BranchLocal وفق الصلاحية والفرع. لم نرَ تعارضًا يمنع عمل الموجة. اختبارات Stage 2 تشمل وجود صلاحيات المشتريات وغيابها. يبقى إعلان Stage 3 نفسه غير مدعوم في مسار القدرات الحالي، وخارج هذه الموجة وفق شرط 4.3.

**الباك إند والتحقق المتبقي** — رفض المنفذان المحليان 5001 و5002 طلب `GET /api/v1/canonical/capabilities`. لم ننفّذ عمليات مالية أو مخزنية حقيقية. راجعنا مسار إعادة النتيجة في `SalesReturnService` وشروط `InventoryAdjustmentService` محليًا. لا يعرض DTO كل روابط المستندات التجارية، لذلك يبقى الخادم المرجع النهائي لصحة الحركة ويعالج الفرونت رفض 409. لم نثبت عيبًا في الخادم. يلزم تكرار سيناريوهات التسوية والعكس والمسودات على خادمَي الاختبار عند توفرهما.

### تسليم Wave 2 الأولي · رد الأموال وعكس المخزون والمسودات · 13 ديسمبر 2026

**القرار · APPROVED WITH LIMITATIONS لنطاق الفرونت.** اكتملت البنود العشرة مع MSW. التحقق على الخادمين الفعليين معلّق. نقطة البدء المحلية `f718d5e`.

- **تسوية المرتجع** — كان حفظ المحاولة متاحًا لإنشاء المرتجع. شاركنا الآلية في `useSalesReturns.ts` باستخدام `posSessionStorage` ونطاق `sales-returns:settle-refund`. تمرّر `SalesReturnsHistoryCard` و`SalesReturnDetailPage` فرع المرتجع عبر `settleRefundSchema.ts`. تستعيد `SettleRefundModal` الملاحظة وتمنع تغييرها أثناء انتظار النتيجة. يفحص `salesReturnsApi.ts` الرد 200 ويفحص الـ Hook هوية المرتجع والفرع وحالة التسوية. تبقى المحاولة عند غموض النتيجة أو تعارض إعادة المحاولة.
- **المسودات** — استُخدم `invalidateDashboardOverviewQueries` بعد الإنشاء والإلغاء في `useSalesOrders.ts` مع الحفاظ على تحديث التفاصيل والقوائم وإتمام البيع. أصبح العدّاد في `dashboardHandlers.ts` يعتمد على طلبات `salesHandlers.ts` ضمن نطاق الفروع المسموح بها. أثبت اختبار الفرع تغيّر العدّاد من 1 إلى 2 ثم 1. تحتوي البيانات الأولية على مسودتين عبر الفرعين.
- **المخزون** — تشترك القائمة والتفاصيل في `isManuallyReversibleTxnType` و`useReversalEligibility` عبر `catalogInventoryNormalizers.ts` و`useInventoryQueries.ts` و`useAdjustmentForm.ts` و`LedgerTxnDetailModal`. طُبّقت القائمة نفسها في `inventoryHandlers.ts`. أُزيل خيار الهدف غير المؤهل من `AdjustmentFormHeader`. عند اختيار العكس نعرض المؤهل من آخر 50 حركة مع دعم اختيار حركة أقدم من التفاصيل. نستعلم عن مراجع العكس بفلتر النوع عبر صفحات الفرع، ونزيل الاختيار ونعيد الاستعلام عند `409 INVALID_STATE_TRANSITION`.
- **الدليل** — أثبتت اختبارات `SettleRefundModal` و`useSalesReturns` استعادة نفس الصرف بعد فقد الرد أو وصول 202، ومنع استبدال المحتوى وعزل الفرع وحماية المفتاح بعد 5xx وتعارض الإعادة. غطّت اختبارات `useSalesOrders` و`DashboardPage` العدّاد، وغطّى `AdjustmentsAndLedger.test.tsx` أنواع الحركات من المدخلين بما فيها المشتريات، ومرجع عكس خارج الصفحة، وغياب طلبات السجل للتسوية العادية، وتعارض عمليتين. صحّحنا توقع العدّاد الثابت وبيانات اختبار السجل وتحديد موضع رسالة الخطأ بعد إخفاقات التشغيل الأول الموسّع.
- **الفحوص** — نجح Build وLint وفحص TypeScript لاختبارات المتصفح. نجح 87/87 اختبارًا مستهدفًا في 10 ملفات و874/874 في 86 ملفًا للمجموعة الكاملة، والأعداد متداخلة. نجح 14/14 سيناريو Chromium مع MSW. شمل ذلك انقطاع طلب التسوية ثم إعادة تحميل الصفحة واستعادة الملاحظة والمفتاح والتأكيد بلوحة المفاتيح في `stage2-returns.spec.ts`، واستعادة الدفع بعد فقد الإيصال في `stage2-checkout-recovery.spec.ts`، واختبارات المخزون والدفع والصلاحيات وتبديل الفروع.
- **القيود** — رفض المنفذان 5001 و5002 الاتصال عند طلب `GET /api/v1/canonical/capabilities` محليًا، فتعذّر التحقق الحي من Cloud وBranchLocal. ظهر تحذير حجم حزمة JavaScript البالغة 1,310.34 kB قبل gzip. لم نغيّر الباك إند أو العقود أو الملفات المولّدة.

### تسليم Wave 3 الأولي · المزامنة ودقة المخزون والأداء · 13 ديسمبر 2026

**القرار · APPROVED WITH LIMITATIONS لنطاق الفرونت.** غطّت الاختبارات المحلية 12 بندًا بتفاصيلها. اكتمل 11 بندًا، وبقي الجزء الحي المشروط بالدمج من البند الخامس في 3.1. بدأ التنفيذ بشجرة نظيفة عند `cdffb89`. راجعنا الفرق المحلي من `1db9d72` والعقدين وتنفيذ الاستعلامات. تعلن `CanonicalCapabilitiesService` المرحلة 2. لم تتغير العقود أو الباك إند أو الأنواع المولّدة.

#### المزامنة

- **موجود ومختبر** — عميل `sync-now` وقراءة `status` وتحديث حالة الجهاز والـ Dashboard، و`authService.getCurrentUser` و`syncCurrentUser`، ومفاتيح القراءة وملخص المنتج. لا توجد مفاتيح مستقلة للموردين أو أوامر الشراء أو مرتجعات الموردين أو المدفوعات في هذه النسخة.
- **التعديل** — يحدّث `useSyncLocalNodeMutation` الحالة والـ Dashboard بعد كل نجاح لنفس الجلسة. عند سحب صفحات أو تطبيق Bootstrap أو رفع عمليات، يجدّد القراءات النشطة ويعلّم الصفحات غير النشطة لإعادة الجلب، بما فيها المنتجات والوحدات وقواعد إعادة الطلب والمخزون والسجل والمبيعات والفروع والموظفون والمستخدمون. يتجدد المستخدم عند السحب أو Bootstrap عبر `authStore.refreshCurrentUser` مع التحقق من الجلسة والفرع. يتشارك `NodeRuntimeControl` و`DashboardOperationsSection` حالة الانتظار لمنع الإرسال المزدوج.
- **الدليل** — اختبر `appRouter.test.tsx` السحب وحده وBootstrap وحده والرفع وحده والنجاح بلا تغييرات. قرأ الحالة مرة لكل حالة، والأرصدة النشطة مرة في الحالات الثلاث الأولى وصفرًا في الأخيرة. ظهر السعر الجديد 7.25 بدلًا من 2.50 وتغيّر نطاق `return:write`، وتغيّر الرصيد من 400 إلى 417 وظهرت حركة جديدة في السجل دون إعادة تحميل. اختُبر فشل تحديث قاعدة الصلاحية لصف مفتوح ثم نجاح إعادة المحاولة بمهلة يوم واحد.
- **المشتريات مع MSW** — مثّلنا `RECEIVE_PURCHASE_ORDER` و`CANCEL_REMAINING_PURCHASE_ORDER` و`POST_VENDOR_RETURN` بثلاث عمليات معلّقة. بقي العداد عند 3 بعد فشل مؤقت ثم أصبح صفرًا بعد إعادة المحاولة. صدر طلبا `sync-now` فقط من الواجهة. لا يستقبل المتصفح أنواع العمليات ولا يعيد إرسالها بنفسه.
- **التحقق الحي معلّق** — لم يتوفر رد من `canonical/capabilities` على 5001 و5002. تظهر العمليات في `SyncOperationType` ولم تُدمج معالجتها في `SyncOperationApplier` المحلي. بعد الدمج يلزم اختبار الموردين وأوامر الشراء والتعافي من الفشل دون تكرار وتحديث العداد وحماية المسح في 1.4 في بيئة معزولة. لا يثبت اختبار العداد تطبيق العمليات على Cloud.

#### مصادر الأرقام ونطاقها

| العرض | مصدر الرقم ووحدته |
| --- | --- |
| المنتجات النشطة | `dashboard/overview.active_products_count` لكل كتالوج المؤسسة، مستقل عن أرصدة الفرع. |
| المخزون المنخفض والنافد | `low_stock_count` و`out_of_stock_count` لكل الفرع. الأول صفوف ذات كمية موجبة لا تتجاوز نقطة إعادة الطلب النشطة، والثاني صفوف بكمية على اليد غير موجبة. تفتح البطاقات فلتر `LOW_STOCK` أو `OUT_OF_STOCK`. |
| المنتهي وقريب الانتهاء | `expired_batches_count` و`near_expiry_batches_count` لكل الفرع. تُعدّ التشغيلة ذات الكمية الموجبة مرة واحدة عبر المواقع. التاريخ حتى يوم عمل المؤسسة شاملًا للمنتهي، وبعده حتى نهاية مهلة المنتج شاملة للقريب، والافتراضي 30 يومًا عند قيمة غير موجبة. |
| معاينة التنبيهات | أول 5 صفوف أرصدة لكل من `EXPIRED` و`NEAR_EXPIRY` في الفرع. قد تتكرر التشغيلة عبر المواقع أو يظهر رصيد صفري. تظهر كذلك التشغيلات المعزولة والمسحوبة في الصفحة الحالية. تفتح البطاقات الأرصدة المفلترة الكاملة. |
| المواقع النشطة | عدد المواقع النشطة من جميع صفحات مواقع الفرع. |
| المنتجات ذات المخزون والوحدات المتاحة والتشغيلات المعزولة أو المسحوبة أو المنتهية | من صفحة الأرصدة، حتى 25 صفًا. منتجات فريدة بكمية موجبة، ومجموع `available_qty_base`، وتشغيلات فريدة بالمعرّف. عند وجود أكثر من صفحة يظهر تحذير بأن الأرقام جزئية مع أزرار التنقل. يلزم تجميع من الخادم لعرض هذه القيم كإجماليات فرع كبيرة. |
| جدول الأرصدة والصف المفتوح | اسم المنتج وSKU ووحدة الأساس والموقع والتشغيلة والجودة من `StockBalanceDto`. الكميات والتكلفة في الصف المجمّع تخص الصفوف الظاهرة. عند الفتح يأتي إجمالي المنتج عبر كل مواقع وتشغيلات الفرع والتكلفة المرجّحة من `inventory/summary`. تُقرأ قاعدة الصلاحية عند الحاجة فقط. |

- **المشاركة** — نُقلت قراءة الـ Dashboard إلى `lib/api/dashboardApi.ts`، الملف الجديد الوحيد، ومفتاحها وHook القراءة إلى `lib/dashboardCache.ts` مع إبقاء مسارات Dashboard الحالية لإعادة التصدير. رفضنا الرد الخاص بفرع مختلف. في Stage 1 تظل الأرصدة متاحة مع توضيح استخدام تاريخ الجهاز وغياب مؤشرات المرحلة الثانية.
- **المواضع** — تعدّلت `useInventoryBranchState` و`InventoryBranchWorkspace` و`StockOverviewTab` و`StockOverviewKpiCards` و`StockBalancesTab` و`StockBalanceProductRow` و`StockBalanceBatchTable` وتسميات `DashboardStockAlertsSection`. تعتمد محاكاة Dashboard على الأرصدة والمنتجات وتاريخ المؤسسة المشترك في معالجات الفروع والمخزون والمنتجات و`salesSeed`.
- **المرجع** — اختبر `BalancesAndLocations.test.tsx` عينة من 206 صفوف فيها تشغيلة بموقعين وصف صفري وصفوف معزولة ومسحوبة بعد الصف 200. تطابقت القيم مع 40 صفًا منخفضًا وصف نافد وتشغيلة منتهية وأخرى قريبة من الانتهاء. غطّت الاختبارات أيضًا حد منتصف الليل في القاهرة، وعرض الصفحة الأولى عندما يفيد الخادم بوجود 10,001 رصيد، وفصل الفرعين ورفض خلط الردود.

#### قياس الطلبات بكاش فارغ

استُخدمت العينة نفسها قبل التغيير وبعده، 202 صف رصيد لـ201 منتج مع منتج في موقعين. عُزل فتح كل تبويب بعد تسجيل الدخول. سطر التوسيع تراكمي من فتح Balances.

| السيناريو | إجمالي الطلبات قبل ← بعد | تفاصيل المنتج قبل ← بعد | الملخص قبل ← بعد |
| --- | --- | --- | --- |
| فتح Overview | 203 ← 6 | 200 ← 0 | 0 ← 0 |
| فتح Balances | 27 ← 2 | 25 ← 0 | 0 ← 0 |
| فتح Balances ثم توسيع صف بتاريخ مستقبلي | 28 ← 6 | 25 ← 1 | 1 ← 1 |

#### نتائج التحقق

- **الاختبارات** — نجحت الاختبارات المستهدفة 168/168 في 13 ملفًا، ثم `npm run build` و`npm run lint` و`npm run test` بإجمالي 898/898 في 86 ملفًا خلال 79.17 ثانية. تشمل المجموعة الكاملة الاختبارات المستهدفة. نجح فحص TypeScript لاختبارات المتصفح ونجح 14/14 في Chromium مع MSW خلال 48.2 ثانية. شمل ذلك `inventory-branch-sync.spec.ts` و`inventory-read.spec.ts` و`inventory-write.spec.ts` و`stage2-branch-local` و`stage2-final-integration` و`stage2-rbac-runtime`. تحققنا من فتح الفلاتر الأربعة بمفتاح Enter وتبديل الفرع، وراجعنا الواجهات بصريًا بعرضي 1180 و1366 بكسل دون أخطاء صفحة. نجح فحص التنسيق و`git diff --check`.
- **الملاحظات** — صُحّح توقيت اختبار فشل تفاصيل المنتج ليُختبر عند التوسيع، وحُدّدت حدود التواريخ واختيار خلايا الصف، وعولج عرض بيانات قديمة بعد فشل التحديث. نبّه npm إلى إعداد بيئة `http-proxy` غير معروف. حذّر Vite من حجم حزمة JavaScript البالغة 1,316.64 kB قبل gzip. لم تُغيَّر إعدادات البناء أو تقسيم الحزمة ضمن الموجة.

### مراجعة Wave 3 · المزامنة ودقة المخزون والأداء · 14 ديسمبر 2026

#### A. ملخص المراجعة

**APPROVED WITH LIMITATIONS لنطاق الفرونت.** اعتمدت المراجعة على الملفات المحلية والفرق مع `cdffb89`، آخر Commit قبل الموجة. لم تكن تعديلات Wave 3 مسجّلة في Commit. راجعنا الأقسام 7.2 و7.3 و9.1 وملاحظات 13 من ملف 15، وتفاصيل 3.2 المطوية وشروط الإغلاق في هذا الملف.

- وحدة العد هي كل مربع من المربعات الـ12 مرة واحدة، مع إدراج التفاصيل الفرعية في البند المسؤول عنها. قبل الإصلاح تحققت 5 بنود بالكامل و7 جزئيًا، منها بند مشروط بدمج الباك إند. بعد الإصلاح اكتملت 11، ويتبقى الجزء الحي من 3.1.5.
- عولجت 12 مشكلة في التنفيذ والاختبارات المرتبطة به. اختبارات الانحدار الأولى كشفت 10 حالات فشل في 4 ملفات قبل الإصلاح. تختلف أعداد الحالات والأسباب لأن عدة مدخلات قد تختبر السبب نفسه.
- بدأ الفحص بـ29 ملفًا معدّلًا وملف جديد واحد. انتهى بـ42 ملفًا معدّلًا وملف جديد واحد داخل الفرونت فقط، دون ملفات محذوفة أو تغييرات في الـindex. لم يظهر فرق في العقود أو الباك إند منذ `1db9d72`. بقيت تغييرات التخطيط وWave 1 وWave 2 في تاريخها، ولم نجد تعديلات مستقلة تستدعي التراجع عنها.

#### B. جدول مطابقة المتطلبات

«موجود ومتحقق» تعني Already Implemented and Verified، و«مكتمل» تعني Fully Implemented، و«جزئي» تعني Partially Implemented. التحقق الحي وحده Blocked حاليًا.

| المتطلب | الحالة قبل المراجعة | المشكلة المكتشفة | الإصلاح | الحالة النهائية | دليل التحقق |
| --- | --- | --- | --- | --- | --- |
| 3.1.1 تجديد الحالة واللوحة دائمًا وبقية القراءات عند التغيير والمستخدم عند وروده | جزئي | قراءة أولى معلّقة أو رد جلسة قديمة قد يفسدان نتيجة التحديث | حماية جيل الجلسة وإلغاء القراءات السابقة المتأثرة قبل إبطال الكاش ومعالجة رفض المستخدم | مكتمل | `useSyncLocalNodeMutation` و`refreshCurrentUser`، طلب حالة مؤجّل ورفض نهائي وفشل مؤقت |
| 3.1.2 السحب فقط، التهيئة فقط، الرفع فقط، وبلا تغيير | موجود ومتحقق | لا نقص في الفصل بين الحالات الأربع | الإبقاء على الحالات وإضافة تحقق عبر المتصفح مع MSW | موجود ومتحقق | `appRouter` يختبر حالة الجهاز واللوحة والمنتج والتصنيف والوحدات وقواعد الطلب والأرصدة والملخص والتشغيلات والسجل والمبيعات والفروع والموظفين والمستخدمين. جلب الأرصدة 1، 1، 1، 0 على الترتيب |
| 3.1.3 طابور العمليات الثلاث، الانتظار والفشل والاستئناف | جزئي | نافذة ضغط متزامن، اختلاف أهلية الزرين، ورسالة نجاح عند عدم التنفيذ | مسار واجهة واحد وفحص حالة الجهاز والطلب الجاري ونتيجة التنفيذ | مكتمل | `appRouter` و`useLocalNode` و`DashboardPage`، بقيت 3 معلقة ثم صفر، لا إعادة تلقائية عند المهلة أو 401 أو 403 أو 409 |
| 3.1.4 تحديث الأرصدة والسجل والكتالوج واللوحة بلا إعادة تحميل | جزئي | التغييرات المحلية لقواعد الطلب والتنبيه تركت قراءات سابقة في الكاش والمحاكاة | إبطال المفاتيح المتأثرة وربط MSW بحالة الكتالوج الجارية | مكتمل | سعر 2.50 إلى 7.25، إزالة `return:write`، رصيد 400 إلى 417، حركة جديدة، انخفاض عدد القريب من 1 إلى 0 وزيادة المنخفض من 1 إلى 2. لم نجد مفاتيح مشتريات مستقلة |
| 3.1.5 MSW الآن واختبار عمليات المشتريات على Cloud بعد الدمج | جزئي | معالج Cloud غير مدمج والخادمان غير متاحين | التحقق من العداد والفشل والتعافي عبر العقد الحالي | جزئي | `SyncOperationType` يعرّف العمليات، و`SyncOperationApplier` لا يطبّقها محليًا. التحقق الحي معلّق |
| 3.2.1 إجماليات الفرع ومشاركة قراءة الـDashboard | موجود ومتحقق | لا قصّ عند أول 200 ولا خلط بين الكتالوج ومخزون الفرع في العناوين | الحفاظ على المفتاح والعميل المشتركين والأرقام الجزئية المعلّمة | موجود ومتحقق | `dashboardCache` و`StockOverviewKpiCards`، اختبار 206 صفوف وتجربة إجمالي 10,001 |
| 3.2.2 منع الطلبات الجماعية وجلب التفاصيل والملخص عند الفتح | جزئي | كان من الممكن قبول تفاصيل منتج أو ملخص خارج السياق | مطابقة المعرّفات والسطور قبل التخزين | مكتمل | صفر طلب تفاصيل عند فتح كل قائمة ثم واحد مع ملخص واحد للصف المؤرّخ. رفض ردود المنتج والملخص المخالفة |
| 3.2.3 الجودة والصلاحية والكميات ووحدات العد | جزئي | تاريخ مستحيل يُقبل كنص وصفوف لفرع آخر قد تدخل الإجماليات | التحقق من التاريخ ونطاق الأرصدة والمواقع | مكتمل | منتصف ليل القاهرة، نفس اليوم، اليوم 30 و31، كمية صفر، تشغيلة في موقعين، معزول ومسحوب بعد الصف 200 |
| 3.2.4 معاينات وفلاتر الخادم وشروط التحديث الثلاثة | موجود ومتحقق | لم يظهر نقص في اختيار الفلاتر | إضافة فحص استمرار الفلتر بعد إعادة تحميل الصفحة | موجود ومتحقق | `EXPIRED` و`NEAR_EXPIRY` للمعاينة، وفتح الحالات الأربع بمفتاح Enter في Chromium |
| 3.2.5 مراجعة Hooks العرض والقائمة وتفاصيل المنتج معًا | جزئي | بقي موقع الفرع السابق عند تغيير الخاصية دون إعادة تركيب المكوّن | ربط اختيار الموقع بمعرّف الفرع وفحص الطلب الفعلي | مكتمل | `useStockOverviewData` و`useStockBalancesState` و`useBalanceProductDetails` مع اختبار الصفحات والتبديل أثناء الانتظار |
| إغلاق 1، قياس الطلبات وتحديد مصادر الأرقام ومراجعة اختباري المتصفح | موجود ومتحقق | لا نقص في القياس | أُعيد القياس من كود Git ووُسّع اختبار التنقل | موجود ومتحقق | جدولا مصادر الأرقام والقياس أعلاه، و`inventory-branch-sync` و`inventory-read` |
| إغلاق 2، Build وLint وTests وسجل التسليم | موجود ومتحقق | لا نقص في وجود الدليل السابق | أُعيدت الأوامر على النسخة المصححة مع توثيق القيود | موجود ومتحقق | النتائج في القسم E |

#### C. مراجعة الملفات

المسارات نسبية إلى `apps/erp-frontend`. عمود التعديل السابق يصف الحالة عند بداية المراجعة، وعمود الإصلاح يبيّن ما أضيف خلالها.

| الملف | التعديل السابق | نتيجة المراجعة | الإصلاح الإضافي |
| --- | --- | --- | --- |
| `16_FRONTEND_STAGE2_EXECUTION_WAVES.md` | قائمة الموجة وتسليمها الأول | الدليل الحي معلّق | إضافة هذه المراجعة وتحديث صف التسليم |
| `src/features/dashboard/api/dashboardApi.ts` | إعادة تصدير العميل المشترك | لا يوجد طلب ثانٍ | دون تعديل إضافي |
| `src/features/dashboard/components/DashboardOperationsSection.tsx` | انتظار مشترك لزر اللوحة | شرط الدور وحده وقواعد رسائل مكررة | التحقق من الجهاز واستعمال نفس إجراء المزامنة |
| `src/features/dashboard/components/DashboardStockAlertsSection.tsx` | توضيح صفوف المخزون والتشغيلات | توافق مع العد الفعلي | دون تعديل إضافي |
| `src/features/dashboard/hooks/dashboardKeys.ts` | إعادة تصدير المفاتيح | تطابق مفتاح الفرع | دون تعديل إضافي |
| `src/features/dashboard/hooks/useDashboardOverview.test.tsx` | اختبار رد فرع مختلف | يرفض الرد قبل الكاش | دون تعديل إضافي |
| `src/features/dashboard/hooks/useDashboardOverview.ts` | إعادة تصدير القراءة المشتركة | نفس Hook للمستهلكين | دون تعديل إضافي |
| `src/features/dashboard/pages/DashboardPage.test.tsx` | تحديد أرقام اختبار الروابط صراحة | ينبغي انتظار حالة الجهاز | اختبار اختلاف المؤسسة وعدم التنفيذ وانتظار ظهور الزر المسموح |
| `src/features/inventory/api/inventoryApi.ts` | لم يمسّه التنفيذ الأول | تطبيع بلا مطابقة نطاق | التحقق من الفرع والموقع والمنتج والتشغيلة والملخص وسطوره |
| `src/features/inventory/components/BalancesAndLocations.test.tsx` | قياس الطلبات والحدود والصفحات وإعادة المحاولة | تبديل الفرع كان يفحص العرض فقط في حالة محددة | التحقق من غياب موقع الفرع السابق في الطلب |
| `src/features/inventory/components/InventoryBranchWorkspace.tsx` | نقل المستخدم للأرصدة وإظهار حالة الفرع الفارغ | تبديل آمن عند تغيير الفرع | دون تعديل إضافي |
| `src/features/inventory/components/StockBalanceBatchTable.tsx` | البيانات من الرصيد والتنبيه عند التوسيع | ترتيب FEFO وإعادة المحاولة يعملان | دون تعديل إضافي |
| `src/features/inventory/components/StockBalanceProductRow.tsx` | معلومات المنتج والملخص عند الفتح | فصل الإجمالي عن الصفوف الظاهرة | دون تعديل إضافي |
| `src/features/inventory/components/StockBalancesTab.tsx` | إزالة الاعتماد على تفاصيل كل منتج | الصفحات باقية وطلبات التفاصيل صفر عند الفتح | دون تعديل إضافي |
| `src/features/inventory/components/StockOverviewKpiCards.tsx` | مؤشرات الخادم ونطاق المجاميع الجانبية | العناوين تطابق النطاق والوحدة | دون تعديل إضافي |
| `src/features/inventory/components/StockOverviewTab.tsx` | معاينة محدودة وتحذير وصفحات وروابط | الحالات الأربع والفلاتر تعمل | دون تعديل إضافي |
| `src/features/inventory/hooks/useInventoryBranchState.ts` | استبدال الطلبات الجماعية وربط تاريخ المؤسسة | اختيار الموقع قد ينتقل بين الفروع | حصر اختيار الموقع في فرعه |
| `src/features/inventory/hooks/useInventoryHooks.test.tsx` | لم يمسّه التنفيذ الأول | تغطية الردود غير المتطابقة ناقصة | اختبار موقع ورصيد وملخص وتاريخ غير صالح |
| `src/features/products/api/catalogApi.ts` | لم يمسّه التنفيذ الأول | يمكن تطبيق مهلة منتج آخر | مطابقة معرّف تفاصيل المنتج |
| `src/features/products/hooks/useCatalogHooks.test.tsx` | لم يمسّه التنفيذ الأول | غياب اختبار أثر التعديل على مؤشرات المخزون | اختبار رد المنتج وتعديل القاعدة والمهلة مع MSW |
| `src/features/products/hooks/useCatalogMutations.ts` | لم يمسّه التنفيذ الأول | الكاش الجديد لا يتجدد بعد تعديل الكتالوج | تحديث قراءات الأرصدة واللوحة المتأثرة |
| `src/layouts/NodeRuntimeControl.tsx` | إظهار الانتظار وتعطيل التبديل | مدخل ثانٍ للمزامنة | توحيد شرط الجهاز والتنفيذ مع اللوحة |
| `src/layouts/terminalMessages.ts` | لم يمسّه التنفيذ الأول | كان التنسيق محصورًا في الشريط | نقل منطق نتيجة المزامنة مع إبقاء رسائل إلغاء الربط |
| `src/lib/api/catalogInventoryNormalizers.ts` | لم يمسّه التنفيذ الأول | انتهاء صلاحية غير صالح يمر كنص | فحص تاريخ الانتهاء مع الحفاظ على null |
| `src/lib/api/dashboardNormalizers.test.ts` | لم يمسّه التنفيذ الأول | نقص حدود التاريخ | ثلاثة مدخلات غير صالحة |
| `src/lib/api/dashboardNormalizers.ts` | لم يمسّه التنفيذ الأول | قبول تاريخ عمل غير تقويمي | استعمال حارس التاريخ المشترك |
| `src/lib/api/normalizers.ts` | لم يمسّه التنفيذ الأول | الحاجة إلى فحص متسق في طبقة العقد | إضافة validateCalendarDay باستخدام Zod الموجود |
| `src/lib/api/useLocalNode.test.tsx` | لم يمسّه التنفيذ الأول | احتاج اختبارات سباق ورفض | القراءة المعلقة وتبدّل الجلسة والضغط المتزامن و401 و403 و409 والمهلة |
| `src/lib/api/useLocalNode.ts` | إبطال القراءات وانتظار مشترك | تزامن الاستجابات والضغط المكرر ورسالة عدم التنفيذ | فحص جيل الجلسة، إلغاء القراءات القديمة، وتوحيد الإرسال والنتيجة |
| `src/lib/auth/permissions.ts` | لم يمسّه التنفيذ الأول | شرطا الزرين مختلفان | مشاركة canAccessEnrolledBranch |
| `src/lib/dashboardCache.ts` | مشاركة المفتاح وHook القراءة | بقيت تحديثات البيع والمرتجعات على المسار نفسه | دون تعديل إضافي |
| `src/lib/api/dashboardApi.ts` | ملف جديد لنقل عميل اللوحة | قراءة واحدة مع تحقق من معرّف الفرع | دون تعديل إضافي |
| `src/mocks/branchHandlers.ts` | مشاركة تاريخ المؤسسة وتوقيتها | الحدود حسب القاهرة | دون تعديل إضافي |
| `src/mocks/dashboardHandlers.test.ts` | تثبيت الساعة وإضافة رصيد صفري | اختبار العدّ مقابل بيانات محددة | دون تعديل إضافي |
| `src/mocks/dashboardHandlers.ts` | احتساب المؤشرات من بيانات الفرع | العدّ يراعي الفروع المسموحة | دون تعديل إضافي |
| `src/mocks/inventoryHandlers.ts` | مرجع الأرصدة وفلاتر الخادم وتاريخ المؤسسة | الكتالوج وقواعد الطلب من بذور ثابتة | قراءة الحالة الحالية وإبقاء مدخلات العينات المعزولة |
| `src/mocks/productHandlers.ts` | عدد المنتجات النشطة | يلزم إتاحة الحالة الجارية للمحاكاة | قراءتان للمنتج وقاعدته من المصدر نفسه |
| `src/mocks/salesSeed.ts` | إعادة تصدير تاريخ المؤسسة | توافق المستهلكين السابقين | دون تعديل إضافي |
| `src/stores/authStore.ts` | تحديث المستخدم من auth/me | رفض الجلسة قد يبقي صلاحيات سابقة | فحص جيل الجلسة وإنهاؤها عند الرفض المؤكد فقط |
| `src/test/appRouter.test.tsx` | سيناريوهات الطلبات والهوية والسجل والسعر والطابور | تغطي المسار الفعلي داخل الراوتر مع MSW | دون تعديل إضافي |
| `src/test/authStore.test.ts` | لم يمسّه التنفيذ الأول | فصل الرفض عن الفشل المؤقت والرد المتأخر | ثلاث حالات للجلسة الحالية |
| `tests/e2e/inventory-branch-sync.spec.ts` | تبديل الفروع وفتح الفلاتر | احتاج دليلًا على البقاء بعد Reload وعدد طلبات المزامنة | فحص الفلتر بعد التحميل ومزامنة BranchLocal بلوحة المفاتيح |
| `tests/e2e/inventory-read.spec.ts` | قياس تفاصيل المنتج من المتصفح | صفر ثم طلب واحد مع التوسيع | دون تعديل إضافي |

#### D. المشكلات حسب الأولوية

لم تظهر مشكلة Critical. صُنفت 7 مشكلات High و5 مشكلات Medium. لا توجد عيوب Low مفتوحة داخل نطاق الموجة.

| رقم | الأولوية | السبب والأثر | الإصلاح والدليل |
| --- | --- | --- | --- |
| 1 | High | عند تأخر أول قراءة قد تعيد TanStack Query استخدام طلب بدأ قبل المزامنة، فيرجع العداد القديم بعد النجاح. | إلغاء القراءات المتأثرة الجارية قبل الإبطال. بدأ اختبار العداد برصيد 2 وأعاد القراءة متحققًا من الصفر رغم الرد المتأخر. |
| 2 | High | مطابقة معرّف المستخدم وحده لا تميّز جلستين لنفس المستخدم. | ربط النتيجة بجيل الجلسة والعقدة والمستخدم والمؤسسة. لم يُبطل الرد القديم كاش الجلسة الجديدة. |
| 3 | High | رفض تحديث المستخدم قد يترك الصلاحيات القديمة مستخدمة. | إنهاء الجلسة عند رفض هويتها المؤكد فقط، مع إبقائها عند انقطاع الشبكة وتجاهل وصول رد مستخدم سابق. |
| 4 | High | زر اللوحة كان يكتفي بالدور ونمط التشغيل رغم وجود تحقق أشمل في الشريط. | توحيد فحص التفعيل والفرع والمؤسسة وحجب الإجراء عند فشل قراءة الحالة، مع اختبار مؤسسة مختلفة. |
| 5 | High | تعطيل الزرين بعد إعادة الرسم يترك فترة قصيرة يمكن فيها إرسال طلبين. | فحص سجل طلبات المزامنة لحظيًا في الإجراء المشترك. استُدعي الإجراء مرتين في دورة واحدة وخرج POST واحد. |
| 6 | Medium | حالة HTTP 200 مع `executed=false` كانت تعرض نجاحًا. | نتيجة موحدة للزرين تميّز عدم التنفيذ والتعارض والفشل المؤقت. تحقّق الاختبار من التحذير وبقاء عمليتين في الانتظار. |
| 7 | High | استجابات صحيحة شكليًا بفرع أو موقع أو تشغيلة مختلفة قد تدخل جدول الأرصدة أو تجميع الموقع. | فحص معرّفات الطلب قبل إعادة النتائج من `listInventoryBalances` و`listInventoryLocations`. |
| 8 | High | تفاصيل منتج أو ملخص غير مطابق قد يغيّر تنبيه الصلاحية أو إجمالي الصف الخطأ. | مطابقة هوية المنتج والفرع وسطور الملخص ومؤسستها، ورفض الرد غير المتسق بخطأ `INVALID_RESPONSE`. |
| 9 | Medium | قبول التاريخ كنص فقط يسمح بيوم غير حقيقي أو صيغة زمنية تغيّر المقارنة. | فحص تاريخ المؤسسة والصلاحية بصيغة التاريخ التقويمي. اختُبر 29 فبراير في سنة غير كبيسة و30 فبراير وصيغ غير صالحة. |
| 10 | Medium | تبويب أرصدة لم يُعد تركيبه كان يحتفظ بموقع الفرع السابق. | ربط الموقع بالفرع قبل بناء المفتاح والطلب. فُحص غياب المعرّف القديم في الطلب وغياب الصفوف السابقة أثناء التحميل. |
| 11 | Medium | تعديل المنتج أو نقطة الطلب لا يُبطل بعض القراءات الجديدة، فتظل بيانات قديمة ضمن مدة الكاش. | تحديث مفاتيح اللوحة والأرصدة بحسب الحقول المتغيرة، والتحقق من كاش فعّال وغير فعّال. |
| 12 | Medium | كانت محاكاة المخزون تقرأ المنتجات وقواعد الطلب الأولية بعد تعديلها. | استعمال بيانات الكتالوج الحالية في MSW مع الإبقاء على العينات المعزولة. اختُبر التغيير الفعلي للعددين بعد تعديل المنتج وقاعدة إعادة الطلب. |

#### E. نتائج التحقق النهائي

| الفحص | النتيجة | التفاصيل |
| --- | --- | --- |
| Build | ناجح | `npm run build` شغّل TypeScript وVite. حجم حزمة JavaScript الرئيسية 1,318.50 kB قبل gzip و393.73 kB بعده. |
| Lint | ناجح | `npm run lint` انتهى برمز 0، ونجح Prettier على جميع ملفات الكود والاختبارات المتغيرة. |
| Unit Tests | ناجح | 78 اختبارًا في 4 ملفات مستهدفة للمطبّعات والصلاحيات ومفاتيح المخزون. |
| Integration Tests | ناجح | 200 اختبار في 13 ملفًا مستهدفًا للخطافات والحالة والمكونات وMSW والراوتر. تضم بعض الملفات حالات وحدات أيضًا. |
| Vitest كامل | ناجح | `npm run test` شغّل 918/918 في 86 ملفًا خلال 91.17 ثانية. الـ278 المستهدفة جزء من هذه المجموعة. أعيدت اختبارات المزامنة الـ12 بعد تصحيح انتظار React دون تحذير `act`. |
| E2E Tests | ناجح | 15/15 على Chromium وMSW في 6 ملفات وفحص TypeScript مستقل. شمل ذلك الفلتر بعد Reload وEnter على زر المزامنة دون انتقال أو طلب مكرر. |
| العرض والإتاحة | ناجح على المقاسين | راجعنا Overview وBalances والصف المفتوح ولوحة الفرع. عرض المستند يساوي عرض الشاشة عند 1180 و1366 بكسل، دون أخطاء صفحة. يدعم التصميم سطح المكتب ابتداءً من 1180. |
| Contract Compliance | متوافق في المسارات المختبرة مع قيود | قورنت 11 عملية و8 تعريفات DTO. تطابقت تعريفات البيانات الثمانية. راجع القسم F لفروق التوثيق والتجربة الحية. |
| Architecture Compliance | ناجح | عميل HTTP واحد وقراءة Dashboard مشتركة واستخدام واجهة المنتجات العامة. أكبر مكوّن متأثر 145 سطرًا وأكبر ملف E2E متأثر 144. لا تعديلات يدوية على الأنواع المولدة أو اعتماد جديد. |
| Regression Review | ناجح محليًا | شمل المبيعات والمرتجعات والتسويات والعكس، وعزل الفروع وStage 1 وStage 2 وصلاحيات المشتريات دون إضافة شاشات لها. |
| Git Diff Review | ناجح | `status -sb` و`diff --stat` و`diff` و`diff --cached` و`ls-files --others --exclude-standard` و`diff --check` ومراجعة الملف الجديد بالكامل. لم نجرِ Commit أو Push. |

أُعيد تشغيل مكوّنات المخزون من `HEAD` المحلي في ذاكرة Vitest على نفس عينة 202 رصيد ثم قورنت بالشجرة الحالية. تكرر القياس المذكور أعلاه، 203 ثم 6 في Overview، و27 ثم 2 في Balances، و28 ثم 6 تراكميًا مع التوسيع. في المتصفح رُصد طلب مزامنة واحد أعقبته قراءة واحدة لكل من المستخدم والحالة واللوحة والفروع. لم يُقَس تغيّر نسبة تغطية الأسطر، إذ لا يتوفر مزوّد التغطية محليًا. لم تُعطّل اختبارات أو تُحذف حالات لإخفاء فشل.

#### F. ملاحظات منفصلة

- **الباك إند** — رُفض الاتصال بالمنفذين 5001 و5002 عند طلب القدرات. التنفيذ المحلي يعلن Stage 2 ويعرّف أنواع عمليات المشتريات الثلاث، لكن معالج Cloud الحالي لا ينفّذها. تؤكد المحاكاة سلوك الفرونت تجاه العدد فقط. يتبقى اختبار تطبيق الموردين والأوامر والفشل ثم الاستئناف دون تكرار وحماية المسح بعد الدمج في بيئة معزولة.
- **العقود** — 76 عملية في YAML المشترك مقابل 84 في JSON المحلي. يرث `GET /local-node/status` حماية Bearer العامة في YAML بينما يصرّح JSON بقراءة عامة ويؤكدها `AllowAnonymous`. يذكر JSON أيضًا 403 لقراءة التشغيلات `GET /inventory/batches` ولا يورده YAML. يلزم توحيد التوثيق لدى فريق العقود. لم نعتمد على طلب التشغيلات في واجهتي الموجة.
- **قيود موجودة** — لا يوفر العقد إجماليات فرع شاملة لبعض المقاييس الجانبية. أبقينا نطاق الصفحة وتحذير الجزئية. تحذيرا حجم الحزمة وإعداد npm المسمّى `http-proxy` خارج نطاق هذه الموجة. لم يتغير إعداد البناء.
- **التحقق اللاحق** — بعد دمج دعم المشتريات يُستكمل البند 3.1.5 ويُعاد فحص القدرات الفعلية. لم نبدأ الموجة التالية.

#### G. القرار النهائي

**APPROVED WITH LIMITATIONS** للفرونت في بيئة الاختبار المحلية. لا توجد مشكلة معروفة قابلة للإصلاح داخل النطاق متبقية من المراجعة. يظل اعتماد مسار المزامنة الحي للمشتريات معلقًا حتى اكتمال الباك إند وإتاحة البيئة.

### تسليم Wave 4 الأولي · المسح بالباركود والمرتجعات وصلاحيات الفروع · 14 ديسمبر 2026

**APPROVED WITH LIMITATIONS لنطاق الفرونت.** اكتملت البنود الـ 17 محليًا، بما فيها التفاصيل المطوية وفحص الرابط المباشر. بدأ العمل بشجرة نظيفة عند `8546716`. راجعنا الفرق من `1db9d72` والعقدين المحليين وتنفيذ الباك إند. لم تتغير العقود أو الباك إند أو الأنواع المولّدة.

#### التنفيذ والدليل

- **4.1 · المسح** — وسّعنا مسار المسح والإدخال اليدوي المشترك لتوحيد بادئات `]d2` و`]C1` و`]E0` و`]Q3` فقط مع بقاء حالة الأحرف وFNC1 في بقية الكود. بقيت اقتراحات البحث النصي والرقمي متاحة. يظهر تحذير أحمر مع تاريخ الانتهاء إذا صادف تاريخ العمل أو سبقه. عند اختلاف التاريخ المطبوع والمسجل أو دمج عبوات في صف واحد، نعرض أقرب تاريخ حتى لا يختفي التحذير. بقي FEFO على الخادم. غطت الاختبارات القارئ بمحاكاة إدخال متتابع، والإدخال اليدوي، وأمس واليوم والغد، وإضافة عبوة أحدث إلى الصف.
- **4.1 · المرتجعات** — أعدنا استخدام استعلام الفواتير وتأخير البحث 300 مللي ثانية مع `invoice_no`. يبدأ فلتر آخر 14 يومًا مفعّلًا ويمكن إلغاؤه. يتغير `from_date` عند بداية يوم العمل ويعود الترقيم للأولى عند تغيير البحث أو الفرع أو الفلتر. اختبرنا اليوم 13 و14 و15 وحدود منتصف الليل صيفًا وشتاءً وفشل قراءة تاريخ العمل. يظهر التنبيه في المنتقي وسياق المرتجع وتفاصيل الفاتورة دون منع الاختيار. معالجة `422` على `invoice_id` موجودة ومختبرة، وطابقنا رسالة MSW مع الخادم.
- **4.2 · الفروع** — فصلنا قراءة أسماء الفروع عن عرض الفلتر. شمل الاختبار `ALL` و`ASSIGNED` بفرع واحد وبعدة فروع. جلب رابط الفاتورة دون AppShell اسم الفرع بطلب دليل واحد. تقتصر اختيارات سجلات Cloud على الفروع المسموحة دون تغيير فرع البيع. فلتر المستخدمين موجود ومختبر. يستمر BranchLocal على فرع الجهاز.
- **4.2 · المستخدم** — استعملنا بيانات الموظف المستهدف وقفل الفرع الأساسي الموجود في الإنشاء عند تعديل حساب `ASSIGNED`. يثبّت النموذج والطلب الفرع دون تكرار ويحافظان على الاختيارات الإضافية وقيود الحساب الشخصي. يمنع الحفظ عند تعذر تحديد الفرع المطلوب أو خروجه عن النطاق. يفرض `UserService` شرط الفرع الأساسي صراحة عند الإنشاء، ولم نجد شرطًا صريحًا مماثلًا في PATCH.
- **4.3 · توافق المراحل** — بقي الحد الأدنى للمبيعات 2 في الحارس والتنقل، وشمل العرض وقراءة تاريخ المخزون المرحلة 3. اختبرنا رفض 4 والنص `"3"` في API وقبول 3 كنص أو رقم في إعداد MSW واستعادة الإعداد عند إزالة تجاوز الجلسة. حافظنا على المرحلة 1 والأسماء القديمة. طابقنا MSW مع `CanonicalCapabilitiesService` الحالي في المرحلة 2 على Cloud (5 قراءات وكتابتان) ومع مواصفات المرحلة 3 المتوقعة (7 و3) وقوائم BranchLocal الفارغة. اختبرنا الدخول وتجديد جلسة المرحلة 2 الانتقالية بالصلاحيات الصريحة، ومصفوفة الأدوار، وقصر `sync:retry` على Admin في Cloud بنطاق ALL. تتبع الجلسة صلاحيات الخادم، ولم نضف مسارات مشتريات.

<details>
<summary>الملفات المتأثرة وأسباب الإضافات</summary>

عدّلنا 52 ملف كود واختبار قائمًا وسجل التسليم في هذا الملف. أضفنا أربعة ملفات لتجنب تكرار تنبيه المرتجع (`ReturnWindowHint`)، ومشاركة تاريخ العمل وتحديثه عند منتصف الليل (`useSalesBusinessDate`)، وتوحيد دليل الفروع ونطاق الاختيار (`useSalesBranches`)، وعزل اختبار توافق المبيعات في المرحلة 3 (`stage3-sales-compatibility.spec.ts`).

| المسار | الملفات |
| --- | --- |
| `src/features/inventory/hooks` | `useInventoryBranchState.ts` |
| `src/features/sales/components/invoices` | `InvoicesFilterBar.tsx`، `ReturnWindowHint.tsx`، `SalesInvoiceDetailHeader.tsx` |
| `src/features/sales/components/orders` | `OrdersHistoryPanel.tsx`، `PosStagingQueue.test.tsx`، `PosStagingQueue.tsx`، `PosStagingQueueRow.tsx` |
| `src/features/sales/components/returns` | `ReturnInvoiceContextBar.tsx`، `ReturnInvoicePicker.tsx`، `ReturnInvoicePickerRow.tsx`، `ReturnInvoicePickerTable.tsx`، `SalesReturnHeaderCard.tsx`، `SalesReturnsFilterBar.tsx`، `SalesReturnsHistoryCard.tsx` |
| `src/features/sales/hooks` | `usePosStagingQueue.ts`، `useSalesBranches.ts`، `useSalesBusinessDate.ts`، `useSalesInvoicesFilters.ts`، `useSalesReturns.test.tsx`، `useSalesReturnsHistoryFilters.ts` |
| `src/features/sales/pages` | `SalesInvoiceDetailPage.tsx`، `SalesInvoicesPage.test.tsx`، `SalesInvoicesPage.tsx`، `SalesOrdersPage.test.tsx`، `SalesOrdersPage.tsx`، `SalesReturnsPage.test.tsx`، `SalesReturnsPage.tsx` |
| `src/features/users/components` | `CreateUserFormModal.tsx`، `EditUserFormFields.tsx`، `EditUserFormModal.tsx` |
| `src/features/users/hooks` | `useUsersPageState.ts` |
| `src/features/users/pages` | `UsersPage.test.tsx` |
| `src/features/users/schemas` | `userSchema.ts` |
| `src/layouts` | `AppShell.test.tsx`، `NodeRuntimeControl.tsx`، `navItems.test.ts` |
| `src/lib/api` | `catalogInventoryNormalizers.ts`، `normalizers.test.ts`، `normalizers.ts`، `salesDateRange.ts` |
| `src/lib/auth` | `capabilities.ts`، `permissions.ts` |
| `src/mocks` | `branchHandlers.ts`، `salesHandlers.test.ts`، `salesHandlers.ts`، `salesSeed.ts` |
| `src/test` | `apiClientRefresh.test.ts`، `appRouter.test.tsx`، `capabilities.test.tsx`، `permissions.test.ts`، `stageGate.test.tsx` |
| `src/types` | `api.ts` |
| `tests/e2e` | `branches-employees-users.spec.ts`، `stage3-sales-compatibility.spec.ts` |
| `tests/e2e/helpers` | `salesStage2.ts` |

</details>

#### نتائج التحقق

| الفحص | النتيجة |
| --- | --- |
| الاختبارات المستهدفة | نجح 377 اختبارًا في 24 ملفًا و38 لاختبارات الجلسة. نجح 26 اختبارًا للمسح والطلبات بعد ضبط البحث الرقمي. تتداخل هذه الأعداد مع التشغيل الكامل. |
| `npm run build` | نجح مع تحذير Vite عن حجم الحزمة الرئيسية. |
| `npm run lint` | نجح دون أخطاء ESLint. |
| `npm run test` | 952/952 في 86 ملفًا. |
| Chromium وMSW | 21/21 في 7 ملفات، منها `rbac-matrix` و`stage2-rbac-runtime` والبيع والمرتجعات والتعديل وتوافق المرحلة 3. نجح فحص TypeScript لاختبارات E2E. |
| الفحص البصري | ظهر تحذير العبوة وتنبيه الفاتورة القديمة في Chromium عند 1180×840 دون تجاوز عرض الصفحة أو أخطاء JavaScript. عمل تبديل الفلتر بلوحة المفاتيح. |
| فحص الفرق | نجح `git diff --check` وفحص Prettier للملفات البرمجية المتأثرة. |

**إعادات التشغيل** — أوقفت المراجعة التلقائية محاولة إعادة تشغيل Playwright بسبب اتصال تشخيصي خارجي محتمل إلى `dc.services.visualstudio.com`. شغّلنا Chromium مع تقييد الاتصال بالعناوين المحلية. عند تشغيل المجموعتين بالتوازي تجاوزت خمس حالات مهلة Vitest البالغة 5 ثوانٍ (حالتا مخزون وحالة منتجات وحالتا فواتير ومرتجعات)، وتجاوز اختبار رد الأموال المؤجل في Chromium مهلة 45 ثانية قبل فتح الفواتير. النتائج أعلاه من التشغيل المنفصل دون زيادة المهل أو تعطيل اختبارات.

**قيود التحقق والمتابعة**

- لم يقبل الخادمان المحليان على 5001 و5002 الاتصال عند إعادة فحص `GET /api/v1/canonical/capabilities`. التحقق الحي معلّق. استخدمنا MSW دون بيانات تشغيلية أو قارئ مادي. تُفقد كتابات MSW عند إعادة التحميل، لذلك تحققنا من فتح فاتورة البيع الجديدة فور الدفع ثم أعدنا تحميل رابط فاتورة تاريخية ثابتة.
- لا يوفّر `CurrentUserDto` المنطقة الزمنية للمؤسسة. نستخدم `as_of_business_date` عند توفره، وإلا تاريخ الجهاز بتوقيت القاهرة. استخدمنا `Africa/Cairo` الافتراضي لتقدير حدود اليوم. يمكن إلغاء الفلتر ويظل قرار أهلية الإرجاع للخادم وفق توقيت المؤسسة.
- في Wave 7 يُعاد فحص جلب اسم الفرع عند فتح رابط مباشر بعد تغيير الشريط العلوي ويقتصر عرض المرحلة على التطوير.

### مراجعة Wave 4 المستقلة · المسح بالباركود والمرتجعات وصلاحيات الفروع · 14 ديسمبر 2026

#### A. ملخص المراجعة

أعدنا التحقق من الشجرة المحلية ومن البنود المطوية في 4.1–4.3 وشروط الإغلاق. سجل التسليم الأولي أعلاه يوثق التشغيل السابق فقط. وحدة العد هنا هي البنود الـ 17 في الموجة بالترتيب. تشترك بعض البنود في نفس العيب.

| قبل الإصلاح | بعد الإصلاح | المشكلات |
| --- | --- | --- |
| 8 مكتملة محليًا و9 جزئية. لا بند غائب بالكامل أو منفّذ بالعكس. | 17 من 17 محليًا | 15 مشكلة عولجت، لا عيوب معروفة متبقية ضمن تعديل الفرونت. قيود التحقق في F. |

#### B. مطابقة متطلبات الموجة

«مكتمل» تعني Fully Implemented، و«جزئي» تعني Partially Implemented، و«موجود ومختبر» تعني Already Implemented and Verified. لم يلزم تصنيف أي بند بالكامل كـ Missing أو Incorrectly Implemented أو Blocked. الأرقام في عمود المشكلة تحيل إلى القسم D.

| المتطلب | قبل | المشكلة | الإصلاح أو الإجراء | بعد | دليل التحقق |
| --- | --- | --- | --- | --- | --- |
| 1. مسح GS1 وإدخال يدوي وبحث نصي وخطر الانتهاء | جزئي | 1–3 | فصل البحث السريع، التحقق من التاريخ، وإبقاء التنبيه بكل حالات الوحدات | مكتمل | `usePosBarcodeLookup` و`PosStagingQueue.test` و`catalogInventoryNormalizers.test`. البادئات `]d2` و`]C1` و`]E0` و`]Q3` باختلاف الحالة، بقاء FNC1 وبقية البيانات، أمس واليوم وغدًا ودمج الصفوف. FEFO على الخادم. |
| 2. البحث المؤجل وفلتر آخر 14 يومًا والتنبيه واستعادة الصفحة الأولى | جزئي | 4 و5 و10 | تعطيل فتح النتيجة القديمة، عزل فاتورة الفرع وتوحيد إعادة الترقيم | مكتمل | `useReturnInvoicePicker` يمرر `invoice_no` بعد 300ms بحد 40 حرفًا إلى GET sales-invoices. `SalesReturnsPage.test` يغطي تبديل الفلتر وتغيير الفرع والعودة. |
| 3. تاريخ المؤسسة واليوم 14 وUTC والرفض 422 | مكتمل | قيد التوقيت في F | مراجعة حدود اليوم وإبقاء القرار للخادم | موجود ومختبر | `useSalesBusinessDate` و`businessDayStart`، الأيام 13 و14 و15 والصيف والشتاء وفشل تاريخ العمل. `useSalesReturns.test` وواجهة المرتجع تعالجان `invoice_id`. |
| 4. نصوص التحذير وتطبيق from_date | جزئي | 2 | إبقاء تحذير الخطر ظاهرًا عند تعذر اختيار الوحدة | مكتمل | `Exp YYYY-MM-DD` و`Outside 14-day return window` في المنتقي والتفاصيل وسياق المرتجع. فحص معاملات الطلب قبل إلغاء الفلتر وبعده. |
| 5. أسماء الفروع واختيار ALL وASSIGNED فردي ومتعدد | جزئي | 5–9 و11 | حماية الشاشات مع تغيّر المنح، وجلب أسماء السجلات التاريخية عند الحاجة | مكتمل | اختبارات صفحات الطلبات والفواتير والمرتجعات والمستخدمين. الاختيار في سجل Cloud محصور بالمصرح، ولا يغيّر سلة الجهاز. |
| 6. قفل الفرع الأساسي في Edit User وطلب PATCH وحساب الذات | جزئي | 12 و13 و15 | منع الحفظ لفرع غير صالح وحفظ الاختيارات وإظهار نص النطاق بالكامل | مكتمل | `UsersPage.test` وفحص `toUserPatchPayload` و`ensureRequiredBranchId`. فرع أساسي واحد، ALL يرسل قائمة فارغة، وقيود حساب الذات و422 محفوظة. |
| 7. استقلال canRead عن showBranchFilter | جزئي | 9 و11 | منع القراءة من دون منح وتحميل الدليل الموسع عند الحاجة فقط | مكتمل | `useSalesAccess` و`useSalesBranches` و`useHistoryBranchLabels`. طلب نشط واحد عند فتح فاتورة عادية ولا استعلام عام عند فقد آخر فرع. |
| 8. تمرير فرع موظف الحساب إلى الحقول | مكتمل | — | تتبع بيانات الموظف المستهدف حتى القفل الموجود | موجود ومختبر | `employeesById` ثم `employeeDisplay.homeBranchId` ثم `lockedBranchIds` وصولًا إلى `UserFormFields`، واختبار الحساب في Chromium. |
| 9. ErpStage ورسالة التحقق وStageGate | مكتمل | — | إعادة اختبار الرد العددي وحدّ المرحلة | موجود ومختبر | `normalizers.test` و`capabilities.test` و`stageGate.test`. قبول 1 و2 و3 ورفض 4 والنص "3". الحد الأدنى للمبيعات 2. |
| 10. ERP_STAGES والعرض الديناميكي والتنقل | مكتمل | — | مراجعة العرض والحارس معًا | موجود ومختبر | `must be 1, 2, or 3` و`NodeRuntimeControl` و`AppShell.test` و`navItems.test` و`appRouter.test`. Stage 2 وStage 3 ومسارات القوائم والتفاصيل الستة. |
| 11. إعداد MSW وأولوية تجاوز الجلسة واسترجاع الافتراضي | مكتمل | — | تتبع القراءة والتحليل والبناء والاستعادة | موجود ومختبر | `salesHandlers.test` و`salesSeed`، رقم 3 والنص في الإعداد فقط، رفض غير المدعوم، أولوية الجلسة وإزالتها. |
| 12. الصلاحيات الفعلية والأدوار والانتقال بين المراحل | جزئي | 14 | تقييد محاكاة الجهاز بالفرع المسجل | مكتمل | `resolveMockUserForCapabilities` و`getExpectedRolePermissions` ومصفوفة السيناريوهات أدناه واختبار الدخول والتجديد. |
| 13. قصر sync:retry | مكتمل | — | مراجعة الفحص الفعلي والموك | موجود ومختبر | `permissions.test` و`salesHandlers.test`، Admin مع Cloud وALL فقط. رفض ASSIGNED والمحلي والصيدلي والكاشير. |
| 14. أسماء القدرات الفعلية وقبول الأسماء القديمة | مكتمل | — | مقارنة القيم بالخدمة ومعاينة المرحلة التالية | موجود ومختبر | `CanonicalCapabilitiesService` و`normalizers.test` و`salesHandlers.test`، قوائم نصية مفتوحة دون اشتراط أسماء حديثة لتسجيل الدخول. |
| 15. اختبارات المراحل والرفض والبيع والمرتجعات | جزئي | 14 | إضافة حالة متعدد الفروع على جهاز مسجل | مكتمل | الاختبارات الستة المطلوبة والتنقل والتجديد و`stage3-sales-compatibility`. تحقق من استمرار المبيعات في 2 و3 وحجبها في 1. |
| 16. رابط مباشر بكاش فارغ دون Topbar وRBAC | جزئي | 6 و11 | تدقيق المنح ودليل الأسماء للفروع المتوقفة | مكتمل | `SalesInvoicesPage.test` دون AppShell، طلب واحد للنشط وطلب إضافي للتاريخي، وإعادة تحميل في Chromium وملفا RBAC. |
| 17. فحوص الإغلاق والتسجيل | مكتمل | — | تشغيل مستقل بعد الإصلاح وتحديث هذا السجل | موجود ومختبر | نتائج E وقيود F. |

**مصفوفة 4.3** — مصدر صلاحيات الجلسة الفعلية هو رد الخادم. يبقى حساب التوقعات في الموك والاختبارات.

| السيناريو | نتيجة المراجعة |
| --- | --- |
| المرحلة 1 | بقيت الصلاحيات السابقة، وحُجبت مسارات البيع دون إضافة منح مشتريات. |
| المرحلة 2 التقليدية | في Cloud القراءات `products` و`inventory` و`sales` و`orders` و`returns` والكتابتان `configuration.products` و`configuration.reorder-rules`. بقيت مصفوفة المرحلة 2 الأصلية. |
| المرحلة 2 الانتقالية | بقيت القدرات 5 و2 والعرض Stage 2 رغم منح المشتريات الصريحة عند الدخول والتجديد. |
| المرحلة 3 على Cloud | أضيفت `suppliers` و`purchase-orders` للقراءة و`purchase-orders.drafts` للكتابة، فصار العدد 7 و3 وفق المعاينة. |
| المرحلة 3 على BranchLocal | قائمتان فارغتان مع استمرار البيع والمرتجعات المصرح بهما في فرع الجهاز. |
| الأدوار في الانتقال والمرحلة 3 | Admin يحصل في الرد المتوقع على `purchasing:read` و`purchasing:write` و`purchasing:admin`، والصيدلي على أول اثنتين، والكاشير على لا شيء منها. لم تُضف شاشات مشتريات. |

#### C. مراجعة الملفات

الفرع المحلي `stage3/omar_mashhour` عند `8546716` (Wave 3). لم نجد Commit للموجة الرابعة. استخدمنا `1db9d72` لتاريخ الخطة وHEAD لفصل التغييرات الجارية عن الموجات المدمجة. راجعنا الفرق والملفات الجديدة كاملة، وقارنّا النتيجة بنسخة التغييرات عند بدء المراجعة.

بدأت المراجعة بـ 53 ملفًا متتبعًا معدّلًا و4 جديدة. شملت الإصلاحات والتوثيق 28 ملفًا من الإجمالي النهائي، منها 5 ملفات قائمة لم تكن معدّلة في التسليم الأولي. انتهت بـ 58 معدّلًا و4 جديدة و0 محذوف و0 staged. الملفات الأربعة الجديدة كلها من التنفيذ الأولي. لم يظهر تعديل محلي خارج الفرونت أو تعديل جانبي يحتاج التراجع. لا يثبت Git هوية صاحب عمل غير مثبت، وحافظنا على ما سبق.

<details>
<summary>التغييرات السابقة ونتيجة المراجعة والإصلاح لكل ملف من الـ 62</summary>

| الملف من جذر الفرونت | التعديل السابق وسببه | نتيجة المراجعة | الإصلاح الإضافي |
| --- | --- | --- | --- |
| `16_FRONTEND_STAGE2_EXECUTION_WAVES.md` | سجل التسليم الأولي | استكمال المراجعة | أضيف التقرير المستقل وتحدّث صف الموجة |
| `src/features/inventory/hooks/useInventoryBranchState.ts` | دعم المخزون بدءًا من المرحلة 2 | يستمر في المرحلة 3 | — |
| `src/features/sales/components/invoices/InvoicesFilterBar.tsx` | تحديد طول بحث رقم الفاتورة | يطابق 40 حرفًا | — |
| `src/features/sales/components/invoices/SalesInvoiceDetailHeader.tsx` | إضافة تنبيه عمر الفاتورة | يستخدم الحد الزمني المشترك | — |
| `src/features/sales/components/orders/OrdersHistoryPanel.tsx` | مسح فلاتر السجل حسب نطاق الفروع | لا يعيد خيار الكل لمستخدم مقيّد | — |
| `src/features/sales/components/orders/PosStagingQueue.test.tsx` | اختبار مسار المسح اليدوي والقارئ ودمج التواريخ | فجوتان في حالات الإدخال والوحدات | اختبار البحث السريع والتحذير دون وحدة |
| `src/features/sales/components/orders/PosStagingQueue.tsx` | تمرير تاريخ العمل للصفوف عند وجود تاريخ انتهاء | الاستعلام مشروط | — |
| `src/features/sales/components/orders/PosStagingQueueRow.tsx` | تنبيه العبوة المنتهية | كان يختفي في حالات مبكرة | عرض التنبيه أثناء الانتظار والخطأ ودون وحدة مع التفاف النص |
| `src/features/sales/components/returns/CreateSalesReturnSection.tsx` | لم يتغير في التنفيذ الأول | فاتورة مختارة من فرع سابق | منع النموذج وإتاحة اختيار آخر |
| `src/features/sales/components/returns/ReturnInvoiceContextBar.tsx` | تنبيه في سياق الفاتورة المختارة | مطابق للمنتقي | — |
| `src/features/sales/components/returns/ReturnInvoicePicker.tsx` | إضافة البحث والفلتر والحالات الفارغة | التحكم بالكيبورد يعمل | — |
| `src/features/sales/components/returns/ReturnInvoicePickerRow.tsx` | عرض التنبيه وتعطيل الاختيار أثناء التحديث | الرابط القديم بقي متاحًا | تحويله إلى نص حتى استقرار النتائج |
| `src/features/sales/components/returns/ReturnInvoicePickerTable.tsx` | تمرير التاريخ وحالة الانتظار | تصل القيم لكل صف | — |
| `src/features/sales/components/returns/SalesReturnHeaderCard.tsx` | عرض اسم الفرع في تفاصيل المرتجع | الفرع المتوقف غير موجود في الدليل النشط | استخدام أسماء السجل التاريخي |
| `src/features/sales/components/returns/SalesReturnsFilterBar.tsx` | ضبط خيار كل الفروع | متاح لنطاق ALL | — |
| `src/features/sales/components/returns/SalesReturnsHistoryCard.tsx` | ربط الفروع المسموحة بفلاتر المرتجعات | نقص الأسماء التاريخية | جلب الأسماء المفقودة المصرح بها |
| `src/features/sales/hooks/usePosStagingQueue.ts` | توحيد بادئة GS1 والاحتفاظ بالتاريخ الأسبق | التباس البحث السريع بالمسح | طلب إرسال نموذج البحث للنص وتجاهل رد المسح بعد تبديل الحقل |
| `src/features/sales/hooks/useSalesInvoicesFilters.ts` | نطاق الفواتير وخطاف اختيار فاتورة المرتجع | ترقيم قديم وسياق قراءة ناقص | مشاركة useSalesHistoryPage وتمرير حالة الدليل والوصول |
| `src/features/sales/hooks/useSalesReturns.test.tsx` | محاذاة fixture رفض المهلة | الرسالة والحقل يطابقان 422 | — |
| `src/features/sales/hooks/useSalesReturnsHistoryFilters.ts` | قصر السجل على الفرع المسموح | العودة لفرع سابق أعادت رقم الصفحة | استخدام إعادة الترقيم المشتركة وتمرير حالة الدليل |
| `src/features/sales/pages/SalesInvoiceDetailPage.tsx` | فصل أسماء الفروع عن ظهور الفلتر | بقاء فاتورة وإجراء مرتجع من فرع سابق | فحص المنحة والفرع الحالي واسترجاع الاسم التاريخي |
| `src/features/sales/pages/SalesInvoicesPage.test.tsx` | اختبارات التاريخ والرابط البارد والصلاحيات | نقص في تبديل المنحة والتاريخي | اختبار فقد آخر فرع وسحب المنحة والفرع غير النشط وعدد طلبات الدليل |
| `src/features/sales/pages/SalesInvoicesPage.tsx` | ربط قائمة الفواتير بالنطاق | صلاحيات فارغة ودليل ناقص | تمرير canRead الآمن والأسماء التاريخية للجدول |
| `src/features/sales/pages/SalesOrderDetailPage.tsx` | لم يتغير في التنفيذ الأول | تفاصيل طلب مخزنة بعد سحب الفرع | حجب التفاصيل وضبط الكتابة على الفرع الفعلي |
| `src/features/sales/pages/SalesOrdersPage.test.tsx` | تغطية المسح والفروع المتعددة | تبديل المنحة غير ممثّل | اختبار سحب منحة طلب معروض |
| `src/features/sales/pages/SalesOrdersPage.tsx` | تقييد خيارات السجل وفصل فرع السلة | قراءة واسعة عند زوال آخر منحة | استخدام شرط الوصول الموحد |
| `src/features/sales/pages/SalesReturnDetailPage.tsx` | لم يتغير في التنفيذ الأول | بقاء عنوان المرتجع وبياناته | فحص المنحة قبل العرض وفتح التسوية |
| `src/features/sales/pages/SalesReturnsPage.test.tsx` | اختبارات المنتقي والتواريخ والفرع | نقص في الانتقال بين الحالات | تغطية الرابط القديم والترقيم وتبديل الفرع وسحب المنحة |
| `src/features/sales/pages/SalesReturnsPage.tsx` | تطبيق نطاق المرتجعات | احتمال الاعتماد على فرع قديم | اشتقاق الفرع وصلاحية القراءة بمسار واحد |
| `src/features/users/components/CreateUserFormModal.tsx` | إعادة استخدام تطبيق تغييرات الوصول | استمرار قفل الإنشاء | — |
| `src/features/users/components/EditUserFormFields.tsx` | تمرير القفل ورسالة الفرع | الحاجة لتوضيح حالة عدم النشاط | توضيح شرط النشاط والنطاق |
| `src/features/users/components/EditUserFormModal.tsx` | تثبيت الفرع في النموذج وPATCH | فرع غير نشط وفقد اختيار يدوي | التحقق من الدليل النشط والاحتفاظ باختيارات التعديل عند تبديل النطاق |
| `src/features/users/hooks/useUsersPageState.ts` | استخراج فرع الموظف المستهدف | المصدر employeesById دون طلب إضافي | — |
| `src/features/users/pages/UsersPage.test.tsx` | اختبار القفل والطلب والفلترة | تغطية ناقصة لعدم النشاط والتبديل | رفض الحفظ واختبار الاحتفاظ بالاختيارات |
| `src/features/users/schemas/userSchema.ts` | توحيد تطبيق تغييرات الوصول وتثبيت الفرع بالطلب | لا تكرار للفرع الأساسي | — |
| `src/layouts/AppShell.test.tsx` | اختبار شارة المرحلة | 2 و3 ديناميكيًا | — |
| `src/layouts/NodeRuntimeControl.tsx` | عرض المرحلة الفعلية من 2 فصاعدًا | المرحلة 1 بلا شارة مبيعات | — |
| `src/layouts/navItems.test.ts` | اختبار التنقل عبر المرحلتين | استمرار الحجب دون المنحة | — |
| `src/lib/api/catalogInventoryNormalizers.test.ts` | لم يتغير في التنفيذ الأول | تاريخ تقويمي مستحيل | إضافة اختبار رفض تاريخ دفعة غير صالح |
| `src/lib/api/catalogInventoryNormalizers.ts` | التحقق من تاريخ نتيجة المسح | تاريخ الدفعة المطابقة مرّ كنص | إعادة استخدام validateCalendarDay مع حفظ null |
| `src/lib/api/normalizers.test.ts` | توسيع اختبارات الأنواع والرد الانتقالي | رفض 4 والنص الرقمي مستمر | — |
| `src/lib/api/normalizers.ts` | توسيع ERP_STAGES ورسالة الخطأ | يطابق النوع العددي | — |
| `src/lib/api/salesDateRange.ts` | حد يوم العمل ونافذة 14 يومًا | اختبار الصيف والشتاء وحدود اليوم | — |
| `src/lib/auth/capabilities.ts` | تحديث وصف المرحلة في العميل | لا تغيير لنقل الطلبات | — |
| `src/lib/auth/permissions.ts` | توقعات المرحلة 3 وقيد sync:retry | بقيت الصلاحيات الحقيقية من الخادم | — |
| `src/mocks/branchHandlers.ts` | مشاركة تاريخ المؤسسة مع الموك | المصدر موحد | — |
| `src/mocks/salesHandlers.test.ts` | اختبارات البيئة والأدوار والقدرات | عدم اختبار ASSIGNED المحلي المتعدد | تغطية التقاطع مع فرع الجهاز للمرحلتين 2 و3 |
| `src/mocks/salesHandlers.ts` | مطابقة رسالة انتهاء المهلة مع الخادم | الحقل invoice_id | — |
| `src/mocks/salesSeed.ts` | الإعداد والتجاوز والمنح وأسماء القدرات | المنح المتعددة تسربت إلى محاكاة الجهاز | تقييد المنح بفرع التسجيل |
| `src/test/apiClientRefresh.test.ts` | اختبار رد التجديد الانتقالي | يحفظ المرحلة 2 والمنح الفعلية | — |
| `src/test/appRouter.test.tsx` | توسيع اختبارات مسارات البيع | قوائم وتفاصيل محلية وقراءة Cloud | — |
| `src/test/capabilities.test.tsx` | اختبار رد الخادم في 3 | قبول العددي ورفض غير المدعوم | — |
| `src/test/permissions.test.ts` | اختبار صلاحيات الأدوار والمزامنة | تغطية المنح والسياقات | — |
| `src/test/stageGate.test.tsx` | اختبار حد المرحلة للمبيعات | 2 و3 مسموحان مع المنحة | — |
| `src/types/api.ts` | توسيع ErpStage اليدوي | لا تغيير للمولدات | — |
| `tests/e2e/branches-employees-users.spec.ts` | تأكيد القفل والنتيجة بعد حفظ الحساب | تم التحقق في Chromium | — |
| `tests/e2e/helpers/salesStage2.ts` | السماح بقيمة 3 في مساعد الاختبار | يخدم المراحل الثلاث | — |
| `src/features/sales/components/invoices/ReturnWindowHint.tsx` | جديد لتوحيد تنبيه المرتجع | مشترك بين المنتقي والتفاصيل والسياق | — |
| `src/features/sales/hooks/useSalesBranches.ts` | جديد لتوحيد نطاق الفرع والدليل | نقص في انعدام المنح والسجل التاريخي | فصل التحقق عن جلب الدليل وإضافة جلب تاريخي مشروط |
| `src/features/sales/hooks/useSalesBusinessDate.ts` | جديد لتوحيد تاريخ العمل وتحديثه | تنظيف المؤقت واستخدام بيانات لوحة المتابعة | — |
| `tests/e2e/stage3-sales-compatibility.spec.ts` | جديد لتغطية البيع في المرحلة 3 | اختباران محلي وسحابي دون مشتريات | — |
| `src/features/users/components/UserFormFields.tsx` | لم يتغير في التنفيذ الأول | قص وصف النطاق في الحقل المشترك | زيادة حصة الحقل من عرض الصف دون تغيير القيم |

</details>

#### D. المشكلات وأولوياتها

حصرنا المشكلات حسب السلوك المتأثر. تُعدّ حماية كل شاشة تفاصيل مشكلة مستقلة لأن لكل واحدة بوابة عرض مختلفة واختبارًا مستقلًا. التوزيع 0 Critical و6 High و7 Medium و2 Low. جميعها عولجت.

| رقم | الأولوية | السبب والأثر | الإصلاح |
| --- | --- | --- | --- |
| 1 | Medium | التوقيت وحده كان يحوّل كتابة اسم دواء سريعًا مع Enter إلى مسح | التحقق من شكل الباركود داخل حقل البحث وإرسال النص عبر مساره المعتاد. تجاهل رد المسح بعد زوال الحقل. |
| 2 | High | الخروج المبكر أثناء تحميل الوحدات أو فشلها أو غياب وحدة للبيع كان يخفي تحذير العبوة المنتهية | إظهار التنبيه المقروء مستقلًا عن حالة الوحدة، مع إبقاء تأخير مؤشر التحميل. |
| 3 | Medium | تاريخ دفعة مثل 30 فبراير كان يشارك في المقارنة كنص صالح | التحقق من صلاحية اليوم قبل المقارنة والحفاظ على null. |
| 4 | Medium | ظل رابط نتيجة سابقة نشطًا أثناء انتظار بحث جديد رغم تعطيل اختيارها | إظهار الرقم كنص حتى تطابق النتائج مع البحث. |
| 5 | High | بقاء نموذج إنشاء مرتجع فاتورة مختارة من الرابط بعد تغيّر فرع الجهاز | مقارنة فرع الفاتورة بالفرع الحالي قبل بناء النموذج وإتاحة اختيار بديل. |
| 6 | High | تفاصيل فاتورة مخزنة وإجراء المرتجع ظلا ظاهرين بعد سحب منحة الفرع | فحص المنحة قبل العرض وقصر الإنشاء على الفرع الحالي. |
| 7 | High | تفاصيل طلب مخزنة بقيت معروضة بعد تغيّر المنحة | حماية العرض والكتابة عند تغيّر سياق الفرع. |
| 8 | High | عنوان المرتجع وتفاصيله قد يظلان بعد سحب الفرع رغم حماية التسوية | ربط العنوان والبيانات والتسوية بالمنحة الحالية. |
| 9 | High | غياب آخر فرع في ASSIGNED قد يحوّل القراءة إلى طلب دون branch_id | منع القراءة وإظهار رفض الوصول عند انعدام الفروع، مع استمرار ALL. |
| 10 | Low | العودة من فرع ب إلى فرع أ أعادت الصفحة الثانية السابقة | إعادة الترقيم عند كل تغيّر فعلي في نطاق الفلتر. |
| 11 | Medium | غياب الفرع المتوقف من الدليل النشط أظهر معرفًا مختصرًا لسجل تاريخي مصرح به | طلب include_inactive عند فقد اسم مصرح به فقط دون إضافته لاختيارات البيع. |
| 12 | Medium | السماح بحفظ نموذج يضم فرعًا أساسيًا متوقفًا يعرض المستخدم لرفض التحديث | فحص النشاط والنطاق وإظهار السبب قبل الإرسال. |
| 13 | Medium | التنقل من ASSIGNED إلى ALL ثم العودة أعاد الاختيارات الأصلية وأفقد المستخدم تعديلاته | حفظ الاختيارات المؤقتة وتطبيع الطلب حسب النطاق النهائي. |
| 14 | Medium | محاكاة موظف متعدد الفروع على BranchLocal أبقت فروعًا خارج الجهاز | تقاطع المنح مع فرع التسجيل في المرحلتين 2 و3. |
| 15 | Low | عرض عمود النطاق كان يقص آخر كلمة في نموذج الحساب المشترك | إعادة توزيع عرض العمودين وإعادة فحص الإنشاء والتعديل. |

**حدود الأثر** — المشكلات 5–9 تخص البيانات المخزنة أو الطلبات والإجراءات التي يتيحها العميل. لم يثبت أن الخادم قبل عملية غير مصرح بها. لم نغيّر سياسة الخصم أو الإرجاع أو سلطة الخادم.

#### E. نتائج التحقق بعد الإصلاح

| الفحص | النتيجة | التفاصيل |
| --- | --- | --- |
| مستهدف | ناجح | 421/421 في 24 ملفًا، ضمن الاختبارات الكاملة. |
| Build | ناجح | `npm run build`، نجح TypeScript وVite. تحذير حجم الحزمة الرئيسية 1,325.01 kB قبل gzip. |
| Lint | ناجح | `npm run lint` دون أخطاء ESLint. نجح Prettier على 61 ملف TS وTSX متأثرًا. |
| Unit Tests | ناجح | 258 اختبارًا في 20 ملفًا معزولًا حسب التصنيف أدناه. |
| Integration Tests ومكوّنات | ناجح | 705 اختبارات في 66 ملفًا. إجمالي `npm run test` هو 963/963 في 86 ملفًا، دون فشل أو تخطٍّ. |
| E2E Tests | ناجح محليًا | 21/21 في Chromium وMSW في 7 ملفات، دون إعادة تلقائية. نجح `tsc -p tsconfig.e2e.json --noEmit`. |
| فحص بصري | ناجح ضمن سطح المكتب | فحص المنتقي وتفاصيل الفاتورة والعبوة المنتهية وإنشاء الحساب وتعديله عند 1180×900 و1440×900. لا تجاوز أفقي للصفحة أو استثناءات غير معالجة. Space للفلتر وEnter للمسح وEscape للنافذة. |
| Contract Compliance | مطابق لنطاق الفرونت محليًا | فحص عقدَي OpenAPI وتنفيذ الخدمات والملاحظات في F. |
| Architecture Compliance | ناجح | لا عميل API أو Store أو Query Keys بديلة. استخدام الواجهة العامة للفروع والعميل المشترك. ملفات واجهة الإنتاج المعدلة لا تتجاوز 150 سطرًا. |
| Regression Review | ناجح بالاختبارات المذكورة | مراجعة مستهلكي normalizers والمخزون، البحث، تاريخ العمل، الصلاحيات، الإنشاء والتعديل، التنقل والتجديد، البيع والدفع والتسوية والمرتجعات. |
| Git Diff Review | ناجح | `git status -sb` و`git diff --stat` و`git diff` و`git diff --cached` و`git ls-files --others --exclude-standard` و`git diff --check` وفحص staged. لا حذف أو تعديل خارج الفرونت. |

يعرض Vitest تشغيلًا موحّدًا. قسمنا ملفات نتيجة JSON لشرح النطاق. تضم فئة التكامل والمكوّنات الملفات التي تشير مباشرة إلى MSW أو خادم الاختبار أو React Testing Library أو renderWithProviders أو TanStack Query. باقي الملفات ضمن الفئة المعزولة. هذا تقسيم للملفات وقد يجمع الملف حالات من النوعين. لم نقس نسبة تغطية الأسطر لغياب مزود التغطية المحلي. أضفنا 11 حالة مستقلة ووسّعنا اختبارات قائمة. لم نعطّل اختبارًا أو نرفع مهلة لتمرير الفحوص.

شملت جولات إثبات العيوب 8 حالات فاشلة من 112، ثم 3 من 5 مختارة، وحالة الفرع المتوقف. أثناء الإصلاح كشف اختبار قديم ظهور مؤشر الوحدات قبل مرور 150ms فاستعدنا التأخير. صُحّح اختبار رفض عرض الطلب ليتحقق من حالة الرفض الفعلية واختفاء البيانات بدل افتراض دور alert. أعدنا تشغيل الفحوص بعد آخر تعديل مرئي. اختبارات استعادة الجلسة تتعمّد محاكاة أخطاء الشبكة و503.

ملفات المتصفح هي `rbac-matrix` و`stage2-rbac-runtime` و`branches-employees-users` و`stage2-returns` و`stage2-pos-checkout` و`stage2-final-integration` و`stage3-sales-compatibility`. استُخدم اتصال محلي فقط. فُحصت الفاتورة الجديدة بعد الدفع مباشرة وأعيد تحميل فاتورة تاريخية ثابتة لأن كتابات MSW مؤقتة.

**تتبّع الطلب والعودة للواجهة**

- يمر الإدخال عبر `usePosBarcodeLookup` و`resolveBarcode` إلى GET `/api/v1/products/resolve-barcode` بمعاملَي code وbranch_id، ثم `normalizeResolvedBarcode` و`normalizeInventoryBatch` وصف الانتظار. يبقى أقرب تاريخ عند اختلاف العبوة والدفعة أو دمج عبوات.
- يشترك المنتقي والقائمة في `useSalesInvoicesQuery` و`salesKeys` و`listSalesInvoices` مع GET `/api/v1/sales-invoices` والصفحات التي تبدأ من 1. يقيّد `keepPreviousDataForSameBranch` البيانات المؤقتة بالفرع نفسه. يمر الرد عبر `normalizeSalesInvoiceSummary` ثم يعرض المنتقي النتيجة أو الفراغ أو الخطأ وإعادة المحاولة. يُحمّل GET `/api/v1/sales-invoices/{id}` التفاصيل ويستمر التحقق النهائي عند POST `/api/v1/sales-returns` مع مسار عدم تكرار العملية وتحديث الكاش الموجود.
- يستخدم `useAllBranchesQuery` دليل GET `/api/v1/branches` المشترك مع فصل طلب include_inactive عن قائمة الفروع النشطة. يمر حفظ الحساب عبر `usePatchUserMutation` و`patchUser` وPATCH `/api/v1/users/{id}` ثم `parseSingleUser` وتحديث بيانات المستخدم. لم نغيّر الرؤوس أو قواعد إعادة المحاولة أو مفاتيح العمليات.
- يقرأ العميل GET `/api/v1/canonical/capabilities` ويتحقق من رقم المرحلة دون إغلاق قائمة أسماء القدرات. تظل المنح الفعلية من جلسة الدخول والتجديد مصدر القرار مع قيود الدور والفرع والـ Runtime.

#### F. ملاحظات منفصلة وحدود التحقق

- **الباك إند** — يفرض `UserService` تضمين الفرع الأساسي صراحة في الإنشاء. يتحقق `ValidateBranchesAsync` عند التحديث من الفروع النشطة وغيرها من القيود ولم نجد شرطًا صريحًا مماثلًا للفرع الأساسي في PATCH. يحافظ الفرونت عليه عند ASSIGNED. يُوصى بالفحص نفسه على الخادم لحماية بقية العملاء. لم نثبت قبول طلب مخالف على خادم حي.
- **العقود** — أحصينا 76 عملية في YAML و84 في JSON للباك إند. لا تخص العمليات الثماني الإضافية تنفيذ هذه الموجة. لم نجد اختلافًا في بنية النماذج الثمانية المقارنة `CurrentUserDto` و`CanonicalCapabilitiesDto` و`UserDto` و`UpdateUserRequest` و`ResolvedBarcodeDto` و`SalesInvoiceDto` و`DashboardOverviewDto` و`OrganizationDto`. يوجد اختلاف في توثيق 403 على GET /branches، فهو مذكور في JSON فقط. لم نغيّر العقود أو الأنواع المولّدة.
- **التاريخ** — يعالج `SalesReturnPolicyEvaluator` الإرجاع بتوقيت المؤسسة بعد اليوم الرابع عشر. لا يعرّف `CurrentUserDto` حقل time_zone_id. نقرأ as_of_business_date عند توفره ونستخدم توقيت التهيئة الافتراضي Africa/Cairo لتقدير الحد الزمني، وتاريخ الجهاز بهذا التوقيت عند فشل الاستعلام. قد يختلف الحد لمنظمة بتوقيت آخر. يمكن إلغاء الفلتر ولا يمنع التنبيه الإرسال، ويظل رفض 422 للخادم.
- **التحقق الحي** — لم يقبل المنفذان المحليان 5001 و5002 الاتصال لقراءة قدرات Cloud وBranchLocal. لذلك لم نتحقق من الدخول والتجديد والكتابة على خادم حي. تعلن الخدمة المحلية في المصدر المرحلة 2، وتظهر منح مشتريات في IdentityScopeCatalog، أما رد المرحلة 3 فاختُبر وفق المعاينة في MSW. استُخدمت محاكاة الإدخال المتتابع بدل قارئ مادي، ولم تُستخدم بيانات تشغيلية.
- **سابق وخارج النطاق** — تحذير Vite بشأن حجم الحزمة وتحذير إعداد npm الخاص بالوكيل. لم نغير إعدادات المشروع. اقتصر الفحص البصري على عرضَي سطح المكتب المذكورين. لم نشغّل بقية مواصفات المتصفح غير المرتبطة بالموجة.
- **متابعة** — تكرار فحص الرابط المباشر وعدد طلبات دليل الفروع بعد تغيير Topbar في Wave 7، وقصر عرض المرحلة حينها على التطوير. إعادة التحقق الحي عند إتاحة الخادمين والعقد النهائي للمرحلة الثالثة.

#### G. القرار النهائي

**APPROVED WITH LIMITATIONS** لنطاق Wave 4 في الفرونت. اكتملت البنود محليًا مع بقاء حدود التحقق الحي وتقدير توقيت المؤسسة المذكورة أعلاه. لم يبدأ تنفيذ أي موجة تالية.

### تسليم Wave 5 — الخط والهوية والمكوّنات المشتركة · 14 ديسمبر 2026

**النطاق** — 14 بندًا في 5.1 و5.2 وشروط الإغلاق، بما فيها التفاصيل المطوية. بدأت من `980dfcb` على `stage3/omar_mashhour` بشجرة نظيفة. راجعت فرق المشروع المحلي عن `1db9d72` وقارنت العمليات الـ76 في YAML بالـ84 في عقد الباك إند. لا تغيير في الطلبات أو الردود أو الصلاحيات أو الكاش أو ملفات التوليد. بقي `expected_on` خارج قيود التاريخ في هذه الموجة.

| الجزء | الموجود والتعديل ودليل السلوك |
| --- | --- |
| الخط والهوية | كان المرجع إلى الأيقونة موجودًا دون ملف، والخط يعتمد على الجهاز. أضفت Inter Variable قبل CSS، وملف SVG واحدًا للشعار والأيقونة، وعنوان البداية والعناوين الديناميكية للمسارات وللتفاصيل. غلاف الراوتر يشمل الشاشات خارج AppShell. حافظت على تمرير المسارات للصفحات. |
| النسخ | عمّمت سلوك نسخ رمز التفعيل على SKU وأرقام الطلب والفاتورة والمرتجع. تحققنا من القيمة، وتأكيد 1.5 ثانية، وتعذّر الوصول للحافظة أو رفضها، وظهور أزرار التفاصيل بعد تسجيل دخول MSW فعلي للمستخدم التجريبي. |
| عناصر العرض | عدّلت رموز الخطوط إلى 13 و12 و11 و10.5 بكسل ونصف القطر إلى 7. أضفت مقياس 23 و20 بكسل. حدّثت Card وSelect وTabs وBadge وTable وPagination وEmptyState في مواضعها وحافظت على Page 1 وPage 2. شاركت أحجام Button الأربعة مع الروابط في المواضع الـ13 وإجراءات جداول المبيعات. |
| النوافذ | حافظت على md افتراضيًا، وطبّقت sm للتأكيدات وlg للنماذج الواسعة وxl للسجل. اختبرت أحجام النوافذ الأربعة وأولوية data-autofocus وتجاوز العناصر غير المتاحة وحصر Tab وShift+Tab والإغلاق بـEscape واستعادة التركيز. |
| الحقول | أضفت كشف كلمة المرور وإخفاءها والمسح الاختياري لعشرة حقول بحث وباركود. اكتفى منتقي الكتالوج بزر مسح واحد يعيد التركيز. يراعي اختصار / الحقول القابلة للتحرير والنوافذ والدفعات السريعة للماسح بما فيها شرطة داخل رقم التشغيلة. بقيت حقول الإدخال العادية دون زر مسح. |
| الصفوف | تم تصغير المفاتيح في صفوف المنتج والوحدة والفرع والموظف والمستخدم والموقع مع بقاء أسماء قارئ الشاشة وتسميات النماذج والفلاتر. انتقل مفتاح الموقع للحالة واتّحدت محاذاة الإجراءات في سطر واحد. بقيت التصنيفات بجوار جدول المنتجات عند 1180 و1280 بكسل، مع التفاف الفلاتر وتمرير الجدول داخل البطاقة على العرض الضيق. |
| التواريخ | اشتركت فلاتر الطلبات والفواتير والمرتجعات والسجل في حدود البداية والنهاية واليوم المحلي ومنع إرسال القيم المخالفة. أعدت استخدام صيغة تاريخ التعيين وأضفت حد التصنيع في الحقل والتحقق. بقيت الصلاحية وفلتر قرب الانتهاء دون حد اليوم، وبقي تحويل UTC وتاريخ عمل المؤسسة كما هما. |

**الملفات المتأثرة** — 101 ملف قائم بالإضافة إلى هذا السجل و12 ملفًا جديدًا. يفصل الجدول المسارات حسب المجلد. الإضافات الجديدة بعلامة +.

| المجلد | الملفات |
| --- | --- |
| `.` | `index.html`، `package-lock.json`، `package.json` |
| `public` | + `favicon.svg` |
| `src/components/ui` | `Badge.tsx`، `Button.tsx`، `Card.tsx`، + `CopyButton.test.tsx`، + `CopyButton.tsx`، `EmptyState.tsx`، + `ForgeErpLogo.tsx`، + `Input.test.tsx`، `Input.tsx`، `Modal.test.tsx`، `Modal.tsx`، `PageHeading.tsx`، `Pagination.tsx`، `Select.tsx`، `Table.tsx`، `Tabs.tsx`، `Toggle.test.tsx`، `Toggle.tsx`، + `buttonStyles.ts`، + `modalFocus.ts` |
| `src/features/auth/pages` | `LoginPage.tsx` |
| `src/features/branches/components` | `ActivateLocalNodeEnrolledCard.tsx`، `ActivateLocalNodeSuccessCard.tsx`، `BranchFormModal.tsx`، `BranchTableRow.tsx`، `BranchesFilterBar.tsx`، `BranchesTable.tsx`، `EnrollmentTokenModal.tsx` |
| `src/features/branches/pages` | `BranchEnrollmentPage.tsx` |
| `src/features/employees/components` | `EmployeeDeactivateConfirmModal.tsx`، `EmployeeFormFields.tsx`، `EmployeeFormModal.tsx`، `EmployeeTableRow.tsx`، `EmployeesFilterBar.tsx`، `EmployeesTable.tsx` |
| `src/features/employees/schemas` | `employeeSchema.ts` |
| `src/features/errors/pages` | `ForbiddenPage.tsx`، `NotFoundPage.tsx` |
| `src/features/inventory/components` | `AdjustmentBarcodeScanBar.tsx`، `AdjustmentLineRow.tsx`، `AdjustmentsAndLedger.test.tsx`، `LedgerHistoryTab.tsx`، `LedgerTxnDetailModal.tsx`، `LedgerTxnTableRow.tsx`، `LocationTableRow.tsx`، `StockBalancesFilterBar.tsx`، `StorageLocationsTab.tsx` |
| `src/features/inventory/hooks` | `useInventoryBranchState.ts`، `useLedgerHistoryState.ts` |
| `src/features/inventory/schemas` | `inventoryAdjustmentSchema.ts`، `inventorySchemas.test.ts` |
| `src/features/products/components` | `CategoryTreeNode.tsx`، `CategoryTreePanel.tsx`، `CreateProductModal.tsx`، `EditProductModal.tsx`، `ProductDetailsHeader.tsx`، `ProductDetailsView.tsx`، `ProductTableRow.tsx`، `ProductUomFormBody.tsx`، `ProductUomTableRow.tsx`، `ProductUomsTab.tsx`، `ProductsCatalogView.tsx`، `ProductsFilterBar.tsx`، `ProductsTable.tsx` |
| `src/features/sales/components/checkout` | `CheckoutModalFooter.tsx` |
| `src/features/sales/components/invoices` | `InvoicesFilterBar.tsx`، `SalesInvoiceDetailHeader.tsx`، `SalesInvoiceErrorState.tsx`، `SalesInvoiceRow.tsx`، `SalesInvoicesHeader.tsx`، `SalesInvoicesTable.tsx` |
| `src/features/sales/components/orders` | `CancelOrderModal.tsx`، `CatalogProductPicker.tsx`، `OrderDetailStateView.tsx`، `OrdersFilterBar.tsx`، `OrdersTableRow.tsx` |
| `src/features/sales/components/returns` | `ReturnInvoicePicker.tsx`، `ReturnInvoicePickerRow.tsx`، `SalesReturnTableRow.tsx`، `SalesReturnsFilterBar.tsx` |
| `src/features/sales/pages` | `SalesInvoicesPage.test.tsx`، `SalesOrderDetailPage.tsx`، `SalesOrdersPage.test.tsx`، `SalesReturnDetailPage.tsx`، `SalesReturnsPage.test.tsx` |
| `src/features/users/components` | `ResetPasswordModal.tsx`، `RevokeSessionsModal.tsx`، `UserFormModalShell.tsx`، `UserTableRow.tsx`، `UsersFilterBar.tsx`، `UsersTable.tsx` |
| `src/hooks` | `useBarcodeScanner.test.ts`، `useBarcodeScanner.ts`، + `useDocumentTitle.ts`، + `useSearchShortcut.ts` |
| `src/layouts` | `AppShell.tsx`، + `RouteTitle.tsx`، `Sidebar.tsx`، `TerminalSettings.tsx`، `Topbar.tsx` |
| `src/lib` | + `dateUtils.ts` |
| `src` | `main.tsx` |
| `src/routes` | `StageGate.tsx`، `router.tsx` |
| `src/styles` | `main.css` |
| `src/test` | `appRouter.test.tsx` |
| `tests/e2e/helpers` | `formFillers.ts`، `session.ts` |
| `tests/e2e` | + `shared-controls.spec.ts` |

تجنبت تكرار الشعار والنسخ وأنماط الروابط وحساب التواريخ بفصلها في وحدات مشتركة. يفصل `modalFocus` قواعد التركيز عن عرض النافذة، ويفصل `useSearchShortcut` اختصار الصفحة عن الماسح. يستخدم `RouteTitle` وواجهة تفاصيل المنتج `useDocumentTitle` لتحديث العنوان واستعادته. غطت ملفات الاختبار الجديدة حالات الحقول والنسخ وتشغيل الخط والبحث في المتصفح.

**نتائج التحقق**

| الفحص | النتيجة |
| --- | --- |
| الاختبارات المستهدفة | 292/292 في 27 ملفًا بعد إصلاح إعداد جلستي الاختبار لمسارات المبيعات في المرحلتين 2 و3. كانت حالة المستخدم وحدها تسمح برؤية رابط الرجوع من شاشة خطأ دون تحميل المستند. بعد تعديل التخطيط أعيد تشغيل 106/106 في 15 ملفًا. |
| `npm run build` | ناجح، تحققنا من الأيقونة والعنوان وسبعة ملفات WOFF2 محلية دون عناوين خطوط خارجية في CSS المبني. حذّر Vite من حجم حزمة JavaScript الرئيسية 1,331.95 kB قبل gzip وأظهر ملحوظة عن زمن إضافات البناء. |
| `npm run lint` | ناجح، دون أخطاء أو تحذيرات ESLint. |
| `npm run test` | 977/977 في 88 ملفًا خلال 81.79 ثانية، وتشمل المجموعة المستهدفة. |
| المتصفح | نجح TypeScript الخاص بالمتصفح ونجحت 51/51 في Chromium مع MSW خلال 2.4m دون إعادة محاولة تلقائية. في التشغيل الأول نجح 49/51. أعدنا تخطيط العمودين بعد فشل اختبار موضع التصنيفات وحدّدنا رابط المنتجات بالاسم الكامل. كشف اختبار العرض ضيق مساحة الكتابة فعدّلنا عرض فلتر التصنيف. نجحت بعدها 5/5 مستهدفة قبل إعادة المجموعة الكاملة. تأكد تشغيل الخط محليًا على BranchLocal مع حظر الاتصالات الخارجية. |
| الفحص البصري | 1180 و1250 و1600 بارتفاع 900 للدخول والمنتجات وتفاصيل المنتج والمستخدمين وتعديل الحساب والفواتير وتفاصيل حركة المخزون. بعد ضبط ضيق البحث والإجراءات لم يتجاوز عرض المستند عرض الشاشة ولم تظهر أخطاء JavaScript. المقياس 20 و20 و23 بكسل على الترتيب. ظهر خط Inter Variable من أصل التطبيق المحلي. |
| المعمارية والتنسيق | Prettier على 112 ملفًا و`git diff --check` ناجحان. مكوّنات العرض المعدلة ضمن 150 سطرًا. ملف إعداد الراوتر السابق أطول من ذلك، وأضيف له غلاف عناوين دون إعادة تنظيم المسارات. |

**القيود والمتابعة** — تعذر الاتصال بخادمي Cloud وBranchLocal المحليين على 5001 و5002 عند فحص capabilities، فاستُخدم MSW. بقي التحقق الحي معلّقًا. احتاج تثبيت Inter إلى `--legacy-peer-deps` بسبب تعارض سابق بين TypeScript وopenapi-typescript. أبلغ npm عن إزالة 136 عنصرًا محليًا من node_modules أثناء التثبيت، ونجح `npm ls --depth=0` بعده. اقتصرت تغييرات التبعيات المتتبّعة على Inter. بقي تطبيق المقياس على البطاقات وربط التركيز بمبلغ الدفع وإدراج الشعار في الصفحة العامة لموجاتها المقررة. لم تُنفّذ مشتريات أو أعمال موجة لاحقة.

#### مراجعة مستقلة لتسليم Wave 5 · 14 ديسمبر 2026

**A. الخلاصة** — النتيجة الأحدث هي **APPROVED WITH LIMITATIONS**. فُحصت 14 خانة مع الأمثلة والتفاصيل المطوية. عند بدء المراجعة تحقّق 7 بنود، واحتاج 6 إلى استكمال، واحتوى بند التواريخ على سلوك خاطئ. أصلحت المراجعة 9 مشكلات، وبقي 0 عيب معروف قابل للإصلاح في نطاق الواجهة. تحققت البنود الـ14 محليًا. لا تشمل هذه النتيجة تشغيل الخادمين الحقيقيين.

**B. مطابقة المتطلبات**

يشير «موجود ومختبر» إلى Already Implemented and Verified، و«جزئي» إلى Partially Implemented، و«خاطئ» إلى Incorrectly Implemented، و«مكتمل» إلى Fully Implemented. يحسب الجدول كل خانة مرة، وقد تمس المشكلة الواحدة أكثر من خانة. لم يظهر بند مفقود بالكامل أو متعذر التنفيذ محليًا.

| المتطلب | الحالة قبل المراجعة | المشكلة المكتشفة | الإصلاح | الحالة النهائية | دليل التحقق |
| --- | --- | --- | --- | --- | --- |
| 1. Inter محلي قبل CSS | موجود ومختبر | — | — | موجود ومختبر | الإصدار 5.3.2 في القفل، تطابق Inter Variable مع font-sans، 7 ملفات WOFF2 في البناء وطلب الخط من نفس الأصل داخل BranchLocal مع حجب الخارج. |
| 2. أيقونة وعناوين المسارات والتفاصيل | موجود ومختبر | — | — | موجود ومختبر | تطابق الأيقونة المبنية وعنوان ForgeERP — Pharmacy Operations. يغطي RouteTitle مع useDocumentTitle المسارات داخل الغلاف وخارجه. اختبر appRouter عناوين المبيعات، وChromium تفاصيل المنتج ثم الرجوع. |
| 3. مقاسات النص والحواف والمقياس | موجود ومختبر | — | — | موجود ومختبر | body وbody-sm وcaption وmicro بالقيم 13 و12 و11 و10.5، وradius-sm بقيمة 7. المقياس بارتفاع سطر 1.2 ووزن 700 وتباعد ‎-0.02em، وقياسات المتصفح 20 و20 و23 بكسل. |
| 4. هوية موحدة | موجود ومختبر | — | — | موجود ومختبر | نفس SVG وشعار ForgeERP وPharmacy Suite في القائمة والدخول، 32 و40 بكسل ودعم الصورة المنفردة عند compact. استخدام الصفحة العامة يتبع Wave 10. |
| 5. نسخ الأرقام وSKU | جزئي | تأكيد قديم عند تغيّر القيمة أو بدء محاولة ثانية | حصر حالة كل قيمة داخل CopyAction وإهمال النتائج المتأخرة | مكتمل | زر 14 بكسل باسم واضح، تأكيد 1500ms، اختبارات تغيّر القيمة والرفض وغياب الحافظة، وفحص مواضع الفاتورة والطلب والمرتجع والمنتج ورمز التفعيل. |
| 6. الأزرار والروابط والبطاقات والجداول وبقية العناصر | جزئي | تنقل التبويبات واتجاه استيراد الحارس | تنقل يدوي وفصل العرض | مكتمل | buttonVariants للأحجام الأربعة وmd افتراضي وللمواضع الـ13 وإجراءات جداول المبيعات. تحقق تدرج Add product وAdd category، وظلال الحقول والشارات والرؤوس والأرقام. ظل SKU قابلاً للتحديد في Chromium. |
| 7. أحجام النوافذ وحصر التركيز | جزئي | أولوية خاطئة للهدف غير المتاح | فحص العلامة وحالة الهدف | مكتمل | 17 نافذة، منها 4 sm و5 md افتراضي و7 lg وواحدة xl، بعروض قصوى 448 و512 و672 و896. اختبارات Tab وShift+Tab وEscape والاستعادة. تحقق عرض حركة المخزون في Chromium. |
| 8. المسح والبحث وكلمة المرور والماسح | جزئي | تعارض الشرطة مع دفعة سريعة وطلبات GUID ناقص | توقيت موحد وفحص الفلتر قبل الاستعلام | مكتمل | 10 حقول بحث وباركود، زر واحد في المنتقي، استعادة التركيز، لا مسح للسعر أو الكمية أو كلمة المرور. Input وuseBarcodeScanner وSalesReturnsPage وChromium غطت التحرير والماسح والكشف والإخفاء دون إرسال. |
| 9. صفوف الحالة والإجراءات | موجود ومختبر | — | — | موجود ومختبر | الصفوف الستة، مفتاح الموقع بجوار الشارة، وإجراءات المستخدم الثلاثة بأسمائها. اختبارات الصفوف واللقطات ومحاذاة View وEdit بعد التمرير الأفقي داخل بطاقة المنتجات. |
| 10. From ≤ To ≤ Today والتواريخ المسموحة | خاطئ | فترات سريعة تتخطى اليوم المحلي وفقد جزء من آخر ثانية واختلاف المحاكاة | تقييد نقطة البدء الزمنية وتوحيد الدقة والتحقق في MSW | مكتمل | historyDateFields في الطلبات والفواتير والمرتجعات والسجل. اليوم حد للتعيين والتصنيع، وبقي expires_on وexpiring_before وexpected_on دون حد اليوم. اختبر عبور الأسبوع والشهر وحدود UTC والرفض وبيانات الطلب. |
| 11. hideLabel وsm وروابط الإجراءات | موجود ومختبر | — | — | موجود ومختبر | فحص الاستهلاك في المنتج والوحدة والفرع والموظف والمستخدم والموقع. اسم المفتاح مرتبط بـsr-only وتلميح الحالة متاح، وتظهر تسميات النماذج والفلاتر. روابط الصفوف ghost xs. |
| 12. data-autofocus والترقيم والفراغ والمنتقي | جزئي | نفس مشكلة الهدف في البند 7 | تصحيح المساعد المشترك فقط | مكتمل | اختبار false والهدف المعطّل والبديل، بقاء Page 1 وPage 2، واختبار فراغ حقيقي بفترة ماضية ومسح الفلتر. بقي ربط مبلغ الدفع للموجة 9. |
| 13. اختبارات الإغلاق | جزئي | لم تكشف الاختبارات القديمة الحالات الحدية السابقة | إضافة 6 حالات Vitest وحالتين للمتصفح وتعزيز اختبارات قائمة | مكتمل | فشل 6 من 82 ثم 2 من 32 في مجموعتي إعادة الإنتاج قبل الإصلاح. نجحت 359 من 359 مستهدفة بعده. |
| 14. تشغيل الفحوص والتسجيل | موجود ومختبر | — | إعادة التشغيل على النسخة المراجعة | موجود ومختبر | فُحصت ملفات نتائج التشغيل الأول محليًا، ومنها 977 اختبارًا و51 للمتصفح. نتائج الإعادة أدناه مستقلة عنها. |

**C. مراجعة الملفات**

عند البدء كان HEAD عند `980dfcb`، آخر التزام للموجة الرابعة. ظهرت تعديلات غير مرحّلة على 102 ملف متتبّع (+865 و−438) و12 ملفًا جديدًا. قرأت الملفات الجديدة كاملة. لا التزام مستقل للموجة الخامسة. فصلت المقارنة عن التغييرات الأقدم منذ `1db9d72`. لم أجد فرقًا جانبيًا مستقلًا يتطلب التراجع، ولم أنسب ملكية التعديلات إلى شخص من حالة Git وحدها.

بعد المراجعة يوجد **111 ملفًا معدّلًا و13 جديدًا وصفر محذوف**. شملت المراجعة نفسها 27 ملف كود واختبار وهذا السجل. أُضيف ملف عرض واحد، ودخلت تسعة ملفات متتبعة في فرق العمل للمرة الأولى. بقية الإضافات كانت موجودة قبل بدء المراجعة.

<details>
<summary>الملفات الـ124، كل مسار نسبةً إلى apps/erp-frontend</summary>

| الملف | التعديل السابق | نتيجة المراجعة | الإصلاح الإضافي |
| --- | --- | --- | --- |
| `16_FRONTEND_STAGE2_EXECUTION_WAVES.md` | إقرار البنود وسجل التنفيذ الأول | يلزم تحديث النتيجة | إضافة هذه المراجعة وتحديث صف 5 |
| `index.html` | عنوان ForgeERP ومرجع الأيقونة | مطابق | — |
| `package-lock.json` | تثبيت إصدار Inter وتكامله | مطابق، بلا تغيير آخر في الحزم المتتبعة | — |
| `package.json` | إضافة Inter Variable محليًا | مطابق | — |
| `public/favicon.svg` | جديد · الرسم المشترك للأيقونة وشعار الدرع والصليب | مطابق | — |
| `src/components/ui/Badge.tsx` | منع التفاف نص الشارة وتحديده | مطابق | — |
| `src/components/ui/Button.tsx` | توحيد المقاسات والحالات عبر buttonVariants | مطابق | — |
| `src/components/ui/Card.tsx` | ضبط تباعد الرأس ومحاذاة أزراره | مطابق | — |
| `src/components/ui/CopyButton.test.tsx` | جديد · اختبار النجاح المؤقت والفشل وغياب الحافظة | احتاج استكمالًا | اختبار تأخر نتيجة النسخ وتغيير القيمة وتكرار المحاولة |
| `src/components/ui/CopyButton.tsx` | جديد · زر نسخ واحد للأرقام والرموز مع التغذية الراجعة | احتاج استكمالًا | عزل كل قيمة وتجاهل الردود القديمة وإلغاء المؤقت |
| `src/components/ui/EmptyState.tsx` | مساحة الحالة الفارغة وإطار الأيقونة | مطابق | — |
| `src/components/ui/ForgeErpLogo.tsx` | جديد · عرض الشعار بمقاسين والاسم الاختياري | مطابق | — |
| `src/components/ui/Input.test.tsx` | جديد · اختبار المسح والتركيز وإخفاء كلمة المرور | مطابق | — |
| `src/components/ui/Input.tsx` | دمج المراجع والمسح الاختياري وكشف كلمة المرور | مطابق | — |
| `src/components/ui/Modal.test.tsx` | اختبار الأحجام وحصر التركيز والعودة وEscape | احتاج استكمالًا | اختبار هدف false ومعطّل دلاليًا قبل الهدف الصحيح |
| `src/components/ui/Modal.tsx` | عرض متجاوب وأحجام وطبقة خلفية وتركيز | مطابق | — |
| `src/components/ui/PageHeading.tsx` | دعم نسخ العنوان والتفاف النص الطويل | احتاج استكمالًا | إزالة المفتاح المتكرر بعد نقل المسؤولية للزر |
| `src/components/ui/Pagination.tsx` | ضبط الأزرار والأرقام مع بقاء Page N | مطابق | — |
| `src/components/ui/Select.tsx` | تحسين حدود الحقل وظله | مطابق | — |
| `src/components/ui/Table.tsx` | رؤوس قابلة للفرز ومحاذاة الإجراءات وأرقام ثابتة العرض | مطابق | — |
| `src/components/ui/Tabs.test.tsx` | لم يتغير في التنفيذ | استُكمل هنا | اختبار الأسهم وHome وEnd والتفعيل اليدوي |
| `src/components/ui/Tabs.tsx` | تنسيق شريط التبويبات والحالة النشطة | احتاج استكمالًا | نقطة Tab واحدة وأسهم دائرية وتفعيل صريح |
| `src/components/ui/Toggle.test.tsx` | فحص الاسم المسموع وحالة المفتاح عند الإخفاء | مطابق | — |
| `src/components/ui/Toggle.tsx` | hideLabel وsm وتلميح الحالة مع بقاء الافتراضي | مطابق | — |
| `src/components/ui/buttonStyles.ts` | جديد · أنماط مشتركة للأزرار والروابط بأربعة أحجام | مطابق | — |
| `src/components/ui/modalFocus.ts` | جديد · حساب عناصر التنقل والتركيز الابتدائي والدوران | احتاج استكمالًا | تجاوز false وaria-disabled عند اختيار الهدف |
| `src/features/auth/pages/LoginPage.tsx` | إظهار الشعار في شاشة الدخول | مطابق | — |
| `src/features/branches/components/ActivateLocalNodeEnrolledCard.tsx` | توحيد رابط بطاقة الجهاز المسجّل | مطابق | — |
| `src/features/branches/components/ActivateLocalNodeSuccessCard.tsx` | توحيد رابط نجاح التفعيل | مطابق | — |
| `src/features/branches/components/BranchFormModal.tsx` | نموذج فرع واسع lg | مطابق | — |
| `src/features/branches/components/BranchTableRow.tsx` | مفتاح الفرع المصغّر وإجراءات في سطر | مطابق | — |
| `src/features/branches/components/BranchesFilterBar.tsx` | مسح البحث عن فرع وتركيزه | مطابق | — |
| `src/features/branches/components/BranchesTable.tsx` | محاذاة عنوان الإجراءات يمينًا | مطابق | — |
| `src/features/branches/components/EnrollmentTokenModal.tsx` | إعادة استخدام النسخ للرمز وإبقاء الخطأ الموضعي | احتاج استكمالًا | إزالة مفتاح إعادة ضبط تكرر داخل الزر |
| `src/features/branches/pages/BranchEnrollmentPage.tsx` | رابط إجراء تسجيل الفرع | مطابق | — |
| `src/features/employees/components/EmployeeDeactivateConfirmModal.tsx` | تأكيد تعطيل موظف sm | مطابق | — |
| `src/features/employees/components/EmployeeFormFields.tsx` | حد تاريخ التعيين المشترك | مطابق | — |
| `src/features/employees/components/EmployeeFormModal.tsx` | نموذج موظف واسع lg | مطابق | — |
| `src/features/employees/components/EmployeeTableRow.tsx` | مفتاح الموظف المصغّر وإجراءات في سطر | مطابق | — |
| `src/features/employees/components/EmployeesFilterBar.tsx` | مسح البحث عن موظف وتركيزه | مطابق | — |
| `src/features/employees/components/EmployeesTable.tsx` | محاذاة إجراءات الموظفين | مطابق | — |
| `src/features/employees/schemas/employeeSchema.ts` | إعادة تصدير دالة تاريخ اليوم للحفاظ على الواجهة | مطابق | — |
| `src/features/errors/pages/ForbiddenPage.tsx` | توحيد رابط العودة من 403 | مطابق | — |
| `src/features/errors/pages/NotFoundPage.tsx` | توحيد رابط العودة من 404 | مطابق | — |
| `src/features/errors/pages/StageStatusPage.tsx` | لم يتغير في التنفيذ | جديد للمراجعة | استقبال حالة الحارس وعرض التحميل والخطأ وإعادة المحاولة |
| `src/features/inventory/components/AdjustmentBarcodeScanBar.tsx` | مسح الباركود اليدوي مع دعم الماسح | مطابق | — |
| `src/features/inventory/components/AdjustmentLineRow.tsx` | حد اليوم للتصنيع وحده | مطابق | — |
| `src/features/inventory/components/AdjustmentsAndLedger.test.tsx` | فحص قيود الإدخال والتاريخ في السجل والتسويات | احتاج استكمالًا | التحقق من نهاية اليوم في الطلب الفعلي |
| `src/features/inventory/components/LedgerHistoryTab.tsx` | محاذاة إجراءات السجل | مطابق | — |
| `src/features/inventory/components/LedgerTxnDetailModal.tsx` | تفاصيل الحركة بعرض xl | مطابق | — |
| `src/features/inventory/components/LedgerTxnTableRow.tsx` | إجراءات الحركة بحجم xs | مطابق | — |
| `src/features/inventory/components/LocationTableRow.tsx` | وضع المفتاح المصغّر بجوار حالة الموقع | مطابق | — |
| `src/features/inventory/components/StockBalancesFilterBar.tsx` | مسح بحث الأرصدة وتركيزه | مطابق | — |
| `src/features/inventory/components/StorageLocationsTab.tsx` | محاذاة عمود إجراءات المواقع | مطابق | — |
| `src/features/inventory/hooks/useInventoryBranchState.ts` | إعادة استعمال تنسيق يوم الجهاز | مطابق | — |
| `src/features/inventory/hooks/useLedgerHistoryState.ts` | ربط حقلي سجل الحركات بقيود الفترة | احتاج استكمالًا | إرسال حد UTC الشامل بدقة ميكروثانية |
| `src/features/inventory/schemas/inventoryAdjustmentSchema.ts` | رفض تاريخ تصنيع مستقبلي في المخطط | مطابق | — |
| `src/features/inventory/schemas/inventorySchemas.test.ts` | اختبار منع التصنيع المستقبلي والسماح بالصلاحية | مطابق | — |
| `src/features/products/components/CategoryTreeNode.tsx` | زر أيقونة لتعديل التصنيف | مطابق | — |
| `src/features/products/components/CategoryTreePanel.tsx` | إضافة التصنيف بزر ثانوي sm | مطابق | — |
| `src/features/products/components/CreateProductModal.tsx` | إنشاء المنتج في نافذة lg | مطابق | — |
| `src/features/products/components/EditProductModal.tsx` | تعديل المنتج في نافذة lg | مطابق | — |
| `src/features/products/components/ProductDetailsHeader.tsx` | زر نسخ SKU | احتاج استكمالًا | الاعتماد على عزل القيمة داخل زر النسخ |
| `src/features/products/components/ProductDetailsView.tsx` | عنوان تفاصيل المنتج واستعادة عنوان القائمة | مطابق | — |
| `src/features/products/components/ProductTableRow.tsx` | مفتاح المنتج المصغّر وView وEdit في سطر | مطابق | — |
| `src/features/products/components/ProductUomFormBody.tsx` | نموذج الوحدة بحجم lg | مطابق | — |
| `src/features/products/components/ProductUomTableRow.tsx` | مفتاح الوحدة المصغّر والإجراءات | مطابق | — |
| `src/features/products/components/ProductUomsTab.tsx` | محاذاة الإجراءات مع احترام صلاحية الكتابة | مطابق | — |
| `src/features/products/components/ProductsCatalogView.tsx` | إبقاء الإضافة أولية وتوزيع القائمة والتصنيفات | مطابق | — |
| `src/features/products/components/ProductsFilterBar.tsx` | مسح البحث وضبط مساحة حقل المنتج | مطابق | — |
| `src/features/products/components/ProductsTable.tsx` | محاذاة إجراءات المنتجات | مطابق | — |
| `src/features/sales/components/checkout/CheckoutModalFooter.tsx` | تنسيق رابط الفاتورة في تذييل الدفع | مطابق | — |
| `src/features/sales/components/invoices/InvoicesFilterBar.tsx` | مسح رقم الفاتورة وقيود التاريخ | مطابق | — |
| `src/features/sales/components/invoices/SalesInvoiceDetailHeader.tsx` | نسخ رقم الفاتورة وتنسيق رابط الرجوع | مطابق | — |
| `src/features/sales/components/invoices/SalesInvoiceErrorState.tsx` | رابط الاسترداد من خطأ الفاتورة | مطابق | — |
| `src/features/sales/components/invoices/SalesInvoiceRow.tsx` | رابط عرض الفاتورة بحجم xs | مطابق | — |
| `src/features/sales/components/invoices/SalesInvoicesHeader.tsx` | رابط الإجراء في عنوان الفواتير | مطابق | — |
| `src/features/sales/components/invoices/SalesInvoicesTable.tsx` | محاذاة عنوان الإجراءات فقط | مطابق | — |
| `src/features/sales/components/invoices/salesDatePresets.ts` | لم يتغير في التنفيذ | استُكمل هنا | حساب الأسبوع والشهر من يوم UTC المقيد بيوم الجهاز |
| `src/features/sales/components/orders/CancelOrderModal.tsx` | تأكيد إلغاء الطلب sm | مطابق | — |
| `src/features/sales/components/orders/CatalogProductPicker.tsx` | استبدال المسح اليدوي بزر واحد يعيد التركيز | مطابق | — |
| `src/features/sales/components/orders/OrderDetailStateView.tsx` | رابط الرجوع من حالة الطلب | مطابق | — |
| `src/features/sales/components/orders/OrdersFilterBar.tsx` | حدود حقلي التاريخ في الطلبات | مطابق | — |
| `src/features/sales/components/orders/OrdersTableRow.tsx` | رابط الطلب المضغوط | مطابق | — |
| `src/features/sales/components/returns/ReturnInvoicePicker.tsx` | مسح البحث في منتقي فاتورة المرتجع | مطابق | — |
| `src/features/sales/components/returns/ReturnInvoicePickerRow.tsx` | تصغير زر تحديد الفاتورة | مطابق | — |
| `src/features/sales/components/returns/SalesReturnTableRow.tsx` | تنسيق التفاصيل والتسوية في سطر | مطابق | — |
| `src/features/sales/components/returns/SalesReturnsFilterBar.tsx` | مسح فلتر الفاتورة وتقييد الفترة | احتاج استكمالًا | خطأ موضعي مرتبط بالحقل مع aria-invalid |
| `src/features/sales/components/returns/SalesReturnsHistoryCard.tsx` | لم يتغير في التنفيذ | استُكمل هنا | تعطيل طلب القائمة وإخفاء النتائج والترقيم أثناء الخطأ |
| `src/features/sales/components/returns/SettleRefundModal.test.tsx` | لم يتغير في التنفيذ | استُكمل هنا | فحص عبور يوم وأسبوع وشهر بين UTC والجهاز |
| `src/features/sales/hooks/useSalesReturnsHistoryFilters.ts` | لم يتغير في التنفيذ | استُكمل هنا | فحص وتطبيع UUID قبل بناء معاملات الاستعلام |
| `src/features/sales/pages/SalesInvoicesPage.test.tsx` | اختبار الحدود المتبادلة لفترة الفواتير | مطابق | — |
| `src/features/sales/pages/SalesOrderDetailPage.tsx` | نسخ رقم الطلب ورابط الرجوع | مطابق | — |
| `src/features/sales/pages/SalesOrdersPage.test.tsx` | رفض المستقبل واختبار فراغ صحيح ثم استعادة القائمة | مطابق | — |
| `src/features/sales/pages/SalesReturnDetailPage.tsx` | نسخ رقم المرتجع ورابط الرجوع | مطابق | — |
| `src/features/sales/pages/SalesReturnsPage.test.tsx` | فحص فلاتر التاريخ في المرتجعات | احتاج استكمالًا | عدّ الطلبات أثناء الكتابة والمسح وفحص التركيز |
| `src/features/sales/schemas/salesReturnSchema.ts` | لم يتغير في التنفيذ | استُكمل هنا | استخدام UUID_SCHEMA مع استبعاد المعرّف الصفري للفلتر |
| `src/features/users/components/ResetPasswordModal.tsx` | إعادة ضبط كلمة المرور في sm | مطابق | — |
| `src/features/users/components/RevokeSessionsModal.tsx` | تأكيد إنهاء الجلسات في sm | مطابق | — |
| `src/features/users/components/UserFormModalShell.tsx` | نموذج مستخدم واسع lg | مطابق | — |
| `src/features/users/components/UserTableRow.tsx` | مفتاح الحالة وثلاثة إجراءات مسماة في صف | مطابق | — |
| `src/features/users/components/UsersFilterBar.tsx` | مسح البحث عن مستخدم وتركيزه | مطابق | — |
| `src/features/users/components/UsersTable.tsx` | محاذاة عنوان إجراءات المستخدمين | مطابق | — |
| `src/hooks/useBarcodeScanner.test.ts` | اختبار التوافق بين البحث ودفعات الماسح | احتاج استكمالًا | تغطية Shift وFNC1 والشرطة داخل الدفعة |
| `src/hooks/useBarcodeScanner.ts` | مشاركة حد الوقت وفحص التحرير وتجاهل الاختصار المعالَج | مطابق | — |
| `src/hooks/useDocumentTitle.ts` | جديد · ضبط عنوان التبويب واستعادته عند المغادرة | مطابق | — |
| `src/hooks/useSearchShortcut.ts` | جديد · تركيز البحث الأساسي خارج التحرير والنوافذ | احتاج استكمالًا | مشاركة توقيت الماسح واحتساب محارفه المعدلة |
| `src/layouts/AppShell.tsx` | تفعيل الاختصار وتباعد الشاشات الضيقة | مطابق | — |
| `src/layouts/RouteTitle.tsx` | جديد · تغطية عناوين المسارات داخل الغلاف وخارجه | مطابق | — |
| `src/layouts/Sidebar.tsx` | الشعار ومنع تحديد عناصر التنقل مع إتاحة بيانات الحساب | مطابق | — |
| `src/layouts/TerminalSettings.tsx` | توسيع نافذة إيقاف الجهاز إلى lg | مطابق | — |
| `src/layouts/Topbar.tsx` | منع تحديد عناصر التحكم في الرأس | مطابق | — |
| `src/lib/api/salesDateRange.ts` | لم يتغير في التنفيذ | استُكمل هنا | استخدام الدالة الموحدة مع إبقاء timestamps المرسلة كما هي |
| `src/lib/dateUtils.ts` | جديد · تاريخ الجهاز وحدود الفلاتر المشتركة | احتاج استكمالًا | حدود بداية اليوم ونهايته المشتركة بتوقيت UTC |
| `src/main.tsx` | استيراد الخط قبل الأنماط | مطابق | — |
| `src/mocks/salesHandlers.test.ts` | لم يتغير في التنفيذ | استُكمل هنا | التحقق من 422 لمعرّف غير صالح ونطاق مقلوب |
| `src/mocks/salesHandlers.ts` | لم يتغير في التنفيذ | استُكمل هنا | تطبيع المعرّف وفحصه وترتيب التاريخ قبل التصفية |
| `src/routes/StageGate.tsx` | توحيد رابط العودة عند عدم توفر المرحلة | احتاج استكمالًا | نقل العرض لصفحة الأخطاء وإبقاء قرار السماح وrefetch هنا |
| `src/routes/router.tsx` | تغليف شجرة المسارات بالعناوين دون تغيير الروابط | مطابق | — |
| `src/styles/main.css` | قيم الخطوط ونصف القطر ومقياس الشاشة | مطابق | — |
| `src/test/appRouter.test.tsx` | جلسة دخول عبر MSW لاختبار العناوين وتفاصيل النسخ | مطابق | — |
| `tests/e2e/helpers/formFillers.ts` | مطابقة حقل كلمة المرور بالاسم الكامل | مطابق | — |
| `tests/e2e/helpers/session.ts` | تحديد حقل الدخول بعد إضافة زر الكشف | مطابق | — |
| `tests/e2e/shared-controls.spec.ts` | جديد · فحص مصدر الخط وأبعاد المنتجات واختصار البحث والتنقل | احتاج استكمالًا | إضافة اختبار كلمة المرور واختبار التبويبات ونافذة الحركة |

</details>

**D. المشكلات والإصلاحات**

| الأولوية | السبب والأثر | الإصلاح ودليل إعادة الاختبار |
| --- | --- | --- |
| High | 1. تجاهل Shift أو FNC1 قبل الشرطة داخل باركود سريع كان يسمح بتحويل التركيز وقطع قراءة التشغيلة. | يعتمد useSearchShortcut ساعة الماسح وحده 50ms ويترك الدفعة للمستمع. يختبر useBarcodeScanner وصول النص كاملًا وبقاء التركيز والاختصار خارج التحرير. |
| High | 2. نهاية يوم السجل عند ‎.999Z تستبعد آخر 999 ميكروثانية محتملة. يقارن InventoryTxnRepository.cs تاريخ القيد بحد شامل. | وحّدت utcDayBoundary النهاية مع المبيعات عند T23:59:59.999999Z. التقط اختبار السجل القيمة في طلب GET. هذا دليل على صياغة الطلب، ولم تُزرع حركة في قاعدة بيانات حية. |
| Medium | 3. فلتر سجل المرتجعات أرسل خمس قيم غير مكتملة عند كتابة أول خمسة محارف من invoice_id. | يتأكد useSalesReturnsHistoryFilters من UUID غير صفري، وتعطّل البطاقة الطلب وتخفي نتائج القائمة عند الخطأ. أثبت الاختبار صفر طلبات بمعرّف ناقص، وطلبًا واحدًا بالقيمة المكتملة، ثم إزالة المعامل عند المسح. |
| Medium | 4. استجاب MSW بنجاح لمعرّف غير صالح وفترة مقلوبة، وطابق حالة الأحرف حرفيًا. | يعيد salesHandlers خطأ 422 VALIDATION_ERROR للحقل الصحيح ويطبّع المعرّف. تحقق الاختبار من abc والمعرّف الصفري وترتيب الفترة وقراءة القائمة السليمة. |
| Medium | 5. اختيار اليوم أو الأسبوع أو الشهر قرب منتصف الليل كان يتجاوز حد الجهاز عندما يسبق UTC اليوم المحلي. | تحتفظ الفترات بيوم التقرير UTC حتى حد الجهاز وتحسب البداية من نفس اليوم. شمل الاختبار انتقال الأحد 31 مايو إلى الاثنين 1 يونيو. |
| Medium | 6. كل تبويب كان محطة Tab بلا تنقل بالأسهم. | التركيز يدور بالأسهم وHome وEnd، والتفعيل منفصل عبر Enter أو Space. اختُبر تنقل المخزون ثم فتح تفاصيل الحركة دون تبديل التبويب مسبقًا. |
| Medium | 7. علامة autofocus بقيمة false أو على هدف aria-disabled كانت تتقدم على الهدف الصحيح. | استبعاد الهدف من الأفضلية مع الحفاظ على الحصر والبديل. تحقق اختبار النافذة من الهدف التالي. |
| Low | 8. احتاج مستهلكو CopyButton إلى مفاتيح خارجية لمنع انتقال حالة النجاح، وظل النجاح مرئيًا عند إعادة المحاولة. | أدار الزر تغيير القيمة وإلغاء المؤقت والمحاولات المتأخرة داخليًا. أزيلت المفاتيح المكررة من ثلاثة مستهلكين. |
| Low | 9. احتوى StageGate مسبقًا على عرض مباشر وأضاف التنفيذ اعتمادًا آخر من routes على UI. | ينقل StageStatusPage العرض إلى features/errors/pages. يمرّر الحارس القيم والمسار وطلب الإعادة، ويظل القرار عنده. نجحت حالات التحميل والفشل وعدم توفر المرحلة والتمييز عن 403. |

لا توجد مشكلة Critical مرصودة. المشكلات التي ورثها التنفيذ في السجل والفلتر والمحاكاة واتجاه الاستيراد حُصرت في المسارات التي مستها الموجة. لا دليل على أن كل مشكلة نشأت في Wave 5.

**E. نتائج إعادة التحقق**

| الفحص | النتيجة | التفاصيل |
| --- | --- | --- |
| مستهدف | 359/359 | 32 ملفًا، 53.76 ثانية. تندرج ضمن المجموعة الكاملة. |
| npm run build | ناجح | tsc -b وVite. تطابقت الأيقونة والعنوان والخطوط المحلية. حزمة JavaScript الرئيسية 1,333.77 kB، وبعد gzip ‏401.48 kB. تحذير الحجم فوق 500 kB وملحوظة توقيت الإضافات. |
| npm run lint | ناجح | صفر أخطاء وصفر تحذيرات من ESLint. تحذير npm المستقل يخص إعداد http-proxy. |
| npm run test | 983/983 | 88 ملفًا، 82.38 ثانية. لا حالات معلقة أو متخطاة أو todo. العدد السابق 977. |
| Unit Tests ومكونات | 390/390 | 315 في 26 ملف ts و75 في 15 ملف tsx ضمن المجموعة التي لا تستخدم استيرادًا مباشرًا لخادم الاختبار. |
| Integration Tests | 593/593 | 47 ملفًا تستخدم MSW أو خادم الاختبار مباشرة. التصنيف حسب تبعيات الملف من تقرير JSON، وقد تجمع الملفات حالات وحدة وتكامل. لا تضاف أعداد الصفين مرة أخرى للمجموع. |
| E2E Tests | 53/53 | Chromium مع MSW محلي وعاملين ودون إعادة تلقائية، 2.4 دقيقة. نجح أيضًا tsc -p tsconfig.e2e.json --noEmit. |
| فحص العرض | 24 قياسًا ولقطة | الدخول والمنتجات والتفاصيل والمستخدمون وتحرير الحساب والفواتير وخطأ فلتر المرتجعات وتفاصيل الحركة، عند 1180 و1250 و1600 × 900. فرق عرض المستند صفر، دون أخطاء JavaScript. التمرير الأفقي للجدول داخل البطاقة. |
| Contract Compliance | مطابق محليًا | مراجعة YAML وJSON وتحديثات Stage 3 ومصدر قراءة السجل والمرتجعات. لم يتغير DTO أو مسار أو صلاحية. |
| Architecture Compliance | ناجح للنطاق | لا استيراد من صفحات الميزة إلى routes. لا any أو as unknown أو تعطيل فحوص في الإضافات. 85 ملف عرض TSX ضمن 150 سطرًا. router.tsx إعداد مسارات قائم أطول من الحد، بطول 296 سطرًا بعد الغلاف. |
| Regression Review | ناجح محليًا | غطت المجموعة التحميل والفراغ والأخطاء والإعادة والجلسة و401 و403 والتنقل المباشر وتبديل الفرع والقراءة فقط، واستئناف الدفع ومنع التكرار وStage 1–3. لم يُحذف اختبار أو يعطّل. بقي اختبار فراغ الطلبات باستخدام تاريخ ماض صالح بعد منع تاريخ المستقبل. |
| Git Diff Review | ناجح | status وdiff وstat وcached وملفات غير متتبعة وdiff --check. لا ملفات مرحّلة ولا محذوفة. نجح Prettier على 122 ملفًا. |

خلال فصل عرض حالة المرحلة كشفت ثلاثة اختبارات نقص تمرير قيمتين، ورصد TypeScript خيارًا غير مدعوم في اختبار المسح، واحتاج السطر إلى تنسيق. أُصلحت قبل النتائج أعلاه. أوقف الفحص التلقائي محاولة تشغيل رصد فيها طلب قياس خارجي إلى Azure. أُعيد التشغيل مع تعطيل القياس وحجب الاتصالات غير المحلية. لم يتطلب الأمر أي تغيير في إعدادات المشروع أو تبعياته.

**مسار البيانات** — يمر فلتر المرتجعات من SalesReturnsFilterBar إلى useSalesReturnsHistoryFilters ثم SalesReturnsHistoryCard وuseSalesReturnsQuery. بقي المفتاح salesKeys.returns.list مقيدًا بمعاملات الفرع والفلتر والصفحة، وبقيت سياسة الاحتفاظ بالبيانات ضمن الفرع نفسه. يستخدم listSalesReturns عميل المشروع ثم parsePagedResult وnormalizeSalesReturnSummary قبل العرض. لا يفترض الملخص دعم invoice_id. يرسل useLedgerHistoryState حدود التاريخ مع branch_id عبر useInventoryTransactionsQuery بعد فحص الدور والصلاحية. بقيت كتابة المخزون لـBranchLocal. لم تتغير الطفرات أو مفاتيح منع التكرار أو إعادة المحاولة أو إبطال الكاش.

**F. قيود ومتابعة**

- **الخادم** — رفض الاتصال بالمنفذين المحليين 5001 و5002 عند طلب canonical/capabilities. لم يعمل stage2-live-smoke.mjs. لم يثبت عيب في الخادم من ذلك. يعتمد فحص الردود على المصدر المحلي ومحاكاة الشبكة.
- **العقود** — يتضمن openapi.erp.yaml عدد 76 عملية ويضم openapi.v1.json المحلي العمليات نفسها و8 إضافية للمشتريات. هدف معاينة Stage 3 هو 107، ولا يغيّر عقد هذه الموجة. راجعت GET للسجل والطلبات والفواتير وملخصها والمرتجعات، ومعاملات التاريخ الاختيارية date-time وinvoice_id بصيغة UUID وقراءة الباركود وتواريخ التعيين والتصنيع والصلاحية. لا تعارض مانع في النطاق. لم تُعدّل العقود أو الملفات المولّدة.
- **قيود القياس** — لم يتوفر قارئ شاشة فعلي أو ماسح مادي. جرى فحص الأسماء والتركيز ومحاكاة دفعات المفاتيح. المتصفح المعرّف للمشروع هو Chromium. لا أداة تغطية Vitest مثبّتة لقياس تغيّر نسبة الأسطر، لذلك لا يُستنتج رقم لها من زيادة عدد الاختبارات.
- **خارج الموجة** — تحذير حجم الحزمة وإعداد npm ومتابعة نشر العقد الأوسع منفصلة. يبقى الانتقال إلى Link في صفحتي 403 و404 في الموجة 6، واستخدام المقياس في البطاقات في 8، وتركيز مبلغ الدفع في 9، وشعار الصفحة العامة في 10. لم تبدأ أي منها.

**G. القرار** — **APPROVED WITH LIMITATIONS**. تحققت المتطلبات محليًا وبقي التحقق على Cloud وBranchLocal الحقيقيين وعتاد المسح وإتاحة الاستخدام الفعلية خارج ما أمكن إثباته.

### تسليم Wave 6 — الإشعارات والأخطاء والتعافي · 14 ديسمبر 2026

**نطاق التنفيذ** — بدأ التنفيذ من `cb9d077` المطابق لآخر مزامنة في `MEMORY.md` بعد سجلات تسليم الموجات 1–5. تمت مراجعة وثيقتي 15 و16 وملفات البنية والتصميم والفروق المحلية عن `1db9d72`. اقتصر التعديل على `apps/erp-frontend` وسلوك واجهات المرحلتين الأولى والثانية.

#### الموجود وما تغيّر

| البند | التنفيذ والدليل |
| --- | --- |
| 6.1 · تعطل العرض والمسارات | ربط `errorElement` بجذر `router.tsx` وتغليف `RouterProvider` داخل `App.tsx`. رجوع داخلي في 403 و404 وأخطاء المسار، ورابط عادي فقط إذا تعطل الراوتر نفسه. شاشة انتظار الجلسة تستخدم شعار النظام والألوان المعتمدة مع الاحتفاظ بنص الانتظار ومعرّف الاختبار. اختُبر تعطل العرض عمدًا، وفشل التحميل، وإخفاء التفاصيل في وضع الإنتاج والعودة عبر الراوتر. |
| 6.2 · الإشعارات | استُبدلت استيرادات `react-toastify` وCSS في التطبيق والاختبارات. حُدّث `package.json` وملف القفل. يقتصر استيراد `sonner` على `lib/toast.ts` و`ToastHost.tsx`. مضيف واحد في التطبيق أسفل اليمين، أربعة إشعارات ظاهرة، ومدد 3500 و4000 و5000 و6000 مللي ثانية للنجاح والمعلومة والتحذير والخطأ. اختُبر تحديث الإشعار بنفس المعرّف وإغلاقه. لا حاجة إلى تعديل إعدادات jsdom أو إضافة بديل لـ `matchMedia`. |
| صياغة الأخطاء ونسخ المرجع | روجعت الملفات العشرون المحددة في 6.2 وطُبّقت قاعدة §13. يحافظ `ApiClientError` على `trace_id`. لا يُعرض في نص 4xx. لا يكفي غياب الحالة أو `INVALID_RESPONSE` لعرض مرجع. تظهر أول ثماني خانات من معرّف تتبّع W3C في 5xx فقط مع نسخ القيمة الكاملة من Alert وToast. استُخدم `INTERNAL_SERVER_ERROR` وفق عقد المشروع. |
| إزالة التكرار | روجعت المواضع الـ14 في الفروع والموظفين والمخزون والمنتجات والمستخدمين، مع الإبقاء على رسائل الحقول والفشل داخل النموذج. يعيد `CopyButton` الخطأ إلى النموذج عند وجود معالج محلي. بقي نجاح الحفظ، وتغيير حالة الصفوف، والمزامنة، ومسح باركود نقطة البيع، وإشعارات الدخول وانتهاء الجلسة. اختُبر فشل إنشاء رمز التسجيل ونسخه وإعادة المحاولة. |
| الجلسة | **موجود ومختبر** — التجديد الموحّد لطلبات 401 المتزامنة وحماية الزائر في `client.ts` و`apiClientRefresh.test.ts`. لم يتغير النقل أو تدوير الرموز. معرّفان ثابتان `login-error` و`session-expired`. عند فشل `/auth/me` بعد قبول بيانات الدخول تملك `SessionRecovery` الخطأ والمرجع وحدها. يعيد المستخدم المحاولة دون تكرار تسجيل الدخول ويُمسح المرجع عند التعافي. |
| توافق تعديل المنتج والوحدة | **موجود ومختبر** — ربط الحقول عبر `catalogErrorMapper.ts` والتنبيه العام عند 409. اختُبر تعارض مرتبط بمستند شراء على مساري تعديل الكتالوج الحاليين، بتفاصيل حقل للوحدة وبدونها للمنتج. بقيت المدخلات واستمر التصحيح والحفظ، دون مرجع دعم أو إشعار مكرر. لا عمليات أو صفحات جديدة للمشتريات. |

#### الملفات وأسباب الإضافات

- حُدّثت الأقسام 1 و2 و5 من `STRUCTURE.md`. تركزت تعديلات العرض في `src/features/{auth,branches,dashboard,employees,errors,inventory,products,sales,users}` و`src/components/ui` و`src/layouts`. شملت تعديلات الجلسة `App.tsx` و`routes` و`stores/authStore.ts`، واستُخدم مسار المزامنة القائم في `lib/api/useLocalNode.ts`. لم تتغير مفاتيح الاستعلام أو العقود أو الملفات المولدة أو الباك إند.
- أُضيف `lib/api/errorFormatting.ts` لفصل رسالة المستخدم عن معلومة الدعم، و`lib/toast.ts` لتوحيد سياسة الإشعارات. يجمع `components/ui/ErrorAlert.tsx` التنبيه الحالي مع رسالة الخطأ ومرجعها وإعادة المحاولة عند الحاجة. يفصل `features/errors/pages/RouteErrorPage.tsx` التعافي داخل الراوتر عن `components/ui/AppErrorBoundary.tsx` الذي يعمل عند تعطل الراوتر.
- أُضيفت اختبارات `errorFormatting.test.ts` و`ToastHost.test.tsx` و`errorRecovery.test.tsx` لعزل قواعد الصياغة والنسخ والتعافي. استُخدم `MemoryRouter` في اختبارات الحماية بعد إدخال الرابط الداخلي. فُصل `tests/e2e/session-recovery.spec.ts` عن `auth-session.spec.ts` للحفاظ على حد الحجم وتغطية 401 والتعافي والنسخ بالمتصفح.
- كانت ثلاثة سيناريوهات من اختبارات 409 و422 تفترض صلاحية الدفعة التجريبية `MEDCARE-LOT-2602` التي تنتهي في 15 ديسمبر 2026. ثُبّت تاريخها أثناء هذه الاختبارات فقط في `SalesOrderCheckout.test.tsx` و`salesHandlers.test.ts` ثم أعيدت الساعة. لم تتغير بيانات الدفعة أو قواعد FEFO أو التحقق من الصلاحية أو الكميات المتوقعة.

#### التحقق وحدوده

| الفحص | النتيجة |
| --- | --- |
| `npm run build` | نجح TypeScript وبناء Vite. الحزمة الرئيسية 1,338.53 kB قبل gzip و403.52 kB بعده. صدر تحذير الحجم فوق 500 kB وتنبيه عن وقت إضافات البناء. |
| `npm run lint` | نجح بلا أخطاء. |
| `npm run test -- --maxWorkers=4 --testTimeout=15000` | نجح 1006/1006 في 91 ملفًا. عولجت حاجة اختبارات الحماية إلى سياق الراوتر، واستُعيدت رسالة عدم اكتمال مسح البيانات. تجاوزت ست حالات مهلة 5 ثوانٍ أثناء تشغيل متزامن، فاستُخدمت مهلة 15 ثانية لهذا التشغيل فقط دون تعطيل أي اختبار أو تغيير إعدادات المشروع. في إعادة التحقق بالمهلة الأصلية نجحت خمس حالات معًا، ونجحت حالة تصفّح فواتير المرتجعات عند تشغيلها بمفردها بعد تجاوز المهلة ضمن المجموعة. |
| Chromium مع MSW | نجح 54/54 في 3.1 دقائق. عُلّق إغلاق خادم Playwright المدمج في التشغيل الأول، فأُوقف بعد انتهاء الحالات. نجح التشغيل بخادم Vite محلي منفصل على 5178 وعاملين ومهلة 75 ثانية في الجولة الأخيرة. اختُبر طلب النسخ داخل المتصفح بحافظة محاكاة، دون تغيير حافظة الجهاز. |
| المعمارية والتنسيق | نجح Prettier على 142 ملف TypeScript وTSX ونجح `git diff --check`. جميع مكوّنات العرض المعدّلة ضمن 150 سطرًا، وملفّا E2E المعدّلان دون الحد. بقي `router.tsx` ملف إعداد المسارات القائم أطول من الحد. لم يبق استيراد أو CSS أو اعتماد قديم في الكود أو الاختبارات أو ملف القفل. |

تعذّر اتصال npm المباشر بالسجل أثناء التثبيت. ثُبّتت حزمة Sonner 2.0.8 الرسمية بعد مطابقة بصمتها، مع `--legacy-peer-deps` لتعارض TypeScript القائم مع أداة توليد المسارات. يشير ملف القفل إلى سجل npm الرسمي. لا مسار محلي أو تغيير لإعدادات npm في المشروع.

**التحقق الحي معلّق.** لم يصل رد من `GET /api/v1/canonical/capabilities` على المنفذين المحليين 5001 و5002 ضمن المهلة. لم يُشغّل `stage2-live-smoke.mjs`. جرى التحقق من عقد الخطأ عبر OpenAPI والمصدر المحلي، واختُبر سلوك Cloud وBranchLocal باستخدام MSW. لا يثبت انتهاء المهلة وجود عيب في الخادم.

#### مراجعة Wave 6 المستقلة · 15 ديسمبر 2026

##### A. خلاصة المراجعة

رُوجعت نقاط الإغلاق العشر في 6.1 و6.2 مع الأقسام المطوية و§13. قسّمناها إلى 52 نقطة قابلة للتحقق في الجدول B. قبل التصحيح كانت 35 مستوفاة و11 جزئية و6 غير صحيحة، ولم يكن هناك بند غائب بالكامل. عولجت 14 مشكلة مستقلة، إذ اشتركت عدة نماذج في السبب نفسه. النتيجة النهائية 52 من 52 محليًا، بلا عيب معروف متبقٍ قابل للإصلاح ضمن النطاق. لا تشمل الأعداد إثباتًا حيًا على الخادمين.

بدأت المراجعة من نسخة العمل المحلية على `cb9d077` بعد Wave 5. لم توجد إيداعات خاصة بالموجة السادسة. روجع فرق HEAD وملفات العمل الجديدة بالكامل. استُخدمت `1db9d72` للمقارنة التاريخية فقط، دون نسبة تغييرات الفريق أو الموجات السابقة إلى هذه الموجة. لا يمكن استنتاج صاحب كل تعديل غير مودع من Git وحده.

##### B. مطابقة المتطلبات

حالة «موجود ومختبر» تعني تحقق السلوك الأصلي بالفحص أو الاختبار الموضّح. «مكتمل» تعني أن التصحيح كان لازمًا. أرقام 1 إلى 14 داخل وصف النماذج تعود إلى §12.13.3.

<details>
<summary>المتطلبات والأدلة قبل المراجعة وبعدها · 52 نقطة</summary>

| المتطلب | الحالة قبل المراجعة | المشكلة المكتشفة | الإصلاح | الحالة النهائية | دليل التحقق |
| --- | --- | --- | --- | --- | --- |
| 1. حد أخطاء المسارات على الجذر، Card وتنبيه خطر وزر التحميل | Already Implemented and Verified | — | — | Already Implemented and Verified | استدعاء routes[0].errorElement في errorRecovery عند انهيار العرض |
| 2. العودة إلى PATHS.HOME بعد خطأ المسار | Already Implemented and Verified | — | — | Already Implemented and Verified | نقر رابط RouteErrorPage أعاد المسار إلى / في نفس الراوتر |
| 3. الاستثناءات التقنية للتطوير فقط | Already Implemented and Verified | — | — | Already Implemented and Verified | اختبار loader في DEV ومكوّن ينهار مع DEV=false |
| 4. حد خارجي إذا تعذر إنشاء الراوتر | Already Implemented and Verified | — | — | Already Implemented and Verified | AppErrorBoundary يغلّف RouterProvider ورابطه العادي يعمل بلا سياق |
| 5. عودة 403 و404 داخل التطبيق | Already Implemented and Verified | — | — | Already Implemented and Verified | errorRecovery وثلاثة اختبارات للحراس تتحقق من الرابط ووجهته |
| 6. تحميل الجلسة بالشعار وLoader والنص ومعرّف الاختبار | Already Implemented and Verified | — | — | Already Implemented and Verified | ProtectedRoute وroutingGuards يحافظان على loading-spinner |
| 7. إزالة الحزمة القديمة وCSS وتحديث القفل | Already Implemented and Verified | — | — | Already Implemented and Verified | 42 موضع استيراد في HEAD مقابل صفر حاليًا، Sonner 2.0.8 |
| 8. مضيف واحد وتصدير مكوّن مستقل | Already Implemented and Verified | — | — | Already Implemented and Verified | App يركب ToastHost، المضيف الإضافي معزول في renderWithProviders للاختبار |
| 9. الموضع والألوان والحد والمهلة والإزاحة والمسافة | Already Implemented and Verified | — | — | Already Implemented and Verified | ToastHost أسفل اليمين، light وrichColors والإغلاق، 4 و4000 و20 و10، وفحص موضع DOM |
| 10. غلاف موحّد ومدد success وinfo وwarning وerror وإخفاء | Already Implemented and Verified | — | — | Already Implemented and Verified | notify يحدد 3500 و4000 و5000 و6000 مللي ثانية، والاختبار ينفذ dismiss |
| 11. منع الاستيراد المباشر وترحيل التطبيق والاختبارات | Already Implemented and Verified | — | — | Already Implemented and Verified | فحص src وtests، الاستيراد المباشر محصور في ToastHost وlib/toast |
| 12. ترحيل warn وisActive وupdate وtoastId | Already Implemented and Verified | — | — | Already Implemented and Verified | بحث شامل واختبار LoginForm وPosStagingQueue، تحذير مسح المخزون داخلي |
| 13. معرّف ثابت وتحديث الوصف وإزالة المرجع القديم | Already Implemented and Verified | — | — | Already Implemented and Verified | ToastHost.test يستبدل 500 بخطأ بيانات دون إجراء قديم |
| 14. فشل الحافظة عند نسخ مرجع Toast | Incorrectly Implemented | اختفاء زر النسخ | منع الإغلاق التلقائي وتجميع رسالة الإذن | Fully Implemented | ToastHost.test ينفذ Enter مرتين وChromium يحتفظ بالزر |
| 15. Alert يعرض مرجعًا مختصرًا وينسخ كامل القيمة | Already Implemented and Verified | — | — | Already Implemented and Verified | ToastHost.test يقارن الحافظة بالقيمة الأصلية ولا تظهر كاملة في النص |
| 16. إرشاد المستخدم عند رفض نسخ مرجع Alert | Incorrectly Implemented | اقتراح نسخ قيمة مخفية يدويًا | تخصيص رسالة الإذن للمرجع | Fully Implemented | CopyButton يحتفظ بسلوكه العام، وفحص استدعاء Alert |
| 17. تخطيط الهاتف ورسائل الخادم الطويلة | Partially Implemented | تجاوز 759 بكسل | التفاف النص والأزرار | Fully Implemented | session-recovery وقياس 360 من 360 في Chromium |
| 18. حدود الوحدات في STRUCTURE §§1 و2 و5 | Partially Implemented | غياب تبعية واجهة الحراس | تسجيل الاستيراد المحدود | Fully Implemented | مطابقة ProtectedRoute وSessionRecovery وLocalNodeBootGuard |
| 19. فحص jsdom قبل إضافة matchMedia | Already Implemented and Verified | — | — | Already Implemented and Verified | ToastHost.test يعمل بالإعداد القائم دون polyfill |
| 20. تصنيف الخادم والرد غير المتوقع | Already Implemented and Verified | — | — | Already Implemented and Verified | isServerOrUnexpectedApiError يتبع كود العقد INTERNAL_SERVER_ERROR |
| 21. مرجع 5xx فقط مع معرّف غير فارغ | Already Implemented and Verified | — | — | Already Implemented and Verified | getServerSupportTraceId يشترط 500–599، مع فحص إضافي لصحة العدد |
| 22. الحفاظ على الأثر الخام والاختصار | Already Implemented and Verified | — | — | Already Implemented and Verified | errorFormatting.test يقارن الأصل ويختبر 8 خانات W3C وحد 20 لغيره |
| 23. أخطاء 400 و401 و403 و404 و409 و422 و429 | Partially Implemented | تتبّع في وسط الرسالة أو أكثر من لاحقة | تنقية نص العرض دون تعديل الخطأ | Fully Implemented | اختبارات الحالات السبع ولقطة تسجيل الدخول |
| 24. تنقية تفاصيل الحقول عبر محوّلات الأخطاء | Partially Implemented | تجاوز details.issue للمهيئ | توحيد التنقية ومسح التكرار | Fully Implemented | مراجعة مواضع §12.13.2 العشرين واختبار LoginForm |
| 25. رسالة بديلة عند غياب النص المفيد | Partially Implemented | قد تتبقى قيمة فارغة بعد التنقية | نص للحقل وبديل الشاشة للرسالة | Fully Implemented | اختبار تفاصيل تشخيصية فقط |
| 26. رفض الدخول المعتاد والقفل والإرسال المزدوج | Already Implemented and Verified | — | — | Already Implemented and Verified | LoginForm يغطي 401 و403 و422 والنقر وEnter والشبكة وفترة الانتظار |
| 27. عدم إخفاء مرجع 503 عند تسمية حقل دخول | Incorrectly Implemented | ربط فشل الخدمة بحقل فقط | قصر الربط على 4xx | Fully Implemented | LoginForm.test يتحقق من المرجع |
| 28. انتهاء الجلسة بعد قبول الدخول | Incorrectly Implemented | رسالتا انتهاء وبيانات دخول خاطئة | تجاهل الإلغاء بعد انتهاء الجلسة | Fully Implemented | session-recovery ينتظر 401 من me وrefresh ويتحقق من إشعار واحد |
| 29. تجديد موحّد عند 401 متزامنة | Already Implemented and Verified | — | — | Already Implemented and Verified | apiClientRefresh، منطق client.ts لم يتغير |
| 30. استعادة مؤقتة وإعادة المحاولة بلا إرسال كلمة المرور | Already Implemented and Verified | — | — | Already Implemented and Verified | GET me يعيد 503 ثم 200، مرة واحدة فقط POST login |
| 31. تزامن الاستعادة وانتهاء الجلسة | Incorrectly Implemented | طلبان وردّ قديم أعاد المستخدم | مشاركة الوعد وفحص جيل الجلسة | Fully Implemented | authStore.test طلب واحد ولا مستخدم بعد reset |
| 32. عزل Cloud وBranchLocal أثناء الدخول | Partially Implemented | إمكان كتابة ردّ قديم في البيئة الجديدة | إلغاء الطلب وربط الحفظ بالعقدة الأصلية | Fully Implemented | authStore.test يبدّل البيئة أثناء POST ولا يحفظ رموزًا |
| 33. 1. حفظ الفرع داخل النموذج | Partially Implemented | حقل معروف أخفى تنبيه 503 | إبقاء التنبيه مع الحقل | Fully Implemented | applyBranchFormApiError وbranchSchema.test |
| 34. 2. نسخ رمز تفعيل الفرع داخل النافذة | Already Implemented and Verified | — | — | Already Implemented and Verified | EnrollmentTokenModal وCopyButton.test يرسلان الخطأ لمعالج محلي |
| 35. 3. إصدار الرمز والفشل بعد الإغلاق | Incorrectly Implemented | عودة النافذة بعد إغلاقها | مطابقة الطلب المفتوح وصلاحية الفرع | Fully Implemented | BranchesPage.test يؤخر الرد ثم يغلق النافذة |
| 36. 4. إنشاء وتعديل موظف | Already Implemented and Verified | — | — | Already Implemented and Verified | useEmployeeForm وEmployeeFormModal، الأخطاء داخل النموذج |
| 37. 5. حوار تعطيل الموظف | Already Implemented and Verified | — | — | Already Implemented and Verified | useEmployeesPageState وEmployeeDeactivateConfirmModal يفصلان الفشل عن النجاح |
| 38. 6. تسوية المخزون ومسح الباركود | Already Implemented and Verified | — | — | Already Implemented and Verified | useAdjustmentForm وAdjustmentBarcodeScanBar يعرضان scanFeedback، وحذف شرط 500 مكرر |
| 39. 7. إنشاء وتعديل الموقع | Already Implemented and Verified | — | — | Already Implemented and Verified | useLocationModalForm ثم LocationFormModal، وفحص inventorySchemas |
| 40. 8. التصنيف وإنشاء وتعديل المنتج | Already Implemented and Verified | — | — | Already Implemented and Verified | useProductsPageState ونماذجه، واختبار CategoryAndProductList |
| 41. 9. إضافة وتعديل وحدة المنتج | Already Implemented and Verified | — | — | Already Implemented and Verified | useProductUomForm وProductUomFormBody واختبار ProductDetailsView |
| 42. 10. نموذج قاعدة إعادة الطلب | Already Implemented and Verified | — | — | Already Implemented and Verified | useReorderRuleForm وReorderRuleForm مع فصل نجاح الحفظ |
| 43. 11. إنشاء مستخدم | Partially Implemented | ضياع تنبيه 500 مع حقل | تعديل المترجم المشترك | Fully Implemented | CreateUserFormModal وuserSchema.test |
| 44. 12. تعديل مستخدم | Partially Implemented | نفس مسار إخفاء الخطأ | تطبيق القاعدة المشتركة | Fully Implemented | EditUserFormModal وapplyEditUserFormApiError |
| 45. 13. إعادة ضبط كلمة المرور | Partially Implemented | نفس مسار إخفاء الخطأ | تطبيق القاعدة المشتركة | Fully Implemented | ResetPasswordModal وapplyPasswordResetFormApiError |
| 46. 14. إلغاء جلسات مستخدم | Already Implemented and Verified | — | — | Already Implemented and Verified | RevokeSessionsModal يحتفظ بالتنبيه والنجاح دون إشعار فشل مكرر |
| 47. الإبقاء على نجاح الحفظ وتبديل الحالة في الصفوف الستة | Already Implemented and Verified | — | — | Already Implemented and Verified | فحص hooks المنتجات والوحدات والفروع والموظفين والمستخدمين والمواقع، واختبارات التبديل |
| 48. المزامنة من موضعيها ومسح POS | Partially Implemented | تحذير تحديث الصلاحيات فقد المرجع | إرفاق مرجع الخطأ القابل للعرض | Fully Implemented | useSyncLocalNodeMutation وusePosStagingQueue واختبارات الواجهة |
| 49. 409 لتعديل منتج مرتبط بمستند شراء بلا تفاصيل | Already Implemented and Verified | — | — | Already Implemented and Verified | PATCH المنتج، CategoryAndProductList يحافظ على القيم والتنبيه ثم ينجح التصحيح |
| 50. 409 لتعديل وحدة مرتبطة بمستند شراء مع حقل | Already Implemented and Verified | — | — | Already Implemented and Verified | PATCH الوحدة، ProductDetailsView يختبر conversion_to_base والتنبيه معًا بلا تتبّع |
| 51. اختبارات 4xx و5xx والترحيل | Already Implemented and Verified | — | — | Already Implemented and Verified | مطابقة مجموعات §12.13.4 الإحدى عشرة والست وترحيل الاختبارات العشرة |
| 52. تنفيذ فحوص الإغلاق وإثباتها | Already Implemented and Verified | — | — | Already Implemented and Verified | إعادة مستقلة للبناء والفحص والاختبارات والرجوع والنسخ والتعارض كما في القسم E |

</details>

##### C. مراجعة الملفات

كان الفرق الأولي 137 ملفًا متتبعًا معدلًا و9 ملفات غير متتبعة، مع 1178 إضافة و839 حذف سطر في المتتبع. أصبح 138 ملفًا متتبعًا معدلًا و9 جديدة. لا ملفات محذوفة أو مجهزة للإيداع. شملت المراجعة تعديلات إضافية في 37 ملفًا من أصل 147، منها ملفا التوثيق وخدمة الدخول القائمة. لم تُنشأ ملفات مشروع إضافية في المراجعة. يصف العمود الثاني ما كان موجودًا عند استلام العمل، وتخص النتائج مسؤولية الملف في Wave 6 فقط.

<details>
<summary>كشف كامل بالمسارات النسبية إلى apps/erp-frontend · 147 ملفًا</summary>

| الملف | التعديل السابق | نتيجة المراجعة | الإصلاح الإضافي |
| --- | --- | --- | --- |
| `16_FRONTEND_STAGE2_EXECUTION_WAVES.md` | علامات التنفيذ وسجل 14 ديسمبر | سجل تاريخي | هذا التدقيق ونتائج الإعادة في جدول التسليم |
| `package-lock.json` | قفل إصدار Sonner وحذف تبعيات الحزمة القديمة | مطابق | — |
| `package.json` | تبديل اعتماد الإشعارات | مطابق | — |
| `src/App.tsx` | إحاطة الراوتر بحد خطأ وتثبيت معرّف انتهاء الجلسة | مطابق | — |
| `src/components/ui/Alert.tsx` | تذييل التنبيه بمرجع مختصر وزر نسخ | احتاج ضبطًا | منع تجاوز العرض وزيادة وضوح المرجع وتخصيص فشل النسخ |
| `src/components/ui/AppErrorBoundary.tsx` | جديد، احتواء تعطل الشجرة خارج الراوتر مع إعادة التحميل والرابط الآمن | مطابق | — |
| `src/components/ui/CopyButton.test.tsx` | اختبار تسليم خطأ النسخ للمعالج المحلي دون إشعار آخر | مطابق | — |
| `src/components/ui/CopyButton.tsx` | إرجاع فشل النسخ للنموذج إن توفر معالج | احتاج ضبطًا | رسالة اختيارية عند تعذر النسخ اليدوي للمرجع |
| `src/components/ui/ErrorAlert.tsx` | جديد، تجميع رسالة الخطأ ومرجعها وإعادة المحاولة في Alert | مطابق | — |
| `src/components/ui/ToastHost.test.tsx` | جديد، اختبار المضيف وإزالة المرجع عند تحديث نفس المعرّف ونسخ القيمة | احتاج ضبطًا | رفض إذن النسخ ثم المحاولة من لوحة المفاتيح |
| `src/components/ui/ToastHost.tsx` | مضيف واحد وفق إعدادات §12.13 | احتاج ضبطًا | السماح بكسر النص الطويل |
| `src/features/auth/api/authService.ts` | لم يكن ضمن الفرق الأصلي | استدعى الإصلاح تعديل الخدمة القائمة | إشارة إلغاء وتثبيت هوية البيئة وجيل الجلسة قبل حفظ الرموز |
| `src/features/auth/components/ChangePasswordForm.tsx` | عرض فشل تغيير كلمة المرور والمرجع داخل النموذج | مطابق | — |
| `src/features/auth/components/LoginForm.test.tsx` | ترحيل تنظيف إشعار الدخول واختبارات التجميع | احتاج ضبطًا | حالة 503 مع حقل وبيانات تشخيصية |
| `src/features/auth/hooks/useLoginForm.ts` | تجميع خطأ الدخول وفصل الاستعادة عن رفض كلمة المرور | احتاج ضبطًا | إلغاء نتيجة الجلسة القديمة وتقييد أخطاء الحقول وتنظيف الإشعار السابق |
| `src/features/auth/pages/ChangePasswordPage.test.tsx` | ترحيل تنظيف إشعارات تغيير كلمة المرور | مطابق | — |
| `src/features/auth/pages/ChangePasswordPage.tsx` | تمرير الخطأ والمرجع للنموذج ونقل إشعار النجاح | مطابق | — |
| `src/features/auth/pages/LoginPage.test.tsx` | تنظيف الإشعارات عبر الموزع المشترك | مطابق | — |
| `src/features/auth/schemas/changePasswordSchema.ts` | تنسيق خطأ تغيير كلمة المرور وفصل الحقول | احتاج ضبطًا | تنقية نص تفاصيل الحقل قبل العرض |
| `src/features/branches/components/ActivateLocalNodeForm.tsx` | حماية إرسال التفعيل وربط المرجع بتنبيه الفشل | مطابق | — |
| `src/features/branches/components/BranchEnrollmentForm.tsx` | ربط فشل التسجيل بالرسالة والمرجع | مطابق | — |
| `src/features/branches/components/BranchesTable.tsx` | عرض تعذر جلب الفروع مع إعادة المحاولة | مطابق | — |
| `src/features/branches/components/BranchFormModal.tsx` | إبقاء خطأ حفظ الفرع داخل النافذة | مطابق | — |
| `src/features/branches/components/EnrollmentTokenModal.tsx` | حصر خطأ النسخ والإصدار داخل النافذة | مطابق | — |
| `src/features/branches/hooks/useBranchesPageState.ts` | فصل خطأ إصدار الرمز عن إشعار تبديل الحالة | احتاج ضبطًا | قبول رد إصدار الرمز للطلب المفتوح نفسه فقط |
| `src/features/branches/pages/BranchesPage.test.tsx` | التحقق من ظهور خطأ إصدار الرمز مرة واحدة | احتاج ضبطًا | اختبار إغلاق الحوار قبل وصول خطأ الخادم |
| `src/features/branches/pages/BranchesPage.tsx` | ربط مرجع القائمة والرمز بالعرض | احتاج ضبطًا | اشتراط بقاء منح الفرع لعرض الرمز |
| `src/features/branches/schemas/activateLocalNodeSchema.ts` | رسالة التفعيل حسب الحالة ومرجع 5xx | احتاج ضبطًا | تنقية نص تفاصيل الحقل قبل العرض |
| `src/features/branches/schemas/branchErrorMapper.ts` | فصل أخطاء الفرع عن التتبّع | احتاج ضبطًا | الإبقاء على رسالة 5xx مع الحقل وتنقيته |
| `src/features/branches/schemas/branchSchema.test.ts` | التحقق من رسالة الفرع بلا Trace | احتاج ضبطًا | اختبار 503 مع حقل |
| `src/features/dashboard/components/dashboardFormatters.ts` | تنسيق خطأ نظرة عامة | مطابق | — |
| `src/features/dashboard/pages/DashboardPage.test.tsx` | ترحيل تنظيف إشعارات لوحة التحكم | مطابق | — |
| `src/features/dashboard/pages/DashboardPage.tsx` | تمرير مرجع فشل تحميل الملخص | مطابق | — |
| `src/features/employees/components/EmployeeDeactivateConfirmModal.tsx` | عرض فشل التعطيل في حوار التأكيد | مطابق | — |
| `src/features/employees/components/EmployeeFormModal.tsx` | تمرير الخطأ المحلي في نموذج الموظف | مطابق | — |
| `src/features/employees/components/EmployeesTable.tsx` | عرض مرجع فشل القائمة | مطابق | — |
| `src/features/employees/hooks/useEmployeeForm.ts` | إزالة إشعار فشل الحفظ المكرر | مطابق | — |
| `src/features/employees/hooks/useEmployeesPageState.ts` | فصل فشل التعطيل ورسائل الجدول | مطابق | — |
| `src/features/employees/pages/EmployeesPage.test.tsx` | اختبار أخطاء الموظفين بعد الترحيل | مطابق | — |
| `src/features/employees/pages/EmployeesPage.tsx` | توصيل مرجع القائمة وحوار التأكيد | مطابق | — |
| `src/features/employees/schemas/employeeErrorMapper.ts` | تنسيق خطأ الموظف مع إبقاء ربط الحقل | احتاج ضبطًا | تنقية نص تفاصيل الحقل قبل العرض |
| `src/features/employees/schemas/employeeSchema.test.ts` | تأكيد النص النظيف لأخطاء الموظف | مطابق | — |
| `src/features/errors/pages/ForbiddenPage.tsx` | رابط داخلي للعودة من 403 | مطابق | — |
| `src/features/errors/pages/NotFoundPage.tsx` | رابط داخلي للعودة من 404 | مطابق | — |
| `src/features/errors/pages/RouteErrorPage.tsx` | جديد، صفحة خطأ الراوتر وإعادة التحميل وتفاصيل التطوير فقط | مطابق | — |
| `src/features/errors/pages/StageStatusPage.tsx` | عرض مرجع فشل قراءة حالة الإتاحة | مطابق | — |
| `src/features/inventory/components/AdjustmentBarcodeScanBar.tsx` | تغذية مسح الباركود داخل النموذج | مطابق | — |
| `src/features/inventory/components/AdjustmentsAndLedger.test.tsx` | فحص رسائل التسويات والحركة ومرجع 500 | مطابق | — |
| `src/features/inventory/components/InventoryBranchBar.tsx` | مرجع خطأ تحميل الفروع في المخزون | مطابق | — |
| `src/features/inventory/components/LedgerHistoryTab.tsx` | عرض خطأ تاريخ الحركة وإعادة المحاولة | مطابق | — |
| `src/features/inventory/components/LocationFormModal.tsx` | فشل حفظ الموقع داخل النموذج | مطابق | — |
| `src/features/inventory/components/StockAdjustmentsTab.tsx` | تمرير أخطاء البحث وإرسال التسوية | مطابق | — |
| `src/features/inventory/components/StockBalancesTab.tsx` | عرض فشل الأرصدة والبيانات المساعدة | مطابق | — |
| `src/features/inventory/components/StorageLocationsTab.tsx` | عرض فشل تحميل المواقع | مطابق | — |
| `src/features/inventory/hooks/useAdjustmentForm.ts` | توحيد خطأ المسح والإرسال مع بقاء النجاح | مطابق | — |
| `src/features/inventory/hooks/useInventoryBranchState.ts` | فصل فشل حفظ الموقع عن تبديل الحالة | مطابق | — |
| `src/features/inventory/hooks/useLedgerHistoryState.ts` | ربط مرجع طلب الحركة برسالته | مطابق | — |
| `src/features/inventory/pages/InventoryPage.tsx` | توصيل مرجع بيانات الفرع بشريط المخزون | مطابق | — |
| `src/features/inventory/schemas/inventoryErrorMapper.ts` | توحيد تنسيق أخطاء الموقع والتسوية | احتاج ضبطًا | تنقية نص تفاصيل الحقل قبل العرض وحذف تكرار شرط 500 |
| `src/features/inventory/schemas/inventorySchemas.test.ts` | تأكيد رسائل أخطاء المخزون بلا تشخيص | مطابق | — |
| `src/features/products/components/BranchReorderTab.tsx` | إظهار فشل قراءة قواعد الفرع | مطابق | — |
| `src/features/products/components/CategoryAndProductList.test.tsx` | اختبار 409 للمنتج دون حقول و5xx للقائمة | مطابق | — |
| `src/features/products/components/CategoryFormModal.tsx` | عرض خطأ حفظ التصنيف | مطابق | — |
| `src/features/products/components/CategoryTreePanel.tsx` | فشل تحميل شجرة التصنيفات | مطابق | — |
| `src/features/products/components/CreateProductModal.tsx` | حصر فشل الإنشاء داخل النموذج | مطابق | — |
| `src/features/products/components/EditProductModal.tsx` | حصر فشل التعديل داخل النموذج | مطابق | — |
| `src/features/products/components/ProductDetailsView.test.tsx` | اختبار تعارض الوحدة وربط الحقل ومرجع الخادم | مطابق | — |
| `src/features/products/components/ProductDetailsView.tsx` | تنسيق فشل تحميل تفاصيل المنتج | مطابق | — |
| `src/features/products/components/ProductsCatalogView.tsx` | توحيد أخطاء الكتالوج وبيانات البحث | مطابق | — |
| `src/features/products/components/ProductsTable.tsx` | تمرير مرجع خطأ قائمة المنتجات | مطابق | — |
| `src/features/products/components/ProductUomFormBody.tsx` | ربط خطأ حفظ الوحدة | مطابق | — |
| `src/features/products/components/ProductUomsTab.tsx` | إظهار خطأ قراءة الوحدات | مطابق | — |
| `src/features/products/components/ReorderRuleForm.tsx` | خطأ نموذج إعادة الطلب | مطابق | — |
| `src/features/products/hooks/useProductsPageState.ts` | حصر فشل حفظ التصنيف والمنتج داخل النموذج | مطابق | — |
| `src/features/products/hooks/useProductUomForm.ts` | منع تكرار فشل حفظ الوحدة | مطابق | — |
| `src/features/products/hooks/useProductUomsTab.ts` | الاحتفاظ بإشعارات إجراءات صف الوحدة | مطابق | — |
| `src/features/products/hooks/useReorderRuleForm.ts` | منع تكرار خطأ حفظ قاعدة إعادة الطلب | مطابق | — |
| `src/features/products/schemas/catalogErrorMapper.ts` | فصل المرجع عن تنبيه الكتالوج مع إبقاء ربط 409 | احتاج ضبطًا | تنقية نص تفاصيل الحقل قبل العرض |
| `src/features/products/schemas/catalogSchemas.test.ts` | التحقق من الربط ورسائل الكتالوج | مطابق | — |
| `src/features/sales/components/checkout/CashCheckoutModal.tsx` | تمرير مرجع فشل الدفع من المترجم | مطابق | — |
| `src/features/sales/components/checkout/CheckoutFormBody.tsx` | إظهار مرجع الخادم مع تنبيه الدفع | مطابق | — |
| `src/features/sales/components/invoices/invoiceFormatters.ts` | تنقية رسالة استعلام الفواتير | مطابق | — |
| `src/features/sales/components/invoices/SalesInvoiceErrorState.tsx` | فصل الرسالة عن مرجع تعذر قراءة الفاتورة | مطابق | — |
| `src/features/sales/components/invoices/SalesInvoicesTable.tsx` | تمرير فشل قائمة الفواتير وإعادة المحاولة | مطابق | — |
| `src/features/sales/components/orders/CancelOrderModal.tsx` | تمرير خطأ إلغاء الطلب ومرجعه | مطابق | — |
| `src/features/sales/components/orders/OrderDetailStateView.tsx` | عرض فشل قراءة تفاصيل الطلب | مطابق | — |
| `src/features/sales/components/orders/OrderFormAlerts.tsx` | توحيد تنبيه إرسال الطلب | مطابق | — |
| `src/features/sales/components/orders/OrderLinesEditor.tsx` | فصل مرجع فشل تعديل السطور عن النص | مطابق | — |
| `src/features/sales/components/orders/OrdersHistoryStateView.tsx` | عرض مرجع الخطأ في تاريخ الطلبات | مطابق | — |
| `src/features/sales/components/orders/PosCartFormCard.tsx` | تمرير نوع الخطأ في بطاقة العربة | مطابق | — |
| `src/features/sales/components/orders/PosCartPanel.tsx` | ربط فشل الإرسال بالبطاقة وترحيل إشعارات النجاح | مطابق | — |
| `src/features/sales/components/orders/PosStagingQueue.test.tsx` | نقل تنظيف إشعار طابور المسح | مطابق | — |
| `src/features/sales/components/returns/CreateSalesReturnForm.tsx` | عرض تنبيه فشل تسجيل المرتجع | مطابق | — |
| `src/features/sales/components/returns/CreateSalesReturnSection.tsx` | تمرير مرجع تعذر تحميل الفاتورة | مطابق | — |
| `src/features/sales/components/returns/EligibleApproverSelect.tsx` | فشل استعلام المعتمدين في النموذج | مطابق | — |
| `src/features/sales/components/returns/PendingSalesReturn.tsx` | عرض خطأ المرتجع المعلّق مع المرجع | مطابق | — |
| `src/features/sales/components/returns/ReturnInvoicePicker.tsx` | رسالة فشل اختيار الفاتورة وإعادة المحاولة | مطابق | — |
| `src/features/sales/components/returns/SalesReturnsHistoryCard.tsx` | تمرير مرجع فشل تاريخ المرتجعات | مطابق | — |
| `src/features/sales/components/returns/SalesReturnsSummaryBar.tsx` | مرجع خطأ ملخص المرتجعات | مطابق | — |
| `src/features/sales/components/returns/SalesReturnsTable.tsx` | عرض خطأ جدول المرتجعات | مطابق | — |
| `src/features/sales/components/returns/SettleRefundModal.test.tsx` | إثبات إخفاء Trace في 409 للتسوية | مطابق | — |
| `src/features/sales/components/returns/SettleRefundModal.tsx` | فصل مرجع فشل تسوية الاسترداد | مطابق | — |
| `src/features/sales/hooks/usePosStagingQueue.ts` | تمرير التحذير والخطأ لطابور نقطة البيع | مطابق | — |
| `src/features/sales/hooks/useSalesReturnSubmission.ts` | تخزين رسالة المرتجع والمرجع معًا | مطابق | — |
| `src/features/sales/pages/SalesInvoicesPage.tsx` | تمرير مرجع قائمة الفواتير | مطابق | — |
| `src/features/sales/pages/SalesOrderCheckout.test.tsx` | تثبيت ساعة اختبار مسار البيع قبل انتهاء الدفعة | مطابق | — |
| `src/features/sales/pages/SalesOrdersPage.test.tsx` | فصل رسالة فشل الطلبات عن مرجع 500 | مطابق | — |
| `src/features/sales/pages/SalesReturnDetailPage.tsx` | عرض فشل تفاصيل المرتجع وإعادة المحاولة | مطابق | — |
| `src/features/sales/schemas/checkoutErrorMapper.ts` | ربط مرجع الدفع بتنبيه الخادم | احتاج ضبطًا | تنقية نص تفاصيل الحقل قبل العرض |
| `src/features/sales/schemas/checkoutSchema.test.ts` | اختبار الفصل لحالات الدفع | مطابق | — |
| `src/features/sales/schemas/salesOrderErrorMapper.ts` | تنقية رسائل الطلبات والإبقاء على توصيات الاستعادة | احتاج ضبطًا | تنقية نص تفاصيل الحقل قبل العرض |
| `src/features/sales/schemas/salesOrderSchema.test.ts` | اختبار نصوص أخطاء الطلبات | مطابق | — |
| `src/features/sales/schemas/salesReturnErrorMapper.ts` | حذف الإلحاق اليدوي من خطأ المرتجع | احتاج ضبطًا | تنقية نص تفاصيل الحقل قبل العرض |
| `src/features/sales/schemas/salesReturnSchema.test.ts` | منع التتبّع في خطأ مهلة الإرجاع | مطابق | — |
| `src/features/sales/schemas/settleRefundSchema.ts` | رسالة تسوية مفهومة مع بقاء أخطاء الحقول | احتاج ضبطًا | تنقية نص تفاصيل الحقل قبل العرض |
| `src/features/users/components/CreateUserFormModal.tsx` | حصر فشل إنشاء المستخدم داخل النافذة | مطابق | — |
| `src/features/users/components/EditUserFormModal.tsx` | حصر فشل تعديل المستخدم داخل النافذة | مطابق | — |
| `src/features/users/components/ResetPasswordModal.tsx` | حصر فشل إعادة ضبط كلمة المرور | مطابق | — |
| `src/features/users/components/RevokeSessionsModal.tsx` | حصر فشل إنهاء الجلسات | مطابق | — |
| `src/features/users/components/UserFormModalShell.tsx` | تمرير المرجع لتنبيه المستخدم المشترك | مطابق | — |
| `src/features/users/components/UsersTable.tsx` | فشل تحميل حسابات المستخدمين | مطابق | — |
| `src/features/users/hooks/useUsersPageState.ts` | تمرير مرجع القائمة والاحتفاظ بإشعار التبديل | مطابق | — |
| `src/features/users/pages/UsersPage.test.tsx` | اختبار رسائل الحساب والتبديل بلا Trace | مطابق | — |
| `src/features/users/pages/UsersPage.tsx` | ربط خطأ الحسابات بالجدول | مطابق | — |
| `src/features/users/schemas/userErrorMapper.ts` | تنسيق أخطاء المستخدم وحفظ أخطاء الحقول | احتاج ضبطًا | الإبقاء على رسالة 5xx مع الحقل وتنقيته |
| `src/features/users/schemas/userSchema.test.ts` | اختبار 400 و403 و409 دون تتبّع | احتاج ضبطًا | اختبار 500 مع حقل |
| `src/layouts/AppShell.test.tsx` | نقل تنظيف إشعارات الهيكل | مطابق | — |
| `src/layouts/terminalMessages.ts` | تنسيق أخطاء الجهاز وإبقاء رسالة المسح الجزئي | احتاج ضبطًا | تنقية شرح المشكلة الوارد من الخادم |
| `src/layouts/TerminalSettings.tsx` | إظهار مرجع فشل تصفير الجهاز | مطابق | — |
| `src/lib/api/errorFormatting.test.ts` | جديد، اختبار الصياغة والتصنيف والمرجع | احتاج ضبطًا | اختبار الحالات السبع وتتبّع مضمّن ومتكرر وغياب نص مفيد |
| `src/lib/api/errorFormatting.ts` | جديد، وحدة تنسيق الأخطاء وبيانات العرض | احتاج ضبطًا | تنظيف نص الرسالة والتفاصيل والتحقق من حالة HTTP صحيحة وبديل عند اختفاء النص |
| `src/lib/api/useLocalNode.ts` | تنقية إشعارات المزامنة والتفعيل | احتاج ضبطًا | إرفاق المرجع عند فشل تجديد الصلاحيات بعد المزامنة |
| `src/lib/toast.ts` | جديد، توحيد الأنواع والمدد والنسخ والإخفاء | احتاج ضبطًا | إبقاء إجراء النسخ عند الرفض وتجميع رسالة الإذن |
| `src/mocks/salesHandlers.test.ts` | ضبط تاريخ الاختبار لإبقاء سيناريوهات FEFO صالحة | مطابق | — |
| `src/routes/ProtectedRoute.tsx` | شعار وألوان وتحميل الجلسة وفق التصميم | مطابق | — |
| `src/routes/router.tsx` | تعيين errorElement للجذر | مطابق | — |
| `src/routes/SessionRecovery.tsx` | عرض مرجع خطأ الاستعادة وزرَي المحاولة والدخول | احتاج ضبطًا | التفاف أزرار الاستعادة |
| `src/routes/StageGate.tsx` | عرض فشل استعلام الإتاحة دون تسريب المعرف | مطابق | — |
| `src/stores/authStore.ts` | ربط استعادة الجلسة بمرجع الخطأ والإبقاء على الرموز عند فشل مؤقت | احتاج ضبطًا | منع تكرار الاستعادة وتجاهل ردود الجلسة أو البيئة السابقة |
| `src/test/authStore.test.ts` | اختبار استرجاع الجلسة وإزالة المرجع | احتاج ضبطًا | اختبار إعادة الضبط والتبديل أثناء الطلب |
| `src/test/errorRecovery.test.tsx` | جديد، اختبار حد الخطأ والعودة الداخلية والشاشة البديلة | مطابق | — |
| `src/test/routingGuards.test.tsx` | تهيئة سياق الرابط عند رفض الدور | احتاج ضبطًا | تقييد سياق الراوتر بحالة الرفض وفحص وجهة الرابط |
| `src/test/runtimeGate.test.tsx` | تهيئة سياق الرابط عند رفض بيئة التشغيل | احتاج ضبطًا | تقييد سياق الراوتر بحالة الرفض وفحص وجهة الرابط |
| `src/test/scopeGate.test.tsx` | تهيئة سياق الرابط عند رفض الصلاحية | احتاج ضبطًا | تقييد سياق الراوتر بحالة الرفض وفحص وجهة الرابط |
| `STRUCTURE.md` | تسجيل المضيف والمهيئ وقواعد الاستيراد | نقص توثيق | توضيح استخدام routes لمكوّنات الحراسة والتعافي |
| `tests/e2e/auth-session.spec.ts` | نقل سيناريو انتهاء الجلسة إلى ملف التعافي | مطابق | — |
| `tests/e2e/session-recovery.spec.ts` | جديد، سيناريوهات انتهاء الجلسة وإعادة المحاولة والنسخ الكامل | احتاج ضبطًا | اختبار انتهاء الاستعادة الأولى وقياس العرض عند 360 بكسل |

</details>

##### D. المشكلات المكتشفة وإصلاحها

لم يثبت وجود مشكلة Critical. تقدير الأولوية يعكس أثر المشكلة على المستخدم. بعض المسارات أقدم من الموجة، وظهر أثرها عند اختبار التعافي والإشعارات.

| رقم | الأولوية | السبب والأثر | الإصلاح والدليل |
| --- | --- | --- | --- |
| 1 | High | طلبا استعادة متزامنان ورد قديم يمكنه إعادة حالة دخول الواجهة بعد تصفير الجلسة. | وعد مشترك والتحقق من جيل الجلسة قبل التطبيق. اختبار مؤجل يثبت طلبًا واحدًا وبقاء المستخدم خارج الجلسة. |
| 2 | High | حفظ رموز الدخول كان يعتمد على العقدة النشطة وقت وصول الرد، ما عرّض بيئة أخرى لنتيجة الطلب. | تثبيت العقدة وفحص الجيل وإلغاء الدخول عند تغييرها. يحاكي الاختبار الانتقال من Cloud إلى BranchLocal أثناء الطلب. |
| 3 | Medium | تعامل نموذج الدخول مع انتهاء الجلسة أثناء الاستعادة كرفض لكلمة المرور. | تجاهل الطلب الملغى. في Chromium اختفت رسالة البيانات الخاطئة وظل إشعار انتهاء واحد. |
| 4 | High | كان رد إصدار رمز التفعيل يستطيع إعادة فتح النافذة بعد إغلاقها. | قصر النجاح والخطأ على الطلب الذي لا يزال معروضًا وفحص صلاحية الفرع. ثبت فشل الرد المتأخر قبل التصحيح. |
| 5 | Medium | نص عادي يحتوي تتبّع W3C أو لاحقتين كان يعرض معلومات تشخيصية. | إزالة الأنماط من نسخة العرض مع بقاء النص والمرجع الخامين للاستخدام الداخلي. |
| 6 | Medium | تفاصيل الحقول قد تعرض التشخيص وحده أو تترك الحقل بلا نص بعد التنقية. | توحيد تنظيف issue والبديل عند غياب نص قابل للعرض. |
| 7 | Medium | اسم حقل دخول ضمن تفاصيل 503 كان يمنع إشعار الدعم. | تخصيص ربط الحقول لأخطاء العميل وفحص النسخ. |
| 8 | Medium | نموذج الفرع يخفي تنبيه الخدمة عند تعرفه على الحقل. | إبقاء رسالة 503 ومرجعها مع الحقل. |
| 9 | Medium | مترجم المستخدم المشترك يخفي تنبيه 500 في نماذج الحساب. | إعادة التنبيه العام مع تفاصيل الحقل. |
| 10 | Medium | اختفاء إجراء النسخ بعد رفض الإذن، أو اقتراح نسخ معرّف كامل غير ظاهر. | منع الإغلاق الآلي للإجراء وإرشاد واضح وتجميع فشل الإذن وتجربة المحاولة الثانية بلوحة المفاتيح. |
| 11 | Medium | رسالة خادم طويلة فرضت عرض 759 بكسل على شاشة 360. | التفاف النص والأزرار واختبار قياس عرض المستند في المتصفح. |
| 12 | Medium | فشل تحديث الصلاحيات عقب المزامنة لم يمرر المرجع إلى التحذير. | أخذ المرجع من خطأ التحديث عند استيفاء §13، مع إبقاء آلية تحديث البيانات على حالها. |
| 13 | Low | جدول حدود الاستيراد لم يوضح استخدام واجهة التحميل والتعافي من الحراس. | توثيق التبعية المحدودة في القسم 5 وفحص الروابط في اختبارات الحراس. |
| 14 | Low | تكرار شرط 500 في requiresTopLevelBanner للمخزون. | حذف التكرار وفحص اختبارات المخزون. |

أُعيد إنتاج ست حالات حمراء باختبارات موجهة قبل إصلاحها، تغطي البنود 1 و4 و5 و7 و8 و9. كشفت المراجعة البصرية المستقلة البنود 3 و10 و11، وتضمنت إعادة التحقق فحص النصوص ومقارنة عرض الصفحة ونسخ المرجع. بقية البنود نتجت عن تتبّع الفروع البرمجية وفحص البنية، ولا تدّعي المراجعة أن كل عيب سبق أن وقع في الإنتاج.

##### مطابقة مسارات التنفيذ والعقد

- **الدخول والاستعادة.** يتولى `useLoginForm` منع التكرار. يستدعي `authStore.login` خدمة `POST /api/v1/auth/login` ثم التحقق من الاستجابة وحفظها للعقدة صاحبة الطلب، ثم `GET /api/v1/auth/me`. يظل `POST /api/v1/auth/refresh` تحت إدارة العميل المشترك. الفشل المؤقت يعرض SessionRecovery ويعيد قراءة الحساب عند Retry. الرفض النهائي ينهي الجلسة، ولا يصح لرد متأخر إعادتها. تثبت اختبارات العميل تجديدًا واحدًا وإعادة الطلبين عند النجاح، وإنهاءً واحدًا عند فشل التجديد المتزامن.
- **الكتالوج.** يسلك EditProductModal وProductUomFormBody مسار النموذج القائم ثم useCatalogMutations ثم patchProduct أو patchProductUom في catalogApi. يطابق الطلبان `PATCH /api/v1/products/{id}` و`PATCH /api/v1/products/{id}/uoms/{uomId}` مع UpdateProductRequest وUpdateProductUomRequest. ظلّ رأس Idempotency-Key وسلوك إعادة المحاولة كما هما. يعود نجاح 200 عبر normalizeProduct أو normalizeProductUom ثم تحديث الاستعلامات القائمة. يبقى التعديل على Cloud للمخوّلين Admin وPharmacist دون منح صلاحيات جديدة.
- **التعارض.** يرجع 409 عبر ApiClientError إلى catalogErrorMapper ويظل الحوار مفتوحًا. بقيت قيمة CAP للمنتج عند غياب التفاصيل وبقيت 28 للوحدة مع خطأ conversion_to_base. يثبت الاختباران ظهور الرسالة العامة مرة واحدة، وغياب المرجع، وإمكان التعديل ثم الحفظ. يعيد المصدر المحلي ProductService وProductUomService تعارض الاستخدام بلا تفاصيل حقل في المسارات المفحوصة، وتشمل فحوص ProductInventoryUsageChecker مراجع الشراء. سيناريو الحقل الإضافي محاكاة لاحتمال يسمح به العقد.
- **الإشعارات والبيانات.** بقيت المراجع في طبقة العرض، ولم تتغير DTOs أو مفاتيح TanStack Query أو سياسة إبطالها أو اعتماد الفروع أو قواعد الكميات والتواريخ. لم تُعدّل المولدات أو الـ Backend أو العقود. لم تُضف هوية مستخدم أو رموز دخول إلى أي رسالة. اختُبر التوافق مع المبيعات القائمة فقط عند إعلان المرحلة الثالثة.
- **المراجع المحلية.** تغطي نسخة `apps/erp-backend/contracts/openapi.v1.json` العمليات الـ76 في `contracts/openapi.erp.yaml` ضمن 84 عملية. تطابقت تعريفات ApiErrorEnvelopeDto وApiErrorBodyDto وApiErrorDetailDto وطلبَي التعديل. استُخدم `contracts/schemas/api-error-envelope.schema.json` لفحص message وdetails والحقول field وissue وtrace_id. المقارنة ليست شهادة بتكافؤ كل عقد أو كل خادم.

##### E. نتائج التحقق

| الفحص | النتيجة | التفاصيل |
| --- | --- | --- |
| مستهدف | ناجح | 210/210 في 16 ملفًا ثم 120/120 في 9 ملفات بعد تحسين النص البديل. المجموعتان متداخلتان ولا تضافان للعدد الكلي. |
| Build | ناجح | `npm run build` يشمل tsc وVite. ظهر تحذير عن أجزاء تتجاوز 500 kB بعد التصغير وتنبيه توقيت الإضافات. |
| Lint | ناجح | `npm run lint` بعد إصلاح تنسيق سطر في session-recovery. لا أخطاء أو تحذيرات ESLint. اجتاز Prettier فحص الملفات الـ143 المعدلة والجديدة من TS وTSX. |
| Unit Tests | ناجح | 277/277 في 22 ملفًا يغلب عليها الاختبار المعزول. |
| Integration Tests | ناجح | 738/738 في 69 ملفًا للواجهات والتكامل. إجمالي Vitest في الإعادة النهائية 1015/1015 في 91 ملفًا، بلا اختبارات متخطاة أو معلقة. |
| E2E Tests | ناجح محليًا | 55/55 مرتين عبر Playwright وChromium وMSW. استغرقت الإعادة النهائية 3.1 دقائق على Vite محلي بمنفذ 5178 وعاملين ومهلة 75 ثانية. لم تُكتب بيانات في حافظة الجهاز. |
| فحص بصري | ناجح ضمن العينة | فحص 404 بعرض 1280، والدخول و503 ورفض النسخ بعرض 360، وقياس عرض المستند واختبار Enter للنسخ. لم تُختبر متصفحات أو أجهزة فعلية أخرى. |
| Contract Compliance | تحقق محلي | مقارنة OpenAPI ومخطط الخطأ ومصدر الباك إند وMSW. يوضح القسم F حدود الاختبار الحي. |
| Architecture Compliance | ناجح للنطاق | مضيف واحد في التطبيق، استيراد Sonner في ملفين فقط، دون any أو تحويل غير آمن جديد. مكوّنات العرض المعنية ضمن 150 سطرًا، وملف استعادة المتصفح 149 سطرًا. ملف إعداد الراوتر القائم أطول من 150 سطرًا، ولم يُقسّم خارج النطاق. |
| Regression Review | ناجح ضمن الاختبارات | تتبّع مستهلكي التنبيهات والنسخ والجلسة وأخطاء النماذج. اجتازت حالات الصلاحيات والفرع وبيئة التشغيل والتسوية والفواتير وإعادة التحميل وتوافق المبيعات. |
| Git Diff Review | ناجح | إعادة فحص status وstat وdiff وdiff --cached وls-files --others وdiff --check. لا ملفات محذوفة أو staged ولا تغييرات خارج واجهة ERP. |

استخدمت الإعادة النهائية `npm run test -- --maxWorkers=3 --testTimeout=15000 --reporter=json` مع تقرير مؤقت. التصنيف تقريبي بحسب الملف، فكل ملف يستخدم تجهيز MSW أو أدوات عرض React أو الراوتر التجريبي صُنّف ضمن الواجهات والتكامل، والباقي ضمن المعزولة. Vitest يجمع النوعين في تشغيل واحد. لم يتوفر مزوّد قياس التغطية محليًا، فلا توجد مقارنة رقمية لنسبة تغطية الأسطر. لم يُعطّل اختبار قائم أو يُخفّف تأكيد.

في تشغيل متزامن مع المتصفح تعذّر على اختبار عدّاد المسودات العثور على رابط Open Draft Orders مرة واحدة. نجح ملف appRouter كاملًا بمفرده 31/31 ثم نجحت المجموعة كاملة دون تشغيل Chromium بالتوازي. لم يتغير هذا الاختبار ولم نرفع مهلة انتظاره. لا يكفي ذلك لإثبات سبب التذبذب.

##### F. ملاحظات منفصلة

- **Backend.** رفض المنفذان المحليان 5001 و5002 اتصال قراءة `GET /api/v1/canonical/capabilities` وقت المراجعة، لذلك لم يُشغّل `stage2-live-smoke.mjs`. لم يثبت عيب في الخدمة من تعذر الاتصال وحده.
- **Contracts.** لم يُكتشف تضارب مانع في العقود المفحوصة. استخدمت الواجهة INTERNAL_SERVER_ERROR كما في العقد بدل الاسم التوضيحي INTERNAL_ERROR في §12.13.2. تقيّد §13 عرض المرجع بحالة HTTP من 500 إلى 599. حالة 429 اختبار عرض فقط دون إضافة كود API جديد.
- **سابقة أو بيئية.** ضبط تاريخ ثلاثة سيناريوهات بيع قائم في فرق التنفيذ لأن الدفعة التجريبية تنتهي في 15 ديسمبر، واقتصر الضبط على ساعة الاختبار. رفضت المراجعة الآلية محاولات تشغيل بسبب اتصال Telemetry خارجي. نُفّذت الفحوص المعتمدة بعد تعطيله في عملية PowerShell، وحظر اتصالات Node الخارجية وتشغيل npm دون اتصال. ظهر تنبيه npm حول إعداد الوكيل المؤقت. لم تُحفظ إعدادات تشغيل في المشروع.
- **المتابعة.** يقتصر المتبقي للتحقق الحي على إعادة اختبار السلوك أمام Cloud وBranchLocal عند توفرهما. يستحق تذبذب اختبار عداد المسودات المراقبة عند التشغيل المتوازي. لا تغيير في بقية الموجات أو مسؤولياتها.

##### G. القرار

**APPROVED WITH LIMITATIONS** — استوفت Wave 6 شروطها محليًا. يظل إثبات الاتصال الحي وقياس تغطية الأسطر خارج الأدلة المتاحة. لم يُجرَ Commit أو Push أو اتصال بـ GitHub.

### تسليم Wave 7 — التنقل والصلاحيات وحالة الاتصال · 15 ديسمبر 2026

**نقطة البداية.** كان الفرع المحلي عند `797f6bd` بعد Wave 6 وشجرة العمل نظيفة. روجعت وثيقتا 15 و16 وسجل الذاكرة والبنية والتصميم وفرق المقارنة مع `1db9d72`. اقتصر التنفيذ على واجهات Stage 1 وStage 2 وفحوص التوافق القائمة.

#### التنفيذ وأدلة الإغلاق

| البند | النتيجة والدليل |
| --- | --- |
| 1. الطي والحفظ | يملك AppShell حالة الطي. يتحرك عرض Sidebar وهامش المحتوى معًا بين 248 و68 بكسل خلال 200ms مع احترام تفضيل تقليل الحركة. يحفظ tokenStorage عند تغيير الحالة فقط الخيار `erp_sidebar_collapsed` مع بديل آمن عند منع التخزين. للزر اسم وحالة وقيمة aria-controls. يستخدم Ctrl+B فحص الحقول القابلة للتحرير القائم ويتجنب الحوارات وتكرار الضغط. اختُبر استمرار الطي بعد إعادة التحميل. |
| 2. القائمة | قُسّمت الروابط التسعة بأيقونات Lucide إلى Workspace وCatalog & Inventory وSales & POS وOrganization & Identity. يظهر مؤشر الرابط النشط مع أسماء متاحة وتلميحات في الشريط المصغر. تذييل المستخدم يعرض الأحرف الأولى والاسم والدور وإجراءات الحساب المناسبة. بقيت قواعد إخفاء المجموعات الفارغة والصلاحيات في navItems. |
| 3. الشريط وسياق الفرع | Topbar ثابت أثناء التمرير بارتفاع 64px. يعيد AppShell التمرير للأعلى عند تغيير pathname. يقتصر الاختيار العام على Overview. تعرض المحطة ذات التعيين الواحد شارة الفرع المرتبط دون تكرار أو طلب دليل إضافي من الشريط. يبقى الاختيار المتعدد محصورًا في الفروع الممنوحة. تختبر inventory-branch-sync انتقال الفرع من المخزون إلى Overview وبالعكس وعزل طلبات المواقع. |
| 4. الاتصال والبيع المحلي | يستمع useOnlineStatus لأحداث المتصفح وينظف الاشتراكات. لا تمثل الإشارة فحصًا للخادم. تظهر رسالة الاتصال عند الانقطاع فقط وتبقى العمليات المعلقة منفصلة. تعرض المحطة المخوّلة Offline · Local POS Active. يستخدم QueryClient وضع always محليًا كي لا يوقف المتصفح طلبات الفرع، ويستعيد online عند العودة إلى Cloud. لم تتغير مهلة صلاحية البيانات أو إعادة المحاولة أو مفاتيح الاستعلامات. اختُبرت قراءة الطلبات وحفظ مسودة أثناء إشارة انقطاع المتصفح مع بقاء خدمة الفرع المحاكاة متاحة. |
| 5. المخزون وكلمة المرور | يتحكم canWriteAdjustments في التبويب وإرسال onRequestReversal، ويتحكم canReadLedger في السجل مستقلاً. اختُبرت 4 تبويبات في Cloud و5 محليًا للمخوّلين و3 للكاشير، مع اختبار فقدان الكتابة وغياب العكس. يقتصر رابط تغيير كلمة المرور على Cloud. بقيت رسالة الدخول المباشر في BranchLocal وصفحات القراءة. |
| 6. التوافق | **موجود ومختبر.** احتفظ StageGate وnavItems بحد المرحلة الأدنى. اختبارات الحراس والراوتر والقائمة ومصفوفة 4.3 تغطي حجب المبيعات في المرحلة 1 وإتاحتها مع sales:read في 2 و3. لا تمنح صلاحيات الشراء وحدها مسارات جديدة أو وصولاً للمبيعات. |
| 7. الجهاز وتحديث الصلاحيات | بقيت المزامنة لمدير أو صيدلي مخوّل على الفرع المرتبط، والإعدادات لمدير مخوّل فقط. تُفتح نافذة الإعدادات عبر createPortal لتجنب حصرها داخل الشريط المثبت. اختُبرت العودة بالتركيز بعد Escape، وتبديل العقدة، واختفاء الإجراءات والروابط عند تحديث المنح. |
| 8. المرحلة وأسماء الفروع | تعرض بيئة التطوير الرقم الفعلي من 2 فأعلى. أُخفيت أرقام المرحلة في الإنتاج من الشريط ورسائل المسار والمخزون والتوقعات. جرى فحص نسخة البناء في Chromium باستجابات محلية للمراحل 1 و2 و3. **موجود ومختبر.** تستخدم فواتير البيع وقوائمها useSalesBranches على الروابط المباشرة لدعم ASSIGNED وBranchLocal، مع بقاء فلتر التاريخ منفصلاً عن فرع نقطة البيع. روجعت أيضًا مصادر الفروع في المخزون والموظفين والمستخدمين وقواعد إعادة الطلب. |
| 9. الهوية والعرض | يستخدم Login شعار ForgeErpLogo الموجود بمقاس 40، ويستخدم Sidebar نسخته المدمجة عند الطي. عند ضيق الشريط تظهر أيقونات بأسماء متاحة، مع اختصار اسم الفرع وإتاحة النص الكامل. اختُبر عرض 1180px مع اسم طويل وعمليات معلقة وانقطاع الاتصال. لم تتغير صفحة الهبوط. |
| 10. التحقق التفاعلي | غطت layout-a11y وsidebar-connectivity واختبارات المخزون والأدوار التنقل بلوحة المفاتيح، والطي، وتبديل الفرع، ومسح العربة عند التبديل، ومنع الوصول إلى فرع آخر. |
| 11. فحوص المشروع | نتائج التشغيل أدناه. |

**الملفات.** روجعت المكوّنات المشتركة قبل التعديل. أُضيف `src/hooks/useOnlineStatus.ts` واختباره، وفُصلت مؤشرات الشريط في `src/layouts/NodeStatusBadges.tsx` لإبقاء إجراءات الجهاز في NodeRuntimeControl ضمن حد حجم المكوّن. يختبر `tests/e2e/sidebar-connectivity.spec.ts` السلوك في Chromium. حُدّثت ملفات layouts والحراس والتخزين وQueryClient وauthStore ومكوّنات المخزون ورسالة التوقعات والاختبارات المعنية وSTRUCTURE.md. لم يتغير الباك إند أو العقد أو الأنواع المولّدة.

#### نتائج الفحص وحدوده

| الفحص | النتيجة |
| --- | --- |
| البناء والتنسيق | نجح `npm run build` مع تنبيه Vite بوجود حزم تتجاوز 500 kB. نجح `npm run lint` وPrettier على ملفات TypeScript المتأثرة وعددها 29 ملفًا. ظهر تنبيه npm عن إعداد `http-proxy` في البيئة. |
| الاختبارات المستهدفة | نجح 120 اختبارًا في 8 ملفات و20 سيناريو Chromium في 6 ملفات أثناء التنفيذ. بعد إصلاح الحفظ نجح 36 اختبارًا لـ AppShell و5 سيناريوهات للجلسة والشريط. هذه الأعداد جزء من التشغيل الكامل. |
| Vitest | نجح `npm run test -- --maxWorkers=3 --testTimeout=15000`، 1040/1040 في 92 ملفًا. |
| Playwright | نجح 58/58 في Chromium مع MSW. استُخدم عاملان وخادم Vite محلي. |
| المراجعة | روجعت فروق Git والملفات الجديدة ونجح `git diff --check`. لا تغييرات في عقود الشبكة أو مسارات التطبيق. |

**مشكلات عولجت أثناء التحقق.** أظهرت الاختبارات توقعات قديمة لموضع اختيار الفرع وتبويب التسويات، وتداخلًا بين محددات اختبارات المخزون. صُححت التوقعات ووُجّه فحص السجل إلى التبويب المقصود. كشف الفحص البصري تكرار اسم الفرع على المحطة أحادية التعيين. نجح 57/58 في أول تشغيل كامل للمتصفح. فشل اختبار عزل الجلسة بسبب كتابة تفضيل الشريط عند الدخول. أصبح الحفظ بعد تغيير المستخدم للاختيار فقط، وبقي اختبار عزل بيانات الجلسة دون تعديل.

**القرار — APPROVED WITH LIMITATIONS.** اكتملت بنود الموجة الأحد عشر محليًا. تعذّر التحقق الحي من `GET /api/v1/canonical/capabilities` على منفذي 5001 و5002 بسبب رفض الاتصال. استُخدمت استجابات محاكاة دون تعديل ملفات البيئة. لا يثبت اختبار انقطاع المتصفح توفر خادم فرع حقيقي أو نجاح مزامنته الفعلية.

#### مراجعة مستقلة لـ Wave 7 · 15 ديسمبر 2026

أُعيد الفحص من شجرة العمل عند `797f6bd`، وهو تسليم Wave 6. تغييرات الموجة لم تُسجّل في Commit. لم يُستخدم سجل التسليم السابق دليلاً على الصحة. روجعت البنود الـ11 والأقسام المطوية الثلاثة، مع §1.2 و§4.3 ومواضع التكامل في ملف 15. احتُسب كل مربع تحقق مرة واحدة، ونُسب كل عيب لبنده الأساسي لتجنب تكرار العد.

**الحصيلة.** قبل المراجعة اكتملت 4 بنود، منها بند قائم ومختبر، واحتاجت 7 بنود إلى تصحيح أو استكمال. أُصلحت 11 ملاحظة، منها 8 عيوب أثبتتها اختبارات فشلت قبل الإصلاح ثم نجحت بعده، وتحسين وضوح للشريط وتصحيح للمحاكاة وتصحيح لنطاق التوثيق. لا عيب حرج أو عيب معروف مفتوح داخل النطاق. لا يشمل قرار الإغلاق التحقق الحي أو قياس نسبة تغطية الأسطر.

| البند | قبل المراجعة | ما اختُبر أو صُحّح | النتيجة |
| --- | --- | --- | --- |
| 1. الطي والحساب | جزئي | يعمل زر Topbar وCtrl+B مع تخطيط عربي، خارج الإدخال والحوارات ودون التكرار. تبقى حالة الطي بعد إعادة التحميل ويتحمّل التخزين المحظور. العرض والهامش 248 و68، والحركة 200ms مع خيار تقليل الحركة. يمنع AppShell تكرار الخروج أو التبديل أثناءه. | مكتمل |
| 2. التنقل | مكتمل | أثبت navItems ترتيب المجموعات الأربع وأيقونات الروابط التسعة وإخفاء المجموعات الفارغة. روجعت حالة الرابط النشط والشارات والأحرف الأولى والتلميحات والأسماء المقروءة وإجراءات الحساب في الوضعين. | مكتمل |
| 3. الشريط والفرع | جزئي | Topbar ثابت بارتفاع 64 مع العنوان والفواصل والأزرار الصغيرة. التمرير مرتبط بتغير المسار. الاختيار العام محصور في Overview. لا يُفقد كود الفرع إذا غاب الاسم، ولا تُخفي المؤسسة الطويلة اسم Cloud Hub. | مكتمل |
| 4. الاتصال | جزئي | يتابع useOnlineStatus الإشارتين ويفصل الاشتراكات. يطابق configureSessionNode سياسة القراءة والكتابة مع العقدة عند الدخول والاستعادة والتبديل. أُثبتت استعادة القراءة الفاشلة مرة واحدة وعدم تكرار الكتابة، وحفظ مسودة أثناء إشارة الانقطاع مع استمرار وصول الفرع المحاكى. | مكتمل |
| 5. التسويات وتغيير كلمة المرور | جزئي | فُحصت 7 توليفات للدور والوضع والكتابة، ونافذة السجل على Cloud. أُلغي اختيار تبويب لم يعد متاحًا ومُسح العكس المعلّق. يعود المستخدم للأرصدة ولا يُفتح نموذج بعد عودة المنحة. بقي رابط كلمة المرور على Cloud ورسالة الرابط المباشر محليًا. | مكتمل |
| 6. مصفوفة التوافق | موجود ومختبر | تنفذ StageGate وisNavItemVisible شرط الحد الأدنى. راجع appRouter المسارات الستة، وغطّت الاختبارات المرحلة 1، والمرحلة 2 التقليدية والانتقالية، وردود 3 على العقدتين. لا تستبدل منح الشراء sales:read أو صلاحية الفرع. | موجود ومختبر |
| 7. الجهاز وتحديث المنح | جزئي | لا تبقى نافذة الإعدادات مفتوحة بعد تغيّر المدير أو الفرع أو فقدان الإذن. اختُبر رفض الفروع الأخرى وإعادة الفحص عند الفتح والتركيز بعد Escape. تُتاح المزامنة للمدير والصيدلي المخوّلين فقط، والإعدادات للمدير المخوّل. | مكتمل |
| 8. رقم المرحلة والعكس وأسماء الفروع | جزئي | مُنع تسرب رقم المرحلة في رسالة خطأ الخادم في Production مع بقاء Retry ومرجع الدعم. لا يُمرّر onRequestReversal عند غياب الكتابة. اختبارات صفحات المبيعات تغطي رابط فاتورة مباشرًا واختيارًا متعدد الفروع وفقد آخر فرع. راجعنا مصادر الدليل في المخزون والموظفين والمستخدمين وقواعد إعادة الطلب. | مكتمل |
| 9. الهوية والعرض | مكتمل | يستخدم Login المقاس الكبير 40 من ForgeErpLogo وSidebar النسخة المدمجة، ولم تُعدّل Landing. اختُبر 1180px مع اسم طويل وشارة الانقطاع و7 عمليات معلقة. | مكتمل |
| 10. التحقق التفاعلي | جزئي | اختبارات RBAC المحلية تشغّل الآن عقدة branchLocal نفسها وتثبت اتجاه زر التبديل. ظل سيناريو الكاشير متعدد الفروع حالة اصطناعية لاختبار مسح العربة، منفصلاً عن قيد الفرع الواحد في الاستجابة الفعلية. فُحصت لوحة المفاتيح وتبديل الفرع وعزل المواقع. | مكتمل |
| 11. فحوص الإغلاق | مكتمل | أُعيد التشغيل من النسخة المعدلة. راجع النتائج أدناه. | مكتمل |

**المشكلات وأولوياتها**

- High — كان الضغط المزدوج يرسل طلبَي خروج، وتظل أزرار التبديل متاحة أثناء الطلب. أُضيفت حالة انتظار وقفل مؤقت لمساحة العمل. وكان ضبط سياسة الشبكة عند التبديل وحده قد يترك الجلسة المستعادة على سياسة العقدة السابقة. جُمعت تهيئة عميل الشبكة وعميل الاستعلامات في مسار واحد.
- Medium — أوقف وضع always افتراضيًا إعادة جلب القراءات عند الاتصال، ففُعّل refetchOnReconnect دون إعادة تنفيذ الكتابة. أُصلحت عودة نافذة الإعدادات وتبويب التسويات بعد استعادة الصلاحية، وضياع معرّف الفرع عند غياب الاسم. صُحّح أيضًا عدم تطابق العقدة مع ردود المحاكاة في اختبارَي الصيدلي والكاشير.
- Low — صُحّح اختصار تخطيط لوحة المفاتيح العربي، وإظهار المرحلة في خطأ القدرات، واقتطاع اسم وضع التشغيل مع رمز مؤسسة طويل. أُزيلت حصريًا تعديلات STRUCTURE.md المضافة أثناء التنفيذ السابق بعد مطابقة بصمتها، لأن الموجة لم تطلب تغيير مرجع البنية. بقي وصف البنية الأصلي، وتفاصيل الشريط المحدّثة في هذا السجل.

**حدود التغيير.** قبل المراجعة 27 ملفًا معدّلًا و4 جديدة. بعدها 26 معدّلًا و4 جديدة بلا حذف أو تغييرات مرحّلة. الإضافات الأربع هي `useOnlineStatus.ts` واختباره، و`NodeStatusBadges.tsx` و`sidebar-connectivity.spec.ts`. لم تتطلب المراجعة ملفات جديدة. لم تتغير طبقة النقل أو العقود أو الملفات المولدة أو الباك إند أو سجلّا MEMORY وPROGRESS-OMAR.

**نتائج إعادة التحقق**

| الفحص | النتيجة |
| --- | --- |
| مستهدف | مرّت 165 حالة في 11 ملفًا، ثم 50 حالة في ملفّي الشريط والاستعلامات بعد آخر تعديل. شغّلت المجموعة الموسّعة للمتصفح 25/25. الأعداد متداخلة ولا تُجمع. |
| بناء وجودة | نجح `npm run build` بعد تصحيح وسيط TypeScript في اختبار طلب الكتابة. عالج Vite عدد 2366 وحدة. نجح `npm run lint` وPrettier لـ29 ملف TypeScript. أطول مكوّن واجهة متأثر 149 سطرًا. تنبيها Vite لحجم الحزمة وnpm لإعداد http-proxy باقيان. |
| Vitest | نجح `npm run test -- --maxWorkers=3 --testTimeout=15000` في 1048/1048 اختبارًا ضمن 92 ملفًا في 272.32 ثانية. |
| Chromium وMSW | نجح 58/58 دون إعادة محاولات تلقائية. تعثّر فحص عودة زر الخروج بعد إعادة التحميل في تشغيل مستهدف سابق (18/19)، ثم مرّ دون تعديل الاختبار في التشغيل الموسع والكامل. لم يُحسم سبب التعثر الأول. |
| نسخة الإنتاج | ردود محلية معزولة للمراحل 1 و2 و3. عند التبديل من Cloud إلى BranchLocal ثم العودة مع جلستين مختلفتين، سُجّلت ثلاث قراءات auth/me وثلاث للقدرات وقراءة واحدة لحالة الجهاز، مع تحقق هوية كل طلب. اختُبر عرض 1180px ورمز مؤسسة بطول 30 واسم فرع طويل. مع تأخير الرد أرسل الضغط المزدوج طلب خروج واحدًا بلا Idempotency-Key، ولم يستجب تبديل العقدة للنقر أو التركيز حتى الخروج. |
| Git | مراجعة الفرق الكامل وفرق الفهرس والملفات الجديدة، وفحص `git diff --check` والمسافات ونهايات الملفات الجديدة. لا Commit أو Push. |

**العقود والقيود.** طوبقت المسارات وطرق الطلب لـ14 مسارًا في OpenAPI المرجعي ونسخة الباك إند. يجيز LocalNodeStatusDto غياب قيمة اسم الفرع أو رمزه. ينص FRONTEND.md في §8.8 على أن reset للتطوير فقط، بينما يصفه openapi.erp.yaml كعملية Admin، ويطبّق LocalNodeController سياسة AdminOnly مع السماح بالمزامنة للمدير والصيدلي. اتُّبع العقد الحالي و§1.2. الباك إند المحلي يعلن المرحلة 2 في المصدر. اقتصرت المرحلة 3 على محاكاة توافق المبيعات. تعذّر التحقق الحي من قدرات الخادمين بسبب ECONNREFUSED على 5001 و5002، ولم تُنفذ أي عملية مسح حقيقية. لم يتوفر مزوّد تغطية Vitest محليًا، فلا يُستنتج تغيّر نسبة تغطية الأسطر من عدد الاختبارات.

**قرار المراجعة — APPROVED WITH LIMITATIONS.** تحققت البنود الأحد عشر محليًا، وحدود التحقق موضّحة أعلاه.

### تسليم Wave 8 — الكتالوج والمخزون وعرض البيانات · 15 ديسمبر 2026

**نطاق التنفيذ** — البنود الـ 13 تحت 8.1–8.4 وشروط الإغلاق. كانت شجرة العمل نظيفة عند `bceb770` بعد تسليم Wave 7. روجع عقد OpenAPI المحلي وعقد الخادم و`ProductInventoryUsageChecker` لقيود التعديل فقط. لم تتغير العقود أو ملفات التوليد أو الباك إند، ولم تُضف طلبات أو شاشات مشتريات.

| البند | الموجود والتغيير ودليل التحقق |
| --- | --- |
| 8.1 | **موجود ومختبر** — أولوية إضافة المنتج واسم زر التعديل وجلب تفاصيل المنتج منفردًا. أضيف الطي الفردي والجماعي في `CategoryTreePanel` و`CategoryTreeNode` مع حساب الآباء في `categorySchema` وإبقاء مسار الاختيار ظاهرًا. يقرأ `useProductsPageState` و`ProductsPage` معرّف المنتج من الرابط، ويتوقف استعلام القائمة في التفاصيل. تحتفظ خانة التفاصيل في سجل المتصفح بالفلاتر ورقم الصفحة. شملت الاختبارات رابط منتج غير نشط، ومعرّفات فارغة ومشوّهة وصفرية، والرجوع إلى الصفحة الثانية وإعادة التحميل ثم الرجوع مع فلتر نشط. |
| 8.2 | يستخدم `StockBalanceProductRow` المكوّن الجديد `StockBalanceBranchTotals` عند التوسيع فقط، لعزل التحميل والخطأ وإعادة المحاولة وإبقاء الصف ضمن حد الحجم. يعيد استخدام استعلام الملخص الحالي. عُدّل `StockBalanceBatchTable` لتمييز الصلاحية وإخفاء الإصدار بصريًا. تُنسّق تكلفة الصف والتشغيلة والملخص بدقة 2–4 منازل عبر `formatUnitCost`. اختُبرت أعداد الطلبات وظهور مرجع الدعم مع 500 وإعادة المحاولة. |
| 8.2 | طُبّق خط المؤشرات على لوحة المتابعة وملخصَي المبيعات ونظرة المخزون، مع توضيح الكروت التفاعلية وتصغير إجراءات التحديث والمزامنة. نُقل تنسيق العملة إلى `src/lib/formatCurrencyAmount.ts` لتشترك فيه الميزات دون استيراد داخلي بينها. تختبر الحالات تجميع الآلاف والسالب والصفر والقيم المفقودة، وعملة الطلب الفعلية، ومنزلتين للمبالغ وحتى أربع لأسعار الوحدات، دون تغيير الحسابات. |
| 8.3 | **موجود ومختبر** — نسخ أرقام الطلب والفاتورة والمرتجع وSKU عبر `CopyButton` وقراءة الفروع حسب الصلاحية عبر `useSalesBranches` و`useHistoryBranchLabels`. عُدّلت بطاقات المرتجعات والاسترداد والإيصال لاختصار المراجع، مع التحقق من الرابط الكامل ونسخ رقم الحركة ومعرّف الاسترداد الكامل وبديل الفرع عند فشل الدليل. أُضيف تلميح UUID في فلتر الفاتورة. |
| 8.3 | أضيف `ClearFiltersButton` لتوحيد أشرطة المنتجات والطلبات والفواتير والمرتجعات والفروع والموظفين والمستخدمين مع إعادة استخدام معالجات التصفير. بقي إجراء الحالة الفارغة متاحًا. حُدّثت عناوين الأقسام ونصوص نطاق الموظفين واختيار الفاتورة والتنبؤات، مع الإبقاء على مجموعات التنقل الحالية. |
| 8.4 | حُدّثت المساعدة في `EditProductFormFields` و`ProductUomFormFields`. يحاكي `productHandlers` مراجع الاستخدام لكل منتج ووحدة. تغطي `productHandlers.test.ts` رفض 409 لكل نوع مرجع بمفرده، والسماح عند الإلغاء أو تعطيل الربط، وعدم قفل وحدة أخرى، وثبات قيد الوحدة الأساسية. يختبر `CategoryAndProductList` و`ProductDetailsView` بقاء المدخلات بعد الرفض ونجاح الحفظ المسموح. |

**التحقق المحلي** — نجح `npm run build` و`npm run lint` و`npm run test -- --maxWorkers=4 --testTimeout=20000` مع **1062/1062** في 92 ملفًا. نجحت الاختبارات المستهدفة في 14 ملفًا (198/198)، ثم 51/51 في إعادة فحص المخزون وأسعار الطلبات. نجح Chromium مع MSW في 58/58، وأُعيدت اختبارات الكتالوج والمخزون بعد آخر تعديل بنجاح 5/5. هذه الإعادات جزء من الفحوص وليست اختبارات إضافية مستقلة.

**ما ظهر أثناء الفحص** — صُحّحت توقعات الواجهة القديمة للأزرار والصياغة المالية بما فيها SAR، وسيناريو الرجوع في اختبار الكتالوج، ومحاكاة 500 إلى `INTERNAL_SERVER_ERROR` المعتمد كي يُختبر مرجع الدعم. نجح فحص الطي بالكيبورد عبر Enter وSpace. لم يظهر تجاوز أفقي في الشجرة أو ملخص التشغيلات عند 1180 و1280 بكسل. يبقى الحد الأدنى لمساحة العمل 1180 بكسل وفق `DESIGN.md`، ويظهر تمرير أفقي عند 390 بكسل.

**حدود التحقق — APPROVED WITH LIMITATIONS.** تعذّر التحقق الحي من Cloud وBranchLocal بسبب `ECONNREFUSED` على المنفذين 5001 و5002، فاختُبر التكامل محليًا عبر MSW. لا توجد اختبارات مُعطلة في التشغيل النهائي. حذّر Vite من حجم حزمة الإنتاج الرئيسية (1,355.10 kB قبل gzip) وأصدر npm تحذير إعداد `http-proxy`. لم تُغيّر إعدادات التشغيل أو تقسيم الحزم ضمن هذه الموجة.

#### مراجعة Wave 8 المستقلة — 16 ديسمبر 2026

**A. الخلاصة**

المرجع هو الكود المحلي مقابل `bceb770` وعقدا OpenAPI وملف 15 والبنود الثلاثة عشر في 8.1–8.4 مع الأقسام المطوية الأربعة وشروط الإغلاق. حُسب كل مربع مرة واحدة. كان 4 من 13 مستوفيًا، و8 جزئية، وواحد غير صحيح. عولجت 15 مشكلة بما فيها عيوب الاختبارات. تداخل الفلاتر والنسخ بين أكثر من بند لا يضاعف عدد المشكلات. النتيجة المحلية 13 من 13، وصفر عيوب معروفة باقية ضمن نطاق الفرونت. القيود في القسم F.

**B. المطابقة قبل المراجعة وبعدها**

| المتطلب | الحالة قبل المراجعة | المشكلة المكتشفة | الإصلاح | الحالة النهائية | دليل التحقق |
| --- | --- | --- | --- | --- | --- |
| 1 · شجرة الفئات | Fully Implemented | لا عيب مثبت | تثبيت السلوك الحالي | Already Implemented and Verified | يبدأ CategoryTreePanel مفتوحًا ويحمي categoryParents مسار الاختيار. طي فردي وجماعي بلا تغيير الفلتر. CategoryTreeNode يعرض FolderOpen والعدد ودليل التدرج وبديل الورقة والكود والوصف المقصوص وعنوانه. أسماء Edit محفوظة وأولوية الإضافة للمنتج. CategoryAndProductList وChromium أكدّا التركيز والسهم 24×24 |
| 2 · تفاصيل المنتج والرابط | Partially Implemented | تكرار المعرّف وحالة الأحرف والسجل عبر الحسابات والنموذج القديم ورفض القراءة | تحقق قبل الاستعلام وتقييد السجل والنافذة ومنع العرض المرفوض | Fully Implemented | ProductsPage وProductDetailsView واختبار catalog-details. رابط بارد خارج القائمة، طلب تفاصيل واحد، رفض الفارغ والمشوّه والصفري والمكرر، صفحة ثانية وفلتر وReload وBack ومعاملات أخرى و403 و404 |
| 3 · الأرصدة والتشغيلات | Partially Implemented | ملخص قديم بعد تغيير الوحدة ومخاطرة تكرار الإعادة | إبطال مفتاح المنتج بعد النجاح وحماية Retry | Fully Implemented | BalancesAndLocations وCategoryAndProductList. التوسيع وحده يفعل الملخص حسب الفرع والمنتج. Skeleton وتحذير 500 وإعادة. 400 و350 TAB وتكلفة 7.13 في المتصفح. التكلفة 78.00 و1.2575 والصفر والمفقود. نص ولون للصلاحية وrow_version خارج النص المرئي |
| 4 · المؤشرات والمبالغ | Fully Implemented | العرض صحيح مع تكرار دالة السعر | مشاركة formatProductUnitPrice | Fully Implemented | DashboardPage وsalesOrderSchema وPosStagingQueue وواجهات الفواتير والمرتجعات وStock Overview. text-metric وأرقام ثابتة، تمييز الروابط وحركة قابلة للتقليل وRefresh وSync Now صغيران. 16154.06 يعرض EGP 16,154.06 والسالب بإشارة واحدة والصفر بلا سالب. 1.2575 للوحدة و1.26 للمبلغ. لا تغيير للحساب أو قيمة DTO |
| 5 · نسخ أرقام المستندات وSKU | Already Implemented and Verified | لا عيب مثبت | إعادة استخدام CopyButton | Already Implemented and Verified | اختبارات النسخ والصفحات الأربع تقرأ الحافظة. أيقونة 14 وCheck لمدة 1500ms، اسم متاح، تنظيف المؤقت وفشل الحافظة |
| 6 · المراجع الخمسة | Partially Implemented | البديل في صف المرتجع كشف UUID عند غياب الاسم | توحيد مرجعي الفرع والفاتورة في الصف والبطاقة | Fully Implemented | SalesReturnsPage وSalesInvoicesPage وSalesOrderCheckout. دليل نشط وتاريخي مقيد بالصلاحية ثم Branch وأول 8. رابط Return # مختصر ووجهة كاملة، Refund مختصر مع title ونسخ كامل. رقم TXN للعرض والنسخ وID في title. UUID كامل فقط مع تلميح ومسح مستقل |
| 7 · الفلاتر والنصوص | Partially Implemented | ملخص المرتجعات يوحي بتطبيق فلتر الفاتورة، والتصفير غير دقيق | توضيح نطاق الملخص وتوحيد الاستعادة | Fully Implemented | اختبار SalesReturnsPage واتصال الواجهة. بانر الموظفين وEmptyState لاختيار الفاتورة وشرط ربط AI. العناوين تطابق Workspace وCatalog & Inventory وSales & POS وOrganization & Identity مع navItems |
| 8 · أشرطة المسح السبعة والروابط | Partially Implemented | اختيار جميع الفروع مقابل فرع افتراضي وتخصيص تاريخ فارغ | احتساب الاختلاف عن البداية وإعادة الفرع والوضع والصفحة | Fully Implemented | Products وOrders وInvoices وReturns وBranches وEmployees وUsers تستخدم زر ghost مع X. اختبارات الصفحات تتحقق من Clear filters والعودة والروابط بعد الاختصار |
| 9 · إرشادات التعديل وحدود المسؤولية | Fully Implemented | النصان يشرحان الاستخدام على مستوى المنتج والوحدة | الإبقاء على قرار الخادم ومعالجة الرفض في البند 11 | Already Implemented and Verified | EditProductFormFields وProductUomFormFields. لا طلب مشتريات. حماية الأساسية بمعامل 1، ولا قفل محلي لباقي الوحدات |
| 10 · محاكاة قواعد الاستخدام | Incorrectly Implemented | منع شامل في MSW وتوقع تفاصيل غير مرسلة | فصل المراجع بحسب المنتج والوحدة وتغطية البيع والمرتجع بلا ارتباط | Fully Implemented | productHandlers واختبار المتصفح. رفض 409 لكل مرجع نشط على حدة، والسماح بعد الإلغاء أو تعطيل الربط وتعديل الاسم ووحدة مختلفة. رفض BOX المستخدم ونجاح PACK28 وSTRIP وبقاء قيد 422 المستقل |
| 11 · أخطاء النماذج ونتيجة الحفظ | Partially Implemented | الاختبار لم يطابق نص النجاح الحقيقي والخادم يرد برسالة قديمة | تفسير الحالة المحددة وتأكيد غياب النجاح ثم ظهوره مرة واحدة | Fully Implemented | CategoryAndProductList وProductDetailsView. بقيت CAP و36 عند الرفض، ثم نجح الحفظ المسموح، واحتفظت 422 بأخطاء الحقول. مرجع الدعم مخصص لـ5xx |
| 12 · اختبارات الإغلاق | Partially Implemented | حالات حدودية ناقصة وتواريخ نسبية تعتمد على يوم التشغيل | إضافة حالات فعلية وبذر الفواتير بعد تثبيت الساعة | Fully Implemented | أُعيدت الملفات الستة المطلوبة ضمن 19 ملفًا. تأكد حد القاهرة والاستعلامات والعودة والنسخ والإعادة مع شبكة فاشلة |
| 13 · Build وLint وTest وسجل التسليم | Partially Implemented | سجل سابق موجود، لكن نتيجة الاختبار لم تتكرر على تاريخ المراجعة | إصلاح بيئة اختبار التاريخ وإعادة الفحوص وتحديث السجل | Fully Implemented | نتائج التشغيل الحالية في E، مع فصل التحقق الحي |

**C. الملفات**

ملفات الفرونت من جذر `apps/erp-frontend`. قبل المراجعة 75 ملفًا متتبعًا معدّلًا وثلاثة جديدة غير متتبعة، وفرق المتتبع ‎+955 / −427. أضافت المراجعة تعديلات في 11 ملفًا متتبعًا آخر موجودًا في المشروع. لا ملفات محذوفة أو مرحّلة. لا تعديل منفصل ثبت أنه خارج الموجة. استُبعدت التغييرات الأقدم من نقطة Wave 7، ومنها تغييرات الفريق منذ `1db9d72`. تعني الشرطة أن المراجعة لم تتطلب تعديلًا آخر.

<details>
<summary>مراجعة الملفات الـ89 وأسباب التعديلات</summary>

| الملف | التعديل السابق | نتيجة المراجعة | الإصلاح الإضافي |
| --- | --- | --- | --- |
| `16_FRONTEND_STAGE2_EXECUTION_WAVES.md` | بنود وتسليم التنفيذ الأول | سجل تاريخي | نتيجة المراجعة والأدلة والقيود |
| `src/features/branches/components/BranchesFilterBar.tsx` | زر مسح الفلاتر المشترك | يناسب الصلاحية | — |
| `src/features/branches/pages/BranchesPage.test.tsx` | تغطية العودة للوضع الافتراضي | نجح | — |
| `src/features/branches/pages/BranchesPage.tsx` | ربط المسح وعنوان المجموعة | يحافظ على نطاق الفروع | — |
| `src/features/dashboard/components/DashboardKpiTile.tsx` | خط المؤشر وتأثير الروابط | يراعي تقليل الحركة | — |
| `src/features/dashboard/components/DashboardOperationsSection.tsx` | تصغير Sync Now | الإجراء كما هو | — |
| `src/features/dashboard/components/dashboardFormatters.ts` | إعادة تصدير منسق العملة | عقد الاستدعاء محفوظ | — |
| `src/features/dashboard/pages/DashboardPage.test.tsx` | قيم موجبة وسالبة وصفر وكسور | يغطي المفقود والوحدات | — |
| `src/features/dashboard/pages/DashboardPage.tsx` | Workspace وزر Refresh صغير | سلوك التحديث محفوظ | — |
| `src/features/employees/components/EmployeesFilterBar.tsx` | زر المسح الموحد | يمرر حدث المسح | — |
| `src/features/employees/pages/EmployeesPage.test.tsx` | فحص إعادة الفلاتر | نجح | — |
| `src/features/employees/pages/EmployeesPage.tsx` | قيم البداية وعنوان الهوية | يحترم صلاحية الفرع | — |
| `src/features/inventory/components/BalancesAndLocations.test.tsx` | الملخص وخطأ الشبكة والإعادة ودقة التكلفة | يتحقق من الطلب والقيم | — |
| `src/features/inventory/components/StockBalanceBatchTable.tsx` | نص ولون للصلاحية وإطار ودقة وإخفاء الإصدار | بيانات الخادم محفوظة | — |
| `src/features/inventory/components/StockBalanceProductRow.tsx` | تركيب الملخص داخل التوسيع | لا طلب عند الطي | — |
| `src/features/inventory/components/StockOverviewKpiCards.tsx` | خط وقيم رقمية ثابتة العرض | سليم | — |
| `src/features/inventory/hooks/useInventoryBranchState.ts` | تنسيق التكلفة والنطاق | الحساب لم يتغير | — |
| `src/features/inventory/pages/InventoryPage.tsx` | عنوان مجموعة المخزون | مطابق | — |
| `src/features/inventory/schemas/inventoryAdjustmentSchema.ts` | دالة عرض تكلفة الوحدة | 2–4 منازل | — |
| `src/features/products/components/CategoryAndProductList.test.tsx` | طي الشجرة ورفض تعديل المنتج | توقع النجاح غير دقيق | النص الحقيقي ومفاتيح ملخصين وفشل ثم نجاح |
| `src/features/products/components/CategoryTreeNode.tsx` | السهم والعدد والوصف والقلم والدليل | قياس وتركيز واسم متاح | — |
| `src/features/products/components/CategoryTreePanel.tsx` | حالة الطي وأوامر الكل | يحمي الآباء المختارين | — |
| `src/features/products/components/EditProductFormFields.tsx` | توضيح نطاق استخدام المنتج | قرار الخادم محفوظ | — |
| `src/features/products/components/ProductDetailsHeader.tsx` | عنوان التفاصيل | النسخ محفوظ | — |
| `src/features/products/components/ProductDetailsView.test.tsx` | قيود التحويل والحفظ | فجوة صلاحيات ورسالة النجاح | 403 و404 مع نسخة مخزنة وتأكيد الرسالة الحقيقية |
| `src/features/products/components/ProductDetailsView.tsx` | سلوك سابق للتفاصيل | نسخة قديمة رغم الرفض | حجب البيانات والإجراءات عند 401 و403 و404 |
| `src/features/products/components/ProductForecastTab.tsx` | ربط ظهور المؤشرات بتوافر AI | لا وعد ببيانات حالية | — |
| `src/features/products/components/ProductInfoTab.tsx` | توحيد سعر المنتج | غلاف مكرر | استخدام دالة سعر المنتج المشتركة |
| `src/features/products/components/ProductTableRow.tsx` | مستهلك سابق لسعر القائمة | اعتماد على دالة في Hook | الاستيراد من مخطط المنتج |
| `src/features/products/components/ProductUomFormFields.tsx` | توضيح ارتباط الوحدة فقط | قيد الأساسية مستقل | — |
| `src/features/products/components/ProductUomTableRow.tsx` | توحيد سعر الوحدة | غلاف مكرر | إعادة استخدام دالة السعر |
| `src/features/products/components/ProductsCatalogView.tsx` | عنوان مجموعة الكتالوج | إضافة المنتج تظل أساسية | — |
| `src/features/products/components/ProductsFilterBar.tsx` | زر المسح الموحد | سليم | — |
| `src/features/products/hooks/useCatalogMutations.ts` | إبطال سابق للقائمة والأرصدة | الملخص قديم | إبطال ملخصات المنتج بعد نجاح تعديل وحدته الأساسية |
| `src/features/products/hooks/useProductsPageState.ts` | ربط الرابط بحالة القائمة وتعليق طلباتها | تسرب حالة ونموذج قديم | تقييد السجل والنافذة بالسياق ونقل تنسيق السعر |
| `src/features/products/pages/ProductsPage.test.tsx` | الرابط والصفحة والعودة والنسخ | حالات ناقصة | معرّف كبير الأحرف وتكرار وحساب مختلف وBack أثناء التعديل |
| `src/features/products/pages/ProductsPage.tsx` | شاشة المعرّف غير الصالح | التحقق متأخر | استهلاك نتيجة التحقق المشتركة |
| `src/features/products/schemas/catalogErrorMapper.ts` | معالجة عامة سابقة | رسالة قديمة محدودة | تفسير الرفض المعروف فقط دون المساس بتفاصيل الحقول |
| `src/features/products/schemas/categorySchema.ts` | استخراج الآباء والمسار | اختبارات الفروع والدورات | — |
| `src/features/products/schemas/productSchema.ts` | مخطط المنتج القائم | حاجة لتحقق مبكر وتنسيق موحد | readProductLink وformatProductUnitPrice |
| `src/features/sales/components/checkout/CheckoutReceiptView.tsx` | رقم الحركة للعرض والنسخ والمعرّف في title | الإيصال مقروء | — |
| `src/features/sales/components/invoices/InvoicesFilterBar.tsx` | زر المسح الموحد | اتصال صحيح | — |
| `src/features/sales/components/invoices/SalesInvoiceDetailHeader.tsx` | عنوان المبيعات | النسخ محفوظ | — |
| `src/features/sales/components/invoices/SalesInvoiceLinesTable.tsx` | دقة سعر الوحدة | الإجماليات منزلتان | — |
| `src/features/sales/components/invoices/SalesInvoiceRefundsCard.tsx` | رابط مرتجع مختصر | الوجهة كاملة | — |
| `src/features/sales/components/invoices/SalesInvoicesHeader.tsx` | مجموعة المبيعات | مطابق | — |
| `src/features/sales/components/invoices/SalesInvoicesSummaryBar.tsx` | خط المؤشرات | ست قيم ظاهرة | — |
| `src/features/sales/components/invoices/invoiceFilters.ts` | مقارنة فلاتر سابقة | فرع البداية غير محسوب | مقارنة بالفرع الفعلي |
| `src/features/sales/components/invoices/invoiceFormatters.ts` | تصدير منسق المبالغ | سليم | — |
| `src/features/sales/components/orders/CatalogUomSelector.tsx` | أسعار وحدات الخيارات | دقة حتى أربع | — |
| `src/features/sales/components/orders/OrderLinesReadOnlyTable.tsx` | دقة السعر المحفوظ | الحساب محفوظ | — |
| `src/features/sales/components/orders/OrderRepricingAlert.tsx` | عرض السعر قبل وبعد | دقة موحدة | — |
| `src/features/sales/components/orders/OrdersFilterBar.tsx` | زر المسح الموحد | اتصال صحيح | — |
| `src/features/sales/components/orders/OrdersHistoryPanel.tsx` | تصفير سابق للطلبات | جميع الفروع بدل الافتراضي | إعادة الفرع الأصلي |
| `src/features/sales/components/orders/PosCartLineRow.tsx` | دقة سعر السلة | المبالغ محفوظة | — |
| `src/features/sales/components/orders/PosStagingQueue.test.tsx` | توقع SAR من البيانات | يثبت العملة الفعلية | — |
| `src/features/sales/components/returns/ReturnInvoicePicker.tsx` | EmptyState مع إرشاد للصفحة السابقة | الترقيم محفوظ | — |
| `src/features/sales/components/returns/SalesReturnHeaderCard.tsx` | بديل الفاتورة المختصر | اختلاف مع القائمة | مشاركة صياغة الفرع والفاتورة |
| `src/features/sales/components/returns/SalesReturnRefundsCard.tsx` | اختصار ونسخ Refund | القيمة المنسوخة كاملة | — |
| `src/features/sales/components/returns/SalesReturnTableRow.tsx` | صف موجود للقائمة | ظهور UUID عند فقد الاسم | نفس بديل التفاصيل والوجهة الكاملة |
| `src/features/sales/components/returns/SalesReturnsFilterBar.tsx` | تلميح UUID والمسح المنفرد والعام | سليم | — |
| `src/features/sales/components/returns/SalesReturnsHistoryCard.tsx` | ملخص متاح في الأب | اشتراك إضافي في الابن | تمرير نتيجة الاستعلام وحالة الفلتر |
| `src/features/sales/components/returns/SalesReturnsSummaryBar.tsx` | خط المؤشرات | دلالة الإجمالي غير واضحة | توضيح نطاقه وإعادة استخدام نتيجة الأب |
| `src/features/sales/components/returns/SettleRefundModal.test.tsx` | توقعات مبالغ التسوية | توافق مع العملة | — |
| `src/features/sales/components/returns/returnDisplay.ts` | تصدير العملة المشتركة | نقص بدائل موحدة | دالتا مرجع الفرع والفاتورة |
| `src/features/sales/hooks/usePosStagingQueue.ts` | سعر الخيار والوحدة | دون تغيير التجميع | — |
| `src/features/sales/hooks/useSalesInvoicesFilters.ts` | تصفير سابق للفواتير | الفرع والتاريخ المخصص | توحيد معيار التغيير والتصفير |
| `src/features/sales/hooks/useSalesReturnsHistoryFilters.ts` | حالة تاريخ سابقة | تخصيص بلا تواريخ | احتساب وضع المدى نفسه |
| `src/features/sales/pages/SalesInvoicesPage.test.tsx` | النسخ والرابط الكامل | فلاتر لم تختبر | اختيار جميع الفروع والتاريخ المخصص |
| `src/features/sales/pages/SalesOrderCheckout.test.tsx` | نسخ رقم الحركة وتنسيق الباقي | سليم | — |
| `src/features/sales/pages/SalesOrderDetailPage.tsx` | عنوان المجموعة | نسخ الطلب محفوظ | — |
| `src/features/sales/pages/SalesOrdersPage.test.tsx` | النسخ والعملة | ينقص فرع البداية | اختبار الرجوع إليه |
| `src/features/sales/pages/SalesOrdersPage.tsx` | عنوان المبيعات في الحالتين | مطابق | — |
| `src/features/sales/pages/SalesReturnDetailPage.tsx` | عنوان المبيعات | دليل الفروع الموجود كاف | — |
| `src/features/sales/pages/SalesReturnsPage.test.tsx` | النسخ وبديل الفرع | تاريخ غير ثابت وتغطية ناقصة | إعادة بذر التواريخ وفحص القائمة والتخصيص ونطاق الملخص |
| `src/features/sales/pages/SalesReturnsPage.tsx` | عنوان المجموعة | مطابق | — |
| `src/features/sales/schemas/salesOrderSchema.test.ts` | توقع العملة الفعلية | سليم | — |
| `src/features/sales/schemas/salesOrderSchema.ts` | تصدير منسق واحد | لا مساس بالحساب | — |
| `src/features/users/components/CreateUserFormModal.tsx` | تنسيق نطاق الموظفين | قفل الإغلاق أثناء الحفظ محفوظ | — |
| `src/features/users/components/UsersFilterBar.tsx` | زر المسح الموحد | سليم | — |
| `src/features/users/pages/UsersPage.test.tsx` | اختبار المسح | نجح | — |
| `src/features/users/pages/UsersPage.tsx` | الربط والعنوان | الفرع المسموح محفوظ | — |
| `src/mocks/productHandlers.test.ts` | مراجع مستقلة وملغاة | توقع حقول غير واقعية | بيع ووحدة مستقلة ومرتجع بلا وحدة و409 مطابق |
| `src/mocks/productHandlers.ts` | مراجع محلية لموانع التعديل | قفل شامل ورسالة زائدة | مطابقة الوحدة المحددة واستجابة الخادم |
| `tests/e2e/catalog-details.spec.ts` | الرجوع وإعادة التحميل | توقع رفض PACK28 الجديد | إثبات نجاحه ورفض BOX المستخدم وبقاء قيمته |
| `tests/e2e/stage2-pos-checkout.spec.ts` | تنسيق مبالغ الإيصال | التحقق من الإجماليات محفوظ | — |
| `src/components/ui/ClearFiltersButton.tsx` | جديد قبل المراجعة للواجهات السبع | زر ghost وأيقونة X | — |
| `src/features/inventory/components/StockBalanceBranchTotals.tsx` | جديد قبل المراجعة لملخص الفرع | إعادة المحاولة تحتاج حماية | تعطيل النقر المتكرر أثناء الطلب |
| `src/lib/formatCurrencyAmount.ts` | جديد قبل المراجعة لتنسيق مشترك | Intl مع دقتين دون تغيير القيم | — |

</details>

**D. المشكلات والإصلاحات**

| الأولوية | سبب الخلل وأثره | ما عولج |
| --- | --- | --- |
| Critical · 0 | لم تُثبت مشكلة حرجة ضمن النطاق | — |
| High · 1 | بعد 403 أو 404 كانت نسخة القائمة أو الذاكرة تظل قابلة للعرض مع إجراءاتها | حجب المنتج عند 401 و403 و404، واشتراط نجاح قراءة التفاصيل للتعديل مع بقاء إعادة المحاولة |
| High · 2 | سجل التفاصيل كان يستعيد بحثًا وفئة وصفحة لحساب سابق في نفس المتصفح | ربط الاستعادة بالعقدة ونمط التشغيل والمؤسسة والمستخدم، مع اختبار سجل حساب آخر |
| Medium · 3 | رفض أو طلب خاطئ عند اختلاف حالة أحرف UUID وقبول أكثر من productId | تطبيع المعرف والتحقق قبل تفعيل الاستعلامات، مع الحفاظ على معاملات الرابط الأخرى |
| Medium · 4 | بقاء نافذة تحرير المنتج بعد Back لأن الصفحة بقيت مركبة | إعادة ضبط النافذة عند تغير المنتج أو سياق الصلاحية |
| Medium · 5 | مفتاح ملخص الفرع لا يبطل عند نجاح تغيير الوحدة الأساسية | إبطال مطابق للمنتج عبر فروعه بعد النجاح فقط. بقي ملخص المنتج الآخر صالحًا |
| Medium · 6 | اختيار جميع الفروع في الطلبات والفواتير كان غير مميز عن البداية، وقد يوسّع التصفير النتائج | مقارنة الاختيار بالفرع الابتدائي وإعادته مع احترام نطاق القراءة |
| Medium · 7 | تخصيص تاريخ فارغ كان يخفي زر المسح في الفواتير والمرتجعات | اعتبار وضع CUSTOM نفسه تغييرًا وإعادة ALL_TIME عند المسح |
| Medium · 8 | ملخص المرتجعات يوحي بأن إجمالي المبالغ مُرشّح بمعرّف الفاتورة مع اشتراكين في نفس الاستعلام | بيان أن المعرف يخص الجدول فقط وتمرير نتيجة الأب. الاشتراكان لا يثبتان وحدهما تكرار طلب HTTP |
| Medium · 9 | غياب رقم الفاتورة أو اسم الفرع كشف معرّفات كاملة في الجدول | استخدام بدائل مختصرة مشتركة والإبقاء على الرابط الكامل واختبار فشل الدليل |
| Medium · 10 | محاكاة تاريخ المنتج منعت تغيير أي وحدة، واختبار المتصفح كرّس رفض وحدة جديدة | تحديد الوحدات المستخدمة وحالات البيع والمرتجع دون وحدة. اختبار مستقل للسماح والمنع |
| Medium · 11 | المحاكاة أضافت حقولًا لرفض الاستخدام بينما الخادم يعيد رسالة عامة تحصر السبب في المخزون | محاكاة الرسالة الفعلية بلا تفاصيل، وتفسير هذا الرد المحدد فقط للمستخدم. تبقى الردود المفصلة قابلة للعرض |
| Medium · 12 | التحقق من غياب رسالتي نجاح لا تطابقان النص الفعلي كان قد ينجح خطأ | مطابقة نص النجاح باسم المنتج أو الوحدة، والتحقق من عدم ظهوره بعد الرفض ثم ظهوره مرة واحدة |
| Medium · 13 | بذر الفواتير قبل تثبيت الساعة غيّر نتيجة حد 14 يومًا حسب يوم التشغيل | بذر جديد بعد ضبط وقت القاهرة مع إبقاء توقيت الطلب وتوقعات الفواتير كما هي |
| Low · 14 | تكرار منطق سعر المنتج بين القائمة والتفاصيل والوحدة | دالة مشتركة في الميزة تعتمد على منسق العملة العام |
| Low · 15 | زر الإعادة لم يكن يحمي من النقر أثناء طلب تحديث جارٍ مع خطأ سابق | ربط حالة الزر بـisFetching لمنع تكرار الإجراء |

**E. نتائج التشغيل بعد الإصلاح**

| الفحص | النتيجة | التفاصيل |
| --- | --- | --- |
| مستهدف | 264/264 في 19 ملفًا | منها 107 في الملفات الستة الإلزامية. فشلت أولًا 10 من 11 حالة منتقاة ثم نجحت الـ11. فشلت 5 من 7 حالات محاكاة منتقاة قبل تصحيحها. ظهر خلل الساعة عند 263/264، ونجحت الإعادة الكاملة |
| Build | ناجح | `npm run build` عبر TypeScript وVite، 2369 وحدة. الحزمة الرئيسية 1,356.09 kB، وبعد gzip ‏410.21 kB. تحذير تجاوز 500 kB بعد التصغير |
| Lint | ناجح | `npm run lint`، لا أخطاء أو تحذيرات ESLint. تحذير npm عن إعداد http-proxy منفصل |
| Vitest | 1073/1073 في 92 ملفًا | `npm run test -- --maxWorkers=4 --testTimeout=20000` مع تقريري default وjson. المدة 198.01 ثانية، صفر فشل أو تخطٍ أو TODO. الأرقام التالية تقسيم حسب مسارات الملفات لأن Vitest لا يضع وسمًا موحدًا لنوع كل حالة |
| Unit Tests | 299/299 في 22 ملفًا | ملفات test.ts للمخططات والمكتبات والمسارات والمتاجر |
| Integration Tests | 295/295 في 21 ملفًا | ملفات الصفحات وAppShell وappRouter وMSW |
| اختبارات مختلطة | 479/479 في 49 ملفًا | المكوّنات والـHooks والجلسات والبنية المشتركة. لا تُجمع الإعادات أو العينة المستهدفة مع الإجمالي |
| E2E Tests | 58/58 في Chromium | Playwright محلي مع MSW، عاملان وبدون إعادة تلقائية، 3.6 دقيقة. شمل التوافق القائم للمبيعات والصلاحيات في نمطي التشغيل |
| التحقق البصري | ناجح على الشاشات المفحوصة | عند 1180 و1440 بكسل فُحصت المنتجات والأرصدة والفواتير والمرتجعات واللوحة. لم يتجاوز عرض الصفحة النافذة. أُعيد التقاط المرتجعات بعد انتظار محتواها بدلًا من عنصر انتقالي. Enter وSpace أبقيا التركيز على سهم الفئة. الحد الأدنى الموثق 1180 |
| Contract Compliance | مطابق محليًا مع حدود F | GET للمنتج والتصنيفات وملخص المخزون والمرتجعات والفواتير والفروع، وPATCH للمنتج والوحدة. مراجعة المعاملات وحقول الاستجابة والتطبيع والأخطاء ومفتاح Idempotency-Key |
| Architecture Compliance | ناجح | مسار الـUI إلى الـHooks عبر عميل API وTanStack Query القائمين. لا تعديل للمولد أو إضافة Store أو عميل. حد 150 سطرًا مستوفى لملفات واجهة TSX المعدلة خارج الاختبارات وملفي E2E، ولا any أو إسكات لفحص جديد |
| Regression Review | ناجح ضمن التغطية المحلية | مستهلكو العملة والنسخ وسعر الوحدة وملخص الفرع والروابط والفلاتر. شملت الجلسة و401 و403 و422 و409 و5xx وفشل الشبكة واستعادة الدفع ومنع التكرار والفرع وCloud وBranchLocal. لا ادعاء بتجربة كل توليفة يدويًا |
| Git Diff Review | ناجح | status وdiff وstat وcached وملفات untracked وdiff --check. شجرة العمل تضم 86 ملفًا معدّلًا و3 جديدة، ولا حذف أو staging أو commit أو push |

**مسارات التحقق التعاقدي**

- يقرأ `useProductsPageState` الرابط ويوقف طلب القائمة في التفاصيل. يجلب `useProductQuery` المنتج عبر `GET /products/{id}`. صلاحية القراءة inventory:read، والكتابة مقيدة بسياق Cloud وصلاحية inventory:write لدوري Admin وPharmacist. يظل التعديل عبر `PATCH /products/{id}` أو `PATCH /products/{id}/uoms/{uomId}` بمفتاح المحاولة القائم. يعيد الخطأ المستخدم إلى النموذج نفسه قبل إعادة المحاولة المسموح بها.
- يستدعي توسيع الصف `useInventorySummaryQuery` لقراءة `GET /inventory/summary` بمفتاح يضم branch_id وproduct_id. تظهر حقول total_on_hand_qty_base وtotal_available_qty_base وweighted_average_unit_cost_base بعد التطبيع. فصل عرض التكلفة والكمية يمنع تغيير الحسابات.
- يحترم `useSalesBranches` و`useHistoryBranchLabels` نطاق الفروع تحت sales:read. يرسل `GET /sales-returns` معامل invoice_id الكامل عند صلاحيته. لا يقبله `GET /sales-invoices/summary` لذلك يُحسب الملخص المعروض للمرتجعات بحسب الفرع والتاريخ. لا استنتاج لفاتورة محددة من ذلك الإجمالي.

**F. قيود وملاحظات منفصلة**

- **الخادم** — أعاد المنفذان المحليان 5001 و5002 رفض الاتصال ECONNREFUSED عند فحص `GET /api/v1/canonical/capabilities`. لا يوجد إثبات حي على Cloud أو BranchLocal. يستخدم ProductService وProductUomService رسالة HistoricalUomModificationForbidden نفسها عند رفض ProductInventoryUsageChecker. النص القديم لا يذكر جميع أسباب الرفض ولا يحدد الحقل، لذلك يذكر الفرونت الأسباب المحتملة دون الجزم بمرجع معين.
- **العقد** — يضيف `apps/erp-backend/contracts/openapi.v1.json` استجابة 403 لقراءة الفروع، بينما يسرد `contracts/openapi.erp.yaml` الحالات 200 و401 و422 لهذه العملية. لا اختلاف مؤثر على شكل النجاح الذي تعتمد عليه الموجة. لا تدعم عملية ملخص الفواتير invoice_id. لم تتغير العقود.
- **الاختبارات والبيئة** — يحاكي MSW مراجع مستقلة للكتالوج، ولا يمثل قاعدة بيانات موحدة مع بيانات المبيعات. لا يتوفر مزود تغطية Vitest محليًا لقياس نسبة الأسطر، ولا تعني زيادة الاختبارات إثبات تغير تلك النسبة. تحذيرا حجم الحزمة وإعداد npm سابقان. لم تُغيّر إعدادات البيئة أو تقسيم الحزم أو MEMORY أو PROGRESS-OMAR.
- **المتابعة** — عند توافر الخادمين يُعاد التحقق من الصلاحيات والملخصات وردود رفض تعديل المنتج والوحدات على بيئة اختبار. لا عمل إضافيًا للمراحل الأخرى في هذا التسليم.

**G. القرار — APPROVED WITH LIMITATIONS**

اكتملت متطلبات Wave 8 في التحقق المحلي. يظل إثبات التكامل مع خادمين فعليين وقياس نسبة تغطية الأسطر خارج نتائج هذا التشغيل.

### تسليم Wave 9 — إلغاء الطلب والدفع والطباعة · 16 ديسمبر 2026

**APPROVED WITH LIMITATIONS** — اكتملت بنود الموجة الستة محليًا على أساس `b443c4c`. راجعت الفروق منذ `1db9d72` وعقدَي OpenAPI المحليين لطلبات الإلغاء والإتمام وبيانات مستندات البيع. لم تتغير العقود أو ملفات التوليد أو الباك إند.

- **موجود ومختبر** — أعدت استخدام دعم `data-autofocus` في `modalFocus`، واختصاري F2 وEnter و`Exact Amount`، واستعادة الدفع المعلّق بمفتاح المحاولة نفسه. بقيت صلاحيات BranchLocal ومحدّثات الكاش كما هي. غطّت اختبارات المتصفح الدخول والبحث وفتح المنتج والرجوع والبيع النقدي بالمبلغ الدقيق وبمبلغ أكبر والاستعادة والمرتجعات. شملت مجموعة Vitest اختبارات الكتالوج والأرصدة ولوحة المعلومات القائمة.
- **9.1** — عدّلت `CancelOrderModal` و`OrderCheckoutWorkspace` و`salesOrderSchema` و`salesOrderErrorMapper`. الاختيار الفارغ يرسل `{}`، والأسباب الستة والسبب المخصص ترسل `reason` فقط. تحققت من التشذيب والفراغ وحد 500 والعدّاد وإعادة الفتح وأخطاء 422. يستخدم `CheckoutFormBody` و`checkoutSchema` التركيز عند الفتح واقتراحات EGP الأعلى من الإجمالي، حتى أربعة بلا تكرار ودون فئة 500 ثابتة. ثبّتت عرض الأرقام في ملخصات الدفع والطلب والسلة والباقي وصفوف الانتظار.
- **9.2** — حدّثت `CashCheckoutModal` و`CheckoutReceiptView` لعرض بنود الإيصال بقيم الاستجابة دون طلب إضافي. عدّلت صفحتي تفاصيل الفاتورة والمرتجع وترويستيهما وملخص الفاتورة وجداول المستندين و`main.css`. أضفت إلى `Table` تسمية طباعة اختيارية للأعمدة على الورق الضيق. يجمع `SalesPrintButton.tsx` استدعاء الطباعة للمستندات الثلاثة. جمعت اختبارات المتصفح المشتركة في `stage2-sales-documents.spec.ts` لتغطية المسار عبر الشاشات دون تضخيم ملفّي الدفع والمرتجعات.
- **التحقق** — نجح 103/103 في 10 ملفات مستهدفة، ونجحت السيناريوهات الثلاثة الجديدة منفردة. حدّثت اختبارات مخططي الإلغاء والدفع وصفحات الطلبات والدفع والفواتير والمرتجعات. أصلحت تكرار مفتاح React وتحققت من قيمة حقل الدفع رقميًا ومن تنسيق الباقي المعروض. توقفت محاولات أولية بسبب منع اتصال قياس خارجي من بيئة التشغيل، ثم اكتملت الفحوص محليًا بعزل الاتصال الخارجي. نجح `npm run build` مع تحذير حجم الحزمة، و`npm run lint`، و`npm run test -- --maxWorkers=4 --testTimeout=20000` بنتيجة 1075/1075 في 92 ملفًا، وChromium مع MSW بنتيجة 61/61. نجح فحص Prettier للملفات البرمجية المتغيرة و`git diff --check`.
- **معاينة الطباعة والقيود** — راجعت 12 ملف PDF من Chromium للإيصال والفاتورة والمرتجع على A4 وعرض 80 مم، بنسخة عادية ونسخة طويلة بصفوف محاكاة لاختبار التخطيط. تحققت من العناوين والأرقام والبنود والإجماليات وغياب أدوات التنقل والصفحات الفارغة وظهور البنود الـ36 مرة واحدة في كل نسخة طويلة. لم تُختبر طابعة فعلية. تعذر الاتصال بـ `GET /api/v1/canonical/capabilities` محليًا على المنفذين 5001 و5002، فبقي التحقق الحي من Cloud وBranchLocal معلّقًا.

#### مراجعة Wave 9 المستقلة — 16 ديسمبر 2026

**A. ملخص المراجعة**

قارنت الحالة المحلية بـ `b443c4c` (Wave 8). شملت القراءة تعليمات ملف 16 العامة والتفاصيل المطوية الثلاثة في 9.1 و9.2 وشروط الإغلاق، وملف 15 §§12.9 و12.12.1 و12.16.4، وملفات الذاكرة والبنية والتصميم وتقدّم عمر والعقود المحلية. وحدة العد هي مربع المتطلب، مع فحص كل تفاصيله أدناه. من 6 بنود كان 2 مكتملين و4 جزئية قبل الإصلاح، ولا بند مفقود بالكامل. عولجت 10 مشكلات متمايزة. تكرار المشكلة في أكثر من شاشة أو اختبار لا يزيد العدد. النتيجة 6/6 محليًا، وصفر مشكلات معروفة قابلة للإصلاح متبقية في نطاق الموجة.

**B. مطابقة البنود وتفاصيلها**

| المتطلب | الحالة قبل المراجعة | المشكلة المكتشفة | الإصلاح | الحالة النهائية | دليل التحقق |
| --- | --- | --- | --- | --- | --- |
| 1 · إلغاء المسودة | Partially Implemented | إرسال متزامن، خطأ 422 عام للاختيار الجاهز، واختلاف حد الطول في MSW | منع التكرار وعرض تفاصيل السبب ومطابقة الطول | Fully Implemented | اختبارات salesOrderSchema وSalesOrdersPage وsalesHandlers واختبار المتصفح فحصت الطلب والترويسة ونتيجة الإلغاء |
| 2 · الدفع واستعادة المحاولة وثبات الأرقام | Partially Implemented | تبديل مفتاح المحاولة، نافذة قديمة بعد تبديل الفرع، وتكرار الإرسال | مطابقة المبلغ والملاحظة، إعادة ضبط مساحة الطلب عند تغيير السياق، وحماية الطلب الجاري | Fully Implemented | SalesOrderCheckout وstage2-checkout-recovery يثبتان بقاء نفس المفتاح والدفع والفاتورة والحركة والرصيد |
| 3 · التركيز واقتراحات النقد والتحقق قبل الإرسال | Partially Implemented | التقريب العددي كان يرفض قيمًا صحيحة ويسمح بتغيّر قيم كبيرة | التحقق بالسنتات ومقارنة القيمة بالنص الأصلي | Fully Implemented | checkoutSchema وSalesOrderCheckout وChromium، بما فيها 131072.02 وحدود الكسور والضغط على Enter |
| 4 · طباعة الإيصال والفاتورة والمرتجع | Partially Implemented | نقص تفسير فرق سعر البند عن الإجمالي والوحدة البديلة، وفقدان التركيز والتفاف رأس عمود | إظهار ضريبة البند وخصمه ومعرّف الوحدة عند غيابها، تركيز العنوان وتحسين الطباعة | Fully Implemented | stage2-sales-documents و12 ملف PDF وفحص 36 بندًا في كل نسخة طويلة |
| 5 · دورة المستخدم والاختبارات والمعاينات | Fully Implemented | لم يكن الدليل السابق كافيًا للحالات المكتشفة | توسيع الاختبارات مع إعادة دورة البحث والبيع والإرجاع والطباعة | Already Implemented and Verified | اختبارات الكتالوج والمخزون ولوحة المعلومات وصفحات المبيعات، وملفات stage2-pos-checkout وstage2-checkout-recovery وstage2-returns وstage2-sales-documents |
| 6 · أوامر الجودة وسجل التسليم | Fully Implemented | يلزم دليل جديد بعد الإصلاح | إعادة تشغيل الأوامر ومراجعة الفرق وتحديث السجل | Already Implemented and Verified | النتائج والقيود في E وF |

**تفاصيل التتبع**

- **الإلغاء** — يفتح OrderCheckoutWorkspace نافذة جديدة للمسودة القابلة للتعديل فقط. يختبر salesOrderSchema ترتيب الخيارات وقيمها حرفيًا (فارغ، الأسباب الستة، OTHER). الإرسال الفارغ ينتج `{}`، وبقية الاختيارات تنتج `{ reason }` فقط. النص المخصص الفارغ بعد التشذيب مرفوض، و500 مقبولة و501 مرفوضة. الحقل والعدّاد الحي يظهران مع OTHER فقط. الإغلاق بـ Escape ثم إعادة الفتح لا يرسل النص السابق. يتحول خطأ السبب إلى custom_reason أو تنبيه النموذج وفق الاختيار.
- **الطلبات** — من CancelOrderModal وCashCheckoutModal إلى useCancelSalesOrderMutation وuseCompleteSalesOrderMutation ثم executeWithDurableIdempotency وsalesOrdersApi وapiClient. طلبا POST إلى `/api/v1/sales-orders/{id}/cancel` و`/complete` لفرع المستخدم على BranchLocal وفق PosCashierOrAdmin وsales:write مع Idempotency-Key. الإتمام CASH كامل، والملاحظة اختيارية. يجري التطبيع في salesNormalizers. يحدّث الإلغاء تفاصيل الطلب والقوائم ولوحة المعلومات، ويعيد الإتمام التحقق من الطلبات والفواتير والمخزون وحالة العقدة ولوحة المعلومات. لا تعديل على المفاتيح أو الجلسة أو سياسة إعادة المحاولة. قراءة الفاتورة والمرتجع عبر GET بسياسة SalesReadAccess ونطاق الفرع، والطباعة من البيانات المعروضة دون طلب جديد.
- **موجود ومختبر** — focusModal يحترم data-autofocus ويتجاوز المعطّل، ويظل التنقل بـ Tab محصورًا. F2 خارج حقول التحرير فقط مع مسودة محفوظة. Exact Amount مستقل. اقتراحات quickCashAmounts لعملة EGP تبدأ بمضاعف العشرة الأعلى ثم 20 و50 و100 و200، أعلى من المطلوب وبحد أربعة بعد إزالة التكرار. لا توجد فئة ثابتة 500. اختُبر 9.99 و10 و20 و49.99 و100 و200 و336 والقيم غير الموجبة وغير المحدودة والعملة الأخرى، وبقيت الأرقام ثابتة العرض في المواضع الخمسة. اختُبر الدفع الناقص وكسور تتجاوز منزلتين ورفض 422 ونفاد المخزون 409.
- **المستندات** — ينفذ SalesPrintButton أمر window.print للأسماء الثلاثة. في وضع الطباعة فقط يُستبعد غلاف التطبيق وأزرار الإجراءات وتبقى رؤوس المستندات والهوية والبنود والإجماليات. بيانات الإيصال من CompletedSaleLineDto وSalesPaymentDto. لا يؤخذ اسم المنتج أو الوحدة من المسودة إلا عند تطابق المعرّفات. فحصت الصورة المرئية وقرأت نص الصفحات للتأكد من أرقام المستندات وعدم سقوط صفوف.

**C. مراجعة الملفات**

قبل المراجعة ظهر 33 ملفًا معدّلًا وملفان جديدان غير متتبّعين. بعد المراجعة 40 معدّلًا وملفان جديدان، بلا حذف أو تغييرات مرحّلة. قرأت الملفين الجديدين كاملين. شملت الإصلاحات 7 ملفات كانت مطابقة لـ HEAD عند البداية وتتصل مباشرة بالدفع أو بمحاكاة العقد واختباراته. لم يُنشأ ملف ثالث. لم يظهر تعديل محلي جانبي يتطلب إلغاءه. يصف العمود الثاني الفرق الأصلي أدناه، وتعني «سابق للموجة» أن الملف كان بلا فرق قبل هذه المراجعة.

| الملف | التعديل السابق | نتيجة المراجعة | الإصلاح الإضافي |
| --- | --- | --- | --- |
| `16_FRONTEND_STAGE2_EXECUTION_WAVES.md` | علامات الإتمام وسجل التنفيذ | تسجيل أدلة المراجعة الحالية منفصلة | تحديث Wave 9 وصفّها فقط |
| `Table.tsx` | printLabel اختيارية على TableCell | لا سمة عند غياب القيمة، والمستهلكون خارج البيع دون تغيير | — |
| `SalesPrintButton.tsx` | جديد، زر مشترك للمستندات الثلاثة | Button ثانوي وأيقونة مخفية عن قارئ الشاشة وwindow.print | — |
| `CashCheckoutModal.tsx` | تمرير الطلب إلى الإيصال | إرسالان متزامنان وتغيير بيانات الاستعادة | قفل أثناء التنفيذ ومطابقة المحاولة وإعادة الحقلين |
| `CheckoutChangePreviewBox.tsx` | تثبيت أرقام الباقي | عرض الباقي والعجز قبل الإرسال | — |
| `CheckoutFormBody.tsx` | تركيز المدفوع وأزرار المبالغ | الاستعادة كانت تفحص المبلغ وحده | مراقبة الملاحظة وإتاحة استعادة الحقلين |
| `CheckoutPendingAttemptBanner.tsx` | سابق للموجة | كان الوصف يعد بإعادة المفتاح بناءً على المبلغ وحده | ذكر الملاحظة أيضًا |
| `CheckoutReceiptView.tsx` | عنوان وزر وبنود من استجابة الإتمام | وحدة ناقصة وفرق غير مفسر في إجمالي السطر وفقدان تركيز | معرّف بديل وضريبة وخصم من السيرفر وتركيز العنوان |
| `CheckoutTotalsSummary.tsx` | تثبيت أرقام الملخص | ظهور المجموع والضريبة والمطلوب | — |
| `OrderCheckoutSection.tsx` | سابق للموجة | النافذة تُركّب عند الفتح فقط | حذف تمرير open الثابت بعد تبسيط الواجهة |
| `OrderCheckoutWorkspace.tsx` | تركيب الإلغاء عند الفتح | إعادة الفتح تبدأ خالية حتى بعد Escape | — |
| `SalesInvoiceDetailHeader.tsx` | طباعة الفاتورة وإخفاء الإجراءات | بقاء عنوان المستند والحالة | — |
| `SalesInvoiceLinesTable.tsx` | تسميات سبعة أعمدة حرارية | حفظ الكمية والوحدة والسعر والخصم والضريبة والإجمالي | — |
| `SalesInvoicePaymentsTable.tsx` | تسميات أعمدة الدفع | مبلغ مستحق ومدفوع وباقٍ | — |
| `SalesInvoiceRefundsCard.tsx` | تسميات أعمدة الرد | المرجع والمعالج والمبلغ | — |
| `SalesInvoiceSummaryCard.tsx` | إخفاء رابط الإجراء | بقاء المجاميع وعنوان القسم | — |
| `CancelOrderModal.tsx` | Select وحقل مشروط وعدّاد وتغذية راجعة | إمكان إرسالين قبل إعادة التصيير | منع الطلب المتزامن وتعطيل الإغلاق أثناء الإرسال |
| `OrderDetailSummaryCard.tsx` | تثبيت أرقام الطلب | الكتابة مقيدة بالمسودة وحق الفرع | — |
| `PosCartSummaryFooter.tsx` | تثبيت مبلغ السلة | لم يتغير حساب السلة | — |
| `PosStagingQueueRow.tsx` | تثبيت أرقام الصف | لم تتأثر الكمية أو الوحدة | — |
| `SalesReturnHeaderCard.tsx` | زر طباعة المرتجع | استمرار حالة المرتجع وصلاحيات رد النقد | — |
| `SalesReturnLinesTable.tsx` | تسميات المنتج والتشغيلة والوجهة والإجراء والكمية والمبلغ | العناوين والقيم على الحراري | — |
| `SalesReturnRefundsCard.tsx` | تسميات دفعات الرد | بقاء البيانات واختفاء زر التسوية في الطباعة | — |
| `SalesReturnStockMovementsCard.tsx` | تسميات حركات المخزون | معرّف ونوع وحالة ووقت الحركة | — |
| `SalesInvoiceDetailPage.tsx` | تحديد نطاق طباعة الفاتورة | بعد التحميل وحراسة الوصول والخطأ | — |
| `SalesInvoicesPage.test.tsx` | اختبار استدعاء Print Invoice | استدعاء واحد واستمرار اختبارات التاريخ والتنقل | — |
| `SalesOrderCheckout.test.tsx` | اختبارات التركيز والاقتراح والباقي والإيصال | لم تغطّ تغيير الفرع والملاحظة والتزامن | تمديد الاستعادة واختبار تبديل الفرع والإرسال المزدوج وتركيز الإيصال |
| `SalesOrderDetailPage.tsx` | سابق للموجة | المفتاح بالطلب وحده يُبقي نافذة قديمة | ربط عمر مساحة العمل بالمستخدم والفرع والبيئة وحق الكتابة والطلب |
| `SalesOrdersPage.test.tsx` | السبب الاختياري وOTHER وEscape و422 والترويسة | غياب التزامن وتفاصيل رفض سبب جاهز | اختبار طلبي إرسال متزامنين وتنبيه السبب وتغييره |
| `SalesReturnDetailPage.tsx` | نطاق طباعة مشروط وإخفاء رابط الرجوع | لا زر طباعة عند المنع أو فشل القراءة | — |
| `SalesReturnsPage.test.tsx` | اختبار Print Return | استدعاء واحد واستمرار سيناريوهات الإرجاع | — |
| `checkoutSchema.test.ts` | حدود الأزرار والوحدات النقدية | نقص حدود الدقة والتوقيع | أرقام كبيرة وتوقيع بترتيب مختلف وسجل تالف |
| `checkoutSchema.ts` | حساب quickCashAmounts | توقيع متغير ودقة ضرب العدد في 100 | رفض استبدال المحاولة ومقارنة السنتات بالنص |
| `salesOrderErrorMapper.ts` | ربط reason بالحقل المخصص | اختفاء التفاصيل مع الرسالة العامة للاختيار الجاهز | إظهار سبب الرفض المفرد مع 422 في التنبيه |
| `salesOrderSchema.test.ts` | فحص القائمة والحدود والحمولة | الاختبار توقع النص العام | اشتراط تفاصيل السبب في التنبيه |
| `salesOrderSchema.ts` | خيارات الإلغاء والتحقق والتحويل | لا تُرسل حقول النموذج الداخلية | — |
| `formatCurrencyAmount.ts` | سابق للموجة | تكرار اختبار الدقة بين الدفع وMSW | مشاركة تحقق السنتات فقط دون تغيير تنسيق العملات |
| `salesHandlers.test.ts` | سابق للموجة | لم يختبر الحد مع مسافة نهائية | رفض 501 حرفًا قبل الإلغاء الصحيح |
| `salesHandlers.ts` | سابق للموجة | تشذيب غير مطابق واختبار كسور مكرر | قياس طول النص المستلم واستخدام تحقق السنتات |
| `main.css` | عزل المستند وتنسيق A4 والحراري | تقسيم كلمة في ترويسة A4 وظهور إطار التركيز | التفاف طبيعي للعناوين وإخفاء الإطار في الطباعة فقط |
| `stage2-checkout-recovery.spec.ts` | سابق للموجة | إعادة المحاولة بنفس المدخلات فقط | تغيير المبلغ والملاحظة واستعادتهما والتأكد من عدم تكرار الآثار |
| `stage2-sales-documents.spec.ts` | جديد، مسار F2 والإلغاء وطباعة المستندات | تغطية البنود والتركيز غير كافية | تأكيد التركيز والضريبة وعدد البنود |

**D. المشكلات والإصلاحات**

لا توجد مشكلة Critical مثبتة. يُصنَّف خطر فقدان الاستعادة عاليًا دون ادعاء وقوع خصم مكرر. تغطي هذه القائمة عيوب الموجة والمشكلات الموجودة من قبل في المسارات التي استدعتها.

| رقم | الأولوية | السبب والأثر المثبت | الإصلاح والدليل |
| --- | --- | --- | --- |
| 1 | High | تغيّر المبلغ بعد ضياع الرد أعاد إرسال طلب ثانٍ بتوقيع مختلف وأمكن استبدال مفتاح الاستعادة. تعديل الملاحظة وحدها كان لا يتيح استعادتها | يفحص resolvePendingCheckout التوقيع قبل الإرسال. أعاد المتصفح المبلغ والملاحظة الأصليين بعد إعادة التحميل، ثم المفتاح نفسه مع ثبات الفاتورة والدفع والمخزون |
| 2 | High | مفتاح مساحة العمل اعتمد على الطلب فقط، فكان يمكن إبقاء نموذج دفع مفتوحًا بعد فقد حق الكتابة على الفرع | ربط المفتاح بالسياق. يُغلق النموذج عند تبديل الفرع ولا يُفتح مجددًا عند العودة في محاكاة مدير مكلّف بفرعين |
| 3 | Medium | الاعتماد على تحديث حالة الزر وحده سمح بطلبين من حدثَي submit متزامنين لكل نموذج | حماية متزامنة في معالجَي الدفع والإلغاء. اختبارات MSW تعد طلبًا واحدًا لكل عملية |
| 4 | Medium | عند رفض اختيار جاهز ظهرت رسالة 422 العامة بدل تعليمات تصحيح السبب | يعرض التنبيه تفاصيل reason المنفردة ويظل الربط بالحقل مع OTHER |
| 5 | Medium | حد خطأ ثابت لضرب العملات في 100 رفض قيمًا سليمة، وسمح بتحويل 900719925474099.99 إلى 900719925474100 | تحقق من السنتات الآمنة ومن مطابقتها للنص قبل إرسال أي مبلغ. اختبر قبول 131072.02 ورفض القيمة التي تغيّرت |
| 6 | Medium | في الإيصال المطبوع ظهر بند بسعر 120 وإجمالي 136.80 دون بيان الفرق | يعرض الإيصال ضريبة 16.80، ويعرض الخصم عند وجوده من استجابة الإتمام. أُعيد فحص PDF واختبار خصم غير صفري |
| 7 | Medium | غياب رمز الوحدة أو تغيّرها قد يترك كمية الإيصال بلا وحدة، وقد يحجب الاسم الفارغ بديل المنتج | لا يُستخدم اسم أو رمز غير مطابق. اختبرت عرض المكوّن ببيانات ناقصة ومسودة مختلفة والتأكد من ظهور المعرّف أو SKU الصحيح |
| 8 | Low | كان اختفاء حقل الدفع عند النجاح يترك التركيز خارج محتوى الإيصال | ينتقل إلى عنوان الإيصال، وتأكدت منه اختبارات DOM والمتصفح |
| 9 | Low | كان MSW يقبل 501 حرفًا إذا كانت الأخيرة مسافة، خلافًا لـ SalesOrderValidators.ValidateCancel | يعتمد النص المستلم قبل التشذيب. أثبت الاختبار 422 بدل 200 واستمرار صلاحية المسودة للإلغاء الصحيح |
| 10 | Low | انقسم آخر حرف من عنوان Disposition عند طباعة المرتجع على A4 | التفاف العناوين بين الكلمات وإزالة إطار التركيز في الطباعة فقط. أُعيد فحص الصفحة بصريًا |

**E. نتائج التحقق بعد الإصلاح**

| الفحص | النتيجة | التفاصيل |
| --- | --- | --- |
| Build | ناجح | `npm run build`، فحص TypeScript وبناء 2370 وحدة. الحزمة الرئيسية 1362.43 kB وحجمها المضغوط 412.58 kB |
| Lint | ناجح | `npm run lint` دون أخطاء أو تحذيرات ESLint. Prettier لكل ملفات الكود المتغيّرة بما فيها الجديدان |
| Unit Tests | ناجح | 29 اختبارًا مستهدفًا في checkoutSchema وsalesOrderSchema وsalesNormalizers |
| Integration Tests | ناجح | 165 اختبارًا آخر للمكوّنات والصفحات والـHooks وMSW ضمن المستهدف. أعيدت اختبارات صفحتي الإلغاء والدفع 24/24 بعد تصحيح ربط الإرسال |
| Vitest | ناجح | 194/194 مستهدفًا في 14 ملفًا. `npm run test -- --maxWorkers=4 --testTimeout=20000 --reporter=verbose` نجح بـ1079/1079 في 92 ملفًا. لا تُجمع مرات الإعادة مع الإجمالي |
| E2E Tests | ناجح | Chromium وMSW محليًا، 4/4 مستهدفة ثم 61/61 كاملة دون إعادة محاولات تلقائية. استُخدم خادم Vite محلي مؤقت |
| الفحص البصري | ناجح محليًا | نافذتا الدفع والإلغاء بعرض نافذة 1180، وطباعة Chromium على A4 وعرض 80 مم لكل مستند بنسختين. تحققت من 12/12 PDF دون صفحات فارغة أو أزرار تنقل، مع 36 صفًا اصطناعيًا مرقمًا لاختبار توزيع البنود فقط. لم يُعد حساب الإجماليات على الصفوف المكررة |
| Contract Compliance | مطابق محليًا | تطابق تعريفات الإلغاء والإتمام والبنود والقراءة المعنية بين openapi.erp.yaml وopenapi.v1.json، ومراجعة FRONTEND.md §8 وsales.json ومتحكم الإلغاء والتحقق في الخادم |
| Architecture Compliance | ناجح | الاتجاه من sales إلى الأدوات المشتركة سليم، لا تعديل يدوي للمولّد أو API أو Store، ولا any أو تحويل غير آمن مضاف. أقصى حجم TSX غير اختباري معدّل 150 سطرًا |
| Regression Review | ناجح محليًا | الدخول والجلسة و401 و403 والفروع والصلاحيات وإعادة المحاولة والتخزين والبحث والرجوع والمرتجعات والتوافق مع المرحلة المعلنة. لم تتغير اختبارات Modal ولم يُعطّل اختبار |
| Git Diff Review | ناجح | status وdiff وstat وcached والملفات غير المتتبعة وdiff --check. لا حذف ولا Commit ولا Push |

**ما تعثر أثناء المراجعة** — أخفق التشغيل الأول للحالات الجديدة في ستة اختبارات. صححت إعداد محاكاة الفروع ليُظهر مستخدمًا مكلّفًا بفرعين. في إحدى محاولات الإصلاح أبقى reset القيم المعدّلة معروضة في Vitest وChromium، فاستُخدم setValue للحقلين وأعيد التحقق. كشف ESLint موضعين لتمرير معالج يقرأ ref أثناء التصيير، فانتقل ربط handleSubmit إلى حدث الإرسال ونجح الفحص. أعيدت المجموعة الكاملة على النسخة النهائية ونجحت في 213.26 ثانية. لا إخفاء للأخطاء بتعطيل اختبارات أو قواعد.

**F. القيود والملاحظات المنفصلة**

- **Backend** — أعاد اتصال Cloud وBranchLocal بـ `GET /api/v1/canonical/capabilities` على 5001 و5002 الخطأ ECONNREFUSED. لم يثبت عيب في الباك إند، ولا يُعدّ MSW تحققًا حيًا.
- **Contracts** — لا تعارض مانع في المسارات المفحوصة. يطابق حد 500 النص المستلم، ويظل تشذيب النص المخصص قبل إرسال الطلب مسؤولية الواجهة.
- **سابق وخارج النطاق** — تحذير Vite لحجم الحزمة فوق 500 kB وتوقيت الإضافات، وتحذير npm من إعداد http-proxy في بيئة الفحص. لم تتغير إعدادات المشروع. لا قياس لنسبة تغطية الأسطر لغياب مزوّد التغطية محليًا. الزيادة من 1075 إلى 1079 حالة ليست قياسًا لنسبة التغطية.
- **متابعة تحقق فقط** — فحص حي عند إتاحة الخادمين، وتجربة طابعة فعلية. لم تُختبر أجهزة تشغيل أو متصفحات أخرى، ولم يُنفّذ عمل في الموجة التالية.

**G. القرار** — APPROVED WITH LIMITATIONS. اكتملت بنود Wave 9 الستة محليًا مع القيود الموضحة أعلاه.

#### تنفيذ Wave 10 — 16 ديسمبر 2026

- **النطاق والخط الأساسي** — بدأت من `584b347` (Wave 9) على الفرع `stage3/omar_mashhour` بشجرة عمل نظيفة وبلا فرق في `contracts/` أو `apps/erp-backend/` مقارنة بـ `1db9d72`. راجعت ملف 15 §§11.1–11.4 وملف 16 Wave 10 كاملة بما فيها التفاصيل المطوية 10.1–10.3 وشروط الإغلاق، والعقود المحلية (`contracts/FRONTEND.md` و`openapi.erp.yaml` و`apps/erp-backend/contracts/openapi.v1.json`) ومتحكمات الباك إند (`OrganizationsController.cs` و`AuthController.cs` و`LocalNodeController.cs` و`BranchService.cs`).
- **التوجيه الذكي وحدود الدخول (10.1)** — أضفت `RootEntryRoute.tsx` لتطبيق الحالات الخمس عند `/` باستخدام `useAuthStore` و`LocalNodeBootGuard` و`SessionRecovery` و`SessionLoading` المشترك دون إنشاء متجر جلسة أو مسار مصادقة موازٍ، مع الاحتفاظ بحالة انتقال `isActivatingBranch` لمنع سباق التوجيه عند التبديل إلى `branchLocal`. فصلت `/` عن `ProtectedRoute` في `router.tsx` مع إبقاء كل مسارات العمل المحمية (`/products` و`/inventory` و`/sales-*` و`/branches` و`/employees` و`/users` و`/change-password` و`/forbidden` و`*`) محمية وتحفظ `state.from` (`pathname` + `search` + `hash`). مرّرت `homePath` و`loginPath` و`activateBranchPath` من `router.tsx` التزامًا باتجاه الاستيراد في `STRUCTURE.md` §5. أضفت رابط `Back to home` في `LoginPage.tsx` لـ Cloud فقط ونص تواصل المسؤول الخافت في `LoginForm.tsx` دون أي مسار تسجيل مؤسسة عام أو Forgot Password.
- **واجهة الصفحة العامة والمكوّنات (10.2)** — أنشأت وحدة `src/features/landing/` (`LandingPage` و`LandingNavbar` و`LandingHeroSection` و`LandingArchitecturePreviewCard` و`LandingCapabilitiesSection` و`LandingArchitectureSection` و`LandingOnboardingModal` و`LandingFooter`) باستخدام `ForgeErpLogo` (مع `subtitle` اختياري) ورموز `src/styles/main.css` ومكوّنات `Button` و`Badge` و`Card` و`Modal` و`Alert` وأيقونات `lucide-react`، بتخطيط متجاوب مستقل عن `min-w-[1180px]` لبيئة العمل. تطابق النصوص والبطاقات الست وخطوات Dual-Runtime العقود الفعلية (بما في ذلك صلاحية رمز التفعيل 15 دقيقة المؤكدة في `BranchService.cs:272`) وتفصل بوضوح بين القدرات المتاحة فعليًا وقدرات AI المخططة (`Canonical Live · AI Planned`) دون أي أرقام مبيعات أو عملاء وهمية.
- **الأداء وتقسيم الحزمة (10.3)** — نقلت تعريفات `React.lazy` لـ `AppShell` و`LandingPage` و`LoginPage` و15 صفحة عمل إلى `src/routes/lazyPages.ts`، فانخفضت حزمة الدخول الرئيسية في `npm run build` من `1362.43 kB` (`412.58 kB` gzip) إلى `355.62 kB` (`112.20 kB` gzip) واختفى تحذير Vite لحجم الحزمة فوق 500 kB بالكامل، بينما بلغ حجم حزمة `LandingPage` `24.66 kB` (`8.02 kB` gzip) دون تحميل `AppShell` أو صفحات العمل أو `recharts` للزائر العام، ومع صفر طلبات شبكة إلى `/auth/me` أو `/dashboard/overview` أو `/branches` أو `/local-node/status`.

#### مراجعة Wave 10 المستقلة — 16 ديسمبر 2026

**A. ملخص المراجعة**

قارنت الحالة النهائية بـ `584b347` (Wave 9) وقرأت جميع الملفات الـ13 المنشأة حديثًا وجميع فروق الملفات المعدّلة مقارنة بمتطلبات Wave 10 الستة وشروط الإغلاق الثلاثة وتفاصيل 10.1–10.3 وملف 15 §§11.1–11.4. اكتُشفت 8 مشكلات متمايزة خلال التنفيذ والمراجعة المستقلة (3 High و5 Medium، وصفر Critical) وأُصلحت جميعها وأُعيد التحقق منها. النتيجة 9/9 بنود ومربعات إغلاق مكتملة محليًا، وصفر مشكلات قابلة للإصلاح متبقية ضمن نطاق Wave 10.

**B. مطابقة البنود وتفاصيلها**

| المتطلب | الحالة قبل التنفيذ | التنفيذ والإصلاح | الحالة النهائية | دليل التحقق |
| --- | --- | --- | --- | --- |
| 1 · تنظيم `features/landing/*` وعزل `/` و`state.from` و`Back to home` | Missing | إنشاء وحدة `landing` وتمرير المسارات كـ props وحماية الروابط العميقة وإضافة `Back to home` لـ Cloud فقط مع منع إزاحة التركيز | Fully Implemented | `routingGuards.test.tsx` (22/22) و`appRouter.test.tsx` (36/36) و`LoginPage.test.tsx` (10/10) و`public-landing-auth.spec.ts` |
| 2 · الأقسام الستة والهوية المشتركة والتجاوب وتمييز AI المخطط | Missing | إعادة استخدام `ForgeErpLogo` ورموز Wave 5 و`Button`/`Badge`/`Card`/`Modal`/`Alert` وبناء الأقسام الستة متجاوبة دون أرقام وهمية | Fully Implemented | `LandingPage.test.tsx` (6/6) وفحص Chromium البصري على 375/768/1280/1440px دون تجاوز أفقي |
| 3 · ربط الدخول وتفعيل الجهاز وحدود الحسابات (`PlatformProvisioner` / Forgot Password) | Missing | ربط `useAuth().switchNode('branchLocal')` مع منع التكرار والتداخل، ونافذة `LandingOnboardingModal` صريحة دون أي تسجيل عام أو Forgot Password أو أسرار `VITE_*` | Fully Implemented | `LandingPage.test.tsx` و`appRouter.test.tsx` و`LoginForm.test.tsx` ومراجعة `OrganizationsController.cs` و`AuthController.cs` |
| 4 · الأداء وعدم تحميل مكتبات ثقيلة وصفر طلبات محظورة للزائر العام | Missing | تقسيم الصفحات عبر `lazyPages.ts` وتحقيق `0` طلبات إلى `/auth/me` و`/dashboard/overview` و`/branches` و`/local-node/status` على Cloud `/` | Fully Implemented | `npm run build` (`355.62 kB` رئيسية و`24.66 kB` لـ `LandingPage` بلا `recharts`) ورصد شبكة Chromium على `vite preview` |
| 5 · `RootEntryRoute.tsx` بالحالات الخمس وعناوين المسارات و`SessionRecovery` | Missing | تطبيق الحالات الخمس واستخراج `SessionLoading` وتحديث `SessionRecovery` (`onSignInAgain`) و`RouteTitle` (عبر `useAuth().initError`) | Fully Implemented | `routingGuards.test.tsx` و`appRouter.test.tsx` و`errorRecovery.test.tsx` (8/8) |
| 6 · مطابقة نصوص وتخطيط 11.3 وروابط الأقسام (`#capabilities` / `#offline-pos` / `#ai-readiness`) | Missing | تنفيذ النصوص الدقيقة والبطاقات الست وخطوات Dual-Runtime وربط كل المراسي والأزرار وتأكيد إغلاق Modal وقائمة الجوال بـ Escape واستعادة التركيز | Fully Implemented | `LandingPage.test.tsx` و`public-landing-auth.spec.ts` (3/3) ولقطات الشاشة الخمس من نسخة الإنتاج |
| 7 · إغلاق 1: تسجيل نتائج الاختبارات وطلبات الزائر والرابط المحمي | Missing | تسجيل نتائج Vitest المستهدفة والكاملة وE2E وتدقيق 0 طلبات محظورة وحفظ `/inventory?stock_status=LOW_STOCK#alerts` عبر الدخول | Fully Implemented | `LandingPage` 6/6، `routingGuards` 22/22، `appRouter` 36/36، و`public-landing-auth.spec.ts` 3/3 |
| 8 · إغلاق 2: تعافي BranchLocal المتعذر الوصول إليه و`AppErrorBoundary`/`errorElement` | Already Implemented and Verified (ممتد لـ `/`) | التحقق من بقاء خيارات تعافي Wave 1 على BranchLocal `/` وعدم ظهور LandingPage، وإضافة اختبار `RouteErrorPage` على `PATHS.HOME` | Fully Implemented | `appRouter.test.tsx` و`errorRecovery.test.tsx` و`public-landing-auth.spec.ts` |
| 9 · إغلاق 3: `build` و`lint` و`test` وسجل التسليم | Missing | تشغيل جميع أوامر البناء والفحص والاختبار والـ E2E وPrettier و`git diff --check` بعد آخر إصلاح وتوثيق النتائج والقيود | Fully Implemented | النتائج المفصلة في الجدول E أدناه |

**C. مراجعة الملفات**

شملت التغييرات 15 ملفًا معدّلًا (بما فيها هذا الملف) و13 ملفًا جديدًا، جميعها داخل `apps/erp-frontend/` فقط، بلا أي تعديل على الباك إند أو العقود أو الملفات المولّدة أو `MEMORY.md` أو `PROGRESS-OMAR.md`.

- **ملفات جديدة (13):** `src/routes/SessionLoading.tsx` (شاشة انتظار جلسة مشتركة)، `src/routes/RootEntryRoute.tsx` (توجيه الجذر الذكي ذو الحالات الخمس)، `src/routes/lazyPages.ts` (تحميل كسول مركزي لصفحات العمل والصفحة العامة)، `src/features/landing/pages/LandingPage.tsx` (منسّق الصفحة وتبديل العقدة الآمن)، `src/features/landing/components/LandingNavbar.tsx`، `LandingHeroSection.tsx`، `LandingArchitecturePreviewCard.tsx` (مُستخرج في المراجعة لالتزام حد السطور)، `LandingCapabilitiesSection.tsx`، `LandingArchitectureSection.tsx`، `LandingOnboardingModal.tsx`، `LandingFooter.tsx`، `src/features/landing/pages/LandingPage.test.tsx`، `tests/e2e/public-landing-auth.spec.ts`.
- **ملفات معدّلة (15):** `src/components/ui/ForgeErpLogo.tsx`، `src/hooks/useAuth.ts`، `src/layouts/RouteTitle.tsx`، `src/routes/ProtectedRoute.tsx`، `src/routes/SessionRecovery.tsx`، `src/routes/index.ts`، `src/routes/router.tsx`، `src/features/auth/pages/LoginPage.tsx`، `src/features/auth/components/LoginForm.tsx`، `src/features/auth/pages/LoginPage.test.tsx`، `src/test/routingGuards.test.tsx`، `src/test/appRouter.test.tsx`، `src/test/errorRecovery.test.tsx`، `tests/e2e/stage2-rbac-runtime.spec.ts`، و`16_FRONTEND_STAGE2_EXECUTION_WAVES.md`.

**D. المشكلات المكتشفة والمُصلحة**

| رقم | الأولوية | السبب والأثر المثبت | الإصلاح والدليل |
| --- | --- | --- | --- |
| 1 | High | في Chromium على `/login`، الضغط بالماوس على `Back to home` كان يزيل التركيز عن حقل `Organization code` (ذي `autoFocus` وتحقق `onTouched`) فيحقن رسالة خطأ تزيح البطاقة للأسفل قبل `mouseup` فيفشل النقر | إضافة `onMouseDown={(event) => event.preventDefault()}` على رابط `Back to home` في `LoginPage.tsx` مع الحفاظ على تنقل لوحة المفاتيح. نجح `public-landing-auth.spec.ts` 3/3 |
| 2 | High | كان `RouteTitle` يعرض `Pharmacy Operations · ForgeERP` على Cloud `/` أثناء `isInitializing` أو `initError`، ويعرض `Overview · ForgeERP` على `branchLocal` `/` غير المصادق (بما في ذلك شاشة التعافي) | إتاحة `initError` للقراءة عبر `useAuth()` وتحديث `RouteTitle.tsx` لاختيار العنوان الدقيق لكل حالة مع الحفاظ على اتجاه `layouts → hooks` |
| 3 | High | النقر على `Sign in` أو `Get Started` أو زر القائمة أثناء تبديل عقدة `switchNode('branchLocal')` غير المتزامن قد يسبب تنقلًا متداخلًا أو فتح نافذة أثناء التوجيه | تعطيل الإجراءات المنافسة وإغلاق النافذة (`closeDisabled={isActivatingTerminal}`) طوال فترة الانتقال مع `isActivatingBranch` في `RootEntryRoute`. مثبَت في `LandingPage.test.tsx` و`appRouter.test.tsx` |
| 4 | Medium | إعلان مكوّنات `React.lazy` داخل `router.tsx` أثار 17 خطأ ESLint (`react-refresh/only-export-components`) | فصل تعريفات التحميل الكسول في `src/routes/lazyPages.ts`. نجح `npm run lint` بـ0 أخطاء و0 تحذيرات |
| 5 | Medium | بلغ `LandingHeroSection.tsx` 177 سطرًا متجاوزًا حد ~150 سطرًا للمكوّن | استخراج `LandingArchitecturePreviewCard.tsx` (90 سطرًا) فانخفض `LandingHeroSection.tsx` إلى 101 سطر |
| 6 | Medium | إغلاق قائمة الجوال في `LandingNavbar` بمفتاح `Escape` لم يُعد التركيز إلى زر فتح القائمة | إضافة `menuToggleRef.current?.focus()` عند `Escape` وتغطيتها في `LandingPage.test.tsx` |
| 7 | Medium | التحميل الكسول لـ `SalesInvoiceDetailPage` أظهر تزامنًا في `stage2-rbac-runtime.spec.ts` حيث طابق `Create Return` المخفي قبل اكتمال تحميل صفحة الفاتورة | إضافة انتظار `await expect(lnk('Back to invoices')).toBeVisible()` في `stage2-rbac-runtime.spec.ts`؛ نجح 4/4 ثم 64/64 كاملًا |
| 8 | Medium | غياب اختبار صريح لـ `RouteErrorPage` على `PATHS.HOME` وللحفاظ الكامل على `pathname + search + hash` في `appRouter.test.tsx` | إضافة الاختبارين في `errorRecovery.test.tsx` و`appRouter.test.tsx` ونجحا بالكامل |

**E. نتائج التحقق النهائية (بعد آخر إصلاح)**

| الفحص | النتيجة | التفاصيل |
| --- | --- | --- |
| Build | ناجح | `npm run build` (`tsc -b` + Vite لـ2381 وحدة): الحزمة الرئيسية `355.62 kB` (`112.20 kB` gzip)، حزمة `LandingPage` `24.66 kB` (`8.02 kB` gzip)، صفر تحذيرات حجم >500 kB، ولا وجود لـ `recharts` في `dist/` |
| Lint & Prettier | ناجح | `npm run lint` (`0` أخطاء، `0` تحذيرات)؛ `prettier --check` ناجح على جميع ملفات الكود المتغيّرة والجديدة |
| TypeScript | ناجح | `tsc -b` ضمن البناء و`npx tsc -p tsconfig.e2e.json --noEmit` (`0` أخطاء) |
| Targeted Vitest | ناجح | `99/99` في 7 ملفات (`paths` 10، `errorRecovery` 8، `LandingPage` 6، `LoginPage` 10، `routingGuards` 22، `LoginForm` 7، `appRouter` 36) |
| Full Vitest | ناجح | `npm run test -- --maxWorkers=4 --testTimeout=20000`: **`1097/1097`** في **93** ملفًا (`139.79s`، 0 إخفاق، 0 تخطٍ؛ زيادة +18 اختبارًا و+1 ملف عن خط الأساس 1079/92) |
| E2E Tests | ناجح | `npm run test:e2e -- --workers=2` (Chromium + MSW): **`64/64`** (`2.8m`، 0 إخفاق، 0 تخطٍ؛ +3 اختبارات جديدة في `public-landing-auth.spec.ts`) |
| Network & Bundle (Production Preview) | ناجح | على `vite preview` عند `/` (Cloud غير مصادق): `0` طلبات `/auth/me`، `0` `/dashboard/overview`، `0` `/branches`، `0` `/local-node/status`؛ `0` أخطاء console/page؛ تحمّلت حزم `index` و`LandingPage` و`Modal`/`Badge` فقط دون `AppShell` أو صفحات العمل أو `recharts` |
| Responsive & Visual | ناجح | فحص Chromium ولقطات شاشة لنسخة الإنتاج عند `375px` و`768px` و`1280px` و`1440px` + نافذة الانضمام + قائمة الجوال: `scrollWidth === innerWidth` (0 تجاوز أفقي)، تنقل لوحة المفاتيح واستعادة التركيز يعملان |
| Contract Compliance | مطابق محليًا | مطابقة `OrganizationsController.cs` (`PlatformProvisionerOnly`) و`AuthController.cs` (لا Forgot Password) و`LocalNodeController.cs` و`BranchService.cs` (انتهاء رمز التفعيل بعد 15 دقيقة) و`contracts/FRONTEND.md` |
| Architecture & Regression & Git | ناجح | التزام `STRUCTURE.md` و`DESIGN.md`، لا `any`/`@ts-ignore`/`eslint-disable`، التعديل محصور في `apps/erp-frontend/`، و`git diff --check` نظيف دون Stage أو Commit أو Push |

**F. القيود والملاحظات المنفصلة**

- **Backend الحي غير متاح** — تعذّر الوصول إلى `GET /api/v1/canonical/capabilities` على المنفذين `5001` (Cloud) و`5002` (BranchLocal) (انتهاء مهلة الاتصال)، فتم التحقق محليًا عبر MSW والعقود المحلية؛ ولا يُعد MSW بديلًا عن الفحص الحي.
- **نسبة تغطية الأسطر** — لم تُقَس لعدم توفر مزوّد التغطية محليًا، وهو قيد سابق قائم في البيئة.
- **الخطوة المنفصلة** — لم يُنفّذ قسم «التحقق النهائي بعد الموجات العشر» ولم تُعدّل `MEMORY.md` أو `PROGRESS-OMAR.md` انتظارًا لتوجيه المطور.

**G. القرار** — APPROVED WITH LIMITATIONS. اكتملت بنود Wave 10 بالكامل وأُثبتت محليًا مع القيود البيئية الموضحة أعلاه (عدم توفر خادمي Cloud وBranchLocal الحيّين وعدم قياس نسبة تغطية الأسطر).

أكمل السجل بعد التنفيذ. استخدم «موجود ومختبر» مع دليل لما لم يحتج تعديلًا. علامة الإتمام تتطلب تغطية جميع البنود التابعة، بما فيها التفاصيل المطوية. لم يبدأ تنفيذ الكود ضمن مراجعة الخطة.

| الموجة | الحالة | التعديلات أو دليل الاكتفاء بالموجود | Build | Lint | Test | المتبقي |
| --- | --- | --- | --- | --- | --- | --- |
| [1](#wave-1) · التفعيل وإلغاء ربط الجهاز | APPROVED WITH LIMITATIONS | 24 مكتملًا وبند جزئي، Chromium 15/15 مع MSW | ناجح | ناجح | 868/868 | حدود الخادم والتحقق الحي |
| [2](#wave-2) · رد الأموال وعكس المخزون والمسودات | APPROVED WITH LIMITATIONS | 10/10 بعد المراجعة، إصلاح 9 مشكلات، Chromium 14/14 مع MSW | ناجح | ناجح | 884/884 | التحقق الحي على Cloud وBranchLocal |
| [3](#wave-3) · المزامنة ودقة المخزون والأداء | APPROVED WITH LIMITATIONS | 11 مكتملًا وبند جزئي بعد المراجعة، أُصلحت 12 مشكلة، Chromium 15/15 مع MSW | ناجح | ناجح | 918/918 | التحقق الحي للمشتريات بعد الدمج |
| [4](#wave-4) · المسح بالباركود والمرتجعات وصلاحيات الفروع | APPROVED WITH LIMITATIONS | 17/17 محليًا بعد إصلاح 15 مشكلة، Chromium 21/21 مع MSW | ناجح | ناجح | 963/963 | التحقق الحي وتوقيت المؤسسة وإعادة فحص الرابط في Wave 7 |
| [5](#wave-5) · الخط والهوية والمكوّنات المشتركة | APPROVED WITH LIMITATIONS | مراجعة 14/14 محليًا، 9 إصلاحات، Chromium 53/53 مع MSW و24 قياسًا | ناجح | ناجح | 983/983 | التحقق الحي على Cloud وBranchLocal |
| [6](#wave-6) · الإشعارات والأخطاء والتعافي | APPROVED WITH LIMITATIONS | مراجعة 15 ديسمبر 2026، 10/10 بنود و52/52 نقطة محليًا، 14 إصلاحًا، Chromium 55/55 مع MSW | ناجح | ناجح | 1015/1015 | التحقق الحي على Cloud وBranchLocal وقياس تغطية الأسطر |
| [7](#wave-7) · التنقل والصلاحيات وحالة الاتصال | APPROVED WITH LIMITATIONS | مراجعة 15 ديسمبر 2026، 11/11 بندًا محليًا، 11 إصلاحًا، Chromium 58/58 وفحص نسخة الإنتاج | ناجح | ناجح | 1048/1048 | التحقق الحي على Cloud وBranchLocal وقياس تغطية الأسطر |
| [8](#wave-8) · الكتالوج والمخزون وعرض البيانات | APPROVED WITH LIMITATIONS | مراجعة 16 ديسمبر 2026، 13/13 محليًا، إصلاح 15 مشكلة، Chromium مع MSW ‏58/58 | ناجح | ناجح | 1073/1073 | التحقق الحي على Cloud وBranchLocal وقياس تغطية الأسطر |
| [9](#wave-9) · إلغاء الطلب والدفع والطباعة | APPROVED WITH LIMITATIONS | مراجعة 16 ديسمبر 2026، 6/6 محليًا، إصلاح 10 مشكلات، Chromium مع MSW ‏61/61، 12 معاينة PDF | ناجح مع تحذير حجم | ناجح | 1079/1079 | التحقق الحي على Cloud وBranchLocal والطباعة على جهاز فعلي وقياس تغطية الأسطر |
| [10](#wave-10) · الصفحة العامة ومسار الدخول | APPROVED WITH LIMITATIONS | مراجعة 16 ديسمبر 2026، 9/9 محليًا، إصلاح 8 مشكلات، Chromium مع MSW ‏64/64، صفر طلبات محظورة على Cloud `/` | ناجح (355.62 kB بلا تحذير حجم) | ناجح | 1097/1097 | التحقق الحي على Cloud وBranchLocal وقياس تغطية الأسطر |
| فحص التكامل | لم يبدأ | — | — | — | — | — |
| اختياري 7.4 | مؤجل | — | — | — | — | — |
