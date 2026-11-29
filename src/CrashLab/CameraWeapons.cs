using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace NuclearCrashLab {
 public sealed partial class NativeLab {
  sealed class ShellOption {public string Key,Name;public WeaponInfo Info;public Gun Source;}
  sealed class CameraGun {public string Key;public Gun Gun;public BulletSim Sim;}
  ShellOption[] shells=new ShellOption[0];readonly List<CameraGun> cameraGuns=new List<CameraGun>();readonly List<object> cameraShots=new List<object>();
  float nextCameraShell;GameObject cameraMuzzle;
  void ExportShells(){
   var options=new List<ShellOption>();
   foreach(var mount in Encyclopedia.Lookup.Values.OfType<WeaponMount>().Where(m=>m&&m.info&&m.info.gun)){
    var prefab=mount.prefab?mount.prefab:mount.info.weaponPrefab;var gun=prefab?prefab.GetComponentInChildren<Gun>(true):null;
    if(gun)options.Add(new ShellOption{Key=mount.jsonKey,Name=string.IsNullOrEmpty(mount.mountName)?mount.name:mount.mountName,Info=mount.info,Source=gun});
   }
   foreach(var info in Resources.FindObjectsOfTypeAll<WeaponInfo>().Where(i=>i&&i.gun&&i.weaponPrefab)){
    var gun=info.weaponPrefab.GetComponentInChildren<Gun>(true);if(gun&&!options.Any(o=>o.Info==info))options.Add(new ShellOption{Key="info:"+info.name,Name=string.IsNullOrEmpty(info.weaponName)?info.name:info.weaponName,Info=info,Source=gun});
   }
   foreach(var gun in Resources.FindObjectsOfTypeAll<Gun>().Where(g=>g&&g.info&&g.info.pierceDamage>0&&!g.info.missile)){
    var info=gun.info;if(!options.Any(o=>o.Info==info))options.Add(new ShellOption{Key="native:"+info.name,Name=string.IsNullOrEmpty(info.weaponName)?info.name:info.weaponName,Info=info,Source=gun});
   }
   shells=options.Where(o=>o.Source&&!(Get(o.Source,"guidedProjectile")as MissileDefinition)&&!o.Info.hideInDisplay&&!string.IsNullOrWhiteSpace(o.Name)&&o.Name.Any(char.IsLetterOrDigit)).GroupBy(o=>o.Key).Select(g=>g.First()).OrderBy(o=>o.Name).ToArray();
   if(!shells.Any(s=>s.Key==draft.ShellKey))draft.ShellKey=shells.FirstOrDefault()?.Key??"";
   Atomic(Path.Combine(root,"shells.json"),shells.Select(s=>new{s.Key,s.Name,s.Info.muzzleVelocity,s.Info.pierceDamage,s.Info.blastDamage}));
  }
  Unit NativeAttackOwner(){var owners=Object.FindObjectsOfType<Unit>().Where(u=>u&&u!=target&&!(u is Missile)&&u.NetworkHQ&&u.persistentID!=PersistentID.None);var owner=owners.FirstOrDefault(u=>u.NetworkHQ!=target.NetworkHQ);if(!owner)throw new Exception("No hostile native launch owner available");return owner;}
  void CheckCameraFire(){if(!ready||busy||state.Phase!="Running"||Time.timeScale<=0||!target)throw new Exception("Release/resume the prepared vehicle before firing from the camera");}
  void CheckCameraMuzzle(Vector3 point){if(owned.Where(p=>p).SelectMany(p=>p.GetComponentsInChildren<Collider>()).Any(c=>c&&c.enabled&&!c.isTrigger&&c.bounds.Contains(point)))throw new Exception("Move the camera outside the vehicle before firing");}
  int CameraBulletCount()=>cameraGuns.Where(g=>g.Sim).Sum(g=>(Get(g.Sim,"bullets")as ICollection)?.Count??0);
  void FireCameraShell(){
   CheckCameraFire();if(Time.unscaledTime<nextCameraShell)return;if(CameraBulletCount()>=64)throw new Exception("64 camera-fired shells are still active; wait for them to finish");
   var option=shells.FirstOrDefault(s=>s.Key==draft.ShellKey);if(option==null)throw new Exception("Select a native gun/ammunition in the Camera tab");
   var position=camera.transform.position+camera.transform.forward*3;CheckCameraMuzzle(position);
   var entry=cameraGuns.FirstOrDefault(g=>g.Key==option.Key&&g.Gun&&g.Sim);
   if(entry==null){
    var owner=NativeAttackOwner();var holder=new GameObject("Crash Lab native shell emitter");holder.SetActive(false);stageObjects.Add(holder);
    var gun=holder.AddComponent<Gun>();gun.info=option.Info;gun.attachedUnit=owner;
    foreach(var name in new[]{"impactEffectGround","impactEffectArmor","impactEffectWater","selfDestructEffect","tracerColor","tracerSize","bulletSelfDestruct","ForceServerAuthority"})Set(gun,name,Get(option.Source,name));
    Set(gun,"ForceServerAuthority",true);holder.SetActive(true);gun.enabled=false;Set(gun,"muzzleVelocity",option.Info.muzzleVelocity);var simulation=BulletSim.Create(owner,gun,null);stageObjects.Add(simulation.gameObject);
    entry=new CameraGun{Key=option.Key,Gun=gun,Sim=simulation};cameraGuns.Add(entry);
   }
   if(!cameraMuzzle){cameraMuzzle=new GameObject("Crash Lab camera muzzle");stageObjects.Add(cameraMuzzle);}
   cameraMuzzle.transform.SetPositionAndRotation(position,camera.transform.rotation);
   // Despite its inheritedVelocity parameter name, native Gun.SpawnBullet
   // supplies the complete world launch velocity to BulletSim.AddBullet.
   entry.Sim.AddBullet(cameraMuzzle.transform,camera.transform.forward*option.Info.muzzleVelocity,0,Mathf.Clamp(Convert.ToSingle(Get(entry.Gun,"bulletSelfDestruct")??8),.5f,20),true,Mathf.Max(.05f,Convert.ToSingle(Get(entry.Gun,"tracerSize")??.2f)),(Color)(Get(entry.Gun,"tracerColor")??Color.yellow),0,target);
   nextCameraShell=Time.unscaledTime+Mathf.Max(.03f,option.Info.fireInterval);state.CameraShells++;
   var global=cameraMuzzle.transform.GlobalPosition();cameraShots.Add(new{type="native-shell",time=Time.time-began,key=option.Key,position=new[]{global.x,global.y,global.z},direction=camera.transform.forward.ToString(),option.Info.muzzleVelocity,option.Info.pierceDamage,option.Info.blastDamage,visualOnly=Get(entry.Sim,"visualOnly"),ownerIsServer=entry.Gun.attachedUnit.IsServer,activeBullets=CameraBulletCount(),sightHits=Physics.RaycastAll(position,camera.transform.forward,2000,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore).OrderBy(h=>h.distance).Take(4).Select(h=>new{name=h.collider.name,distance=h.distance,part=h.collider.GetComponentInParent<UnitPart>()?.name}).ToArray()});
   Atomic(Path.Combine(takeDir,"camera-shots.json"),new{shots=cameraShots,nativeBallistics=true,nativeDamage=true});SaveState();
  }
  void ResetCameraWeapons(){foreach(var entry in cameraGuns){if(entry.Sim)Object.Destroy(entry.Sim.gameObject);if(entry.Gun)Object.Destroy(entry.Gun.gameObject);}cameraGuns.Clear();if(cameraMuzzle)Object.Destroy(cameraMuzzle);cameraMuzzle=null;cameraShots.Clear();state.CameraShells=0;nextCameraShell=0;}
 }
}
