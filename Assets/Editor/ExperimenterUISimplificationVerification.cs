#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Exercises the public UI commands against real session/lobby/logger components.
public static class ExperimenterUISimplificationVerification
{
    [Serializable] sealed class Report {public bool passed;public string failure="",environment="Unity 6000.3 offline preview / isolated GUID logs; not Quest hardware";public List<string> checks=new List<string>();}
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    public static string LastReport {get;private set;}
    [MenuItem("Tools/Experiment/Verify Simplified Experimenter UI")]
    public static void Run()
    {
        var report=new Report();var owned=new List<ProposedRevealVerification.Endpoint>();
        string folder="Library/ExperimenterUISimplificationVerification/"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(folder);LastReport=folder+"/result.json";
        void Check(bool value,string title){if(!value)throw new Exception(title);report.checks.Add(title);}
        try
        {
            var store=new ExperimentDataStore(folder+"/ids");
            ExperimentDataStore.Metadata Save(string type,string pair,string pid1,string pid2)
            {
                var m=new ExperimentDataStore.Metadata{sessionId=Guid.NewGuid().ToString("N"),epoch=1,condition="Normal",cardSetId="A",expectedParticipantCount=2,createdAtUtc=DateTime.UtcNow.ToString("o"),appVersion="verification",plan=new ExperimentDataPlan{experimentType=type,pairId=pair,participant1Id=pid1,participant2Id=pid2,allocationGroup="G1"}};
                m.relativePath=ExperimentDataStore.RelativePath(m);store.Save(m);return m;
            }
            Save("Main","001","P001","P002");Save("Main","003","P005","P006");Save("Pilot","002","P003","P004");
            Check(store.RebuildIndex(),"fixture index saved");File.Delete(Path.Combine(folder,"ids/session_index.csv"));
            var proposed=store.SuggestNewPair("Main",2);
            Check(proposed.pairId=="002"&&proposed.participant1Id=="P003"&&proposed.participant2Id=="P004","ID suggestions scan metadata even with missing index and gaps");
            var pilot=store.SuggestNewPair("Pilot",1);
            Check(pilot.experimentType=="Pilot"&&pilot.pairId=="001"&&pilot.participant1Id=="P001"&&pilot.participant2Id=="","Pilot and Main retain distinct cohorts; one-person suggestion has no second PID");
            Check(!File.Exists(Path.Combine(folder,"ids/session_index.csv"))&&store.ReadAll().Count==3,"suggestion never confirms or persists identifiers");
            Save("Main","0002","P0003","P0004");
            proposed=store.SuggestNewPair("Main",2);Check(proposed.pairId=="004"&&proposed.participant1Id=="P007","numeric aliases do not cause duplicate suggested IDs");
            var damaged=store.ReadAll().First();File.WriteAllText(Path.Combine(store.DirectoryFor(damaged),"session_metadata.json"),"broken");
            bool rejected=false;try{store.SuggestNewPair("Main",2);}catch{rejected=true;}Check(rejected,"unreadable authoritative metadata blocks suggestion rather than issuing guessed IDs");
            var initial=ProposedRevealVerification.CreateEndpoint(99,1,true);owned.Add(initial);ParticipantVerificationSession.Set(initial.registry,"localRole",ExperimentParticipantRegistry.ClientRole.Experimenter);ParticipantVerificationSession.Call(initial.registry,"Update");
            var initialUI=initial.session.EnsureResetUI();initialUI.Refresh();var initialCanvas=initial.scene.GetRootGameObjects().Single(o=>o.name=="ExperimenterControlPanel");
            Check(initial.session.CurrentSessionId==""&&initialUI.NextAction=="prepare"&&initialCanvas.transform.Find("Management/Prepare").GetComponent<UnityEngine.UI.Button>().interactable,"fresh empty Session ID displays an enabled preparation action");
            ExperimenterControlPanelVerification.Capture(initial,"simplified-initial");EditorSceneManager.ClosePreviewScene(initial.scene);owned.Remove(initial);
            foreach(string type in new[]{"Pilot","Main"})foreach(int count in new[]{1,2})
            {
                var people=Enumerable.Range(1,count).Select(c=>ProposedRevealVerification.CreateEndpoint(c,count,true)).ToArray();owned.AddRange(people);
                var host=ParticipantVerificationSession.Host(people,owned,ExperimentManager.ExperimentMode.Normal);var group=people.Concat(new[]{host}).ToArray();
                var logger=host.components.OfType<ExperimentLogger>().Single();var service=logger.Data;var ui=host.session.EnsureResetUI();ui.Refresh();
                var canvas=host.scene.GetRootGameObjects().Single(o=>o.name=="ExperimenterControlPanel");var basic=canvas.transform.Find("Management");
                UnityEngine.UI.Button Button(string path)=>canvas.transform.Find(path).GetComponent<UnityEngine.UI.Button>();
                string tag=type+"/"+count;
                Check(service.Draft.experimentType=="Test"&&service.Applied.plan.pairId==""&&host.lobby.IsExperimentStarted,tag+" Test runs with no IDs or bindings");
                Check(!basic.Find("ExperimentDataManagement").gameObject.activeSelf&&!basic.Find("Normal").gameObject.activeSelf,tag+" Test hides pair/PID/group/order controls");
                if(type=="Pilot"&&count==1)ExperimenterControlPanelVerification.Capture(host,"simplified-test");
                var processor=Activator.CreateInstance(host.net.GetType().Assembly.GetType("Styly.NetSync.MessageProcessor",true),new object[]{false});ParticipantVerificationSession.Set(host.net,"_messageProcessor",processor);
                var map=(Dictionary<int,string>)processor.GetType().GetField("_clientNoToDeviceId",Flags).GetValue(processor);foreach(var person in people)map[person.net.ClientNo]="headset-"+person.net.ClientNo;
                Button("Management/"+type).onClick.Invoke();ui.Refresh();
                Check(service.Draft.experimentType==type&&service.Draft.pairId=="001"&&service.Draft.participant1Id=="P001"&&service.Draft.participant2Id==(count==2?"P002":""),tag+" type selection proposes editable IDs");
                Check(service.Applied.plan.experimentType=="Test"&&ui.NextAction=="running",tag+" Draft type change preserves active trial and guide");
                // Explicitly end the development trial using the existing Reset confirmation.
                ui.RequestConfirmation();Check(ui.IsConfirmationOpen,tag+" preparation requires explicit confirmation");ui.ConfirmReset();foreach(var person in people)ProposedRevealVerification.Deliver(host,person);ParticipantVerificationSession.Tick(group,16);ui.Refresh();
                Check(service.Applied.plan.experimentType==type&&service.Applied.plan.trialOrder==1&&host.session.CurrentCardSetId=="A"&&host.session.SessionMode==ExperimentManager.ExperimentMode.Normal,tag+" research preparation applies correct type/order/condition/set");
                Check(!host.lobby.StartExperiment()&&ui.NextAction=="binding",tag+" unconfirmed devices block central Start and guide to confirmation");
                void ConfirmDevices()
                {
                    ui.Refresh();
                    basic.Find("ExperimentDataManagement/Device1").GetComponent<TMP_Dropdown>().value=1;
                    Button("Management/ExperimentDataManagement/Bind1").onClick.Invoke();
                    if(count==2){basic.Find("ExperimentDataManagement/SecondBinding/Device2").GetComponent<TMP_Dropdown>().value=2;Button("Management/ExperimentDataManagement/SecondBinding/Bind2").onClick.Invoke();}
                    ui.Refresh();
                }
                if(type=="Main"&&count==2)
                {
                    ExperimenterControlPanelVerification.Capture(host,"dashboard-01-binding",1920,1080);
                    ExperimenterControlPanelVerification.Capture(host,"simplified-main-unconfirmed");
                    Button("Details").onClick.Invoke();ui.Refresh();Check(canvas.transform.Find("Advanced").gameObject.activeSelf&&!basic.gameObject.activeSelf,tag+" details opens without a competing basic panel");
                    Check(canvas.transform.Find("Advanced/ManualPair").GetComponent<TMP_InputField>()!=null,tag+" manual IDs are available in details");
                    ExperimenterControlPanelVerification.Capture(host,"simplified-details");Button("Advanced/CloseDetails").onClick.Invoke();ui.Refresh();Check(basic.gameObject.activeSelf,tag+" details closes to basic flow");
                    var dropdown=basic.Find("ExperimentDataManagement/Device1").GetComponent<TMP_Dropdown>();
                    Check(dropdown.options.Skip(1).Select(option => option.text).SequenceEqual(
                        people.Select(peer => "端末番号 " + peer.lobby.LocalDeviceNumber)),
                        tag+" dropdown matches Quest Lobby numbers for both participants");
                    Check(dropdown.template.GetComponent<UnityEngine.UI.ScrollRect>().content!=null&&dropdown.template.GetComponentInChildren<UnityEngine.UI.Toggle>(true)!=null,tag+" device dropdown has a scroll viewport and selectable items");
                }
                ConfirmDevices();Check(host.lobby.CanStart&&ui.NextAction=="consent",tag+" explicit UI confirmation leads to consent before Start");
                if(type=="Main"&&count==2)
                {
                    host.net.OnAvatarDisconnected.Invoke(1);
                    Button("Management/ExperimentDataManagement/Bind1").onClick.Invoke();
                    ui.Refresh();
                    Check(!host.lobby.CanStart && basic.Find("ExperimentDataManagement/Device1").GetComponent<TMP_Dropdown>().value==0,
                        tag+" disconnect clears selection and rejects stale confirmation before registry polling");
                    ConfirmDevices();
                    map[1]="replacement-headset";service.ObserveConnections();ui.Refresh();Check(!host.lobby.CanStart&&ui.NextAction=="binding",tag+" device replacement invalidates binding");
                    map[1]="headset-1";service.ObserveConnections();Check(!host.lobby.CanStart,tag+" restoring a device key does not silently restore confirmation");ConfirmDevices();
                }
                void Capture(string name, int width=1440, int height=900)
                {
                    if (type == "Main" && count == 2)
                        ExperimenterControlPanelVerification.Capture(host, "final-" + name, width, height);
                }
                void Act(string expected)
                {
                    Check(ui.NextAction == expected, tag + " workflow " + expected);
                    ui.PerformNextAction();
                    ui.Refresh();
                }
                void Marker(bool end)
                {
                    ParticipantVerificationSession.Set(logger, end ? "audioEnd" : "audioStart", new ExperimentCsvLogStore.Observation {
                        SessionId = host.session.CurrentSessionId, Epoch = host.session.SessionEpoch
                    });
                    ui.Refresh();
                }
                void Survey(string action)
                {
                    for (int slot = 0; slot < count; slot++)
                    {
                        Button("Management/Survey/Person" + slot).onClick.Invoke();
                        Act(action);
                    }
                }
                void Omit(int outcome)
                {
                    Button("Details").onClick.Invoke(); ui.Refresh();
                    Button("Advanced/RecordOmission").onClick.Invoke();
                    var dialog = canvas.transform.Find("Omission");
                    Check(dialog.gameObject.activeSelf, tag + " omission requires explicit confirmation");
                    Button("Omission/Outcome"+outcome).onClick.Invoke();
                    Check(dialog.gameObject.activeSelf, tag + " missing reason blocks exception");
                    dialog.Find("Reason").GetComponent<TMP_InputField>().text = "Fixture";
                    Button("Omission/Outcome"+outcome).onClick.Invoke();
                    Check(!dialog.gameObject.activeSelf && File.Exists(Path.Combine(logger.SessionDirectory(host.session.CurrentSessionId),
                        "workflow_exceptions.csv")), tag + " exception saved separately");
                }
                var form = new ExperimentSurveyForms.Form {
                    url = "https://docs.google.com/forms/d/e/FICTIONAL/viewform", participantEntry = "entry.1",
                    districtEntry = "entry.2", trialEntry = "entry.3", pilotValue = "Pilot", mainValue = "本実験",
                    firstValue = "1回目", secondValue = "2回目"
                };
                ParticipantVerificationSession.Set(ui, "surveyForms", new ExperimentSurveyForms {
                    before=form, afterFirst=form, afterSecond=form, exit=form
                });
                Act("consent"); Capture("before-survey",1280,800);
                host.lobby.StartFromUI();
                Check(!host.lobby.HasStartRequestedOrStarted,tag+" legacy UI cannot bypass the survey and recording gate");
                string beforeUrl = (string)typeof(SessionResetUI).GetField("surveyUrl", Flags).GetValue(ui);
                Check(beforeUrl.Contains("entry.1=P001") && !beforeUrl.Contains("entry.3=") &&
                    basic.Find("Survey/QR").GetComponent<UnityEngine.UI.RawImage>().texture != null,
                    tag+" pre-survey QR has correct participant and no trial field");
                Button("Management/Survey/CopyUrl").onClick.Invoke();
                Check(GUIUtility.systemCopyBuffer == beforeUrl,tag+" QR and copy use the same URL");
                Act("preSurvey");
                if (count == 2)
                {
                    ui.PerformNextAction();
                    Check(ui.NextAction == "preSurvey", tag+" repeated confirm does not confirm the other participant");
                    Button("Management/Survey/Person1").onClick.Invoke();
                    Act("preSurvey");
                }
                Act("practice"); Capture("recording");
                if (type == "Pilot" && count == 2) Omit(0); else Act("recordStart");
                Check(ui.NextAction=="audioStart",tag+" recording confirmation does not bypass audio");
                if (type == "Pilot" && count == 2)
                {
                    Omit(0);
                    Check(!logger.HasAudioSync(false) && ui.NextAction == "start",tag+" audio omission does not create a marker");
                }
                else Marker(false);
                string first=host.session.CurrentSessionId;
                Act("start");foreach(var person in people)ProposedRevealVerification.Deliver(host,person);ParticipantVerificationSession.Tick(group,4);ui.Refresh();Check(ui.NextAction=="running",tag+" manual primary Start guides classification");
                void Complete(bool independent)
                {
                    ui.Refresh();
                    var reading = canvas.transform.Find("Monitoring/ReadOnlyStatus").GetComponent<TMP_Text>();
                    Check(reading.text.Contains(independent ? "独立回答中" : "共同分類中"),
                        tag+" monitor follows " + (independent ? "private" : "shared") + " phase");
                    if(type=="Main"&&count==2&&independent)
                        ExperimenterControlPanelVerification.Capture(host,"dashboard-03-independent",1440,900);
                    if(independent)
                    {
                        foreach(var person in people)foreach(string id in person.answers.AnswerCardIds)Check(person.privateBoard.TryPlaceCard(id,"B"),tag+" independent "+person.net.ClientNo+"/"+id);
                        ParticipantVerificationSession.Tick(group,3);foreach(var person in people)Check(person.submission.TrySubmit(),tag+" submit "+person.net.ClientNo);ParticipantVerificationSession.Tick(group,12);
                    }
                    foreach(string id in people[0].placements.CardIds)Check(people[0].placements.SendPlacement(id,"C"),tag+" shared "+id);
                    ParticipantVerificationSession.Tick(group,4); ui.Refresh();
                    var tierC=canvas.transform.Find("Monitoring/TierTable/TierRow2");
                    var tiles=tierC.GetComponentsInChildren<TMP_Text>().Where(text=>text.name=="CardName").ToArray();
                    Check(reading.text.Contains("共同分類中") && tiles.Length==8 &&
                        tiles.Any(text=>text.text.EndsWith(people[0].placements.GetCard(people[0].placements.CardIds.First()).GetComponent<PilotCardFace>().EventName.text)) &&
                        ((RectTransform)tiles[0].transform.parent).anchoredPosition.y != ((RectTransform)tiles[4].transform.parent).anchoredPosition.y,
                        tag+" tier monitor shows eight synchronized cards in two rows");
                    if(type=="Main"&&count==2)
                        ExperimenterControlPanelVerification.Capture(host,independent?"dashboard-04-proposed-shared":"dashboard-02-normal-shared",
                            independent?1920:1280,independent?1080:800);
                    if (type == "Main" && count == 2)
                    {
                        var keys = people[0].placements.CardIds.OrderBy(id => id).ToArray();
                        var trialFolder = logger.SessionDirectory(host.session.CurrentSessionId);
                        var dropPath = Path.Combine(trialFolder, "card_operations.csv");
                        byte[] dropBefore = File.ReadAllBytes(dropPath);
                        var receive = typeof(ExperimentLogger).GetMethod("OnClientChanged", Flags);
                        void Held(int person, string value, bool otherSession = false)
                        {
                            string raw = value == null ? null : otherSession
                                ? "{\"session\":\"old-session\",\"value\":\"none\"}"
                                : SessionVariableTransport.Encode(host.session, value);
                            receive.Invoke(logger, new object[] { people[person].net.ClientNo, FinalAgreementManager.HeldVariable, null, raw });
                        }
                        Held(0, "invalid_card"); Held(0, "none", true);
                        Held(0, "none"); Held(1, "none");
                        Held(0, keys[0]); Held(0, "none"); // Received between UI refreshes, with no Drop.
                        Held(0, keys[0]); Held(0, keys[1] + "," + keys[2]); Held(1, keys[1]);
                        ui.Refresh();
                        Check(logger.HoldMonitorText(people[0].net.ClientNo).Contains(keys[1]) &&
                              logger.HoldMonitorText(people[1].net.ClientNo).Contains(keys[1]), tag+" shared held card is visible for both participants");
                        if (!independent)
                            ExperimenterControlPanelVerification.Capture(host, "card-hold-observation", 1920, 1080);
                        Held(0, null);
                        Held(0, keys[1]); // Retained value must not reopen the peer.
                        Check(logger.HoldMonitorText(people[0].net.ClientNo) == "未観測", tag+" missing variable clears live evidence");
                        Held(0, "none");
                        int reusedClient = people[1].net.ClientNo;
                        string reboundParticipant = service.Applied.plan.participant2Id;
                        typeof(ExperimentLogger).GetMethod("OnDeviceDisconnected", Flags)
                            .Invoke(logger, new object[] { reusedClient });
                        Held(1, keys[2]);
                        Check(logger.HoldMonitorText(reusedClient) == "端末未照合", tag+" lost binding never supplies a participant ID");
                        Check(service.ConfirmBinding(reboundParticipant, reusedClient, "fixture re-identification"),
                            tag+" reused client requires explicit re-identification");
                        Held(1, keys[2]);
                        Check(logger.HoldMonitorText(reusedClient) == "未観測", tag+" retained nonempty value cannot reopen reused client");
                        Held(1, "none");
                        var holdFile = Path.Combine(trialFolder, "card_hold_observations.csv");
                        if (!File.Exists(holdFile))
                        {
                            Directory.CreateDirectory(holdFile);
                            int required = logger.UnsavedCount;
                            ParticipantVerificationSession.Call(logger, "SaveHoldObservations");
                            Check(logger.HoldObservationWarning.Contains("保持ログ保存失敗") &&
                                  logger.UnsavedCount == required && logger.LastError == "",
                                  tag+" blocked sidecar stays queued independently of required logs");
                            Directory.Delete(holdFile);
                        }
                        ParticipantVerificationSession.Call(logger, "SaveHoldObservations");
                        var observations = File.ReadAllLines(holdFile).Skip(1).Select(line => line.Trim('\"').Split(new[] { "\",\"" }, StringSplitOptions.None)).ToArray();
                        Check(observations.Count(row => row[8] == "HOLD_BASELINE_OBSERVED") == 4 &&
                              observations.Count(row => row[8] == "HELD_CARD_REMOVED_OBSERVED") == 2 &&
                              observations.Any(row => row[8] == "HOLD_OBSERVATION_INTERRUPTED" && row[16] == "variable_missing"),
                              tag+" baseline and interruption are separate from received release");
                        Check(observations.Any(row => row[8] == "HOLD_OBSERVATION_INTERRUPTED" && row[16] == "participant_disconnected") &&
                              File.ReadAllBytes(dropPath).SequenceEqual(dropBefore),
                              tag+" disconnect is not a release and the Drop CSV is unchanged");
                        Check(observations.GroupBy(row => row[6]).Any(grouped => grouped.Count() == 3 &&
                              grouped.Select(row => row[15]).Distinct().Count() == 1) &&
                              observations.All(row => row[3] == logger.ObservationRunId && row[15] != ""),
                              tag+" multiple differences share an observation and PC time");
                    }
                    foreach(var person in people)person.agreement.ToggleLocalReady();ParticipantVerificationSession.Tick(group,6);ui.Refresh();
                }
                Complete(false);
                string blockedHoldFile = type == "Main" && count == 2
                    ? Path.Combine(logger.SessionDirectory(first), "card_hold_observations.csv") : null;
                if (blockedHoldFile != null) Directory.CreateDirectory(blockedHoldFile + ".tmp");
                ParticipantVerificationSession.Call(logger, "SaveHoldObservations");
                Capture("end-marker");Check(ui.NextAction=="audioEnd"&&service.Applied.status=="completed"&&service.Applied.saveStatus=="complete",tag+" saved normal finish offers second trial and questionnaire guide");
                var oldBytes=Directory.GetFiles(logger.SessionDirectory(first),"*.csv").ToDictionary(p=>p,File.ReadAllBytes);
                // A save failure must block all continuation, even after a completed result.
                var original=typeof(ExperimentLogger).GetField("store",Flags).GetValue(logger);string bad=Path.GetFullPath(folder+"/bad-"+Guid.NewGuid().ToString("N"));File.WriteAllText(bad,"blocks directory");ParticipantVerificationSession.Set(logger,"store",new ExperimentCsvLogStore(bad));logger.RecordEvent("UI_SAVE_FAILURE",Guid.NewGuid().ToString("N"));ui.Refresh();
                Check(ui.NextAction=="retry"&&!ui.CanReset&&logger.UnsavedCount>0,tag+" failed save blocks next trial");
                if(type=="Main"&&count==2){ExperimenterControlPanelVerification.Capture(host,"simplified-save-error");Button("Collapse").onClick.Invoke();ui.Refresh();Check(canvas.transform.Find("ImportantWarning").GetComponent<TMP_Text>().text!="",tag+" save warning remains visible while collapsed");Button("Collapse").onClick.Invoke();}
                ui.PerformNextAction();Check(host.session.CurrentSessionId==first,tag+" failed retry never resets");ParticipantVerificationSession.Set(logger,"store",original);Check(logger.RetrySave(),tag+" queued save recovers");oldBytes=Directory.GetFiles(logger.SessionDirectory(first),"*.csv").ToDictionary(p=>p,File.ReadAllBytes);ui.Refresh();
                var lockedPlan = service.Draft.Signature;
                Button("Details").onClick.Invoke();ui.Refresh();Button("Advanced/CloseDetails").onClick.Invoke();ui.Refresh();
                Check(!service.SuggestNewPair(type) && service.Draft.Signature==lockedPlan && !host.session.StartNewSession(),
                    tag+" saved first trial cannot be repeated and details preserve pair IDs");
                Marker(true); Act("recordStop");
                string firstUrl = (string)typeof(SessionResetUI).GetField("surveyUrl",Flags).GetValue(ui);
                Check(Uri.UnescapeDataString(firstUrl).Contains("entry.3=1回目"),tag+" first post-survey includes trial order");
                Capture("after-first"); Survey("survey"); Act("surveyDone");
                Check(ui.NextAction=="second",tag+" manual questionnaire acknowledgement unlocks second trial");
                ui.PerformNextAction();Check(ui.IsConfirmationOpen&&service.Draft.trialOrder==2&&service.Draft.participant1Id=="P001"&&host.session.CurrentSessionId==first,tag+" second action inherits Draft and asks before Reset");
                ui.ConfirmReset();foreach(var person in people)ProposedRevealVerification.Deliver(host,person);ParticipantVerificationSession.Tick(group,16);ui.Refresh();
                Check(service.Applied.plan.trialOrder==2&&host.session.SessionMode==ExperimentManager.ExperimentMode.Proposed&&host.session.CurrentCardSetId=="B"&&ui.NextAction=="binding"&&!host.lobby.CanStart,tag+" second trial resets and requires fresh device confirmation");
                if (blockedHoldFile != null)
                {
                    Check(logger.HoldObservationWarning.Contains("保持ログ保存失敗"),
                        tag+" prior unsaved auxiliary rows remain visible after Reset");
                    Directory.Delete(blockedHoldFile + ".tmp");
                    ParticipantVerificationSession.Call(logger, "SaveHoldObservations");
                    Check(File.ReadAllText(blockedHoldFile).Contains("HOLD_OBSERVATION_ENDED") &&
                          !logger.HoldObservationWarning.Contains("保持ログ保存失敗"),
                          tag+" retry writes the previous session ending after Reset");
                    oldBytes[blockedHoldFile] = File.ReadAllBytes(blockedHoldFile);
                }
                ConfirmDevices();Act("recordStart");Check(ui.NextAction=="audioStart",tag+" second session requires a fresh start marker");Marker(false);Act("start");foreach(var person in people)ProposedRevealVerification.Deliver(host,person);ParticipantVerificationSession.Tick(group,4);Complete(true);
                Check(ui.NextAction=="audioEnd"&&logger.AreRequiredAnswersSaved,tag+" two saved trials offer next pair with questionnaire guide");
                Check(oldBytes.All(p=>File.ReadAllBytes(p.Key).SequenceEqual(p.Value)),tag+" first-trial CSVs unchanged after second trial");
                if(type=="Main"&&count==2){ExperimenterControlPanelVerification.Capture(host,"dashboard-05-survey",1440,900);ExperimenterControlPanelVerification.Capture(host,"simplified-pair-complete");ExperimenterControlPanelVerification.Capture(host,"simplified-main-1280x800",1280,800);}
                string second=host.session.CurrentSessionId;
                Check(!service.ClosePair() && !service.SuggestNewPair(type),tag+" pair stays locked until final questionnaire confirmation");
                Marker(true); Act("recordStop"); Capture("after-second");
                Survey("survey"); Capture("exit-survey",1920,1080);
                bool declined = type == "Pilot" && count == 2;
                if (declined) { Omit(1); Button("Management/Survey/Person1").onClick.Invoke(); Act("exitSurvey"); }
                else Survey("exitSurvey");
                Act("surveyDone");
                Capture("summary",1920,1080);
                if (type == "Main" && count == 1)
                {
                    // Lose only the UI-held acknowledgements, as when rebuilding the controller.
                    var memory = (string[,])typeof(SessionResetUI).GetField("surveyChecks", Flags).GetValue(ui);
                    memory[0,0] = memory[1,0] = null;
                    ui.Refresh();
                    Check(ui.NextAction == "reviewPre" && !basic.Find("Survey/QR").GetComponent<UnityEngine.UI.RawImage>().enabled,
                        tag+" lost manual state requests verification without displaying a resubmission QR");
                    Act("reviewPre"); Act("reviewFirst");
                }
                Check(basic.Find("Survey/SurveySummary").GetComponent<TMP_Text>().text.Contains("回答確認 " + (4*count-(declined?1:0)) + "/" + (4*count)), tag+" summary counts all independent slots");
                Act("summary"); Check(ui.NextAction=="pair",tag+" final questionnaire acknowledgement enables pair closure");
                ui.PerformNextAction();ui.Refresh();
                Check(service.Draft.pairId=="002"&&service.Draft.participant1Id=="P00"+(count==2?"3":"2")&&service.Draft.trialOrder==1&&host.session.CurrentSessionId==second&&ui.NextAction=="prepare",tag+" next pair is a proposal only; no automatic Reset or Start");
                if(type=="Main"&&count==2)
                    ExperimenterControlPanelVerification.Capture(host,"dashboard-01-preparation",1920,1080);
                ui.PerformNextAction();Check(ui.IsConfirmationOpen,tag+" next pair still requires preparation confirmation");ui.CancelReset();
                foreach(var e in group) {EditorSceneManager.ClosePreviewScene(e.scene);owned.Remove(e);}
            }
            var only=ProposedRevealVerification.CreateEndpoint(1,1,true);owned.Add(only);
            var admin=ParticipantVerificationSession.Host(new[]{only},owned,ExperimentManager.ExperimentMode.Normal);
            var recorder=admin.components.OfType<ExperimentLogger>().Single();
            recorder.Data.SetDraft(new ExperimentDataPlan{experimentType="Main",pairId="999",participant1Id="P999",allocationGroup="G2",trialOrder=2});
            Check(!admin.session.StartNewSession() && recorder.Data.ValidatePreparation().Contains("1回目"),
                "second trial is rejected without a saved first trial");
            report.passed=true;
        }
        catch(Exception e){report.failure=e.ToString();Debug.LogException(e);}
        finally{foreach(var e in owned)EditorSceneManager.ClosePreviewScene(e.scene);File.WriteAllText(LastReport,JsonUtility.ToJson(report,true));}
    }
}
#endif
