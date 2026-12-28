using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
namespace StarBridge;
// Conflicts by Penumbra's own rule: only enabled mods and chosen options, the higher priority wins.
public sealed partial class Plugin {
 sealed record ClashEdit(Guid Id,ulong Actor,string Key,ModState Before,ModState After,string Text);
 ClashEdit lastEdit;
 string quietClash="",clashCheck="",wantSource="";
 long clashAt;
 bool showIgnored;
 static string ClashKey(JsonNode group)=>Str(group,"kind")+"|"+string.Join("|",Arr(group,"items").Select(x=>Str(x,"key")).OrderBy(x=>x,StringComparer.Ordinal));
 List<JsonNode> OpenClashes()=>Arr(conflicts12,"groups").Where(g=>!cfg.IgnoredClash.Contains(ClashKey(g))).ToList();
 void EditMod(string k,string text,Action act){
  var id=scannedCollection;var who=scannedActor;CheckActor(id,who);
  if(fitting!=null||room!=null)throw new Exception("请先结束试穿");
  if(scanStates.TryGetValue(k,out var seen)&&seen.Temp)throw new Exception("别的插件正在临时控制这个模组，请先在 Penumbra 里关掉");
  var before=Effective(id,k);act();
  lastEdit=new(id,who,k,before,Effective(id,k),text);
  InvalidateOrder();checkedStates.Remove(k);Redraw(false,true);Notice(text,false);ScanConflict(diagKey);
 }
 void Prefer(JsonArray items,string k){
  var id=scannedCollection;
  // Read the live numbers, the page may be a moment old.
  int top=items.Select(v=>Str(v,"key")).Where(x=>x!=k).Select(x=>Effective(id,x)).Where(s=>s.On).Select(s=>s.Priority).DefaultIfEmpty(0).Max();
  if(top==int.MaxValue)throw new Exception("已经是最高优先级了，请先把别的模组调低");
  EditMod(k,"「"+list.GetValueOrDefault(k,k)+"」的优先级已调到 "+(top+1),()=>Priority(id,k,top+1));
 }
 void UndoClash(){
  var e=lastEdit;CheckActor(e.Id,e.Actor);
  if(!SameMod(Effective(e.Id,e.Key),e.After))throw new Exception("后来又改过设置，请在 Penumbra 里核对");
  if(e.Before.Inherited)Inherit(e.Id,e.Key);
  else{
   if(e.Before.On!=e.After.On)SetActive(e.Id,e.Key,e.Before.On);
   if(e.Before.Priority!=e.After.Priority)Priority(e.Id,e.Key,e.Before.Priority);
   var changed=e.Before.Options.Where(o=>!e.After.Options.TryGetValue(o.Key,out var now)||!now.ToHashSet().SetEquals(o.Value)).ToDictionary(o=>o.Key,o=>o.Value);
   if(changed.Count>0)Options12(e.Id,e.Key,changed);
  }
  lastEdit=null;InvalidateOrder();Redraw(false,true);Notice("已撤销，恢复成改之前的样子",false);ScanConflict(diagKey);
 }
 // ---- tell the user once when a new mod collides ----
 void WatchClash(string k){clashCheck=k;clashAt=Environment.TickCount64+2500;}
 bool ClashTick(){
  if(clashCheck==""||Environment.TickCount64<clashAt)return false;
  string k=clashCheck;clashCheck="";
  if(!cfg.ClashAlert||!recentlySeen.Contains(k)||!list.ContainsKey(k)||fitting!=null||room!=null||player==null||player.ContentId==0)return false;
  try{quietClash=k;ScanConflict(k);return true;}
  catch(Exception e){quietClash="";log.Debug(e,"新模组冲突检查");return false;}
 }
 void TellClash(string k){
  var others=OpenClashes().SelectMany(g=>Arr(g,"items")).Select(x=>Str(x,"key")).Where(x=>x!=k).Distinct().ToArray();
  if(others.Length==0)return;
  Alert(new Receipt{Kind="clash",Folder=k,Name=list.GetValueOrDefault(k,k),Title="和 "+others.Length+" 个模组撞了",Pic=Str(cards.GetValueOrDefault(k),"pic"),
   Detail="改了同样的东西，只会显示其中一个",Context=string.Join("、",others.Take(3).Select(x=>Brief(list.GetValueOrDefault(x,x),18)))});
 }
 void ConflictPanel(){
  if(Primary("检查现在的冲突"))ScanConflict("");
  Same();if(B("重绘自己"))Redraw(false);
  if(lastEdit!=null){Same();if(B("撤销上一步"))UndoClash();if(ImGui.IsItemHovered())ImGui.SetTooltip(lastEdit.Text);}
  if(!connected){Wrap("请检查 Penumbra 是否启用，模组目录是否可访问。");return;}
  Hint("两个启用的模组改了同一个东西，就算冲突。优先级数字大的生效，和 Penumbra 一样。");
  if(Switch("启用刚装的模组时，有冲突就提醒我",ref cfg.ClashAlert))Save();
  if(conflicts12==null)return;
  var target=Str(conflicts12,"target");
  Gold("合集   "+conflictCollection+"    ·    "+Str(conflicts12,"msg"));
  if(target!=""&&scanStates.ContainsKey(target))ClashTarget(target);
  var open=OpenClashes();int hidden=Arr(conflicts12,"groups").Count-open.Count;
  if(hidden>0){if(B(showIgnored?"收起不再提醒的":"不再提醒的  "+hidden+" 组")){showIgnored=!showIgnored;conflictsPage=0;}}
  var groups=showIgnored?Arr(conflicts12,"groups").ToList():open;
  if(groups.Count==0){Div();Wrap(target==""?"没有冲突。":"没有别的模组盖住它。还是不对的话，点「重绘自己」，或看看作者说明里要不要装前置模组。");return;}
  if(groups.Count>3)Pager("active12",ref conflictsPage,groups.Count,3);else conflictsPage=0;
  foreach(var group in groups.Skip(conflictsPage*3).Take(3))if(ClashGroup(group))return;
 }
 void ClashTarget(string target){
  var id=scannedCollection;var who=scannedActor;var state=scanStates[target];
  Div();Gold(list.GetValueOrDefault(target,target));
  Wrap(state.On?"已在角色合集中启用":"还没在角色合集中启用，请先开启。");
  if(!state.On&&B("在角色合集中启用"))Ask("启用到「"+conflictCollection+"」？同合集角色也会生效。",()=>{CheckActor(id,who);SetActive(id,target,true);ScanConflict(target);});
  Wrap(diagGear);
  var models=Arr(conflicts12,"models").Select(x=>x.ToString()).ToList();
  Hint(models.Count==0||diagRace==""?"种族与性别无法可靠判断，请对照作者说明。":models.Contains(diagRace)?"有适合你当前种族和性别的模型。":"没找到你当前种族和性别的专用模型，可能用的是共用模型，请看作者说明。");
  int count=(int)Num(conflicts12,"absentCount");
  if(count>0){
   Gold("当前选项缺少 "+count+" 个文件");
   foreach(var rel in Arr(conflicts12,"absent").Take(3))Wrap(rel.ToString());
   if(B("进入体检查找原包")){Navigate("模组体检");Run("health",null,Array.Empty<string>());}
  }else Hint("文件都在，没有缺。");
  if(B("返回详情试穿"))Inspect(target);Same();if(B("在 Penumbra 中查看"))Jump(target);
 }
 // True when something changed and the rest of the page is out of date.
 bool ClashGroup(JsonNode group){
  var items=Arr(group,"items");string kind=Str(group,"kind"),mark=ClashKey(group);
  var states=items.Select(x=>scanStates.GetValueOrDefault(Str(x,"key"))).ToArray();if(states.Any(s=>s==null))return false;
  int max=states.Max(s=>s.Priority);bool tied=states.Count(s=>s.Priority==max)>1,ignored=cfg.IgnoredClash.Contains(mark);
  var parts=Arr(group,"parts");var id=scannedCollection;
  ImGui.PushID(mark);
  try{
   Div();
   Gold(kind=="body"?"身体、皮肤、纹身、脸部":kind=="gear"?"衣服首饰   ·   "+string.Join(" / ",parts.Take(3).Select(x=>Str(x,"name")))+(parts.Count>3?" 等 "+parts.Count+" 处":""):"其他资源");
   if(ImGui.IsItemHovered())ImGui.SetTooltip("一共 "+Str(group,"count")+" 个相同的文件，例如\n"+Str(group,"path"));
   Hint(tied?"优先级一样高，谁生效说不准。选一个让它生效就行。":kind=="gear"?"同一件装备只能显示一个。不想要的停用，两个都想要就把其中一个换到别的装备上。":"数字大的盖住数字小的。贴图类的叠着用很正常，看着没问题就不用管。");
   foreach(var row in items){
    string k=Str(row,"key"),name=list.GetValueOrDefault(k,k);var state=scanStates[k];bool top=state.Priority==max&&!tied;
    ImGui.PushID(k);
    try{
     var p=P();float w=W();
     Rect(p,Pt(w,40*u),top?active:panel,8*u);
     string word=top?"现在生效":state.Priority==max?"说不准":"被盖住";
     Label(p+Pt(12*u,(40*u-F)/2),word,top?good:state.Priority==max?gold:muted,F,false,0,top);
     Label(p+Pt(92*u,(40*u-F)/2),name+(state.Temp?"（临时）":""),ink,F,false,w-240*u);
     Label(p+Pt(w-136*u,(40*u-F)/2),"优先级",muted,F);
     At(p+Pt(w-78*u,2*u));ImGui.SetNextItemWidth(68*u);
     int number=clashEdit==mark+k?clashNumber:state.Priority;
     ImGui.InputInt("##priority",ref number,0,0);
     if(ImGui.IsItemDeactivatedAfterEdit()&&number!=state.Priority){clashEdit="";EditMod(k,"「"+name+"」的优先级已改为 "+number,()=>Priority(id,k,number));return true;}
     if(ImGui.IsItemActive()){clashEdit=mark+k;clashNumber=number;}else if(clashEdit==mark+k)clashEdit="";
     At(p+Pt(0,46*u));
     bool first=true;void Next(){if(!first)Same();first=false;}
     if(!top){Next();if(B("让这个生效")){Prefer(items,k);return true;}}
     if(kind=="gear"){
      Next();if(B("停用")){EditMod(k,"已停用「"+name+"」",()=>SetActive(id,k,false));return true;}
      Next();if(B("换到别的装备")){wantSource=parts.Count>0?Str(parts[0],"key"):"";Inspect(k,true);return true;}
      if(ImGui.IsItemHovered())ImGui.SetTooltip("另做一份副本换到没人用的装备上，原来的模组不动");
     }
     var options=Arr(row,"options");
     if(options.Count is >0 and <=3&&options.All(o=>Yes(o,"multi"))){
      Next();if(B("只关掉选项「"+Brief(string.Join("、",options.Select(o=>Str(o,"option"))),24)+"」")){
       EditMod(k,"已关掉「"+name+"」的冲突选项",()=>{
        var live=Effective(id,k).Options;
        foreach(var g in options.GroupBy(o=>Str(o,"group"))){
         var gone=g.Select(o=>Str(o,"option")).ToHashSet();
         Options12(id,k,new(){{g.Key,(live.GetValueOrDefault(g.Key)??new()).Where(x=>!gone.Contains(x)).ToList()}});
        }
       });return true;
      }
     }else if(options.Count>0){
      Next();if(B("去换选项")){detailFor=k;detailTab=0;Inspect(k);return true;}
      if(ImGui.IsItemHovered())ImGui.SetTooltip("冲突只来自这些选项："+Brief(string.Join("、",options.Select(o=>Str(o,"group")+" → "+Str(o,"option"))),160));
     }
     Next();if(B("在 Penumbra 看"))Jump(k);
    }finally{ImGui.PopID();}
   }
   if(B(ignored?"恢复提醒":"这样没事，别再提醒")){
    if(!cfg.IgnoredClash.Remove(mark))cfg.IgnoredClash.Add(mark);Save();return true;
   }
  }finally{ImGui.PopID();}
  return false;
 }
 string clashEdit="";
 int clashNumber;
}
