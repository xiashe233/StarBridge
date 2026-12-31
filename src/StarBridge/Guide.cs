using System;
using System.Numerics;
using System.Collections.Generic;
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
    "找不到刚装的模组？点左下角合集名旁边的同步图标，等衣柜刷新。",
    "Shirt","Moon Dress","批量选择","已选 1 件"),
   new("把勾选的模组带到汉化页","批量汉化",
    "核对已选数量，点「汉化所选」。进入「批量汉化」后先看列表，确认没有多选。按需要选择名称、说明或选项。",
    "想保留原名方便搜索，可以只翻译说明和选项。",
    "ListChecks","已选 1 件","汉化所选","批量汉化"),
   new("生成一份可以检查的译文","批量汉化",
    "先在「翻译方式」装好模型，或在「翻译接口」填好地址、模型和密钥。回到这里点底部的「翻译所选」。",
    "使用远程 API 会发送待译文字，也可能产生费用。预览完成后再决定是否写入。",
    "Cpu","Hide Ribbon","翻译所选","隐藏蝴蝶结"),
   new("核对每行译文","批量汉化",
    "对照原文检查译文。想换说法就直接编辑中文，想保留原文就取消勾选该行。还有下一页时，逐页核对。",
    "例如把「长袖子」改成「长袖」。演示只改变上面的示例，实际修改要在批量汉化页操作。",
    "FileText","Long Sleeves","编辑译文","长袖"),
   new("备份原文，再保存中文","批量汉化",
    "点底部的「写入模组」，确认后等底部显示结果。回到 Penumbra 打开模组选项，检查中文是否已经显示。",
    "需要还原时，在衣柜勾选同一模组，打开「检测修复 → 备份与恢复」里的「还原译文」。",
    "Library","2 条译文","写入模组","原文已备份")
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
    "核对按钮上的数量，再点「汉化并导入」，或「不翻译，直接导入」。如有重叠提醒，先检查是否选了同款的两个版本。",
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
   new("用原网站的图片当封面","我的衣柜",
    "在下载网页上右键图片，选「复制图像」。回到模组详情，点「粘贴为封面」就好。找不到网页时点「打开原网页」。",
    "养成习惯，下模组时顺手复制一张。剪贴板只记得最后一次，所以下一个、贴一个。也可以装 Edge 组件自动带封面。",
    "Image","复制的图片","粘贴为封面","封面已更新"),
   new("把图片放在封面框里","我的衣柜",
    "从资源管理器拖入一张 JPG、PNG 或 WebP，把鼠标移到封面上，看到边框高亮再松开。等底部提示后回衣柜核对。",
    "如果有任务在运行，等它结束再试。也可以在详情中选择图片设置封面。",
    "Image","新封面.png","放到封面框","封面已更新"),
   new("拍下当前试穿效果","我的衣柜",
    "穿好衣服，在模组详情点「截图做封面」。转好镜头，拖动取景框或点「重新框选」圈出想要的位置，再点「拍下框里的画面」。",
    "打开「隐藏游戏界面」，聊天和名字就不会入镜，拍完自动恢复。重拍或不要了会保留原封面。",
    "Image","试穿中","3 秒后拍摄","预览与裁剪"),
   new("把星匣折叠起来","我的衣柜",
    "点主窗口右上角的减号，拖动浮条到顺手的位置。双击浮条或输入 /star 展开，回到刚才的页面。",
    "折叠时下载监听仍按原来的设置工作，可以在浮条上查看待确认数量。",
    "Shirt","模组详情","折叠窗口","展开继续")
  },
  Array.Empty<Lesson>(),
  new Lesson[]{
   new("试穿和恢复","我的衣柜","启用 Glamourer，在衣柜打开服装详情，点原版装备名就能穿上。同部位直接换掉，别的部位不动，可以一直接着试。浮窗里能撤销上一步、恢复原样。","试穿不会开关模组。模组没开启时会提醒你，点一下去模组设置打开。","Shirt","服装详情","点装备名","撤销或恢复"),
   new("重绘自己","试穿与重绘","切换模组后画面没更新时，点左下角的「重绘自己」。需要刷新周围角色时再点「重绘周围」。","可以在试穿与重绘中启用自动重绘。","RefreshCw","开关模组","重绘自己","刷新外观"),
   new("整理衣柜","我的标签","创建标签，按作者或名称关键词添加规则。衣柜批量选择后可为多件模组添加标签。","衣柜展开筛选，可组合部位、体型和标签并保存。","BookMarked","连衣裙","添加标签","夏日衣柜"),
   new("找回缺失资源","模组体检","开始体检，确认一键修复。星匣会核对每个包，补回缺失文件后自动复查。","在备份管理开启原包归档，可保留从 ZIP 中选择的 PMP。","ScanLine","缺失贴图","匹配原包","修复复查"),
   new("先锁定再试衣","试衣间","点衣服直接穿上。满意的部位点亮锁住，再试别的衣服时不会换掉。点前后对比可以看差别。","锁定只管试衣，切换整套搭配时不受影响。恢复原样会跳过你手动换过的装备。","Shirt","点衣服穿上","锁定部位","保存为搭配"),
   new("穿搭日历","穿搭日历","保存或切换过的搭配都会记在日历里，点日期找到那天的图片，点一下穿回。","日历保留本机最近 120 次保存或切换。想知道身上穿的是哪些模组，打开「当前穿搭 → 用了哪些模组」查。","History","选择日期","点击图片","穿回搭配"),
   new("自动换装","自动换装","先保存搭配，再把当前职业或地图和搭配连起来，最后开启总开关。","登录与拍照也能触发。战斗或过场时先等着，等太久就跳过。","RefreshCw","选择条件","指定搭配","启用规则"),
   new("选择空闲目标","更换装备","勾选一件服装，识别并选择来源，查看推荐，再生成副本。舞蹈也可以这样处理。","不会自动解锁动作。先停用原版再测试副本。","Hammer","选择来源","自动分配","试穿副本"),
   new("管理磁盘空间","空间管理","先扫描，再按体积、贴图重复或使用时间筛选。核对搭配引用后将不需要的整件模组移到回收站。","单独贴图只显示线索。回收项目彻底删除后不能恢复。","Files","扫描","移入回收站","还原或清除"),
   new("检查依赖与补翻","前置检测","检查体型和骨骼提示，再去模组详情核对作者说明。已汉化的模组可在原文与纠错中编辑。","在批量汉化页自动勾选待补翻，核对预览后写入。API 费用按你填写的单价估算。","Languages","检查前置","悬停译文","预览补翻"),
   new("卸下身上的装备","当前穿搭","打开「当前穿搭」，每个部位都列出来了。点「卸下」脱掉，点「穿回」再穿上。点名字能换成别的装备，点色块能染色。","只改自己看到的外观，背包里的装备不会动。卸错了点「撤销上一步」。","Shirt","找到部位","点卸下","随时穿回"),
   new("收藏单件自由搭配","我的精选","在模组详情的「试穿」页，点装备右边的「收藏单件」，只收藏那一件。到「我的精选」按部位挑，点一件穿一件，搭好后保存为搭配。","每件都能单独拍照、改名和加标签，不影响模组封面。只换外观，不会开关模组。","Star","点星星","单独拍照","随意搭配"),
   new("保存穿搭并一键换装","搭配方案","穿好装备，点「保存当前搭配」，起个名字就存好了。可以只存几个部位，也可以不存染色。以后点封面整套换上。","需要 Glamourer。只换保存过的部位，不会开关模组，也不改发型和捏脸。","Shirt","穿好衣服","保存搭配","点封面换装"),
   new("随时打开快捷衣柜","试穿与快捷键","输入 /star quick，或在「系统设置 → 试穿与快捷键」启用 Ctrl + Shift + Q。在衣柜和收藏页点击封面试穿，在搭配页点击封面换装。","想换回上一套，点撤销换装。手动改过的部位会保留。","Layers","快捷指令","点击封面","切换外观"),
   new("为什么没生效","冲突处理","点进模组详情，选择「为什么没生效？」。先确认角色合集与装备，再看缺失文件和优先级。","优先使用会调整整件模组。出现并列时先选择想保留的一件，也可换目标。","ScanLine","角色合集","检查选项","优先使用"),
   new("更新同一件模组","下载中心","把新版本包拖进星匣。若标识相同且版本更高，选择备份后更新，核对要处理的包再确认。","保留个人封面和标签。作者变更分组时需核对选项。备份可在版本备份页找回。","Download","同款包","备份后更新","核对选项"),
   new("移出重复的模组","重复清理","扫描内容相同的模组，逐件选择要移出的目录。所有合集都会受影响。","原目录保留在模组根目录旁，不会释放硬盘空间。要恢复时打开版本备份。","FileArchive","核对两份","移出一份","可恢复"),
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
  Label(line,(guideStep+1).ToString("00")+"  /  "+total.ToString("00"),gold,F);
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
  Border(a,sz,teal,Glass?22*u:8*u);
  var action=guideCn?"重新演示":card.Action;
  var px=Math.Min(F,F*(sz.X-14*u)/Math.Max(1,Measure(action)));
  Label(p+center,action,gold,px,true);
  Icon("MousePointer2",a+sz-Pt(17*u,10*u),28*u,ink);
  Icon(guideCn?"CircleCheck":"Clock3",p+right-new Vector2(21*u),42*u,guideCn?good:muted);
  Label(p+right+Pt(0,42*u),guideCn?card.Result:"等待操作",guideCn?good:muted,F*.92f,true,width*.31f);
  At(p+Pt(0,height+17*u));
 }
 // Keyed by page title so a new page can never shift the descriptions of the others.
 static readonly Dictionary<string,string> pageInfo=new(){
  {"首页","常用搭配、最近安装和需要处理的事项"},
  {"我的衣柜","查看、启停、试穿和整理已安装的模组"},
  {"当前穿搭","把身上的装备卸下、穿回、换一件或染色"},
  {"身上模组","找出身上这套用了哪些模组"},
  {"试衣间","锁住喜欢的部位，再试其他单品"},
  {"下载中心","导入模组包，确认压缩包和版本"},
  {"安装记录","每件模组装好没有，没装好该怎么办"},
  {"我的收藏","收藏过的模组"},
  {"我的精选","挑出好看的单件，自由搭配"},
  {"搭配方案","保存整套或几个部位，点封面换上"},
  {"穿搭日历","按日期找回穿过的搭配"},
  {"自动换装","换职业、换地图或登录时自动换装"},
  {"我的标签","创建标签和自动分类规则"},
  {"批量汉化","翻译标题、说明和选项，校对后写入"},
  {"翻译记忆","查看已保存的 API 译文"},
  {"个人词库","固定喜欢的词语译法"},
  {"翻译接口","连接 DeepSeek、Ollama 或其他接口"},
  {"用量与预估","估算 Token 和费用"},
  {"批量换装备","一次给多件模组换到没人用的装备"},
  {"更换装备","把模组换到同部位的其他装备上"},
  {"更换舞蹈","把舞蹈模组换到其他动作上"},
  {"更换发型","换到同种族可用的发型编号"},
  {"升级旧包","把旧版模组转换成新格式的副本"},
  {"导出与拆分","导出整包，或只拆出一组选项"},
  {"模组体检","缺贴图、缺模型或配置出错时查这里"},
  {"前置检测","检查需要的体型和骨骼模组"},
  {"空间管理","查看占用空间，清理不用的模组"},
  {"回收站","还原或彻底删除移出的模组"},
  {"资源重叠","哪些模组替换了相同资源"},
  {"冲突处理","衣服没生效、被别的模组盖住时查这里"},
  {"重复清理","找出内容完全相同的模组"},
  {"版本备份","退回更新前的版本"},
  {"修复记录","查看补回和升级的结果"},
  {"备份管理","备份所选模组，归档原包"},
  {"备份还原","把汉化过的文字还原成原文"},
  {"撤销安装","移除本次运行安装的模组"},
  {"提醒设置","安装提醒的显示方式"},
  {"目录与监听","设置下载目录和自动安装"},
  {"翻译方式","选择本地机翻、API 或仅安装"},
  {"外观主题","切换三套外观，放大文字"},
  {"菜单设置","置顶、隐藏和排序菜单"},
  {"试穿与快捷键","快捷衣柜小窗、快捷键和自动重绘"},
  {"词库与记忆","固定词语译法，查看保存过的译文"},
  {"更换目标","把模组换到其他装备、舞蹈或发型上"},
  {"空间清理","查看占用，清理重复和不用的模组"},
  {"备份与恢复","退回旧版、还原译文、撤销安装"},
  {"新手教程","按步骤练习汉化、下载和换封面"},
  {"免责声明","使用前的注意事项"},
  {"浏览器组件","用原网站的图片当封面"},
  {"关于星匣","联系作者、反馈问题、更新日志"}
 };
 void GuideIndex(){
  int group=guideStep;
  GuideProgress(tabs.Length,tabs[group]);
  foreach(var (name,icon) in Nav[group]){
   if(icon=="")continue;
   var row=P();var area=Pt(W(),43*u);
   if(Hit("guideIndex"+name,row,area,out var over)){
    if(name=="新手教程")GuideMove(0,0);else GuideExit(name);
   }
   Rect(row,area,over?active:panel,7*u);
   Icon(icon,row+Pt(12*u,11*u),21*u,teal);
   Label(row+Pt(45*u,(area.Y-F)*.5f),name,ink,F);
   Label(row+Pt(168*u,(area.Y-F)*.5f),pageInfo.GetValueOrDefault(name,""),muted,F*.94f,false,area.X-203*u);
   Icon("ChevronRight",row+Pt(area.X-29*u,11*u),21*u,muted);
  }
 }
}
