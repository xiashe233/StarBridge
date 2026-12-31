using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Linq;
using System.Numerics;
using System.Collections.Generic;
using System.Diagnostics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;
namespace StarBridge;
public sealed partial class Plugin{
 static readonly string[] tabs={"模组管理","汉化中心","模组工坊","检测修复","系统设置"};
 static readonly string[] tabIcons={"Boxes","Languages","Hammer","ShieldCheck","Settings"};
 static readonly (string title,string icon)[][] Nav={
  new[]{("模组",""),("首页","LayoutGrid"),("我的衣柜","Shirt"),("当前穿搭","Eye"),("下载中心","Download"),("安装记录","History"),("收藏与搭配",""),("我的收藏","Star"),("我的精选","Gem"),("搭配方案","Layers"),("自动换装","RefreshCw"),("我的标签","BookMarked")},
  new[]{("翻译",""),("批量汉化","Languages"),("词库与记忆","BookMarked"),("翻译接口","Plug")},
  new[]{("改装",""),("更换目标","Shirt"),("升级旧包","PackageOpen"),("导出与拆分","Files")},
  new[]{("检测",""),("模组体检","ScanLine"),("冲突处理","Layers"),("整理",""),("空间清理","Files"),("备份与恢复","RotateCcw")},
  new[]{("偏好设置",""),("目录与监听","FolderOpen"),("翻译方式","Languages"),("提醒设置","Bell"),("试穿与快捷键","RefreshCw"),("外观主题","Palette"),("菜单设置","Settings"),("帮助",""),("新手教程","BookOpen"),("免责声明","ShieldCheck"),("关于星匣","Info")}
 };
 // One menu entry can hold several related pages. They appear as tabs beside the title.
 static readonly (string host,(string tab,string page)[] pages)[] Hubs={
  ("我的衣柜",new[]{("衣柜","我的衣柜"),("试衣间","试衣间")}),
  ("当前穿搭",new[]{("装备","当前穿搭"),("用了哪些模组","身上模组")}),
  ("搭配方案",new[]{("我的搭配","搭配方案"),("穿搭日历","穿搭日历")}),
  ("词库与记忆",new[]{("个人词库","个人词库"),("翻译记忆","翻译记忆")}),
  ("翻译接口",new[]{("接口","翻译接口"),("用量与预估","用量与预估")}),
  ("更换目标",new[]{("批量","批量换装备"),("装备","更换装备"),("舞蹈","更换舞蹈"),("发型","更换发型")}),
  ("模组体检",new[]{("缺失与修复","模组体检"),("前置检测","前置检测")}),
  ("冲突处理",new[]{("角色当前冲突","冲突处理"),("全部重叠","资源重叠")}),
  ("空间清理",new[]{("占用","空间管理"),("重复模组","重复清理"),("回收站","回收站")}),
  ("备份与恢复",new[]{("退回旧版","版本备份"),("还原译文","备份还原"),("撤销安装","撤销安装"),("独立备份","备份管理"),("修复记录","修复记录")}),
  ("试穿与快捷键",new[]{("","试穿与重绘")}),
  ("目录与监听",new[]{("目录与监听","目录与监听"),("网站封面","浏览器组件")})
 };
 // Pages that were removed or folded away. Old links and tutorials still land somewhere useful.
 static readonly Dictionary<string,string> Moved=new(){{"快捷衣柜","试穿与重绘"},{"关注作者","我的衣柜"},{"最近试穿","我的衣柜"},{"合并模组","导出与拆分"}};
 static string HostOf(string page){
  if(page=="模组详情")return "我的衣柜";
  foreach(var hub in Hubs)if(hub.pages.Any(x=>x.page==page))return hub.host;
  return page;
 }
 static string FirstPage(string title){
  foreach(var hub in Hubs)if(hub.host==title)return hub.pages[0].page;
  return title;
 }
 void PageHead(string sub=""){
  string host=HostOf(section);var tabs=Hubs.FirstOrDefault(h=>h.host==host).pages;
  if(tabs==null||tabs.Length<2){Head(host,sub);return;}
  var p=P();float width=W();ImGui.Dummy(Pt(1,F*1.45f));
  float x;using(titleFace?.Push())x=Measure(host)+20*u;
  float h=31*u,y=0;
  Label(p+Pt(0,h/2-F*.68f),host,ink,F*1.25f,false,0,true);
  float total=tabs.Sum(t=>Measure(t.tab)+26*u);
  Rect(p+Pt(x,y),Pt(total+6*u,h),low,9*u);Border(p+Pt(x,y),Pt(total+6*u,h),edge,9*u);
  float at=x+3*u;
  foreach(var (tab,page) in tabs){
   float w=Measure(tab)+26*u;bool on=section==page;
   bool go=Hit("tab/"+page,p+Pt(at,y+3*u),Pt(w,h-6*u),out var over);
   if(on||over)Rect(p+Pt(at,y+3*u),Pt(w,h-6*u),on?active:panel,7*u);
   Label(p+Pt(at+w/2,y+h/2),tab,on?teal:over?ink:muted,F,true);
   if(over&&pageInfo.TryGetValue(page,out var about))ImGui.SetTooltip(about);
   if(go&&!on)Navigate(page);
   at+=w;
  }
  if(sub!=""&&width>at+Measure(sub)+290*u)Label(p+Pt(at+18*u,(h-F)/2),sub,muted,F*.88f);
  At(p+Pt(0,h+2*u));ImGui.Dummy(Pt(1,1));
 }
 static readonly string[] modes={"保守","智能","专用目录"};
 string lastPage="我的衣柜",lastContent="";
 bool pendingWords,batch;
 Vector4 bg,panel,gold,ink,active,edge,muted,teal,bar,side,low,good,main,mainOver,onMain,danger,pop,rim;
 static float roundness=1;
 float u=1;
 bool Glass=>cfg.Theme==1;
 bool Silver=>cfg.Theme==2;
 static Vector4 Col(int rgb,float a=1)=>new(((rgb>>16)&255)/255f,((rgb>>8)&255)/255f,(rgb&255)/255f,a);
 static uint C(Vector4 c)=>ImGui.ColorConvertFloat4ToU32(c);
 static Vector2 Pt(float x,float y)=>new(x,y);
 static Vector2 P()=>ImGui.GetCursorScreenPos();
 static float W()=>ImGui.GetContentRegionAvail().X;
 static ImDrawListPtr DL=>ImGui.GetWindowDrawList();
 static void At(Vector2 p)=>ImGui.SetCursorScreenPos(p);
 static bool Mini(string s)=>ImGui.Button(s);
 static void Gap(float v=6)=>ImGui.Dummy(new Vector2(1,v));
 float F=>ImGui.GetFontSize();
 int pushes,vars;
 void Style(){
  pushes=vars=0;
  u=Math.Clamp(F/17f,.82f,1.8f);
  if(Glass){
   bg=Col(0xe0effb,.94f);panel=Col(0xffffff,.78f);bar=Col(0xf9fcff,.83f);side=Col(0xeaf5fd,.78f);
   gold=Col(0x0768ca);ink=Col(0x132a42);muted=Col(0x475d76);good=Col(0x007559);
   edge=Col(0x98b7d0,.64f);teal=Col(0x005baa);active=Col(0xaddcfd,.9f);low=Col(0xffffff,.7f);
   main=gold;mainOver=Col(0x0659c0);onMain=Vector4.One;danger=Col(0xb3263a);pop=Col(0xe9f6ff,.98f);rim=Col(0xffffff,.95f);
  }else if(Silver){
   // Cold silver on ink. The pale blue comes from the star in icon.png and marks only what is selected.
   bg=Col(0x12151b,.985f);panel=Col(0x1b2028);bar=Col(0x151920);side=Col(0x0f1217);
   gold=Col(0xcfdcec);ink=Col(0xeef1f5);muted=Col(0x9aa5b4);good=Col(0xa6d9c4);
   edge=Col(0x2d343f);teal=Col(0xb9d9ff);active=Col(0x273246);low=Col(0x0c0e12);
   main=Col(0xdde6f1);mainOver=Col(0xffffff);onMain=Col(0x12151b);danger=Col(0xf0929c);pop=Col(0x181c24,.99f);rim=Col(0x4a5464);
  }else{
   bg=Col(0x202733,.988f);panel=Col(0x2e3644);bar=Col(0x262d3a);side=Col(0x191f29);
   gold=Col(0xf0d19a);ink=Col(0xf4f3ec);muted=Col(0xb8c3d2);good=Col(0x91e7c9);
   edge=Col(0x48515f);teal=Col(0xabe7fc);active=Col(0x265367);low=Col(0x171d27);
   main=gold;mainOver=Col(0xffe8b4);onMain=Col(0x302216);danger=Col(0xf7a08f);pop=Col(0x1d2836,.99f);rim=Col(0x97866a);
  }
  roundness=Silver?.5f:1;
  void color(ImGuiCol name,Vector4 value){ImGui.PushStyleColor(name,value);pushes++;}
  void num(ImGuiStyleVar name,float value){ImGui.PushStyleVar(name,value);vars++;}
  void pair(ImGuiStyleVar name,float x,float y){ImGui.PushStyleVar(name,Pt(x*u,y*u));vars++;}
  color(ImGuiCol.TitleBg,bar);color(ImGuiCol.TitleBgActive,Glass?Col(0xb9ddfa):Silver?bar:Col(0x253855));
  color(ImGuiCol.WindowBg,bg);color(ImGuiCol.ChildBg,Vector4.Zero);color(ImGuiCol.PopupBg,pop);
  color(ImGuiCol.Border,edge);color(ImGuiCol.Text,ink);color(ImGuiCol.TextDisabled,muted);
  color(ImGuiCol.Button,Glass?Col(0xffffff,.74f):Silver?Col(0x232933):Col(0x36404e));color(ImGuiCol.ButtonHovered,active);color(ImGuiCol.ButtonActive,active);
  color(ImGuiCol.FrameBg,low);color(ImGuiCol.FrameBgHovered,panel);color(ImGuiCol.FrameBgActive,active);
  color(ImGuiCol.CheckMark,gold);color(ImGuiCol.Separator,edge);color(ImGuiCol.Header,active);color(ImGuiCol.HeaderActive,active);color(ImGuiCol.HeaderHovered,active);
  color(ImGuiCol.ScrollbarBg,Vector4.Zero);color(ImGuiCol.ScrollbarGrab,edge);color(ImGuiCol.TextSelectedBg,active);
  num(ImGuiStyleVar.FrameRounding,(Glass?16:Silver?4:7)*u);num(ImGuiStyleVar.WindowRounding,(Glass?23:Silver?7:13)*u);num(ImGuiStyleVar.PopupRounding,(Glass?14:Silver?4:7)*u);
  num(ImGuiStyleVar.ChildRounding,10*u*roundness);num(ImGuiStyleVar.ScrollbarSize,8*u);num(ImGuiStyleVar.WindowBorderSize,1);
  num(ImGuiStyleVar.FrameBorderSize,.8f);pair(ImGuiStyleVar.FramePadding,13,9);pair(ImGuiStyleVar.ItemSpacing,11,11);
  pair(ImGuiStyleVar.ItemInnerSpacing,8,6);pair(ImGuiStyleVar.WindowPadding,12,9);
  color(ImGuiCol.BorderShadow,Vector4.Zero);color(ImGuiCol.ResizeGrip,Vector4.Zero);color(ImGuiCol.ResizeGripHovered,edge);color(ImGuiCol.ResizeGripActive,teal);
 }
 // Windows that place everything by hand need no padding. Tooltips and menus do.
 static bool BeginBare(string name,ImGuiWindowFlags flags){
  ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,Vector2.Zero);
  try{return ImGui.Begin(name,flags);}finally{ImGui.PopStyleVar();}
 }
 void Unstyle(){ImGui.PopStyleVar(vars);ImGui.PopStyleColor(pushes);}
 static void Rect(Vector2 p,Vector2 size,Vector4 fill,float round=0){DL.AddRectFilled(p,p+size,C(fill),round*roundness);}
 static void Border(Vector2 p,Vector2 size,Vector4 col,float r=0,float line=1){DL.AddRect(p,p+size,C(col),r*roundness,ImDrawFlags.None,line);}
 static void Grad(Vector2 p,Vector2 s,Vector4 a,Vector4 b){DL.AddRectFilledMultiColor(p,p+s,C(a),C(a),C(b),C(b));}
 static void Line(Vector2 p,Vector2 q,Vector4 c,float thick=1)=>DL.AddLine(p,q,C(c),thick);
 // The four pointed star of the logo, drawn as four slim kites so it stays crisp at any size.
 static void Star(Vector2 c,float r,Vector4 color){
  uint tint=C(color);float w=r*.17f;
  Vector2 a=c-Pt(0,r),b=c+Pt(r*.72f,0),d=c+Pt(0,r),e=c-Pt(r*.72f,0);
  Vector2 ne=c+Pt(w,-w),se=c+Pt(w,w),sw=c+Pt(-w,w),nw=c+Pt(-w,-w);
  DL.AddQuadFilled(a,ne,c,nw,tint);DL.AddQuadFilled(b,se,c,ne,tint);
  DL.AddQuadFilled(d,sw,c,se,tint);DL.AddQuadFilled(e,nw,c,sw,tint);
 }
 // A hairline that fades out instead of a full separator.
 static void Fade(Vector2 p,float width,Vector4 color){
  uint solid=C(color),clear=C(new Vector4(color.X,color.Y,color.Z,0));
  DL.AddRectFilledMultiColor(p,p+Pt(width,1),solid,clear,clear,solid);
 }
 void Chevron(Vector2 c,bool open,Vector4 color){
  float a=4*u;
  if(open){Line(c+Pt(-a,-a*.5f),c+Pt(0,a*.5f),color,1.4f*u);Line(c+Pt(0,a*.5f),c+Pt(a,-a*.5f),color,1.4f*u);}
  else{Line(c+Pt(-a*.5f,-a),c+Pt(a*.5f,0),color,1.4f*u);Line(c+Pt(a*.5f,0),c+Pt(-a*.5f,a),color,1.4f*u);}
 }
 void Head(string text,string sub=""){
  var p=P();float w=W();ImGui.Dummy(Pt(1,F*1.45f));
  float len;using(titleFace?.Push())len=Measure(text);
  Label(p,text,ink,F*1.25f,false,0,true);
  float x=len+18*u;
  if(sub!=""){Label(p+Pt(x,F*.36f),sub,muted,F*.88f,false,w-x);return;}
  Star(p+Pt(x+4*u,F*.72f),6*u,teal);Fade(p+Pt(x+16*u,F*.72f),Math.Max(0,Math.Min(w-x-16*u,420*u)),edge);
 }
 void Paint(Vector2 p,Vector2 s,Vector4 fill,float r,bool rim=true){
  Rect(p,s,fill,r);
  if(Glass){
   Rect(p+Pt(1,1),Pt(s.X-2,Math.Max(1,s.Y*.54f)),Col(0xffffff,.11f),r);
   Line(p+Pt(r,1),p+Pt(s.X-r,1),Col(0xffffff,.86f),1.3f);
  }
  if(rim)Border(p,s,Glass?Col(0xffffff,.94f):edge,r);
 }
 IDalamudTextureWrap Tex(string f){
  try{if(textures!=null&&!string.IsNullOrEmpty(f)){
   var tex=textures.GetFromFile(f).GetWrapOrEmpty();
   if(tex.Width>1&&tex.Height>1)return tex;
  }}catch{}
  return null;
 }
 string atlas;
 void Icon(string name,Vector2 pos,float sideLen,Vector4 color){
  if(name=="Gem"){
   var logo=Tex(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(exe)),"icon.png"));
   if(logo!=null){
    if(Glass)Rect(pos,new Vector2(sideLen),Col(0x244364),sideLen*.32f);
    DL.AddImage(logo.Handle,pos,pos+new Vector2(sideLen),Vector2.Zero,Vector2.One,0xffffffff);
    return;
   }
  }
  int idx=Array.IndexOf(artKeys,name);if(idx<0)return;
  atlas??=Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(exe))??"","Icons.png");
  var tex=Tex(atlas);
  if(tex==null){DL.AddCircle(pos+new Vector2(sideLen/2),sideLen*.22f,C(color),16,1.4f);return;}
  var uv=Pt(idx%8/8f,idx/8/8f);
  DL.AddImage(tex.Handle,pos,pos+new Vector2(sideLen),uv,uv+new Vector2(1f/8),C(color));
 }
 void ImageBox(string fileName,Vector2 p,Vector2 size,float r,string fallback="Shirt",bool fit=false,bool note=true){
  Rect(p,size,low,r);
  var tex=Tex(fileName);
  if(tex!=null){
   if(tex.Height>tex.Width&&fileName.Contains("我的封面"))fit=true;
   var source=Pt(tex.Width,tex.Height);
   float zoom=fit?Math.Min(size.X/source.X,size.Y/source.Y):Math.Max(size.X/source.X,size.Y/source.Y);
   var crop=fit?Vector2.Zero:(Vector2.One-size/(source*zoom))*.5f;
   var delta=fit?(size-source*zoom)*.5f:Vector2.Zero;
   DL.AddImageRounded(tex.Handle,p+delta,p+size-delta,crop,Vector2.One-crop,0xffffffff,r*roundness);
  }else{
   var a=Math.Min(size.Y*.50f,58*u);Icon(fallback,p+size/2-new Vector2(a/2),a,muted);
   if(note&&size.Y>105*u)Label(p+Pt(size.X/2,size.Y*.82f),"暂无封面",muted,F*.83f,true);
  }
 }
 float Measure(string s,float scale=1)=>ImGui.CalcTextSize(s).X*scale;
 string FitNow(string s,float width,float px){
  s=s.Replace('\n',' ').Replace('\r',' ');if(s.Length>240)s=Brief(s,235);
  if(Measure(s,px/F)<width)return s;
  int lo=0,hi=s.Length;
  while(lo+1<hi){int m=(lo+hi)/2;if(Measure(s[..m]+"…",px/F)<width)lo=m;else hi=m;}
  if(lo>0&&char.IsHighSurrogate(s[lo-1]))lo--;
  return s[..lo]+"…";
 }
 void Label(Vector2 p,string text,Vector4 color,float px=0,bool center=false,float width=0,bool bold=false){
  if(string.IsNullOrEmpty(text))return;
  // Never simulate bold by overdrawing a second copy of a rasterized glyph.
  bool larger=px>F*1.12f;
  using var face=larger?titleFace?.Push():null;
  if(px<=0||larger||px>=F*.82f)px=F;
  else px=MathF.Round(px);
  if(width>0)text=Fit(text,width,px);
  if(center)p-=Pt(Measure(text,px/F)/2,px/2);
  p=Pt(MathF.Round(p.X),MathF.Round(p.Y));
  DL.AddText(ImGui.GetFont(),px,p,C(color),text,0);
 }
 void Caption(string text){
  var p=P();ImGui.Dummy(Pt(1,F*1.45f));Label(p,text,ink,F*1.25f,false,0,true);
 }
 void Hint(string s){ImGui.PushStyleColor(ImGuiCol.Text,muted);Wrap(s);ImGui.PopStyleColor();}
 bool Hit(string id,Vector2 p,Vector2 s,out bool hover){
  At(p);bool click=ImGui.InvisibleButton(id,s);hover=ImGui.IsItemHovered();return click;
 }
 bool IconButton(string id,string icon,string tip,float size,bool selected=false){
  var p=P();var s=new Vector2(size);bool clicked=Hit(id,p,s,out var hover);
  if(hover||selected)Rect(p,s,selected?active:panel,7*u);Icon(icon,p+s*.12f,size*.76f,selected?gold:muted);
  if(hover)ImGui.SetTooltip(tip);return clicked;
 }
 void ToggleDraw(Vector2 p,bool on){
  var color=on?(Glass?Col(0x259d74):Silver?teal:Col(0x327b6b)):Glass?Col(0xaab8c5):Silver?Col(0x363e4a):Col(0x505b6c);
  var knob=Silver?(on?Col(0x16202e):Col(0xb3bcc8)):on&&!Glass?Col(0xc1ffeb):Col(0xffffff);
  DL.AddRectFilled(p,p+Pt(36*u,20*u),C(color),10*u);
  DL.AddCircleFilled(p+Pt((on?26:10)*u,10*u),7*u,C(knob),20);
 }
 bool Switch(string label,ref bool opt){
  Vector2 p=P();var s=Pt(W(),46*u);
  bool click=Hit("switch/"+label,p,s,out var hover);
  if(click)opt=!opt;
  if(hover)Rect(p,s,panel,7*u);
  Label(p+Pt(5*u,(s.Y-F)*.5f),label,ink,F,false,s.X-56*u);ToggleDraw(p+Pt(s.X-45*u,13*u),opt);
  return click;
 }
 void Draw(){
  if(disposed)return;
  try{dialogs?.Draw();}catch(Exception e){message=e.Message;dialogs=null;}
  if(cfg.QuickKey&&shot==null&&!ImGui.GetIO().WantTextInput&&ImGui.GetIO().KeyCtrl&&ImGui.GetIO().KeyShift&&ImGui.IsKeyPressed(ImGuiKey.Q,false))OpenQuick();
  if(!quickOpen&&!opened&&activeReceipt==null&&(fit==null||fitShut)&&!saveOpen&&shot==null&&(cardNow=DueCard())=="")return;
  cardNow=DueCard();
  Style();
  try{
   if(shot!=null){CameraWindow();return;}
   if(opened){if(folded)Compact();else MainWindow();}
   if(quickOpen)QuickWindow();
   if(fit!=null&&!fitShut)FittingWindow();
   if(saveOpen)SaveWindow();
   DrawCard();
   if(activeReceipt!=null)DrawReceipt();
   if(!opened||folded){var view=ImGui.GetMainViewport();DrawTip(ImGui.GetForegroundDrawList(view),view.WorkPos,view.WorkSize);}
  }catch(Exception ex){Fail(ex.Message);Fault(ex.Message);log.Error(ex,"星匣界面");}
  finally{Unstyle();}
 }
 void MainWindow(){
  var available=ImGui.GetMainViewport().WorkSize;
  ImGui.SetNextWindowSize(Pt(Math.Min(available.X*.94f,1232*u),Math.Min(available.Y*.91f,822*u)),ImGuiCond.FirstUseEver);
  ImGui.SetNextWindowSizeConstraints(Pt(Math.Min(available.X*.94f,866*u),Math.Min(available.Y*.9f,595*u)),Pt(5300,4600));
  bool visible=BeginBare("星匣 "+Ver+"###XaesStar31",ImGuiWindowFlags.NoTitleBar|ImGuiWindowFlags.NoScrollbar|ImGuiWindowFlags.NoScrollWithMouse|Under);
  try{
   if(!visible)return;
   DropWindow();
   var anchor=ImGui.GetWindowPos();var size=ImGui.GetWindowSize();
   float top=62*u,footer=36*u,nav=Math.Clamp(size.X*.183f,172*u,231*u);
   var topArea=Pt(size.X,top);
   if(Glass){
    var a=Col(0x9edaf7,.54f);var b=Col(0xdbcafb,.46f);var c=Col(0xacefdc,.50f);
    DL.AddRectFilledMultiColor(anchor+Pt(8,8),anchor+size-Pt(8,8),C(b),C(a),C(c),C(Col(0xeef4ff,.40f)));
   }
   Rect(anchor+Pt(1,1),topArea-Pt(2,1),bar,12*u);
   Rect(anchor+Pt(1,top),Pt(nav-1,size.Y-top-1),side,10*u);
   Line(anchor+Pt(0,top),anchor+topArea,edge);
   Line(anchor+Pt(nav,top),anchor+Pt(nav,size.Y),edge);
   Border(anchor+Pt(1,1),size-Pt(2,2),rim,13*u);
   if(connected&&Environment.TickCount64>=refresh){
    refresh=Environment.TickCount64+5000;
    try{Sync();selection.RemoveWhere(k=>!list.ContainsKey(k));}catch(Exception e){message=e.Message;}
   }
   TopMenu(anchor,size.X,nav,top);
   LeftMenu(anchor+Pt(0,top),nav,size.Y-top);
   var body=anchor+Pt(nav+26*u,top+19*u);var extent=size-Pt(nav+48*u,top+footer+30*u);
   At(body);
   ImGui.BeginChild("content31",extent,false,ImGuiWindowFlags.NoBackground);
   try{
    if(lastContent!=section){lastContent=section;ImGui.SetScrollY(0);}
    using var largeText=cfg.Big?titleFace?.Push():null;
    try{
     if(!cfg.Chosen32&&section is not ("翻译方式" or "免责声明")){
      if(B("尚未选择翻译方式    ·    立即设置"))Navigate("翻译方式");
     }
     if(PendingDownloads>0&&section!="下载中心"){
      if(Primary(PendingDownloads+" 个包在等你确认导入    ·    去处理"))Navigate("下载中心");
     }
     if(rows.Count>0&&section is "首页" or "我的衣柜"&&rows.Count>0){
      if(B("有 "+rows.Count+" 条译文还没写进模组    ·    继续校对"))Navigate("批量汉化");
     }
     if(asking.Count>0&&coverLater){
      if(Primary("浏览器传来 "+asking.Count+" 张封面    ·    看图确认"))coverLater=false;
     }
     ImGui.BeginDisabled(Busy&&section is not ("当前穿搭" or "试衣间" or "搭配方案" or "我的精选" or "穿搭日历")||confirm!=null||newsOpen);
     try{Content();}finally{ImGui.EndDisabled();}
    }catch(Exception e){Fail(e.Message);Wrap(e.Message);}
    
   }finally{ImGui.EndChild();}
   if(confirm!=null)ConfirmCard(anchor+Pt(nav+1,top+1),size-Pt(nav+2,top+footer+1));
   else if(newsOpen)NewsCard(anchor+Pt(nav+1,top+1),size-Pt(nav+2,top+footer+1));
   var foot=anchor+Pt(nav,size.Y-footer);
   Line(foot,anchor+Pt(size.X-1,size.Y-footer),edge);
   string state=Busy?progress:message;
   if(queue.Count>0)state+="    ·    排队 "+queue.Count;
   var zone=Pt(size.X-nav-50*u,footer-4*u);
   if(Hit("log",foot+Pt(22*u,0),zone-Pt(CanStop?60*u:0,0),out var hover))Navigate("安装记录");
   if(Busy)Star(foot+Pt(31*u,footer/2),(6.5f+1.8f*MathF.Sin(Environment.TickCount64/260f))*u,teal);
   else Icon("History",foot+Pt(22*u,footer/2-9*u),18*u,muted);
   Label(foot+Pt(50*u,(footer-F)/2),state,Busy?ink:muted,F*.9f,false,zone.X-130*u);
   bool stoppable=CanStop;string link=stoppable?"取消":"安装记录";
   var at=foot+Pt(size.X-nav-Measure(link)-22*u,(footer-F)/2);
   if(stoppable&&Hit("stop31",at-Pt(9*u,6*u),Pt(Measure(link)+18*u,F+12*u),out _))StopJob();
   Label(at,link,stoppable?danger:gold,F*.9f);
   if(hover)ImGui.SetTooltip(Brief(state,200));
   DrawTip(ImGui.GetForegroundDrawList(ImGui.GetWindowViewport()),anchor,size);
  }finally{ImGui.End();}
 }
 int Group(){
  string here=HostOf(section);
  int g=Array.FindIndex(Nav,q=>q.Any(a=>a.title==here));return g<0?0:g;
 }
 void ConfirmCard(Vector2 p,Vector2 area){
  At(p);
  ImGui.BeginChild("confirm31",area,false,ImGuiWindowFlags.NoBackground|ImGuiWindowFlags.NoScrollbar|ImGuiWindowFlags.NoScrollWithMouse);
  try{
   Rect(p,area,Glass?Col(0x10293f,.60f):Col(0x05070a,.72f));
   bool risky=question.Contains("永久删除")||question.Contains("不可撤销");
   int cut=question.IndexOf('？');
   string title=cut>0&&cut<question.Length-1?question[..(cut+1)]:question,more=title==question?"":question[(cut+1)..].Trim();
   float w=Math.Min(area.X-48*u,540*u);float inner=w-56*u;
   float th;using(titleFace?.Push())th=ImGui.CalcTextSize(title,false,inner-32*u).Y;
   float text=more==""?0:ImGui.CalcTextSize(more,false,inner).Y+14*u;
   var size=Pt(w,Math.Min(area.Y-24*u,th+text+112*u));var a=p+(area-size)/2;
   // A short settle draws the eye to the card when it replaces the page.
   float t=Math.Clamp((Environment.TickCount64-confirmSince)/170f,0,1);a.Y+=(1-t)*(1-t)*14*u;
   Rect(a,size,pop,12*u);Border(a,size,risky?danger:teal,12*u,2*u);
   Star(a+Pt(36*u,28*u+F*.62f),9*u,risky?danger:teal);
   At(a+Pt(28*u,26*u));
   ImGui.BeginChild("question31",Pt(inner+8*u,size.Y-100*u),false,ImGuiWindowFlags.NoBackground);
   try{
    At(P()+Pt(32*u,0));
    using(titleFace?.Push()){ImGui.PushStyleColor(ImGuiCol.Text,risky?danger:ink);Wrap(title);ImGui.PopStyleColor();}
    if(more!="")Hint(more);
   }finally{ImGui.EndChild();}
   string verb=confirmVerb;float go=Math.Max(112*u,Measure(verb)+44*u);
   At(a+Pt(w-28*u-go-116*u,size.Y-62*u));
   if(WideButton("confirmNo","取消","",104*u,false,38)||ImGui.IsKeyPressed(ImGuiKey.Escape,false)){confirm=null;return;}
   At(a+Pt(w-28*u-go,size.Y-62*u));
   var (keep,over)=(main,mainOver);if(risky){main=danger;mainOver=danger;}
   bool yes;try{yes=WideButton("confirmYes",verb,"",go,true,38);}finally{(main,mainOver)=(keep,over);}
   if(yes){var action=confirm;confirm=null;try{action();}catch(Exception e){Fail(e.Message);}}
  }finally{ImGui.EndChild();}
 }
 string pageQuery="";
 bool pageFocus;
 static readonly (string group,string title,string icon)[] AllPages=Nav.SelectMany((g,i)=>g.Where(x=>x.icon!="").SelectMany(x=>
   Hubs.FirstOrDefault(h=>h.host==x.title).pages is {Length:>1} tabs?tabs.Select(t=>(tabs.Length>0&&t.page==x.title?Plugin.tabs[i]:x.title,t.page,x.icon)):new[]{(Plugin.tabs[i],x.title,x.icon)})).ToArray();
 IEnumerable<(string group,string title,string icon)> FindPages(string q)=>AllPages
  .Where(x=>q==""||x.title.Contains(q,StringComparison.OrdinalIgnoreCase)||x.group.Contains(q)||pageInfo.GetValueOrDefault(x.title,"").Contains(q,StringComparison.OrdinalIgnoreCase))
  .OrderByDescending(x=>q!=""&&x.title.Contains(q,StringComparison.OrdinalIgnoreCase));
 void PageFinder(Vector2 corner){
  ImGui.SetNextWindowPos(corner,ImGuiCond.Always,Pt(1,0));
  ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,Pt(12*u,12*u));
  bool open=ImGui.BeginPopup("pages31");ImGui.PopStyleVar();
  if(!open)return;
  try{
   if(pageFocus){ImGui.SetKeyboardFocusHere();pageFocus=false;}
   FindBox("pageQuery",ref pageQuery,"想做什么？例如 换装、缺贴图",410*u);
   var hits=FindPages(pageQuery.Trim()).Take(8).ToArray();
   if(hits.Length==0)Hint("没有这个功能，换个词试试。");
   bool enter=ImGui.IsKeyPressed(ImGuiKey.Enter,false);
   foreach(var (group,title,icon) in hits){
    var p=P();var s=Pt(410*u,46*u);bool go=Hit("find/"+title,p,s,out var over);
    bool first=title==hits[0].title&&pageQuery!="";
    if(over||first)Rect(p,s,over?active:panel,7*u);
    Icon(icon,p+Pt(12*u,13*u),20*u,over||first?teal:muted);
    Label(p+Pt(44*u,4*u),title,ink,F);
    Label(p+Pt(s.X-14*u-Measure(group),5*u),group,muted,F*.84f);
    Label(p+Pt(44*u,25*u),pageInfo.GetValueOrDefault(title,""),muted,F*.84f,false,s.X-58*u);
    if(go||enter&&first){Navigate(title);pageQuery="";ImGui.CloseCurrentPopup();break;}
    At(p+Pt(0,49*u));
   }
   ImGui.Dummy(Vector2.One);
  }finally{ImGui.EndPopup();}
 }
 void TopMenu(Vector2 p,float width,float nav,float h){
  int g=Group();float right=184*u,tw=(width-nav-right)/5;
  Hit("drag31",p+Pt(3,3),Pt(nav-6,h-6),out var over);
  if(ImGui.IsItemActive()&&ImGui.IsMouseDragging(ImGuiMouseButton.Left))ImGui.SetWindowPos(ImGui.GetWindowPos()+ImGui.GetIO().MouseDelta,ImGuiCond.Always);
  if(over)ImGui.SetTooltip("按住拖动窗口");
  Icon("Gem",p+Pt(18*u,h/2-18*u),36*u,gold);
  Label(p+Pt(64*u,h/2-F*.72f),"星匣",ink,F*1.2f,false,0,true);
  if(nav>=205*u)Label(p+Pt(116*u,h/2-F*.42f),Ver,muted,F*.84f);
  for(int i=0;i<tabs.Length;i++){
   var start=p+Pt(nav+tw*i,1);var sz=Pt(tw-2,h-2);
   if(Hit("main"+i,start,sz,out var hover))Navigate(Pages13(i).First(a=>a.icon!="").title);
   bool cur=g==i;
   Label(start+sz/2,tabs[i],cur||hover?ink:muted,F,true,0,cur);
   if(cur){
    var d=start+Pt(sz.X/2,sz.Y);float half=Math.Min(tw*.36f,54*u);
    Line(d-Pt(half,0),d-Pt(9*u,0),teal,1.4f);Line(d+Pt(9*u,0),d+Pt(half,0),teal,1.4f);
    Star(d,8*u,teal);
   }
  }
  At(p+Pt(width-176*u,h/2-18*u));
  bool keys=ImGui.GetIO().KeyCtrl&&ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows)&&ImGui.IsKeyPressed(ImGuiKey.K,false);
  if(IconButton("finder","Search","查找功能  Ctrl + K",36*u)||keys){pageQuery="";pageFocus=true;ImGui.OpenPopup("pages31");}
  PageFinder(p+Pt(width-12*u,h+6*u));
  At(p+Pt(width-135*u,h/2-18*u));if(IconButton("bell","Bell","安装记录",36*u)){Navigate("安装记录");unread=0;}
  if(unread>0)Star(p+Pt(width-107*u,h/2-9*u),7*u,teal);
  if(FoldButton(p+Pt(width-94*u,h/2-18*u),false))Fold(p);
  At(p+Pt(width-50*u,h/2-18*u));if(IconButton("close","X","关闭星匣面板",36*u))opened=false;
 }
 readonly HashSet<string> foldedGroups=new();
 void LeftMenu(Vector2 p,float width,float height){
  var g=Group();var pages=Pages13(g);
  float foot=176*u,menuHeight=Math.Max(80*u,height-foot);
  At(p);
  ImGui.BeginChild("sideScroll",Pt(width-1,menuHeight),false,ImGuiWindowFlags.NoBackground);
  var origin=p;
  p=P();width=W();
  try{
  float rh=Math.Clamp((menuHeight-24*u)/pages.Length,33*u,41*u);
  float y=10*u;
  bool hideGroup=false;
  foreach(var (title,icon) in pages){
   if(icon==""){
    string key=g+"/"+title;
    if(Hit("fold"+key,p+Pt(12*u,y),Pt(width-24*u,rh*.86f),out var on)){
     if(!foldedGroups.Remove(key))foldedGroups.Add(key);
    }
    hideGroup=foldedGroups.Contains(key);
    Label(p+Pt(25*u,y+(rh*.86f-F)*.62f),title,on?ink:muted,F*.86f);
    Chevron(p+Pt(width-31*u,y+rh*.48f),!hideGroup,on?ink:muted);
    y+=rh*.90f;continue;
   }
   if(hideGroup)continue;
   var a=p+Pt(12*u,y);var sz=Pt(width-24*u,rh-3*u);
   bool sel=HostOf(section)==title;
   if(Hit("nav"+title,a,sz,out var over))Navigate(title);
   if(over&&pageInfo.TryGetValue(title,out var about))ImGui.SetTooltip(about);
   if(sel||over)Paint(a,sz,sel?active:panel,Glass?19*u:7*u,false);
   Icon(icon,a+Pt(13*u,sz.Y*.5f-10*u),20*u,sel?teal:muted);
   Label(a+Pt(44*u,(sz.Y-F)/2),title,sel||over?ink:Vector4.Lerp(ink,muted,.35f),F,false,sz.X-66*u,sel);
   if(title=="批量汉化"&&rows.Count>0&&!sel)Label(a+Pt(sz.X-Measure("待写入")-10*u,(sz.Y-F)/2),"待写入",teal,F*.9f);
   else if(title=="下载中心"&&PendingDownloads>0){
    string n=PendingDownloads.ToString();float pw=Math.Max(24*u,Measure(n)+14*u);var at=a+Pt(sz.X-pw-9*u,sz.Y/2-11*u);
    Rect(at,Pt(pw,22*u),main,11*u);Label(at+Pt((pw-Measure(n))/2,11*u-F*.5f),n,onMain,F);
   }
   else if(sel)Star(a+Pt(sz.X-19*u,sz.Y/2),7.5f*u,teal);
   y+=rh;
  }
  At(p+Pt(0,y));ImGui.Dummy(Vector2.One);
  }finally{ImGui.EndChild();}
  p=origin+Pt(0,height-foot);
  Line(p+Pt(16*u,0),p+Pt(width-16*u,0),edge);
  float half=(width-32*u)/2;
  At(p+Pt(12*u,13*u));
  if(WideButton("selfRedraw","重绘自己","",half,false,35))Redraw(false);
  if(ImGui.IsItemHovered())ImGui.SetTooltip("切换模组后画面没变时点这里");
  At(p+Pt(20*u+half,13*u));
  if(WideButton("allRedraw","重绘周围","",half,false,35))Redraw(true);
  var l=p+Pt(20*u,62*u);
  DL.AddCircleFilled(l+Pt(5*u,F*.55f),4*u,C(connected?good:danger),16);
  Label(l+Pt(18*u,0),connected?(width<200*u?"已连接":"Penumbra 已连接"):"等待 Penumbra",ink,F*.88f,false,width-80*u);
  Label(l+Pt(18*u,24*u),currentName==""?"未选择合集":currentName,muted,F*.86f,false,width-86*u);
  At(p+Pt(width-46*u,66*u));if(IconButton("sync","RefreshCw","同步新模组",32*u))Open("","sync");
  var sign=p+Pt(12*u,118*u);var area=Pt(width-24*u,50*u);
  if(Hit("author14",sign,area,out var about14))Navigate("关于星匣");
  if(about14){Rect(sign,area,panel,8*u);ImGui.SetTooltip("关于星匣，联系作者");}
  Picture14(Art("mark"),sign+Pt(4*u,1*u),Pt(48*u,48*u));
  Label(sign+Pt(60*u,(50*u-F)/2),"夏舍 · Xaes",about14?ink:muted,F,false,area.X-64*u);
 }
 string HomeSummary()=>list.Count+" 件模组"+(enabledCount<0?"":"   ·   角色已启用 "+enabledCount)+"   ·   收藏 "+cfg.Favorites.Count;
 void Content(){
  if(section is "我的衣柜" or "我的收藏"){Wardrobe();return;}
  if(section!="模组详情"){PageHead(section=="首页"?HomeSummary():"");Gap(6*u);}
  switch(section){
   case "首页":Home13();break;
   case "前置检测":DepsPage();break;
   case "空间管理":SpacePage();break;
   case "回收站":BinPage();break;
   case "试衣间":RoomPage();break;
   case "自动换装":RulesPage();break;
   case "穿搭日历":DiaryPage();break;
   case "菜单设置":MenuPage();break;
   case "冲突处理":ConflictPanel();break;
   case "重复清理":DuplicatePanel();break;
   case "版本备份":VaultPanel();break;
   case "模组详情":Details();break;
   case "新手教程":Guide();break;
   case "翻译方式":ModePage();break;
   case "免责声明":Disclaimer();break;
   case "目录与监听":Paths();break;
   case "提醒设置":AlertSettings();break;
   case "浏览器组件":WebPage();break;
   case "外观主题":Themes();break;
   case "关于星匣":About();break;
   case "下载中心":Downloads();break;
   case "安装记录":InstallLog();break;
   case "撤销安装":UndoPage();break;
   case "批量汉化":Translations();break;
   case "翻译接口":Api();break;
   case "个人词库":case "翻译记忆":Words();break;
   case "用量与预估":Wrap(wordText);Div();Selected();Price13();if(Primary("估算所选模组用量"))Run("cost");Wrap(message);break;
   case "批量换装备":SwapPage();break;
   case "更换装备":case "更换舞蹈":case "更换发型":Workshop();break;
   case "我的标签":Suggestions13();TagManager();break;
   case "当前穿搭":WornPage();break;
   case "身上模组":OutfitPage();break;
   case "试穿与重绘":QuickSettings();Div();FitSettings();break;
   case "修复记录":RepairLog();break;
   case "备份管理":BackupPanel();break;
   case "升级旧包":ConverterPanel();PickFile();if(Primary("另存升级副本"))Run("upgrade",new JsonObject{{"file",file}});break;
   case "导出与拆分":Packing();break;
   case "模组体检":case "资源重叠":Health();break;
   case "备份还原":Selected();Wrap("仅恢复此插件备份的文字。文件已被修改时会跳过。");if(Primary("恢复勾选项的原文"))Ask("确认恢复所选模组的文字备份？",()=>Run("restore"));break;
   case "搭配方案":Looks();break;
   case "我的精选":PicksPage();break;
   default:Guide();break;
  }
 }
 void Themes(){
  Hint("三套外观，切换会立即生效。");
  string[] names={"深海金","苹果玻璃","冷银"};
  foreach(int i in new[]{2,0,1}){
   var pos=P();var size=Pt(W(),104*u);
   if(Hit("theme"+i,pos,size,out var h)){cfg.Theme=i;Save();}
   var paper=i==2?Col(0x12151b):i==0?Col(0x192332):Col(0xe3f3fc);var color=i==2?Col(0xdde6f1):i==0?Col(0xf1d39b):Col(0x0369c4);
   Rect(pos,size,paper,10*u);Border(pos,size,i==cfg.Theme?teal:h?gold:edge,10*u,i==cfg.Theme?2:1);
   Label(pos+Pt(26*u,20*u),names[i],color,F*1.21f,false,0,true);
   Label(pos+Pt(26*u,60*u),i==2?"墨黑底、银白文字，淡蓝星光只标记选中项":i==0?"深灰蓝底色、金色标题与青色选中项":"浅色半透明面板、蓝色重点与柔和高光",i==1?Col(0x415971):Col(0xb6bfcb),F,false,W()-100*u);
   Star(pos+Pt(size.X-48*u,size.Y/2),(i==cfg.Theme?17:9)*u,i==cfg.Theme?color:new Vector4(color.X,color.Y,color.Z,.35f));
  }
  if(Switch("放大内容文字",ref cfg.Big))Save();
  Hint("玻璃主题使用半透明和渐变表现层次，不采样游戏画面。");
 }
}

