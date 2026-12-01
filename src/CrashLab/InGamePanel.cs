using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using UnityEngine;

namespace NuclearCrashLab {
 public sealed partial class NativeLab {
  Scenario draft;Rect panelRect=new Rect(16,56,438,650);Vector2 panelScroll;int panelTab;
  CatalogEntry[] panelCatalog=new CatalogEntry[0];EquipmentOption[] panelMissiles=new EquipmentOption[0];VehicleOptions[] panelEquipment=new VehicleOptions[0];
  readonly Dictionary<string,string> numberText=new Dictionary<string,string>();readonly HashSet<string> invalidNumbers=new HashSet<string>();
  string vehicleFilter="",uiMessage="";
  static readonly string[] surfaceOptions={"Flat","Wall","Ramp","Obstacles","NativeRunway","NativeTerrain","NativeWater"};
  static readonly string[] cameraOptions={"Auto","Follow","Fixed","Orbit","Free","Cockpit"};
  static readonly string[] diagnosticsOptions={"None","Health","Colliders","Joints"};
  bool textEntryFocused,clearTextFocusRequested;
  bool PointerOverPanel(){var p=LabMouse!=null?LabMouse.position.ReadValue():new Vector2(Input.mousePosition.x,Input.mousePosition.y);return panelVisible&&panelRect.Contains(new Vector2(p.x,Screen.height-p.y));}
  string TextEntry(string name,string value,params GUILayoutOption[] options){GUI.SetNextControlName("CrashLabText:"+name);return GUILayout.TextField(value,options);}
  void RefreshPanelCatalog(){
   panelCatalog=JsonConvert.DeserializeObject<CatalogEntry[]>(File.ReadAllText(Path.Combine(root,"catalog.json")));
   panelMissiles=JsonConvert.DeserializeObject<EquipmentOption[]>(File.ReadAllText(Path.Combine(root,"missiles.json")));
   panelEquipment=JsonConvert.DeserializeObject<VehicleOptions[]>(File.ReadAllText(Path.Combine(root,"equipment.json")));
   if(!panelCatalog.Any(e=>e.Key==draft.VehicleKey))draft.VehicleKey=panelCatalog.First().Key;
   if(!panelMissiles.Any(e=>e.Key==draft.MissileKey))draft.MissileKey=panelMissiles.FirstOrDefault(e=>e.Key=="AAM2")?.Key??panelMissiles.FirstOrDefault()?.Key??"";
  }
  void UIAction(Action action){try{action();uiMessage="";}catch(Exception e){uiMessage=e.Message;}}
  void SubmitUI(string action){UIAction(()=>{bool usesDraft=action=="prepare"||action=="run"||action=="camera";if(usesDraft&&invalidNumbers.Count>0)throw new Exception("Finish entering valid numbers before applying the scenario");Handle(new Command{Id=Guid.NewGuid().ToString(),Action=action,Scenario=usesDraft?draft.Copy():null});});}
  void FloatInput(string field,string label){
   var info=typeof(Scenario).GetField(field);if(!numberText.TryGetValue(field,out var text))numberText[field]=text=((float)info.GetValue(draft)).ToString("G6",CultureInfo.InvariantCulture);
   GUILayout.BeginHorizontal();GUILayout.Label(label,GUILayout.ExpandWidth(true));string edited=TextEntry(field,text,GUILayout.Width(96));GUILayout.EndHorizontal();
   if(edited!=text){numberText[field]=edited;if(float.TryParse(edited,NumberStyles.Float,CultureInfo.InvariantCulture,out var value)&&!float.IsNaN(value)&&!float.IsInfinity(value)){info.SetValue(draft,value);invalidNumbers.Remove(field);}else invalidNumbers.Add(field);}
  }
  void IntInput(string field,string label){var info=typeof(Scenario).GetField(field);if(!numberText.TryGetValue(field,out var text))numberText[field]=text=((int)info.GetValue(draft)).ToString();GUILayout.BeginHorizontal();GUILayout.Label(label);string edited=TextEntry(field,text,GUILayout.Width(96));GUILayout.EndHorizontal();if(edited!=text){numberText[field]=edited;if(int.TryParse(edited,out var value)){info.SetValue(draft,value);invalidNumbers.Remove(field);}else invalidNumbers.Add(field);}}
  string Cycle(string caption,string current,string[] options){
   GUILayout.Label(caption);GUILayout.BeginHorizontal();int index=Math.Max(0,Array.IndexOf(options,current));if(GUILayout.Button("<",GUILayout.Width(32)))index=(index+options.Length-1)%options.Length;GUILayout.Label(options[index],GUI.skin.box,GUILayout.ExpandWidth(true));if(GUILayout.Button(">",GUILayout.Width(32)))index=(index+1)%options.Length;GUILayout.EndHorizontal();return options[index];
  }
  int CycleItem(string caption,int current,string[] names){
   if(names.Length==0){GUILayout.Label(caption+": none");return 0;}GUILayout.Label(caption);GUILayout.BeginHorizontal();current=Mathf.Clamp(current,0,names.Length-1);if(GUILayout.Button("<",GUILayout.Width(32)))current=(current+names.Length-1)%names.Length;GUILayout.Label(names[current],GUI.skin.box,GUILayout.ExpandWidth(true));if(GUILayout.Button(">",GUILayout.Width(32)))current=(current+1)%names.Length;GUILayout.EndHorizontal();return current;
  }
  void DrawInGamePanel(){
   if(GameManager.gameState==GameState.Multiplayer||labMenuOpen)return;
   if(labActive&&ready&&scenario.CameraMode=="Free")GUI.Label(new Rect(Screen.width*.5f-5,Screen.height*.5f-10,20,20),"+");
   if(labActive&&!panelVisible&&GUI.Button(new Rect(16,18,210,32),"Show Crash Lab controls"))panelVisible=true;
   if(!panelVisible)return;
   panelRect.width=Math.Min(438,Screen.width-24);panelRect.height=Math.Max(260,Math.Min(690,Screen.height-72));panelRect.x=Mathf.Clamp(panelRect.x,0,Math.Max(0,Screen.width-panelRect.width));panelRect.y=Mathf.Clamp(panelRect.y,0,Math.Max(0,Screen.height-panelRect.height));
   panelRect=GUI.Window(284030,panelRect,DrawPanelWindow,"NUCLEAR CRASH LAB  0.6.1");
  }
  void DrawPanelWindow(int id){
   if(clearTextFocusRequested){GUI.FocusControl(null);GUIUtility.keyboardControl=0;clearTextFocusRequested=false;textEntryFocused=false;}
   var oldColor=GUI.color;GUI.color=new Color(.10f,.12f,.14f,.98f);GUI.DrawTexture(new Rect(1,22,panelRect.width-2,panelRect.height-23),Texture2D.whiteTexture);GUI.color=oldColor;
   GUILayout.Label(labActive?state.Phase+"  |  "+state.Vehicle:"Offline native damage testing");
   if(!labActive){
    DrawContentModes();
    if(GameManager.gameState!=GameState.Menu)GUILayout.Label("Return to the main menu to start the laboratory.");
    GUILayout.Space(12);GUILayout.Label("Results: "+outputRoot);
   }else if(!ready){GUILayout.Label(state.Message);if(GUILayout.Button("Close laboratory"))UIAction(CloseIntegratedLab);}
   else{
    if(panelCatalog.Length==0)UIAction(RefreshPanelCatalog);
    panelTab=GUILayout.Toolbar(panelTab,new[]{"Scenario","Missile","Loadout","Camera","Files","Timeline"});
    panelScroll=GUILayout.BeginScrollView(panelScroll,GUILayout.ExpandHeight(true));
    if(panelTab==0){
     GUILayout.Label("Find vehicle");vehicleFilter=TextEntry("vehicleFilter",vehicleFilter);
     var visible=panelCatalog.Where(e=>string.IsNullOrWhiteSpace(vehicleFilter)||(e.Name+" "+e.Key).IndexOf(vehicleFilter,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
     if(visible.Length>0){int previous=Array.FindIndex(visible,e=>e.Key==draft.VehicleKey);int selected=CycleItem("Vehicle ("+visible.Length+")",previous,visible.Select(e=>e.Name).ToArray());if(previous!=selected||previous<0){draft.VehicleKey=visible[selected].Key;draft.Weapons=null;draft.LiveryIndex=-1;}}
     else GUILayout.Label("No matching loaded vehicles.");
     draft.Environment=Cycle("Impact surface",draft.Environment,surfaceOptions);
     FloatInput("Altitude","Height above surface (m)");FloatInput("SpeedKmh","Initial speed (km/h)");FloatInput("Pitch","Nose pitch (+ down, degrees)");FloatInput("Descent","Velocity descent angle (degrees)");FloatInput("Yaw","Heading (degrees)");FloatInput("Roll","Roll (degrees)");FloatInput("X","Lateral offset X (m)");FloatInput("Z","Forward offset Z (m)");
     draft.ManualFinish=GUILayout.Toggle(draft.ManualFinish,"Free run · finish manually");
     if(draft.ManualFinish)invalidNumbers.Remove("Duration");
     else FloatInput("Duration","Trial duration (s)");
     FloatInput("Fuel","Fuel fraction (0 to 1)");FloatInput("Throttle","Throttle (0 to 1)");FloatInput("TimeScale","Simulation time scale");
     draft.GearDown=GUILayout.Toggle(draft.GearDown,"Landing gear down");draft.EngineOn=GUILayout.Toggle(draft.EngineOn,"Engines on");draft.AutoSlow=GUILayout.Toggle(draft.AutoSlow,"Automatic impact slow motion");
     DrawWaypointMap();
    }else if(panelTab==1){
     draft.MissileEnabled=GUILayout.Toggle(draft.MissileEnabled,"Enable native missile trial");draft.MissileAutomatic=GUILayout.Toggle(draft.MissileAutomatic,"Launch the first missile automatically after delay");
     draft.MissileFromGround=GUILayout.Toggle(draft.MissileFromGround,"Launch from ground at prepared bearing and distance");
     if(panelMissiles.Length>0){int selected=CycleItem("Missile",Array.FindIndex(panelMissiles,e=>e.Key==draft.MissileKey),panelMissiles.Select(e=>e.Name).ToArray());draft.MissileKey=panelMissiles[selected].Key;}
     FloatInput("MissileDelay","Launch delay (s)");FloatInput("MissileDistance","Launch distance (m)");FloatInput("MissileBearing","Bearing from initial heading (degrees)");FloatInput("MissileElevation","Elevation (degrees)");FloatInput("MissileSpeedKmh","Initial missile speed (km/h)");draft.MissilePrelaunchCue=GUILayout.Toggle(draft.MissilePrelaunchCue,"One-time native target designation");
     GUILayout.Label("Native seeker, fuze and damage. This controlled launch does not simulate a firing platform's sensors.");
     GUI.enabled=CanLaunchMissile&&scenario.MissileEnabled;if(GUILayout.Button("Fire missile now"))SubmitUI("fire-missile");GUI.enabled=true;
     GUI.enabled=state.Phase=="Running"&&trialMissile;if(GUILayout.Button("Retire active missile"))SubmitUI("retire-missile");GUI.enabled=true;
     GUILayout.Label("Launch setup applies on prepare. Fire again when the previous missile is gone, or retire it after a miss.");
    }else if(panelTab==2){
     var equipment=panelEquipment.FirstOrDefault(e=>e.Key==draft.VehicleKey);
     if(equipment==null)GUILayout.Label("No aircraft loadout controls for this vehicle.");
     else{
      int paint=CycleItem("Livery",Array.FindIndex(equipment.Liveries,e=>e.Key==draft.LiveryIndex.ToString()),equipment.Liveries.Select(e=>e.Name).ToArray());draft.LiveryIndex=int.Parse(equipment.Liveries[paint].Key);
      if(draft.Weapons==null||draft.Weapons.Length!=equipment.Stations.Length)draft.Weapons=equipment.Stations.Select(s=>s.Options.First().Key).ToArray();
      for(int i=0;i<equipment.Stations.Length;i++){var station=equipment.Stations[i];int selected=CycleItem(station.Name,Array.FindIndex(station.Options,e=>e.Key==draft.Weapons[i]),station.Options.Select(e=>e.Name).ToArray());draft.Weapons[i]=station.Options[selected].Key;}
     }GUILayout.Label("Loadout and paint changes apply when preparing a fresh vehicle.");
    }else if(panelTab==3){
     draft.CameraMode=Cycle("Camera",draft.CameraMode,cameraOptions);draft.DiagnosticMode=Cycle("Overlay",draft.DiagnosticMode,diagnosticsOptions);
     FloatInput("CameraX","Camera offset X (m)");FloatInput("CameraY","Camera offset Y (m)");FloatInput("CameraZ","Camera offset Z (m)");draft.ShowPrediction=GUILayout.Toggle(draft.ShowPrediction,"Show approximate ballistic prediction");
     if(GUILayout.Button("Apply camera / overlay"))SubmitUI("camera");
     FloatInput("CameraSpeed","Manual camera speed (m/s)");FloatInput("CameraSensitivity","Mouse sensitivity (degrees/pixel)");
     scenario.CameraSpeed=Mathf.Clamp(draft.CameraSpeed,1,1000);scenario.CameraSensitivity=Mathf.Clamp(draft.CameraSensitivity,.001f,2);
     GUILayout.Label("Free view: WASD / QE moves, Shift boosts, hold RMB to look. "+cockpitKey.Value+" toggles cockpit/free view.");
     GUILayout.Label(manualFollowOrbit.Value?"Follow / Orbit manual controls ON: WASD / QE, Shift, RMB orbit, wheel zoom. New trials restore the preset.":"Follow / Orbit use preset movement. Optional manual controls are available in the Camera config / Configuration Manager.");
     if(panelMissiles.Length>0){int selected=CycleItem("Camera-fired missile ("+cameraMissileKey.Value+")",Array.FindIndex(panelMissiles,e=>e.Key==draft.MissileKey),panelMissiles.Select(e=>e.Name).ToArray());draft.MissileKey=panelMissiles[selected].Key;}
     GUI.enabled=CanLaunchMissile;if(GUILayout.Button("Launch missile from camera ("+cameraMissileKey.Value+")"))UIAction(()=>FireTrialMissile(true));GUI.enabled=true;
     if(shells.Length>0){int selected=CycleItem("Native ballistic gun / ammunition",Array.FindIndex(shells,e=>e.Key==draft.ShellKey),shells.Select(e=>e.Name).ToArray());draft.ShellKey=shells[selected].Key;}
     GUI.enabled=state.Phase=="Running"&&!state.Paused;if(GUILayout.Button("Fire one native shell ("+cameraShellKey.Value+")"))UIAction(FireCameraShell);GUI.enabled=true;
     IntInput("RecordWidth","Capture width");IntInput("RecordHeight","Capture height");IntInput("RecordFps","Video frames per second");
     if(GUILayout.Button("Save HDR-to-SDR screenshot"))SubmitUI("screenshot");
     GUI.enabled=state.Phase=="Running"&&!state.Paused&&!state.Recording;if(GUILayout.Button("Start optional video recording"))UIAction(()=>Handle(new Command{Id=Guid.NewGuid().ToString(),Action="record",Scenario=draft.Copy()}));GUI.enabled=true;
     if(state.Recording&&GUILayout.Button("Stop video recording"))SubmitUI("stop-record");
     GUILayout.Label("Camera firing requires a running trial and a position outside the vehicle. One active missile at a time. Cockpit is a seat view; MP4 requires FFmpeg.");
    }else if(panelTab==4){
     GUILayout.Label("Output folder: "+outputRoot);GUILayout.Label("Optional FFmpeg executable:");string value=TextEntry("ffmpeg",encoderSetting.Value);if(value!=encoderSetting.Value)encoderSetting.Value=value;
     GUILayout.Label("Preset name");presetName=TextEntry("presetName",presetName);
     GUILayout.Label("Presets folder: "+Path.Combine(outputRoot,"Presets"));
     if(GUILayout.Button("Save named preset"))UIAction(()=>{if(invalidNumbers.Count>0)throw new FormatException("Finish entering valid numbers before saving");SavePreset(presetName,draft);});
     if(GUILayout.Button("Load named preset"))UIAction(()=>LoadPreset(presetName));
     if(!string.IsNullOrEmpty(presetMessage))GUILayout.Label(presetMessage);
     GUI.enabled=!draft.ManualFinish&&!busy&&!batchActive;
     if(GUILayout.Button("Run preset twice (A/B repeatability)"))UIAction(()=>{if(invalidNumbers.Count>0)throw new FormatException("Finish entering valid numbers before running a batch");Handle(new Command{Id=Guid.NewGuid().ToString(),Action="batch",Trials=new[]{draft.Copy(),draft.Copy()}});});
     GUI.enabled=true;
     if(batchActive&&GUILayout.Button("Cancel batch"))SubmitUI("cancel-batch");
     GUILayout.Label("Each run saves its scenario, native damage timeline, contacts, missile tracking and wall-clock frame times. Repeating conditions does not guarantee identical physics results.");
    }else DrawTrialTimeline();
    GUILayout.EndScrollView();
    GUI.enabled=!busy&&!batchActive;GUILayout.BeginHorizontal();if(GUILayout.Button("Prepare / pause"))SubmitUI("prepare");if(GUILayout.Button("Run / repeat"))SubmitUI("run");GUILayout.EndHorizontal();GUI.enabled=true;
    GUILayout.BeginHorizontal();GUI.enabled=state.Phase=="Armed"&&!busy;if(GUILayout.Button("Release"))SubmitUI("release");GUI.enabled=state.Phase=="Running"&&!state.Paused;if(GUILayout.Button("Pause"))SubmitUI("pause");GUI.enabled=state.Phase=="Running"&&state.Paused;if(GUILayout.Button("Resume"))SubmitUI("resume");GUI.enabled=true;GUILayout.EndHorizontal();
    GUI.enabled=state.Phase=="Running"&&!batchActive;
    if(GUILayout.Button("Finish & save"))SubmitUI("finish");
    GUI.enabled=true;
    GUILayout.Label(string.Format(CultureInfo.InvariantCulture,"{0:F2} s | damaged {1} | detached {2} | {3:F1} real FPS",state.Elapsed,state.DamagedParts,state.DetachedParts,state.RealFps));
    if(scenario.WaypointEnabled)GUILayout.Label(FormattableString.Invariant($"Waypoint {(state.WaypointReached?"reached":state.WaypointDistance.ToString("F0")+" m")} | {state.CurrentG:F2} g | peak {state.PeakG:F2} g"));
    GUILayout.Label(state.Message);if(!string.IsNullOrEmpty(state.LastError))GUILayout.Label(state.LastError);
    if(GUILayout.Button("End laboratory and return to menu"))UIAction(CloseIntegratedLab);
   }
   if(!string.IsNullOrEmpty(uiMessage))GUILayout.Label(uiMessage);
   if(GUILayout.Button("Hide panel"))panelVisible=false;
   GUI.DragWindow(new Rect(0,0,panelRect.width,22));
   textEntryFocused=GUI.GetNameOfFocusedControl().StartsWith("CrashLabText:",StringComparison.Ordinal);
  }
 }
}
