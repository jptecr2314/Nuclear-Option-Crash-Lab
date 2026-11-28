using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Diagnostics;
using BepInEx;
using BepInEx.Bootstrap;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace NuclearCrashLab {
 public sealed partial class NativeLab {
  const string LabPluginId="jp.nuclearoption.crashlab";
  sealed class ModNeed {public string Id,Version;}
  sealed class ModChoice {
   public string Id,Name,Version,Root;public string[] Files,Guids;public ModNeed[] Needs;public Dictionary<string,string> PluginVersions;
  }
  sealed class ProfileSession {
   public string Owner=LabPluginId,Mode,OriginalBepInEx,Session,Output,Profile,Executable,ParentSession;
   public int ParentPid,Width,Height;public bool Fullscreen;public string[] Requested,Packages;
  }
  sealed class ProfileBuild {public ProfileSession Request;public string Manifest;}
  ModChoice[] availableMods=new ModChoice[0];readonly HashSet<string> chosenMods=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  Task<ProfileBuild> profileBuild;ProfileSession contentSession;bool choosingMods;string profileStatus="";
  Vector2 modScroll;bool returningToGame;
  static bool Under(string path,string directory)=>Path.GetFullPath(path).StartsWith(Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
  static string Relative(string parent,string path)=>Path.GetFullPath(path).Substring(Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar).Length+1);
  static IEnumerable<string> PlainFiles(string directory){
   foreach(var file in Directory.GetFiles(directory)){if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new IOException("A mod file is a link: "+file);yield return file;}
   foreach(var sub in Directory.GetDirectories(directory)){if((File.GetAttributes(sub)&FileAttributes.ReparsePoint)!=0)throw new IOException("A mod folder is a link: "+sub);foreach(var file in PlainFiles(sub))yield return file;}
  }
  void ReadContentSession(){
   string supplied=Environment.GetEnvironmentVariable("NO_CRASH_CONTENT_SESSION");
   string expected=Path.Combine(Paths.BepInExRootPath,"crashlab-session.json");
   if(string.IsNullOrEmpty(supplied)||!string.Equals(Path.GetFullPath(supplied),Path.GetFullPath(expected),StringComparison.OrdinalIgnoreCase))return;
   var request=JsonConvert.DeserializeObject<ProfileSession>(File.ReadAllText(expected));
   if(request==null||request.Owner!=LabPluginId||!string.Equals(Path.GetFullPath(request.Profile),Path.GetFullPath(Paths.BepInExRootPath),StringComparison.OrdinalIgnoreCase))throw new IOException("Invalid Crash Lab content session");
   contentSession=request;
  }
  void SaveRuntimeProfile(){
   Atomic(Path.Combine(root,"runtime-profile.json"),new{mode=contentSession?.Mode??"AllEnabled",bepInExRoot=Paths.BepInExRootPath,
    pluginPath=Paths.PluginPath,plugins=Chainloader.PluginInfos.Values.Select(p=>new{id=p.Metadata.GUID,name=p.Metadata.Name,version=p.Metadata.Version.ToString(),location=p.Location}).ToArray()});
  }
  IEnumerator AutoOpenContentSession(){
   float deadline=Time.realtimeSinceStartup+180;
   while(Time.realtimeSinceStartup<deadline){
    var menu=UnityEngine.Object.FindObjectOfType<MainMenu>();
    if(GameManager.gameState==GameState.Menu&&menu&&MainMenu.State==MainMenu.LoadingState.Loaded)break;
    yield return new WaitForSecondsRealtime(.25f);
   }
   yield return new WaitForSecondsRealtime(.5f);
   UIAction(OpenIntegratedLab);
  }
  void RefreshModChoices(){
   var files=PlainFiles(Paths.PluginPath).ToArray();
   var metadata=files.Where(f=>Path.GetFileName(f).Equals("meta.json",StringComparison.OrdinalIgnoreCase)).Select(f=>new{Root=Path.GetDirectoryName(f),Data=JObject.Parse(File.ReadAllText(f))}).Where(m=>!string.IsNullOrEmpty((string)m.Data["id"])).ToArray();
   var plugins=Chainloader.PluginInfos.Values.Where(p=>p.Metadata.GUID!=LabPluginId&&Under(p.Location,Paths.PluginPath)).ToArray();
   var groups=plugins.GroupBy(p=>metadata.Where(m=>Under(p.Location,m.Root)).OrderByDescending(m=>m.Root.Length).Select(m=>m.Root).FirstOrDefault()??(Path.GetDirectoryName(p.Location)==Paths.PluginPath?p.Location:Path.GetDirectoryName(p.Location))).ToList();
   var choices=new List<ModChoice>();
   foreach(var group in groups){
    var meta=metadata.FirstOrDefault(m=>string.Equals(m.Root,group.Key,StringComparison.OrdinalIgnoreCase));
    bool single=File.Exists(group.Key);
    var payload=single?new[]{group.Key}:files.Where(f=>Under(f,group.Key)&&!metadata.Any(m=>m.Root.Length>group.Key.Length&&Under(m.Root,group.Key)&&Under(f,m.Root))).ToArray();
    var needs=new List<ModNeed>();
    if(meta!=null){
     var artifact=meta.Data["artifact"] as JObject;
     foreach(var dep in artifact?["dependencies"] as JArray??new JArray())if(!string.IsNullOrEmpty((string)dep["id"]))needs.Add(new ModNeed{Id=(string)dep["id"],Version=(string)dep["version"]});
     var extend=artifact?["extends"] as JObject;if(extend!=null&&!string.IsNullOrEmpty((string)extend["id"]))needs.Add(new ModNeed{Id=(string)extend["id"],Version=(string)extend["version"]});
    }
    foreach(var plugin in group)foreach(var dep in plugin.Dependencies)if((dep.Flags&BepInDependency.DependencyFlags.HardDependency)!=0)needs.Add(new ModNeed{Id=dep.DependencyGUID,Version=dep.MinimumVersion?.ToString()});
    choices.Add(new ModChoice{Id=(string)meta?.Data["id"]??group.First().Metadata.GUID,Name=string.Join(" / ",group.Select(p=>p.Metadata.Name).Distinct()),Version=(string)(meta?.Data["artifact"] as JObject)?["version"]??group.First().Metadata.Version.ToString(),Root=group.Key,Files=payload,Guids=group.Select(p=>p.Metadata.GUID).ToArray(),Needs=needs.ToArray(),PluginVersions=group.ToDictionary(p=>p.Metadata.GUID,p=>p.Metadata.Version.ToString(),StringComparer.OrdinalIgnoreCase)});
   }
   // Blueprint-only packages can be enabled without a BepInPlugin class.
   foreach(var meta in metadata.Where(m=>(string)m.Data["id"]!=LabPluginId&&!choices.Any(c=>c.Root==m.Root))){
    var payload=files.Where(f=>Under(f,meta.Root)&&!metadata.Any(n=>n.Root.Length>meta.Root.Length&&Under(n.Root,meta.Root)&&Under(f,n.Root))).ToArray();
    if(!payload.Any(f=>f.EndsWith(".nobp",StringComparison.OrdinalIgnoreCase)))continue;
    var artifact=meta.Data["artifact"] as JObject;var needs=new List<ModNeed>();foreach(var dep in artifact?["dependencies"] as JArray??new JArray())needs.Add(new ModNeed{Id=(string)dep["id"],Version=(string)dep["version"]});
    var extend=artifact?["extends"] as JObject;if(extend?["id"]!=null)needs.Add(new ModNeed{Id=(string)extend["id"],Version=(string)extend["version"]});
    choices.Add(new ModChoice{Id=(string)meta.Data["id"],Name=(string)meta.Data["displayName"]??(string)meta.Data["id"],Version=(string)artifact?["version"]??"0.0",Root=meta.Root,Files=payload,Guids=new string[0],Needs=needs.ToArray()});
   }
   availableMods=choices.OrderBy(c=>c.Name,StringComparer.OrdinalIgnoreCase).ToArray();
   chosenMods.RemoveWhere(id=>!availableMods.Any(c=>c.Id==id));
  }
  ModChoice[] ResolveChoices(string[] ids){
   var selected=new Dictionary<string,ModChoice>(StringComparer.OrdinalIgnoreCase);
   Action<string,string> add=null;add=(id,minimum)=>{
    var matches=availableMods.Where(c=>c.Id.Equals(id,StringComparison.OrdinalIgnoreCase)||c.Guids.Contains(id,StringComparer.OrdinalIgnoreCase)).ToArray();
    if(matches.Length!=1)throw new InvalidOperationException("Required enabled mod is missing or ambiguous: "+id);
    var mod=matches[0];
    string foundVersion=mod.PluginVersions!=null&&mod.PluginVersions.TryGetValue(id,out var pluginVersion)?pluginVersion:mod.Version;
    if(!string.IsNullOrWhiteSpace(minimum)&&Version.TryParse(minimum.Split('-')[0],out var min)&&Version.TryParse(foundVersion.Split('-')[0],out var actual)&&actual<min)throw new InvalidOperationException(mod.Name+" requires version "+minimum+" or newer");
    if(selected.ContainsKey(mod.Id))return;selected.Add(mod.Id,mod);foreach(var need in mod.Needs)if(!string.IsNullOrEmpty(need.Id)&&need.Id!=LabPluginId)add(need.Id,need.Version);
   };
   foreach(var id in ids)add(id,null);return selected.Values.OrderBy(c=>c.Id,StringComparer.OrdinalIgnoreCase).ToArray();
  }
  void BeginContentProfile(string mode,string[] ids){
   if(contentSession!=null)throw new InvalidOperationException("Return to the normal game before changing mods");
   if(labActive||GameManager.gameState!=GameState.Menu||profileBuild!=null)throw new InvalidOperationException("A laboratory session is already active or starting");
   if(mode!="Vanilla"&&mode!="Selected")throw new InvalidOperationException("Unknown content mode");
   if(mode=="Selected")RefreshModChoices();if(mode=="Selected"&&(ids==null||ids.Length==0))throw new InvalidOperationException("Select at least one mod");
   var selected=mode=="Vanilla"?new ModChoice[0]:ResolveChoices(ids);
   string profile=Path.Combine(outputRoot,"Profiles",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8),"BepInEx");
   if(Under(profile,Paths.BepInExRootPath))throw new IOException("Choose a results folder outside BepInEx before creating a content profile");
   var request=new ProfileSession{Mode=mode,OriginalBepInEx=Paths.BepInExRootPath,Output=outputRoot,Profile=profile,Executable=Paths.ExecutablePath,Session=Path.Combine(Path.GetDirectoryName(profile),"Session"),ParentPid=System.Diagnostics.Process.GetCurrentProcess().Id,ParentSession=IsPrivateProfile?root:null,Requested=ids??new string[0],Packages=selected.Select(c=>c.Id).ToArray(),Width=Screen.width,Height=Screen.height,Fullscreen=Screen.fullScreen};
   string core=Paths.BepInExAssemblyDirectory,config=Paths.ConfigPath,pluginRoot=Paths.PluginPath,ownDll=GetType().Assembly.Location;
   profileStatus="Preparing "+(mode=="Vanilla"?"a session without mods":selected.Length+" selected mods and dependencies")+"...";
   profileBuild=Task.Run(()=>BuildContentProfile(request,selected,core,config,pluginRoot,ownDll));
  }
  static ProfileBuild BuildContentProfile(ProfileSession request,ModChoice[] selected,string core,string config,string pluginRoot,string ownDll){
   if(Directory.Exists(request.Profile))throw new IOException("The new profile folder already exists");
   Directory.CreateDirectory(request.Profile);Directory.CreateDirectory(request.Session);
   foreach(var file in PlainFiles(core)){string dest=Path.Combine(request.Profile,"core",Relative(core,file));Directory.CreateDirectory(Path.GetDirectoryName(dest));File.Copy(file,dest);}
   if(Directory.Exists(config))foreach(var file in PlainFiles(config)){string dest=Path.Combine(request.Profile,"config",Relative(config,file));Directory.CreateDirectory(Path.GetDirectoryName(dest));File.Copy(file,dest);}
   var payload=new HashSet<string>(selected.SelectMany(c=>c.Files),StringComparer.OrdinalIgnoreCase);
   // Include referenced helper assemblies for loose DLL installs, but never an
   // unrelated plugin just because it happens to share the plugins directory.
   var dlls=selected.Length==0?new string[0]:PlainFiles(pluginRoot).Where(f=>f.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)).ToArray();
   var libraries=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);
   foreach(var file in dlls){try{using(var asm=Mono.Cecil.AssemblyDefinition.ReadAssembly(file)){string name=asm.Name.Name;if(!libraries.ContainsKey(name))libraries[name]=new List<string>();libraries[name].Add(file);}}catch(BadImageFormatException){}}
   var queue=new Queue<string>(payload.Where(f=>f.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)));var examined=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   while(queue.Count>0){string file=queue.Dequeue();if(!examined.Add(file))continue;using(var asm=Mono.Cecil.AssemblyDefinition.ReadAssembly(file))foreach(var reference in asm.MainModule.AssemblyReferences){
    if(!libraries.TryGetValue(reference.Name,out var candidates)||candidates.Any(payload.Contains))continue;
    if(candidates.Count!=1)throw new IOException("Ambiguous helper assembly: "+reference.Name);
    string library=candidates[0];using(var dep=Mono.Cecil.AssemblyDefinition.ReadAssembly(library))if(dep.MainModule.Types.Any(t=>t.CustomAttributes.Any(a=>a.AttributeType.FullName=="BepInEx.BepInPlugin")))throw new IOException("Select the required plugin package for "+reference.Name);
    payload.Add(library);queue.Enqueue(library);
   }}
   foreach(var file in payload){if(!Under(file,pluginRoot)||(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new IOException("Mod payload is outside the source plugins folder");string dest=Path.Combine(request.Profile,"plugins",Relative(pluginRoot,file));Directory.CreateDirectory(Path.GetDirectoryName(dest));File.Copy(file,dest);}
   string own=Path.Combine(request.Profile,"plugins",LabPluginId,"NativeCrashLab.dll");Directory.CreateDirectory(Path.GetDirectoryName(own));File.Copy(ownDll,own,true);
   string manifest=Path.Combine(request.Profile,"crashlab-session.json");Atomic(manifest,request);
   Atomic(Path.Combine(request.Session,"content-profile.json"),new{request.Mode,request.Requested,request.Packages,request.Profile,sourcePlugins=pluginRoot,files=payload.Select(f=>new{path=Relative(pluginRoot,f),sha256=Hash(f)}).ToArray(),pluginSha256=Hash(ownDll),gameFilesCopied=false});
   return new ProfileBuild{Request=request,Manifest=manifest};
  }
  // Quoting follows Windows CommandLineToArgvW backslash/quote rules.
  static string Arg(string value){return "\""+System.Text.RegularExpressions.Regex.Replace(value,@"(\\*)""",m=>m.Groups[1].Value+m.Groups[1].Value+"\\\"").TrimEnd('\\')+new string('\\',value.Reverse().TakeWhile(c=>c=='\\').Count()*2)+"\"";}
  System.Diagnostics.Process StartProfileProcess(string bepRoot,string log,ProfileBuild build=null){
   var si=new ProcessStartInfo(Paths.ExecutablePath){WorkingDirectory=Paths.GameRootPath,UseShellExecute=false};
   var window=build?.Request??contentSession;
   si.Arguments="--doorstop-target-assembly "+Arg(Path.Combine(bepRoot,"core","BepInEx.Preloader.dll"))+" -logFile "+Arg(log)+" -screen-fullscreen "+(window.Fullscreen?"1":"0")+" -screen-width "+window.Width+" -screen-height "+window.Height;
   // Doorstop 4.5 sets DISABLE and INITIALIZED in the running process itself.
   // Retire those inherited lifecycle markers only in the new process; leave
   // the installed INI, loader policy and source process environment intact.
   foreach(var key in si.EnvironmentVariables.Keys.Cast<string>().Where(k=>k.StartsWith("NO_CRASH_",StringComparison.OrdinalIgnoreCase)||new[]{"DOORSTOP_DISABLE","DOORSTOP_INITIALIZED","DOORSTOP_INVOKE_DLL_PATH","DOORSTOP_PROCESS_PATH","DOORSTOP_MANAGED_FOLDER_DIR","DOORSTOP_DLL_SEARCH_DIRS","DOORSTOP_MONO_LIB_PATH"}.Contains(k)).ToArray())si.EnvironmentVariables.Remove(key);
   if(build!=null)si.EnvironmentVariables["NO_CRASH_CONTENT_SESSION"]=build.Manifest;
   else if(contentSession!=null&&!string.IsNullOrEmpty(contentSession.ParentSession)&&IsPrivateProfile)si.EnvironmentVariables["NO_CRASH_ROOT"]=contentSession.ParentSession;
   return System.Diagnostics.Process.Start(si);
  }
  void UpdateContentProfile(){
   if(profileBuild==null||!profileBuild.IsCompleted)return;
   var completed=profileBuild;profileBuild=null;
   if(GameManager.gameState!=GameState.Menu||labActive){profileStatus="";uiMessage="Return to the main menu before starting a content profile.";return;}
   if(completed.IsFaulted){profileStatus="";uiMessage=completed.Exception.GetBaseException().Message;Logger.LogError(completed.Exception.GetBaseException());return;}
   try{var build=completed.Result;var child=StartProfileProcess(build.Request.Profile,Path.Combine(build.Request.Session,"Player.log"),build);if(child==null)throw new IOException("The isolated game did not start");Atomic(Path.Combine(root,"profile-launch.json"),new{pid=child.Id,session=build.Request.Session,profile=build.Request.Profile,mode=build.Request.Mode,packages=build.Request.Packages,pluginSha256=Hash(GetType().Assembly.Location)});Application.Quit();}
   catch(Exception e){uiMessage=e.Message;profileStatus="";Logger.LogError(e);}
  }
  void ReturnFromContentProfile(){
   if(contentSession==null||returningToGame)return;returningToGame=true;
   try{string log=Path.Combine(contentSession.Session,"return-Player.log");var process=StartProfileProcess(contentSession.OriginalBepInEx,log);if(process==null)throw new IOException("The normal game did not start");Atomic(Path.Combine(contentSession.Session,"return-launch.json"),new{pid=process.Id,originalBepInEx=contentSession.OriginalBepInEx});Application.Quit();}
   catch{returningToGame=false;throw;}
  }
  void DrawContentModes(){
   if(contentSession!=null){GUILayout.Label("This isolated session uses "+(contentSession.Mode=="Vanilla"?"no gameplay mods.":"your selected mods and dependencies."));if(GUILayout.Button("Open laboratory"))UIAction(OpenIntegratedLab);if(GUILayout.Button("Return to normal game"))UIAction(ReturnFromContentProfile);return;}
   GUILayout.Label("Choose which mods the laboratory loads.");
   GUI.enabled=profileBuild==null&&!closing&&GameManager.gameState==GameState.Menu;
   if(GUILayout.Button("Start without mods",GUILayout.Height(34)))UIAction(()=>BeginContentProfile("Vanilla",new string[0]));
   if(GUILayout.Button("Choose specific mods",GUILayout.Height(34)))UIAction(()=>{RefreshModChoices();choosingMods=!choosingMods;});
   if(GUILayout.Button("Start with all enabled mods",GUILayout.Height(34)))UIAction(OpenIntegratedLab);
   if(choosingMods){
    modScroll=GUILayout.BeginScrollView(modScroll,GUILayout.Height(220));
    var toggleStyle=new GUIStyle(GUI.skin.toggle){wordWrap=true};
    foreach(var mod in availableMods){bool before=chosenMods.Contains(mod.Id);bool after=GUILayout.Toggle(before,new GUIContent(mod.Name+"  "+mod.Version,mod.Id),toggleStyle,GUILayout.Width(panelRect.width-60));if(after)chosenMods.Add(mod.Id);else chosenMods.Remove(mod.Id);}
    GUILayout.EndScrollView();GUILayout.Label("Required dependencies are included automatically.");
    GUI.enabled=GUI.enabled&&chosenMods.Count>0;if(GUILayout.Button("Start with selected mods ("+chosenMods.Count+")",GUILayout.Height(30)))UIAction(()=>BeginContentProfile("Selected",chosenMods.ToArray()));
   }
   GUI.enabled=true;
   if(profileBuild!=null)GUILayout.Label(profileStatus);
   GUILayout.Label("Without mods / specific mods restart the game into an isolated profile. Ending that laboratory restores the normal game. The all-mods option starts here.");
  }
 }
}
