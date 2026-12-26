using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
namespace StarBridge;
public sealed partial class Plugin {
 IFontHandle titleFace;
 void LoadType(){
  try{
   titleFace=pi.UiBuilder.FontAtlas.NewDelegateFontHandle(step=>step.OnPreBuild(t=>t.AddDalamudDefaultFont(-1.18f)));
  }catch(Exception e){log.Debug(e,"星匣沿用卫月默认字体");}
 }
 bool folded,miniPlace;
 Vector2 miniPos;
 bool FoldButton(Vector2 p,bool expand){
  var sz=Pt(35*u,35*u);
  bool click=Hit("starFold",p,sz,out bool over);
  if(over){
   Rect(p,sz,active,7*u);
   ImGui.SetTooltip(expand?"展开星匣":"折叠为悬浮条，继续监听下载");
  }
  if(expand)Border(p+Pt(9*u,10*u),Pt(17*u,15*u),ink,2,1.6f);
  else Line(p+Pt(9*u,18*u),p+Pt(26*u,18*u),ink,1.8f);
  return click;
 }
 void Fold(Vector2 anchor){
  folded=true;
  if(!miniPlace){miniPos=anchor;miniPlace=true;}
 }
 void Compact(){
  var vp=ImGui.GetMainViewport();var size=Pt(Math.Min(382*u,vp.WorkSize.X),58*u);
  miniPos=Vector2.Clamp(miniPos,vp.WorkPos,Vector2.Max(vp.WorkPos,vp.WorkPos+vp.WorkSize-size));
  ImGui.SetNextWindowPos(miniPos,ImGuiCond.Always);
  ImGui.SetNextWindowSize(size,ImGuiCond.Always);
  ImGui.SetNextWindowViewport(vp.ID);
  bool show=ImGui.Begin("星匣 · 悬浮条###XaesStarFold",ImGuiWindowFlags.NoDecoration|ImGuiWindowFlags.NoSavedSettings|ImGuiWindowFlags.NoMove|ImGuiWindowFlags.NoScrollWithMouse);
  try{
   if(!show)return;
   var p=ImGui.GetWindowPos();DropWindow();
   Paint(p+Vector2.One,size-new Vector2(2),bar,12*u);Border(p+Vector2.One,size-new Vector2(2),gold,12*u);
   string status=Busy?progress:shot!=null?"封面拍摄":modelInstall!=null?"模型下载 "+modelProgress+"%":PendingDownloads>0?PendingDownloads+" 个包待确认":queue.Count>0?queue.Count+" 个排队中":!connected?"等待 Penumbra":watch?"下载监听中":"监听已暂停";
   Hit("miniDrag",p+Pt(4*u,4*u),Pt(size.X-88*u,50*u),out bool over);
   if(ImGui.IsItemActive()&&ImGui.IsMouseDragging(ImGuiMouseButton.Left))miniPos+=ImGui.GetIO().MouseDelta;
   if(over){
    if(ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))folded=false;
    ImGui.SetTooltip(status+"\n拖动可移动，双击展开");
   }
   Icon("Gem",p+Pt(13*u,14*u),30*u,gold);
   Label(p+Pt(51*u,19*u),"星匣",gold,F);
   DL.AddCircleFilled(p+Pt(111*u,29*u),4*u,C(Busy||PendingDownloads>0?gold:connected?good:muted),16);
   Label(p+Pt(123*u,19*u),status,ink,F,false,size.X-211*u);
   if(FoldButton(p+Pt(size.X-80*u,11*u),true))folded=false;
   At(p+Pt(size.X-42*u,11*u));if(IconButton("closeMini","X","关闭面板，保留后台任务",35*u)){opened=folded=false;}
  }finally{ImGui.End();}
 }
}
