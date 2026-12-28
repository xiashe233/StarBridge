using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Dalamud.Plugin.Services;
using Dalamud.Bindings.ImGui;
using Newtonsoft.Json.Linq;

namespace StarBridge;
public sealed partial class Plugin {
 IPlayerState player;
 const int TrialKey=-17701241;
 static readonly Dictionary<byte,string> slotNames=new(){{3,"Head"},{4,"Body"},{5,"Hands"},{7,"Legs"},{8,"Feet"},{9,"Ears"},{10,"Neck"},{11,"Wrists"},{12,"RFinger"},{13,"LFinger"}};
 record Piece(byte Slot,ulong Id,byte First,byte Second);
 sealed class Fitting {
  public string Mod;
  public Guid Collection;
  public ulong Character;
  public bool Temporary;
  public Dictionary<byte,(Piece before,Piece after)> Changes=new();
 }
 Fitting fitting;
 static readonly Dictionary<byte,string> partNames=new(){{3,"头部"},{4,"上装"},{5,"手套"},{7,"下装"},{8,"鞋子"},{9,"耳饰"},{10,"项链"},{11,"手镯"},{12,"右戒指"},{13,"左戒指"}};
 bool fromPenumbra;
 int wearPage;
 string wearSearch="";
 // Penumbra returns boxed GameData structs from its own plugin load context.
 static object Member(object item,string name){
  var type=item?.GetType();
  return type?.GetProperty(name)?.GetValue(item)??type?.GetField(name)?.GetValue(item);
 }
 void LoadWearList(string k){
  wearSearch="";wearPage=0;fromPenumbra=false;
  try{
   var changed=pi.GetIpcSubscriber<string,string,Dictionary<string,object>>("Penumbra.GetChangedItems.V5").InvokeFunc(k,"");
   if(changed==null)return;
   var items=new JsonArray();
   var seen=new HashSet<uint>();
   foreach(var (label,value) in changed){
    if(value?.GetType().FullName!="Penumbra.GameData.Structs.EquipItem")continue;
    var type=Member(value,"Type")?.ToString();
    byte slot=type=="Finger"?(byte)12:slotNames.FirstOrDefault(x=>x.Value==type).Key;
    if(slot==0||Member(Member(value,"ItemId"),"Id") is not uint id||id==0||!seen.Add(id))continue;
    string name=Member(value,"Name") as string;
    items.Add(new JsonObject{{"slot",(int)slot},{"part",partNames[slot]},{"name",string.IsNullOrWhiteSpace(name)?label:name},{"id",id},{"look",LookOf(value)}});
   }
   if(items.Count==0)return;
   detail["wear"]=items;
   fromPenumbra=true;
  }catch(Exception e){log.Debug(e,"无法读取 Penumbra 改动装备，使用本地目录");}
 }
 static string LookOf(object item){
  var model=Member(Member(item,"PrimaryId"),"Id");var kind=Member(Member(item,"Variant"),"Id");
  return model==null||kind==null?"":model+"/"+kind;
 }
 HashSet<string> worn=new();
 bool outfitRead;
 long nextRedraw,nextFitCheck,nextGlamProbe;
 string glamourStatus="";
 string queuedFit="";
 void RequestFit(string k){
  if(room!=null){Show();Navigate("试衣间");RoomInspect(k);return;}
  if(Busy||fitting!=null)return;
  queuedFit=k;
  try{Inspect(k);}catch{queuedFit="";throw;}
 }
 void AdjacentFit(int offset){
  if(fitting==null||Busy)return;
  var candidates=list.Keys.Where(k=>Arr(cards.GetValueOrDefault(k),"models").Count>0).OrderByDescending(InstalledAt).ToList();
  int currentIndex=candidates.IndexOf(fitting.Mod);
  if(currentIndex<0||candidates.Count<2){message="没有其他可试穿的服装";return;}
  var k=candidates[(currentIndex+candidates.Count+offset)%candidates.Count];
  FinishFit(false);
  if(fitting==null){Show();RequestFit(k);}
 }
 void AutoFit(string k){
  if(queuedFit!=k)return;
  queuedFit="";
  if(section!="模组详情")return;
  var choices=Arr(detail,"wear").GroupBy(row=>Str(row,"slot")).Select(g=>g.First()).ToArray();
  if(choices.Length==0){fitNote="找不到可穿戴的装备，请在 Penumbra 核对替换目标";return;}
  StartFit(k,choices.Select(WearTarget).ToArray());
 }
 string fitNote="";
 void Redraw(bool all,bool automatic=false){
  try{
   if(Environment.TickCount64<nextRedraw&&!automatic)return;
   if(all)pi.GetIpcSubscriber<int,object>("Penumbra.RedrawAll.V5").InvokeAction(0);
   else pi.GetIpcSubscriber<int,int,object>("Penumbra.RedrawObject.V5").InvokeAction(0,0);
   nextRedraw=Environment.TickCount64+1500;
   if(!automatic)message=all?"已请求重绘附近角色":"已请求重绘自己";
  }catch{message="重绘失败，请确认 Penumbra 已启用";}
 }
 JObject CurrentState(){
  if(player==null||player.ContentId==0)throw new Exception("请先登录角色");
  (int code,JObject state) result;
  try{result=pi.GetIpcSubscriber<int,uint,(int,JObject)>("Glamourer.GetState").InvokeFunc(0,0);}
  catch{throw new Exception("请在卫月安装并启用 Glamourer，再重试");}
  if(result.code!=0||result.state?["Equipment"] is not JObject gear)throw new Exception("Glamourer 无法读取当前人形角色，请退出变身或过场后重试");
  return result.state;
 }
 Dictionary<byte,Piece> ReadEquipment(){
  var gear=(JObject)CurrentState()["Equipment"];
  var outfit=new Dictionary<byte,Piece>();
  foreach(var (slot,name) in slotNames){
   if(gear[name] is not JObject item||item["ItemId"]==null)continue;
   outfit[slot]=new Piece(slot,(ulong)item["ItemId"],(byte?)item["Stain"]??0,(byte?)item["Stain2"]??0);
  }
  if(outfit.Count==0)throw new Exception("无法读取装备栏，请检查 Glamourer 版本");
  return outfit;
 }
 void Wear(Piece piece){
  // Dalamud serializes byte[] as a Base64 string when converting to IReadOnlyList<byte>.
  var dyes=new List<byte>{piece.First,piece.Second};
  int code=pi.GetIpcSubscriber<int,byte,ulong,IReadOnlyList<byte>,uint,ulong,int>("Glamourer.SetItem.V3")
   .InvokeFunc(0,piece.Slot,piece.Id,dyes,0,1);
  if(code!=0&&code!=1)throw new Exception("Glamourer 无法穿戴该装备，请核对角色和锁定状态，返回码 "+code);
 }
 Guid CharacterCollection(){
  var result=pi.GetIpcSubscriber<int,(bool,bool,(Guid,string))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(0);
  if(!result.Item1||result.Item3.Item1==Guid.Empty)throw new Exception("无法读取角色当前合集，请先检查 Penumbra");
  return result.Item3.Item1;
 }
 void ActivateForTrial(Fitting trial){
  var id=trial.Collection;var k=trial.Mod;
  var state=pi.GetIpcSubscriber<Guid,string,string,bool,(int,(bool,int,Dictionary<string,List<string>>,bool)?)>("Penumbra.GetCurrentModSettings.V5").InvokeFunc(id,k,"",false);
  if(state.Item1>1)throw new Exception("无法读取角色的模组状态");
  if(state.Item2?.Item1==true)return;
  if(!cfg.AllowTemporary)throw new Exception("请先为当前角色启用模组，或允许临时启用");
  var prior=pi.GetIpcSubscriber<Guid,string,string,int,(int,(bool,bool,int,Dictionary<string,List<string>>)?,string)>("Penumbra.QueryTemporaryModSettings.V5").InvokeFunc(id,k,"",TrialKey);
  if(prior.Item1>1||prior.Item2!=null||!string.IsNullOrEmpty(prior.Item3))throw new Exception("已有其他临时设置，请在 Penumbra 核对后再试");
  var options=state.Item2?.Item3?.ToDictionary(p=>p.Key,p=>(IReadOnlyList<string>)p.Value)??new();
  var code=pi.GetIpcSubscriber<Guid,string,string,(bool,bool,int,IReadOnlyDictionary<string,IReadOnlyList<string>>),string,int,int>("Penumbra.SetTemporaryModSettings.V5")
   .InvokeFunc(id,k,"",(false,true,state.Item2?.Item2??0,options),"星匣试穿",TrialKey);
  if(code!=0)throw new Exception("无法临时启用，请在 Penumbra 手动启用后试穿，返回码 "+code);
  trial.Temporary=true;
  checkedStates.Remove(k);
 }
 void ClearTrialMod(Fitting trial){
  if(!trial.Temporary)return;
  int code=pi.GetIpcSubscriber<Guid,string,string,int,int>("Penumbra.RemoveTemporaryModSettings.V5")
   .InvokeFunc(trial.Collection,trial.Mod,"",TrialKey);
  if(code>1)throw new Exception("请在 Penumbra 核对星匣临时设置，返回码 "+code);
  trial.Temporary=false;
  checkedStates.Remove(trial.Mod);
 }
 void StartFit(string k,Piece[] pieces){
  if(room!=null){RoomFit(k,pieces);return;}
  if(pieces.Length==0)return;
  if(fitting!=null&&fitting.Mod!=k){
   FinishFit(false);
   if(fitting!=null)return;
  }
  var existing=fitting;
  var previousChanges=existing?.Changes.ToDictionary(x=>x.Key,x=>x.Value);
  var prior=new List<Piece>();
  try{
   EnsureConnection();
   var before=ReadEquipment();
   if(pieces.Any(x=>!before.ContainsKey(x.Slot)))throw new Exception("试穿前未读到原装备，已停止");
   var collection=CharacterCollection();
   if(existing!=null&&(existing.Character!=player.ContentId||existing.Collection!=collection))
    throw new Exception("角色或合集已变化，请先结束试穿");
   var trial=existing??new Fitting{Mod=k,Collection=collection,Character=player.ContentId};
   fitting=trial;
   if(existing==null)ActivateForTrial(trial);
   foreach(var target in pieces){
    var currentPiece=before[target.Slot];
    bool again=trial.Changes.TryGetValue(target.Slot,out var last)&&last.after==currentPiece;
    var original=again?last.before:currentPiece;
    // Dyes picked during this trial stay when another item of the same slot is tried.
    var next=currentPiece with {Id=target.Id};if(cfg.ClearDye&&!again)next=next with {First=0,Second=0};
    Wear(next);
    prior.Add(currentPiece);
    trial.Changes[target.Slot]=(original,next);
   }
   MarkUsed(k);cfg.RecentFits.Remove(k);cfg.RecentFits.Insert(0,k);
   if(cfg.RecentFits.Count>50)cfg.RecentFits.RemoveAt(50);
   Save();fitNote="";message="试穿中，可在浮窗恢复";
   if(cfg.TryRedraw)Redraw(false,true);
  }catch(Exception e){
   fitNote="试穿失败 · "+e.Message;
   if(existing==null&&fitting!=null)FinishFit(false);
   if(existing!=null){
    foreach(var old in prior){
     try{
      Wear(old);
      if(previousChanges.TryGetValue(old.Slot,out var entry))existing.Changes[old.Slot]=entry;
      else existing.Changes.Remove(old.Slot);
     }catch{fitNote="部分装备未能换回，请在浮窗点恢复原样";}
    }
   }
   message=fitNote;
  }
 }
 void FinishFit(bool keep){
  var trial=fitting;
  if(trial==null)return;
  try{
   if(player.ContentId!=trial.Character)throw new Exception("角色已切换，无法应用试穿记录");
   if(!keep&&trial.Changes.Count>0){
    var now=ReadEquipment();
    foreach(var (slot,pair) in trial.Changes.ToArray()){
     if(!now.TryGetValue(slot,out var actual))throw new Exception("请等角色加载完成再恢复");
     if(actual==pair.after)Wear(pair.before);
     trial.Changes.Remove(slot);
    }
   }
   if(keep&&trial.Temporary){
    if(CharacterCollection()!=trial.Collection)throw new Exception("角色合集已变化，请先恢复原样");
    // Options changed during the trial are part of what the player wants to keep.
    var kept=setMine&&setMod==trial.Mod?setGroups.GroupBy(g=>g.Name).ToDictionary(g=>g.Key,g=>g.First().Options.Select(o=>o.Name).Where(setValues[g.Key].Contains).ToList()):null;
    ClearTrialMod(trial);
    int code=pi.GetIpcSubscriber<Guid,string,string,bool,int>("Penumbra.TrySetMod.V5").InvokeFunc(trial.Collection,trial.Mod,"",true);
    if(code>1){throw new Exception("启用失败，请在 Penumbra 核对");}
    if(kept!=null)Options12(trial.Collection,trial.Mod,kept);
   }
   ClearTrialMod(trial);
   fitting=null;
   if(cfg.TryRedraw)Redraw(false,true);
   message=keep?"已保留当前外观":"已结束试穿，手动换过的部位会保留";
  }catch(Exception e){message=fitNote="操作未完成 · "+e.Message;}
 }
 void FittingTick(){
  if((opened||quickOpen)&&Environment.TickCount64>=nextGlamProbe){
   nextGlamProbe=Environment.TickCount64+5000;
   try{
    var v=pi.GetIpcSubscriber<(int,int)>("Glamourer.ApiVersion.V2").InvokeFunc();
    glamourStatus=$"Glamourer 已连接  {v.Item1}.{v.Item2}";
   }catch{glamourStatus="请在卫月安装并启用 Glamourer";}
  }
  if(fitting==null||Environment.TickCount64<nextFitCheck)return;
  nextFitCheck=Environment.TickCount64+1500;
  if(player.ContentId==fitting.Character)return;
  ClearTrialMod(fitting);fitting=null;worn.Clear();outfitRead=false;
 }
 void EndFittingOnUnload(){
  if(fitting==null)return;
  FinishFit(false);
  if(fitting!=null)try{ClearTrialMod(fitting);}catch(Exception e){log.Error(e,"清理试穿设置失败");}
 }
 static Piece WearTarget(JsonNode row)=>new Piece(byte.Parse(Str(row,"slot")),ulong.Parse(Str(row,"id")),0,0);
 void FitPanel(string k){
  var wear=Arr(detail,"wear");
  if(wear.Count==0){
   if(Str(detail,"cat") is "服装" or "饰品"||fitNote!=""){
    Div();Hint(fitNote!=""?fitNote:"未识别出可试穿的原版装备，请在 Penumbra 查看改动项。");
   }
   return;
  }
  Div();Gold((fromPenumbra?"这个模组替换的原版装备":"按共用模型找到的候选装备")+"   ·   "+wear.Count+" 件");
  Hint(fromPenumbra?"点击装备名直接试穿。列表包含未启用的选项，实际外观取决于当前选项和角色。":"点击一行试穿。共用模型的装备可能只有部分款式生效。");
  if(fitNote!="")Wrap(fitNote);
  var groups=wear.GroupBy(row=>byte.Parse(Str(row,"slot"))).OrderBy(g=>g.Key).ToArray();
  if(groups.Length>1){
   if(Primary("整套试穿")){
    var set=groups.Select(g=>{
     if(fitting?.Mod==k&&fitting.Changes.TryGetValue(g.Key,out var current))
      return g.FirstOrDefault(row=>WearTarget(row).Id==current.after.Id)??g.First();
     return g.First();
    });
    StartFit(k,set.Select(WearTarget).ToArray());
   }
   Same();Hint("同部位优先用已试穿的款式，其余取第一件。");
  }
  if(wear.Count>8&&FindBox("wearQuery",ref wearSearch,"按装备名、部位或编号搜索",W()))wearPage=0;
  bool Trying(JsonNode row){var t=WearTarget(row);return fitting?.Mod==k&&fitting.Changes.TryGetValue(t.Slot,out var pair)&&pair.after.Id==t.Id;}
  var rows=Folded(groups.SelectMany(g=>g),row=>Str(row,"look")==""?"":Str(row,"slot")+":"+Str(row,"look"),Trying,wearSearch==""?null:row=>
    Str(row,"name").Contains(wearSearch,StringComparison.OrdinalIgnoreCase)||
    Str(row,"part").Contains(wearSearch)||Str(row,"id").Contains(wearSearch),openLooks).ToArray();
  if(rows.Length==0){Hint("没有匹配的装备。");return;}
  if(rows.Length>8)Pager("wearList",ref wearPage,rows.Length,8);
  else wearPage=0;
  foreach(var row in rows.Skip(wearPage*8).Take(8)){
   var target=WearTarget(row.Row);bool on=Trying(row.Row);string name=Str(row.Row,"name");
   int act=FoldLine("wear/"+target.Slot+"/"+target.Id+(row.Child?"/c":""),row,Str(row.Row,"part"),name,on?"试穿中":"试穿",name+"  #"+target.Id+"  ·  用 Glamourer 试穿",on,"Shirt");
   if(act==1)StartFit(k,new[]{target});
   if(act!=0)return;
  }
 }
 void FittingWindow(){
  var k=fitting.Mod;
  ImGui.SetNextWindowSize(Pt(342*u,0),ImGuiCond.Always);
  ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,Pt(17*u,14*u));
  bool visible=ImGui.Begin("星匣  ·  当前试穿###star11Trial",ImGuiWindowFlags.AlwaysAutoResize|ImGuiWindowFlags.NoCollapse);
  try{
   if(!visible)return;
   Gold(list.GetValueOrDefault(k,k));
   if(fitNote!="")Wrap(fitNote);
   if(B(cfg.Favorites.Contains(k)?"取消收藏":"收藏"))FlipFav(k);
   Same();if(B("重绘"))Redraw(false);
   if(focus==k&&!Busy){Same();if(B("截图做封面")){Show();Navigate("模组详情");BeginPhoto(k);}}
   if(!Busy&&confirm==null){
    if(B("上一件")){AdjacentFit(-1);return;}
    Same();if(B("下一件")){AdjacentFit(1);return;}
    Same();if(B("存为搭配")){selection.Clear();selection.Add(k);Show();Navigate("搭配方案");}
   }
   CoatHint(k);
   DyePanel();
   if(Primary("恢复原样")){FinishFit(false);return;}
   Same();if(B("保留穿搭")){
    var expected=fitting;
    Show();Ask("保留 Glamourer 外观并在角色使用的合集中启用此模组？同合集的角色也会受到影响。",()=>{if(fitting==expected)FinishFit(true);});
   }
  }finally{ImGui.End();ImGui.PopStyleVar();}
 }
 void OutfitPage(bool recent){
  if(!recent){
   if(B("识别启用模组并保存"))BeginMatch();Same();
   if(Primary("读取角色穿搭")){
    var gear=ReadEquipment();
    Run("outfit",new JsonObject{{"items",J(gear.Values.Select(x=>x.Id))}});
   }
   Hint("按 Glamourer 的五个服装部位和共用模型寻找候选。开关显示当前编辑合集，实际效果还取决于角色合集、选项与优先级。");
   if(!outfitRead)return;
  }
  var keys=recent?cfg.RecentFits.Where(list.ContainsKey).ToList():
   cards.Where(p=>Arr(p.Value,"models").Any(x=>worn.Contains(x.ToString()))).Select(p=>p.Key).Where(list.ContainsKey).ToList();
  if(keys.Count==0){Hint(recent?"还没有试穿记录。":"没有匹配的衣柜项目。");return;}
  if(keys.Count>10)Pager("fits",ref page,keys.Count,10);
  foreach(var k in keys.Skip(page*10).Take(10)){
   ImGui.PushID(k);
   try{
    if(B("详情"))Inspect(k);
    Same();if(B("Penumbra"))Jump(k);
    Same();if(B(selection.Contains(k)?"移出":"勾选"))Mark(k);
    Same();Wrap((EnabledNow(k)==true?"已启用  ":"")+Part(k)+"  "+list[k]);
   }finally{ImGui.PopID();}
  }
  if(selection.Count>0&&B("用已选模组创建搭配"))Navigate("搭配方案");
 }
 void FitSettings(){
  Gold("试穿与重绘");
  Gold(glamourStatus==""?"正在检测 Glamourer":glamourStatus);
  if(Switch("试穿时允许临时启用模组",ref cfg.AllowTemporary))Save();
  if(Switch("试穿和恢复后重绘自己",ref cfg.TryRedraw))Save();
  if(Switch("试穿时自动清除染色",ref cfg.ClearDye))Save();
  if(Switch("切换模组后自动重绘自己",ref cfg.AutoRedraw))Save();
  if(Switch("隐藏游戏界面或进入拍照模式时，星匣仍然显示",ref cfg.StayVisible))Save();
  Hint("临时设置作用于角色所在的 Penumbra 合集。试穿时可随时恢复，也可保留外观。");
 }
}
