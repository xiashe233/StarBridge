using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Newtonsoft.Json.Linq;

namespace StarBridge;
public sealed partial class Plugin {
 // Mods, Hair and Race are only read from outfits saved by 1.3. They no longer take part in anything.
 record DressSet(string Root,List<Item> Mods,Piece[] Gear,int Hair,string Race,string Cover,string Tags="",bool Dye=true);
 record DressChange(ulong Actor,string Name,List<(Piece from,Piece to)> Moved);
 DressChange dressUndo;
 bool quickOpen;
 int quickTab,quickPage,dressPage;
 long quickRefresh;
 string quickQuery="",dressQuery="",dressTag="",editDress="",editName="",editTags="";
 string[] quickIds;
 (int,string) quickFilter;
 bool showOldLooks;
 string[] QuickIds(){
  if(quickIds!=null&&quickFilter==(quickTab,quickQuery))return quickIds;
  quickFilter=(quickTab,quickQuery);
  return quickIds=quickTab==0?cfg.Dresses.Reverse().Where(x=>DressMatch(x.Key,x.Value,quickQuery)).Select(x=>x.Key).ToArray():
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
 static bool SameOptions(Dictionary<string,List<string>> a,Dictionary<string,List<string>> b)
  =>a.Count==b.Count&&a.All(p=>b.TryGetValue(p.Key,out var other)&&p.Value.ToHashSet().SetEquals(other));
 static bool SameMod(ModState a,ModState b)=>a.On==b.On&&a.Priority==b.Priority&&a.Inherited==b.Inherited&&SameOptions(a.Options,b.Options);
 void Options12(Guid id,string k,Dictionary<string,List<string>> opts){
  foreach(var (name,values) in opts){
   int code=pi.GetIpcSubscriber<Guid,string,string,string,IReadOnlyList<string>,int>("Penumbra.TrySetModSettings.V5").InvokeFunc(id,k,"",name,values);
   if(code is not (0 or 1))throw new Exception("模组选项已变化，请重新保存搭配 · "+name);
  }
 }
 static bool DressMatch(string name,DressSet set,string q)=>q==""||name.Contains(q,StringComparison.OrdinalIgnoreCase)||(set.Tags??"").Contains(q,StringComparison.OrdinalIgnoreCase);
 // Slots null means every slot. Reads what the character is shown wearing at this moment.
 void StoreDress(string name,HashSet<byte> slots,bool dye,string tags){
  SameActor();
  var gear=ReadEquipment().Values.Where(p=>slots==null||slots.Contains(p.Slot)).Select(p=>dye?p:p with{First=0,Second=0}).ToArray();
  if(gear.Length==0)throw new Exception("没读到要保存的部位");
  var old=cfg.Dresses.GetValueOrDefault(name);
  // Until a photo is taken, show the picture of something that was tried on.
  string pic=old!=null?DressPic(old):fit==null||comparing?"":fit.Owners.OrderBy(x=>x.Key).Where(x=>slots==null||slots.Contains(x.Key)).Select(x=>Str(cards.GetValueOrDefault(x.Value),"pic")).FirstOrDefault(x=>x!="")??"";
  tags=string.Join("，",ParseTags(tags));
  cfg.Dresses[name]=new(path,new(),gear,-1,"",pic,tags==""?old?.Tags??"":tags,dye);
  Remember13(name,cfg.Dresses[name]);Save();Notice("已保存 "+name+" · "+gear.Length+" 个部位"+(dye?"":" · 不含染色"));
 }
 void NeedIdleDress(){
  if(Busy||shot!=null)throw new Exception("请等当前任务或拍摄结束");
 }
 void Dress(string name)=>ApplySet(name,cfg.Dresses[name]);
 // Wears the saved slots and nothing else. No confirmation, and no need to end a trial first.
 void ApplySet(string name,DressSet d){
  pendingRule=null;SameActor();
  var now=ReadEquipment();
  var moved=WearAll((d.Gear??Array.Empty<Piece>()).Where(p=>partNames.ContainsKey(p.Slot)).Select(p=>d.Dye||!now.TryGetValue(p.Slot,out var cur)?p:p with{First=cur.First,Second=cur.Second}).ToArray(),now);
  // The old trial record would put back gear from before this outfit, so it goes.
  DropFit();
  if(moved.Count>0)dressUndo=new(player.ContentId,name,moved);
  if(cfg.Dresses.TryGetValue(name,out var saved)&&saved==d)cfg.LastSet[player.ContentId.ToString()]=name;
  if(moved.Count==0){Save();message="已经穿着 "+name;return;}
  Remember13(name,d);Notice("已换装 · "+name,false);
 }
 void UndoDress(){
  SameActor();var last=dressUndo;if(last==null)return;
  if(last.Actor!=player.ContentId){dressUndo=null;throw new Exception("角色已切换，不能撤销");}
  // Things tried on top of the outfit come off first.
  if(fit!=null)RestoreFit();
  var now=ReadEquipment();
  WearAll(last.Moved.Where(m=>now.TryGetValue(m.to.Slot,out var cur)&&cur==m.to).Select(m=>m.from),now);
  dressUndo=null;Notice("已撤销换装，手动换过的部位没有动",false);
 }
 void BeginLookPhoto(string name){
  if(readback==null||textures==null||Busy)throw new Exception("截图暂不可用");
  EnsureConnection();EndPhoto();shot=NewShot();shot.Look=name;shot.Key="";shot.Title=name;
 }
 string DressPic(DressSet d)=>File.Exists(d.Cover)?d.Cover:(d.Mods??new()).Select(m=>Str(cards.GetValueOrDefault(m.folder),"pic")).FirstOrDefault(s=>s!="")??"";
 void RenameDress(string old,string name,string tags){
  if(name=="")throw new Exception("名称不能为空");
  if(name!=old&&cfg.Dresses.ContainsKey(name))throw new Exception("已经有叫「"+name+"」的搭配");
  // Rebuild so the outfit keeps its place in the list.
  cfg.Dresses=cfg.Dresses.ToDictionary(x=>x.Key==old?name:x.Key,x=>x.Key==old?x.Value with{Tags=string.Join("，",ParseTags(tags))}:x.Value);
  for(int i=0;i<cfg.AutoRules.Count;i++)if(cfg.AutoRules[i].Name==old&&cfg.AutoRules[i].Kind!="登录恢复上套")cfg.AutoRules[i]=cfg.AutoRules[i] with{Name=name};
  foreach(var key in cfg.LastSet.Where(x=>x.Value==old).Select(x=>x.Key).ToArray())cfg.LastSet[key]=name;
  editDress="";Save();
 }
 void DressPage(){
  if(Primary("保存当前搭配"))OpenSave();
  Same();if(B("快捷衣柜"))OpenQuick();
  if(dressUndo!=null){Same();if(B("撤销换装"))UndoDress();}
  Hint("点封面就换上，只换保存过的部位。模组开关、发型和捏脸都不会动。");
  if(cfg.Dresses.Count==0){Hint("还没有搭配。穿好衣服，点「保存当前搭配」。");return;}
  if(cfg.Dresses.Count>5&&FindBox("dressFind",ref dressQuery,"搜索名称或标签",W()))dressPage=0;
  var labels=cfg.Dresses.Values.SelectMany(x=>ParseTags(x.Tags??"")).Distinct().Take(12).ToArray();
  if(!labels.Contains(dressTag))dressTag="";
  for(int i=0;i<labels.Length;i++){
   if(i==0){if(Tab("全部##dressTag",dressTag=="")){dressTag="";dressPage=0;}}
   Same();if(ImGui.GetContentRegionAvail().X<Measure(labels[i])+40*u)ImGui.NewLine();
   if(Tab(labels[i]+"##dressTag",dressTag==labels[i])){dressTag=labels[i];dressPage=0;}
  }
  var shown=cfg.Dresses.Reverse().Where(x=>DressMatch(x.Key,x.Value,cfg.Dresses.Count>5?dressQuery:"")&&(dressTag==""||ParseTags(x.Value.Tags??"").Contains(dressTag))).ToArray();
  if(shown.Length==0){Hint("没有找到。");return;}
  if(shown.Length>5)Pager("dress12",ref dressPage,shown.Length,5);else dressPage=0;
  foreach(var (name,set) in shown.Skip(5*dressPage).Take(5)){
   ImGui.PushID(name);
   try{
    Div();var pos=P();
    var size=Pt(112*u,73*u);bool click=Hit("cover",pos,size,out bool over);
    ImageBox(DressPic(set),pos,size,9*u);
    if(over)ImGui.SetTooltip("点击换装");
    string what=set.Gear?.Length>=partNames.Count?"整套":string.Join(" ",(set.Gear??Array.Empty<Piece>()).Select(p=>partNames.GetValueOrDefault(p.Slot,"")));
    At(pos+Pt(126*u,0));Gold(Brief(name,19)+"  ·  "+Brief(what,30)+(set.Dye?"":"  ·  不含染色")+(string.IsNullOrEmpty(set.Tags)?"":"  ·  "+Brief(set.Tags,20)));
    At(pos+Pt(126*u,33*u));
    if(Primary("换上")||click){Dress(name);return;}
    Same();if(B("拍封面"))BeginLookPhoto(name);
    Same();if(B("改名和标签")){editDress=editDress==name?"":name;editName=name;editTags=set.Tags??"";}
    Same();if(B("删除"))Ask("删除搭配 "+name+"？模组不受影响。",()=>{cfg.Dresses.Remove(name);Save();},"删除");
    At(pos+Pt(0,83*u));
    if(editDress==name){
     ImGui.SetNextItemWidth(190*u);ImGui.InputTextWithHint("##editName","名称",ref editName,60);
     Same();ImGui.SetNextItemWidth(Math.Max(120*u,W()-90*u));ImGui.InputTextWithHint("##editTags","标签，用逗号隔开",ref editTags,120);
     Same();if(B("保存")){RenameDress(name,editName.Trim(),editTags);return;}
    }
   }finally{ImGui.PopID();}
  }
 }
 void OpenQuick(){
  quickIds=null;quickOpen=!quickOpen;quickPage=0;quickRefresh=0;
  if(quickOpen){quickTab=cfg.Dresses.Count==0?1:0;quickQuery="";}
 }
 void QuickSettings(){
  Gold("快捷衣柜");Hint("不用打开主面板就能试穿、换装和重绘的小窗。");
  if(Primary(quickOpen?"收起快捷衣柜":"打开快捷衣柜"))OpenQuick();
  Same();if(B("管理搭配"))Navigate("搭配方案");
  Hint("聊天栏输入 /star quick 即可独立打开或关闭，也可把指令放进游戏宏。");
  if(Switch("启用 Ctrl + Shift + Q 快捷键",ref cfg.QuickKey))Save();
  Hint("点搭配封面整套换上，点衣服封面只穿那一件。可以接着试，不用先退出。");
 }
 void QuickWindow(){
  var view=ImGui.GetMainViewport().WorkSize;
  ImGui.SetNextWindowSize(Pt(Math.Min(view.X*.94f,475*u),Math.Min(view.Y*.9f,593*u)),ImGuiCond.FirstUseEver);
  ImGui.SetNextWindowSizeConstraints(Pt(360*u,340*u),Pt(950*u,1250*u));
  ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,Pt(16*u,14*u));
  bool visible=ImGui.Begin("星匣   ·   快捷衣柜###starQuick12",ref quickOpen,ImGuiWindowFlags.NoCollapse|Under);
  try{
   if(!visible)return;
   if(connected&&Environment.TickCount64>=quickRefresh){quickRefresh=Environment.TickCount64+5000;Sync();}
   foreach(var (name,i) in new[]{("搭配",0),("精选",3),("衣柜",1),("收藏",2)}){
    if(i>0)Same();
    if(Tab(name,quickTab==i)){quickTab=i;quickPage=0;}
   }
   Same();if(Mini("重绘"))Redraw(false);
   if(FindBox("quick12",ref quickQuery,"搜索名称或标签",W()))quickPage=0;
   ImGui.BeginDisabled(confirm!=null);
   try{
    if(quickTab==0){
     if(Primary("保存当前搭配"))OpenSave();
     if(dressUndo!=null){Same();if(B("撤销换装"))UndoDress();}
    }else{
     if(!connected){Hint("请先启用 Penumbra，才能读取模组");return;}
     if(B("保存当前搭配"))OpenSave();
     if(fit!=null&&fit.Steps.Count>0){Same();if(B("撤销上一步"))UndoFit();}
     if(quickTab==3){QuickPicks();return;}
     if(OffHint())return;
    }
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
       Same();Hint((set.Gear?.Length??0)+" 个部位"+(string.IsNullOrEmpty(set.Tags)?"":"  ·  "+Brief(set.Tags,12)));
      }else{
       if(B("试穿")||click)RequestFit(k);
       Same();if(B(cfg.Favorites.Contains(k)?"取消收藏":"收藏"))FlipFav(k);
       Same();if(B("详情")){Show();Inspect(k);}
      }
      At(pos+Pt(0,78*u));
     }finally{ImGui.PopID();}
    }
   }finally{ImGui.EndDisabled();}
   if(Busy)Hint(progress);else Hint(Brief(message,46));
  }catch(Exception e){Fail(e.Message);Wrap(e.Message);}
  finally{ImGui.End();ImGui.PopStyleVar();}
 }
}

