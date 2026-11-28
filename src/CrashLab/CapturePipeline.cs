using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object=UnityEngine.Object;

namespace NuclearCrashLab {
 // Product-owned equivalent of the verified native diagnostic capture path.
 // Never changes a shared volume, lighting, materials, or the user's exposure.
 internal sealed class CapturePipeline:IDisposable {
  readonly Camera camera,source;readonly UniversalAdditionalCameraData data;
  static readonly FieldInfo exposureField=typeof(ExposureController).GetField("colorAdjustments",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
  static readonly FieldInfo rendererField=typeof(UniversalAdditionalCameraData).GetField("m_RendererIndex",BindingFlags.Instance|BindingFlags.NonPublic);
  Texture2D pixels;float exposure;string toneMode,exposureSource;bool neutral;
  public CapturePipeline(Camera camera,Camera source){
   this.camera=camera;this.source=source;camera.CopyFrom(source);camera.enabled=false;camera.targetTexture=null;camera.rect=new Rect(0,0,1,1);
   camera.stereoTargetEye=StereoTargetEyeMask.None;camera.allowHDR=true;camera.allowMSAA=false;camera.ResetProjectionMatrix();
   data=camera.GetUniversalAdditionalCameraData();var native=source.GetComponent<UniversalAdditionalCameraData>();
   if(!native||rendererField==null)throw new InvalidOperationException("The native camera renderer contract is unavailable");
   data.renderType=CameraRenderType.Base;data.renderShadows=native.renderShadows;data.volumeLayerMask=native.volumeLayerMask;data.volumeTrigger=camera.transform;
   data.requiresColorOption=CameraOverrideOption.On;data.requiresDepthOption=CameraOverrideOption.On;data.renderPostProcessing=true;data.stopNaN=true;
   data.antialiasing=AntialiasingMode.FastApproximateAntialiasing;data.SetRenderer((int)rendererField.GetValue(native));
   camera.SetVolumeFrameworkUpdateMode(VolumeFrameworkUpdateMode.ViaScripting);Refresh();
  }
  public void Refresh(){
   camera.UpdateVolumeStack(data);var stack=data.volumeStack;if(stack==null)throw new InvalidOperationException("The laboratory camera volume stack is unavailable");
   var native=exposureField?.GetValue(null)as ColorAdjustments;var colors=stack.GetComponent<ColorAdjustments>();
   if(native!=null){colors.active=native.active;colors.postExposure.Override(native.postExposure.value);exposureSource="native adapted ExposureController";}else exposureSource="native volume stack";
   exposure=colors.postExposure.value;var tone=stack.GetComponent<Tonemapping>();neutral=tone.mode.value==TonemappingMode.None;
   if(neutral){tone.active=true;tone.mode.Override(TonemappingMode.Neutral);}toneMode=tone.mode.value.ToString();
  }
  public RenderTexture CreateTarget(int width,int height){
   var target=new RenderTexture(width,height,24,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){antiAliasing=1,name="Crash Lab HDR working target"};
   if(!target.Create())throw new InvalidOperationException("Could not allocate the HDR capture target");return target;
  }
  public Texture2D Readback(RenderTexture target){
   if(target.format!=RenderTextureFormat.ARGBHalf&&target.format!=RenderTextureFormat.ARGBFloat)throw new InvalidOperationException("An HDR working target is required before SDR conversion");
   if(!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline)||!pipeline.supportsHDR)throw new InvalidOperationException("The current native rendering preset does not support HDR capture");
   var oldTarget=camera.targetTexture;var oldActive=RenderTexture.active;var oldStack=VolumeManager.instance.stack;bool oldSrgb=GL.sRGBWrite;RenderTexture sdr=null;
   var native=exposureField?.GetValue(null)as ColorAdjustments;string before=native?JsonUtility.ToJson(native):null;
   try{
    Refresh();camera.aspect=(float)target.width/target.height;camera.ResetProjectionMatrix();camera.targetTexture=target;camera.Render();
    sdr=RenderTexture.GetTemporary(target.width,target.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
    GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;Graphics.Blit(target,sdr);RenderTexture.active=sdr;
    if(!pixels||pixels.width!=target.width||pixels.height!=target.height){if(pixels)Object.Destroy(pixels);pixels=new Texture2D(target.width,target.height,TextureFormat.RGB24,false,false);}
    pixels.ReadPixels(new Rect(0,0,target.width,target.height),0,0);pixels.Apply(false);
    if(native&&JsonUtility.ToJson(native)!=before)throw new InvalidOperationException("Native exposure changed during capture");return pixels;
   }finally{camera.targetTexture=oldTarget;RenderTexture.active=oldActive;VolumeManager.instance.stack=oldStack;GL.sRGBWrite=oldSrgb;if(sdr)RenderTexture.ReleaseTemporary(sdr);}
  }
  public object Metadata(RenderTexture target)=>new{sourceCamera=source?source.name:"unloaded",hdr=camera.allowHDR,postProcessing=data.renderPostProcessing,exposureEV=exposure,exposureSource,tonemapping=toneMode,neutralSDRFallback=neutral,targetFormat=target.format.ToString(),targetSRGB=target.sRGB,hdrWorkingTarget=true,outputFormat="ARGB32",outputSRGB=true,workingSpace=QualitySettings.activeColorSpace.ToString(),width=target.width,height=target.height,conversionOrder="HDR scene -> HDR post/tonemapping -> SDR sRGB readback",privateVolumeStack=true,nativeProfileUnmodified=true};
  public void Dispose(){if(camera&&data)camera.DestroyVolumeStack(data);if(pixels)Object.Destroy(pixels);pixels=null;}
 }
}
