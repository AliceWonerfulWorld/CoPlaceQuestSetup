# CoPlace Quest 2台 最終動作確認チェックリスト

2026年12月4日予定。実験者PC 1台とQuest 2台で実施する。以下のチェック欄は実機で確認してから記入する。

実施日時／担当者：＿＿＿　PC・APKの版：＿＿＿　テストRoom／保存先：＿＿＿
通常方式のSession ID：＿＿＿　提案方式のSession ID：＿＿＿　移行判定／保留理由：＿＿＿

## 1. ビルドと接続

- [ ] PCとQuest 2台で同じコード版を使う。コミット、ビルド番号、APK、設定差分、確認日時を記録する。旧ビルドとの混在を避ける。
- [ ] 実験場所でPCとQuest 2台が同じサーバー・Roomに接続することを確認する。接続先IPを変えた場合の確認と復旧は、下記「Quest APKのビルド・接続確認」を参照する。
- [ ] テスト用Room・保存先で開始する。PCはExperimenter、両QuestはParticipant、期待人数は2。管理画面はPCで表示され、Questには出ないことを確認する。
- [ ] Android APKを両Questでコールド起動し、XR表示、頭部追従、両コントローラー、Ray／Direct、グリップとトリガーを確認する。
- [ ] XRのプリロード参照の差分を採用する場合は、その設定で作ったAPKで上記を確認する。差分は下記3件。アセット本体と `EditorBuildSettings.asset` の設定参照は存在する。

| プリロード参照 | 実体と用途 |
|---|---|
| `e82a22a… / 2254586941567669951` | `Assets/XR/XRGeneralSettingsPerBuildTarget.asset` 内の `Android Settings`。Androidの起動時XR設定とローダーを参照する。 |
| `d03c0e6… / 11400000` | `Assets/XR/Settings/OculusSettings.asset`。現行AndroidローダーのOculus設定。 |
| `14314af… / -7784728753897270963` | `Assets/XR/Settings/OpenXR Package Settings.asset` 内の `Android`。AndroidのOpenXR機能設定。 |

XR ManagementとOculus／OpenXRのビルド処理は対象設定をビルド前に追加し、後処理で除去する。現行Android設定のローダーはOculusのみ。同じ3件の削除は過去の `7816741` にあり、`83a86a5` で再追加されている。手動プリロードの削除は標準ビルド処理と整合する可能性がある。今回の差分の発生元と削除後APKの挙動は未確認のため、実験用APKで起動・入力を確認するまで採否は保留する。

### Quest APKのビルド・接続確認

1. Unity 6000.3.17f1 の **File > Build Profiles > Android™** を開く。Android Build Support、SDK・NDK、OpenJDKが利用でき、Scene Listに `Assets/Scenes/QuestSetup.unity` が含まれることを確認する。既存配布版と同じアプリID・署名を確認する。
2. **Build** のドロップダウンから **Clean build** を選び、例として `Builds/CoPlaceQuestSetup-NetSyncDiscovery-20261212.apk` に出力する。Build Consoleの `Android QuestSetup: Server Address cleared for STYLY NetSync discovery.` とビルド成功を確認する。SceneのInspectorにはPC用IPが表示される。ルートの `untikongBananza.apk` と `CoPlaceQuestSetup.apk` は復旧候補として保管する。
3. PCとQuest 2台を、端末間通信が許可された同じLANに接続する。PCの **Tools > NetSync > Prepare Environment** でIPを更新し、NetSync 0.17.4サーバーを起動する。PCの接続先とRoom（現行Sceneは `test-room`）をInspectorで確認し、Playで実験者画面を開く。検証時は専用のテスト保存先を使用する。
4. 新APKのSHA-256を記録し、同じファイルをQuest 2台に上書きインストールする。両アプリを完全終了してから起動する。各端末の `adb -s <端末シリアル> logcat -s Unity` で `Server discovered: tcp://<PCのIP>` を確認し、実験者画面で参加者2台それぞれの端末番号を照合する。テスト操作がPCと両Questで同期することを確認する。
5. PCのIPが異なる別LANで手順3〜4の接続確認を繰り返す。Questは同じAPKを使い、アプリの完全終了と再起動で再検出する。

**検出できない場合**は、PCのIPv4とサーバーバージョン、Wi-Fiの端末間隔離、PCのファイアウォールを確認する。検出にはUDP 9999、接続にはTCP 5555〜5557が通る必要がある。別のNetSyncサーバーが見える場合は、実験用サーバーだけが見えるLANで再試行する。会場のWi-Fiで通信できない場合は、管理可能なルーターにPCとQuest 2台を接続して再確認する。

**旧版に戻す場合**は、実機で動作確認済みの旧APKと対応するPC版を使い、旧APKに設定されたIPを実験LANでサーバーPCに割り当てる。署名やバージョンの制約で上書きできない場合は、端末内のログを退避してから復旧を判断する。

## 2. 端末番号・ID・開始

- [ ] 各QuestのLobby端末番号を本人から聞き、PCのClientNoと照合して匿名参加者IDを登録する。Pair ID、方式、セット、順序、2人の対応を控える。
- [ ] 未登録・人数不足では開始できず、両端末のACKと準備完了後に開始できる。操作ガイドは各Questで個別に開閉できる。

## 3. 両方式の通し確認

- [ ] 通常方式を8枚で実施。開始直後から共有し、交互に配置・移動・同一Tierへの再配置を行う。両者が同意し、両QuestとPCで結果が一致する。
- [ ] 提案方式を別セッションの8枚で実施。公開前は相手の回答を表示しない。片方がSubmitし、もう片方の提出前に取消 → 回答変更 → 再Submitを行う。両人の提出後に両QuestでRevealし、共同分類、最終同意、確定まで通す。
- [ ] 別々のカード、同じカードの順に同時把持を試す。自分は青、相手はオレンジ、双方の把持が通知された場合は紫。片方／双方の解放後に表示が更新され、競合後の配置が両QuestとPCで一致する。
- [ ] 片方が最終同意（Ready）した後、全員確定の前に別Tierへ配置変更する。先行Readyの解除と再同意を確認する。確定後は配置が変更されず、最終結果が維持される。
- [ ] 提案方式で参照パネルを片方だけ開き、軽い首振りで留まること、一歩の移動や大きく向きを変えたときに滑らかに右前へ移ること、閉じるボタンが追従することを確認する。相手側の開閉に影響せず、共同ボードの視認・入力を妨げない。

## 4. 切断・保存・Reset

- [ ] 正常試行と別に、片側を把持中または確定前に切断する。残った把持表示の解除、再接続時の番号再照合、匿名IDの再確認、ACK、配置と結果の復元を確認する。中断や時系列の欠損は試行記録に残す。
- [ ] 操作担当、カード、前後のTier、操作順を控え、PCの `card_operations.csv` と突合する。同時配置の競合、同一Tierへの再配置、確定直前の配置を含める。PC未観測の行は操作ゼロに置き換えない。
- [ ] `session.csv`、`session_metadata.json`、`card_set.csv`、`participant_bindings.csv`、`session_index.csv` のSession ID、方式、セット、人数、匿名IDを照合する。`phase_events.csv` の開始・提出取消・再提出・Reveal・同意・確定を実際の経過と照合する。
- [ ] `final_placements.csv` は両方式で各8件。提案方式の `independent_answers.csv` は2名×8枚の16件で、最終配置変更後もSubmit時点の回答を保持する。
- [ ] PCで保存完了と出力ファイルを確認してからResetする。旧フォルダの内容を保ち、次試行は別Session IDになる。両端末のSubmit・Ready・把持・結果が初期化され、次の方式とセットで再準備・ACK・開始できる。
- [ ] 保存失敗と再試行を試す場合は専用のテスト保存先で行う。未保存時のReset拒否と、復旧後の重複なしの保存を確認する。

## 5. 予備実験へ移行する条件

- [ ] 同一版のPCとQuest 2台で両方式を完走し、両者の画面とCSVの匿名ID・独立回答・最終配置が一致した。
- [ ] 接続、XR入力、状態遷移、保存、Resetに進行を止める問題がない。中断・欠損を識別でき、再試行／除外の扱いを決めた。
- [ ] 試行順、カードセット、説明、アンケート、ログ回収方法をそろえた。1組2人で両方式を実施できる状態になった。

進行停止、操作不能、ID誤帰属、主要データ欠損、保存失敗、Resetによるデータ消失が残る場合は開始を保留する。記録にはPC・APKの版、Room、方式・セット、Session ID、症状、再現手順、CSV保存先を残す。

## 自動回帰の記録（2026年12月3日）

`c9cc6fa` の追従機能を含むコードをUnity 6000.3.17f1の隔離コピーで検証し、主要9系統が成功した。参加者UI 3,082、実験者UI簡素化216、データ管理140、ロガー44、結果76、Drop 1,163、Reveal 74、Lobby 39、実験者パネル209項目。結果のログ統合経路もロガー試験内で78項目成功した。研究データ323ファイルのSHA-256は前後で一致した。Quest 2台、実Room、Android APKの起動・実入力は未検証。

参考：[ログ実装完了報告](https://hci-lab.backlog.com/view/YAMA2026-79#comment-289173662) · [予備実験課題](https://hci-lab.backlog.com/view/YAMA2026-60) · [12月2日のQuest UI報告](2026-12-02-quest-ui-summary.md) · [データ管理実装報告](experiment-data-management-implementation.md) · [結果確定の通信サイズ修正](card-operation-logging-regression-fix.md)
