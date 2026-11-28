using System;
using System.Collections.Generic;
using System.Linq;

namespace NuclearCrashLab
{
 // Pure aggregation: timestamps come from a monotonic wall clock, never Unity deltaTime.
 public sealed class PerformanceFrame
 {
  public double WallStart,WallEnd,SimStart,SimEnd;
  public int Frame,FixedSteps,CaptureFps,VSync,FrameLimit;
  public float TimeScale;
  public bool Recording,Focused,Boundary;
  public double Milliseconds=>(WallEnd-WallStart)*1000;
 }
 public static class PerformanceStats
 {
  public static double Percentile(double[] sorted,double fraction)
  {
   if(sorted.Length==0)return 0;
   double position=(sorted.Length-1)*fraction;int lo=(int)position,hi=Math.Min(lo+1,sorted.Length-1);
   return sorted[lo]+(sorted[hi]-sorted[lo])*(position-lo);
  }
  public static string Window(PerformanceFrame frame,double? impact)
  {
   if(frame.Boundary)return "state-transition";
   if(!impact.HasValue)return "no-impact-observed";
   double start=frame.SimStart-impact.Value,end=frame.SimEnd-impact.Value;
   if(end<=0)return "before-impact";
   if(start<0)return "impact-transition";
   if(start<2&&end>2||start<10&&end>10)return "window-transition";
   return end<=2?"after-0-2s":end<=10?"debris-2-10s":"debris-10s-plus";
  }
  public static object Summary(IEnumerable<PerformanceFrame> input)
  {
   var frames=input.ToArray();var times=frames.Select(f=>f.Milliseconds).OrderBy(v=>v).ToArray();
   double wall=frames.Sum(f=>f.WallEnd-f.WallStart),sim=frames.Sum(f=>f.SimEnd-f.SimStart);
   return new{frames=frames.Length,wallSeconds=wall,simulatedSeconds=sim,
    realFps=wall>0?(double?)(frames.Length/wall):null,simulationToWallRatio=wall>0?(double?)(sim/wall):null,
    medianMs=Percentile(times,.5),p95Ms=Percentile(times,.95),p99Ms=Percentile(times,.99),maxMs=times.Length>0?times.Last():0,
    fixedSteps=frames.Sum(f=>f.FixedSteps)};
  }
 }
}
