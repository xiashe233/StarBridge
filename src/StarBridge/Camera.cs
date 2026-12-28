using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json.Nodes;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;

namespace StarBridge;
// Taking a cover: a frame lies over the live game picture, and only what is inside gets captured.
public sealed partial class Plugin {
 ITextureReadbackProvider readback;
 sealed class Shot {
  public string Root,Key,Title,Error="",Look="",Pick="";
  // The part to keep in the frame, until the frame is moved by hand.
  public byte Slot;
  public bool Auto,Aimed;
  public long Due;
  public CancellationTokenSource Stopper=new();
  public Task<IDalamudTextureWrap> Request;
  public IDalamudTextureWrap Frame;
  public Task<string> Encoding;
  public Vector2 From,To;
  // 0 nothing, 1 a new frame, 2 moving it, otherwise a mask of the edges being pulled.
  public int Grab;
  public bool Picking;
  public Vector2 Origin,Start,End;
 }
 const int Moving=2,EdgeL=16,EdgeR=32,EdgeT=64,EdgeB=128;
 static readonly float[] shotRatios={0,1.6f,.75f};
 static readonly string[] shotNames={"随意","衣柜横图","人物竖图"};
 Shot shot;
 Vector2 shotBarPos,shotBarSize;
 Shot NewShot(){
  var s=new Shot{Root=path};
  var b=cfg.ShotBox;
  bool saved=b is {Length:4}&&b.All(float.IsFinite)&&b[2]-b[0]>.02f&&b[3]-b[1]>.02f&&b.All(v=>v>=0&&v<=1);
  (s.From,s.To)=saved?(Pt(b[0],b[1]),Pt(b[2],b[3])):(Pt(.32f,.12f),Pt(.68f,.78f));
  return s;
 }
 void BeginPhoto(string key){
  if(readback==null||textures==null)throw new Exception("卫月截图服务未就绪，可以改用「选图片」。");
  if(Busy||!connected||!list.TryGetValue(key,out string name))throw new Exception("请等待模组同步后再拍摄。");
  EndPhoto();shot=NewShot();shot.Key=key;shot.Title=name;
 }
 void EndPhoto(){
  var s=shot;shot=null;
  if(s==null)return;
  if(s.Pick==""){cfg.ShotBox=new[]{s.From.X,s.From.Y,s.To.X,s.To.Y};Save();}
  s.Stopper.Cancel();s.Stopper.Dispose();
  s.Frame?.Dispose();
  if(s.Request!=null)_=s.Request.ContinueWith(t=>{
   if(t.IsCompletedSuccessfully)t.Result?.Dispose();else _=t.Exception;
  },TaskScheduler.Default);
  if(s.Encoding!=null)_=s.Encoding.ContinueWith(t=>{_=t.Exception;},TaskScheduler.Default);
 }
 // The game's own interface. The same switch the hide key uses, so other plugins follow along.
 Func<bool> gameUiShown=()=>{unsafe{var m=FFXIVClientStructs.FFXIV.Client.UI.RaptureAtkModule.Instance();return m==null||m->IsUiVisible;}};
 Action<bool> gameUiShow=on=>{unsafe{var m=FFXIVClientStructs.FFXIV.Client.UI.RaptureAtkModule.Instance();if(m!=null)m->SetUiVisibility(on);}};
 bool uiHidden,uiStay;
 long uiSettled;
 void UiTick(){
  // Dalamud hides plugin windows together with the game interface unless a plugin asks to stay.
  bool stay=shot!=null||uiHidden||cfg.StayVisible&&(opened||fit!=null&&!fitShut);
  if(stay!=uiStay){
   uiStay=stay;
   pi.UiBuilder.DisableUserUiHide=stay;pi.UiBuilder.DisableGposeUiHide=stay;
  }
  bool hide=shot!=null&&shot.Frame==null&&cfg.ShotHideUi;
  if(hide==uiHidden)return;
  if(hide&&!gameUiShown())return;
  uiHidden=hide;uiSettled=Environment.TickCount64+160;gameUiShow(!hide);
 }
 void RestoreGameUi(){
  if(!uiHidden)return;
  uiHidden=false;
  try{fw.RunOnFrameworkThread(()=>gameUiShow(true));}catch(Exception e){log.Error(e,"恢复游戏界面");}
 }
 void Shutter(Shot s,uint id){
  s.Due=0;
  try{
   s.Stopper.CancelAfter(TimeSpan.FromSeconds(12));
   s.Request=textures.CreateFromImGuiViewportAsync(new ImGuiViewportTextureArgs{
    ViewportId=id,AutoUpdate=false,TakeBeforeImGuiRender=true,KeepTransparency=false,Uv0=s.From,Uv1=s.To
   },"星匣 · 试穿截图",s.Stopper.Token);
  }catch(Exception e){PhotoError(s,e);}
 }
 void PhotoError(Shot s,Exception e){
  s.Stopper.Dispose();s.Stopper=new();
  s.Error=Brief(e is OperationCanceledException?"等待截图超时，请重试。":e.GetBaseException().Message,92);
  message="封面拍摄未完成   "+s.Error;
  s.Due=0;
 }
 async Task<string> EncodeCover(Shot s){
  var token=s.Stopper.Token;
  var frame=s.Frame;
  float scale=Math.Min(1,Math.Min(1260f/frame.Width,960f/frame.Height));
  var args=new TextureModificationArgs{
   Uv0=Vector2.Zero,Uv1=Vector2.One,MakeOpaque=true,
   NewWidth=Math.Max(1,(int)MathF.Round(frame.Width*scale)),NewHeight=Math.Max(1,(int)MathF.Round(frame.Height*scale))
  };
  var png=readback.GetSupportedImageEncoderInfos().FirstOrDefault(c=>c.MimeTypes.Any(m=>m.Equals("image/png",StringComparison.OrdinalIgnoreCase)));
  if(png==null)throw new InvalidOperationException("当前系统没有可用的 PNG 编码器。");
  using var sized=await textures.CreateFromExistingTextureAsync(frame,args,true,"星匣 · 封面取景",token).ConfigureAwait(false);
  using var buffer=new MemoryStream();
  await readback.SaveToStreamAsync(sized,png.ContainerGuid,buffer,null,true,true,token).ConfigureAwait(false);
  token.ThrowIfCancellationRequested();
  if(buffer.Length==0||buffer.Length>6*1024*1024)throw new InvalidDataException("截图大小异常，请重新取景。");
  return Convert.ToBase64String(buffer.GetBuffer(),0,(int)buffer.Length);
 }
 void UpdatePhoto(){
  var s=shot;if(s==null)return;
  if(!connected||path!=s.Root||(s.Pick!=""?!cfg.Picks.Any(x=>x.Id==s.Pick):s.Look!=""?!cfg.Dresses.ContainsKey(s.Look):!opened||focus!=s.Key||section!="模组详情"||!list.ContainsKey(s.Key))){
   EndPhoto();message="已退出拍摄，原封面未更改。";return;
  }
  if(s.Request?.IsCompleted==true){
   var t=s.Request;s.Request=null;
   try{
    s.Stopper.CancelAfter(Timeout.Infinite);
    s.Frame=t.GetAwaiter().GetResult();
    if(s.Frame==null||s.Frame.Width<2||s.Frame.Height<2)throw new InvalidDataException("没有读到游戏画面，请重拍。");
   }catch(Exception e){s.Frame?.Dispose();s.Frame=null;PhotoError(s,e);}
  }
  if(s.Encoding?.IsCompleted==true&&!Busy){
   var t=s.Encoding;s.Encoding=null;
   try{
    var pixels=t.GetAwaiter().GetResult();
    EnsureConnection();Sync();
    if(s.Pick!=""){Run("lookpic",new JsonObject{{"capture",pixels},{"look",s.Pick},{"pick",true}},Array.Empty<string>());EndPhoto();return;}
    if(s.Look!=""){Run("lookpic",new JsonObject{{"capture",pixels},{"look",s.Look}},Array.Empty<string>());EndPhoto();return;}
    if(!list.TryGetValue(s.Key,out var title)||title!=s.Title)throw new InvalidOperationException("目标模组已变动，请返回衣柜确认。");
    Run("cover",new JsonObject{{"capture",pixels}},new[]{s.Key});
    EndPhoto();
   }catch(Exception e){PhotoError(s,e);}
  }
 }
 void CameraWindow(){
  var s=shot;if(s==null)return;
  var vp=ImGui.GetMainViewport();
  if(s.Frame!=null){ShotPreview(s,vp);return;}
  bool waiting=s.Due!=0||s.Request!=null;
  if(ImGui.IsKeyPressed(ImGuiKey.Escape,false)){
   if(s.Picking){s.Picking=false;s.Grab=0;}
   else if(waiting&&s.Request==null)s.Due=0;
   else{EndPhoto();return;}
  }
  if(s.Due>0&&Environment.TickCount64>=Math.Max(s.Due,uiSettled))Shutter(s,vp.ID);
  if(s.Request==null)FollowPart(s,vp.Pos,vp.Size);
  ShotFrame(s,vp.Pos,vp.Size,waiting);
  ShotBar(s,vp.Pos,vp.Size,waiting);
 }
 // Keeps a frame inside the picture and, when a shape is chosen, in that shape.
 static (Vector2 a,Vector2 b) Shape(Vector2 a,Vector2 b,Vector2 screen,float ratio,int pull){
  (a,b)=(Vector2.Min(a,b),Vector2.Max(a,b));
  a=Vector2.Clamp(a,Vector2.Zero,screen);b=Vector2.Clamp(b,Vector2.Zero,screen);
  if(ratio>0){
   var size=b-a;var center=(a+b)/2;
   bool sideOnly=(pull&(EdgeL|EdgeR))!=0&&(pull&(EdgeT|EdgeB))==0,topOnly=(pull&(EdgeT|EdgeB))!=0&&(pull&(EdgeL|EdgeR))==0;
   if(sideOnly||!topOnly&&size.X/Math.Max(1,size.Y)<ratio)size.Y=size.X/ratio;else size.X=size.Y*ratio;
   float fit=Math.Min(1,Math.Min(screen.X/size.X,screen.Y/size.Y));size*=fit;
   var at=center-size/2;
   if((pull&EdgeL)!=0)at.X=b.X-size.X;else if((pull&EdgeR)!=0)at.X=a.X;
   if((pull&EdgeT)!=0)at.Y=b.Y-size.Y;else if((pull&EdgeB)!=0)at.Y=a.Y;
   a=Vector2.Clamp(at,Vector2.Zero,screen-size);b=a+size;
  }
  return (a,b);
 }
 void ShotFrame(Shot s,Vector2 origin,Vector2 screen,bool waiting){
  var io=ImGui.GetIO();var mouse=io.MousePos-origin;
  var a=s.From*screen;var b=s.To*screen;
  float ratio=shotRatios[Math.Clamp(cfg.ShotRatio,0,2)],reach=11*u;
  int zone=0;
  string held=s.Auto&&s.Aimed?"已对准"+partNames[s.Slot]:"拖动位置";float gw=(s.Auto&&s.Aimed?126:92)*u;
  var grip=Pt((a.X+b.X)/2-gw/2,a.Y+10*u);var gripSize=Pt(gw,30*u);
  bool onBar=io.MousePos.X>=shotBarPos.X&&io.MousePos.Y>=shotBarPos.Y&&io.MousePos.X<=shotBarPos.X+shotBarSize.X&&io.MousePos.Y<=shotBarPos.Y+shotBarSize.Y;
  if(!waiting&&!onBar&&s.Grab==0&&!s.Picking){
   if(mouse.X>=grip.X&&mouse.X<=grip.X+gripSize.X&&mouse.Y>=grip.Y&&mouse.Y<=grip.Y+gripSize.Y)zone=Moving;
   else if(mouse.X>a.X-reach&&mouse.X<b.X+reach&&mouse.Y>a.Y-reach&&mouse.Y<b.Y+reach){
    if(Math.Abs(mouse.X-a.X)<reach)zone|=EdgeL;else if(Math.Abs(mouse.X-b.X)<reach)zone|=EdgeR;
    if(Math.Abs(mouse.Y-a.Y)<reach)zone|=EdgeT;else if(Math.Abs(mouse.Y-b.Y)<reach)zone|=EdgeB;
   }
  }
  // Away from the frame's edges the mouse belongs to the game, so the camera can still be turned.
  bool take=!waiting&&(s.Picking||s.Grab!=0||zone!=0);
  ImGui.SetNextWindowViewport(ImGui.GetMainViewport().ID);
  ImGui.SetNextWindowPos(origin,ImGuiCond.Always);ImGui.SetNextWindowSize(screen,ImGuiCond.Always);
  var flags=ImGuiWindowFlags.NoDecoration|ImGuiWindowFlags.NoMove|ImGuiWindowFlags.NoSavedSettings|ImGuiWindowFlags.NoBackground|ImGuiWindowFlags.NoNav|ImGuiWindowFlags.NoFocusOnAppearing|ImGuiWindowFlags.NoBringToFrontOnFocus|ImGuiWindowFlags.NoScrollWithMouse;
  if(!take)flags|=ImGuiWindowFlags.NoInputs;
  ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize,0f);ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding,0f);
  bool visible=BeginBare("###StarShotFrame",flags);
  ImGui.PopStyleVar(2);
  try{
   if(!visible)return;
   if(take){
    At(origin);ImGui.InvisibleButton("shotArea",screen);
    if(ImGui.IsItemActivated()){
     s.Grab=s.Picking?1:zone;s.Origin=mouse;s.Start=a;s.End=b;s.Auto=false;
    }
    ImGui.SetMouseCursor(s.Picking||s.Grab==1?ImGuiMouseCursor.Hand:(s.Grab!=0?s.Grab:zone) switch{
     Moving=>ImGuiMouseCursor.ResizeAll,EdgeL or EdgeR=>ImGuiMouseCursor.ResizeEw,EdgeT or EdgeB=>ImGuiMouseCursor.ResizeNs,
     EdgeL|EdgeT or EdgeR|EdgeB=>ImGuiMouseCursor.ResizeNwse,_=>ImGuiMouseCursor.ResizeNesw});
   }
   if(s.Grab!=0){
    var move=mouse-s.Origin;
    if(s.Grab==1){
     var drag=Vector2.Clamp(mouse,Vector2.Zero,screen);
     int pull=(drag.X<s.Origin.X?EdgeL:EdgeR)|(drag.Y<s.Origin.Y?EdgeT:EdgeB);
     (a,b)=Shape(s.Origin,drag,screen,ratio,pull);
    }else if(s.Grab==Moving){
     var size=s.End-s.Start;a=Vector2.Clamp(s.Start+move,Vector2.Zero,screen-size);b=a+size;
    }else{
     a=s.Start;b=s.End;float least=60*u;
     if((s.Grab&EdgeL)!=0)a.X=Math.Min(a.X+move.X,b.X-least);if((s.Grab&EdgeR)!=0)b.X=Math.Max(b.X+move.X,a.X+least);
     if((s.Grab&EdgeT)!=0)a.Y=Math.Min(a.Y+move.Y,b.Y-least);if((s.Grab&EdgeB)!=0)b.Y=Math.Max(b.Y+move.Y,a.Y+least);
     (a,b)=Shape(a,b,screen,ratio,s.Grab);
    }
    bool enough=b.X-a.X>40*u&&b.Y-a.Y>40*u;
    if(enough){s.From=a/screen;s.To=b/screen;}
    if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)){
     // A plain click while picking is not a frame. Keep the old one and stay in picking.
     if(s.Grab!=1||enough)s.Picking=false;
     s.Grab=0;
    }
   }
   bool blank=s.Picking&&s.Grab==0;
   var shade=Col(0x060a12,blank?.42f:.5f);var p=origin+a;var q=origin+b;var end=origin+screen;
   if(blank)Rect(origin,screen,shade);
   else{
    Rect(origin,Pt(screen.X,a.Y),shade);Rect(Pt(origin.X,q.Y),Pt(screen.X,end.Y-q.Y),shade);
    Rect(Pt(origin.X,p.Y),Pt(a.X,b.Y-a.Y),shade);Rect(Pt(q.X,p.Y),Pt(end.X-q.X,b.Y-a.Y),shade);
   }
   var light=Col(0xf3f8ff);
   if(blank){
    var c=origin+screen/2;
    string tip="按住鼠标，拖出想拍的范围";float wide=Measure(tip)+56*u;
    Rect(c-Pt(wide/2,26*u),Pt(wide,52*u),Col(0x0d1420,.86f),12*u);Label(c,tip,light,F,true);
    return;
   }
   Border(p,b-a,light,0,2*u);
   var thin=new Vector4(light.X,light.Y,light.Z,.2f);
   for(int i=1;i<3;i++){float x=p.X+(b.X-a.X)*i/3,y=p.Y+(b.Y-a.Y)*i/3;Line(Pt(x,p.Y),Pt(x,q.Y),thin);Line(Pt(p.X,y),Pt(q.X,y),thin);}
   if(waiting){
    string count=s.Request==null?Math.Max(1,(s.Due-Environment.TickCount64+999)/1000).ToString():"";
    var c=(p+q)/2;
    if(count!=""){DL.AddCircleFilled(c,34*u,C(Col(0x0d1420,.8f)),40);Label(c,count,light,F*1.3f,true);}
    return;
   }
   foreach(var corner in new[]{p,Pt(q.X,p.Y),q,Pt(p.X,q.Y),Pt((p.X+q.X)/2,p.Y),Pt((p.X+q.X)/2,q.Y),Pt(p.X,(p.Y+q.Y)/2),Pt(q.X,(p.Y+q.Y)/2)}){
    DL.AddCircleFilled(corner,6.5f*u,C(Col(0x0d1420,.9f)),20);DL.AddCircleFilled(corner,4.6f*u,C(light),20);
   }
   grip=origin+Pt((a.X+b.X)/2-gw/2,a.Y+10*u);
   Rect(grip,gripSize,Col(0x0d1420,zone==Moving||s.Grab==Moving?.95f:.72f),15*u);Label(grip+gripSize/2,held,light,F*.9f,true);
   string dims=(int)MathF.Round(b.X-a.X)+" × "+(int)MathF.Round(b.Y-a.Y);
   var tag=Pt(q.X-Measure(dims)-20*u,q.Y-F-18*u);
   Rect(tag,Pt(Measure(dims)+12*u,F+10*u),Col(0x0d1420,.72f),7*u);Label(tag+Pt(6*u,5*u),dims,light,F);
  }finally{ImGui.End();}
 }
 void ShotBar(Shot s,Vector2 origin,Vector2 screen,bool waiting){
  var size=Pt(Math.Min(screen.X*.96f,694*u),(s.Error!=""?152:122)*u);
  ImGui.SetNextWindowViewport(ImGui.GetMainViewport().ID);
  ImGui.SetNextWindowSize(size,ImGuiCond.Always);
  ImGui.SetNextWindowPos(origin+Pt(screen.X/2,screen.Y-22*u),ImGuiCond.Appearing,Pt(.5f,1));
  bool visible=BeginBare("拍摄封面###StarShotBar",ImGuiWindowFlags.NoDecoration|ImGuiWindowFlags.NoSavedSettings|ImGuiWindowFlags.NoScrollWithMouse);
  try{
   if(!visible)return;
   var p=shotBarPos=ImGui.GetWindowPos();shotBarSize=size;
   Icon("Image",p+Pt(18*u,15*u),22*u,teal);
   Label(p+Pt(50*u,17*u),"拍封面  ·  "+s.Title,ink,F,false,size.X-320*u,true);
   float right=size.X-48*u;
   At(p+Pt(right,9*u));if(IconButton("closeShot","X","不拍了，返回",34*u)){EndPhoto();return;}
   string hide="隐藏游戏界面";float wide=Measure(hide)+48*u;
   At(p+Pt(right-wide,15*u));
   bool click=ImGui.InvisibleButton("shotUi",Pt(wide,24*u));
   if(ImGui.IsItemHovered())ImGui.SetTooltip("打开后，血条、聊天和名字都不会入镜，拍完自动恢复。\n插件的窗口无论如何都不会入镜。");
   ToggleDraw(p+Pt(right-wide,16*u),cfg.ShotHideUi);Label(p+Pt(right-wide+43*u,26*u-F/2),hide,ink,F);
   if(click){cfg.ShotHideUi=!cfg.ShotHideUi;Save();}
   At(p+Pt(18*u,60*u));
   if(waiting){
    if(WideButton("stopShot","取消","",100*u)){if(s.Request!=null)EndPhoto();else s.Due=0;return;}
    Same();ImGui.AlignTextToFramePadding();Hint(s.Request==null?"正在倒计时，可以先摆好姿势":"正在读取画面…");
    return;
   }
   if(WideButton("shotNow","拍下框里的画面","Image",176*u,true)){s.Error="";s.Picking=false;s.Due=Environment.TickCount64;}
   Same();if(WideButton("shotLater","3 秒后拍","Clock3",116*u)){s.Error="";s.Picking=false;s.Due=Environment.TickCount64+3000;}
   Same();if(WideButton("shotPick",s.Picking?"正在框选":"重新框选","ScanLine",120*u)){s.Picking=!s.Picking;s.Auto=false;}
   Same(0,18*u);
   for(int i=0;i<3;i++){
    if(i>0)Same(0,2*u);
    var at=P();float part=Measure(shotNames[i])+20*u;bool on=cfg.ShotRatio==i;
    if(Hit("ratio"+i,at,Pt(part,40*u),out var over)&&!on){
     cfg.ShotRatio=i;Save();
     var (a,b)=Shape(s.From*screen,s.To*screen,screen,shotRatios[i],0);s.From=a/screen;s.To=b/screen;
    }
    if(on||over)Rect(at+Pt(0,4*u),Pt(part,32*u),on?active:panel,8*u);
    Label(at+Pt(part/2,20*u),shotNames[i],on?ink:muted,F,true);
   }
   if(s.Error!="")Label(p+Pt(18*u,118*u),s.Error,danger,F,false,size.X-36*u);
  }finally{ImGui.End();}
 }
 static void Same(float offset,float gap)=>ImGui.SameLine(offset,gap);
 void ShotPreview(Shot s,ImGuiViewportPtr vp){
  var frame=s.Frame;var original=Pt(frame.Width,frame.Height);var work=vp.WorkSize;
  float side=252*u,pad=24*u;
  float scale=Math.Min(Math.Min(work.X*.92f-side-pad*3,760*u)/original.X,Math.Min(work.Y*.8f-150*u,560*u)/original.Y);
  var picture=original*scale;
  var size=Pt(Math.Max(picture.X,300*u)+side+pad*3,Math.Max(picture.Y,250*u)+150*u);
  ImGui.SetNextWindowViewport(vp.ID);
  ImGui.SetNextWindowSize(size,ImGuiCond.Always);
  ImGui.SetNextWindowPos(vp.WorkPos+work/2,ImGuiCond.Always,Pt(.5f,.5f));
  bool visible=BeginBare("封面预览###StarShotPreview",ImGuiWindowFlags.NoDecoration|ImGuiWindowFlags.NoMove|ImGuiWindowFlags.NoSavedSettings|ImGuiWindowFlags.NoScrollWithMouse);
  try{
   if(!visible)return;
   var p=ImGui.GetWindowPos();bool saving=s.Encoding!=null;
   Label(p+Pt(pad,20*u),"就用这张吗？",ink,F*1.25f,false,0,true);
   var room=Pt(size.X-side-pad*3,size.Y-150*u);
   var at=p+Pt(pad,58*u)+(room-picture)/2;
   DL.AddImageRounded(frame.Handle,at,at+picture,Vector2.Zero,Vector2.One,0xffffffff,8*u*roundness);Border(at,picture,edge,8*u);
   var card=p+Pt(size.X-side-pad,58*u);
   Label(card,s.Pick!=""?"在精选里的样子":"在衣柜里的样子",muted,F);
   card+=Pt(0,F+12*u);
   var box=s.Pick!=""?Pt(side*.72f,side*.85f):Pt(side,side/1.6f);
   Rect(card,box+Pt(0,48*u),panel,10*u);
   // Tall pictures are shown whole in the wardrobe, wide ones fill the card.
   bool fit=s.Pick==""&&original.Y>original.X;
   float zoom=fit?Math.Min(box.X/original.X,box.Y/original.Y):Math.Max(box.X/original.X,box.Y/original.Y);
   var crop=fit?Vector2.Zero:(Vector2.One-box/(original*zoom))/2;var shift=fit?(box-original*zoom)/2:Vector2.Zero;
   DL.AddImageRounded(frame.Handle,card+shift,card+box-shift,crop,Vector2.One-crop,0xffffffff,10*u*roundness);
   Label(card+Pt(12*u,box.Y+(48*u-F)/2),s.Title,ink,F,false,box.X-24*u);Border(card,box+Pt(0,48*u),edge,10*u);
   At(p+Pt(pad,size.Y-66*u));
   if(saving){ImGui.AlignTextToFramePadding();Hint("正在保存…");return;}
   if(ImGui.IsKeyPressed(ImGuiKey.Escape,false)){EndPhoto();return;}
   if(WideButton("useShot",s.Pick!=""?"就用这张":"设为封面","Check",148*u,true,44)){s.Error="";s.Stopper.CancelAfter(TimeSpan.FromSeconds(15));s.Encoding=EncodeCover(s);}
   Same();if(WideButton("redoShot","重拍","RotateCcw",108*u,false,44)){s.Frame.Dispose();s.Frame=null;s.Error="";return;}
   Same();if(WideButton("dropShot","不要了","",92*u,false,44)){EndPhoto();return;}
   if(s.Error!=""){Same();ImGui.AlignTextToFramePadding();ImGui.PushStyleColor(ImGuiCol.Text,danger);ImGui.TextUnformatted(Brief(s.Error,40));ImGui.PopStyleColor();}
  }finally{ImGui.End();}
 }
}
