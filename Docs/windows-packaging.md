# Windows 版の MSIX 配布

[Windows SDK](https://developer.microsoft.com/windows/downloads/windows-sdk/) の MakeAppx と SignTool を用意します。[公式シェーダーパックの準備](shader-packs.md#アプリ同梱用の公式パックを作成する)を済ませ、Unity の `AvaAvaDance.Editor.BuildApp.Windows` でリリースビルドを作成します。

コード署名証明書を現在のユーザーの個人ストア（`Cert:\CurrentUser\My`）に登録します。リポジトリのルートで次のコマンドを実行します。`--publisher` には証明書の Subject、`--sign-thumbprint` には拇印を指定します。配布先の Windows が信頼する証明書を使います。 [Microsoft の MSIX 署名ガイド](https://learn.microsoft.com/windows/msix/package/sign-app-package-using-signtool)

```powershell
python Tools/build_windows_installer.py --publisher '<証明書の Subject>' --sign-thumbprint '<証明書の拇印>'
```

`Builds/Release` に `AvaAvaDance-<バージョン>-Windows-x64.msix` が生成され、コンソールに SHA-256 が表示されます。署名を指定せずに実行すると、署名工程に渡せる `-Unsigned.msix` が生成されます。`--publisher` の既定値は `CN=matsuvr` です。バージョンの既定値は Unity の `bundleVersion` です。

Windows のビルド出力が既定と異なる場合は `--app-dir`、Windows SDK の x64 ツールの場所が既定と異なる場合は `--sdk-bin` を指定します。署名にタイムスタンプを付ける場合は RFC 3161 サーバーを `--timestamp-url` で指定します。

公式の修正済み `UnityPlayer.dll` を SHA-256 で照合し、配布物に同梱します。ビルド出力に未修正の DLL がある場合は、そのビルドに対応する修正版を Unity から取得します。 [Unity の修正ガイド](https://unity.com/security/sept-2025-01/remediation)

更新用の MSIX は同じ発行元で署名し、バージョンを上げます。[配布前の受入](verification.md#配布前の受入)でインストール、スタートメニューからの起動、更新、アンインストールを確認します。アンインストール後も作品と AppData の設定を利用できます。
