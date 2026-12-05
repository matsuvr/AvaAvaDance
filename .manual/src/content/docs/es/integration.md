---
title: "MCP y herramientas externas"
description: "Conecta Codex o Claude Code y gestiona extensiones."
---

El servidor MCP se inicia al abrir AvaAvaDance. En PowerShell, registra el ejecutable para el cliente que uses. Si cambiaste el directorio de instalación, asigna a `$ava` la ruta real.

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

Inicia la aplicación y el cliente con la misma cuenta de Windows. Si hay varias instancias, usa `ava_instances` y elige el proceso con `ava_connect`. Prueba `ava_state` para leer la selección. El cliente puede ejecutar comandos, editar claves, obtener vistas previas y exportar. **Preferencias → Integraciones → Permitir conexiones MCP** está activado de forma predeterminada.

[Referencia de herramientas](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp.md) · [Ejemplos de edición](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp-motion.md)

Para instalar una extensión, ponla en una carpeta dentro de `Extensions`, junto al ejecutable. Conserva la posición relativa del archivo `plugin.json` y el ensamblado. Comprueba la extensión en el gestor de complementos.
