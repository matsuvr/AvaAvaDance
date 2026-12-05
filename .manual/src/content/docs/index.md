---
title: AvaAvaDance の使い方
description: アバターの読み込みから振り付け、表情、照明、物理、動画出力まで。画面のメニュー名と制作手順から引ける操作マニュアル。
---

AvaAvaDance では、3D アバターのポーズをフレームごとに登録し、表情、音声、照明を合わせて動画にできます。初めて使う方は、このページでモデルを開き、[腕を動かして再生する](/AvaAvaDance/animation/)、[作品を保存して動画にする](/AvaAvaDance/output/) の順に進んでください。画面写真を選ぶと、元の大きさで細部を確認できます。

## メニューから探す

Windows 版の日本語表示に合わせて、上端のメニュー名を並べました。「表示 → 背景」は「表示」を開き、その中の「背景」を開くという意味です。各ページの表で個々の項目の使い方を、表の後で実際の制作手順を読めます。

| メニュー | 調べたい操作 |
| --- | --- |
| [ファイル・作成](/AvaAvaDance/files/) | 作品の保存と再開、モデル・小物・音声・モーションの読み込み、ポーズやリグの書き出し |
| [編集・選択](/AvaAvaDance/editing/) | キーの選択、コピー、反転貼り付け、時間の伸縮、列操作、メモ付きブックマーク |
| [修正](/AvaAvaDance/rigging/) | 手指の握り、外部親、モデルの配置、体格に合わせた動きの補正 |
| [表示](/AvaAvaDance/display/) | 視点、モデルの輪郭や影、カメラと照明、背景画像・動画、スクリーンへの投影 |
| [アニメーション](/AvaAvaDance/performance/) | 再生、キーの登録、補間、表情、歌詞データからの口パク、まばたき |
| [物理演算](/AvaAvaDance/physics/) | 足の IK、髪や衣装の揺れ、重力、床との衝突、物理結果の焼き込み |
| [プラグイン・Effekseer](/AvaAvaDance/plugins/) | 歌詞の表示、ボーンの分類、材質へのエフェクト割当、粒子の再生 |
| [ウィンドウ・ヘルプ](/AvaAvaDance/windows/) | 数値や表情のパネル、独立窓、レイアウト、操作キー、言語、バージョン情報 |

メニュー以外の操作は [編集画面とシェルフ](/AvaAvaDance/workspace/)、[レイヤーとクリップ](/AvaAvaDance/layers/)、[ショートカット早見表](/AvaAvaDance/keys/) にまとめました。人物動画、VMC 録画、足 IK、AI 中割りは [モーションの録画・生成・補正](/AvaAvaDance/capture/) を参照してください。外部のツールから作品を操作する方法は [外部ツールとの連携](/AvaAvaDance/integration/) を参照してください。

## Windows 版を起動する

このマニュアルは Windows 版 0.1.0 に対応しています。Windows 10 以降の x64 PC に [GitHub Releases](https://github.com/matsuvr/AvaAvaDance/releases/tag/v0.1.0) から `AvaAvaDance-0.1.0-Windows-x64-Setup.exe` をダウンロードして実行します。インストール後、スタートメニューから「AvaAvaDance」を開きます。

起動中はアプリのアイコンと「起動中…」が表示され、その下に Unity Player の標準スプラッシュが現れます。編集の準備が整うと自動で画面が切り替わります。

[![起動画面。AvaAvaDance のアイコンの下に「起動中…」、画面下部に Made with Unity のロゴがある](/AvaAvaDance/screens/startup.webp)](/AvaAvaDance/screens/startup.webp)

編集画面では、上部の「General」からモデルを読み込み、中央のビューポートで姿勢を確かめます。下段の「Dope Sheet」は、どのフレームにポーズが登録されているかを示します。

[![編集画面の「General」シェルフ、3D ビューポート、下段の Dope Sheet](/AvaAvaDance/screens/workspace.webp)](/AvaAvaDance/screens/workspace.webp)

## アバターを表示する

1. 上部の「General」で「モデルをインポート」を押します。「作成」→「モデルをインポート…」からも同じファイル選択画面を開けます。
2. 「モデルを選択」で **.vrm** または **.unitypackage** を選び、「開く」を押します。VRM はそのまま読み込まれます。Unity パッケージでは一覧からモデルを選び、素材の利用条件を確認して「このアプリで利用できるアバターです」にチェックを入れ、「読み込む」を押します。
3. ビューポートでボーンをクリックし、「数値」タブを開きます。「Channel Box」の見出しの下に、選んだボーンの名前と移動・回転の値が表示されます。姿勢を近くで見るには、ビューポートで **F** を押します。

[![腕を水平に広げたアバター。左上腕の LeftArm を選択し、Channel Box に移動と回転の値を表示している](/AvaAvaDance/screens/model.webp)](/AvaAvaDance/screens/model.webp)

画面写真のモデルはニコニ立体ちゃん（Alicia Solid、© DWANGO Co., Ltd.）です。[モデル配布元・利用条件](https://3d.nicovideo.jp/alicia/rule.html)

## シェーダーやテクスチャを追加する

lilToon や MToon を使うモデルでは、上部の「シェーダー追加」から必要なシェーダーを選びます。利用条件を確認し、「同意してダウンロード・適用」を押すと、読み込み済みのモデルにも対応するシェーダーが適用されます。

素材が足りないと、上部のボタンが「素材追加（…不足）」に変わります。「不足の詳細」で使用箇所を確認し、必要な素材が手元にあれば「取得済みのパッケージを追加…」から **.unitypackage** または **.avadshader** を選びます。案内を閉じた後は「素材追加（…不足）」→「不足しているシェーダー・素材を確認…」で詳細に戻れます。

ほかのシェーダーは「シェーダー追加」→「シェーダー・素材のパッケージを追加…」で指定します。Windows 版で独自の ShaderLab シェーダーを含む .unitypackage を変換するには、同じ PC に Unity 2022.3.22f1 が必要です。変換済みの .avadshader と、メニューから導入する公式 lilToon・VRM 用パックは Unity Editor の追加インストールなしで使えます。「不足の詳細」には必要な素材名や GUID と、その素材を使うモデル・材質が表示されます。

次は [ポーズを付けて再生する](/AvaAvaDance/animation/) に進みます。

## 起動画面の商標について

AvaAvaDance は Unity Technologies またはその関連会社のスポンサー提供を受けておらず、提携関係もありません。Unity および Made with Unity ロゴは、米国その他の国における Unity Technologies またはその関連会社の商標または登録商標です。アプリでは「ヘルプ」→「バージョン情報」→「Unity の商標・著作権情報」から権利表記を確認できます。
