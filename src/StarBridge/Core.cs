using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using Dalamud.Interface.ImGuiFileDialog;
namespace StarBridge;

public sealed partial class Plugin {
 readonly ITextureProvider textures;
 readonly IToastGui toast;
 FileDialogManager dialogs;
 sealed class Prefs {
  public List<History13> Diary=new();
  public List<Rule13> AutoRules=new();
  public Dictionary<string,string> LastSet=new();
  public Dictionary<string,long> Used=new();
  public List<string> HiddenPages=new(),MenuOrder=new(),PinnedPages=new();
  public bool Auto13,ReadPics,Track13=true,SilverLook;
  public int KeepDays=30;
  public float[] ShotBox;
  public int ShotRatio;
  public bool ShotHideUi=true,StayVisible=true;
  public string PriceIn="",PriceOut="";
  public bool QuickKey,Fine;
  public Dictionary<string,DressSet> Dresses=new();
  public List<Pick> Picks=new();
  public bool Chosen32;
  public bool AutoFind=true,KeepPack,AutoRedraw,WipeDye,PickDye,PickShot,PickShotAsked;
  public string SearchDir="";
  public Dictionary<string,string> Parts=new(),Genders=new(),Rules=new(),Presets=new();
  public List<string> LabelNames=new(),RecentFits=new(),Repairs=new(),Pinned=new();
  public Dictionary<string,int> Colors=new();
  public bool WatchDownloads=true,AskPmp=false,Grid=true,MergeAlerts=true,Version31=false,Big=false;
  public int AlertSeconds=0;
  public List<Receipt> Receipts=new();
  public bool Ready,Archive,Notify=true,Title,Description=true,Options=true,FilterOrigin;
  public int Theme,Mode,Translate;
  public string Drop="",Game="",TT="",Body="Bibo+ M";
  public string Domains="xivmodarchive.com, heliosphere.app, booth.pm, patreon.com, glamourdresser.com";
  public List<string> History=new(),Authors=new();
  public HashSet<string> Favorites=new();
  public Dictionary<string,string> Tags=new();
  public Dictionary<string,List<Item>> Looks=new();
  public bool DeletePack,RiskSeen,ClashAlert=true;
  public int WebCover,WebPort;
  public string WebKey="",SeenVersion="";
  public HashSet<string> IgnoredClash=new();
  public Dictionary<string,WebMod> Web=new();
 }
 static readonly JsonSerializerOptions json=new(){IncludeFields=true};
 Prefs cfg=new();
 string data,exe,prefs,section="首页",filter="全部",summary="",stepMsg="",focus="",file="",pass="",link="",nick="",tags="",cover="",needle="",termQ="",srcWord="",dstWord="",dictFile="",endpoint="https://api.deepseek.com/chat/completions",model="deepseek-flash",token="",source="",targetQuery="",lookName="",topic="模组管理";
 bool connected,cardsDirty=true,watch,watchMods,autoEnable,useApi,guideCn,detected,reviewApi,disposed,chooseTarget;
 int guideStep,editPage,wordPage,targetPage,healthPage;
 long watchNext;
 readonly HashSet<string> selection=new();
 readonly Dictionary<string,string> undo=new();
 string undoFile="";
 readonly Dictionary<string,JsonObject> cards=new();
 JsonObject detail=new(),review;
 JsonArray words=new(),rows=new(),lines=new(),targets=new();
 readonly HashSet<int> picks=new();
 readonly HashSet<string> editIds=new();
 string reviewPW="",healthText="",wordText="";
 Action confirm;
 string question="";
 static string Str(JsonNode n,string k,string fallback="")=>n?[k]?.ToString()??fallback;
 static bool Yes(JsonNode n,string k)=>n?[k]?.GetValue<bool>()==true;
 static JsonArray Arr(JsonNode n,string k)=>n?[k] as JsonArray??new();
 static JsonNode J<T>(T o)=>JsonSerializer.SerializeToNode(o);
 string Tag(string f)=>cfg.Tags.GetValueOrDefault(f,"");
 static string Brief(string s,int n=65)=>s==null?"":s.Length>n?s.Substring(0,n)+"…":s;
 void Start(){
  data=Path.Combine(dir,"StarCoffer3");Directory.CreateDirectory(data);
  prefs=Path.Combine(data,"插件设置.json");
  exe=Path.Combine(pi.AssemblyLocation?.DirectoryName??AppContext.BaseDirectory,"StarCore","StarCore.exe");
  bool upgraded=File.Exists(prefs);
  string lastGood=Path.Combine(data,"插件设置.上次可用.json");
  if(File.Exists(prefs)){
   string previous=Path.Combine(data,"插件设置.升级1.4前.json");
   if(!File.Exists(previous))try{File.Copy(prefs,previous);}catch(Exception ex){log.Debug(ex,"保存旧设置副本失败");}
  }
  if(File.Exists(prefs)){
   if(ReadPrefs(prefs,out cfg)){try{File.Copy(prefs,lastGood,true);}catch(Exception ex){log.Debug(ex,"备份设置失败");}}
   else{
    // Keep the unreadable file. Never let an automatic save replace the only copy.
    string broken=Path.Combine(data,"插件设置.损坏-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".json");
    try{File.Copy(prefs,broken);}catch(Exception ex){keepPrefs=true;log.Error(ex,"保留损坏的设置失败");}
    bool recovered=File.Exists(lastGood)&&ReadPrefs(lastGood,out cfg);
    startNote=(recovered?"设置文件损坏，已恢复到上次可用的设置。":"设置文件损坏，已使用默认设置。")+(keepPrefs?"原文件无法另存，本次运行不会保存设置。":"原文件已另存为 "+Path.GetFileName(broken)+"。");
   }
  }
  if(!cfg.Version31){
   cfg.Theme=0;cfg.Version31=true;cfg.Notify=true;cfg.WatchDownloads=true;
   cfg.Translate=0;cfg.FilterOrigin=false;
  }
  if(!cfg.SilverLook){cfg.SilverLook=true;cfg.Theme=2;}
  if(cfg.Theme is <0 or >2)cfg.Theme=2;
  cfg.Dresses??=new();cfg.Picks??=new();cfg.Receipts??=new();cfg.IgnoredClash??=new();cfg.Web??=new();cfg.WebKey??="";cfg.SeenVersion??="";
  if(cfg.Archive)cfg.DeletePack=false;
  CheckNews(upgraded);ClearCoverTemp();
  if(cfg.Translate<0||cfg.Translate>2)cfg.Translate=0;
  watch=cfg.WatchDownloads&&!string.IsNullOrWhiteSpace(cfg.Drop);
  if(!cfg.Ready)section="新手教程";
  if(!cfg.Chosen32)section="翻译方式";
  ProbeModel();
 }
 bool keepPrefs;
 string startNote="";
 static bool ReadPrefs(string file,out Prefs value){
  try{value=JsonSerializer.Deserialize<Prefs>(File.ReadAllText(file),json);}catch{value=null;}
  bool ok=value!=null;value??=new();return ok;
 }
 void Save(){
  InvalidateOrder();
  if(keepPrefs)return;
  try{string f=prefs+".tmp";File.WriteAllText(f,JsonSerializer.Serialize(cfg,json));File.Move(f,prefs,true);}
  catch(Exception e){Fail("设置未保存  "+e.Message);}
 }
 void Stop(){
  disposed=true;thumbStop.Cancel();web?.Dispose();web=null;EndPhoto();titleFace?.Dispose();modelCancel?.Cancel();fineCancel?.Cancel();token=pass=reviewPW="";Save();dialogs?.Reset();
  // A child finishes atomic writes on its own if the UI is unloaded.
 }
 void Show(){folded=false;opened=true;refresh=0;}
 void Settings(){Show();Navigate(cfg.Chosen32?"目录与监听":"翻译方式");}
 void Connected(bool state){if(state&&!connected){checkedIds.Clear();nextScan=0;refresh=0;cardsDirty=true;}connected=state;}
 void ChangedRoot(){
  EndPhoto();
  Clear13();Clear12();ClearSwap();ResetFilters();repairSummary="";upgradeFile="";ResetDownloadRoot();recentlySeen.Clear();checkedStates.Clear();diagnosis=repairInfo=null;repairMod=repairSrc=healthText="";lines=new();selection.Clear();editIds.Clear();cards.Clear();list.Clear();undo.Clear();
  if(path!=""){activeReceipt=null;waiting.Clear();review=null;}
  detail=new();targets=new();rows=new();confirm=null;focus="";current=Guid.Empty;cardsDirty=true;refresh=0;
 }
 void Navigate(string to){
  to=FirstPage(Moved.GetValueOrDefault(to,to));
  if(to=="批量汉化"&&section!=to)trArrive=true;
  if(to=="冒险者大厅")to="我的衣柜";
  if(to=="换装与换舞")to="更换装备";
  if(to=="术语与记忆")to="个人词库";
  if(to=="外观与关于")to="外观主题";
  if(to=="导出与合并")to="导出与拆分";
  if(to!="模组详情")lastPage=to;
  if(to!=section&&to=="我的衣柜"&&section!="模组详情")ResetFilters();
  section=to;confirm=null;page=0;question="";healthPage=0;
  if(to is "我的收藏" or "我的衣柜"){search="";batch=false;}
  if(to=="前置检测")filterDeps="";
  if(to=="批量汉化")editPage=0;
  if(to is "我的衣柜" or "我的收藏")filter="全部";
  pendingWords=to is "翻译记忆" or "个人词库" or "用量与预估";
 }
 string confirmVerb="继续";
 void Ask(string q,Action a,string verb="继续"){question=q;confirm=a;confirmVerb=verb;confirmSince=Environment.TickCount64;}
 long confirmSince;
 void Notice(string text,bool popup=true){
  message=text.Trim();
  cfg.History.Insert(0,DateTime.Now.ToString("MM/dd HH:mm")+"   "+Brief(message,490));
  if(cfg.History.Count>100)cfg.History.RemoveRange(100,cfg.History.Count-100);
  Save();
  if(popup&&cfg.Notify&&!AnyOpen)try{toast?.ShowNormal("星匣  "+Brief(message.Replace('\n',' '),72));}catch{}
 }
 void EnsureConnection(){
  if(!connected||path.Length==0)throw new Exception("请先启用 Penumbra 并设置模组根目录");
  var root=pi.GetIpcSubscriber<string>("Penumbra.GetModDirectory").InvokeFunc();
  if(string.IsNullOrWhiteSpace(root)||!Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)).Equals(path,StringComparison.OrdinalIgnoreCase))throw new Exception("模组根目录已变化，请稍后重试");
 }
 void EnsureCollection(Guid expected){
  EnsureConnection();Sync();
  if(expected==Guid.Empty||current!=expected)throw new Exception("当前编辑合集已变化，请重新确认");
 }
 void AfterAdd(JsonArray mods,bool enable,Guid expected,ref string msg,bool restored=false){
  if(mods.Count==0)return;
  cardsDirty=true;refresh=0;nextScan=0;
  foreach(var row in mods){
   string folder=row.ToString();
   try{
    EnsureConnection();
    if(Path.GetFileName(folder)!=folder||!restored&&!folder.StartsWith("Star_"))throw new Exception("目录异常");
    var known=pi.GetIpcSubscriber<Dictionary<string,string>>("Penumbra.GetModList").InvokeFunc();
    int code=known.ContainsKey(folder)?0:pi.GetIpcSubscriber<string,int>("Penumbra.AddMod.V5").InvokeFunc(folder);
    list=pi.GetIpcSubscriber<Dictionary<string,string>>("Penumbra.GetModList").InvokeFunc();
    if(!list.TryGetValue(folder,out var title)){msg+="  未登记("+code+")，可用 /star sync 重试";continue;}
    msg+="  已登记 "+title;
    var marker=Path.Combine(path,folder,".star-install");
    if(File.Exists(marker)&&new FileInfo(marker).Length==32&&!Link(marker))undo[folder]=File.ReadAllText(marker);
    if(enable){EnsureCollection(expected);Toggle(folder,true);WatchClash(folder);msg+="  已启用";}
   }catch(Exception ex){msg+="  "+ex.Message;}
  }
 }
 record Job(string Op,string Root,string File,bool Auto,bool Enable,Guid Collection,string[] Ids,string Password);
 Job job;
 Task<JsonObject> task;
 bool Busy=>task!=null;
 volatile string progress="";
 static readonly UTF8Encoding utf8=new(false);
 internal static async Task<JsonObject> Execute(string enginePath,string input,Action<string> onProgress,CancellationToken stop=default){
  if(!File.Exists(enginePath))throw new Exception("请完整解压插件，缺少 StarCore 文件夹");
  var info=new ProcessStartInfo(enginePath){WorkingDirectory=Path.GetDirectoryName(enginePath),UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,StandardInputEncoding=utf8,RedirectStandardOutput=true,StandardOutputEncoding=utf8,RedirectStandardError=true,StandardErrorEncoding=utf8};
  using var proc=Process.Start(info)??throw new Exception("无法启动本地处理程序");
  using var kill=stop.Register(()=>{try{proc.Kill(true);}catch{}});
  var err=proc.StandardError.ReadToEndAsync();
  await proc.StandardInput.WriteLineAsync(input).ConfigureAwait(false);proc.StandardInput.Close();
  JsonObject output=null;
  while(await proc.StandardOutput.ReadLineAsync().ConfigureAwait(false) is string line){
   if(line.Length==0||line[0]!='{')continue;
   var obj=JsonNode.Parse(line).AsObject();
   if(obj.ContainsKey("progress"))onProgress(Str(obj,"progress"));else output=obj;
  }
  await proc.WaitForExitAsync().ConfigureAwait(false);await err.ConfigureAwait(false);
  if(stop.IsCancellationRequested)throw new Exception("已取消");
  if(output==null||proc.ExitCode!=0)throw new Exception("处理程序未返回结果，请检查 StarCore 文件是否完整");
  return output;
 }
 void Run(string op,JsonObject extras=null,string[] ids=null,bool automatic=false,bool api=false){
  if(Busy){message="请等待当前任务完成";return;}
  bool plain=extras!=null&&Yes(extras,"plain");
  if(!plain&&!api&&!LocalOK&&(op is "preview" or "note" or "autoText"||op=="install"&&cfg.Translate!=1)){
   Navigate("翻译方式");message="请先安装离线模型或选择 API。";return;
  }
  if(op=="install"&&!cfg.Chosen32&&!plain){Navigate("翻译方式");return;}
  if(op is not ("component" or "names" or "detect" or "check" or "word" or "fetch" or "test" or "balance" or "note" or "probe" or "inspect" or "discard"))EnsureConnection();
  if(op=="install")Sync();
  ids??=selection.ToArray();
  var q=extras??new JsonObject();
  q["op"]=op;q["path"]=path;q["drop"]=cfg.Drop.Trim();q["tt"]=cfg.TT.Trim();q["game"]=cfg.Game.Trim();
  q["manage12"]=true;
  if(!api&&UseFine)q["engine"]="hy";
  if(op=="preview"&&trAgain)q["again"]=true;
  if(op=="cost"){q["rateModel"]=model.Trim();q["rateUrl"]=endpoint.Trim();}
  q["keepPack"]=cfg.KeepPack;q["autoFind"]=cfg.AutoFind;q["searchDir"]=cfg.SearchDir;
  q["ids"]=J(ids);q["auto"]=automatic;q["flags"]=J(new[]{cfg.Title,cfg.Description,cfg.Options});
  q["namesOnlyLocalTerms"]=!LocalOK||cfg.Translate!=0;q["archive"]=cfg.Archive;q["translate"]=cfg.Translate!=1&&!plain;
  if(api&&automatic&&!AutoApiAllowed)throw new Exception("请重新授权下载自动翻译");
  if(api){q["useApi"]=true;q["url"]=endpoint;q["model"]=model;q["secret"]=token;}
  job=new Job(op,path,Str(q,"file"),automatic,autoEnable&&op=="install",current,ids,Str(q,"password"));
  var input=q.ToJsonString();
  progress=op switch{"library"=>"整理衣柜","detect"=>"识别本机目录","health"=>"检查文件","move"=>"创建副本","plan15"=>"配装备","moves15"=>"换装备","word"=>"读取个人词库","upgrade"=>"转换旧包","fetch"=>"下载模组","preview"=>"生成预览","commit"=>"备份并写入",_=>"检查文件并处理"};
  jobStop?.Dispose();jobStop=new CancellationTokenSource();var stopping=jobStop.Token;
  task=Task.Run(()=>Execute(exe,input,s=>progress=s,stopping));
 }
 // Only jobs that never write into the mod directory may be stopped half way.
 CancellationTokenSource jobStop;
 bool CanStop=>Busy&&jobStop?.IsCancellationRequested==false&&job?.Op is "preview" or "note" or "names" or "health" or "space13" or "bin13" or "dupes12" or "vault12" or "conflict12" or "deps13" or "tags13" or "recognize13" or "cost" or "test" or "balance" or "backupList" or "plan15"||Busy&&job?.Op=="moves15"&&!swapHalted;
 void StopJob(){
  if(!CanStop)return;
  if(job.Op=="moves15"){HaltSwap();return;}
  prebill=false;progress="正在取消";jobStop.Cancel();
 }
 void Result(JsonObject r,Job j){
  var op=j.Op;
  if(j.Root!=path&&op is not ("word" or "detect" or "check" or "test" or "balance")&&!(j.Root==""&&op is "probe" or "inspect" or "discard")){Notice("模组根目录已切换，请检查上一目录的任务结果");return;}
  var msg=Str(r,"msg");
  if(r.ContainsKey("error")){
   if(op=="detail")wantSource="";
   if(op=="conflict12")quietClash="";
   Fault(op+"  "+Str(r,"error"));
   string fail=(j.File.Length>0?Path.GetFileName(j.File)+"  ":"")+Str(r,"error");
   if(op is "library" or "detect"){message=fail;return;}
   if(op=="cost")prebill=false;if(op=="recognize13")probe13=null;
   if(op is "install" or "inspect" or "probe"){DownloadError(j,r);QueueFailure(j,fail);Notice(fail,false);return;}
   if(op is "upgradeInstalled" or "upgrade" or "upgradeMany")LogRepair(fail);
   if(op=="component")componentNote=fail;
   Notice(fail,!AnyOpen);Fail(fail);if(!AnyOpen)trouble="";return;
  }
  if(Yes(r,"ignored"))return;
  switch(op){
   case "check":case "detect":
    var priorDrop=cfg.Drop;
    if(op=="check"||cfg.Drop=="")cfg.Drop=Str(r,"drop");
    if(op=="check"||cfg.Game=="")cfg.Game=Str(r,"game");
    if(op=="check"||cfg.TT=="")cfg.TT=Str(r,"tt");
    var watching=cfg.WatchDownloads&&!string.IsNullOrWhiteSpace(cfg.Drop);
    if(watch!=watching||!SameDownload(priorDrop,cfg.Drop)){watch=watching;RefreshWatch();}
    Save();message=msg==""?"目录已识别，请核对后使用":msg;return;
   case "cost":Result13(op,r);PromptCost13(j);return;
   case "deps13":case "recognize13":case "bin13":case "space13":case "tags13":Result13(op,r);return;
   case "purge13":case "trash13":bin13=space13=null;cardsDirty=true;refresh=0;break;
   case "conflict12":case "dupes12":case "vault12":case "lookpic":Accept12(op,r);return;
   case "park12":case "restore12":
    duplicates12=vault12=null;checkedStates.Clear();lastContent="";break;
   case "library":
    InvalidateOrder();cards.Clear();foreach(var v in Arr(r,"cards"))cards[Str(v,"k")]=v.AsObject();
    QueueThumbs(r);homePoll=0;summary=msg;ApplyTagRules();return;
   case "detail":
    fitNote="";focus=j.Ids[0];detail=r;LoadWearList(focus);tags=Tag(focus);cover="";source="";targets=new();
    if(chooseTarget){
     selection.Clear();selection.Add(focus);Navigate(ToolPage());
     if(detail["sources"] is JsonObject candidates&&(candidates.ContainsKey(wantSource)||candidates.Count==1&&candidates.First().Key.Contains(':'))){
      source=candidates.ContainsKey(wantSource)?wantSource:candidates.First().Key;freeTargets=Array.Empty<string>();Run("targets",new JsonObject{{"src",source}},new[]{focus});
     }
    }else Navigate("模组详情");
    chooseTarget=false;wantSource="";return;
   case "word":words=Arr(r,"words");wordText=msg;wordPage=0;message=msg;return;
   case "backupList":backupRows=Arr(r,"backups");backupPage=0;break;
   case "upgradeMany":
    foreach(var line in Arr(r,"details"))LogRepair(line.ToString());
    LogRepair(msg);Navigate("修复记录");break;
   case "component":componentNote=msg;break;
   case "upgradeInstalled":upgradeFile=Str(r,"file");LogRepair(msg);Navigate("模组体检");break;
   case "health":diagnosis=r;lines=Arr(r,"lines");healthText=msg;healthPage=0;repairMod="";break;
   case "repairPreview":repairInfo=r;repairMod=j.Ids.Single();repairSrc=j.File;Navigate("模组体检");lastContent="";break;
   case "batchRepair":case "repair":
    repairMod="";diagnosis=null;healthText=msg;lines=new();
    foreach(var entry in Arr(r,"details"))LogRepair(entry.ToString());
    LogRepair(msg);repairSummary=msg;break;
   case "targets":ReadFree(r);targetPage=0;targets=Arr(r,"targets");targetPage=0;targetQuery="";
    var looks=Arr(r,"looks");targetRows=targets.Select((x,i)=>(JsonNode)new JsonObject{{"name",x.ToString()},{"look",i<looks.Count?looks[i].ToString():""}}).ToList();return;
   case "names":case "note":{
    int index=WaitIndex(j.File);
    if(index<0)return;
    var dest=pendingPackages[index].Data;
    if(op=="note")dest["notes"]=Str(r,"notes");
    else{dest["zh"]=Arr(r,"zh").DeepClone();dest["msg"]=msg;message=msg;}
    return;
   }
   case "preview":if(Arr(r,"rows").Count==0){Notice("没有需要翻译的英文，或者译文和原文相同");return;}rows=Arr(r,"rows");editIds.Clear();editIds.UnionWith(j.Ids);editPage=0;Navigate("批量汉化");message=msg;return;
   case "commit":
    // Nothing was written: keep the reviewed text on screen instead of throwing the work away.
    if(Arr(r,"reload").Count==0){Notice("没有写入。"+msg);return;}
    selection.Clear();selection.UnionWith(Arr(r,"reload").Select(x=>x.ToString()));
    trDone="中文已写进 "+selection.Count+" 件模组"+(Yes(r,"failed")?"，其余没有写入："+msg:"");trDoneOk=!Yes(r,"failed");keepDone=section!="批量汉化";
    rows=new();editIds.Clear();Navigate("批量汉化");trOnly=true;break;
   case "fetch":file=Str(r,"file");break;
   case "undo":
    var key=j.Ids.Single();var mark=Str(r,"marker");var copy=Str(r,"undoFile");
    undoFile=copy;Notice(msg,false);
    Ask("已校验恢复包。确认从 Penumbra 移除 "+list.GetValueOrDefault(key,key)+"？所有合集都会受影响，原选项不随文件备份。",()=>{
     EnsureConnection();Sync();
     string folder=Path.Combine(path,key),marker=Path.Combine(folder,".star-install");
     if(path!=j.Root||!File.Exists(copy)||!list.ContainsKey(key)||undo.GetValueOrDefault(key)!=mark||Link(folder)||Link(marker)||File.ReadAllText(marker)!=mark)throw new Exception("安装状态已变化，停止移除");
     int ec=pi.GetIpcSubscriber<string,string,int>("Penumbra.DeleteMod.V5").InvokeFunc(key,"");
     Sync();cardsDirty=true;refresh=0;
     if(list.ContainsKey(key)||Directory.Exists(folder)){Notice("尚未确认移除，返回码 "+ec+"。恢复包已保留");return;}
     selection.Remove(key);undo.Remove(key);Notice("已撤销本次安装。可在记录中重新安装恢复包。");
    });return;
   case "cover":
    if(j.Ids.Length==1){
     var f=j.Ids[0];
     if(cards.TryGetValue(f,out var card))card["pic"]=Str(r,"pic");
     if(focus==f){detail["pic"]=Str(r,"pic");cover="";}
    }
    cardsDirty=true;break;
   case "plan15":ReadPlan(r);return;
   case "move":detail=new();focus="";Navigate("我的衣柜");break;
  }
  if(op is "park12" or "restore12" or "install" or "trash13"){
   bin13=space13=null;
   conflicts12=diagnosis=duplicates12=vault12=null;
   if(op is "park12" or "trash13"){
    var key=Str(r,"parked");selection.Remove(key);
    try{pi.GetIpcSubscriber<string,string,int>("Penumbra.ReloadMod.V5").InvokeFunc(key,"");}catch{}
    Sync();refresh=0;
   }
  }
  if(Yes(r,"refresh"))cardsDirty=true;
  if(r["reload"] is JsonArray reload){
   checkedStates.Clear();
   cardsDirty=true;refresh=0;
   foreach(var k in reload)try{
    var ec=pi.GetIpcSubscriber<string,string,int>("Penumbra.ReloadMod.V5").InvokeFunc(k.ToString(),"");
    if(ec!=0)msg+="  重载返回 "+ec;
   }catch{msg+="  文字已保存，重载未成功";}
  }
  if(op=="install")RecoverOptions(r,ref msg);
  AfterAdd(Arr(r,"added"),j.Enable,j.Collection,ref msg,op=="restore12");
  if(op=="moves15")msg=MadeSwaps(r);
  if(op is "install" or "move")ReceiveResults(r,j);
  DownloadResult(r,j);
  if(op=="install")QueueRecheck(r,j);
  if(Yes(r,"review")&&review!=null)PendingCard(r);
  if(j.File!=""&&op is "install" or "upgrade")msg=Path.GetFileName(j.File)+"  "+msg;
  if(op=="move"&&Arr(r,"added").FirstOrDefault() is JsonNode moved&&list.ContainsKey(moved.ToString()))Inspect(moved.ToString());
  if(op=="coat14"){Redraw(false,true);if(section=="模组详情"&&focus==j.Ids[0])Inspect(focus);}
  if(op is "batchRepair" or "repair")Run("health",null,Array.Empty<string>());
  if(msg.Length>0)Notice(msg,op is not ("cost" or "test" or "balance" or "install" or "inspect" or "probe" or "move")&&!(op=="moves15"&&opened&&section=="批量换装备"));
 }
 string pendingOpen="";
 void OpenDetails(string folder){
  EnsureConnection();Sync();
  if(!list.ContainsKey(folder))throw new Exception("Penumbra 列表里还没有这个模组，请先同步。");
  Show();pendingOpen=folder;message="正在打开 "+list[folder];
 }
 void Pump(){
  if(disposed)return;
  CheckSetup();
  if(task?.IsCompleted==true){
   var ended=task;var completed=job;task=null;job=null;
   try{Result(ended.IsCompletedSuccessfully?ended.Result:new JsonObject{{"error",ended.Exception?.GetBaseException().Message??"处理程序已取消"}},completed);}
   catch(Exception e){Notice(e.Message);}
  }
  UpdatePhoto();
  JewelTick();ThumbTick();WebTick();RecheckTick();
  if(shot!=null){WatchDownloads();return;}
  if(!detected&&!Busy){detected=true;Run("detect");return;}
  if(pendingOpen!=""&&!Busy&&connected){
   var wanted=pendingOpen;pendingOpen="";
   if(list.ContainsKey(wanted)){Inspect(wanted);return;}
  }
  if(DownloadPump()||Busy||confirm!=null)return;
  if(ClashTick())return;
  if(opened&&pendingWords){pendingWords=false;Run("word");return;}
  if(!connected)return;
  if(cardsDirty&&(quickOpen || opened&&section is "首页" or "安装记录" or "试衣间" or "穿搭日历" or "搭配方案" or "我的精选" or "当前穿搭" or "身上模组" or "我的标签" or "我的衣柜" or "我的收藏" or "批量汉化")){
   cardsDirty=false;Run("library");
  }
 }
}
