using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
namespace StarBridge;
// Deleting a mod, checking that an installed mod survived, and folding gear that shares one look.
public sealed partial class Plugin {
 IDataManager gameData;
 // ---- delete, like Penumbra ----
 void DeleteMod(string k){
  EnsureConnection();
  string name=list.GetValueOrDefault(k,k),root=path,back=lastPage is "我的收藏"?lastPage:"我的衣柜";
  Ask("永久删除「"+name.Replace('？','?')+"」？会从 Penumbra 移除，硬盘上的文件也一起删掉，不可撤销，星匣不留备份。"+Related13(k),()=>{
   EnsureConnection();if(root!=path||Busy)throw new Exception("状态已变化，请重试");
   string folder=Path.Combine(path,k);
   if(Path.GetFileName(k)!=k||Link(folder))throw new Exception("模组目录异常，没有删除");
   int code=pi.GetIpcSubscriber<string,string,int>("Penumbra.DeleteMod.V5").InvokeFunc(k,"");
   Sync();
   if(list.ContainsKey(k)){Notice("Penumbra 没有删掉它，返回码 "+code);return;}
   selection.Remove(k);cfg.Favorites.Remove(k);cfg.Web.Remove(TrackKey(k));undo.Remove(k);cards.Remove(k);
   homeKeys=null;logRows=null;cardsDirty=true;refresh=0;webList=0;focus="";detail=new();conflicts12=null;
   Navigate(back);
   Notice(Directory.Exists(folder)?"已从 Penumbra 移除「"+name+"」，但有文件被占用没删干净。重启游戏后可手动删掉文件夹 "+k:"已删除「"+name+"」");
  },"删除");
 }
 // ---- the export folder trap ----
 sealed record ExportRisk(string Sync,string Folder);
 ExportRisk risk14;
 long riskNext;
 static string FindKey(JsonNode node,string key,int depth=0){
  if(node is not JsonObject o||depth>4)return null;
  if(o.TryGetPropertyValue(key,out var hit)&&hit is JsonValue)return hit.ToString();
  foreach(var (_,v) in o)if(FindKey(v,key,depth+1) is string s)return s;
  return null;
 }
 static bool Inside(string folder,string root){
  static string Slash(string p)=>Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)).Replace('\\','/')+"/";
  return Slash(folder).StartsWith(Slash(root),StringComparison.OrdinalIgnoreCase);
 }
 static bool SyncName(string name)=>new[]{"sync","synchron","lightless","snowcloak","sphene"}.Any(x=>name.Contains(x,StringComparison.OrdinalIgnoreCase))||name.StartsWith("Mare",StringComparison.Ordinal);
 // Null means no known risk. An unreadable setting is not reported as a problem.
 ExportRisk Risk(){
  if(Environment.TickCount64<riskNext)return risk14;
  riskNext=Environment.TickCount64+15000;risk14=null;
  try{
   if(!connected||path=="")return null;
   string sync=pi.InstalledPlugins.Where(x=>x.IsLoaded&&x.InternalName!="StarBridge"&&(SyncName(x.InternalName)||SyncName(x.Name))).Select(x=>x.Name).FirstOrDefault();
   if(sync==null)return null;
   var folder=FindKey(JsonNode.Parse(pi.GetIpcSubscriber<string>("Penumbra.GetConfiguration").InvokeFunc()),"ExportDirectory");
   if(folder==null)return null;
   // Penumbra falls back to the mod folder itself when nothing is set.
   if(folder==""||Path.IsPathFullyQualified(folder)&&Inside(folder,path))risk14=new(sync,folder);
  }catch(Exception e){log.Debug(e,"读取 Penumbra 导出目录");}
  return risk14;
 }
 const string RiskSteps="1. 在 Penumbra 插件设置里，把默认导出目录改成单独的空文件夹，不要放在模组文件夹里面\n2. 重启游戏，让同步器读到新设置\n3. 回来点「用原包重装」";
 void OpenPenumbraSettings(){
  int code=pi.GetIpcSubscriber<int,string,string,int>("Penumbra.OpenMainWindow.V5").InvokeFunc(0,"","");
  message=code==0?"已打开 Penumbra 设置，找「Default Mod Export Directory / 默认导出目录」":"Penumbra 没打开，返回码 "+code;
 }
 bool RiskNotice(){
  if(cfg.RiskSeen||Risk() is not {} r)return false;
  Gold("装模组前先改一个设置，不然文件可能被删");
  Wrap("你开着同步器「"+r.Sync+"」，而 Penumbra 的默认导出目录"+(r.Folder==""?"没有设置，等于就是模组文件夹。":"放在了模组文件夹里面。")+"同步器清理导出文件时，可能把刚装的模组一起删掉。");
  Wrap("在 Penumbra 插件设置里，把默认导出目录改成一个单独的空文件夹，然后重启游戏。");
  if(Primary("打开 Penumbra 设置"))OpenPenumbraSettings();
  Same();if(B("知道了，不再提醒")){cfg.RiskSeen=true;Save();}
  Div();return true;
 }
 // ---- look again after the install ----
 sealed record Recheck(string Root,string File,Finger Stamp,string[] Folders,bool Clean,long Due,bool Last);
 readonly List<Recheck> rechecks=new();
 bool FromDrop(string file){
  try{return cfg.Drop!=""&&file!=""&&SameDownload(Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(Path.GetFullPath(file))),Path.TrimEndingDirectorySeparator(Path.GetFullPath(cfg.Drop.Trim())));}catch{return false;}
 }
 void QueueRecheck(JsonObject r,Job j){
  var folders=Arr(r,"added").Concat(Arr(r,"reload")).Select(x=>x.ToString()).Where(x=>x!="").Distinct().ToArray();
  if(folders.Length==0)return;
  Finger stamp=null;try{if(File.Exists(j.File))stamp=StampOf(j.File);}catch{}
  bool clean=cfg.DeletePack&&!cfg.Archive&&Yes(r,"whole")&&stamp!=null&&FromDrop(j.File)&&!Link(j.File);
  rechecks.Add(new(j.Root,j.File,stamp,folders,clean,Environment.TickCount64+15000,false));
 }
 bool Survived(string folder)=>list.ContainsKey(folder)&&File.Exists(Path.Combine(path,folder,"meta.json"));
 void RecheckTick(){
  if(rechecks.Count==0||!connected||Busy)return;
  int at=rechecks.FindIndex(x=>Environment.TickCount64>=x.Due);if(at<0)return;
  var item=rechecks[at];rechecks.RemoveAt(at);
  if(item.Root!=path)return;
  Sync();
  // A mod the user removed again is not a failure. Only a folder without its files is.
  var lost=item.Folders.Where(f=>!File.Exists(Path.Combine(path,f,"meta.json"))&&Directory.Exists(Path.Combine(path,f))).ToArray();
  if(lost.Length>0){
   logRows=null;
   var risk=Risk();
   Alert(new Receipt{Kind="missing",File=item.File,Folder=lost[0],Name=list.GetValueOrDefault(lost[0],cfg.Receipts.FirstOrDefault(x=>x.Folder==lost[0])?.Name??lost[0]),
    Title=risk!=null?"模组文件可能被同步器删掉了":"装好后文件又不见了",Detail="点下面的按钮看怎么办",Context=risk!=null?"同步器 "+risk.Sync+" 正在运行":"可能是杀毒软件或别的插件删的"});
   Save();return;
  }
  if(item.Clean&&item.Folders.All(Survived)){
   if(Risk()!=null)message="安装包先留着。同步器可能会删模组文件，改好导出目录再清理比较稳";
   else try{
    if(cfg.DeletePack&&File.Exists(item.File)&&!Link(item.File)&&StampOf(item.File)==item.Stamp&&FromDrop(item.File)&&WaitIndex(item.File)<0){
     File.Delete(item.File);submitted.Remove(item.File);Notice("已装好，下载目录里的安装包已删除  "+Path.GetFileName(item.File),false);
    }
   }catch(Exception e){Notice("安装包没删掉  "+Path.GetFileName(item.File)+"  "+e.Message,false);}
  }
  if(!item.Last)rechecks.Add(item with{Clean=false,Last=true,Due=Environment.TickCount64+60000});
 }
 // ---- coats that are really bracelets ----
 bool CoatButton(string k){
  if(detail["coat"] is not JsonObject coat||Arr(coat,"parts").Count==0)return false;
  string parts=string.Join("、",Arr(coat,"parts").Select(x=>x.ToString()));
  bool on=Yes(coat,"on"),mine=Yes(coat,"mine");
  if(on&&!mine){Hint("这件会改"+parts+"，已经带了「一直显示」的设置。");return false;}
  if(B(on?"取消外套一直显示":"让外套一直显示")){Run("coat14",new JsonObject{{"on",!on}},new[]{k});return true;}
  if(ImGui.IsItemHovered())ImGui.SetTooltip(on?"去掉星匣加的设置，恢复原来的样子":"有的外套是用"+parts+"做的，穿上手套就会消失。\n点这里让它一直显示，只影响这个模组用的那件首饰，随时能取消。");
  return false;
 }
 void CoatHint(string k){
  if(focus!=k||detail["coat"] is not JsonObject coat||Arr(coat,"parts").Count==0||Yes(coat,"on"))return;
  Hint("少了外套或袖子？它可能是用"+string.Join("、",Arr(coat,"parts").Select(x=>x.ToString()))+"做的，被手套藏住了。");
  if(!Busy&&B("让外套一直显示"))Run("coat14",new JsonObject{{"on",true}},new[]{k});
 }
 // ---- the engine has no accessory catalogue of its own, so write one from the game's item table ----
 bool jewelsDone;
 void JewelTick(){
  if(jewelsDone||gameData==null)return;
  jewelsDone=true;Task.Run(()=>{try{WriteJewels();}catch(Exception e){log.Debug(e,"首饰目录没有写出");}});
 }
 internal static int MaterialOf(byte[] imc,int part,int variant){
  // Two shorts, one row of defaults, then one row per variant. Each cell has six bytes.
  if(imc==null||imc.Length<4)return -1;
  int count=BitConverter.ToUInt16(imc,0),parts=BitOperations.PopCount(BitConverter.ToUInt16(imc,2)),at=4+6*(parts*(variant<=count?variant:0)+part);
  return part<parts&&at<imc.Length?imc[at]:-1;
 }
 void WriteJewels(){
  var rows=new JsonArray();var files=new Dictionary<int,byte[]>();
  foreach(var item in gameData.GetExcelSheet<Lumina.Excel.Sheets.Item>()){
   int model=(int)(item.ModelMain&0xffff),variant=(int)(item.ModelMain>>16&0xffff);
   if(model==0||variant==0||item.EquipSlotCategory.ValueNullable is not {} c)continue;
   var fits=new List<(string slot,int part)>();
   if(c.Ears==1)fits.Add(("ear",0));if(c.Neck==1)fits.Add(("nek",1));if(c.Wrists==1)fits.Add(("wrs",2));
   if(c.FingerR==1)fits.Add(("rir",3));if(c.FingerL==1)fits.Add(("ril",4));
   if(fits.Count==0)continue;
   string name=item.Name.ExtractText().Trim(),id=model.ToString("0000");if(name=="")continue;
   if(!files.TryGetValue(model,out var imc))files[model]=imc=gameData.GetFile("chara/accessory/a"+id+"/a"+id+".imc")?.Data;
   foreach(var (slot,part) in fits){
    int material=MaterialOf(imc,part,variant);
    if(material>0)rows.Add(new JsonArray(name,slot,"a"+id,variant,material,item.RowId));
   }
  }
  if(rows.Count<100)return;
  string file=Path.Combine(data,"首饰目录.json"),text=rows.ToJsonString();
  if(File.Exists(file)&&File.ReadAllText(file)==text)return;
  File.WriteAllText(file+".tmp",text);File.Move(file+".tmp",file,true);
 }
 // ---- one row for everything with the same model and variant ----
 sealed record FoldRow(JsonNode Row,string Key,int Count,bool Child,bool Open);
 readonly HashSet<string> openLooks=new();
 static List<FoldRow> Folded(IEnumerable<JsonNode> rows,Func<JsonNode,string> look,Func<JsonNode,bool> worn,Func<JsonNode,bool> match,HashSet<string> open){
  var result=new List<FoldRow>();int single=0;
  foreach(var group in rows.GroupBy(r=>look(r) is {Length:>0} s?s:"#"+single++)){
   var all=group.ToList();
   var hits=match==null?all:all.Where(match).ToList();
   if(hits.Count==0)continue;
   var head=all.FirstOrDefault(worn)??all[0];
   // A search has to show the item it found, not only the first one of its look.
   bool wide=all.Count>1&&(open.Contains(group.Key)||match!=null&&hits.Any(h=>h!=head));
   result.Add(new(head,group.Key,all.Count,false,wide));
   if(wide)foreach(var row in match==null?all:hits)result.Add(new(row,group.Key,all.Count,true,false));
  }
  return result;
 }
 // Returns 1 for the action on the right, 2 when the group was opened or closed, 3 for the star.
 int FoldLine(string id,FoldRow row,string part,string name,string action,string tip,bool on,string icon,bool? star=null){
  float shift=row.Child?26*u:0;var pos=P()+Pt(shift,0);var size=Pt(W()-shift,(row.Child?38:44)*u);
  string more=!row.Child&&row.Count>1?"同模 "+row.Count+" 件":"";float mw=more==""?0:Measure(more)+34*u,tail=star.HasValue?StarWidth(star.Value?"已收藏":"收藏单件")+10*u:0;
  bool toggle=false;
  bool clicked=Hit("row/"+id,pos,size,out var hover);
  bool inMore=more!=""&&ImGui.IsMouseHoveringRect(pos+Pt(size.X-tail-Measure(action)-30*u-mw,0),pos+Pt(size.X-tail-Measure(action)-30*u,size.Y));
  bool inStar=star.HasValue&&hover&&ImGui.IsMouseHoveringRect(pos+Pt(size.X-tail-4*u,0),pos+size);
  if(clicked&&inMore){toggle=true;clicked=false;}
  Paint(pos,size,on||hover?active:row.Child?low:panel,8*u);
  if(icon!="")Icon(on?"CircleCheck":icon,pos+Pt(13*u,(size.Y-22*u)/2),22*u,on?good:muted);
  float top=(size.Y-F)/2,x=icon==""?14*u:46*u;
  if(part!=""){Label(pos+Pt(x,top),part,muted,F);x+=77*u;}
  float right=size.X-tail-Measure(action)-18*u;
  Label(pos+Pt(x,top),name,ink,F,false,right-x-mw-14*u);
  Label(pos+Pt(right,top),action,on?good:gold,F);
  if(more!=""){float at=right-12*u-mw;Label(pos+Pt(at+4*u,top),more,inMore?ink:muted,F);Chevron(pos+Pt(at+mw-14*u,size.Y/2),row.Open,inMore?ink:muted);}
  if(star.HasValue)StarPill(pos+Pt(size.X-tail,size.Y/2-14*u),Pt(tail-10*u,28*u),star.Value?"已收藏":"收藏单件",star.Value,inStar);
  if(hover)ImGui.SetTooltip(inStar?star.Value?"移出我的精选":"只收藏这一件，收进「我的精选」":inMore?"外观完全一样的装备，点开可以挑其中一件":tip);
  At(P()-Pt(shift,0));
  if(toggle){if(!openLooks.Remove(row.Key))openLooks.Add(row.Key);return 2;}
  return clicked?inStar?3:1:0;
 }
}
