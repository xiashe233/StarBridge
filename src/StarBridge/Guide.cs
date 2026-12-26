using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace StarBridge;
public sealed partial class Plugin {
 int guideRoute;
 static readonly (string icon,string name)[] guideTabs={
  ("FolderCheck","首次设置"),("Languages","手动汉化"),("CloudDownload","下载演示"),
  ("MousePointer2","拖入与封面"),("BookOpen","功能索引"),("Shirt","衣柜与修复")
 };

 // Only the folder page writes preferences. The illustrated buttons below
 // change the sample, never the real selection, API state or install queue.
 sealed record Lesson(string Title,string Page,string Text,string Tip,
  string Icon,string From,string Action,string Result);
 static readonly Lesson[][] lessons={
  Array.Empty<Lesson>(),
  new Lesson[]{
   new("在衣柜里选一件已安装的模组","我的衣柜",
    "打开「模组管理」里的「我的衣柜」。输入名字找到模组，点「批量选择」，再勾选目标。第一次建议只选一个。",
    "找不到刚装的模组？点左下角「同步新模组」，等衣柜刷新。",
    "Shirt","Moon Dress","批量选择","已选 1 件"),
   new("把勾选的模组带到汉化页","批量汉化",
    "核对已选数量，点「汉化所选」。进入「批量汉化」后先看列表，确认没有多选。按需要选择名称、说明或选项。",
    "想保留原名方便搜索，可以只翻译说明和选项。",
    "ListChecks","已选 1 件","汉化所选","批量汉化"),
   new("生成一份可以检查的译文","批量汉化",
    "先在「翻译方式」装好模型，点「本地预览」。要用模型，先在「翻译接口」填地址、模型和密钥，点「使用此接口」，回来点「API 预览」。",
    "使用远程 API 会发送待译文字，也可能产生费用。预览完成后再决定是否写入。",
    "Cpu","Hide Ribbon","本地预览","隐藏蝴蝶结"),
   new("核对每行译文","批量汉化",
    "对照原文检查译文。想换说法就直接编辑中文，想保留原文就取消勾选该行。还有下一页时，逐页核对。",
    "例如把「长袖子」改成「长袖」。演示只改变上面的示例，实际修改要在批量汉化页操作。",
    "FileText","Long Sleeves","编辑译文","长袖"),
   new("备份原文，再保存中文","批量汉化",
    "点「备份并写入」，确认后等底部显示结果。回到 Penumbra 打开模组选项，检查中文是否已经显示。",
    "需要还原时，在衣柜勾选同一模组，打开「检测修复」里的「备份还原」。",
    "Library","2 条译文","备份并写入","原文已备份")
  },
  new Lesson[]{
   new("让星匣看见浏览器的下载","目录与监听",
    "在「系统设置」打开「目录与监听」。选择浏览器保存文件的那个文件夹，点「检查并保存」。如果已暂停，再点「开启下载监听」。",
    "先等「下载中心」显示「下载监听中」再下载。原来就在里面的包不会补装，可以直接拖入星匣。",
    "FolderOpen","浏览器下载目录","检查并保存","下载监听中"),
   new("选择自动汉化方式","目录与监听",
    "在「下载后的处理方式」选择「本地机翻」，首次需下载或导入模型后才能离线翻译。选择「仅安装」会保留原文。需要模型翻译时，先在「翻译接口」启用接口。",
    "若选择「API 翻译」，再点「本次允许自动发送文本」并确认。未授权时会先询问，重新加载插件后需要再次授权。",
    "Settings2","下载后的处理方式","本地机翻","无需密钥"),
   new("下载一个 PMP，观察安装提醒","下载中心",
    "保持插件运行，用浏览器把可信的 PMP 下载到刚才的目录。文件写完并稳定后，星匣会按所选方式处理，窗口可以收起。",
    "PMP 和 TTMP2 默认直接加入。想逐个检查，勾选「PMP 和 TTMP2 也要先询问我」。",
    "CloudDownload","Moon Dress.pmp","模拟下载","汉化并登记"),
   new("收到压缩包时先看清单","下载中心",
    "ZIP、RAR、7Z 都要逐个确认。在「下载中心」看文件名与清单。只有确定这是要装的模组包，才点「确认解压并检查」。",
    "没认出内容时也会提示。普通资料请点「跳过这个包」。不安全的文件会停止处理。",
    "FileArchive","Moon Dress.zip","确认解压并检查","找到 3 个模组"),
   new("看双语文件名，挑需要的版本","下载中心",
    "解压检查后，候选名会优先在本机翻译，并保留原名。API 模式下可另行确认翻译文件名。按自己的体型勾选，例如 Bibo+ M。配件可另选，S 和 M 通常只选一个。",
    "核对按钮上的数量，再点「本地汉化并安装」或「API 汉化并安装」。如有重叠提醒，先检查是否选了同款的两个版本。",
    "ListChecks","Dress · Bibo+ M","勾选 M 版","连衣裙 · M"),
   new("去 Penumbra 检查实际效果","安装记录",
    "看安装提醒中的模组名和处理结果。可以从提醒前往 Penumbra，或在「安装记录」找回这条记录。确认当前角色使用的合集已经启用该模组。",
    "安装衣服后还需穿上被替换的装备。没看到模组时可输入 /star sync 再同步一次。",
    "Bell","Moon Dress","查看结果","已登记到列表")
  },
  new Lesson[]{
   new("把模组包从资源管理器拖进来","下载中心",
    "保持星匣窗口打开。从资源管理器选中一个或多个 PMP、TTMP2、ZIP、RAR、7Z，拖到窗口任意页面，看到高亮后松开。",
    "压缩包仍需确认。若拖放不可用，在「下载中心」点「选择文件」，再点「加入队列」。",
    "Files","Moon Dress.pmp","模拟拖入","下载中心"),
   new("先打开目标模组的详情","我的衣柜",
    "回到「我的衣柜」，退出批量选择。打开要换封面的模组详情，核对名字，找到当前封面或「暂无封面」的位置。",
    "换封面用单张图片，安装模组用模组包。请分开拖入。",
    "Shirt","Moon Dress","打开详情","模组封面"),
   new("把图片放在封面框里","我的衣柜",
    "从资源管理器拖入一张 JPG、PNG 或 WebP，把鼠标移到封面上，看到边框高亮再松开。等底部提示后回衣柜核对。",
    "如果有任务在运行，等它结束再试。也可以在详情中选择图片设置封面。",
    "Image","新封面.png","放到封面框","封面已更新"),
   new("拍下当前试穿效果","我的衣柜",
    "穿好衣服，在模组详情点「拍摄封面」。调整游戏视角后立即拍摄或等 3 秒。预览时拖动选框，用滚轮缩放，确认后设为封面。",
    "聊天栏和角色名可能入镜。先检查选框里的内容，重拍或取消会保留原封面。",
    "Image","试穿中","3 秒后拍摄","预览与裁剪"),
   new("把星匣折叠起来","我的衣柜",
    "点主窗口右上角的减号，拖动浮条到顺手的位置。双击浮条或输入 /star 展开，回到刚才的页面。",
    "折叠时下载监听仍按原来的设置工作，可以在浮条上查看待确认数量。",
    "Shirt","模组详情","折叠窗口","展开继续")
  },
  Array.Empty<Lesson>(),
  new Lesson[]{
   new("试穿和恢复","我的衣柜","启用 Glamourer，在衣柜打开服装详情，点原版装备名就能试穿。再点同部位的另一件即可切换。用浮窗恢复，或确认保留。","共用角色合集时，临时开启也会影响同合集角色。","Shirt","服装详情","点装备名","恢复原样"),
   new("重绘自己","试穿与重绘","切换模组后画面没更新时，点左下角的个人重绘。需要刷新周围角色时再用全体重绘。","可以在试穿与重绘中启用自动重绘。","RefreshCw","开关模组","个人重绘","刷新外观"),
   new("整理衣柜","我的标签","创建标签，按作者或名称关键词添加规则。衣柜批量选择后可为多件模组添加标签。","衣柜展开筛选，可组合部位、体型和标签并保存。","BookMarked","连衣裙","添加标签","夏日衣柜"),
   new("找回缺失资源","模组体检","开始体检，确认一键修复。星匣会核对每个包，补回缺失文件后自动复查。","在备份管理开启原包归档，可保留从 ZIP 中选择的 PMP。","ScanLine","缺失贴图","匹配原包","修复复查"),
   new("升级旧材质","升级旧包","到工坊下载转换组件，设置游戏目录。在体检结果旁点升级副本，或在工坊选原包。","安装新副本后先关闭原版，再检查外观。","PackageOpen","旧模型","升级副本","另存 PMP")
  }
 };

 void GuideMove(int route,int step){
  guideRoute=route;guideStep=step;guideCn=false;ImGui.SetScrollY(0);
 }
 void GuideExit(string page){
  cfg.Ready=true;Save();Navigate(page);
 }
 void Guide(){
  guideRoute=Math.Clamp(guideRoute,0,guideTabs.Length-1);
  var p=P();float width=W(),gap=6*u;float part=(width-gap*(guideTabs.Length-1))/guideTabs.Length;
  var sz=Pt(part,45*u);
  for(int i=0;i<guideTabs.Length;i++){
   var a=p+Pt(i*(part+gap),0);var (icon,title)=guideTabs[i];
   if(Hit("guideRoute"+i,a,sz,out var hover))GuideMove(i,0);
   bool selected=guideRoute==i;var color=selected?teal:ink;
   Paint(a,sz,selected?active:hover?bar:panel,Glass?19*u:8*u);
   bool showIcon=part>Measure(title)+45*u;
   if(showIcon)Icon(icon,a+Pt((part-Measure(title))/2-14*u,12*u),21*u,color);
   Label(a+sz/2+Pt(showIcon?13*u:0,0),title,color,F,true,part-10*u,selected);
  }
  At(p+Pt(0,sz.Y+16*u));
  int count=guideRoute switch{0=>2,4=>tabs.Length,_=>lessons[guideRoute].Length};
  int step=guideStep=Math.Clamp(guideStep,0,count-1);
  string destination="";
  if(guideRoute==4)GuideIndex();
  else{
   Lesson card=guideRoute==0?null:lessons[guideRoute][step];
   GuideProgress(count,card?.Title??(step==0?"连接 Penumbra，核对下载目录":"补全转换工具的路径（可选）"));
   if(card==null)GuidePaths();
   else{
    GuideExample(card);
    Wrap(card.Text);
    Hint(card.Tip);
    destination=card.Page;
   }
  }
  Div();
  if(step>0){if(B("上一步"))GuideMove(guideRoute,step-1);Same();}
  if(step+1<count){
   if(Primary("下一步"))GuideMove(guideRoute,step+1);
  }else if(guideRoute==0){
   if(Primary("学习手动汉化"))GuideMove(1,0);
   Same();if(B("看下载演示"))GuideMove(2,0);
  }else if(Primary("完成教程"))GuideExit("我的衣柜");
  if(destination!=""){Same();if(B("前往"+destination))GuideExit(destination);}
  if(step+1<count||guideRoute==0){Same();if(B("结束教程"))GuideExit("我的衣柜");}
  Hint("输入 /star help 可随时回到教程。");
 }
 void GuideProgress(int total,string title){
  var p=P();float width=W(),cell=(width+6*u)/total;
  for(int i=0;i<total;i++){
   var a=p+Pt(i*cell,0);
   if(Hit("guideStep"+i,a,Pt(cell-6*u,13*u),out var over))GuideMove(guideRoute,i);
   Rect(a+Pt(0,4*u),Pt(cell-6*u,4*u),over?teal:i<=guideStep?gold:edge,2*u);
   if(over)ImGui.SetTooltip("第 "+(i+1)+" 步");
  }
  var line=p+Pt(0,24*u);
  Label(line,"0"+(guideStep+1)+"  /  0"+total,gold,F);
  Label(line+Pt(94*u,-2*u),title,ink,F*1.13f,false,width-96*u,true);
  At(line+Pt(0,F*1.15f+16*u));
 }
 void GuidePaths(){
  if(guideStep==0){
   Gold(connected&&path!=""?"Penumbra 已连接":"等待 Penumbra");
   Wrap(connected&&path!=""?path:"请先在卫月启用 Penumbra，在它的设置中选择模组根目录。星匣会自动读取。");
   DirRow("浏览器下载目录",cfg.Drop,s=>{cfg.Drop=s;RevokeDownloadApi();});
   Hint("选浏览器保存文件的文件夹，和模组目录分开。启动监听后，新下载的 PMP 默认会直接安装。只想手动添加时可暂停监听。");
   if(B(watch?"暂停下载监听":"启动下载监听"))ChangeWatch(true);
   Same();
  }else{
   Wrap("只使用 PMP 可以跳过。导入 TTMP2 或转换旧包需要游戏目录。可在工坊下载组件，也可指定本机 TexTools。");
   DirRow("游戏 game 目录（包含 sqpack）",cfg.Game,s=>cfg.Game=s);
   DirRow("本机 TexTools 目录（可选）",cfg.TT,s=>cfg.TT=s);
  }
  if(Primary("检查并保存"))Run("check");
  Same();if(B("补全空白目录"))Run("detect");
  Hint("检查结果显示在窗口底部。以后可以在「系统设置」的「目录与监听」修改。");
 }
 void GuideExample(Lesson card){
  var p=P();float width=W(),height=152*u;
  var left=Pt(width*.17f,78*u);var right=Pt(width*.83f,78*u);var center=Pt(width*.5f,78*u);
  Paint(p,Pt(width,height),low,12*u);
  Label(p+Pt(15*u,10*u),"操作演示  ·  点中间按钮试一试，不会安装或发送数据",muted,F*.86f,false,width-29*u);
  Icon(card.Icon,p+left-new Vector2(21*u),42*u,teal);
  Label(p+left+Pt(0,42*u),card.From,ink,F*.92f,true,width*.31f);
  Icon("ArrowRight",p+Pt(width*.32f,78*u)-new Vector2(12*u),24*u,muted);
  Icon("ArrowRight",p+Pt(width*.68f,78*u)-new Vector2(12*u),24*u,guideCn?good:muted);
  var sz=Pt(width*.295f,46*u);var a=p+center-sz/2;
  if(Hit("guideTrial",a,sz,out var over))guideCn=!guideCn;
  Paint(a,sz,over?active:panel,Glass?22*u:8*u);
  Border(a,sz,gold,Glass?22*u:8*u);
  var action=guideCn?"重新演示":card.Action;
  var px=Math.Min(F,F*(sz.X-14*u)/Math.Max(1,Measure(action)));
  Label(p+center,action,gold,px,true);
  Icon("MousePointer2",a+sz-Pt(17*u,10*u),28*u,ink);
  Icon(guideCn?"CircleCheck":"Clock3",p+right-new Vector2(21*u),42*u,guideCn?good:muted);
  Label(p+right+Pt(0,42*u),guideCn?card.Result:"等待操作",guideCn?good:muted,F*.92f,true,width*.31f);
  At(p+Pt(0,height+17*u));
 }
 static readonly string[][] guideInfo={
  new[]{"在衣柜查看、启停模组，在详情更换封面。","按当前装备模型查找模组候选。","安装本地模组，确认压缩包和待选版本。","查看安装结果和失败原因。","快速找到收藏的模组。","集中查看已关注的作者和作品。","保存一组模组与选项，方便换装。","创建标签、管理关键词规则。","回到最近试过的服装。"},
  new[]{"预览和编辑译文，备份后写入。","查看已经保存的 API 译文。","固定喜欢的词语译法。","配置在线模型或本机接口。","估算勾选模组要翻译的文本量。"},
  new[]{"制作改到同部位装备的副本。","换到已解锁的舞蹈，不解锁动作。","换到同种族可用的发型编号。","调用 TexTools 尝试升级并另存旧包。","导出整包或从详情拆出选项。","把多个模组的独立资源打进同一包。"},
  new[]{"查缺失文件和配置错误，按提示处理。","查哪些模组修改相同资源。","查看补回和跳过记录。","归档原包或备份所选模组。","用星匣备份找回原文。","备份并移除本次安装的模组。"},
  new[]{"调整安装通知的显示方式。","设置下载目录、自动机翻或 API 翻译。","下载独立模型或改用 API。","切换深海金、苹果玻璃或放大文字。","配置临时启用和自动重绘。","按步骤练习汉化、下载和换封面。","核对备份范围和接口隐私。","查看作者、联系信息和数据目录。"}
 };
 void GuideIndex(){
  int group=guideStep;
  GuideProgress(tabs.Length,tabs[group]);
  int i=0;
  foreach(var (name,icon) in Nav[group]){
   if(icon=="")continue;
   var row=P();var area=Pt(W(),43*u);
   if(Hit("guideIndex"+name,row,area,out var over)){
    if(name=="新手教程")GuideMove(0,0);else GuideExit(name);
   }
   Rect(row,area,over?active:panel,7*u);
   Icon(icon,row+Pt(12*u,11*u),21*u,teal);
   Label(row+Pt(45*u,(area.Y-F)*.5f),name,ink,F);
   var blurb=guideInfo[group];
   if(i<blurb.Length)Label(row+Pt(168*u,(area.Y-F)*.5f),blurb[i],muted,F*.94f,false,area.X-203*u);
   Icon("ChevronRight",row+Pt(area.X-29*u,11*u),21*u,muted);
   i++;
  }
 }
}
