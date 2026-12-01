using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace NuclearCrashLab
{
 public sealed partial class NativeLab
 {
  sealed class TimelineEntry
  {
   public float Time;
   public string Type,Subject,Source;
  }

  readonly List<TimelineEntry> timeline=new List<TimelineEntry>();
  readonly HashSet<string> milestoneTypes=new HashSet<string>();
  int timelinePage;

  void ResetTimeline()
  {
   timeline.Clear();
   milestoneTypes.Clear();
   timelinePage=0;
   state.FinishReason="";
  }

  [HarmonyPatch(typeof(Aircraft),"SpawnEjectingPilot")]
  class LabEjectionWitness
  {
   static void Postfix(Aircraft __instance,int __0){
    var lab=Instance;
    if(!lab||!ReferenceEquals(lab.target,__instance)||lab.state.Phase!="Running")return;
    lab.Observe(()=>lab.AddTimeline("ejection","Seat "+(__0+1),"Native Aircraft.SpawnEjectingPilot completed"));
   }
  }

  void AddTimeline(string type,string subject,string source="")
  {
   if(state.Phase!="Running")return;
   timeline.Add(new TimelineEntry{ Time=Time.time-began, Type=type, Subject=subject, Source=source });
  }

  void AddTimelineOnce(string type,string subject,string source)
  {
   if(milestoneTypes.Add(type))AddTimeline(type,subject,source);
  }

  void SampleObservedParts()
  {
   foreach(var watch in watches){
    if(watch.Gone)continue;
    if(watch.Part){
     if(!watch.Detached&&watch.Part.IsDetached()){
      watch.Detached=true;
      AddTimelineOnce("first-detachment",watch.Name,"Native detached state");
     }
     continue;
    }
    watch.Gone=true;
    Event(watch.Part,"destroyed","Native part object destroyed");
    AddTimeline(watch.Detached?"debris-removed":"part-removed",watch.Name,"Tracked object no longer exists. Removal cause unknown.");
   }
  }

  void WriteTimeline()
  {
   Atomic(Path.Combine(takeDir,"timeline.json"),new{
    timeUnit="simulation seconds",
    finishReason=state.FinishReason,
    entries=timeline,
    scope="Removal means a tracked physical part ceased to exist in the scene. Occlusion, culling and unrelated game debris are outside this record."
   });
  }

  void DrawTrialTimeline()
  {
   if(timeline.Count==0){GUILayout.Label("Release a trial to start the timeline.");return;}
   const int pageSize=24;
   int lastPage=(timeline.Count-1)/pageSize;
   timelinePage=Mathf.Clamp(timelinePage,0,lastPage);
   int currentPage=lastPage-timelinePage;
   GUILayout.BeginHorizontal();
   if(GUILayout.Button("Older")&&timelinePage<lastPage)timelinePage++;
   GUILayout.Label("Events "+(currentPage*pageSize+1)+"–"+Math.Min(timeline.Count,(currentPage+1)*pageSize)+" of "+timeline.Count);
   if(GUILayout.Button("Newer")&&timelinePage>0)timelinePage--;
   GUILayout.EndHorizontal();
   int start=currentPage*pageSize;
   for(int index=start;index<Math.Min(start+pageSize,timeline.Count);index++){
    var entry=timeline[index];
    GUILayout.Label(FormattableString.Invariant($"{entry.Time:F2} s  {entry.Type.Replace('-', ' ')}  {entry.Subject}"));
   }
   if(state.Phase=="Complete")GUILayout.Label("Saved with this trial as timeline.json");
  }
 }
}
