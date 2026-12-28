using System;
using System.Linq;
using System.Numerics;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
namespace StarBridge;
public sealed partial class Plugin {
 record Rule13(ulong Actor,Guid Collection,string Kind,uint Value,string Name);
 record History13(ulong Actor,string Time,string Name,DressSet Set);
 record Probe13(Guid Collection,ulong Actor,Dictionary<byte,Piece> Gear,string Model,JsonObject States,Queue<string> Queue,JsonObject Hit);
 Probe13 probe13;
 JsonObject match13;
 readonly HashSet<byte> roomLocks=new();
 string[] roomKeys,homeKeys;
 string roomQuery="",dayFilter="",eventName="换职业",ruleName="",valueInput="";
 int roomPage,dayPage;
 long poll13,wait13,until13;
 ulong lastActor13;
 uint lastZone13,lastClass13;
 bool lastPose13;
 Rule13 pendingRule;
 static readonly string[] events13={"换职业","进入地图","进入拍照","登录","登录恢复上套"};
 void BeginMatch(){
  if(Busy)throw new Exception("请等待当前任务完成");
  var c=ActorCollection();Sync();var gear=ReadEquipment();var all=All13(c.id).Where(x=>x.Value.on).ToDictionary(x=>x.Key,x=>x.Value);
  var states=J(all.ToDictionary(x=>x.Key,x=>new{priority=x.Value.priority,options=x.Value.options,temp=x.Value.temp})).AsObject();
  probe13=new(c.id,player.ContentId,gear,ActorModel(),states,new Queue<string>(all.Keys),new());
  match13=null;message="正在查找当前穿戴的模组";
 }
 void ProbeTick(){
  var p=probe13;
  if(p==null||Busy||confirm!=null)return;
  if(section!="当前穿搭"){probe13=null;return;}
  for(int i=0;i<6&&p.Queue.TryDequeue(out var k);i++){
   try{
    var data=pi.GetIpcSubscriber<string,string,Dictionary<string,object>>("Penumbra.GetChangedItems.V5").InvokeFunc(k,"");
    if(data==null)continue;
    var ids=data.Values.Where(v=>v?.GetType().FullName=="Penumbra.GameData.Structs.EquipItem").Select(v=>Member(Member(v,"ItemId"),"Id")).OfType<uint>().ToHashSet();
    var names=p.Gear.Values.Where(g=>g.Id>0&&g.Id<=uint.MaxValue&&ids.Contains((uint)g.Id)).Select(g=>partNames[g.Slot]).ToArray();
    if(names.Length>0)p.Hit[k]=J(names);
   }catch{}
  }
  if(p.Queue.Count>0||p.States.Parent!=null)return;
  try{
   CheckActor(p.Collection,p.Actor);
   Run("recognize13",new JsonObject{{"states",p.States},{"items",J(p.Gear.Values.Select(x=>x.Id))},{"race",p.Model},{"ipc",p.Hit}},Array.Empty<string>());
  }catch{probe13=null;throw;}
 }
 void AcceptMatch(JsonObject r){
  var p=probe13;probe13=null;if(p==null||section!="当前穿搭")return;
  CheckActor(p.Collection,p.Actor);
  var gear=ReadEquipment();
  if(p.Gear.Any(x=>!gear.TryGetValue(x.Key,out var piece)||piece!=x.Value))throw new Exception("穿搭已经变化，请重新识别");
  match13=r;
 }
 void Remember13(string name,DressSet set){
  if(player==null||player.ContentId==0)return;
  cfg.Diary.Insert(0,new(player.ContentId,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),name,set));
  if(cfg.Diary.Count>120)cfg.Diary.RemoveRange(120,cfg.Diary.Count-120);
 }
 DateTime month13=new(DateTime.Today.Year,DateTime.Today.Month,1);
 void Month13(){
  if(Mini("上月")&&month13.Year>1)month13=month13.AddMonths(-1);
  Same();Gold(month13.ToString("yyyy 年 MM 月"));Same();
  if(Mini("下月")&&month13.Year<9999)month13=month13.AddMonths(1);
  Same();if(Mini("本月")){month13=new(DateTime.Today.Year,DateTime.Today.Month,1);dayFilter=month13.ToString("yyyy-MM");dayPage=0;}
  Same();if(Mini("全部日期")){dayFilter="";dayPage=0;}
  var days=cfg.Diary.Where(x=>x.Actor==player?.ContentId&&x.Time.Length>=10).GroupBy(x=>x.Time[..10]).ToDictionary(x=>x.Key,x=>x.Count());
  var a=P();float cell=W()/7;float h=34*u;int offset=((int)month13.DayOfWeek+6)%7;int total=DateTime.DaysInMonth(month13.Year,month13.Month);
  for(int i=0;i<7;i++)Label(a+Pt(cell*(i+.5f),13*u),"一二三四五六日"[i].ToString(),muted,F,true);
  for(int i=0;i<total;i++){
   int idx=i+offset;var p=a+Pt(cell*(idx%7),29*u+h*(idx/7));
   string name=month13.AddDays(i).ToString("yyyy-MM-dd");var sz=Pt(cell-4*u,h-4*u);
   bool found=days.TryGetValue(name,out int count);
   if(Hit("cal"+i,p,sz,out var hover)){dayFilter=name==dayFilter?"":name;dayPage=0;}
   Rect(p,sz,hover||dayFilter==name?active:found?panel:bar,5*u);
   Label(p+sz/2,(i+1).ToString(),found?gold:muted,F,true);
   if(found)DL.AddCircleFilled(p+Pt(sz.X-12*u,sz.Y*.5f),3*u,C(teal),12);
   if(hover)ImGui.SetTooltip(name+"  ·  "+count+" 次");
  }
  At(a+Pt(0,40*u+h*((offset+total+6)/7)));
 }
 void DiaryPage(){
  Month13();
  Hint("记录本机最近 120 次保存和切换，按角色分开显示。点击照片可穿回当时的搭配。");
  if(FindBox("date13",ref dayFilter,"搜索日期，例如 12-27，或输入搭配名",W()))dayPage=0;
  var rows=cfg.Diary.Where(x=>x.Actor==player?.ContentId&&(x.Time.Contains(dayFilter)||x.Name.Contains(dayFilter,StringComparison.OrdinalIgnoreCase))).ToArray();
  Pager("day",ref dayPage,rows.Length,6);
  string day="";
  int diaryIndex=0;
  foreach(var entry in rows.Skip(dayPage*6).Take(6)){
   if(day!=entry.Time[..10]){day=entry.Time[..10];Div();Gold(day);}
   ImGui.PushID(diaryIndex++);
   try{
    var p=P();var size=Pt(100*u,64*u);
    bool clicked=Hit("pic",p,size,out var hover);
    ImageBox(DressPic(entry.Set),p,size,7*u);
    At(p+Pt(115*u,0));Wrap(entry.Time.Substring(11,5)+"     "+entry.Name);
    At(p+Pt(115*u,28*u));
    if(B("穿回这套")||clicked){ApplySet(entry.Name,entry.Set);return;}
    Same();if(Mini("移除记录")){cfg.Diary.Remove(entry);Save();return;}
    At(p+Pt(0,73*u));
   }finally{ImGui.PopID();}
  }
 }
 void RoomPage(){
  Hint("点衣服直接穿上，不同部位可以叠着搭。点亮的部位是锁住的，试别的衣服时不会换掉。");
  SlotTabs(roomLocks,"room");
  if(comparing)Gold("现在是试穿前的样子，点「回到试穿」或直接点一件衣服继续");
  else if(fit!=null)foreach(var g in fit.Owners.GroupBy(x=>x.Value))Hint(string.Join(" / ",g.Select(x=>partNames[x.Key]))+"   "+list.GetValueOrDefault(g.Key,g.Key));
  if(OffHint())return;
  Div();
  if(FindBox("room13",ref roomQuery,"搜索衣服、饰品或标签",W())){roomPage=0;roomKeys=null;}
  var items=roomKeys??=cards.Where(k=>Str(k.Value,"cat") is "服装" or "饰品"&&list.ContainsKey(k.Key)&&SearchMatch(k.Key,roomQuery)).Select(k=>k.Key).OrderByDescending(InstalledAt).ToArray();
  if(items.Length==0){Hint(roomQuery==""?"衣柜里还没有能试穿的衣服。":"没有找到匹配的衣服。");FitBar();return;}
  float full=W();
  ImGui.BeginChild("roomCards",Pt(full,Math.Max(190*u,ImGui.GetContentRegionAvail().Y-52*u)),false,ImGuiWindowFlags.NoBackground);
  try{
   float area=full-15*u,gap=12*u;int cols=Math.Clamp((int)(area/(172*u)),2,10);
   float cw=(area-gap*(cols-1))/cols,ch=cw*.68f+34*u;var a=P();
   int lines=(items.Length+cols-1)/cols,first=(int)(ImGui.GetScrollY()/(ch+gap)),last=(int)((ImGui.GetScrollY()+ImGui.GetWindowHeight())/(ch+gap))+1;
   for(int n=first*cols;n<Math.Min(items.Length,last*cols);n++){
    var k=items[n];var p=a+Pt(n%cols*(cw+gap),n/cols*(ch+gap));var s=Pt(cw,ch-34*u);
    bool click=Hit("roomcover"+k,p,Pt(cw,ch),out var over),worn=fit!=null&&fit.Owners.ContainsValue(k);
    ImageBox(Str(cards[k],"pic"),p,s,8*u);
    if(worn||over)Border(p,s,worn?teal:rim,8*u,(worn?2:1.5f)*u);
    if(worn){DL.AddCircleFilled(p+Pt(s.X-20*u,20*u),13*u,C(Col(0x0c0f14,.86f)),24);Star(p+Pt(s.X-20*u,20*u),8*u,teal);}
    Label(p+Pt(2*u,s.Y+7*u),list[k],worn?teal:ink,F*.92f,false,cw-4*u);
    if(over)ImGui.SetTooltip(worn?"正在试穿":"点击试穿 "+list[k]);
    if(click){RequestFit(k,true);break;}
   }
   At(a+Pt(0,lines*(ch+gap)-gap));ImGui.Dummy(Vector2.One);
  }finally{ImGui.EndChild();}
  Gap(2*u);FitBar();
 }
 string LastSet13(ulong actor,Guid old)=>cfg.LastSet.GetValueOrDefault(actor.ToString())??cfg.LastSet.GetValueOrDefault(actor+"|"+old)??cfg.LastSet.FirstOrDefault(x=>x.Key.StartsWith(actor+"|")).Value??"";
 void RulesPage(){
  if(Switch("启用自动换装（默认关闭）",ref cfg.Auto13)){pendingRule=null;Save();}
  Hint("按角色保存规则。触发后等 3 秒再换，战斗和过场时先等着，等太久就跳过。正在试穿也会直接换上。请避开其他换装插件的自动规则。");
  if(player==null||player.ContentId==0||client13==null){Hint("进入游戏后可以录入职业、地图和登录规则。");return;}
  var zone=(uint)client13.TerritoryType;var job=player.ClassJob.RowId;
  Gold("地图 "+zone+"   /   职业 "+job);
  foreach(var e in events13){
   if(e!=events13[0])Same();
   if(Tab(e,eventName==e)){eventName=e;valueInput="";}
  }
  uint value=0;
  if(eventName is "换职业" or "进入地图"){
   if(valueInput=="")valueInput=(eventName=="换职业"?job:zone).ToString();
   Hint("默认使用当前编号，可自行填写另一地图或职业编号。");
   Edit("ruleid",ref valueInput,150*u,8);uint.TryParse(valueInput,out value);
  }
  if(eventName!="登录恢复上套"){
   var names=cfg.Dresses.Keys.ToArray();
   if(names.Length==0){Hint("请先保存一套搭配");return;}
   if(!names.Contains(ruleName))ruleName=names[0];
   MenuChoice("ruleLook",ref ruleName,names,W());
  }
  if(Primary("保存规则")){
   if((eventName is "换职业" or "进入地图")&&value==0)throw new Exception("请输入有效编号");
   var kind=eventName;var actor=player.ContentId;var name=kind=="登录恢复上套"?"上次穿搭":ruleName;
   Ask("保存 "+kind+" "+value+" → "+name+"？会替换同条件的规则。",()=>{
    if(player.ContentId!=actor)throw new Exception("角色已切换，请重新保存");
    cfg.AutoRules.RemoveAll(r=>r.Actor==actor&&((r.Kind==kind&&r.Value==value)||(r.Kind.StartsWith("登录")&&kind.StartsWith("登录"))));
    cfg.AutoRules.Add(new(actor,Guid.Empty,kind,value,name));pendingRule=null;Save();
   });
  }
  Div();
  foreach(var rule in cfg.AutoRules.Where(r=>r.Actor==player.ContentId).ToArray()){
   if(Mini("移除##"+rule.Kind+rule.Value)){cfg.AutoRules.Remove(rule);pendingRule=null;Save();}
   Same();Wrap(rule.Kind+(rule.Value>0?" "+rule.Value:"")+" → "+rule.Name);
  }
 }
 void Tick13(){
  ProbeTick();long now=Environment.TickCount64;
  if(now<poll13)return;poll13=now+750;
  ulong actor=player?.ContentId??0;
  if(!connected||actor==0){lastActor13=0;pendingRule=null;return;}
  if(now>=checked13&&(cfg.Track13||opened&&section=="首页")){
   checked13=now+60000;
   try{
    var all=All13(ActorCollection().id);enabledCount=all.Count(x=>x.Value.on);
    if(cfg.Track13){
     var epoch=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
     foreach(var k in list.Keys)cfg.Used.TryAdd(TrackKey(k),epoch);
     foreach(var kv in all){
      string key=TrackKey(kv.Key);
      if(!cfg.Used.TryGetValue(key,out var prior)||kv.Value.on&&epoch-prior>=86400)cfg.Used[key]=epoch;
     }
    }
   }catch{enabledCount=-1;}
  }
  if(client13==null||!client13.IsLoggedIn){lastActor13=0;pendingRule=null;return;}
  uint job=player.ClassJob.RowId;uint zone=client13.TerritoryType;bool pose=client13.IsGPosing;
  if(zone==0||job==0)return;
  if(cfg.Auto13){
   var kind=lastActor13!=actor?"登录":pose&&!lastPose13?"进入拍照":zone!=lastZone13?"进入地图":job!=lastClass13?"换职业":"";
   if(kind!=""){
    var rule=cfg.AutoRules.LastOrDefault(r=>r.Actor==actor&&(r.Kind==kind||kind=="登录"&&r.Kind=="登录恢复上套")&&r.Value==(kind=="进入地图"?zone:kind=="换职业"?job:0));
    if(rule!=null){pendingRule=rule;wait13=now+3000;until13=now+30000;}
   }
  }
  lastActor13=actor;lastZone13=zone;lastClass13=job;lastPose13=pose;
  var action=pendingRule;if(action==null)return;
  if(!cfg.Auto13||now>until13||action.Actor!=actor||action.Kind=="进入拍照"&&!pose||action.Kind=="换职业"&&action.Value!=job||action.Kind=="进入地图"&&action.Value!=zone){pendingRule=null;return;}
  if(now<wait13||Busy||shot!=null||confirm!=null)return;
  if(condition13==null||condition13[ConditionFlag.InCombat]||condition13[ConditionFlag.BetweenAreas]||condition13[ConditionFlag.BetweenAreas51]||condition13[ConditionFlag.WatchingCutscene]||condition13[ConditionFlag.WatchingCutscene78])return;
  pendingRule=null;
  try{
   string name=action.Kind=="登录恢复上套"?LastSet13(actor,action.Collection):action.Name;
   if(!cfg.Dresses.ContainsKey(name))throw new Exception("找不到对应搭配，请检查自动换装设置");
   Dress(name);
  }catch(Exception e){Notice("自动换装已跳过 · "+e.Message);}
 }
}
