# CoPlace 参加者 Lobby の端末番号と操作ガイド

## 端末番号と対応確認

参加者 Lobby に「あなたの端末番号」と、実験者へ番号を伝える案内を表示する。番号は現行 Room で NetSync が割り当てた正の ClientNo をそのまま十進数で表示する。接続準備が完了するまでは「接続確認中」と表示する。実験者側の端末選択にも同じ番号を表示するため、一覧の並び順が変わっても照合できる。匿名 Participant ID と端末番号は別項目で表示し、生の端末識別子やハッシュは参加者画面に表示しない。

参加者表示は接続状態と ClientNo を毎フレーム参照する。実験者側は接続一覧、端末キー、適用済み Session ID の変化に加え、NetSync の再接続・端末切断イベントを検出したときもドロップダウンの選択を解除する。イベント直後、表示更新前に確認ボタンが押された場合も古い選択を拒否する。実験者が番号を聞き、対象者の行で対応を確認して登録する。既存の端末キー照合、再確認、匿名 ID の登録、開始条件、保存方法を使用する。ClientNo は同じ Room 内で接続中の照合に使う番号であり、恒久 ID としては使わない。

## 操作ガイド

「操作方法」を押すと、既存 World Space Canvas 上で課題説明の表示がガイドに切り替わる。「閉じる」で元の課題説明、評価基準、接続情報に戻る。両方式で同じ内容を使い、参加者の表示状態はローカルに保持する。Start を受信するとガイドを閉じ、端末番号を含む Lobby 全体を非表示にする。Reset 開始や Session の切り替えでもガイドを閉じ、新しい Lobby から再度開ける。

### 実際の Input Actions

`QuestSetup.unity` に配置されている左右の Ray Interactor は、XR Interaction Toolkit 3.3.1 の `XRI Default Input Actions.inputactions` を参照している。

| 操作 | シーンと Input Actions の対応 | ガイドの説明 |
|---|---|---|
| カードをつかむ | 左右の `Select` は `{GripButton}` | ポインターをカードに合わせ、側面のグリップを中指で握る |
| カードを移動 | `XRGrabInteractable` による把持中の追従 | グリップを握ったままコントローラーを動かす |
| 分類先に置く | `CardTierDetector`／`PrivateAnswerCard` の選択解除と Drop 判定 | 置きたい段まで運び、グリップを離す |
| UI を選択 | 左右の `UI Press` は `{TriggerButton}`。シーンで UI Interaction 有効 | ポインターをボタンに合わせ、前側のトリガーを人差し指で押す |

図には右手用 Touch Plus のリングのない本体、上面、前側のトリガーと側面のグリップを描き、使用する2か所を色と引き出し線で示した。既存 XRI の UniversalController は汎用モデルのため、UI に組み込む図は原図からの転載を含まない自作模式図にした。ボタン位置は Meta の Touch Plus ヘルプと公式操作マッピング、および導入済み OpenXR の `Meta Quest Touch Plus Controller Profile` を参照した。外部画像やモデルの再配布はない。 [Meta Quest Touch Plus コントローラーの使い方](https://www.meta.com/en-gb/help/quest/163579713458590/) [Meta の操作マッピング](https://developers.meta.com/vr/documentation/unity/unity-tutorial-basic-controller-input/)

uGUI の既存 Canvas と XR Raycaster、CoPlace の配色、Noto Sans JP 由来の既存 TMP フォントを使用した。既存のフォント生成ツールで追加文言の文字を静的アトラスに収録した。

## 変更ファイル

- `ExperimentLobbyUI.cs`、`ExperimentLobbyController.cs`。端末番号表示、ガイド開閉、既存 Canvas へのガイド配置。
- `ExperimentDataManagementUI.cs`、`ExperimentParticipantRegistry.cs`。同じ ClientNo の表示と、切断・再接続時の古い選択の解除。
- `ParticipantJapanese SDF.asset`、`ExperimenterJapanese SDF.asset`。追加文言の日本語文字。
- `ParticipantUIVerification.cs`、`ExperimenterUISimplificationVerification.cs`、`ExperimentLobbyVerification.cs`、`ExperimentResultVerification.cs`。開閉・表示・接続と既存フローの検証。

## Quest 1台での確認手順

1. 修正版の PC と Quest を研究用と分離した Room に接続する。接続待ちの表示から端末番号に切り替わることを確認する。
2. PC の端末選択肢と Quest の番号を照合する。匿名 ID を確認登録する場合は隔離した Pilot セッションを使う。
3. トリガーで「操作方法」を開き、左右の手でポインターとボタンの操作、文字の読みやすさ、グリップとトリガーの位置を確認する。「閉じる」で元の説明へ戻る。
4. ガイドを開いた状態で実験者 PC から Start する。ガイドと番号が消え、グリップでカードをつかみ、移動し、狙った段で離せることを確認する。Reset 後に再度ガイドを開く。

## Quest 2台での確認手順

1. 同じ隔離 Room の2台で別々の番号が表示されることを確認し、PC の選択肢と照合する。
2. 一方の Quest を切断して再接続する。待機表示、現在の番号、古い選択・確認状態の解除を照合し、番号を聞き直して登録する。
3. 片方の Quest でガイドを開閉し、もう一方に反映されないことを確認する。通常方式と提案方式の双方で Start 時に閉じること、Reset 後に開けることを確認する。

今回は Quest 実機での入力・表示確認を実施していない。実機ではポインターの押しやすさ、視認距離、同一 ClientNo を再利用する場合を含む切断・再接続を確認する。

## Editor プレビュー

- [端末番号を表示した参加者 Lobby](participant-lobby-operation-guide/lobby-device-number.png)
- [Touch Plus の図付き操作ガイド](participant-lobby-operation-guide/operation-guide.png)

## 自動検証

Unity 6000.3.17f1 を使用した。オフラインの NetSync 端末と、実行ごとの隔離保存先を使用した。

| 検証 | 成功項目 | 主な確認内容 |
|---|---:|---|
| ParticipantUIVerification | 2,888 | 1人・2人の端末番号、切断時の待機、再接続後の番号更新、操作ガイドの開閉と端末間の独立性、日本語表示、Start 時に閉じること、Reset 後の再利用、通常・提案方式の A・B |
| ExperimenterUISimplificationVerification | 216 | PC の選択肢と参加者2人の番号の一致、切断通知直後の古い選択の拒否、匿名 ID の明示登録と次試行 |
| ExperimentDataManagementVerification | 140 | 明示登録、端末差し替え時の再確認、結果と次試行の保存 |
| ExperimentLoggerVerification | 44 | カード操作ログと保存保護 |
| ExperimentResultVerification | 78 | 共同分類、最終同意、確定、再接続、Reset |
| CardDropVerification | 1,163 | 把持・解放と配置の既存ガード |
| ProposedRevealVerification | 74 | 独立回答・提出・同時公開と Reset |
| ExperimentLobbyVerification | 39 | Lobby の開始条件、接続表示、参加者と実験者の権限 |
| ExperimenterControlPanelVerification | 209 | 管理 UI・保存失敗時の保護 |

研究保存先の235ファイルは実行前後の SHA-256 が一致した。作業開始時からのシーンと Android Build Profile の未コミット差分も一致し、Package 更新は行っていない。
