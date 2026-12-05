---
title: 外部ツールとの連携
description: 同梱の MCP への接続、編集対象の確認、プレビューと書き出し、拡張の追加方法。
---

## Codex・Claude Code からアプリを操作する

AvaAvaDance を通常起動すると、アプリ内の MCP サーバーも起動します。Codex または Claude Code を接続すると、メニューの実行、モーションの編集、プレビュー、動画出力を指示できます。

使うクライアントに合わせて、Windows の PowerShell で次のコマンドを一度だけ実行します。別の場所にインストールした場合は、実際の exe のパスを `$ava` に指定してください。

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

AvaAvaDance とクライアントを同じ Windows ユーザーで起動します。アプリが1つなら最初の操作で接続します。複数ある場合は `ava_instances` で一覧を表示し、`ava_connect` に対象の PID を指定します。新しいアプリを起動して接続するには `ava_launch` を使います。

接続を制御するには、「ウィンドウ」→「設定/プリファレンス」→「プリファレンス」→「外部連携」で「MCP 接続を許可する」を変更して保存します。既定はオンです。


| やりたいこと | 操作の順番 |
| --- | --- |
| 状態とメニューを確認 | `ava_state` で作品・選択・現在フレームを読みます。`ava_commands` で日本語名、コマンド ID、有効状態を確認し、`ava_command` で実行します。 |
| モデルを追加 | 「モデルをインポート…」のコマンドにアプリ側の絶対パスを渡します。パッケージの候補選択と利用確認は `ava_ui` で読み、`ava_control` で操作します。終わったら `ava_state` の scene で追加先を確かめます。 |
| 振り付けを読む・編集する | `ava_tracks` でモデルやシーンの行を調べ、`ava_keys` で値とリビジョンを読みます。`ava_edit_keys` で対象フレームを更新し、`ava_sample` で補間した値も確認できます。 |
| 再生・選択・並べ替え | `ava_transport` でシーク、再生、停止、Undo／Redo、`ava_select` で対象選択、`ava_order` で描画順・計算順を変更できます。 |
| 編集画面を操作する | `ava_ui` でボタンや数値欄の ID を調べ、`ava_control` または `ava_input` で操作します。 |
| 画像で結果を確かめる | `ava_preview` の `surface` に `workspace` を指定すると、ビューポート、数値欄、タイムラインを含む WPF の編集画面を取得できます。`camera` はカメラの映像、`operations`・`timeline`・`audio` は開いている独立パネルです。 |
| ファイル選択画面や拡張の別窓を操作する | `ava_native_ui` で対象のウィンドウとコントロールを調べ、`ava_native_control` または `ava_native_input` で操作します。ウィンドウの画像は `ava_native_image` で取得できます。 |
| 保存・録画 | シーンを別名で保存するコマンドは `core.SaveAs`、MP4 は `core.ExportMp4` です。保存先の絶対パスを渡し、表示された設定を確認して確定します。処理中は `ava_state` で進行を読み、終了時のステータスを確認します。 |

例えば「今の作品の30フレームへ移動してカメラの画像を見せて」と依頼すると、モデルやキーを変更せずに接続を試せます。作品全体を引き渡す場合は、バイナリ素材を含む .avaproject に保存します。

[ツール一覧と操作例](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp.md)・[モーションを下書き・適用する手順](https://github.com/matsuvr/AvaAvaDance/blob/main/Docs/mcp-motion.md)

## 拡張を追加して使う

実行ファイルと同じ階層の **Extensions** に拡張ごとのフォルダーを置きます。配布された plugin.json とアセンブリの位置関係を保ってアプリを起動し、「ウィンドウ」→「設定/プリファレンス」→「プラグイン マネージャ」で名前とバージョンを確認して有効にします。追加された項目はプラグインメニュー、専用メニュー、または Plugins シェルフから開けます。必要な拡張がほかにある場合は依存先から有効にします。

独自拡張では .NET Standard 2.1 の SDK からコマンド、ショートカット、独立フォーム、材質、モーション編集、描画、作品に保存するデータを登録できます。実装例は同梱拡張のソースにあります。[拡張 SDK](https://github.com/matsuvr/AvaAvaDance/tree/main/Assets/AvaAvaDance/ExtensionSdk)・[同梱拡張のソース](https://github.com/matsuvr/AvaAvaDance/tree/main/Extensions)
