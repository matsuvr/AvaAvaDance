---
title: "MCP и внешние инструменты"
description: "Подключайте Codex или Claude Code и управляйте расширениями."
---

При открытии AvaAvaDance запускается встроенный сервер MCP. В PowerShell зарегистрируйте исполняемый файл в нужном клиенте. Если вы изменили папку установки, укажите действительный путь в `$ava`.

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

Запускайте приложение и клиент под одной учётной записью Windows. При нескольких экземплярах получите список через `ava_instances` и передайте идентификатор процесса в `ava_connect`. Для проверки текущего выбора вызовите `ava_state`. Клиент может выполнять команды, менять ключи, получать изображения и экспортировать результат. Параметр **Настройки → Интеграции → Разрешить подключения MCP** включён по умолчанию.

[Справочник инструментов](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp.md) · [Примеры редактирования движения](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp-motion.md)

Поместите расширение в отдельную папку внутри `Extensions` рядом с исполняемым файлом. Сохраните взаимное расположение `plugin.json` и сборки, затем проверьте расширение в диспетчере модулей.
