using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dalamud.Bindings.ImGui;
namespace StarBridge;
// The options Penumbra shows for a mod. The structure comes from the mod's own meta.json,
// the values are read from and written to Penumbra, so both windows always agree.
public sealed partial class Plugin {
 class SetNode {
  public string Id="",Name="",Show="",About="";
  public bool Hide;
  public JsonNode Condition;
  public readonly List<SetGroup> Children=new();
 }
 sealed class SetGroup:SetNode {
  public bool Single,Bare,Closed;
  public int Page;
  public ulong Default;
  public string Parent="";
  public readonly List<SetNode> Options=new();
 }
 readonly List<SetGroup> setRoots=new(),setGroups=new();
 readonly Dictionary<string,(SetGroup group,SetNode option)> setIndex=new();
 readonly Dictionary<int,string> setPages=new();
 readonly HashSet<string> setFolded=new();
 Dictionary<string,HashSet<string>> setValues=new();
 string setMod="",setError="";
 DateTime setStamp;
 long setNext,setRedraw;
 int setPage,setPriority;
 bool setOn,setInherited,setForeign,setMine,setLive,setUseEditing;
 Guid setCollection,setActor;
 string setCollectionName="",setActorName="";
 static string Text(JsonNode n,string key)=>n?[key] is JsonValue v&&v.TryGetValue(out string s)?s??"":"";
 static ulong Whole(JsonNode n,string key)=>n?[key] is JsonValue v?v.TryGetValue(out ulong a)?a:v.TryGetValue(out long b)?unchecked((ulong)b):0:0;
 static bool Layout(JsonNode n,string flag)=>n?["Layout"] is JsonArray a&&a.Any(x=>x is JsonValue v&&v.TryGetValue(out string s)&&s==flag);
 static T Node<T>(T into,JsonNode n) where T:SetNode {
  into.Id=Text(n,"Id").ToLowerInvariant();into.Name=Text(n,"Name");into.About=Text(n,"Description").Trim();
  into.Show=Text(n,"DisplayName");if(into.Show=="")into.Show=into.Name;
  into.Hide=Layout(n,"Hide");into.Condition=n["Condition"] as JsonObject;
  return into;
 }
 void LoadModSettings(string k){
  var file=Path.Combine(path,k,"meta.json");
  var stamp=File.GetLastWriteTimeUtc(file);
  if(setMod==k&&setStamp==stamp)return;
  if(setMod!=k){setPage=0;setFolded.Clear();setUseEditing=false;}
  bool fresh=setMod!=k;
  setMod=k;setStamp=stamp;setNext=0;setError="";
  setRoots.Clear();setGroups.Clear();setIndex.Clear();setPages.Clear();
  var info=new FileInfo(file);
  if(!info.Exists||info.Length>64*1024*1024)throw new Exception("读不到这个模组的配置文件");
  var meta=JsonNode.Parse(File.ReadAllText(file),null,new JsonDocumentOptions{AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip});
  IEnumerable<JsonNode> source=meta["Groups"] as JsonArray;
  // Older mods keep every group in a file of its own until Penumbra rewrites them.
  source??=Directory.EnumerateFiles(Path.GetDirectoryName(file),"group_*.json").OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).Select(x=>JsonNode.Parse(File.ReadAllText(x)));
  foreach(var n in source){
   if(n is not JsonObject)continue;
   var g=Node(new SetGroup{Single=Text(n,"Type")=="Single",Page=(int)Whole(n,"Page"),Default=Whole(n,"DefaultSettings"),
     Parent=Text(n,"ParentSetting").ToLowerInvariant(),Bare=Layout(n,"ParentHeader"),Closed=Layout(n,"DefaultClosed")},n);
   if(g.Name=="")continue;
   foreach(var o in (n["Options"] as JsonArray)??new JsonArray()){
    if(o is not JsonObject)continue;
    var option=Node(new SetNode(),o);g.Options.Add(option);
    if(option.Id!="")setIndex[option.Id]=(g,option);
   }
   if(fresh&&g.Closed)setFolded.Add(g.Name);
   setGroups.Add(g);
  }
  var byId=setGroups.Where(g=>g.Id!="").GroupBy(g=>g.Id).ToDictionary(g=>g.Key,g=>g.First());
  foreach(var g in setGroups){
   SetNode parent=g.Parent==""?null:setIndex.TryGetValue(g.Parent,out var hit)?hit.option:byId.GetValueOrDefault(g.Parent);
   if(parent==null||parent==g)setRoots.Add(g);else parent.Children.Add(g);
  }
  if(meta["PageNames"] is JsonObject pages)foreach(var (n,v) in pages)if(int.TryParse(n,out int id))setPages[id]=v?.ToString()??"";
 }
 void ReadModSettings(string k,bool now=false){
  if(!now&&Environment.TickCount64<setNext)return;
  setNext=Environment.TickCount64+700;
  setLive=false;setForeign=setMine=false;
  setActor=Guid.Empty;setActorName="";
  try{var a=ActorCollection();setActor=a.id;setActorName=a.name;}catch{}
  bool editing=setActor==Guid.Empty||setUseEditing;
  setCollection=editing?current:setActor;setCollectionName=editing?currentName:setActorName;
  if(setCollection==Guid.Empty){setError="请先在 Penumbra 选一个合集";return;}
  (bool on,int priority,Dictionary<string,List<string>> options,bool inherited,bool temp)? state=null;
  try{
   var r=pi.GetIpcSubscriber<Guid,string,string,bool,bool,int,(int,(bool,int,Dictionary<string,List<string>>,bool,bool)?)>("Penumbra.GetCurrentModSettingsWithTemp").InvokeFunc(setCollection,k,"",false,false,TrialKey);
   if(r.Item1>1)throw new Exception("Penumbra 没有返回这个模组的设置");
   state=r.Item2;
  }catch(Exception e) when(e.GetType().Name.StartsWith("Ipc")){
   var s=Effective(setCollection,k);state=(s.On,s.Priority,s.Options,s.Inherited,false);
  }
  setOn=state?.on??false;setPriority=state?.priority??0;setInherited=state?.inherited??false;
  if(state?.temp==true){setMine=fitting?.Mod==k&&fitting.Temporary&&fitting.Collection==setCollection;setForeign=!setMine;}
  var options=state?.options;
  setValues=new();
  foreach(var g in setGroups)
   setValues[g.Name]=options!=null&&options.TryGetValue(g.Name,out var chosen)?chosen.ToHashSet():DefaultChoice(g);
  setLive=true;setError="";
 }
 static HashSet<string> DefaultChoice(SetGroup g)=>g.Single
  ?g.Options.Skip((int)Math.Min(g.Default,(ulong)Math.Max(0,g.Options.Count-1))).Take(1).Select(o=>o.Name).ToHashSet()
  :g.Options.Where((o,i)=>i<64&&(g.Default>>i&1)==1).Select(o=>o.Name).ToHashSet();
 bool Chosen(SetGroup g,SetNode o)=>setValues.TryGetValue(g.Name,out var v)&&v.Contains(o.Name);
 bool Met(JsonNode c,int depth=0){
  if(c==null||depth>24)return true;
  switch(Text(c,"Type")){
   case "Setting":return setIndex.TryGetValue(Text(c,"Setting").ToLowerInvariant(),out var hit)&&Chosen(hit.group,hit.option);
   case "And":return (c["Conditions"] as JsonArray)?.All(x=>Met(x,depth+1))??true;
   case "Or":return (c["Conditions"] as JsonArray)?.Any(x=>Met(x,depth+1))??false;
   case "Not":return !Met(c["Condition"],depth+1);
   case "False":return false;
   default:return true;
  }
 }
 // Penumbra's rules: a single choice needs two options or something nested, a multi choice needs any option.
 bool Shown(SetGroup g,bool nested,int depth=0){
  if(depth>12||!Met(g.Condition)&&(g.Hide||nested))return false;
  int options=g.Single?g.Options.Count:g.Options.Count(o=>Met(o.Condition)||!o.Hide);
  return options>(g.Single?1:0)||g.Children.Any(x=>Shown(x,true,depth+1))||g.Options.Any(o=>o.Children.Any(x=>Shown(x,true,depth+1)));
 }
 void WriteChoice(SetGroup g,IEnumerable<string> names){
  var want=names.ToHashSet();
  var values=g.Options.Select(o=>o.Name).Where(want.Contains).ToList();
  if(setMine){
   // A trial runs on temporary settings. Change those, so ending the trial still restores everything.
   setValues[g.Name]=want;
   var all=setGroups.GroupBy(x=>x.Name).ToDictionary(x=>x.Key,x=>(IReadOnlyList<string>)x.First().Options.Select(o=>o.Name).Where(setValues[x.Key].Contains).ToList());
   int code=pi.GetIpcSubscriber<Guid,string,string,(bool,bool,int,IReadOnlyDictionary<string,IReadOnlyList<string>>),string,int,int>("Penumbra.SetTemporaryModSettings.V5")
    .InvokeFunc(setCollection,setMod,"",(false,true,setPriority,all),"星匣试穿",TrialKey);
   if(code>1)throw new Exception("试穿设置没有改成，返回码 "+code);
  }else{
   int code=pi.GetIpcSubscriber<Guid,string,string,string,IReadOnlyList<string>,int>("Penumbra.TrySetModSettings.V5").InvokeFunc(setCollection,setMod,"",g.Name,values);
   if(code>1)throw new Exception("Penumbra 没有接受这个选项，返回码 "+code);
  }
 }
 void SettingChanged(string text){
  checkedStates.Remove(setMod);InvalidateOrder();
  ReadModSettings(setMod,true);
  // Wait a moment so Penumbra has rebuilt the files, and quick clicks end in a single redraw.
  setRedraw=Environment.TickCount64+140;
  message=text+(setActor!=Guid.Empty&&setCollection!=setActor?"  ·  你的角色用的是「"+setActorName+"」，看不到变化":!setOn?"  ·  模组还没启用，启用后才看得到":"  ·  已重绘自己");
 }
 void SettingsTick(){
  if(setRedraw==0||Environment.TickCount64<setRedraw)return;
  setRedraw=0;Redraw(false,true);
 }
 void EnableHere(string k,bool on){
  if(setForeign)throw new Exception("别的插件正在用临时设置控制这个模组，请先在 Penumbra 里关掉");
  if(setMine)throw new Exception("正在试穿，请先在试穿浮窗选保留或恢复");
  SetActive(setCollection,k,on);if(on){MarkUsed(k);WatchClash(k);}
  SettingChanged(on?"已启用":"已停用");
 }
 void SettingsPanel(string k){
  if(setError!=""){Hint(setError);return;}
  if(!setLive)return;
  if(setActor!=Guid.Empty&&current!=Guid.Empty&&setActor!=current){
   Hint("Penumbra 正在编辑的合集和你角色用的不一样。要看到变化，请改角色在用的。");
   if(Tab("角色在用  ·  "+setActorName,!setUseEditing)){setUseEditing=false;setNext=0;}
   Same();if(Tab("编辑中  ·  "+currentName,setUseEditing)){setUseEditing=true;setNext=0;}
  }
  ImGui.AlignTextToFramePadding();
  ImGui.PushStyleColor(ImGuiCol.Text,muted);ImGui.TextUnformatted("合集  "+setCollectionName+"      优先级");ImGui.PopStyleColor();
  Same();ImGui.SetNextItemWidth(84*u);
  bool locked=setForeign||setMine;
  ImGui.BeginDisabled(locked);
  int number=setPriority;ImGui.InputInt("##setPriority",ref number,0,0);
  if(ImGui.IsItemHovered())ImGui.SetTooltip("数字大的盖住数字小的");
  if(ImGui.IsItemDeactivatedAfterEdit()&&number!=setPriority){Priority(setCollection,k,number);SettingChanged("优先级改为 "+number);}
  else if(ImGui.IsItemActive())setPriority=number;
  ImGui.EndDisabled();
  if(setGroups.Count>0){
   ImGui.BeginDisabled(setForeign);
   Same();if(B("选项恢复默认"))Ask("把「"+list.GetValueOrDefault(k,k)+"」的选项恢复成作者的默认值？只影响合集「"+setCollectionName+"」。",()=>{
    foreach(var g in setGroups)WriteChoice(g,DefaultChoice(g));SettingChanged("已恢复默认选项");
   });
   ImGui.EndDisabled();
  }
  if(setForeign)Hint("别的插件正在用临时设置控制这个模组，这里只能看。请在 Penumbra 里关掉临时设置再改。");
  else if(setMine)Hint("正在试穿，可以边改边看。选「恢复原样」会全部还原，选「保留穿搭」会把这里的选项一起留下。");
  else if(setInherited)Hint("现在沿用上级合集的设置，改动后会变成这个合集自己的。");
  var visible=setRoots.Where(g=>Shown(g,false)).ToArray();
  if(visible.Length==0){Hint(setGroups.Count==0?"这个模组没有可选项，启用就能用。":"现在没有可以改的选项。");return;}
  var pages=visible.Select(g=>g.Page).Distinct().OrderBy(x=>x).ToArray();
  if(pages.Length>1){
   setPage=Math.Clamp(setPage,0,pages.Length-1);
   for(int i=0;i<pages.Length;i++){if(i>0&&ImGui.GetItemRectMax().X-P().X+160*u<W())Same();if(Tab((setPages.GetValueOrDefault(pages[i],"") is {Length:>0} n?n:"第 "+(pages[i]+1)+" 页")+"##page"+i,i==setPage))setPage=i;}
   visible=visible.Where(g=>g.Page==pages[setPage]).ToArray();
  }
  ImGui.BeginDisabled(setForeign);
  try{foreach(var g in visible)if(GroupCard(g))return;}
  finally{ImGui.EndDisabled();}
 }
 bool GroupCard(SetGroup g){
  var p=P();float w=W();bool changed;
  var draw=DL;
  // The height is only known afterwards, so the background goes into a lower channel.
  draw.ChannelsSplit(2);draw.ChannelsSetCurrent(1);
  try{
   At(p+Pt(16*u,12*u));ImGui.BeginGroup();
   ImGui.PushItemWidth(w-32*u);
   changed=DrawGroup(g,w-32*u,0);
   ImGui.PopItemWidth();ImGui.EndGroup();
   float h=ImGui.GetItemRectMax().Y-p.Y+12*u;
   draw.ChannelsSetCurrent(0);Paint(p,Pt(w,h),panel,10*u);
   At(p+Pt(0,h+9*u));ImGui.Dummy(Pt(1,1));At(p+Pt(0,h+9*u));
  }finally{draw.ChannelsMerge();}
  return changed;
 }
 void About(string text,bool mark){
  if(text=="")return;
  if(mark){Same();Icon("Info",P()+Pt(-3*u,1*u),16*u,muted);ImGui.InvisibleButton("about",Pt(16*u,F));}
  if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)){
   ImGui.BeginTooltip();ImGui.PushTextWrapPos(380*u);ImGui.TextUnformatted(Brief(text,900));ImGui.PopTextWrapPos();ImGui.EndTooltip();
  }
 }
 // Returns true once a value was written. The layout is stale then, so the caller stops for this frame.
 bool DrawGroup(SetGroup g,float width,int depth){
  if(depth>12)return false;
  ImGui.PushID(g.Name);
  bool off=!Met(g.Condition);
  if(off)ImGui.BeginDisabled();
  try{
   bool fold=setFolded.Contains(g.Name);
   float left=P().X;
   if(!(g.Bare&&depth>0)){
    var p=P();float name=Math.Min(Measure(g.Show),width-90*u);
    if(Hit("head",p,Pt(name+24*u,F+4*u),out var over)){if(!setFolded.Remove(g.Name))setFolded.Add(g.Name);}
    Chevron(p+Pt(7*u,F*.55f),!fold,over?ink:muted);
    Label(p+Pt(20*u,0),g.Show,over?teal:ink,F,false,width-70*u,true);
    About(off?"要先开启别的选项，这一组才会生效。\n"+g.About:g.About,true);
    if(!g.Single){string n=g.Options.Count(o=>Chosen(g,o))+" / "+g.Options.Count;Label(Pt(left+width-Measure(n),p.Y),n,muted,F);}
    At(Pt(left,p.Y+F+11*u));
    if(fold){ImGui.Dummy(Pt(1,1));return false;}
   }
   if(DrawOptions(g,width))return true;
   foreach(var child in g.Options.SelectMany(o=>o.Children.Where(c=>Chosen(g,o)||c.Condition==null||Met(c.Condition))).Concat(g.Children)){
    if(!Shown(child,true))continue;
    var start=Pt(left+6*u,P().Y);
    At(start+Pt(16*u,3*u));ImGui.BeginGroup();
    bool changed=DrawGroup(child,width-24*u,depth+1);
    ImGui.EndGroup();float end=ImGui.GetItemRectMax().Y;
    Line(start,Pt(start.X,end),edge,1.5f*u);
    At(Pt(left,end+9*u));
    if(changed)return true;
   }
   return false;
  }finally{if(off)ImGui.EndDisabled();ImGui.PopID();}
 }
 bool DrawOptions(SetGroup g,float width){
  var options=g.Options.Where(o=>g.Single||Met(o.Condition)||!o.Hide).ToArray();
  if(options.Length==0)return false;
  float left=P().X,x=left,y=P().Y,gap=8*u,h=F+15*u;
  float Wide(SetNode o)=>Math.Min(width,Measure(o.Show)+(g.Single?28:48)*u);
  float total=options.Sum(o=>Wide(o)+gap);
  if(g.Single&&(options.Length>6||total>width*2.4f)){
   var now=options.FirstOrDefault(o=>Chosen(g,o));
   SetNode pick=null;
   ImGui.SetNextItemWidth(Math.Min(width,Math.Max(260*u,options.Max(o=>Measure(o.Show))+58*u)));
   if(ImGui.BeginCombo("##pick",now?.Show??"未选择",ImGuiComboFlags.HeightLarge)){
    foreach(var o in options){
     if(ImGui.Selectable(o.Show+"##"+o.Id+o.Name,o==now))pick=o;
     About(o.About,false);
    }
    ImGui.EndCombo();
   }
   if(now!=null)About(now.About,false);
   At(Pt(left,P().Y));ImGui.Dummy(Pt(1,1));At(Pt(left,P().Y));
   if(pick==null||pick==now)return false;
   WriteChoice(g,new[]{pick.Name});SettingChanged(g.Show+"：已选 "+pick.Show);return true;
  }
  float fade=ImGui.GetStyle().Alpha;Vector4 Dim(Vector4 c)=>new(c.X,c.Y,c.Z,c.W*fade);
  for(int i=0;i<options.Length;i++){
   var o=options[i];float wide=Wide(o);
   if(x>left&&x+wide>left+width){x=left;y+=h+gap;}
   var p=Pt(x,y);var size=Pt(wide,h);bool on=Chosen(g,o),usable=Met(o.Condition);
   ImGui.PushID(i);
   if(!usable)ImGui.BeginDisabled();
   bool click=Hit("option",p,size,out var over);
   if(!usable){ImGui.EndDisabled();fade*=.55f;}
   About(usable?o.About:"要先开启别的选项才能用。\n"+o.About,false);
   ImGui.PopID();
   var text=on&&g.Single?onMain:ink;
   Rect(p,size,Dim(on?g.Single?main:active:over?active:low),(Glass?16:8)*u);
   Border(p,size,Dim(on?teal:over?teal:edge),(Glass?16:8)*u,on?1.4f*u:1);
   float at=14*u;
   if(!g.Single){
    var a=p+Pt(11*u,(h-16*u)/2);var box=new Vector2(16*u);
    Rect(a,box,Dim(on?teal:panel),5*u);Border(a,box,Dim(on?teal:edge),5*u);
    if(on){var t=Dim(Glass?Vector4.One:Col(0x10151d));Line(a+Pt(3.8f*u,8.2f*u),a+Pt(6.8f*u,11.3f*u),t,2*u);Line(a+Pt(6.8f*u,11.3f*u),a+Pt(12.4f*u,4.9f*u),t,2*u);}
    at=35*u;
   }
   Label(p+Pt(at,(h-F)/2),o.Show,Dim(text),F,false,wide-at-8*u,on&&g.Single);
   if(!usable)fade=ImGui.GetStyle().Alpha;
   x+=wide+gap;
   if(!click||g.Single&&on)continue;
   var next=g.Single?new HashSet<string>{o.Name}:new HashSet<string>(setValues[g.Name]);
   if(!g.Single&&!next.Remove(o.Name))next.Add(o.Name);
   WriteChoice(g,next);SettingChanged(g.Show+"："+(g.Single?"已选 ":on?"关闭 ":"打开 ")+o.Show);
   return true;
  }
  At(Pt(left,y+h+4*u));ImGui.Dummy(Pt(1,1));At(Pt(left,y+h+5*u));
  return false;
 }
}
