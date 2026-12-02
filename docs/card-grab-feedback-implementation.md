# CoPlace 共同分類カードの把持表示

## 既存の把持情報と表示条件

共同分類カードの `CardTierDetector` は XR Interaction Toolkit の `XRGrabInteractable` の選択イベントを使う。最終同意用の `FinalAgreementManager.PublishHeldCards` は、共同ボードで選択中のカード ID 一覧、または解放済みを表す `none` を、既存の NetSync Client Variable `finalBoardHeld` に送っている。送信側の ClientNo が得られるため、表示専用に再利用した。

自分については毎フレーム `XRGrabInteractable.isSelected` を読み、Room からの応答を待たずに表示する。相手については現セッションで受信した `finalBoardHeld` を Session ID 付きの値としてデコードし、現在の接続一覧と Participant Role を照合する。Epoch の切り替えは既存の Session Reset に従い、表示用の保持データを破棄する。送信する変数や通信形式、Ready の判定に使う値は従来のまま。

| 状態 | 枠線 | ラベル |
|---|---|---|
| 解放済み | なし | なし |
| 自分が把持 | 青 `#65A9ED` | 自分が操作中 |
| 相手が把持 | オレンジ `#F4B966` | 相手が操作中 |
| 自分と相手が同じカードを把持 | 紫 `#C2A4EA` | 2人が操作中 |

紫は自端末の選択と相手からの有効な報告が同時にある場合に使う。本実験の2人構成で、双方が同じカードを操作していると各端末が認識した状態を表す。排他的な所有権や、最終配置の成立を示すものではない。ネットワーク遅延や更新の集約により、相手の表示には遅延や欠落があり得る。

実験開始後の通常方式と、同時公開後に共同分類が有効になった提案方式に同じ表示を適用する。対象は `NormalPlacementSync.CardIds` の共同ボードカードのみ。Lobby、独立回答、独立回答の参照カード、確定後のカード、実験者 PC は対象外。

## 解除・再接続と表示の独立性

自分が離したときは次の表示更新で自分の枠を解除する。相手の解放は `none`、または対象カードを含まない最新一覧で反映する。無効な Drop や取消でも既存の選択解除に追従する。切断通知を受けた相手の報告は破棄し、同じ ClientNo が再接続した場合は解放報告を確認してから再表示する。自端末の再接続では表示用キャッシュを空にし、初期同期・保持値だけで表示を復元しない。この保守的な処理により、再接続直後は相手が一度カードを離してからつかむまで表示が出ないことがある。旧 Session ID の値、Reset、中断、結果確定、非表示のカードから枠を残さない。

新しい描画要素はカードの子として必要時に作る World Space Canvas、四隅のアクセントと、状態色のドットを添えた角丸ラベルのみ。既存メッシュのローカル寸法を読み、画像を覆わないカード外周と上辺の外に配置する。追加要素に Collider、XR Interactable、Raycaster を付けず、UI Graphic の raycastTarget を無効にしている。従来の MeshRenderer・マテリアル・Collider・Transform と Drop 判定はそのまま使う。参加者向けの既存日本語 TMP フォントを再利用する。VR カメラから約75 cm を超えるとラベルを距離に応じて拡大する。最大は3.2倍とし、拡大してもラベルの下端はカード上辺より上に保つ。四隅の表示サイズは固定。カード操作ログ、スナップ、競合解決、Ready、revision、fingerprint の計算と送信には表示状態を渡さない。

## 変更ファイル

- `Assets/Scripts/FinalAgreementManager.cs`（既存の把持通知を表示用に購読し、共同分類の表示を制御）
- `Assets/Scripts/CardTierDetector.cs`（ローカル選択状態とカードに追従する枠・ラベル）
- `Assets/Editor/ParticipantUIVerification.cs`（両方式の表示、切断、既存操作への影響を検証）

## Quest 1台での確認手順

1. 修正版の PC と Quest を隔離 Room に接続し、Test 1人構成で開始する。Lobby と操作ガイドに枠が出ないことを確認する。
2. 共同分類でカードをつかむ。青枠と「自分が操作中」がカードに追従し、画像と名前が読めることを確認する。
3. 有効な配置、無効な位置での解放、最終同意、Reset の順に試し、枠が残らないことと結果 CSV を確認する。
4. 提案方式の独立回答・参照パネルに表示されず、公開後の共同カードで表示されることを確認する。

## Quest 2台での確認手順

1. Test 2人構成で両方式を試す。一方がつかんだカードを、自端末では青、相手端末ではオレンジで確認する。
2. 別々のカード、同じカードの順につかみ、両端末で色とラベルを照合する。片方だけ離した状態と、双方が離した状態を確認する。同じカードを両端末が同時に選択できた場合に紫を確認する。
3. 把持中に片方を切断し、表示が消えることを確認する。再接続していったん離し、つかみ直したときに表示が復帰することを確認する。
4. 8枚を配置して最終同意し、画像・カード名の視認性、配置、最終回答 CSV、操作 CSV を確認する。

今回追加した表示について、Quest 実機での距離感、カードを動かした際の読みやすさ、実 Room の遅延・同時操作・再接続は未確認。

## Editor の表示と自動検証

[同じカードを2人が把持した状態の Editor 画像](card-grab-feedback/both-participants.png)

Unity 6000.3.17f1 の別プロジェクトコピーを Edit Mode で実行した。NetSync はオフライン端末を使用し、ログも実行別の隔離先に保存した。最初の開いている Editor での試行は Play Mode による参照パネルの遅延破棄の影響で中断し、Edit Mode の結果を採用した。

| 検証 | 成功項目 |
|---|---:|
| ParticipantUIVerification | 2,958 |
| ExperimenterUISimplificationVerification | 216 |
| ExperimentDataManagementVerification | 140 |
| ExperimentLoggerVerification | 44 |
| ExperimentResultVerification | 78 |
| CardDropVerification | 1,163 |
| ProposedRevealVerification | 74 |
| ExperimentLobbyVerification | 39 |
| ExperimenterControlPanelVerification | 209 |

参加者 UI の試験では、通常・提案の A・B、1人・2人を確認した。選択中のローカル状態と既存の NetSync 通知をオフラインで再現し、自分／相手、別々のカード、同一カード、片方の解放、切断と再接続後の回復を確認した。表示を追加しても Raycaster と Collider が増えず、元の Renderer Bounds が一致した。8枚・2人での同意、最終回答 CSV、カード操作 CSV、端末番号、操作ガイドも確認した。Quest 上での XR 入力と実 Room での同期は今回未検証。

研究データ257ファイル、Scene、Build Profile、Package 設定の SHA-256 は作業前後で一致した。
