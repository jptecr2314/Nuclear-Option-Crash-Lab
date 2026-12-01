using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace NuclearCrashLab {
 public sealed partial class NativeLab {
  GlobalPosition freeGlobal;bool freeGlobalReady,cameraLooking;string lastCameraMode;
  float lookYaw,lookPitch;Aircraft cockpitAircraft;Camera savedCamera;float savedNearClip;
  int savedCameraMask;
  readonly Dictionary<Renderer,bool> cockpitVisibility=new Dictionary<Renderer,bool>();
  ConfigEntry<KeyCode> cameraMissileKey,cameraShellKey,cockpitKey;
  ConfigEntry<bool> manualFollowOrbit;
  Vector3 manualCameraOffset;bool manualCameraReady;
  Keyboard testKeyboard;Mouse testMouse;
  Keyboard LabKeyboard=>IsPrivateProfile&&testKeyboard!=null?testKeyboard:Keyboard.current;
  Mouse LabMouse=>IsPrivateProfile&&testMouse!=null?testMouse:Mouse.current;
  void InitializeCameraControls(){
   manualFollowOrbit=Config.Bind("Camera","Manual Follow and Orbit controls",false,"Opt in to WASD/QE, Shift, RMB orbit and mouse-wheel zoom in Follow/Orbit. Orbit stops automatic rotation while enabled. Changes are temporary: preparing/repeating a trial, applying a camera preset or disabling this setting restores the preset. Available in Configuration Manager; no dependency on it.");
   cameraMissileKey=Config.Bind("Controls","Camera missile key",KeyCode.K,"Launch the selected missile from the laboratory camera. One active missile at a time; disabled while entering text.");
   cameraShellKey=Config.Bind("Controls","Camera shell key",KeyCode.J,"Fire one native shell from the laboratory camera using the selected ammunition.");
   cockpitKey=Config.Bind("Controls","Cockpit view key",KeyCode.C,"Toggle cockpit/free laboratory view. Does not enable aircraft controls.");
  }
  bool CameraButton(KeyCode code){
   if(code==KeyCode.None||code==KeyCode.F8)return false;
   if(LabKeyboard!=null&&Enum.TryParse(code.ToString(),true,out Key key))return LabKeyboard[key].wasPressedThisFrame;
   return Input.GetKeyDown(code);
  }
  void SeedFreeCamera(){freeGlobal=camera.transform.GlobalPosition();freeGlobalReady=true;lookYaw=camera.transform.eulerAngles.y;lookPitch=Mathf.DeltaAngle(0,camera.transform.eulerAngles.x);}
  void LeaveCockpit(){
   foreach(var pair in cockpitVisibility){
    if(pair.Key)pair.Key.enabled=pair.Value;
   }
   cockpitVisibility.Clear();
   if(cockpitAircraft){
    foreach(var engine in cockpitAircraft.engines)engine?.SetInteriorSounds(false);
   }
   cockpitAircraft=null;
   if(savedCamera){
    savedCamera.nearClipPlane=savedNearClip;
    savedCamera.cullingMask=savedCameraMask;
    savedCamera=null;
   }
  }
  void EnterCockpit(Aircraft aircraft){
   cockpitAircraft=aircraft;
   savedCamera=camera;
   savedNearClip=camera.nearClipPlane;
   savedCameraMask=camera.cullingMask;
   camera.nearClipPlane=.03f;
   var interior=(Get(aircraft,"cockpitRenderers") as Renderer[]??Array.Empty<Renderer>()).Where(r=>r&&r.gameObject.activeInHierarchy).Distinct().ToArray();
   var cockpitMask=0;
   foreach(var renderer in interior){
    cockpitMask|=1<<renderer.gameObject.layer;
    SetCockpitVisibility(renderer,true);
   }
   camera.cullingMask|=cockpitMask;
   if(interior.Length>0){
    foreach(var renderer in Get(aircraft,"exteriorRenderers") as Renderer[]??Array.Empty<Renderer>())
     if(renderer&&!cockpitVisibility.ContainsKey(renderer))SetCockpitVisibility(renderer,false);
   }
   foreach(var pilot in aircraft.pilots??Array.Empty<Pilot>())
    if(pilot)foreach(var renderer in pilot.GetComponentsInChildren<Renderer>(true))
     if(!cockpitVisibility.ContainsKey(renderer))SetCockpitVisibility(renderer,false);
   foreach(var engine in aircraft.engines)engine?.SetInteriorSounds(true);
  }
  void SetCockpitVisibility(Renderer renderer,bool visible){
   cockpitVisibility[renderer]=renderer.enabled;
   renderer.enabled=visible;
  }
  void ResetCameraRig(){LeaveCockpit();lastCameraMode=null;freeGlobalReady=false;manualCameraReady=false;cameraLooking=false;Cursor.lockState=CursorLockMode.None;Cursor.visible=true;}
  void SetLabCameraMode(string mode){scenario.CameraMode=mode;draft.CameraMode=mode;lastCameraMode=null;}
  void ToggleCockpit(){SetLabCameraMode(scenario.CameraMode=="Cockpit"?"Free":"Cockpit");}
  void CameraLookInput(){
   var mouse=LabMouse;bool held=(Application.isFocused||testMouse!=null)&&(mouse!=null?mouse.rightButton.isPressed:Input.GetMouseButton(1));
   if(!held){cameraLooking=false;Cursor.lockState=CursorLockMode.None;Cursor.visible=true;return;}
   if(!cameraLooking&&PointerOverPanel())return;
   cameraLooking=true;textEntryFocused=false;clearTextFocusRequested=true;GUIUtility.keyboardControl=0;if(testMouse==null){Cursor.lockState=CursorLockMode.Locked;Cursor.visible=false;}
   Vector2 delta=mouse!=null?mouse.delta.ReadValue():new Vector2(Input.GetAxisRaw("Mouse X"),Input.GetAxisRaw("Mouse Y"))*10;
   lookYaw+=delta.x*scenario.CameraSensitivity;lookPitch=Mathf.Clamp(lookPitch-delta.y*scenario.CameraSensitivity,-85,85);
  }
  void UpdateLabCamera(){
   if(lastCameraMode!=scenario.CameraMode){
    LeaveCockpit();cameraLooking=false;manualCameraReady=false;Cursor.lockState=CursorLockMode.None;Cursor.visible=true;lookYaw=lookPitch=0;
    if(scenario.CameraMode=="Free")SeedFreeCamera();
    if(scenario.CameraMode=="Cockpit"){
     var aircraft=target as Aircraft;
     if(!aircraft||!aircraft.cockpitViewPoint||!aircraft.cockpit||aircraft.cockpit.IsDetached()){SetLabCameraMode("Free");uiMessage="No intact cockpit viewpoint is available for this vehicle.";SeedFreeCamera();}
     else EnterCockpit(aircraft);
    }
    lastCameraMode=scenario.CameraMode;
   }
   bool typing=(panelVisible&&textEntryFocused&&!cameraLooking)||(!Application.isFocused&&testKeyboard==null);
   if(!typing&&!PointerOverPanel()){
    if(CameraButton(cockpitKey.Value)){ToggleCockpit();return;}
    if(CameraButton(cameraMissileKey.Value))UIAction(()=>FireTrialMissile(true));
    if(CameraButton(cameraShellKey.Value))UIAction(FireCameraShell);
   }
   Vector3 center=arena.transform.position,focus=target?target.transform.position:center+Vector3.up*15;
   if(scenario.CameraMode=="Free"){
    if(!freeGlobalReady)SeedFreeCamera();CameraLookInput();
    var rotation=Quaternion.Euler(lookPitch,lookYaw,0);Vector3 move=Vector3.zero;var keyboard=LabKeyboard;
    if(!typing&&(!PointerOverPanel()||cameraLooking)&&keyboard!=null){
     float x=(keyboard.dKey.isPressed?1:0)-(keyboard.aKey.isPressed?1:0),z=(keyboard.wKey.isPressed?1:0)-(keyboard.sKey.isPressed?1:0),y=(keyboard.eKey.isPressed?1:0)-(keyboard.qKey.isPressed?1:0);
     move=rotation*new Vector3(x,0,z)+Vector3.up*y;if(move.sqrMagnitude>1)move.Normalize();
     freeGlobal+=move*scenario.CameraSpeed*(keyboard.leftShiftKey.isPressed?4:1)*Time.unscaledDeltaTime;
    }
    camera.transform.SetPositionAndRotation(freeGlobal.ToLocalPosition(),rotation);
   }else if(scenario.CameraMode=="Cockpit"){
    if(!cockpitAircraft||!cockpitAircraft.cockpitViewPoint||!cockpitAircraft.cockpit||cockpitAircraft.cockpit.IsDetached()){LeaveCockpit();SetLabCameraMode("Free");return;}
    CameraLookInput();var point=cockpitAircraft.cockpitViewPoint;camera.transform.SetPositionAndRotation(point.position,point.rotation*Quaternion.Euler(lookPitch,lookYaw,0));
   }else if(manualFollowOrbit.Value&&(scenario.CameraMode=="Follow"||scenario.CameraMode=="Orbit")){
    UpdateManualFollowOrbit(focus,typing);
   }else{
    manualCameraReady=false;
    if(cameraLooking){Cursor.lockState=CursorLockMode.None;Cursor.visible=true;}
    cameraLooking=false;
    if(scenario.CameraMode=="Auto")AutoCamera();
    else{camera.transform.position=(scenario.CameraMode=="Fixed"?center:focus)+PresetCameraOffset();camera.transform.LookAt(scenario.CameraMode=="Fixed"?center+Vector3.up*5:focus,Vector3.up);}
   }
  }
  Vector3 PresetCameraOffset(){var offset=new Vector3(scenario.CameraX,scenario.CameraY,scenario.CameraZ);return scenario.CameraMode=="Orbit"?Quaternion.Euler(0,Time.unscaledTime*7,0)*offset:offset;}
  void UpdateManualFollowOrbit(Vector3 focus,bool typing){
   if(!manualCameraReady){manualCameraOffset=PresetCameraOffset();if(manualCameraOffset.sqrMagnitude<4)manualCameraOffset=Vector3.back*2;manualCameraReady=true;}
   var rotation=Quaternion.LookRotation(-manualCameraOffset,Vector3.up);lookYaw=rotation.eulerAngles.y;lookPitch=Mathf.DeltaAngle(0,rotation.eulerAngles.x);
   CameraLookInput();
   if(cameraLooking)manualCameraOffset=Quaternion.Euler(lookPitch,lookYaw,0)*Vector3.back*manualCameraOffset.magnitude;
   if(!typing&&(!PointerOverPanel()||cameraLooking)){
    var keyboard=LabKeyboard;float step=scenario.CameraSpeed*Time.unscaledDeltaTime*(keyboard!=null&&keyboard.leftShiftKey.isPressed?4:1);
    if(keyboard!=null){
     float x=(keyboard.dKey.isPressed?1:0)-(keyboard.aKey.isPressed?1:0),y=(keyboard.eKey.isPressed?1:0)-(keyboard.qKey.isPressed?1:0),z=(keyboard.wKey.isPressed?1:0)-(keyboard.sKey.isPressed?1:0);
     var shift=rotation*Vector3.right*x+Vector3.up*y;if(shift.sqrMagnitude>1)shift.Normalize();manualCameraOffset+=shift*step;
     if(manualCameraOffset.sqrMagnitude<.001f)manualCameraOffset=Vector3.back*2;
     manualCameraOffset=manualCameraOffset.normalized*Mathf.Clamp(manualCameraOffset.magnitude-z*step,2,10000);
    }
    var mouse=LabMouse;float wheel=mouse!=null?mouse.scroll.ReadValue().y/120:Input.mouseScrollDelta.y;
    manualCameraOffset=manualCameraOffset.normalized*Mathf.Clamp(manualCameraOffset.magnitude*Mathf.Exp(-Mathf.Clamp(wheel,-20,20)*.12f),2,10000);
   }
   camera.transform.position=focus+manualCameraOffset;camera.transform.LookAt(focus,Vector3.up);
  }
  void SaveCameraInfo(){
   var position=camera.transform.GlobalPosition();var local=camera.transform.position;var forward=camera.transform.forward;
   Atomic(Path.Combine(root,"camera-info.json"),new{mode=scenario.CameraMode,global=new[]{position.x,position.y,position.z},local=new[]{local.x,local.y,local.z},forward=new[]{forward.x,forward.y,forward.z},euler=camera.transform.eulerAngles.ToString(),freeGlobalReady,cameraLooking,manualFollowOrbit=manualFollowOrbit.Value,manualCameraReady,presetOffset=new[]{scenario.CameraX,scenario.CameraY,scenario.CameraZ},presetCurrentOffset=new[]{PresetCameraOffset().x,PresetCameraOffset().y,PresetCameraOffset().z},manualOffset=new[]{manualCameraOffset.x,manualCameraOffset.y,manualCameraOffset.z},unscaledTime=Time.unscaledTime,origin=Datum.originPosition.ToString(),cockpitViewPoint=cockpitAircraft&&cockpitAircraft.cockpitViewPoint?cockpitAircraft.cockpitViewPoint.position.ToString():null,targetGlobal=target?new[]{target.GlobalPosition().x,target.GlobalPosition().y,target.GlobalPosition().z}:null,targetHeading=target?V(target.transform.forward):null,targetPosition=target?new[]{target.transform.position.x,target.transform.position.y,target.transform.position.z}:null,shells=state.CameraShells,activeBullets=CameraBulletCount(),missiles=state.MissilesLaunched});
  }
  void TestCameraInput(Command command){
   if(testKeyboard==null)testKeyboard=InputSystem.AddDevice<Keyboard>("CrashLab QA keyboard");
   if(testMouse==null)testMouse=InputSystem.AddDevice<Mouse>("CrashLab QA mouse");
   // Only synthetic fixture devices: an unfocused private window can disable
   // them on creation. Never change the state of the user's hardware devices.
   InputSystem.EnableDevice(testKeyboard);InputSystem.EnableDevice(testMouse);
   var keys=(command.ModIds??new string[0]).Select(k=>(Key)Enum.Parse(typeof(Key),k,true)).ToArray();
   InputSystem.QueueStateEvent(testKeyboard,new KeyboardState(keys));
   InputSystem.QueueStateEvent(testMouse,new MouseState{position=command.Index>=2?panelRect.center:new Vector2(Screen.width*.75f,Screen.height*.5f),delta=new Vector2(command.X,command.Y),scroll=new Vector2(0,command.Z),buttons=(ushort)(command.Index==1||command.Index==3?2:0)});
  }
  void RemoveCameraTestInput(){if(testKeyboard!=null)InputSystem.RemoveDevice(testKeyboard);if(testMouse!=null)InputSystem.RemoveDevice(testMouse);testKeyboard=null;testMouse=null;}
  [HarmonyPatch]class LabCameraOrigin {
   static System.Reflection.MethodBase TargetMethod()=>AccessTools.Method(typeof(CameraStateManager),"CheckOriginShift");
   static bool Prefix(CameraStateManager __instance){var lab=Instance;if(!lab||!lab.labActive||!lab.ready||!lab.camera)return true;var origin=Get(__instance,"floatingOrigin");if(origin!=null)AccessTools.Method(typeof(FloatingOrigin),"OriginShift").Invoke(origin,new object[]{lab.camera.transform.position});return false;}
  }
 }
}
