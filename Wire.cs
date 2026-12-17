using System.Collections.Generic;
namespace VisorCam {
 internal static class Wire {
  public const int Side=96, Max=5800;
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
 internal sealed class RateGate {
  readonly Dictionary<ulong,float> last=new Dictionary<ulong,float>();
  public bool Allow(ulong id,float now){if(last.TryGetValue(id,out var t)&&now-t<0.19f)return false;last[id]=now;return true;}
  public void Remove(ulong id)=>last.Remove(id);
  public void Clear()=>last.Clear();
 }
}
