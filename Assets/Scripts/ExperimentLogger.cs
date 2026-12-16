using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using Debug = UnityEngine.Debug;

// PC observations only. ClientNo identifies a connection, never a research participant.
[DefaultExecutionOrder(-2000)]
public sealed partial class ExperimentLogger : MonoBehaviour
{
    [SerializeField] private ExperimentSessionManager sessionManager;
    [SerializeField] private ExperimentParticipantRegistry participantRegistry;
    [SerializeField] private ExperimentLobbyController lobby;
    [SerializeField] private FinalAgreementManager finalAgreement;
    private ExperimentCsvLogStore store;
    private ExperimentDataManagement dataManagement;
    private readonly string observationRunId=Guid.NewGuid().ToString("N");
    public ExperimentDataManagement Data => dataManagement ?? (dataManagement=new ExperimentDataManagement(sessionManager,participantRegistry,()=>OutputDirectory,observationRunId));
    public string SessionDirectory(string id) => (store??new ExperimentCsvLogStore(OutputDirectory)).GetSessionDirectory(id);
    public string ObservationRunId => observationRunId;
    public string IndexWarning => store?.IndexError ?? "";
    public bool RebuildIndex() => IsOperational && (store!=null?store.RebuildIndex():new ExperimentDataStore(OutputDirectory).RebuildIndex());
    private readonly Queue<ExperimentCsvLogStore.Observation> pending = new Queue<ExperimentCsvLogStore.Observation>();
    private readonly Dictionary<int, string> observedSubmissions = new Dictionary<int, string>();
    private string outputRootOverride = "";
    private ProposedRevealCoordinator reveal;
    private ProposedSharedPlacementController shared;
    private IndependentAnswerSubmission submission;
    private Styly.NetSync.NetSyncManager network;
    private bool subscribed, wasWriter, baselineNeeded;
    private string liveSession;
    private ExperimentCsvLogStore.Observation pendingAbort;
    private float nextRetry;
    private string preparedSession, cardLoggingSession, interruptedCardSession;
    private readonly HashSet<string> observedPlacementIds = new HashSet<string>();
    public int UnresolvedPlacementCount { get; private set; }
    public bool CardObservationInterrupted => sessionManager != null && interruptedCardSession == sessionManager.CurrentSessionId;
    private NormalPlacementSync placement;
    private ExperimentCsvLogStore.Observation audioStart, audioEnd, playingMarker;
    private GameObject audioMarkerObject;
    private AudioClip audioMarkerClip;
    private double audioDeadline, audioWindowEnd;
    private string audioError = "";
    private const double AudioPulseSeconds = 0.09, AudioPulseInterval = 0.16;
    public static bool SupportsAudioSync => Application.platform == RuntimePlatform.OSXEditor || Application.platform == RuntimePlatform.OSXPlayer;
    public bool IsAudioSyncPlaying => playingMarker != null;
    private readonly HashSet<string> savedFinal = new HashSet<string>(), savedIndependent = new HashSet<string>();
    public bool IsOperational => isActiveAndEnabled && subscribed && CanWrite;
    public bool IsSaving { get; private set; }
    public int UnsavedCount => pending.Count;
    public bool HasMonotonicTiming => IsOperational && store != null && sessionManager != null && store.HasMonotonicOrigin(sessionManager.CurrentSessionId);
    public bool IsPreparedInCurrentRun => IsOperational && sessionManager != null && preparedSession == sessionManager.CurrentSessionId && HasMonotonicTiming;
    public string SaveStatus => !IsOperational ? "Loggerが無効です" : LastError != "" ? "保存失敗（詳細を確認してください）" : IsSaving ? "保存中" : pending.Count > 0 ? "保存待ち" : store == null ? "まだ保存対象ではありません" : "保存成功";
    public string FinalSaveStatus => finalAgreement == null || !finalAgreement.IsBoardConfirmed ? "まだ保存対象ではありません" : savedFinal.Contains(sessionManager.CurrentSessionId) ? "保存済み" : "未保存";
    public string IndependentSaveStatus => reveal == null || !reveal.HasRevealed || sessionManager.CurrentMode != ExperimentManager.ExperimentMode.Proposed ? "まだ保存対象ではありません" : savedIndependent.Contains(sessionManager.CurrentSessionId) ? "保存済み" : "未保存";
    public bool AreRequiredAnswersSaved => sessionManager != null && finalAgreement != null && finalAgreement.IsBoardConfirmed &&
        pending.Count == 0 && LastError == "" && savedFinal.Contains(sessionManager.CurrentSessionId) &&
        (sessionManager.CurrentMode != ExperimentManager.ExperimentMode.Proposed || savedIndependent.Contains(sessionManager.CurrentSessionId));
    internal void MarkPreparationRequested(string id)
    {
        if (!IsOperational) return;
        preparedSession = id;
        Data.ClearResumeSelection();
        try { Data.PersistPreparation(id); }
        catch (Exception error) { LastError = error.Message; }
    }
    public bool RetrySave() { if (!IsOperational) return false; try { if(preparedSession!=null)Data.PersistPreparation(preparedSession); CaptureSnapshot(); Drain(); } catch (Exception error) { LastError = error.Message; } return pending.Count == 0 && LastError == ""; }
    public string LastError { get; private set; } = "";
    public string OutputDirectory => store != null ? store.RootDirectory :
        (string.IsNullOrEmpty(outputRootOverride) ? Path.Combine(Application.persistentDataPath, "ExperimentLogs") : outputRootOverride);
    private bool CanWrite => participantRegistry != null && participantRegistry.IsLocalExperimenter && !Application.isMobilePlatform;
    private string Kind => liveSession == sessionManager.CurrentSessionId ? "notification" : "retained_snapshot";
    private T InScene<T>() where T : Component => gameObject.scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<T>(true)).SingleOrDefault();
    private void OnEnable()
    {
        if (subscribed || sessionManager == null || lobby == null || finalAgreement == null) return;
        reveal = InScene<ProposedRevealCoordinator>(); shared = InScene<ProposedSharedPlacementController>(); submission = InScene<IndependentAnswerSubmission>();
        sessionManager.OnSessionResetStarted += OnResetStarted;
        sessionManager.OnSessionStarted += OnResetCompleted;
        lobby.OnExperimentStarted += OnExperimentStarted;
        finalAgreement.OnBoardConfirmed += OnBoardConfirmed;
        if (reveal != null) reveal.OnRevealChanged += OnRevealed;
        if (shared != null) shared.OnSharedClassificationStarted += OnSharedStarted;
        placement = InScene<NormalPlacementSync>();
        subscribed = true; SubscribeNetwork(); CaptureSnapshot();
    }
    private void SubscribeNetwork()
    {
        if (network != null || participantRegistry == null) return;
        network = participantRegistry.Network;
        if (network == null) return;
        network.OnReady.AddListener(OnNetworkReady);
        network.OnAvatarDisconnected.AddListener(OnDeviceDisconnected);
        network.OnClientVariableChanged.AddListener(OnClientChanged);
        network.OnGlobalVariableChanged.AddListener(OnPlacementChanged);
        if (network.IsReady) OnNetworkReady();
    }
    private void OnDeviceDisconnected(int client)
    {
        if (holdPeers.ContainsKey(client) || participantRegistry.IsRegisteredParticipant(client))
            InvalidateHoldPeer(client, "participant_disconnected");
        dataManagement?.InvalidateBinding(client);
    }
    private void OnNetworkReady()
    {
        CloseHoldObservation("pc_reconnected", true);
        if (IsAudioSyncPlaying) FailAudioSync("再接続で同期音が中断されました");
        StopCardObservation(); dataManagement?.InvalidateBindings(); liveSession = null; baselineNeeded = true;
    }
    private void Start() { wasWriter = CanWrite; SubscribeNetwork(); CaptureSnapshot(); }
    private void Update()
    {
        dataManagement?.ObserveConnections();
        SubscribeNetwork();
        if (network == null || !network.IsReady) { CloseHoldObservation("pc_disconnected", true); StopCardObservation(); liveSession = null; baselineNeeded = true; }
        if (CanWrite && !wasWriter) { liveSession = null; baselineNeeded = true; }
        wasWriter = CanWrite;
        if (baselineNeeded && CanWrite && network != null && network.IsReady && !sessionManager.IsResettingSession &&
            network.GetGlobalVariable(ExperimentSessionManager.IdVariable) == sessionManager.CurrentSessionId)
        {
            baselineNeeded = false;
            // A prepared Session with no retained Start can still start live after PC reconnect.
            if (string.IsNullOrEmpty(SessionVariableTransport.GetGlobalVariable(network, sessionManager, ExperimentLobbyController.StartVariable))) liveSession = sessionManager.CurrentSessionId;
            CaptureSnapshot(); ObserveAllSubmissions("retained_snapshot");
        }
        if (pending.Count > 0 && Time.unscaledTime >= nextRetry) Drain();
        UpdateHoldObservation();
        UpdateAudioSync();
    }
    private void OnDisable()
    {
        if (IsAudioSyncPlaying) FailAudioSync("同期音が中断されました");
        dataManagement?.InvalidateBindings();
        if (subscribed)
        {
            sessionManager.OnSessionResetStarted -= OnResetStarted; sessionManager.OnSessionStarted -= OnResetCompleted;
            lobby.OnExperimentStarted -= OnExperimentStarted; finalAgreement.OnBoardConfirmed -= OnBoardConfirmed;
            if (reveal != null) reveal.OnRevealChanged -= OnRevealed;
            if (shared != null) shared.OnSharedClassificationStarted -= OnSharedStarted;
        }
        if (network != null) { network.OnReady.RemoveListener(OnNetworkReady);
            network.OnAvatarDisconnected.RemoveListener(OnDeviceDisconnected); network.OnClientVariableChanged.RemoveListener(OnClientChanged);
            network.OnGlobalVariableChanged.RemoveListener(OnPlacementChanged); }
        CloseHoldObservation("observer_disabled", true);
        SaveHoldObservations();
        StopCardObservation();
        preparedSession = null;
        subscribed = false; network = null; liveSession = null; Drain();
    }
    private void OnApplicationQuit() { CloseHoldObservation("observer_quit", true); SaveHoldObservations(); StopCardObservation(); Drain(); }
    private void EnsureSession(string id, string kind) => RecordEvent("SESSION_CREATED", id + ":SESSION_CREATED", observationKind: kind);
    private void OnResetStarted(string id)
    {
        CloseHoldObservation("session_reset", false);
        if (IsAudioSyncPlaying) FailAudioSync("セッション変更で同期音が中断されました");
        audioStart = audioEnd = null;
        audioError = "";
        cardLoggingSession = null;
        observedPlacementIds.Clear();
        UnresolvedPlacementCount = 0;
        observedSubmissions.Clear();
        if (!CanWrite) return;
        liveSession = sessionManager.HasResetControl ? id : null;
        EnsureSession(id, sessionManager.HasResetControl ? "received_reset_control" : "retained_snapshot");
        if (sessionManager.HasResetControl) RecordEvent("SESSION_RESET_STARTED", id + ":SESSION_RESET_STARTED");
    }
    private void OnResetCompleted(string id)
    {
        if (!CanWrite) return;
        EnsureSession(id, "retained_snapshot"); RecordEvent("SESSION_RESET_COMPLETED", id + ":SESSION_RESET_COMPLETED", observationKind: Kind);
    }
    private void OnExperimentStarted(string id, string startId, ExperimentManager.ExperimentMode mode)
    {
        if (!CanWrite) return;
        audioError = "";
        EnsureSession(id, "retained_snapshot"); RecordStart(id, startId, mode, Kind);
        if (id != preparedSession || Kind != "notification" || placement == null || network == null || !network.IsReady) return;
        cardLoggingSession = id;
        var entry = CreateObservation("CARD_LOG_INITIALIZED", id + ":CARD_LOG_INITIALIZED", "", Kind);
        entry.InitializeCardLog = true;
        pending.Enqueue(entry);
        Drain();
    }
    private void RecordStart(string id, string startId, ExperimentManager.ExperimentMode mode, string kind)
    {
        participantRegistry.RefreshParticipants();
        var m=Data.Get(id);
        if (m != null && m.startedAtUtc == "")
        {
            Data.FreezePlacementBindings();
            Data.RecordCohort(m, participantRegistry.ParticipantClientNos.ToArray());
        }
        RecordEvent("EXPERIMENT_STARTED", id + ":EXPERIMENT_STARTED:" + startId, condition: mode.ToString(), observationKind: kind,
            participantsAtStart: string.Join(";", participantRegistry.ParticipantClientNos.Select(n => n.ToString(CultureInfo.InvariantCulture))));
    }
    private void OnBoardConfirmed(IReadOnlyDictionary<string, string> placements)
    {
        CloseHoldObservation("board_confirmed", false);
        if (CanWrite && lobby.IsExperimentStarted) CaptureFinal(Kind);
    }
    private void OnRevealed() { if (CanWrite && lobby.IsExperimentStarted && reveal.HasRevealed) CaptureReveal(Kind); }
    private void OnSharedStarted(string id)
    {
        if (CanWrite && lobby.IsExperimentStarted && shared.IsActive)
            RecordEvent("SHARED_CLASSIFICATION_STARTED", sessionManager.CurrentSessionId + ":SHARED_CLASSIFICATION_STARTED:" + id, observationKind: Kind);
    }
    private void StopCardObservation()
    {
        string id = cardLoggingSession;
        cardLoggingSession = null;
        if (id != null && id == sessionManager.CurrentSessionId && !finalAgreement.IsBoardConfirmed)
        {
            interruptedCardSession = id;
            RecordEvent("CARD_LOG_OBSERVATION_INTERRUPTED", id + ":CARD_LOG_OBSERVATION_INTERRUPTED");
        }
    }

    private void OnPlacementChanged(string key, string previous, string raw)
    {
        if (!IsOperational || network == null || !network.IsReady || cardLoggingSession == null ||
            cardLoggingSession != sessionManager.CurrentSessionId || sessionManager.IsResettingSession ||
            !lobby.IsExperimentStarted || finalAgreement.IsBoardConfirmed || placement == null ||
            !placement.IsSharedPlacementPhase || key == null ||
            !key.StartsWith(NormalPlacementSync.VariablePrefix, StringComparison.Ordinal)) return;

        var operation = SessionVariableTransport.ReadPlacementOperation(sessionManager, raw);
        if (operation == null || operation.client <= 0 || operation.client == network.ClientNo) return;
        var card = key.Substring(NormalPlacementSync.VariablePrefix.Length);
        var tier = SessionVariableTransport.Decode(sessionManager, raw);
        if (placement.GetCard(card) == null || !ExperimentCsvLogStore.IsPlacementTier(tier)) return;

        var applied = Data.Applied;
        if (applied == null || applied.sessionId != cardLoggingSession || applied.epoch != operation.epoch) return;
        var role = network.GetClientVariable(ExperimentParticipantRegistry.RoleVariable, operation.client);
        var device = Data.DeviceKey(operation.client);
        bool sameDevice = !string.IsNullOrEmpty(device) && device == operation.deviceKey;
        if (sameDevice && role == "Experimenter") return;
        if (!observedPlacementIds.Add(operation.id)) return;
        bool resolved = Data.TryResolvePlacementParticipant(applied.sessionId, operation, out string participant);
        if (!resolved && applied.plan.experimentType != "Test") UnresolvedPlacementCount++;

        var entry = CreateObservation("CARD_PLACEMENT_COMMITTED", operation.id, participant, Kind);
        var prior = SessionVariableTransport.Decode(sessionManager, previous);
        entry.CardOperation = new ExperimentCsvLogStore.CardOperation {
            Client = operation.client, Card = card, ToTier = tier,
            FromTier = ExperimentCsvLogStore.IsPlacementTier(prior) ? prior : ""
        };
        pending.Enqueue(entry);
        Drain();
    }
    private void OnClientChanged(int client, string name, string oldValue, string value)
    {
        if (name == FinalAgreementManager.HeldVariable) ObserveHoldValue(client, value);
        else if (name == ExperimentParticipantRegistry.RoleVariable && value != "Participant" &&
                 holdPeers.ContainsKey(client))
            InvalidateHoldPeer(client, "participant_role_lost");
        if (!CanWrite || network == null || !network.IsReady || sessionManager.IsResettingSession || !lobby.IsExperimentStarted ||
            sessionManager.CurrentMode != ExperimentManager.ExperimentMode.Proposed || !participantRegistry.IsRegisteredParticipant(client)) return;
        if (name == IndependentAnswerSubmission.SubmittedVariable || name == IndependentAnswerSubmission.ProofVariable ||
            name.StartsWith("candidate_", StringComparison.Ordinal) || name.StartsWith("selectedAt_", StringComparison.Ordinal) || name.StartsWith("answered_", StringComparison.Ordinal))
            ObserveSubmission(client, Kind);
    }
    private void ObserveAllSubmissions(string kind)
    {
        if (submission == null || !lobby.IsExperimentStarted || sessionManager.CurrentMode != ExperimentManager.ExperimentMode.Proposed) return;
        foreach (int client in participantRegistry.ParticipantClientNos) ObserveSubmission(client, kind);
    }
    private void ObserveSubmission(int client, string kind)
    {
        if (submission == null) return;
        string id = submission.GetSubmissionId(client);
        if (id != null)
        {
            if (observedSubmissions.TryGetValue(client, out var known) && known == id) return;
            observedSubmissions[client] = id;
            RecordEvent("PARTICIPANT_SUBMITTED", sessionManager.CurrentSessionId + ":SUBMITTED:" + client + ":" + id, "client:" + client, observationKind: kind);
        }
        else if (SessionVariableTransport.GetClientVariable(network, sessionManager, IndependentAnswerSubmission.SubmittedVariable, client) == "false" &&
            observedSubmissions.TryGetValue(client, out var previous))
        {
            RecordEvent("PARTICIPANT_SUBMISSION_CANCELLED", sessionManager.CurrentSessionId + ":CANCELLED:" + client + ":" + previous, "client:" + client, observationKind: kind);
            observedSubmissions.Remove(client);
        }
    }
    private void CaptureFinal(string kind)
    {
        if (!finalAgreement.IsBoardConfirmed) return;
        var placements = finalAgreement.GetFinalPlacements();
        if (placements.Count == 0 || !new HashSet<string>(placements.Keys).SetEquals(finalAgreement.ExpectedCardIds)) throw new InvalidDataException("Incomplete confirmed final snapshot");
        var entry = CreateObservation("BOARD_CONFIRMED", sessionManager.CurrentSessionId + ":BOARD_CONFIRMED", "", kind);
        if(entry.Metadata!=null){entry.Metadata.status="completed";if(entry.Metadata.finishedAtUtc=="")entry.Metadata.finishedAtUtc=entry.ObservedAtUtc.ToUniversalTime().ToString("o");entry.Metadata.saveStatus="pending";}
        entry.Condition = lobby.StartedMode.Value.ToString();
        entry.FinalPlacements = placements.Select(p => new ExperimentCsvLogStore.FinalPlacement { CardId = p.Key, Tier = p.Value }).ToArray();
        pending.Enqueue(entry); Drain();
    }
    private void CaptureReveal(string kind)
    {
        if (reveal == null || !reveal.HasRevealed || sessionManager.CurrentMode != ExperimentManager.ExperimentMode.Proposed) return;
        var snapshot = reveal.GetRevealedSnapshot();
        if (snapshot.sessionId != sessionManager.CurrentSessionId || snapshot.epoch != sessionManager.SessionEpoch || snapshot.cardIds == null ||
            snapshot.cardIds.Length == 0 || !new HashSet<string>(snapshot.cardIds).SetEquals(finalAgreement.ExpectedCardIds) || snapshot.cardIds.Distinct().Count() != snapshot.cardIds.Length || snapshot.participants == null || snapshot.participants.Length == 0 ||
            snapshot.participants.Select(p => p.clientNo).Distinct().Count() != snapshot.participants.Length ||
            snapshot.participants.Any(p => p.answers == null || p.answers.Length != snapshot.cardIds.Length || !new HashSet<string>(p.answers.Select(a => a.cardId)).SetEquals(snapshot.cardIds) || p.answers.Any(a => !a.answered)))
            throw new InvalidDataException("Incomplete or wrong-Session Reveal snapshot");
        var entry = CreateObservation("ANSWERS_REVEALED", snapshot.sessionId + ":ANSWERS_REVEALED:" + snapshot.id, "", kind);
        entry.Condition = "Proposed"; entry.SnapshotId = snapshot.id;
        entry.IndependentAnswers = snapshot.participants.SelectMany(p => p.answers.Select(a => new ExperimentCsvLogStore.IndependentAnswer {
            ClientId = p.clientNo, CardId = a.cardId, Tier = a.tier, SelectedAt = a.selectedAt, SubmissionId = p.submissionId })).ToArray();
        // Replaying a committed Reveal must not evaluate its past cohort against today's connections.
        if (entry.Metadata != null && string.IsNullOrEmpty(entry.Metadata.finishedAtUtc) &&
            !finalAgreement.IsBoardConfirmed && !savedIndependent.Contains(entry.SessionId) &&
            !File.Exists(Path.Combine(SessionDirectory(entry.SessionId), "independent_answers.csv")))
            Data.RecordCohort(entry.Metadata, snapshot.participants.Select(p => p.clientNo).ToArray());
        pending.Enqueue(entry); Drain();
    }
    private void CaptureSnapshot()
    {
        if (!CanWrite || sessionManager == null || string.IsNullOrEmpty(sessionManager.CurrentSessionId)) return;
        string id = sessionManager.CurrentSessionId;
        EnsureSession(id, "retained_snapshot");
        if (sessionManager.HasResetControl) RecordEvent("SESSION_RESET_STARTED", id + ":SESSION_RESET_STARTED", observationKind: "retained_snapshot");
        else if (!sessionManager.IsResettingSession && !string.IsNullOrEmpty(sessionManager.SessionStartedAtUtc)) RecordEvent("SESSION_RESET_COMPLETED", id + ":SESSION_RESET_COMPLETED", observationKind: "retained_snapshot");
        if (lobby.IsExperimentStarted && lobby.StartedMode.HasValue)
        {
            RecordStart(id, lobby.StartedEventId, lobby.StartedMode.Value, "retained_snapshot");
            CaptureReveal("retained_snapshot");
            if (shared != null && shared.IsActive) RecordEvent("SHARED_CLASSIFICATION_STARTED", id + ":SHARED_CLASSIFICATION_STARTED:" + reveal.RevealId, observationKind: "retained_snapshot");
            CaptureFinal("retained_snapshot");
        }
    }
    private ExperimentCsvLogStore.Observation CreateObservation(string type, string id, string participant, string kind) => new ExperimentCsvLogStore.Observation {
        Metadata = Data.Get(sessionManager.CurrentSessionId), SessionId = sessionManager.CurrentSessionId, Epoch = sessionManager.SessionEpoch, EventType = type, EventId = id, ParticipantId = participant,
        ObserverClientId = participantRegistry.Network != null ? participantRegistry.Network.ClientNo.ToString(CultureInfo.InvariantCulture) : "",
        ObservedAtUtc = DateTimeOffset.UtcNow, MonotonicSeconds = (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency,
        ObservationKind = kind, CardSetId = sessionManager.CurrentCardSetId };

    private bool SameAudioSession(ExperimentCsvLogStore.Observation entry) =>
        entry != null && entry.SessionId == sessionManager.CurrentSessionId && entry.Epoch == sessionManager.SessionEpoch;

    public bool HasAudioSync(bool end)
    {
        var marker = end ? audioEnd : audioStart;
        return SameAudioSession(marker) && !pending.Contains(marker);
    }

    public string AudioSyncStatus(bool end)
    {
        var marker = end ? audioEnd : audioStart;
        if (SameAudioSession(marker)) return pending.Contains(marker) ? "同期ログ未保存" : "同期マーカー保存済み";
        if (IsAudioSyncPlaying) return "同期音を再生中";
        return audioError == "" ? "同期マーカー未取得" : audioError;
    }

    public bool CanCaptureAudioSync(bool end) =>
        Application.isPlaying && SupportsAudioSync && IsPreparedInCurrentRun && !sessionManager.IsResettingSession && lobby.IsConnected &&
        !IsAudioSyncPlaying && !SameAudioSession(end ? audioEnd : audioStart) &&
        pending.Count == 0 && LastError == "" &&
        (end ? lobby.IsExperimentStarted && finalAgreement.IsBoardConfirmed && AreRequiredAnswersSaved :
            !lobby.HasStartRequestedOrStarted && !finalAgreement.IsBoardConfirmed && lobby.CanStart);

    public void CaptureAudioSync(bool end)
    {
        if (!CanCaptureAudioSync(end)) return;
        audioError = "";
        try
        {
            if (AudioListener.pause || AudioListener.volume <= 0 || AudioSettings.outputSampleRate <= 0)
                throw new InvalidOperationException("Unityの音声出力設定を確認してください");
            audioMarkerObject = new GameObject("Local Audio Sync");
            audioMarkerObject.transform.SetParent(transform, false);
            if (!FindObjectsByType<AudioListener>(FindObjectsSortMode.None).Any(listener => listener.isActiveAndEnabled))
                audioMarkerObject.AddComponent<AudioListener>();
            var source = audioMarkerObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0;
            source.priority = 0;
            int rate = AudioSettings.outputSampleRate;
            int pulses = end ? 3 : 2;
            int interval = (int)Math.Round(rate * AudioPulseInterval);
            int width = (int)Math.Round(rate * AudioPulseSeconds);
            var samples = new float[(pulses - 1) * interval + width];
            for (int pulse = 0; pulse < pulses; pulse++)
            {
                double frequency = end ? 1200 - 200 * pulse : 800 + 200 * pulse;
                for (int i = 0; i < width; i++)
                {
                    double t = (double)i / rate;
                    double ramp = Math.Min(1, Math.Min(t, (double)(width - 1 - i) / rate) / 0.008);
                    samples[pulse * interval + i] = (float)(0.18 * ramp * Math.Sin(2 * Math.PI * frequency * t));
                }
            }
            audioMarkerClip = AudioClip.Create("Audio sync", samples.Length, 1, rate, false);
            if (!audioMarkerClip.SetData(samples, 0)) throw new InvalidOperationException("同期音を生成できません");
            source.clip = audioMarkerClip;

            string type = end ? "AUDIO_SYNC_END" : "AUDIO_SYNC_START";
            var marker = CreateObservation(type, sessionManager.CurrentSessionId + ":" + sessionManager.SessionEpoch + ":" + type, "", "local_audio");
            marker.Metadata = null;
            // Sample the DSP clock between two monotonic reads, near the UTC read.
            double before = (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
            double dsp = AudioSettings.dspTime;
            marker.ObservedAtUtc = DateTimeOffset.UtcNow;
            marker.MonotonicSeconds = (before + (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency) / 2;
            AudioSettings.GetDSPBufferSize(out int bufferLength, out int bufferCount);
            double bufferSeconds = (double)bufferLength * bufferCount / rate;
            double lead = Math.Max(0.20, 2 * bufferSeconds);
            if (lead > 1) throw new InvalidOperationException("音声バッファが大きすぎます");
            marker.AudioSync = new ExperimentCsvLogStore.AudioSyncTiming { SampledDspSeconds = dsp, ScheduledDspSeconds = dsp + lead };
            source.PlayScheduled(marker.AudioSync.ScheduledDspSeconds);
            audioWindowEnd = marker.AudioSync.ScheduledDspSeconds + audioMarkerClip.length + bufferSeconds;
            audioDeadline = Time.realtimeSinceStartupAsDouble + audioWindowEnd - dsp + 2;
            playingMarker = marker;
        }
        catch (Exception error) { FailAudioSync("同期音の再生失敗：" + error.Message); }
    }

    private void UpdateAudioSync()
    {
        if (!IsAudioSyncPlaying) return;
        if (!IsPreparedInCurrentRun || !SameAudioSession(playingMarker) || sessionManager.IsResettingSession ||
            !lobby.IsConnected || AudioListener.pause || AudioListener.volume <= 0 ||
            audioMarkerObject == null || audioMarkerClip == null || AudioSettings.outputSampleRate != audioMarkerClip.frequency ||
            Time.realtimeSinceStartupAsDouble > audioDeadline)
        {
            FailAudioSync("同期音を確認できませんでした。接続と音声出力を確認してください");
            return;
        }
        if (AudioSettings.dspTime < audioWindowEnd) return;
        var marker = playingMarker;
        ReleaseAudioSync();
        if (marker.EventType == "AUDIO_SYNC_END") audioEnd = marker;
        else audioStart = marker;
        pending.Enqueue(marker);
        Drain();
    }

    private void FailAudioSync(string error)
    {
        ReleaseAudioSync();
        audioError = error;
        Debug.LogWarning("[Audio Sync] " + error, this);
    }

    private void ReleaseAudioSync()
    {
        playingMarker = null;
        if (audioMarkerObject != null)
        {
            audioMarkerObject.SetActive(false);
            Destroy(audioMarkerObject);
        }
        if (audioMarkerClip != null) Destroy(audioMarkerClip);
        audioMarkerObject = null;
        audioMarkerClip = null;
    }
    public bool RecordEvent(string eventType, string eventId, string participantId = "", string condition = "", string observationKind = "notification", string participantsAtStart = "")
    {
        if (!CanWrite || sessionManager == null || string.IsNullOrEmpty(sessionManager.CurrentSessionId)) return false;
        var entry = CreateObservation(eventType, eventId, participantId, observationKind); entry.Condition = condition; entry.ParticipantsAtStart = participantsAtStart;
        pending.Enqueue(entry); Drain(); return true;
    }
    public bool TryFlushBeforeReset()
    {
        if (IsAudioSyncPlaying) return false;
        if (!isActiveAndEnabled || !subscribed || !CanWrite) { LastError = "ExperimentLogger is not active / configured as PC Experimenter"; return false; }
        try {
            if (lobby.IsExperimentStarted && lobby.StartedMode == ExperimentManager.ExperimentMode.Proposed &&
                (reveal == null || shared == null || submission == null || (finalAgreement.IsBoardConfirmed && !reveal.HasRevealed)))
                throw new InvalidDataException("Proposed logging sources / committed Reveal are missing");
            CaptureSnapshot(); ObserveAllSubmissions(Kind); Drain();
            if (finalAgreement.IsBoardConfirmed && !AreRequiredAnswersSaved)
            {
                if (LastError == "") LastError = "最終配置または独立回答の必須ログが未保存です";
                return false;
            }
            pendingAbort = lobby.IsExperimentStarted && !finalAgreement.IsBoardConfirmed ? CreateObservation("SESSION_ABORTED", sessionManager.CurrentSessionId + ":SESSION_ABORTED", "", "reset_request_accepted") : null; }
        catch (Exception error) { LastError = error.Message; return false; }
        return pending.Count == 0 && string.IsNullOrEmpty(LastError);
    }
    public void MarkResetAccepted()
    {
        if (CanWrite && pendingAbort != null) { pending.Enqueue(pendingAbort); pendingAbort = null; Drain(); }
    }
    private void Drain()
    {
        if (!CanWrite || pending.Count == 0) return;
        IsSaving = true;
        try
        {
            if (store == null) { store = new ExperimentCsvLogStore(OutputDirectory,observationRunId); Debug.Log("[Experiment Logger] CSV root: " + store.RootDirectory, this); }
            while (pending.Count > 0) { var entry = pending.Peek(); store.Record(entry); pending.Dequeue(); if (entry.FinalPlacements != null) savedFinal.Add(entry.SessionId); if (entry.IndependentAnswers != null) savedIndependent.Add(entry.SessionId); }
            LastError = "";
        }
        catch (Exception error)
        {
            nextRetry = Time.unscaledTime + 5;
            if (LastError != error.Message) Debug.LogError("[Experiment Logger] CSV save failed; event retained for retry: " + error.Message, this);
            LastError = error.Message;
            if(pending.Count>0 && pending.Peek().Metadata!=null)
            {var m=pending.Peek().Metadata;m.saveStatus="failed";try{var data=new ExperimentDataStore(OutputDirectory);data.Save(m);data.RebuildIndex();}catch{}}
        }
        finally { IsSaving = false; }
    }
}
