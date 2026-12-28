using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Dalamud.Bindings.ImGui;
namespace StarBridge;
// One set of rules for trying on and changing outfits, whichever page it starts from.
// Everything here goes through Glamourer. Penumbra is only read, never changed.
// The record below exists for undo and restore. It never blocks another action: the last action wins.
public sealed partial class Plugin {
 sealed record FitStep(string Mod,List<(Piece from,Piece to)> Moved,Dictionary<byte,Piece> Before,Dictionary<byte,Piece> After,Dictionary<byte,string> Owners,string Last);
 sealed class FitRun {
  public ulong Actor;
  // What each slot held before this round, what it was given, and which mod it was tried for.
  public Dictionary<byte,Piece> Before=new(),After=new();
  public Dictionary<byte,string> Owners=new();
  public List<FitStep> Steps=new();
  public string Last="";
 }
 FitRun fit;
 bool comparing,fitShut;
 string fitNote="";
 string[] offMods=Array.Empty<string>();
 long offNext;
 void DropFit(){fit=null;comparing=false;fitNote="";offMods=Array.Empty<string>();}
 void SameActor(){
  ulong id=player?.ContentId??0;
  if(id==0)throw new Exception("请先登录角色");
  if(fit!=null&&fit.Actor!=id)DropFit();
 }
 // Wears the pieces that differ. If one fails, the ones before it are put back.
 List<(Piece from,Piece to)> WearAll(IEnumerable<Piece> pieces,Dictionary<byte,Piece> now){
  var done=new List<(Piece from,Piece to)>();
  try{
   foreach(var piece in pieces){
    if(!now.TryGetValue(piece.Slot,out var cur))throw new Exception("还读不到"+partNames[piece.Slot]+"，等角色加载完再试");
    if(cur==piece)continue;
    Wear(piece);done.Add((cur,piece));
   }
  }catch{
   foreach(var d in Enumerable.Reverse(done))try{Wear(d.from);}catch(Exception e){log.Error(e,"换回 "+partNames[d.from.Slot]);}
   throw;
  }
  if(done.Count==0)return done;
  // Keep what Glamourer really stored, otherwise a later undo would take it for a manual change.
  Dictionary<byte,Piece> real;
  try{real=ReadEquipment();}catch{return done;}
  return done.Select(d=>(d.from,real.TryGetValue(d.to.Slot,out var r)&&r.Id==d.to.Id?r:d.to)).ToList();
 }
 void Record(string mod,List<(Piece from,Piece to)> moved){
  fit??=new FitRun{Actor=player.ContentId};
  fitShut=false;offNext=0;
  var step=new FitStep(mod,moved,new(fit.Before),new(fit.After),new(fit.Owners),fit.Last);
  if(mod!="")fit.Last=mod;
  if(moved.Count==0)return;
  foreach(var (from,to) in moved){
   if(!fit.After.TryGetValue(from.Slot,out var past)||past!=from)fit.Before[from.Slot]=from;
   fit.After[from.Slot]=to;
   if(mod!="")fit.Owners[from.Slot]=mod;
  }
  fit.Steps.Add(step);if(fit.Steps.Count>60)fit.Steps.RemoveAt(0);
 }
 void TryOn(string k,IEnumerable<Piece> pieces,bool locked=false,bool dye=false){
  SameActor();if(comparing)Compare(false);
  var wish=pieces.Where(p=>!locked||!roomLocks.Contains(p.Slot)).GroupBy(p=>p.Slot).Select(g=>g.First()).ToArray();
  if(wish.Length==0){message="这些部位都锁住了，先解锁再试";return;}
  var now=ReadEquipment();
  var next=wish.Select(p=>{
   if(dye||!now.TryGetValue(p.Slot,out var cur))return p;
   // Dyes picked during this round stay when another item of the same slot is tried.
   bool mine=fit!=null&&fit.After.TryGetValue(p.Slot,out var past)&&past==cur;
   return cfg.WipeDye&&!mine&&cur.Id!=p.Id?p:cur with{Id=p.Id};
  }).ToArray();
  var moved=WearAll(next,now);Record(k,moved);
  MarkUsed(k);cfg.RecentFits.Remove(k);cfg.RecentFits.Insert(0,k);
  if(cfg.RecentFits.Count>50)cfg.RecentFits.RemoveAt(50);
  Save();fitNote="";
  message=(moved.Count==0?"已经穿着了  ":"已穿上  ")+list.GetValueOrDefault(k,k);
 }
 // From a cover: one item for each slot the mod changes.
 void RequestFit(string k,bool locked=false){
  EnsureConnection();
  var wear=PenumbraWear(k);
  if(wear.Count==0){message="这个模组没有改装备，没法试穿  "+list.GetValueOrDefault(k,k);return;}
  var now=ReadEquipment();
  TryOn(k,wear.Select(WearTarget).GroupBy(p=>p.Slot).Select(g=>g.FirstOrDefault(p=>now.TryGetValue(p.Slot,out var cur)&&cur.Id==p.Id)??g.First()),locked);
 }
 void UndoFit(){
  SameActor();if(fit==null||fit.Steps.Count==0){message="没有可以撤销的试穿";return;}
  if(comparing)Compare(false);
  var step=fit.Steps[^1];var now=ReadEquipment();
  WearAll(step.Moved.Where(m=>now.TryGetValue(m.to.Slot,out var cur)&&cur==m.to).Select(m=>m.from),now);
  fit.Steps.RemoveAt(fit.Steps.Count-1);
  fit.Before=step.Before;fit.After=step.After;fit.Owners=step.Owners;fit.Last=step.Last;offNext=0;
  if(fit.Steps.Count==0&&fit.After.Count==0)DropFit();
  message="已撤销上一步";
 }
 void RestoreFit(){
  SameActor();if(fit==null)return;
  if(!comparing){
   var now=ReadEquipment();
   WearAll(fit.After.Where(x=>now.TryGetValue(x.Key,out var cur)&&cur==x.Value).Select(x=>fit.Before[x.Key]).ToArray(),now);
  }
  DropFit();message="已恢复原样，手动换过的部位没有动";
 }
 void Compare(bool original){
  SameActor();if(fit==null||original==comparing)return;
  var now=ReadEquipment();var wear=new List<Piece>();
  foreach(var (slot,after) in fit.After.ToArray()){
   var before=fit.Before[slot];var from=original?after:before;var to=original?before:after;
   if(!now.TryGetValue(slot,out var cur))throw new Exception("还读不到角色，稍后再试");
   if(cur==from)wear.Add(to);
   // Changed by hand in the meantime: that slot is no longer ours.
   else if(cur!=to){fit.After.Remove(slot);fit.Before.Remove(slot);fit.Owners.Remove(slot);}
  }
  WearAll(wear,now);comparing=original;
  message=original?"现在是试穿前的样子":"回到试穿的样子";
 }
 void AdjacentFit(int offset){
  if(fit==null||fit.Last=="")return;
  string last=fit.Last;
  var all=list.Keys.Where(k=>Arr(cards.GetValueOrDefault(k),"models").Count>0).OrderByDescending(InstalledAt).ToList();
  int at=all.IndexOf(last);
  if(at<0||all.Count<2){message="没有别的可以试了";return;}
  // Take the current one off first, together with the dyes put on it.
  while(fit!=null&&fit.Steps.Count>0){
   string mod=fit.Steps[^1].Mod;
   if(mod!=""&&mod!=last)break;
   UndoFit();if(mod==last)break;
  }
  RequestFit(all[(at+all.Count+offset)%all.Count],InRoom);
 }
 bool InRoom=>opened&&!folded&&section=="试衣间";
 // These pages carry the undo and restore row themselves.
 bool OwnBar=>opened&&!folded&&section is "试衣间" or "我的精选" or "当前穿搭";
 void FitTick(){
  ulong id=player?.ContentId??0;
  if(fit!=null&&id!=0&&fit.Actor!=id)DropFit();
  if(fit==null||Environment.TickCount64<offNext)return;
  offNext=Environment.TickCount64+1500;
  try{
   var who=CharacterCollection();
   offMods=fit.Owners.Values.Append(fit.Last).Distinct().Where(k=>list.ContainsKey(k)&&!Effective(who,k).On).ToArray();
  }catch{offMods=Array.Empty<string>();}
 }
 // Says that a mod is off and leads to its settings. Turning it on stays the player's choice.
 bool OffHint(){
  if(fit==null||offMods.Length==0||OffAsking)return false;
  string k=offMods[0];
  Wrap("「"+Brief(list.GetValueOrDefault(k,k),24)+"」还没开启，现在看到的是原版装备。"+(offMods.Length>1?"另外还有 "+(offMods.Length-1)+" 个。":""));
  if(!B("去模组设置开启"))return false;
  OpenModSettings(k);return true;
 }
 void FitBar(){
  // Act after the row is drawn, an error in between would leave the page greyed out.
  Action go=null;
  ImGui.BeginDisabled(fit==null||fit.Steps.Count==0);if(B("撤销上一步"))go=UndoFit;ImGui.EndDisabled();
  Same();ImGui.BeginDisabled(fit==null||fit.After.Count==0);
  if(B("恢复原样"))go=RestoreFit;
  Same();if(B(comparing?"回到试穿":"前后对比"))go=()=>Compare(!comparing);
  ImGui.EndDisabled();
  Same();if(Primary("保存为搭配"))go=OpenSave;
  go?.Invoke();
 }
 void FittingWindow(){
  bool open=true;
  ImGui.SetNextWindowSize(Pt(372*u,0),ImGuiCond.Always);
  ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,Pt(17*u,14*u));
  bool visible=ImGui.Begin("星匣  ·  试穿###star11Trial",ref open,ImGuiWindowFlags.AlwaysAutoResize|ImGuiWindowFlags.NoCollapse|Under);
  try{
   if(!visible)return;
   string k=fit.Last;
   if(k!="")Gold(list.GetValueOrDefault(k,k));
   if(fitNote!="")Wrap(fitNote);
   if(OffHint())return;
   if(k!=""&&list.ContainsKey(k)){
    if(B("上一件")){AdjacentFit(-1);return;}
    Same();if(B("下一件")){AdjacentFit(1);return;}
    Same();if(B(cfg.Favorites.Contains(k)?"取消收藏":"收藏"))FlipFav(k);
    Same();if(B("重绘"))Redraw(false);
    if(focus==k&&!Busy){if(B("拍下来做模组封面")){Show();Navigate("模组详情");BeginPhoto(k);return;}}
    CoatHint(k);
   }
   if(!comparing)DyePanel();
   if(fit!=null&&!OwnBar)FitBar();
   Hint("关掉这个小窗，衣服还穿着。");
  }catch(Exception e){fitNote=e.Message;Fail(e.Message);}
  finally{ImGui.End();ImGui.PopStyleVar();if(!open)fitShut=true;}
 }
 void FitPanel(string k){
  var wear=Arr(detail,"wear");
  if(wear.Count==0){
   if(Str(detail,"cat") is "服装" or "饰品"||fitNote!=""){
    Div();Hint(fitNote!=""?fitNote:"没认出可以试穿的装备，请在 Penumbra 查看改动项。");
   }
   return;
  }
  FitBar();
  if(OffHint())return;
  Div();Gold((fromPenumbra?"这个模组替换的原版装备":"按共用模型找到的候选装备")+"   ·   "+wear.Count+" 件");
  Hint(fromPenumbra?"点一下就穿上，同部位直接换掉，别的部位不动。没开启的选项也列在里面。":"点一下就穿上。共用模型的装备可能只有部分款式生效。");
  if(fitNote!="")Wrap(fitNote);
  var groups=wear.GroupBy(row=>byte.Parse(Str(row,"slot"))).OrderBy(g=>g.Key).ToArray();
  bool Trying(JsonNode row){var t=WearTarget(row);return !comparing&&fit!=null&&fit.After.TryGetValue(t.Slot,out var on)&&on.Id==t.Id;}
  if(groups.Length>1){
   if(Primary("整套试穿"))TryOn(k,groups.Select(g=>WearTarget(g.FirstOrDefault(Trying)??g.First())).ToArray());
   Same();Hint("同部位优先用已试穿的款式，其余取第一件。");
  }
  Hint("只喜欢其中一件？点它右边的「收藏单件」，收进「我的精选」随意搭配。");
  if(Check("收藏时连染色一起记住",ref cfg.PickDye))Save();
  Same();if(Check("收藏时自动拍照",ref cfg.PickShot))SetAutoShot(cfg.PickShot);
  if(wear.Count>8&&FindBox("wearQuery",ref wearSearch,"按装备名、部位或编号搜索",W()))wearPage=0;
  var rows=Folded(groups.SelectMany(g=>g),row=>Str(row,"look")==""?"":Str(row,"slot")+":"+Str(row,"look"),Trying,wearSearch==""?null:row=>
    Str(row,"name").Contains(wearSearch,StringComparison.OrdinalIgnoreCase)||
    Str(row,"part").Contains(wearSearch)||Str(row,"id").Contains(wearSearch),openLooks).ToArray();
  if(rows.Length==0){Hint("没有匹配的装备。");return;}
  if(rows.Length>8)Pager("wearList",ref wearPage,rows.Length,8);
  else wearPage=0;
  foreach(var row in rows.Skip(wearPage*8).Take(8)){
   var target=WearTarget(row.Row);bool on=Trying(row.Row);string name=Str(row.Row,"name");
   int act=FoldLine("wear/"+target.Slot+"/"+target.Id+(row.Child?"/c":""),row,Str(row.Row,"part"),name,on?"试穿中":"试穿",name+"  #"+target.Id,on,"Shirt",FindPick(k,target.Slot,target.Id)!=null);
   if(act==3){FlipPick(k,target.Slot,target.Id,name,Str(row.Row,"look"));return;}
   if(act==1)TryOn(k,new[]{target});
   if(act!=0)return;
  }
 }
 // ---- saving an outfit, in a small window on top of whatever page is open ----
 bool saveOpen,saveAll=true,saveDye=true,saveFocus;
 string saveName="",saveTags="",saveOver="",saveNote="";
 readonly HashSet<byte> saveSlots=new();
 void OpenSave(){
  saveOpen=saveAll=saveDye=saveFocus=true;saveName=saveTags=saveOver=saveNote="";
  saveSlots.Clear();saveSlots.UnionWith(partNames.Keys);
 }
 void SlotTabs(HashSet<byte> chosen,string id){
  int count=0;float left=W();
  foreach(var (slot,name) in partNames){
   float need=Measure(name)+37*u;
   if(count++>0&&left>need)Same();else left=W();
   left-=need;
   if(Tab(name+"##"+id+slot,chosen.Contains(slot))&&!chosen.Remove(slot))chosen.Add(slot);
  }
 }
 void SaveWindow(){
  var view=ImGui.GetMainViewport();
  ImGui.SetNextWindowPos(view.WorkPos+view.WorkSize/2,ImGuiCond.Appearing,Pt(.5f,.5f));
  ImGui.SetNextWindowSize(Pt(470*u,0),ImGuiCond.Always);
  ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,Pt(20*u,17*u));
  bool visible=ImGui.Begin("保存当前搭配###star14Save",ref saveOpen,ImGuiWindowFlags.AlwaysAutoResize|ImGuiWindowFlags.NoCollapse|ImGuiWindowFlags.NoSavedSettings);
  try{
   if(!visible)return;
   if(saveFocus){ImGui.SetWindowFocus();ImGui.SetKeyboardFocusHere();saveFocus=false;}
   ImGui.SetNextItemWidth(W());
   if(ImGui.InputTextWithHint("##saveName","搭配名称",ref saveName,60)){saveOver="";saveNote="";}
   ImGui.SetNextItemWidth(W());
   ImGui.InputTextWithHint("##saveTags","分类或标签，用逗号隔开，可以不填",ref saveTags,120);
   Gap(3*u);
   if(Tab("全部装备##save",saveAll))saveAll=true;
   Same();if(Tab("自定义选择##save",!saveAll))saveAll=false;
   if(!saveAll)SlotTabs(saveSlots,"save");
   ImGui.Checkbox("保存装备染色",ref saveDye);
   if(saveNote!="")Gold(saveNote);
   Gap(3*u);
   bool shoot=Primary("保存并拍摄封面");
   Same();bool plain=B("直接保存");
   Same();if(B("取消"))saveOpen=false;
   if(shoot||plain)SaveNow(shoot);
  }catch(Exception e){saveNote=e.Message;}
  finally{ImGui.End();ImGui.PopStyleVar();}
 }
 void SaveNow(bool shoot){
  string name=saveName.Trim();
  if(name=="")throw new Exception("先起个名字");
  if(!saveAll&&saveSlots.Count==0)throw new Exception("至少选一个部位");
  if(cfg.Dresses.ContainsKey(name)&&saveOver!=name){saveOver=name;saveNote="已经有同名的搭配，再点一次就覆盖";return;}
  StoreDress(name,saveAll?null:saveSlots,saveDye,saveTags);
  saveOpen=false;
  if(shoot)try{BeginLookPhoto(name);}catch(Exception e){message="搭配已保存。封面稍后在搭配方案里拍  "+e.Message;}
 }
}
