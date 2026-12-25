using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dalamud.Game.Command;
using Dalamud.Bindings.ImGui;
using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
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
 void Discover(string root,bool manual){
  if(scannedRoot!=root||manual){checkedIds.Clear();scannedRoot=root;}
  nextScan=Environment.TickCount64+15000;
  var before=pi.GetIpcSubscriber<Dictionary<string,string>>("Penumbra.GetModList").InvokeFunc();
  int added=0,errors=0,known=0;
  string detail="";
  foreach(var d in Directory.EnumerateDirectories(root,"Star_*")){
   string folder=Path.GetFileName(d);
   if(!Regex.IsMatch(folder,@"^Star_[0-9a-f]{12}_.{1,68}$"))continue;
   if(before.ContainsKey(folder)){known++;continue;}
   try{
    if((File.GetAttributes(d)&FileAttributes.ReparsePoint)!=0)continue;
    var marker=new FileInfo(Path.Combine(d,".star-install"));
    if(!marker.Exists||marker.Length!=32||(marker.Attributes&FileAttributes.ReparsePoint)!=0)continue;
    var id=File.ReadAllText(marker.FullName);
    var meta=new FileInfo(Path.Combine(d,"meta.json"));
    if(!Guid.TryParseExact(id,"N",out _)||!meta.Exists||(meta.Attributes&FileAttributes.ReparsePoint)!=0||checkedIds.Contains(id))continue;
    var code=pi.GetIpcSubscriber<string,int>("Penumbra.AddMod.V5").InvokeFunc(folder);
    var after=pi.GetIpcSubscriber<Dictionary<string,string>>("Penumbra.GetModList").InvokeFunc();
    if(after.ContainsKey(folder)){added++;checkedIds.Add(id);ExternalArrival(folder,after[folder]);}
    else{errors++;detail=folder+"  返回码 "+code;}
    if(added+errors>=8){nextScan=Environment.TickCount64+3000;break;}
   }catch(Exception ex){errors++;detail=ex.Message;log.Error(ex,"星匣添加 "+folder);}
  }
  if(manual||errors+added>0||report=="等待连接 Penumbra")
   report="星匣模组   已在列表 "+known+"   新增 "+added+"   未确认 "+errors+"  "+detail;
  if(added>0||manual){refresh=0;cardsDirty=true;}
  if(added>0)Notice(report,false);
  else if(search=="Star_"&&opened)message=report;
 }
 public Plugin(IDalamudPluginInterface pi,IFramework framework,IPluginLog log,ICommandManager commands,ITextureProvider textures,IToastGui toast,Dalamud.Interface.DragDrop.IDragDropManager drop,ITextureReadbackProvider captureService,IClientState clientState,IObjectTable objects,IDataManager gameData)
  : this(pi,framework,log,commands,textures,toast,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"XaesStarBridge")) {dropManager=drop;readback=captureService;LoadType();LoadFitting(clientState,objects,gameData);}
 private Plugin(IDalamudPluginInterface pi,IFramework framework,IPluginLog log,ICommandManager commands,ITextureProvider textures,IToastGui toast,string configRoot) {
  dir=configRoot;
  this.pi=pi;fw=framework;this.log=log;Directory.CreateDirectory(dir);
  this.textures=textures;this.toast=toast;Start();this.commands=commands;commands.AddHandler("/star",new CommandInfo(Open){HelpMessage="星匣模组管家 · /star sync 同步 · /star help 教程"});pi.UiBuilder.Draw+=Draw;pi.UiBuilder.OpenMainUi+=Show;pi.UiBuilder.OpenConfigUi+=Settings;fw.Update+=Tick;
 }
 public void Dispose() {Stop();pi.UiBuilder.Draw-=Draw;pi.UiBuilder.OpenMainUi-=Show;pi.UiBuilder.OpenConfigUi-=Settings; commands.RemoveHandler("/star");fw.Update-=Tick;try{File.Delete(Path.Combine(dir,"online"));}catch{}}
 void Tick(IFramework _){
  try{Pump();}catch(Exception ex){message=ex.Message;}
  if(Environment.TickCount64<next)return;
  next=Environment.TickCount64+2200;
  glamourer=Fitting.Connected(pi);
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
 string search="",message="将模组包拖到窗口任意位置即可导入。";
 Dictionary<string,string> list=new();
 string path="";
 Guid current;
 string currentName="";
 long refresh;
 int page;
 
 void Open(string _,string args){
  if(shot!=null){EndPhoto();if(string.IsNullOrWhiteSpace(args))return;}
  if(folded){folded=false;opened=true;if(string.IsNullOrWhiteSpace(args))return;}
  if(args.Trim().Equals("help",StringComparison.OrdinalIgnoreCase)){opened=true;Navigate("新手教程");return;}
  if(args.Trim().Equals("sync",StringComparison.OrdinalIgnoreCase)){
   opened=true;Navigate("我的衣柜");filter="全部";search="Star_";page=0;refresh=0;next=0;nextScan=0;
   checkedIds.Clear();report="等待连接 Penumbra";return;
  }
  if(!string.IsNullOrWhiteSpace(args)){opened=true;Navigate("我的衣柜");search=args.Trim();filter="全部";}else opened=!opened;
  refresh=0;page=0;
 }
 void Sync(){
  var refreshed=pi.GetIpcSubscriber<Dictionary<string,string>>("Penumbra.GetModList").InvokeFunc();
  if(refreshed.Count!=list.Count||refreshed.Any(x=>!list.TryGetValue(x.Key,out var old)||old!=x.Value))cardsDirty=true;
  list=refreshed;InvalidateOrder();
  var col=pi.GetIpcSubscriber<byte,(Guid,string)?>("Penumbra.GetCollection").InvokeFunc(226);
  checkedStates.Clear();current=col?.Item1??Guid.Empty;currentName=col?.Item2??"无";
  
 }
 (bool enabled, Dictionary<string,List<string>> settings) State(string f){
  var res=pi.GetIpcSubscriber<Guid,string,string,bool,(int,(bool,int,Dictionary<string,List<string>>,bool)?)>("Penumbra.GetCurrentModSettings.V5").InvokeFunc(current,f,"",true);
  if(res.Item1>1)throw new Exception("无法读取选项 "+res.Item1);
  return (res.Item2?.Item1??false,res.Item2?.Item3??new());
 }
 void Toggle(string f,bool b){
  if(current==Guid.Empty)throw new Exception("请先在 Penumbra 选择当前编辑合集");
  int n=pi.GetIpcSubscriber<Guid,string,string,bool,int>("Penumbra.TrySetMod.V5").InvokeFunc(current,f,"",b);
  if(n!=0&&n!=1)throw new Exception("启用状态写入失败 "+n);checkedStates.Remove(f);
 }
 record Item(string folder,Dictionary<string,List<string>> settings);
 record Batch(string root,string op,List<Item> items);
 record Preset(string Name,List<Item> Items);
 List<Preset> outfits=new();
 // Penumbra addresses groups and options by name. Follow the labels that StarCore changed.
 internal static Dictionary<string,List<string>> Renamed(Dictionary<string,List<string>> settings,JsonArray groups){
  var result=new Dictionary<string,List<string>>();
  foreach(var kv in settings){
   var g=groups.FirstOrDefault(x=>string.Equals(Str(x,"old"),kv.Key,StringComparison.OrdinalIgnoreCase));
   result[g==null?kv.Key:Str(g,"new",kv.Key)]=kv.Value.Select(o=>Str(g?["options"],o,o)).ToList();
  }
  return result;
 }
 void RenameLooks(JsonObject renames){
  if(renames==null||renames.Count==0)return;
  foreach(var items in cfg.Looks.Values)for(int i=0;i<items.Count;i++)
   if(renames[items[i].folder] is JsonArray groups)items[i]=items[i] with{settings=Renamed(items[i].settings,groups)};
  Save();
 }
 internal static string MissingOption(Dictionary<string,List<string>> wanted,IReadOnlyDictionary<string,(string[],int)> available){
  foreach(var kv in wanted){
   var names=available?.Where(x=>x.Key.Equals(kv.Key,StringComparison.OrdinalIgnoreCase)).Select(x=>x.Value.Item1).FirstOrDefault();
   if(names==null)return kv.Key;
   foreach(var o in kv.Value)if(!names.Contains(o))return kv.Key+" / "+o;
  }
  return null;
 }
 string Apply(List<Item> items,bool outfit){
  if(items.Count>250||items.Any(i=>!list.ContainsKey(i.folder)))throw new Exception("模组列表有变化，请刷新。");
  if(current==Guid.Empty)throw new Exception("请先在 Penumbra 选择当前编辑合集");
  // Check every option before the first change, so a stale outfit is never half applied.
  foreach(var it in items.Where(i=>i.settings.Count>0)){
   var gone=MissingOption(it.settings,pi.GetIpcSubscriber<string,string,IReadOnlyDictionary<string,(string[],int)>>("Penumbra.GetAvailableModSettings.V5").InvokeFunc(it.folder,""));
   if(gone!=null)throw new Exception("「"+list[it.folder]+"」的选项已改名或移除："+gone+"。未做任何更改，请重新保存这套搭配。");
  }
  var active=items.Select(i=>i.folder).ToHashSet();
  cfg.Worn.TryGetValue(current,out var last);
  // Remember both sets until the switch is complete, in case it stops midway.
  if(outfit){cfg.Worn[current]=last==null?active:last.Union(active).ToHashSet();Save();}
  foreach(var it in items){
   Toggle(it.folder,true);
   foreach(var opt in it.settings){
    int n=pi.GetIpcSubscriber<Guid,string,string,string,IReadOnlyList<string>,int>("Penumbra.TrySetModSettings.V5").InvokeFunc(current,it.folder,"",opt.Key,opt.Value);
    if(n!=0&&n!=1)throw new Exception("部分选项未应用，检查 "+opt.Key+" "+n);
   }
  }
  if(outfit){
   if(last!=null)foreach(var f in last.Except(active))if(list.ContainsKey(f))Toggle(f,false);
   cfg.Worn[current]=active;Save();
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
