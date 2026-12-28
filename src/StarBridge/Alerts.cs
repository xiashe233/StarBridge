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
  if(r.Kind is not ("ask" or "clash")){
   cfg.Receipts.Insert(0,r);
   if(cfg.Receipts.Count>100)cfg.Receipts.RemoveRange(100,cfg.Receipts.Count-100);
   unread++;logRows=null;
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
   Detail=fail,Context="打开安装记录可以重新安装",File=j.File});
 }
 void PendingCard(JsonObject r){
  string f=Str(r,"file"),stage=Str(r,"stage");
  var warning=Yes(r,"warning");
  var msg=r["changes"] is JsonObject changes&&changes.Count>0?"发现同款模组，请核对版本":stage=="unknown"?"未识别到可用模组":stage=="probe"?"发现压缩包，等待确认":warning?"可能与已有模组重叠":Arr(r,"names").Count==1?"有个包等你确认导入":"请选择要安装的版本";
  if(stage=="probe"&&Str(r,"kind")=="encrypted")msg="这个包需要解压密码";
  Alert(new Receipt{File=f,Title=msg,Name=Path.GetFileName(f),Kind="ask",Pic=Str(r,"pic"),
    Detail=stage=="choose"&&Arr(r,"names").Count==1&&!warning?"可以汉化后导入，也可以不翻译直接导入":Str(r,"msg"),Context=stage=="probe"?"尚未解压   ·   请确认文件来源":"可在下载中心查看，也可以跳过"});
 }
 void ReceiveResults(JsonObject r,Job j){
  var results=Arr(r,"results");
  foreach(var v in results){
   string status=Str(v,"status"),folder=Str(v,"folder"),name=Str(v,"name");
   if(status=="overlap")continue;
   if(status=="installed"){Installed(folder,name,v,false,j.File);continue;}
   bool dup=status=="duplicate";
   Alert(new Receipt{File=j.File,Kind=dup?"dup":"error",Name=name,Title=dup?"已有相同模组":"安装未完成",
    Detail=Str(v,"reason"),Context=dup?"已跳过重复包":"请查看安装记录中的原因"});
  }
  if(results.Count==0)foreach(var a in Arr(r,"added"))Installed(a.ToString(),a.ToString(),null,j.Op=="move");
 }
 void Installed(string folder,string name,JsonNode v,bool copy,string source=""){
  int count=v?["translated"]?.GetValue<int>()??0,total=v?["candidates"]?.GetValue<int>()??0;
  bool registered=list.TryGetValue(folder,out var known);
  var mode=Str(v,"mode");
  var r=new Receipt{File=source,Folder=folder,Name=registered?known:name,Kind=registered?"done":"missing",Pic=Str(v,"pic")};
  r.Title=Str(v,"updated")!=""?"已更新 · 原版已备份":!registered?"装好了文件，但 Penumbra 读不了":copy?"已生成并登记副本":count==0?"安装成功":count<total?"已安装，部分汉化":"安装并汉化成功";
  r.Detail=copy?"请检查新副本的替换目标":count>0?(mode=="api"?"API ":"本地")+"汉化 "+count+(count<total?" / "+total:"")+" 项":Str(v,"reason","已保留原文");
  if(registered){
   recentlySeen.Add(folder);WebInstalled(folder,source);
   var on=EnabledNow(folder);
   r.Context=(currentName.Length>0?currentName:"当前合集")+"    ·    "+(on==true?"已启用":on==false?"未启用":"尚未读取启用状态");
   if(count>0)r.Detail="已加入 Penumbra，"+r.Detail;
  }else r.Context="点「看看怎么办」查看原因和处理办法";
  Alert(r);
 }
 void DrawReceipt(){
  var r=activeReceipt;
  if(r==null)return;
  if(r.Kind=="ask"&&WaitIndex(r.File)<0){NextReceipt();return;}
  // The package box on this page already asks the same question.
  if(r.Kind=="ask"&&opened&&!folded&&section=="下载中心")return;
  bool ask=r.Kind=="ask",ok=r.Kind is "done" or "group" or "demo";
  var viewport=ImGui.GetMainViewport();
  var size=Pt(444*u,275*u);
  ImGui.SetNextWindowPos(viewport.WorkPos+viewport.WorkSize-new Vector2(19*u),ImGuiCond.Always,Vector2.One);
  ImGui.SetNextWindowSize(size,ImGuiCond.Always);
  ImGui.SetNextWindowViewport(viewport.ID);
  var flags=ImGuiWindowFlags.NoDecoration|ImGuiWindowFlags.NoMove|ImGuiWindowFlags.NoSavedSettings|ImGuiWindowFlags.NoFocusOnAppearing|ImGuiWindowFlags.NoNav|ImGuiWindowFlags.NoScrollWithMouse;
  bool visible=BeginBare("星匣提醒###StarCofferReceipt",flags);
  try{
   if(!visible)return;
   var a=ImGui.GetWindowPos();var tint=ok?good:gold;
   Paint(a+Vector2.One,size-new Vector2(2),pop,13*u);
   Border(a+Vector2.One,size-new Vector2(2),rim,13*u);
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
   string cta=r.Kind switch{"ask"=>"去下载中心确认","missing"=>"看看怎么办","error"=>"查看安装记录","clash"=>"看看怎么处理","demo"=>"结束演示",_=>"查看安装记录"};
   At(a+Pt(24*u,212*u));
   if(r.Kind=="done"){
    // Closing is the X above, so both buttons can lead somewhere.
    if(WideButton("toastDetail","在星匣打开详情","Shirt",228*u,true)){try{OpenDetails(r.Folder);close=true;}catch(Exception e){message=jumpMessage=e.Message;}}
    Same();if(WideButton("toastPenumbra","Penumbra 中查看","",156*u))close=Jump(r.Folder);
   }else{
   close|=WideButton("closeToast",ask?"稍后":"关闭","X",102*u);
   Same();
   if(WideButton("openToast",cta,"ArrowUpRight",282*u,true)){
    close=true;
    if(r.Kind!="demo"){
     Show();if(ask)ShowPendingFile(r.File);else if(r.Kind is "missing" or "error"){logTab=1;logDetails=false;logRows=null;}
     Navigate(ask?"下载中心":r.Kind=="clash"?"冲突处理":"安装记录");
    }
   }
   }
   if(close||!ask&&cfg.AlertSeconds>0&&Environment.TickCount64-receiptStart>=cfg.AlertSeconds*1000L)NextReceipt();
  }finally{ImGui.End();}
 }
 // The log answers three questions for every mod: is it in, why not, and what to do now.
 // Several attempts at the same mod are one row, and the state is read live from Penumbra.
 enum LogState{Ready,Unread,Gone,Failed,Skipped}
 sealed record LogRow(Receipt Last,string Folder,string Name,LogState State,List<Receipt> All);
 List<LogRow> logRows;
 long logStamp;
 int logTab;
 bool logDetails;
 string logOpen="";
 static string DayName(string stamp){
  string day=stamp.Length>=5?stamp[..5]:"";
  return day==DateTime.Now.ToString("MM/dd")?"今天":day==DateTime.Now.AddDays(-1).ToString("MM/dd")?"昨天":day.Replace("/"," 月 ")+" 日";
 }
 List<LogRow> LogRows(){
  if(logRows!=null&&Environment.TickCount64<logStamp)return logRows;
  logStamp=Environment.TickCount64+2000;
  var result=new List<LogRow>();
  foreach(var group in cfg.Receipts.Where(r=>r.Kind!="group"&&r.Kind!="demo"&&(r.Root==path||path=="")).GroupBy(r=>r.Name)){
   var all=group.ToList();var last=all[0];
   string folder=all.Select(r=>r.Folder).FirstOrDefault(f=>f!=""&&list.ContainsKey(f))??all.Select(r=>r.Folder).FirstOrDefault(f=>f!="")??"";
   var state=folder!=""&&list.ContainsKey(folder)&&(!connected||File.Exists(Path.Combine(path,folder,"meta.json")))?LogState.Ready
    :folder!=""&&connected&&Directory.Exists(Path.Combine(path,folder))?LogState.Unread
    :folder!=""&&connected?LogState.Gone
    :last.Kind=="dup"?LogState.Skipped:LogState.Failed;
   result.Add(new(last,folder,list.GetValueOrDefault(folder,last.Name),state,all));
  }
  // A failure is settled once the same package went in later on.
  var settled=cfg.Receipts.Where(r=>r.Kind=="done"&&r.File!="").Select(r=>Path.GetFileNameWithoutExtension(r.File)).ToHashSet(StringComparer.OrdinalIgnoreCase);
  result.RemoveAll(r=>r.State==LogState.Failed&&(settled.Contains(Path.GetFileNameWithoutExtension(r.Last.File))||settled.Contains(r.Name)));
  return logRows=result;
 }
 static string Translated(LogRow row){
  foreach(var r in row.All){
   var hit=System.Text.RegularExpressions.Regex.Match(r.Detail,@"汉化 (\d+)(?: / (\d+))? 项");
   if(hit.Success)return hit.Groups[2].Success?"汉化了 "+hit.Groups[1].Value+" / "+hit.Groups[2].Value+" 项":"汉化了 "+hit.Groups[1].Value+" 项";
  }
  return "";
 }
 void Register(string folder){
  EnsureConnection();
  pi.GetIpcSubscriber<string,int>("Penumbra.AddMod.V5").InvokeFunc(folder);
  Sync();logRows=null;cardsDirty=true;
  if(list.TryGetValue(folder,out var title)){recentlySeen.Add(folder);Notice("Penumbra 已读到 "+title,false);}
  else message="Penumbra 还是读不了这个模组。打开 Penumbra 的 Management → Broken Mods 能看到具体原因";
 }
 void InstallLog(){
  unread=0;
  if(queue.Count>0){
   ImGui.AlignTextToFramePadding();Hint((Busy?progress+"，":"")+"后面还有 "+queue.Count+" 个文件排队");
   Same();if(B("跳过下一个"))SkipNextDownload();
  }
  var rows=LogRows();
  if(rows.Count==0){
   var c=P()+Pt(W()/2,96*u);
   Star(c-Pt(0,34*u),15*u,muted);Label(c+Pt(0,6*u),"还没有安装过模组",ink,F*1.1f,true);
   Label(c+Pt(0,32*u),"把 PMP 拖进窗口，装好没有都会记在这里",muted,F*.9f,true);
   At(c+Pt(-68*u,58*u));if(WideButton("logEmpty","去下载中心","",136*u))Navigate("下载中心");
   return;
  }
  bool Trouble(LogRow r)=>r.State is LogState.Unread or LogState.Failed;
  int bad=rows.Count(Trouble);
  string[] names={"全部  "+rows.Count,"没装好  "+bad,"已装好  "+rows.Count(r=>r.State==LogState.Ready)};
  for(int i=0;i<3;i++){if(i>0)Same();if(Tab(names[i],logTab==i))logTab=i;}
  Same();float side=Measure("详细日志")+26*u;
  At(Pt(P().X+Math.Max(0,W()-side),P().Y));if(Tab("详细日志",logDetails))logDetails=!logDetails;
  Gap(2);
  if(logDetails){
   Hint("程序的原始记录，排查问题时用。");
   foreach(var row in cfg.History)Hint(row);
   return;
  }
  var shown=rows.Where(r=>logTab==0||logTab==1&&Trouble(r)||logTab==2&&r.State==LogState.Ready).ToList();
  if(shown.Count==0){Hint(logTab==1?"都装好了，没有需要处理的。":"还没有装好的模组。");return;}
  string day="";
  foreach(var row in shown){
   string label=DayName(row.Last.Time);
   if(label!=day){if(day!="")Gap(6*u);day=label;Label(P(),label,muted,F);ImGui.Dummy(Pt(1,F*1.2f));}
   if(LogLine(row))return;
  }
 }
 bool LogLine(LogRow row){
  var p=P();float w=W();bool open=logOpen==row.Name&&row.All.Count>1;
  bool trouble=row.State is LogState.Unread or LogState.Failed;
  // The reason gets a line of its own only when the user has to act on it.
  bool lost=row.State==LogState.Unread&&!File.Exists(Path.Combine(path,row.Folder,"meta.json")),still=row.Last.File!=""&&File.Exists(row.Last.File);
  bool synced=lost&&Risk()!=null;
  string why=row.State switch{
   LogState.Unread when synced=>"Penumbra 的默认导出目录和模组文件夹重叠了，同步器清理时可能把模组一起删掉。\n"+RiskSteps,
   LogState.Unread when lost=>"文件装好以后，又被别的程序删掉了，重新登记没有用。看看杀毒软件有没有拦截，把模组文件夹加进信任，再用原包重装。",
   LogState.Unread=>"文件已经在模组目录里，但 Penumbra 读取时出错，所以列表里没有它。具体原因在 Penumbra 的 Management → Broken Mods。",
   LogState.Failed=>row.Last.Detail+(row.Last.Detail.EndsWith("。")?"":"。")+(row.Last.File==""||still?"":"原包已经不在了，请重新下载后再装。"),_=>""};
  float text=w-(trouble?300:236)*u;
  float whyH=why==""?0:ImGui.CalcTextSize(why,false,text).Y+7*u;
  var size=Pt(w,Math.Max(trouble?86*u:66*u,62*u+whyH));
  ImGui.PushID(row.Name);
  try{
   bool click=Hit("logrow",p,size,out var over);ImGui.SetItemAllowOverlap();
   Paint(p,size,over&&row.State==LogState.Ready?active:panel,9*u);
   if(trouble)Border(p,size,new Vector4(danger.X,danger.Y,danger.Z,.6f),9*u);
   ImageBox(Str(cards.GetValueOrDefault(row.Folder),"pic",row.Last.Pic),p+Pt(9*u,9*u),Pt(70*u,48*u),6*u,row.State==LogState.Ready?"Shirt":"FileArchive",note:false);
   Label(p+Pt(94*u,10*u),row.Name,ink,F,false,text,true);
   var (icon,word,tint)=row.State switch{
    LogState.Ready=>("CircleCheck","已装好",good),LogState.Unread=>("TriangleAlert",synced?"模组文件可能被同步器删掉了":lost?"装好后文件丢了":"Penumbra 读不了",danger),
    LogState.Failed=>("TriangleAlert","没装上",danger),LogState.Gone=>("CircleAlert","已经从模组目录删除",muted),_=>("CircleAlert","跳过了，之前装过同一个包",muted)};
   Icon(icon,p+Pt(94*u,35*u),18*u,tint);
   string zh=row.State==LogState.Ready?Translated(row):"";
   Label(p+Pt(117*u,35*u),word,tint,F);
   if(zh!="")Label(p+Pt(117*u+Measure(word),35*u),"   ·   "+zh,muted,F);
   if(why!=""){At(p+Pt(94*u,61*u));ImGui.PushTextWrapPos(ImGui.GetCursorPosX()+text);ImGui.PushStyleColor(ImGuiCol.Text,muted);ImGui.TextUnformatted(why);ImGui.PopStyleColor();ImGui.PopTextWrapPos();}
   string clock=row.Last.Time.Length>=11?row.Last.Time[6..]:row.Last.Time;
   float right=w-14*u;
   if(row.State==LogState.Ready){
    var on=EnabledNow(row.Folder);
    var at=p+Pt(right-36*u,size.Y/2-10*u);
    At(at-Pt(8*u,8*u));bool flip=ImGui.InvisibleButton("switch",Pt(52*u,36*u));bool hot=ImGui.IsItemHovered();
    if(on.HasValue)ToggleDraw(at,on.Value);
    if(hot)ImGui.SetTooltip(on==true?"已启用，点击停用":"未启用，点击启用");
    if(flip&&on.HasValue)ToggleOne(row.Folder,!on.Value);
    else if(click){Inspect(row.Folder);return true;}
    if(over&&!hot)ImGui.SetTooltip("查看详情与试穿");
    right-=56*u;
   }else if(row.State==LogState.Unread){
    At(p+Pt(right-100*u,14*u));if(WideButton("again",lost?still?"用原包重装":"重新选择":"再试一次","",100*u,true,38)){
     if(!lost)Register(row.Folder);else{if(still)SchedulePackage(row.Last.File,true);Navigate("下载中心");return true;}
    }
    At(p+Pt(right-100*u,size.Y-4*u-F*1.6f));
    if(whyH>0&&Hit("folder",P(),Pt(100*u,F*1.5f),out var h2)){if(synced)OpenPenumbraSettings();else OpenDir(Path.Combine(path,row.Folder));}
    else if(whyH>0)Label(p+Pt(right-50*u,size.Y-F*1.15f),synced?"Penumbra 设置":"打开文件夹",ImGui.IsItemHovered()?ink:gold,F*.9f,true);
    right-=114*u;
   }else if(row.State==LogState.Failed){
    At(p+Pt(right-100*u,14*u));
    if(WideButton("retry",still?"重新安装":"重新选择","",100*u,true,38)){if(still)SchedulePackage(row.Last.File,true);Navigate("下载中心");return true;}
    At(p+Pt(right-100*u,size.Y-4*u-F*1.6f));
    if(Hit("forget",P(),Pt(100*u,F*1.5f),out var h3)){cfg.Receipts.RemoveAll(row.All.Contains);Save();logRows=null;return true;}
    Label(p+Pt(right-50*u,size.Y-F*1.15f),"移除记录",h3?ink:gold,F*.9f,true);
    right-=114*u;
   }
   Label(p+Pt(right-Measure(clock),(trouble?33*u:size.Y/2)-F/2),clock,muted,F);right-=Measure(clock)+12*u;
   if(row.All.Count>1){
    string times=row.All.Count+" 次记录";float tw=Measure(times)+20*u;
    if(right-tw>94*u+Measure(row.Name)||true){
     At(p+Pt(94*u+Measure(Fit(row.Name,text,F))+14*u,7*u));
     if(94*u+Measure(Fit(row.Name,text,F))+14*u+tw<right){
      var q=P();if(Hit("times",q,Pt(tw,F+8*u),out var h))logOpen=open?"":row.Name;
      Label(q+Pt(4*u,3*u),times,h?ink:muted,F*.9f);Chevron(q+Pt(tw-8*u,F*.55f+3*u),open,h?ink:muted);
     }
    }
   }
   At(p+Pt(0,size.Y+(open?4*u:8*u)));
   if(open){
    foreach(var r in row.All.Take(8)){Label(P()+Pt(94*u,0),(r.Time.Length>=11?r.Time[6..]:r.Time)+"     "+r.Title,muted,F,false,w-110*u);ImGui.Dummy(Pt(1,F*1.15f));}
    Gap(4*u);
   }
  }finally{ImGui.PopID();}
  return false;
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
  string[] labels={"已汉化","无需翻译","仅安装","Penumbra 读不了","安装失败","多个完成","重复包"};
  string[] titles={"安装并汉化成功","安装成功","安装成功","装好了文件，但 Penumbra 读不了","安装未完成","多件模组已安装","已有相同模组"};
  string[] notes={"已加入 Penumbra，汉化 12 项","没有可汉化的英文","已保留原文","打开安装记录查看处理办法","请检查压缩包是否完整","可在安装记录逐个查看","已跳过重复包"};
  for(int i=0;i<labels.Length;i++){
   if(i%4>0)Same();
   if(B(labels[i])){
    if(activeReceipt!=null&&activeReceipt.Kind!="demo")waiting.Insert(0,activeReceipt);
    SetReceipt(new Receipt{Kind="demo",Name=i==5?"3 件已加入 Penumbra":"Moon Dress",Context="仅演示，不会安装或启用模组",Title=titles[i],Detail=notes[i]});
   }
  }
 }
}
