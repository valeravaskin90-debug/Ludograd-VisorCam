namespace VisorCam {
 // Pure state for the local F9 preview. No Unity, no network: easy to unit test.
 internal enum PreviewSource { Off, Pattern, Webcam }
 internal sealed class PreviewLogic {
  public const int Step=15, MaxYaw=75, MaxPitch=35;
  public const float DefaultDist=0.52f, MinDist=0.34f, MaxDist=1.10f, DistStep=0.08f;
  public bool Open { get; private set; }
  public PreviewSource Source { get; private set; }
  public bool WebcamOn => Source==PreviewSource.Webcam;
  public string Reason { get; private set; } = "";
  public int Yaw { get; private set; }
  public int Pitch { get; private set; }
  public float Dist { get; private set; } = DefaultDist;
  // Only the local player is required. Deliberately takes no peer / network handshake argument.
  public bool TryOpen(bool hasLocalPlayer,bool playerDead,bool networkModeActive){
   if(Open)return true;
   if(!hasLocalPlayer){Reason="Сначала загрузись на корабль";return false;}
   if(playerDead){Reason="Недоступно, пока персонаж мёртв";return false;}
   if(networkModeActive){Reason="Сначала выключи сетевой режим F7/F8";return false;}
   Open=true;Source=PreviewSource.Pattern;Yaw=0;Pitch=0;Dist=DefaultDist;Reason="";return true;
  }
  // Returns true when a webcam was running and must be released.
  public bool Close(){bool cam=WebcamOn;Open=false;Source=PreviewSource.Off;return cam;}
  // Webcam only starts from an explicit user action and only inside an open preview.
  public bool RequestWebcam(){if(!Open)return false;Source=PreviewSource.Webcam;Reason="";return true;}
  // Returns true when a webcam was running and must be released.
  public bool WebcamOff(string why){bool cam=WebcamOn;if(Open)Source=PreviewSource.Pattern;Reason=why??"";return cam;}
  // By user request, losing focus / Alt+Tab keeps webcam alive unless StopOnFocusLoss is explicitly opted in.
  public bool FocusLost(bool stopOnFocusLoss)=>stopOnFocusLoss?WebcamOff("Камера ВЫКЛ: потеря фокуса"):false;
  public bool ShouldClose(bool hasLocalPlayer,bool playerDead)=>Open && (!hasLocalPlayer || playerDead);
  public void Turn(int yawSteps,int pitchSteps){Yaw=Clamp(Yaw+yawSteps*Step,MaxYaw);Pitch=Clamp(Pitch+pitchSteps*Step,MaxPitch);}
  public void Zoom(int steps){float d=Dist+steps*DistStep;Dist=d<MinDist?MinDist:(d>MaxDist?MaxDist:d);}
  public void ResetView(){Yaw=0;Pitch=0;Dist=DefaultDist;}
  static int Clamp(int v,int m)=>v<-m?-m:(v>m?m:v);
 }
}
