using System;
using System.IO;
using System.Text.RegularExpressions;
using VisorCam;
class Test {
 static int passed;
 static void Check(bool ok,string name){if(!ok) throw new Exception("FAIL "+name); passed++; Console.WriteLine("PASS "+name);}
 static byte[] Frame(byte h, byte w) => new byte[] {255,216,255,192,0,17,8,0,h,0,w,3,1,17,0,2,17,0,3,17,0,255,218,0,2,255,217};
 static void Main(string[] args){
  // --- existing wire tests (unchanged) ---
  if(args.Length>0) Check(Wire.JpegOk(File.ReadAllBytes(args[0])),"real encoded JPEG fixture");
  Check(Wire.JpegOk(Frame(96,96)),"bounded square JPEG header");
  Check(!Wire.JpegOk(Frame(97,96)),"reject unexpected JPEG dimensions");
  Check(!Wire.JpegOk(new byte[]{255,216,255,192,255,255,255,217}),"reject truncated JPEG segment");
  Check(!Wire.JpegOk(new byte[8193]),"reject oversize payload");
  Check(!Wire.JpegOk(new byte[]{255,216,255,217}),"reject missing frame header");
  var gate = new RateGate();
  Check(gate.Allow(7,0) && !gate.Allow(7,0.10f) && gate.Allow(8,0.10f) && gate.Allow(7,0.25f),"per-sender rate limit");
  gate.Remove(7); Check(gate.Allow(7,0.26f),"clear state on disconnect");

  // --- F9 solo preview state tests ---
  var p=new PreviewLogic();
  Check(!p.RequestWebcam() && !p.WebcamOn,"webcam cannot start while preview is closed");
  Check(!p.TryOpen(false,false,false) && !p.Open,"preview requires a loaded local player");
  Check(!p.TryOpen(true,true,false),"preview refused while dead");
  Check(!p.TryOpen(true,false,true) && p.Reason.Contains("F7/F8"),"preview refused while F7/F8 network mode is active");
  Check(p.TryOpen(true,false,false) && p.Open,"solo preview opens with no peers and no network handshake");
  Check(p.Source==PreviewSource.Pattern && !p.WebcamOn,"preview opens on test pattern, webcam OFF by default");
  Check(p.RequestWebcam() && p.WebcamOn,"webcam turns ON only after explicit request");
  Check(!p.FocusLost(false) && p.WebcamOn && p.Open,"Alt+Tab / focus loss keeps webcam ON by default");
  Check(p.FocusLost(true) && !p.WebcamOn && p.Open,"optional StopOnFocusLoss=true releases webcam on focus loss");
  p.RequestWebcam();
  Check(p.ShouldClose(false,false),"leaving session triggers preview close");
  Check(p.ShouldClose(true,true),"player death triggers preview close");
  Check(!p.ShouldClose(true,false),"preview stays open in normal solo session");
  Check(p.Close() && !p.Open && !p.WebcamOn,"closing preview signals camera release");
  Check(!p.Close(),"second close has no camera to release");
  p.TryOpen(true,false,false);
  p.Turn(10,10); Check(p.Yaw==PreviewLogic.MaxYaw && p.Pitch==PreviewLogic.MaxPitch,"angle clamps within bounds");
  p.Turn(-1,-1); Check(p.Yaw==60 && p.Pitch==20,"angle steps by 15 degrees");
  p.Zoom(-10); Check(Math.Abs(p.Dist-PreviewLogic.MinDist)<1e-4f,"zoom in clamps to min distance");
  p.Zoom(20); Check(Math.Abs(p.Dist-PreviewLogic.MaxDist)<1e-4f,"zoom out clamps to max distance");
  p.ResetView(); Check(p.Yaw==0 && p.Pitch==0 && Math.Abs(p.Dist-PreviewLogic.DefaultDist)<1e-4f,"Home resets to front view and default distance");

  // --- static isolation & 0.3.0 guarantees on Plugin.cs ---
  string src=File.ReadAllText(FindPlugin());
  var blocks=Regex.Matches(src,@"// PREVIEW-BEGIN[^\r\n]*(.*?)// PREVIEW-END",RegexOptions.Singleline);
  Check(blocks.Count==2,"preview code is isolated inside PREVIEW blocks");
  string pv="";foreach(Match m in blocks)pv+=m.Groups[1].Value;
  pv=Regex.Replace(pv,@"//[^\r\n]*","");
  foreach(var bad in new[]{"Send(","Relay(","SendNamedMessage","EncodeToJPG","EncodeToPNG","File.","Microphone","ScreenCapture","ReadPixels","WriteAll","peers","CanSend","net.","GUI.Box("})
   Check(!pv.Contains(bad),"preview block contains no "+bad);
  string outside=Regex.Replace(src,@"// PREVIEW-BEGIN.*?// PREVIEW-END","",RegexOptions.Singleline);
  foreach(var shared in new[]{"previewCrop","previewWebcam","previewPixels"})
   Check(!Regex.IsMatch(outside,@"\b"+shared+@"\b"),"network path does not touch "+shared);
  var calls=Regex.Matches(src,@"StartPreviewWebcam\(\)");
  Check(calls.Count==3,"webcam start exists only in definition + F10 key + explicit UI button");
  Check(src.Contains("kb.f7Key.wasPressedThisFrame){if(Active)StopLocal(true);else StartCamera();}"),"F7 multiplayer handler unchanged");
  Check(src.Contains("kb.f8Key.wasPressedThisFrame){if(Active)StopLocal(true);else StartPattern();}"),"F8 multiplayer handler unchanged");
  Check(src.Contains("VisorCam Native FullVisor") && src.Contains("var R=h.rotation;") && src.Contains("1.1216f"),"native full-visor mesh & spine.004 fit active");
  Check(src.Contains("Application.runInBackground=true") && src.Contains("\"StopOnFocusLoss\",false"),"webcam stays alive on minimize / Alt+Tab");
  Check(src.Contains("SceneManager.sceneLoaded+=OnSceneLoaded") && src.Contains("DontDestroyOnLoad(go)"),"runner survives BepInEx_Manager scene-0 destruction");
  // A full-size geometric face must not collapse to a line or fold in texture space.
  var uvBlock=Regex.Match(src,@"rawUV\s*=\s*\{([^}]+)\}").Groups[1].Value;
  var triBlock=Regex.Match(src,@"tris\s*=\s*\{([^}]+)\}").Groups[1].Value;
  var uvTokens=Regex.Matches(uvBlock,@"-?\d+\.\d+");
  var triTokens=Regex.Matches(triBlock,@"\d+");
  Check(uvTokens.Count%2==0 && triTokens.Count%3==0 && uvTokens.Count>=68 && triTokens.Count>=117,"all visor vertices and faces have texture data");
  var uv=new double[uvTokens.Count];
  for(int i=0;i<uv.Length;i++) uv[i]=double.Parse(uvTokens[i].Value,System.Globalization.CultureInfo.InvariantCulture);
  int invalid=0;
  for(int i=0;i<triTokens.Count;i+=3){
   int a=2*int.Parse(triTokens[i].Value), b=2*int.Parse(triTokens[i+1].Value), c=2*int.Parse(triTokens[i+2].Value);
   double area=(uv[b]-uv[a])*(uv[c+1]-uv[a+1])-(uv[b+1]-uv[a+1])*(uv[c]-uv[a]);
   if(area>=-0.00001) invalid++;
  }
  Check(invalid==0,$"no collapsed or reversed visor UV faces ({invalid} invalid)");
  Check(Array.TrueForAll(uv,k=>k>=0.004 && k<=0.996),"visor sample coordinates stay inside the texture");

  // Probe the two gaps on each of three scan lines of the F9 camera.
  var points=Regex.Matches(Regex.Match(src,@"rawV\s*=\s*\{([^}]+)\}").Groups[1].Value,@"-?\d+\.\d+");
  var xyz=new double[points.Count];
  for(int i=0;i<xyz.Length;i++) xyz[i]=double.Parse(points[i].Value,System.Globalization.CultureInfo.InvariantCulture);
  int missing=0;
  foreach(double px in new[]{-0.1633333333,0.168})
   foreach(double py in new[]{0.0046,0.0184,0.0322}){
    bool covered=false;
    for(int i=0;i<triTokens.Count;i+=3){
     int a=3*int.Parse(triTokens[i].Value), b=3*int.Parse(triTokens[i+1].Value), c=3*int.Parse(triTokens[i+2].Value);
     double X(int n)=>(-.0015-xyz[n])/(.717-xyz[n+2]);
     double Y(int n)=>(xyz[n+1]-.243)/(.717-xyz[n+2]);
     double ux=X(b)-X(a), uy=Y(b)-Y(a), vx=X(c)-X(a), vy=Y(c)-Y(a);
     double wx=px-X(a), wy=py-Y(a), det=ux*vy-uy*vx;
     if(det>=-1e-8)continue;
     double u=(wx*vy-wy*vx)/det, v=(ux*wy-uy*wx)/det;
     if(u>=0 && v>=0 && u+v<=1){covered=true;break;}
    }
    if(!covered)missing++;
   }
  Check(missing==0,$"six F9 projection samples over the left/right visor gaps are covered ({missing} missing)");
  Check(src.Contains("previewBodySmr.sharedMaterials=smr.sharedMaterials") && !src.Contains("smr.sharedMaterials=") && !src.Contains("smr.material="),"preview copies current suit materials without writing to player renderer");

  double minX=double.PositiveInfinity,maxX=double.NegativeInfinity,minY=double.PositiveInfinity,maxY=double.NegativeInfinity;
  for(int n=0;n<xyz.Length;n+=3){
   double x=(-.0015-xyz[n])/(.717-xyz[n+2]), y=(xyz[n+1]-.243)/(.717-xyz[n+2]);
   minX=Math.Min(minX,x); maxX=Math.Max(maxX,x); minY=Math.Min(minY,y); maxY=Math.Max(maxY,y);
  }
  double scale=.99/Math.Max(maxX-minX,maxY-minY), worst=0;
  for(int n=0;n<xyz.Length;n+=3){
   int i=n/3*2;
   double x=(-.0015-xyz[n])/(.717-xyz[n+2]), y=(xyz[n+1]-.243)/(.717-xyz[n+2]);
   worst=Math.Max(worst,Math.Max(Math.Abs(uv[i]-(.5+(x-(minX+maxX)/2)*scale)),Math.Abs(uv[i+1]-(.5+(y-(minY+maxY)/2)*scale))));
  }
  Check(worst<.00002,$"same image scale at front projection on both axes including both wings (max {worst:F5})");

  Console.WriteLine($"ALL {passed} PASSED");
 }
 static string FindPlugin(){
  var d=new DirectoryInfo(AppContext.BaseDirectory);
  while(d!=null){var f=Path.Combine(d.FullName,"Plugin.cs");if(File.Exists(f))return f;d=d.Parent;}
  throw new FileNotFoundException("Plugin.cs");
 }
}
