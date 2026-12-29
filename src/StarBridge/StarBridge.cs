using System.Linq;
using System.Text.Json;
using Dalamud.Game.Command;
using Dalamud.Bindings.ImGui;
using System;
using System.IO;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

[assembly: System.Reflection.AssemblyVersion("1.4.1.1")]
namespace StarBridge;
public sealed partial class Plugin : IDalamudPlugin {
 readonly IDalamudPluginInterface pi;
 readonly IFramework fw;
 readonly IPluginLog log;
 readonly string dir;
 long next;
 long nextScan;
 string report="等待连接 Penumbra";
 string scannedRoot="";
 readonly HashSet<string> checkedIds=new(StringComparer.OrdinalIgnoreCase);
 readonly Dictionary<string,int> registerTries=new();
 void Discover(string root,bool manual){
  if(folderScan==null){folderScan=Task.Run(()=>OwnFolders(root));next=Math.Min(next,Environment.TickCount64+120);return;}
  if(!folderScan.IsCompleted){next=Math.Min(next,Environment.TickCount64+120);return;}
  var scan=folderScan;folderScan=null;
  if(manual)registerTries.Clear();
  if(scannedRoot!=root||manual){checkedIds.Clear();scannedRoot=root;}
  nextScan=Environment.TickCount64+15000;
  var before=pi.GetIpcSubscriber<Dictionary<string,string>>("Penumbra.GetModList").InvokeFunc();
  int added=0,errors=0,known=0;
  string detail="";
  foreach(var d in scan.GetAwaiter().GetResult()){
   string folder=Path.GetFileName(d);
   if(Path.GetDirectoryName(d)!=root){nextScan=0;break;}
   if(before.ContainsKey(folder)){known++;continue;}
   try{
    if((File.GetAttributes(d)&FileAttributes.ReparsePoint)!=0)continue;
    var marker=new FileInfo(Path.Combine(d,".star-install"));
    if(!marker.Exists||marker.Length!=32||(marker.Attributes&FileAttributes.ReparsePoint)!=0)continue;
    var id=File.ReadAllText(marker.FullName);
    var meta=new FileInfo(Path.Combine(d,"meta.json"));
    if(!Guid.TryParseExact(id,"N",out _)||!meta.Exists||(meta.Attributes&FileAttributes.ReparsePoint)!=0||checkedIds.Contains(id)||registerTries.GetValueOrDefault(id)>1)continue;
    var code=pi.GetIpcSubscriber<string,int>("Penumbra.AddMod.V5").InvokeFunc(folder);
    var after=pi.GetIpcSubscriber<Dictionary<string,string>>("Penumbra.GetModList").InvokeFunc();
    if(after.ContainsKey(folder)){added++;checkedIds.Add(id);ExternalArrival(folder,after[folder]);}
    else{
     errors++;detail=folder;
     // Penumbra reports success even when it cannot read the mod. Repeating the call every
     // few seconds would only repeat its error notice, so stop after two tries.
     registerTries[id]=registerTries.GetValueOrDefault(id)+1;
    }
    if(added+errors>=8){nextScan=Environment.TickCount64+3000;break;}
   }catch(Exception ex){errors++;detail=ex.Message;log.Error(ex,"星匣添加 "+folder);}
  }
  if(manual||errors+added>0||report=="等待连接 Penumbra")
   report="星匣模组   已在列表 "+known+"   新增 "+added+"   未确认 "+errors+"  "+detail;
  if(added>0||manual){refresh=0;cardsDirty=true;}
  if(added>0)Notice(report,false);
  else if(search=="Star_"&&opened)message=report;
 }
 public Plugin(IDalamudPluginInterface pi,IFramework framework,IPluginLog log,ICommandManager commands,ITextureProvider textures,IToastGui toast,Dalamud.Interface.DragDrop.IDragDropManager drop,ITextureReadbackProvider captureService,IPlayerState playerState,IClientState clientState,IUnlockState unlockState,ICondition condition,IDataManager gameData,IGameGui gameGui)
  : this(pi,framework,log,commands,textures,toast,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"XaesStarBridge")) {this.gameData=gameData;this.gameGui=gameGui;player=playerState;client13=clientState;unlocks13=unlockState;condition13=condition;dropManager=drop;readback=captureService;LoadType();}
 private Plugin(IDalamudPluginInterface pi,IFramework framework,IPluginLog log,ICommandManager commands,ITextureProvider textures,IToastGui toast,string configRoot) {
  dir=configRoot;
  this.pi=pi;fw=framework;this.log=log;Directory.CreateDirectory(dir);
  this.textures=textures;this.toast=toast;Start();this.commands=commands;commands.AddHandler("/star",new CommandInfo(Open){HelpMessage="星匣模组管家 · /star quick 快捷衣柜 · /star sync 同步 · /star help 教程"});pi.UiBuilder.Draw+=Draw;pi.UiBuilder.OpenMainUi+=Show;pi.UiBuilder.OpenConfigUi+=Settings;fw.Update+=Tick;
 }
 public void Dispose() {EndPhoto();RestoreGameUi();Stop();pi.UiBuilder.Draw-=Draw;pi.UiBuilder.OpenMainUi-=Show;pi.UiBuilder.OpenConfigUi-=Settings; commands.RemoveHandler("/star");fw.Update-=Tick;try{File.Delete(Path.Combine(dir,"online"));}catch{}}
 void Tick(IFramework _){
  try{UiTick();SettingsTick();FittingTick();Pump();Tick13();}catch(Exception ex){message=ex.Message;Fault(ex.Message);}
  if(Environment.TickCount64<next)return;
  next=Environment.TickCount64+2200;
  try{
   var root=pi.GetIpcSubscriber<string>("Penumbra.GetModDirectory").InvokeFunc();
   if(string.IsNullOrEmpty(root)||!Directory.Exists(root)){Connected(false);return;}
   root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
   if(path!=root){ChangedRoot();path=root;} Connected(true);
   try{BatchTick(root);}catch(Exception ex){log.Error(ex,"星匣批处理");}
   var beat=Path.Combine(dir,"online");
   if(!File.Exists(beat)||DateTime.UtcNow-File.GetLastWriteTimeUtc(beat)>TimeSpan.FromSeconds(5))
    File.WriteAllText(beat,Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)));
   if((Environment.TickCount64>=nextScan||scannedRoot!=root)&&job?.Op is not ("install" or "move")){
    try{Discover(root,false);}catch(Exception ex){report="同步失败 "+ex.Message;log.Error(ex,"星匣同步");}
   }
   foreach(var f in Directory.EnumerateFiles(dir,"*.request")){
    if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(f),"N",out var id))continue;
    if(DateTime.UtcNow-File.GetLastWriteTimeUtc(f)>TimeSpan.FromMinutes(3)||new FileInfo(f).Length>2048)continue;
    var lines=File.ReadAllLines(f);
    if(lines.Length!=3||!string.Equals(lines[0],Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)),StringComparison.OrdinalIgnoreCase))continue;
    var folder=lines[1];
    if(!Regex.IsMatch(folder,@"^Star_[0-9a-f]{12}_[^\x00-\x1f\\/:*?""<>|]{1,68}$"))continue;
    var d=Path.Combine(root,folder);
    if(!File.Exists(Path.Combine(d,"meta.json"))||(File.GetAttributes(d)&FileAttributes.ReparsePoint)!=0)continue;
    if(!File.Exists(Path.Combine(d,".star-install"))||File.ReadAllText(Path.Combine(d,".star-install"))!=id.ToString("N"))continue;
    string result;
    try{
     var list=pi.GetIpcSubscriber<Dictionary<string,string>>("Penumbra.GetModList").InvokeFunc();
     var ec=list.ContainsKey(folder)?0:pi.GetIpcSubscriber<string,int>("Penumbra.AddMod.V5").InvokeFunc(folder);
     bool confirmed=pi.GetIpcSubscriber<Dictionary<string,string>>("Penumbra.GetModList").InvokeFunc().ContainsKey(folder);
     result=confirmed?"已添加到 Penumbra":"未确认登记，请用 /star sync 核对，返回 "+ec;
     if(confirmed){refresh=0;cardsDirty=true;ExternalArrival(folder,pi.GetIpcSubscriber<Dictionary<string,string>>("Penumbra.GetModList").InvokeFunc().GetValueOrDefault(folder,folder));}
     if(confirmed && lines[2]=="enable"){
      var col=pi.GetIpcSubscriber<byte,(Guid,string)?>("Penumbra.GetCollection").InvokeFunc(226);
      if(col.HasValue&&col.Value.Item1!=Guid.Empty){
       var r=pi.GetIpcSubscriber<Guid,string,string,bool,int>("Penumbra.TrySetMod.V5").InvokeFunc(col.Value.Item1,folder,"",true);
       result+=r==0||r==1?"，已在当前合集中启用":"，启用失败 "+r;
      }else result+="，未找到当前合集，请手动启用";
     }
    }catch(Exception ex){log.Error(ex,"星匣 IPC");result="IPC 调用失败，请输入 /star sync 查看同步结果。";}
    File.WriteAllText(Path.ChangeExtension(f,".result"),result);
    File.Delete(f);
    break;
   }
  }catch(Exception ex){Connected(false);log.Debug(ex,"星匣等待 Penumbra");}
 }

 readonly ICommandManager commands;
 bool opened;
 string search="";
 Dictionary<string,string> list=new();
 string path="";
 Guid current;
 string currentName="";
 long refresh;
 int page;
 
 void Open(string _,string args){
  if(shot!=null){EndPhoto();if(string.IsNullOrWhiteSpace(args))return;}
  if(args.Trim().Equals("quick",StringComparison.OrdinalIgnoreCase)){OpenQuick();return;}
  if(folded){folded=false;opened=true;if(string.IsNullOrWhiteSpace(args))return;}
  if(args.Trim().Equals("help",StringComparison.OrdinalIgnoreCase)){opened=true;Navigate("新手教程");return;}
  if(args.Trim().Equals("sync",StringComparison.OrdinalIgnoreCase)){
   opened=true;Navigate("我的衣柜");filter="全部";search="Star_";page=0;refresh=0;next=0;nextScan=0;
   checkedIds.Clear();registerTries.Clear();report="等待连接 Penumbra";return;
  }
  if(!string.IsNullOrWhiteSpace(args)){opened=true;Navigate("我的衣柜");search=args.Trim();filter="全部";}else opened=!opened;
  refresh=0;page=0;
 }
 void Sync(){
  var refreshed=pi.GetIpcSubscriber<Dictionary<string,string>>("Penumbra.GetModList").InvokeFunc();
  bool changed=refreshed.Count!=list.Count||refreshed.Any(x=>!list.TryGetValue(x.Key,out var old)||old!=x.Value);
  list=refreshed;if(changed){cardsDirty=true;InvalidateOrder();}
  var col=pi.GetIpcSubscriber<byte,(Guid,string)?>("Penumbra.GetCollection").InvokeFunc(226);
  var was=current;current=col?.Item1??Guid.Empty;currentName=col?.Item2??"无";AgeStates(was);
 }
 (bool enabled, Dictionary<string,List<string>> settings) State(string f){
  var res=pi.GetIpcSubscriber<Guid,string,string,bool,(int,(bool,int,Dictionary<string,List<string>>,bool)?)>("Penumbra.GetCurrentModSettings.V5").InvokeFunc(current,f,"",true);
  if(res.Item1>1)throw new Exception("无法读取选项 "+res.Item1);
  return (res.Item2?.Item1??false,res.Item2?.Item3??new());
 }
 void Toggle(string f,bool b){
  if(current==Guid.Empty)throw new Exception("请先在 Penumbra 选择当前编辑合集");
  int n=pi.GetIpcSubscriber<Guid,string,string,bool,int>("Penumbra.TrySetMod.V5").InvokeFunc(current,f,"",b);
  if(n!=0&&n!=1)throw new Exception("启用状态写入失败 "+n);checkedStates.Remove(f);InvalidateOrder();if(cfg.AutoRedraw)Redraw(false,true);
 }
 record Item(string folder,Dictionary<string,List<string>> settings);
 record Batch(string root,string op,List<Item> items);
 record Preset(string Name,List<Item> Items);
 List<Preset> outfits=new();
 Dictionary<Guid,HashSet<string>> previous=new();
 string Apply(List<Item> items,bool outfit){
  if(items.Count>250||items.Any(i=>!list.ContainsKey(i.folder)))throw new Exception("模组列表有变化，请刷新。");
  var active=items.Select(i=>i.folder).ToHashSet();
  foreach(var it in items){
   Toggle(it.folder,true);
   foreach(var opt in it.settings){
    int n=pi.GetIpcSubscriber<Guid,string,string,string,IReadOnlyList<string>,int>("Penumbra.TrySetModSettings.V5").InvokeFunc(current,it.folder,"",opt.Key,opt.Value);
    if(n!=0&&n!=1)throw new Exception("部分选项未应用，检查 "+opt.Key+" "+n);
   }
  }
  if(outfit){
   if(previous.TryGetValue(current,out var last))foreach(var f in last.Except(active))if(list.ContainsKey(f))Toggle(f,false);
   previous[current]=active;
  }
  return "已应用至 "+currentName;
 }
 void BatchTick(string root){
  path=root;
  var presets=Path.Combine(dir,"outfits.json");
  if(File.Exists(presets)&&new FileInfo(presets).Length<4194304){
   using var doc=JsonDocument.Parse(File.ReadAllText(presets));var data=doc.RootElement;
   if(string.Equals(root,data.GetProperty("root").GetString(),StringComparison.OrdinalIgnoreCase))outfits=JsonSerializer.Deserialize<List<Preset>>(data.GetProperty("sets"))??new();else outfits.Clear();
  }
  foreach(var file in Directory.EnumerateFiles(dir,"*.batch")){
   if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file),"N",out _)||DateTime.UtcNow-File.GetLastWriteTimeUtc(file)>TimeSpan.FromSeconds(12)||new FileInfo(file).Length>4194304)continue;
   string answer;
   try{
    var b=JsonSerializer.Deserialize<Batch>(File.ReadAllText(file));
    if(!string.Equals(Path.TrimEndingDirectorySeparator(root),b.root,StringComparison.OrdinalIgnoreCase))continue;
    Sync();
    if(b.items.Count>250||b.items.Any(i=>!list.ContainsKey(i.folder)))throw new Exception("请先使用 /star sync 同步");
    string msg="已处理";var opts=new Dictionary<string,Dictionary<string,List<string>>>();
    switch(b.op){
     case "snapshot":foreach(var i in b.items)opts[i.folder]=State(i.folder).settings;break;
     case "enable":case "outfit":msg=Apply(b.items,b.op=="outfit");break;
     case "disable":foreach(var i in b.items)Toggle(i.folder,false);break;
     case "reload":foreach(var i in b.items)pi.GetIpcSubscriber<string,string,int>("Penumbra.ReloadMod.V5").InvokeFunc(i.folder,"");break;
     case "redraw":pi.GetIpcSubscriber<int,int,object>("Penumbra.RedrawObject.V5").InvokeAction(0,0);break;
     default:throw new Exception("未知请求");
    }
    answer=JsonSerializer.Serialize(new{msg,opts});
   }catch(Exception ex){answer=JsonSerializer.Serialize(new{error=ex.Message});}
   File.WriteAllText(Path.ChangeExtension(file,".reply"),answer);File.Delete(file);break;
  }
 }
}
