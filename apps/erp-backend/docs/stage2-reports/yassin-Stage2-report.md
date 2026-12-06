# STAGE2_SALES_DRAFTS_AND_INVOICES_DOCUMENTATION.md

## تقرير التنفيذ والتدقيق — مهام Yassin للمرحلة الثانية

**النطاق:** `YA-01` إلى `YA-09` و`YA-FINAL` — مسودات أوامر البيع وقراءة الفواتير  
**المستودع:** `apps/erp-backend`  
**الفرع الذي فُحص:** `stage2/yassin/ya-08-09-controllers-and-integration-tests`  
**حالة مساحة العمل قبل إنشاء هذا التقرير:** نظيفة  
**مصدر المتطلبات:** `docs/stage2-tasks/yassin.md` ومرجع المرحلة الأولى `STAGE1-COMPLETE-GUIDE.md`

## 1. الملخص التنفيذي (Executive Summary)

نفّذت مهام `YA-02` إلى `YA-09` على شكل DTOs وvalidators وrepositories وservices وHTTP controllers واختبارات وعقد OpenAPI. أظهر فحص اليوم أن هذا التنفيذ يبني ويجتاز مجموعة الاختبارات كاملة، بما فيها اختبارات PostgreSQL و`ContractsArtifactSyncTests`.

| الفحص | النتيجة الفعلية |
| --- | --- |
| `dotnet build PharmacyERP.sln --no-restore` عبر `verify-task.ps1 -Full` | نجاح، `0 Error(s)` و`0 Warning(s)` |
| اختبارات الوحدة | `1,499 Passed`، `0 Failed`، `0 Skipped` |
| اختبارات التكامل | `223 Passed`، `0 Failed`، `0 Skipped`؛ شملت اختبارات PostgreSQL الحية |
| الإجمالي | `1,722 Passed`، `0 Failed`، `0 Skipped` |
| `ContractsArtifactSyncTests` | ناجح ضمن مشروع التكامل؛ يطابق `contracts/openapi.v1.json` مع Swagger الحي ويغطي نقاط النهاية المتوقعة، ومنها مسارات المسودات والفواتير السبعة |
| Wave 0 والملكية | فحص `verify-task.ps1` لم يجد تعديلات في `Program.cs` أو `PharmacyDbContext.cs` أو مواصفة Blueprint المجمدة. تغييرات Yassin متمركزة في ملفات المبيعات وامتدادات DI الجزئية والعقود والاختبارات المحددة أدناه. |

مرجع المرحلة الأولى يذكر خط أساس قدره `590` اختبار وحدة و`177` اختبار تكامل (`767` إجمالاً). الأعداد أعلاه هي نتيجة المجموعة الحالية بعد إضافات المرحلة الثانية، وليست إعادة عرض لأعداد خط الأساس.

**قرار YA-FINAL:** اجتاز التنفيذ المحلي فحوص البناء والاختبارات والعقود؛ لكن اعتماد Release/Wave 4 النهائي **معلّق** إلى أن يُدمج العمل على `stage2-dev` كما تشترط بوابة `YA-FINAL`. كما توجد ملاحظة توثيقية في `contracts/README.md`: مقدمته تقول `61` endpoint بينما عنوان جدول الجرد يقول `54`، والجدول المعروض ينتهي عند الرقم `54`. هذا لا يسبب فشل مزامنة OpenAPI، لكنه يحتاج توحيداً قبل اعتبار وثائق العقود متسقة بالكامل.

## 2. القرارات الهندسية والأمنية (Architectural & Security Decisions)

### 2.1 التسعير الخادمي ولقطات الكتالوج

طلب إنشاء/تعديل المسودة يرسل `product_id` و`product_uom_id` و`entered_qty` فقط. لا يقبل العميل سعراً أو خصماً أو ضريبة أو إجمالي سطر. يقوم `SalesOrderDraftService` بتحميل المنتجات والوحدات المطلوبة دفعة واحدة بواسطة `GetByIdsAsync`، ويتحقق من نشاط المنتج والوحدة وقابليتها للبيع، ثم يأخذ `sale_unit_price` و`tax_rate` من بيانات الكتالوج ويثبتهما في حقول `Snapshot` على سطور الطلب. تُحسب القيم المالية إلى منزلتين باستخدام `MidpointRounding.AwayFromZero`؛ لذلك لا يستطيع العميل فرض سعر أو معدل ضريبي قديم أو معدّل.

تُقرأ العملة من المؤسسة بواسطة واجهة المرحلة الأولى الموجودة `IOrganizationRepository.GetByIdAsync`; لم تُضف واجهة بديلة أو lookup مكرر للعملة.

### 2.2 المسودات لا تحجز المخزون

إنشاء المسودة وتعديل سطورها وإلغاؤها تغيّر سجلات المبيعات وعمليات `Idempotency` و`AUDIT_LOG` فقط. لا ينفذ مسار المسودة حجزاً أو خصماً من `STOCK_BALANCE`، ولا يُنشئ `INVENTORY_TXN` أو `SYNC_OUTBOX`. اختبار التكامل يقرأ أعداد سجلات المخزون ودفتر الحركات وOutbox قبل وبعد عمليات المسودة للتحقق من عدم تغيرها. إصدار الفاتورة مرتبط بمسار الإتمام/checkout؛ أما مكوّن Yassin هنا فيعرض الفواتير الصادرة ولا ينشئ فاتورة من مسودة.

للتعديل والإلغاء المتزامنين، يستعمل `SalesOrderDraftRepository.GetForUpdateWithLinesAsync` قفل PostgreSQL من نوع `SELECT ... FOR UPDATE` على صف الطلب، ثم يحمّل السطور المتتبعة؛ ما يجعل التغيير على الطلب نفسه متسلسلاً داخل معاملة الكتابة.

### 2.3 حفظ التاريخ حتى بعد تعطيل البيانات المرجعية

استعلامات تفاصيل الطلب والفاتورة لا تشترط `IsActive = true` عند إعادة ربط `Product` أو`ProductUom` أو`Employee`. وبذلك تظل أسماء المنتج وSKU والوحدة واسم الموظف متاحة عند قراءة السجلات التاريخية حتى لو عُطّل العنصر الرئيسي لاحقاً. كما تتضمن عمليات التدقيق لقطات `before/after` المناسبة، ومنها بيانات الإلغاء وسبب الإلغاء؛ ولا تعتمد قراءة التاريخ على كون الموظف أو المنتج نشطاً الآن.

### 2.4 معاملات القراءة وRLS وحدود الإدخال

تبدأ خدمات قراءة الطلبات والفواتير معاملة صريحة عبر `BeginTransactionAsync` حتى يعمل tenant context مع PostgreSQL `FORCE RLS` على الاتصال المرتبط. وفي `finally` تستدعي `RollbackTransactionAsync(CancellationToken.None)` لإنهاء معاملة القراءة حتى إذا أُلغي طلب HTTP. تُطبّق فلاتر `organization_id` والنطاق المسموح للفروع `ALL`/`ASSIGNED`، مع فحص الوصول للفرع وإرجاع `403 FORBIDDEN_BRANCH` عند عدم السماح.

الترقيم يبدأ من `page = 1` و`page_size = 25`، ويرفض التطبيق `page < 1` أو `page_size` خارج `1..200` بخطأ `422 VALIDATION_ERROR`. يستخدم حساب إزاحة الاستعلام `long` قبل الحد إلى مجال `int`، لتفادي overflow عند قيم صفحة ضخمة. ويُقبل مرشح `invoice_no` حتى 40 حرفاً. الاستعلامات للقراءة تستخدم `AsNoTracking()`، وتستخدم التفاصيل `AsSplitQuery()` لتقليل تكرار الصفوف الناتج عن تحميل المجموعات المرتبطة.

### 2.5 التوسع المعياري دون لمس ملفات الجذر

سُجلت الاعتمادات داخل `SalesDraftDependencyInjection.cs` على مستويي Application وInfrastructure. أضيفت عمليات المسودات إلى `public partial class SalesOrdersController` في `SalesOrdersController.Draft.cs` مع بقاء controller الأصلي منفصلاً. لم تتطلب هذه الإضافات تعديل `Program.cs` أو `PharmacyDbContext.cs` أو ملفات DI الجذرية؛ وهذا يوافق حدود Wave 0 ويحدّ من تعارضات الدمج.

على حدود HTTP، أسماء query parameters وحقول أخطاء التحقق محددة بصيغة `snake_case`. كما تستخدم عمليات الكتابة `Idempotency-Key` عبر `[AllowHeaderIdempotencyKey]` مع أولوية الرأس وفق السلوك المشترك في Stage 1، وتعيد `400` عند غياب المفتاح المطلوب أو عدم صلاحيته.

## 3. تفصيل المهام المنفذة (`YA-01` إلى `YA-09`)

| المهمة | الحالة | المكونات والنطاق | اختبارات التغطية الأساسية |
| --- | --- | --- | --- |
| `YA-01` | متطلبات البيئة متوفرة حالياً؛ يوجد `setup-local-db.ps1`، وفحص اليوم أكد نجاح بناء وتشغيل الاختبارات بلا تخطٍّ. لا يوجد commit منفصل باسم `YA-01` في سجل Yassin الذي تمت مراجعته. | إعداد PostgreSQL وبيئة الاختبار وفق المواصفة. نتيجة التشغيل الحالية تثبت جاهزية PostgreSQL لمجموعة التكامل، لكنها لا توثق تاريخياً كل خطوة إعداد محلية. | تشغيل المجموعة الكاملة الآن: `1,499` وحدة و`223` تكامل بلا تخطٍّ. خط الأساس الموثق سابقاً: `590 + 177`. |
| `YA-02` | منفذة | `SalesOrderDraftDtos.cs`, `SalesInvoiceDtos.cs`, `SalesOrderValidators.cs` وتحديث global usings. التحقق يشمل حدود السطور والكميات و`idempotency_key` والتواريخ والترقيم وحقول `snake_case`. | `SalesOrderValidatorTests`: قيم الحدود، الكميات العشرية، الحقول المطلوبة، نطاق التاريخ، و`page/page_size`. |
| `YA-03` | منفذة | واجهة ومستودع مسودات الطلبات؛ إدراج الطلب، قفل الصف وتحديث السطور، تفاصيل تاريخية، وقائمة صفحات مرتبة ترتيباً حتمياً. | `SalesOrderDraftRepositoryTests`: قراءة/كتابة PostgreSQL، `FOR UPDATE`، الفروع، الصفحات، والعناصر الرئيسية المعطّلة. |
| `YA-04` | منفذة | واجهة ومستودع قراءة الفواتير؛ البحث والصفحات والتفاصيل مع السطور والمدفوعات والمرتجعات والمبالغ المستردة. | `SalesInvoiceQueryRepositoryTests`: التصفية والترقيم وتفاصيل الفاتورة وبيانات التاريخ. |
| `YA-05` | منفذة | إنشاء مسودة واستبدال سطورها داخل `IUnitOfWork`، مع `Idempotency` و`AUDIT_LOG` والتسعير والضريبة من الكتالوج، ومنع التعديل خارج `DRAFT`. | `SalesOrderDraftWriteTests`: الحسابات والتقريب، إعادة استخدام `IOrganizationRepository`، رفض UOM غير قابل للبيع، والحفاظ على عدم وجود اعتماد مخزون. |
| `YA-06` | منفذة | إلغاء `DRAFT` فقط، إعادة المحاولة idempotently، واستعلامات تفاصيل/قوائم الطلبات مع فحص الفرع والمعاملة الصريحة للقراءة. | `SalesOrderCancelAndQueryTests`: الانتقال `DRAFT -> CANCELLED`، عدم صحة انتقال الحالات، mismatch/replay، أخطاء الترقيم والتاريخ، صلاحيات الفرع، وrollback القراءة. |
| `YA-07` | منفذة | خدمة قراءة الفواتير مع التحقق من مرشح البحث والتاريخ والصفحات ونطاق الفروع؛ الخدمة لا تكتب فواتير. | `SalesInvoiceQueryServiceTests`: التحقق والصلاحيات ونتائج الصفحة والتفاصيل ومعاملة القراءة. |
| `YA-08` | منفذة | إضافة مسارات الطلبات الخمسة والفواتير الاثنين، تسجيل DI، تحديث `contracts/openapi.v1.json` و`contracts/README.md` و`ContractsArtifactSyncTests`. | `SalesOrderDraftAndInvoiceControllerTests` و`ContractsArtifactSyncTests`: الأكواد والسمات وsnake_case ومطابقة Swagger الحي. |
| `YA-09` | منفذة | اختبارات HTTP تكاملية فعلية على PostgreSQL للمسودات والاستعلامات والعزل والصلاحيات. | `SalesOrderDraftAndInvoiceIntegrationTests`: `201 + Location`، المفتاح idempotency، حالات `400/403/404/409/422`، نطاق الفروع، وعدم تغير أرصدة المخزون أو الدفتر أو Outbox. |

## 4. جدول قائمة الملفات المنشأة والمعدلة (Git Diff Manifest)

القائمة التالية مستخلصة من commits مهام Yassin من `YA-02` إلى `YA-09` على الفرع الحالي؛ المسارات نسبية إلى `apps/erp-backend/`. `YA-01` لا يضيف ملفاً في تلك السلسلة، والتقرير الحالي هو الملف الإضافي الناتج عن هذا الطلب.

| الإجراء | المسار | الغرض |
| --- | --- | --- |
| تعديل | `contracts/openapi.v1.json` | مزامنة مواصفة OpenAPI لمسارات المسودات وقراءة الفواتير وDTOs المرتبطة. |
| تعديل | `contracts/README.md` | إضافة شرح عقد API وسلوك عمليات المسودات والفواتير؛ بقي عنوان جرد endpoints بحاجة لتوحيد كما في الملخص. |
| إنشاء | `src/PharmacyERP.Api/Controllers/SalesInvoicesController.cs` | نقاط قراءة قائمة الفواتير وتفاصيلها. |
| إنشاء | `src/PharmacyERP.Api/Controllers/SalesOrdersController.Draft.cs` | نقاط إنشاء/تعديل/إلغاء/قراءة المسودات كجزء partial من controller. |
| تعديل | `src/PharmacyERP.Application/Extensions/SalesDraftDependencyInjection.cs` | تسجيل خدمات وواجهات مبيعات المرحلة الثانية في Application DI. |
| إنشاء | `src/PharmacyERP.Application/Features/Sales/DTOs/SalesInvoiceDtos.cs` | نماذج تفاصيل وملخص الفاتورة وسطورها والمدفوعات والمبالغ المستردة. |
| إنشاء | `src/PharmacyERP.Application/Features/Sales/DTOs/SalesOrderDraftDtos.cs` | نماذج طلبات ونتائج واستعلامات مسودات أوامر البيع. |
| إنشاء | `src/PharmacyERP.Application/Features/Sales/Repositories/Interfaces/ISalesInvoiceQueryRepository.cs` | عقد استعلامات تفاصيل وقوائم الفواتير. |
| إنشاء | `src/PharmacyERP.Application/Features/Sales/Repositories/Interfaces/ISalesOrderDraftRepository.cs` | عقد إنشاء وقراءة وقفل مسودات الطلبات. |
| إنشاء | `src/PharmacyERP.Application/Features/Sales/Services/Implementations/SalesInvoiceQueryService.cs` | التحقق والتفويض ومعاملات قراءة الفواتير. |
| إنشاء | `src/PharmacyERP.Application/Features/Sales/Services/Implementations/SalesOrderDraftService.cs` | دورة حياة المسودة والحساب من snapshot والـ idempotency والتدقيق. |
| إنشاء | `src/PharmacyERP.Application/Features/Sales/Services/Interfaces/ISalesInvoiceQueryService.cs` | عقد خدمة الاستعلامات عن الفواتير. |
| إنشاء | `src/PharmacyERP.Application/Features/Sales/Services/Interfaces/ISalesOrderDraftService.cs` | عقد خدمة أوامر البيع المسودة. |
| إنشاء | `src/PharmacyERP.Application/Features/Sales/Validators/SalesOrderValidators.cs` | التحقق من مدخلات أوامر البيع ومعايير استعلامات الطلبات والفواتير. |
| تعديل | `src/PharmacyERP.Application/GlobalUsings.cs` | إتاحة namespaces الخاصة بميزات Sales الجديدة. |
| تعديل | `src/PharmacyERP.Infrastructure/Extensions/SalesDraftDependencyInjection.cs` | ربط تطبيقات المستودعات والخدمات في Infrastructure DI. |
| إنشاء | `src/PharmacyERP.Infrastructure/Persistence/Repositories/Sales/SalesInvoiceQueryRepository.cs` | استعلامات فواتير محسّنة للصفحات والتفاصيل والبيانات التاريخية. |
| إنشاء | `src/PharmacyERP.Infrastructure/Persistence/Repositories/Sales/SalesOrderDraftRepository.cs` | حفظ وقراءة الطلبات، قفل `FOR UPDATE`، الصفحات وبيانات العرض. |
| تعديل | `tests/PharmacyERP.IntegrationTests/Api/ContractsArtifactSyncTests.cs` | التحقق من المسارات الجديدة وتطابق مواصفة OpenAPI مع التطبيق الحي. |
| إنشاء | `tests/PharmacyERP.IntegrationTests/Persistence/SalesInvoiceQueryRepositoryTests.cs` | اختبارات PostgreSQL لمستودع قراءة الفواتير. |
| إنشاء | `tests/PharmacyERP.IntegrationTests/Persistence/SalesOrderDraftRepositoryTests.cs` | اختبارات PostgreSQL لمستودع مسودات أوامر البيع. |
| إنشاء | `tests/PharmacyERP.IntegrationTests/Sales/SalesOrderDraftAndInvoiceIntegrationTests.cs` | اختبارات HTTP وRLS ومسارات المسودة والفاتورة على PostgreSQL. |
| إنشاء | `tests/PharmacyERP.UnitTests/API/Controllers/SalesOrderDraftAndInvoiceControllerTests.cs` | اختبارات controller annotations وidempotency وحقول query. |
| إنشاء | `tests/PharmacyERP.UnitTests/Application/Sales/SalesInvoiceQueryServiceTests.cs` | اختبارات وحدة لخدمة قراءة الفواتير. |
| إنشاء | `tests/PharmacyERP.UnitTests/Application/Sales/SalesOrderCancelAndQueryTests.cs` | اختبارات إلغاء الطلبات وقوائمها وتفاصيلها. |
| إنشاء | `tests/PharmacyERP.UnitTests/Application/Sales/SalesOrderDraftWriteTests.cs` | اختبارات إنشاء المسودة واستبدال السطور والحسابات. |
| إنشاء | `tests/PharmacyERP.UnitTests/Application/Sales/SalesOrderValidatorTests.cs` | اختبارات تحقق DTOs وحقول الأخطاء. |
| تعديل | `tests/PharmacyERP.UnitTests/GlobalUsings.cs` | استيراد namespaces المطلوبة لاختبارات Sales. |
| إنشاء | `docs/stage2-reports/yassin-final-report.md` | هذا التقرير التقني الختامي، بناءً على طلب التوثيق الحالي. |

## 5. قائمة التحقق قبل الإغلاق (Pre-Closing Verification Checklist)

- [x] `dotnet build PharmacyERP.sln --no-restore` — نجح عبر `verify-task.ps1 -Full`: `0 Error(s), 0 Warning(s)`.
- [x] `dotnet test PharmacyERP.sln --no-restore` — نُفذ الأمر حرفياً بعد فحص verifier: `1,499` اختبار وحدة و`223` اختبار تكامل PostgreSQL؛ الإجمالي `1,722 Passed, 0 Failed, 0 Skipped`.
- [x] `ContractsArtifactSyncTests` — ناجح ضمن تشغيل IntegrationTests، ويقارن `contracts/openapi.v1.json` مع Swagger الحي ويؤكد قائمة الـ endpoints المتوقعة.
- [x] `powershell -NoProfile -ExecutionPolicy Bypass -File .\.agent\skills\execute-stage-task\scripts\verify-task.ps1 -Full` — النتيجة `PASSED` بعد إنشاء التقرير؛ أظهر ملف التقرير فقط في فحص diff، ونجح build والاختبارات بلا تخطٍّ.
- [x] `git status --short` — تحقق بعد إنشاء التقرير؛ ظهر `docs/stage2-reports/yassin-final-report.md` فقط كملف جديد غير متتبع.
- [ ] دمج commits `YA-01..YA-09` على `stage2-dev` وإعادة فحص البوابة هناك قبل إعلان اعتماد Wave 4.
- [ ] توحيد وصف جرد endpoints في `contracts/README.md` (مقدمة `61` مقابل عنوان الجدول `54`) ثم إعادة تشغيل `ContractsArtifactSyncTests`.

**خلاصة الإغلاق:** نتائج التنفيذ والاختبارات المحلية ناجحة. حالة العمل الهندسية لـ`YA-02..YA-09` مكتملة، أما إشارة `YA-FINAL` كاعتماد Release فتبقى معلّقة بشرط الدمج إلى `stage2-dev` ومعالجة تعارض عدد endpoints في دليل العقود.
