using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

// Scene-local PC adapter. Study identities stay off the network.
public sealed class ExperimentDataManagement
{
    readonly ExperimentSessionManager session;
    readonly ExperimentParticipantRegistry registry;
    readonly Func<string> root;
    readonly string run;
    ExperimentDataPlan draft=new ExperimentDataPlan();
    readonly Dictionary<string,ExperimentDataStore.Metadata> metadata=new Dictionary<string,ExperimentDataStore.Metadata>();
    readonly Dictionary<int,ExperimentDataStore.Binding> bindings=new Dictionary<int,ExperimentDataStore.Binding>();
    string bindingSession, checkedSecondSession;
    string questionnaireSession, closedPairSession, retrySession;
    private static bool IsResearch(ExperimentDataStore.Metadata m) => m != null && m.plan.experimentType != "Test";
    private static bool IsSaved(ExperimentDataStore.Metadata m) => m != null && m.status == "completed" && m.saveStatus == "complete";
    private static bool SamePair(ExperimentDataPlan a, ExperimentDataPlan b) =>
        a.experimentType == b.experimentType && a.pairId == b.pairId &&
        a.participant1Id == b.participant1Id && a.participant2Id == b.participant2Id &&
        a.allocationGroup == b.allocationGroup;
    public bool PairLocked
    {
        get
        {
            var m = IsAdmin ? Get(session.CurrentSessionId) : null;
            return IsResearch(m) && m.sessionId != closedPairSession;
        }
    }
    public bool QuestionnaireAcknowledged => !string.IsNullOrEmpty(questionnaireSession) && questionnaireSession == session.CurrentSessionId;

    public bool AcknowledgeQuestionnaire()
    {
        var m = IsAdmin ? Applied : null;
        if (!PairLocked || !IsSaved(m) || !session.GetComponent<ExperimentLogger>().AreRequiredAnswersSaved) return false;
        questionnaireSession = m.sessionId;
        return true;
    }

    public bool ClosePair()
    {
        var m = IsAdmin ? Applied : null;
        if (!PairLocked || !IsSaved(m) || m.plan.trialOrder != 2 || !QuestionnaireAcknowledged || !HasSavedFirstTrial()) return false;
        closedPairSession = m.sessionId;
        return true;
    }

    internal bool AuthorizeRetry()
    {
        var m = IsAdmin ? Applied : null;
        if (!PairLocked || m == null || IsSaved(m)) return false;
        var previous = m.plan.Copy();
        if (!SetDraft(previous)) return false;
        retrySession = m.sessionId;
        return true;
    }

    internal void ClearRetry() => retrySession = null;
    bool savedFirstTrial;
    public ExperimentDataManagement(ExperimentSessionManager s,ExperimentParticipantRegistry r,Func<string> path,string observerRunId=null){session=s;registry=r;root=path;run=observerRunId??Guid.NewGuid().ToString("N");}
    bool IsAdmin=>registry!=null && registry.IsLocalExperimenter && !Application.isMobilePlatform;
    public ExperimentDataPlan Draft=>draft.Copy();
    public ExperimentDataStore.Metadata Applied=>Get(session.CurrentSessionId)?.Copy();
    public string DraftSignature=>draft.Signature;
    public bool IsControlled=>draft.experimentType!="Test";
    public bool HasDraftChanges {get{try{return Get(session.CurrentSessionId)?.plan.Signature!=draft.Signature;}catch{return true;}}}
    public string LastError {get;private set;}="";
    public string BindingSummary
    {get{EnsureBindingSession();return string.Join("　",bindings.Values.Select(b=>b.participantId+" → 接続 "+b.clientNo+(registry.IsRegisteredParticipant(b.clientNo)&&b.deviceKey==DeviceKey(b.clientNo)?"（確認済み）":"（再確認が必要）")));}}
    public bool SetDraft(ExperimentDataPlan value)
    {
        if(!IsAdmin || session.IsResettingSession || value==null)return false;
        if(value.experimentType!="Test"&&value.experimentType!="Pilot"&&value.experimentType!="Main")return false;
        if (PairLocked)
        {
            var active = Get(session.CurrentSessionId);
            if (!SamePair(active.plan, value) || (value.trialOrder != active.plan.trialOrder &&
                (active.plan.trialOrder != 1 || value.trialOrder != 2 || !IsSaved(active) || !QuestionnaireAcknowledged)))
                return false;
        }
        draft=value.Copy();
        if(IsControlled && draft.TryCondition(out var mode,out string set))session.SetDraft(mode,set,session.DraftExpectedParticipants);
        return true;
    }
    public bool CanSelect(ExperimentManager.ExperimentMode mode,string set,int count) =>
        (!PairLocked || Get(session.CurrentSessionId).expectedParticipantCount == count) &&
        (!IsControlled || draft.TryCondition(out var m,out string s) && mode==m && set==s);
    public string ValidatePreparation()
    {
        var error=draft.Validate(session.DraftExpectedParticipants,session.DraftMode,session.DraftCardSetId);
        if(error!="")return error;
        try
        {
            var active = Get(session.CurrentSessionId);
            if (PairLocked && (!SamePair(active.plan, draft) || active.expectedParticipantCount != session.DraftExpectedParticipants))
                return "ペア情報は固定されています";
            if (draft.experimentType == "Test") return "";
            var store = new ExperimentDataStore(root());
            var trials = store.ReadAll().Where(m => m.plan.experimentType == draft.experimentType && m.plan.pairId == draft.pairId).ToArray();
            if (trials.Any(m => m.plan.trialOrder == draft.trialOrder && IsSaved(m)))
                return "保存済みの試行は再実施できません";
            if (draft.trialOrder == 2 && !trials.Any(m => m.plan.trialOrder == 1 && IsSaved(m) && SamePair(m.plan, draft)))
                return "1回目の結果保存が必要です";
            if (PairLocked && active.plan.trialOrder == draft.trialOrder && retrySession != active.sessionId)
                return "詳細設定で再準備・中断を確認してください";
            if (PairLocked && active.plan.trialOrder != draft.trialOrder &&
                (active.plan.trialOrder != 1 || draft.trialOrder != 2 || !IsSaved(active) || !QuestionnaireAcknowledged))
                return "1回目の保存とアンケートの確認が必要です";
            return store.ValidateCohort(draft);
        }
        catch{return "メタデータを確認できません。保存先を確認してください";}
    }
    internal void Prepare(string id,long epoch,string utc)
    {
        var m=new ExperimentDataStore.Metadata{sessionId=id,epoch=epoch,createdAtUtc=utc,condition=session.DraftMode.ToString(),cardSetId=session.DraftCardSetId,expectedParticipantCount=session.DraftExpectedParticipants,plan=draft.Copy(),appVersion=Application.version};
        m.relativePath=ExperimentDataStore.RelativePath(m);metadata[id]=m;
    }
    internal void PersistPreparation(string id){var m=Get(id);if(m==null)throw new InvalidOperationException("Missing prepared metadata");var store=new ExperimentDataStore(root());store.Save(m);store.RebuildIndex();}
    internal void CancelPreparation(string id)=>metadata.Remove(id);
    internal ExperimentDataStore.Metadata Get(string id)
    {
        if(string.IsNullOrEmpty(id))return null;
        if(metadata.TryGetValue(id,out var known))return known;
        var loaded=new ExperimentDataStore(root()).Find(id);if(loaded!=null)metadata[id]=loaded;return loaded;
    }
    public bool TryResolveParticipant(int client,out string participantId)
    {
        EnsureBindingSession();participantId="";
        if(!registry.IsRegisteredParticipant(client) || registry.Network==null || registry.Network.GetClientVariable(ExperimentParticipantRegistry.RoleVariable,client)!="Participant")return false;
        if(!bindings.TryGetValue(client,out var binding)||DeviceKey(client)==""||binding.deviceKey!=DeviceKey(client))return false;
        participantId=binding.participantId;return true;
    }
    public string StartBlockReason
    {
        get
        {
            try
            {
                var m=Get(session.CurrentSessionId);
                if(m==null)return "新規セッションの準備が必要です（実験情報がありません）";
                if(m.plan.Signature!=draft.Signature)return "次回の実験情報が未適用です。新規セッションを準備してください";
                if(m.plan.experimentType=="Test")return "";
                EnsureBindingSession();
                var active=registry.ParticipantClientNos.ToArray();
                foreach(int client in active)
                    if(!bindings.TryGetValue(client,out var b) || DeviceKey(client)=="" || b.deviceKey!=DeviceKey(client))return "参加者IDと接続端末の対応を確認してください";
                var wanted=new[]{m.plan.participant1Id,m.plan.participant2Id}.Where(x=>x!="").OrderBy(x=>x);
                if(!bindings.Where(p=>active.Contains(p.Key)).Select(p=>p.Value.participantId).OrderBy(x=>x).SequenceEqual(wanted))return "参加者IDの対応が不足または重複しています";
                return "";
            }
            catch{return "実験情報を読み取れません。保存先を確認してください";}
        }
    }
    public static string HashDevice(string value)
    {if(string.IsNullOrEmpty(value))return "";using(var hash=SHA256.Create())return string.Concat(hash.ComputeHash(Encoding.UTF8.GetBytes(value)).Select(b=>b.ToString("x2")));}
    public string DeviceKey(int client)=>HashDevice(registry.Network?.GetDeviceIdByClientNo(client));
    public void InvalidateBindings()=>bindings.Clear();
    public void InvalidateBinding(int client)=>bindings.Remove(client);
    public void ObserveConnections()=>EnsureBindingSession();
    void EnsureBindingSession()
    {
        if(bindingSession!=session.CurrentSessionId){bindings.Clear();bindingSession=session.CurrentSessionId;}
        if(registry.Network==null || !registry.Network.IsReady){bindings.Clear();return;}
        var alive=registry.Network.GetAliveClients(includeStealthClients:true);
        foreach(int client in bindings.Keys.ToArray())
            if(!alive.Contains(client) || !registry.IsRegisteredParticipant(client) || registry.Network.GetClientVariable(ExperimentParticipantRegistry.RoleVariable,client)!="Participant" || bindings[client].deviceKey!=DeviceKey(client))bindings.Remove(client);
    }
    public bool SuggestNewPair(string type)
    {
        LastError="";
        try
        {
            if(!IsAdmin || session.IsResettingSession || PairLocked)return false;
            return SetDraft(new ExperimentDataStore(root()).SuggestNewPair(type,session.DraftExpectedParticipants,metadata.Values));
        }
        catch(Exception e){LastError="ID候補を作成できません。メタデータを確認してください："+e.Message;return false;}
    }
    public bool ConfirmBinding(string participantId,int client,string confirmationReason)
    {
        LastError="";
        try
        {
            if(!IsAdmin || session.IsResettingSession || session.Lobby==null)throw new InvalidOperationException("接続と準備完了を確認してください");
            var m=Get(session.CurrentSessionId);EnsureBindingSession();
            if(m==null || !new[]{m.plan.participant1Id,m.plan.participant2Id}.Contains(participantId) || !ExperimentDataPlan.ParticipantId(participantId))throw new InvalidOperationException("適用済みの参加者IDを選択してください");
            if (!string.IsNullOrEmpty(m.finishedAtUtc)) throw new InvalidOperationException("終了した試行の参加者対応は変更できません");
            if(!registry.IsRegisteredParticipant(client) || registry.Network.GetClientVariable(ExperimentParticipantRegistry.RoleVariable,client)!="Participant" || DeviceKey(client)=="")throw new InvalidOperationException("参加者端末の接続・端末識別を確認してください");
            if(string.IsNullOrWhiteSpace(confirmationReason)||confirmationReason.Length>200)throw new InvalidOperationException("端末を確認した方法を入力してください");
            // One PID per current connection; re-confirmation is explicit, never inferred.
            if(bindings.Any(p=>p.Key!=client && registry.IsRegisteredParticipant(p.Key) && p.Value.participantId==participantId))throw new InvalidOperationException("同じ参加者IDが別の接続に登録されています");
            var b=new ExperimentDataStore.Binding{sessionId=m.sessionId,epoch=m.epoch,participantId=participantId,clientNo=client,deviceKey=DeviceKey(client),confirmedAtUtc=DateTime.UtcNow.ToString("o"),observerRunId=run,reason=confirmationReason};
            new ExperimentDataStore(root()).AppendBinding(m,b);bindings[client]=b;return true;
        }
        catch(Exception e){LastError=e.Message;return false;}
    }
    internal void RecordCohort(ExperimentDataStore.Metadata m,int[] clients)
    {
        if(!IsAdmin)return;
        EnsureBindingSession();
        var store=new ExperimentDataStore(root());
        foreach(int client in clients)
        {
            if(TryResolveParticipant(client,out _))continue;
            store.AppendBinding(m,new ExperimentDataStore.Binding{sessionId=m.sessionId,epoch=m.epoch,participantId="",clientNo=client,deviceKey=DeviceKey(client),confirmedAtUtc=DateTime.UtcNow.ToString("o"),observerRunId=run,role=registry.Network?.GetClientVariable(ExperimentParticipantRegistry.RoleVariable,client)??"unknown",reason="unassigned_at_start; do not infer participant identity"});
        }
    }
    public bool HasSavedFirstTrial()
    {
        var m=Applied;if(m==null)return false;
        if(checkedSecondSession!=m.sessionId)
        {
            savedFirstTrial=new ExperimentDataStore(root()).ReadAll().Any(x=>x.plan.experimentType==m.plan.experimentType && x.plan.pairId==m.plan.pairId && x.plan.participant1Id==m.plan.participant1Id && x.plan.participant2Id==m.plan.participant2Id && x.plan.allocationGroup==m.plan.allocationGroup && x.plan.trialOrder==1 && x.status=="completed" && x.saveStatus=="complete");
            checkedSecondSession=m.sessionId;
        }
        return savedFirstTrial;
    }
    public bool PrepareSecondDraft()
    {
        var m=Applied;if(!QuestionnaireAcknowledged || !IsAdmin || m==null || m.status!="completed" || m.saveStatus!="complete" || m.plan.experimentType=="Test" || m.plan.trialOrder!=1)return false;
        var next=m.plan.Copy();next.trialOrder=2;if(!SetDraft(next))return false;next.TryCondition(out var mode,out string set);return session.SetDraft(mode,set,m.expectedParticipantCount);
    }
}
