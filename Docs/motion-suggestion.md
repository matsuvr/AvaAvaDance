# モーション提案のビルド入力

Windows x64 版では EmbeddingGemma 2 と ONNX の条件付けヘッドが、入力文を `float[2048]` に変換します。前半1024要素はルート用、後半1024要素は体用です。Kimodo が100ステップで SOMA30 の姿勢を求め、AvaAvaDance が編集中の Humanoid モデルに合わせて変換します。

日本語の入力は、合成文字も見た目の1文字として数え、100文字まで受け付けます。ほかの言語は、同梱のトークナイザーで本文を数え、100トークンまで受け付けます。かなを含まない漢字だけの文は、日本語表示の場合に文字数で数えます。すべての入力で前処理込みの128トークンも上限とし、超えた場合は入力文を残したまま「案を作成」を無効にします。

## モデルと DLL を配置する

提供元の `artifacts/v4_deploy` を参照し、PowerShell でリポジトリのルートから次を実行します。

```powershell
$source = '\\wsl.localhost\Ubuntu-24.04\home\yuichi\ardy_multilingual\artifacts\v4_deploy'
$payload = 'Native/Desktop/Windows/MotionSuggestionAssets'
$models = Join-Path $payload 'models/motion_suggestion'
$native = Join-Path $payload 'runtimes/win-x64/native'
New-Item -ItemType Directory -Force -Path $models,$native | Out-Null
Copy-Item -LiteralPath (Join-Path $source 'ardy-text-v4-Q8_0.gguf'),(Join-Path $source 'condition-head-v4.onnx') -Destination $models
Get-ChildItem -LiteralPath (Join-Path $source 'runtimes/win-x64/native') -File | Copy-Item -Destination $native
```

Kimodo 本体には `nvidia/Kimodo-SOMA-RP-ArdyRep-v1.2` のリビジョン `032d1ee4725587b04615d765243a9ce40ad17915` を使います。Kimodo ソース `e1c219c99b4b94ba48be1fb6a1cbc64ecee4c954` を読み込める Python 環境に PyTorch と ONNX を用意します。変換は PyTorch 2.14.1 と ONNX 1.21.0 で実行できます。Hugging Face のスナップショットを取得してから、本体の ONNX をビルド入力に追加します。 [Kimodo モデル](https://huggingface.co/nvidia/Kimodo-SOMA-RP-ArdyRep-v1.2/commit/032d1ee4725587b04615d765243a9ce40ad17915) [Kimodo ソース](https://github.com/nv-tlabs/kimodo/tree/e1c219c99b4b94ba48be1fb6a1cbc64ecee4c954)

```text
hf download nvidia/Kimodo-SOMA-RP-ArdyRep-v1.2 --revision 032d1ee4725587b04615d765243a9ce40ad17915
python Tools/export_kimodo.py <snapshot directory> Native/Desktop/Windows/MotionSuggestionAssets/models/motion_suggestion/kimodo-denoiser.onnx
```

発行時に3つのモデルを `models/motion_suggestion`、Windows DLL を `runtimes/win-x64/native`、ライセンスを `licenses` に配置します。ライセンス文書の原本は [ThirdPartyNotices/MotionSuggestion](../ThirdPartyNotices/MotionSuggestion) と ONNX Runtime NuGet パッケージにあります。テキスト条件付けと Kimodo 推論は、配布版のプロセス内で実行します。

## ローカルで確認する

```powershell
python Tools/verify_local.py --build motion-suggestion
```

発行フォルダーを使って、日本語の条件ベクトル、空白入力、100ステップの推論、編集画面での取消と追加、Undo・Redo、作品の再読込を検査します。
