---
title: "MCP 與外部工具"
description: "連線 Codex 或 Claude Code 並管理擴充功能。"
---

AvaAvaDance 啟動後會開啟內建的 MCP 伺服器。請用 PowerShell 為所使用的用戶端註冊應用程式。若改過安裝位置，請把 `$ava` 改成執行檔的實際路徑。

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

請以同一個 Windows 帳戶開啟應用程式與用戶端。若已開啟多個執行個體，可用 `ava_instances` 查看清單，再用 `ava_connect` 指定處理程序識別碼。可先用 `ava_state` 查看目前選取項目，再操作選單、編輯關鍵影格、預覽或匯出。**偏好設定 → 外部整合 → 允許 MCP 連線**預設開啟，可在此變更。

[工具參考](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp.md) · [動作編輯範例](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp-motion.md)

安裝擴充功能時，請在執行檔旁的 `Extensions` 內放入擴充功能資料夾，保留 `plugin.json` 與組件的相對位置，再到外掛程式管理員確認。
