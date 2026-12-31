using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
namespace StarBridge;
// Moves every slot of many mods to gear no other mod uses: plan, look it over, one copy per mod, switch over.
public sealed partial class Plugin {
 sealed class SwapPart{public string Src,Old,Why;public byte Slot;public bool On;public JsonObject To;}
 sealed class SwapRow{public string Mod,Name,Why;public long Size;public SwapPart[] Parts;public bool Live=>Parts.Any(p=>p.On);}
 sealed record Swapped(string From,string To,string Name,ModState Before);
 static readonly Dictionary<string,byte> swapSlots=new(){{"met",3},{"top",4},{"glv",5},{"dwn",7},{"sho",8},{"ear",9},{"nek",10},{"wrs",11},{"rir",12},{"ril",13}};
 List<SwapRow> swapRows=new();
 readonly HashSet<string> swapUsed=new();
 JsonArray swapFailed=new();
 string[] swapFor=Array.Empty<string>();
 List<(string from,string to,string name)> swapMade=new();
 List<Swapped> swapOver;
 int swapPage,swapOwned=-1;
 bool swapHalted;
 SwapPart swapPick;
 string swapQuery="",swapSeen;
 Gear[] swapFound=Array.Empty<Gear>();
 string HaltFile=>Path.Combine(data,"停止批量换装");
 // What the player could put on right away: bags, armoury chest, saddlebag, glamour dresser and armoire.
 // The last ones are only known to the game after they were opened once.
 Func<HashSet<uint>> ownedGear=ReadOwned;
 static unsafe HashSet<uint> ReadOwned(){
  var have=new HashSet<uint>();
  var bags=FFXIVClientStructs.FFXIV.Client.Game.InventoryManager.Instance();
  if(bags!=null)foreach(int type in new[]{0,1,2,3,3201,3202,3203,3205,3206,3207,3208,3209,3300,4000,4001,4100,4101}){
   var box=bags->GetInventoryContainer((FFXIVClientStructs.FFXIV.Client.Game.InventoryType)type);
   if(box==null||!box->IsLoaded||box->Items==null)continue;
   for(int i=0;i<box->Size;i++)have.Add(box->Items[i].ItemId%500000);
  }
  var finder=FFXIVClientStructs.FFXIV.Client.UI.Misc.ItemFinderModule.Instance();
  if(finder!=null){
   if(finder->IsGlamourDresserCached)foreach(uint id in finder->GlamourDresserItemIds)have.Add(id%500000);
   if(finder->IsSaddleBagCached){foreach(uint id in finder->SaddleBagItemIds)have.Add(id%500000);foreach(uint id in finder->PremiumSaddleBagItemIds)have.Add(id%500000);}
  }
  have.Remove(0);return have;
 }
 unsafe void AddArmoire(HashSet<uint> have){
  if(gameData==null)return;
  var state=FFXIVClientStructs.FFXIV.Client.Game.UI.UIState.Instance();
  if(state==null||!state->Cabinet.IsCabinetLoaded())return;
  foreach(var row in gameData.GetExcelSheet<Lumina.Excel.Sheets.Cabinet>())if(row.Item.RowId!=0&&state->Cabinet.IsItemInCabinet(row.RowId))have.Add(row.Item.RowId);
 }
 static string GearCode(byte slot)=>SlotKind(slot)==12?"rng":swapSlots.First(x=>x.Value==slot).Key;
 void PlanSwap(){
  if(selection.Count is 0 or >250){message=selection.Count==0?"请先勾选要换的模组":"每批最多 250 件，请少勾一些";return;}
  if(gearLists==null){LoadGear();if(gameData!=null){message="正在读取游戏的装备表，过几秒再点一次";return;}}
  var own=new JsonArray();var avoid=new JsonArray();
  HashSet<uint> have=new();
  try{have=ownedGear();}catch(Exception e){log.Debug(e,"读取背包");}
  try{AddArmoire(have);}catch(Exception e){log.Debug(e,"读取收藏柜");}
  foreach(var (slot,list) in gearLists??new())foreach(var g in list){
   if(!g.Plain)avoid.Add(g.Id);
   else if(g.Model>0&&have.Contains(g.Id))own.Add(new JsonArray(g.Id,GearCode(slot),g.Model,g.Variant,0,g.Name));
  }
  swapOwned=own.Count;swapFor=selection.ToArray();swapRows=new();swapMade=new();swapFailed=new();swapOver=null;swapPage=0;
  Run("plan15",new JsonObject{{"own",own},{"avoid",avoid}},swapFor);
 }
 void ReadPlan(JsonObject r){
  swapUsed.Clear();foreach(var x in Arr(r,"used"))swapUsed.Add(x.ToString());
  swapRows=Arr(r,"rows").Select(row=>new SwapRow{Mod=Str(row,"mod"),Name=Str(row,"name"),Why=Str(row,"why"),Size=row["size"]?.GetValue<long>()??0,
   Parts=Arr(row.AsObject(),"parts").Select(p=>new SwapPart{Src=Str(p,"src"),Old=Str(p,"old"),Why=Str(p,"why"),Slot=swapSlots[Str(p,"slot")],To=p["to"] as JsonObject,On=p["to"] is JsonObject}).ToArray()}).ToList();
  message=swapRows.Any(x=>x.Live)?"配好了，看一眼再点「全部生成」":"这些模组都换不了，原因写在下面";
 }
 string TagOf(SwapPart p,int model)=>p.Src.Split(':')[0]+":"+(SlotKind(p.Slot)>=9?"a":"e")+model.ToString("0000");
 void MakeSwaps(){
  var items=new JsonArray();var ids=new List<string>();
  foreach(var row in swapRows.Where(x=>x.Live)){
   ids.Add(row.Mod);
   items.Add(new JsonObject{{"mod",row.Mod},{"parts",new JsonArray(row.Parts.Where(p=>p.On).Select(p=>(JsonNode)new JsonObject{{"src",p.Src},{"to",p.To.DeepClone()}}).ToArray())}});
  }
  if(ids.Count==0)return;
  File.Delete(HaltFile);swapHalted=false;
  Run("moves15",new JsonObject{{"items",items}},ids.ToArray());
 }
 // Finishes the mod in hand first, so nothing half made is left behind.
 void HaltSwap(){swapHalted=true;File.WriteAllText(HaltFile,"");progress="做完手上这件就停";}
 string MadeSwaps(JsonObject r){
  swapMade=Arr(r,"made").Select(x=>(Str(x,"mod"),Str(x,"to"),Str(x,"name"))).Where(x=>list.ContainsKey(x.Item2)).ToList();
  swapFailed=new JsonArray(Arr(r,"failed").Select(x=>(JsonNode)new JsonObject{{"name",Str(x,"name")},{"why",Str(x,"why")}})
   .Concat(Arr(r,"made").SelectMany(x=>Arr(x.AsObject(),"skipped").Select(s=>(JsonNode)new JsonObject{{"name",Str(x,"name")},{"why",s.ToString()}})))
   .Concat(Arr(r,"made").Where(x=>!list.ContainsKey(Str(x,"to"))).Select(x=>(JsonNode)new JsonObject{{"name",Str(x,"name")},{"why","副本做好了，但 Penumbra 还没读到，可以输入 /star sync 再试"}})).ToArray());
  swapRows=new();swapOver=null;swapPage=0;
  return Str(r,"msg");
 }
 void SwitchOver(){
  var col=current;EnsureCollection(col);var done=new List<Swapped>();string trouble="";
  foreach(var (from,to,name) in swapMade)try{
   if(!list.ContainsKey(from)||!list.ContainsKey(to))throw new Exception("模组已经不在了");
   var was=Effective(col,from);
   // The copy starts with the choices the original had.
   Options12(col,to,was.Options);if(was.Priority!=0)Priority(col,to,was.Priority);
   SetActive(col,to,true);done.Add(new(from,to,name,was));if(was.On)SetActive(col,from,false);
   MarkUsed(to);
  }catch(Exception e){trouble=name+"  "+e.Message;}
  swapOver=done.Count>0?done:null;swapCollection=col;InvalidateOrder();Redraw(false,true);
  if(done.Count==0){Fail("没有启用成功。"+trouble);return;}
  Notice("已启用 "+done.Count+" 件新的，原版已停用"+(trouble==""?"":"。有的没成功："+trouble),false);
 }
 Guid swapCollection;
 void SwitchBack(){
  EnsureCollection(swapCollection);string trouble="";
  foreach(var s in swapOver)try{
   if(list.ContainsKey(s.To))SetActive(swapCollection,s.To,false);
   if(!list.ContainsKey(s.From))continue;
   if(s.Before.Inherited)Inherit(swapCollection,s.From);else SetActive(swapCollection,s.From,s.Before.On);
  }catch(Exception e){trouble=s.Name+"  "+e.Message;}
  swapOver=null;InvalidateOrder();Redraw(false,true);
  Notice("已换回原版"+(trouble==""?"":"。有的没成功："+trouble),false);
 }
 static string Room(long n)=>n>=1L<<30?(n/(double)(1L<<30)).ToString("0.0")+" GB":Math.Max(1,n>>20)+" MB";
 void SwapPage(){
  if(swapMade.Count>0||swapFailed.Count>0){SwapDone();return;}
  if(swapRows.Count==0){
   Selected();
   Hint("给勾选的模组各配一件没有别的模组在用的装备，一次换好所有部位。先看表，确认了才会做。原来的模组不动，会另做一份副本。");
   if(selection.Count>0&&Primary("自动配装备 ("+selection.Count+" 件)"))PlanSwap();
   return;
  }
  var live=swapRows.Where(x=>x.Live).ToArray();
  ImGui.BeginDisabled(live.Length==0);
  if(Primary("全部生成 ("+live.Length+" 件)"))Ask("给 "+live.Length+" 件模组各做一份换好装备的副本？大约多占 "+Room(live.Sum(x=>x.Size))+"。原来的模组不动，做完再问你要不要启用。",MakeSwaps,"开始生成");
  ImGui.EndDisabled();
  Same();if(B("重新配"))PlanSwap();
  Same();if(B("换一批")){swapRows=new();Navigate("我的衣柜");batch=true;return;}
  Hint(swapOwned>0?"优先用你有的装备。点右边的名字可以换成别的，不想换的取消勾选。":"没读到你有哪些装备，配的都是没人用的，不一定在你手上，可以用试穿看效果。打开一次投影台再点「重新配」，就能认出里面的装备。");
  const int size=6;Pager("swap15",ref swapPage,swapRows.Count,size);
  bool pick=false;
  foreach(var row in swapRows.Skip(swapPage*size).Take(size)){
   Gap(4*u);Gold(row.Name);
   if(row.Why!=""){Hint("换不了："+row.Why);continue;}
   for(int i=0;i<row.Parts.Length;i++)SwapLine(row.Mod+i,row.Parts[i],ref pick);
  }
  if(pick){swapQuery="";swapSeen=null;ImGui.OpenPopup("swap15");}
  SwapChoice();
 }
 void SwapLine(string id,SwapPart part,ref bool pick){
  float w=W(),h=40*u;var p=P();
  Paint(p,Pt(w,h),part.On?panel:low,8*u);
  float half=(w-150*u)/2,tx=p.X+142*u+half;
  Label(p+Pt(44*u,(h-F)/2),partNames[part.Slot],muted,F,false,48*u);
  Label(p+Pt(98*u,(h-F)/2),part.Old,part.On?ink:muted,F,false,half);
  Label(p+Pt(112*u+half,(h-F)/2),"→",muted,F);
  var at=new Vector2(tx,p.Y+4*u);var box=Pt(p.X+w-6*u-tx,h-8*u);
  if(part.To==null&&part.Why!=""&&!part.Why.StartsWith("没有空着")){
   Label(at+Pt(0,(box.Y-F)/2),"换不了",danger,F,false,box.X);
   if(Hit("swapWhy"+id,p,Pt(w,h),out var why))message=part.Why;
   if(why)ImGui.SetTooltip(part.Why);
  }else{
   if(Hit("swapTo"+id,at,box,out var over)){swapPick=part;pick=true;}
   Rect(at,box,over?active:low,7*u);Border(at,box,over?teal:edge,7*u);
   bool mine=part.To!=null&&Yes(part.To,"own");string tag=part.To==null?"":mine?"你有":"";
   Label(at+Pt(10*u,(box.Y-F)/2),part.To==null?"没有空着的，点这里自己选":Str(part.To,"name"),part.On?ink:muted,F,false,box.X-Measure(tag)-28*u);
   if(tag!="")Label(at+Pt(box.X-Measure(tag)-10*u,(box.Y-F)/2),tag,teal,F);
   if(over)ImGui.SetTooltip(part.To==null?part.Why:Str(part.To,"name")+(mine?"\n你有这件":"")+"\n点一下换成别的");
  }
  if(part.To!=null){At(p+Pt(12*u,(h-ImGui.GetFrameHeight())/2));Check("##swapOn"+id,ref part.On);}
  At(p+Pt(0,h+5*u));ImGui.Dummy(Vector2.One);
 }
 bool Taken(SwapPart part,Gear g){
  string tag=TagOf(part,g.Model);
  return swapUsed.Contains(tag)||swapRows.SelectMany(x=>x.Parts).Any(o=>o!=part&&o.On&&o.To!=null&&TagOf(o,o.To["model"].GetValue<int>())==tag);
 }
 // The material number sits in the game's own table. Without it the copy would show the wrong colour, or nothing.
 int MaterialFor(byte slot,Gear g){
  bool jewel=SlotKind(slot)>=9;string code=(jewel?"a":"e")+g.Model.ToString("0000"),dir=jewel?"accessory":"equipment";
  int part=slot switch{3 or 9=>0,4 or 10=>1,5 or 11=>2,7 or 12=>3,_=>4};
  try{return MaterialOf(gameData?.GetFile("chara/"+dir+"/"+code+"/"+code+".imc")?.Data,part,g.Variant);}catch{return -1;}
 }
 void PickTarget(SwapPart part,Gear g){
  if(Taken(part,g)){message="「"+g.Name+"」已经有模组在用，换一件吧";return;}
  part.To=new JsonObject{{"name",g.Name},{"model",g.Model},{"variant",g.Variant},{"mat",Math.Max(0,MaterialFor(part.Slot,g))},{"id",g.Id},{"own",false}};part.On=true;
 }
 void SwapChoice(){
  ImGui.SetNextWindowSize(Pt(430*u,460*u));
  if(!ImGui.BeginPopup("swap15"))return;
  try{
   if(swapPick==null)return;
   Gold("换到哪件"+partNames[swapPick.Slot]);
   if(gearLists==null){Hint("正在读取游戏的装备表，稍等一下");LoadGear();return;}
   if(ImGui.IsWindowAppearing())ImGui.SetKeyboardFocusHere();
   FindBox("swapFind",ref swapQuery,"搜索装备名或编号",W());
   string q=swapQuery.Trim();
   if(swapSeen!=q){swapSeen=q;swapFound=SwapOptions(swapPick,q);}
   if(swapFound.Length==0){Hint("没有找到，换个词试试。已经有模组在用的不会列出来。");return;}
   ImGui.BeginChild("swapItems",Vector2.Zero,false,ImGuiWindowFlags.NoBackground);
   try{
    float h=42*u,line=W();var a=P();
    int from=(int)(ImGui.GetScrollY()/h),to=Math.Min(swapFound.Length,(int)((ImGui.GetScrollY()+ImGui.GetWindowHeight())/h)+1);
    for(int i=from;i<to;i++){
     var g=swapFound[i];var p=a+Pt(0,i*h);
     if(Hit("swapItem"+g.Id,p,Pt(line,h-3*u),out var over)){PickTarget(swapPick,g);ImGui.CloseCurrentPopup();}
     if(over)Rect(p,Pt(line,h-3*u),panel,7*u);
     GameIcon(g.Icon,p+Pt(4*u,3*u),h-9*u);
     string level=g.Level+" 品级";Label(p+Pt(line-Measure(level)-8*u,(h-3*u-F)/2),level,muted,F);
     Label(p+Pt(h+4*u,(h-3*u-F)/2),g.Name,ink,F,false,line-h-Measure(level)-22*u);
    }
    At(a+Pt(0,swapFound.Length*h));ImGui.Dummy(Vector2.One);
   }finally{ImGui.EndChild();}
  }finally{ImGui.EndPopup();}
 }
 Gear[] SwapOptions(SwapPart part,string q){
  var busy=swapUsed.Concat(swapRows.SelectMany(x=>x.Parts).Where(o=>o!=part&&o.On&&o.To!=null).Select(o=>TagOf(o,o.To["model"].GetValue<int>()))).ToHashSet();
  return gearLists.GetValueOrDefault(SlotKind(part.Slot),Array.Empty<Gear>()).Where(g=>g.Plain&&g.Model>0&&(q==""||g.Name.Contains(q,StringComparison.OrdinalIgnoreCase)||g.Id.ToString()==q)&&!busy.Contains(TagOf(part,g.Model))).ToArray();
 }
 void ClearSwap(){swapRows=new();swapMade=new();swapFailed=new();swapOver=null;swapUsed.Clear();}
 void SwapDone(){
  if(swapMade.Count>0){
   Gold("做好了 "+swapMade.Count+" 件");
   if(swapOver==null){
    Hint("新的还没启用。点下面的按钮，会启用新的、停用原版，选项和优先级照搬原版。只改当前合集「"+currentName+"」。");
    if(Primary("启用新的，停用原版"))SwitchOver();
    Same();if(B("先不启用")){swapMade=new();swapFailed=new();Navigate("我的衣柜");return;}
   }else{
    Hint("已经启用新的，原版停用了。穿上表里换到的那件装备就能看到。");
    if(B("换回原版"))SwitchBack();
    Same();if(Primary("完成")){swapMade=new();swapFailed=new();swapOver=null;Navigate("我的衣柜");return;}
   }
   Div();
   const int size=10;Pager("made15",ref swapPage,swapMade.Count,size);
   foreach(var x in swapMade.Skip(swapPage*size).Take(size))Wrap(list.GetValueOrDefault(x.to,x.name));
  }else if(B("返回")){swapFailed=new();return;}
  if(swapFailed.Count==0)return;
  Div();Gold("没换成的");
  foreach(var x in swapFailed.Take(30))Hint(Str(x,"name")+"    "+Str(x,"why"));
  if(swapFailed.Count>30)Hint("还有 "+(swapFailed.Count-30)+" 条");
 }
}
