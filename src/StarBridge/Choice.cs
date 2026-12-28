using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;

namespace StarBridge;
public sealed partial class Plugin {
 Task<bool> modelProbe;
 Task modelInstall;
 CancellationTokenSource modelCancel;
 volatile int modelProgress;
 string modelStatus="";
 bool readyLocal,waitingPrompt;
 bool LocalOK=>(readyLocal||readyFine)&&modelProbe==null;
 bool NeedChoice=>!cfg.Chosen32||cfg.Translate==0&&!LocalOK;
 bool ManualApi=>cfg.Translate==2||useApi&&cfg.Translate!=1;
 void ProbeModel(){
  if(modelProbe==null&&modelInstall==null)modelProbe=Task.Run(()=>{readyFine=FineStore.Ready(data);return ModelStore.Ready(data);});
 }
 void SetupModel(string source){
  if(modelInstall!=null||modelProbe!=null)return;
  modelCancel=new CancellationTokenSource();
  var cancel=modelCancel.Token;
  modelProgress=source.Length==0?0:100;
  modelStatus="";
  modelInstall=Task.Run(()=>ModelStore.Install(data,source,n=>modelProgress=n,cancel),cancel);
 }
 void CheckSetup(){
  CheckFine();
  if(modelProbe?.IsCompleted==true){
   readyLocal=modelProbe.IsCompletedSuccessfully&&modelProbe.Result;
   modelProbe=null;
   if(cfg.Chosen32&&cfg.Translate==0&&!readyLocal&&!readyFine){cfg.Chosen32=false;section="翻译方式";modelStatus="模型缺失或校验失败，请重新导入、下载或选择 API。";Save();}
  }
  if(modelInstall?.IsCompleted==true){
   var t=modelInstall;modelInstall=null;
   var cancelled=modelCancel.IsCancellationRequested;
   modelCancel.Dispose();modelCancel=null;
   if(t.IsCompletedSuccessfully){
    readyLocal=true;modelStatus="模型已校验，可在本机离线翻译。";
    if(activateWhenReady)cfg.Fine=false;
    if(!cfg.Chosen32||cfg.Translate==0||activateWhenReady)SetMode(0);
    Notice(modelStatus);
   }else{
    modelStatus=cancelled?"已取消。可以重试或改用 API。":t.IsCanceled?"下载超时，请重试或手动导入。":"模型安装失败。"+Brief(t.Exception?.GetBaseException().Message,140)+"  可重试或手动导入。";
    Notice(modelStatus);
   }
   activateWhenReady=false;
  }
 }
 bool activateWhenReady;
 void SetMode(int value){
  if(value==0&&!LocalOK){Navigate("翻译方式");return;}
  if(value!=0)activateWhenReady=false;
  cfg.Chosen32=true;cfg.Translate=value;waitingPrompt=false;RevokeDownloadApi();
  if(value!=0)watchMods=false;
  if(value!=2){useApi=false;token="";}
  Save();
  message=value==0?"本地机翻已启用":value==2?"已选择 API，未授权的任务会等待确认。":"已选择仅安装，保留原文。";
 }
 void RequireChoice(){
  if(waitingPrompt)return;
  if(section!="翻译方式"&&confirm==null)Navigate("翻译方式");
  waitingPrompt=true;Show();message="新包已排队，请先选择翻译方式。";
 }
 void ApiPrivacy(){
  Gold("API 密钥与隐私");
  Wrap("API Key 只在本机内存中暂存，不写入插件设置。清空密钥或重新加载插件后需再次填写。");
  Hint("请求时，密钥会发送给你选择的服务进行身份验证。翻译时还会发送待译文字，服务商可能保存内容并计费。星匣不会将密钥发给作者，也不会上传模组包。原文片段和译文会缓存在本机。");
 }
 void ModePanel(string icon,string title,string info){
  var a=P();var area=Pt(W(),74*u);
  ImGui.Dummy(area);Paint(a,area,panel,(Glass?16:9)*u);
  Icon(icon,a+Pt(17*u,19*u),35*u,teal);
  Label(a+Pt(69*u,12*u),title,ink,F*1.05f,false,area.X-82*u,true);
  Label(a+Pt(69*u,42*u),info,muted,F*.88f,false,area.X-82*u);
 }
 void ModePage(){
  bool installing=modelInstall!=null;
  string status=NeedChoice?"首次使用   ·   请选择翻译方式":cfg.Translate==0?"当前使用本地机翻  ·  "+LocalName:cfg.Translate==2?"当前使用 API 翻译":"当前仅安装";
  Gold(status);
  Hint("随时可以在系统设置切换。没有选好之前，新的安装任务会保留在本次队列里。");
  FinePanel();
  ModePanel("Cpu","小模型    ·    "+(modelProbe==null&&readyLocal?cfg.Chosen32&&cfg.Translate==0&&!UseFine?"使用中":"已安装":modelProbe!=null?"检查中":installing?"安装中":"67.5 MiB"),"英译中 1.9   /   原来的本地机翻。速度快，占用小，长句子容易翻错。");
  if(installing){
   int n=modelProgress;
   ImGui.ProgressBar(n/100f,Pt(Math.Max(100*u,W()-135*u),34*u),n==100?"校验并安装模型…":"正在下载   "+n+"%");
   Same();if(B("取消下载"))modelCancel.Cancel();
  }else if(modelProbe==null){
   if(readyLocal){
    if(Primary("使用小模型"))UseLocal(false);
    Same();if(B("重新校验"))ProbeModel();
    Same();if(B("打开模型目录"))OpenDir(ModelStore.Location(data));
   }else{
    if(Primary("下载并使用")){activateWhenReady=true;SetupModel("");}
    Same();if(B("导入模型包"))ChooseFile("选择英译中 1.9 原包",s=>{activateWhenReady=true;SetupModel(s);},".argosmodel");
    Same();if(B("复用 3.1 模型"))Choose("选择旧版 StarCore 的 _internal/offline 文件夹",s=>{activateWhenReady=true;SetupModel(s);});
    Hint("下载来自 argos-net.com。也可导入 .argosmodel，或选择旧版 StarCore 下的 _internal/offline 文件夹。");
   }
  }
  if(modelStatus!="")Gold(modelStatus);
  Gap(2);
  ModePanel("Plug","API 翻译    ·    无需离线模型","可接入 DeepSeek、Ollama 或兼容接口。远程翻译会将待译文字发给所选服务，可能产生费用。");
  if(Primary("选择 API 并设置")){SetMode(2);Navigate("翻译接口");}
  Same();if(B("仅安装，保留原文")){SetMode(1);Navigate(cfg.Ready?"下载中心":"新手教程");}
  Div();
  Hint("首次使用请备份重要模组和 Penumbra 配置。自动安装默认不启用模组，新下载的压缩包仍需逐个确认。");
  if(B("查看免责声明"))Navigate("免责声明");
  Same();if(B("新手教程"))Navigate("新手教程");
  Same();if(B("目录与监听"))Navigate("目录与监听");
 }
 void Disclaimer(){
  Gold("操作前，请自行备份重要模组");
  Wrap("请将原始 PMP、TTMP2、重要模组的完整文件夹和 Penumbra 合集、选项配置另存到独立位置。建议先用一个模组测试，确认可以恢复后再批量处理。");
  Hint("星匣的文字备份只覆盖支持的文字字段。安装撤销有使用范围，资源修复也需要匹配的原包。它们无法代替完整备份。");
  if(B("打开星匣数据目录"))OpenDir(data);
  if(connected){Same();if(B("打开模组根目录")){EnsureConnection();OpenDir(path);}}
  Div();Gold("安装、升级与兼容性");
  Wrap("仅安装可信来源的文件。安装、翻译、启停、撤销或转换可能改变文件和游戏显示。删除模组会影响所有引用它的合集。游戏或插件更新后可能出现不兼容，工具无法保证每份模组都能正确处理或恢复。");
  Hint("请遵守游戏、模组作者和相关服务的使用条款。机翻可能误译，重要说明请核对原文。对来源或结果有疑问时请先暂停监听。");
  Div();ApiPrivacy();
  Hint("请勿在截图、日志或分享的配置里公开密钥、付费模组内容和个人信息。一次授权仅用于当前接口和下载目录，重新加载后需再次授权。");
  if(B("翻译方式"))Navigate("翻译方式");
  Same();if(B("目录与监听"))Navigate("目录与监听");
 }
}
