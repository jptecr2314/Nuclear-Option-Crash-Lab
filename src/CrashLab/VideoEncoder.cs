using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Collections.Concurrent;

namespace NuclearCrashLab {
 // Bounded producer queue: the Unity thread never writes to an encoder pipe.
 // A saturated encoder stops the recording explicitly instead of silently
 // dropping frames or changing the aircraft physics to hide a stall.
 internal sealed class VideoEncoder:IDisposable {
  readonly Process process;readonly Thread worker;
  readonly BlockingCollection<byte[]> frames=new BlockingCollection<byte[]>(3);
  readonly ConcurrentQueue<byte[]> free=new ConcurrentQueue<byte[]>();
  readonly int byteCount;volatile string error;int written;bool completed;
  public string Error=>error;public int WrittenFrames=>Volatile.Read(ref written);
  public VideoEncoder(string executable,string file,int width,int height,int fps){
   byteCount=width*height*3;for(int i=0;i<5;i++)free.Enqueue(new byte[byteCount]);
   var start=new ProcessStartInfo(executable,"-y -hide_banner -loglevel error -f rawvideo -pixel_format rgb24 -video_size "+width+"x"+height+" -framerate "+fps+" -i pipe:0 -an -vf vflip -c:v libx264 -preset ultrafast -crf 20 -pix_fmt yuv420p \""+file+"\""){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,RedirectStandardInput=true,RedirectStandardError=true};
   process=Process.Start(start);process.ErrorDataReceived+=(s,e)=>{if(!string.IsNullOrWhiteSpace(e.Data))error=e.Data;};process.BeginErrorReadLine();
   worker=new Thread(WriteLoop){IsBackground=true,Name="Crash Lab video writer"};worker.Start();
  }
  public byte[] Rent(){if(error!=null)throw new IOException("Video encoder failed: "+error);if(!free.TryDequeue(out var buffer))throw new IOException("Video encoder cannot keep up. Lower the recording resolution or frame rate.");return buffer;}
  public void Enqueue(byte[] buffer){if(completed||error!=null||!frames.TryAdd(buffer)){free.Enqueue(buffer);throw new IOException("Video encoder queue is full or stopped. Recording stopped without dropping frames.");}}
  void WriteLoop(){try{foreach(var frame in frames.GetConsumingEnumerable()){process.StandardInput.BaseStream.Write(frame,0,byteCount);Interlocked.Increment(ref written);free.Enqueue(frame);}process.StandardInput.Close();}catch(Exception e){error=e.Message;try{process.StandardInput.Close();}catch{}}}
  public void Complete(){if(completed)return;completed=true;frames.CompleteAdding();if(!worker.Join(15000)){error="Video encoder did not drain within 15 seconds";try{process.Kill();}catch{}}if(!process.WaitForExit(15000)){error="Video encoder did not exit";try{process.Kill();}catch{}}else if(process.ExitCode!=0&&error==null)error="Encoder exited with "+process.ExitCode;}
  public void Dispose(){Complete();process.Dispose();frames.Dispose();}
 }
}
