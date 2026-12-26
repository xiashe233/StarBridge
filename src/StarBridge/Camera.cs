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
public sealed partial class Plugin {
 ITextureReadbackProvider readback;
 sealed class Shot {
  public string Root,Key,Title,Error="";
  public long Due;
  public CancellationTokenSource Stopper=new();
  public Task<IDalamudTextureWrap> Request;
  public IDalamudTextureWrap Frame;
  public Task<string> Encoding;
  public float Zoom=1;
  public int Ratio;
  public Vector2 Center=new(.5f),Offset;
 }
 Shot shot;
 void BeginPhoto(string key){
  if(readback==null||textures==null)throw new Exception("卫月截图服务未就绪，可以拖入图片替换封面。");
  if(Busy||!connected||!list.TryGetValue(key,out string name))throw new Exception("请等待模组同步后再拍摄。");
  EndPhoto();shot=new Shot{Key=key,Root=path,Title=name};
 }
 void EndPhoto(){
  var s=shot;shot=null;
  if(s==null)return;
  s.Stopper.Cancel();s.Stopper.Dispose();
  s.Frame?.Dispose();
  if(s.Request!=null)_=s.Request.ContinueWith(t=>{
   if(t.IsCompletedSuccessfully)t.Result?.Dispose();else _=t.Exception;
  },TaskScheduler.Default);
  if(s.Encoding!=null)_=s.Encoding.ContinueWith(t=>{_=t.Exception;},TaskScheduler.Default);
 }
 static (Vector2 a,Vector2 b) Bounds(int width,int height,int ratio,float zoom,Vector2 center){
  float aspect=width/(float)height;
  float target=ratio==1?.75f:ratio==2?aspect:2f;
  Vector2 size=Pt(Math.Min(1,target/aspect),Math.Min(1,aspect/target))/Math.Clamp(zoom,1,5);
  Vector2 a=Vector2.Clamp(center-size*.5f,Vector2.Zero,Vector2.One-size);
  return (a,Vector2.Min(a+size,Vector2.One));
 }
 static void Recenter(Shot s){s.Center=new(.5f);s.Zoom=1;}
 static void Arm(Shot s,int delayMs){
  s.Due=Environment.TickCount64+delayMs;s.Error="";
 }
 void Shutter(Shot s,uint id){
  s.Due=0;
  try{
   s.Stopper.CancelAfter(TimeSpan.FromSeconds(12));
   s.Request=textures.CreateFromImGuiViewportAsync(new ImGuiViewportTextureArgs{
    ViewportId=id,AutoUpdate=false,TakeBeforeImGuiRender=true,KeepTransparency=false,
    Uv0=Vector2.Zero,Uv1=Vector2.One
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
  var (a,b)=Bounds(frame.Width,frame.Height,s.Ratio,s.Zoom,s.Center);
  var crop=(b-a)*Pt(frame.Width,frame.Height);
  float scale=Math.Min(1,Math.Min(1260/crop.X,960/crop.Y));
  var args=new TextureModificationArgs{
   Uv0=a,Uv1=b,MakeOpaque=true,
   NewWidth=Math.Max(1,(int)MathF.Round(crop.X*scale)),NewHeight=Math.Max(1,(int)MathF.Round(crop.Y*scale))
  };
  var png=readback.GetSupportedImageEncoderInfos().FirstOrDefault(c=>c.MimeTypes.Any(m=>m.Equals("image/png",StringComparison.OrdinalIgnoreCase)));
  if(png==null)throw new InvalidOperationException("当前系统没有可用的 PNG 编码器。");
  using var cropped=await textures.CreateFromExistingTextureAsync(frame,args,true,"星匣 · 封面取景",token).ConfigureAwait(false);
  using var buffer=new MemoryStream();
  await readback.SaveToStreamAsync(cropped,png.ContainerGuid,buffer,null,true,true,token).ConfigureAwait(false);
  token.ThrowIfCancellationRequested();
  if(buffer.Length==0||buffer.Length>6*1024*1024)throw new InvalidDataException("截图大小异常，请重新取景。");
  return Convert.ToBase64String(buffer.GetBuffer(),0,(int)buffer.Length);
 }
 void UpdatePhoto(){
  var s=shot;if(s==null)return;
  if(!opened||!connected||path!=s.Root||focus!=s.Key||section!="模组详情"||!list.ContainsKey(s.Key)){
   EndPhoto();message="已退出拍摄，原封面未更改。";return;
  }
  if(s.Request?.IsCompleted==true){
   var t=s.Request;s.Request=null;
   try{
    s.Stopper.CancelAfter(Timeout.Infinite);
    s.Frame=t.GetAwaiter().GetResult();
    if(s.Frame==null||s.Frame.Width<2||s.Frame.Height<2)throw new InvalidDataException("没有读到游戏画面，请重拍。");
    Recenter(s);
   }catch(Exception e){s.Frame?.Dispose();s.Frame=null;PhotoError(s,e);}
  }
  if(s.Encoding?.IsCompleted==true&&!Busy){
   var t=s.Encoding;s.Encoding=null;
   try{
    var pixels=t.GetAwaiter().GetResult();
    EnsureConnection();Sync();
    if(!list.TryGetValue(s.Key,out var title)||title!=s.Title)throw new InvalidOperationException("目标模组已变动，请返回衣柜确认。");
    Run("cover",new JsonObject{{"capture",pixels}},new[]{s.Key});
    EndPhoto();
   }catch(Exception e){PhotoError(s,e);}
  }
 }
 void CameraWindow(){
  var s=shot;if(s==null)return;
  var vp=ImGui.GetMainViewport();var work=vp.WorkSize;
  if(s.Due>0&&Environment.TickCount64>=s.Due)Shutter(s,vp.ID);
  bool preview=s.Frame!=null;
  float width=Math.Min(work.X*.95f,(preview?975:745)*u);
  float height=preview?Math.Min(work.Y*.94f,Math.Min(790*u,(width-44*u)*.563f+203*u)):s.Error!=""?165*u:109*u;
  ImGui.SetNextWindowViewport(vp.ID);
  ImGui.SetNextWindowSize(Pt(width,height),ImGuiCond.Always);
  ImGui.SetNextWindowPos(vp.WorkPos+Pt(work.X*.5f,preview?work.Y*.5f:24*u),ImGuiCond.Always,Pt(.5f,preview?.5f:0));
  bool visible=ImGui.Begin("拍摄封面###StarCoverCamera",ImGuiWindowFlags.NoDecoration|ImGuiWindowFlags.NoMove|ImGuiWindowFlags.NoSavedSettings|ImGuiWindowFlags.NoScrollWithMouse);
  try{
   if(!visible)return;
   var p=ImGui.GetWindowPos();
   Icon("Image",p+Pt(21*u,16*u),25*u,gold);
   Label(p+Pt(58*u,19*u),(preview?"封面预览":"试穿拍摄")+"   /   "+s.Title,gold,F,false,width-128*u);
   At(p+Pt(width-53*u,9*u));
   if(IconButton("closeCamera","X","放弃拍摄，返回详情",36*u)||ImGui.IsKeyPressed(ImGuiKey.Escape,false)){EndPhoto();return;}
   if(preview){PhotoPreview(s,p,width,height);return;}
   At(p+Pt(20*u,53*u));
   if(s.Due!=0||s.Request!=null){
    if(B("取消")){EndPhoto();return;}
    Same();Gold(s.Request==null?"倒计时   "+Math.Max(1,(s.Due-Environment.TickCount64+999)/1000)+" 秒":"正在读取游戏画面…");
   }else{
    if(Primary("立即拍摄"))Arm(s,0);
    Same();if(B("3 秒后拍摄"))Arm(s,3000);
    Same();if(B("返回")){EndPhoto();return;}
    Same();Hint("可调整镜头。游戏界面可能入镜。");
    if(s.Error!=""){At(p+Pt(20*u,106*u));Gold(s.Error);}
   }
  }finally{ImGui.End();}
 }
 void PhotoPreview(Shot s,Vector2 p,float w,float h){
  var frame=s.Frame;var original=Pt(frame.Width,frame.Height);
  float scale=Math.Max(.01f,Math.Min((w-44*u)/original.X,(h-200*u)/original.Y));
  var size=original*scale;var corner=p+Pt((w-size.X)/2,53*u);
  bool saving=s.Encoding!=null;
  Hit("frame",corner,size,out bool over);
  var mouse=(ImGui.GetMousePos()-corner)/size;
  if(!saving){
   if(over&&ImGui.GetIO().MouseWheel!=0)s.Zoom=Math.Clamp(s.Zoom+ImGui.GetIO().MouseWheel*.15f,1,5);
   if(ImGui.IsItemActivated()){
    var (lo,hi)=Bounds(frame.Width,frame.Height,s.Ratio,s.Zoom,s.Center);
    s.Offset=mouse.X>=lo.X&&mouse.X<=hi.X&&mouse.Y>=lo.Y&&mouse.Y<=hi.Y?(lo+hi)/2-mouse:Vector2.Zero;
   }
   if(ImGui.IsItemActive())s.Center=mouse+s.Offset;
  }
  var (from,to)=Bounds(frame.Width,frame.Height,s.Ratio,s.Zoom,s.Center);
  s.Center=(from+to)*.5f;
  DL.AddImage(frame.Handle,corner,corner+size);
  var a=corner+from*size;var b=corner+to*size;var end=corner+size;
  var shade=Col(0x050914,.67f);
  Rect(corner,Pt(size.X,a.Y-corner.Y),shade);Rect(Pt(corner.X,b.Y),Pt(size.X,end.Y-b.Y),shade);
  Rect(Pt(corner.X,a.Y),Pt(a.X-corner.X,b.Y-a.Y),shade);Rect(Pt(b.X,a.Y),Pt(end.X-b.X,b.Y-a.Y),shade);
  Border(a,b-a,Col(0xffda91),1,2);
  var row=p+Pt(20*u,h-133*u);
  if(saving){Label(row,"正在处理选区…",gold);return;}
  Label(row,s.Error!=""?s.Error:"拖动选框调整位置，滚轮缩放。仅保存框内画面，请避开聊天等隐私信息。",s.Error!=""?gold:muted,F,false,w-40*u);
  At(row+Pt(0,30*u));
  string[] labels={"衣柜横图","人物竖图","原比例"};
  for(int i=0;i<3;i++){
   if(i>0)Same();
   if(Tab(labels[i],s.Ratio==i)){s.Ratio=i;Recenter(s);}
  }
  Same();ImGui.SetNextItemWidth(Math.Max(80*u,W()-123*u));ImGui.SliderFloat("##zoom",ref s.Zoom,1,5,"%.1f x");
  if(ImGui.IsItemHovered())ImGui.SetTooltip("缩放选框");
  Same();if(B("重置"))Recenter(s);
  At(row+Pt(0,78*u));
  if(Primary("设为封面")){
   s.Error="";s.Stopper.CancelAfter(TimeSpan.FromSeconds(15));s.Encoding=EncodeCover(s);
  }
  Same();if(B("重新拍摄")){
   s.Frame.Dispose();s.Frame=null;s.Error="";
  }
  Same();if(B("取消"))EndPhoto();
 }
}

