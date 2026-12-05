---
title: "MCP and external tools"
description: "Connect Codex or Claude Code to the installed app and manage extensions."
---

AvaAvaDance starts its MCP server when the Windows editor opens. In PowerShell, register the installed executable for the client you use. If you chose a custom install location, set `$ava` to the actual executable.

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

Open AvaAvaDance and the client under the same Windows account. For multiple instances, use `ava_instances` and `ava_connect` with the process ID. Try reading the selection with `ava_state`. The client can list commands, edit keys, preview the scene, save a project, and export MP4. Control access under **Windows → Settings/Preferences → Preferences → Integrations → Allow MCP connections**. It is on by default.

[Tool reference](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp.md) · [Motion authoring examples](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp-motion.md)

To install an extension, keep its `plugin.json` and assembly together in a folder under `Extensions` next to the executable. Check the extension in the plug-in manager.
