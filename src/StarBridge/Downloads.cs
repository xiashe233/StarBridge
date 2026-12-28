using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
namespace StarBridge;

public sealed partial class Plugin {
 // A snapshot includes file size and last write time. New files must be stable over two polls.
 internal record Finger(long Size,long Stamp);
 static bool Link(string name)=>(File.GetAttributes(name)&FileAttributes.ReparsePoint)!=0;
 internal static bool SourceMatches(string text,string domains){
  var hosts=domains.Split(new[]{',','，',' ','\n',';'},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
  foreach(string line in text.Split('\n')){
   int pos=line.IndexOf('=');
   if(pos<0||line[..pos] is not ("HostUrl" or "ReferrerUrl"))continue;
   if(!Uri.TryCreate(line[(pos+1)..].Trim(),UriKind.Absolute,out var uri)||uri.Scheme!="https"||uri.UserInfo.Length!=0)continue;
   if(hosts.Any(x=>x.Length>0&&(uri.IdnHost.Equals(x,StringComparison.OrdinalIgnoreCase)||uri.IdnHost.EndsWith("."+x,StringComparison.OrdinalIgnoreCase))))return true;
  }
  return false;
 }
 bool FromApprovedSource(string filename){
  try{
   using var reader=new StreamReader(filename+":Zone.Identifier");
   char[] b=new char[8192];int n=reader.ReadBlock(b,0,b.Length);
   return SourceMatches(new string(b,0,n),cfg.Domains);
  }catch{return false;}
 }
 internal static Dictionary<string,Finger> Snapshot(string root,string drop,int mode,bool download,bool newMods){
  var snap=new Dictionary<string,Finger>(StringComparer.OrdinalIgnoreCase);
  if(download){
   if(!Path.IsPathFullyQualified(drop)||drop.StartsWith(@"\\")||drop.StartsWith("//"))throw new Exception("请选择本机的下载文件夹");
   drop=Path.TrimEndingDirectorySeparator(Path.GetFullPath(drop));
   if(!Directory.Exists(drop)||Link(drop)||Path.GetPathRoot(drop)==drop)throw new Exception("请检查下载文件夹");
   if(!string.IsNullOrEmpty(root)){
    string folder=Path.TrimEndingDirectorySeparator(Path.GetFullPath(drop))+"\\",mods=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root))+"\\";
    if(folder.StartsWith(mods,StringComparison.OrdinalIgnoreCase)||mods.StartsWith(folder,StringComparison.OrdinalIgnoreCase))throw new Exception("模组与下载目录应分开");
   }
   foreach(var f in Directory.EnumerateFiles(drop)){
    var ext=Path.GetExtension(f).ToLowerInvariant();
    if(!(ext is ".pmp" or ".ttmp2"||mode>0&&ext==".zip"||mode==2&&ext is ".rar" or ".7z"))continue;
    if(ext is ".pmp" or ".ttmp2"&&Path.GetFileName(f).Contains(" - DT-"))continue;
    try{var i=new FileInfo(f);if(!Link(f))snap[f]=new Finger(i.Length,i.LastWriteTimeUtc.Ticks);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
   }
  }
  if(newMods)foreach(var d in Directory.EnumerateDirectories(root)){
   if(Path.GetFileName(d).StartsWith("Star_",StringComparison.OrdinalIgnoreCase)||Path.GetFileName(d).StartsWith("."))continue;
   var m=Path.Combine(d,"meta.json");
   try{if(!Link(d)&&File.Exists(m)&&!Link(m)){var i=new FileInfo(m);snap[m]=new Finger(i.Length,i.LastWriteTimeUtc.Ticks);}}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
  }
  return snap;
 }
 internal sealed class MonitorFiles{
  Dictionary<string,Finger> baseline,previous;
  public bool First=>baseline==null;
  public IEnumerable<string> Observe(Dictionary<string,Finger> now){
   var output=new List<string>();
   if(baseline==null)baseline=new(now,StringComparer.OrdinalIgnoreCase);
   else{
    foreach(var k in baseline.Keys.Where(x=>!now.ContainsKey(x)).ToList())baseline.Remove(k);
    foreach(var kv in now){
     bool known=baseline.TryGetValue(kv.Key,out var old);
     if(known&&(old==kv.Value||kv.Key.EndsWith("meta.json",StringComparison.OrdinalIgnoreCase)))continue;
     if(kv.Value.Size>0&&previous.TryGetValue(kv.Key,out var last)&&last==kv.Value){output.Add(kv.Key);baseline[kv.Key]=kv.Value;}
    }
   }
   previous=now;return output;
  }
 }
 MonitorFiles monitor=new();
 Task<Dictionary<string,Finger>> poll;
 Queue<string> queue=new();
 // Pending choices do not hold up later downloads. No passwords, token or queued
 // actions are persisted. An explicit drop wins over the same file in the watcher.
 sealed record PendingPackage(JsonObject Data,string Password,bool Automatic,HashSet<int> Pick);
 readonly List<PendingPackage> pendingPackages=new();
 readonly HashSet<string> manualPackages=new(StringComparer.OrdinalIgnoreCase);
 readonly HashSet<string> previewPackages=new(StringComparer.OrdinalIgnoreCase);
 readonly Dictionary<string,Finger> submitted=new(StringComparer.OrdinalIgnoreCase);
 readonly Dictionary<string,Finger> observed=new(StringComparer.OrdinalIgnoreCase);
 int PendingDownloads=>pendingPackages.Count;
 string authorizedEndpoint="",authorizedModel="",authorizedFolder="";
 bool AutoApiAllowed=>useApi&&cfg.Translate==2&&authorizedEndpoint.Length>0&&endpoint==authorizedEndpoint&&model==authorizedModel&&cfg.Drop==authorizedFolder;
 void RevokeDownloadApi(){authorizedEndpoint=authorizedModel=authorizedFolder="";}
 static bool IsContainer(string file)=>Path.GetExtension(file).ToLowerInvariant() is ".zip" or ".rar" or ".7z";
 static bool SameDownload(string a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
 static Finger StampOf(string item){var f=new FileInfo(item);return new Finger(f.Length,f.LastWriteTimeUtc.Ticks);}
 int WaitIndex(string f)=>pendingPackages.FindIndex(x=>SameDownload(Str(x.Data,"file"),f));
 void RefreshWatch(){
  monitor=new();poll=null;watchNext=0;
  queue=new Queue<string>(queue.Where(manualPackages.Contains));
  observed.Clear();submitted.Clear();
 }
 void ResetDownloadRoot(){
  watch=cfg.WatchDownloads&&!string.IsNullOrWhiteSpace(cfg.Drop);
  watchMods=autoEnable=false;
  if(path.Length!=0){
   manualPackages.Clear();previewPackages.Clear();pendingPackages.Clear();queue.Clear();
   review=null;reviewPW=pass="";picks.Clear();RevokeDownloadApi();
  }
  if(path.Length!=0)RefreshWatch();
  else{poll=null;watchNext=0;}
 }
 void SkipNextDownload(){
  if(queue.Count==0)return;
  var k=queue.Dequeue();manualPackages.Remove(k);observed.Remove(k);previewPackages.Remove(k);
 }
 void DropPackage(string path){
  if(!SchedulePackage(path))return;
  if(!opened||folded)Show();
  if(!cfg.Chosen32){RequireChoice();return;}
  if(section!="下载中心"&&confirm==null)Navigate("下载中心");
 }
 bool SchedulePackage(string item,bool preview=false){
  try{
   item=(item??"").Trim().Trim('"');
   if(!Path.IsPathFullyQualified(item)||item.StartsWith(@"\\")||item.StartsWith("//"))throw new Exception("请选择本机的模组文件");
   item=Path.GetFullPath(item);
   if(!IsContainer(item)&&Path.GetExtension(item).ToLowerInvariant() is not (".pmp" or ".ttmp2"))throw new Exception("支持 PMP、TTMP2、ZIP、RAR 和 7Z");
   if(!File.Exists(item)||Link(item))throw new Exception("模组包不存在或为链接，已跳过");
   if(SameDownload(job?.File,item)){message="正在处理此文件";return false;}
   int i=WaitIndex(item);
   if(i>=0){ShowPackage(i);message="此文件已在等待确认";return true;}
   if(!queue.Contains(item,StringComparer.OrdinalIgnoreCase))queue.Enqueue(item);
   if(preview)previewPackages.Add(item);
   manualPackages.Add(item);submitted[item]=StampOf(item);
   message="已排队    "+Path.GetFileName(item);
   return true;
  }catch(Exception e){Notice(e.Message);return false;}
 }
 void WatchDownloads(){
  if((!watch&&!watchMods)||Environment.TickCount64<watchNext)return;
  if(poll==null){
   var p=path;var drop=cfg.Drop.Trim();var w=watch;var wm=watchMods&&connected;
   // All supported containers enter the read-only probe, never the installer.
   poll=Task.Run(()=>Snapshot(p,drop,2,w,wm));
   return;
  }
  if(!poll.IsCompleted)return;
  try{
   bool first=monitor.First;
   var now=poll.GetAwaiter().GetResult();
   foreach(var k in monitor.Observe(now)){
    if(submitted.TryGetValue(k,out var old)&&now[k]==old)continue;
    if(SameDownload(job?.File,k)||WaitIndex(k)>=0||manualPackages.Contains(k))continue;
    if(!queue.Contains(k,StringComparer.OrdinalIgnoreCase))queue.Enqueue(k);
    observed[k]=now[k];
   }
   foreach(string k in submitted.Keys.Where(x=>!now.ContainsKey(x)).ToList())submitted.Remove(k);
   if(first)Notice("监听已就绪，只处理之后新增的文件",false);
  }catch(Exception e){
   watch=watchMods=false;RefreshWatch();
   Notice("监听已暂停  "+e.Message);
  }
  poll=null;watchNext=Environment.TickCount64+2500;
 }
 bool DownloadPump(){
  WatchDownloads();
  if(Busy||confirm!=null)return true;
  if(queue.Count==0)return false;
  if(NeedChoice&&modelProbe==null&&modelInstall==null)RequireChoice();
  if(!connected||NeedChoice){
   if(!queue.Any(IsContainer))return false;
   while(!IsContainer(queue.Peek()))queue.Enqueue(queue.Dequeue());
  }
  string k=queue.Dequeue();
  bool manual=manualPackages.Remove(k);
  bool preview=previewPackages.Remove(k);
  observed.Remove(k,out var whenSeen);
  Finger stamp;
  try{
   if(!File.Exists(k)||Link(k))throw new IOException("文件被移走或已变为链接");
   stamp=StampOf(k);
  }catch(Exception e)when(e is IOException or UnauthorizedAccessException){
   Notice("跳过  "+Path.GetFileName(k)+"   "+e.Message,false);return true;
  }
  if(!manual&&stamp!=whenSeen&&whenSeen!=null)return true;
  if(k.EndsWith("meta.json",StringComparison.OrdinalIgnoreCase)){
   if(!LocalOK||!watchMods)return true;
   Run("autoText",null,new[]{Path.GetFileName(Path.GetDirectoryName(k))},true);
   return true;
  }
  if(!manual&&cfg.FilterOrigin&&!FromApprovedSource(k)){
   Notice("来源无法核对或不在列表，跳过  "+Path.GetFileName(k),false);return true;
  }
  var args=new JsonObject{{"file",k}};
  bool archive=IsContainer(k);
  bool apiWanted=manual?ManualApi:cfg.Translate==2;
  bool ask=!archive&&(preview||cfg.AskPmp||apiWanted&&(manual||!AutoApiAllowed)||manual&&(autoEnable||cfg.Archive));
  string op=archive?"probe":ask?"inspect":"install";
  if(!manual)submitted[k]=stamp;
  try{Run(op,args,Array.Empty<string>(),!manual,op=="install"&&apiWanted&&!manual&&AutoApiAllowed);}
  catch(Exception e){
   var failed=new Job(op,path,k,!manual,false,current,Array.Empty<string>(),"");
   QueueFailure(failed,e.Message);Notice(Path.GetFileName(k)+"  "+e.Message,false);
  }
  return true;
 }
 void RememberPicks(){
  var current=pendingPackages.FirstOrDefault(x=>ReferenceEquals(x.Data,review));
  if(current==null)return;
  current.Pick.Clear();current.Pick.UnionWith(picks);
 }
 void ShowPackage(int i){
  RememberPicks();
  picks.Clear();pass="";packagePage=0;showPackageEntries=false;
  if(i<0||i>=pendingPackages.Count){review=null;reviewPW="";return;}
  var item=pendingPackages[i];
  review=item.Data;reviewPW=item.Password;picks.UnionWith(item.Pick);
 }
 void FinishPackage(string filename){
  int i=WaitIndex(filename);if(i<0)return;
  bool selected=ReferenceEquals(review,pendingPackages[i].Data);
  pendingPackages.RemoveAt(i);
  if(selected)ShowPackage(Math.Min(i,pendingPackages.Count-1));
 }
 void DownloadResult(JsonObject r,Job j){
  if(j.Op is not ("probe" or "inspect" or "install"))return;
  if(!Yes(r,"review")){
   if(j.Op=="install")FinishPackage(j.File);
   return;
  }
  if(string.IsNullOrWhiteSpace(Str(r,"file")))r["file"]=j.File;
  int idx=WaitIndex(j.File);
  bool take=review==null||SameDownload(Str(review,"file"),j.File);
  bool auto=idx<0?j.Auto:pendingPackages[idx].Automatic;
  var chosen=new HashSet<int>();
  foreach(var x in Arr(r,"pick"))chosen.Add(x.GetValue<int>());
  if(Arr(r,"names").Count==1&&Str(r,"stage")!="probe")chosen.Add(0);
  if(idx>=0&&Yes(r,"warning")){
   foreach(string field in new[]{"cache","zh","pic","notes","tag"})if(!r.ContainsKey(field))r[field]=pendingPackages[idx].Data[field]?.DeepClone();
  }
  var pack=new PendingPackage(r,Str(r,"stage")=="probe"?"":j.Password,auto,chosen);
  if(idx<0){idx=pendingPackages.Count;pendingPackages.Add(pack);}else pendingPackages[idx]=pack;
  if(take)ShowPackage(idx);
  if(!j.Auto&&take&&cfg.Chosen32&&section is not ("下载中心" or "翻译接口" or "翻译方式"))Navigate("下载中心");
 }
 void ShowPendingFile(string filename){
  int i=WaitIndex(filename);
  if(i>=0)ShowPackage(i);
 }
 void IgnoreDownload(){
  if(review==null)return;
  string source=Str(review,"file"),cache=Str(review,"cache");
  FinishPackage(source);
  Notice("已跳过  "+Path.GetFileName(source),false);
  if(cache!=""&&!Busy&&connected)Run("discard",new JsonObject{{"cache",cache}},Array.Empty<string>());
 }
 void DownloadError(Job j,JsonObject r){
  int i=WaitIndex(j.File);
  if(i<0)return;
  if(!File.Exists(j.File)){FinishPackage(j.File);return;}
  var item=pendingPackages[i];
  item.Data["retry"]=Str(r,"error");
 }
 void PickFile(){
  Wrap("本地文件   ·   也可以粘贴路径");
  Edit("local",ref file,Math.Max(100*u,W()-130*u),2048);
  Same();if(B("选择文件"))ChooseFile("选择模组包",s=>{file=s;pass="";});
 }
 bool useDownloadLink,showPackageEntries,showWatchDetails;
 int packagePage;
 void DownloadCard(string id,string title,string detail,string cover="",bool settings=false){
  var p=P();float row=Math.Max(87*u,4.25f*F);
  var sz=Pt(W(),row);
  bool click=Hit("download/"+id,p,sz,out bool hovered);
  Paint(p,sz,hovered&&settings?active:panel,Glass?16*u:10*u);
  float left;
  if(cover.Length>0){
   ImageBox(cover,p+Pt(10*u,10*u),Pt(101*u,row-20*u),7*u);left=128*u;
  }else{
   Icon(settings?"Download":"Boxes",p+Pt(15*u,row/2-16*u),32*u,settings&&watch?good:gold);left=62*u;
  }
  float w=sz.X-left-(settings?65:15)*u;
  Label(p+Pt(left,row/2-F*1.24f),title,ink,F,false,w,true);
  Label(p+Pt(left,row/2+F*.20f),detail,muted,F*.9f,false,w);
  if(settings){
   Icon("Settings",p+Pt(sz.X-44*u,row/2-13*u),26*u,teal);
   if(click)Navigate("目录与监听");
  }
  if(hovered&&Measure(title)>w)Wrap(title);
 }
 void Downloads(){
  RiskNotice();
  int waitingAt=review==null?-1:WaitIndex(Str(review,"file"));
  if(waitingAt>=0)PackageBox(waitingAt);
  string status=!watch?"下载监听已暂停":monitor.First?"正在读取下载目录":"下载监听中";
  if(!connected)status+="    ·    安装等待 Penumbra";
  string mode=NeedChoice?"等待选择翻译方式":cfg.Translate==0?"本地机翻":cfg.Translate==1?"仅安装":AutoApiAllowed?"API 已授权":"API 需要确认";
  DownloadCard("watch",status+"    ·    "+mode,cfg.Drop==""?"请先设置下载目录":cfg.Drop,settings:true);
  if(B(watch?"暂停监听":"启动监听"))ChangeWatch(true);
  Same();if(B("目录与监听"))Navigate("目录与监听");
  Same();if(B("安装记录"))Navigate("安装记录");
  if(queue.Count>0)Hint("队列等待中  "+queue.Count+" 个文件");
  Div();
  Gold("添加模组");
  Hint("把 PMP、TTMP2、ZIP、RAR 或 7Z 拖进星匣窗口，可一次拖入多个文件。");
  if(Tab("本地文件",!useDownloadLink))useDownloadLink=false;
  Same();if(Tab("网址下载",useDownloadLink))useDownloadLink=true;
  if(!useDownloadLink){
   PickFile();
   if(Primary("加入队列"))SchedulePackage(file);
   Same();if(B("先查看版本"))SchedulePackage(file,true);
   Hint((cfg.Translate==1?"仅安装":ManualApi?"手动任务使用 API，发送前需要确认":"手动任务使用本地机翻")
    +"。压缩包会先列出内容，确认后再解压。");
   return;
  }
  Wrap("粘贴可公开访问的 HTTPS 文件直链");
  Edit("url",ref link,0,2048);
  if(Primary("下载到当前目录"))Ask(watch?"下载到监听目录后将按当前设置处理。确认来源可信？":"文件将保存到 "+cfg.Drop+"，下载后可从本地添加。",()=>Run("fetch",new JsonObject{{"link",link}}));
  Wrap("在浏览器中查找模组");
  if(B("XIV Mod Archive"))OpenSite("https://www.xivmodarchive.com/");
  Same();if(B("Heliosphere"))OpenSite("https://heliosphere.app/");
  Same();if(B("BOOTH"))OpenSite("https://booth.pm/");
  static void OpenSite(string url)=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
 }
 // Whatever waits for a decision sits on top of the page in its own highlighted box.
 float packageHeight;
 string packageNotes="";
 void PackageBox(int i){
  var p=P();float w=W();var size=Pt(w,packageHeight>0?packageHeight:230*u);
  Rect(p,size,active,14*u);Border(p,size,teal,14*u,2*u);
  At(p+Pt(22*u,18*u));
  ImGui.BeginChild("package13",size-Pt(44*u,34*u),false,ImGuiWindowFlags.NoBackground|ImGuiWindowFlags.NoScrollbar|ImGuiWindowFlags.NoScrollWithMouse);
  try{DrawPackage(i);packageHeight=ImGui.GetCursorPosY()+36*u;}
  finally{ImGui.EndChild();}
  At(p+Pt(0,size.Y+16*u));
 }
 bool TranslateReady(bool api)=>cfg.Chosen32&&(api?useApi&&model.Trim()!=""&&endpoint.Trim()!="":LocalOK);
 void DrawPackage(int idx){
  var r=review;
  string f=Str(r,"file"),stage=Str(r,"stage"),kind=Str(r,"kind");
  bool auto=pendingPackages[idx].Automatic,working=Busy&&SameDownload(job?.File,f);
  int versions=Arr(r,"names").Count;
  string title=working?"正在处理，请稍等":stage=="unknown"?"这个包装不了":stage=="probe"?"要解压这个包看看吗？"
   :Yes(r,"warning")?r["changes"] is JsonObject same&&same.Count>0?"已经装过同款，选怎么处理":"和已有的模组有重叠，再确认一次":versions>1?"里面有 "+versions+" 个版本，选要装的":"这个包等你确认导入";
  var p=P();float w=W();
  Label(p,title,stage=="unknown"?danger:ink,F*1.25f,false,PendingDownloads>1?w-250*u:w,true);
  if(PendingDownloads>1){
   string count=(idx+1)+" / "+PendingDownloads;
   Label(p+Pt(w-240*u,16*u-F/2),count,muted,F);
   At(p+Pt(w-186*u,0));if(WideButton("prevPack","上一个","",88*u,false,32)){ShowPackage((idx+PendingDownloads-1)%PendingDownloads);return;}
   At(p+Pt(w-90*u,0));if(WideButton("nextPack","下一个","",88*u,false,32)){ShowPackage((idx+1)%PendingDownloads);return;}
  }
  var q=p+Pt(0,F*1.25f+20*u);string pic=Str(r,"pic");float left=52*u;
  if(pic!=""){ImageBox(pic,q,Pt(92*u,62*u),7*u);left=108*u;}else Icon("Boxes",q+Pt(4*u,6*u),32*u,teal);
  Label(q+Pt(left,1*u),Path.GetFileName(f),ink,F,false,w-left,true);
  Label(q+Pt(left,F+8*u),working&&progress!=""?progress:(auto?"刚下载好的":"手动添加的")+"   ·   "+(cfg.Archive?"装完后归档原包":cfg.DeletePack&&FromDrop(f)?"装好后删除原包":"原包会保留")+"   ·   "+(autoEnable?"装完启用到 "+currentName:"装完先不启用"),muted,F*.92f,false,w-left);
  At(q+Pt(0,(pic!=""?62*u:F*2+14*u)+12*u));
  if(stage=="unknown"||stage=="probe"&&kind is "unsafe" or "encrypted"||Yes(r,"warning"))if(Str(r,"msg")!="")Wrap(Str(r,"msg"));
  if(Str(r,"retry")!=""){
   ImGui.PushStyleColor(ImGuiCol.Text,danger);Wrap("上次没装成   "+Str(r,"retry"));ImGui.PopStyleColor();
   if(Mini("重新识别")){FinishPackage(f);SchedulePackage(f,true);return;}
  }
  if(stage is "probe" or "unknown"){
   bool inspect=stage=="probe"&&kind!="unsafe";
   if(inspect){
    Hint(LocalOK&&cfg.Translate==0?"确认后才会把候选文件解压到本机临时目录，并在本地翻译文件名。":"确认后在本机检查候选包，先用本机词库对照文件名。不会自动向接口发送名称。");
    if(kind=="encrypted"||kind=="unknown"&&Arr(r,"entries").Count==0){
     Wrap(kind=="encrypted"?"解压密码   ·   仅用于这个包":"解压密码   ·   可留空");
     Edit("archivePwd",ref pass,0,255,true);
    }
    if(WideButton("unpack","解压并检查","",150*u,true,42)){
     Run("inspect",new JsonObject{{"file",f},{"tag",Str(r,"tag")},{"password",pass}},Array.Empty<string>());
     pass="";return;
    }
    Same();
   }
   if(WideButton("packDir","打开所在目录","",136*u,false,42))OpenDir(Path.GetDirectoryName(f));
   Same();if(WideButton("skipPack","跳过这个包","",120*u,false,42)){IgnoreDownload();return;}
   var entries=Arr(r,"entries");
   if(entries.Count>0){
    if(Mini(showPackageEntries?"收起清单":"查看清单  ·  最多 20 项"))showPackageEntries=!showPackageEntries;
    if(showPackageEntries)foreach(var v in entries.Take(20))Wrap(v.ToString());
   }
   return;
  }
  var names=Arr(r,"names");var zh=Arr(r,"zh");
  bool warning=Yes(r,"warning");
  if(warning&&r["changes"] is JsonObject updates&&updates.Count>0)VersionChoices(r,updates);
  else if(warning)Gold("所选模组有资源重叠，建议同一部位只选一个版本。");
  if(names.Count>1)Wrap("勾选要安装的模组。同款的不同体型通常只选一项，配件可以另选。");
  var options=warning?Arr(r,"pick").Select(v=>v.GetValue<int>()).ToArray():Enumerable.Range(0,names.Count).ToArray();
  if(options.Length>5)Pager("bundlePage",ref packagePage,options.Length,5);
  // A single package needs no checkbox. Unticking it would only leave dead buttons.
  if(names.Count==1)picks.Add(0);
  else foreach(var i in options.Skip(packagePage*5).Take(5)){
   string src=names[i].ToString(),cn=i<zh.Count?zh[i]?.ToString()??"":"";
   bool selected=picks.Contains(i);
   if(Check("##version"+i,ref selected)){if(selected)picks.Add(i);else picks.Remove(i);}
   string pref=cfg.Body.Replace("+","").Replace(" ","");
   bool hit=pref.Length>0&&src.Replace("+","").Replace(" ","").Contains(pref,StringComparison.OrdinalIgnoreCase);
   Same();
   string text=(hit?"[体型匹配]   ":"")+(cn==""||cn==src?src:cn==Path.GetFileNameWithoutExtension(src)?cn:cn+"    /    "+src);
   if(selected||hit)Gold(text);else Wrap(text);
  }
  bool api=cfg.Translate!=1&&(auto?cfg.Translate==2:ManualApi);
  if(names.Count>1&&api&&useApi&&B("用 API 翻译候选名")){
   var selectedNames=names.DeepClone();
   Ask("只把候选文件的名称发往 "+endpoint+"，不发送目录与压缩包内容。可能产生费用，确认继续？",()=>Run("names",new JsonObject{{"file",f},{"names",selectedNames}},Array.Empty<string>(),false,true));
  }
  bool ready=TranslateReady(api),changing=r["changes"] is JsonObject diff&&diff.Count>0;
  string many=picks.Count>1?" "+picks.Count+" 件":"",verb=changing?"处理所选版本":"导入"+many;
  ImGui.BeginDisabled(picks.Count==0);
  bool go=false,plain=false;
  if(cfg.Chosen32&&cfg.Translate==1)go=plain=WideButton("importPack",verb,"Download",Measure(verb)+76*u,picks.Count>0,46);
  else{
   // The choice that works right now is the highlighted one.
   string zhText=(api?"API 汉化并":"汉化并")+verb,rawText=changing?"不翻译，直接处理":"不翻译，直接导入"+many;
   if(ready){go=WideButton("importZh",zhText,"Languages",Measure(zhText)+76*u,picks.Count>0,46);Same();}
   if(WideButton("importRaw",rawText,"Download",Measure(rawText)+76*u,!ready&&picks.Count>0,46))go=plain=true;
  }
  ImGui.EndDisabled();
  if(!(cfg.Chosen32&&cfg.Translate==1)&&!ready){Same();if(WideButton("setZh",!cfg.Chosen32?"先选翻译方式":api?"去连接翻译接口":"去下载离线模型","",150*u,false,46)){Navigate(cfg.Chosen32&&api?"翻译接口":"翻译方式");return;}}
  Same();if(WideButton("skipPack","跳过","",76*u,false,46)){IgnoreDownload();return;}
  if(names.Count>1){Same();if(WideButton("clearPicks","清空勾选","",96*u,false,46))picks.Clear();}
  if(go){InstallPicks(r,api&&!plain,plain);return;}
  if(picks.Count==0)Hint("先勾选要装的版本。");
  else if(!(cfg.Chosen32&&cfg.Translate==1)&&!ready)Hint("翻译还没设置好。可以先直接导入，以后在「批量汉化」里随时能翻。");
  string notes=Str(r,"notes");
  if(notes!=""){
   if(Mini(api?"API 翻译作者说明":"离线翻译作者说明")){
    var payload=new JsonObject{{"notes",notes},{"file",f}};
    if(api&&!useApi)Navigate("翻译接口");
    else if(api)Ask("将作者说明发往 "+endpoint+"，可能产生费用。继续？",()=>Run("note",payload,Array.Empty<string>(),false,true));
    else Run("note",payload);
   }
   bool full=packageNotes==f,longer=notes.Length>180||notes.Count(c=>c=='\n')>3;
   if(longer){Same();if(Mini(full?"收起说明":"展开说明"))packageNotes=full?"":f;}
   string shown=notes;
   if(longer&&!full)shown=Brief(string.Join("  ",notes.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)),160);
   Hint(shown);
  }
 }
 void InstallPicks(JsonObject r,bool api,bool plain=false){
  if(picks.Count==0){message="请先勾选要安装的模组";return;}
  if(api&&(!useApi||model.Trim()==""||endpoint.Trim()=="")){Navigate("翻译接口");return;}
  bool warning=Yes(r,"warning")&&picks.IsSubsetOf(Arr(r,"pick").Select(x=>x.GetValue<int>()));
  var request=new JsonObject{{"file",Str(r,"file")},{"password",reviewPW},{"tag",Str(r,"tag")},
   {"pick",J(picks.OrderBy(x=>x))},{"cache",Str(r,"cache")},{"allowOverlap",warning},{"plain",plain}};
  bool updating=AttachDecisions(r,request);
  void Send(){
   if(updating&&fitting!=null)throw new Exception("请先结束试穿");
   if(updating)CaptureVersions(request);
   Run("install",request,Array.Empty<string>(),false,api);
  }
  if(api||warning||picks.Count>1||autoEnable||cfg.Archive){
   Ask("确认安装已选的 "+picks.Count+" 个模组？"
    +(api?" 将把选中的模组文本发往 "+endpoint+"，服务商可能收费。":"")
    +(updating?" 将备份旧目录并替换文件，所有合集都会受影响。":warning?" 有相同资源路径，启用后可能互相覆盖。":"")
    +(autoEnable?" 将启用到 "+currentName+"。":"")
    +(cfg.Archive?" 完整安装后会归档下载目录中的原包。":cfg.DeletePack&&FromDrop(Str(r,"file"))?" 全部装好后会删掉下载目录里的原包。":""),Send);
  }else Send();
 }
 void ChangeWatch(bool download){
  if(download){
   if(!watch&&string.IsNullOrWhiteSpace(cfg.Drop)){message="请先检查并保存下载目录";Navigate("目录与监听");return;}
   watch=!watch;cfg.WatchDownloads=watch;
   if(!watch)RevokeDownloadApi();
   RefreshWatch();Save();return;
  }
  if(watchMods){watchMods=false;RefreshWatch();return;}
  if(!LocalOK||cfg.Translate!=0){Navigate("翻译方式");message="新模组监听仅支持本地机翻，请先启用。";return;}
  Ask("仅本次运行。其他工具新安装的模组会先备份，再由星匣离线汉化。确认开启？",()=>{
   EnsureConnection();watchMods=true;RefreshWatch();
  });
 }
 void Paths(){
  Gold(watch?"下载监听    ·    已开启":"下载监听    ·    已暂停");
  DirRow("下载目录",cfg.Drop,s=>{cfg.Drop=s;RevokeDownloadApi();});
  if(Primary("检查并保存"))Run("check");
  Same();if(B(watch?"暂停下载监听":"开启下载监听"))ChangeWatch(true);
  Hint("只处理这个目录里新增的文件。ZIP、RAR、7Z 一律先询问，即使看不出里面有什么。安装需要连接 Penumbra。");
  if(Switch("PMP 和 TTMP2 也要先询问我",ref cfg.AskPmp))Save();
  if(Switch("装好后，删掉下载目录里的安装包",ref cfg.DeletePack)){if(cfg.DeletePack)cfg.Archive=false;Save();}
  Hint("确认 Penumbra 真的读到模组才删，不进回收站。没装好的、从别的地方拖进来的、压缩包里只装了一部分的，都会留着。");
  Div();Gold("下载后的处理方式");
  void Mode(int m){SetMode(m);}
  if(!cfg.Chosen32)Hint("尚未选择。先下载本地模型，或使用 API、仅安装。");
  if(Tab("本地机翻",cfg.Chosen32&&cfg.Translate==0))Mode(0);
  Same();if(Tab("API 翻译",cfg.Chosen32&&cfg.Translate==2)&&(!cfg.Chosen32||cfg.Translate!=2))Mode(2);
  Same();if(Tab("仅安装",cfg.Chosen32&&cfg.Translate==1))Mode(1);
  Same();if(B("管理离线模型"))Navigate("翻译方式");
  if(cfg.Translate==2){
   bool ready=useApi&&model.Trim()!=""&&endpoint.Trim()!="";
   if(AutoApiAllowed){
    Wrap("本次已授权自动翻译    "+model);
    if(B("取消本次授权"))RevokeDownloadApi();
   }else{
    Wrap("未授权时会先询问。密钥和授权仅限本次运行，重启后需要重新设置。");
    if(ready&&Primary("本次允许自动发送文本")){
     Ask("确认将 "+cfg.Drop+" 中新下载的模组文本自动发往 "+endpoint+" ？模型为 "+model+"，服务商可能收费。压缩包仍需逐个确认。",()=>{
      authorizedEndpoint=endpoint;authorizedModel=model;authorizedFolder=cfg.Drop;
     });
    }
    if(ready)Same();if(B("翻译接口"))Navigate("翻译接口");
   }
  }else if(cfg.Chosen32)Wrap(cfg.Translate==1?"下载后只安装原包，不修改模组文字。":"下载后在这台电脑上翻译并安装，无需密钥。");
  Div();Gold("软件目录");
  Wrap("Penumbra    "+(path==""?"等待连接":path));
  DirRow("游戏 game",cfg.Game,s=>cfg.Game=s);
  DirRow("本机 TexTools（可选，或到工坊下载转换组件）",cfg.TT,s=>cfg.TT=s);
  if(B("补全空白目录"))Run("detect");
  Same();if(B("检查并保存##allPaths"))Run("check");
  Div();
  if(B(showWatchDetails?"收起高级设置":"展开高级设置"))showWatchDetails=!showWatchDetails;
  if(!showWatchDetails)return;
  if(Switch("只接收指定网站的下载",ref cfg.FilterOrigin)){RevokeDownloadApi();Save();}
  if(cfg.FilterOrigin){
   Wrap("填入 HTTPS 来源域名，用逗号分隔。没有 Windows 来源记录时会跳过，可手动添加。");
   if(Edit("domains",ref cfg.Domains))RevokeDownloadApi();
  }
  if(Switch("全部安装成功后，移到下载目录的「星匣已安装」",ref cfg.Archive)){if(cfg.Archive)cfg.DeletePack=false;Save();}
  Wrap("体型关键词    ·    用于标注多包中的对应版本");
  Edit("body",ref cfg.Body,0,60);
  if(B("保存偏好"))Save();
  Div();Gold("本次运行");
  if(B(watchMods?"停止新模组监听":"监听其他工具新装的模组"))ChangeWatch(false);
  Same();if(B(autoEnable?"关闭自动启用":"安装后自动启用")){
   if(autoEnable)autoEnable=false;
   else Ask("本次运行中，安装成功后将自动启用到当时正在编辑的 Penumbra 合集，确定吗？",()=>autoEnable=true);
  }
 }
}
