using System;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace NuclearCrashLab
{
 public sealed partial class NativeLab
 {
  string presetName="Default",presetMessage="";
  GlobalPosition waypoint;
  AutopilotPlane waypointPilot;
  float reversalSide;
  Rigidbody loadBody;
  Vector3 previousLoadVelocity;
  bool loadSampleReady;

  string PresetPath(string name)
  {
   name=(name??"").Trim();
   if(name.Length==0||name.Length>64||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.EndsWith("."))
    throw new ArgumentException("Use a preset name of 1–64 characters without path separators");
   return Path.Combine(outputRoot,"Presets",name+".json");
  }

  void SavePreset(string name,Scenario settings)
  {
   if(settings==null)throw new ArgumentException("Preset has no scenario");
   Validate(settings);
   string path=PresetPath(name);
   Directory.CreateDirectory(Path.GetDirectoryName(path));
   string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
   try {
    File.WriteAllText(temp,JsonConvert.SerializeObject(settings,Formatting.Indented));
    if(File.Exists(path))File.Replace(temp,path,null);
    else File.Move(temp,path);
   } finally {
    if(File.Exists(temp))File.Delete(temp);
   }
   presetMessage="Saved "+path;
  }

  void LoadPreset(string name)
  {
   string path=PresetPath(name);
   if(!File.Exists(path)&&string.Equals(name.Trim(),"Default",StringComparison.OrdinalIgnoreCase))
   {
    string legacy=Path.Combine(outputRoot,"preset.json");
    if(File.Exists(legacy))path=legacy;
   }
   if(!File.Exists(path))throw new FileNotFoundException("No preset at "+path);
   var settings=JsonConvert.DeserializeObject<Scenario>(File.ReadAllText(path));
   if(settings==null)throw new InvalidDataException("Preset is empty");
   Validate(settings);
   if(panelCatalog.Length>0&&!Array.Exists(panelCatalog,entry=>entry.Key==settings.VehicleKey))
    throw new InvalidOperationException("Load the mod that provides "+settings.VehicleKey+" before using this preset");
   draft=settings;
   numberText.Clear();
   invalidNumbers.Clear();
   presetMessage="Loaded "+path;
  }

  void InitializeTrialNavigation()
  {
   waypointPilot=null;
   loadBody=(target as Aircraft)?.cockpit?.rb;
   loadSampleReady=false;
   reversalSide=0;
   state.WaypointReached=false;
   state.CurrentG=state.PeakG=0;
   state.WaypointDistance=-1;
   if(!scenario.WaypointEnabled)return;
   var aircraft=(Aircraft)target;
   waypointPilot=aircraft.autopilot as AutopilotPlane;
   if(!waypointPilot)throw new InvalidOperationException("This aircraft has no native fixed-wing autopilot for waypoint trials");
   waypoint=arena.transform.GlobalPosition()+new Vector3(scenario.WaypointX,scenario.WaypointAltitude,scenario.WaypointZ);
   state.WaypointDistance=Vector3.Distance(waypoint.ToLocalPosition(),target.transform.position);
  }

  void SampleAircraftLoad()
  {
   if(!loadBody)return;
   var velocity=loadBody.velocity;
   if(loadSampleReady){
    var specificForce=(velocity-previousLoadVelocity)/Time.fixedDeltaTime-Physics.gravity;
    state.CurrentG=Vector3.Dot(specificForce,loadBody.rotation*Vector3.up)/9.80665f;
    state.PeakG=Mathf.Max(state.PeakG,Mathf.Abs(state.CurrentG));
   }
   previousLoadVelocity=velocity;
   loadSampleReady=true;
  }

  void ApplyWaypoint(Aircraft aircraft,ControlInputs inputs)
  {
   if(!waypointPilot||state.Phase!="Running"||state.WaypointReached||!aircraft.rb||!aircraft.cockpit||aircraft.cockpit.IsDetached())return;
   var delta=waypoint.ToLocalPosition()-aircraft.transform.position;
   state.WaypointDistance=delta.magnitude;
   if(delta.sqrMagnitude<150*150){state.WaypointReached=true;return;}
   // Give the native controller an unambiguous horizontal turning direction
   // when the destination is behind the aircraft, including exactly 180°.
   var course=Vector3.ProjectOnPlane(aircraft.rb.velocity,Vector3.up);
   var desired=Vector3.ProjectOnPlane(delta,Vector3.up);
   var aim=waypoint;
   if(course.sqrMagnitude>25&&desired.sqrMagnitude>1){
    float angle=Vector3.SignedAngle(course,desired,Vector3.up);
    if(Mathf.Abs(angle)>120&&reversalSide==0)reversalSide=Mathf.Abs(angle)>175?1:Mathf.Sign(angle);
    if(Mathf.Abs(angle)<90)reversalSide=0;
    if(reversalSide!=0){
     var heading=Quaternion.AngleAxis(65*reversalSide,Vector3.up)*course.normalized;
     aim=aircraft.GlobalPosition()+heading*3000+Vector3.up*Mathf.Clamp(delta.y,-700,700);
    }
   }
   waypointPilot.AutoAim(aim,true,false,false,1.05f,80f,false,0f,Vector3.zero);
   inputs.throttle=scenario.Throttle;
  }

  void DrawWaypointMap()
  {
   draft.WaypointEnabled=GUILayout.Toggle(draft.WaypointEnabled,"Fly toward a waypoint");
   if(!draft.WaypointEnabled)return;
   GUILayout.Label("Click the map to place the waypoint. Up is +Z. Range ±10 km from the arena.");
   FloatInput("WaypointX","Waypoint X from arena (m)");
   FloatInput("WaypointZ","Waypoint Z from arena (m)");
   FloatInput("WaypointAltitude","Waypoint height above arena (m)");
   var map=GUILayoutUtility.GetRect(240,160,GUILayout.ExpandWidth(true));
   GUI.Box(map,GUIContent.none);
   var aircraft=target&&arena?target.transform.position-arena.transform.position:new Vector3(draft.X,0,draft.Z);
   var start=MapPoint(map,aircraft.x,aircraft.z);
   var end=MapPoint(map,draft.WaypointX,draft.WaypointZ);
   GUI.Label(new Rect(start.x-7,start.y-10,32,22),"AC");
   GUI.Label(new Rect(end.x-7,end.y-10,32,22),"WP");
   var pointer=UnityEngine.Event.current;
   if(pointer.type==EventType.MouseDown&&pointer.button==0&&map.Contains(pointer.mousePosition)){
    draft.WaypointX=Mathf.Round(Mathf.Clamp((pointer.mousePosition.x-map.center.x)/(map.width*.5f-12),-1,1)*10000);
    draft.WaypointZ=Mathf.Round(Mathf.Clamp((map.center.y-pointer.mousePosition.y)/(map.height*.5f-12),-1,1)*10000);
    numberText.Remove("WaypointX");numberText.Remove("WaypointZ");
    invalidNumbers.Remove("WaypointX");invalidNumbers.Remove("WaypointZ");
    pointer.Use();
   }
   GUILayout.Label("Fixed-wing autopilot. Set initial speed, throttle and engines for a powered turn. Applies to the next trial.");
  }

  static Vector2 MapPoint(Rect map,float x,float z)
  {
   return map.center+new Vector2(Mathf.Clamp(x/10000,-1,1)*(map.width*.5f-12),-Mathf.Clamp(z/10000,-1,1)*(map.height*.5f-12));
  }
 }
}
