using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace NuclearCrashLab
{
 public sealed partial class NativeLab
 {
  readonly List<object> trackingSamples=new List<object>();
  readonly List<object> trackingTransitions=new List<object>();
  string previousTrackState;
  float lastTrackingTime=-1;
  static float? Number(object o,string name){var value=Get(o,name);return value is float?(float?)value:null;}
  static bool? Flag(object o,string name){var value=Get(o,name);return value is bool?(bool?)value:null;}
  static float[] V(Vector3 v)=>new[]{v.x,v.y,v.z};
  void ResetTracking(){trackingSamples.Clear();trackingTransitions.Clear();previousTrackState=null;lastTrackingTime=-1;}
  void SampleTracking(string phase)
  {
   if(!trialMissile||state.Phase!="Running")return;
   if(phase=="after-native-step"&&lastTrackingTime==Time.fixedTime)return;
   lastTrackingTime=Time.fixedTime;
   var seeker=Get(trialMissile,"seeker");var tracked=Get(seeker,"targetUnit")as Unit;
   bool assignedMatches=ReferenceEquals(Get(trialMissile,"target"),target),seekerMatches=ReferenceEquals(tracked,target);
   bool? guidance=Flag(seeker,"guidance"),lockFlag=Flag(seeker,"achievedLock"),radarLock=Flag(seeker,"radarLockEstablished");
   var aimRaw=Get(trialMissile,"aimPoint");var knownRaw=Get(seeker,"knownPos");
   Vector3? aim=aimRaw is GlobalPosition?((GlobalPosition)aimRaw).ToLocalPosition():(Vector3?)null;
   Vector3? known=knownRaw is GlobalPosition?((GlobalPosition)knownRaw).ToLocalPosition():(Vector3?)null;
   GlobalPosition cue;bool cueAvailable=trialMissile.NetworkHQ&&target&&trialMissile.NetworkHQ.TryGetKnownPosition(target,out cue);
   var ir=Get(seeker,"IRTarget")as IRSource;var radarParams=Get(seeker,"radarParameters")??Get(seeker,"radarParams");float? minSignal=Number(radarParams,"minSignal"),signal=Number(seeker,"returnStrength");
   bool irMatches=ir!=null&&ir.transform&&(ReferenceEquals(ir.transform.GetComponentInParent<Unit>(),target)||owned.Contains(ir.transform.GetComponentInParent<UnitPart>()));
   string transition=(seeker?.GetType().Name??"none")+"|"+assignedMatches+"|"+seekerMatches+"|"+guidance+"|"+lockFlag+"|"+radarLock+"|"+(ir!=null)+"|"+trialMissile.seekerMode;
   if(transition!=previousTrackState){trackingTransitions.Add(new{shot=state.MissilesLaunched,time=Time.time-began,frame=state.Frames,phase,seeker=seeker?.GetType().Name,assignedMatches,seekerMatches,guidance,achievedLock=lockFlag,radarLock,irSource=ir!=null,mode=trialMissile.seekerMode.ToString(),cueAvailable});previousTrackState=transition;}
   trackingSamples.Add(new{shot=state.MissilesLaunched,time=Time.time-began,missileAge=trialMissile.timeSinceSpawn,frame=state.Frames,phase,seeker=seeker?.GetType().Name,assignedMatches,seekerMatches,guidance,achievedLock=lockFlag,radarLock,mode=trialMissile.seekerMode.ToString(),cueAvailable,trackedTarget=tracked&&tracked.definition?tracked.definition.jsonKey:null,requestedTarget=target&&target.definition?target.definition.jsonKey:null,irSource=ir!=null,irSourceMatches=irMatches,irFlare=ir!=null?(bool?)ir.flare:null,irIntensity=ir!=null?(float?)ir.intensity:null,irTransform=ir!=null&&ir.transform?ir.transform.name:null,aim=aim.HasValue?V(aim.Value):null,known=known.HasValue?V(known.Value):null,knownPositionError=known.HasValue&&target?(float?)Vector3.Distance(known.Value,target.transform.position):null,position=V(trialMissile.transform.position),velocity=trialMissile.rb?V(trialMissile.rb.velocity):null,targetPosition=target?V(target.transform.position):null,aimAngle=aim.HasValue?(float?)Vector3.Angle(trialMissile.transform.forward,aim.Value-trialMissile.transform.position):null,returnStrength=signal,minSignal,signalAboveThreshold=signal.HasValue&&minSignal.HasValue?(bool?)(signal.Value>=minSignal.Value):null,timeWithoutReturn=Number(seeker,"timeWithoutReturn"),timeWithoutTrack=Number(seeker,"timeWithoutTrack"),guidanceDelay=Number(seeker,"guidanceDelay"),armDelay=Number(seeker,"armDelay"),homingLockDelay=Number(seeker,"homingLockDelay"),armed=trialMissile.IsArmed(),tangible=trialMissile.IsTangible(),controls=Get(trialMissile,"inputs") is Vector3?V((Vector3)Get(trialMissile,"inputs")):null});
  }
  void WriteTracking()
  {
   if(takeDir==null||(!scenario.MissileEnabled&&state.MissilesLaunched==0))return;
   Atomic(Path.Combine(takeDir,"missile-tracking.json"),new{samples=trackingSamples,transitions=trackingTransitions,note="Observer only: native lock flags, guidance, actual target references and aim point. A target reference, cue or proximity detonation alone does not establish seeker lock. Missing fields are null, never fabricated true."});
  }
  [HarmonyPatch]class MissileTrackingWitness
  {
   static MethodBase TargetMethod()=>AccessTools.Method(typeof(Missile),"ServerFixedUpdate");
   static void Postfix(Missile __instance){var lab=Instance;if(lab&&ReferenceEquals(lab.trialMissile,__instance))lab.Observe(()=>lab.SampleTracking("after-native-step"));}
  }
 }
}
