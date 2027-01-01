# 変更を検証する

実装前に「誰がどの操作をすると、何がどう変わるか」を決める。例えば時間伸縮なら、衝突後に残るキー、選択外のキー、Undo 前後の値、再起動後に開いた作品の値を合否の基準にする。不具合を直すときは、修正前の動作で失敗し、修正後に通る最小の操作列を使って検査する。

## 手元で実行する

リポジトリのルートで、変更に合う検査を指定する。例えば再生範囲の計算には次のコマンドを使う。引数を省略すると静的検査だけが動く。検査名とグループは `--list` で確認できる。

```powershell
python Tools/verify_local.py playback
```

Windows での動作確認が必要なときは、変更を含むビルドで対象の検査を実行する。手元に該当のビルドがなければ `--build` を付ける。複数の検査を同じコマンドに並べると、1回のビルドで確認できる。

```powershell
python Tools/verify_local.py --build file-io
```

アプリ用の.NET 11 SDKを別の場所に置いた場合は、`--build-dotnet <dotnet.exeのパス>` で指定する。例えばこのSDKを `Builds/Tools/dotnet11` に置いた環境では `python Tools/verify_local.py --build all --build-dotnet Builds/Tools/dotnet11/dotnet.exe` で実行できる。

| グループ | 実行環境と判定 |
| --- | --- |
| `fast` | Pythonでプロジェクトの構成を調べ、.NET 8で本体のC#をコンパイルして実行する。キーの衝突、Undo・Redo、再生端、音声配置、ポーズファイル、材質、作品内の素材参照、体格が異なるモデルへのモーション変換を調べる。 |
| `wpf` | Windowsの.NET 10でWPF部品を実行する。入力をまとめる前後の順序、短い受信バッファでの再試行、画素変換、レイアウト、描画結果を調べる。 |
| `formal` | [形式検証](formal-verification.md)を他の検査とまとめて実行する。単独の `verify_formal.py` と同じ差分検査なので、どちらか一方を使う。 |
| `player` | Unity Playerで実ファイル、モデル、物理、履歴、出力を検査する。`player-motion-properties` では、生成したキーと姿勢で補間、編集、保存と再読込、骨階層を調べる。`movie` は保存後に別プロセスで作品を開いて再出力し、60フレームの画素とデコードした音声を比較する。 |
| `desktop` | WPFを通常起動する。`desktop-workflow` は実際のフレーム入力欄とUnityの再生位置を照合し、モデル読込、キー編集、Undo・Redo、保存、終了、別プロセスでの復元、MP4のデコードまで通す。モデル読込や保存先の指定には同梱の操作APIを使う。`desktop-batch` は同じexeを `-batchmode` で起動し、Unityへ入る経路を検査する。`desktop-rtl` は右から左に書く言語の入力を調べる。 |
| `desktop-ime` | WPFを通常起動し、WindowsのIMEへスキャンコードで入力する。アウトライナー検索と独立した歌詞編集窓で、未確定入力、確定、フォーカス、候補の位置、ショートカットの誤動作を調べる。 |
| `performance` | WPFの起動を5回計測する。続いて同一プロセスで新規作成と再読込を10回繰り返し、毎回モデルとキーを照合する。所要時間と、空の作品・読込後のプロセス専用メモリを表示する。 |
| `ai-inbetween` | Windows Playerで公式MotionBricksモデルを実行し、VRMとHumanoid FBXのプレハブへの反映、元のキーと範囲外の姿勢、キャンセル、Undo・Redo、作品の保存・再読込を調べる。CPUを検査し、DirectML対応GPUを検出した場合はFP32・混合FP16も検査する。 |

`python Tools/verify_local.py --build ai-inbetween` で実行する。モデルは検査用の一時領域に取得する。既に取得したモデルで再検査する場合は、そのディレクトリーを `AVA_MOTIONBRICKS_TEST_CACHE` に指定できる。

`desktop-mcp` と `motion-mcp` は、配布版の `AvaAvaDance.exe --mcp` に標準入出力で接続します。`desktop-mcp` はツール入力の検証、キー編集、別ウィンドウの操作と画像、作品の保存、動画出力を確認します。`motion-mcp` は [MCP モーションの例](mcp-motion.md) を使い、プレビュー、編集区間の補間、足の固定、Undo・Redo、適用の再送、作品とモーションの保存を検査します。

`motion-mcp-python` では、同じモーション検査を [Pythonブリッジ](mcp-motion-python.md) から実行します。

`python Tools/verify_local.py --build video-pose` は、人物写真を動かした固定・可変 FPS の動画と無人動画を作り、Windows Player で姿勢推定、30 fps への変換、キーの登録と復元を検査する。検査用の写真は MediaPipe から取得し、SHA-256 を照合する。オフラインでは取得済みの `pose.jpg` を環境変数 `AVA_POSE_TEST_IMAGE` に指定する。

`python Tools/verify_local.py --build motion-suggestion` は、発行した Windows アプリのモデル、DLL、ライセンスを照合し、日本語入力と空白入力の条件ベクトル、Kimodo の100ステップ、試写と再生成、ベースキーの挿入と作品の再読込を確認する。 [モーション提案のビルド入力](motion-suggestion.md)

`motion-suggestion` は日本語の文字数、多言語のトークン数、前処理込みのトークン上限も検査する。`ime-ja` はモーション提案の入力欄で、未確定の文字を数えず、確定後に100文字の上限を反映することを確認する。

### 必要な環境

- 基本のC#テストにはPython 3.9以降、Git、.NET 8以降のSDK、.NET 8ランタイムと参照パックを使う。形式検証にはJava 17以降も用意する。TLCのJARは同梱し、起動前にSHA-256を照合する。
- プロパティベーステストには [FsCheck](https://www.nuget.org/packages/FsCheck/3.6.0) を使う。初回は `nuget.org` からテスト用の依存関係を取得する。
- WPF部品の検査には.NET 10のWindows Desktopランタイムと参照パックを使う。`--build` にはUnity CLI、プロジェクト指定のUnity 2022.3.22f1とWindows Build Support、WPFアプリをビルドできる.NET 11 SDKを用意する。プロジェクトのビルド入力（フォント、ネイティブDLL、Unityパッケージ、公式シェーダーパック）を先に準備する。
- アプリ操作試験は、画面をロックしていないWindowsの対話セッションで実行する。動画検査にはPATH上の `ffmpeg` と `ffprobe`、通常起動の操作試験には `uv` を使う。初回は次のコマンドで操作用ライブラリを準備する。検査中はuvのオフラインモードを使う。

```powershell
uv run --script Tests/check_desktop_workflow.py --help
uv run --script Tests/check_desktop_rtl.py --help
```

既存のビルドを使うときの既定値は `Builds/WindowsEngine/AvaAvaDance.exe` と `Builds/Windows/AvaAvaDance.exe`。配布物の確認では、インストール先のWPF版も指定できる。

```powershell
python Tools/verify_local.py desktop-workflow desktop-host --desktop 'C:\検査用\AvaAvaDance\AvaAvaDance.exe'
```

メモリの増加が初回だけか、その後も続くかを調べるには、`repeated-open` で最初の数回と後半を比べる。別のビルドや性能計測は同時に実行しない。専用メモリにはランタイムが再利用のために保持する領域も含まれる。

## 変更した場所から検査を選ぶ

次の表から、変更した動作を直接確認できる検査を選ぶ。最終差分で期待した結果を確認できれば完了する。別の動作にも影響する場合は、その動作を確認する検査を加える。

| 変更内容 | 検査の選び方 |
| --- | --- |
| 文書 | 差分を読み、変更したリンク先やコマンド名を確認する。 |
| 画面の文言、余白、色 | 対象画面で表示を確認する。幅や配置を変えた場合は狭い画面でも確認する。 |
| キー編集、再生、Undo | 時間伸縮なら `retiming`、再生範囲の計算なら `playback`。Unity 上の姿勢や履歴まで変わる場合は、対象操作を含む Player 検査を選ぶ。手足や肘・膝の IK 編集は WPF 版の `pose-ik`。 |
| 演出タイムライン | `workspace-editing` でボーンと仕上げの同時編集、`post-effects` で仕上げの評価、`lyric-video` で歌詞の編集・再読込・書き出しを確認する。 |
| 保存、インポート、物理 | ファイル置換は `file-io`、VRM の制約は `vrm-constraints`。保存失敗を直したときは、失敗後の元ファイルも照合する。 |
| WPF の入力、ウィンドウ | 入力キューは `wpf-rendering`、配置の復元は `desktop-placement`。IME や右から左に書く言語の入力に影響するときは該当言語を確認する。 |
| 描画、動画・音声 | `post-effects` と `post-effects-warp` で GPU と CPU それぞれの静止画と、カメラが動く動画のモーションブラー・TAA を画素で検査する。`movie` で動画と音声の同期を確認する。 |
| 背景画像・動画、3D 歌詞 | `media-placement` でフレーム換算、`menu` で背景画像と小物の出力、`backdrop-video` で背景動画の差し替え・Undo・再読込・出力の同期を確認する。`lyric-placement` は親モデルを削除した後の Undo と、出力小窓を開いたままの歌詞の編集を検査する。 |
| メモリ、応答性 | 再読込のメモリは `repeated-open`、起動時間は `startup` で変更前後を同じ条件で測る。 |
| 起動、DLL、インストーラー | WPF の通常起動は `desktop-host`、バッチ起動は `desktop-batch`。配布候補はインストール後に受入手順を実行する。 |

共有状態、処理順、永続化、非同期処理を変えたら `python Tools/verify_formal.py` で差分を検査する。実ファイルの入出力も変えた場合は `python Tools/verify_local.py --build formal file-io` にまとめると、シェーダー復元の入力も一度だけ生成する。配布前に全モデルを検査するには `python Tools/verify_formal.py --all` を使う。全グループを実行する `python Tools/verify_local.py --build all` には全モデルも含まれる。

## モーションのプロパティベーステスト

通常は性質ごとに300ケースをローカルで実行する。時間を取れるときは `--property-cases 10000` で増やす。

```powershell
python Tools/verify_local.py motion-properties
python Tools/verify_local.py --build player-motion-properties
python Tools/verify_local.py motion-properties player-motion-properties --property-cases 10000 --player 'C:\検査用\AvaAvaDance.exe'
```

`motion-properties` は .NET で `project-resources` と `retarget` を検査する。`player-motion-properties` は実際の Unity Player に入力を渡し、キーの登録順、補間の両端と途中、回転の正規化、Undo・Redo、時間を移した貼り付け、モーションと作品の保存・再読込、骨階層を検査する。モーションの往復では、0フレームだけのベーストラック、空のレイヤー、最大の600,000フレームを扱う。実ファイル形式の読み込みは `motion`、`file-io`、`vrm-constraints` などの固定サンプル検査でも確認する。

失敗すると、端末に性質名、乱数シード、縮小後の入力を表示する。乱数から再現するには、`Last step` に出るシード2値とサイズを `--property-replay` にこの順に指定する。縮小後の入力だけを試す場合は、`Shrunk` の配列を JSON の整数配列に直して `--property-input` に渡す。

```powershell
python Tools/verify_local.py motion-properties --property-name retarget --property-input '[0,2,-1]'
python Tools/verify_local.py player-motion-properties --player 'C:\検査用\AvaAvaDance.exe' --property-name paste --property-input '[]'
```

## 配布前の受入

1. 検査用Windows環境に配布候補のインストーラーで導入する。スタートメニューから起動し、モデルとモーションを読み込む。更新の場合は、旧版で保存した代表作品も開く。
2. 代表作品を別名で保存する。キーを移動し、Undo・Redo、再生、シークでタイムラインとモデルの姿勢を照合する。終了・再起動後に編集結果を読み戻す。用意済みの素材でオフラインでも一通り操作する。
3. 配布候補で `ime-ja`、`ime-zh-hans`、`ime-ko`、`desktop-rtl` を実行する。繁体字中国語の入力は、必要に応じて `ime-zh-hant` で確認する。ドラッグして離した位置とリサイズ後のクリック位置も確認する。DPI対応を変えた場合は、表示倍率の異なる実モニター間でウィンドウを移動する。
4. 短い区間を音声付きで書き出し、別のプレーヤーで再生する。画面の向き、動き、音のタイミングを確認し、出力後に編集を続けられることを確かめる。

### 右から左に書く言語の自動検査

`desktop-rtl` は `desktop` と `all` に含まれる。単独で実行するときは `python Tools/verify_local.py desktop-rtl` を使う。ロックしていないWindowsの対話セッションと、起動できるWPF版を用意する。検査プログラムはWindows標準の Arabic (101) 配列を読み込み、アプリのウィンドウで使う。終了時に元の配列に戻す。

アラビア語表示と英語表示で、アウトライナー検索欄と独立した歌詞編集窓に打鍵する。文字列の順序は入力欄とUnityで照合する。画面上ではアラビア語の単語が右から左に、混在する数字が左から右に並ぶことを調べる。矢印キーで移動してからの削除、複数行の歌詞登録、編集窓を開き直した後の文字列も確認する。

### IMEの自動検査

画面をロックしていないWindowsの検査用アカウントで実行する。Windowsの言語オプションで、対象の言語の「基本の入力」とMicrosoft IMEを追加しておく。日本語はローマ字入力、繁体字中国語は標準注音、韓国語は2ボル式を使う。日本語と拼音では、現行のMicrosoft IMEが公開するUI Automationの候補メニューで表示位置を判定する。

```powershell
uv run --script Tests/check_desktop_ime.py --help
python Tools/verify_local.py desktop-ime
python Tools/verify_local.py ime-ja ime-zh-hans
```

`desktop-ime` は `ime-ja`（日本語）、`ime-zh-hans`（拼音）、`ime-zh-hant`（注音）、`ime-ko`（韓国語）の4件を実行する。`all` にも含まれる。アプリを前面に出して打鍵するため、実行中はキーボードやマウスを操作しない。指定のIMEを有効にできない場合や入力欄からフォーカスが外れた場合は、その検査を失敗として記録する。

`SendInput` がWindowsの入力経路へキーの押下・解放を送る。アウトライナーでは未確定文字の扱い、確定値、取消後の文字列とフォーカスを確認する。歌詞編集窓ではIMEによる確定、Shift+Enterによる改行、Enterでの登録を照合する。

制御用のプログラムを備えたUSB HIDキーボードまたはVHFの仮想キーボードでは、`--ime-hid-driver <実行ファイル>` で同じ検査を実行できる。実行ファイルには1打鍵ごとに16進のSet 1スキャンコードを引数で渡す。例えば `002a 001c` はShift+Enter、`e048` は上矢印を表す。実行ファイルは引数順にキーを押し、逆順に解放してから終了コード0を返す。キーボードへの送信に失敗した場合は非ゼロを返す。

### 実キーボードでのIME変換

物理キーボードでの確認が必要なときは、Windows 実機で次の手順を使う。候補ウィンドウの位置、変換中のキー操作、確定後のフォーカスを確認する。

1. 配布候補を通常起動し、日本語IMEを有効にする。メイン画面のアウトライナー検索欄で「へんかん」と打ち、Spaceで候補を開く。候補が入力位置の近くに表示され、矢印キーで選べることを確認する。Enterで「変換」を確定し、文字の欠落や二重入力がなく、検索欄にフォーカスが残ることを確認する。
2. その後ろに読みを追加し、候補表示中にEscで候補を閉じ、未確定の読みも取り消す。先に確定した「変換」が残ることを確認する。一連のSpace、矢印、Enter、Escで、再生やシーク、キー登録、ウィンドウの終了が起きたら不合格とする。
3. 独立した歌詞編集ウィンドウで「ひかり」を「光」に変換して確定する。IME確定のEnterで改行や登録が起きないことを確認する。Shift+Enterで改行し、2行目に「空」を入力・確定する。Enterで登録し、入力欄のフォーカスを外して2行の歌詞を照合する。

中国語・韓国語の入力に関わる変更では、対象のIMEでも両方の入力欄を確認する。中国語の拼音入力では「你好」を候補から選んで確定する。韓国語の2ボル式では字母を続けて打ち、「한글」と組み立てられることを確かめる。どちらも入力欄を離れた後に確定した文字列が保たれることを確認する。

受入結果を報告するときは、配布候補、Windowsのバージョン、IMEと入力方式、担当者、実施日、各手順の合否をチャットに書く。失敗時は対象の入力欄、押したキー、画面で起きたことも伝える。

## 結果の確認と再実行

通常の検査が通れば検査名と合否を1行で表示する。失敗時はエラーと関連出力の末尾を表示する。原因が不明な場合だけ該当する検査に `--verbose` を付ける。結果はチャットだけに返す。コマンド出力はメモリ内で扱い、Unity の入出力などディスクが必須のものは Git から除外した `LocalVerification/` 配下の一時領域に置き、終了時に削除する。

失敗した検査は名前で再実行できる。例えば `python Tools/verify_local.py movie` は、素材と動画を一時領域に作り直す。独立した検査は一つが失敗しても続行し、失敗があれば全体の終了コードは非ゼロになる。公開判断を伝えるときは、自動検査の合否、操作した人、配布物の版、表示倍率・GPU、目視結果、未確認項目をチャットに書く。
