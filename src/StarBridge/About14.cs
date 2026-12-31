using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
namespace StarBridge;
public sealed partial class Plugin {
 const string Ver="1.4";
 const string RedPage="https://www.xiaohongshu.com/user/profile/6016c0b600000000010028b9",
  FormPage="https://docs.qq.com/form/page/DQmt4bURxdFhMdWRQ",HubPage="https://github.com/xiashe233/StarBridge",AuthorQQ="2246013994";
 // Shipped inside the plugin, so it reads the same without a network.
 static readonly (string version,(string brief,string more)[] lines)[] News={
  ("1.4",new[]{
   ("试穿和换装重做","点一下就穿上，同部位直接换掉，别的部位不动。可以一直换着试，随时切换整套搭配，不用先退出。全程只改外观，不会开关你的模组。模组没开启时只提醒，由你决定开不开。"),
   ("新增「我的精选」，收藏单件","只喜欢某个模组的裤子，就只收藏那条裤子。在详情的「试穿」页点装备右边的「收藏单件」。每件可以单独拍照、改名、加标签，再像游戏衣柜一样按部位随意搭配。打开「收藏时自动拍照」后，点星星就会自动穿上并对准那个部位拍照。快捷衣柜里也有。"),
   ("保存搭配更简单","详情页、试衣间、精选和快捷衣柜都能存，填个名字就行。可以只存几个部位，也可以不存染色。以前存的搭配照样能用。"),
   ("试穿时能直接染色","两个染色区都能改，点色块马上换色。默认保留原来的染色，想试穿时自动清掉，可以在「试穿与快捷键」打开。有些模组的颜色是写死的，染了不变是正常的。"),
   ("冲突处理重做","哪个模组现在生效一眼看到，点一下就能换。衣服撞了可以停用，也可以换到没人用的装备上，两件都能留着。"),
   ("可以直接删除模组","在模组详情页，和 Penumbra 的删除一样，连硬盘上的文件一起删，删之前会问一次。"),
   ("装好后自动清理安装包","删掉下载目录里装好的安装包，默认关着，在「目录与监听」打开。没装好的会留着。"),
   ("用原网站的图片当封面","在模组详情页打开原网页，复制图片回来粘贴。也可以装 Edge 组件，下载模组时自动带过来。拿不准给哪个模组时，会弹出小窗显示图片，点一下确认就行。"),
   ("可以卸下身上的装备","在「当前穿搭」里，每个部位都能单独卸下、穿回、换一件或染色，也能一次全部卸下，还能开关头部装备和武器的显示。只改外观，背包里的装备不会动。"),
   ("批量换装备","在衣柜勾选几件模组，点「换装备」，会给每件配好没有别的模组在用的装备，所有部位一次换完。先看表再确认，优先用你有的装备。原来的模组不动，做完一键启用新的，也能一键换回。"),
   ("本地翻译更准","新增腾讯混元模型，在「系统设置 → 翻译方式」下载，约 1.06 GB，不联网也不收费，比小模型慢一些。衣服和体型的词补全了，作者名不再翻译。批量汉化里勾「重译已汉化的」，可以把以前翻错的重翻一遍。"),
   ("提示更好认","要你决定的事和失败原因会弹出小窗，做好了的提示浮一下就消失。收藏单件的星星也换成了带字的按钮。"),
   ("提醒模组文件被删","装完会再检查一次文件在不在。开着同步器、文件被删掉时，会告诉你怎么解决。"),
   ("外套戴手套不再消失","用手镯这类首饰做的外套，戴手套会被藏起来。详情页点「让外套一直显示」就好。首饰模组也能换到别的首饰上了。"),
   ("同款装备收成一行","外观一模一样的装备不再占满整个列表，点开可以挑具体哪一件。"),
   ("反馈更方便","「关于星匣」里能看更新日志、联系作者，还能一键复制问题信息，不含角色名和密钥。")}),
  ("1.3",new[]{
   ("详情页直接改模组设置","启用、优先级和每个选项都能改，改完自动重绘自己。"),
   ("新增试衣间、快捷衣柜和穿搭日历","试衣间可以锁住部位连续试。快捷衣柜输入 /star quick 打开。穿搭日历能找回以前穿过的搭配。"),
   ("截图做封面升级","可以框选范围，也可以隐藏游戏界面再拍。"),
   ("汉化采用国服官方译名","种族、职业、染剂和装备名都和国服一致。"),
   ("新增「不翻译，直接导入」","只想先装上试试时，可以跳过汉化。"),
   ("安装记录和界面重做","每件模组装好没有一眼看到。新增冷银主题。")})
 };
 readonly HashSet<string> openNews=new();
 bool newsOpen;
 // Called once after the settings are read. A first install has nothing to compare with.
 void CheckNews(bool upgraded){
  if(cfg.SeenVersion==Ver)return;
  newsOpen=upgraded;
  if(!upgraded)cfg.SeenVersion=Ver;
 }
 string Art(string name)=>Path.Combine(PluginDir,"assets",name+(Glass?"-blue":"-silver")+".png");
 void Picture14(string file,Vector2 p,Vector2 box){
  var tex=Tex(file);if(tex==null)return;
  float zoom=Math.Min(box.X/tex.Width,box.Y/tex.Height);var size=Pt(tex.Width,tex.Height)*zoom;var a=p+(box-size)/2;
  DL.AddImage(tex.Handle,a,a+size,Vector2.Zero,Vector2.One,0xffffffff);
 }
 // One short line each, the rest opens on a click.
 void NewsLines(string version,(string brief,string more)[] lines){
  foreach(var (brief,more) in lines){
   string key=version+brief;bool open=openNews.Contains(key);
   var p=P();var size=Pt(W(),35*u);
   if(Hit("news/"+key,p,size,out var over)){if(!openNews.Remove(key))openNews.Add(key);}
   if(over)Rect(p,size,panel,7*u);
   Star(p+Pt(12*u,size.Y/2),5*u,teal);
   Label(p+Pt(28*u,(size.Y-F)/2),brief,over||open?ink:new Vector4(ink.X,ink.Y,ink.Z,.86f),F,false,size.X-62*u);
   Chevron(p+Pt(size.X-17*u,size.Y/2),open,muted);
   At(p+Pt(0,size.Y+2*u));
   if(!open)continue;
   ImGui.Indent(28*u);Hint(more);ImGui.Unindent(28*u);Gap(5*u);
  }
  ImGui.Dummy(Vector2.One);
 }
 void NewsCard(Vector2 p,Vector2 area){
  At(p);
  ImGui.BeginChild("news14",area,false,ImGuiWindowFlags.NoBackground|ImGuiWindowFlags.NoScrollbar|ImGuiWindowFlags.NoScrollWithMouse);
  try{
   Rect(p,area,Glass?Col(0x10293f,.60f):Col(0x05070a,.72f));
   var size=Pt(Math.Min(area.X-48*u,640*u),Math.Min(area.Y-40*u,600*u));var a=p+(area-size)/2;
   Rect(a,size,pop,12*u);Border(a,size,teal,12*u,1.6f*u);
   Label(a+Pt(28*u,24*u),"星匣更新到 "+Ver+" 了",ink,F*1.25f,false,0,true);
   Picture14(Art("logo"),a+Pt(size.X-150*u,10*u),Pt(126*u,72*u));
   At(a+Pt(28*u,92*u));
   ImGui.BeginChild("newsText14",Pt(size.X-50*u,size.Y-168*u),false,ImGuiWindowFlags.NoBackground);
   try{NewsLines(News[0].version,News[0].lines);}finally{ImGui.EndChild();}
   Label(a+Pt(28*u,size.Y-42*u-F/2),"夏舍 · Xaes",muted,F);
   At(a+Pt(size.X-28*u-120*u,size.Y-62*u));
   if(WideButton("newsOk","知道了","",120*u,true,40)||ImGui.IsKeyPressed(ImGuiKey.Escape,false)){newsOpen=false;cfg.SeenVersion=Ver;Save();}
  }finally{ImGui.EndChild();}
 }
 readonly List<string> faults=new();
 void Fault(string text){
  if(string.IsNullOrWhiteSpace(text)||faults.Count>0&&faults[0].EndsWith(text))return;
  faults.Insert(0,DateTime.Now.ToString("MM/dd HH:mm")+"  "+Brief(text,400));if(faults.Count>8)faults.RemoveAt(8);
 }
 string PluginVersion(string name){
  try{var x=pi.InstalledPlugins.FirstOrDefault(v=>v.InternalName==name);return x==null?"没装":x.Version+(x.IsLoaded?"":"（没启用）");}catch{return "读不到";}
 }
 internal static string Mask(string text,IEnumerable<string> secrets){
  foreach(var s in secrets.Where(s=>s!=null&&s.Trim().Length>1).OrderByDescending(s=>s.Length))text=text.Replace(s,"***",StringComparison.OrdinalIgnoreCase);
  return System.Text.RegularExpressions.Regex.Replace(text,@"(?i)([a-z]:[\\/]+users[\\/]+)[^\\/\r\n]+","$1***");
 }
 string Report(){
  var lines=new List<string>{"星匣 "+typeof(Plugin).Assembly.GetName().Version,"Penumbra "+PluginVersion("Penumbra"),"Glamourer "+PluginVersion("Glamourer"),
   "翻译方式 "+(cfg.Translate==0?"本地":cfg.Translate==1?"仅安装":"API")+"   网站封面 "+cfg.WebCover,"当前页面 "+section};
  if(Risk() is {} r)lines.Add("导出目录和模组文件夹重叠，开着同步器 "+r.Sync);
  lines.Add(faults.Count==0?"最近没有报错":"最近的报错");lines.AddRange(faults);
  string who="";try{who=player?.CharacterName??"";}catch{}
  return Mask(string.Join("\n",lines),new[]{who,token,cfg.WebKey,currentName=="Default"||currentName=="默认"?"":currentName,Environment.UserName});
 }
 void About(){
  var p=P();float w=W();var box=Pt(Math.Min(210*u,w*.3f),126*u);
  Rect(p,Pt(w,box.Y+24*u),panel,12*u);Border(p,Pt(w,box.Y+24*u),edge,12*u);
  Picture14(Art("logo"),p+Pt(14*u,12*u),box);
  var t=p+Pt(box.X+36*u,30*u);
  Label(t,"星匣 "+Ver,ink,F*1.25f,false,0,true);
  Label(t+Pt(0,36*u),"作者   夏舍 · Xaes",gold,F);
  Label(t+Pt(0,64*u),"模组设置、换装、汉化，都在游戏里完成",muted,F,false,w-box.X-50*u);
  At(p+Pt(0,box.Y+40*u));
  Gold("找作者");
  if(B("小红书主页"))OpenWeb(RedPage);
  Same();if(B("QQ "+AuthorQQ)){ImGui.SetClipboardText(AuthorQQ);message="QQ 号已复制。加好友请备注星匣";}
  if(ImGui.IsItemHovered())ImGui.SetTooltip("点击复制号码");
  Same();if(B("GitHub 主页"))OpenWeb(HubPage);
  Hint("报错请先填反馈，加好友请备注星匣。");
  Div();Gold("遇到问题");
  if(Primary("填写反馈"))OpenWeb(FormPage);
  Same();if(B("一键复制问题信息")){ImGui.SetClipboardText(Report());message="已复制，粘贴到反馈里就行。不含角色名和密钥";}
  Hint("反馈表不显示你的名字，可能需要登录腾讯文档。先点复制，再粘贴到表里，作者查起来快很多。");
  Div();Gold("更新日志");
  foreach(var (version,lines) in News){
   bool open=newsPage==version;
   if(B((open?"收起  ":"查看  ")+version+"##news"+version))newsPage=open?"":version;
   if(open)NewsLines(version,lines);
  }
  Div();Gold("正版说明");
  Wrap("星匣完全免费，只在 GitHub 的 xiashe233/StarBridge 发布。花钱买到的、别处下载的都不是作者给的，小心被改过。");
  Div();Gold("感谢");
  Wrap("白煮、泈，帮忙测试插件的亲友。");
  Wrap("Penumbra、Glamourer、Dalamud、xivModdingFramework（TexTools）、CTranslate2、SentencePiece、Lucide 图标，还有所有做模组和帮忙反馈的人。");
  Hint("完整的第三方许可在插件文件夹的 THIRD_PARTY_NOTICES 和 notices 里。");
  Div();Hint("你的封面、词库、备份和设置都存在这台电脑上。");Wrap(data);
  if(B("打开本地数据"))OpenDir(data);
  Same();if(B("查看新手教程"))Navigate("新手教程");
 }
 string newsPage="";
}
