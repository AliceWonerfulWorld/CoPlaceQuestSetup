# CoPlace 共同分類中の把持観測

2026年12月7日。実験者PCの読み取り専用観測、補助CSV、ローカル統合タイムラインを追加した。既存の `finalBoardHeld` を購読する。参加者の操作、通信の形式・頻度、共同分類、最終同意、QuestのAPK、Scene、D/R判定基準と指標に変更はない。

## 実験者画面

参加者欄の「保持観測」に、カードIDと名称を参加者別に表示する。複数カード、2人が同じカードを把持した状態、なし（観測済み）、未観測、端末未照合、切断を区別する。画面は現在状態を示し、短い更新の記録には補助CSVを使う。右下の保持ログ欄は、保存待ち・保存失敗・観測中断を必須ログの進捗とは別に示す。

![オフラインUnityプレビューで同じカードを両者が把持した場面](card-hold-observation.png)

Unityの隔離プレビューを架空ID・状態で撮影した。P001はA02とA03、P002はA02を表示している。

## CSV仕様

試行フォルダの `card_hold_observations.csv`。UTF-8 BOM付き、ヘッダーあり、schema_version=1。同じSessionでもPCの観測実行を混ぜない。

| 列 | 内容 |
|---|---|
| `session_id, session_epoch, observer_run_id, condition, card_set_id` | 適用済み試行と既存Loggerの観測実行。送信値が含む識別子はSession IDで、EpochはPCの適用済みメタデータ由来 |
| `observation_id, event_id, event_type` | 1受信・状態比較内で共有する観測ID、一意の行ID、イベント種別 |
| `participant_client_id, participant_id, card_id` | 接続番号、有効な照合による参加者ID、差分のカードID。参加者未割当・試行全体行では空欄がある |
| `previous_cards, current_cards` | 受信前後の集合。複数カードはセミコロン区切り。空欄の意味はイベント種別と併読 |
| `observed_time_utc, session_elapsed_seconds, reason` | PC観測時のUTC・単調時計秒、必要に応じ観測終了・中断理由 |

共同分類のライブ観測時のみ記録し、初回の有効値は `HOLD_BASELINE_OBSERVED`。連続した有効値の差分は `HELD_CARD_ADDED_OBSERVED`／`HELD_CARD_REMOVED_OBSERVED`。同じ通知から出たカード差分には同じ観測IDと時刻が付く。変数消失は中断として扱い、有効な `none` と区別する。参加者の復帰後は再照合し、その後に届いた `none` を基準値として再開する。PC自身の再接続ではその試行の観測を打ち切る。最終確定、Reset、区間終了の精算行は `HOLD_OBSERVATION_ENDED`。閉じる時点で残っていたカードの通常解放行は生成しない。

保存は既存必須ログの状態・キューと独立。約0.5秒間隔で保留分をCSVへ原子的に反映し、失敗時は旧試行の宛先と行IDをメモリに保持して再試行する。保持CSVの失敗だけで最終確定や切替を止めない。正常終了時にも書き出しを試みる。保存先が復旧しないまま強制終了、アプリ終了または電源断になると、未保存のメモリ分は失われ得る。

### 架空の出力例

読みやすさのためIDと列の一部を抜粋した。下の例では、同じ通知でカードが入れ替わり、後に変数が消失する。

```csv
observation_id,event_type,participant_id,card_id,previous_cards,current_cards,session_elapsed_seconds,reason
obs01,HOLD_BASELINE_OBSERVED,P991,,,,6.100000,
obs02,HELD_CARD_ADDED_OBSERVED,P991,B01,,B01,7.700000,
obs03,HELD_CARD_REMOVED_OBSERVED,P991,B01,B01,B02;B03,8.200000,
obs03,HELD_CARD_ADDED_OBSERVED,P991,B02,B01,B02;B03,8.200000,
obs03,HELD_CARD_ADDED_OBSERVED,P991,B03,B01,B02;B03,8.200000,
obs04,HOLD_OBSERVATION_INTERRUPTED,P991,,B02;B03,,8.400000,variable_missing
obs05,HOLD_BASELINE_OBSERVED,P991,,,,9.600000,
obs06,HOLD_OBSERVATION_ENDED,,,,,10.000000,board_confirmed
```

## CoPlaceAnalysisの統合

同一Session・Epoch・セット・観測実行IDを照合し、既存同期変換でPC経過秒を録音秒へ対応づける。 `synced_timeline.csv` と `synced_timeline.txt` の既存出力に `hold_observation` と `hold_observation_gap` を追加。発話行の `related_hold_observations` は既存の `related_operations`（Drop）と独立。プレビュー画面は既存のタイムライン出力をそのまま開ける。旧試行では追加候補が空。不正なCSVは警告付きで除外し、既存の同期・Drop処理を継続する。保存が途切れた可能性のある末尾の把持状態は試行終了まで延長しない。

以下は合成同期テストと同じ観測秒を用いた抜粋。録音秒は丸めている。

```text
録音 4.94 | Unity 7.700 | hold_observation HELD_CARD_ADDED_OBSERVED B01
録音 5.00–5.40 | speech 架空の発話「これ」
  Drop候補 8.300 B01
  把持観測候補 7.700〜8.400 B01 fictional-1（発話対象・話者は要確認）
録音 5.63–6.83 | Unity 8.400–9.600 | hold_observation_gap participant_disconnected
```

把持者と話者、把持カードと指示対象はそれぞれ原音・会話文脈・映像で確認する。発話より近いという理由だけでカードへ割り当てず、NAは承認済み基準に従う。短い把持はQuestフレームとNetSyncの約100 msの値集約で落ち得る。ハートビート・発生時刻・操作連番を追加していないため、受信しなかった操作の件数や物理的な把持時間は測れない。

## 変更ファイル

- Unity実装　`Assets/Scripts/ExperimentLogger.HoldObservations.cs` とメタファイル、`ExperimentLogger.cs`、`ExperimentCsvLogStore.cs`、`SessionResetUI.cs`。
- Unity検証　`Assets/Editor/ExperimenterUISimplificationVerification.cs`、`AnswerLoggingVerification.cs`、`ParticipantUIVerification.cs`、`PilotCardSetVerification.cs`。既存CSVのバイト比較は補助キューを保存してから開始する。
- CoPlaceAnalysis　`scripts/sync_timestamps.py`、`tests/test_sync_timestamps.py`、`AGENTS.md`。SwiftUIと `coding_rules.md` は従来の形式・基準を利用。
- GAS互換性　`AgentScripts/verify_hold_gas_compatibility.py`。ローカルGASコードとデプロイ設定の編集はなし。

## GAS互換性

`python3 AgentScripts/verify_hold_gas_compatibility.py ../Downloads/CoPlace_Code_v1.1.1.txt` を実行。架空2試行の従来ZIPと補助CSV同梱ZIPをメモリで作り、ローカルv1.1.1の試行選択・指標・警告が一致することを確認した。PythonのCSV読取りをGASの `Utilities.parseCsv` の代わりに使い、Googleサービスへ接続しない。配備版でのファイル選択、権限、実行環境までは未検証。必要なら同じ比較を架空専用の表とフォームで実施する。

## 実機での検証手順

1. 実験用と分離したRoomと保存先を使う。現行APKの2台と変更済みPC Editorで、通常方式・提案方式を架空IDで開始する。提案の独立回答中に把持CSVが作られないこと、共同開始後に初期状態が基準として記録されることを確認する。
2. 両者で同じカードを把持、複数カードを把持、掴んで元に戻す、短く連続して掴む。管理画面、タイムライン、CSV、Dropを照合。短い把持の捕捉率は実測値を記録する。運用上の採用判断には、指示語の対象解決に役立った場面数も記録する。
3. 把持中にQuestを切断して再接続し、端末を再照合。PC側も別試行で途中切断する。切断・再接続・Resetが通常解放にならないことと、次試行のSessionに行が混ざらないことを確認する。
4. テスト用保存先で補助CSVだけを一時的に書けなくし、右下の表示、必須ログ完了、試行切替後の再試行と旧試行への保存を確認する。録音と両同期音を使い、統合タイムライン上の時刻と両者の声を照合する。


## 自動テスト結果と残る確認

| 実行 | 結果 |
|---|---:|
| Unity 6000.3.17f1 実験者UI・把持観測 | 372項目成功 |
| Unity ロガー・結果確定 | 58項目・78項目成功 |
| Unity 回答ログ | 378項目成功 |
| Unity 参加者UI・セット切替 | 3,082項目・433項目成功 |
| CoPlaceAnalysis（合成データ） | 16件成功 |
| ローカルGASの架空ZIP比較 | 集計・警告が一致 |

Unityの把持テストは隔離プレビューに短い受信変化を注入した。基準値、把持・解放相当の差分、Dropなしの把持、複数カード・同一カード、無効ID・異なるSession、変数消失、切断通知、ClientNo再利用相当の再照合、確定・Reset、補助保存障害と旧試行への再保存、Drop CSVのバイト一致を確認した。実際のXR Grab、通信中の短い把持の捕捉率、実Roomでの再接続、OBS、物理的な音声同期と配備済みGASは実機・運用環境で確認する。参加者の実データは使わず、外部へ送信していない。
