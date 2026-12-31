using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using Dalamud.Bindings.ImGui;
namespace StarBridge;
public sealed partial class Plugin {
 readonly Dictionary<string,bool?> checkedStates=new();
 bool? EnabledNow(string k){
  if(!connected||current==Guid.Empty)return null;
  bool known=checkedStates.TryGetValue(k,out var b);
  if(!known||staleStates.Contains(k)&&Environment.TickCount64>=staleNext){
   if(known)staleNext=Environment.TickCount64+15;
   staleStates.Remove(k);
   try{b=State(k).enabled;}catch{b=null;}
   checkedStates[k]=b;
  }
  return b;
 }
 string sort="最近安装",trSearch="";
 static readonly string[] categories={"全部","服装","饰品","发型","动作","武器","妆容","体型","特效","外观","坐骑与宠物","界面","其他","待译","已备份","已选"};
 static readonly string[] sorts={"最近安装","名称排序","作者排序"};
 bool MenuChoice(string key,ref string value,string[] values,float width){
  ImGui.SetNextItemWidth(width);
  if(!ImGui.BeginCombo("##"+key,value=="全部"?"全部类型":value))return false;
  try{
   foreach(var v in values)if(ImGui.Selectable(v,v==value)){value=v;return true;}
  }finally{ImGui.EndCombo();}
  return false;
 }
 bool WideButton(string id,string text,string icon,float width,bool primary=false,float height=40){
  var p=P();var s=Pt(width,height*u);
  bool hit=Hit(id,p,s,out var hover);
  var fill=primary?hover?mainOver:main:hover?active:panel;
  Paint(p,s,fill,(Glass?19:7)*u,!primary);
  var tint=primary?onMain:ink;
  if(icon==""){Label(p+s/2,text,tint,Math.Min(F,(width-14*u)/Math.Max(1,Measure(text)/F)),true,0,primary);return hit;}
  float px=Math.Min(F,(width-39*u)/Math.Max(1,Measure(text)/F));
  Icon(icon,p+Pt((width-Measure(text,px/F)-28*u)/2,s.Y/2-10*u),20*u,tint);
  Label(p+s/2+Pt(14*u,0),text,tint,px,true,0,primary);
  return hit;
 }
 bool FindBox(string key,ref string txt,string hint,float width){
  var p=P();
  ImGui.PushStyleVar(ImGuiStyleVar.FramePadding,Pt(12*u,9*u));
  bool changed;
  try{
   ImGui.SetNextItemWidth(width);
   changed=ImGui.InputTextWithHint("##"+key,"       "+hint,ref txt,165);
  }finally{ImGui.PopStyleVar();}
  if(txt.Length==0&&!ImGui.IsItemActive())Icon("Search",p+Pt(11*u,8*u),18*u,muted);
  return changed;
 }
 void Mark(string k){if(!selection.Remove(k))selection.Add(k);if(filter=="已选")InvalidateOrder();}
 void DrawCheck(Vector2 pos,bool selected){
  Rect(pos,Pt(22*u,22*u),selected?teal:new Vector4(low.X,low.Y,low.Z,.86f),6*u);
  Border(pos,Pt(22*u,22*u),selected?teal:rim,6*u,1.2f);
  if(selected)Icon("Check",pos+new Vector2(2*u),18*u,Glass?Vector4.One:Col(0x10151d));
 }
 int Remaining(string k){
  var card=cards.GetValueOrDefault(k);var counts=Arr(card,"pending");
  return counts.Count==3?(cfg.Title?counts[0].GetValue<int>():0)+(cfg.Description?counts[1].GetValue<int>():0)+(cfg.Options?counts[2].GetValue<int>():0):card?["left"]?.GetValue<int>()??0;
 }
 long InstalledAt(string k)=>cards.GetValueOrDefault(k)?["date"]?.GetValue<long>()??0;
 bool SearchMatch(string k,string txt){
  if(string.IsNullOrWhiteSpace(txt))return true;
  var c=cards.GetValueOrDefault(k);
  bool Has(string s)=>s!=null&&s.Contains(txt,StringComparison.OrdinalIgnoreCase);
  return Has(Part(k))||Has(Gender(k))||Has(Str(c,"sizes"))||Has(k)||Has(list.GetValueOrDefault(k))||Has(Author(k))||Has(Tag(k))||Has(Str(c,"body"))||Has(Str(c,"cat"))||Smart13(k,txt,c);
 }
 // Reuse completed searches while ImGui redraws the same page every frame.
 List<string> lastOrder;
 (string page,string term,string category,string order,int count,int selected) lastQuery;
 void InvalidateOrder(){lastOrder=null;quickIds=null;homeKeys=null;roomKeys=null;}
 List<string> DisplayOrder(bool translating){
  string query=translating?trSearch:search;
  var criteria=(section,query,translating?"全部":filter,translating?"最近安装":sort,list.Count,filter=="已选"?selection.Count:0);
  if(lastOrder!=null&&criteria==lastQuery)return lastOrder;
  if(ByState&&!translating&&checkedStates.Count<list.Count)ReadStates();
  var items=list.Keys.Where(k=>{
   if(translating)return SearchMatch(k,query);
   if(section=="我的收藏"&&!cfg.Favorites.Contains(k))return false;
   var c=cards.GetValueOrDefault(k);
   bool ok=filter switch{"待译"=>Remaining(k)>0,"已选"=>selection.Contains(k),"已备份"=>Yes(c,"bk"),"全部"=>true,_=>filter==Str(c,"cat")};
   return ok&&SearchMatch(k,query)&&MatchesFilters(k,c);
  });
  lastQuery=criteria;
  return lastOrder=(criteria.Item4 switch{"名称排序"=>items.OrderBy(k=>list[k]),"作者排序"=>items.OrderBy(Author),_=>items.OrderByDescending(InstalledAt)}).ToList();
 }
 float closetScroll;
 string closetScope="";
 void Wardrobe(){
  var start=P();float w=W();
  PageHead((HostOf(section)=="我的收藏"?cfg.Favorites.Count(list.ContainsKey):list.Count)+" 件");
  At(start+Pt(w-262*u,0));
  if(WideButton("batch",batch?"完成选择":"批量选择","ListChecks",122*u))batch=!batch;
  At(start+Pt(w-130*u,0));if(WideButton("install","安装模组","Plus",130*u,true)){Navigate("下载中心");return;}
  At(start+Pt(0,54*u));
  int marks=ActiveFilters().Count();
  float rest=(125+130+36*3+11*5)*u;
  if(FindBox("find",ref search,"试试「龙娘能穿的黑色短裙」",Math.Max(105*u,w-rest)))page=0;
  Same();if(MenuChoice("cats",ref filter,categories,125*u))page=0;
  Same();if(MenuChoice("sort",ref sort,sorts,130*u))page=0;
  Same();if(IconButton("filter","ListFilter",expanded?"收起筛选":"按部位、体型、种族和标签筛选",36*u,expanded||marks>0))expanded=!expanded;
  Same();if(IconButton("grid","LayoutGrid","封面视图",36*u,cfg.Grid)){cfg.Grid=true;Save();}
  Same();if(IconButton("list","List","列表视图",36*u,!cfg.Grid)){cfg.Grid=false;Save();}
  Filters();
  var keys=DisplayOrder(false);
  if(batch){
   BatchLabels();
   if(B("全选结果 ("+Math.Min(keys.Count,250)+")")){selection.UnionWith(keys.Take(250));if(keys.Count>250)message="每批最多 250 件，已勾选前 250 件";}
   Same();if(B("清空"))selection.Clear();
   Same();if(Primary("汉化所选 ("+selection.Count+")")){trSearch="";Navigate("批量汉化");return;}
   if(w>560*u){Same();if(B("换装备 ("+selection.Count+")")){if(selection.Count==0){message="请先勾选要换的模组";return;}swapMade=new();swapFailed=new();Navigate("批量换装备");PlanSwap();return;}
    if(ImGui.IsItemHovered())ImGui.SetTooltip("给勾选的模组各换一件没人用的装备，先看表再确认");}
   if(w>770*u){Same();if(B("导出")){if(selection.Count==1){Navigate("导出与拆分");return;}message="一次导出一件，请只勾选一个模组";}}
  }
  if(keys.Count==0){
   var c=P()+Pt(w/2,92*u);
   Star(c-Pt(0,34*u),15*u,muted);
   bool searching=search!=""||marks>0;
   Label(c+Pt(0,6*u),!connected?"等待 Penumbra 连接":searching?"没有找到匹配的模组":section=="我的收藏"?"还没有收藏":"衣柜还是空的",ink,F*1.1f,true,w);
   Label(c+Pt(0,32*u),searching?"换个词，或清除筛选再试":section=="我的收藏"?"在衣柜封面右上角点星星，就会出现在这里":"把 PMP、TTMP2、ZIP、RAR 或 7Z 拖进窗口就能安装",muted,F*.9f,true,w);
   At(c+Pt(-68*u,58*u));
   if(WideButton("emptyGo",searching?"清除筛选":section=="我的衣柜"?"查看教程":"去衣柜看看","",136*u)){
    if(searching){ResetFilters();filter="全部";search="";}else Navigate(section=="我的衣柜"?"新手教程":"我的衣柜");
   }
   return;
  }
  // The toolbar stays put and only the cards scroll. Rows outside the view are skipped,
  // so a wardrobe with thousands of mods costs the same as one screen.
  bool grid=cfg.Grid;
  string scope=section+filter+search+part+gender+figure+sizeFilter+race+stateFilter+tagFilter+sort+grid;
  ImGui.BeginChild("cards31",Pt(w,Math.Max(180*u,ImGui.GetContentRegionAvail().Y-2)),false,ImGuiWindowFlags.NoBackground);
  try{
   if(scope!=closetScope){if(closetScope!="")closetScroll=0;closetScope=scope;ImGui.SetScrollY(closetScroll);}
   else if(ImGui.IsWindowAppearing())ImGui.SetScrollY(closetScroll);
   else closetScroll=ImGui.GetScrollY();
   QuickTags();
   float area=w-15*u,gap=grid?15*u:6*u;
   int cols=grid?Math.Clamp((int)(area/(262*u)),1,6):1;
   var cw=(area-(cols-1)*gap)/cols;float ch=grid?MathF.Round(cw*.62f+66*u):70*u;
   var a=P();int lines=(keys.Count+cols-1)/cols;
   float seen=ImGui.GetScrollY();
   int from=Math.Max(0,(int)(seen/(ch+gap))),to=Math.Min(lines,(int)((seen+ImGui.GetWindowHeight())/(ch+gap))+1);
   for(int i=from*cols;i<Math.Min(keys.Count,to*cols);i++)
    if(Card(keys[i],a+Pt(i%cols*(cw+gap),i/cols*(ch+gap)),Pt(cw,ch),grid))return;
   At(a+Pt(0,lines*(ch+gap)-gap));ImGui.Dummy(Vector2.One);
  }finally{ImGui.EndChild();}
 }
 bool RoundButton(Vector2 c,string icon,bool hot,bool lit){
  DL.AddCircleFilled(c,16*u,C(Col(0x0c0f14,hot?.94f:.74f)),28);
  if(lit)Star(c,10*u,Col(0xb9d9ff));else Icon(icon,c-new Vector2(10*u),20*u,hot?Col(0xb9d9ff):Col(0xf4f7fb));
  return hot;
 }
 bool Card(string k,Vector2 p,Vector2 s,bool grid){
  var c=cards.GetValueOrDefault(k);
  bool clicked=Hit("card/"+k,p,s,out var hover);
  if(ImGui.IsItemClicked(ImGuiMouseButton.Right)){rightKey=k;ImGui.OpenPopup("cardTools");}
  bool fav=cfg.Favorites.Contains(k),mark=selection.Contains(k);
  bool? on=EnabledNow(k);
  var mouse=ImGui.GetMousePos()-p;
  var name=list[k];
  float r=(Glass?17:9)*u;
  float info=grid?s.Y-66*u:0;
  Paint(p,s,hover&&!grid?active:panel,r);
  if(grid)ImageBox(Str(c,"pic"),p+Vector2.One,Pt(s.X-2,info),r);
  else ImageBox(Str(c,"pic"),p+Pt((batch?51:10)*u,8*u),Pt(88*u,s.Y-16*u),7*u);
  var star=grid?Pt(s.X-26*u,26*u):Pt(s.X-128*u,s.Y/2);
  var quick=grid?Pt(26*u,26*u):Pt(s.X-168*u,s.Y/2);
  bool showQuick=!batch&&hover&&Arr(c,"models").Count>0;
  bool inQuick=showQuick&&Vector2.Distance(mouse,quick)<20*u,inStar=!batch&&hover&&Vector2.Distance(mouse,star)<20*u;
  if(batch)DrawCheck(p+Pt(14*u,grid?14*u:s.Y/2-11*u),mark);
  else if(hover||fav)RoundButton(p+star,"Star",inStar,fav);
  if(showQuick)RoundButton(p+quick,"Shirt",inQuick,false);
  var at=grid?Pt(14*u,info+12*u):Pt((batch?152:112)*u,12*u);
  string category=Str(c,"cat");
  string meta=string.Join("  ·  ",new[]{Author(k),Part(k)==""?category:Part(k),grid?"":Str(c,"body"),grid?"":Tag(k)}.Where(x=>!string.IsNullOrWhiteSpace(x)));
  float room=s.X-at.X-(grid?14:200)*u;
  Label(p+at,name,ink,F*1.06f,false,room,true);
  Label(p+at+Pt(0,26*u),meta,muted,F*.87f,false,room-(grid?44*u:0));
  var toggle=grid?s-Pt(48*u,31*u):Pt(s.X-51*u,s.Y/2-10*u);
  if(on.HasValue)ToggleDraw(p+toggle,on.Value);else Icon("CircleAlert",p+toggle+Pt(9*u,0),20*u,muted);
  if(mark&&batch)Border(p,s,teal,r,2*u);else if(hover)Border(p,s,rim,r,1.5f*u);
  bool inToggle=!batch&&mouse.X>=toggle.X-8*u&&Math.Abs(mouse.Y-toggle.Y-10*u)<16*u;
  if(hover)ImGui.SetTooltip(inQuick?"直接穿上":inStar?fav?"取消收藏":"收藏":inToggle?on.HasValue?on.Value?"已启用，点击停用":"未启用，点击启用":"请检查 Penumbra 合集":name+"\n"+(batch?"点击勾选":"点击查看详情，右键加标签"));
  if(!clicked)return false;
  if(batch)Mark(k);
  else if(inQuick){RequestFit(k);return true;}
  else if(inStar)FlipFav(k);
  else if(inToggle&&on.HasValue)ToggleOne(k,!on.Value);
  else{Inspect(k);return true;}
  return false;
 }
 string ToolPage(){
  var src=detail["sources"] as JsonObject;
  var first=src?.FirstOrDefault().Key??"";
  return first.StartsWith("dance:")?"更换舞蹈":first.StartsWith("h")&&!first.Contains(':')?"更换发型":"更换装备";
 }
 int detailTab=-1;
 string detailFor="";
 void Details(){
  string k=focus;
  if(B("返回"+(lastPage is "我的衣柜" or "我的收藏"?lastPage:"我的衣柜"))){
   if(lastPage is "我的衣柜" or "我的收藏")section=lastPage;else Navigate("我的衣柜");
   return;
  }
  if(k==""||!list.ContainsKey(k)){Hint("模组已更新，请重新选择。");return;}
  Same();if(B("在 Penumbra 中查看"))Jump(k);
  Same();if(B("打开模组文件夹"))OpenDir(Path.Combine(path,k));
  Same();ImGui.PushStyleColor(ImGuiCol.Text,danger);bool drop=B("删除");ImGui.PopStyleColor();
  if(ImGui.IsItemHovered())ImGui.SetTooltip("从 Penumbra 和硬盘上删掉这个模组");
  if(drop)DeleteMod(k);
  Gap(2);
  try{LoadModSettings(k);ReadModSettings(k);}
  catch(Exception e){setLive=false;setError="读不到这个模组的设置  "+Brief(e.Message,80);}
  var origin=P();float width=W();
  var size=Pt(Math.Clamp(width*.36f,216*u,372*u),0);size.Y=size.X/1.6f;
  bool clicked=Hit("cover",origin,size,out var hover);
  DropCover(k);
  ImageBox(Str(detail,"pic"),origin,size,12*u,"Image",true,note:false);
  Border(origin,size,hover?gold:edge,12*u,hover?2:1);
  bool bare=Str(detail,"pic")=="";
  if(hover||bare){
   var foot=origin+Pt(1,size.Y-34*u);
   if(!bare)Rect(foot,Pt(size.X-2,33*u),Col(0x101b29,.84f),7*u);
   Label(foot+Pt(size.X/2,16*u),bare?"还没有封面":"点击换图，也可以拖图片进来",bare?muted:Vector4.One,F*.92f,true,size.X-12*u);
  }
  float half=(size.X-9*u)/2;
  At(origin+Pt(0,size.Y+10*u));if(WideButton("capture","截图做封面","Image",half,bare,38)){BeginPhoto(k);return;}
  At(origin+Pt(half+9*u,size.Y+10*u));bool choose=WideButton("choosePic","选图片","FolderOpen",half,false,38);
  if(clicked||choose){
   var root=path;
   ChooseFile("设置个人封面",f=>{if(root==path&&list.ContainsKey(k)&&!Busy)Run("cover",new JsonObject{{"file",f}},new[]{k});else message="当前状态已变化，请重新选择封面";},".png,.jpg,.jpeg,.webp");
  }
  At(origin+Pt(0,size.Y+56*u));if(CoverRow(k,size.X))return;
  float bottom=origin.Y+size.Y+94*u;
  At(origin+Pt(size.X+22*u,0));ImGui.BeginGroup();
  try{
   var c=cards.GetValueOrDefault(k);
   var title=Str(detail,"title",list[k]);
   Caption(Fit(title,W(),F*1.25f));
   if(ImGui.IsItemHovered())ImGui.SetTooltip(title);
   string author=Author(k);
   Hint(string.Join("   ·   ",new[]{author,Str(c,"cat"),Str(c,"v")}.Where(q=>q!="")));
   Hint(Part(k)+"   "+Gender(k)+"   "+Tag(k));
   if(setLive){
    var p=P();string word=setOn?"已启用":"未启用";
    if(Hit("modOn",p,Pt(54*u+Measure(word),30*u),out var over))EnableHere(k,!setOn);
    ToggleDraw(p+Pt(0,5*u),setOn);Label(p+Pt(46*u,15*u-F/2),word,setOn?good:muted,F);
    if(over)ImGui.SetTooltip((setOn?"点击停用":"点击启用")+"  ·  合集「"+setCollectionName+"」");
   }
   if(Primary("汉化此模组")){selection.Clear();selection.Add(k);trSearch="";Navigate("批量汉化");}
   if(detail["sources"] is JsonObject src&&src.Count>0){Same();if(B(ToolPage())){selection.Clear();selection.Add(k);Navigate(ToolPage());}}
   Same();if(B(cfg.Favorites.Contains(k)?"取消收藏":"收藏"))FlipFav(k);
   if(CoatButton(k))return;
   if(B("为什么没生效？")){ScanConflict(k);Navigate("冲突处理");return;}
   if(ImGui.IsItemHovered())ImGui.SetTooltip("按角色实际合集检查穿戴、选项、缺失文件和覆盖关系");
   Same();if(CheckNeeds(k))return;
   if(author!=""&&author!="未知作者"){
    Same();if(B("作者的其他模组")){Navigate("我的衣柜");search=author;return;}
   }
  }finally{ImGui.EndGroup();}
  At(Pt(origin.X,Math.Max(ImGui.GetItemRectMax().Y,bottom)+16*u));
  CoverChoice(k);
  int options=setGroups.Count,wear=Arr(detail,"wear").Count;
  if(detailFor!=k){detailFor=k;detailTab=options>0||wear==0?0:1;}
  string[] names={"模组设置"+(options>0?"  "+setRoots.Count(g=>Shown(g,false)):""),"试穿"+(wear>0?"  "+wear:""),"作者说明","分类与更多"};
  for(int i=0;i<names.Length;i++){if(i>0)Same();if(Tab(names[i]+"##detail"+i,detailTab==i))detailTab=i;}
  Gap(2);
  switch(detailTab){
   case 0:SettingsPanel(k);break;
   case 1:FitPanel(k);if(wear==0&&fitNote==""&&Str(detail,"cat") is not ("服装" or "饰品"))Hint("这个模组没有可以试穿的装备。");break;
   case 2:
    if(Str(detail,"desc")!=""){Wrap(Str(detail,"desc"));Hover13(Str(detail,"desc"));}else Hint("作者没有写说明。");
    Detail13(k);break;
   default:MoreDetails(k);break;
  }
 }
 void MoreDetails(string k){
  CorrectProfile(k);
  Div();Gold("替换目标    ·    "+Str(detail,"total")+" 项资源");
  if(detail["sources"] is JsonObject sources&&sources.Count>0)Wrap(string.Join("  /  ",sources.Select(v=>v.Value?.ToString())));
  else Hint("未识别到可迁移的装备、舞蹈或发型。");
  var clashes=Arr(detail,"clashes");
  if(clashes.Count>0){Gold("以下模组也使用相同路径");Wrap(string.Join("  /  ",clashes.Select(v=>v.ToString())));}
  Div();SplitOptions();
 }
}
