# دليل البدء السريع للمرحلة الثانية (Stage 2)

ملخص عملي مختصر لشغل فريق الـ Backend في المرحلة الثانية، مبني بالكامل على نظام الـ Workflows التلقائي داخل المشروع.

---

## أولاً: ملفات الفريق وترتيب الشغل (مين يشتغل إمتى؟)

| المطور | ملف المهام | الدور باختصار |
| :--- | :--- | :--- |
| Ahmed Hassan | [ahmed-hassan.md](./ahmed-hassan.md) | البنية المشتركة والداتابيز والـ Sync من `AH-01` حتى `AH-14` ثم `AH-FINAL` |
| El-Hosseiny | [el-hosseiny.md](./el-hosseiny.md) | البيع الذري وخصم FEFO والمرتجعات من `EH-01` حتى `EH-10` ثم `EH-FINAL` |
| Yassin | [yassin.md](./yassin.md) | مسودات الطلبات واستعلامات الفواتير من `YA-01` حتى `YA-09` ثم `YA-FINAL` |
| Ahmed Salah | [ahmed-salah.md](./ahmed-salah.md) | قراءة المرتجعات وتحديثات الـ Canonical من `AS-01` حتى `AS-09` ثم `AS-FINAL` |

ويمكنك مراجعة [00-STAGE2-EXECUTION-MAP.md](./00-STAGE2-EXECUTION-MAP.md) أو [01-STAGE2-PLAN-AUDIT-DIFF.md](./01-STAGE2-PLAN-AUDIT-DIFF.md) لو احتجت تفاصيل ترتيب الموجات.

**ترتيب الاعتماد بين الفريق:**
- يبدأ Ahmed Hassan بإنهاء ودمج الأساسيات من `AH-01` حتى `AH-07` على فرع `stage2-dev` أولاً لفتح الشغل لباقي الفريق.
- بعد ذلك مباشرة يكمّل Yassin كل مهامه من `YA-01` حتى `YA-FINAL` بالكامل بدون انتظار أحد.
- ويكمّل El-Hosseiny كل مهامه من `EH-01` حتى `EH-FINAL` بالكامل بدون انتظار أحد.
- ويكمّل Ahmed Salah مهامه من `AS-01` حتى `AS-07` بدون انتظار أحد، وعند مهمة `AS-08` فقط ينتظر دمج شغل Yassin وEl-Hosseiny وAhmed Hassan في فرع `stage2-dev` ثم يكمّل حتى النهاية.

---

## ثانياً: تجهيز الجهاز والداتابيز لأول مرة (مرة واحدة فقط)

سكربت التجهيز لا يثبّت برنامج PostgreSQL نفسه، لذلك تأكد أولاً من وجود برنامج `.NET 10 SDK` وبرنامج `PostgreSQL 16+` شغال على جهازك.

**للتأكد في PowerShell إن PostgreSQL شغال ومضاف في `PATH`:**
```powershell
psql --version
pg_isready -h localhost -p 5432
```
- المفروض يظهر لك إصدار `16` أو أحدث، وبعده رسالة `accepting connections`.
- لو قال إن أمر `psql` غير معروف، ابحث عن مكانه بالأمر `Get-ChildItem "C:\Program Files\PostgreSQL\*\bin\psql.exe"` ثم أضف مسار مجلد `bin` إلى `Path` في إعدادات Windows، وبعدها اقفل PowerShell وافتحه من جديد.
- لو السيرفر مش شغال على بورت `5432`، افتح برنامج `services.msc` وشغّل خدمة `postgresql-x64`.

**بعد التأكد، افتح PowerShell داخل مجلد `apps/erp-backend/` ونفذ الأوامر دي بإيدك** (السكربت بيطلب باسورد `postgres` تفاعلياً وممنوع تكتبه للـ AI):
```powershell
git fetch origin
git switch stage2-dev
git pull --ff-only origin stage2-dev
powershell -ExecutionPolicy Bypass -File .\setup-local-db.ps1
```

**خطوة إجبارية بعد ما السكربت يخلص:** اقفل الـ IDE والـ Terminal وافتحهم من جديد عشان متغير الاختبارات `ERP_IT_POSTGRES` يتشاف جوه تيرمنال الـ AI Agent، وبعدها تقدر تشغّل أول مهمة وتبدأ شغلك عادي.

---

## ثالثاً: قواعد GitHub والفروع (بأبسط شكل)

- فرع `main` مجمّد على المرحلة الأولى عشان شغل الـ Frontend، وممنوع تماماً فتح أي Pull Request عليه.
- كل شغل المرحلة الثانية يتفرّع من فرع `stage2-dev` ويرجع إليه فقط عبر Pull Request موجه إلى `base: stage2-dev`.
- تقدر تفتح برانش واحد لمجموعة مهامك (أو برانش لكل مهمة) من فرع `stage2-dev` بالشكل ده:
  ```powershell
  git fetch origin
  git switch stage2-dev
  git pull --ff-only origin stage2-dev
  git switch -c stage2/<your-name>/<batch-or-task-slug>
  ```
- لو هتكمل أكتر من مهمة على نفس البرانش، اعمل `git add` و`git commit` محلياً بعد نجاح كل مهمة عشان الـ Agent يراجع التعديلات الجديدة بس في المهمة اللي بعدها.
- كل كام مهمة (أو لما تخلص مسارك) راجع التعديلات، واعمل `git push` بإيدك، وافتح Pull Request على `stage2-dev`.

---

## رابعاً: إزاي الـ AI Agent بيشتغل تلقائياً؟

كل القواعد وتجهيز الاختبارات ومطابقة العقود متضبطة تلقائياً جوه المشروع؛ لما تبعت أمر المهمة بيحصل الآتي لوحده:
1. بيتأكد إن متطلبات المهمة موجودة، ولو حاجة ناقصة من زميلك بيوقف ويقولك تسحب إيه الأول.
2. بيعمل خطة التنفيذ، ولو المهمة حساسة بيوقف يطلب موافقتك بضغطة `Proceed` قبل ما يكتب أي كود.
3. بيكتب الكود والاختبارات، وبعدين مراجع مستقل تماماً بيفحص الشغل ويشغّل كل اختبارات المشروع والـ API أوتوماتيك.
4. في النهاية بيشرحلك اللي اتعمل بالعربي وبيديك رسالة الـ Commit وملخص الـ PR جاهز.

---

## خامساً: البرومتات الجاهزة للنسخ (افتح شات جديد لكل مهمة)

- **البرومت القياسي لأي مهمة (من `*-01` حتى ما قبل الأخيرة):**
  ```text
  /execute-stage-task نفذ المهمة <TASK-ID> من ملف docs/stage2-tasks/<your-file>.md
  ```

- **برومت التشغيل المستمر بدون توقف (لو مش عايز تضغط `Proceed` في النص):**
  ```text
  /goal /execute-stage-task نفذ المهمة <TASK-ID> من ملف docs/stage2-tasks/<your-file>.md — عندك موافقة مسبقة (Pre-approved Proceed) لتخطي نقطة التوقف الخاصة بـ HIGH Risk والبدء فوراً بالتنفيذ ثم المراجعة بدون انتظار تأكيد يدوي مني، وتوقف فقط لو في Prerequisite ناقص أو لو فشل الإصلاح بعد محاولتين.
  ```

- **برومت المراجعة فقط لأي برانش قبل الرفع (بدون تعديل كود):**
  ```text
  /review-stage-task راجع التعديلات الحالية على الفرع مقابل المهمة <TASK-ID> من ملف docs/stage2-tasks/<your-file>.md وشغّل verify-task.ps1 بالكامل وأعطني قرار الدمج بالعربي.
  ```

- **برومت المراجعة النهائية للمهمة الأخيرة (`*-FINAL`):**
  ```text
  /stage-final-audit نفذ المهمة <TASK-ID> من ملف docs/stage2-tasks/<your-file>.md وأنشئ تقرير المراجعة النهائي في docs/stage2-reports/
  ```

---

## سادساً: قواعد سريعة ممنوع كسرها

- ممنوع تعديل `Program.cs` أو `PharmacyDbContext.cs` أو ملفات زميل تاني غير ملفاتك.
- ممنوع تعديل أو فتح Pull Request على فرع `main`، والدمج بيكون على `stage2-dev` فقط.
- التزم بمهام المرحلة الثانية بس وممنوع إضافة أي كود يخص المرحلة الثالثة (Stage 3).
