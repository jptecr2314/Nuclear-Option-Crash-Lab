using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

namespace NuclearCrashLab
{
 public sealed partial class NativeLab
 {
  Missile trialMissile;
  bool checkingTrialCollision;
  bool missileAttempted,trialMissileDetonated;
  float nextMissileSample;
  GlobalPosition groundLaunchAnchor;
  bool CanLaunchMissile=>state.Phase=="Running"&&!state.Paused&&!busy&&target&&!trialMissile;
  readonly List<object> missileEvents=new List<object>();
  readonly List<object> missileFlight=new List<object>();
  MissileDefinition MissileDefinitionFor(Scenario s)
  {
   var definition=Encyclopedia.Lookup.Values.OfType<MissileDefinition>().FirstOrDefault(d=>d&&d.jsonKey==s.MissileKey&&d.unitPrefab&&d.unitPrefab.GetComponent<Missile>());
   if(!definition)throw new Exception("Missile is not in the native catalog: "+s.MissileKey);
   return definition;
  }
  void ExportMissiles()
  {
   var entries=Encyclopedia.Lookup.Values.OfType<MissileDefinition>().Where(d=>d&&d.unitPrefab&&d.unitPrefab.GetComponent<Missile>()).GroupBy(d=>d.jsonKey).Select(g=>g.First()).OrderBy(d=>d.jsonKey).Select(d=>new EquipmentOption{Key=d.jsonKey,Name=string.IsNullOrEmpty(d.unitName)?d.name:d.unitName}).ToArray();
   Atomic(Path.Combine(root,"missiles.json"),entries);
  }
  void ResetMissileTrial()
  {
   ResetTracking();
   if(trialMissile)Object.Destroy(trialMissile.gameObject);
   trialMissile=null;missileAttempted=trialMissileDetonated=false;nextMissileSample=0;missileEvents.Clear();missileFlight.Clear();
   state.MissilesLaunched=state.MissileDetonations=0;state.MissileLaunchTime=-1;state.MissileClosestDistance=-1;state.MissileStatus=scenario.MissileEnabled?"Ready":"Disabled";
  }
  void SetGroundLaunchAnchor()
  {
   groundLaunchAnchor=target.transform.GlobalPosition()+Quaternion.Euler(0,scenario.Yaw+scenario.MissileBearing,0)*Vector3.forward*scenario.MissileDistance;
  }
  Vector3 GroundLaunchPosition()
  {
   var position=groundLaunchAnchor.ToLocalPosition();
   var floor=arena.transform.Find("CrashLab floor");
   var hits=Physics.RaycastAll(new Vector3(position.x,Mathf.Max(position.y,arena.transform.position.y)+3000,position.z),Vector3.down,15000,~0,QueryTriggerInteraction.Ignore);
   var support=hits.Where(h=>h.collider is TerrainCollider||(floor&&h.collider.transform==floor)).OrderByDescending(h=>h.point.y).FirstOrDefault();
   if(!support.collider||support.point.y<Datum.LocalSeaY-.1f)
    throw new InvalidOperationException("Ground launch needs terrain or a laboratory floor under the launch point. Adjust distance and bearing.");
   return support.point+Vector3.up*2;
  }
  void RetireTrialMissile()
  {
   if(!trialMissile||state.Phase!="Running")throw new InvalidOperationException("No active trial missile to retire");
   missileEvents.Add(new{type="retired",shot=state.MissilesLaunched,time=Time.time-began,frame=state.Frames});
   Object.Destroy(trialMissile.gameObject);
   state.MissileStatus="Retired by operator";
   WriteMissileReport();
   SaveState();
  }
  void FireTrialMissile(bool fromCamera=false)
  {
   if(fromCamera)CheckCameraFire();
   else if(!scenario.MissileEnabled)throw new Exception("Enable the missile trial before preparing the vehicle");
   if(state.Phase!="Running"||Time.timeScale<=0||!target||busy)throw new Exception("Release/resume the prepared vehicle before firing");
   if(trialMissile)throw new Exception("A missile is still active. Wait for removal or retire it before firing again.");
   missileAttempted=true;
   try
   {
    var launchSettings=scenario;
    if(fromCamera){
     launchSettings=scenario.Copy();
     if(!string.IsNullOrWhiteSpace(draft.MissileKey))launchSettings.MissileKey=draft.MissileKey;
     else if(string.IsNullOrWhiteSpace(launchSettings.MissileKey))launchSettings.MissileKey="AAM2";
    }
    var definition=MissileDefinitionFor(launchSettings);
    // A real, registered native unit is required by Spawner (including its owner offset).
    // Prefer a hostile mission unit; never use the test vehicle as its own attacker.
    var owners=Object.FindObjectsOfType<Unit>().Where(u=>u&&u!=target&&!(u is Missile)&&u.NetworkHQ&&u.persistentID!=PersistentID.None).ToArray();
    var owner=owners.FirstOrDefault(u=>u.NetworkHQ!=target.NetworkHQ);
    if(!owner)throw new Exception("No hostile native launch owner available in this mission");
    var direction=Quaternion.Euler(-scenario.MissileElevation,scenario.Yaw+scenario.MissileBearing,0)*Vector3.forward;
    var aim=target.transform.position;
    var position=fromCamera?camera.transform.position+camera.transform.forward*3:scenario.MissileFromGround?GroundLaunchPosition():aim+direction*scenario.MissileDistance;
    if(owned.Where(p=>p).SelectMany(p=>p.GetComponentsInChildren<Collider>()).Any(c=>c.enabled&&!c.isTrigger&&c.bounds.Contains(position)))throw new Exception("Missile launch point is inside the test vehicle; increase distance");
    var rotation=Quaternion.LookRotation((aim-position).normalized,Vector3.up);
    if(fromCamera){rotation=camera.transform.rotation;CheckCameraMuzzle(position);}
    var velocity=rotation*Vector3.forward*(scenario.MissileSpeedKmh/3.6f);
    GlobalPosition previousCue;bool hadCue=owner.NetworkHQ.TryGetKnownPosition(target,out previousCue);
    if(scenario.MissilePrelaunchCue){
     // Controlled pre-launch designation replaces the missing firing-platform
     // contact. It is supplied once; onboard acquisition/lock remain native.
     var cue=target.GlobalPosition();AccessTools.Method(typeof(FactionHQ),"SetTrackingState").Invoke(owner.NetworkHQ,new object[]{target.persistentID,cue,Time.timeSinceLevelLoad});
     var contact=owner.NetworkHQ.GetTrackingData(target.persistentID);if(contact==null)throw new Exception("Native target designation failed");contact.UpdateInfo(cue);
     GlobalPosition checkedCue;if(!owner.NetworkHQ.TryGetKnownPosition(target,out checkedCue))throw new Exception("Native launch contact is unavailable");
     missileEvents.Add(new{type="prelaunch-designation",shot=state.MissilesLaunched+1,time=Time.time-began,hadCue,target=target.name,position=V(target.transform.position),source="One-time native FactionHQ tracking contact for the controlled lab. No radar platform simulated, no seeker lock flags forced, no continuous target feed."});
    }
    trialMissile=Object.FindObjectOfType<Spawner>().SpawnMissile(definition,position,rotation,velocity,target,owner);
    if(!trialMissile)throw new Exception("Native missile spawn returned no missile");
    state.MissilesLaunched++;trialMissileDetonated=false;nextMissileSample=0;previousTrackState=null;lastTrackingTime=-1;
    state.MissileLaunchTime=Time.time-began;state.MissileStatus="Launched";
    missileEvents.Add(new{type="launch",shot=state.MissilesLaunched,fromCamera,fromGround=!fromCamera&&scenario.MissileFromGround,time=state.MissileLaunchTime,frame=state.Frames,key=definition.jsonKey,owner=owner.name,ownerFaction=owner.NetworkHQ.name,targetFaction=target.NetworkHQ?target.NetworkHQ.name:"",position=new[]{position.x,position.y,position.z},velocity=new[]{velocity.x,velocity.y,velocity.z},target=target.name,nativeSpawner=true,prelaunchDesignation=scenario.MissilePrelaunchCue});
    state.Message="Native missile launched: "+definition.jsonKey;WriteMissileReport();SaveState();
   }
   catch(Exception e){state.MissileStatus="Launch failed";missileEvents.Add(new{type="launch-error",shot=state.MissilesLaunched+1,time=Time.time-began,message=e.Message});WriteMissileReport();throw;}
  }
  void UpdateMissileTrial()
  {
   if(state.Phase!="Running"||Time.timeScale<=0)return;
   if(scenario.MissileEnabled&&scenario.MissileAutomatic&&!missileAttempted&&Time.time-began>=scenario.MissileDelay)
   {try{FireTrialMissile();}catch(Exception e){Fail(e,false);}}
   if(state.MissilesLaunched==0)return;
   if(!trialMissile){if(state.MissileStatus=="Launched"){state.MissileStatus="Removed by native simulation";missileEvents.Add(new{type="removed",shot=state.MissilesLaunched,time=Time.time-began,frame=state.Frames,note="Removal alone does not establish a hit or detonation"});WriteMissileReport();}return;}
   if(Time.time<nextMissileSample)return;nextMissileSample=Time.time+.05f;
   var p=trialMissile.transform.position;float distance=target?Vector3.Distance(p,target.transform.position):-1;
   if(distance>=0)state.MissileClosestDistance=state.MissileClosestDistance<0?distance:Mathf.Min(distance,state.MissileClosestDistance);
   missileFlight.Add(new{shot=state.MissilesLaunched,time=Time.time-began,frame=state.Frames,position=new[]{p.x,p.y,p.z},speed=trialMissile.rb?trialMissile.rb.velocity.magnitude:0,targetCenterDistance=distance});
  }
  void WriteMissileReport()
  {
   WriteTracking();
   if(takeDir==null||(!scenario.MissileEnabled&&missileEvents.Count==0))return;
   Atomic(Path.Combine(takeDir,"missile-events.json"),new{events=missileEvents,flight=missileFlight,closestSampledCenterDistance=state.MissileClosestDistance,note="Native guidance/fuze/damage. Direct impact is established by native-impact-target (Missile.PenetrateObject), not center distance. Detonate first argument is normal/velocity, not position; older reports mislabeled it as position. Current detonation records actual missile transform position. No weapon lock acquisition is simulated."});
  }
  [HarmonyPatch]class MissileDetonationWitness
  {
   static MethodBase TargetMethod()=>AccessTools.Method(typeof(Missile),"Detonate");
   static void Prefix(Missile __instance,Vector3 __0,bool __1,bool __2)
   {
    var lab=Instance;
    if(!lab||!ReferenceEquals(__instance,lab.trialMissile)||lab.state.Phase!="Running"||lab.trialMissileDetonated)return;
    lab.trialMissileDetonated=true;
    lab.Observe(()=>{
     lab.MarkPerformanceImpact("native-missile-detonation");
     lab.SampleTracking("before-native-detonation");
     var p=__instance.transform.position;
     var nearest=lab.owned.Where(part=>part).SelectMany(part=>part.GetComponentsInChildren<Collider>()).Where(c=>c&&c.enabled&&c.gameObject.activeInHierarchy&&!c.isTrigger&&(c is BoxCollider||c is SphereCollider||c is CapsuleCollider||(c is MeshCollider&&((MeshCollider)c).convex))).Select(c=>new{Collider=c,Point=c.ClosestPoint(p)}).OrderBy(c=>(c.Point-p).sqrMagnitude).FirstOrDefault();
     float surfaceDistance=nearest==null?-1:Vector3.Distance(p,nearest.Point);
     var part=nearest==null?null:nearest.Collider.GetComponentInParent<UnitPart>();
     lab.state.MissileDetonations++;lab.state.MissileStatus="Detonated by native simulation";
     lab.missileEvents.Add(new{type="native-detonate",shot=lab.state.MissilesLaunched,time=Time.time-lab.began,frame=lab.state.Frames,position=new[]{p.x,p.y,p.z},normalOrVelocity=new[]{__0.x,__0.y,__0.z},hitArmor=__1,hitTerrain=__2,nearestTargetSurfaceDistance=surfaceDistance,nearestTargetPart=part?part.name:"",nearestTargetCollider=nearest==null?"":nearest.Collider.name,targetCenterDistance=lab.target?Vector3.Distance(p,lab.target.transform.position):-1});
    });
   }
  }
  [HarmonyPatch]class MissileCollisionScope
  {
   static MethodBase TargetMethod()=>AccessTools.Method(typeof(Missile),"DetectCollisions");
   static void Prefix(Missile __instance,out bool __state){var lab=Instance;__state=lab&&lab.checkingTrialCollision;if(lab)lab.checkingTrialCollision=ReferenceEquals(__instance,lab.trialMissile)&&lab.state.Phase=="Running";}
   static void Postfix(bool __state){if(Instance)Instance.checkingTrialCollision=__state;}
   static Exception Finalizer(Exception __exception){if(__exception!=null&&Instance)Instance.checkingTrialCollision=false;return __exception;}
  }
  [HarmonyPatch]class MissileLinecastWitness
  {
   static MethodBase TargetMethod()=>AccessTools.Method(typeof(Physics),"Linecast",new[]{typeof(Vector3),typeof(Vector3),typeof(RaycastHit).MakeByRefType(),typeof(int)});
   static void Postfix(bool __result,RaycastHit __2)
   {
    var lab=Instance;if(!lab||!lab.checkingTrialCollision||!__result||!__2.collider)return;
    lab.Observe(()=>{var c=__2.collider;var part=c.GetComponentInParent<UnitPart>();bool isTarget=part&&lab.owned.Contains(part);var p=__2.point;var n=__2.normal;lab.missileEvents.Add(new{type=isTarget?"native-impact-target-cast":"native-impact-other-cast",shot=lab.state.MissilesLaunched,time=Time.time-lab.began,frame=lab.state.Frames,part=part?part.name:"",collider=c.name,partId=part?part.GetInstanceID():0,position=new[]{p.x,p.y,p.z},normal=new[]{n.x,n.y,n.z},targetOwned=isTarget,source="Exact Physics.Linecast hit returned inside native Missile.DetectCollisions; observer only"});});
   }
  }
  [HarmonyPatch]class MissileImpactWitness
  {
   static MethodBase TargetMethod()=>AccessTools.Method(typeof(Missile),"PenetrateObject");
   static void Prefix(Missile __instance,IDamageable __0,Vector3 __1,Vector3 __2)
   {
    var lab=Instance;if(!lab||!ReferenceEquals(__instance,lab.trialMissile)||lab.state.Phase!="Running")return;
    lab.Observe(()=>{
     var component=__0 as Component;var part=component?component.GetComponentInParent<UnitPart>():null;
     bool isTarget=part&&lab.owned.Contains(part);
     if(isTarget)lab.AddTimelineOnce("first-missile-impact",part.name,"Native Missile.PenetrateObject");
     lab.missileEvents.Add(new{type=isTarget?"native-impact-target":"native-impact-other",shot=lab.state.MissilesLaunched,time=Time.time-lab.began,frame=lab.state.Frames,part=part?part.name:component?component.name:__0.GetType().Name,partId=part?part.GetInstanceID():0,position=new[]{__1.x,__1.y,__1.z},normal=new[]{__2.x,__2.y,__2.z},source="Missile.PenetrateObject called by native collision detection",targetOwned=isTarget});
    });
   }
  }
 }
}
