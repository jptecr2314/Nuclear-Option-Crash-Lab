using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

namespace NuclearCrashLab {
 public sealed partial class NativeLab {
  const string LabMissionName="Nuclear Crash Lab";
  bool legacyBench,labActive,closing,spawningAircraft,panelVisible;
  string outputRoot;
  ConfigEntry<string> outputSetting,encoderSetting;
  ConfigEntry<KeyCode> panelKey;
  float savedScale;int savedLimit;bool savedBackground,savedCursor;CursorLockMode savedCursorLock;
  bool savedAudioPause,labMenuOpen,menuAudioPause;
  float menuTimeScale;
  CapturePipeline captureSession;
  readonly Dictionary<Behaviour,bool> hiddenBehaviours=new Dictionary<Behaviour,bool>();
  readonly Dictionary<Canvas,bool> hiddenCanvases=new Dictionary<Canvas,bool>();
  readonly Dictionary<Camera,bool> hiddenCameras=new Dictionary<Camera,bool>();
  readonly Dictionary<AudioListener,bool> hiddenListeners=new Dictionary<AudioListener,bool>();
  object savedParser;readonly Dictionary<FieldInfo,object> parserSettings=new Dictionary<FieldInfo,object>();
  bool IsPrivateProfile=>Application.productName=="NO_CrashLab01"||Application.productName=="NO_ProfileLab"||Application.productName=="NO_PerfLab01";
  void InitializeHost(){
   Instance=this;
   InitializeCameraControls();
   ReadContentSession();
   outputSetting=Config.Bind("Files","Output directory","","Optional output folder. Empty uses the game's persistent data folder. No game copy is required.");
   encoderSetting=Config.Bind("Video","FFmpeg executable","","Optional trusted local ffmpeg executable. PNG screenshots and tests work without it. No encoder is downloaded or bundled.");
   panelKey=Config.Bind("Controls","Panel key",KeyCode.None,"Optional panel shortcut. None uses only the menu and on-screen buttons. F8 is reserved and will be cleared. Disabled in multiplayer.");
   if(panelKey.Value==KeyCode.F8){panelKey.Value=KeyCode.None;Logger.LogInfo("Retired the old F8 binding. Use the Crash Lab menu button.");}
   legacyBench=IsPrivateProfile&&Environment.GetEnvironmentVariable("NO_CRASH_LAB")=="1";
   outputRoot=contentSession!=null?contentSession.Output:string.IsNullOrWhiteSpace(outputSetting.Value)?Path.Combine(Application.persistentDataPath,"NuclearCrashLab"):Path.GetFullPath(outputSetting.Value);
   string requested=IsPrivateProfile?Environment.GetEnvironmentVariable("NO_CRASH_ROOT"):null;
   if(contentSession==null&&IsPrivateProfile&&Path.IsPathRooted(requested??""))outputRoot=Path.GetDirectoryName(Path.GetFullPath(requested));
   root=contentSession!=null?contentSession.Session:Path.IsPathRooted(requested??"")?Path.GetFullPath(requested):Path.Combine(outputRoot,"Sessions",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,6));
   Directory.CreateDirectory(root);Directory.CreateDirectory(Path.Combine(root,"commands"));Directory.CreateDirectory(Path.Combine(root,"done"));
   state.Pid=System.Diagnostics.Process.GetCurrentProcess().Id;
   draft=new Scenario{VehicleKey="FastBomber1",RecordWidth=1280,RecordHeight=720};
  }
  void BeginSessionSettings(){
   savedScale=Time.timeScale;savedLimit=Application.targetFrameRate;savedBackground=Application.runInBackground;savedCursor=Cursor.visible;savedCursorLock=Cursor.lockState;
   savedAudioPause=AudioListener.pause;labMenuOpen=false;
   startupStages.Clear();lastLoadingPhase=null;
   state=new State{Pid=System.Diagnostics.Process.GetCurrentProcess().Id};takeDir=null;
   labActive=true;Application.runInBackground=true;panelVisible=true;state.Phase="Starting";state.Message="Loading the offline laboratory";SaveState();
  }
  void OpenIntegratedLab(){
   if(labActive||closing)throw new InvalidOperationException("A laboratory session is already active");
   if(GameManager.gameState!=GameState.Menu)throw new InvalidOperationException("Return to the main menu before starting Crash Lab");
   WriteMission();BeginSessionSettings();StartCoroutine(Safe(StartLab()));
  }
  void WriteMission(){
   string folder=Path.Combine(Application.persistentDataPath,"Missions",LabMissionName);string path=Path.Combine(folder,LabMissionName+".json");
   using(var stream=GetType().Assembly.GetManifestResourceStream("NuclearCrashLab.Mission.json")){
    if(stream==null)throw new InvalidOperationException("The packaged Crash Lab mission is missing");
    using(var reader=new StreamReader(stream)){string text=reader.ReadToEnd();
     if(File.Exists(path)&&!File.ReadAllText(path).Contains("NuclearCrashLab-owned mission"))throw new InvalidOperationException("A different mission already uses the Crash Lab name. Rename it before starting the laboratory.");
     Directory.CreateDirectory(folder);File.WriteAllText(path,text);
    }
   }
  }
  void RequireActiveLab(){if(!labActive||closing||GameManager.gameState!=GameState.SinglePlayer)throw new InvalidOperationException("Tests are only available inside the offline Crash Lab session");}
  void SaveParserSettings(object parser){if(savedParser!=null)return;savedParser=parser;foreach(var name in new[]{"missionName","port","SocketType","state"}){var field=parser.GetType().GetField(name,All);if(field!=null)parserSettings[field]=field.GetValue(parser);}}
  void UpdateHost(){
   UpdateContentProfile();
   EnsureMenuButton();
   if(GameManager.gameState==GameState.Multiplayer){panelVisible=false;if(labActive)ShutdownLab();return;}
   if(!labActive&&GameManager.gameState!=GameState.Menu){panelVisible=false;return;}
   if(panelKey.Value!=KeyCode.None&&panelKey.Value!=KeyCode.F8&&Input.GetKeyDown(panelKey.Value))panelVisible=!panelVisible;
   if(labActive&&ready&&GameManager.gameState!=GameState.SinglePlayer)ShutdownLab();
   if(panelVisible&&!cameraLooking&&!labMenuOpen){Cursor.visible=true;Cursor.lockState=CursorLockMode.None;}
  }
  void CreateLabCamera(){
   cameraController=Object.FindObjectOfType<CameraStateManager>();
   var source=cameraController?((CameraStateManager)cameraController).mainCamera:Camera.main;
   if(!source)throw new InvalidOperationException("Native scene camera is unavailable");
   camera=new GameObject("Crash Lab camera").AddComponent<Camera>();
   captureSession=new CapturePipeline(camera,source);camera.transform.SetPositionAndRotation(source.transform.position,source.transform.rotation);
   foreach(var c in Camera.allCameras)if(c!=camera&&c.cameraType==CameraType.Game){hiddenCameras[c]=c.enabled;c.enabled=false;}
   camera.enabled=true;camera.gameObject.AddComponent<AudioListener>();
   foreach(var listener in Object.FindObjectsOfType<AudioListener>())if(listener.gameObject!=camera.gameObject){hiddenListeners[listener]=listener.enabled;listener.enabled=false;}
  }
  void DetachNativeCamera(){var manager=Object.FindObjectOfType<CameraStateManager>();if(manager&&manager.followingUnit&&ReferenceEquals(manager.followingUnit,target))manager.SetFollowingUnit(null);}
  void CloseIntegratedLab(){
   if(!labActive)return;
   bool stop=GameManager.gameState==GameState.SinglePlayer;
   StopAllCoroutines();ShutdownLab();
   if(stop){var network=NuclearOption.Networking.NetworkManagerNuclearOption.i;if(network)network.Stop(false);}
   state.Phase="Idle";state.Message="Laboratory closed. Return to the main menu to start another session.";SaveState();
   if(contentSession!=null)ReturnFromContentProfile();
  }
  void ShutdownLab(){
   if(!labActive||closing)return;closing=true;
   try{
    if(state.Phase=="Running")Observe(()=>FinishTrial("closed","Laboratory closed. Results saved."));
    FinishPerformance();WritePerformance();StopRecording();state.Phase="Closing";ResetTimeline();ResetCameraRig();RemoveCameraTestInput();ResetCameraWeapons();DetachNativeCamera();ResetMissileTrial();
    telemetry?.Dispose();telemetry=null;contacts?.Dispose();contacts=null;eventLog?.Dispose();eventLog=null;
    if(target)Object.Destroy(target.gameObject);foreach(var part in owned)if(part)Object.Destroy(part.gameObject);owned.Clear();target=null;
    foreach(var item in hiddenBehaviours)if(item.Key)item.Key.enabled=item.Value;hiddenBehaviours.Clear();
    foreach(var item in hiddenCanvases)if(item.Key)item.Key.enabled=item.Value;hiddenCanvases.Clear();
    foreach(var item in hiddenCameras)if(item.Key)item.Key.enabled=item.Value;hiddenCameras.Clear();
    foreach(var item in hiddenListeners)if(item.Key)item.Key.enabled=item.Value;hiddenListeners.Clear();
    captureSession?.Dispose();captureSession=null;if(camera)Object.Destroy(camera.gameObject);camera=null;
    if(arena)Object.Destroy(arena);foreach(var item in stageObjects)if(item)Object.Destroy(item);stageObjects.Clear();arena=null;
    foreach(var id in new[]{"controls","missiles","missile-impact","missile-collision-scope","missile-collision-hit","missile-tracking","local-ui","hud-reports","target-camera","camera-origin","menu-pause","menu-resume","ejection-timeline"})new Harmony("jp.nuclearoption.crashlab."+id).UnpatchSelf();
    if(savedParser!=null)foreach(var pair in parserSettings)pair.Key.SetValue(savedParser,pair.Value);savedParser=null;parserSettings.Clear();
   }finally{Time.timeScale=savedScale;AudioListener.pause=savedAudioPause;labMenuOpen=false;Application.targetFrameRate=savedLimit;Application.runInBackground=savedBackground;Cursor.visible=savedCursor;Cursor.lockState=savedCursorLock;ready=false;busy=false;batchActive=false;batchCancel=false;labActive=false;closing=false;}
  }
  [HarmonyPatch(typeof(GameplayUI),"PauseGame")]
  class LabPauseMenu {
   static void Prefix(){
    var lab=Instance;
    if(!lab||!lab.labActive||!lab.ready||lab.labMenuOpen)return;
    lab.menuTimeScale=Time.timeScale;
    lab.menuAudioPause=AudioListener.pause;
    lab.labMenuOpen=true;
    lab.cameraLooking=false;
   }
  }
  [HarmonyPatch(typeof(GameplayUI),"ResumeGame")]
  class LabResumeMenu {
   static void Postfix(GameplayUI __instance){
    var lab=Instance;
    if(!lab||!lab.labActive||!lab.labMenuOpen)return;
    lab.labMenuOpen=false;
    Time.timeScale=lab.menuTimeScale;
    AudioListener.pause=lab.menuAudioPause;
    var canvas=Get(__instance,"gameplayCanvas") as Canvas;
    if(canvas)canvas.enabled=false;
    lab.SaveState();
   }
  }
  void OnDestroy(){ShutdownLab();if(menuButton)Object.Destroy(menuButton.gameObject);if(ReferenceEquals(Instance,this))Instance=null;}
  IEnumerator SavePanelFrame(){
   // UI-only evidence from the final, post-processed native backbuffer. Aircraft
   // material/texture approval uses the separate floating-point capture path.
   yield return new WaitForEndOfFrame();string file=Path.Combine(root,"panel-"+(labActive?panelTab.ToString():"menu")+".png");
   ScreenCapture.CaptureScreenshot(file);Atomic(file+".json",new{purpose="UI layout only",source="native final post-processed backbuffer",tab=panelTab,visible=panelVisible,gameState=GameManager.gameState.ToString(),width=Screen.width,height=Screen.height,labActive});
  }
  [HarmonyPatch(typeof(Aircraft),"SetupLocalPlayerAndUI")]
  class LabLocalAircraftUI {
   static bool Prefix(Aircraft __instance){
    var lab=Instance;if(!lab||!lab.labActive||(!lab.spawningAircraft&&!ReferenceEquals(lab.target,__instance)))return true;
    // Keep native player authority and controls. Do not create cockpit UI cameras
    // whose callbacks outlive their rendered screen during destructive testing.
    if(__instance.Player)__instance.Player.AttachToAircraft(__instance);
    var pilots=Get(__instance,"pilots")as Pilot[];if(pilots!=null&&pilots.Length>0&&pilots[0])pilots[0].SwitchState(pilots[0].playerState);
    return false;
   }
  }
  [HarmonyPatch]
  class LabAircraftReport {
   static MethodBase TargetMethod()=>AccessTools.Method(Find("AircraftActionsReport"),"ReportText");
   // This native cockpit-only notification schedules delayed writes to a HUD
   // that is deliberately absent in the lab. Keep all damage callbacks native.
   static bool Prefix()=>!Instance||!Instance.labActive;
  }
  [HarmonyPatch]
  class LabTargetCameraDetach {
   static MethodBase TargetMethod()=>AccessTools.Method(Find("TargetCam"),"TargetCam_OnDetach");
   static bool Prefix(object __instance,UnitPart __0){
    var lab=Instance;var aircraft=Get(__instance,"aircraft")as Aircraft;
    if(!lab||!lab.labActive||(!lab.owned.Contains(__0)&&!ReferenceEquals(aircraft,lab.target)))return true;
    // Preserve the native unsubscribe/destroy sequence even when a modded
    // cockpit's screen renderer has already gone away. A stale visual callback
    // must not interrupt UnitPart's remaining physical detachment subscribers.
    var handler=(Action<UnitPart>)Delegate.CreateDelegate(typeof(Action<UnitPart>),__instance,(MethodInfo)TargetMethod());
    var attached=Get(__instance,"attachedPart")as UnitPart;if(attached)attached.onParentDetached-=handler;
    if(aircraft&&aircraft.cockpit)aircraft.cockpit.onParentDetached-=handler;
    var screen=Get(__instance,"targetScreenRenderer")as Renderer;if(screen&&GameAssets.i)screen.material=GameAssets.i.BSOD;
    var component=__instance as Component;if(component)Object.Destroy(component);
    return false;
   }
  }
 }
}
