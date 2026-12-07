using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

public sealed partial class ExperimentLogger
{
    private sealed class HoldPeer
    {
        public string Participant, Device;
        public string[] Cards;
        public bool Interrupted;
    }

    private static readonly string[] HoldColumns = {
        "schema_version", "session_id", "session_epoch", "observer_run_id", "condition", "card_set_id",
        "observation_id", "event_id", "event_type", "participant_client_id", "participant_id",
        "card_id", "previous_cards", "current_cards", "observed_time_utc", "session_elapsed_seconds", "reason"
    };
    private readonly Dictionary<int, HoldPeer> holdPeers = new Dictionary<int, HoldPeer>();
    private readonly Dictionary<string, List<string[]>> pendingHolds = new Dictionary<string, List<string[]>>();
    private string holdSession, closedHoldSession, holdPath, holdCondition, holdSet, holdSaveError;
    private long holdEpoch;
    private float nextHoldSave;
    private bool holdInterrupted;

    public string HoldObservationWarning
    {
        get
        {
            int count = pendingHolds.Values.Sum(rows => rows.Count);
            string saving = holdSaveError != null ? $"保持ログ保存失敗（未保存 {count}件、再試行中）" :
                pendingHolds.Count > 0 ? $"保持ログ未保存 {count}件" : "";
            return string.Join(" ／ ", new[] { holdInterrupted ? "保持観測に中断あり" : "", saving }
                .Where(value => value.Length != 0));
        }
    }

    private bool CanObserveHolds => CanWrite && network != null && network.IsReady &&
        cardLoggingSession != null && cardLoggingSession == sessionManager.CurrentSessionId &&
        cardLoggingSession != closedHoldSession && sessionManager.IsLocalInitialized &&
        !sessionManager.IsResettingSession && lobby.IsExperimentStarted &&
        placement != null && placement.IsSharedPlacementPhase && !finalAgreement.IsBoardConfirmed;

    private bool BeginHoldObservation()
    {
        if (!CanObserveHolds) return false;
        if (holdSession != null) return true;
        var applied = Data.Applied;
        if (applied == null || applied.sessionId != cardLoggingSession ||
            applied.epoch != sessionManager.SessionEpoch || !HasMonotonicTiming) return false;
        try
        {
            holdPath = Path.Combine(SessionDirectory(applied.sessionId), "card_hold_observations.csv");
        }
        catch (Exception error)
        {
            holdSaveError = error.Message;
            return false;
        }
        holdSession = applied.sessionId;
        holdEpoch = applied.epoch;
        holdCondition = applied.condition;
        holdSet = applied.cardSetId;
        if (!pendingHolds.ContainsKey(holdPath)) pendingHolds.Add(holdPath, new List<string[]>());
        holdInterrupted = false;
        return true;
    }

    private void UpdateHoldObservation()
    {
        if (holdSession != null && !CanObserveHolds)
            CloseHoldObservation("shared_phase_ended", false);
        if (BeginHoldObservation())
        {
            var alive = new HashSet<int>(network.GetAliveClients(includeStealthClients: true));
            foreach (var entry in holdPeers.ToArray())
            {
                var peer = entry.Value;
                if (!peer.Interrupted && (!alive.Contains(entry.Key) ||
                    !TryIdentifyHoldPeer(entry.Key, out var participant, out var device) ||
                    participant != peer.Participant || device != peer.Device))
                    InvalidateHoldPeer(entry.Key, alive.Contains(entry.Key) ? "binding_lost" : "participant_disconnected");
            }
            foreach (int client in participantRegistry.ParticipantClientNos)
                if (alive.Contains(client) && !holdPeers.ContainsKey(client))
                    ObserveHoldValue(client, network.GetClientVariable(FinalAgreementManager.HeldVariable, client), true);
        }
        if (pendingHolds.Count != 0 && Time.unscaledTime >= nextHoldSave) SaveHoldObservations();
    }

    private bool TryIdentifyHoldPeer(int client, out string participant, out string device)
    {
        participant = device = "";
        if (client <= 0 || client == network.ClientNo || !sessionManager.HasClientAcknowledged(client) ||
            !participantRegistry.IsRegisteredParticipant(client) ||
            network.GetClientVariable(ExperimentParticipantRegistry.RoleVariable, client) != "Participant") return false;
        device = Data.DeviceKey(client);
        if (string.IsNullOrEmpty(device)) return false;
        if (Data.TryResolveParticipant(client, out participant)) return true;
        // Test mode has no participant registration workflow. Keep the ID empty.
        return Data.Applied?.plan.experimentType == "Test";
    }

    internal static string[] ParseHoldCards(string value, IReadOnlyCollection<string> expected)
    {
        if (value == "none") return Array.Empty<string>();
        if (string.IsNullOrEmpty(value)) return null;
        var cards = value.Split(',');
        return cards.Distinct(StringComparer.Ordinal).Count() == cards.Length &&
            cards.All(expected.Contains) ? cards.OrderBy(id => id, StringComparer.Ordinal).ToArray() : null;
    }

    private void ObserveHoldValue(int client, string raw, bool baselineOnly = false)
    {
        if (client <= 0 || network == null || client == network.ClientNo || !BeginHoldObservation()) return;
        if (!TryIdentifyHoldPeer(client, out var participant, out var device))
        {
            if (holdPeers.ContainsKey(client) || participantRegistry.IsRegisteredParticipant(client))
                InvalidateHoldPeer(client, "binding_lost");
            return;
        }
        var cards = ParseHoldCards(SessionVariableTransport.Decode(sessionManager, raw), placement.CardIds);
        if (cards == null)
        {
            if (holdPeers.ContainsKey(client))
                InvalidateHoldPeer(client, raw == null ? "variable_missing" : "invalid_or_other_session_value");
            return;
        }
        ObserveHoldCards(client, participant, device, cards, baselineOnly);
    }

    private void ObserveHoldCards(int client, string participant, string device, string[] cards, bool baselineOnly)
    {
        if (holdPeers.TryGetValue(client, out var peer) && !peer.Interrupted &&
            (peer.Participant != participant || peer.Device != device))
            InvalidateHoldPeer(client, "binding_changed");
        if (peer != null && peer.Interrupted && (baselineOnly || cards.Length != 0)) return;

        if (peer == null || peer.Interrupted)
        {
            holdPeers[client] = new HoldPeer { Participant = participant, Device = device, Cards = cards };
            QueueHoldRows(client, participant, null, cards, "HOLD_BASELINE_OBSERVED", "");
        }
        else if (!baselineOnly && !peer.Cards.SequenceEqual(cards))
        {
            QueueHoldRows(client, participant, peer.Cards, cards, null, "");
            peer.Cards = cards;
        }
    }

    private void InvalidateHoldPeer(int client, string reason)
    {
        if (holdSession == null || client <= 0 || client == network?.ClientNo) return;
        if (!holdPeers.TryGetValue(client, out var peer))
        {
            // Prevent a reconnect from treating retained state as a live transition.
            holdPeers[client] = new HoldPeer { Interrupted = true };
            holdInterrupted = true;
            QueueHoldRows(client, "", null, null, "HOLD_OBSERVATION_INTERRUPTED", reason);
            return;
        }
        if (peer.Interrupted) return;
        peer.Interrupted = true;
        holdInterrupted = true;
        QueueHoldRows(client, peer.Participant, peer.Cards, null, "HOLD_OBSERVATION_INTERRUPTED", reason);
    }

    private void CloseHoldObservation(string reason, bool interrupted)
    {
        if (holdSession == null) return;
        foreach (var entry in holdPeers)
            if (!entry.Value.Interrupted)
                QueueHoldRows(entry.Key, entry.Value.Participant, entry.Value.Cards, null,
                    interrupted ? "HOLD_OBSERVATION_INTERRUPTED" : "HOLD_OBSERVATION_ENDED", reason);
        QueueHoldRows(0, "", null, null,
            interrupted ? "HOLD_OBSERVATION_INTERRUPTED" : "HOLD_OBSERVATION_ENDED", reason);
        holdInterrupted |= interrupted;
        closedHoldSession = holdSession;
        holdSession = null;
        holdPeers.Clear();
    }

    private void QueueHoldRows(int client, string participant, string[] previous, string[] current, string type, string reason)
    {
        string utc = DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture);
        string elapsed = store?.HoldElapsed(holdSession, (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency) ?? "";
        string observation = Guid.NewGuid().ToString("N");
        if (!pendingHolds.TryGetValue(holdPath, out var rows))
            pendingHolds.Add(holdPath, rows = new List<string[]>());
        void Add(string eventType, string card) => rows.Add(new[] {
            "1", holdSession, holdEpoch.ToString(CultureInfo.InvariantCulture), observationRunId, holdCondition, holdSet,
            observation, Guid.NewGuid().ToString("N"), eventType,
            client == 0 ? "" : client.ToString(CultureInfo.InvariantCulture), participant ?? "", card,
            previous == null ? "" : string.Join(";", previous), current == null ? "" : string.Join(";", current),
            utc, elapsed, reason
        });
        if (type != null) { Add(type, ""); return; }
        foreach (string card in previous.Except(current)) Add("HELD_CARD_REMOVED_OBSERVED", card);
        foreach (string card in current.Except(previous)) Add("HELD_CARD_ADDED_OBSERVED", card);
    }

    internal static void SaveHoldRows(string path, List<string[]> pendingRows)
    {
        var rows = File.Exists(path) ? ExperimentCsvLogStore.ReadCsv(path) : new List<string[]> { HoldColumns };
        if (rows.Count == 0 || !rows[0].SequenceEqual(HoldColumns) ||
            rows.Skip(1).Any(row => row.Length != HoldColumns.Length ||
                (pendingRows.Count != 0 && !row.Skip(1).Take(5).SequenceEqual(pendingRows[0].Skip(1).Take(5)))))
            throw new InvalidDataException("把持観測CSVの識別情報が一致しません");
        var ids = new HashSet<string>(rows.Skip(1).Select(row => row[7]));
        rows.AddRange(pendingRows.Where(row => ids.Add(row[7])));
        ExperimentCsvLogStore.WriteAtomic(path, rows);
    }

    private void SaveHoldObservations()
    {
        nextHoldSave = Time.unscaledTime + .5f;
        holdSaveError = null;
        foreach (var batch in pendingHolds.ToArray())
        {
            try
            {
                SaveHoldRows(batch.Key, batch.Value);
                pendingHolds.Remove(batch.Key);
            }
            catch (Exception error)
            {
                if (holdSaveError == null) holdSaveError = error.Message;
            }
        }
    }

    public string HoldMonitorText(int client)
    {
        if (client <= 0 || network == null || !network.IsReady ||
            !network.GetAliveClients(includeStealthClients: true).Contains(client)) return "切断";
        if (!TryIdentifyHoldPeer(client, out var participant, out var device)) return "端末未照合";
        if (!CanObserveHolds || !holdPeers.TryGetValue(client, out var peer) || peer.Interrupted ||
            peer.Participant != participant || peer.Device != device) return "未観測";
        if (peer.Cards.Length == 0) return "なし（観測済み）";
        return string.Join("、", peer.Cards.Select(id =>
        {
            string name = placement.GetCard(id)?.GetComponent<PilotCardFace>()?.EventName?.text;
            return string.IsNullOrEmpty(name) ? id : id + " " + name;
        }));
    }
}
