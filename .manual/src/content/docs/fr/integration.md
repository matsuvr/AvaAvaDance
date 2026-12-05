---
title: "MCP et outils externes"
description: "Connectez Codex ou Claude Code et gérez les extensions."
---

Le serveur MCP démarre avec AvaAvaDance. Dans PowerShell, inscrivez l’exécutable auprès du client que vous utilisez. Si vous avez choisi un autre emplacement d’installation, affectez le chemin réel à `$ava`.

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

Ouvrez l’application et le client avec le même compte Windows. Si plusieurs instances sont ouvertes, utilisez `ava_instances` et indiquez l’identifiant de processus à `ava_connect`. Essayez `ava_state` pour lire la sélection. Le client peut exécuter des commandes, modifier des clés, obtenir un aperçu et exporter. **Préférences → Intégrations → Autoriser les connexions MCP** est activé par défaut.

[Référence des outils](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp.md) · [Exemples de montage](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp-motion.md)

Pour installer une extension, placez son dossier dans `Extensions`, à côté de l’exécutable. Conservez l’emplacement relatif de `plugin.json` et de l’assembly, puis vérifiez l’extension dans le gestionnaire.
