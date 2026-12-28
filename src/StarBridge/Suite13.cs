using System;
using System.Linq;
using System.Numerics;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Globalization;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
namespace StarBridge;
public sealed partial class Plugin {
 IClientState client13;
 IUnlockState unlocks13;
 ICondition condition13;
 JsonObject space13,bin13,deps13,suggest13,bill13;
 int storageTab,storagePage,binPage,depPage,tagPage,zhPage,menuGroup;
 string storageQ="",tagQ="",filterDeps="",depContext="";
 long checked13;
 int enabledCount=-1;
 string[] freeTargets=Array.Empty<string>();
 int occupied13;
 bool danceKnown;
 void Clear13(){
  space13=bin13=deps13=suggest13=bill13=match13=null;
  enabledCount=-1;checked13=0;probe13=null;prebill=false;freeTargets=Array.Empty<string>();pendingRule=null;lastActor13=0;
  roomQueue="";roomLocks.Clear();if(room!=null)CloseRoom13();
 }
 Dictionary<string,(bool on,int priority,Dictionary<string,List<string>> options,bool inherited,bool temp)> All13(Guid id){
  var res=pi.GetIpcSubscriber<Guid,bool,bool,int,(int,Dictionary<string,(bool,int,Dictionary<string,List<string>>,bool,bool)>)>("Penumbra.GetAllModSettings").InvokeFunc(id,false,false,0);
  if(res.Item1>1||res.Item2==null)throw new Exception("读不到角色合集设置，请确认 Penumbra 版本");
  return res.Item2;
 }
 void Result13(string op,JsonObject r){
  message=Str(r,"msg");
  switch(op){
   case "cost":bill13=r;break;
   case "space13":space13=r;storagePage=0;break;
   case "bin13":bin13=r;binPage=0;break;
   case "deps13":deps13=r;depPage=0;break;
   case "tags13":suggest13=r["found"]?.AsObject();tagPage=0;break;
   case "recognize13":AcceptMatch(r);break;
  }
 }
 (string title,string icon)[] Pages13(int g){
  var pages=Nav[g];var all=new List<(string title,string icon)>();
  var pins=pages.Where(x=>x.icon!=""&&cfg.PinnedPages.Contains(x.title)).OrderBy(x=>cfg.PinnedPages.IndexOf(x.title)).ToArray();
  if(pins.Length>0){all.Add(("常用",""));all.AddRange(pins);}
  foreach(var block in Blocks13(g)){
   var shown=block.Skip(1).Where(x=>!cfg.HiddenPages.Contains(x.title)&&!cfg.PinnedPages.Contains(x.title)).ToArray();
   if(shown.Length>0){all.Add(block[0]);all.AddRange(shown);}
  }
  return all.Count>0?all.ToArray():pages;
 }
 IEnumerable<(string title,string icon)[]> Blocks13(int g){
  var nav=Nav[g];
  for(int i=0;i<nav.Length;i++){
   if(nav[i].icon!="")continue;
   var children=nav.Skip(i+1).TakeWhile(a=>a.icon!="").OrderBy(a=>{int idx=cfg.MenuOrder.IndexOf(a.title);return idx<0?int.MaxValue:idx;});
   yield return new[]{nav[i]}.Concat(children).ToArray();
  }
 }
 void MenuPage(){
  Hint("各栏目单独调整。置顶的项目放在常用组，隐藏后仍可从快捷入口访问。");
  for(int i=0;i<tabs.Length;i++){if(i>0)Same();if(Tab(tabs[i],menuGroup==i))menuGroup=i;}
  foreach(var block in Blocks13(menuGroup).ToArray()){
   Div();Gold(block[0].title);
   for(int i=1;i<block.Length;i++){
    string name=block[i].title;ImGui.PushID(name);
    try{
     bool pin=cfg.PinnedPages.Contains(name),hide=cfg.HiddenPages.Contains(name);
     if(B(pin?"取消置顶":"置顶")){
      if(pin)cfg.PinnedPages.Remove(name);else{cfg.PinnedPages.Add(name);cfg.HiddenPages.Remove(name);}Save();
     }
     Same();if(B(hide?"显示":"隐藏")){
      if(hide)cfg.HiddenPages.Remove(name);
      else if(name=="菜单设置"||Nav[menuGroup].Count(a=>a.icon!=""&&!cfg.HiddenPages.Contains(a.title))<=1)message="要保留菜单设置和至少一个入口";
      else{cfg.HiddenPages.Add(name);cfg.PinnedPages.Remove(name);}Save();
     }
     void Shift(int by){
      var order=pin?cfg.PinnedPages.Where(t=>Nav[menuGroup].Any(n=>n.title==t)).ToList():block.Skip(1).Select(x=>x.title).Where(t=>!cfg.PinnedPages.Contains(t)).ToList();
      int j=order.IndexOf(name);if(j<0||j+by<0||j+by>=order.Count)return;
      (order[j],order[j+by])=(order[j+by],order[j]);
      var target=pin?cfg.PinnedPages:cfg.MenuOrder;target.RemoveAll(order.Contains);target.AddRange(order);Save();
     }
     Same();if(Mini("上移"))Shift(-1);Same();if(Mini("下移"))Shift(1);Same();Wrap(name);
    }finally{ImGui.PopID();}
   }
  }
  if(B("恢复默认菜单")){cfg.PinnedPages.Clear();cfg.MenuOrder.Clear();cfg.HiddenPages.Clear();foldedGroups.Clear();Save();}
 }
 string homeInfo="穿好衣服后，识别并保存当前搭配";
 long homePoll;
 int untranslated;
 void Home13(){
  if(Environment.TickCount64>=homePoll){
   homePoll=Environment.TickCount64+5000;
   untranslated=list.Keys.Count(k=>Remaining(k)>0);
   try{
    var gear=ReadEquipment();
    homeInfo=gear.Count+" 个可读部位   ·   "+gear.Values.Count(p=>p.First!=0||p.Second!=0)+" 件染色装备";
   }catch{homeInfo="登录并启用 Glamourer 后可识别";}
  }
  float width=W(),gap=14*u,block=(width-gap*3)/4;
  var a=P();
  var quick=new (string id,string text,string icon,Action go)[]{
   ("homeImport","导入模组","Plus",()=>Navigate("下载中心")),("homeFit","试衣间","Shirt",()=>Navigate("试衣间")),
   ("homeQuick","快捷衣柜","Layers",OpenQuick),("homeZh","批量汉化","Languages",()=>Navigate("批量汉化"))};
  for(int i=0;i<4;i++){
   At(a+Pt((gap+block)*i,0));
   if(WideButton(quick[i].id,quick[i].text,quick[i].icon,block,i==0,44)){quick[i].go();return;}
  }
  a+=Pt(0,66*u);
  if(HomeTitle(a,width,"常用搭配","管理搭配")){Navigate("搭配方案");return;}
  a+=Pt(0,36*u);
  var favorites=cfg.Dresses.Where(x=>x.Value.Root==path).OrderByDescending(x=>cfg.Diary.Count(v=>v.Name==x.Key)).Take(4).ToArray();
  float tall=Math.Clamp(block*.72f,120*u,176*u);
  for(int i=0;i<favorites.Length;i++){
   var kv=favorites[i];var p=a+Pt((gap+block)*i,0);var size=Pt(block,tall);
   bool wear=Hit("home"+kv.Key,p,size,out var hover);
   string pic=DressPic(kv.Value);bool shown=Tex(pic)!=null;
   ImageBox(pic,p,size,9*u,note:false);
   var strip=p+Pt(0,tall-38*u);
   if(shown)DL.AddRectFilledMultiColor(p+Pt(1,tall-74*u),p+size-Vector2.One,C(Vector4.Zero),C(Vector4.Zero),C(Col(0x07090c,.88f)),C(Col(0x07090c,.88f)));
   Label(strip+Pt(13*u,9*u),hover?"换上这套":kv.Key,shown?Col(0xf4f7fb):ink,F,false,block-26*u);
   Border(p,size,hover?teal:edge,9*u,hover?1.6f*u:1);
   if(wear){Dress(kv.Key);return;}
  }
  if(favorites.Length<4){
   var p=a+Pt((gap+block)*favorites.Length,0);
   // The first run uses the whole row so the next step is obvious.
   var size=Pt(favorites.Length==0?width:block,favorites.Length==0?112*u:tall);if(favorites.Length==0)tall=size.Y;
   bool save=Hit("homeSave",p,size,out var hover);
   Rect(p,size,hover?panel:low,9*u);Border(p,size,hover?teal:edge,9*u);
   var c=p+size/2;
   Star(c-Pt(0,20*u),11*u,hover?teal:muted);
   Label(c+Pt(0,8*u),"保存当前穿搭",ink,F,true,size.X-14*u);
   Label(c+Pt(0,31*u),favorites.Length==0?"自动识别身上的模组，存好后点封面就能换装   ·   "+homeInfo:"自动识别模组",muted,F*.86f,true,size.X-14*u);
   if(save){BeginMatch();return;}
  }
  a+=Pt(0,tall+24*u);
  float half=(width-gap*1.6f)/2;
  if(HomeTitle(a,half,"最近安装","全部记录")){Navigate("安装记录");return;}
  int j=0;
  foreach(var k in homeKeys??=list.Keys.OrderByDescending(InstalledAt).Take(4).ToArray()){
   if(!list.ContainsKey(k))continue;
   var pos=a+Pt(0,(34+48*j++)*u);var size=Pt(half,44*u);
   if(Hit("new13"+k,pos,size,out var over)){Inspect(k);return;}
   if(over)Rect(pos,size,panel,7*u);
   ImageBox(Str(cards.GetValueOrDefault(k),"pic"),pos+Pt(5*u,5*u),Pt(51*u,34*u),5*u);
   Label(pos+Pt(68*u,(size.Y-F)/2),list[k],ink,F,false,size.X-170*u);
   var on=EnabledNow(k);string state=on==true?"已启用":on==false?"未启用":"";
   Label(pos+Pt(size.X-14*u-Measure(state),(size.Y-F)/2),state,on==true?good:muted,F*.86f);
  }
  if(j==0)Label(a+Pt(2*u,44*u),"还没有模组，把 PMP 拖进窗口就能安装",muted,F);
  var b=a+Pt(half+gap*1.6f,0);
  if(HomeTitle(b,half,"需要处理","查找功能")){pageQuery="";pageFocus=true;ImGui.OpenPopup("pages31");}
  PageFinder(b+Pt(half,30*u));
  int missing=diagnosis==null?-1:Arr(diagnosis,"missing").Count,clash=conflicts12==null?-1:OpenClashes().Count;
  int failed=LogRows().Count(r=>r.State is LogState.Unread or LogState.Failed);
  var todo=new List<(string text,string value,bool urgent,string icon,Action go)>{
   ("待确认的下载",PendingDownloads==0?"没有":PendingDownloads+" 个",PendingDownloads>0,"Download",()=>Navigate("下载中心")),
   ("还没汉化的模组",untranslated==0?"没有":untranslated+" 件",untranslated>0,"Languages",()=>{Navigate("批量汉化");SelectMissing13();}),
   ("被其他模组盖住",clash<0?"检查":clash==0?"没有冲突":clash+" 组",clash>0,"Layers",()=>{Navigate("冲突处理");if(conflicts12==null)ScanConflict("");}),
   ("缺少贴图或模型",missing<0?"体检":missing==0?"完好":missing+" 件",missing>0,"ScanLine",()=>{Navigate("模组体检");if(diagnosis==null)Run("health",null,Array.Empty<string>());})};
  if(failed>0)todo.Insert(0,("没装好的模组",failed+" 件",true,"TriangleAlert",()=>{logTab=1;logDetails=false;Navigate("安装记录");}));
  for(int i=0;i<todo.Count;i++){
   var row=todo[i];var pos=b+Pt(0,(34+48*i)*u);var size=Pt(half,44*u);
   bool go=Hit("todo"+i,pos,size,out var over);
   if(over)Rect(pos,size,panel,7*u);
   Icon(row.icon,pos+Pt(12*u,12*u),20*u,row.urgent?teal:muted);
   Label(pos+Pt(44*u,(size.Y-F)/2),row.text,ink,F);
   Label(pos+Pt(size.X-34*u-Measure(row.value),(size.Y-F)/2),row.value,row.urgent?teal:muted,F);
   Chevron(pos+Pt(size.X-17*u,size.Y/2),false,muted);
   if(go){row.go();return;}
  }
  At(a+Pt(0,(40+48*todo.Count)*u));
  if(dressUndo!=null&&B("撤销刚才的换装"))UndoDress();
  ImGui.Dummy(Vector2.One);
 }
 bool HomeTitle(Vector2 p,float width,string title,string link){
  Label(p,title,ink,F);float t=Measure(title),l=Measure(link);
  Fade(p+Pt(t+14*u,F*.62f),Math.Max(0,width-t-l-40*u),edge);
  bool go=Hit("link/"+title,p+Pt(width-l-8*u,-5*u),Pt(l+8*u,F+10*u),out var over);
  Label(p+Pt(width-l,F*.06f),link,over?ink:gold,F*.9f);
  return go;
 }
 void ReadFree(JsonObject r){
  occupied13=int.TryParse(Str(r,"occupied"),out var n)?n:0;
  danceKnown=true;
  var names=new List<string>();
  foreach(var v in Arr(r,"free")){
   uint key=uint.Parse(Str(v,"lock","0"));
   if(key!=0){
    if(player==null||player.ContentId==0||unlocks13==null){danceKnown=false;continue;}
    try{if(!unlocks13.IsUnlockLinkUnlocked(key))continue;}catch{danceKnown=false;continue;}
   }
   names.Add(Str(v,"name"));
  }
  freeTargets=names.ToArray();
 }
 void FreePanel(string k){
  if(targets.Count==0||!source.Contains(':'))return;
  Gold("智能分配   ·   来源有 "+occupied13+" 件占用   /   可推荐 "+freeTargets.Length+" 个目标");
  Hint("推荐的都没有模组在用，名字也好搜。原来的模组不动，会另做一份副本。共用模型和特殊分组可能遗漏。"+(source.StartsWith("dance:")?(danceKnown?"仅推荐普通或已解锁动作。":"无法确认解锁，暂只推荐普通动作。"):""));
  if(freeTargets.Length==0)return;
  var src=source;
  void Create(string dest)=>Ask("生成副本并改到「"+dest+"」？保留原版，请在确认试穿效果后自行切换。",()=>Run("move",new JsonObject{{"src",src},{"target",dest},{"freeOnly",true}},new[]{k}));
  if(Primary("自动分配首选目标"))Create(freeTargets[0]);
  foreach(var name in freeTargets.Take(3)){
   if(Mini("选择##free"+name))Create(name);Same();Wrap(name);
  }
  Div();
 }
 void DepsPage(){
  if(Primary("检查角色前置")){
   var c=ActorCollection();depContext=c.name;
   Run("deps13",new JsonObject{{"enabled",J(All13(c.id).Where(x=>x.Value.on).Select(x=>x.Key))}},Array.Empty<string>());
  }
  Same();if(B("查看全部"))filterDeps="";
  Hint("根据作者说明、体型名称、模型和骨骼路径推测，不能保证兼容性。");
  if(deps13==null)return;
  Gold(depContext+"   ·   "+Str(deps13,"msg"));
  var entries=Arr(deps13,"rows").Where(v=>filterDeps==""||Str(v,"key")==filterDeps).ToArray();
  if(entries.Length==0)Hint("暂无匹配的前置线索。");
  Pager("dep13",ref depPage,entries.Length,6);
  int i=0;
  foreach(var item in entries.Skip(depPage*6).Take(6)){
   var k=Str(item,"key");Div();ImGui.PushID(i++);
   try{
    Gold(Str(item,"status")+"   ·   "+Str(item,"tag"));
    if(B("查看模组"))Inspect(k);Same();Wrap(list.GetValueOrDefault(k,k)+"   /   "+Str(item,"why"));
    foreach(var x in Arr(item,"providers").Take(3))if(Mini("检查本体  "+list.GetValueOrDefault(x.ToString(),x.ToString())))Jump(x.ToString());
   }finally{ImGui.PopID();}
  }
 }
 static long Num(JsonNode node,string key)=>long.TryParse(Str(node,key),out var n)?n:0;
 static string Bytes13(long bytes)=>bytes>=(1L<<30)?$"{bytes/1073741824d:F2} GB":bytes>=(1L<<20)?$"{bytes/1048576d:F2} MB":$"{bytes/1024d:F1} KB";
 string TrackKey(string k)=>path+"|"+k;
 void MarkUsed(string k){if(cfg.Track13)cfg.Used[TrackKey(k)]=DateTimeOffset.UtcNow.ToUnixTimeSeconds();}
 string Related13(string k){
  var refs=cfg.Dresses.Where(x=>x.Value.Root==path&&x.Value.Mods.Any(y=>y.folder==k)).Select(x=>x.Key).Concat(cfg.Looks.Where(x=>x.Value.Any(y=>y.folder==k)).Select(x=>x.Key)).Concat(outfits.Where(x=>x.Items.Any(y=>y.folder==k)).Select(x=>x.Name)).ToList();
  var cols=new List<string>();bool incomplete=false;
  try{
   var c=pi.GetIpcSubscriber<Dictionary<Guid,string>>("Penumbra.GetCollections.V5").InvokeFunc();
   foreach(var entry in c)if(Effective(entry.Key,k).On)cols.Add(entry.Value);
  }catch{incomplete=true;}
  string affected=(refs.Count>0?"关联搭配 "+string.Join("、",refs.Take(8))+"。":"")+(cols.Count>0?"启用合集 "+string.Join("、",cols.Take(8))+"。":"")+(incomplete?"部分合集读取失败。":"");
  return affected;
 }
 void Recycle13(JsonNode row){
  NeedIdleDress();EnsureConnection();
  string k=Str(row,"key");string affected=Related13(k);
  var root=path;
  Ask("将「"+list.GetValueOrDefault(k,k)+"」移入回收站？"+affected+"所有合集都会受到影响。可还原文件，合集配置请另行备份。",()=>{
   NeedIdleDress();if(root!=path)throw new Exception("模组目录已改变");
   Run("trash13",row.DeepClone().AsObject(),Array.Empty<string>());
  },"移入回收站");
 }
 void SpacePage(){
  if(Primary("扫描占用与贴图"))Run("space13",null,Array.Empty<string>());
  Same();if(B("回收站"))Navigate("回收站");Same();if(B("重复模组"))Navigate("重复清理");
  if(Check("记录本机角色启用、试穿和换装时间",ref cfg.Track13))Save();
  Hint("按可读 v4 模组文件大小统计。30 天未用从首次观察开始，未启用不等于没用。扫描大衣柜可能需要一段时间。");
  if(space13==null)return;
  Gold("模组 "+Bytes13(Num(space13,"total"))+"    备份与回收 "+Bytes13(Num(space13,"backup"))+"    重复贴图理论占用 "+Bytes13(Num(space13,"possible")));
  Hint(Str(space13,"msg"));
  int i=0;foreach(var label in new[]{"按大小","重复贴图","疑似残留","30 天未用"}){
   if(i>0)Same();if(Tab(label,i==storageTab)){storagePage=0;storageTab=i;}i++;
  }
  if(FindBox("disk",ref storageQ,"搜索模组或文件",W()))storagePage=0;
  if(storageTab is 1 or 2)Hint("仅展示线索。相同贴图可能被多件衣服使用，未引用的文件也可能是作者保留的资源。");
  var data=Arr(space13,storageTab==1?"textures":storageTab==2?"spare":"rows");
  bool Matches(JsonNode row){
   var k=Str(row,"key");return list.GetValueOrDefault(k,k).Contains(storageQ,StringComparison.OrdinalIgnoreCase)||Str(row,"path").Contains(storageQ,StringComparison.OrdinalIgnoreCase);
  }
  var cutoff=DateTimeOffset.UtcNow.AddDays(-30).ToUnixTimeSeconds();
  var visible=data.Where(row=>storageTab==1?Arr(row,"items").Any(Matches):Matches(row)&&(storageTab!=3||cfg.Used.TryGetValue(TrackKey(Str(row,"key")),out var stamp)&&stamp<cutoff)).ToList();
  Pager("storage",ref storagePage,visible.Count,6);i=0;
  foreach(var row in visible.Skip(storagePage*6).Take(6)){
   var k=Str(row,"key");Div();ImGui.PushID(i++);
   try{
    ImGui.AlignTextToFramePadding();Gold(Bytes13(Num(row,"size")));
    if(storageTab==1){
     var lines=Arr(row,"items");Same();Wrap(lines.Count+" 份相同贴图");
     foreach(var x in lines.Take(4))Hint(Str(x,"key")+" / "+Str(x,"path"));
    }else{
     Same();if(Mini("查看"))Jump(k);
     if(storageTab!=2){Same();if(Mini("移入回收站"))Recycle13(row);}
     Same();Wrap(list.GetValueOrDefault(k,k));if(storageTab==2)Hint(Str(row,"path"));
    }
   }finally{ImGui.PopID();}
  }
 }
 void BinPage(){
  if(Primary("查看回收项目"))Run("bin13",null,Array.Empty<string>());
  Same();if(B("版本备份"))Navigate("版本备份");
  Hint("保留期限到达后标记为到期，由你确认后再彻底删除。恢复后请检查 Penumbra 合集。");
  foreach(int n in new[]{7,30,90,0}){
   if(n!=7)Same();if(Tab(n==0?"一直保留":n+" 天",cfg.KeepDays==n)){cfg.KeepDays=n;Save();}
  }
  if(bin13==null)return;
  var items=Arr(bin13,"rows");Gold(Str(bin13,"msg")+"   ·   "+Bytes13(items.Sum(v=>Num(v,"size"))));
  Pager("bin",ref binPage,items.Count,5);
  foreach(var row in items.Skip(binPage*5).Take(5)){
   string k=Str(row,"key"),id=Str(row,"id");var days=Num(row,"age");
   Div();Wrap(k);ImGui.PushID(id);
   try{
    if(B("还原"))Ask("恢复「"+k+"」到原目录？",()=>{NeedIdleDress();Run("restore12",new JsonObject{{"key",k},{"box",id}},Array.Empty<string>());},"还原");
    Same();if(B("彻底删除"))Ask("永久删除「"+k+"」的回收副本，预计释放 "+Bytes13(Num(row,"size"))+"。此操作不可撤销，继续？",()=>Run("purge13",new JsonObject{{"box",id},{"key",k},{"size",Num(row,"size")},{"record",Str(row,"record")}},Array.Empty<string>()),"彻底删除");
    Same();Hint((cfg.KeepDays>0&&days>=cfg.KeepDays?"已到期   ":"")+days+" 天  ·  "+Bytes13(Num(row,"size")));
   }finally{ImGui.PopID();}
  }
 }
}
