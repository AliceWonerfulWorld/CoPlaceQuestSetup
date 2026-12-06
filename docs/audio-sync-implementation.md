# CoPlace 録音と実験ログの時刻同期

## 1. 既存実装の調査

実験者 PC は `SessionResetUI` の「新規セッションを準備する」から、`ExperimentSessionManager` に新しい Session ID と Epoch の発行を要求する。Room の設定通知、端末の初期化・ACK、適用済み設定の照合を経て準備が完了する。`ExperimentLobbyController` が開始通知を発行し、Room の反映を受けて各端末が開始する。Quest は参加者操作を担当し、非モバイルの Experimenter が `ExperimentLogger` で PC 観測を保存する。開発用の役割切替がある。

通常方式は開始から共同分類に進む。提案方式は独立回答、提出、同時公開、共同分類の順で進む。全員の同意に基づく最終結果は `FinalAgreementManager` が確定し、PC は `BOARD_CONFIRMED` を受けて最終配置とログをその場で保存する。提案方式の独立回答は Reveal 時点で保存する。確定後も次の準備まで同じ Session ID と Epoch が有効。進行中に再準備した場合は旧試行に `SESSION_ABORTED` を残す。

保存先は `Application.persistentDataPath/ExperimentLogs` 配下の既存試行フォルダ。Test は日付別、Pilot・Main はペア・試行順別。既存 Logger は FIFO に観測を積み、CSV をアトミック置換し、失敗時に再試行する。次の準備の前にもキューを確認する。`phase_events.csv` v1 の列は `schema_version, session_id, condition, event_type, event_time_utc, session_elapsed_seconds, participant_id, event_id, session_epoch, observer_client_id, observer_run_id, observation_kind, time_basis, participants_at_start`。UTC は PC の `DateTimeOffset.UtcNow`。経過秒はその試行を PC が最初に観測した時点を起点とする `Stopwatch` 時間で、開始ボタンの時刻とは別。既存試行を別の Logger 実行から復元した場合、信頼できる経過秒の起点がないため空欄になる。

QuestSetup シーンと本番用スクリプトに再利用できる効果音の再生経路を確認できなかった。実験者画面は `SessionResetUI` が作る uGUI と TextMesh Pro のダッシュボードで、準備・開始・結果保存・次の試行を既存 API から操作する。

## 2. 現在のカード操作ログ

| 操作 | 保存される内容 |
|---|---|
| Grab 開始 | 保存なし。把持状態は合意判定に使われる |
| 把持中の移動 | 保存なし |
| Drop | XR 解放時に有効なスナップ先に配置され、セッション付き配置通知を PC が共同分類中かつ最終確定前に受信すると `CARD_PLACEMENT_COMMITTED` を保存 |
| Tier 変更 | 上記 Drop 行の `from_tier` と `to_tier` で判定。同一 Tier への再配置も独立した Drop 行。直前値不明は空欄 |
| 範囲外解放・無効 Drop・送信拒否・初期配置・独立回答 | このカード操作 CSV への保存なし |

`card_operations.csv` v1 は `schema_version, session_id, session_epoch, condition, card_set_id, phase, event_id, operation_id, event_type, participant_id, participant_client_id, card_id, from_tier, to_tier, observed_time_utc, session_elapsed_seconds, observer_run_id`。通知に付く操作 UUID で重複を抑え、匿名 ID を照合できない行は `participant_id` が空欄。観測時刻には Quest から PC への通信・処理遅延が含まれる。同時操作や送信集約で途中の更新を取りこぼす場合がある。PC 再接続後は保持値と新規操作を区別できないため、その試行のカード観測を停止する仕様がある。詳細は [カード操作履歴の実装報告](card-operation-logging-implementation.md) を参照。

## 3. 同期機能の設計

- 開始音は新規準備・ログ初期化・参加者準備の完了後、Start 要求前に実験者が再生する。終了音は最終確定と必須回答ログの自動保存後、次の試行に進む前に再生する。最終結果の保存は確定時に即時実行されるため、録音都合でデータ保存を遅らせず、確定後も有効な同一試行フォルダへ終了マーカーを追記する。
- macOS Editor／Standalone の Play 中かつ実験者 Role のみ。2D のローカル AudioSource を使用し、有効な AudioListener がない場合は再生中だけ作る。Room 通知や Quest への再生指示は発行しない。Mac 内蔵スピーカーは macOS の出力先設定で選ぶ。
- 外部素材なし。開始音は 800、1000 Hz の2パルス（約0.25秒）、終了音は1200、1000、800 Hz の3パルス（約0.41秒）。両方とも各パルス90 ms、オンセット間隔160 ms、8 ms の振幅ランプ付きで、波形のピーク振幅は0.18。方式による差はない。実際の音量は Mac の設定と設置環境で確認する。
- UTC、Stopwatch、DSP を近接して取得し、`PlayScheduled` を使って DSP 上で200 ms 以上先に予約する。DSP がクリップ終端とバッファ余裕を通過した時点で保存キューへ積む。DSP の進行は物理スピーカーからの音や録音への収録の確認には使えない。
- 再生中は開始・再準備を保留する。再生不能や検出した中断は UI に表示し、保存対象にしない。音が部分的に出た後に中断と判定される可能性があるため、再取得したときは録音に予備の波形が残りうる。保存に失敗した場合は既存の保存再試行で同じ観測を保存し、音を再生しない。
- 受領した観測に Session ID・Epoch・ID を固定する。現 Logger で準備した試行だけ取得できる。再接続で再生中のマーカーは中断し、同じ試行を維持できた場合は保存済みマーカーの状態を保持する。再準備で UI の状態を消去し、別試行に引き継がない。

## 4. 変更ファイル

| ファイル | 変更 |
|---|---|
| `Assets/Scripts/ExperimentLogger.cs` | 音生成・再生予約・状態表示用 API・保存キューへの登録 |
| `Assets/Scripts/ExperimentCsvLogStore.cs` | 既存の時刻起点・試行フォルダを使う同期 CSV 保存 |
| `Assets/Scripts/ExperimentLobbyController.cs`、`Assets/Scripts/ExperimentSessionManager.cs` | 同期音の再生中に Start／Reset を保留 |
| `Assets/Scripts/SessionResetUI.cs` | 開始・終了同期ボタンと保存状態、録音案内 |
| `Assets/Editor/ExperimentLoggerVerification.cs` | 架空データによる保存検証 |
| `docs/audio-sync-implementation.md` | 本報告 |

## 5. 同期ログ仕様と架空例

`audio_sync.csv` は試行フォルダに初回保存時に作る。UTF-8 BOM、既存 CSV と同じ引用・改行規則、ヘッダーの後に最大2行。重複キーは `session_id + session_epoch + event_type` から作る `marker_id`。同一観測の再試行は追加行を作らない。保存時には `phase_events.csv` に同じ Session ID・Epoch・観測実行の準備完了または最終確定があることを照合する。

`observed_time_utc` と `session_elapsed_seconds` は DSP 時計のサンプリング付近の観測値。各 `estimated_onset_*` はこの観測値に `scheduled_dsp_seconds - sampled_dsp_seconds` を加えた推定オンセット。秒は小数点以下6桁で書く。これは測定精度の保証ではない。`dsp_window_elapsed` は予約した DSP 再生区間の終了を観測した状態。ファイルがない、または一方の行がない試行もありうる。

```csv
"schema_version","session_id","session_epoch","event_type","marker_id","observer_run_id","observed_time_utc","session_elapsed_seconds","sampled_dsp_seconds","scheduled_dsp_seconds","estimated_onset_utc","estimated_onset_elapsed_seconds","playback_status"
"1","fictional-session","7","AUDIO_SYNC_START","fictional-session:7:AUDIO_SYNC_START","fictional-run","2026-12-06T03:00:02.0000000+00:00","2.000000","10.000000","10.200000","2026-12-06T03:00:02.2000000+00:00","2.200000","dsp_window_elapsed"
"1","fictional-session","7","AUDIO_SYNC_END","fictional-session:7:AUDIO_SYNC_END","fictional-run","2026-12-06T03:07:02.0000000+00:00","422.000000","430.000000","430.200000","2026-12-06T03:07:02.2000000+00:00","422.200000","dsp_window_elapsed"
```

## 6. 実験者の操作手順

1. 試行を準備し、Mac の出力先を使用するスピーカーに合わせる。Unity Editor で実施する場合は Game ビューの音声ミュートも確認する。
2. 外部録音を開始し、画面下部の「開始同期音」を押す。「同期マーカー保存済み」を確認して実験を開始する。
3. 最終分類を確定したら、録音を続けたまま必須ログの保存を待つ。「終了同期音」を押し、「同期マーカー保存済み」を確認して録音を停止する。既存のアンケート・次試行の手順に進む。
4. 再生失敗の場合は出力と接続を確認し、同じフェーズ内で再取得する。同期ログ未保存の場合は既存の「保存を再試行する」を使う。マーカー取得は手動で、未取得でも実験フロー自体は続行できる。欠けたマーカーは分析時に欠測として扱う。

## 7. テスト結果

Unity 6000.3.17f1 の隔離コピーで、架空のセッションとオフライン端末を使った。下表は実行した検証。同期については両方式の開始・終了の2行、Session／Epoch／観測実行の一致、時刻換算、同じマーカーの再保存、保存失敗時の既存行の保持、既存フェーズ CSV のバイト一致を確認した。終了確定前、別 Epoch、Logger 再起動後の保存は拒否されることを確認した。オフラインフローでは既存の開始・確定・再接続・再準備も検証した。DSP の進行と画面からの実操作、物理出力はこの検証の対象外。

| 検証 | 結果 |
|---|---:|
| ExperimentLoggerVerification | 58 項目成功（同期保存14項目を含む） |
| ExperimentResultVerification | 78 項目成功 |
| AnswerLoggingVerification | 378 項目成功 |
| ExperimentDataManagementVerification | 144 項目成功 |
| ExperimenterUISimplificationVerification | 243 項目成功 |
| ExperimenterControlPanelVerification | 209 項目成功 |

最初の描画なしバッチは既存の画面キャプチャで停止した。グラフィックスを有効にしたバッチで上表の結果を取得した。作業ツリーでは `git diff --check` を通過。Unity CLI の `common-workflows.md` と `build-run-test.md` に沿って隔離コピーを実行した。

## 8. 既存機能・取込への影響

既存リポジトリの検証には `phase_events.csv` のイベント名を列挙して件数まで照合する処理がある。GAS の実行コードはこのリポジトリで確認できず、運用資料には参加者 ID の照合や技術検証扱いの規則が記載されている。このため、既存フェーズ CSV に新しいイベントや列を追加せず、独立した CSV を選択した。GAS の配備済みコードがフォルダ内ファイルを網羅的に検証する場合の挙動は未確認。既存取込の検証では従来の対象ファイルを使い、同期 CSV は分析時に対応付ける。D/R 判定、共同分類、参加者向け制御、回答ログの保存タイミングは従来どおり。

## 9. 実機確認チェックリスト

- [ ] 研究用と分けた Test Room で通常・提案を実施し、各試行で開始前と確定後に Mac のスピーカーからのみ合図が鳴ることを確認する。Quest のスピーカーを個別に確認する。
- [ ] 外部録音で2パルスと3パルスを聞き分け、波形上の第1パルスを一貫して拾えるか確認する。距離、音量、ノイズ、録音アプリの処理設定を実験時に合わせる。
- [ ] 同一試行の両行が、既存ログと同じ Session ID・Epoch・観測実行 ID か確認する。連打、保存エラーの復旧、開始前の再準備、途中中断、再接続、次試行で重複や混入がないことを確認する。
- [ ] スピーカー出力と録音への到達・収録遅延、長時間試行での時計差を測る。可能なら同じ収録系で独立した確認用合図を取得し、補間の残差も測る。
- [ ] 架空の正常終了試行を、実データと分けた GAS 検証環境で取り込み、余分な CSV を含む場合の挙動を確認する。

## 10. CoPlaceAnalysis での時刻変換

試行の Session ID・Epoch・`observer_run_id` を合わせ、同一録音上の開始・終了それぞれの第1パルスの位置を秒で採る。文字起こしが分割・トリミング済みなら、位置と発話時刻を同じ録音原点に換算する。Unity 側の基準は `estimated_onset_elapsed_seconds`。録音位置を `r_start, r_end`、対応する Unity 経過秒を `u_start, u_end` とすると、連続録音の発話位置 `r` は次のように移せる。

```text
unity_elapsed = u_start + (r - r_start) * (u_end - u_start) / (r_end - r_start)
```

`r_end > r_start`、`u_end > u_start` を確認する。逆方向に変換すればカード操作を録音上の位置に重ねられる。片方だけなら `u_marker + (r - r_marker)` とし、時計差未補正として扱う。両方とも欠測、録音の中断・編集、別 Logger 実行の時刻しかない場合は、この式で自動的に整列しない。UTC は試行照合の補足に使い、時計補正の影響を受けるため経過秒を優先する。音声経路の遅延と PC の配置受信遅延が別にあるため、近接する発話と Drop は会話の文脈と併せて確認する。

## 11. 未解決の問題と制約

実スピーカー、Quest、外部録音、時刻誤差の測定と実 GAS 取込は実地確認が必要。ヘッドホンや別の出力先、OS 側ミュート、録音レベル等は Unity の DSP 時刻から検出できない。保存待ちのまま Unity が強制終了すると、既存 Logger と同様にメモリ内キューが失われる場合がある。録音そのもの、話者分離、分析側のコード変更、Google スプレッドシートへの入力は対象外。既存ログ・参加者データへの変更や外部送信は行っていない。
