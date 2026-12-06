using System;
using System.Globalization;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class SessionResetUI
{
    private static readonly string[] SurveyNames = {
        "事前アンケート", "第1試行後アンケート", "第2試行後アンケート", "終了後アンケート"
    };
    private readonly string[,] surveyChecks = new string[4, 2];
    private string pairKey, trialKey;
    private bool consentChecked, practiceChecked, recordingStarted, recordingStopped, startMissing, endMissing, finalChecked;
    private bool recoveredStart, recoveredEnd, workflowSuspended;
    private string recordingStartOmission, recordingStopOmission;
    private int surveySlot;
    private GameObject surveyPanel, omissionDialog;
    private TMP_Text surveySummary, surveyUrlLabel, omissionPrompt;
    private TMP_InputField omissionReason;
    private Button surveyCopy, omissionButton, resumeButton;
    private readonly Button[] surveyPeople = new Button[2];
    private RawImage surveyQr;
    private Texture2D qrTexture;
    private ExperimentSurveyForms surveyForms;
    private string surveyUrl = "", displayedQrKey = "", omissionContext, omissionTrial;
    private bool showSurveyUrl;
    private int lastSurveyStage = -1;

    private bool Research => logger != null && logger.Data.PairLocked;
    private int ResearchCount => session.AppliedExpectedParticipants;
    private string CurrentTrialKey => session.CurrentSessionId + ":" + session.SessionEpoch.ToString(CultureInfo.InvariantCulture);
    private int TrialOrder => logger.Data.Applied?.plan.trialOrder ?? 0;
    private static int SurveyStage(string action, int order) =>
        action == "preSurvey" || action == "reviewPre" ? 0 : action == "reviewFirst" ? 1 : action == "survey" ? order : action == "exitSurvey" ? 3 : -1;
    private bool SurveyResolved(int stage) => Enumerable.Range(0, ResearchCount).All(i => surveyChecks[stage, i] != null);
    private string ParticipantAt(int slot) => slot == 0 ? logger.Data.Applied.plan.participant1Id : logger.Data.Applied.plan.participant2Id;

    private void ObserveWorkflow()
    {
        if (!Research || session.IsResettingSession) return;
        var plan = logger.Data.Applied.plan;
        string key = string.Join(":", plan.experimentType, plan.pairId, plan.participant1Id, plan.participant2Id, plan.allocationGroup);
        if (key != pairKey)
        {
            pairKey = key;
            Array.Clear(surveyChecks, 0, surveyChecks.Length);
            consentChecked = false;
            practiceChecked = false;
        }
        if (trialKey == CurrentTrialKey) return;
        trialKey = CurrentTrialKey;
        recordingStarted = recordingStopped = startMissing = endMissing = finalChecked = false;
        recordingStartOmission = recordingStopOmission = null;
        workflowSuspended = false;
        recoveredStart = recoveredEnd = false;
        if (!logger.IsPreparedInCurrentRun)
        {
            try
            {
                string path = Path.Combine(logger.SessionDirectory(session.CurrentSessionId), "audio_sync.csv");
                if (File.Exists(path))
                {
                    var savedMarkers = ExperimentCsvLogStore.ReadCsv(path).Skip(1).Where(row => row.Length == 13 &&
                        row[1] == session.CurrentSessionId && row[2] == session.SessionEpoch.ToString(CultureInfo.InvariantCulture) &&
                        row[12] == "dsp_window_elapsed").ToArray();
                    recoveredStart = savedMarkers.Any(row => row[3] == "AUDIO_SYNC_START");
                    recoveredEnd = savedMarkers.Any(row => row[3] == "AUDIO_SYNC_END");
                }
            }
            catch (IOException) { /* Recovery remains unconfirmed. */ }
        }
        for (int stage = plan.trialOrder; stage < SurveyNames.Length; stage++)
            for (int slot = 0; slot < 2; slot++) surveyChecks[stage, slot] = null;
    }

    private string ResearchStartAction()
    {
        if (!consentChecked) return "consent";
        if (!SurveyResolved(0)) return "preSurvey";
        if (TrialOrder == 1 && !practiceChecked) return "practice";
        if (!recordingStarted) return "recordStart";
        return logger.HasAudioSync(false) || recoveredStart || startMissing ? "start" : "audioStart";
    }

    private string ResearchEndAction()
    {
        if (!logger.HasAudioSync(true) && !recoveredEnd && !endMissing) return "audioEnd";
        if (!recordingStopped) return "recordStop";
        if (!SurveyResolved(TrialOrder)) return "survey";
        if (TrialOrder == 2 && !SurveyResolved(3)) return "exitSurvey";
        if (!SurveyResolved(0)) return "reviewPre";
        if (TrialOrder == 2 && !SurveyResolved(1)) return "reviewFirst";
        if (!logger.Data.QuestionnaireAcknowledged) return "surveyDone";
        if (TrialOrder == 1) return "second";
        return finalChecked ? "pair" : "summary";
    }

    private bool PerformWorkflowAction(string action)
    {
        int stage = SurveyStage(action, TrialOrder);
        if (stage >= 0)
        {
            if (surveySlot >= ResearchCount || surveyChecks[stage, surveySlot] != null) return true;
            surveyChecks[stage, surveySlot] = "確認済み";
            return true;
        }
        switch (action)
        {
            case "consent": consentChecked = true; break;
            case "practice": practiceChecked = true; break;
            case "recordStart": recordingStarted = true; break;
            case "audioStart": logger.CaptureAudioSync(false); break;
            case "audioEnd": logger.CaptureAudioSync(true); break;
            case "recordStop": recordingStopped = true; break;
            case "surveyDone": logger.Data.AcknowledgeQuestionnaire(); break;
            case "summary": finalChecked = true; break;
            default: return false;
        }
        return true;
    }

    private void SelectFirstPending(int stage)
    {
        for (int slot = 0; slot < ResearchCount; slot++)
            if (surveyChecks[stage, slot] == null) { surveySlot = slot; return; }
    }

    private static string WorkflowHeading(string action, int stage)
    {
        if (stage >= 0) return SurveyNames[stage];
        switch (action)
        {
            case "consent": return "参加同意";
            case "practice": return "操作練習";
            case "recordStart": return "収録開始";
            case "audioStart": return "開始同期音";
            case "audioEnd": return "終了同期音";
            case "recordStop": return "収録停止・保存確認";
            case "surveyDone": return "アンケート確認";
            default: return "ペア終了前の確認";
        }
    }

    private static (string title, string guide) WorkflowText(string action, int stage)
    {
        if (action == "reviewPre" || action == "reviewFirst")
            return (SurveyNames[stage] + "の提出を再確認する", "手動確認は復元されません。既存の提出を目視で照合してください。再回答は求めません。");
        if (stage >= 0) return (SurveyNames[stage] + "の提出を確認する",
            "対象者にフォームを案内し、提出を目視で確認してください。");
        switch (action)
        {
            case "consent": return ("参加同意を確認した", "本人・端末照合済み。参加者全員の同意を確認してください。同意が得られない場合は中断してください。");
            case "practice": return ("操作練習の完了を確認した", "説明と操作練習を行い、試行条件を確認してください。練習用の研究試行は作成しません。");
            case "recordStart": return ("録音・録画の開始を確認した", "スマートフォンの録音と画面録画を開始し、両方のタイマーを目視で確認してください。");
            case "audioStart": return ("開始同期音を再生する", "収録を続けたまま開始同期音を取り、保存済みを確認してください。");
            case "audioEnd": return ("終了同期音を再生する", "必須ログの保存完了。収録を続けたまま終了同期音を取得してください。");
            case "recordStop": return ("停止とファイル保存を確認した", "録音・録画を停止し、両方のファイルと試行の対応を確認してください。");
            case "surveyDone": return ("アンケート工程の確認を完了する", "各参加者の確認状況を見直してください。例外は回答済みとして集計されません。");
            case "summary": return ("ペア終了前の確認を完了する", "両試行の保存・収録と、以下のアンケート一覧を見直してください。");
            default: return (null, null);
        }
    }

    private void BuildWorkflow()
    {
        surveyPanel = Rect("Survey", controls.transform, new Vector2(0,1), new Vector2(0,-347), new Vector2(688,365)).gameObject;
        Panel("SurveyBackground", surveyPanel.transform, Vector2.zero, new Vector2(688,365), ExperimenterUIColors.Control);
        surveySummary = Text("SurveySummary", surveyPanel.transform, new Vector2(16,-14), new Vector2(652,326), "", 24);
        surveyQr = Rect("QR", surveyPanel.transform, new Vector2(0,1), new Vector2(343,-14), new Vector2(332,332)).gameObject.AddComponent<RawImage>();
        for (int i = 0; i < surveyPeople.Length; i++)
        {
            int slot = i;
            surveyPeople[i] = Button("Person" + i, surveyPanel.transform, new Vector2(16,-122-51*i), new Vector2(309,48), "",
                () => { surveySlot = slot; showSurveyUrl = false; Refresh(); });
        }
        Button("ShowUrl", surveyPanel.transform, new Vector2(16,-228), new Vector2(150,43), "URLを表示", () => { showSurveyUrl = !showSurveyUrl; Refresh(); });
        surveyCopy = Button("CopyUrl", surveyPanel.transform, new Vector2(175,-228), new Vector2(150,43), "URLをコピー", () =>
        {
            if (SurveyStage(NextAction, TrialOrder) >= 0 && surveyUrl.Length != 0) GUIUtility.systemCopyBuffer = surveyUrl;
        });
        surveyUrlLabel = Text("SurveyUrl", surveyPanel.transform, new Vector2(16,-279), new Vector2(312,76), "", 16);
        surveyUrlLabel.overflowMode = TextOverflowModes.Ellipsis;
        surveyPanel.SetActive(false);

        omissionButton = Button("RecordOmission", detailRoot.transform, new Vector2(894,-552), new Vector2(902,45),
            "辞退・障害・中断を記録する…", OpenOmission);
        resumeButton = Button("ResumeWorkflow", detailRoot.transform, new Vector2(894,-552), new Vector2(902,45),
            "中断状態を解除し、現在の確認に戻る", () =>
            {
                if (workflowSuspended && IsAdmin) { workflowSuspended = false; showDetails = false; Refresh(); }
            });
        Button("ReloadForms", detailRoot.transform, new Vector2(312,-607), new Vector2(252,46),
            "フォーム設定を再読込", () => { LoadSurveyForms(); Refresh(); });

        omissionDialog = Rect("Omission", canvasRoot.transform, new Vector2(.5f,.5f), Vector2.zero, new Vector2(1920,1080)).gameObject;
        omissionDialog.AddComponent<Image>().color = new Color(0,0,0,.97f);
        omissionPrompt = Text("OmissionPrompt", omissionDialog.transform, new Vector2(350,-295), new Vector2(1220,120), "", 30);
        var reasonRect = Rect("Reason", omissionDialog.transform, new Vector2(0,1), new Vector2(350,-425), new Vector2(1220,64));
        reasonRect.gameObject.AddComponent<Image>().color = ExperimenterUIColors.Field;
        omissionReason = reasonRect.gameObject.AddComponent<TMP_InputField>();
        omissionReason.textComponent = Text("ReasonText", reasonRect, new Vector2(15,-8), new Vector2(1190,50), "", 24);
        omissionReason.textViewport = reasonRect;
        omissionReason.placeholder = Text("Placeholder", reasonRect, new Vector2(15,-8), new Vector2(1190,50), "理由を記入（個人情報を含めない）", 24);
        omissionReason.characterLimit = 200;
        string[] outcomes = { "取得失敗", "辞退", "通信障害", "中断" };
        for (int i = 0; i < outcomes.Length; i++)
        {
            string outcome = outcomes[i];
            Button("Outcome" + i, omissionDialog.transform, new Vector2(350+i*307,-535), new Vector2(294,65),
                outcome + "を記録", () => ConfirmOmission(outcome));
        }
        Button("CancelOmission", omissionDialog.transform, new Vector2(350,-640), new Vector2(350,58), "取消", () => omissionDialog.SetActive(false));
        omissionDialog.SetActive(false);
        LoadSurveyForms();
    }

    private void LoadSurveyForms()
    {
        surveyForms = null;
        displayedQrKey = "";
        try
        {
            string path = ExperimentSurveyForms.PathFor(logger.OutputDirectory);
            if (File.Exists(path)) surveyForms = JsonUtility.FromJson<ExperimentSurveyForms>(File.ReadAllText(path));
        }
        catch (Exception) { message = "アンケート設定を読み込めません。JSONを確認してください"; }
    }

    private void RenderSurvey(string action)
    {
        int stage = SurveyStage(action, TrialOrder);
        if (stage != lastSurveyStage)
        {
            surveySlot = 0;
            if (stage >= 0) SelectFirstPending(stage);
            lastSurveyStage = stage;
        }
        bool overview = action == "summary" || (Research && action == "pair");
        bool visible = controls.activeSelf && (stage >= 0 || overview);
        surveyPanel.SetActive(visible);
        if (!visible || overview)
        {
            if (qrTexture != null) ClearQr();
            if (!visible) return;
            surveySummary.text = string.Join("\n", SurveyNames.Select((name, index) => name + "  " +
                string.Join(" ／ ", Enumerable.Range(0, ResearchCount).Select(slot => ParticipantAt(slot) + " " + (surveyChecks[index,slot] ?? "未確認"))))) +
                "\n回答確認 " + surveyChecks.Cast<string>().Count(value => value == "確認済み") + "/" + (4 * ResearchCount);
        }
        else
        {
            string key = trialKey + ":" + action + ":" + stage + ":" + surveySlot;
            bool reviewOnly = action == "reviewPre" || action == "reviewFirst";
            if (displayedQrKey != key)
            {
                ClearQr();
                displayedQrKey = key;
                showSurveyUrl = false;
                try
                {
                    var form = surveyForms?.For(stage);
                    if (form != null && !reviewOnly)
                    {
                        surveyUrl = form.Build(ParticipantAt(surveySlot), logger.Data.Applied.plan.experimentType,
                            stage == 1 || stage == 2 ? stage : 0);
                        qrTexture = ExperimentSurveyForms.Render(surveyUrl, 220);
                        surveyQr.texture = qrTexture;
                        surveyQr.rectTransform.sizeDelta = Vector2.one * 332;
                    }
                }
                catch (Exception) { surveyUrl = ""; }
            }
            surveySummary.text = SurveyNames[stage] + "\n対象 " + ParticipantAt(surveySlot) + "\n確認 " +
                Enumerable.Range(0, ResearchCount).Count(slot => surveyChecks[stage, slot] == "確認済み") + "/" + ResearchCount;
            for (int i = 0; i < ResearchCount; i++)
            {
                surveyPeople[i].GetComponentInChildren<TMP_Text>().text = ParticipantAt(i) + "  " + (surveyChecks[stage,i] ?? "未確認");
                surveyPeople[i].interactable = i != surveySlot;
            }
        }
        for (int i = 0; i < surveyPeople.Length; i++) surveyPeople[i].gameObject.SetActive(stage >= 0 && i < ResearchCount);
        bool showLinks = stage >= 0 && action != "reviewPre" && action != "reviewFirst";
        surveyCopy.transform.parent.Find("ShowUrl").gameObject.SetActive(showLinks);
        surveyCopy.gameObject.SetActive(showLinks);
        surveyCopy.interactable = surveyUrl != "";
        surveyUrlLabel.rectTransform.anchoredPosition = showSurveyUrl ? new Vector2(343,-14) : new Vector2(16,-279);
        surveyUrlLabel.rectTransform.sizeDelta = showSurveyUrl ? new Vector2(332,332) : new Vector2(312,76);
        surveyUrlLabel.text = !showLinks ? "" : surveyUrl == "" ? "フォーム設定を確認してください" : showSurveyUrl ? surveyUrl : "";
        surveyQr.enabled = stage >= 0 && qrTexture != null && !showSurveyUrl;
    }

    private string MarkerLabel(bool end)
    {
        if (logger.HasAudioSync(end) || (end ? recoveredEnd : recoveredStart)) return "保存済み";
        if (end ? endMissing : startMissing) return "欠測（例外記録）";
        return logger.AudioSyncStatus(end);
    }

    private void ClearQr()
    {
        if (qrTexture != null)
        {
            if (Application.isPlaying) Destroy(qrTexture); else DestroyImmediate(qrTexture);
        }
        qrTexture = null;
        surveyUrl = displayedQrKey = "";
        if (surveyQr != null) surveyQr.texture = null;
    }

    private void OpenOmission()
    {
        string action = NextAction;
        if (!CanRecordOmission(action)) return;
        omissionContext = action;
        omissionTrial = CurrentTrialKey;
        int stage = SurveyStage(action, TrialOrder);
        for (int i = 0; i < 3; i++)
            omissionDialog.transform.Find("Outcome" + i).gameObject.SetActive(action != "consent" && action != "running" && (i != 1 || stage >= 0));
        omissionPrompt.text = (stage >= 0 ? SurveyNames[stage] + " ／ " + ParticipantAt(surveySlot) :
            WorkflowText(action, -1).title ?? "試行の中断") +
            "\n記録は取得成功や回答済みとして扱われません。";
        omissionReason.text = "";
        omissionDialog.SetActive(true);
    }

    private bool CanRecordOmission(string action) => Research && IsAdmin && logger.IsOperational &&
        !logger.IsAudioSyncPlaying && !IsConfirmationOpen &&
        (SurveyStage(action, TrialOrder) >= 0 || action == "audioStart" || action == "audioEnd" ||
         action == "recordStart" || action == "recordStop" || action == "running" || action == "consent");

    private void ConfirmOmission(string outcome)
    {
        string action = NextAction;
        if (!omissionDialog.activeSelf || CurrentTrialKey != omissionTrial || action != omissionContext ||
            !CanRecordOmission(action)) { omissionDialog.SetActive(false); return; }
        int stage = SurveyStage(action, TrialOrder);
        if (outcome != "中断" && (action == "running" || action == "consent" ||
            (outcome == "辞退" && stage < 0) || (stage >= 0 && surveyChecks[stage,surveySlot] != null))) return;
        string reasonText = omissionReason.text.Trim();
        if (reasonText.Length == 0) { omissionPrompt.text = "理由を記入してください。"; return; }
        try
        {
            string path = Path.Combine(logger.SessionDirectory(session.CurrentSessionId), "workflow_exceptions.csv");
            var rows = File.Exists(path) ? ExperimentCsvLogStore.ReadCsv(path) : new System.Collections.Generic.List<string[]> {
                new[] { "session_id", "session_epoch", "pair_id", "trial_order", "step", "participant_id", "outcome", "reason", "utc" }
            };
            rows.Add(new[] { session.CurrentSessionId, session.SessionEpoch.ToString(CultureInfo.InvariantCulture),
                logger.Data.Applied.plan.pairId, TrialOrder.ToString(CultureInfo.InvariantCulture), stage >= 0 ? SurveyNames[stage] : action,
                stage >= 0 ? ParticipantAt(surveySlot) : "", outcome, "=+-@".Contains(reasonText[0]) ? "'" + reasonText : reasonText, DateTimeOffset.UtcNow.ToString("o") });
            ExperimentCsvLogStore.WriteAtomic(path, rows);
        }
        catch (Exception)
        {
            omissionPrompt.text = "例外の保存に失敗しました。保存先を確認してください。";
            return;
        }
        omissionDialog.SetActive(false);
        if (outcome == "中断") { workflowSuspended = true; showDetails = true; Refresh(); return; }
        if (stage >= 0) surveyChecks[stage,surveySlot] = outcome;
        else if (action == "audioStart") startMissing = true;
        else if (action == "audioEnd") endMissing = true;
        else if (action == "recordStart") { recordingStarted = true; recordingStartOmission = outcome; }
        else if (action == "recordStop") { recordingStopped = true; recordingStopOmission = outcome; }
        showDetails = false;
        Refresh();
    }
}
