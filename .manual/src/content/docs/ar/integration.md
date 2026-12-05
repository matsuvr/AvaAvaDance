---
title: "MCP والأدوات الخارجية"
description: "اربط Codex أو Claude Code بالتطبيق وأدر الامتدادات."
---

يبدأ خادم MCP عند فتح AvaAvaDance. استخدم PowerShell لتسجيل الملف التنفيذي لدى العميل الذي تستخدمه. إذا غيّرت موقع التثبيت، فاضبط `$ava` على المسار الفعلي.

**Codex**

```powershell
$ava = Join-Path $env:LOCALAPPDATA 'Programs\AvaAvaDance\app\AvaAvaDance.exe'
codex mcp add avaavadance -- "$ava" --mcp
```

**Claude Code**

```powershell
$ava = Join-Path $env:LOCALAPPDATA 'Programs\AvaAvaDance\app\AvaAvaDance.exe'
claude mcp add --scope user --transport stdio avaavadance -- "$ava" --mcp
```

شغّل التطبيق والعميل من حساب Windows نفسه. إذا كانت هناك عدة نُسخ قيد التشغيل، اعرضها بأداة `ava_instances` واختر معرّف العملية باستخدام `ava_connect`. جرّب `ava_state` لقراءة التحديد الحالي. يستطيع العميل تنفيذ الأوامر وتعديل المفاتيح وطلب معاينة وتصدير العمل. خيار **التفضيلات ← عمليات التكامل ← السماح باتصالات MCP** مفعّل افتراضيًا.

[مرجع الأدوات](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp.md) · [أمثلة لتحرير الحركة](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp-motion.md)

لتثبيت امتداد، ضعه في مجلد داخل `Extensions` بجانب الملف التنفيذي. حافظ على الموضع النسبي لملف `plugin.json` والتجميعة البرمجية، ثم تحقق من الامتداد في مدير المكونات الإضافية.
