using System;
using System.Linq;
using TMPro;
using UnityEngine;

// One scene-local owner; command safety remains in the session/lobby/logger APIs.
[DisallowMultipleComponent]
public sealed partial class SessionResetUI : MonoBehaviour
{
    [SerializeField] private TMP_FontAsset japaneseFont;
    private ExperimentSessionManager session;
    private ExperimentParticipantRegistry registry;
    private ExperimentLobbyController lobby;
    private ExperimentLogger logger;
    private FinalAgreementManager agreement;
    private NormalPlacementSync placementMonitor;
    private ProposedRevealCoordinator revealMonitor;
    private IndependentAnswerSubmission submissionMonitor;
    private TMP_Text connectionBadge, phaseHeading, nextStep, recording, monitor, tierCount;
    private GameObject stepCard, tierTable;
    private readonly TMP_Text[] trialLabels = new TMP_Text[2];
    private readonly TMP_Text[] participantLabels = new TMP_Text[2];
    private readonly System.Collections.Generic.Dictionary<string, int> holdPreviouslySeen = new();
    private string holdDisplaySession;
    private readonly TMP_Text[] participantHolds = new TMP_Text[2];
    private readonly TMP_Text[] participantDetails = new TMP_Text[2];
    private readonly RectTransform[] tierRows = new RectTransform[7];
    private readonly TMP_Text[,] tierCards = new TMP_Text[7, 8];
    private static readonly string[] TierKeys = { "A", "B", "C", "D", "E", "Unclassified", "" };
    private float nextMonitorRefresh;
    private bool IsCompleted => agreement != null && agreement.IsBoardConfirmed;
    private bool SaveFailed => IsCompleted && (logger == null || !logger.IsOperational || !string.IsNullOrEmpty(logger.LastError));
    private bool CompletedAndSaved => IsCompleted && logger != null && logger.IsOperational && !logger.IsSaving && logger.UnsavedCount == 0 && string.IsNullOrEmpty(logger.LastError) && logger.AreRequiredAnswersSaved;
    public string PreparationActionLabel => IsCompleted ? (SaveFailed ? "保存を再試行する" : CompletedAndSaved ? "次のセッションを準備する" : "実験データを保存しています") : lobby != null && lobby.IsExperimentStarted ? "実験を中断する" : "新規セッションを準備する";
    private GameObject canvasRoot, controls, dialog;
    private UnityEngine.UI.Button resetButton, confirmButton, startButton, audioSyncButton;
    private TMP_Text status, prompt, current, data, draft, reason, details;
    private string displayedSession, lastRequestedSession, confirmationSession, confirmationConnections, confirmationDraft, message = "";
    private long confirmationEpoch;
    private bool collapsed, showDetails, confirmingRetry;
    private GameObject detailRoot;
    private TMP_Text warning, holdWarning, detailPath, detailSave, detailPairHeading;
    private UnityEngine.UI.Button abortButton;
    private ExperimentDataManagementUI dataManagementUI;
    public bool IsConfirmationOpen { get; private set; }
    public string StatusMessage => message;
    private bool IsAdmin => !Application.isMobilePlatform && registry != null && registry.IsLocalExperimenter;
    public bool CanReset => IsAdmin && registry.Network != null && registry.Network.IsReady && session != null && !session.IsResettingSession && (!IsCompleted || CompletedAndSaved) && logger != null && logger.IsOperational && !logger.IsAudioSyncPlaying && logger.LastError == "" && logger.UnsavedCount == 0;
    private string Connections => registry.Network == null || !registry.Network.IsReady ? "" : string.Join(",", registry.Network.GetAliveClients(includeStealthClients: true).OrderBy(x => x).Select(x => x + ":" + registry.Network.GetClientVariable(ExperimentParticipantRegistry.RoleVariable, x)));
    private string DraftKey => session.DraftMode + ":" + session.DraftCardSetId + ":" + session.DraftExpectedParticipants + ":" + logger?.Data.DraftSignature;
    public void Configure(ExperimentSessionManager manager, ExperimentParticipantRegistry roles)
    { session = manager; registry = roles; lobby = manager.Lobby; logger = manager.GetComponent<ExperimentLogger>(); var roots = manager.gameObject.scene.GetRootGameObjects();
        agreement = roots.SelectMany(o=>o.GetComponentsInChildren<FinalAgreementManager>(true)).SingleOrDefault();
        placementMonitor = roots.SelectMany(o=>o.GetComponentsInChildren<NormalPlacementSync>(true)).SingleOrDefault();
        revealMonitor = roots.SelectMany(o=>o.GetComponentsInChildren<ProposedRevealCoordinator>(true)).SingleOrDefault();
        submissionMonitor = roots.SelectMany(o=>o.GetComponentsInChildren<IndependentAnswerSubmission>(true)).SingleOrDefault();
    }
    public void RequestConfirmation()
    {
        if (!CanReset || IsConfirmationOpen) return;
        confirmingRetry = logger.Data.PairLocked && !IsCompleted;
        confirmationSession = session.CurrentSessionId; confirmationEpoch = session.SessionEpoch;
        confirmationConnections = Connections; confirmationDraft = DraftKey; IsConfirmationOpen = true; Refresh();
    }
    public void CancelReset() { IsConfirmationOpen = false; message = "新規準備を取り消しました"; Refresh(); }
    private bool ConfirmationValid => CanReset && confirmationSession == session.CurrentSessionId && confirmationEpoch == session.SessionEpoch && confirmationConnections == Connections && confirmationDraft == DraftKey;
    public void ConfirmReset()
    {
        if (!IsConfirmationOpen) return;
        bool valid = ConfirmationValid; IsConfirmationOpen = false;
        if (!valid) { message = "接続・セッション・設定が変わったため取り消しました"; Refresh(); return; }
        message = "前回の実験データを確認・保存中";
        if (confirmingRetry && !logger.Data.AuthorizeRetry())
        { message = "再準備できる試行を確認してください"; Refresh(); return; }
        if (!session.ResetSession()) { logger.Data.ClearRetry(); message = "準備要求に失敗しました。保存状態と詳細を確認してください"; }
        else { lastRequestedSession = confirmationSession; message = "準備要求を受け付けました"; }
        Refresh();
    }
    private void Update() => Refresh();
    // A computed presentation, never a second experiment state machine.
    public string NextAction
    {
        get
        {
            if(session.IsResettingSession)return "sync";
            if(logger==null || !logger.IsOperational)return "unavailable";
            if(logger.LastError!="")return "retry";
            ObserveWorkflow();
            if (Research && workflowSuspended) return "paused";
            if(IsCompleted && !CompletedAndSaved)return "saving";
            if(!IsCompleted && lobby!=null && lobby.HasStartRequestedOrStarted)return lobby.IsExperimentStarted?"running":"starting";
            if (IsCompleted && logger.Data.PairLocked)
            {
                var applied = logger.Data.Applied;
                if (applied.plan.trialOrder == 2 && !logger.Data.HasSavedFirstTrial()) return "review";
                return ResearchEndAction();
            }
            if(!session.HasAppliedSettings || !logger.IsPreparedInCurrentRun || session.HasDraftChanges || logger.Data.HasDraftChanges || IsCompleted) return "prepare";
            if(lobby!=null && lobby.CanStart)return Research ? ResearchStartAction() : "start";
            if(logger.Data.Applied?.plan.experimentType!="Test" && logger.Data.StartBlockReason!="")return "binding";
            return "waiting";
        }
    }
    internal void PerformNextActionForStart() { if (NextAction == "start") PerformNextAction(); }
    public void PerformNextAction()
    {
        if(!IsAdmin || IsConfirmationOpen || (omissionDialog != null && omissionDialog.activeSelf) || (logger != null && logger.IsAudioSyncPlaying))return;
        string action = NextAction;
        if (PerformWorkflowAction(action)) { Refresh(); return; }
        switch(action)
        {
            case "retry": RetrySave();break;
            case "prepare": RequestConfirmation();break;
            case "second": if(logger.Data.PrepareSecondDraft())RequestConfirmation();else message="1回目の正常終了・保存完了を確認してください";break;
            case "pair":
                if (logger.Data.ClosePair())
                {
                    logger.Data.SuggestNewPair(logger.Data.Draft.experimentType);
                    message = "ペア終了。次のセッションを準備するとQuestを初期化します。";
                }
                break;
            case "start": lobby.StartExperiment();break;
            case "binding": var field=controls.transform.Find("ExperimentDataManagement/Device1");if(field!=null)field.GetComponent<TMP_Dropdown>().Show();message="本人と端末を照合して、下の端末選択欄から確認登録してください";break;
        }
        Refresh();
    }
    public void Refresh()
    {
        try { RefreshCore(); }
        catch(Exception e)
        {
            if(warning!=null)warning.text="実験情報を読み取れません。進行を止めて保存先・メタデータを確認してください。\n"+e.Message;
            if(resetButton!=null)resetButton.interactable=false;
            if(startButton!=null)startButton.interactable=false;
            if(abortButton!=null)abortButton.interactable=false;
            if(audioSyncButton!=null)audioSyncButton.interactable=false;
            IsConfirmationOpen=false;if(dialog!=null)dialog.SetActive(false);
        }
    }
    private void RefreshCore()
    {
        if (!IsAdmin) IsConfirmationOpen = false;
        if (IsConfirmationOpen && !ConfirmationValid) { IsConfirmationOpen = false; message = "接続・セッション・設定が変わったため取り消しました"; }
        if (IsAdmin && canvasRoot == null) Build();
        if (canvasRoot == null) return;
        canvasRoot.SetActive(IsAdmin); if (!IsAdmin) return;
        if (lastRequestedSession != null && !session.IsResettingSession && session.CurrentSessionId != lastRequestedSession) { message = "新しいセッションの同期が完了しました"; lastRequestedSession = null; }
        if (displayedSession != session.CurrentSessionId) { displayedSession = session.CurrentSessionId; message = session.IsResettingSession ? "新しいセッションの通知を受信しました" : ""; }
        controls.SetActive(!collapsed && !showDetails); detailRoot.SetActive(showDetails && !collapsed);
        monitor.transform.parent.gameObject.SetActive(!showDetails || collapsed);
        var d=logger!=null?logger.Data.Draft:new ExperimentDataPlan();var m=logger!=null?logger.Data.Applied:null;
        string action=NextAction;
        string title="",guide="";
        switch(action)
        {
            case "sync":title="セッションを準備しています";guide=session.PreparationStatus;break;
            case "unavailable":title="記録機能を確認してください";guide="ログ記録機能が無効です。詳細設定を確認してください";break;
            case "retry":title="保存を再試行する";guide="保存に失敗しました。次の試行へ進めません。保存先を確認して再試行してください";break;
            case "saving":title="データを保存しています";guide="結果が確定しました。保存完了までお待ちください";break;
            case "running":title=CurrentPhase;guide=agreement != null && agreement.IsAgreementPhase
                ? "右側のTier表と参加者の同意状態を確認してください。"
                : "右側の提出人数と公開状態を確認してください。";break;
            case "starting":title="実験開始を同期しています";guide="参加者のQuestへ開始を通知しています";break;
            case "survey":title="アンケートの回答完了を確認する";guide=m?.plan.trialOrder==2?"録音を停止し、作業後・実験終了後アンケートを案内してください。":"録音を停止し、作業後アンケートを案内してください。";break;
            case "second":title="2回目の実験を準備する";guide="休憩を案内してください。再開できることを確認し、同じペアの2回目を準備してください。";break;
            case "review":title="1回目の記録を確認してください";guide="2回目は終了・保存済みです。1回目の正常終了・保存記録がありません。詳細設定から不足する試行を準備してください";break;
            case "pair":title="ペアを終了する";guide="両試行の保存と回答確認が完了しました。次のID候補を表示します。Questの初期化は次のセッションの準備確定時です。";break;
            case "start":title="実験を開始する";guide=ExperimentLogger.SupportsAudioSync
                ? (Research ? "収録の確認と開始同期音の工程が完了しました。" : "説明 → 録音開始 → 開始同期音 → 実験開始")
                : "参加者への説明が済んだら、スマートフォンで録音を開始してから実験を開始してください。";break;
            case "binding":title="参加者の端末を確認する";guide="参加者と使用端末の対応を確認してください。下の端末欄で選択・確認登録します";break;
            case "paused":title="進行を中断しています";guide="続行の可否を判断してください。詳細設定から中断状態を解除するか、未完了試行を再準備できます。";break;
            case "waiting":title="参加者の準備を待っています";guide=lobby!=null?lobby.StartBlockReason:"接続を確認してください";break;
            default:title="次のセッションを準備する";guide=d.experimentType=="Test"?"実験方式・カードセット・参加人数を選択して準備してください":"IDと割り当てを実験計画と照合してください。準備を確定するとQuestを初期化します。";break;
        }
        resetButton.GetComponentInChildren<TMP_Text>().text=title;
        string validation=d.Validate(session.DraftExpectedParticipants,session.DraftMode,session.DraftCardSetId);
        resetButton.interactable=!IsConfirmationOpen && (action=="start" || action=="survey" || action=="binding" || action=="retry" && logger.IsOperational || action=="pair" && CompletedAndSaved || (action=="prepare"||action=="second") && CanReset && (action=="second"||validation==""));
        int surveyStage = SurveyStage(action, TrialOrder);
        var workflowText = WorkflowText(action, surveyStage);
        bool workflowAction = workflowText.title != null;
        if (workflowAction)
        {
            title = workflowText.title;
            guide = workflowText.guide;
            if (surveyStage >= 0 && surveySlot < ResearchCount)
                title = ParticipantAt(surveySlot) + " の提出を確認した";
            resetButton.GetComponentInChildren<TMP_Text>().text = title;
            resetButton.interactable = !IsConfirmationOpen &&
                (surveyStage < 0 || surveyChecks[surveyStage,surveySlot] == null) &&
                (action != "audioStart" && action != "audioEnd" || logger.CanCaptureAudioSync(action == "audioEnd"));
            if ((action == "audioStart" || action == "audioEnd") && !resetButton.interactable)
                guide = logger.IsAudioSyncPlaying ? "同期音の再生・保存を待っています" :
                    "同期音を取得できません。接続と実験者Macの状態を確認してください。例外は詳細設定から記録します。";
        }
        if (logger != null && logger.IsAudioSyncPlaying) resetButton.interactable = false;
        confirmButton.interactable=ConfirmationValid;
        // Kept as a hidden API-compatible control; there is only one primary action.
        startButton.interactable=lobby!=null && lobby.CanStart && !IsConfirmationOpen && action == "start";
        startButton.gameObject.SetActive(false);
        abortButton.gameObject.SetActive(false);
        abortButton.interactable=false;
        detailRoot.transform.Find("SafeReset").GetComponent<UnityEngine.UI.Button>().interactable=
            CanReset && !IsConfirmationOpen && (!logger.Data.PairLocked || !IsCompleted);
        bool connected = lobby != null && lobby.IsConnected;
        int expected = m?.expectedParticipantCount ?? session.DraftExpectedParticipants;
        connectionBadge.text = (connected ? "接続済み" : "未接続") + $"　{lobby?.ConnectedParticipants ?? 0} / {expected}人";
        connectionBadge.color = connected ? new Color32(125, 230, 187, 255) : new Color32(255, 183, 133, 255);
        bool settingPair = !logger.Data.PairLocked && action == "prepare";
        var shownPlan = settingPair ? d : m?.plan ?? d;
        current.text = (settingPair ? "次回候補（未適用）　" : "適用中　") + TypeName(shownPlan.experimentType) + "　" + shownPlan.allocationGroup + "\n" +
            (string.IsNullOrEmpty(shownPlan.pairId) ? "ペア未設定" : "ペア " + shownPlan.pairId) +
            (string.IsNullOrEmpty(shownPlan.participant1Id) ? "" : "　" + shownPlan.participant1Id +
                (string.IsNullOrEmpty(shownPlan.participant2Id) ? "" : " / " + shownPlan.participant2Id));
        RenderTrials(shownPlan, settingPair ? null : m);
        phaseHeading.text = action == "paused" ? "進行中断" : workflowAction ? WorkflowHeading(action, surveyStage) :
            settingPair ? (logger.Data.PairClosed ? "前ペア終了・次ペア準備前" : "ペア設定") :
            action == "start" ? "開始可能・Quest画面を目視確認" : action == "survey" ? "アンケート待ち" : action == "retry" ? "保存エラー" : CurrentPhase;
        nextStep.text = action == "running" ? "次のステップ\n" +
            (agreement != null && agreement.IsAgreementPhase ? "全員の同意 → 結果保存" :
                revealMonitor != null && revealMonitor.HasRevealed ? "共同分類の開始を待つ" : "全員の提出 → 同時公開") :
            action == "survey" ? "次のステップ\n回答完了を確認 → " + (m?.plan.trialOrder == 2 ? "ペア終了" : "2回目の準備") :
            "次のステップ\n" + title;
        recording.text = action == "start" ? "録音を開始してください" :
            action == "running" ? "録音を継続してください" : IsCompleted ? "録音を停止してください" : "";
        bool showAudioSync = !Research && ExperimentLogger.SupportsAudioSync && logger != null && logger.IsPreparedInCurrentRun &&
            (IsCompleted || !lobby.HasStartRequestedOrStarted);
        audioSyncButton.gameObject.SetActive(showAudioSync);
        audioSyncButton.interactable = showAudioSync && !IsConfirmationOpen && logger.CanCaptureAudioSync(IsCompleted);
        if (showAudioSync)
        {
            audioSyncButton.GetComponentInChildren<TMP_Text>().text = IsCompleted ? "終了同期音" : "開始同期音";
            recording.text = IsCompleted
                ? (logger.HasAudioSync(true) ? "録音を停止してください" : "終了同期音まで録音を継続")
                : (logger.HasAudioSync(false) ? "録音を継続してください" : "録音開始後に開始同期音");
        }
        resetButton.gameObject.SetActive(workflowAction || action == "prepare" || action == "binding" || action == "start" ||
            action == "retry" || action == "survey" || action == "second" || action == "pair");
        bool rebind = Research && !IsCompleted && lobby.IsExperimentStarted && logger.Data.NeedsBindingConfirmation &&
            (action == "running" || action == "paused");
        bool showSetup = settingPair || action == "binding" || rebind;
        tierTable.SetActive(!showSetup || d.experimentType == "Test");
        stepCard.SetActive(!showSetup && !Research);
        RenderSurvey(action);
        omissionButton.gameObject.SetActive(!workflowSuspended);
        omissionButton.interactable = CanRecordOmission(action);
        resumeButton.gameObject.SetActive(workflowSuspended);
        if (Time.unscaledTime >= nextMonitorRefresh || !Application.isPlaying)
        {
            RenderMonitor(settingPair ? null : m, settingPair);
            nextMonitorRefresh = Time.unscaledTime + .2f;
        }
        status.text=showSetup && action=="prepare" && validation!="" ? validation :
            showAudioSync && IsCompleted && !logger.HasAudioSync(true) && (action == "survey" || action == "prepare")
                ? "終了同期音を取得してから録音を停止してください" : guide;
        reason.gameObject.SetActive(!showSetup && !workflowAction);
        reason.text=action=="prepare" && validation!=""?validation:message;
        draft.text="次回設定（"+(session.HasDraftChanges || logger!=null && logger.Data.HasDraftChanges?"未適用の候補":"現在と一致")+"） ／ "+TypeName(d.experimentType)+"　"+Mode(session.DraftMode)+"　セット "+session.DraftCardSetId+"　"+session.DraftExpectedParticipants+"人";
        data.text=logger==null?"ログ記録機能がありません":(settingPair && IsCompleted ? "前回結果 " : "結果 ")+(IsCompleted?"確定済み":"未確定")+"　／　ログ保存 "+logger.SaveStatus+"　／　未保存 "+logger.UnsavedCount+"件";
        if (Research)
        {
            string required = logger.LastError != "" ? "保存失敗" : !IsCompleted ? "結果確定前" :
                CompletedAndSaved ? "保存済み" : "保存待ち";
            data.text = "必須ログ " + required + "　／　未保存 " + logger.UnsavedCount + "件" +
                "　／　開始音 " + MarkerLabel(false) + "　終了音 " + MarkerLabel(true);
        }
        else if (showAudioSync) data.text += "　／　" + logger.AudioSyncStatus(IsCompleted);
        string problem=logger==null?"ログ記録機能がありません":!logger.IsOperational?"ログ記録機能が無効です":logger.LastError!=""?"保存に失敗しています。保存先を確認して再試行してください（詳細設定にエラー内容）":logger.IndexWarning!=""?"セッション一覧の更新失敗：ログ管理から再構築してください":"";
        if(lobby!=null && !lobby.IsConnected)problem="接続が切れています。参加者のQuestと実験者PCの接続を確認してください。\n"+problem;
        else if(lobby!=null && lobby.IsExperimentStarted && lobby.ConnectedParticipants!=session.AppliedExpectedParticipants)problem="参加者の接続台数が変わりました。接続と本人・端末の対応を確認してください。\n"+problem;
        else if(session.LastFailure!="")problem="準備・同期に問題があります。詳細設定を確認してください。\n"+problem;
        if (rebind) problem = "端末照合が失効しました。同じ本人・端末を確認して再登録してください。　" + problem;
        if (logger.UnresolvedPlacementCount > 0)
            problem = $"操作者未解決 {logger.UnresolvedPlacementCount}件（現セッション）　" + problem;
        if (Research && (recordingStartOmission != null || recordingStopOmission != null))
            problem += "　収録例外あり（開始 " + (recordingStartOmission ?? "—") + "／停止 " + (recordingStopOmission ?? "—") + "）";
        if (Research && (logger.CardObservationInterrupted || (lobby.IsExperimentStarted && !logger.IsPreparedInCurrentRun)))
            problem += "　カード操作ログの観測中断。配置表示は操作ログの完全性を保証しません。";
        if (Research && (action == "audioStart" || action == "audioEnd") && !logger.IsAudioSyncPlaying)
        {
            string state = logger.AudioSyncStatus(action == "audioEnd");
            if (state != "同期マーカー未取得") problem += "　" + state;
        }
        holdWarning.text = logger?.HoldObservationWarning ?? "";
        warning.text=problem.Replace("\n", "　").Trim();
        draft.gameObject.SetActive(settingPair || action == "second");
        foreach(string type in new[]{"Test","Pilot","Main"})
        {var b=controls.transform.Find(type).GetComponent<UnityEngine.UI.Button>();b.gameObject.SetActive(settingPair);b.interactable=settingPair && !session.IsResettingSession && !IsConfirmationOpen;b.GetComponent<RoundedPanelGraphic>().color=d.experimentType==type?ExperimenterUIColors.Accent:ExperimenterUIColors.Control;}
        foreach(string selection in new[]{"Normal","Proposed","SetA","SetB","One","Two"})
        {var child=controls.transform.Find(selection);child.gameObject.SetActive(settingPair && d.experimentType=="Test");child.GetComponent<UnityEngine.UI.Button>().interactable=!session.IsResettingSession && !IsConfirmationOpen;
            bool selected=selection=="Normal"?session.DraftMode==ExperimentManager.ExperimentMode.Normal:selection=="Proposed"?session.DraftMode==ExperimentManager.ExperimentMode.Proposed:selection=="SetA"?session.DraftCardSetId=="A":selection=="SetB"?session.DraftCardSetId=="B":selection=="One"?session.DraftExpectedParticipants==1:session.DraftExpectedParticipants==2;
            child.GetComponent<RoundedPanelGraphic>().color=selected?ExperimenterUIColors.Accent:ExperimenterUIColors.Control;
        }
        dataManagementUI?.SetVisible(!collapsed && !showDetails && ((d.experimentType!="Test" && settingPair) || action=="binding" || rebind));
        if(showDetails) dataManagementUI?.Refresh();
        details.text = "Session ID　" + session.CurrentSessionId + "　／　Epoch " + session.SessionEpoch +
            "\n準備状態　" + session.PreparationStatus +
            $"\n確認応答　{session.AcknowledgedCount} / {session.SyncTargetCount}　　初期化済み参加者 {session.InitializedParticipants}人" +
            "\n" + string.Join("\n", registry.ParticipantClientNos.Take(2).Select(client => "端末 " + client + "　" + PeerPreparationStatus(client, m))) +
            "\n説明画面への復帰は各Questで目視してください。";
        string path = CurrentDirectory;
        detailPath.text = path.Length > 66 ? path.Substring(0, 17) + "…" + path.Substring(path.Length - 48) : path;
        detailPairHeading.text = logger.Data.PairLocked ? "ペア設定　固定中" : "次回のペア設定";
        bool canChangeCount = !logger.Data.PairLocked && !session.IsResettingSession && !IsConfirmationOpen;
        detailRoot.transform.Find("ControlledOne").GetComponent<UnityEngine.UI.Button>().interactable = canChangeCount;
        detailRoot.transform.Find("ControlledTwo").GetComponent<UnityEngine.UI.Button>().interactable = canChangeCount;
        detailSave.text = !string.IsNullOrEmpty(logger.LastError) ? "保存エラー　" + logger.LastError :
            !string.IsNullOrEmpty(session.LastFailure) ? "準備エラー　" + session.LastFailure :
            "保存状態　" + logger.SaveStatus + "　／　未保存 " + logger.UnsavedCount + "件";
        detailSave.color = !string.IsNullOrEmpty(logger.LastError) || !string.IsNullOrEmpty(session.LastFailure)
            ? new Color32(255,183,133,255) : new Color32(139,228,204,255);
        dialog.SetActive(IsConfirmationOpen);
        if (IsConfirmationOpen) prompt.text="設定を確認してセッションを準備しますか？\n次回："+TypeName(d.experimentType)+" ／ "+Mode(session.DraftMode)+" ／ セット "+session.DraftCardSetId+" ／ "+session.DraftExpectedParticipants+"人\n"+
            (d.experimentType=="Test"?"ID・端末対応登録は不要です。":"ペア "+d.pairId+"　参加者 "+d.participant1Id+" / "+d.participant2Id+"\n"+d.allocationGroup+"　"+d.trialOrder+"回目（ID・割り当てを確認してください）")+"\n保存済みデータは保持されます。"+(IsCompleted?"分類作業は正常に終了しています。":lobby!=null && lobby.IsExperimentStarted?"進行中の実験を中断します。":"")+"\n確定するとQuestを初期化します。両端末の説明画面を目視してください。実験開始は手動です。";
        if (IsConfirmationOpen && showAudioSync && IsCompleted && !logger.HasAudioSync(true))
            prompt.text += "\n終了同期音は未取得です。取得する場合は取消を押してください。";
    }

    private string PeerPreparationStatus(int client, ExperimentDataStore.Metadata applied)
    {
        var network = registry.Network;
        if (network == null || !network.IsReady || !network.GetAliveClients(includeStealthClients:true).Contains(client)) return "未接続";
        bool ack = session.HasClientAcknowledged(client);
        bool idle = ack && SessionVariableTransport.GetClientVariable(network, session, "experimentState", client) == "Idle";
        string binding = applied?.plan.experimentType == "Test" ? "本人照合対象外" :
            logger.Data.TryResolveParticipant(client, out string id) ? id + " 本人照合済み" : "本人照合待ち";
        return (ack ? "現Session ACK済み" : "現Session ACK待ち") + "　" + (idle ? "Idle" : "Idle未確認") + "　" + binding;
    }
    private void RenderTrials(ExperimentDataPlan plan, ExperimentDataStore.Metadata applied)
    {
        for (int i = 0; i < trialLabels.Length; i++)
        {
            var label = trialLabels[i];
            int order = i + 1;
            bool test = plan.experimentType == "Test";
            label.transform.parent.gameObject.SetActive(!test || i == 0);
            var trial = plan.Copy();
            trial.trialOrder = order;
            string condition = trial.TryCondition(out var mode, out var set) && !test
                ? Mode(mode) + " " + set : Mode(session.DraftMode) + " " + session.DraftCardSetId;
            bool active = applied?.plan.trialOrder == order;
            bool saved = active ? CompletedAndSaved :
                applied?.plan.trialOrder == 2 && order == 1 && logger.Data.HasSavedFirstTrial();
            label.text = (test ? "動作確認" : order + "回目") + "　" + condition + "\n" +
                (saved ? active ? "現在の試行・保存完了" : "保存完了" : active ? "現在の試行" : "準備前");
            label.transform.parent.GetComponent<RoundedPanelGraphic>().color = active
                ? new Color32(22, 89, 92, 255) : saved ? new Color32(25, 66, 57, 255) : ExperimenterUIColors.Control;
        }
    }

    private void RenderMonitor(ExperimentDataStore.Metadata applied, bool settingPair)
    {
        if (holdDisplaySession != session.CurrentSessionId)
        {
            holdPreviouslySeen.Clear();
            holdDisplaySession = session.CurrentSessionId;
        }
        var network = registry.Network;
        bool connected = network != null && network.IsReady;
        var alive = connected ? network.GetAliveClients(includeStealthClients:true) : Array.Empty<int>();
        var clients = registry.ParticipantClientNos.Where(alive.Contains).ToArray();
        var identities = new[] { applied?.plan.participant1Id, applied?.plan.participant2Id };
        var bindings = clients.ToDictionary(client => client, client =>
            logger.Data.TryResolveParticipant(client, out var id) ? id : "");
        bool proposed = !settingPair && session.SessionMode == ExperimentManager.ExperimentMode.Proposed;
        int submitted = 0;
        for (int i = 0; i < participantLabels.Length; i++)
        {
            var id = identities[i];
            bool visible = i < (applied?.expectedParticipantCount ?? session.DraftExpectedParticipants);
            participantLabels[i].transform.parent.gameObject.SetActive(visible);
            int client = string.IsNullOrEmpty(id) ? clients.ElementAtOrDefault(i) :
                clients.FirstOrDefault(number => bindings[number] == id);
            bool synced = !settingPair && client > 0 && session.HasClientAcknowledged(client);
            string bound = string.IsNullOrEmpty(id) || client == 0 ? "本人確認待ち" : "本人確認済み";
            if (applied?.plan.experimentType == "Test") bound = "本人確認対象外";
            bool didSubmit = synced && proposed && lobby.IsExperimentStarted &&
                submissionMonitor != null && submissionMonitor.GetSubmissionId(client) != null;
            if (didSubmit) submitted++;
            string consent = !synced ? "同意 未同期" : agreement != null && agreement.IsAgreementPhase
                ? agreement.IsParticipantReady(client) ? "同意済み" : "同意待ち" : "同意対象外";
            participantLabels[i].text = (string.IsNullOrEmpty(id) ? $"参加者 {i+1}" : id) +
                (client > 0 ? "　接続中" : connected ? "　端末未照合／切断中" : "　未接続");
            participantDetails[i].text = (client > 0 ? $"端末番号 {client}" : "端末番号 未確認") + "　" + bound + "　" + (synced ? "ACK済み" : "ACK未確認") + "\n" +
                (!lobby.IsExperimentStarted && client > 0 ? PeerPreparationStatus(client, applied) :
                    (proposed ? (didSubmit ? "提出済み" : synced ? "提出待ち" : "提出 未同期") + "　" : "") + consent);
            participantHolds[i].text = "保持観測 " + (!connected ? "切断" : client == 0 ? (clients.Length == 0 || (holdPreviouslySeen.TryGetValue(id ?? "", out var formerClient) && !alive.Contains(formerClient)) ?
                    "切断" : "端末未照合") : logger.HoldMonitorText(client));
            if (client > 0 && !string.IsNullOrEmpty(id)) holdPreviouslySeen[id] = client;
        }

        bool shared = connected && !session.IsResettingSession && agreement != null &&
            (agreement.IsAgreementPhase || IsCompleted) && session.IsLocalInitialized && placementMonitor != null;
        monitor.text = (settingPair ? "ペア設定中" : CurrentPhase) + (proposed ? $"　提出 {submitted}/{session.AppliedExpectedParticipants}人　" +
            (revealMonitor != null && revealMonitor.HasRevealed ? "公開済み" : "未公開") : "") +
            (!connected ? "　未接続" : session.IsResettingSession || !session.IsLocalInitialized ? "　未同期" : "");
        var lists = TierKeys.Select(_ => new System.Collections.Generic.List<string>()).ToArray();
        int total = placementMonitor?.CardIds.Count ?? 0;
        if (shared)
            foreach (string key in placementMonitor.CardIds.OrderBy(id => id))
            {
                string tier = IsCompleted ? agreement.GetFinalTier(key) :
                    SessionVariableTransport.Decode(session, network.GetGlobalVariable("normalPlacement_" + key));
                int row = Array.IndexOf(TierKeys, tier);
                var face = placementMonitor.GetCard(key)?.GetComponent<PilotCardFace>();
                string name = face?.EventName?.text;
                lists[row < 0 ? 6 : row].Add(string.IsNullOrEmpty(name) ? key : key + " " + name);
            }
        tierCount.text = !shared ? "共同分類の同期を待っています" : $"分類済み　{lists.Take(5).Sum(list => list.Count)} / {total}枚";
        float y = -66;
        for (int row = 0; row < TierKeys.Length; row++)
        {
            var area = tierRows[row];
            int count = lists[row].Count;
            int lines = Mathf.Max(1, (count + 3) / 4);
            float height = lines * 43 + 7;
            area.anchoredPosition = new Vector2(18, y);
            area.sizeDelta = new Vector2(area.sizeDelta.x, height);
            y -= height + 5;
            for (int i = 0; i < 8; i++)
            {
                var tile = tierCards[row,i];
                tile.transform.parent.gameObject.SetActive(i < count || i == 0);
                if (i < count) tile.text = lists[row][i];
                else if (i == 0) tile.text = "—";
            }
        }
    }
    static string TypeName(string type)=>type=="Main"?"本実験（Main）":type=="Pilot"?"予備実験（Pilot）":"動作確認（Test）";
    private void SelectType(string type)
    {
        if(logger==null || logger.Data.PairLocked)return;
        if(type==logger.Data.Draft.experimentType)return;
        if(type=="Test"){var d=logger.Data.Draft;d.experimentType=type;logger.Data.SetDraft(d);}
        else message=logger.Data.SuggestNewPair(type)?"IDとG1は候補です。研究計画と照合して確認してください":logger.Data.LastError;
    }
    private string CurrentPhase => session.IsResettingSession ? "準備・同期中" : IsCompleted ? "結果確定" :
        lobby == null || !lobby.IsExperimentStarted ? "開始待ち" :
        agreement != null && agreement.IsAgreementPhase ? "共同分類中" :
        revealMonitor != null && revealMonitor.HasRevealed ? "公開済み・共同分類準備中" : "独立回答中";
    public static string Mode(ExperimentManager.ExperimentMode mode) => mode == ExperimentManager.ExperimentMode.Normal ? "通常方式" : "提案方式";
    public static string Phase(string value) { switch (value) { case "Idle": return "待機中"; case "Answering": return "回答中"; case "WaitingForAnswers": return "回答待ち"; case "Revealed": return "回答公開済み"; case "Discussion": return "共同分類中"; case "Confirmed": return "確定済み"; default: return "未確認"; } }
    private static string Short(string value) => string.IsNullOrEmpty(value) ? "未作成" : value.Substring(0, Math.Min(12, value.Length)) + "…";
    private void Select(ExperimentManager.ExperimentMode? mode = null, string set = null, int? count = null)
    { if(!session.SetDraft(mode ?? session.DraftMode,set ?? session.DraftCardSetId,count ?? session.DraftExpectedParticipants))message="Pilot／Mainの方式・セットは割当と試行順序から決まります"; }
    private void RetrySave() { if (IsAdmin && logger != null) { message = logger.RetrySave() ? "保存の再試行が完了しました" : "保存できませんでした。詳細を確認してください"; Refresh(); } }
    private void OpenFolder() { if (!IsAdmin || logger == null) return; try { if (System.IO.Directory.Exists(logger.OutputDirectory)) Application.OpenURL(new Uri(logger.OutputDirectory + System.IO.Path.DirectorySeparatorChar).AbsoluteUri); else message = "保存先は最初の保存成功時に作成されます"; } catch { message = "保存先を開けません。パスをコピーして確認してください"; } }
    private void OnDisable() { IsConfirmationOpen = false; if (canvasRoot != null) canvasRoot.SetActive(false); }
    private void OnDestroy() { ClearQr(); if (canvasRoot != null) { if (Application.isPlaying) Destroy(canvasRoot); else DestroyImmediate(canvasRoot); } }
    private RectTransform Rect(string name, Transform parent, Vector2 anchor, Vector2 position, Vector2 size)
    { var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>(); rect.SetParent(parent, false); rect.anchorMin = rect.anchorMax = rect.pivot = anchor; rect.anchoredPosition = position; rect.sizeDelta = size; return rect; }
    private void Panel(string name, Transform parent, Vector2 position, Vector2 size, Color color)
    { var graphic = Rect(name, parent, new Vector2(0,1), position, size).gameObject.AddComponent<RoundedPanelGraphic>(); graphic.color = color; graphic.raycastTarget = false; }
    private TMP_Text Text(string name, Transform parent, Vector2 position, Vector2 size, string text, float fontSize)
    {
        var label = Rect(name, parent, new Vector2(0,1), position, size).gameObject.AddComponent<TextMeshProUGUI>();
        label.font = japaneseFont; label.fontSize = fontSize; label.text = text; label.color = Color.white; label.raycastTarget = false;
        label.alignment = TextAlignmentOptions.TopLeft; label.textWrappingMode = TextWrappingModes.Normal; return label;
    }
    private UnityEngine.UI.Button Button(string name, Transform parent, Vector2 position, Vector2 size, string title, UnityEngine.Events.UnityAction action, bool primary = false)
    {
        var rect = Rect(name, parent, new Vector2(0,1), position, size);
        var image = rect.gameObject.AddComponent<RoundedPanelGraphic>(); image.color = primary ? ExperimenterUIColors.Accent : ExperimenterUIColors.Control;
        var button = rect.gameObject.AddComponent<UnityEngine.UI.Button>(); button.targetGraphic = image; button.onClick.AddListener(action);
        var label = Text("Label", rect, new Vector2(8,-5), size - new Vector2(16,10), title, 20); label.alignment = TextAlignmentOptions.Center;
        return button;
    }
    private void Build()
    {
        if (canvasRoot != null) return;
        if (japaneseFont == null) japaneseFont = Resources.Load<TMP_FontAsset>("ExperimenterJapanese SDF");
        canvasRoot = new GameObject("ExperimenterControlPanel", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler), typeof(UnityEngine.UI.GraphicRaycaster));
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(canvasRoot, gameObject.scene);
        var canvas = canvasRoot.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 100;
        var scaler = canvasRoot.GetComponent<UnityEngine.UI.CanvasScaler>();
        scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = UnityEngine.UI.CanvasScaler.ScreenMatchMode.Expand;

        var frame = Rect("DashboardFrame", canvasRoot.transform, new Vector2(.5f,.5f), Vector2.zero, new Vector2(1920, 1080));
        Panel("Background", frame, Vector2.zero, new Vector2(1920, 1080), new Color32(9,18,30,255));
        Text("DashboardTitle", frame, new Vector2(34,-24), new Vector2(700,66), "CoPlace 実験者管理", 38).fontStyle = FontStyles.Bold;
        connectionBadge = Text("Connection", frame, new Vector2(1010,-30), new Vector2(330,52), "", 27);
        var toggle = Button("Collapse",canvasRoot.transform,new Vector2(0,0),new Vector2(174,48),"進行を折り畳む",()=>collapsed=!collapsed);
        var detailsButton = Button("Details",canvasRoot.transform,Vector2.zero,new Vector2(306,48),"詳細設定・ログ管理",()=>showDetails=!showDetails);
        toggle.gameObject.SetActive(false);
        foreach (var button in new[] { toggle, detailsButton })
        {
            var rect = (RectTransform)button.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f,.5f);
            rect.anchoredPosition = button == toggle ? new Vector2(408,517) : new Vector2(594,517);
        }

        var pairPanel = DashboardCard("PairSummary", frame, new Vector2(32,-92), new Vector2(1856,145));
        current = Text("Pair",pairPanel,new Vector2(23,-22),new Vector2(676,103),"",30);
        for (int i = 0; i < trialLabels.Length; i++)
        {
            var card = DashboardCard("Trial"+(i+1), pairPanel, new Vector2(740 + i*543,-24), new Vector2(520,97));
            trialLabels[i] = Text("TrialState",card,new Vector2(20,-14),new Vector2(480,81),"",25);
        }

        controls = Rect("Management",canvasRoot.transform,new Vector2(.5f,.5f),new Vector2(-928,282),new Vector2(688,730)).gameObject;
        controls.GetComponent<RectTransform>().pivot=new Vector2(0,1);
        Panel("ProgressCard", controls.transform, Vector2.zero, new Vector2(688, 345), ExperimenterUIColors.Control);
        Button("Test",controls.transform,new Vector2(18,-14),new Vector2(207,48),TypeName("Test"),()=>SelectType("Test"));
        Button("Pilot",controls.transform,new Vector2(240,-14),new Vector2(207,48),TypeName("Pilot"),()=>SelectType("Pilot"));
        Button("Main",controls.transform,new Vector2(462,-14),new Vector2(207,48),TypeName("Main"),()=>SelectType("Main"));
        phaseHeading = Text("PhaseHeading",controls.transform,new Vector2(24,-77),new Vector2(642,65),"",37);
        phaseHeading.fontStyle = FontStyles.Bold;
        status=Text("Preparation",controls.transform,new Vector2(24,-147),new Vector2(642,103),"",25);
        resetButton=Button("Prepare",controls.transform,new Vector2(24,-254),new Vector2(640,72),"セッションを準備する",PerformNextAction,true);
        resetButton.GetComponentInChildren<TMP_Text>().fontSize=28;
        startButton=Button("Start",controls.transform,Vector2.zero,Vector2.one,"",()=>{ if (!Research || NextAction == "start") lobby.StartExperiment(); });startButton.gameObject.SetActive(false);
        abortButton=Button("Abort",controls.transform,Vector2.zero,Vector2.one,"",RequestConfirmation);
        stepCard = DashboardCard("NextStep",controls.transform,new Vector2(0,-362),new Vector2(688,203)).gameObject;
        nextStep = Text("Step",stepCard.transform,new Vector2(24,-20),new Vector2(640,103),"",28);
        recording = Text("Recording",stepCard.transform,new Vector2(24,-131),new Vector2(640,55),"",25);
        recording.color = new Color32(139,228,204,255);
        reason=Text("StartReason",controls.transform,new Vector2(24,-583),new Vector2(642,69),"",22);
        draft=Text("Draft",controls.transform,new Vector2(24,-365),new Vector2(642,70),"",22);
        Button("Normal",controls.transform,new Vector2(24,-435),new Vector2(300,52),"通常方式",()=>Select(ExperimentManager.ExperimentMode.Normal));
        Button("Proposed",controls.transform,new Vector2(351,-435),new Vector2(300,52),"提案方式",()=>Select(ExperimentManager.ExperimentMode.Proposed));
        Button("SetA",controls.transform,new Vector2(24,-496),new Vector2(300,52),"カードセット A",()=>Select(set:"A"));
        Button("SetB",controls.transform,new Vector2(351,-496),new Vector2(300,52),"カードセット B",()=>Select(set:"B"));
        Button("One",controls.transform,new Vector2(24,-557),new Vector2(300,52),"参加人数 1人",()=>Select(count:1));
        Button("Two",controls.transform,new Vector2(351,-557),new Vector2(300,52),"参加人数 2人",()=>Select(count:2));

        var monitoring = Rect("Monitoring", canvasRoot.transform, new Vector2(.5f,.5f), new Vector2(-218,282), new Vector2(1146,730));
        monitoring.pivot = new Vector2(0,1);
        Panel("ParticipantSection",monitoring,Vector2.zero,new Vector2(1146,195),ExperimenterUIColors.Control);
        Text("PeopleHeading",monitoring,new Vector2(18,-12),new Vector2(300,45),"参加者の状態",27).fontStyle=FontStyles.Bold;
        monitor=Text("ReadOnlyStatus",monitoring,new Vector2(345,-14),new Vector2(780,38),"",23);
        monitor.alignment=TextAlignmentOptions.TopRight;
        for (int i=0; i<participantLabels.Length; i++)
        {
            var card = DashboardCard("Participant"+(i+1),monitoring,new Vector2(18 + 556*i,-56),new Vector2(538,132));
            participantLabels[i]=Text("Identity",card,new Vector2(14,-8),new Vector2(510,38),"",24);
            participantLabels[i].fontStyle=FontStyles.Bold;
            participantDetails[i]=Text("ConnectionAndConsent",card,new Vector2(14,-42),new Vector2(510,58),"",19);
            participantHolds[i]=Text("HoldObservation",card,new Vector2(14,-97),new Vector2(510,34),"",15);
            participantHolds[i].enableAutoSizing = true;
            participantHolds[i].fontSizeMin = 10;
            participantHolds[i].fontSizeMax = 15;
        }
        BuildTierTable(monitoring);

        Panel("PersistentStatusBackground",frame,new Vector2(32,-978),new Vector2(1856,81),ExperimenterUIColors.Control);
        data=Text("Data",canvasRoot.transform,new Vector2(-904,-450),new Vector2(1510,40),"",24);
        warning=Text("ImportantWarning",canvasRoot.transform,new Vector2(-904,-487),new Vector2(1510,40),"",19);
        holdWarning=Text("HoldWarning",canvasRoot.transform,new Vector2(610,-450),new Vector2(285,73),"",15);
        holdWarning.color=new Color(1,.72f,.45f);
        foreach (var label in new[] { data, warning, holdWarning }) label.rectTransform.anchorMin=label.rectTransform.anchorMax=new Vector2(.5f,.5f);
        warning.color=new Color(1,.72f,.45f);
        warning.enableAutoSizing = true;
        warning.fontSizeMin = 15;
        warning.fontSizeMax = 19;
        warning.overflowMode = TextOverflowModes.Ellipsis;
        audioSyncButton = Button("AudioSync",canvasRoot.transform,new Vector2(654,-459),new Vector2(250,51),"開始同期音",() =>
        {
            if (IsAdmin && !IsConfirmationOpen) logger?.CaptureAudioSync(IsCompleted);
            Refresh();
        });
        var audioRect = audioSyncButton.GetComponent<RectTransform>();
        audioRect.anchorMin = audioRect.anchorMax = new Vector2(.5f,.5f);
        audioRect.anchoredPosition = new Vector2(654,-459);
        detailRoot=Rect("Advanced",canvasRoot.transform,new Vector2(.5f,.5f),new Vector2(-928,282),new Vector2(1856,710)).gameObject;
        detailRoot.GetComponent<RectTransform>().pivot=new Vector2(0,1);
        var dbg=detailRoot.AddComponent<RoundedPanelGraphic>();
        dbg.color=ExperimenterUIColors.Background;
        dbg.raycastTarget=false;
        Text("DetailsTitle",detailRoot.transform,new Vector2(24,-18),new Vector2(1200,55),"詳細設定・ログ管理",33).fontStyle=FontStyles.Bold;
        Button("CloseDetails",detailRoot.transform,new Vector2(1486,-16),new Vector2(346,48),"基本画面へ戻る",()=>showDetails=false);

        Panel("SessionCard",detailRoot.transform,new Vector2(24,-82),new Vector2(830,232),new Color32(20,40,55,255));
        Text("SessionHeading",detailRoot.transform,new Vector2(46,-100),new Vector2(760,44),"接続・同期",27).fontStyle=FontStyles.Bold;
        details=Text("DetailsText",detailRoot.transform,new Vector2(46,-150),new Vector2(784,154),"",17);
        details.overflowMode=TextOverflowModes.Ellipsis;

        Panel("LogsCard",detailRoot.transform,new Vector2(24,-330),new Vector2(830,354),new Color32(20,40,55,255));
        Text("LogsHeading",detailRoot.transform,new Vector2(46,-346),new Vector2(760,45),"保存先・ログ操作",27).fontStyle=FontStyles.Bold;
        detailSave=Text("SaveDetails",detailRoot.transform,new Vector2(46,-394),new Vector2(784,64),"",21);
        detailSave.overflowMode=TextOverflowModes.Ellipsis;
        detailPath=Text("SavePath",detailRoot.transform,new Vector2(46,-459),new Vector2(784,31),"",19);
        detailPath.textWrappingMode=TextWrappingModes.NoWrap;
        detailPath.overflowMode=TextOverflowModes.Ellipsis;
        Button("OpenLogs",detailRoot.transform,new Vector2(46,-499),new Vector2(252,46),"現在の保存先を開く",()=>OpenPath(CurrentDirectory));
        Button("CopyPath",detailRoot.transform,new Vector2(312,-499),new Vector2(252,46),"保存先パスをコピー",()=>GUIUtility.systemCopyBuffer=CurrentDirectory);
        Button("Retry",detailRoot.transform,new Vector2(578,-499),new Vector2(252,46),"保存を再試行",RetrySave);
        Button("OpenAllLogs",detailRoot.transform,new Vector2(46,-553),new Vector2(252,46),"全ログを開く",OpenFolder);
        Button("OpenIndex",detailRoot.transform,new Vector2(312,-553),new Vector2(252,46),"セッション一覧を開く",()=>OpenPath(System.IO.Path.Combine(logger.OutputDirectory,"session_index.csv")));
        Button("RebuildIndex",detailRoot.transform,new Vector2(578,-553),new Vector2(252,46),"一覧を再構築",()=>message=logger.RebuildIndex()?"セッション一覧を再構築しました":"再構築失敗：メタデータと保存先を確認してください");
        Button("CopySession",detailRoot.transform,new Vector2(46,-607),new Vector2(252,46),"Session IDをコピー",()=>GUIUtility.systemCopyBuffer=session.CurrentSessionId);

        Panel("NextSettingsCard",detailRoot.transform,new Vector2(872,-82),new Vector2(960,353),new Color32(20,40,55,255));
        detailPairHeading = Text("NextSettingsHeading",detailRoot.transform,new Vector2(894,-100),new Vector2(910,44),"次回のペア設定",27);
        detailPairHeading.fontStyle=FontStyles.Bold;
        Button("ControlledOne",detailRoot.transform,new Vector2(894,-266),new Vector2(442,46),"次回の参加人数：1人",()=>SelectControlledCount(1));
        Button("ControlledTwo",detailRoot.transform,new Vector2(1360,-266),new Vector2(442,46),"次回の参加人数：2人",()=>SelectControlledCount(2));

        Panel("RecoveryCard",detailRoot.transform,new Vector2(872,-451),new Vector2(960,233),new Color32(20,40,55,255));
        Text("RecoveryHeading",detailRoot.transform,new Vector2(894,-467),new Vector2(900,44),"試行の復旧",27).fontStyle=FontStyles.Bold;
        if(logger!=null)dataManagementUI=new ExperimentDataManagementUI(logger,registry,controls.transform,japaneseFont,detailRoot.transform, () =>
        {
            showDetails = false;
            RequestConfirmation();
        });
        Button("SafeReset",detailRoot.transform,new Vector2(1354,-608),new Vector2(442,52),"試行を中断・再準備する…",RequestConfirmation)
            .GetComponent<RoundedPanelGraphic>().color = new Color32(86,53,44,255);
        detailRoot.SetActive(false);
        dialog=Rect("Confirmation",canvasRoot.transform,new Vector2(.5f,.5f),Vector2.zero,new Vector2(1920,1080)).gameObject;
        var blocker=dialog.AddComponent<UnityEngine.UI.Image>();blocker.color=new Color(0,0,0,.96f);
        prompt=Text("Prompt",dialog.transform,new Vector2(360,-260),new Vector2(1200,360),"",28);
        confirmButton=Button("Confirm",dialog.transform,new Vector2(360,-680),new Vector2(560,64),"ID・条件を確認して準備する",ConfirmReset,true);
        Button("Cancel",dialog.transform,new Vector2(1000,-680),new Vector2(560,64),"取消",CancelReset);dialog.SetActive(false);
        BuildWorkflow();
    }
    private RectTransform DashboardCard(string name, Transform parent, Vector2 pos, Vector2 size)
    {
        var card = Rect(name,parent,new Vector2(0,1),pos,size);
        var surface = card.gameObject.AddComponent<RoundedPanelGraphic>();
        surface.color=new Color32(25,49,65,255);
        surface.raycastTarget=false;
        return card;
    }

    private void BuildTierTable(Transform monitoring)
    {
        var table = DashboardCard("TierTable",monitoring,new Vector2(0,-213),new Vector2(1146,515));
        tierTable = table.gameObject;
        Text("TierHeading",table,new Vector2(18,-14),new Vector2(590,50),"共同分類のカード配置",31).fontStyle=FontStyles.Bold;
        tierCount=Text("ClassifiedCount",table,new Vector2(607,-18),new Vector2(516,46),"",25);
        tierCount.alignment=TextAlignmentOptions.TopRight;
        var colors = new[] {
            new Color32(240,155,156,255), new Color32(240,183,130,255), new Color32(237,214,139,255),
            new Color32(163,216,153,255), new Color32(136,209,227,255), new Color32(185,205,217,255),
            new Color32(153,176,195,255)
        };
        for (int row=0; row<TierKeys.Length; row++)
        {
            var area=DashboardCard("TierRow"+row,table,new Vector2(18,-66),new Vector2(1110,54));
            tierRows[row]=area;
            area.GetComponent<RoundedPanelGraphic>().color=new Color32(31,63,78,255);
            var badge=DashboardCard("TierBadge",area,new Vector2(6,-5),new Vector2(84,42));
            badge.GetComponent<RoundedPanelGraphic>().color=colors[row];
            var label=Text("Tier",badge,Vector2.zero,new Vector2(84,42),row<5?TierKeys[row]:row==5?"未分類":"未同期",row<5?27:21);
            label.alignment=TextAlignmentOptions.Center;
            label.color=new Color32(19,37,49,255);
            label.fontStyle=FontStyles.Bold;
            for (int chip=0; chip<8; chip++)
            {
                var tile=DashboardCard("Card"+chip,area,new Vector2(103+251*(chip%4),-6-45*(chip/4)),new Vector2(242,40));
                tile.GetComponent<RoundedPanelGraphic>().color=new Color32(53,85,99,255);
                var name=Text("CardName",tile,new Vector2(8,-2),new Vector2(226,36),"",21);
                name.alignment=TextAlignmentOptions.Center;
                name.textWrappingMode=TextWrappingModes.Normal;
                name.overflowMode=TextOverflowModes.Ellipsis;
                name.enableAutoSizing=true;
                name.fontSizeMin=14;
                name.fontSizeMax=19;
                tierCards[row,chip]=name;
            }
        }
    }
    private string CurrentDirectory=>logger==null?"":string.IsNullOrEmpty(session.CurrentSessionId)?logger.OutputDirectory:logger.SessionDirectory(session.CurrentSessionId);
    private void OpenPath(string path)
    {if(!IsAdmin)return;try{if(System.IO.Directory.Exists(path)||System.IO.File.Exists(path))Application.OpenURL(new Uri(path).AbsoluteUri);else message="保存先は最初の保存成功時に作成されます";}catch{message="開けません。保存先パスをコピーして確認してください";}}
    private void SelectControlledCount(int count)
    {
        var d=logger.Data.Draft;
        if(session.SetDraft(session.DraftMode,session.DraftCardSetId,count))
        {if(count==1)d.participant2Id="";logger.Data.SetDraft(d);message=count==2?"参加者2のIDを基本画面で確認・入力してください":"次回を1人構成に変更しました";}
    }
}

internal static class ExperimenterUIColors
{
    public static readonly Color Background=new Color(.035f,.055f,.085f,1);
    public static readonly Color Accent=new Color(.04f,.42f,.40f);
    public static readonly Color Control=new Color(.12f,.22f,.30f);
    public static readonly Color Field=new Color(.10f,.16f,.21f);
}
