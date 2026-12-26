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
  if(!checkedStates.TryGetValue(k,out var b)){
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
  var fill=primary?gold:hover?active:panel;
  if(primary&&hover)fill=Glass?Col(0x075bb5):Col(0xffe3ae);
  Paint(p,s,fill,(Glass?19:7)*u,!primary);
  var tint=primary?(Glass?Vector4.One:Col(0x302216)):ink;
  float px=Math.Min(F,(width-39*u)/Math.Max(1,Measure(text)/F));
  Icon(icon,p+Pt((width-Measure(text,px/F)-28*u)/2,s.Y/2-10*u),20*u,tint);
  Label(p+s/2+Pt(14*u,0),text,tint,px,true,0,primary);
  return hit;
 }
 bool FindBox(string key,ref string txt,string hint,float width){
  var p=P();
  ImGui.PushStyleVar(ImGuiStyleVar.FramePadding,Pt(12*u,11*u));
  bool changed;
  try{
   ImGui.SetNextItemWidth(width);
   changed=ImGui.InputTextWithHint("##"+key,"     "+hint,ref txt,165);
  }finally{ImGui.PopStyleVar();}
  if(txt.Length==0&&!ImGui.IsItemActive())Icon("Search",p+Pt(8*u,10*u),20*u,muted);
  return changed;
 }
 void Mark(string k){if(!selection.Remove(k))selection.Add(k);if(filter=="已选")InvalidateOrder();}
 void DrawCheck(Vector2 pos,bool selected){
  Paint(pos,Pt(23*u,23*u),selected?active:low,4*u);
  if(selected)Icon("Check",pos+new Vector2(2*u),19*u,teal);
 }
 int Remaining(string k)=>cards.GetValueOrDefault(k)?["left"]?.GetValue<int>()??0;
 long InstalledAt(string k)=>cards.GetValueOrDefault(k)?["date"]?.GetValue<long>()??0;
 bool SearchMatch(string k,string txt){
  if(string.IsNullOrWhiteSpace(txt))return true;
  var c=cards.GetValueOrDefault(k);
  bool Has(string s)=>s!=null&&s.Contains(txt,StringComparison.OrdinalIgnoreCase);
  return Has(Part(k))||Has(Gender(k))||Has(Str(c,"sizes"))||Has(k)||Has(list.GetValueOrDefault(k))||Has(Author(k))||Has(Tag(k))||Has(Str(c,"body"))||Has(Str(c,"cat"));
 }
 // Reuse completed searches while ImGui redraws the same page every frame.
 List<string> lastOrder;
 (string page,string term,string category,string order,int count,int selected) lastQuery;
 void InvalidateOrder()=>lastOrder=null;
 List<string> DisplayOrder(bool translating){
  string query=translating?trSearch:search;
  var criteria=(section,query,translating?"全部":filter,translating?"最近安装":sort,list.Count,filter=="已选"?selection.Count:0);
  if(lastOrder!=null&&criteria==lastQuery)return lastOrder;
  var items=list.Keys.Where(k=>{
   if(translating)return SearchMatch(k,query);
   if(section=="我的收藏"&&!cfg.Favorites.Contains(k)||section=="关注作者"&&!cfg.Authors.Contains(Author(k)))return false;
   var c=cards.GetValueOrDefault(k);
   bool ok=filter switch{"待译"=>Remaining(k)>0,"已选"=>selection.Contains(k),"已备份"=>Yes(c,"bk"),"全部"=>true,_=>filter==Str(c,"cat")};
   return ok&&SearchMatch(k,query)&&MatchesFilters(k,c);
  });
  lastQuery=criteria;
  return lastOrder=(criteria.Item4 switch{"名称排序"=>items.OrderBy(k=>list[k]),"作者排序"=>items.OrderBy(Author),_=>items.OrderByDescending(InstalledAt)}).ToList();
 }
 void Wardrobe(){
  var start=P();float w=W();
  Caption(section);
  int count=list.Count;
  Label(start+Pt(128*u,5*u),count+" 个模组",muted,F*.93f,false,Math.Max(10,w-412*u));
  At(start+Pt(w-270*u,0));
  if(WideButton("batch",batch?"退出选择":"批量选择","ListChecks",130*u))batch=!batch;
  Same();if(WideButton("install","安装模组","Plus",128*u,true))Navigate("下载中心");
  At(start+Pt(0,55*u));
  if(FindBox("find",ref search,"搜索模组、作者或标签",Math.Max(105*u,w-382*u)))page=0;
  Same();if(MenuChoice("cats",ref filter,categories,125*u))page=0;
  Same();if(MenuChoice("sort",ref sort,sorts,130*u))page=0;
  Same();if(IconButton("grid","LayoutGrid","封面视图",38*u,cfg.Grid)){cfg.Grid=true;page=0;Save();}
  Same();if(IconButton("list","List","列表视图",38*u,!cfg.Grid)){cfg.Grid=false;page=0;Save();}
  Filters();QuickTags();
  var keys=DisplayOrder(false);
  bool grid=cfg.Grid;
  int cols=grid?w>=772*u?3:2:1;
  int limit=grid?2*cols:6;
  page=Math.Clamp(page,0,Math.Max(0,(keys.Count-1)/limit));
  var shown=keys.Skip(page*limit).Take(limit).ToArray();
  if(batch){
   BatchLabels();
   if(B("本页全选"))selection.UnionWith(shown);
   Same();if(B("清空"))selection.Clear();
   Same();if(Primary("汉化所选 ("+selection.Count+")")){trSearch="";Navigate("批量汉化");}
   Same();if(B("存为搭配"))Navigate("搭配方案");
   if(w>670*u){Same();if(B("导出"))Navigate(selection.Count>1?"合并模组":"导出与拆分");}
  }else Gap(1);
  if(shown.Length==0){
   Gap(18*u);
   Gold(!connected?"等待 Penumbra 连接":section=="我的收藏"?"这里暂时没有收藏的模组":section=="关注作者"?"在模组详情中关注作者，即可在这里找到作品。":"没有找到匹配的模组");
   Hint("可以把 PMP、TTMP2、ZIP、RAR 或 7Z 文件拖入星匣。");
   if(B("查看图文教程"))Navigate("新手教程");return;
  }
  var a=P();float gap=grid?17*u:7*u;
  var cw=(w-(cols-1)*gap)/cols;
  float ch=grid?Math.Clamp(cw*.50f+86*u,195*u,236*u):76*u;
  if(grid&&!expanded&&!batch){
   float room=ImGui.GetContentRegionAvail().Y-gap-(keys.Count>limit?59:38)*u;
   ch=Math.Min(ch,Math.Max(176*u,room/2));
  }
  for(int i=0;i<shown.Length;i++){
   var key=shown[i];var p=a+Pt(i%cols*(cw+gap),i/cols*(ch+gap));
   if(Card(key,p,Pt(cw,ch),grid))return;
  }
  if(keys.Count>limit)Pager("closet",ref page,keys.Count,limit);
  else Hint(batch?"勾选会跨页保留。选好后点击「汉化所选」。":DropAvailable?"点击封面查看详情。将模组包拖入窗口即可导入。":"点击封面查看详情。拖放不可用时请用「安装模组」。");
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
  float info=grid?s.Y-86*u:0;
  Paint(p,s,panel,r);
  if(grid)ImageBox(Str(c,"pic"),p+Vector2.One,Pt(s.X-2,info),r);
  else ImageBox(Str(c,"pic"),p+Pt((batch?51:12)*u,9*u),Pt(97*u,s.Y-18*u),7*u);
  var star=grid?Pt(s.X-30*u,29*u):Pt(s.X-151*u,s.Y/2);
  var tint=fav?Col(0xffd073):Vector4.One;
  if(!batch){
   DL.AddCircleFilled(p+star,16*u,C(Col(0x161b25,.8f)),24);
   Icon("Star",p+star-new Vector2(10*u),20*u,tint);
   if(fav)DL.AddCircleFilled(p+star,4.5f*u,C(tint),8);
  }else DrawCheck(p+Pt(14*u,grid?14*u:s.Y/2-11*u),mark);
  var at=grid?Pt(15*u,info+15*u):Pt((batch?163:123)*u,13*u);
  string category=Str(c,"cat");
  string meta=string.Join("  ·  ",new[]{Author(k),Part(k)==""?category:Part(k),grid?"":Str(c,"body"),grid?"":Tag(k)}.Where(x=>!string.IsNullOrWhiteSpace(x)));
  Label(p+at,name,ink,F*1.06f,false,s.X-at.X-(grid?12:180)*u,true);
  Label(p+at+Pt(0,29*u),meta,muted,F*.87f,false,s.X-at.X-(grid?124:185)*u);
  var toggle=grid?s-Pt(50*u,38*u):Pt(s.X-51*u,s.Y/2-10*u);
  Label(p+toggle-Pt(55*u,-2*u),on==null?"未读取":on.Value?"已启用":"未启用",on==true?good:muted,F*.84f);
  if(on.HasValue)ToggleDraw(p+toggle,on.Value);else Icon("CircleAlert",p+toggle+Pt(9*u,0),20*u,muted);
  if(hover||mark&&batch)Border(p,s,mark&&batch?teal:gold,r,2*u);
  var quick=Pt(34*u,29*u);
  bool showQuick=grid&&!batch&&fitting==null&&Arr(c,"models").Count>0;
  bool inQuick=showQuick&&Vector2.Distance(mouse,quick)<22*u;
  if(showQuick){
   DL.AddCircleFilled(p+quick,16*u,C(Col(0x161b25,.85f)),24);
   Icon("Shirt",p+quick-new Vector2(11*u),22*u,inQuick?gold:Vector4.One);
  }
  bool inStar=!batch&&Vector2.Distance(mouse,star)<=22*u;
  bool inToggle=!batch&&mouse.X>=toggle.X-58*u&&Math.Abs(mouse.Y-toggle.Y-10*u)<17*u;
  if(hover)ImGui.SetTooltip(inQuick?"快速试穿 · 每个部位取首个候选":inStar?fav?"取消收藏":"收藏":inToggle?on.HasValue?"切换当前合集的启用状态":"请检查 Penumbra 合集":name+"   ·   "+(batch?"点击勾选":"查看详情"));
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
 void Details(){
  string k=focus;
  if(B("返回"+(lastPage is "我的衣柜" or "我的收藏" or "关注作者"?lastPage:"我的衣柜"))){
   if(lastPage is "我的衣柜" or "我的收藏" or "关注作者")section=lastPage;else Navigate("我的衣柜");
   return;
  }
  if(k==""||!list.ContainsKey(k)){Hint("模组已更新，请重新选择。");return;}
  Same();if(B("在 Penumbra 中查看"))Jump(k);
  Same();if(B("打开模组文件夹"))OpenDir(Path.Combine(path,k));
  Gap(2);
  var origin=P();float width=W();
  var size=Pt(Math.Clamp(width*.431f,224*u,418*u),226*u);
  bool clicked=Hit("cover",origin,size,out var hover);
  DropCover(k);
  ImageBox(Str(detail,"pic"),origin,size,12*u,"Image",true);
  Border(origin,size,hover?gold:edge,12*u,hover?2:1);
  var foot=origin+Pt(1,size.Y-38*u);
  Rect(foot,Pt(size.X-2,37*u),Col(0x101b29,.84f),7*u);
  Label(foot+Pt(size.X/2,18*u),DropAvailable?"拖入图片或点击更换封面":"点击设置封面",Vector4.One,F*.92f,true,size.X-12*u);
  if(clicked){
   var root=path;
   ChooseFile("设置个人封面",f=>{if(root==path&&list.ContainsKey(k)&&!Busy)Run("cover",new JsonObject{{"file",f}},new[]{k});else message="当前状态已变化，请重新选择封面";},".png,.jpg,.jpeg,.webp");
  }
  var x=origin+Pt(size.X+21*u,0);
  At(x);ImGui.BeginGroup();
  try{
   var c=cards.GetValueOrDefault(k);
   var title=Str(detail,"title",list[k]);
   Caption(Fit(title,W(),F*1.25f));
   if(ImGui.IsItemHovered())ImGui.SetTooltip(title);
   string author=Author(k);
   Hint(string.Join("   ·   ",new[]{author,Str(c,"cat"),Str(c,"v")}.Where(q=>q!="")));
   if(B(cfg.Favorites.Contains(k)?"取消收藏":"收藏"))FlipFav(k);
   if(author!=""&&author!="未知作者"){
    Same();if(B(cfg.Authors.Contains(author)?"取消关注":"关注作者")){
     if(!cfg.Authors.Remove(author))cfg.Authors.Add(author);Save();
    }
   }
   var on=EnabledNow(k);
   if(on.HasValue){Same();if(B(on.Value?"停用":"启用"))ToggleOne(k,!on.Value);}
   if(Primary("汉化此模组")){selection.Clear();selection.Add(k);trSearch="";Navigate("批量汉化");}
   if(detail["sources"] is JsonObject src&&src.Count>0){Same();if(B(ToolPage())){selection.Clear();selection.Add(k);Navigate(ToolPage());}}
   Hint(Part(k)+"   "+Gender(k)+"   "+Tag(k));
  }finally{ImGui.EndGroup();}
  At(Pt(origin.X,Math.Max(P().Y,origin.Y+size.Y+13*u)));
  if(WideButton("capture","拍摄封面","Image",145*u,true))BeginPhoto(k);
  Same();Hint("截取试穿画面并裁剪。仅更换星匣个人封面，保留作者原图。");
  FitPanel(k);CorrectProfile(k);
  Div();Gold("替换目标    ·    "+Str(detail,"total")+" 项资源");
  if(detail["sources"] is JsonObject sources&&sources.Count>0)Wrap(string.Join("  /  ",sources.Select(v=>v.Value?.ToString())));
  else Hint("未识别到可迁移的装备、舞蹈或发型。");
  var clashes=Arr(detail,"clashes");
  if(clashes.Count>0){Gold("以下模组也使用相同路径");Wrap(string.Join("  /  ",clashes.Select(v=>v.ToString())));}
  if(Str(detail,"desc")!=""){Div();Gold("作者说明");Wrap(Str(detail,"desc"));}
  Div();SplitOptions();
 }
}
