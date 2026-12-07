# دليل البدء السريع للمرحلة الثالثة (Stage 3 — Purchasing)

ملخص عملي مختصر لشغل فريق الـ Backend في المرحلة الثالثة (دورة المشتريات والـ Sync الثنائي)، مبني بالكامل على نظام الـ Workflows التلقائي داخل المشروع.

---

## أولاً: ملفات الفريق وترتيب الشغل (مين يشتغل إمتى؟)

| المطور | ملف المهام | الدور باختصار |
| :--- | :--- | :--- |
| Ahmed Hassan | [ahmed-hassan.md](./ahmed-hassan.md) | البنية المشتركة والداتابيز والـ RBAC (`AH3-01`..`AH3-03`) ثم الإغلاق النهائي (`AH3-04`..`AH3-05` + [01-STAGE3-CLOSING-PROMPTS.md](./01-STAGE3-CLOSING-PROMPTS.md)) |
| Yassin | [yassin.md](./yassin.md) | الموردين وكتالوج `SUPPLIER_PRODUCT` وأوامر الشراء والـ Summary على Cloud من `YA3-01` حتى `YA3-08` (`17` Endpoints) |
| El-Hosseiny | [el-hosseiny.md](./el-hosseiny.md) | الاستلام المباشر وتكلفة WAC ومرتجعات الموردين (شاملاً تعديل المسودة) على BranchLocal من `EH3-01` حتى `EH3-08` (`8` Endpoints) |
| Ahmed Salah | [ahmed-salah.md](./ahmed-salah.md) | مدفوعات الموردين والـ Canonical والـ Purchasing Sync من `AS3-01` حتى `AS3-08` (`6` Endpoints + Sync) |

وللتفاصيل الكاملة لترتيب الموجات والعقود راجع [00-STAGE3-EXECUTION-MAP.md](./00-STAGE3-EXECUTION-MAP.md).

**ترتيب الاعتماد بين الفريق:**
1. يبدأ **Ahmed Hassan** بإنهاء ودمج الأساسيات (`AH3-01`..`AH3-03`) على فرع `stage3-dev` أولاً ثم يتوقف تماماً.
2. فور دمج `AH3-03`، يشتغل **Yassin** و**El-Hosseiny** و**Ahmed Salah** **100% بالتوازي** من غير ما حد يستنى التاني حتى ينهي كل مطور مساره عند `*-08` ويدمجه في `stage3-dev`.
3. بعد دمج شغل التلاتة في `stage3-dev`، يرجع **Ahmed Hassan** لتنفيذ الإغلاق النهائي (`AH3-04`..`AH3-05` ثم الأوامر الأربعة في [01-STAGE3-CLOSING-PROMPTS.md](./01-STAGE3-CLOSING-PROMPTS.md)).

> **ملاحظة مهمة:** لا توجد مهام `*-FINAL` أو تقارير منفصلة لكل مطور في المرحلة الثالثة؛ مسار كل مطور ينتهي عند `*-08` (الاختبارات والدمج في `stage3-dev`)، والمراجعة الشاملة والـ Benchmark وتحديث الوثائق تتم مركزياً في مسار الإغلاق.

---

## ثانياً: تحديث الداتابيز المحلية قبل البدء (خطوة إجبارية بعد دمج `AH3-03`)

قبل ما تبدأ أي كود في مهمتك الأولى (`YA3-01` / `EH3-01` / `AS3-01`)، لازم تحدث الداتابيز المحلية عشان يتطبق الـ schema الجديد `purchasing` والـ 7 جداول الجديدة (شاملاً `SUPPLIER_PRODUCT`) والـ `FORCE RLS` على الـ `38` جدول والـ triggers والـ grants.

**1. تأكد إن PostgreSQL شغال ومضاف في `PATH` في PowerShell:**
```powershell
psql --version
pg_isready -h localhost -p 5432
```
- المفروض يظهر لك إصدار `16+` وبعده `accepting connections`.
- لو `psql` مش متعرف، ضيف مجلد `bin` الخاص بـ PostgreSQL إلى `Path` في Windows، ولو البورت مش شغال افتح `services.msc` وشغّل خدمة `postgresql-x64`.

**2. افتح PowerShell داخل `apps/erp-backend/` واسحب `stage3-dev` وشغّل سكربت التحديث بإيدك** *(السكربت هيطلب باسورد `postgres` تفاعلياً وممنوع تكتبه للـ AI)*:
```powershell
git fetch origin
git switch stage3-dev
git pull --ff-only origin stage3-dev
powershell -ExecutionPolicy Bypass -File .\setup-local-db.ps1
```

**3. خطوة إجبارية بعد السكربت:** اقفل الـ IDE والـ Terminal وافتحهم من جديد عشان متغير الاختبارات `ERP_IT_POSTGRES` يتشاف جوه تيرمنال الـ AI Agent، وبعدها ابدأ أول مهمة.

---

## ثالثاً: قواعد GitHub والفروع (`stage3-dev` فقط)

- فرع `main` مجمّد وممنوع تماماً فتح أي Pull Request عليه أو تعديله.
- كل شغل المرحلة الثالثة يتفرّع من `stage3-dev` ويرجع إليه فقط عبر Pull Request موجه إلى **`base: stage3-dev`**.
- افتح برانش شغلك من أحدث `stage3-dev` بالصيغة `stage3/<your-name>/<slug>`:
  ```powershell
  git fetch origin
  git switch stage3-dev
  git pull --ff-only origin stage3-dev
  git switch -c stage3/<your-name>/<batch-or-task-slug>
  ```
- بعد نجاح كل مهمة اعمل `git add` و`git commit` محلياً عشان الـ Agent يراجع التعديلات الجديدة بس في المهمة اللي بعدها.
- قبل فتح الـ PR لآخر مهمة في controller/OpenAPI (`*-07`)، اعمل `git rebase origin/stage3-dev` وحدّث `openapi.v1.json` و`ContractsArtifactSyncTests` لو حصل دمج من زميلك.

---

## رابعاً: إزاي الـ AI Agent بيشتغل تلقائياً؟

1. يتأكد أولاً إن متطلبات المهمة موجودة، ولو حاجة ناقصة من `stage3-dev` يوقف ويقولك تسحبها الأول.
2. يعمل خطة التنفيذ، ولو المهمة حساسة يوقف يطلب موافقتك بضغطة `Proceed` قبل ما يكتب كود.
3. يكتب الكود والاختبارات، وبعدين مراجع مستقل تماماً يفحص الشغل ويشغّل كل اختبارات المشروع والـ API أوتوماتيك.
4. في النهاية يشرحلك اللي اتعمل بالعربي ويديك رسالة الـ Commit وملخص الـ PR جاهز.

---

## خامساً: البرومتات الجاهزة للنسخ (افتح شات جديد لكل مهمة)

- **البرومت القياسي لأي مهمة (`*-01` حتى `*-08`):**
  ```text
  /execute-stage-task نفذ المهمة <TASK-ID> من ملف docs/stage3-tasks/<your-file>.md
  ```

- **برومت التشغيل المستمر بدون توقف (لو مش عايز تضغط `Proceed` في النص):**
  ```text
  /goal /execute-stage-task نفذ المهمة <TASK-ID> من ملف docs/stage3-tasks/<your-file>.md — عندك موافقة مسبقة (Pre-approved Proceed) لتخطي نقطة التوقف الخاصة بـ HIGH Risk والبدء فوراً بالتنفيذ ثم المراجعة بدون انتظار تأكيد يدوي مني، وتوقف فقط لو في Prerequisite ناقص أو لو فشل الإصلاح بعد محاولتين.
  ```

- **برومت المراجعة فقط قبل الرفع (بدون تعديل كود):**
  ```text
  /review-stage-task راجع التعديلات الحالية على الفرع مقابل المهمة <TASK-ID> من ملف docs/stage3-tasks/<your-file>.md وشغّل verify-task.ps1 بالكامل وأعطني قرار الدمج بالعربي.
  ```

*(لا تستخدم `/stage-final-audit` لكل مطور في المرحلة الثالثة — المراجعة الختامية موحدة في [01-STAGE3-CLOSING-PROMPTS.md](./01-STAGE3-CLOSING-PROMPTS.md) بعد دمج مسارات الفريق بالكامل.)*

---

## سادساً: قواعد سريعة ممنوع كسرها

- ممنوع تعديل `Program.cs` أو `PharmacyDbContext.cs` أو `ERP-Backend-Blueprint-v1.1.md` أو ملفات زميل تاني.
- ممنوع فتح Pull Request على `main` — الدمج بيكون على `stage3-dev` فقط.
- ممنوع كسر أو تعديل أي من الـ `76` endpoint الخاصة بالمرحلة الأولى والثانية أو أي DTOs قائمة (الإضافة فقط).
