using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using GameNetcodeStuff;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace VisorCam {
[BepInPlugin("ludograd.visorcam.lab","LUDOGRAD VisorCam","0.3.7")]
public sealed class Plugin : BaseUnityPlugin {
 static ManualLogSource SLog;
 static ConfigEntry<string> SDevice;
 static ConfigEntry<float> SFineX,SFineY,SFineZ,SScaleX,SScaleY,SCropZoom;
 static ConfigEntry<bool> SMirror,SStopOnFocusLoss;
 static Runner ActiveRunner;
 static bool Hooked;

 void Awake(){
   SLog=Logger;
   Application.runInBackground=true;
   SDevice=Config.Bind("Camera","Device","","Exact device name; empty uses first camera.");
   SMirror=Config.Bind("Camera","Mirror",false,"Mirror the horizontal image.");
   SCropZoom=Config.Bind("Camera","CropZoom",1.25f,"Face zoom inside visor (1.0 = full square frame, 1.25..2.0 = tighter face fill).");
   SStopOnFocusLoss=Config.Bind("Camera","StopOnFocusLoss",false,"Turn webcam off when Alt+Tab / minimizing game (false = keep webcam active).");
   SFineX=Config.Bind("VisorFull","FineOffsetX",0f,"Fine offset right (meters) from native spine.004 visor mesh.");
   SFineY=Config.Bind("VisorFull","FineOffsetY",0f,"Fine offset up (meters) from native spine.004 visor mesh.");
   SFineZ=Config.Bind("VisorFull","FineOffsetZ",0f,"Fine offset forward (meters) from native spine.004 visor mesh.");
   SScaleX=Config.Bind("VisorFull","ScaleX",1f,"Width multiplier on native visor mesh.");
   SScaleY=Config.Bind("VisorFull","ScaleY",1f,"Height multiplier on native visor mesh.");
   if(!Hooked){
     Hooked=true;
     SceneManager.sceneLoaded+=OnSceneLoaded;
   }
   Logger.LogInfo("VisorCam 0.3.7 loaded; webcam remains off. Full-visor mesh + borderless F9 + background run active.");
   if(SceneManager.GetActiveScene().isLoaded)EnsureRunner(SceneManager.GetActiveScene().name);
 }
 static void OnSceneLoaded(Scene scene,LoadSceneMode mode)=>EnsureRunner(scene.name);
 static void EnsureRunner(string sceneName){
   Application.runInBackground=true;
   if(ActiveRunner!=null)return;
   var go=new GameObject("Ludograd.VisorCam.Runner");
   DontDestroyOnLoad(go);
   ActiveRunner=go.AddComponent<Runner>();
   ActiveRunner.Setup(SLog,SDevice,SMirror,SCropZoom,SStopOnFocusLoss,SFineX,SFineY,SFineZ,SScaleX,SScaleY);
   SLog?.LogInfo($"VisorCam runner spawned in scene '{sceneName}' (DontDestroyOnLoad active).");
 }
}

internal sealed class Runner : MonoBehaviour {
 const string Channel="Ludograd.VisorCam/2";
 const byte Hello=1, Ready=2, Frame=3, Stop=4;
 const float Expire=3f;
 // Visor center in spine.004 space (used for aiming preview camera directly at the visor opening)
 static readonly Vector3 VisorCenterOffset=new Vector3(-0.0015f,0.2430f,0.1970f);
 readonly HashSet<ulong> peers=new HashSet<ulong>();
 readonly Dictionary<ulong,Face> faces=new Dictionary<ulong,Face>();
 readonly RateGate gate=new RateGate();
 readonly List<ulong> cleanup=new List<ulong>();
 readonly Color32[] crop=new Color32[Wire.Side*Wire.Side];
 ManualLogSource Logger;
 NetworkManager net; bool ready, synthetic, heartbeatLogged;
 readonly FrameCadence sendClock=new FrameCadence();
 FrameBudget outgoing=new FrameBudget();
 int jpegQuality=76;
 float next, until, helloAt;
 string status;
 WebCamTexture camera; Texture2D encoded; Color32[] pixels;
 ConfigEntry<string> device;
 ConfigEntry<float> fineX,fineY,fineZ,scaleX,scaleY,cropZoom;
 ConfigEntry<bool> mirror,stopOnFocusLoss;
 Mesh geometry;
 GUIStyle hudShadowStyle, hudMainStyle;
 // PREVIEW-BEGIN fields (strictly local: never touches net, peers, Send or Relay)
 readonly PreviewLogic preview=new PreviewLogic();
 const int PreviewSide=480;
  readonly Color32[] previewCrop=new Color32[PreviewSide*PreviewSide];
 Face previewFace; Camera previewCam; RenderTexture previewTarget;
 GameObject previewBody; SkinnedMeshRenderer previewBodySmr;
 WebCamTexture previewWebcam; Color32[] previewPixels;
 Camera maskedGameplayCam; int savedGameplayMask; bool restoredMaskPending;
 int rtW, rtH;
 float previewNext, previewDeadline;
 // PREVIEW-END

 internal void Setup(ManualLogSource log,ConfigEntry<string> dev,ConfigEntry<bool> mir,ConfigEntry<float> zoom,ConfigEntry<bool> stopFocus,ConfigEntry<float> fx,ConfigEntry<float> fy,ConfigEntry<float> fz,ConfigEntry<float> sx,ConfigEntry<float> sy){
   Logger=log;device=dev;mirror=mir;cropZoom=zoom;stopOnFocusLoss=stopFocus;
   fineX=fx;fineY=fy;fineZ=fz;scaleX=sx;scaleY=sy;
   geometry=MakeSurface();
 }
 bool Active=>camera!=null || synthetic;
 PlayerControllerB Local=>GameNetworkManager.Instance==null?null:GameNetworkManager.Instance.localPlayerController;
 void Update(){
   if(geometry==null)geometry=MakeSurface();
   var kb=Keyboard.current;
   if(!heartbeatLogged && kb!=null){
     heartbeatLogged=true;
     Logger?.LogInfo("VisorCam Update() heartbeat OK; Keyboard.current detected.");
   }
   var nm=NetworkManager.Singleton;
   if(nm==null || !nm.IsListening || nm.CustomMessagingManager==null || (!nm.IsServer&&!nm.IsConnectedClient)) nm=null;
   if(net!=nm){Detach();if(nm!=null)Attach(nm);}
   if(kb!=null && preview.Open && (kb.f7Key.wasPressedThisFrame||kb.f8Key.wasPressedThisFrame))ClosePreview("Превью закрыто перед запуском F7/F8");
   if(kb!=null && kb.f7Key.wasPressedThisFrame){if(Active)StopLocal(true);else StartCamera();}
   if(kb!=null && kb.f8Key.wasPressedThisFrame){if(Active)StopLocal(true);else StartPattern();}
   UpdatePreview(kb);
   float now=Time.unscaledTime;
   if(net!=null && !net.IsServer && !ready && now>=helloAt){helloAt=now+2;Send(NetworkManager.ServerClientId,Hello,0,null);}
  if(Active && (!CanSend || Local==null || Local.isPlayerDead)){
    StopLocal(true,"session ended, player unavailable or no modded peer");
  }
  if(Active){
   try{
    if(synthetic){
     if(now<next)return;
     next=now+FrameCadence.SendInterval;
     PatternInto(now,crop);
    }else{
     // didUpdateThisFrame is only true for the current Unity update, not the next send slot.
     bool webcamReady=camera.width>=32 && camera.height>=32;
     bool webcamLive=webcamReady && camera.didUpdateThisFrame;
     sendClock.Observe(now,webcamLive);
     if(sendClock.Expired(now)){
      string reason=webcamReady?"no fresh webcam frames for 3 seconds":"webcam did not start in 8 seconds";
      StopLocal(true,reason);Note(reason);return;
     }
     if(!sendClock.Take(now))return;
     CaptureFrom(camera,ref pixels,crop);
    }
    if(encoded==null) encoded=new Texture2D(Wire.Side,Wire.Side,TextureFormat.RGB24,false);
    encoded.SetPixels32(crop);encoded.Apply(false);
    var jpeg=encoded.EncodeToJPG(jpegQuality);
    if(jpeg!=null && jpeg.Length>FrameBudget.TargetJpegBytes)jpegQuality=Math.Max(48,jpegQuality-5);
    else if(jpeg!=null && jpeg.Length<FrameBudget.TargetJpegBytes*.72f)jpegQuality=Math.Min(82,jpegQuality+1);
    if(jpeg!=null && jpeg.Length>Wire.Max)jpeg=encoded.EncodeToJPG(42);
    if(!Wire.JpegOk(jpeg) || !outgoing.Allow(now,jpeg.Length+32))return;
    if(net.IsServer)Relay(net.LocalClientId,Frame,jpeg);
    else Send(NetworkManager.ServerClientId,Frame,0,jpeg);
   }catch(Exception e){Logger?.LogWarning("Camera stopped: "+e.GetType().Name);StopLocal(true,"frame processing failed");}
  }
 }

 bool CanSend=>net!=null && (net.IsServer?peers.Count>0:ready);
 void StartPattern(){if(!CanSend || Local==null || Local.isPlayerDead){Note("Join a private lobby with a modded friend");Logger?.LogInfo($"VisorCam network: test not started (role={(net==null?"none":net.IsServer?"host":"client")}, peers={peers.Count}, ready={ready}, player={Local!=null}).");return;}synthetic=true;outgoing=new FrameBudget();jpegQuality=76;next=0;Note("TEST pattern ON (no camera)");Logger?.LogInfo("VisorCam network: sending test pattern, webcam off.");}
 void StartCamera(){
   if(!CanSend || Local==null || Local.isPlayerDead){Note("Join a private lobby with a modded friend");return;}
   try{
    if(!PickDevice(out var chosen,out var why)){Note(why);return;}
    Application.runInBackground=true;
    camera=new WebCamTexture(chosen,640,480,FrameCadence.Fps);
    camera.Play();sendClock.Start(Time.unscaledTime);outgoing=new FrameBudget();jpegQuality=76;next=0;Logger?.LogInfo("VisorCam network: webcam explicitly enabled.");Note("Camera ON: visible to modded lobby");
   }catch(Exception e){Logger?.LogWarning("Camera could not start: "+e.GetType().Name);StopLocal(false);Note("Could not start camera");}
 }
 bool PickDevice(out string chosen,out string why){
   chosen=null;why=null;
   var ds=WebCamTexture.devices;
   if(ds.Length==0){why="Камера не обнаружена (No camera detected)";return false;}
   chosen=ds[0].name;
   if(!string.IsNullOrWhiteSpace(device.Value)){
    bool exists=false;foreach(var d in ds) if(d.name==device.Value){chosen=d.name;exists=true;break;}
    if(!exists){why="Камера из конфига не найдена: "+device.Value;return false;}
   }
   return true;
 }
 void CaptureFrom(WebCamTexture cam,ref Color32[] buf,Color32[] dst,int outSide=Wire.Side){
   int sw=cam.width,sh=cam.height;
   if(sw>4096 || sh>4096 || ((long)sw*sh)>9000000)throw new InvalidOperationException();
   if(buf==null || buf.Length!=sw*sh)buf=new Color32[sw*sh];
   buf=cam.GetPixels32(buf);
   bool flip=cam.videoVerticallyMirrored;
   float zf=Mathf.Clamp(cropZoom!=null?cropZoom.Value:1.25f,1f,2.5f);
   int side=Math.Max(16,(int)(Math.Min(sw,sh)/zf));
   int angle=((cam.videoRotationAngle%360)+360)%360;
   int xOrigin=(sw-side)/2,yOrigin=(sh-side)/2;
   bool mirrored=mirror.Value;
   float step=(float)side/outSide;
   for(int v=0;v<outSide;v++)for(int u=0;u<outSide;u++){
    int a=mirrored?outSide-1-u:u,b=v;
    if(angle==90){int o=a;a=outSide-1-b;b=o;}
    else if(angle==180){a=outSide-1-a;b=outSide-1-b;}
    else if(angle==270){int o=a;a=b;b=outSide-1-o;}
    float x=Mathf.Clamp((a+.5f)*step-.5f,0f,side-1f)+xOrigin;
    float y=Mathf.Clamp((b+.5f)*step-.5f,0f,side-1f)+yOrigin;
    if(flip)y=sh-1-y;
    int x0=(int)x,y0=(int)y,x1=Math.Min(x0+1,sw-1),y1=Math.Min(y0+1,sh-1);
    var top=Color32.Lerp(buf[y0*sw+x0],buf[y0*sw+x1],x-x0);
    var bottom=Color32.Lerp(buf[y1*sw+x0],buf[y1*sw+x1],x-x0);
    dst[v*outSide+u]=Color32.Lerp(top,bottom,y-y0);
   }
 }
 static void PatternInto(float now,Color32[] dst,int edge=Wire.Side){
  int phase=(int)(now*12);
  for(int v=0;v<edge;v++)for(int u=0;u<edge;u++){
   int x=u*96/edge,y=v*96/edge;
   bool eye=y>=56&&y<=65&&((x>=26&&x<=36)||(x>=59&&x<=69));
   bool mouth=y>=30&&y<=36&&x>=30&&x<=66;
   dst[v*edge+u]=eye||mouth?new Color32(9,24,30,255):new Color32(45,(byte)(120+(x+phase)%100),180,255);
  }
 }
 // PREVIEW-BEGIN logic (strictly local: no Send, no Relay, no encoding, no disk writes)
 static void PreviewPatternInto(float now,Color32[] dst){
  PatternInto(now,dst,PreviewSide);
  const int S=PreviewSide;
  for(int v=0;v<S;v++)for(int u=0;u<S;u++){
   if((u==S/2||v==S/2)&&((u+v)&2)==0)dst[v*S+u]=new Color32(255,255,255,180);
  }
 }
 void ToggleSoloPreview(){
   var me=Local;
   bool dead=me!=null&&me.isPlayerDead;
   if(preview.Open)ClosePreview("Соло-превью закрыто");
   else if(preview.TryOpen(me!=null,dead,Active))OpenPreview(me);
   else {Note(preview.Reason);Logger?.LogInfo("VisorCam F9 ignored: "+preview.Reason);}
 }
 void EnsurePreviewRenderTarget(Camera gc){
   int w=Mathf.Max(640,Screen.width),h=Mathf.Max(360,Screen.height);
   if(previewTarget!=null && rtW==w && rtH==h)return;
   if(previewCam!=null)previewCam.targetTexture=null;
   if(previewTarget!=null){previewTarget.Release();Destroy(previewTarget);}
   rtW=w;rtH=h;
   previewTarget=gc!=null&&gc.targetTexture!=null
     ?new RenderTexture(w,h,24,gc.targetTexture.graphicsFormat){name="VisorCam Fullscreen Preview"}
     :new RenderTexture(w,h,24){name="VisorCam Fullscreen Preview"};
   previewTarget.Create();
   if(previewCam!=null){previewCam.targetTexture=previewTarget;previewCam.aspect=(float)w/h;}
 }
 void UpdatePreview(Keyboard kb){
   var me=Local;
   bool dead=me!=null&&me.isPlayerDead;
   if(kb!=null && kb.f9Key.wasPressedThisFrame)ToggleSoloPreview();
   if(!preview.Open)return;
   if(preview.ShouldClose(me!=null,dead)){ClosePreview("Превью закрыто: выход из сессии или смерть");return;}
   if(me!=null)EnsurePreviewRenderTarget(me.gameplayCamera);
   if(kb!=null){
    if(kb.f10Key.wasPressedThisFrame){if(preview.WebcamOn)StopPreviewWebcam("Веб-камера ВЫКЛЮЧЕНА");else StartPreviewWebcam();}
    int dy=(kb.rightArrowKey.wasPressedThisFrame?1:0)-(kb.leftArrowKey.wasPressedThisFrame?1:0);
    int dp=(kb.upArrowKey.wasPressedThisFrame?1:0)-(kb.downArrowKey.wasPressedThisFrame?1:0);
    if(dy!=0||dp!=0)preview.Turn(dy,dp);
    int dz=(kb.pageDownKey.wasPressedThisFrame||kb.minusKey.wasPressedThisFrame?1:0)-(kb.pageUpKey.wasPressedThisFrame||kb.equalsKey.wasPressedThisFrame?1:0);
    if(dz!=0)preview.Zoom(dz);
    if(kb.leftBracketKey.wasPressedThisFrame && cropZoom!=null)cropZoom.Value=Mathf.Clamp(cropZoom.Value-.1f,1f,2.5f);
    if(kb.rightBracketKey.wasPressedThisFrame && cropZoom!=null)cropZoom.Value=Mathf.Clamp(cropZoom.Value+.1f,1f,2.5f);
    if(kb.homeKey.wasPressedThisFrame||kb.digit0Key.wasPressedThisFrame)preview.ResetView();
   }
   if(previewFace==null)return;
   float now=Time.unscaledTime;
   try{
    if(preview.WebcamOn){
     if(previewWebcam==null)return;
     if(previewWebcam.width<32 || previewWebcam.height<32){if(now>previewDeadline)StopPreviewWebcam("Камера недоступна или занята другим приложением");return;}
     if(!previewWebcam.didUpdateThisFrame){if(now>previewDeadline)StopPreviewWebcam("Нет свежих кадров с камеры");return;}
     previewDeadline=now+5;
     CaptureFrom(previewWebcam,ref previewPixels,previewCrop,PreviewSide);
    } else {
     if(now<previewNext)return;
     previewNext=now+FrameCadence.SendInterval;
     PreviewPatternInto(now,previewCrop);
    }
    previewFace.Tex.SetPixels32(previewCrop);previewFace.Tex.Apply(false);
   }catch(Exception e){Logger?.LogWarning("Preview camera stopped: "+e.GetType().Name);StopPreviewWebcam("Ошибка камеры: "+e.GetType().Name);}
 }
 void OpenPreview(PlayerControllerB me){
   try{
    var gc=me.gameplayCamera;
    int hidden=PickHiddenLayer(gc);
    if(hidden<0 && gc!=null){
     hidden=31;
     maskedGameplayCam=gc;savedGameplayMask=gc.cullingMask;restoredMaskPending=true;
     gc.cullingMask=savedGameplayMask&~(1<<hidden);
    }
    if(hidden<0)throw new InvalidOperationException("нет свободного слоя рендера");
    previewFace=Face.Create(geometry,PreviewSide);
    if(previewFace==null)throw new InvalidOperationException("не найден шейдер HDRP/Unlit");
    previewFace.Go.name="VisorCam Preview Face (local only)";
    previewFace.Go.layer=hidden;
    var smr=me.thisPlayerModel;
    if(smr!=null && smr.sharedMesh!=null){
     previewBody=new GameObject("VisorCam Preview Body (local only)"){layer=hidden};
     previewBodySmr=previewBody.AddComponent<SkinnedMeshRenderer>();
     previewBodySmr.sharedMesh=smr.sharedMesh;
     previewBodySmr.bones=smr.bones;
     previewBodySmr.rootBone=smr.rootBone;
     previewBodySmr.localBounds=smr.localBounds;
     previewBodySmr.sharedMaterials=smr.sharedMaterials;
     previewBodySmr.renderingLayerMask=smr.renderingLayerMask;
     previewBodySmr.shadowCastingMode=ShadowCastingMode.Off;
     previewBodySmr.receiveShadows=true;
     previewBodySmr.updateWhenOffscreen=true;
    }
    var go=new GameObject("VisorCam Preview Camera (local only)");
    previewCam=go.AddComponent<Camera>();
    EnsurePreviewRenderTarget(gc);
    previewCam.fieldOfView=32f;previewCam.nearClipPlane=.03f;previewCam.farClipPlane=14f;previewCam.depth=-50;
    int mask=gc!=null?gc.cullingMask:~0;
    int armsLayer=me.thisPlayerModelArms!=null?me.thisPlayerModelArms.gameObject.layer:0;
    int visorLayer=me.localVisor!=null?me.localVisor.gameObject.layer:0;
    if(armsLayer!=0)mask&=~(1<<armsLayer);
    if(visorLayer!=0)mask&=~(1<<visorLayer);
    previewCam.cullingMask=mask|(1<<hidden);
    var hd=go.GetComponent<HDAdditionalCameraData>()??go.AddComponent<HDAdditionalCameraData>();
    var gcHd=gc!=null?gc.GetComponent<HDAdditionalCameraData>():null;
    if(gcHd!=null){hd.volumeLayerMask=gcHd.volumeLayerMask;hd.volumeAnchorOverride=gc.transform;}
    hd.antialiasing=HDAdditionalCameraData.AntialiasingMode.FastApproximateAntialiasing;
    previewNext=0;
    Logger?.LogInfo($"VisorCam borderless solo preview opened (local only, no network). Layer={hidden} '{LayerMask.LayerToName(hidden)}'.");
   }catch(Exception e){Logger?.LogWarning("Preview could not open: "+e.Message);ClosePreview("Не удалось открыть превью: "+e.Message);}
 }
 static int PickHiddenLayer(Camera gc){
   int used=gc!=null?gc.cullingMask:~0;
   int others=0;
   foreach(var c in Camera.allCameras)if(c!=null && c!=gc)others|=c.cullingMask;
   int fallback=-1;
   for(int l=31;l>=8;l--){
    if((used&(1<<l))!=0)continue;
    if((others&(1<<l))==0 && LayerMask.LayerToName(l)=="")return l;
    if(fallback<0 && (others&(1<<l))==0)fallback=l;
   }
   if(fallback>=0)return fallback;
   for(int l=31;l>=8;l--)if((used&(1<<l))==0)return l;
   return -1;
 }
 void StartPreviewWebcam(){
   if(!preview.Open)return;
   try{
    if(!PickDevice(out var chosen,out var why)){preview.WebcamOff(why);Note(why);return;}
    Application.runInBackground=true;
    previewWebcam=new WebCamTexture(chosen,640,480,FrameCadence.Fps);
    previewWebcam.Play();
    previewDeadline=Time.unscaledTime+8;
    preview.RequestWebcam();
    Logger?.LogInfo("VisorCam preview webcam ON (local only, stays ON in background).");
   }catch(Exception e){Logger?.LogWarning("Preview webcam could not start: "+e.GetType().Name);StopPreviewWebcam("Не удалось запустить камеру: "+e.GetType().Name);}
 }
 void StopPreviewWebcam(string why){
   bool had=previewWebcam!=null;
   if(previewWebcam!=null){previewWebcam.Stop();Destroy(previewWebcam);previewWebcam=null;}
   previewPixels=null;previewNext=0;
   preview.WebcamOff(why);
   if(had)Logger?.LogInfo("VisorCam preview webcam released: "+why);
 }
 void ClosePreview(string why){
   bool was=preview.Open;
   StopPreviewWebcam(why);
   preview.Close();
   if(restoredMaskPending && maskedGameplayCam!=null)maskedGameplayCam.cullingMask=savedGameplayMask;
   restoredMaskPending=false;maskedGameplayCam=null;
   if(previewCam!=null){previewCam.targetTexture=null;Destroy(previewCam.gameObject);}
   previewCam=null;
   if(previewTarget!=null){previewTarget.Release();Destroy(previewTarget);}
   previewTarget=null;rtW=0;rtH=0;
   if(previewFace!=null)previewFace.Dispose();
   previewFace=null;
   if(previewBody!=null)Destroy(previewBody);
   previewBody=null;previewBodySmr=null;
   if(was){Note(why);Logger?.LogInfo("VisorCam solo preview closed; camera released.");}
 }
 void LatePreview(){
   if(!preview.Open || previewCam==null || previewFace==null)return;
   var me=Local;if(me==null)return;
   if(!Pose(me,out var pos,out var R,out var sc,out var s)){previewFace.Go.SetActive(false);return;}
   previewFace.Go.transform.SetPositionAndRotation(pos,R);
   previewFace.Go.transform.localScale=sc;
   previewFace.Go.SetActive(true);
   var smr=me.thisPlayerModel;
   if(smr!=null && previewBody!=null && previewBodySmr!=null){
    previewBody.transform.SetPositionAndRotation(smr.transform.position,smr.transform.rotation);
    previewBody.transform.localScale=smr.transform.lossyScale;
    if(previewBodySmr.sharedMesh!=smr.sharedMesh)previewBodySmr.sharedMesh=smr.sharedMesh;
    if(previewBodySmr.sharedMaterials!=smr.sharedMaterials)previewBodySmr.sharedMaterials=smr.sharedMaterials;
   }
   var focus=pos+R*Vector3.Scale(sc,VisorCenterOffset);
   var dir=R*(Quaternion.Euler(-preview.Pitch,preview.Yaw,0)*Vector3.forward);
   var eye=focus+dir*(preview.Dist*s);
   int roomMask=StartOfRound.Instance!=null?StartOfRound.Instance.collidersAndRoomMaskAndDefault:0;
   if(roomMask!=0 && Physics.Linecast(focus,eye,out var hit,roomMask,QueryTriggerInteraction.Ignore))
    eye=focus+dir*Mathf.Max(.26f*s,hit.distance-.05f);
   previewCam.transform.SetPositionAndRotation(eye,Quaternion.LookRotation(focus-eye,R*Vector3.up));
 }
 void DrawFramelessLabel(Rect rc,string text,Color col){
   if(hudMainStyle==null){
     hudMainStyle=new GUIStyle(GUI.skin.label){fontSize=14,fontStyle=FontStyle.Bold};
     hudShadowStyle=new GUIStyle(hudMainStyle);
     hudShadowStyle.normal.textColor=new Color(0,0,0,.92f);
   }
   hudMainStyle.normal.textColor=col;
   GUI.Label(new Rect(rc.x+1.5f,rc.y+1.5f,rc.width,rc.height),text,hudShadowStyle);
   GUI.Label(rc,text,hudMainStyle);
 }
 void DrawPreviewLauncher(){
   if(preview.Open || Local==null || Local.isPlayerDead || !Cursor.visible)return;
   if(GUI.Button(new Rect(Screen.width-290f,14f,274f,30f),"[ F9 ] Соло-превью шлема (VisorCam)"))ToggleSoloPreview();
 }
 void DrawPreview(){
   // Borderless fullscreen 3D camera view — zero window contour!
   if(previewTarget!=null)
     GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),previewTarget,ScaleMode.StretchToFill,false);
   float zf=cropZoom!=null?cropZoom.Value:1.25f;
   string headline=preview.WebcamOn
     ?$"● КАМЕРА: ON (локально, без сети)   |   F10 выкл вебку   |   [ / ] зум лица ({zf:0.00}x)   |   Стрелки ракурс   |   F9 назад"
     :$"○ КАМЕРА: OFF (тест-паттерн)   |   F10 включить вебку   |   Стрелки ракурс ({preview.Yaw}°/{preview.Pitch}°)   |   F9 назад";
   DrawFramelessLabel(new Rect(18f,14f,Screen.width-36f,26f),headline,preview.WebcamOn?new Color(1f,.42f,.36f,1f):new Color(.55f,1f,.65f,1f));
   if(!string.IsNullOrEmpty(preview.Reason))
     DrawFramelessLabel(new Rect(18f,38f,Screen.width-36f,24f),"! "+preview.Reason,new Color(1f,.82f,.35f,1f));
   // Interactive buttons appear ONLY when mouse cursor is unlocked (Esc), keeping gameplay view 100% borderless
   if(Cursor.visible){
     float bw=320f,bx=Screen.width-bw-20f,by=Screen.height-110f;
     var prevBg=GUI.backgroundColor;
     GUI.backgroundColor=preview.WebcamOn?new Color(.9f,.25f,.2f,1f):new Color(.2f,.65f,.95f,1f);
     if(GUI.Button(new Rect(bx,by,bw,32f),preview.WebcamOn?"[ F10 ] ВЫКЛЮЧИТЬ ВЕБ-КАМЕРУ":"[ F10 ] ВКЛЮЧИТЬ ВЕБ-КАМЕРУ")){
       if(preview.WebcamOn)StopPreviewWebcam("Веб-камера ВЫКЛЮЧЕНА");
       else StartPreviewWebcam();
     }
     GUI.backgroundColor=prevBg;
     float sw=(bw-21f)/8f,ry=by+38f;
     if(GUI.Button(new Rect(bx+(sw+3f)*0,ry,sw,26f),"<"))preview.Turn(-1,0);
     if(GUI.Button(new Rect(bx+(sw+3f)*1,ry,sw,26f),">"))preview.Turn(1,0);
     if(GUI.Button(new Rect(bx+(sw+3f)*2,ry,sw,26f),"^"))preview.Turn(0,1);
     if(GUI.Button(new Rect(bx+(sw+3f)*3,ry,sw,26f),"v"))preview.Turn(0,-1);
     if(GUI.Button(new Rect(bx+(sw+3f)*4,ry,sw,26f),"+"))preview.Zoom(-1);
     if(GUI.Button(new Rect(bx+(sw+3f)*5,ry,sw,26f),"-"))preview.Zoom(1);
     if(GUI.Button(new Rect(bx+(sw+3f)*6,ry,sw,26f),"0°"))preview.ResetView();
     if(GUI.Button(new Rect(bx+(sw+3f)*7,ry,sw,26f),"X"))ClosePreview("Соло-превью закрыто");
   }
 }
 // PREVIEW-END
 void Attach(NetworkManager n){
  net=n;net.CustomMessagingManager.RegisterNamedMessageHandler(Channel,Receive);
  net.OnClientDisconnectCallback+=Disconnected;helloAt=0;
 }
 void Detach(){
   StopLocal(false);
   if(preview.Open)ClosePreview("Превью закрыто: смена сессии");
   if(net!=null){net.OnClientDisconnectCallback-=Disconnected;net.CustomMessagingManager?.UnregisterNamedMessageHandler(Channel);}
   net=null;ready=false;peers.Clear();gate.Clear();
   foreach(var f in faces.Values)f.Dispose();faces.Clear();
 }
 void Disconnected(ulong id){
   if(net==null)return;
   if(!net.IsServer || id==net.LocalClientId){Detach();return;}
   peers.Remove(id);gate.Remove(id);RemoveFace(id);Relay(id,Stop,null);
   if(peers.Count==0)StopLocal(false);
 }
 void Send(ulong to,byte kind,ulong id,byte[] jpg){
   if(net==null || net.CustomMessagingManager==null)return;
   try{
    using var w=new FastBufferWriter(16+(jpg?.Length??0),Allocator.Temp);
    w.WriteValueSafe(kind);
    if(net.IsServer && (kind==Frame||kind==Stop))w.WriteValueSafe(id);
    if(kind==Frame)w.WriteBytesSafe(jpg);
    var delivery=NetworkDelivery.ReliableFragmentedSequenced;
    net.CustomMessagingManager.SendNamedMessage(Channel,to,w,delivery);
   }catch(Exception e){Logger?.LogDebug("Network send skipped: "+e.GetType().Name);}
 }
 void Relay(ulong author,byte kind,byte[] jpg){
   foreach(ulong id in peers)if(id!=author)Send(id,kind,author,jpg);
 }
 void Receive(ulong sender,FastBufferReader r){
  // Netcode's named-message reader still includes its already-consumed header.
  int payloadBytes=Wire.PayloadBytes(r.Length,r.Position);
  if(net==null || payloadBytes<1 || payloadBytes>Wire.Max+(net.IsServer?1:9))return;
  try{
   r.ReadValueSafe(out byte kind); ulong author=sender;
   if(net.IsServer){
    if(sender==net.LocalClientId || !net.ConnectedClients.ContainsKey(sender))return;
    if(kind==Hello && payloadBytes==1){if(peers.Count>=8&&!peers.Contains(sender))return;if(peers.Add(sender))Logger?.LogInfo("VisorCam network: modded client recognized.");Send(sender,Ready,0,null);return;}
    if(!peers.Contains(sender))return;
   } else {
    if(sender!=NetworkManager.ServerClientId)return;
    if(kind==Ready && payloadBytes==1){if(!ready)Logger?.LogInfo("VisorCam network: modded host confirmed.");ready=true;return;}
    if(kind!=Stop&&kind!=Frame || payloadBytes<9)return;
    r.ReadValueSafe(out author);
    if(author==net.LocalClientId)return;
   }
   if(kind==Stop&&r.Position==r.Length){RemoveFace(author);if(net.IsServer)Relay(author,Stop,null);return;}
   if(kind!=Frame)return;
   int count=r.Length-r.Position;
   if(count<25||count>Wire.Max||!gate.Allow(author,Time.unscaledTime,count+32))return;
   var player=Find(author);if(player==null || player.isPlayerDead)return;
   byte[] jpg=new byte[count];r.ReadBytesSafe(ref jpg,count);
   if(!Wire.JpegOk(jpg))return;
   if(!faces.TryGetValue(author,out var f)){
     f=Face.Create(geometry);
     if(f==null)return;
     faces.Add(author,f);
   }
   if(!f.Tex.LoadImage(jpg,false))return;
   if(f.Stamp==0)Logger?.LogInfo("VisorCam network: first visor frame received.");
   f.Stamp=Time.unscaledTime;
   if(net.IsServer)Relay(author,Frame,jpg);
  }catch(Exception e){Logger?.LogDebug("Invalid visor frame: "+e.GetType().Name);}
 }
 PlayerControllerB Find(ulong id){
   var players=StartOfRound.Instance?.allPlayerScripts;if(players==null)return null;
   foreach(var p in players)if(p!=null && p.actualClientId==id && p.isPlayerControlled)return p;
   return null;
 }
 // Exact native spine.004 visor fit shared by multiplayer F7/F8 and solo F9 preview.
 bool Pose(PlayerControllerB p,out Vector3 pos,out Quaternion rot,out Vector3 scale,out float s){
   pos=default;rot=Quaternion.identity;scale=Vector3.one;s=1f;
   var h=p.playerGlobalHead!=null?p.playerGlobalHead:p.headCostumeContainer;
   if(h==null)return false;
   var R=h.rotation;
   s=h.lossyScale.y>0.01f?h.lossyScale.y/1.1216f:1f;
   var off=new Vector3(Mathf.Clamp(fineX.Value,-.15f,.15f),Mathf.Clamp(fineY.Value,-.15f,.15f),Mathf.Clamp(fineZ.Value,-.05f,.15f));
   pos=h.position+R*(off*s);rot=R;
   scale=new Vector3(Mathf.Clamp(scaleX.Value,.5f,1.5f)*s,Mathf.Clamp(scaleY.Value,.5f,1.5f)*s,s);
   return true;
 }
 void LateUpdate(){
   float now=Time.unscaledTime;cleanup.Clear();
   foreach(var e in faces){
    var p=Find(e.Key);var f=e.Value;
    if(p==null || p.isPlayerDead || now-f.Stamp>Expire){cleanup.Add(e.Key);continue;}
    if(!Pose(p,out var pos,out var R,out var sc,out _)){f.Go.SetActive(false);continue;}
    f.Go.transform.SetPositionAndRotation(pos,R);
    f.Go.transform.localScale=sc;
    f.Go.SetActive(true);
   }
   foreach(ulong id in cleanup)RemoveFace(id);
   LatePreview();
 }
 void RemoveFace(ulong id){if(faces.TryGetValue(id,out var f)){f.Dispose();faces.Remove(id);}}
 void StopLocal(bool send,string reason="manual toggle or session reset"){
   bool was=Active;
   if(camera!=null){camera.Stop();Destroy(camera);camera=null;}
   if(encoded!=null){Destroy(encoded);encoded=null;}
   pixels=null;synthetic=false;
   if(was&&send&&net!=null){if(net.IsServer)Relay(net.LocalClientId,Stop,null);else if(ready)Send(NetworkManager.ServerClientId,Stop,0,null);}
   if(was){Note("Visor camera OFF");Logger?.LogInfo("VisorCam network: stream stopped: "+reason+".");}
 }
 void Note(string s){status=s;until=Time.unscaledTime+4f;}
 void OnGUI(){
  if(preview.Open){DrawPreview();return;}
  if(Active || Time.unscaledTime<until)
    DrawFramelessLabel(new Rect(16,14,460,26),Active?(synthetic?"● VISOR TEST (F8 выкл)":"● VISOR CAM LIVE (F7 выкл)"):status,new Color(.95f,.96f,.98f,1f));
  DrawPreviewLauncher();
 }
 void OnApplicationFocus(bool focused){
   bool stop=stopOnFocusLoss!=null && stopOnFocusLoss.Value;
   if(!focused && stop){
     if(Active)StopLocal(true);
     if(preview.FocusLost(true))StopPreviewWebcam("Камера ВЫКЛ: потеря фокуса");
   }
 }
 void OnDestroy(){ClosePreview("Плагин выгружен");Detach();if(geometry!=null)Destroy(geometry);}

 // Stock visor surface in spine.004 space with eleven restored bridge triangles.
 static Mesh MakeSurface(){
  float[] rawV={
    0.11482f,0.19457f,0.14134f,0.11745f,0.21110f,0.13080f,0.10686f,0.19824f,0.13441f,0.11578f,0.23857f,0.12466f,
    0.12633f,0.26391f,0.12225f,0.12418f,0.22292f,0.13130f,0.11579f,0.27751f,0.11909f,0.12334f,0.28298f,0.12356f,
    0.11162f,0.29056f,0.12941f,0.07361f,0.29794f,0.16450f,0.06613f,0.30815f,0.17258f,0.04787f,0.30168f,0.17752f,
    0.01552f,0.30990f,0.18411f,0.06986f,0.24559f,0.18249f,-0.01819f,0.30274f,0.18256f,-0.05759f,0.30930f,0.17888f,
    -0.07110f,0.29984f,0.17081f,-0.05434f,0.24397f,0.19441f,-0.07380f,0.23983f,0.18418f,-0.07130f,0.18257f,0.17565f,
    -0.01764f,0.18618f,0.18430f,0.00308f,0.26710f,0.19706f,0.04905f,0.24387f,0.19386f,-0.01675f,0.23622f,0.19877f,
    0.04870f,0.21624f,0.19036f,0.07063f,0.20346f,0.17605f,0.04945f,0.18411f,0.18059f,0.06672f,0.17628f,0.17720f,
    -0.00299f,0.18040f,0.18882f,-0.01764f,0.18618f,0.18430f,-0.07130f,0.18257f,0.17565f,-0.05929f,0.17250f,0.18892f,
    -0.10875f,0.18667f,0.14922f,-0.11363f,0.19963f,0.13296f,-0.11494f,0.23691f,0.13170f,-0.12571f,0.26271f,0.11920f,
    -0.11961f,0.27791f,0.11915f
   };
   // Map U and V from the default front preview projection with a uniform scale; crop vertically instead of stretching.
   float[] rawUV={
    0.03513f,0.31229f,0.03314f,0.38187f,0.07276f,0.32939f,0.04467f,0.49181f,0.00500f,0.59166f,
    0.00582f,0.42903f,0.04895f,0.64450f,0.01569f,0.66710f,0.05750f,0.69889f,0.18999f,0.74221f,
    0.21744f,0.78959f,0.29405f,0.76407f,0.43357f,0.80335f,0.19570f,0.52067f,0.58151f,0.77112f,
    0.75249f,0.79788f,0.80682f,0.75305f,0.74518f,0.51367f,0.82617f,0.49539f,0.81035f,0.24788f,
    0.57934f,0.25951f,0.48774f,0.61788f,0.28207f,0.51322f,0.57729f,0.47868f,0.28513f,0.39032f,
    0.19609f,0.33813f,0.28592f,0.25220f,0.21239f,0.21984f,0.51498f,0.23174f,0.57934f,0.25951f,
    0.81035f,0.24788f,0.76467f,0.19665f,0.95077f,0.27697f,0.95802f,0.33541f,0.96230f,0.48495f,
    0.99500f,0.58654f,0.97106f,0.64608f
   };
  int[] tris={
    2,0,1,1,3,2,4,3,1,5,4,1,3,4,6,7,6,4,
    7,8,6,6,8,9,9,8,10,10,11,9,10,12,11,11,13,9,
    12,14,11,15,14,12,15,16,14,16,17,14,16,18,17,18,19,17,
    20,17,19,11,14,21,17,21,14,22,13,11,11,21,22,17,23,21,
    23,17,20,21,23,22,24,13,22,22,23,24,20,24,23,25,13,24,
    26,24,20,24,26,25,25,26,27,27,26,28,28,26,29,30,28,29,
    31,28,30,30,32,31,33,32,30,5,1,0,9,3,6,9,13,3,
    13,25,3,25,2,3,25,27,2,33,34,35,18,34,33,18,33,19,
    16,34,18,16,36,34
   };
  int n=rawV.Length/3;
  var verts=new Vector3[n];var uv=new Vector2[n];
  for(int i=0;i<n;i++){
   verts[i]=new Vector3(rawV[i*3],rawV[i*3+1],rawV[i*3+2]);
   uv[i]=new Vector2(rawUV[i*2],rawUV[i*2+1]);
  }
  var m=new Mesh{name="VisorCam Native FullVisor",vertices=verts,uv=uv,triangles=tris};
  m.RecalculateNormals();m.RecalculateBounds();return m;
 }
 sealed class Face {
  public GameObject Go; public Material Mat; public Texture2D Tex; public float Stamp;
  public static Face Create(Mesh mesh,int side=Wire.Side){
   var shader=Shader.Find("HDRP/Unlit")??Shader.Find("Unlit/Texture")??Shader.Find("Sprites/Default");
   if(shader==null)return null;
   var f=new Face();f.Go=new GameObject("VisorCam Face");f.Go.SetActive(false);
   f.Tex=new Texture2D(side,side,TextureFormat.RGB24,false){filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
   f.Mat=new Material(shader);
   if(f.Mat.HasProperty("_UnlitColorMap")){f.Mat.SetTexture("_UnlitColorMap",f.Tex);f.Mat.SetColor("_UnlitColor",new Color(.78f,.85f,.86f,1));}
   else f.Mat.mainTexture=f.Tex;
   f.Go.AddComponent<MeshFilter>().sharedMesh=mesh;
   var mr=f.Go.AddComponent<MeshRenderer>();mr.sharedMaterial=f.Mat;mr.shadowCastingMode=ShadowCastingMode.Off;mr.receiveShadows=false;return f;
  }
  public void Dispose(){Destroy(Go);Destroy(Mat);Destroy(Tex);}
 }
}
}
