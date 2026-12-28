using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Dalamud.Bindings.ImGui;

namespace StarBridge;
public sealed partial class Plugin {
 JsonObject conflicts12,duplicates12,vault12;
 int conflictsPage,dupesPage,vaultPage;
 string conflictCollection="",diagGear="",diagRace="",diagKey="";
 Guid scannedCollection;
 ulong scannedActor;
 readonly Dictionary<string,ModState> scanStates=new();
 record ModState(bool On,int Priority,Dictionary<string,List<string>> Options,bool Inherited,bool Temp=false);
 void Clear12(){
  conflicts12=duplicates12=vault12=null;scanStates.Clear();quickOpen=false;
  updateStates.Clear();dressUndo=null;lastDress.Clear();lastEdit=null;clashCheck=quietClash="";diagKey="";previous.Clear();
 }
 (Guid id,string name) ActorCollection(){
  EnsureConnection();
  if(player==null||player.ContentId==0)throw new Exception("请先登录游戏并等待角色出现");
  var a=pi.GetIpcSubscriber<int,(bool,bool,(Guid,string))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(0);
  if(!a.Item1||a.Item3.Item1==Guid.Empty)throw new Exception("无法读取当前角色的合集");
  return a.Item3;
 }
 void CheckActor(Guid id,ulong who){
  if(ActorCollection().id!=id||player.ContentId!=who)throw new Exception("角色或合集已经改变，请重新确认");
 }
 ModState Effective(Guid id,string k){
  var r=pi.GetIpcSubscriber<Guid,string,string,bool,(int,(bool,int,Dictionary<string,List<string>>,bool)?)>("Penumbra.GetCurrentModSettings.V5").InvokeFunc(id,k,"",false);
  if(r.Item1>1)throw new Exception("无法读取 "+k+" 的状态");
  if(!r.Item2.HasValue)return new(false,0,new(),true);
  var s=r.Item2.Value;return new(s.Item1,s.Item2,s.Item3??new(),s.Item4);
 }
 void SetActive(Guid id,string key,bool on){
  var ec=pi.GetIpcSubscriber<Guid,string,string,bool,int>("Penumbra.TrySetMod.V5").InvokeFunc(id,key,"",on);
  if(ec is not (0 or 1))throw new Exception("无法切换 "+key+"，返回码 "+ec);
  checkedStates.Remove(key);InvalidateOrder();
 }
 void Inherit(Guid id,string key){
  var code=pi.GetIpcSubscriber<Guid,string,string,bool,int>("Penumbra.TryInheritMod.V5").InvokeFunc(id,key,"",true);
  if(code is not (0 or 1))throw new Exception("未能还原继承设置 "+key);
  checkedStates.Remove(key);
 }
 void Priority(Guid id,string k,int number){
  var code=pi.GetIpcSubscriber<Guid,string,string,int,int>("Penumbra.TrySetModPriority.V5").InvokeFunc(id,k,"",number);
  if(code is not (0 or 1)||Effective(id,k).Priority!=number)throw new Exception("优先级写入未确认，检查 Penumbra");
 }
 void Accept12(string op,JsonObject r){
  switch(op){
   case "conflict12":conflicts12=r;conflictsPage=0;showIgnored=false;if(quietClash!=""){var fresh=quietClash;quietClash="";TellClash(fresh);return;}break;
   case "dupes12":duplicates12=r;dupesPage=0;break;
   case "vault12":vault12=r;vaultPage=0;break;
   case "lookpic":
    string name=Str(r,"look");
    if(cfg.Dresses.TryGetValue(name,out var set)){cfg.Dresses[name]=set with {Cover=Str(r,"pic")};
     for(int i=0;i<cfg.Diary.Count;i++)if(cfg.Diary[i].Name==name&&cfg.Diary[i].Set==set)cfg.Diary[i]=cfg.Diary[i] with {Set=cfg.Dresses[name]};
     Save();}
    break;
  }
  message=Str(r,"msg");
 }
 readonly Dictionary<string,ModState> updateStates=new();
 Guid updateId;
 ulong updateWho;
 void CaptureVersions(JsonObject request){
  updateStates.Clear();
  if(player==null||player.ContentId==0)return;
  var actor=ActorCollection();updateId=actor.id;updateWho=player.ContentId;
  foreach(var pair in request["decisions"].AsObject()){
   if(Str(pair.Value,"action")!="update")continue;
   var k=Str(pair.Value["item"],"key");var before=Effective(actor.id,k);
   if(!before.Inherited)updateStates[k]=before;
  }
 }
 void RecoverOptions(JsonObject result,ref string msg){
  foreach(var row in Arr(result,"results")){
   string k=Str(row,"updated");
   if(k==""||!updateStates.Remove(k,out var before)||row["mapping"] is not JsonObject groups)continue;
   try{
    CheckActor(updateId,updateWho);
    var after=Effective(updateId,k);
    if(after.On!=before.On||after.Priority!=before.Priority||after.Inherited)throw new Exception("合集设置已变化");
    int missing=0;
    foreach(var (group,chosen) in before.Options){
     if(groups[group] is not JsonObject g||g["options"] is not JsonObject options||chosen.Any(name=>options[name]==null)){missing++;continue;}
     var target=Str(g,"name");var mapped=chosen.Select(name=>options[name].ToString()).ToList();
     if(!after.Options.TryGetValue(target,out var now)){missing++;continue;}
     if(!mapped.ToHashSet().SetEquals(now))Options12(updateId,k,new(){{target,mapped}});
    }
    if(missing>0)msg+=" · 有 "+missing+" 组选项需要核对";
   }catch{msg+=" · 请在 Penumbra 核对角色选项";}
  }
  updateStates.Clear();
 }
 void VersionChoices(JsonObject r,JsonObject changes){
  Gold("发现同款模组   ·   请核对版本");
  Hint("更新前自动备份完整目录。保留星匣封面、标签和可匹配的汉化。尝试按标识继承当前角色合集的直接选项，其他合集请复查。");
  foreach(var pair in changes){
   var v=pair.Value;var k=Str(v,"key");ImGui.PushID("version/"+pair.Key);
   try{
    Wrap(list.GetValueOrDefault(k,k)+"   "+Str(v,"old")+" → "+Str(v,"new"));
    if(Yes(v,"allowed")){
     if(Tab("备份后更新",Str(v,"mode")=="update")){v["mode"]="update";picks.Add(int.Parse(pair.Key));}
     Same();
    }else Hint(Yes(v,"same")?"版本未升高、版本不明确或由其他管理器托管。":"同名同作者但标识不同，不能覆盖。");
    if(Tab("独立安装",Str(v,"mode")=="copy")){v["mode"]="copy";picks.Add(int.Parse(pair.Key));}
    Same();if(B("跳过此项")){v["mode"]="";picks.Remove(int.Parse(pair.Key));}
    if(Str(v,"mode")=="copy")Hint("新副本可能与原模组重叠，请只启用一份。");
   }finally{ImGui.PopID();}
  }
  Div();
 }
 bool AttachDecisions(JsonObject r,JsonObject request){
  if(r["changes"] is not JsonObject changes)return false;
  var obj=new JsonObject();bool update=false;var updating=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var i in picks){
   var k=i.ToString();if(changes[k] is not JsonObject row)continue;
   string mode=Str(row,"mode");
   if(mode is not ("copy" or "update"))throw new Exception("请先在同款模组下选择处理方式，或取消勾选");
   if(mode=="update"){
    if(!updating.Add(Str(row,"key")))throw new Exception("同一件模组只能选一个更新包");
    update=true;
   }
   var raw=row.DeepClone().AsObject();raw.Remove("mode");
   obj[k]=new JsonObject{{"item",raw},{"action",mode}};
  }
  request["decisions"]=obj;return update;
 }
 void ScanConflict(string target){
  if(fitting!=null)throw new Exception("请先恢复或保留当前试穿，再检查实际冲突");
  var c=ActorCollection();var actor=player.ContentId;Sync();
  var r=pi.GetIpcSubscriber<Guid,bool,bool,int,(int,Dictionary<string,(bool,int,Dictionary<string,List<string>>,bool,bool)>)>("Penumbra.GetAllModSettings").InvokeFunc(c.id,false,false,0);
  if(r.Item1>1||r.Item2==null)throw new Exception("无法读取角色选项，请更新 Penumbra");
  scanStates.Clear();scannedActor=actor;scannedCollection=c.id;conflictCollection=c.name;diagKey=target;
  foreach(var (k,s) in r.Item2)if(s.Item1||k==target)scanStates[k]=new(s.Item1,s.Item2,s.Item3??new(),s.Item4,s.Item5);
  if(target!=""&&!scanStates.ContainsKey(target))scanStates[target]=Effective(c.id,target);
  diagGear=diagRace="";
  if(target!=""){
   try{
    var now=ReadEquipment();
    var choices=Arr(detail,"wear").Select(WearTarget).ToList();
    diagGear=choices.Count==0?"没有可比对的装备数据":choices.Any(x=>now.TryGetValue(x.Slot,out var gear)&&gear.Id==x.Id)?"当前装备命中了候选列表，仍需核对体型与款式":"当前未穿列表内装备，可返回详情试穿。共用模型可能有例外";
    diagRace=ActorModel();
   }catch{diagGear="无法比对穿戴，请启用 Glamourer 后再试";}
  }
  conflicts12=null;
  Run("conflict12",new JsonObject{{"target",target},{"states",J(scanStates.ToDictionary(p=>p.Key,p=>new{on=p.Value.On,priority=p.Value.Priority,options=p.Value.Options,temp=p.Value.Temp}))}},Array.Empty<string>());
 }
 void DuplicatePanel(){
  if(Primary("扫描重复模组")){duplicates12=null;Run("dupes12",null,Array.Empty<string>());}
  Same();if(B("查看已移出的目录"))Navigate("版本备份");
  Hint("按配置和文件内容比对，忽略模组显示名、独立标识和时间。移出会影响所有合集，原目录可恢复，不会释放磁盘空间。");
  if(duplicates12==null)return;
  Gold(Str(duplicates12,"msg"));var groups=Arr(duplicates12,"groups");
  if(groups.Count==0)return;
  Pager("dupes",ref dupesPage,groups.Count,1);
  var group=groups[dupesPage].AsArray();
  foreach(var v in group){
   var k=Str(v,"key");var keep=Str(group.First(o=>o!=v),"key");
   ImGui.PushID("dupe:"+k);
   try{
    Div();Gold(list.GetValueOrDefault(k,k)+"   ·   "+Str(v,"mb")+" MB");
    Wrap(k);
    if(B("查看"))Jump(k);
    Same();if(B("移出这份")){
     if(fitting!=null)throw new Exception("请先结束试穿");
     Ask(Related13(k)+"移出 "+k+"，保留 "+keep+"。所有合集中的穿搭和选项都可能受影响，恢复文件不保证恢复 Penumbra 设置。确认？",()=>{
      if(fitting!=null)throw new Exception("请先结束试穿");
      Run("park12",new JsonObject{{"remove",k},{"keep",keep},{"token",Str(v,"token")}},Array.Empty<string>());
     },"移出");
    }
   }finally{ImGui.PopID();}
  }
 }
 void VaultPanel(){
  if(Primary("读取版本备份"))Run("vault12",null,Array.Empty<string>());
  Hint("更新和移出时保留原目录。回退时当前版本也会先备份，之后改过译文或缺少文件都能退回。Penumbra 合集选项请自行备份。");
  if(vault12==null)return;
  if(B("打开备份目录"))OpenDir(Str(vault12,"area"));Same();Gold(Str(vault12,"msg"));
  var rows=Arr(vault12,"vault");
  if(rows.Count>5)Pager("backup12",ref vaultPage,rows.Count,5);
  foreach(var row in rows.Skip(vaultPage*5).Take(5)){
   var k=Str(row,"key");var id=Str(row,"id");
   ImGui.PushID(id);
   try{
    Div();Gold(Str(row,"kind")+" · "+Str(row,"time"));Wrap(k);
    if(B("恢复此目录"))Ask("恢复 "+k+"？这会影响所有合集。请先结束试穿。",()=>{
     if(fitting!=null)throw new Exception("请先结束试穿");
     Run("restore12",new JsonObject{{"box",id},{"key",k}},Array.Empty<string>());
    },"恢复");
   }finally{ImGui.PopID();}
  }
 }
}


