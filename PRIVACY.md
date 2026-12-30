# AvaAvaDance プライバシーポリシー / Privacy Policy

更新日 / Last updated 2026-12-30

## 日本語

このポリシーは、matsuvr（Microsoft Store での発行元名は「松xR」）が提供する Windows 版 AvaAvaDance に適用されます。アカウント登録は不要です。開発者は、アプリを通じて作品や入力文、利用履歴を収集しません。

### PC 上での処理と保存

モデル、画像、動画、音声、モーションは、編集や書き出しのためにお使いの PC で処理します。人物動画からの姿勢推定、入力文からのモーション提案、AI 中割りも PC 上で実行します。これらの処理のために素材や入力文を外部の AI サービスへ送信することはありません。

作品と書き出したファイルは、指定した保存先で確認・削除できます。作品ファイルには素材やファイルパスが含まれることがあります。共有前に内容を確認してください。

アプリは設定やキャッシュを再利用し、動作の記録をローカルのログに残します。不要なファイルはアプリを終了してから削除できます。

- `%USERPROFILE%\AppData\LocalLow\matsuvr\AvaAvaDance` に、ダウンロードしたモデル、シェーダー、拡張機能の設定、ログを保存します。
- `%USERPROFILE%\.avaavadance` に、ウィンドウの配置と一時的な MCP 接続情報を保存します。旧版が保存した `%LOCALAPPDATA%\AvaAvaDance` の情報も読み取ります。
- 画面設定や前回開いたフォルダーなどは Windows のユーザー別設定に保存します。「プリファレンス」で「前回のフォルダーを記憶する」をオフにできます。

### 通信と外部連携

- **ダウンロード**　AI 中割りやシェーダーの導入に必要なファイルを、GitHub、lilToon の公式リポジトリとその指定配布先、Unity から必要に応じて HTTPS で取得します。配布先には IP アドレスや要求したファイル名などが伝わります。
- **外部サイト**　不足している素材の Google 検索を選ぶと、ブラウザーからその名前または識別子（GUID）を Google に送ります。配布ページや検索先での情報の扱いは各サービスのポリシーに従います。
- **MCP**　既定で同じ PC 上のクライアントからの接続を許可します。クライアントはアプリを操作し、作品の情報、素材名、ファイルパス、画面画像などを取得できます。外部サービスへの転送はクライアントの設定やポリシーによります。「プリファレンス」→「外部連携」で「MCP 接続を許可する」をオフにして保存すると、接続が停止します。
- **VMC**　録画中は同じ PC または同じ LAN の送信元から動きや表情を UDP で受信します。録画を停止すると受信も止まります。

### お問い合わせ

プライバシーに関するご質問は [GitHub Issues](https://github.com/matsuvr/AvaAvaDance/issues) へお寄せください。投稿は公開されます。個人情報や非公開の作品、ログ、接続情報は投稿しないでください。

## English

This policy applies to AvaAvaDance for Windows, published by matsuvr under the name 松xR on the Microsoft Store. No account is required. The developer does not collect your projects, prompts or usage history through the app.

### Processing and storage on your PC

AvaAvaDance processes models, images, video, audio and motion data on your PC for editing and export. Pose estimation from video, motion suggestions from text and AI inbetweening also run locally. The app does not send your material or prompts to external AI services for these features.

You can review and delete projects and exports where you saved them. Project files may include source material and file paths. Check their contents before sharing.

The app keeps settings and caches for reuse and writes local diagnostic logs. Close the app before deleting files you no longer need.

- `%USERPROFILE%\AppData\LocalLow\matsuvr\AvaAvaDance` stores downloaded models, shaders, extension settings and logs.
- `%USERPROFILE%\.avaavadance` stores window positions and temporary MCP connection details. The app also reads these files from `%LOCALAPPDATA%\AvaAvaDance` for compatibility with earlier versions.
- The app saves display preferences and recently used folders in your Windows user settings. You can turn off folder history in Preferences.

### Network connections and integrations

- **Downloads.** For AI inbetweening and shader installation, the app downloads files as needed over HTTPS from GitHub, the official lilToon repository and its designated hosts, and Unity. Those hosts receive your IP address and the requested file name.
- **External sites.** If you choose Google Search for a missing dependency, your browser sends its name or identifier (GUID) to Google. Each service’s privacy policy applies when you visit a download or search page.
- **MCP.** Connections from clients on the same PC are enabled by default. Clients can control the app and retrieve project details, asset names, file paths and screenshots. Whether a client forwards data to external services depends on its settings and policies. To stop connections, disable MCP in Preferences and save.
- **VMC.** During recording, the app receives motion and facial expression data over UDP from the same PC or local network. Stopping the recording stops reception.

### Contact

For privacy questions, use [GitHub Issues](https://github.com/matsuvr/AvaAvaDance/issues). Posts are public. Please keep personal information, private projects, logs and connection details out of your posts.
