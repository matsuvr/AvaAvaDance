# Pythonブリッジでモーションを編集する

既存のPythonブリッジは `Tools/mcp_python/ava_mcp.py` にあります。Windows版を通常起動し、次のようにソースツリーの絶対パスを登録します。

```powershell
codex mcp add avaavadance-motion -- uv run --script "D:\Projects\AvaAvaDance\Tools\mcp_python\ava_mcp.py"
claude mcp add --scope local --transport stdio avaavadance-motion -- uv run --script "D:\Projects\AvaAvaDance\Tools\mcp_python\ava_mcp.py"
```

登録したサーバーで `ava_motion_context`、`ava_motion_compile`、`ava_motion_preview`、`ava_motion_apply` の順に使います。モーション指定と日本語の依頼例は [MCPでモーションを作る](mcp-motion.md) を参照してください。

```powershell
python Tools/verify_local.py --build motion-mcp-python
```
