using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using UnityEngine;
using Object=UnityEngine.Object;

namespace NuclearCrashLab
{
 public sealed partial class NativeLab
 {
  sealed class PartWatch {public UnitPart Part;public string Name;public int Id;public float InitialHp;public bool Gone,Detached;public Renderer[] Visuals;public Collider[] Hulls;}
  readonly List<PartWatch> watches=new List<PartWatch>();
  readonly List<DamageEvent> damageEvents=new List<DamageEvent>();
  readonly List<object> startupStages=new List<object>();
  StreamWriter eventLog;LineRenderer predictionLine,impactMark,aimMark;
  float lastContact=-1,slowStart;bool slowUsed,batchActive,batchCancel;string lastLoadingPhase;float phaseStart;
  Bounds initialBounds;Vector3 predictedPoint;readonly RaycastHit[] predictionHits=new RaycastHit[128];
  void ProtectCamera()
  {
   if(!camera)throw new Exception("The laboratory camera is unavailable");
  }
  void DisableNativeHUDUpdates()
  {
   foreach(string typeName in new[]{"CombatHUD","HeadMountedDisplay","DynamicMap"}){var type=Find(typeName);if(type!=null)foreach(var component in Object.FindObjectsOfType(type).OfType<Behaviour>()){if(!hiddenBehaviours.ContainsKey(component))hiddenBehaviours[component]=component.enabled;component.enabled=false;}}
   foreach(var canvas in Object.FindObjectsOfType<Canvas>()){if(!hiddenCanvases.ContainsKey(canvas))hiddenCanvases[canvas]=canvas.enabled;canvas.enabled=false;}
  }
  void LoadingStage(string name)
  {
   if(name==lastLoadingPhase)return;
   if(lastLoadingPhase!=null)startupStages.Add(new{phase=lastLoadingPhase,seconds=Time.realtimeSinceStartup-phaseStart});
   lastLoadingPhase=name;phaseStart=Time.realtimeSinceStartup;
   Atomic(Path.Combine(root,"startup-profile.json"),new{stages=startupStages,active=name,elapsedSeconds=Time.realtimeSinceStartup,scope="Observed game/mod loading phases, not individual plugin CPU times"});
  }
  void ExportEquipment()
  {
   var result=new List<VehicleOptions>();
   foreach(var definition in Encyclopedia.Lookup.Values.OfType<AircraftDefinition>().Where(d=>d&&d.unitPrefab).GroupBy(d=>d.jsonKey).Select(g=>g.First()))
   {
    var aircraft=definition.unitPrefab.GetComponent<Aircraft>();if(!aircraft)continue;
    var paints=new List<EquipmentOption>{new EquipmentOption{Key="-1",Name="Default / native faction paint"}};
    if(definition.aircraftParameters!=null)for(int i=0;i<definition.aircraftParameters.liveries.Count;i++)paints.Add(new EquipmentOption{Key=i.ToString(),Name=definition.aircraftParameters.liveries[i].name});
    result.Add(new VehicleOptions{Key=definition.jsonKey,Liveries=paints.ToArray(),Stations=aircraft.weaponManager.hardpointSets.Select((set,index)=>new StationOptions{Name=string.IsNullOrEmpty(set.name)?"Station "+(index+1):set.name,Options=new[]{new EquipmentOption{Key="",Name="Empty"}}.Concat(set.weaponOptions.Where(w=>w).GroupBy(w=>w.jsonKey).Select(g=>g.First()).Select(w=>new EquipmentOption{Key=w.jsonKey,Name=w.name})).ToArray()}).ToArray()});
   }
   Atomic(Path.Combine(root,"equipment.json"),result);
  }
  void StartObservation()
  {
   eventLog?.Dispose();eventLog=new StreamWriter(Path.Combine(takeDir,"events.csv"));eventLog.WriteLine("sequence,time_s,video_frame,type,part_id,part,hp,pierce,blast,fire,impact,force,source");
   damageEvents.Clear();watches.Clear();lastContact=-1;slowUsed=false;state.SlowMotion=false;state.FirstFailure="";state.FirstDamage="";state.FirstFailureTime=-1;state.FirstContactTime=-1;state.WaterEntry=false;state.DamageEvents=0;state.PredictionAvailable=false;state.ImpactEta=-1;state.DiagnosticPrimitives=0;state.CameraDistance=0;
   initialBounds=new Bounds(target.transform.position,Vector3.one);
   foreach(var part in owned){
    var watch=new PartWatch{Part=part,Name=part.name,Id=part.GetInstanceID(),InitialHp=part.hitPoints,Visuals=part.GetComponentsInChildren<Renderer>().Where(r=>(r is MeshRenderer||r is SkinnedMeshRenderer)&&r.GetComponentInParent<UnitPart>()==part).ToArray(),Hulls=part.GetComponentsInChildren<Collider>().Where(c=>c.GetComponentInParent<UnitPart>()==part).ToArray()};watches.Add(watch);
    foreach(var collider in watch.Hulls)if(collider.enabled&&!collider.isTrigger)initialBounds.Encapsulate(collider.bounds);foreach(var visual in watch.Visuals)if(visual.enabled&&visual.bounds.size.magnitude<400)initialBounds.Encapsulate(visual.bounds);
    var captured=part;part.onApplyDamage+=damage=>Observe(()=>NativeDamage(captured,damage));part.onPartDetached+=p=>Observe(()=>Event(p,"detached",p.hitPoints<Convert.ToSingle(Get(p,"integrityThreshold")??0)?"native detach; integrity below threshold":"native detach event"));part.onJointBroken+=p=>Observe(()=>Event(p,"joint-break","native UnitPart.onJointBroken"));
   }
   Atomic(Path.Combine(takeDir,"configuration.json"),new{scenario.LiveryIndex,scenario.Weapons,scenario.Equip,initialHp=watches.Select(w=>new{w.Id,w.Name,w.InitialHp}),colliderBoundsSize=initialBounds.size.ToString(),nativeDamageObserversOnly=true});
  }
  void Observe(Action action){try{action();}catch(Exception e){Logger.LogWarning("Lab observation failed: "+e.Message);}}
  void NativeDamage(UnitPart part,UnitPart.OnApplyDamage damage)
  {
   if(state.Phase!="Running")return;
   var e=Event(part,"damage","native UnitPart.onApplyDamage");if(e==null)return;
   e.Pierce=damage.pierceDamage;e.Blast=damage.blastDamage;e.Fire=damage.fireDamage;e.Impact=damage.impactDamage;
   // CSV is emitted here after native damage channels are available.
   FlushEvent(e);
  }
  DamageEvent Event(UnitPart part,string type,string source,float force=0)
  {
   if(state.Phase!="Running")return null;
   var watch=watches.FirstOrDefault(w=>ReferenceEquals(w.Part,part));if(watch==null)return null;
   if(type=="damage"||type=="first-contact"||type=="water-entry"||type=="joint-break"||type=="detached")MarkPerformanceImpact(type);
   var e=new DamageEvent{Sequence=damageEvents.Count+1,Time=Time.time-began,VideoFrame=state.Frames,PartId=watch.Id,Part=watch.Name,Type=type,Hp=part?part.hitPoints:0,Source=source,Force=force};damageEvents.Add(e);state.DamageEvents=damageEvents.Count;
   if(type=="first-contact")AddTimelineOnce(type,watch.Name,source);
   if(type=="water-entry")AddTimelineOnce(type,watch.Name,source);
   if(type=="damage")AddTimelineOnce("first-damage",watch.Name,source);
   if(type=="joint-break")AddTimelineOnce("first-joint-break",watch.Name,source);
   if(type=="detached"){
    watch.Detached=true;
    AddTimelineOnce("first-detachment",watch.Name,source);
   }
   if(type=="damage"&&state.FirstDamage=="")state.FirstDamage=e.Part;
   if((type=="detached"||type=="joint-break"||type=="destroyed")&&state.FirstFailure==""){state.FirstFailure=e.Part;state.FirstFailureTime=e.Time;Atomic(Path.Combine(takeDir,"first-failure.json"),e);}
   if(type!="damage")FlushEvent(e);return e;
  }
  void FlushEvent(DamageEvent e){eventLog?.WriteLine(FormattableString.Invariant($"{e.Sequence},{e.Time},{e.VideoFrame},{e.Type},{e.PartId},{Csv(e.Part)},{e.Hp},{e.Pierce},{e.Blast},{e.Fire},{e.Impact},{e.Force},{Csv(e.Source)}"));}
  static string Csv(string s)=>"\""+(s??"").Replace("\"","\"\"")+"\"";
  void FixedUpdate()
  {
   if(!ready||state.Phase!="Running")return;
   SampleAircraftLoad();
   if(performanceActive)performanceSteps++;
   Observe(()=>{SampleObservedParts();
    if(scenario.Environment=="NativeWater"&&!state.WaterEntry&&owned.Any(p=>p&&p.transform.position.y<=Datum.LocalSeaY)){state.WaterEntry=true;if(state.FirstContactTime<0)state.FirstContactTime=Time.time-began;Event(owned.FirstOrDefault(p=>p),"water-entry","Observed crossing of native sea datum; not a collider contact");}
   });
  }
  void UpdateFeatures()
  {
   UpdatePrediction();state.DiagnosticMode=scenario.DiagnosticMode;
   if(state.Phase=="Running"&&scenario.AutoSlow&&Time.timeScale>0){
    if(!slowUsed&&((state.PredictionAvailable&&state.ImpactEta<=scenario.SlowLead)||state.FirstContactTime>=0)){
     slowUsed=true;slowStart=Time.time;state.SlowMotion=true;Time.timeScale=Mathf.Min(scenario.TimeScale,scenario.SlowScale);
     Event(owned.FirstOrDefault(p=>p),"slow-start","Lab playback time scale; native fixedDeltaTime unchanged");
    }
    if(state.SlowMotion&&((state.FirstContactTime>=0&&Time.time-began-state.FirstContactTime>=scenario.SlowHold)||Time.time-slowStart>scenario.SlowLead+scenario.SlowHold+2)){
     state.SlowMotion=false;Time.timeScale=scenario.TimeScale;Event(owned.FirstOrDefault(p=>p),"slow-end","Lab playback time scale restored");
    }
   }
   eventLog?.Flush();contacts?.Flush();
  }
  float FlightTime(float height,float vertical)
  {
   float g=-Physics.gravity.y;if(g<.001f)return vertical<0?height/-vertical:-1;return (vertical+Mathf.Sqrt(vertical*vertical+2*g*Mathf.Max(0,height)))/g;
  }
  void AimLaunch()
  {
   if(!scenario.AimAtTarget)return;var velocity=Velocity();float t=FlightTime(scenario.Altitude,velocity.y);if(t<0)throw new Exception("No ballistic crossing for the selected target");scenario.X=scenario.TargetX-velocity.x*t;scenario.Z=scenario.TargetZ-velocity.z*t;
  }
  LineRenderer Line(string name,Color color)
  {
   var go=new GameObject(name);go.transform.SetParent(arena.transform,false);var line=go.AddComponent<LineRenderer>();var material=new Material(Shader.Find("Sprites/Default")??Shader.Find("Universal Render Pipeline/Unlit"));stageObjects.Add(material);line.sharedMaterial=material;line.startColor=line.endColor=color;line.startWidth=line.endWidth=.2f;line.useWorldSpace=true;line.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;return line;
  }
  void UpdatePrediction()
  {
   if(!arena)return;if(!predictionLine){predictionLine=Line("Estimated ballistic trajectory",Color.cyan);impactMark=Line("Estimated first surface",Color.cyan);aimMark=Line("Requested ground target",Color.yellow);}
   predictionLine.enabled=impactMark.enabled=aimMark.enabled=scenario.ShowPrediction&&state.Phase!="Complete";
   if(!target){state.PredictionAvailable=false;return;}
   var body=target.GetComponent<Rigidbody>();if(!body)body=owned.Where(p=>p&&p.rb).Select(p=>p.rb).FirstOrDefault();if(!body)return;
   Vector3 start=body.position,velocity=body.velocity,previous=start;var path=new List<Vector3>{start};bool found=false;float hitTime=-1;Vector3 hitPoint=Vector3.zero;
   float maxTime=Mathf.Min(30,Mathf.Max(3,FlightTime(start.y-arena.transform.position.y,velocity.y)+1));
   for(int i=1;i<=60;i++){
    float t=maxTime*i/60;Vector3 point=start+velocity*t+.5f*Physics.gravity*t*t;Vector3 segment=point-previous;
    int n=Physics.RaycastNonAlloc(previous,segment.normalized,predictionHits,segment.magnitude,~0,QueryTriggerInteraction.Ignore);float nearest=float.MaxValue;
    for(int h=0;h<n;h++){var hit=predictionHits[h];var owner=hit.collider.GetComponentInParent<UnitPart>();if(owner&&watches.Any(w=>ReferenceEquals(w.Part,owner)))continue;if(hit.distance<nearest){nearest=hit.distance;hitPoint=hit.point;found=true;hitTime=t-maxTime/60+maxTime/60*hit.distance/Mathf.Max(.001f,segment.magnitude);}}
    if(scenario.Environment=="NativeWater"&&previous.y>=Datum.LocalSeaY&&point.y<=Datum.LocalSeaY){float f=(previous.y-Datum.LocalSeaY)/(previous.y-point.y);hitPoint=Vector3.Lerp(previous,point,f);hitTime=t-maxTime/60+maxTime/60*f;found=true;}
    path.Add(found?hitPoint:point);if(found)break;previous=point;
   }
   predictionLine.positionCount=path.Count;predictionLine.SetPositions(path.ToArray());state.PredictionAvailable=found;state.ImpactEta=found?hitTime:-1;
   if(found){predictedPoint=hitPoint;Vector3 local=hitPoint-arena.transform.position;state.PredictedX=local.x;state.PredictedY=local.y;state.PredictedZ=local.z;Mark(impactMark,hitPoint+Vector3.up*.1f,3);}
   impactMark.enabled&=found;Mark(aimMark,arena.transform.position+new Vector3(scenario.TargetX,.1f,scenario.TargetZ),4);
  }
  static void Mark(LineRenderer line,Vector3 point,float size){line.positionCount=5;line.SetPositions(new[]{point-Vector3.right*size,point+Vector3.right*size,point,point-Vector3.forward*size,point+Vector3.forward*size});}
  void AutoCamera()
  {
   var parts=owned.Where(p=>p&&p.rb).ToArray();var bounds=new Bounds(target?target.transform.position:arena.transform.position+Vector3.up*5,Vector3.one);bool has=false;
   foreach(var part in parts){Vector3 pos=part.transform.position;if((pos-arena.transform.position).sqrMagnitude>2000*2000)continue;if(!has){bounds=new Bounds(pos,Vector3.one);has=true;}else bounds.Encapsulate(pos);}
   if(state.FirstContactTime<0){bounds.size=Vector3.Max(bounds.size,initialBounds.size);}
   float radius=Mathf.Max(8,bounds.extents.magnitude);float vertical=camera.fieldOfView*Mathf.Deg2Rad/2;float horizontal=Mathf.Atan(Mathf.Tan(vertical)*camera.aspect);float distance=radius/Mathf.Sin(Mathf.Min(vertical,horizontal))*1.2f;
   Vector3 direction=new Vector3(scenario.CameraX,scenario.CameraY,scenario.CameraZ);if(direction.sqrMagnitude<1)direction=new Vector3(1,.55f,1);direction.Normalize();camera.transform.position=bounds.center+direction*distance;camera.transform.LookAt(bounds.center,Vector3.up);state.CameraDistance=distance;
  }
  Vector3 NativeSurface()
  {
   var runways=Object.FindObjectsOfType<Airbase>().SelectMany(a=>a.runways??Array.Empty<Airbase.Runway>()).Where(r=>r.Start&&r.End&&!(Get(r,"rb")as Rigidbody)).ToArray();
   if(scenario.Environment=="NativeRunway"){
    var runway=runways.OrderBy(r=>(r.Start.position-reference.transform.position).sqrMagnitude).FirstOrDefault();if(runway==null)throw new Exception("No native land runway is available in this mission");
    state.Surface="Native runway: "+(Get(runway,"name")??runway.Start.name);return (runway.Start.position+runway.End.position)/2+Vector3.up*.05f;
   }
   if(scenario.Environment=="NativeWater"){
    for(int radius=1000;radius<=9000;radius+=1000)for(int angle=0;angle<8;angle++){
     Vector3 point=reference.transform.position+Quaternion.Euler(0,angle*45,0)*Vector3.forward*radius;point.y=Datum.LocalSeaY;
     // Cast from above the land, never from inside a coastal terrain mesh.
     if(!Physics.Raycast(point+Vector3.up*2500,Vector3.down,2515,~0,QueryTriggerInteraction.Ignore)){state.Surface="Native sea datum and native water response";return point;}
    }throw new Exception("No open native water surface found near the reference airbase");
   }
   for(int radius=200;radius<=3000;radius+=200)for(int angle=0;angle<8;angle++){
    Vector3 above=reference.transform.position+Quaternion.Euler(0,angle*45,0)*Vector3.forward*radius+Vector3.up*2000;
    var hits=Physics.RaycastAll(above,Vector3.down,4000,~0,QueryTriggerInteraction.Ignore).Where(h=>h.normal.y>.65f&&h.point.y>Datum.LocalSeaY+1&&!h.collider.GetComponentInParent<UnitPart>()&&!h.collider.attachedRigidbody).OrderByDescending(h=>h.point.y).ToArray();
    if(hits.Length>0&&(hits[0].collider is TerrainCollider||hits[0].collider.name.IndexOf("terrain",StringComparison.OrdinalIgnoreCase)>=0)){state.Surface="Native terrain collider: "+hits[0].collider.name;return hits[0].point+Vector3.up*.05f;}
   }throw new Exception("No native static ground surface found near the reference airbase");
  }
  void ValidateBatch(Scenario[] trials)
  {
   if(trials==null||trials.Length==0||trials.Length>25)throw new Exception("A batch must contain 1 to 25 trials");
   foreach(var trial in trials){
    if(trial==null||trial.ManualFinish)throw new InvalidOperationException("Batch runs require a timed scenario");
    Validate(trial);
   }
  }
  IEnumerator Batch(Scenario[] trials)
  {
   batchActive=true;batchCancel=false;state.BatchCount=trials.Length;state.BatchIndex=0;string folder=Path.Combine(outputRoot,"Batches",DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,6));Directory.CreateDirectory(folder);state.BatchFolder=Path.GetFullPath(folder);var results=new List<object>();
   bool completed=false;try{
    for(int i=0;i<trials.Length&&!batchCancel;i++){
     state.BatchIndex=i+1;scenario=trials[i].Copy();var preparation=Prepare(false);while(preparation.MoveNext())yield return preparation.Current;
     if(batchCancel){state.Phase="Cancelled";Time.timeScale=0;WriteSummary();break;}Release();while(state.Phase=="Running"&&!batchCancel)yield return new WaitForSecondsRealtime(.1f);if(!batchCancel&&state.Phase!="Complete")throw new Exception("Native trial did not complete");
     results.Add(new{scenario=scenario.Copy(),state=JsonConvert.DeserializeObject<State>(JsonConvert.SerializeObject(state))});Atomic(Path.Combine(folder,"batch.json"),new{status=batchCancel?"Cancelled":"Running",completed=results.Count,total=trials.Length,results});
    }completed=!batchCancel&&results.Count==trials.Length;
   }finally{batchActive=false;Atomic(Path.Combine(folder,"batch.json"),new{status=batchCancel?"Cancelled":completed?"Complete":"Failed",completed=results.Count,total=trials.Length,results});SaveState();}
  }
  void DiagnosticGUI()
  {
   if(overlay){GUI.color=Color.white;GUI.Box(new Rect(Screen.width-490,18,470,76),"Wall-clock performance");GUI.Label(new Rect(Screen.width-480,40,450,44),string.Format(System.Globalization.CultureInfo.InvariantCulture,"{0:F1} real FPS | {1:F2} ms | p95 {2:F2} ms\nSim/wall {3:F2}x | Recording {4} | Capture {5} fps",state.RealFps,state.FrameTimeMs,state.FrameP95Ms,state.SimulationToWallRatio,state.Recording,Time.captureFramerate));}
   if(!camera||scenario.DiagnosticMode=="None")return;int drawn=0;
   foreach(var watch in watches){var part=watch.Part;if(!part)continue;var projected=camera.WorldToScreenPoint(part.transform.position);if(projected.z<=0)continue;
    Color color=part.IsDetached()?Color.red:Color.Lerp(Color.red,Color.green,Mathf.Clamp01(part.hitPoints/Mathf.Max(1,watch.InitialHp)));
    if(scenario.DiagnosticMode=="Health"){GUI.color=color;GUI.Label(new Rect(projected.x,Screen.height-projected.y,240,24),watch.Name+"  "+part.hitPoints.ToString("F0",CultureInfo.InvariantCulture));drawn++;}
    else if(scenario.DiagnosticMode=="Colliders")foreach(var collider in watch.Hulls.Where(c=>c&&c.enabled&&!c.isTrigger)){
     var box=collider as BoxCollider;var corners=new Vector3[8];for(int i=0;i<8;i++){Vector3 sign=new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1);corners[i]=box?box.transform.TransformPoint(box.center+Vector3.Scale(box.size*.5f,sign)):collider.bounds.center+Vector3.Scale(collider.bounds.extents,sign);}
     for(int i=0;i<8;i++)foreach(int bit in new[]{1,2,4})if((i&bit)==0)ScreenLine(corners[i],corners[i|bit],color);drawn++;
    }
    else if(scenario.DiagnosticMode=="Joints")foreach(var joint in part.GetComponents<Joint>()){Vector3 start=joint.transform.TransformPoint(joint.anchor),end=joint.connectedBody?joint.connectedBody.transform.TransformPoint(joint.connectedAnchor):joint.connectedAnchor;ScreenLine(part.transform.position,start,Color.cyan);ScreenLine(start,end,Color.yellow);var pos=camera.WorldToScreenPoint(start);if(pos.z>0){GUI.color=Color.yellow;GUI.Label(new Rect(pos.x,Screen.height-pos.y,250,24),watch.Name+" | "+joint.breakForce.ToString("G3",CultureInfo.InvariantCulture)+" N");}drawn++;}
    if(drawn>600)break;
   }GUI.color=Color.white;state.DiagnosticPrimitives=drawn;
  }
  void ScreenLine(Vector3 a,Vector3 b,Color color)
  {
   Vector3 sa=camera.WorldToScreenPoint(a),sb=camera.WorldToScreenPoint(b);if(sa.z<=0||sb.z<=0)return;Vector2 start=new Vector2(sa.x,Screen.height-sa.y),end=new Vector2(sb.x,Screen.height-sb.y);var old=GUI.matrix;GUI.color=color;GUIUtility.RotateAroundPivot(Mathf.Atan2(end.y-start.y,end.x-start.x)*Mathf.Rad2Deg,start);GUI.DrawTexture(new Rect(start.x,start.y,Vector2.Distance(start,end),1.5f),Texture2D.whiteTexture);GUI.matrix=old;
  }
 }
}
