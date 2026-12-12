# モーション提案のビルド入力

Windows x64 版では EmbeddingGemma 2 と ONNX の条件付けヘッドが、入力文を `float[2048]` に変換します。前半1024要素はルート用、後半1024要素は体用です。Kimodo が100ステップで SOMA30 の姿勢を求め、AvaAvaDance が編集中の Humanoid モデルに合わせて変換します。

日本語の入力は、合成文字も見た目の1文字として数え、100文字まで受け付けます。ほかの言語は、同梱のトークナイザーで本文を数え、100トークンまで受け付けます。かなを含まない漢字だけの文は、日本語表示の場合に文字数で数えます。すべての入力で前処理込みの128トークンも上限とし、超えた場合は入力文を残したまま「案を作成」を無効にします。

## モデルと DLL を配置する

リポジトリのルートから次のコマンドを実行します。Pythonはビルド入力の取得にだけ使います。

```powershell
python Tools/restore_motion_suggestion.py
```

[公開モデル](https://huggingface.co/matsuxr/kimodo-gemma-multilingual/tree/40fe2b848023ca502943c651c31dd67baf99d635)のGGUF、条件付けヘッド、Kimodoデノイザーと、[llama.cpp b13006](https://github.com/ggml-org/llama.cpp/releases/tag/b13006)のWindows x64 CPU版DLLを取得します。SHA-256を照合し、`Native/Desktop/Windows/MotionSuggestionAssets` に配置します。すでに一致するファイルは再取得しません。

推論のC#実装は `Native/Desktop/Windows/KimodoConditionEncoder.cs`、`LlamaNative.cs`、`KimodoMotionSuggestion.cs` にあります。旧学習フォルダーや別プロセス、Pythonランタイムに依存しません。

発行時に3つのモデルを `models/motion_suggestion`、Windows DLL を `runtimes/win-x64/native`、ライセンスを `licenses` に配置します。ライセンス文書の原本は [ThirdPartyNotices/MotionSuggestion](../ThirdPartyNotices/MotionSuggestion) と ONNX Runtime NuGet パッケージにあります。テキスト条件付けはCPUで、Kimodoの反復推論は既定でGPUを使って、配布版のプロセス内で実行します。GPUにはUnityと共有のDirectML対応ランタイム（`AvaAvaDance_Data/Plugins/x86_64`）を使います。GPUが利用できない場合と、「プリファレンス」の「詳細設定」でモーション提案のGPUをオフにした場合はCPUを使います。

## ローカルで確認する

```powershell
python Tools/verify_local.py --build motion-suggestion
```

発行フォルダーを使って、日本語の条件ベクトル、空白入力、100ステップの推論、編集画面での取消と追加、Undo・Redo、作品の再読込を検査します。
