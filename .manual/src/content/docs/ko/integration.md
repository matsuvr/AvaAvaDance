---
title: "MCP와 외부 도구"
description: "Codex 또는 Claude Code에 연결하고 확장 기능을 관리합니다."
---

Windows 편집기를 열면 MCP 서버가 함께 시작됩니다. PowerShell에서 사용할 클라이언트에 실행 파일을 등록합니다. 다른 경로에 설치했다면 `$ava`를 실제 실행 파일 경로로 변경하세요.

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

동일한 Windows 계정으로 앱과 클라이언트를 실행합니다. 인스턴스가 여러 개면 `ava_instances`로 목록을 보고 `ava_connect`에 프로세스 ID를 지정합니다. `ava_state`로 선택 상태를 확인하거나 명령 실행, 키 편집, 미리보기, 저장 및 내보내기를 요청할 수 있습니다. **환경 설정 → 외부 연동 → MCP 연결 허용**은 기본적으로 켜져 있습니다.

[도구 참고](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp.md) · [모션 편집 예시](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp-motion.md)

확장 기능은 실행 파일 옆의 `Extensions` 아래에 폴더로 설치합니다. `plugin.json`과 어셈블리의 상대적 위치를 유지한 채 플러그인 관리자에서 확인합니다.
