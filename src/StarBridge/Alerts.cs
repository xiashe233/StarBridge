using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using Dalamud.Bindings.ImGui;
namespace StarBridge;
public sealed partial class Plugin {
 sealed class Receipt {
  public string Folder="",Name="",Title="",Detail="",Context="",Pic="",Time="",Root="",File="",Kind="";
  public int Count=1;
 }
 Receipt activeReceipt;
 readonly List<Receipt> waiting=new();
 readonly HashSet<string> recentlySeen=new(StringComparer.OrdinalIgnoreCase);
 int unread;
 long receiptStart;
 string jumpMessage="";
 bool Jump(string folder){
  jumpMessage="";
  try{
   EnsureConnection();Sync();
   if(!list.ContainsKey(folder))throw new Exception("列表中还没找到该模组，请先同步。");
   int rc=pi.GetIpcSubscriber<int,string,string,int>("Penumbra.OpenMainWindow.V5").InvokeFunc(1,folder,"");
   if(rc!=0)throw new Exception(rc==3?"Penumbra 未找到此模组，请先同步。":"Penumbra 未打开，返回码 "+rc);
   return true;
  }catch(Exception e){
   message=jumpMessage="定位失败  "+e.Message;
   return false;
  }
 }
 void SetReceipt(Receipt r){activeReceipt=r;receiptStart=Environment.TickCount64;jumpMessage="";}
 void NextReceipt(){
  SetReceipt(null);
  while(waiting.Count>0){
   var r=waiting[0];waiting.RemoveAt(0);
   if(r.Kind=="ask"&&WaitIndex(r.File)<0)continue;
   SetReceipt(r);break;
  }
 }
 void Alert(Receipt r){
  r.Time=DateTime.Now.ToString("MM/dd HH:mm");r.Root=path;
  if(r.Kind!="ask"){
   cfg.Receipts.Insert(0,r);
   if(cfg.Receipts.Count>100)cfg.Receipts.RemoveRange(100,cfg.Receipts.Count-100);
   unread++;
  }
  if(!cfg.Notify&&r.Kind!="ask")return;
  if(activeReceipt?.Kind=="ask"&&r.Kind=="done")
   try{toast?.ShowNormal("星匣   "+r.Title+"  "+Brief(r.Name,44));}catch{}
  if(r.Kind=="ask"){
   waiting.RemoveAll(w=>w.Kind=="ask"&&SameDownload(w.File,r.File));
   if(activeReceipt?.Kind=="ask"&&SameDownload(activeReceipt.File,r.File)){SetReceipt(r);return;}
  }
  if(activeReceipt==null||activeReceipt.Kind=="demo"){SetReceipt(r);return;}
  var last=waiting.Count==0?activeReceipt:waiting[^1];
  if(cfg.MergeAlerts&&last.Kind is "done" or "group"&&r.Kind=="done"){
   var group=new Receipt{Kind="group",Title="多件模组已安装",Name=r.Name,Count=last.Count+1,Root=path,
     Pic=r.Pic,Time=r.Time,Detail="最近安装  "+r.Name,Context="查看每件模组的汉化与启用情况"};
   group.Name=group.Count+" 件已加入 Penumbra";
   if(waiting.Count==0)SetReceipt(group);else waiting[^1]=group;
  }else{
   waiting.Add(r);
   if(waiting.Count>100)waiting.RemoveAt(0);
  }
 }
 void ExternalArrival(string folder,string title){
  if(!recentlySeen.Add(folder))return;
  Alert(new Receipt{Folder=folder,Title="已加入 Penumbra",Name=title,Kind="done",
   Detail="已在模组列表中确认",Context="外部同步   ·   汉化与启用状态请在列表中核对"});
  Save();
 }
 void QueueFailure(Job j,string fail){
  Alert(new Receipt{Title=j.Op=="install"?"安装未完成":"未能读取这个包",Name=Path.GetFileName(j.File),Kind="error",
   Detail=fail,Context="在下载中心重新选择或检查原包"});
 }
 void PendingCard(JsonObject r){
  string f=Str(r,"file"),stage=Str(r,"stage");
  var warning=Yes(r,"warning");
  var msg=stage=="unknown"?"未识别到可用模组":stage=="probe"?"发现压缩包，等待确认":warning?"可能与已有模组重叠":"请选择要安装的版本";
  if(stage=="probe"&&Str(r,"kind")=="encrypted")msg="这个包需要解压密码";
  Alert(new Receipt{File=f,Title=msg,Name=Path.GetFileName(f),Kind="ask",Pic=Str(r,"pic"),
    Detail=Str(r,"msg"),Context=stage=="probe"?"尚未解压   ·   请确认文件来源":"可在下载中心查看，也可以跳过"});
 }
 void ReceiveResults(JsonObject r,Job j){
  var results=Arr(r,"results");
  foreach(var v in results){
   string status=Str(v,"status"),folder=Str(v,"folder"),name=Str(v,"name");
   if(status=="overlap")continue;
   if(status=="installed"){Installed(folder,name,v,false);continue;}
   bool dup=status=="duplicate";
   Alert(new Receipt{Kind=dup?"dup":"error",Name=name,Title=dup?"已有相同模组":"安装未完成",
    Detail=Str(v,"reason"),Context=dup?"已跳过重复包":"请查看安装记录中的原因"});
  }
  if(results.Count==0)foreach(var a in Arr(r,"added"))Installed(a.ToString(),a.ToString(),null,j.Op=="move");
 }
 void Installed(string folder,string name,JsonNode v,bool copy){
  int count=v?["translated"]?.GetValue<int>()??0,total=v?["candidates"]?.GetValue<int>()??0;
  bool registered=list.TryGetValue(folder,out var known);
  var mode=Str(v,"mode");
  var r=new Receipt{Folder=folder,Name=registered?known:name,Kind=registered?"done":"missing",Pic=Str(v,"pic")};
  r.Title=!registered?"文件已写入，等待登记":copy?"已生成并登记副本":count==0?"安装成功":count<total?"已安装，部分汉化":"安装并汉化成功";
  r.Detail=copy?"请检查新副本的替换目标":count>0?(mode=="api"?"API ":"本地")+"汉化 "+count+(count<total?" / "+total:"")+" 项":Str(v,"reason","已保留原文");
  if(registered){
   recentlySeen.Add(folder);
   var on=EnabledNow(folder);
   r.Context=(currentName.Length>0?currentName:"当前合集")+"    ·    "+(on==true?"已启用":on==false?"未启用":"尚未读取启用状态");
   if(count>0)r.Detail="已加入 Penumbra，"+r.Detail;
  }else r.Context="Penumbra 列表还没有此项，点击重新同步";
  Alert(r);
 }
 void DrawReceipt(){
  var r=activeReceipt;
  if(r==null)return;
  if(r.Kind=="ask"&&WaitIndex(r.File)<0){NextReceipt();return;}
  bool ask=r.Kind=="ask",ok=r.Kind is "done" or "group" or "demo";
  var viewport=ImGui.GetMainViewport();
  var size=Pt(444*u,275*u);
  ImGui.SetNextWindowPos(viewport.WorkPos+viewport.WorkSize-new Vector2(19*u),ImGuiCond.Always,Vector2.One);
  ImGui.SetNextWindowSize(size,ImGuiCond.Always);
  ImGui.SetNextWindowViewport(viewport.ID);
  var flags=ImGuiWindowFlags.NoDecoration|ImGuiWindowFlags.NoMove|ImGuiWindowFlags.NoSavedSettings|ImGuiWindowFlags.NoFocusOnAppearing|ImGuiWindowFlags.NoNav|ImGuiWindowFlags.NoScrollWithMouse;
  bool visible=ImGui.Begin("星匣提醒###StarCofferReceipt",flags);
  try{
   if(!visible)return;
   var a=ImGui.GetWindowPos();var tint=ok?good:gold;
   Paint(a+Vector2.One,size-new Vector2(2),Glass?Col(0xe9f6ff,.97f):Col(0x1d2836,.99f),13*u);
   Border(a+new Vector2(3*u),size-new Vector2(6*u),gold,12*u);
   Grad(a+new Vector2(9*u),Pt(size.X-18*u,135*u),new Vector4(tint.X,tint.Y,tint.Z,.11f),Vector4.Zero);
   Icon(ok?"Gem":ask?"FileArchive":"CircleAlert",a+Pt(23*u,23*u),24*u,tint);
   Label(a+Pt(57*u,25*u),r.Title,tint,F*1.1f,false,258*u,true);
   Label(a+Pt(362*u,35*u),r.Kind=="demo"?"演示":waiting.Count>0?"还有 "+waiting.Count+" 条":ask?"待确认":"刚刚",muted,F*.82f,true,73*u);
   At(a+Pt(394*u,19*u));bool close=IconButton("dismiss","X","关闭此提醒",30*u);
   ImageBox(r.Pic,a+Pt(24*u,69*u),Pt(112*u,76*u),7*u,ask?"FileArchive":"PackageCheck");
   Label(a+Pt(151*u,73*u),r.Name,ink,F*1.24f,false,270*u,true);
   Label(a+Pt(151*u,112*u),r.Detail,muted,F*.91f,false,267*u);
   Icon("Layers",a+Pt(24*u,160*u),20*u,muted);
   Label(a+Pt(53*u,161*u),jumpMessage==""?r.Context:jumpMessage,jumpMessage==""?muted:gold,F*.91f,false,365*u);
   if(ImGui.IsWindowHovered()){
    var mouse=ImGui.GetMousePos()-a;
    if(mouse.Y>=66*u&&mouse.Y<190*u)ImGui.SetTooltip(Brief(r.Name+"\n"+r.Detail+"\n"+(jumpMessage==""?r.Context:jumpMessage),220));
    receiptStart=Environment.TickCount64;
   }
   Line(a+Pt(24*u,197*u),a+Pt(size.X-24*u,197*u),edge);
   string cta=r.Kind switch{"done"=>"在 Penumbra 中查看","ask"=>"去下载中心确认","missing"=>"重新同步","error"=>"查看安装记录","demo"=>"结束演示",_=>"查看安装记录"};
   At(a+Pt(24*u,212*u));
   close|=WideButton("closeToast",ask?"稍后":"关闭","X",102*u);
   Same();
   if(WideButton("openToast",cta,r.Kind=="missing"?"RefreshCw":"ArrowUpRight",282*u,true)){
    close=true;
    if(r.Kind=="done")close=Jump(r.Folder);
    else if(r.Kind!="demo"){
     if(r.Kind=="missing")Open("","sync");
     else{Show();if(ask)ShowPendingFile(r.File);Navigate(ask?"下载中心":"安装记录");}
    }
   }
   if(close||!ask&&cfg.AlertSeconds>0&&Environment.TickCount64-receiptStart>=cfg.AlertSeconds*1000L)NextReceipt();
  }finally{ImGui.End();}
 }
 int receiptPage;
 void ReceiptHistory(){
  unread=0;
  if(cfg.Receipts.Count==0){Hint("完成安装后，最新的结果会显示在这里。");return;}
  Gold("安装结果   ·   最近 100 条");
  if(cfg.Receipts.Count>6)Pager("receipts",ref receiptPage,cfg.Receipts.Count,6);
  int i=0;
  foreach(var item in cfg.Receipts.Skip(receiptPage*6).Take(6)){
   ImGui.PushID(i++);
   try{
    if(item.Root==path&&item.Folder!=""){
     if(B("在 Penumbra 查看"))Jump(item.Folder);Same();
    }
    Wrap(item.Time+"     "+item.Title+"     "+item.Name);
    Hint(item.Detail+"   ·   "+item.Context);
   }finally{ImGui.PopID();}
  }
  Div();Gold("处理日志");
 }
 void AlertSettings(){
  Hint("安装结果显示在游戏右下角。收起星匣后也能看到，点击按钮才会打开 Penumbra。");
  if(Switch("安装完成后弹出提醒",ref cfg.Notify)){
   if(!cfg.Notify){waiting.RemoveAll(w=>w.Kind!="ask");if(activeReceipt?.Kind!="ask")NextReceipt();}
   Save();
  }
  Hint("关闭后仍会保留安装记录。需要确认的包会另外提醒。");
  Div();Gold("停留时间");
  foreach(int sec in new[]{0,10,30}){
   if(sec>0)Same();
   if(Tab(sec==0?"手动关闭":sec+" 秒",cfg.AlertSeconds==sec)){cfg.AlertSeconds=sec;Save();}
  }
  if(Switch("连续安装时合并成功提醒",ref cfg.MergeAlerts))Save();
  Hint("合并后可在安装记录里分别查看每件模组。压缩包始终逐个确认。");
  Div();Gold("试播提醒");
  string[] labels={"已汉化","无需翻译","仅安装","等待登记","安装失败","多个完成","重复包"};
  string[] titles={"安装并汉化成功","安装成功","安装成功","文件已写入，等待登记","安装未完成","多件模组已安装","已有相同模组"};
  string[] notes={"已加入 Penumbra，汉化 12 项","没有可汉化的英文","已保留原文","请稍后重新同步","请检查压缩包是否完整","可在安装记录逐个查看","已跳过重复包"};
  for(int i=0;i<labels.Length;i++){
   if(i%4>0)Same();
   if(B(labels[i])){
    if(activeReceipt!=null&&activeReceipt.Kind!="demo")waiting.Insert(0,activeReceipt);
    SetReceipt(new Receipt{Kind="demo",Name=i==5?"3 件已加入 Penumbra":"Moon Dress",Context="仅演示，不会安装或启用模组",Title=titles[i],Detail=notes[i]});
   }
  }
 }
}
