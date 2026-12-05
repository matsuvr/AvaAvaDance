---
title: "MCP und externe Werkzeuge"
description: "Verbinde Codex oder Claude Code und verwalte Erweiterungen."
---

Beim Öffnen von AvaAvaDance startet der MCP-Server der App. Registriere die ausführbare Datei in PowerShell für den gewünschten Client. Falls du die App an einem anderen Ort installiert hast, verwende den tatsächlichen Pfad für `$ava`.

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

Starte App und Client mit demselben Windows-Konto. Bei mehreren Instanzen zeigt `ava_instances` die Liste an. Wähle den Prozess mit `ava_connect` aus. Mit `ava_state` kannst du die aktuelle Auswahl prüfen. Der Client kann Befehle ausführen, Keyframes bearbeiten, eine Vorschau abrufen und exportieren. **Voreinstellungen → Integrationen → MCP-Verbindungen zulassen** ist standardmäßig aktiv.

[Werkzeugreferenz](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp.md) · [Beispiele zur Bewegungsbearbeitung](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp-motion.md)

Lege für eine Erweiterung einen Ordner unter `Extensions` neben der EXE an. Übernimm die Anordnung von `plugin.json` und Assembly und überprüfe die Erweiterung im Plug-in-Manager.
