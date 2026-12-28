using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
namespace StarBridge;
public sealed partial class Plugin {
 JsonObject diagnosis,repairInfo;
 string repairMod="",repairSrc="";
 int repairPage,otherPage;
 bool showOther;
 readonly Dictionary<string,int> healthSubPages=new();
 void Health(){
  bool conflicts=section=="资源重叠";
  if(!conflicts&&repairMod!=""&&repairInfo!=null){RepairReview();return;}
  Hint(conflicts
   ?"多个模组替换同一路径时，实际显示取决于合集、选项和优先级。先在 Penumbra 对照，确有问题再停用其中一个。"
   :"检查可读取的 v4 模组，包含未启用的选项。文件丢失时，可从同一版本的原始 PMP 补回。扫描不会写入模组。");
  if(conflicts&&Primary("只看角色当前冲突")){Navigate("冲突处理");ScanConflict("");return;}
  if(!conflicts&&B("查找范围与备份"))Navigate("备份管理");
  if(!conflicts)Same();
  if(Primary(diagnosis==null?(conflicts?"检测资源重叠":"开始体检"):"重新检测")){
   repairSummary="";legacyPage=0;healthSubPages.Clear();otherPage=repairPage=0;showOther=false;
   Run("health",null,Array.Empty<string>());
  }
  Same();if(B(conflicts?"查看缺失文件":"查看资源重叠")){Navigate(conflicts?"模组体检":"资源重叠");return;}
  if(diagnosis==null){
   if(healthText!="")Gold(healthText);
   Div();
   if(conflicts){
    Gold("如果换装后效果不对");
    Wrap("例如两件上衣都替换同一件装备，可以先停用不想显示的那件，再检查角色外观。此处的开关只设置当前编辑合集。");
   }else{
    Gold("如果衣服缺了贴图或模型");
    Wrap("开始体检后，星匣会查找匹配的原包。点「一键修复」补回缺失资源。旧模型或旧材质可在这里生成升级副本。");
   }
   return;
  }
  Gold(healthText);Div();
  if(conflicts)HealthOverlaps();else HealthMissing();
 }
 void HealthMissing(){
  ClinicActions();Div();
  var missing=Arr(diagnosis,"missing");
  if(missing.Count==0)Wrap("本次扫描没有发现缺失的资源文件。");
  else{
   Gold("缺失或无法读取    ·    "+missing.Count+" 个模组");
   Hint("只补回能核对来源、路径和用途的缺失资源。已存在但打不开的文件不会被覆盖。");
   if(missing.Count>3)Pager("missing",ref healthPage,missing.Count,3);
   foreach(var result in missing.Skip(healthPage*3).Take(3)){
    var k=Str(result,"folder");var paths=Arr(result,"paths");
    ImGui.PushID("missing/"+k);
    try{
     ImGui.Separator();
     Wrap(Str(result,"name",k)+"    ·    "+paths.Count+" 个文件");
     if(Str(result,"tag")!=""){
      if(Primary("补回 "+Str(result,"count")+" 个文件"))RequestRepair(new[]{result});
      Same();
     }else Hint(Str(result,"reason","未找到可核对的原包。请选同版本 PMP，或从作者处重新下载。空文件和无法读取的现有文件需手动核对。"));
     if(B("选择原始 PMP"))PickRepair(k);
     if(list.ContainsKey(k)){Same();if(B("在 Penumbra 中查看"))Jump(k);}
     HealthPaths(paths,"missingFiles/"+k,3);
    }finally{ImGui.PopID();}
   }
  }
  Div();
  var other=lines.Select(x=>x.ToString()).Where(x=>x.StartsWith("重复文件")).ToList();
  if(other.Count==0)return;
  if(B(showOther?"收起其他提示":"查看重复文件")){showOther=!showOther;otherPage=0;}
  Hint("多个模组可能各自需要相同文件，删除会使引用失效。");
  if(!showOther)return;
  Hint("每类最多展示 150 条。");
  if(other.Count>6)Pager("otherFiles",ref otherPage,other.Count,6);
  foreach(var line in other.Skip(otherPage*6).Take(6))Wrap(line);
 }
 void HealthPaths(JsonArray files,string key,int limit){
  int p=healthSubPages.GetValueOrDefault(key);
  if(files.Count>limit){Pager(key,ref p,files.Count,limit);healthSubPages[key]=p;}
  else p=0;
  foreach(var f in files.Skip(p*limit).Take(limit))Hint(f.ToString());
 }
 void PickRepair(string k){
  var root=path;
  ChooseFile("选择此模组安装时的原始 PMP",f=>{
   if(root!=path||!connected||Busy||confirm!=null||section!="模组体检"){
    message="当前状态已变化，请返回体检页重新选择原包";return;
   }
   repairPage=0;repairMod="";repairInfo=null;repairSrc="";
   Run("repairPreview",new JsonObject{{"file",f}},new[]{k});
  },".pmp");
 }
 void RepairReview(){
  string k=repairMod,pack=repairSrc,tag=Str(repairInfo,"tag"),root=path;
  var files=Arr(repairInfo,"paths");
  var title=list.GetValueOrDefault(k,k);
  Gold("修复预览    ·    "+title);
  Hint("原包    "+pack);
  Wrap(Str(repairInfo,"msg"));
  if(files.Count==0||tag==""){
   Hint("本次没有可确认的修复清单，请重新体检。");
   if(B("返回体检")){repairMod="";repairInfo=null;repairSrc="";}
   return;
  }
  if(Primary("补回 "+files.Count+" 个文件")){
   Ask("用 "+Path.GetFileName(pack)+" 为「"+title+"」补回 "+files.Count+" 个缺失文件并重载模组？已有文件、选项和译文都会保留。",()=>{
    if(root!=path||k!=repairMod||tag!=Str(repairInfo,"tag"))throw new Exception("修复清单已变化，请重新预览");
    Run("repair",new JsonObject{{"file",pack},{"tag",tag}},new[]{k});
   });
  }
  Same();if(B("更换原包"))PickRepair(k);
  Same();if(B("取消修复")){repairMod="";repairInfo=null;repairSrc="";return;}
  Div();Gold("将要补回的文件");
  if(files.Count>8)Pager("repairFiles",ref repairPage,files.Count,8);
  foreach(var f in files.Skip(repairPage*8).Take(8))Wrap(f.ToString());
 }
 void HealthOverlaps(){
  var hits=Arr(diagnosis,"conflicts");
  if(hits.Count==0){Wrap("本次扫描没有发现重叠路径。");return;}
  Gold("编辑合集    ·    "+(currentName==""?"未选择":currentName));
  Hint("扫描包含未选中的选项。停用会影响该模组在此合集中的全部替换，文件会保留。"+(hits.Count>=500?" 此处最多展示 500 条路径。":""));
  if(hits.Count>3)Pager("paths",ref healthPage,hits.Count,3);
  foreach(var result in hits.Skip(healthPage*3).Take(3)){
   var resource=Str(result,"path");var folders=Arr(result,"folders");
   ImGui.PushID("overlap/"+resource);
   try{
    ImGui.Separator();Gold(resource);
    int pos=healthSubPages.GetValueOrDefault(resource);
    if(folders.Count>6){Pager("mods",ref pos,folders.Count,6);healthSubPages[resource]=pos;}
    else pos=0;
    foreach(var folder in folders.Skip(pos*6).Take(6)){
     string k=folder.ToString(),title=list.GetValueOrDefault(k,k);
     ImGui.PushID(k);
     try{
      bool? on=list.ContainsKey(k)?EnabledNow(k):null;
      if(B("Penumbra 查看"))Jump(k);
      Same();
      if(on.HasValue){
       if(B(on.Value?"停用":"启用"))ConfirmOverlap(k,title,on.Value);
       Same();
      }
      Wrap((on==true?"已启用":on==false?"未启用":"状态未知")+"    "+title);
     }finally{ImGui.PopID();}
    }
   }finally{ImGui.PopID();}
  }
 }
 void ConfirmOverlap(string k,string title,bool wasEnabled){
  var id=current;var root=path;var action=wasEnabled?"停用":"启用";
  Ask("要在合集「"+currentName+"」中"+action+"「"+title+"」吗？这会影响该模组的所有替换。使用或继承该合集的角色都可能受到影响。",()=>{
   EnsureCollection(id);
   if(root!=path||!list.TryGetValue(k,out var actual)||actual!=title||State(k).enabled!=wasEnabled)
    throw new Exception("模组或启用状态已变化，请重新核对");
   Toggle(k,!wasEnabled);
   if(State(k).enabled==wasEnabled)throw new Exception("未确认状态已更新，请在 Penumbra 核对");
   Notice("已在「"+currentName+"」中"+action+"「"+title+"」。资源路径仍会列出，便于随时切换。");
  });
  ImGui.SetScrollY(0);
 }
}
