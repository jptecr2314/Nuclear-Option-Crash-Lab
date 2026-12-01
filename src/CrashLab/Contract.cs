using System;
namespace NuclearCrashLab
{
 [Serializable] public class Scenario
 {
  public string VehicleKey="FastBomber1", Environment="Flat", CameraMode="Auto",DiagnosticMode="None";
  public float X=0,Z=-180,Altitude=100,Pitch=30,Yaw=0,Roll=0,SpeedKmh=220,Descent=35,Fuel=.3f,Throttle=0,TimeScale=1,ArenaSize=1200;
  public bool GearDown=false,EngineOn=false,Equip=false,Record=false;
  public float CameraX=125,CameraY=65,CameraZ=140;
  public float CameraSpeed=35,CameraSensitivity=.12f;
  public string ShellKey="";
  public bool ShowPrediction=true,AimAtTarget=false,AutoSlow=true;
  public float TargetX=0,TargetZ=0,SlowLead=.7f,SlowScale=.2f,SlowHold=.5f;
  public int LiveryIndex=-1;
  public string[] Weapons=null;
  public string MissileKey="";
  public string ContentModId="";
  public bool MissileEnabled=false,MissileAutomatic=true;
  public bool MissileFromGround,WaypointEnabled;
  public float WaypointX,WaypointZ=-3000,WaypointAltitude=1000;
  public bool MissilePrelaunchCue=true;
  public float MissileDelay=1,MissileDistance=800,MissileBearing=180,MissileElevation=0,MissileSpeedKmh=600;
  public int RecordWidth=2560,RecordHeight=1440,RecordFps=30;public float Duration=12;
  public bool ManualFinish;
  public Scenario Copy(){var copy=(Scenario)MemberwiseClone();if(Weapons!=null)copy.Weapons=(string[])Weapons.Clone();return copy;}
 }
 public class Command {public string Id,Action;public int Index;public Scenario Scenario;public Scenario[] Trials;public string ContentMode;public string[] ModIds;public float X,Y,Z;}
 public class EquipmentOption {public string Key,Name;public override string ToString()=>Name;}
 public class StationOptions {public string Name;public EquipmentOption[] Options;}
 public class VehicleOptions {public string Key;public EquipmentOption[] Liveries;public StationOptions[] Stations;}
 public class DamageEvent {public int Sequence,PartId,VideoFrame;public float Time,Hp,Pierce,Blast,Fire,Impact,Force;public string Type,Part,Source;}
 public class CatalogEntry {public string Key,Name,Kind,Code;public override string ToString(){return Name+"  ["+Key+"]";}}
 public class State
 {
  public string Phase="Starting",Message="",Vehicle="",Take="",RecordingFile="",LastError="";
  public bool NativePhysics=true,Recording,Paused;
  public float Elapsed,Speed,Altitude,MinHp=100,ImpactSpeed,MaxImpulse;
  public int Parts,DamagedParts,DetachedParts,Contacts,Frames,Pid;
  public double RealFps,FrameTimeMs,FrameP95Ms,SimulationToWallRatio;
  public int ActiveTrackedBodies,ActiveTrackedColliders;
  public int MissilesLaunched,MissileDetonations;public float MissileLaunchTime=-1,MissileClosestDistance=-1;
  public string MissileStatus="Disabled";
  public string FirstFailure="",FirstDamage="",BatchFolder="",Surface="",DiagnosticMode="None";
  public float FirstFailureTime=-1,FirstContactTime=-1,ImpactEta=-1,PredictedX,PredictedY,PredictedZ,CameraDistance;
  public bool SlowMotion,WaterEntry,PredictionAvailable;
  public int BatchIndex,BatchCount,DamageEvents,DiagnosticPrimitives;
  public int CameraShells;
  public float WaypointDistance=-1,CurrentG,PeakG;
  public bool WaypointReached;
  public string FinishReason="";
 }
}
