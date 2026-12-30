# TLA+によるローカル検証

別の作品で計算したキーを適用する、キャンセルした動画で既存ファイルを置き換える、といった事故を検査します。各モデルはソースのどの操作が一つの状態遷移に当たるかを定めています。探索は各 `.cfg` の有限範囲で行います。

## 実行する

変更内容から自動検査を選ぶ方法、Windowsビルドの作り方、動画デコーダーとWPF操作用ライブラリの準備は[ローカル検証ガイド](verification.md)にあります。`--player` ではFFmpeg、`--desktop` ではFFmpegと準備済みのuv環境も使います。

普段はリポジトリのルートで次を一度だけ実行します。HEAD との差分と未追跡のファイルから、変更したモデルとその利用先を選びます。`Assets/AvaAvaDance` と `Native/Desktop/Windows` の C# は同名のモデルと `MODEL_SOURCES` に登録した対応を使います。

~~~powershell
python Tools/verify_formal.py
~~~

対象が表示されなかったときは[対応表](#検証する契約)からモデルを指定します。複数の名前を並べられます。再生だけを検査する例です。

~~~powershell
python Tools/verify_formal.py --models Playback
~~~

`--changed` は引数なしと同じです。検証ツールの変更では再生、シェーダーを含む作品の読込、拡張のキューを代表例として検査します。配布前に全モデルを検査するときだけ `python Tools/verify_formal.py --all` を使います。Java 17以降、Python 3.9以降、C# 照合には .NET 8 をターゲットにできる SDK と参照パック・ランタイムを使います。TLC は同梱しています。

C# 照合には観測値を標準入力で渡します。シェーダー復元の実ファイル照合も必要なら `python Tools/verify_local.py --build formal file-io` にまとめます。Player に渡す入力や TLC の作業ファイルは Git から除外した `LocalVerification/` 内で実行ごとに分け、成否にかかわらず削除します。結果はチャットだけに返します。

検証したいソースからビルドした Windows Player を `--player` に指定すると、バッチモードでモーション編集、拡張・物理、スプリングボーン、動画などを検査します。実際のウィンドウを検査するには、同じソースからビルドした Windows アプリを `--desktop` に指定します。

~~~powershell
python Tools/verify_formal.py --player Builds/WindowsEngine/AvaAvaDance.exe --desktop Builds/Windows/AvaAvaDance.exe
~~~

`--desktop` では WPF と Unity が同じプロセスにあることを確認します。起動中の WPF アイコンと、同じウィンドウ内で Unity Player が実際に描画する標準スプラッシュを個別に撮影します。検査は Player の HWND が通知する描画初期化・スプラッシュ終了の各ビットを使い、編集画面に切り替わった後は描画ウィンドウが非表示のホストに移っていることを確認します。起動がサンプリングより速い場合は撮影のためにアプリを待たせません。Unity のファイルがない状態も検査用フォルダーで再現し、エラーの表示と終了を確認します。ビューポート、タイムラインの目盛り、フレーム入力欄、独立プレビューで右クリックし、WPF メニューの表示と終了、目盛りで指定したフレームへの移動を検査します。ビューポートでは左クリック直後の右ドラッグでカメラが回転し、Alt＋右ドラッグでは作業ビューだけが前後に移動することを確認します。インスペクターの切替、日本語の複数行歌詞と Undo、プレビューの向きとキャプチャ寸法、終了も検査します。アプリを再起動し、初回の表示範囲、メインウィンドウと独立ウィンドウの配置、最大化や DPI 変更時の復元も確認します。検査用のウィンドウ設定は一時領域に分離します。配布版の Player とデスクトップアプリは `AvaAvaDance.Editor.BuildApp.Windows`、開発版は `BuildApp.WindowsDevelopment` で両方を用意できます。

部分ステージした内容だけを確認する場合は、通常の差分検査の代わりに `python Tools/verify_formal.py --staged` を使います。コミット時に毎回実行したい場合だけ `--install-hook` で有効化します。手動検査とフックの間で結果は保存・共有しません。

## 検証する契約

| TLCモデル | 対象とする順序・境界 | 対応する実装・観測 |
| --- | --- | --- |
| [WorkspaceInput](../Formal/WorkspaceInput.tla) | 素材選択ダイアログと読込処理の両方が終了した時点で編集操作を再開する。入力中のツール切替を防ぎ、スケールツールは小物・3D歌詞のベースだけで使える。 | `motion-materials` で連続ドロップ、`menu` でツール切替とスケール変更を検査する。 |
| [AiInbetween](../Formal/AiInbetween.tla) | 姿勢の取得、モデルの公開、推論、反映の間に失敗・中断・対象の失効が起きる場合を探索する。元のキーと範囲外の姿勢を保ち、生成分全体を一度の Undo・Redo で切り替える。 | `RunInbetween` の失効確認、`MotionBricksInference` の一時ファイルと検証済みモデルの公開、`CommitGeneratedGap` のベースキーと一括履歴。 |
| [WorkspaceLanguage](../Formal/WorkspaceLanguage.tla) | 環境変数と Windows の表示言語を変更して再起動する。値の削除と不明な言語コードも探索する。 | 起動時の言語を `WorkspaceLanguages.Resolve` と照合する。起動後に設定を変えても、表示言語は次の起動まで維持される。 |
| [WorkspacePreferences](../Formal/WorkspacePreferences.tla) | プリファレンスでカテゴリを切り替え、MCP 接続の許可や GPU 設定など編集中の値を保持する。出力プリセットに入力エラーがあるときは全カテゴリの保存を保留し、出力に戻る。キャンセルすると保存済みの値に戻る。 | `menu` で入力エラー、修正後の一括保存、取り消し、パフォーマンス設定とホットキーの適用を確認する。`desktop-host` で実際の WPF メニューから開き、保存後の値とフォーカス中のキー入力を確認する。 |
| [DesktopInputQueue](../Formal/DesktopInputQueue.tla) | 移動、ドラッグ、リサイズ、押下、確定、解放を最大5回送る間に、Unityが任意の時点でキューの先頭を取得する。同じ対象の連続したホバー移動と連続したリサイズだけをまとめる。受信バッファが足りなければ先頭を残す。 | `wpf-rendering` で本番の `EngineBridge.Send` と `ReadCommand` を呼ぶ。異なるコントロールへの移動、受信バッファ不足、読取中の追加送信を含めて値と順序を照合する。 |
| [DesktopCapture](../Formal/DesktopCapture.tla) | WPF に画像を要求した後の作品切替、リサイズ、ウィンドウ再作成、終了、描画失敗、タイムアウトを検査する。 | WPF が描画する間、Unity はフレームを進める。結果の取得前に作品、レイアウト、ウィンドウ番号を再確認し、失敗時も要求を解放する。WPF の編集検査で実際の PNG を取得する。 |
| [DesktopContextMenu](../Formal/DesktopContextMenu.tla) | タイムラインのスクロールと表示更新が右クリックに割り込む順序、メニューの差替え、キャンセル、対象の失効、遅延・重複したクリックを検査する。 | WPF でボタンを押した時の表示と Unity のタイムライン・曲線・波形の座標対応を照合する。Player でスクロール前の表示に対する要求が失効することを確認する。操作の実行時はメニュー要求番号を `DesktopDelivery.AcceptMenu` で照合し、作品・ウィンドウ・編集対象を再確認する。 |
| [DesktopField](../Formal/DesktopField.tla) | 入力欄のフォーカス終了、ユーザーによるウィンドウ終了、作品切替、エンジンからの破棄が競合しても、有効な編集だけを1回、終了要求より前に適用する。 | WPF の `WorkspaceView` が入力値を確定してから終了要求を送り、Unity 側で受信した作品番号を照合する。 |
| [DesktopPackage](../Formal/DesktopPackage.tla) | ビルドを一時フォルダーに用意して入れ替える。旧ビルドの退避、失敗時の復元、利用者が追加した拡張の保持を検査する。 | `Native/Desktop/Windows/build.ps1` の公開手順。プロセス強制終了と復元先自体のディスク障害は探索範囲外。 |
| [WindowsInstaller](../Formal/WindowsInstaller.tla) | MSIX を一時領域で生成し、署名指定時は署名が成功してから出力を置き換える。Store 用はローカル署名を拒否し、専用の発行元情報を使う。生成・署名・置換に失敗した場合は既存の出力を保持する。 | `Tools/build_windows_installer.py` の MSIX 生成・署名・置換。インストールと更新は Windows が実行するため、配布前の受入で確認する。 |
| [DesktopStartup](../Formal/DesktopStartup.tla) | ホストでは MCP の待受を開始してから接続情報を公開する。待受や公開の失敗、設定による停止と再開、アプリの終了を検査する。Player が標準スプラッシュの終了を通知し、描画ウィンドウを退避してから WPF が最初の有効な画面データで編集画面へ切り替える。 | `DanceApp.Boot`、`McpEndpoint`、`EngineBridge.ConfigureMcp`、`EngineBridge.Take`、`StudioWindow.Present`、`ShowError`。`desktop-host` はクライアントの起動前にアプリ内の MCP に接続し、設定のキャンセル、オフ、再開も確認する。 |
| [DesktopWindows](../Formal/DesktopWindows.tla) | 補助ウィンドウの再作成や、拡張フォーム内でフレーム・レイヤーを切り替える前に受けた入力が、新しい編集対象を書き換えない。 | 表示したウィンドウとフォームの版を `DesktopDelivery.AcceptWindow`、`AcceptRevision` に渡して受付結果を照合する。 |
| [DesktopDelivery](../Formal/DesktopDelivery.tla) | ネイティブUIでの入力とGPUの読戻しの途中に、作品切替、リサイズ、終了が割り込む。古い作品への入力と旧レイアウトのフレームの配信を防ぐ。 | WPF が測定したコントロールの位置と GPU から読み戻したフレームは、作品世代とレイアウト世代を照合してから適用する。TLC の観測値を `DesktopDelivery.AcceptMeasurement` と `AcceptFrame` の両方に渡す。 |
| [WindowPlacement](../Formal/WindowPlacement.tla) | 初回・モニター変更時の中央配置、DPI変換、作業領域の上限。新しい配置が未保存の場合は旧版の配置を読む。復元前の終了や保存失敗では、保存済みの配置を保つ。全画面化に失敗したときは元の配置の復元を試みる。 | 境界と丸めを `WindowPlacement.Fit` に照合する。ワークスペースの幅・比率と狭幅レイアウトへの切替も照合する。WPF の `WindowState` は全画面化の前に配置を保存し、復元に成功するまで終了時の上書きを抑止する。通常・最大化・再起動は WPF アプリで検査する。 |
| [Workspace](../Formal/Workspace.tla) | MCPのキー編集要求を保持したまま、保存、読込失敗と復元、動画出力、物理焼き込みが割り込む。処理中の書込、旧作品への書込、変更済みキーへの上書きを防ぐ。 | `McpCanEdit`、`ApplyMotionChanges`、`ApplyProjectAsync`、`BakePhysics`。Playerの拡張検査でも作品世代とトラック更新後の拒否を確認。 |
| [McpDiscovery](../Formal/McpDiscovery.tla) | 起動中の PID ごとに新旧の接続情報を照合し、応答のある登録を新しい保存先から優先して採用する。 | `McpBridge.DiscoverAsync` と外部ブリッジの `instances`。 |
| [McpDispatch](../Formal/McpDispatch.tla) | MCPの要求が重ならないこと、停止時に待機中の要求を解除すること、停止中のタイムラインをシークしてからカメラ画像を要求すると新しいフレームが返ることを検査する。 | `desktop-mcp`、`lyric-video`。歌詞を補間する区間で素材の挿入前後とUndo後の表示位置を比較する。 |
| [ProjectJobs](../Formal/ProjectJobs.tla) | 保存・動画を公開する前の既存ファイルを保持。保存・読込の成功時に未保存印の比較基準を更新し、中断・失敗時は以前の基準を保持する。適用途中の読込失敗からシーンを復元。焼き込み、動画、出力プレビューは終了時に編集画面の描画設定を復元。出力プレビューから作品やファイルは変更できない。処理が進めば作業状態を解放する。 | `ProjectFiles.cs`、`MovieOutput.cs`、`PhysicsBaking.cs`。Playerで壊れた作品の読込、MP4の上書きキャンセル、PhysBone 焼き込み中の編集競合・中断を検査。WPF版で設定画面の出力プレビューと書き出した動画の背景を検査する。 |
| [MotionTransfer](../Formal/MotionTransfer.tla) | 保存先の有無、一時ファイルを書いた後の失敗、読込先との不一致、片方のトラックだけが不正な場合を扱う。人体モーションの読込と挿入では、必須ボーン不足、不正な Avatar、筋肉カーブを含まないクリップをキーの適用前に拒否する。ハッシュが異なる同名モデルへの上書きを拒否し、単一カメラのモーション読込時は出力をカメラ A に戻す。上書きと Undo・Redo は作品側のトラック ID と対象外のアバター・仕上げ・リリックの下書きを維持する。未登録読込・挿入のどちらもポーズに IK 設定がありリグが一致する場合は各チェーンの状態を復元する。リグが異なる場合や従来形式ではモデル化した駆動対象を FK に切り替える。 | `vrm-constraints` で配置角度とレイヤー補正を含むモーション交換を確認する。`file-io` でシーン上書き前後のカメラ切替と仕上げの下書きを検査する。末尾のトラックが不正でも先頭のトラックや Undo が変わらないこと、ロック中の保存先と一時ファイルの後始末を確認する。デスクトップの `motion-materials` で読込・挿入の拒否前後のキーと履歴、ポーズ挿入後と Undo 後のチェーン設定を比較する。 |
| [ProjectArchive](../Formal/ProjectArchive.tla) | モーション、モデル、シェーダーのサイズを変え、空の素材と欠落した参照を区別する。GLB の切断、形式・版の不一致、不正な位置やサイズを検査する。 | 本番の `ProjectResourceWriter` で書き、`ProjectResourceReader` で逆順に読み出して、メタデータと各素材の全バイトを照合する。 |
| [ProductionSession](../Formal/ProductionSession.tla) | カメラの切替、追従、音声の開始、仕上げの変更、比較、保存、読込と出力を探索する。出力は現在フレームの切替キーと作品の仕上げ設定を使う。 | Player の `CheckProductionTools` で編集カメラと出力カメラの表示、撮影枠、比較中の静止画、出力小窓を描画した後の状態を検査する。 |
| [PostEffectFrames](../Formal/PostEffectFrames.tla) | TAA とモーションブラーが前のフレームを参照できる条件を、カット切替、仕上げの変更、巻き戻し、静止画・動画出力について検査する。 | `post-effects` と `post-effects-warp` で単一フレームの SMAA と、カットを含む動画の画素を比較する。 |
| [Backdrop](../Formal/Backdrop.tla) | 背景を差し替えるときと Undo・Redo・再読込で、デコードに失敗したら以前の素材と履歴を維持する。出力は指定フレームの通知とテクスチャがそろうまで待ち、待機中は作品と未登録の編集を保持する。 | `backdrop-video` で MP4・MOV の読込、破損動画による差し替え、Undo・Redo、保存再読込と PNG・AVI の画素を検査する。`menu` で画像の差し替えと小物の出力を検査する。 |
| [LyricPlacement](../Formal/LyricPlacement.tla) | 歌詞レイヤーを削除した後に親モデルを削除しても、Undo した歌詞が無効な親を参照しない。 | `lyric-placement` で画面・3D 配置、出力小窓での未登録文字の維持、親削除後のワールド座標を検査する。 |
| [CompositionRetiming](../Formal/CompositionRetiming.tla) | ボーン・仕上げ・歌詞の一括移動とリップル挿入、補間の分割前後の値、先頭キー、上限超過、Undo・Redo を検査する。現在モデルの伸縮、上書き、空き区間への配置、新規レイヤーの追加では他の行の時刻を維持する。1フレームのレイヤーはその時刻だけに作用する。 | `menu`、`workspace-editing`、`motionbricks`、`post-effects`、`lyric-video`。 |
| [ProjectShaderOpen](../Formal/ProjectShaderOpen.tla) | 作品内の識別子を検査し、モデルの読み込み順にかかわらず、全スロットがそろってからマテリアルの参照を解決する。途中で失敗したときは旧作品のシェーダーを戻してから材質を結び直す。開いているファイルのパスは成功時に切り替える。 | Player で異なる2パックを埋め込んだ作品を、新しいシェーダーライブラリで開く。2番目のパックが破損した場合や割り当て元が存在しない場合に旧作品のパス、モデル、材質、未保存キーと Undo の動作を確認する。 |
| [ModelImport](../Formal/ModelImport.tla) | 複数ファイルの同時ドロップや非対応の MMD 専用形式は読込前に拒否する。新規 FBX は Humanoid 設定のある候補だけを展開し、必須ボーンと Avatar の有効性を確認してからシェーダーを処理する。FBX と Mesh が混在するプレハブや同じ素材を複数置いたプレハブは、配置ごとに結合し、表示する材質のシェーダーだけを準備する。結合や適用の失敗時は既存のシェーダーを保持する。新規 VRM と glTF も有効な Humanoid を必須とし、glTF の不正な外部参照は展開前に拒否する。作品復元時は保存した素材とシェーダーを使う。追加済みのモデルがある場合はカメラの正面方向を保つ。容量超過や設定途中の失敗時は候補を解放し、追加前のモデル順と選択を保つ。 | `ImportModelAsync`、`AttachModelAsync`。Windows 版の `model-import` で候補の絞り込み、プレハブ・glTF の追加、Mesh と GLB の復元、破損した頂点データや不正な骨階層や外部参照の拒否と選択・履歴の維持を確認する。`file-io` で破損 FBX と外部画像を参照する VRM、`vrm-constraints` で必須ボーン不足と正常な VRM の追加・再読込を検査する。 |
| [MotionSizing](../Formal/MotionSizing.tla) | ファイル選択と元モデルの編集、計算中の作品・トラック変更、中止、一括適用、Undo／Redo。ファイルを選んだ場合はそのキーを入力とし、別モデルへの適用で元のキーを保つ。 | `ReadSizingMotion`、`ValidateSizingInputs`、`ApplyMotionChanges`。Player の `sizing` シナリオでファイルを選択し、別モデルへの適用と保存結果を再読込する。 |
| [EditorHistory](../Formal/EditorHistory.tla) | 素材挿入ではベースの後続キーを移動し、クリップの元キーを保って開始位置や途中の停止区間を調整する。複数キーをまとめた編集、Undo、Redo、Undo後の分岐、新規作品の作成も検査する。ベースの0フレームを保護し、同一ソースのクリップは変更を共有、ソース複製後は独立する。挿入時の境界キーは通常のキー編集で解除し、Undo・Redoで識別を復元する。保存後の編集を挟んでも、再読込は保存時の境界と空の履歴を復元する。 | `MotionTimeline.cs`、`MotionComposition.cs`、`LayerEditing.cs`。PlayerでグループUndo、新規作品、拡張編集を検査。 |
| [SceneLook](../Formal/SceneLook.tla) | マテリアルの個別・一括割り当て、共有材質の編集、取り消し、再読込と元の割り当てへの復元を扱う。割り当て元のモデルを削除した後は Undo・Redo で参照が復活しない。単灯プレビュー中も作品の照明で出力する。 | `CheckSceneLights` と材質の Player 検査で変更・復元・再読込を確認する。 |
| [AccessoryBinding](../Formal/AccessoryBinding.tla) | 親の変更や削除、回転ピボットの編集、作品の復元後のワールド姿勢を検査する。シーンモーションを上書きするときは読み込み先の親とピボットを保ち、画面座標と3D座標の不一致を拒否する。親モデルを削除すると、上書きや素材挿入の前後のキーと下書きを削除時点のワールド座標に移す。 | `menu` でボーンと撮影カメラへの追従、別作品の小物モーションの適用、別アバターへの素材挿入、親の切替時刻と親モデル削除後の Undo・Redo を確認する。 |
| [SceneObjectNames](../Formal/SceneObjectNames.tla) | モデル・アクセサリ・追加照明の名前変更を元に戻す前に、別のオブジェクトが元の名前を取得する順序を検査する。識別子とリンクを保ち、同名になるときは連番を付ける。 | `RenameSceneObject`、`SetSceneObjectName`。Player でモデル名の作品データへの反映と Undo、追加照明の名前変更、Undo／Redo、キーの再読込を確認する。 |
| [WorkspaceEditing](../Formal/WorkspaceEditing.tla) | Auto Key を開始したフレームと登録先に束縛し、OFF、無効な登録先、解がない登録、操作中の作品切替やトラック改訂を検査。チャネルを部分登録した際に他軸の未登録姿勢を保ち、Undo/Redo で姿勢とキーを復元する。 | `FinishDraftGesture`、`RegisterChannels`、`CommitKeys`。WPF アプリは階層選択、フレーム移動、部分登録、Auto Key、ビュー操作、モデルスケールの保存と再読込を検査する。ワークスペース画像は表示中の WPF 画面から取得する。 |
| [ExtensionQueue](../Formal/ExtensionQueue.tla) | 非同期のキー編集を、拡張の無効化・再有効化、作品切替、トラック改訂、処理中のMCP操作と組み合わせる。一部が不正なバッチは全件棄却する。 | `ExtensionHost.cs`、`ExtensionMotion.cs`、`McpActions.cs`。拡張のPostは焼き込み中に保留。MCP側は専有中の編集要求を拒否。 |
| [MotionDraft](../Formal/MotionDraft.tla) | モーションの取得、非同期コンパイル、作品や依存関係の変更、プレビュー、適用とその再送を組み合わせる。適用は全件を一度だけ書き込み、Undo・Redoで戻せる。 | `McpMotion.cs`、`McpMotionCompile.cs`、`McpMotionPreview.cs`。Windows版の `motion-mcp` で期限切れ、適用の再送、数値と画像、保存後の再評価を調べる。 |
| [EvaluationOrder](../Formal/EvaluationOrder.tla) | 同一評価段階の依存順、優先度、同順位のID順、実行直前・実行中の解除を検査。 | TLCの期待する呼出列を、本番の `ObserveStage`・`EmitEvaluation` に照合。先頭のコールバックが例外を投げる場合も後続を確認。 |
| [Playback](../Formal/Playback.tla) | 指定区間・現在位置・先頭・ブックマークからの再生。終端を含む区間、初回と反復の開始位置、1フレームのループ、音声再開に使う周回番号を検査。 | 空欄・有効値・不正値を本番の `PlaybackRange.TryTransport` に渡して再生方式と受付結果を比較。時計はTLCで1フレームずつ進め、同じ経過時間を `PlaybackRange.At` に渡す。 |
| [TimelineData](../Formal/TimelineData.tla) | リップル挿入の行き先と上限超過時の無変更、選択キーごとの移動先、キーの圧縮・衝突・選択外への上書き・Undo、物理焼き込みの境界と予算、音声開始前後のサンプル、背景動画のフレーム丸めと末尾の制限、画像・動画サイズとfpsの境界。編集画面・出力プレビュー・動画の背景選択とグリッド、プレビュー寸法、貼り付け後の件数とベース・ソース内の範囲を検査する。貼り付けでは同じ書き込み先の重複、変更なし、貼付先不明の行も扱う。 | `KeyRetiming`、`PhysicsBakeRange`、`AudioPlacement`、`BackdropPlacement`、`OutputPreset`、`MovieOutputView`、`PasteFeedback` を直接呼び出し、値・表示・拒否結果を比較。 |
| [PackageAssembly](../Formal/PackageAssembly.tla) | 2つのGUIDのパス・素材・メタデータが届く全順序と各途中位置。メタデータだけのフォルダーも保持し、重複パスや不完全な組を棄却する。 | 各ケースからメモリ上にunitypackageを作成し、本番の `UnityPackageReader.Read` の結果、順序、素材とGUIDの対応を比較。 |
| [EffectImport](../Formal/EffectImport.tla) | 直接指定とパッケージ内の参照、保存済みの画像を区別する。保存時に絶対パスと依存ファイル一覧を除き、再読込後に外部ファイルを監視しない。Effekseer は初回の描画要求後に素材を追加できない。 | 画像の相対パスを `BoundedFile.ResolveRelative` と照合する。監視と保存は `EffectPlugin.Reload`、`EffectSettings.Encode`、素材の登録は `ava_efk_resource` と `ava_efk_queue` に対応する。 |
| [ShaderCompile](../Formal/ShaderCompile.tla) | キャッシュのキー、サイズ、ハッシュが不正なら再コンパイルする。公開前に中断を検出した場合やソース公開に失敗した場合は結果を返さない。ソースの公開後はキャッシュへの書き込みが失敗しても結果を返す。 | `PackageShaderCompiler.BuildCollected`、`ReadCache`、`ShaderVariantSources.Publish`。実際のコンパイルと描画は `vpm-install` で検査する。 |
| [VpmInstall](../Formal/VpmInstall.tla) | 公式索引の指定条件に合う最新版を選ぶ。別の版への切り替えは確認後に行い、キャッシュも同じ版に限定する。配布物を検証し、Player で元の材質と手動指定の両方が参照するシェーダーの GUID を更新候補から解決できる場合に公開する。中止や失敗時は前の版を保つ。 | `python Tools/verify_local.py packages vpm-install`。公式インストーラーの実物を使うには `AVA_VPM_INSTALLER` にそのファイルのパスを指定する。 |
| [MaterialVariants](../Formal/MaterialVariants.tla) | 半透明表示中も元のシェーダーの版を保存し、同じ版のソースで作品を開く。パック数が同じでも内容の違いを未保存の変更として扱う。新規作品では、同じ GUID のシェーダーを含む複数のパッケージを導入した順に適用し、最後に選んだ版を使う。材質ごとの有効キーワードに対応する GPU プログラムを選び、更新候補のコンパイルに失敗した場合は使用中の材質とプログラムを保持する。 | `python Tools/verify_local.py vpm-install file-io` |
| [ShaderMaterials](../Formal/ShaderMaterials.tla) | VRM の導入について、同意、同梱パックと配布元ファイルの検査、材質への適用、選択の復元、同意記録の保存という順序を検査する。途中で失敗しても新しい同意記録を残さない。手動指定では導入済みのシェーダーだけを対象に、選んだ材質だけが変わる。 | `PrepareVerifiedPack` で検査したバイト列を使い、`ReapplyPackageShaders` が完了してから `WriteConsent` に同じバイト列の SHA-256 を渡す。Player で重複パック、無関係なパック、壊れたパックを追加して既存の材質を確認する。 |
| [ShaderManifest](../Formal/ShaderManifest.tla) | 対応する描画環境、登録数の境界（0・1・2・64・65）、GUID・名前・パスの組み合わせを検査する。GUID とパスは大文字小文字を区別せず、シェーダー名は区別する。 | 570通りの期待値を、ビルダーと Player が使う `ShaderLibrary.ValidateManifest` に照合する。 |
| [ShaderRestore](../Formal/ShaderRestore.tla) | 同意記録8通り、配布メタデータ7通り、配布元ファイル2個とパック本体の破損の有無を組み合わせる。すべてが一致した場合だけ復元する。 | `--player` では TLC の448通りを `ReadConsentedPack` の通常読込と先読みの両方に渡す。復元したバイト列と SHA-256 も照合する。 |
| [ProjectChooser](../Formal/ProjectChooser.tla) | 変更確認の前後で、最初の要求・確認ボタン・別要求に渡したパスを区別する。新規作品の保存先と次に開く作品の順序、キャンセル、保存失敗、パス不足を検査。 | `BeforeReplace`、`McpCall`、`AutomationChooser`。Windows Player の MCP 検査で未変更作品を開く操作と、変更確認からのキャンセル・破棄後の読込を確認。 |
| [VideoPose](../Formal/VideoPose.tla) | 動画の表示区間に含まれる編集フレームだけを順に生成する。人物を検出できなかった場合や上限超過、中断、編集対象の変更では、キーを登録しない。 | `PoseVideoReader` の時刻変換と `ImportVideoPoseAsync` の一括適用。Windows Player の `video-pose` で固定・可変 FPS、キャンセル、対象変更、Undo・Redo、作品再読込を検査する。 |
| [VrmConstraints](../Formal/VrmConstraints.tla) | モデルと制約の種類ごとに適用の切替を扱う。モデルの追加・削除による物理バッファの再構築、保存と再読込、読込失敗からの復元を検査する。 | `SetIgnoreVrmNodeConstraints` と `SetIgnoreSpringBoneLimits` が対象。Player では制約を個別に切り替え、プレビューの角度、異なる設定の保存と再読込を確認する。 |

[AvatarDependencies](../Formal/AvatarDependencies.tla) は、追加パッケージからモデルごとに参照のあるマテリアルとそのテクスチャだけを取り込む契約を検査します。別モデルの素材、単独のテクスチャ、同じパッケージの再追加、案内を閉じる操作、作品の保存と再読込も探索します。シェーダーを後から導入したときも、同梱の画像と GUID が一致する参照を解決して不足表示を更新します。Windows 版の `vpm-install` で導入前後の不足表示と描画を、`file-io` で素材の追加前後の表示と保存結果を照合します。

[VmcCapture](../Formal/VmcCapture.tla) は、受信待ち、録画、停止、挿入・上書き・新規レイヤー・空き区間への配置と取消を扱います。作品やモデルの変更、空の録画、受信失敗、配置範囲と後続のブックマークの上限、表情だけの録画を組み合わせ、配置をやり直せる場合と録画を破棄する場合、Undo・Redo の単位を検査します。Windows 版では `python Tools/verify_local.py --build vmc-capture` でループバックと利用可能な LAN インターフェースに UDP を送り、作品を開き直してキーを照合します。

[FootPlant](../Formal/FootPlant.tla) は、左右の足の接地、選択区間外の保存、計算中の作品変更と取消、補正の一括確定および Undo・Redo を扱います。接地の開始・継続を分ける高さと速度の境界は本体の判定と照合します。`python Tools/verify_local.py --build foot-ik` は、手打ちとVMC録画について、Windows版で接地位置、遊脚、区間外の姿勢、保存・再読込を検査します。

[MotionSuggestion](../Formal/MotionSuggestion.tla) は、推論の初期化・失敗、試写からの再生成、取消、編集対象の変更、ウィンドウ終了を扱います。試写中は作品と履歴を保ちます。身体の空き区間では、現在位置を中心に最大240フレームを選び、両端のキーを越えないように初期範囲を調整します。Windows 版では `python Tools/verify_local.py --build motion-suggestion motion-materials` で実モデルによる生成と配置を検査します。

[MotionSuggestionInput](../Formal/MotionSuggestionInput.tla) は、入力の超過、計測失敗、計測中の入力確定や画面の開き直しを扱います。日本語の100文字、その他の100トークン、モデル全体の128トークンの境界を `MotionSuggestionPromptUsage` と照合します。最新の入力が制限内だと確認できた場合に、モーション案の作成を受け付けます。

[MotionCleanup](../Formal/MotionCleanup.tla) は、左右の腕・脚と体幹の任意の組み合わせについて、古い計算の完了、取消、プレビューの切替、一括確定、Undo・Redo を検査します。[MotionAccentSpan](../Formal/MotionAccentSpan.tla) は、脚のマーカーと補間に使うフレームが同じ連続した補正可能区間に収まり、保護区間をまたがないことを検査します。Windows 版の `motion-cleanup` では、補正前後の姿勢を比較し、遊脚と体幹の止め、片足ターンの軸足と踏み替え、保存後の再現を調べます。

## 探索の範囲

ファイル入出力は Player の `file-io` で検査します。Windows が実際に置換を拒むように保存先を開き、失敗前後のファイルをバイト単位で比較します。シェーダーの復元条件は検査用フォルダーに作った小さなファイルで調べ、描画時の材質と作品への埋め込みはビルドに同梱した実パックで確認します。TLC のモデル読込上限は2体、製品の上限は255体です。候補の解放はモデル上の所有状態として扱います。

`ProjectArchive` の照合では、内蔵モーションの前後に別のリソースを置いて読み込みます。C# 検査では、ヘッダーやチャンクが内蔵モーションの末尾を越える場合の拒否と、隣のリソースを正しく読み出せることを確認します。保存側は JSON と BIN のパディング、空の BIN、容量上限とその前後で UniGLTF の出力と照合します。`PackageAssembly` の照合では、保存済みの prefab GUID、プレハブを指定しないモデル、FBX を参照しない prefab を検査します。

シェーダーを復元するときは、配布元ファイルごと、パックごとに破損を検査します。描画パスの比較には後述の `ShaderProfilesHarness` を使います。

- 再生は0～3フレームの全開始位置・終端・ブックマーク集合と9回の時計更新を探索します。時間伸縮は同じ4フレームの全キー集合・選択集合を、各基準位置と倍率0.5・1・2で検査します。実際の上限60万や整数型の端は既存の `PlaybackHarness` と `TimelineRetimingHarness` で検査できます。
- 編集履歴はベース1本とクリップ2本、0～2フレーム、履歴3操作を扱います。ワークスペース編集は2フレーム・2チャネル・2登録先を扱い、基準と異なるキー値が1か所の範囲を探索します。非同期編集は待ち要求1件と対象トラック2本で、世代・改訂が取得時と同じかを保持します。評価フックは3個です。パッケージは最大6部品、シェーダーは2種・モデルは2体です。
- 作品・ファイルの内容は異なる2つの値とファイルの有無に抽象化します。I/Oの一時ファイルの公開は1遷移です。進行性は実行可能な処理がいずれ進み、復元と解放の処理自体は完了するという仮定に基づきます。プロセス強制終了や復元処理そのものの失敗は範囲外です。
- モデルで扱うのは操作順と観測可能な状態です。GPUの画素、ソルバーの浮動小数点精度、コーデックの出力、OSのファイルシステムはPlayerや既存の専用テストで確認します。各モデルとUnity実装全体の等価性は証明していません。

## 高速化した処理の同値性と時間を確認する

VRM のデスクトップ読込は、テクスチャを含む VRM 0.x と 1.0 の実ファイルを指定して検査できます。未保存のブックマークを持つ作品への追加、保存、再読込を WPF ホストで実行します。

~~~powershell
uv run --script Tests/test_ava_mcp.py Builds/Windows/AvaAvaDance.exe <VRM-0.xのパス> <VRM-1.0のパス>
~~~

材質の解析と Windows の描画処理には、出力が変わらないことを確認する検査があります。材質検査は .NET 8、描画検査は Windows と .NET 10 を使います。

~~~powershell
dotnet run --project Tests/MaterialHarness --configuration Release -- --benchmark
dotnet run --project Tests/ShaderProfilesHarness --configuration Release -- Builds/OfficialShaderPackages/vrm/shaders.avadshader Tests/GrabFixture.avadshader
dotnet run --project Tests/DesktopRenderingHarness --configuration Release
$env:DOTNET_EnableHWIntrinsic = '0'
dotnet run --project Tests/DesktopRenderingHarness --configuration Release
Remove-Item Env:DOTNET_EnableHWIntrinsic
~~~

材質検査では、同じ GUID を持つ別の素材、色空間の既定値、材質適用の境界を越えて設定が混ざらないことを確認します。描画検査では、画素変換の端数と非整列バッファ、図形の変更・削除・順序変更・作品切替を扱い、WPF の描画画素を比較します。

シェーダーの検査では、同じバンドルを変更前後の手順で解析し、描画パスの全データと壊れたバンドルでの警告を比較します。型の解析結果は、1回の読み込み内の同じシリアライズファイル・型番号だけで再利用します。永続キャッシュやファイルの検証条件は変更しません。

Player の既存の `-avaMenuSmoke` では、`AVA_MOTION_PERFORMANCE PASS` が補間と自動補間登録の同値性を確認します。補間は実際の Unity の数値計算でビット単位に比較します。CoreCLR と Unity の Mono では中間値の丸めが異なる場合があるため、.NET の単体検査だけで代替しません。

起動時間は、配布用ビルドで WPF ウィンドウが現れる時点と、画面の状態を取得してレイアウトを確認できる時点を測ります。設定は一時領域に分離します。

~~~powershell
python Tools/verify_local.py startup --desktop Builds/Windows/AvaAvaDance.exe
~~~

各回の時間、中央値、初期化の内訳は端末に表示します。計測中はビルドや別の性能検査を並行実行せず、同じ条件で比較してください。初回起動と繰り返し起動では OS のファイルキャッシュなどの条件が異なります。

## 反例を調べる

検証の仕組みを変えたときは `python -B -m unittest Tests.test_verify_formal` で、関連モデルの選択と、読込確定の遷移を消した場合や C# に誤った期待値を渡した場合に失敗することを確認します。

TLC が違反を見つけると、エラーと反例の抜粋を表示します。操作順の全体が必要な場合は、失敗したモデル名に `--verbose` を付けて再実行します。最後に成立しなかった条件を確認し、初めて想定と違った遷移を実装と突き合わせます。たとえば `Workspace` の `IdleSnapshot` は、受付可能な要求について、取得時の値と現在値が一致するかを検査します。

C# との不一致では、例外に出た `TLC observation` が再現入力と期待値です。Player と WPF の失敗も端末で確認できます。検査中に使う入力、ログ、画像は一時領域に置き、終了時に削除します。失敗時はコマンドの終了コードが非ゼロになります。

## 機能を増やすとき

共有する状態を決め、開始・成功・中断・失敗時にどの値を変更できるかを既存モデルに足します。別機能の処理が割り込める箇所は個別の遷移に分けます。たとえば長時間処理の結果をキーに書く機能なら、開始後にUndo、作品切替、対象トラックの変更を挟み、古い結果が書かれない条件を検査します。

独立した契約を追加する場合は `Formal/<名前>.tla` と同名の `.cfg` を配置し、必須モデル一覧 `MODELS` と上の対応表に加えます。純粋な計算や公開APIにはTLCの観測値を出す不変条件と `Tests/FormalHarness` の照合を追加します。Unityの状態が必要な操作にはPlayerの統合シナリオを対応させます。仕様を変えたときは、重要なガードを作業用コピーで外して反例が出ることも確認できます。

TLC 1.7.4 の配布JARと内包ライセンスは `Tools/TLA` にあります。出所とリリースのチェックサムは公式配布ページで確認できます。 [TLA+ Tools 1.7.4](https://github.com/tlaplus/tlaplus/releases/tag/v1.7.4)
