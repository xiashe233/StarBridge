using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Newtonsoft.Json.Linq;

namespace StarBridge;
public sealed partial class Plugin {
 record DressSet(string Root,List<Item> Mods,Piece[] Gear,int Hair,string Race,string Cover);
 record DressChange(Guid Id,ulong Actor,Dictionary<string,ModState> Before,Dictionary<string,ModState> After,
  Dictionary<byte,Piece> Gear,Dictionary<byte,Piece> Applied,int Hair,int NewHair,HashSet<string> Last);
 readonly Dictionary<Guid,HashSet<string>> lastDress=new();
 DressChange dressUndo;
 bool quickOpen,withHair;
 int quickTab,quickPage,dressPage;
 long quickRefresh;
 string dressName="",quickQuery="",quickMessage="";
 string[] quickIds;
 (int,string) quickFilter;
 bool showOldLooks;
 ulong lastDressActor;
 string[] QuickIds(){
  if(quickIds!=null&&quickFilter==(quickTab,quickQuery))return quickIds;
  quickFilter=(quickTab,quickQuery);
  return quickIds=quickTab==0?cfg.Dresses.Keys.Reverse().Where(n=>n.Contains(quickQuery,StringComparison.OrdinalIgnoreCase)).ToArray():
     list.Keys.Where(k=>(quickTab!=2||cfg.Favorites.Contains(k))&&SearchMatch(k,quickQuery)).OrderByDescending(InstalledAt).ToArray();
 }
 static int ValueOf(JObject custom,string field){
  var value=custom?.GetValue(field,StringComparison.OrdinalIgnoreCase);
  if(value is JObject entry)value=entry["Value"];
  return int.TryParse(value?.ToString(),out var result)?result:-1;
 }
 string ActorModel(){
  var custom=CurrentState()["Customize"] as JObject;
  int race=ValueOf(custom,"Race"),gender=ValueOf(custom,"Gender"),clan=ValueOf(custom,"Clan");
  if(race<1||race>8||gender is not (0 or 1)||clan<1)return "";
  int number=race switch{1=>clan==2?3:1,2=>5,3=>11,4=>7,5=>9,6=>13,7=>15,_=>17};
  return (number+gender).ToString("00")+"01";
 }
 int HairNumber()=>ValueOf(CurrentState()["Customize"] as JObject,"Hairstyle");
 void ChangeHair(int target){
  var state=CurrentState();
  if(target<1||target>255||state["Customize"] is not JObject c||c.GetValue("Hairstyle",StringComparison.OrdinalIgnoreCase) is not JObject hair||hair["Value"]==null)
   throw new Exception("Glamourer 无法读取发型，建议取消记录发型");
  // Start with live values. Turn off every other optional field and omit equipment via ApplyFlag.
  foreach(var v in c.Properties())if(v.Value is JObject field&&field["Apply"]!=null)field["Apply"]=false;
  hair["Value"]=target;hair["Apply"]=true;
  int rc=pi.GetIpcSubscriber<object,int,uint,ulong,int>("Glamourer.ApplyState").InvokeFunc(state,0,0,5);
  if(rc!=0||HairNumber()!=target)throw new Exception("发型未应用，请确认发型可用并检查 Glamourer");
 }
 static bool SameOptions(Dictionary<string,List<string>> a,Dictionary<string,List<string>> b)
  =>a.Count==b.Count&&a.All(p=>b.TryGetValue(p.Key,out var other)&&p.Value.ToHashSet().SetEquals(other));
 static bool SameMod(ModState a,ModState b)=>a.On==b.On&&a.Priority==b.Priority&&a.Inherited==b.Inherited&&SameOptions(a.Options,b.Options);
 void Options12(Guid id,string k,Dictionary<string,List<string>> opts){
  foreach(var (name,values) in opts){
   int code=pi.GetIpcSubscriber<Guid,string,string,string,IReadOnlyList<string>,int>("Penumbra.TrySetModSettings.V5").InvokeFunc(id,k,"",name,values);
   if(code is not (0 or 1))throw new Exception("模组选项已变化，请重新保存搭配 · "+name);
  }
 }
 void StoreDress(string name,string[] keys,bool hair,Guid id,ulong actor){
  CheckActor(id,actor);Sync();
  if(string.IsNullOrWhiteSpace(name)||keys.Length>250||keys.Any(k=>!list.ContainsKey(k)))throw new Exception("请填写名称并核对勾选，最多 250 个模组");
  var gear=ReadEquipment().Values.ToArray();
  string model=ActorModel();int style=hair?HairNumber():-1;
  if(hair&&(model==""||style<1))throw new Exception("当前无法读取发型或种族，请关闭发型记录后再保存");
  var mods=keys.Select(k=>new Item(k,Effective(id,k).Options)).ToList();
  cfg.Dresses[name]=new(path,mods,gear,style,model,cfg.Dresses.GetValueOrDefault(name)?.Cover??"");
  Remember13(name,cfg.Dresses[name]);match13=null;Save();dressName="";Notice("已保存 "+name+" · "+gear.Length+" 个外观部位 · "+mods.Count+" 个模组");
 }
 void NeedIdleDress(){
  if(Busy||shot!=null||fitting!=null||room!=null)throw new Exception("请先结束试穿、拍摄或当前任务");
 }
 void Dress(string name)=>ApplySet(name,cfg.Dresses[name]);
 void ApplySet(string name,DressSet d){
  pendingRule=null;
  NeedIdleDress();var c=ActorCollection();Sync();
  var id=c.id;var actor=player.ContentId;
  if(lastDressActor!=actor){lastDress.Clear();dressUndo=null;lastDressActor=actor;}
  if(!string.Equals(d.Root,path,StringComparison.OrdinalIgnoreCase))throw new Exception("该搭配属于其他模组目录");
  var currentGear=ReadEquipment();
  if(d.Gear.Any(v=>!currentGear.ContainsKey(v.Slot)))throw new Exception("无法读取全部对应部位，请等待角色加载");
  var beforeHair=d.Hair>0?HairNumber():-1;
  if(d.Hair>0&&(beforeHair<=0||ActorModel()!=d.Race))throw new Exception("发型所属种族或性别不同，请另存不含发型的搭配");
  var active=d.Mods.Select(m=>m.folder).ToHashSet();
  var last=lastDress.GetValueOrDefault(id)??new HashSet<string>();
  var keys=active.Union(last.Where(list.ContainsKey)).ToList();
  var missing=active.Where(k=>!list.ContainsKey(k)).ToArray();
  if(missing.Length>0)throw new Exception("搭配缺少 "+missing.Length+" 件，未切换 · "+missing[0]);
  var before=keys.ToDictionary(k=>k,k=>Effective(id,k));
  var changed=new Dictionary<string,ModState>();
  var applied=new Dictionary<byte,Piece>();
  var undoState=new DressChange(id,actor,before,changed,currentGear,applied,beforeHair,d.Hair,last);
  try{
   CheckActor(id,actor);
   foreach(var k in keys){
    var prior=before[k];var wish=d.Mods.FirstOrDefault(x=>x.folder==k);
    if(wish==null&&!prior.On||wish!=null&&prior.On&&SameOptions(prior.Options,wish.settings))continue;
    try{
     SetActive(id,k,wish!=null);
     if(wish!=null)Options12(id,k,wish.settings);
    }finally{changed[k]=Effective(id,k);}
    if(changed[k].On!=(wish!=null)||wish!=null&&wish.settings.Any(o=>!changed[k].Options.TryGetValue(o.Key,out var set)||!set.ToHashSet().SetEquals(o.Value)))throw new Exception("选项写入未确认 · "+k);
   }
   foreach(var piece in d.Gear){
    if(currentGear[piece.Slot]==piece)continue;
    Wear(piece);applied[piece.Slot]=piece;
   }
   if(beforeHair!=d.Hair)ChangeHair(d.Hair);
   dressUndo=undoState;lastDress[id]=active;
   Remember13(name,d);
   if(cfg.Dresses.TryGetValue(name,out var saved)&&saved==d)cfg.LastSet[actor+"|"+id]=name;
   Redraw(false,true);Notice("已换装 · "+name+"  /  "+c.name);
  }catch(Exception e){
   var errors=RollbackDress(undoState);
   if(errors>0)dressUndo=undoState;
   throw new Exception(e.Message+(errors==0?" · 已回退本次操作":" · 部分回退失败，请检查角色及合集"));
  }
 }
 int RollbackDress(DressChange record){
  CheckActor(record.Id,record.Actor);var now=ReadEquipment();int errors=0;
  if(record.NewHair>0&&record.Hair!=record.NewHair)try{if(HairNumber()==record.NewHair)ChangeHair(record.Hair);}catch{errors++;}
  foreach(var (slot,p) in record.Applied)try{
   if(!now.TryGetValue(slot,out var cur)){errors++;continue;}
   if(cur==p)Wear(record.Gear[slot]);
  }catch{errors++;}
  foreach(var (k,after) in record.After.Reverse()){
   try{
    var old=record.Before[k];
    if(!SameMod(Effective(record.Id,k),after))continue;
    if(old.Inherited)Inherit(record.Id,k);
    else{SetActive(record.Id,k,old.On);Options12(record.Id,k,old.Options);}
   }catch{errors++;}
  }
  lastDress[record.Id]=record.Last;
  Redraw(false,true);return errors;
 }
 void UndoDress(){
  NeedIdleDress();if(dressUndo==null)return;
  if(RollbackDress(dressUndo)>0)throw new Exception("部分还原未完成，请检查角色与合集后重试");
  dressUndo=null;Notice("已撤销换装，手动改过的部位和选项已保留");
 }
 void BeginLookPhoto(string name){
  if(readback==null||textures==null||Busy)throw new Exception("截图暂不可用");
  EnsureConnection();EndPhoto();shot=NewShot();shot.Look=name;shot.Key="";shot.Title=name;
 }
 string DressPic(DressSet d)=>File.Exists(d.Cover)?d.Cover:d.Mods.Select(m=>Str(cards.GetValueOrDefault(m.folder),"pic")).FirstOrDefault(s=>s!="")??"";
 void DressPage(){
  MatchPanel();if(probe13!=null)return;
  if(room!=null&&B("返回试衣间"))Navigate("试衣间");
  Gold("一键换装    ·    记录角色当前外观与勾选的模组");
  Hint("在衣柜勾选要一起启用的模组，可只保存装备与双染。调整角色实际合集，共用合集的角色也会受影响。切换时会关闭本次登录上一套独有的模组。");
  Hint(selection.Count==0?"未勾选模组，将只记录角色外观。":"已选   "+string.Join(" / ",selection.Take(5).Select(k=>Brief(list.GetValueOrDefault(k,k),15)))+(selection.Count>5?" 等":""));
  if(B("从衣柜选模组  ("+selection.Count+")")){Navigate("我的衣柜");batch=true;}
  if(selection.Count>0){Same();if(B("清空已选"))selection.Clear();}
  Same();if(B("快捷衣柜"))OpenQuick();
  if(dressUndo!=null){Same();if(B("撤销换装"))UndoDress();}
  ImGui.SetNextItemWidth(Math.Max(W()-330*u,180*u));ImGui.InputTextWithHint("##dress12","搭配名称，例如 周末散步",ref dressName,60);
  Same();Check("含发型",ref withHair);Same();
  if(Primary("保存当前穿搭")){
   if(comparing)throw new Exception("请先回到试穿效果再保存");
   var who=ActorCollection();var actor=player.ContentId;var name=dressName.Trim();var keys=selection.ToArray();bool hair=withHair;
   if(name=="")throw new Exception("请先为搭配起名");
   Ask("从角色合集「"+who.name+"」保存 "+keys.Length+" 个勾选模组及角色装备、染色"+(hair?"、发型":"")+" 到「"+name+"」？同名记录会替换。",()=>StoreDress(name,keys,hair,who.id,actor));
  }
  if(cfg.Dresses.Count==0){Hint("输入搭配名称，保存后可单独拍摄穿搭封面。");return;}
  if(cfg.Dresses.Count>5)Pager("dress12",ref dressPage,cfg.Dresses.Count,5);else dressPage=0;
  foreach(var (name,set) in cfg.Dresses.Reverse().Skip(5*dressPage).Take(5)){
   ImGui.PushID(name);
   try{
    Div();var pos=P();float width=W();
    var size=Pt(112*u,73*u);bool click=Hit("cover",pos,size,out bool over);
    ImageBox(DressPic(set),pos,size,9*u);
    if(over)ImGui.SetTooltip("点击换装");
    At(pos+Pt(126*u,0));Gold(Brief(name,19)+"  ·  "+set.Mods.Count+" 个模组"+(set.Hair>0?"  ·  发型":""));
    At(pos+Pt(126*u,33*u));
    if(Primary("一键换装")||click)Dress(name);
    Same();if(B("拍封面"))BeginLookPhoto(name);
    Same();if(B("删除"))Ask("删除搭配 "+name+"？原模组保留。",()=>{cfg.Dresses.Remove(name);Save();},"删除");
    At(pos+Pt(0,83*u));
   }finally{ImGui.PopID();}
  }
 }
 void OpenQuick(){
  quickIds=null;quickOpen=!quickOpen;quickPage=0;quickRefresh=0;quickMessage="";
  if(quickOpen){quickTab=cfg.Dresses.Count==0?1:0;quickQuery="";}
 }
 void QuickSettings(){
  Gold("快捷衣柜");Hint("不用打开主面板就能试穿、换装和重绘的小窗。");
  if(Primary(quickOpen?"收起快捷衣柜":"打开快捷衣柜"))OpenQuick();
  Same();if(B("管理搭配"))Navigate("搭配方案");
  Hint("聊天栏输入 /star quick 即可独立打开或关闭，也可把指令放进游戏宏。");
  if(Switch("启用 Ctrl + Shift + Q 快捷键",ref cfg.QuickKey))Save();
  Hint("在「搭配方案」保存角色装备和模组选项，点搭配封面即可换装。试穿时请先恢复或保留，之后再切换整套。");
 }
 void QuickWindow(){
  var view=ImGui.GetMainViewport().WorkSize;
  ImGui.SetNextWindowSize(Pt(Math.Min(view.X*.94f,475*u),Math.Min(view.Y*.9f,593*u)),ImGuiCond.FirstUseEver);
  ImGui.SetNextWindowSizeConstraints(Pt(360*u,340*u),Pt(950*u,1250*u));
  ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,Pt(16*u,14*u));
  bool visible=ImGui.Begin("星匣   ·   快捷衣柜###starQuick12",ref quickOpen,ImGuiWindowFlags.NoCollapse);
  try{
   if(!visible)return;
   if(!connected){Wrap("请先连接 Penumbra");return;}
   if(Environment.TickCount64>=quickRefresh){quickRefresh=Environment.TickCount64+5000;Sync();try{quickMessage="角色合集   ·   "+ActorCollection().name;}catch{quickMessage="请登录角色后换装";}}
   Hint(quickMessage);
   for(int i=0;i<3;i++){
    if(i>0)Same();
    if(Tab(new[]{"搭配","衣柜","收藏"}[i],quickTab==i)){quickTab=i;quickPage=0;}
   }
   Same();if(Mini("重绘"))Redraw(false);
   if(FindBox("quick12",ref quickQuery,"搜索名称或标签",W()))quickPage=0;
   ImGui.BeginDisabled(Busy||confirm!=null);
   try{
    if(quickTab==0){
     if(B("新建搭配")){Show();Navigate("搭配方案");}
     if(dressUndo!=null){Same();if(B("撤销换装"))UndoDress();}
    }else Hint("点击封面试穿，右侧可收藏或查看详情。");
    var ids=QuickIds();
    if(ids.Length==0){Hint("暂无匹配结果");return;}
    Pager("quick",ref quickPage,ids.Length,4);
    foreach(var k in ids.Skip(4*quickPage).Take(4)){
     bool look=quickTab==0;var set=look?cfg.Dresses[k]:null;
     var name=look?k:list[k];var pos=P();var width=W();
     ImGui.PushID(k);
     try{
      var size=Pt((width<378*u?79:107)*u,69*u);bool click=Hit("image",pos,size,out var hover);
      ImageBox(look?DressPic(set):Str(cards.GetValueOrDefault(k),"pic"),pos,size,8*u);
      Label(pos+Pt(size.X+10*u,0),name,ink,F,false,width-size.X-12*u);
      At(pos+Pt(size.X+10*u,29*u));
      if(look){
       if(Primary("换装")||click)Dress(k);
       Same();Hint(set.Mods.Count+" 个模组");
      }else{
       if(B("试穿")||click){if(fitting!=null)FinishFit(false);if(fitting==null)RequestFit(k);}
       Same();if(B(cfg.Favorites.Contains(k)?"取消收藏":"收藏"))FlipFav(k);
       Same();if(B("详情")){Show();Inspect(k);}
      }
      At(pos+Pt(0,78*u));
     }finally{ImGui.PopID();}
    }
   }finally{ImGui.EndDisabled();}
   if(Busy)Hint(progress);else Hint(Brief(message,46));
  }catch(Exception e){quickMessage=message=e.Message;Wrap(message);}
  finally{ImGui.End();ImGui.PopStyleVar();}
 }
}

