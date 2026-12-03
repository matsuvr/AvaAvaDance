# MCPでモーションを作る

CodexやClaude Codeに動きを日本語で依頼すると、姿勢や手足の軌道をAvaAvaDanceのタイムラインへ登録できます。生成したキーは、画面で選択・修正し、既存の作品ファイルに保存できます。

## 接続する

[MCP の接続手順](mcp.md#接続)に従い、`AvaAvaDance.exe --mcp` を登録します。

Windows版でモデルを開き、再生を停止します。エージェントは `ava_state(section="scene")` からモデルIDを取得します。複数のアプリが起動している場合は `ava_instances` で一覧を出し、`ava_connect(pid=…)` で対象を指定します。

## コンパイルから適用まで

1. `ava_motion_context` にモデルID、編集区間、確認したい部位とフレームを渡します。 `roles` で部位とトラックIDを対応させ、`measurements` と `samples` で現在の姿勢と体格を確認します。キーを続けて読む場合は `keyOffset` に `nextOffset` を指定します。
2. `ava_motion_compile` に `contextId` とモーション指定を渡します。手足の目標を指定するときは、腕なら上腕・前腕・手、脚なら大腿・下腿・足を `writeMask` に含めます。`write_mask` エラーの `details` で不足しているトラックを確認できます。
3. `ava_motion_preview` に `draftId` と確認するフレームを渡します。`view` に `front` または `side` を指定すると、モデル全体を収めて描画します。個別のPNGとフレーム番号付きのコンタクトシートが返ります。数値だけを取得する場合は `images=false` を指定します。
4. `unsatisfied` のフレーム、目標、到達位置を見て指定を調整し、再度コンパイルします。
5. 採用する `draftId` を `ava_motion_apply` に渡します。一度のUndoで戻せます。接続が切れた場合は、同じIDで適用を再送すると最初の結果が返ります。 `stale_context` または `stale_document` が返った場合は、状態を取り直してコンパイルします。
6. `draftId` を省き、モデルIDとフレームを `ava_motion_preview` に渡して適用後の姿勢を確認します。

コンテキストと適用前のドラフトはアプリ内のメモリに保持します。コンテキストは直近8件、未適用のドラフトは直近8件です。適用結果の再送は、同じアプリの実行中に使えます。

## モーション指定

`ava_motion_compile` が公開するJSONスキーマが型と既定値を定義します。 `schemaVersion` は `1`、`editTarget` は `base` です。

| 指定 | 意味 |
| --- | --- |
| `startFrame` | タイムライン上の絶対フレーム。コンテキストとプレビューのフレーム指定にも絶対フレームを使います。 |
| `durationFrames` | 開始から終了までのフレーム差。開始120、長さ90なら絶対120～210を両端込みで評価します。秒から換算する場合はコンテキストの `fps` を使います。 |
| `placement` | `replace` は両端と区間外の既存の動きを保ちます。 `append` は `lastFrame` の姿勢から始まり、生成した終端姿勢を保持します。 |
| `writeMask` | 編集する部位のroleまたはトラックID。既存IKの切り替えが必要な場合は、同じUndo操作にモデルの表示・IKトラックの補助キーが加わります。 |
| `anchors` | 既存姿勢を通る相対フレーム。置換は両端、追加は開始を自動で保持します。保持姿勢から前後の指定へ区間内で補間します。 |
| `poseKeys` | 関節の位置・回転の要点。キーの `frame` は相対フレームです。成分ごとに要点を補間し、指定のない成分は既存値を使います。 |
| `rootPath` | モデル全体の位置と向き。位置はワールドまたは開始時モデル空間の点です。 `yawDegrees` は開始時の向きからの連続角で、360度を超える指定もできます。 |
| `effectors` | 手足の軌道、向き、肘・膝を曲げる方向を表す `pole`、重み。 `pole` は軌道と同じ空間の点です。 |
| `contacts` | 足をワールド空間に固定する相対区間。 `position` を省くと、その区間の最初に評価した足の位置を使います。 `blendIn` と `blendOut` は固定へ移るフレーム数です。 `alignFloor` で固定点の高さを床に合わせます。 |
| `interpolation` | `linear`、`easeIn`、`easeOut`、`easeInOut`、`hold`。キーごとの指定は、そのキーへ到着する区間に使います。 `linear` で中間点を通過し、同じ姿勢のキーを並べて停止区間を作れます。 |
| `reduction` | キー削減の有無、距離と角度の許容差。既定は2 mmと0.5度です。半フレーム刻みで手足やルートを再評価し、削減前との差が許容差を超える場合は密なキーを使います。 |

外部APIの位置はメートルです。 `world` はUnityのワールド空間、`modelStart` は開始フレームのモデル原点と向き、`modelFrame` は各フレームの移動と向きに追従する空間です。モデル空間のXYZは右・上・前です。座標軸は `modelSpace` または `measurements.model` で取得できます。モデル空間から位置を求めるときは、メートルで指定した距離をそのモデルの軸に沿って移します。

Quaternionは `[x,y,z,w]` の順です。骨の `localDelta` は編集基準姿勢からの差分です。位置は親の軸に沿う距離、回転は骨のローカル軸での回転です。 `anatomicalDelta` はモデルの右・上・前を基準にした回転差分で、モデルごとの編集軸に変換されます。ワールドとモデル空間を選んだときは、その空間での位置・向きを指定します。

まずルートと関節の姿勢を計算し、次に手足の目標、足の固定を反映します。アンカーでは既存姿勢を優先します。足の固定点には、取得できればつま先の関節から推定した足底点を使い、取得できなければ足首を使います。床の位置は `floor` で取得できます。床面まで下ろす動作が必要な場合は、高さを調整した固定点を指定します。

数値と画像の評価モードは `kinematicAfterIKExternalParentsVrmConstraints` です。このモードでは、レイヤー合成、FK、IK、外部親、VRMノード制約を反映します。物理シミュレーションや時間履歴を持つ拡張の描画は通常再生で確認できます。制約適用後の到達誤差は `residuals`、許容範囲を超えた箇所は `unsatisfied`、編集端で既存姿勢との差は `boundaries` で確認できます。

## 動作例

[例のPythonコード](../Tools/mcp_motion_examples.py)は、コンテキストの体格とトラックIDから入力を組み立てます。以下の各例は、実際にMCPを呼び出す [Windows統合検査](../Tests/check_motion_mcp.py) でも使います。

| 動作 | エージェントに渡す依頼の例 |
| --- | --- |
| 右手の挨拶 | 「120フレームから5秒くらいで右手を上げ、3回振って下ろして。左腕と表情は維持して。正面の画像で確認してから適用して」 |
| お辞儀 | 「両足を固定し、上体を前へ傾けて一拍置いて戻して。横からの画像と足のずれを確認して」 |
| 二歩の前進 | 「今の動きの末尾から右足、左足の順に二歩進んで。最後は進んだ位置に立たせて」 |
| 既存ポーズを通る動き | 「開始、中央、終了の既存ポーズを通るようにして。その間だけ右腕の動きを追加して」 |
| 体格・配置の異なるモデル | 「向きと大きさが違うモデルにも同じ意味の挨拶を付けて。各モデルの肩と腕の長さから手の軌道を決めて」 |

例の手順では、`ava_motion_context` の `bones` に `rightShoulder` と `rightHand` を含め、開始フレームを `frames` の先頭に指定します。新規作品で置換を試す場合は、先に区間の終わりまでタイムラインにキーを配置します。

```python
from mcp_motion_examples import wave

context = await call("ava_motion_context", owner=owner, startFrame=120, endFrame=270,
                     frames=[120], bones=["rightShoulder", "rightHand"])
draft = await call("ava_motion_compile", contextId=context["contextId"], motion=wave(context, 120, 150))
await call("ava_motion_preview", draftId=draft["draftId"], frames=[120, 153, 180, 207, 270], view="front")
await call("ava_motion_apply", draftId=draft["draftId"])
```

ここでの `call` はMCPクライアントのツール呼び出しです。上の例ではプロジェクトの30 fpsを想定しています。他のfpsでは `context["fps"]` から長さを求めます。

```powershell
python Tools/verify_local.py --build motion-mcp
```
