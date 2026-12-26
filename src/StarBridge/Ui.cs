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
  new[]{("模组",""),("我的衣柜","Shirt"),("当前穿搭","Eye"),("下载中心","Download"),("安装记录","History"),("收藏与搭配",""),("我的收藏","Star"),("关注作者","Users"),("搭配方案","Layers"),("我的标签","BookMarked"),("最近试穿","Clock3")},
  new[]{("翻译",""),("批量汉化","Languages"),("翻译记忆","BookOpen"),("个人词库","BookMarked"),("服务",""),("翻译接口","Plug"),("用量与预估","ChartNoAxesColumn")},
  new[]{("更换目标",""),("更换装备","Shirt"),("更换舞蹈","Music"),("更换发型","Scissors"),("文件处理",""),("升级旧包","PackageOpen"),("导出与拆分","Files"),("合并模组","Combine")},
  new[]{("检测",""),("模组体检","ScanLine"),("资源重叠","Layers"),("恢复",""),("修复记录","History"),("备份管理","FileArchive"),("备份还原","RotateCcw"),("撤销安装","Undo2")},
  new[]{("偏好设置",""),("提醒设置","Bell"),("目录与监听","FolderOpen"),("翻译方式","Languages"),("外观主题","Palette"),("试穿与重绘","RefreshCw"),("帮助",""),("新手教程","BookOpen"),("免责声明","ShieldCheck"),("关于星匣","Info")}
 };
 static readonly string[] modes={"保守","智能","专用目录"};
 string lastPage="我的衣柜",lastContent="";
 bool pendingWords,batch;
 Vector4 bg,panel,gold,ink,active,edge,muted,teal,bar,side,low,good;
 float u=1;
 bool Glass=>cfg.Theme==1;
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
  }else{
   bg=Col(0x202733,.988f);panel=Col(0x2e3644);bar=Col(0x262d3a);side=Col(0x191f29);
   gold=Col(0xf0d19a);ink=Col(0xf4f3ec);muted=Col(0xb8c3d2);good=Col(0x91e7c9);
   edge=Col(0x48515f);teal=Col(0xabe7fc);active=Col(0x265367);low=Col(0x171d27);
  }
  void color(ImGuiCol name,Vector4 value){ImGui.PushStyleColor(name,value);pushes++;}
  void num(ImGuiStyleVar name,float value){ImGui.PushStyleVar(name,value);vars++;}
  void pair(ImGuiStyleVar name,float x,float y){ImGui.PushStyleVar(name,Pt(x*u,y*u));vars++;}
  color(ImGuiCol.WindowBg,bg);color(ImGuiCol.ChildBg,Vector4.Zero);color(ImGuiCol.PopupBg,bg);
  color(ImGuiCol.Border,edge);color(ImGuiCol.Text,ink);color(ImGuiCol.TextDisabled,muted);
  color(ImGuiCol.Button,Glass?Col(0xffffff,.74f):Col(0x36404e));color(ImGuiCol.ButtonHovered,active);color(ImGuiCol.ButtonActive,active);
  color(ImGuiCol.FrameBg,low);color(ImGuiCol.FrameBgHovered,panel);color(ImGuiCol.FrameBgActive,active);
  color(ImGuiCol.CheckMark,gold);color(ImGuiCol.Separator,edge);color(ImGuiCol.Header,active);color(ImGuiCol.HeaderActive,active);color(ImGuiCol.HeaderHovered,active);
  color(ImGuiCol.ScrollbarBg,Vector4.Zero);color(ImGuiCol.ScrollbarGrab,edge);color(ImGuiCol.TextSelectedBg,active);
  num(ImGuiStyleVar.FrameRounding,(Glass?16:7)*u);num(ImGuiStyleVar.WindowRounding,(Glass?23:13)*u);
  num(ImGuiStyleVar.ChildRounding,10*u);num(ImGuiStyleVar.ScrollbarSize,9*u);num(ImGuiStyleVar.WindowBorderSize,1);
  num(ImGuiStyleVar.FrameBorderSize,.8f);pair(ImGuiStyleVar.FramePadding,13,9);pair(ImGuiStyleVar.ItemSpacing,11,11);
  pair(ImGuiStyleVar.ItemInnerSpacing,8,6);pair(ImGuiStyleVar.WindowPadding,0,0);
 }
 void Unstyle(){ImGui.PopStyleVar(vars);ImGui.PopStyleColor(pushes);}
 static void Rect(Vector2 p,Vector2 size,Vector4 fill,float round=0){DL.AddRectFilled(p,p+size,C(fill),round);}
 static void Border(Vector2 p,Vector2 size,Vector4 col,float r=0,float line=1){DL.AddRect(p,p+size,C(col),r,ImDrawFlags.None,line);}
 static void Grad(Vector2 p,Vector2 s,Vector4 a,Vector4 b){DL.AddRectFilledMultiColor(p,p+s,C(a),C(a),C(b),C(b));}
 static void Line(Vector2 p,Vector2 q,Vector4 c,float thick=1)=>DL.AddLine(p,q,C(c),thick);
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
 void ImageBox(string fileName,Vector2 p,Vector2 size,float r,string fallback="Shirt",bool fit=false){
  Rect(p,size,low,r);
  var tex=Tex(fileName);
  if(tex!=null){
   if(tex.Height>tex.Width&&fileName.Contains("我的封面"))fit=true;
   var source=Pt(tex.Width,tex.Height);
   float zoom=fit?Math.Min(size.X/source.X,size.Y/source.Y):Math.Max(size.X/source.X,size.Y/source.Y);
   var crop=fit?Vector2.Zero:(Vector2.One-size/(source*zoom))*.5f;
   var delta=fit?(size-source*zoom)*.5f:Vector2.Zero;
   DL.AddImageRounded(tex.Handle,p+delta,p+size-delta,crop,Vector2.One-crop,0xffffffff,r);
  }else{
   var a=Math.Min(size.Y*.50f,58*u);Icon(fallback,p+size/2-new Vector2(a/2),a,muted);
   if(size.Y>105*u)Label(p+Pt(size.X/2,size.Y*.82f),"暂无封面",muted,F*.83f,true);
  }
 }
 float Measure(string s,float scale=1)=>ImGui.CalcTextSize(s).X*scale;
 string Fit(string s,float width,float px){
  if(string.IsNullOrEmpty(s))return "";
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
  var color=on?(Glass?Col(0x259d74):Col(0x327b6b)):Glass?Col(0xaab8c5):Col(0x505b6c);
  Rect(p,Pt(36*u,20*u),color,12*u);
  DL.AddCircleFilled(p+Pt((on?26:10)*u,10*u),7*u,C(on&&!Glass?Col(0xc1ffeb):Col(0xffffff)),20);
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
  if(!opened&&activeReceipt==null&&fitting==null)return;
  Style();
  try{
   if(opened&&shot!=null){CameraWindow();return;}
   if(opened){if(folded)Compact();else MainWindow();}
   if(fitting!=null)FittingWindow();
   if(activeReceipt!=null)DrawReceipt();
  }catch(Exception ex){message=ex.Message;log.Error(ex,"星匣界面");}
  finally{Unstyle();}
 }
 void MainWindow(){
  var available=ImGui.GetMainViewport().WorkSize;
  ImGui.SetNextWindowSize(Pt(Math.Min(available.X*.94f,1232*u),Math.Min(available.Y*.91f,822*u)),ImGuiCond.FirstUseEver);
  ImGui.SetNextWindowSizeConstraints(Pt(Math.Min(available.X*.94f,866*u),Math.Min(available.Y*.9f,595*u)),Pt(5300,4600));
  bool visible=ImGui.Begin("星匣 · 卫月 1.1 正式版###XaesStar31",ref opened,ImGuiWindowFlags.NoTitleBar|ImGuiWindowFlags.NoScrollbar|ImGuiWindowFlags.NoScrollWithMouse);
  try{
   if(!visible)return;
   DropWindow();
   var anchor=ImGui.GetWindowPos();var size=ImGui.GetWindowSize();
   float top=76*u,footer=42*u,nav=Math.Clamp(size.X*.183f,172*u,231*u);
   var topArea=Pt(size.X,top);
   if(Glass){
    var a=Col(0x9edaf7,.54f);var b=Col(0xdbcafb,.46f);var c=Col(0xacefdc,.50f);
    DL.AddRectFilledMultiColor(anchor+Pt(8,8),anchor+size-Pt(8,8),C(b),C(a),C(c),C(Col(0xeef4ff,.40f)));
   }
   Rect(anchor+Pt(1,1),topArea-Pt(2,1),bar,12*u);
   Rect(anchor+Pt(1,top),Pt(nav-1,size.Y-top-1),side,10*u);
   Line(anchor+Pt(0,top),anchor+topArea,edge);
   Line(anchor+Pt(nav,top),anchor+Pt(nav,size.Y),edge);
   Border(anchor+Pt(1,1),size-Pt(2,2),Glass?Col(0xffffff,.95f):Col(0x97866a),13*u);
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
     if(confirm!=null){
      Gold("确认操作");Wrap(question);
      if(Primary("确认操作")){var action=confirm;confirm=null;action();}
      Same();if(B("取消操作"))confirm=null;
      Div();
     }
     if(!cfg.Chosen32&&section is not ("翻译方式" or "免责声明")){
      if(B("尚未选择翻译方式    ·    立即设置"))Navigate("翻译方式");
     }
     if(PendingDownloads>0&&section!="下载中心"){
      if(B("下载中心   ·   "+PendingDownloads+" 个包待确认"))Navigate("下载中心");
     }
     ImGui.BeginDisabled(Busy||confirm!=null);
     try{Content();}finally{ImGui.EndDisabled();}
    }catch(Exception e){message=e.Message;Wrap(e.Message);}
    
   }finally{ImGui.EndChild();}
   var foot=anchor+Pt(nav,size.Y-footer);
   Line(foot,anchor+Pt(size.X-1,size.Y-footer),edge);
   string state=Busy?progress:message;
   if(queue.Count>0)state+="    ·    排队 "+queue.Count;
   var zone=Pt(size.X-nav-50*u,footer-4*u);
   if(Hit("log",foot+Pt(22*u,0),zone,out var hover))Navigate("安装记录");
   Icon(Busy?"Clock3":"History",foot+Pt(19*u,8*u),23*u,Busy?gold:muted);
   Label(foot+Pt(50*u,11*u),state,Busy?gold:muted,F*.9f,false,zone.X-120*u);
   Label(foot+Pt(size.X-nav-95*u,11*u),"安装记录",gold,F*.9f);
   if(hover)ImGui.SetTooltip(Brief(state,200));
  }finally{ImGui.End();}
 }
 int Group(){
  string here=section=="模组详情"?"我的衣柜":section;
  int g=Array.FindIndex(Nav,q=>q.Any(a=>a.title==here));return g<0?0:g;
 }
 void TopMenu(Vector2 p,float width,float nav,float h){
  int g=Group();float right=143*u,tw=(width-nav-right)/5;
  Hit("drag31",p+Pt(3,3),Pt(nav-6,h-6),out var over);
  if(ImGui.IsItemActive()&&ImGui.IsMouseDragging(ImGuiMouseButton.Left))ImGui.SetWindowPos(ImGui.GetWindowPos()+ImGui.GetIO().MouseDelta,ImGuiCond.Always);
  if(over)ImGui.SetTooltip("按住拖动窗口");
  Icon("Gem",p+Pt(21*u,h/2-22*u),44*u,gold);
  Label(p+Pt(72*u,12*u),"星 匣",gold,F*1.2f,false,0,true);
  Label(p+Pt(72*u,42*u),"1.1 正式版",muted,F,false,nav-76*u);
  for(int i=0;i<tabs.Length;i++){
   var start=p+Pt(nav+tw*i,1);var sz=Pt(tw-2,h-2);
   if(Hit("main"+i,start,sz,out var hover))Navigate(Nav[i][1].title);
   bool cur=g==i;var color=cur?gold:ink;
   if(cur||hover)Grad(start,sz,Vector4.Zero,new Vector4(color.X,color.Y,color.Z,cur?.13f:.05f));
   float px=F;
   bool withIcon=tw>129*u;
   if(withIcon)Icon(tabIcons[i],start+Pt((tw-4*px)/2-19*u,h/2-13*u),25*u,color);
   Label(start+sz/2+Pt(withIcon?13*u:0,0),tabs[i],color,px,true,0,cur);
   if(cur){
    var d=start+Pt(sz.X/2,sz.Y);
    Line(d-Pt(tw*.40f,0),d+Pt(tw*.40f,0),gold,2);
    DL.AddCircleFilled(d,5*u,C(gold),4);
   }
  }
  if(FoldButton(p+Pt(width-137*u,h/2-18*u),false))Fold(p);
  At(p+Pt(width-94*u,h/2-18*u));if(IconButton("bell","Bell","安装记录",36*u)){Navigate("安装记录");unread=0;}
  if(unread>0)DL.AddCircleFilled(p+Pt(width-64*u,h/2-11*u),4.5f*u,C(Col(0xfdba5a)),15);
  At(p+Pt(width-48*u,h/2-18*u));if(IconButton("close","X","关闭星匣面板",36*u))opened=false;
 }
 readonly HashSet<string> foldedGroups=new();
 void LeftMenu(Vector2 p,float width,float height){
  var g=Group();var pages=Nav[g];
  float menuHeight=Math.Max(80*u,height-192*u);
  At(p);
  ImGui.BeginChild("sideScroll",Pt(width-1,menuHeight),false,ImGuiWindowFlags.NoBackground);
  var origin=p;
  p=P();width=W();
  try{
  float rh=Math.Clamp((menuHeight-12*u)/pages.Length,36*u,52*u);
  float y=14*u;
  bool hideGroup=false;
  foreach(var (title,icon) in pages){
   if(icon==""){
    string key=g+"/"+title;
    if(Hit("fold"+key,p+Pt(12*u,y),Pt(width-24*u,rh*.8f),out _)){
     if(!foldedGroups.Remove(key))foldedGroups.Add(key);
    }
    hideGroup=foldedGroups.Contains(key);
    Icon(hideGroup?"ChevronRight":"ChevronLeft",p+Pt(width-35*u,y+rh*.20f),18*u,muted);
    float textLen=Measure(title,.86f);
    Label(p+Pt(26*u,y+rh*.25f),title,muted,F*.86f);
    Line(p+Pt(40*u+textLen,y+rh*.40f),p+Pt(width-42*u,y+rh*.40f),edge);
    y+=rh*.84f;continue;
   }
   if(hideGroup)continue;
   var a=p+Pt(13*u,y);var sz=Pt(width-26*u,rh-4*u);
   bool sel=section==title||section=="模组详情"&&title=="我的衣柜";
   if(Hit("nav"+title,a,sz,out var over))Navigate(title);
   if(sel||over){
    Paint(a,sz,sel?active:panel,Glass?19*u:7*u,false);
    if(sel){Border(a,sz,Glass?Col(0xffffff,.9f):Col(0x457e90),Glass?19*u:7*u);Rect(a+Pt(1,sz.Y*.23f),Pt(3*u,sz.Y*.54f),teal,2);}
   }
   var tint=sel?teal:muted;
   Icon(icon,a+Pt(12*u,sz.Y*.5f-12*u),24*u,tint);
   Label(a+Pt(45*u,(sz.Y-F)/2),title,ink,F,false,sz.X-51*u,sel);
   if(sel&&width>=195*u)DL.AddCircleFilled(a+Pt(sz.X-18*u,sz.Y/2),4*u,C(teal),4);
   y+=rh;
  }
  }finally{ImGui.EndChild();}
  p=origin;
  At(p+Pt(12*u,height-189*u));
  if(WideButton("selfRedraw","个人重绘","RefreshCw",width-24*u,true,45))Redraw(false);
  At(p+Pt(30*u,height-137*u));
  if(WideButton("allRedraw","全体重绘","Users",width-60*u,false,31))Redraw(true);
  var l=p+Pt(22*u,height-100*u);
  Line(l,l+Pt(width-44*u,0),edge);
  DL.AddCircleFilled(l+Pt(5*u,23*u),4*u,C(connected?good:muted),16);
  Label(l+Pt(18*u,15*u),connected?"Penumbra 已连接":"等待 Penumbra",ink,F*.88f,false,width-44*u);
  Label(l+Pt(0,40*u),"合集  "+(currentName==""?"未选择":currentName),muted,F*.86f,false,width-40*u);
  if(Hit("sync",l+Pt(0,60*u),Pt(width-46*u,35*u),out _))Open("","sync");
  Icon("RefreshCw",l+Pt(0,65*u),22*u,gold);Label(l+Pt(28*u,68*u),"同步新模组",gold,F*.87f);
 }
 void Content(){
  if(section is "我的衣柜" or "我的收藏" or "关注作者"){Wardrobe();return;}
  if(section!="模组详情"){Caption(section);Gap(2);}
  switch(section){
   case "模组详情":Details();break;
   case "新手教程":Guide();break;
   case "翻译方式":ModePage();break;
   case "免责声明":Disclaimer();break;
   case "目录与监听":Paths();break;
   case "提醒设置":AlertSettings();break;
   case "外观主题":Themes();break;
   case "关于星匣":About();break;
   case "下载中心":Downloads();break;
   case "安装记录":case "撤销安装":History();break;
   case "批量汉化":Translations();break;
   case "翻译接口":Api();break;
   case "个人词库":case "翻译记忆":Words();break;
   case "用量与预估":Wrap(wordText);Div();Selected();if(Primary("估算所选模组用量"))Run("cost");Wrap(message);break;
   case "更换装备":case "更换舞蹈":case "更换发型":Workshop();break;
   case "我的标签":TagManager();break;
   case "当前穿搭":OutfitPage(false);break;
   case "最近试穿":OutfitPage(true);break;
   case "试穿与重绘":FitSettings();break;
   case "修复记录":RepairLog();break;
   case "备份管理":BackupPanel();break;
   case "升级旧包":ConverterPanel();PickFile();if(Primary("另存升级副本"))Run("upgrade",new JsonObject{{"file",file}});break;
   case "导出与拆分":case "合并模组":Packing();break;
   case "模组体检":case "资源重叠":Health();break;
   case "备份还原":Selected();Wrap("仅恢复此插件备份的文字。文件已被修改时会跳过。");if(Primary("恢复勾选项的原文"))Ask("确认恢复所选模组的文字备份？",()=>Run("restore"));break;
   case "搭配方案":Looks();break;
   default:Guide();break;
  }
 }
 void Themes(){
  Hint("保留两套外观。切换会立即生效。");
  string[] names={"星匣 · 深海金","苹果玻璃"};
  for(int i=0;i<2;i++){
   var pos=P();var size=Pt(W(),126*u);
   if(Hit("theme"+i,pos,size,out var h)){cfg.Theme=i;Save();}
   var paper=i==0?Col(0x192332):Col(0xe3f3fc);var color=i==0?Col(0xf1d39b):Col(0x0369c4);
   Rect(pos,size,paper,i==0?10:22);Border(pos,size,i==cfg.Theme?gold:h?teal:edge,12,2);
   Label(pos+Pt(26*u,22*u),names[i],color,F*1.21f,false,0,true);
   Label(pos+Pt(26*u,70*u),i==0?"深灰蓝底色、金色主菜单与青色选中项":"浅色半透明面板、蓝色重点与柔和高光",i==0?Col(0xdbdddf):Col(0x415971),F,false,W()-100*u);
   if(i==cfg.Theme)Icon("CircleCheck",pos+Pt(size.X-60*u,40*u),36*u,color);
  }
  if(Switch("放大内容文字",ref cfg.Big))Save();
  Hint("玻璃主题使用半透明和渐变表现层次，不采样游戏画面。");
 }
 void About(){
  Gold("星匣 1.1 正式版   /   夏舍 Xaes");
  Wrap("GitHub   xiashe233/StarBridge");
  Div();Hint("内置 Penumbra 桥接与 StarCore 本地处理程序。数据、封面、词库与备份保存在这里。");Wrap(data);
  if(B("打开本地数据"))OpenDir(data);
  if(B("查看新手教程"))Navigate("新手教程");
 }
}

