---
title: "MCP 与外部工具"
description: "连接 Codex 或 Claude Code，管理扩展。"
---

启动 AvaAvaDance 时，内置 MCP 服务器一同启动。用 PowerShell 为所用的客户端注册应用。如果更改过安装位置，将 `$ava` 改为实际的程序路径。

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

请用同一 Windows 用户启动两边。若有多个实例，用 `ava_instances` 查看列表，再通过 `ava_connect` 指定进程 ID。可从 `ava_state` 开始查看选中对象，随后执行菜单、编辑关键帧、预览和导出。**首选项 → 外部集成 → 允许 MCP 连接**默认启用，可在此处关闭。

[工具参考](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp.md) · [动作编辑示例](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp-motion.md)

安装扩展时，在应用程序旁的 `Extensions` 下为扩展建文件夹，保留 `plugin.json` 与程序集的原有相对位置。在插件管理器中确认扩展。
