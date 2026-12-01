param([switch]$PluginOnly,[string]$OutputPath='',[string]$GamePath='C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option',[string]$CompilerPath='')
$ErrorActionPreference='Stop'
$taskRoot=Resolve-Path (Join-Path $PSScriptRoot '../..')
$taskGame=(Resolve-Path -LiteralPath $GamePath).Path
$taskManaged=Join-Path $taskGame 'NuclearOption_Data/Managed'
$taskBuild=Join-Path $taskRoot 'artifacts/build'
if(!$OutputPath){$OutputPath=Join-Path $taskRoot 'artifacts/package'}
$taskDelivery=$OutputPath
New-Item -ItemType Directory -Force -Path $taskBuild,$taskDelivery | Out-Null
$taskRefs=@('mscorlib.dll','netstandard.dll','System.dll','System.Core.dll','Assembly-CSharp.dll','UnityEngine.dll','UnityEngine.CoreModule.dll','UnityEngine.PhysicsModule.dll','UnityEngine.AudioModule.dll','UnityEngine.TerrainPhysicsModule.dll','UnityEngine.ImageConversionModule.dll','UnityEngine.InputLegacyModule.dll','UnityEngine.IMGUIModule.dll','UnityEngine.JSONSerializeModule.dll','UnityEngine.ScreenCaptureModule.dll','UnityEngine.UIModule.dll','UnityEngine.UI.dll','Mirage.dll','Newtonsoft.Json.dll') | ForEach-Object {Join-Path $taskManaged $_}
$taskRefs+=@('BepInEx.dll','0Harmony.dll','Mono.Cecil.dll') | ForEach-Object {Join-Path $taskGame ('BepInEx/core/'+$_)}
$taskRefs+=@('Unity.RenderPipelines.Core.Runtime.dll','Unity.RenderPipelines.Universal.Runtime.dll','UniTask.dll','Unity.TextMeshPro.dll','Unity.InputSystem.dll')|ForEach-Object {Join-Path $taskManaged $_}
$taskArgs=@('/nologo','/target:library','/langversion:latest','/nostdlib+','/deterministic+',('/out:'+(Join-Path $taskBuild 'NativeCrashLab.dll')))
$taskArgs+=$taskRefs|ForEach-Object {'/reference:'+$_}
$taskArgs+=@((Join-Path $taskRoot 'src/CrashLab/Contract.cs'),(Join-Path $taskRoot 'src/CrashLab/NativeLab.cs'),(Join-Path $taskRoot 'src/CrashLab/NativeFeatures.cs'),(Join-Path $taskRoot 'src/CrashLab/NativeMissiles.cs'))
$taskArgs+=(Join-Path $taskRoot 'src/CrashLab/NativeTracking.cs')
$taskArgs+=(Join-Path $taskRoot 'src/CrashLab/PerformanceTelemetry.cs'),(Join-Path $taskRoot 'src/CrashLab/NativePerformance.cs')
$taskArgs+=@('InGameHost.cs','TrialSetup.cs','TrialTimeline.cs','InGamePanel.cs','MainMenuButton.cs','ModProfiles.cs','CameraControls.cs','CameraWeapons.cs','CapturePipeline.cs','VideoEncoder.cs','AssemblyInfo.cs')|ForEach-Object {Join-Path $taskRoot ('src/CrashLab/'+$_)}
$taskArgs+=('/resource:'+(Join-Path $taskRoot 'packaging/crash-lab/Mission.json')+',NuclearCrashLab.Mission.json')
if(!$CompilerPath){$CompilerPath=Join-Path $taskRoot '.deps/compiler/tasks/net472/csc.exe'}
& $CompilerPath @taskArgs
if($LASTEXITCODE -ne 0){throw 'Native Crash Lab build failed'}
Copy-Item -LiteralPath (Join-Path $taskBuild 'NativeCrashLab.dll') -Destination $taskDelivery -Force
Get-FileHash -LiteralPath (Join-Path $taskDelivery 'NativeCrashLab.dll')
