# AvaAvaDance

AvaAvaDance は、3Dアバターにモーションを付け、動きや表情を編集して動画に書き出せるアプリです。

Windows 版の編集画面は WPF で動作します。3D ビューポートには、同じプロセスでライブラリとして動く Unity がモデルとモーションを描画します。

## Windows 版のインストール

Windows 10 以降の x64 PC で、配布用の `AvaAvaDance-<バージョン>-Windows-x64-Setup.exe` を実行してください。インストールが終わったら、スタートメニューから「AvaAvaDance」を開きます。

モデルの読み込み、ポーズの登録、動画の書き出しは、Windows 版の画面を使って説明しています。[AvaAvaDance 操作マニュアル](https://matsuvr.github.io/AvaAvaDance/)

Codex や Claude Code から操作する方法は [MCP の接続手順](Docs/mcp.md)をご覧ください。

## AI中割り

VRMまたはHumanoidのアバターでポーズを登録し、タイムラインの右クリックメニューから「AI中割り」を開きます。開始と終了のフレームを指定して生成すると、範囲内のポーズキーをつなぐモーションが編集可能なレイヤーに追加されます。元のキーは保持され、生成操作全体を一度にUndoできます。

初回はNVIDIAのMotionBricks-SOMA-RP-v1を取得します。FP32モデルは約758 MBです。WindowsではDirectML対応GPUを優先し、利用できない場合はCPUで処理します。混合FP16モデルは対応GPUで選択できます。モデルの取得後はオフラインで使えます。 [MotionBricksのモデル仕様と利用条件](https://github.com/NVlabs/motionbricks/blob/54fc563aeaaf819a753d72cc9fdc6713989cdd43/docs/soma_model.md)

## 表示言語

起動時に Windows の表示言語を使います。対応していない言語では英語で表示します。

AvaAvaDance の表示言語を個別に指定するには、Windows の検索で「環境変数」を開き、ユーザー環境変数に `AVA_UI_LANGUAGE` を追加します。値に次の表のコードを入れ、AvaAvaDance を起動し直してください。Windows の表示言語に戻すには、この変数を削除してから起動し直します。

| 表示言語 | コード |
| --- | --- |
| 日本語 | `ja_JP` |
| 簡体字中国語 | `zh_CN` |
| 繁体字中国語 | `zh_TW` |
| 韓国語 | `ko_KR` |
| 英語 | `en_US` |
| スペイン語 | `es_ES` |
| フランス語 | `fr_FR` |
| ドイツ語 | `de_DE` |
| アラビア語 | `ar_SA` |
| ロシア語 | `ru_RU` |

## 開発者向け

開発時の自動テスト、Windows版の起動確認、配布前の受入手順は[ローカル検証ガイド](Docs/verification.md)にまとめています。
