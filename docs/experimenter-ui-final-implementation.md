# CoPlace 実験者UI 最終版

## 実装内容

ダークテーマのダッシュボードを維持し、Pilot／Main の中央左に主操作を固定した。ヘッダーで現在の試行と次回候補を区別し、右側で匿名ID、接続、端末照合、ACK、提案方式の提出・公開、最終同意、共同配置を表示する。共同分類モニターは通常の進行中は同じ位置にあり、カードにIDと名称を併記する。同一Tierの8枚は4枚ずつ2段で、チップ内の名称は2行に折り返せる。詳細設定を開く間は技術パネルを表示する。

フッターでは結果確定、必須ログの保存、未保存件数、開始／終了の同期ログと警告を確認できる。カード操作ログの観測が中断される場合は、再接続後の配置表示と操作ログの完全性が別であることを示す。保存エラー時は既存の保存再試行を案内する。

アンケートでは現工程・対象者だけのQRをローカル生成する。「URLを表示」「URLをコピー」は同じ回答者用URLを使う。回答済みかどうかは、研究者が外部の提出を確認し、対象者の主ボタンを押して登録する。事前、第1試行後、第2試行後、終了後は独立した確認欄で、2名構成では最終確認に8件の状態を表示する。フォーム設定がなければ、QRの代わりに設定確認の案内が出る。既存の手動回答確認は、各工程を済ませた後の次試行・次ペアへの移行条件として使う。

## 最終的な操作フロー

1. Main／Pilot とペア候補を検討し、匿名ID・割当・人数を確認して第1試行のセッションを準備する。既存の端末照合には適用済みセッションが必要なため、先に準備する。
2. 同じ Room に接続したQuestの番号を本人に聞き、2名を照合・登録する。ACKを待ち、参加同意を目視確認する。事前アンケートを1ペアにつき1回、各参加者に案内して確認する。
3. 操作練習の完了を確認する。既存の研究用セッション上で練習用試行を自動生成する処理はない。練習方式は研究実施手順に従う。
4. スマートフォン録音と画面録画を開始し、両方のタイマーを目視確認する。開始同期音を取得・保存し、「実験を開始する」を押す。
5. 共同分類を監視する。提案方式は独立回答・提出・公開を経て共同分類となる。全員の同意と必須ログ保存後、終了同期音を取得する。録音・録画を停止し、保存ファイルを目視確認する。
6. 第1試行後アンケートを2名分確認し、アンケート工程の確認を完了する。休憩を案内し、再開できることを確認して第2試行を準備する。同じペアを引き継ぎ、端末を再照合する。
7. 第2試行も収録開始から停止・ファイル確認までを行う。第2試行後と終了後のアンケートを別々に確認する。4工程の一覧と試行・収録を見直してペアを終了し、次のペア候補へ進む。

Trial の手動状態はSession ID・Epochで照合する。参加同意と事前アンケートは同じペア内で保持する。Editor再起動時の手動確認は再確認し、前工程の回答を見直す場合は提出の目視照合を案内する。確認済みとして自動復元しない。同じ試行に保存済みの同期行を見つけた場合は、既存の同期ログを根拠とする。

### 辞退、障害、中断

詳細設定から「辞退・障害・中断を記録する…」を開き、個人情報を含まない理由を記録する。アンケートの例外は取得失敗・辞退・通信障害と確認済みを区別する。収録・同期音の例外は別に記録し、同期成功の行は生成しない。進行の中断は手順上の停止で、参加者端末や既存の収録を自動停止しない。未完了試行の再準備を行うときは既存の中断・確認・保存保護を使う。技術記録は各試行の `workflow_exceptions.csv` に追記する。研究データの採否は実験者が後から判断する。回答本文・評価値・辞退の詳細な個人事情の入力は不要。

## Google Forms の設定

1. 研究者が各工程に使う既存フォームから、**事前入力した回答者用リンク**を架空の値で取得する。Googleの短縮URLの場合は、展開した `https://docs.google.com/forms/.../viewform` を使用する。
2. [空欄の設定例](questionnaire-forms.example.json)を、実験者PCの **ExperimentLogs 直下**へ `questionnaire-forms.json` の名前で保存する。ファイルは研究機器上で管理する。Unityの「詳細設定・ログ管理 → 全ログを開く」でフォルダを確認し、「フォーム設定を再読込」で反映する。
3. 次の値を工程ごとに記入する。工程のキーは `before`（事前）、`afterFirst`、`afterSecond`、`exit`（終了後）。同一フォームを共有する場合も工程ごとに設定する。

| 設定項目 | 用意する値 |
|---|---|
| `url` | 対応する既存フォームの回答者用 `viewform` URL |
| `participantEntry` | Participant ID に対応する実際の `entry.数字` |
| `districtEntry` | 実験区分に対応する実際の `entry.数字` |
| `pilotValue`、`mainValue` | Pilot／Main を表す、既存フォームにおける事前入力の実値 |
| `trialEntry`、`firstValue`、`secondValue` | 試行後2工程の試行順に対応する項目と実値。事前・終了後には試行順を送らない。第1・第2のフォームが別で試行順の項目がないときは試行順の設定を空欄にできる。同じフォームを共有する場合は入力必須 |

URLの既存クエリは捨て、上の設定と匿名IDから組み直す。設定欄の値はフォーム側の表示や回答制約と照合する。QRを表示したことや事前入力欄に値があることは提出の証明にはならない。

**ライブラリ**は Net.Codecrete.QrCodeGenerator 3.2.1 の .NET Standard 2.0 版。NuGetメタデータに追加依存の宣言がない版を採用し、同版のMITライセンスを同梱した。Unity 6000.3.17f1 のMac Editorで生成・描画を検証。描画は Unity のテクスチャに黒白のモジュールを書き、周囲に4モジュールの白余白を設ける。QR生成サービスには送信しない。 [パッケージ](https://www.nuget.org/packages/Net.Codecrete.QrCodeGenerator/3.2.1) · [ライセンス](../Assets/Plugins/CoPlaceQR/LICENSE.txt)

## 変更ファイル

- `Assets/Scripts/SessionResetUI.cs` と `SessionResetUI.Workflow.cs` — 進行、手動確認、アンケート表示、例外、モニター。
- `Assets/Scripts/ExperimentSurveyForms.cs` と `Assets/Plugins/CoPlaceQR/` — フォーム設定、URL生成、ローカルQR。
- `Assets/Scripts/ExperimentLobbyController.cs` — 従来のUI経由のStartを進行画面のStart条件に従わせる。既存のセッション・通信条件は同じ。
- `Assets/Scripts/ExperimentLogger.cs` と `ExperimentCsvLogStore.cs` — カード観測中断の表示用状態、例外CSVで既存アトミック保存を再利用。
- `Assets/Editor/ExperimenterControlPanelSetup.cs`、実験者専用日本語フォント、`ExperimenterUISimplificationVerification.cs` — 追加ラベルの字形と検証。
- 本報告書、フォーム設定の空欄テンプレート、架空データの検証画像。

## 画面と検証結果

Unity 6000.3.17f1 の隔離コピーで、架空IDとオフライン端末を使って確認した。実験者の固定フッターと主要操作、共同分類の4×2配置を含め、1280×800、1440×900、1920×1080 で撮影した。画面検証は有効なラベルの高さを確認する。検証で発見した日本語グリフ欠落と警告欄の見切れを修正した。

| 工程 | 画像 |
|---|---|
| ペア候補・準備、端末照合 | [ペア候補](experimenter-ui-final/dashboard-01-preparation.png) · [端末照合](experimenter-ui-final/dashboard-01-binding.png) |
| 事前アンケート、収録開始 | [事前 QR](experimenter-ui-final/final-before-survey.png) · [収録開始](experimenter-ui-final/final-recording.png) |
| 通常／提案方式 | [通常・共同分類](experimenter-ui-final/dashboard-02-normal-shared.png) · [提案・独立回答](experimenter-ui-final/dashboard-03-independent.png) · [提案・共同分類](experimenter-ui-final/dashboard-04-proposed-shared.png) |
| 確定後の同期・保存復旧 | [終了同期音](experimenter-ui-final/final-end-marker.png) · [保存エラー](experimenter-ui-final/simplified-save-error.png) |
| 試行後・終了後 | [第1試行後](experimenter-ui-final/final-after-first.png) · [第2試行後](experimenter-ui-final/final-after-second.png) · [終了後](experimenter-ui-final/final-exit-survey.png) |
| 最終確認 | [8件一覧](experimenter-ui-final/final-summary.png) |

| 検証 | 結果 |
|---|---:|
| ExperimenterUISimplificationVerification | 352 項目成功。2試行、4工程、8件、録音・同期ゲート、拒否・取得失敗、他参加者への連打防止、手動情報喪失後の再確認、見切れを検証 |
| ExperimentDataManagementVerification | 144 項目成功。G1〜G4 の割当と保存・進行を検証 |
| ExperimentResultVerification | 78 項目成功 |
| ExperimentLoggerVerification | 58 項目成功 |
| ExperimenterControlPanelVerification | 209 項目成功。保存再試行・中断・再準備と表示を検証 |
| ParticipantUIVerification | 3,082 項目成功 |
| AnswerLoggingVerification | 378 項目成功 |
| ZXing-C++ による独立デコード | 4工程の画像から架空のURLを読み取り、匿名ID・区分・試行順（対象外工程では省略）が一致。共同分類2画像と最終一覧にはQRなし |

オフライン試験では同期保存フラグを試験用に差し込み、主操作の順序を検証した。ロガーの回帰試験は既存の同期ログを検証する。物理スピーカーへの出力、実フォーム提出、実際のEditor再起動を通した運用はチェックリストに残した。保存・状態は架空データの隔離ディレクトリで検証した。

## 既存機能への影響

Test は研究用アンケート、参加同意、録音・録画確認を必須にしない。従来のカードセット・方式選択、同期音、強制しない手動開始を使用できる。Quest側のUI・操作方法、既存のCSV列や意味、同期音の周波数・DSP予約・保存仕様、研究条件は従来どおり。新たなCSVは例外を記録した場合だけ作られる。Google FormsやGASへの書き込み・回答照会は行わない。

## 実機確認チェックリストと未解決事項

- [ ] 実フォームの4工程・項目ID・値を設定し、架空IDで事前入力を確認する。実フォームは今回未接続のため、公開・ログイン設定、回答者の端末からのアクセス、フォーム側の重複制限と集計手順の確認が残る。
- [ ] MacとQuest 2台で1ペアを通し、同意・練習・休憩と収録・アンケートを現場手順に合わせる。スマートフォンで最小解像度のQRを読み、URL表示・コピーの代替も試す。
- [ ] 実機で両同期音の再生と外部音声への収録を確認する。停止後に録音・録画のファイルと試行の対応を確認する。
- [ ] 通信障害時の未確認、辞退、体調不良による中断を、継続の強制や回答済み扱いがない形で運用できることを確認する。中断を解除する判断と欠測試行の採否は研究者が行う。
- [ ] Unity再起動後の再確認と、同一Room・別Roomでの復旧を検証する。手動確認は永続化していないため、必要な提出と収録を外部で再確認する。開始前の再起動では既存の準備条件に従って再準備する。
