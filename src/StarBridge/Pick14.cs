using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Dalamud.Bindings.ImGui;
namespace StarBridge;
// Single items picked out of mods, with their own photo, put together like the game's own wardrobe.
// Wearing one goes through the same Glamourer path as every other try-on. Mod settings are only read.
public sealed partial class Plugin {
 // Name and Cover stay empty until the player sets them. The mod's name and picture stand in.
 record Pick(string Id,string Mod,string ModName,byte Slot,ulong Item,string ItemName,string Look,string Name="",string Tags="",string Cover="",bool Dye=false,byte First=0,byte Second=0);
 static readonly (string name,byte[] slots)[] pickKinds={("全部",Array.Empty<byte>()),("头部",new byte[]{3}),("上装",new byte[]{4}),("手套",new byte[]{5}),("下装",new byte[]{7}),("鞋子",new byte[]{8}),("首饰",new byte[]{9,10,11,12,13})};
 int pickKind;
 string pickQuery="",pickEdit="",pickName="",pickTags="",pickDrop="",pickNote="";
 Dictionary<byte,Piece> pickGear;
 long pickNext;
 // A ring can sit on either hand and is still the same ring.
 static byte SlotKind(byte slot)=>slot==13?(byte)12:slot;
 Pick FindPick(string mod,byte slot,ulong item)=>cfg.Picks.FirstOrDefault(p=>p.Mod==mod&&p.Item==item&&SlotKind(p.Slot)==SlotKind(slot));
 string PickTitle(Pick p)=>p.Name!=""?p.Name:list.GetValueOrDefault(p.Mod,p.ModName);
 string PickPic(Pick p)=>File.Exists(p.Cover)?p.Cover:Str(cards.GetValueOrDefault(p.Mod),"pic");
 void SetPick(Pick p){int i=cfg.Picks.FindIndex(x=>x.Id==p.Id);if(i<0)return;cfg.Picks[i]=p;Save();}
 void FlipPick(string mod,byte slot,ulong item,string itemName,string look){
  if(FindPick(mod,slot,item) is {} old){
   // One tap must not throw away a photo or a name.
   if(old.Name+old.Tags+old.Cover!=""){message="这件拍过照或改过名，请在「我的精选」里移除";return;}
   cfg.Picks.Remove(old);Save();message="已从精选移除";return;
  }
  var pick=new Pick(Guid.NewGuid().ToString("N"),mod,list.GetValueOrDefault(mod,mod),slot,item,itemName,look);
  string extra="";
  if(cfg.PickDye){
   try{pick=WithDye(pick);}catch{extra="。没穿着它，所以没记染色";}
  }
  cfg.Picks.Add(pick);Save();message="已收进我的精选  "+partNames[slot]+extra;AfterPick(pick.Id);
 }
 // From the fitting window, where only the worn item is known.
 void FlipWorn(string mod,Piece piece){
  JsonNode row=null;
  try{row=PenumbraWear(mod).FirstOrDefault(r=>SlotKind(byte.Parse(Str(r,"slot")))==SlotKind(piece.Slot)&&Str(r,"id")==piece.Id.ToString());}catch(Exception e){log.Debug(e,"读取单件名称");}
  FlipPick(mod,piece.Slot,piece.Id,Str(row,"name"),Str(row,"look"));
 }
 Pick WithDye(Pick p){
  var on=ReadEquipment().Values.FirstOrDefault(g=>SlotKind(g.Slot)==SlotKind(p.Slot)&&g.Id==p.Item);
  if(on==null)throw new Exception("先穿上这件，染好颜色再记");
  return p with{Dye=true,First=on.First,Second=on.Second};
 }
 void WearPick(Pick p){
  pickNote="";
  EnsureConnection();
  if(!list.ContainsKey(p.Mod))throw new Exception("这件的模组不在了  "+p.ModName);
  TryOn(p.Mod,new[]{new Piece(p.Slot,p.Item,p.First,p.Second)},false,p.Dye);
  message="已穿上  "+PickTitle(p);
  pickNext=0;pickNote=Rival(p);pickAsk=pickNote!=""&&rivalTold.Add(p.Id);
 }
 // Two mods that replace the same vanilla item cannot both be seen.
 string Rival(Pick p){
  static string Model(string look)=>look.Split('/')[0];
  var same=cfg.Picks.Where(x=>x.Mod!=p.Mod&&SlotKind(x.Slot)==SlotKind(p.Slot)&&(x.Item==p.Item||x.Look!=""&&Model(x.Look)==Model(p.Look))&&list.ContainsKey(x.Mod)).ToArray();
  if(same.Length==0)return "";
  try{
   var who=CharacterCollection();var mine=Effective(who,p.Mod);
   if(!mine.On)return "";
   var over=same.FirstOrDefault(x=>Effective(who,x.Mod) is {On:true} s&&s.Priority>=mine.Priority);
   return over==null?"":"「"+Brief(PickTitle(over),20)+"」改的也是这件原版装备，同时只能显示一个，现在看到的可能是它。";
  }catch{return "";}
 }
 void BeginPickPhoto(string id){
  if(readback==null||textures==null||Busy)throw new Exception("截图暂不可用，等当前任务结束再拍");
  var p=cfg.Picks.First(x=>x.Id==id);
  if(!PickWorn(p,ReadEquipment()))WearPick(p);
  EnsureConnection();EndPhoto();shot=NewShot();shot.Pick=id;shot.Slot=p.Slot;shot.Auto=true;shot.Key="";shot.Title=PickTitle(p);
 }
 bool PickWorn(Pick p,Dictionary<byte,Piece> gear){
  if(gear==null||!gear.TryGetValue(p.Slot,out var on)||on.Id!=p.Item)return false;
  return fit==null||comparing||!fit.Owners.TryGetValue(p.Slot,out var owner)||owner==p.Mod;
 }
 Pick[] ShownPicks(string q){
  var slots=pickKinds[pickKind].slots;
  return Enumerable.Reverse(cfg.Picks).Where(p=>(slots.Length==0||slots.Contains(p.Slot))&&(q==""||new[]{p.Name,p.Tags,p.ItemName,p.ModName,list.GetValueOrDefault(p.Mod,""),partNames.GetValueOrDefault(p.Slot,"")}.Any(s=>s.Contains(q,StringComparison.OrdinalIgnoreCase)))).ToArray();
 }
 void PickKinds(string id){
  float left=W();
  for(int i=0;i<pickKinds.Length;i++){
   var (name,slots)=pickKinds[i];int count=i==0?cfg.Picks.Count:cfg.Picks.Count(p=>slots.Contains(p.Slot));
   string text=name+(count>0?" "+count:"");float need=Measure(text)+37*u;
   if(i>0&&left>need)Same();else left=W();
   left-=need;
   if(Tab(text+"##"+id+i,pickKind==i))pickKind=i;
  }
 }
 void PicksPage(){
  Hint("点一件就穿上，别的部位不动，可以随便搭。右上角的按钮可以拍照和改名。");
  if(Check("收藏时自动拍照",ref cfg.PickShot))SetAutoShot(cfg.PickShot);
  PickKinds("picks");
  if(cfg.Picks.Count>6)FindBox("pickFind",ref pickQuery,"搜索名称、标签或模组",W());else pickQuery="";
  if(OffHint()||RivalHint())return;
  PickGrid(pickQuery,52*u,150*u);
  Gap(2*u);FitBar();
 }
 void QuickPicks(){
  PickKinds("quick");
  if(OffHint()||RivalHint())return;
  PickGrid(quickQuery,F+16*u,104*u);
  Hint(Busy?progress:Brief(message,46));
 }
 bool RivalHint(){
  if(pickNote==""||pickAsk)return false;
  Wrap(pickNote);
  bool go=B("去冲突处理");Same();if(B("知道了##rival"))pickNote="";
  if(ImGui.IsItemHovered())ImGui.SetTooltip("想两件都用，可以在冲突处理里把其中一件换到别的装备");
  if(!go)return false;
  pickNote="";Show();Navigate("冲突处理");return true;
 }
 void PickGrid(string query,float bottom,float ideal){
  if(cfg.Picks.Count==0){Hint("还没有精选。在模组详情的「试穿」页，点装备右边的「收藏单件」就能收进来。");return;}
  var items=ShownPicks(query);
  if(items.Length==0){Hint("这里还没有。");return;}
  if(Environment.TickCount64>=pickNext){
   pickNext=Environment.TickCount64+1200;
   try{pickGear=ReadEquipment();}catch{pickGear=null;}
  }
  float full=W();Pick wear=null;string edit="",photo="";
  ImGui.BeginChild("pickCards",Pt(full,Math.Max(150*u,ImGui.GetContentRegionAvail().Y-bottom)),false,ImGuiWindowFlags.NoBackground);
  try{
   float area=full-15*u,gap=11*u;int cols=Math.Clamp((int)((area+gap)/(ideal+gap)),2,12);
   float cw=(area-gap*(cols-1))/cols,pic=cw*1.18f,ch=pic+50*u;var a=P();
   int lines=(items.Length+cols-1)/cols,first=(int)(ImGui.GetScrollY()/(ch+gap)),last=(int)((ImGui.GetScrollY()+ImGui.GetWindowHeight())/(ch+gap))+1;
   for(int n=first*cols;n<Math.Min(items.Length,last*cols);n++){
    var item=items[n];var p=a+Pt(n%cols*(cw+gap),n/cols*(ch+gap));var s=Pt(cw,pic);
    bool click=Hit("pick"+item.Id,p,Pt(cw,ch),out var over),right=ImGui.IsItemClicked(ImGuiMouseButton.Right);
    bool lost=connected&&!list.ContainsKey(item.Mod),worn=PickWorn(item,pickGear);
    ImageBox(PickPic(item),p,s,9*u);
    if(worn||over)Border(p,s,worn?teal:rim,9*u,(worn?2.2f:1.5f)*u);
    if(worn){DL.AddCircleFilled(p+Pt(20*u,20*u),13*u,C(Col(0x0c0f14,.86f)),24);Star(p+Pt(20*u,20*u),8*u,teal);}
    Label(p+Pt(2*u,pic+6*u),PickTitle(item),worn?teal:ink,F*.94f,false,cw-4*u);
    Label(p+Pt(2*u,pic+27*u),lost?"模组不在了":partNames.GetValueOrDefault(item.Slot,"")+(item.ItemName==""?"":"  "+item.ItemName),lost?danger:muted,F*.84f,false,cw-4*u);
    if(over){
     var mouse=ImGui.GetIO().MousePos;var cam=p+Pt(cw-20*u,20*u);var gear=p+Pt(cw-20*u,57*u);
     bool onCam=Vector2.Distance(mouse,cam)<17*u,onGear=Vector2.Distance(mouse,gear)<17*u;
     RoundButton(cam,"Image",onCam,false);RoundButton(gear,"Settings",onGear,false);
     ImGui.SetTooltip(onCam?"给这一件拍照":onGear?"改名、标签和染色":PickTitle(item)+"\n"+(lost?"点一下看怎么处理":worn?"正穿着":"点击穿上")+(item.Tags==""?"":"\n"+item.Tags));
     if(click&&onCam&&!lost)photo=item.Id;
     else if(right||click&&(onGear||lost))edit=item.Id;
     else if(click)wear=item;
    }
   }
   At(a+Pt(0,lines*(ch+gap)-gap));ImGui.Dummy(Vector2.One);
  }finally{ImGui.EndChild();}
  if(edit!=""){var item=cfg.Picks.First(x=>x.Id==edit);pickEdit=edit;pickName=item.Name;pickTags=item.Tags;pickDrop=pickError="";ImGui.OpenPopup("pickEdit14");}
  PickEditor();
  if(photo!="")BeginPickPhoto(photo);
  else if(wear!=null)WearPick(wear);
 }
 void PickEditor(){
  if(!ImGui.BeginPopup("pickEdit14"))return;
  try{
   var p=cfg.Picks.FirstOrDefault(x=>x.Id==pickEdit);
   if(p==null){ImGui.CloseCurrentPopup();return;}
   bool lost=connected&&!list.ContainsKey(p.Mod);
   Gold(partNames.GetValueOrDefault(p.Slot,"")+"  ·  "+Brief(p.ItemName==""?PickTitle(p):p.ItemName,24));
   Hint("来自  "+Brief(list.GetValueOrDefault(p.Mod,p.ModName),28));
   if(lost){
    Hint("模组已经删掉或换了文件夹。");
    var again=list.Where(x=>x.Value==p.ModName).Select(x=>x.Key).ToArray();
    if(again.Length==1&&B("接到现在的同名模组")){SetPick(p with{Mod=again[0]});return;}
   }
   ImGui.SetNextItemWidth(300*u);ImGui.InputTextWithHint("##pickName","起个名字，例如 黑色短裙",ref pickName,60);
   ImGui.SetNextItemWidth(300*u);ImGui.InputTextWithHint("##pickTags","标签，用逗号隔开",ref pickTags,120);
   if(Primary("保存")){SetPick(p with{Name=pickName.Trim(),Tags=string.Join("，",ParseTags(pickTags))});ImGui.CloseCurrentPopup();return;}
   if(!lost){
    Same();if(B("看模组")){ImGui.CloseCurrentPopup();Show();Inspect(p.Mod);return;}
    bool dye=p.Dye;
    if(Check("连染色一起记住##pick",ref dye)){pickError="";SetPick(dye?WithDye(p):p with{Dye=false,First=0,Second=0});}
    if(p.Dye){Same();if(B("改记现在的颜色"))SetPick(WithDye(p));}
    if(SlotKind(p.Slot)==12)foreach(var (slot,text) in new[]{((byte)12,"戴右手"),((byte)13,"戴左手")}){if(slot==13)Same();if(Tab(text,p.Slot==slot))SetPick(p with{Slot=slot});}
   }
   if(p.Cover!=""){if(B("去掉照片"))SetPick(p with{Cover=""});Same();}
   if(B(pickDrop==p.Id?"再点一次移除":"移出精选")){
    if(pickDrop!=p.Id)pickDrop=p.Id;else{cfg.Picks.RemoveAll(x=>x.Id==p.Id);Save();message="已从精选移除，模组没有动";ImGui.CloseCurrentPopup();}
   }
   if(pickError!="")Gold(pickError);
  }catch(Exception e){pickError=e.Message;}
  finally{ImGui.EndPopup();}
 }
 string pickError="";
}
