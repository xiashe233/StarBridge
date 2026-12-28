using System;
using System.Linq;
using System.Numerics;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
namespace StarBridge;
// Three kinds of feedback. A result floats by on its own, a decision or a failure opens one small
// window, and whatever was put off stays as a button at the top of the page.
public sealed partial class Plugin {
 string messageText="将模组包拖到窗口任意位置即可导入。",tipText="",trouble="",lastTrouble="";
 long tipSince=-100000,tipLast,troubleLast=-100000;
 string message{
  get=>messageText;
  set{
   var text=value??"";long now=Environment.TickCount64;
   // The same text written again every frame counts as one.
   if(text!=messageText||now-tipLast>1500){tipText=text;tipSince=now;}
   messageText=text;tipLast=now;
  }
 }
 void Fail(string text){
  if(string.IsNullOrWhiteSpace(text))return;
  long now=Environment.TickCount64;bool again=text==lastTrouble&&now-troubleLast<1500;
  lastTrouble=text;troubleLast=now;messageText=text;tipText="";
  if(!again)trouble=text;
 }
 static string Advice(string text){
  bool Has(params string[] words)=>words.Any(w=>text.Contains(w,StringComparison.OrdinalIgnoreCase));
  if(Has("登录","读不到","角色"))return "等角色完全加载出来，再试一次。";
  if(Has("Glamourer"))return "确认 Glamourer 已安装并启用，再试一次。";
  if(Has("Penumbra"))return "确认 Penumbra 已启用，模组目录没有问题，再试一次。";
  if(Has("占用","being used","正由另一"))return "可能有别的程序正在用这个文件，关掉它再试一次。";
  if(Has("denied","权限","拒绝访问"))return "星匣没有权限改这个位置，检查一下文件夹是不是只读。";
  if(Has("空间","disk","space"))return "看看硬盘空间够不够。";
  if(Has("网络","连接","timeout","timed out","超时"))return "检查一下网络，过一会儿再试。";
  return "可以再试一次。还是不行，就复制问题信息发给作者。";
 }
 bool AnyOpen=>opened||quickOpen||saveOpen||fit!=null&&!fitShut;
 bool Quiet14=>condition13!=null&&condition13[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat]||Loading14;
 // ---- which window is due, one at a time ----
 readonly HashSet<string> offTold=new(),rivalTold=new();
 bool choiceTold,pickAsk;
 int packsTold;
 object rowsTold;
 string cardNow="";
 bool OffAsking=>fit!=null&&(!fitShut||opened||quickOpen)&&offMods.Any(k=>!offTold.Contains(k));
 string DueCard(){
  if(section=="下载中心"&&opened&&!folded||activeReceipt?.Kind=="ask")packsTold=PendingDownloads;
  packsTold=Math.Min(packsTold,PendingDownloads);
  if(pickNote=="")pickAsk=false;
  if(shot!=null)return "";
  if(trouble!=""&&AnyOpen)return "trouble";
  if(webChoice&&opened&&!folded)return "web";
  if(askShot!="")return "shot";
  if(CoverAsking)return "cover";
  if(confirm!=null||newsOpen||saveOpen||Quiet14)return "";
  bool page=opened&&!folded;
  if(page&&startNote!="")return "start";
  if(OffAsking)return "off";
  if(pickAsk&&(page||quickOpen))return "rival";
  if(!page)return "";
  if(!cfg.Chosen32&&!choiceTold&&section is not ("翻译方式" or "免责声明" or "新手教程"))return "choose";
  if(PendingDownloads>packsTold)return "packs";
  if(section is "首页" or "我的衣柜"&&rows.Count>0&&!ReferenceEquals(rows,rowsTold))return "rows";
  return "";
 }
 // A window behind must not come forward over the small one when it is clicked.
 ImGuiWindowFlags Under=>cardNow==""&&!saveOpen?ImGuiWindowFlags.None:ImGuiWindowFlags.NoBringToFrontOnFocus;
 void DrawCard(){
  switch(cardNow){
   case "shot":ShotAskWindow();break;
   case "cover":CoverAskWindow();break;
   case "trouble":
    string text=trouble;
    Card("没有完成",()=>{
     Wrap(text);Hint(Advice(text));Gap(4*u);
     if(Primary("知道了"))trouble="";
     Same();if(B("看安装记录")){trouble="";Show();Navigate("安装记录");}
     Same();if(B("复制问题信息")){ImGui.SetClipboardText(Report()+"\n刚才的提示  "+Mask(text,Array.Empty<string>()));trouble="";message="已复制，粘贴到反馈里就行";}
    },()=>trouble="");break;
   case "web":
    Card("封面想怎么弄？",()=>{
     Hint("选一次就记住，以后可以在「系统设置 → 目录与监听」里改。");Gap(3*u);
     if(Primary("自己复制粘贴")){SetWebMode(1);message="已记住。点「打开原网页」，右键图片选「复制图像」，回来点「粘贴为封面」";return;}
     Hint("打开网页，右键复制图片，回来粘贴。不用装东西。");Gap(4*u);
     if(B("装 Edge 浏览器组件")){SetWebMode(2);Navigate("浏览器组件");return;}
     Hint("第一次要花一分钟装好，以后下载模组时自动把网站大图带过来。");
    },()=>webChoice=false);break;
   case "start":
    Card("设置文件出过问题",()=>{Wrap(startNote);Gap(4*u);if(Primary("知道了"))startNote="";},()=>startNote="");break;
   case "off":{
    var off=offMods.Where(k=>!offTold.Contains(k)).ToArray();
    void Told()=>offTold.UnionWith(off);
    Card(off.Length>1?"有 "+off.Length+" 个模组还没开启":"这个模组还没开启",()=>{
     foreach(var k in off.Take(4))Gold(Brief(list.GetValueOrDefault(k,k),44));
     if(off.Length>4)Hint("还有 "+(off.Length-4)+" 个");
     Wrap("所以现在看到的是原版装备。要去开启吗？");Gap(4*u);
     if(Primary("去模组设置开启")){Told();OpenModSettings(off[0]);return;}
     Same();if(B("先不用"))Told();
    },Told);break;}
   case "rival":
    Card("和别的精选撞了",()=>{
     Wrap(pickNote);Hint("想两件都用，可以在冲突处理里把其中一件换到别的装备。");Gap(4*u);
     if(Primary("去冲突处理")){pickAsk=false;pickNote="";Show();Navigate("冲突处理");return;}
     Same();if(B("知道了")){pickAsk=false;pickNote="";}
    },()=>pickAsk=false);break;
   case "choose":
    Card("还没选翻译方式",()=>{
     Wrap("选好以后，新装的模组才知道要不要汉化、用什么方式汉化。");Gap(4*u);
     if(Primary("现在去选")){choiceTold=true;Navigate("翻译方式");return;}
     Same();if(B("稍后"))choiceTold=true;
    },()=>choiceTold=true);break;
   case "packs":
    Card("有 "+PendingDownloads+" 个安装包等你确认",()=>{
     foreach(var x in pendingPackages.Take(4))Gold(Brief(System.IO.Path.GetFileName(Str(x.Data,"file")),48));
     Wrap("确认以后才会装进 Penumbra。");Gap(4*u);
     if(Primary("去看看")){packsTold=PendingDownloads;Navigate("下载中心");return;}
     Same();if(B("稍后"))packsTold=PendingDownloads;
    },()=>packsTold=PendingDownloads);break;
   case "rows":
    Card("有 "+rows.Count+" 条译文还没写进模组",()=>{
     Wrap("译文已经翻好了，写进模组后游戏里才看得到。");Gap(4*u);
     if(Primary("继续校对")){rowsTold=rows;Navigate("批量汉化");return;}
     Same();if(B("稍后"))rowsTold=rows;
    },()=>rowsTold=rows);break;
  }
 }
 void Card(string title,Action body,Action close){
  var view=ImGui.GetMainViewport();bool open=true;
  ImGui.SetNextWindowPos(view.WorkPos+view.WorkSize/2,ImGuiCond.Appearing,Pt(.5f,.5f));
  ImGui.SetNextWindowSize(Pt(450*u,0),ImGuiCond.Always);
  ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,Pt(20*u,17*u));
  bool visible=ImGui.Begin(title+"###star14Card"+cardNow,ref open,ImGuiWindowFlags.AlwaysAutoResize|ImGuiWindowFlags.NoCollapse|ImGuiWindowFlags.NoSavedSettings);
  try{if(visible)body();}
  finally{ImGui.End();ImGui.PopStyleVar();if(!open)close();}
 }
 void OpenModSettings(string k){Show();detailFor=k;detailTab=0;Inspect(k);}
 // ---- a line that floats by near the top and needs no click ----
 internal static float TipAlpha(long age,int length){
  float stay=Math.Clamp(2600+55*length,3000,8000);
  return age<0||age>stay?0:Math.Min(Math.Min(age/150f,(stay-age)/350f),1);
 }
 void DrawTip(ImDrawListPtr to,Vector2 from,Vector2 area){
  if(tipText==""||shot!=null)return;
  string text=Brief(tipText.Trim(),160);
  float alpha=TipAlpha(Environment.TickCount64-tipSince,text.Length);if(alpha<=0)return;
  uint Tint(Vector4 c,float strength=1)=>C(new Vector4(c.X,c.Y,c.Z,strength*alpha));
  float wrap=Math.Min(area.X-120*u,540*u);var words=ImGui.CalcTextSize(text,false,wrap);
  var size=words+Pt(66*u,26*u);var p=from+Pt((area.X-size.X)/2,78*u-(1-alpha)*8*u);
  p=Pt(MathF.Round(p.X),MathF.Round(p.Y));
  to.AddRectFilled(p,p+size,Tint(pop,.97f),12*u);to.AddRect(p,p+size,Tint(teal,.9f),12*u,ImDrawFlags.None,1.4f*u);
  var c=p+Pt(25*u,size.Y/2);float r=7*u;
  to.AddQuadFilled(c-Pt(0,r),c+Pt(r*.32f,0),c+Pt(0,r),c-Pt(r*.32f,0),Tint(teal));
  to.AddQuadFilled(c-Pt(r,0),c-Pt(0,r*.32f),c+Pt(r,0),c+Pt(0,r*.32f),Tint(teal));
  to.AddText(ImGui.GetFont(),F,p+Pt(46*u,13*u),Tint(ink),text,wrap+1);
 }
 // ---- the button that collects a single piece ----
 float StarWidth(string text)=>Measure(text)+36*u;
 void StarPill(Vector2 p,Vector2 size,string text,bool on,bool over){
  Rect(p,size,on?new Vector4(gold.X,gold.Y,gold.Z,.20f):over?active:low,size.Y/2);
  Border(p,size,new Vector4(gold.X,gold.Y,gold.Z,on||over?.95f:.55f),size.Y/2,1.2f*u);
  Star(p+Pt(16*u,size.Y/2),7*u,gold);
  Label(p+Pt(28*u,(size.Y-F)/2),text,on||over?gold:ink,F);
 }
}
