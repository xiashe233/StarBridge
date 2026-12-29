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
 static readonly Dictionary<byte,string> slotNames=new(){{3,"Head"},{4,"Body"},{5,"Hands"},{7,"Legs"},{8,"Feet"},{9,"Ears"},{10,"Neck"},{11,"Wrists"},{12,"RFinger"},{13,"LFinger"}};
 record Piece(byte Slot,ulong Id,byte First,byte Second);
 static readonly Dictionary<byte,string> partNames=new(){{3,"头部"},{4,"上装"},{5,"手套"},{7,"下装"},{8,"鞋子"},{9,"耳饰"},{10,"项链"},{11,"手镯"},{12,"右戒指"},{13,"左戒指"}};
 bool fromPenumbra;
 int wearPage;
 string wearSearch="";
 // Penumbra returns boxed GameData structs from its own plugin load context.
 static object Member(object item,string name){
  var type=item?.GetType();
  return type?.GetProperty(name)?.GetValue(item)??type?.GetField(name)?.GetValue(item);
 }
 // The items a mod changes, as Penumbra itself lists them.
 JsonArray PenumbraWear(string k){
  var items=new JsonArray();var seen=new HashSet<uint>();
  var changed=pi.GetIpcSubscriber<string,string,Dictionary<string,object>>("Penumbra.GetChangedItems.V5").InvokeFunc(k,"");
  if(changed==null)return items;
  foreach(var (label,value) in changed){
   if(value?.GetType().FullName!="Penumbra.GameData.Structs.EquipItem")continue;
   var type=Member(value,"Type")?.ToString();
   byte slot=type=="Finger"?(byte)12:slotNames.FirstOrDefault(x=>x.Value==type).Key;
   if(slot==0||Member(Member(value,"ItemId"),"Id") is not uint id||id==0||!seen.Add(id))continue;
   string name=Member(value,"Name") as string;
   items.Add(new JsonObject{{"slot",(int)slot},{"part",partNames[slot]},{"name",string.IsNullOrWhiteSpace(name)?label:name},{"id",id},{"look",LookOf(value)}});
  }
  return items;
 }
 void LoadWearList(string k){
  wearSearch="";wearPage=0;fromPenumbra=false;
  try{
   var items=PenumbraWear(k);
   if(items.Count==0)return;
   detail["wear"]=items;
   fromPenumbra=true;
  }catch(Exception e){log.Debug(e,"无法读取 Penumbra 改动装备，使用本地目录");}
 }
 static string LookOf(object item){
  var model=Member(Member(item,"PrimaryId"),"Id");var kind=Member(Member(item,"Variant"),"Id");
  return model==null||kind==null?"":model+"/"+kind;
 }
 long nextRedraw,nextGlamProbe;
 string glamourStatus="";
 void Redraw(bool all,bool automatic=false){
  try{
   if(Environment.TickCount64<nextRedraw&&!automatic)return;
   if(all)pi.GetIpcSubscriber<int,object>("Penumbra.RedrawAll.V5").InvokeAction(0);
   else pi.GetIpcSubscriber<int,int,object>("Penumbra.RedrawObject.V5").InvokeAction(0,0);
   nextRedraw=Environment.TickCount64+1500;
   if(!automatic)message=all?"已请求重绘附近角色":"已请求重绘自己";
  }catch{Fail("重绘失败，请确认 Penumbra 已启用");}
 }
 JObject CurrentState(){
  if(player==null||player.ContentId==0)throw new Exception("请先登录角色");
  (int code,JObject state) result;
  try{result=pi.GetIpcSubscriber<int,uint,(int,JObject)>("Glamourer.GetState").InvokeFunc(0,0);}
  catch{throw new Exception("请在卫月安装并启用 Glamourer，再重试");}
  if(result.code!=0||result.state?["Equipment"] is not JObject gear)throw new Exception("Glamourer 无法读取当前人形角色，请退出变身或过场后重试");
  return result.state;
 }
 Dictionary<byte,Piece> ReadEquipment()=>ReadEquipment(CurrentState());
 static Dictionary<byte,Piece> ReadEquipment(JObject state){
  var gear=(JObject)state["Equipment"];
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
 void FittingTick(){
  if((opened||quickOpen)&&Environment.TickCount64>=nextGlamProbe){
   nextGlamProbe=Environment.TickCount64+5000;
   try{
    var v=pi.GetIpcSubscriber<(int,int)>("Glamourer.ApiVersion.V2").InvokeFunc();
    glamourStatus=$"Glamourer 已连接  {v.Item1}.{v.Item2}";
   }catch{glamourStatus="请在卫月安装并启用 Glamourer";}
  }
  FitTick();
 }
 static Piece WearTarget(JsonNode row)=>new Piece(byte.Parse(Str(row,"slot")),ulong.Parse(Str(row,"id")),0,0);
 // Which installed mods the character is wearing right now. A question only, saving does not use it.
 void OutfitPage(){
  if(probe13!=null){Hint("正在比对，剩余 "+probe13.Queue.Count+" 件");if(B("取消"))probe13=null;return;}
  if(Primary("看看身上穿的是哪些模组"))BeginMatch();
  Same();if(B("保存当前搭配"))OpenSave();
  Hint("只查一下，不会改动装备和模组。几个模组共用一个模型时会一起列出来。");
  if(match13==null)return;
  Gold(Str(match13,"msg"));
  foreach(var row in Arr(match13,"matches")){
   string k=Str(row,"key");if(!list.ContainsKey(k))continue;
   ImGui.PushID(k);
   try{
    if(B("详情")){Inspect(k);return;}
    Same();if(B("Penumbra"))Jump(k);
    Same();Wrap(Str(row,"parts")+"   ·   "+list[k]+(Yes(row,"check")?"":"   （不太确定）"));
   }finally{ImGui.PopID();}
  }
 }
 void FitSettings(){
  Gold("试穿与重绘");
  Gold(glamourStatus==""?"正在检测 Glamourer":glamourStatus);
  if(Switch("试穿时清除原来的染色",ref cfg.WipeDye))Save();
  if(Switch("收藏单件时自动穿上并拍照",ref cfg.PickShot))SetAutoShot(cfg.PickShot);
  if(Switch("切换模组后自动重绘自己",ref cfg.AutoRedraw))Save();
  if(Switch("隐藏游戏界面或进入拍照模式时，星匣仍然显示",ref cfg.StayVisible))Save();
  Hint("试穿和换装只通过 Glamourer 改外观，不会开关模组，也不改捏脸和发型。");
 }
}
