using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Globalization;
using System.Diagnostics;
using BepInEx;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
using Player=NuclearOption.Networking.Player;

namespace NuclearCrashLab
{
 [BepInPlugin("jp.nuclearoption.crashlab", "Nuclear Option Crash Lab", "0.6.1")]
 public sealed partial class NativeLab:BaseUnityPlugin
 {
  internal static NativeLab Instance;
  const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
  string root,takeDir;State state=new State();Scenario scenario=new Scenario();
  Unit target;List<UnitPart> owned=new List<UnitPart>();Player player;Airbase reference;GameObject arena;
  Vector3 anchorOffset=new Vector3(1500,500,1000),lastReference;Camera camera;Behaviour cameraController;
  bool ready,busy,overlay=true;float began,nextPoll,nextStatus,nextSample;int takeIndex;
  StreamWriter telemetry,contacts;VideoEncoder encoder;RenderTexture captureTarget;bool capturing;
  string pendingCapture;
  readonly List<Object> stageObjects=new List<Object>();
  internal static Type Find(string name)=>AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType(name,false)).FirstOrDefault(t=>t!=null)??AccessTools.TypeByName(name);
  static readonly Dictionary<Type,Dictionary<string,FieldInfo>> optionalFields=new Dictionary<Type,Dictionary<string,FieldInfo>>();
  static object Get(object o,string n){if(o==null)return null;var type=o.GetType();if(!optionalFields.TryGetValue(type,out var fields))optionalFields[type]=fields=new Dictionary<string,FieldInfo>();if(!fields.TryGetValue(n,out var field)){for(var t=type;t!=null&&field==null;t=t.BaseType)field=t.GetField(n,All|BindingFlags.DeclaredOnly);fields[n]=field;}return field?.GetValue(o);}
  static void Set(object o,string n,object value){var f=AccessTools.Field(o.GetType(),n);if(f!=null)f.SetValue(o,value);}
  static void Atomic(string path,object data){string tmp=path+".tmp";File.WriteAllText(tmp,JsonConvert.SerializeObject(data,Formatting.Indented));if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);}
  IEnumerator Start()
  {
   InitializeHost();
   SaveRuntimeProfile();
   if(!legacyBench){state.Phase="Idle";state.Message="Open Crash Lab using its main-menu button.";SaveState();if(contentSession!=null)StartCoroutine(AutoOpenContentSession());yield break;}
   BeginSessionSettings();
   var boot=StartLab();while(boot.MoveNext())yield return boot.Current;
  }
  IEnumerator StartLab()
  {
   var sequence=Boot();
   while(true){object next;try{if(!sequence.MoveNext())break;next=sequence.Current;}catch(Exception e){Fail(e);if(Environment.GetEnvironmentVariable("NO_CRASH_AUTOTEST")=="1"){Atomic(Path.Combine(root,"smoke-result.json"),new{passed=false,error=e.ToString()});Application.Quit(1);}yield break;}yield return next;}
   ready=true;state.Phase="Ready";state.Message="Native physics ready. Prepare a vehicle in the Crash Lab panel.";SaveState();
   Logger.LogInfo("CRASH_LAB_READY nativePhysics=True");
   if(Environment.GetEnvironmentVariable("NO_CRASH_AUTOTEST")=="1")StartCoroutine(Safe(AutoTest()));
  }
  IEnumerator Safe(IEnumerator routine)
  {
   while(true){object next;try{if(!routine.MoveNext())yield break;next=routine.Current;}catch(Exception e){Fail(e);if(Environment.GetEnvironmentVariable("NO_CRASH_AUTOTEST")=="1"){Atomic(Path.Combine(root,"smoke-result.json"),new{passed=false,error=e.ToString()});Application.Quit(1);}yield break;}yield return next;}
  }
  IEnumerator Boot()
  {
   LoadingStage("Blueprints");float deadline=Time.realtimeSinceStartup+600;var api=Find("Blueprinter.Api");
   while(api!=null&&api.GetProperty("CurrentState",All)?.GetValue(null)?.ToString()!="Ready"&&Time.realtimeSinceStartup<deadline){var phase=api.GetProperty("CurrentState",All)?.GetValue(null)?.ToString();LoadingStage(phase);state.Message="Loading native mods: "+phase;SaveState();yield return new WaitForSecondsRealtime(1);}
   if(api!=null&&api.GetProperty("CurrentState",All)?.GetValue(null)?.ToString()!="Ready")throw new Exception("Blueprinter loading timed out");
   LoadingStage("Native mission");var pt=Find("NuclearOption.BuildScripts.CommandLineArgParser");var parser=Object.FindObjectOfType(pt);if(parser==null)throw new Exception("Native mission launcher unavailable");SaveParserSettings(parser);pt.GetField("missionName",All).SetValue(parser,legacyBench?"Superheavy Ground Test - Solo":LabMissionName);pt.GetField("port",All).SetValue(parser,28888);pt.GetField("SocketType",All).SetValue(parser,NuclearOption.Networking.SocketType.Offline);pt.GetField("state",All).SetValue(parser,GameState.SinglePlayer);var host=pt.GetMethod("parseAutoHost",All);if(GameManager.gameState!=GameState.SinglePlayer)host.Invoke(parser,new[]{Activator.CreateInstance(host.GetParameters()[0].ParameterType)});
   deadline=Time.realtimeSinceStartup+100;while((GameManager.gameState!=GameState.SinglePlayer||!Object.FindObjectsOfType<Airbase>().Any(b=>b.CurrentHQ))&&Time.realtimeSinceStartup<deadline)yield return new WaitForSecondsRealtime(.3f);
   if(GameManager.gameState!=GameState.SinglePlayer)throw new Exception("Native single-player session did not start");
   yield return new WaitForSecondsRealtime(7);
   player=Object.FindObjectsOfType<Player>().First(p=>p.IsLocalPlayer);reference=Object.FindObjectsOfType<Airbase>().First(b=>b.CurrentHQ&&!b.CurrentHQ.preventJoin);player.SetFaction(reference.CurrentHQ,false);
   new Harmony("jp.nuclearoption.crashlab.controls").CreateClassProcessor(typeof(NeutralInputs)).Patch();
   new Harmony("jp.nuclearoption.crashlab.missiles").CreateClassProcessor(typeof(MissileDetonationWitness)).Patch();
   new Harmony("jp.nuclearoption.crashlab.missile-impact").CreateClassProcessor(typeof(MissileImpactWitness)).Patch();
   new Harmony("jp.nuclearoption.crashlab.missile-collision-scope").CreateClassProcessor(typeof(MissileCollisionScope)).Patch();
   new Harmony("jp.nuclearoption.crashlab.missile-collision-hit").CreateClassProcessor(typeof(MissileLinecastWitness)).Patch();
   new Harmony("jp.nuclearoption.crashlab.missile-tracking").CreateClassProcessor(typeof(MissileTrackingWitness)).Patch();
   new Harmony("jp.nuclearoption.crashlab.local-ui").CreateClassProcessor(typeof(LabLocalAircraftUI)).Patch();
   new Harmony("jp.nuclearoption.crashlab.hud-reports").CreateClassProcessor(typeof(LabAircraftReport)).Patch();
   new Harmony("jp.nuclearoption.crashlab.target-camera").CreateClassProcessor(typeof(LabTargetCameraDetach)).Patch();
   new Harmony("jp.nuclearoption.crashlab.camera-origin").CreateClassProcessor(typeof(LabCameraOrigin)).Patch();
   new Harmony("jp.nuclearoption.crashlab.menu-pause").CreateClassProcessor(typeof(LabPauseMenu)).Patch();
   new Harmony("jp.nuclearoption.crashlab.menu-resume").CreateClassProcessor(typeof(LabResumeMenu)).Patch();
   new Harmony("jp.nuclearoption.crashlab.ejection-timeline").CreateClassProcessor(typeof(LabEjectionWitness)).Patch();
   CreateLabCamera();DisableNativeHUDUpdates();
   var catalog=Encyclopedia.Lookup.Values.OfType<UnitDefinition>().Where(d=>d&&d.unitPrefab&&(d.unitPrefab.GetComponent<Aircraft>()||d.unitPrefab.GetComponent<GroundVehicle>()||d.unitPrefab.GetComponent<Ship>())).GroupBy(d=>d.jsonKey).Select(g=>g.First()).Select(d=>new CatalogEntry{Key=d.jsonKey,Name=string.IsNullOrEmpty(d.unitName)?d.name:d.unitName,Code=(d as AircraftDefinition)?.code,Kind=d.unitPrefab.GetComponent<Aircraft>()?"Aircraft":d.unitPrefab.GetComponent<Ship>()?"Ship":"Ground vehicle"}).OrderBy(d=>d.Kind).ThenBy(d=>d.Key).ToArray();
   foreach(var entry in catalog){if(entry.Key=="jp_superheavy_ground_test")entry.Name="Courier";if(entry.Key=="jp_bg280_bomber")entry.Name="Bastion";}
   Atomic(Path.Combine(root,"catalog.json"),catalog);Atomic(Path.Combine(root,"engine.json"),new{product=Application.productName,unity=Application.unityVersion,gameAssembly=Hash(typeof(Aircraft).Assembly.Location),nativePhysics=true,damageOverride=false,vehicleCount=catalog.Length});
   ExportEquipment();ExportMissiles();ExportShells();BuildArena();Time.timeScale=0;LoadingStage("Ready");
  }
  static string Hash(string path){using(var h=System.Security.Cryptography.SHA256.Create())using(var f=File.OpenRead(path))return BitConverter.ToString(h.ComputeHash(f)).Replace("-","").ToLowerInvariant();}
  void Update()
  {
   if(root==null)return;
   UpdateHost();
   if(!labActive){if(Time.realtimeSinceStartup>=nextPoll){nextPoll=Time.realtimeSinceStartup+.1f;ReadCommands();}return;}
   SamplePerformanceFrame();
   if(legacyBench&&Input.GetKeyDown(KeyCode.F1))panelVisible=!panelVisible;if(Input.GetKeyDown(KeyCode.F2))scenario.DiagnosticMode=scenario.DiagnosticMode=="None"?"Health":"None";
   if(Time.realtimeSinceStartup>=nextPoll){nextPoll=Time.realtimeSinceStartup+.1f;ReadCommands();}
   if(!ready)return;
   UpdateMissileTrial();
   if(Time.realtimeSinceStartup>=nextStatus){nextStatus=Time.realtimeSinceStartup+.1f;Sample();UpdateFeatures();SaveState();}
   if(state.Phase=="Running"&&!scenario.ManualFinish&&Time.time-began>=scenario.Duration)
    FinishTrial("duration", "Trial duration reached. Results saved.");
  }
  void LateUpdate()
  {
   if(!ready||!camera||!arena)return;
   captureSession?.Refresh();
   if(reference&&reference.transform.position!=lastReference){arena.transform.position=reference.transform.position+anchorOffset;lastReference=reference.transform.position;}
   Vector3 center=arena.transform.position;Vector3 focus=target?target.transform.position:center+new Vector3(0,15,0);
   if(!labMenuOpen)UpdateLabCamera();
   if(pendingCapture!=null){string path=pendingCapture;pendingCapture=null;Capture(path,false);}
   if(state.Recording&&Time.timeScale>0)Capture(null,true);
  }
  void ReadCommands()
  {
   foreach(string file in Directory.GetFiles(Path.Combine(root,"commands"),"*.json").OrderBy(f=>f).Take(12))
   {
    try{var command=JsonConvert.DeserializeObject<Command>(File.ReadAllText(file));if(command==null||!Guid.TryParse(command.Id,out _))throw new Exception("Invalid command id");Handle(command);}
    catch(Exception e){Fail(e,false);}
    finally{try{File.Move(file,Path.Combine(root,"done",Path.GetFileName(file)));}catch{}}
   }
  }
  void Handle(Command command)
  {
   if(command.Action=="open-lab"){OpenIntegratedLab();return;}
   if(command.Action=="close-lab"){CloseIntegratedLab();return;}
   if(command.Action=="panel"){panelVisible=!panelVisible;return;}
   if(IsPrivateProfile&&command.Action=="panel-tab"){if(command.Index<0||command.Index>5)throw new Exception("Unknown panel tab");panelTab=command.Index;panelVisible=true;return;}
   if(IsPrivateProfile&&command.Action=="review-ejection"){
    if(state.Phase!="Running"||!(target is Aircraft aircraft)||!aircraft.pilots.Any(p=>p&&p.HasEjectionSeat()))throw new InvalidOperationException("A running ejection-capable aircraft is required");
    aircraft.StartEjectionSequence();return;
   }
   if(IsPrivateProfile&&command.Action=="panel-frame"){StartCoroutine(SavePanelFrame());return;}
   if(IsPrivateProfile&&command.Action=="camera-info"){SaveCameraInfo();return;}
   if(IsPrivateProfile&&command.Action=="review-pause-menu"){
    var ui=Object.FindObjectOfType<GameplayUI>();
    if(command.Index==1)AccessTools.Method(typeof(GameplayUI),"PauseGame").Invoke(ui,null);
    else AccessTools.Method(Find("LeaderboardMenu"),"Close").Invoke(Get(ui,"leaderboardMenu"),null);
    return;
   }
   if(IsPrivateProfile&&command.Action=="review-audio"){
    Atomic(Path.Combine(root,"audio.json"),new{AudioListener.pause,Time.timeScale,labMenuOpen,listeners=Object.FindObjectsOfType<AudioListener>().Count(listener=>listener.enabled)});return;
   }
   if(IsPrivateProfile&&command.Action=="review-preset"){
    if(command.Index==1)SavePreset(command.ContentMode,command.Scenario);
    else {LoadPreset(command.ContentMode);Atomic(Path.Combine(root,"loaded-preset.json"),draft);}
    return;
   }
   if(IsPrivateProfile&&command.Action=="camera-config-reload"){Config.Reload();return;}
   if(IsPrivateProfile&&command.Action=="camera-input"){TestCameraInput(command);return;}
   if(IsPrivateProfile&&command.Action=="camera-input-remove"){RemoveCameraTestInput();return;}
   if(IsPrivateProfile&&command.Action=="camera-shift"){var origin=Object.FindObjectOfType<FloatingOrigin>();AccessTools.Method(typeof(FloatingOrigin),"OriginShift").Invoke(origin,new object[]{new Vector3(command.X,command.Y,command.Z)});return;}
   if(IsPrivateProfile&&command.Action=="camera-pose"){camera.transform.SetPositionAndRotation(new Vector3(command.X,command.Y,command.Z),Quaternion.LookRotation((target.transform.position-new Vector3(command.X,command.Y,command.Z)).normalized));SeedFreeCamera();return;}
   if(IsPrivateProfile&&command.Action=="camera-aim-part"){var collider=owned.Where(p=>p).SelectMany(p=>p.GetComponentsInChildren<Collider>()).First(c=>c&&c.enabled&&!c.isTrigger&&c.bounds.size.magnitude>3);var aim=collider.bounds.center;camera.transform.SetPositionAndRotation(aim+target.transform.right*60,Quaternion.LookRotation(-target.transform.right));SeedFreeCamera();Atomic(Path.Combine(root,"aim-part.json"),new{part=collider.name,position=camera.transform.position.ToString(),aim=aim.ToString()});return;}
   if(IsPrivateProfile&&command.Action=="menu-layout"){SaveMenuLayout();return;}
   if(IsPrivateProfile&&command.Action=="menu-click"){EnsureMenuButton();if(!menuButton||!menuButton.IsInteractable())throw new Exception("Crash Lab main-menu button is unavailable");menuButton.onClick.Invoke();return;}
   if(IsPrivateProfile&&command.Action=="content-list"){RefreshModChoices();Atomic(Path.Combine(root,"content-mods.json"),availableMods.Select(m=>new{m.Id,m.Name,m.Version,m.Guids,dependencies=m.Needs.Select(n=>n.Id).ToArray()}));return;}
   if(IsPrivateProfile&&command.Action=="content-choose"){RefreshModChoices();choosingMods=true;panelVisible=true;foreach(var id in command.ModIds??new string[0])chosenMods.Add(id);return;}
   if(IsPrivateProfile&&command.Action=="start-content"){BeginContentProfile(command.ContentMode,command.ModIds);return;}
   if(!ready&&command.Action!="quit")throw new Exception("Native session is still loading");
   if(command.Action!="quit")RequireActiveLab();
   if(labMenuOpen&&command.Action!="quit")throw new InvalidOperationException("Close the pause menu to use trial controls");
   if(batchActive&&(command.Action=="run"||command.Action=="prepare"||command.Action=="batch"))throw new Exception("A batch is running. Cancel it before starting another trial.");
   if(command.Action=="prepare"||command.Action=="run"||command.Action=="batch"){
    if(busy)throw new InvalidOperationException("Wait for vehicle preparation");
    if(command.Scenario!=null)Validate(command.Scenario);
    if(command.Action=="batch")ValidateBatch(command.Trials);
    if(state.Phase=="Running")FinishTrial("replaced", "Previous trial ended and saved.");
    if(command.Scenario!=null&&command.Action!="batch")scenario=command.Scenario;
   }
   if(command.Action=="camera"&&command.Scenario!=null){Validate(command.Scenario);var visual=command.Scenario;scenario.CameraMode=visual.CameraMode;scenario.CameraX=visual.CameraX;scenario.CameraY=visual.CameraY;scenario.CameraZ=visual.CameraZ;scenario.CameraSpeed=visual.CameraSpeed;scenario.CameraSensitivity=visual.CameraSensitivity;scenario.ShowPrediction=visual.ShowPrediction;scenario.DiagnosticMode=visual.DiagnosticMode;if(!string.IsNullOrEmpty(visual.ShellKey))draft.ShellKey=visual.ShellKey;if(!string.IsNullOrEmpty(visual.MissileKey))draft.MissileKey=visual.MissileKey;}
   if(command.Action=="record"&&command.Scenario!=null&&!state.Recording){Validate(command.Scenario);scenario.RecordWidth=command.Scenario.RecordWidth;scenario.RecordHeight=command.Scenario.RecordHeight;scenario.RecordFps=command.Scenario.RecordFps;}
   switch(command.Action)
   {
    case "prepare":case "run":if(busy)throw new Exception("Wait for vehicle preparation");StartCoroutine(Safe(Prepare(command.Action=="run")));break;
    case "batch":if(busy)throw new Exception("Wait for vehicle preparation");StartCoroutine(Safe(Batch(command.Trials)));break;
    case "cancel-batch":if(!batchActive)throw new Exception("No batch is running");batchCancel=true;FinishPerformance();StopRecording();Time.timeScale=0;state.Phase="Cancelled";state.Message="Batch cancelled; completed results preserved";WriteSummary();break;
    case "release":Release();break;
    case "finish":
     if(batchActive||state.Phase!="Running")throw new InvalidOperationException("Finish & save requires an active individual trial");
     FinishTrial("manual", "Trial ended. Results saved.");
     break;
    case "fire-missile":FireTrialMissile();break;
    case "retire-missile":RetireTrialMissile();break;
    case "pause":if(state.Phase!="Running")throw new Exception("Pause requires a running trial");Time.timeScale=0;state.Paused=true;break;
    case "resume":if(state.Phase!="Running"||!state.Paused)throw new Exception("Resume requires a paused running trial");Time.timeScale=state.SlowMotion?Mathf.Min(scenario.TimeScale,scenario.SlowScale):scenario.TimeScale;AudioListener.pause=savedAudioPause;state.Paused=false;break;
    case "camera":lastCameraMode=null;break;
    case "fire-camera-missile":FireTrialMissile(true);break;
    case "fire-camera-shell":FireCameraShell();break;
    case "record":StartRecording();break;
    case "stop-record":StopRecording();break;
    case "screenshot":pendingCapture=Path.Combine(TakePath(),"view-"+DateTime.Now.ToString("HHmmssfff")+".png");break;
    case "quit":if(IsPrivateProfile){ShutdownLab();Application.Quit();}else CloseIntegratedLab();break;
    default:throw new Exception("Unknown lab command");
   }
   SaveState();
  }
  static void Validate(Scenario s)
  {
   foreach(var f in typeof(Scenario).GetFields().Where(f=>f.FieldType==typeof(float))){float n=(float)f.GetValue(s);if(float.IsNaN(n)||float.IsInfinity(n))throw new Exception("Scenario contains a non-finite number");}
   if(s.Altitude<2||s.Altitude>2500||s.SpeedKmh<0||s.SpeedKmh>2500||s.Fuel<0||s.Fuel>1||s.TimeScale<.05||s.TimeScale>2||(!s.ManualFinish&&!(s.Duration>=1&&s.Duration<=180))||s.ArenaSize<400||s.ArenaSize>3000)throw new Exception("Scenario outside supported bounds");
   if(s.RecordWidth<640||s.RecordWidth>3840||s.RecordHeight<360||s.RecordHeight>2160||s.RecordWidth%2!=0||s.RecordHeight%2!=0||s.RecordFps<10||s.RecordFps>60)throw new Exception("Invalid recording dimensions/fps");
   if(s.SlowScale<.05f||s.SlowScale>1||s.SlowLead<0||s.SlowLead>5||s.SlowHold<0||s.SlowHold>5||s.LiveryIndex< -1)throw new Exception("Invalid slow motion or paint setting");
   if(s.MissileEnabled&&(string.IsNullOrWhiteSpace(s.MissileKey)||s.MissileDistance<100||s.MissileDistance>10000||!(s.MissileDelay>=0&&s.MissileDelay<float.PositiveInfinity)||(!s.ManualFinish&&s.MissileDelay>=s.Duration)||s.MissileBearing<0||s.MissileBearing>360||s.MissileElevation< -80||s.MissileElevation>80||s.MissileSpeedKmh<0||s.MissileSpeedKmh>2500))throw new Exception("Invalid missile trial settings");
   if(!new[]{"Flat","Wall","Ramp","Obstacles","NativeRunway","NativeTerrain","NativeWater"}.Contains(s.Environment)||!new[]{"Auto","Follow","Fixed","Orbit","Free","Cockpit"}.Contains(s.CameraMode)||!new[]{"None","Health","Colliders","Joints"}.Contains(s.DiagnosticMode))throw new Exception("Unsupported arena, camera or diagnostic mode");
   if(s.CameraSpeed<1||s.CameraSpeed>1000||s.CameraSensitivity<=0||s.CameraSensitivity>2)throw new Exception("Camera speed must be 1..1000 m/s and sensitivity greater than 0 and at most 2 degrees/pixel");
   if(s.WaypointEnabled&&(!(Mathf.Abs(s.WaypointX)<=10000)||!(Mathf.Abs(s.WaypointZ)<=10000)||!(s.WaypointAltitude>=100&&s.WaypointAltitude<=10000)))throw new Exception("Waypoint offsets must be within 10 km of the arena and altitude 100–10000 m");
  }
  IEnumerator Prepare(bool run)
  {
   if(scenario.MissileEnabled)MissileDefinitionFor(scenario);
   RequireActiveLab();FinishPerformance();WritePerformance();busy=true;state.Phase="Preparing";state.Message="Creating a fresh native vehicle";StopRecording();ResetTimeline();ResetCameraRig();ResetCameraWeapons();ResetMissileTrial();ProtectCamera();DetachNativeCamera();Time.timeScale=1;
   if(target||owned.Count>0)
   {
    var previous=owned.Where(p=>p).Select(p=>p.gameObject).Distinct().ToArray();if(target)Object.Destroy(target.gameObject);foreach(var go in previous)if(go)Object.Destroy(go);target=null;owned.Clear();
    yield return null;yield return new WaitForSecondsRealtime(.3f);
   }
   telemetry?.Dispose();telemetry=null;contacts?.Dispose();contacts=null;eventLog?.Dispose();eventLog=null;ResetPerformance();takeDir=null;TakePath();BuildArena();state.Contacts=0;state.DamagedParts=0;state.DetachedParts=0;state.MinHp=100;state.MaxImpulse=0;state.ImpactSpeed=0;state.Frames=0;state.LastError="";state.RecordingFile="";state.FirstFailure="";state.FirstDamage="";state.FirstFailureTime=-1;state.FirstContactTime=-1;state.DamageEvents=0;damageEvents.Clear();watches.Clear();if(!batchActive){state.BatchIndex=state.BatchCount=0;state.BatchFolder="";}
   var definition=Encyclopedia.Lookup.Values.OfType<UnitDefinition>().FirstOrDefault(d=>d.jsonKey==scenario.VehicleKey);if(!definition||!definition.unitPrefab){busy=false;throw new Exception("Vehicle is not in the native catalog: "+scenario.VehicleKey);}
   var prototypeAircraft=definition.unitPrefab.GetComponent<Aircraft>();
   if(scenario.WaypointEnabled&&!prototypeAircraft)throw new InvalidOperationException("Waypoint trials require a fixed-wing aircraft");
   AimLaunch();var spawner=Object.FindObjectOfType<Spawner>();var global=reference.transform.GlobalPosition()+anchorOffset+new Vector3(scenario.X,scenario.Altitude+400+scenario.SpeedKmh/3.6f,scenario.Z);var rotation=Quaternion.Euler(scenario.Pitch,scenario.Yaw,scenario.Roll);var velocity=Velocity();
   if(definition.unitPrefab.GetComponent<Aircraft>())
   {
    var prototype=prototypeAircraft;var load=new NuclearOption.SavedMission.Loadout();int station=0;foreach(var set in prototype.weaponManager.hardpointSets){var selected=scenario.Weapons!=null&&station<scenario.Weapons.Length?scenario.Weapons[station]:null;var weapon=selected==null?(scenario.Equip?set.weaponOptions.FirstOrDefault(w=>w):null):set.weaponOptions.FirstOrDefault(w=>w&&w.jsonKey==selected);if(!string.IsNullOrEmpty(selected)&&!weapon)throw new Exception("Weapon not available at station "+station+": "+selected);load.weapons.Add(weapon);station++;}
    if(scenario.LiveryIndex>=0&&((AircraftDefinition)definition).aircraftParameters.liveries.Count<=scenario.LiveryIndex)throw new Exception("Paint index outside the native catalog");
    var paint=scenario.LiveryIndex<0?default(LiveryKey):new LiveryKey(scenario.LiveryIndex);Aircraft a;spawningAircraft=true;try{a=spawner.SpawnAircraft(player,definition.unitPrefab,load,1,paint,global,rotation,velocity,null,reference.CurrentHQ,"CrashLab",1,scenario.Fuel);}finally{spawningAircraft=false;}target=a;if(a){if(player.Aircraft!=a)player.SetAircraft(a);a.SetGear(scenario.GearDown?LandingGear.GearState.LockedExtended:LandingGear.GearState.LockedRetracted);if(a.Ignition!=scenario.EngineOn)a.CmdToggleIgnition();}
   }
   else if(definition.unitPrefab.GetComponent<GroundVehicle>())target=spawner.SpawnVehicle(definition.unitPrefab,global,rotation,velocity,reference.CurrentHQ,"CrashLab",1,true,player);
   else if(definition.unitPrefab.GetComponent<Ship>())target=spawner.SpawnShip(definition.unitPrefab,global,rotation,reference.CurrentHQ,"CrashLab",1,true);
   if(!target){busy=false;throw new Exception("Native vehicle spawn returned null");}
   ProtectCamera();DisableNativeHUDUpdates();yield return new WaitForSecondsRealtime(.6f);owned=target.partLookup.Where(p=>p).Distinct().ToList();if(owned.Count==0||!owned.Any(p=>p.rb)){busy=false;throw new Exception("Native physical parts not ready");}
   DisableNativeHUDUpdates();
   Time.timeScale=0;Place(rotation,arena.transform.position+new Vector3(scenario.X,scenario.Altitude,scenario.Z),velocity);
   InitializeTrialNavigation();
   SetGroundLaunchAnchor();
   foreach(var p in owned){var witness=p.gameObject.AddComponent<ContactWitness>();witness.Lab=this;witness.Part=p;}StartObservation();
   Atomic(Path.Combine(takeDir,"scenario.json"),scenario);Atomic(Path.Combine(takeDir,"camera-settings.json"),new{manualFollowOrbit=manualFollowOrbit.Value,scope="Camera controls at trial preparation. Manual offsets do not modify the scenario preset or vehicle physics."});Atomic(Path.Combine(takeDir,"initial-state.json"),new{scenario.VehicleKey,position=target.transform.position.ToString(),rotation=target.transform.eulerAngles.ToString(),velocity=velocity.ToString(),parts=owned.Count,bodies=owned.Count(p=>p.rb),mass=owned.Where(p=>p.rb).Sum(p=>p.rb.mass),nativePhysics=true});
   telemetry=new StreamWriter(Path.Combine(takeDir,"telemetry.csv"));telemetry.WriteLine("time_s,speed_mps,height_m,min_hp,parts,damaged,detached,contacts,max_impulse_ns,aircraft_g,peak_abs_g,waypoint_distance_m");contacts=new StreamWriter(Path.Combine(takeDir,"contacts.csv"));contacts.WriteLine("time_s,part,other,relative_speed_mps,impulse_ns,x,y,z");
   state.Vehicle=scenario.VehicleKey;state.Phase="Armed";state.Message="Vehicle ready at the requested pose. Release to run native physics.";state.Paused=true;state.Elapsed=0;busy=false;Sample();SaveState();Logger.LogInfo("CRASH_LAB_ARMED "+scenario.VehicleKey+" parts="+owned.Count);
   if(run)Release();
  }
  Vector3 Velocity()=>Quaternion.Euler(scenario.Descent,scenario.Yaw,0)*Vector3.forward*(scenario.SpeedKmh/3.6f);
  void Place(Quaternion rotation,Vector3 position,Vector3 velocity)
  {
   var bodies=owned.Where(p=>p&&p.rb).Select(p=>p.rb).Distinct().OrderBy(b=>b.GetComponentsInParent<Transform>(true).Length).ToArray();var primary=target.GetComponent<Rigidbody>()??bodies[0];var oldPosition=primary.position;var delta=rotation*Quaternion.Inverse(primary.rotation);
   var saved=bodies.Select(b=>new{Body=b,Position=position+delta*(b.position-oldPosition),Rotation=delta*b.rotation,Mode=b.interpolation}).ToArray();foreach(var p in saved)p.Body.interpolation=RigidbodyInterpolation.None;
   foreach(var p in saved){p.Body.transform.SetPositionAndRotation(p.Position,p.Rotation);p.Body.position=p.Position;p.Body.rotation=p.Rotation;p.Body.velocity=velocity;p.Body.angularVelocity=Vector3.zero;}
   Physics.SyncTransforms();foreach(var p in saved)p.Body.interpolation=p.Mode;
  }
  void Release(){RequireActiveLab();if(!target||busy||state.Phase!="Armed")throw new Exception("Release requires a prepared, armed trial");began=Time.time;state.Phase="Running";state.Paused=false;state.LastError="";state.Message="Native impact trial running";Time.timeScale=scenario.TimeScale;AddTimeline("start",scenario.ManualFinish?"Free run started":"Timed trial started");if(scenario.Record)StartRecording();BeginPerformance();}
  void FinishTrial(string reason,string message)
  {
   if(state.Phase!="Running")return;
   SampleObservedParts();
   FinishPerformance();
   state.Elapsed=Time.time-began;
   AddTimeline("finish",message);
   Time.timeScale=0;
   state.Phase="Complete";state.Paused=true;state.SlowMotion=false;
   state.Message=message;state.FinishReason=reason;
   StopRecording(false);
   WriteSummary();
   SaveState();
  }
  string TakePath(){if(takeDir==null){string takes=IsPrivateProfile?Environment.GetEnvironmentVariable("NO_CRASH_TAKES"):null;takes=takes??Path.Combine(outputRoot,"Takes");Directory.CreateDirectory(takes);takeDir=Path.Combine(takes,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+(++takeIndex).ToString("D3")+"-"+Guid.NewGuid().ToString("N").Substring(0,6));Directory.CreateDirectory(takeDir);state.Take=takeDir;}return takeDir;}
  void BuildArena()
  {
   if(arena)Object.Destroy(arena);foreach(var asset in stageObjects)if(asset)Object.Destroy(asset);stageObjects.Clear();arena=new GameObject("CrashLab arena");arena.transform.position=reference.transform.position+anchorOffset;lastReference=reference.transform.position;
   predictionLine=impactMark=aimMark=null;
   if(scenario.Environment.StartsWith("Native",StringComparison.Ordinal)){var point=NativeSurface();anchorOffset=point-reference.transform.position;arena.transform.position=point;return;}
   state.Surface="Custom static collider arena";anchorOffset=new Vector3(1500,500,1000);arena.transform.position=reference.transform.position+anchorOffset;
   int layer=Object.FindObjectsOfType<TerrainCollider>().FirstOrDefault()?.gameObject.layer??0;
   AddBlock("CrashLab floor",new Vector3(0,-1,0),new Vector3(scenario.ArenaSize,2,scenario.ArenaSize),new Color(.24f,.27f,.3f),layer);
   for(int i=-5;i<=5;i++){AddMark(new Vector3(i*50,.015f,0),new Vector3(.12f,.02f,600),new Color(.55f,.6f,.62f));AddMark(new Vector3(0,.015f,i*50),new Vector3(600,.02f,.12f),new Color(.55f,.6f,.62f));}
   AddMark(new Vector3(0,.03f,0),new Vector3(60,.02f,.5f),new Color(1,.65f,.12f));AddMark(new Vector3(0,.03f,0),new Vector3(.5f,.02f,60),new Color(1,.65f,.12f));
   if(scenario.Environment=="Wall")AddBlock("CrashLab wall",new Vector3(0,20,0),new Vector3(180,40,4),new Color(.42f,.44f,.46f),layer);
   if(scenario.Environment=="Obstacles")for(int i=0;i<6;i++)AddBlock("CrashLab obstacle",new Vector3((i%3-1)*55,8,(i/3)*70),new Vector3(18,16,18),new Color(.4f,.42f,.43f),layer);
   if(scenario.Environment=="Ramp"){var block=AddBlock("CrashLab ramp",new Vector3(0,28,20),new Vector3(140,3,260),new Color(.4f,.42f,.43f),layer);block.transform.localRotation=Quaternion.Euler(-12,0,0);}
  }
  GameObject AddBlock(string name,Vector3 p,Vector3 scale,Color color,int layer){var go=GameObject.CreatePrimitive(PrimitiveType.Cube);go.name=name;go.layer=layer;go.transform.SetParent(arena.transform,false);go.transform.localPosition=p;go.transform.localScale=scale;var material=new Material(Shader.Find("Universal Render Pipeline/Lit")??Shader.Find("Standard"));material.color=color;go.GetComponent<Renderer>().sharedMaterial=material;stageObjects.Add(material);return go;}
  void AddMark(Vector3 p,Vector3 size,Color c){var go=AddBlock("CrashLab grid",p,size,c,0);Object.Destroy(go.GetComponent<Collider>());}
  void Sample()
  {
   if(target){var body=target.GetComponent<Rigidbody>()??owned.Where(p=>p&&p.rb).Select(p=>p.rb).FirstOrDefault();state.Speed=body?body.velocity.magnitude:0;state.Altitude=target.transform.position.y-arena.transform.position.y;var parts=owned.Where(p=>p).ToArray();state.Parts=parts.Length;state.MinHp=parts.Length>0?parts.Min(p=>p.hitPoints):0;state.DamagedParts=parts.Count(p=>p.hitPoints<99.9f);state.DetachedParts=parts.Count(p=>(Get(p,"detachedFromUnit")as bool?)==true);}
   if(owned.Count>0){state.DamagedParts=Mathf.Max(state.DamagedParts,owned.Count(p=>!p||p.hitPoints<99.9f));state.DetachedParts=Mathf.Max(state.DetachedParts,owned.Count(p=>!p||(Get(p,"detachedFromUnit")as bool?)==true));}
   state.Paused=Time.timeScale==0;if(state.Phase=="Running")state.Elapsed=Time.time-began;
   if(telemetry!=null&&state.Phase=="Running"&&Time.realtimeSinceStartup>=nextSample){nextSample=Time.realtimeSinceStartup+.1f;telemetry.WriteLine(FormattableString.Invariant($"{state.Elapsed},{state.Speed},{state.Altitude},{state.MinHp},{state.Parts},{state.DamagedParts},{state.DetachedParts},{state.Contacts},{state.MaxImpulse},{state.CurrentG},{state.PeakG},{state.WaypointDistance}"));telemetry.Flush();}
  }
  internal void Contact(UnitPart part,Collision c){if(state.Phase!="Running")return;if(state.FirstContactTime<0){state.FirstContactTime=Time.time-began;Event(part,"first-contact","native OnCollisionEnter: "+c.collider.name);}lastContact=Time.time-began;state.Contacts++;state.MaxImpulse=Mathf.Max(state.MaxImpulse,c.impulse.magnitude);state.ImpactSpeed=Mathf.Max(state.ImpactSpeed,c.relativeVelocity.magnitude);var p=c.contactCount>0?c.GetContact(0).point:part.transform.position;contacts?.WriteLine(FormattableString.Invariant($"{Time.time-began},{part.name.Replace(',','_')},{c.collider.name.Replace(',','_')},{c.relativeVelocity.magnitude},{c.impulse.magnitude},{p.x},{p.y},{p.z}"));}
  void SaveState(){try{Atomic(Path.Combine(root,"state.json"),state);}catch(IOException){}}
  void Fail(Exception e,bool fatal=true){state.LastError=(e.InnerException??e).Message;if(fatal)Logger.LogError(e);else Logger.LogWarning(state.LastError);state.Message=state.LastError;if(fatal){state.Phase="Error";busy=false;}SaveState();}
  void StartRecording()
  {
   if(state.Recording)return;if(!target||state.Phase!="Running"||state.Paused)throw new Exception("Recording requires an active running trial");
   string ffmpeg=IsPrivateProfile?Environment.GetEnvironmentVariable("NO_CRASH_FFMPEG"):null;ffmpeg=string.IsNullOrWhiteSpace(ffmpeg)?encoderSetting.Value:ffmpeg;
   if(!File.Exists(ffmpeg))throw new Exception("Set the optional FFmpeg executable in the lab settings to record video. Screenshots and tests work without it.");
   string file=Path.Combine(TakePath(),"take-"+DateTime.Now.ToString("HHmmssfff")+".mp4");
   captureTarget=captureSession.CreateTarget(scenario.RecordWidth,scenario.RecordHeight);
   try{encoder=new VideoEncoder(ffmpeg,file,scenario.RecordWidth,scenario.RecordHeight,scenario.RecordFps);}catch{captureTarget.Release();Object.Destroy(captureTarget);captureTarget=null;throw;}
   Time.captureFramerate=scenario.RecordFps;state.Recording=true;state.RecordingFile=file;state.Frames=0;
  }
  void Capture(string path,bool video)
  {
   if(capturing)return;capturing=true;RenderTexture rt=null;
   try
   {
    double captureStart=WallNow();rt=video?captureTarget:captureSession.CreateTarget(scenario.RecordWidth,scenario.RecordHeight);var image=captureSession.Readback(rt);double rendered=WallNow();
    if(video){
     var bytes=encoder.Rent();image.GetRawTextureData<byte>().CopyTo(bytes);double copied=WallNow();encoder.Enqueue(bytes);double queued=WallNow();state.Frames++;
     if(IsPrivateProfile&&Environment.GetEnvironmentVariable("NO_CRASH_PROFILE_CAPTURE")=="1")RecordCaptureStep(captureStart,rendered,rendered,rendered,copied,queued,bytes,true);
    }
    else {File.WriteAllBytes(path,image.EncodeToPNG());Atomic(path+".capture.json",captureSession.Metadata(rt));}
   }
   catch(Exception e){StopRecording();Fail(e,false);}
   finally{if(!video&&rt){rt.Release();Object.Destroy(rt);}capturing=false;}
  }
  void StopRecording(bool saveSummary=true)
  {
   if(!state.Recording&&encoder==null)return;state.Recording=false;Time.captureFramerate=0;
   if(encoder!=null){try{encoder.Complete();if(encoder.Error!=null)state.LastError=encoder.Error;if(captureTarget)Atomic(state.RecordingFile+".capture.json",new{capture=captureSession.Metadata(captureTarget),queuedFrames=state.Frames,writtenFrames=encoder.WrittenFrames,error=encoder.Error,encoderThread="bounded worker; no Unity-thread pipe writes",captureFps=scenario.RecordFps,realTimePerformance=false});}catch(Exception e){state.LastError=e.Message;}finally{encoder.Dispose();encoder=null;}}
   if(captureTarget){captureTarget.Release();Object.Destroy(captureTarget);}captureTarget=null;if(saveSummary){WriteSummary();SaveState();}
  }
  void WriteSummary(){if(takeDir!=null){Sample();WriteTimeline();WriteMissileReport();WritePerformance();eventLog?.Flush();Atomic(Path.Combine(takeDir,"events.json"),damageEvents);Atomic(Path.Combine(takeDir,"result.json"),state);}}
  void OnGUI(){DrawInGamePanel();if(ready&&labActive)DiagnosticGUI();}
  void OnApplicationQuit(){ShutdownLab();}
  IEnumerator AutoTest()
  {
   var catalog=JsonConvert.DeserializeObject<CatalogEntry[]>(File.ReadAllText(Path.Combine(root,"catalog.json")));var results=new List<object>();bool allPassed=true;
   foreach(string key in (Environment.GetEnvironmentVariable("NO_CRASH_AUTOTEST_VEHICLE")??"SmallFighter1").Split(',')){
   if(!catalog.Any(x=>x.Key==key))throw new Exception("Requested test vehicle missing: "+key);
   scenario=new Scenario{VehicleKey=key,Z=-30,Altitude=75,SpeedKmh=240,Pitch=45,Descent=60,Duration=7,Record=Environment.GetEnvironmentVariable("NO_CRASH_TEST_NO_VIDEO")!="1",RecordWidth=2560,RecordHeight=1440,RecordFps=30,CameraMode="Fixed",CameraX=160,CameraY=100,CameraZ=180};
   string preset=Environment.GetEnvironmentVariable("NO_CRASH_SCENARIO_FILE");if(!string.IsNullOrEmpty(preset)){scenario=JsonConvert.DeserializeObject<Scenario>(File.ReadAllText(preset));scenario.VehicleKey=key;}Validate(scenario);
   var run=Prepare(false);while(run.MoveNext())yield return run.Current;pendingCapture=Path.Combine(takeDir,"before.png");yield return new WaitForSecondsRealtime(.3f);Release();
   while(state.Phase=="Running")yield return new WaitForSecondsRealtime(.2f);pendingCapture=Path.Combine(takeDir,"after.png");yield return new WaitForSecondsRealtime(.4f);
   bool passed=(scenario.MissileEnabled?state.MissilesLaunched==1&&state.DamageEvents>0:state.Contacts>0&&state.DamagedParts>0)&&(!scenario.Record||(state.Frames>=100&&File.Exists(state.RecordingFile)));allPassed&=passed;results.Add(new{passed,state=JsonConvert.DeserializeObject<State>(JsonConvert.SerializeObject(state))});
   Atomic(Path.Combine(root,"smoke-result.json"),new{passed=allPassed,results,scope=scenario.Record?"native-physics-and-video":"native-physics-only",physicalOverride=false,damageOverride=false});
   }
   Logger.LogInfo(allPassed?"CRASH_LAB_NATIVE_SMOKE_PASS":"CRASH_LAB_NATIVE_SMOKE_FAIL");Application.Quit(allPassed?0:1);
  }
  [HarmonyPatch]class NeutralInputs
  {
   static MethodBase TargetMethod()=>AccessTools.Method(Find("PilotPlayerState"),"PlayerAxisControls");
   static void Postfix(object __instance){
    var lab=Instance;if(!lab||!lab.target)return;
    var pilot=Get(__instance,"pilot")as Pilot;if(!pilot||pilot.aircraft!=lab.target)return;
    var inputs=Get(__instance,"controlInputs")as ControlInputs;if(inputs==null)return;
    inputs.pitch=inputs.roll=inputs.yaw=inputs.brake=0;
    inputs.throttle=lab.scenario.Throttle;
    lab.ApplyWaypoint(pilot.aircraft,inputs);
   }
  }
 }
 public sealed class ContactWitness:MonoBehaviour {internal NativeLab Lab;internal UnitPart Part;void OnCollisionEnter(Collision c){if(Lab)Lab.Contact(Part,c);}}
}
