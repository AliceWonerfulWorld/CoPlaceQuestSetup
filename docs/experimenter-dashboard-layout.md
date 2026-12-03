# CoPlace 実験者ダッシュボードの視認性改善

## 変更点

参考画像のダークネイビーとティールを使い、情報の配置を整理した。上部では接続人数、ペア、割当、試行条件を確認できる。現在の試行と保存済み試行は背景色と文言で区別する。左側には現在のフェーズ、必要な操作、次のステップ、録音の案内を置いた。詳細設定とログ管理は従来の導線から開く。

右側には参加者別のカードと読み取り専用の Tier 表を配置した。参加者カードには匿名 ID、端末番号、接続、本人確認、提出、同意の情報が表示される。未確認の端末は参加者IDへ推測で割り当てない。端末照合中は既存の登録欄を表示する。

Tier 表は A〜E・未分類・未同期の7行。カード名は角丸の小枠にし、同一 Tier の8枚は4枚ずつ2行になる。分類済み枚数を表示し、確定後は確定スナップショットを使う。画面下部に確定状態、保存状態、未保存件数と警告を表示する。

実験者側の表示だけを変更した。ペア固定・次試行への引き継ぎ・再実施防止・保存保護、参加者 UI、NetSync と CSV／JSON の仕様は従来どおり。提出状況には既存の証跡を使い、独立回答の内容を新たに配信する処理はない。

## Quest 2台で再確認する項目

隔離 Room と保存先で1組分を進行する。本変更の Quest 実機確認は未実施。

- 同じ Pair ID と参加者 ID で2試行を準備し、実験者 UI の条件と Quest の条件が一致する。
- 片方ずつ提出・同意したとき、実験者側の参加者カードと件数が更新される。公開前の独立回答は相手の Quest に表示されない。
- カードを各 Tier に置き、8枚を同じ Tier に置いた場合も名前が欠けず、結果確定後には最終配置が見える。
- 片方の Quest を切断・再接続し、未確認表示から、本人照合後に該当端末番号へ更新される。
- 実験中に録音案内、終了後に保存とアンケート確認が表示される。普段使う Game View のサイズで読みやすい。

## Editor のスクリーンショット

検証用の匿名 ID とオフライン端末で撮影した。

| 場面 | 解像度 | 画像 |
|---|---|---|
| ペア設定・実験準備 | 1920 × 1080 | [画面](experimenter-dashboard/dashboard-01-preparation.png) |
| 通常方式・共同分類 | 1280 × 800 | [画面](experimenter-dashboard/dashboard-02-normal-shared.png) |
| 提案方式・独立分類 | 1440 × 900 | [画面](experimenter-dashboard/dashboard-03-independent.png) |
| 提案方式・共同分類 | 1920 × 1080 | [画面](experimenter-dashboard/dashboard-04-proposed-shared.png) |
| 結果確定・アンケート待ち | 1440 × 900 | [画面](experimenter-dashboard/dashboard-05-survey.png) |
| 保存失敗 | 1920 × 1080 | [画面](experimenter-dashboard/06-save-error.png) |

## 自動検証

Unity 6000.3.17f1 の隔離コピーで実行した。改修した実験者UIのテストでは、カード8枚をすべて同じ Tier に置いた状態が4枚ずつ2行に表示されることを確認した。スクリーンショット取得時には有効なテキストの縦方向の表示領域も検査した。指定の3解像度を確認した。これより狭い Game View は同じ Canvas の縮尺で表示する方式で、スクロールや縦積みは追加していない。

| 検証 | 成功項目 |
|---|---:|
| ExperimenterUISimplificationVerification | 243 |
| ExperimentDataManagementVerification | 140 |
| ExperimentLoggerVerification | 44 |
| ExperimentResultVerification | 78 |
| ExperimentLobbyVerification | 39 |
| ProposedRevealVerification | 74 |
| ParticipantUIVerification | 3,082 |
| CardDropVerification | 1,163 |
| ExperimenterControlPanelVerification | 209 |

研究保存先の370ファイルは検証前後の SHA-256 がすべて一致した。
