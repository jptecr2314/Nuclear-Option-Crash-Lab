using System;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace NuclearCrashLab {
 public sealed partial class NativeLab {
  GlobalPosition freeGlobal;bool freeGlobalReady,cameraLooking;string lastCameraMode;
  float lookYaw,lookPitch;Aircraft cockpitAircraft;Camera savedCamera;float savedNearClip;
  ConfigEntry<KeyCode> cameraMissileKey,cameraShellKey,cockpitKey;
  Keyboard testKeyboard;Mouse testMouse;
  Keyboard LabKeyboard=>IsPrivateProfile&&testKeyboard!=null?testKeyboard:Keyboard.current;
  Mouse LabMouse=>IsPrivateProfile&&testMouse!=null?testMouse:Mouse.current;
  void InitializeCameraControls(){
   cameraMissileKey=Config.Bind("Controls","Camera missile key",KeyCode.K,"Launch the selected missile from the laboratory camera. One missile per trial; disabled while entering text.");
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
   if(cockpitAircraft){cockpitAircraft.SetCockpitRenderers(false);foreach(var pilot in cockpitAircraft.pilots??new Pilot[0])if(pilot)pilot.TogglePilotVisibility(true);}
   cockpitAircraft=null;if(savedCamera){savedCamera.nearClipPlane=savedNearClip;savedCamera=null;}
  }
  void ResetCameraRig(){LeaveCockpit();lastCameraMode=null;freeGlobalReady=false;cameraLooking=false;Cursor.lockState=CursorLockMode.None;}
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
    LeaveCockpit();cameraLooking=false;lookYaw=lookPitch=0;
    if(scenario.CameraMode=="Free")SeedFreeCamera();
    if(scenario.CameraMode=="Cockpit"){
     var aircraft=target as Aircraft;
     if(!aircraft||!aircraft.cockpitViewPoint){SetLabCameraMode("Free");uiMessage="No native cockpit viewpoint is available for this vehicle.";SeedFreeCamera();}
     else{cockpitAircraft=aircraft;aircraft.SetCockpitRenderers(true);foreach(var pilot in aircraft.pilots??new Pilot[0])if(pilot)pilot.TogglePilotVisibility(false);savedCamera=camera;savedNearClip=camera.nearClipPlane;camera.nearClipPlane=.03f;}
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
    if(!cockpitAircraft||!cockpitAircraft.cockpitViewPoint){SetLabCameraMode("Free");return;}
    CameraLookInput();var point=cockpitAircraft.cockpitViewPoint;camera.transform.SetPositionAndRotation(point.position,point.rotation*Quaternion.Euler(lookPitch,lookYaw,0));
   }else{
    cameraLooking=false;
    if(scenario.CameraMode=="Auto")AutoCamera();
    else{Vector3 offset=new Vector3(scenario.CameraX,scenario.CameraY,scenario.CameraZ);if(scenario.CameraMode=="Orbit")offset=Quaternion.Euler(0,Time.unscaledTime*7,0)*offset;camera.transform.position=(scenario.CameraMode=="Fixed"?center:focus)+offset;camera.transform.LookAt(scenario.CameraMode=="Fixed"?center+Vector3.up*5:focus,Vector3.up);}
   }
  }
  void SaveCameraInfo(){
   var position=camera.transform.GlobalPosition();var local=camera.transform.position;var forward=camera.transform.forward;
   Atomic(Path.Combine(root,"camera-info.json"),new{mode=scenario.CameraMode,global=new[]{position.x,position.y,position.z},local=new[]{local.x,local.y,local.z},forward=new[]{forward.x,forward.y,forward.z},euler=camera.transform.eulerAngles.ToString(),freeGlobalReady,cameraLooking,origin=Datum.originPosition.ToString(),cockpitViewPoint=cockpitAircraft&&cockpitAircraft.cockpitViewPoint?cockpitAircraft.cockpitViewPoint.position.ToString():null,targetPosition=target?new[]{target.transform.position.x,target.transform.position.y,target.transform.position.z}:null,shells=state.CameraShells,activeBullets=CameraBulletCount(),missiles=state.MissilesLaunched});
  }
  void TestCameraInput(Command command){
   if(testKeyboard==null)testKeyboard=InputSystem.AddDevice<Keyboard>("CrashLab QA keyboard");
   if(testMouse==null)testMouse=InputSystem.AddDevice<Mouse>("CrashLab QA mouse");
   // Only synthetic fixture devices: an unfocused private window can disable
   // them on creation. Never change the state of the user's hardware devices.
   InputSystem.EnableDevice(testKeyboard);InputSystem.EnableDevice(testMouse);
   var keys=(command.ModIds??new string[0]).Select(k=>(Key)Enum.Parse(typeof(Key),k,true)).ToArray();
   InputSystem.QueueStateEvent(testKeyboard,new KeyboardState(keys));
   InputSystem.QueueStateEvent(testMouse,new MouseState{position=new Vector2(Screen.width*.75f,Screen.height*.5f),delta=new Vector2(command.X,command.Y),buttons=(ushort)(command.Index==1?2:0)});
  }
  void RemoveCameraTestInput(){if(testKeyboard!=null)InputSystem.RemoveDevice(testKeyboard);if(testMouse!=null)InputSystem.RemoveDevice(testMouse);testKeyboard=null;testMouse=null;}
  [HarmonyPatch]class LabCameraOrigin {
   static System.Reflection.MethodBase TargetMethod()=>AccessTools.Method(typeof(CameraStateManager),"CheckOriginShift");
   static bool Prefix(CameraStateManager __instance){var lab=Instance;if(!lab||!lab.labActive||!lab.ready||!lab.camera)return true;var origin=Get(__instance,"floatingOrigin");if(origin!=null)AccessTools.Method(typeof(FloatingOrigin),"OriginShift").Invoke(origin,new object[]{lab.camera.transform.position});return false;}
  }
 }
}
