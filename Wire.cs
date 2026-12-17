using System.Collections.Generic;
namespace VisorCam {
 internal static class Wire {
  public const int Side=256, Max=12288;
  public static int PayloadBytes(int length,int position)=>position<0||position>length?0:length-position;
  public static bool JpegOk(byte[] a){
   if(a==null || a.Length<25 || a.Length>Max || a[0]!=255 || a[1]!=216 || a[a.Length-2]!=255 || a[a.Length-1]!=217)return false;
   int p=2; bool sof=false;
   while(p+3<a.Length){
    if(a[p++]!=255)return false;
    while(p<a.Length && a[p]==255)p++;
    if(p+2>=a.Length)return false;
    int m=a[p++], n=(a[p]<<8)|a[p+1];
    if(n<2 || n>a.Length-p)return false;
    if(m==0xDA)return sof && p+n<a.Length;
    if(m>=0xC0 && m<=0xCF && m!=0xC4 && m!=0xCC){
     if(sof || m!=0xC0 || n!=17 || a[p+2]!=8 || a[p+7]!=3)return false;
     if(((a[p+3]<<8)|a[p+4])!=Side || ((a[p+5]<<8)|a[p+6])!=Side)return false;
     sof=true;
    }
    p+=n;
   }
   return false;
  }
 }
 internal sealed class FrameCadence {
  public const int Fps=30;
  public const float SendInterval=1f/Fps;
  bool pending;
  double due;
  float deadline;
  public void Start(float now){pending=false;due=now;deadline=now+8f;}
  public void Observe(float now,bool fresh){if(fresh){pending=true;deadline=now+3f;}}
  public bool Expired(float now)=>now>deadline;
  public bool Take(float now){
   if(!pending || now+.00005<due)return false;
   pending=false;due+=SendInterval;if(due<now)due=now+SendInterval;return true;
  }
 }

 internal sealed class FrameBudget {
  public const int BytesPerSecond=196608, TargetJpegBytes=6300;
  const double ByteBurst=Wire.Max*2, FrameBurst=4;
  double bytes=ByteBurst,frames=FrameBurst;
  float prev;
  bool started;
  public bool Allow(float now,int size) {
   if(size<1||size>Wire.Max+32)return false;
   if(started && now>prev){
    double elapsed=(double)now-prev;
    bytes=System.Math.Min(ByteBurst,bytes+elapsed*BytesPerSecond);
    frames=System.Math.Min(FrameBurst,frames+elapsed*FrameCadence.Fps);
   }
   if(!started||now>prev)prev=now;
   started=true;
   if(bytes<size || frames+.0001<1)return false;
   bytes-=size;frames-=1;return true;
  }
 }
 internal sealed class RateGate {
  readonly Dictionary<ulong,FrameBudget> limits=new Dictionary<ulong,FrameBudget>();
  public bool Allow(ulong id,float now,int size){
   if(!limits.TryGetValue(id,out var budget))limits.Add(id,budget=new FrameBudget());
   return budget.Allow(now,size);
  }
  public void Remove(ulong id)=>limits.Remove(id);
  public void Clear()=>limits.Clear();
 }
}
