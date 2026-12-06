# AvaAvaDance

AvaAvaDance は、3Dアバターにモーションを付け、動きや表情を編集して動画に書き出せるアプリです。

Windows 版の編集画面は WPF で動作します。3D ビューポートには、同じプロセスでライブラリとして動く Unity がモデルとモーションを描画します。

## Windows 版のインストール

Windows 10 以降の x64 PC で、配布用の `AvaAvaDance-<バージョン>-Windows-x64-Setup.exe` を実行してください。インストールが終わったら、スタートメニューから「AvaAvaDance」を開きます。

モデルの読み込み、ポーズの登録、動画の書き出しは、Windows 版の画面を使って説明しています。[AvaAvaDance 操作マニュアル](https://matsuvr.github.io/AvaAvaDance/)

## Codex / Claude Code で MCP を使う

AvaAvaDance を開くと、MCP サーバーも起動します。最初の一度だけ、Windows の PowerShell で使うクライアントに登録してください。

```powershell
$ava = Join-Path $env:LOCALAPPDATA 'Programs\AvaAvaDance\app\AvaAvaDance.exe'
codex mcp add avaavadance -- "$ava" --mcp
```

```powershell
$ava = Join-Path $env:LOCALAPPDATA 'Programs\AvaAvaDance\app\AvaAvaDance.exe'
claude mcp add --scope user --transport stdio avaavadance -- "$ava" --mcp
```

別の場所にインストールした場合は、`$ava` を実際の exe のパスに置き換えます。登録後は、AvaAvaDance でモデルを開き、同じ Windows ユーザーで Codex または Claude Code を起動してください。「AvaAvaDance でアバターが右手を振るモーションを作って」のように頼めます。

接続の許可は「プリファレンス」→「外部連携」→「MCP 接続を許可する」で変更できます。既定はオンです。[操作例と接続の確認方法](Docs/mcp.md)

## モーション提案

Windows 版で VRM または Humanoid モデルを選び、「編集」→「モーション提案…」を開きます。「うれしくてつい足取りが弾む」のように動きを入力し、長さと開始フレームを指定して「案を作成」を押します。「追加して再生」を押すと、提案した区間が編集できるレイヤーに追加されます。追加したレイヤーは、一度の「元に戻す」で取り消せます。

日本語や英語などの入力に対応し、同梱モデルを使ってオフラインで動作します。「ヘルプ」→「バージョン情報」からライセンスを確認できます。 [モデルとビルド入力](Docs/motion-suggestion.md)

## VMCモーションを録画する

Virtual Motion Captureなどの送信アプリとAvaAvaDanceで同じVRMモデルを開き、OSCモーション送信を有効にします。同じPCから送る場合は `127.0.0.1`、同じLANのスマートフォンや別のPCから送る場合はAvaAvaDanceを開いているPCのIPアドレスを指定します。初期ポートは UDP `39539` です。[VMC プロトコル仕様](https://protocol.vmc.info/specification)

AvaAvaDanceでモデルを選び、「アニメーション」→「VMCモーションを録画…」を開いて「録画開始」を押します。「録画停止」の後、挿入先フレームを指定して「挿入」を押します。初期値はタイムラインの現在位置です。ルート、ボーン、表情が30 fpsの編集キーになり、録画区間の対応するベースキーを上書きします。挿入全体を1回の「元に戻す」で取り消せます。

## 選択区間の足滑りを補正する

タイムラインで区間を選び、右クリックまたは「アニメーション」メニューの「選択区間の足IKを自動設定…」を開きます。開始・終了フレームと床の高さを確認して「適用」を押します。手打ちのキーにもVMC録画にも使えます。

足裏の高さと移動速度から左右別々に接地を判定し、足が床に着いている間、その位置と向きを固定します。必要に応じて腰の高さも補正します。補正は編集できるレイヤーに追加され、足IKの切り替えも含めて1回の「元に戻す」で取り消せます。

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
