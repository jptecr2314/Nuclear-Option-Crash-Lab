using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using UnityEngine;

namespace NuclearCrashLab
{
 public sealed partial class NativeLab
 {
  readonly List<PerformanceFrame> performanceFrames=new List<PerformanceFrame>();
  readonly List<object> performancePopulation=new List<object>();
  readonly List<object> captureSteps=new List<object>();
  AeroPart[] capturePoseParts;
  void RecordCaptureStep(double start,double rendered,double readback,double applied,double copied,double written,byte[] bytes,bool reuse)
  {
   if(Environment.GetEnvironmentVariable("NO_CRASH_CAPTURE_DIAGNOSTICS")!="1")return;
   uint hash=2166136261;unchecked{for(int i=0;i<bytes.Length;i+=4093)hash=(hash^bytes[i])*16777619;}
   var body=target?target.GetComponent<Rigidbody>():null;
   if(capturePoseParts==null)capturePoseParts=owned.OfType<AeroPart>().Where(p=>p).Where(p=>p.GetComponents<Component>().Any(c=>c.GetType().Name=="NativePartitionPart"&&new[]{"Core","Nose","CargoRamp","ForwardFuselage","Wing_L_Root","Wing_R_Root","Engine_01","Engine_08"}.Contains(Get(c,"Id")as string))).ToArray();
   captureSteps.Add(new{frame=Time.frameCount,videoFrame=state.Frames,sim=Time.time-began,wall=written-performanceEpoch,renderAndReadbackMs=(rendered-start)*1000,copyMs=(copied-applied)*1000,encoderEnqueueMs=(written-copied)*1000,totalMs=(written-start)*1000,bytes=bytes.Length,reuse,hash,position=target?new[]{target.transform.position.x,target.transform.position.y,target.transform.position.z}:null,physics=body?new[]{body.position.x,body.position.y,body.position.z}:null,poses=capturePoseParts.Where(p=>p&&p.rb).Select(p=>new{name=p.name,render=new[]{p.transform.position.x,p.transform.position.y,p.transform.position.z},physics=new[]{p.rb.position.x,p.rb.position.y,p.rb.position.z},speed=p.rb.velocity.magnitude,detached=p.IsDetached()}).ToArray(),gc0=GC.CollectionCount(0),gc1=GC.CollectionCount(1),gc2=GC.CollectionCount(2)});
  }
  Collider[] performanceColliders=new Collider[0];Rigidbody[] performanceBodies=new Rigidbody[0];
  bool performanceActive,previousRecording,previousFocus;int performanceSteps,previousCapture,previousVSync,previousLimit;
  float previousScale;double performanceEpoch,previousWall,previousSim,nextPopulationWall;
  double? performanceImpact;string performanceImpactSource;
  const int FreeRunFrameLimit=60000,FreeRunPopulationLimit=4096;
  int droppedPerformanceFrames,droppedPopulationSamples;
  static double WallNow()=>Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;
  void ResetPerformance()
  {
   performanceActive=false;performanceFrames.Clear();performancePopulation.Clear();captureSteps.Clear();capturePoseParts=null;performanceImpact=null;performanceImpactSource=null;
   performanceColliders=new Collider[0];performanceBodies=new Rigidbody[0];performanceLastFrame=-1;
  }
  void BeginPerformance()
  {
   performanceFrames.Clear();performancePopulation.Clear();captureSteps.Clear();performanceImpact=null;performanceImpactSource=null;
   droppedPerformanceFrames=droppedPopulationSamples=0;
   performanceColliders=owned.Where(p=>p).SelectMany(p=>p.GetComponentsInChildren<Collider>(true)).Distinct().ToArray();
   performanceBodies=owned.Where(p=>p).SelectMany(p=>p.GetComponentsInChildren<Rigidbody>(true)).Distinct().ToArray();
   performanceEpoch=WallNow();previousWall=0;previousSim=0;performanceSteps=0;performanceLastFrame=-1;nextPopulationWall=0;
   performanceActive=true;RememberPerformanceState();PopulationPerformance(0,0);
   state.RealFps=state.FrameTimeMs=state.FrameP95Ms=state.SimulationToWallRatio=0;
  }
  void RememberPerformanceState(){previousRecording=state.Recording;previousCapture=Time.captureFramerate;previousFocus=Application.isFocused;previousScale=Time.timeScale;previousVSync=QualitySettings.vSyncCount;previousLimit=Application.targetFrameRate;}
  void MarkPerformanceImpact(string source)
  {
   if(performanceActive&&!performanceImpact.HasValue){performanceImpact=Time.time-began;performanceImpactSource=source;}
  }
  void PopulationPerformance(double wall,double sim)
  {
   int bodies=performanceBodies.Count(b=>b&&b.gameObject.activeInHierarchy),colliders=performanceColliders.Count(c=>c&&c.enabled&&c.gameObject.activeInHierarchy);
   state.ActiveTrackedBodies=bodies;state.ActiveTrackedColliders=colliders;
   performancePopulation.Add(new{wallSeconds=wall,simulatedSeconds=sim,activeTrackedRigidbodies=bodies,activeTrackedColliders=colliders,contacts=state.Contacts,detachedOrDestroyed=state.DetachedParts});
   if(scenario.ManualFinish&&performancePopulation.Count>FreeRunPopulationLimit){
    performancePopulation.RemoveRange(0,512);
    droppedPopulationSamples+=512;
   }
   nextPopulationWall=wall+.5;
  }
  void SamplePerformanceFrame()
  {
   if(!performanceActive)return;
   double wall=WallNow()-performanceEpoch,sim=Time.time-began;
   bool running=state.Phase=="Running"&&Time.timeScale>0;
   bool boundary=!running||previousScale<=0||previousRecording!=state.Recording||previousCapture!=Time.captureFramerate||previousFocus!=Application.isFocused||previousScale!=Time.timeScale||previousVSync!=QualitySettings.vSyncCount||previousLimit!=Application.targetFrameRate;
   // Do not count the partial frame in which Release was called or duplicate ticks.
   if(wall>previousWall&&Time.frameCount!=performanceLastFrame){
    if(performanceLastFrame>=0&&(running||previousScale>0))performanceFrames.Add(new PerformanceFrame{WallStart=previousWall,WallEnd=wall,SimStart=previousSim,SimEnd=sim,Frame=Time.frameCount,FixedSteps=performanceSteps,Recording=previousRecording,CaptureFps=previousCapture,Focused=previousFocus,TimeScale=previousScale,VSync=previousVSync,FrameLimit=previousLimit,Boundary=boundary});
    if(scenario.ManualFinish&&performanceFrames.Count>FreeRunFrameLimit){
     performanceFrames.RemoveRange(0,4096);
     droppedPerformanceFrames+=4096;
    }
    performanceLastFrame=Time.frameCount;performanceSteps=0;
    previousWall=wall;previousSim=sim;RememberPerformanceState();
    if(wall>=nextPopulationWall){PopulationPerformance(wall,sim);UpdatePerformanceState(wall);}
   }
  }
  int performanceLastFrame=-1;
  void UpdatePerformanceState(double wall)
  {
   int first=performanceFrames.Count;
   while(first>0&&performanceFrames[first-1].WallEnd>=wall-1)first--;
   var recent=performanceFrames.GetRange(first,performanceFrames.Count-first).Where(f=>!f.Boundary).ToArray();
   double seconds=recent.Sum(f=>f.WallEnd-f.WallStart);
   state.RealFps=seconds>0?recent.Length/seconds:0;
   var times=recent.Select(f=>f.Milliseconds).OrderBy(v=>v).ToArray();
   state.FrameTimeMs=times.Length>0?times.Average():0;state.FrameP95Ms=PerformanceStats.Percentile(times,.95);
   state.SimulationToWallRatio=seconds>0?recent.Sum(f=>f.SimEnd-f.SimStart)/seconds:0;
  }
  void FinishPerformance(){if(!performanceActive)return;SamplePerformanceFrame();performanceActive=false;}
  void WritePerformance()
  {
   if(takeDir==null||performanceFrames.Count==0)return;
   var csv=new StringBuilder("frame,wall_start_s,wall_end_s,sim_start_s,sim_end_s,frame_ms,fixed_steps,recording,capture_fps,focused,time_scale,vsync,frame_limit,boundary,window\n");
   foreach(var f in performanceFrames)csv.AppendLine(FormattableString.Invariant($"{f.Frame},{f.WallStart:R},{f.WallEnd:R},{f.SimStart:R},{f.SimEnd:R},{f.Milliseconds:R},{f.FixedSteps},{f.Recording},{f.CaptureFps},{f.Focused},{f.TimeScale},{f.VSync},{f.FrameLimit},{f.Boundary},{PerformanceStats.Window(f,performanceImpact)}"));
   File.WriteAllText(Path.Combine(takeDir,"frame-times.csv"),csv.ToString());
   if(captureSteps.Count>0)Atomic(Path.Combine(takeDir,"capture-steps.json"),captureSteps);
   var valid=performanceFrames.Where(f=>!f.Boundary).ToArray();
   Atomic(Path.Combine(takeDir,"performance-summary.json"),new{clock="Stopwatch monotonic / Update-to-Update wall intervals",observedWallSpanSeconds=previousWall,observedSimSpanSeconds=previousSim,impactTime=performanceImpact,impactSource=performanceImpactSource,droppedPerformanceFrames,droppedPopulationSamples,
    overall=PerformanceStats.Summary(valid),windows=performanceFrames.GroupBy(f=>PerformanceStats.Window(f,performanceImpact)).Select(g=>new{window=g.Key,stats=PerformanceStats.Summary(g)}).ToArray(),
    modes=valid.GroupBy(f=>new{f.Recording,f.CaptureFps,f.Focused,f.TimeScale,f.VSync,f.FrameLimit}).Select(g=>new{mode=g.Key,stats=PerformanceStats.Summary(g)}).ToArray(),
    population=performancePopulation,system=new{gpu=SystemInfo.graphicsDeviceName,cpu=SystemInfo.processorType,screenWidth=Screen.width,screenHeight=Screen.height,unity=Application.unityVersion},
    scope="Observed wall frame cadence, including rendering, waits, capture and OS scheduling; not isolated CPU/GPU/PhysX timing. Transition/pause intervals excluded from overall. Recording captureFramerate is not real FPS. Population tracks objects under original target parts, not all world or newly spawned debris. Windows use simulated seconds after first observed detonation/contact/damage. No automatic deletion or physics changes."});
  }
 }
}
