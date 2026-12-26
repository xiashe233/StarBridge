using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Dalamud.Bindings.ImGui;

namespace StarBridge;
public sealed partial class Plugin {
 string componentNote="",repairSummary="",upgradeFile="";
 int legacyPage,logPage,backupPage;
 JsonArray backupRows=new();
 void LogRepair(string text){
  cfg.Repairs.Insert(0,DateTime.Now.ToString("MM/dd HH:mm")+"   "+text);
  if(cfg.Repairs.Count>200)cfg.Repairs.RemoveAt(200);
 }
 void RepairLog(){
  DataButton("升级副本","查看升级副本");
  if(cfg.Repairs.Count==0)Hint("补回文件或升级模组后，处理结果会显示在这里。");
  if(cfg.Repairs.Count>12)Pager("repairs",ref logPage,cfg.Repairs.Count,12);
  foreach(var line in cfg.Repairs.Skip(logPage*12).Take(12))Wrap(line);
  DataButton("修复记录","查看修复前配置");
 }
 void DataButton(string name,string title){
  if(!B(title))return;
  var dest=Path.Combine(data,name);Directory.CreateDirectory(dest);OpenDir(dest);
 }
 void BackupPanel(){
  Gold("独立备份");
  Hint("勾选模组后，每个模组单独保存一份 PMP，包含配置和引用资源。恢复时可从下载中心导入。");
  Selected();
  if(Primary("备份已选模组"))Run("backup");
  Same();DataButton("模组备份","打开备份目录");
  Div();Gold("自动查找原包");
  if(Switch("体检时查找匹配的 PMP",ref cfg.AutoFind))Save();
  if(Switch("安装时另存一份 PMP，包括压缩包里选中的版本",ref cfg.KeepPack))Save();
  Hint("保留原包会额外占用磁盘空间。查找范围包括下载目录、星匣已安装、星匣的本地备份和下面的文件夹。");
  Edit("searchDir",ref cfg.SearchDir,W()-180*u);
  Same();if(B("浏览"))Choose("额外的原包目录",v=>{cfg.SearchDir=v;Save();});
  Same();if(B("保存"))Save();
  DataButton("原包归档","打开原包归档");
  Same();DataButton("升级副本","打开升级副本");
  Div();
  if(B("刷新备份清单"))Run("backupList");
  if(backupRows.Count==0)return;
  foreach(var group in backupRows.GroupBy(r=>Str(r,"group"))){
   double mb=group.Sum(r=>r["size"].GetValue<long>())/1048576.0;
   Hint($"{group.Key}    {group.Count()} 份    {mb:F1} MB");
  }
  if(backupRows.Count>8)Pager("backupList",ref backupPage,backupRows.Count,8);
  foreach(var row in backupRows.Skip(backupPage*8).Take(8)){
   string src=Str(row,"file");
   var time=DateTimeOffset.FromUnixTimeSeconds(row["time"].GetValue<long>()).LocalDateTime;
   if(B("导入##"+src)){SchedulePackage(src,true);Navigate("下载中心");}
   Same();Wrap($"{time:yyyy-MM-dd HH:mm}   {Str(row,"group")}   {Path.GetFileName(src)}");
  }
 }
 void ConverterPanel(){
  bool ready=File.Exists(Path.Combine(data,"组件","TexTools-3.1.0.0.zip"));
  Gold(ready?"已缓存转换组件  ·  使用前自动校验":"转换组件  ·  按需准备");
  Hint("从 GitHub 获取 TexTools 3.1.0.0 官方便携包，约 35 MB。星匣只提取转换所需文件。已有本机 TexTools 也可直接使用。");
  if(B(ready?"重新下载组件":"下载转换组件"))Run("component");
  Same();if(B("导入官方 ZIP"))ChooseFile("选择 FFXIV_TexTools_v3.1.0.0.zip",f=>Run("component",new JsonObject{{"file",f}}),".zip");
  Same();if(B("目录设置"))Navigate("目录与监听");
  if(ready){
   if(B("移除缓存组件"))Ask("删除已下载的转换组件？以后可以重新下载。",()=>{
    File.Delete(Path.Combine(data,"组件","TexTools-3.1.0.0.zip"));componentNote="已移除缓存";
   });
  }
  if(componentNote!="")Hint(componentNote);
  if(string.IsNullOrWhiteSpace(cfg.Game))Gold("使用前请设置游戏 game 目录。");
  Hint("工坊接受原始 v1–3 PMP 或 TTMP2。已安装的简单模组可从体检页尝试升级。");
  Div();
 }
 void RequestRepair(JsonNode[] rows){
  var plans=new JsonArray();
  foreach(var row in rows.Take(250))
   plans.Add(new JsonObject{{"folder",Str(row,"folder")},{"file",Str(row,"file")},{"tag",Str(row,"tag")}});
  var root=path;
  Ask($"核对原包并补回 {plans.Count} 个模组缺失的文件？会先备份配置，只创建缺少的文件，完成后自动复查。",()=>{
   if(root!=path)throw new Exception("目录已变化，请重新体检");
   Run("batchRepair",new JsonObject{{"plans",plans}},Array.Empty<string>());
  });
  ImGui.SetScrollY(0);
 }
 void ClinicActions(){
  var plans=Arr(diagnosis,"missing").Where(row=>Str(row,"tag")!="").ToArray();
  if(repairSummary!=""){Gold(repairSummary);if(B("查看修复记录"))Navigate("修复记录");}
  if(plans.Length>0&&Primary($"一键补回缺失文件  ·  {Math.Min(250,plans.Length)} 个模组"))RequestRepair(plans);
  var broken=Arr(diagnosis,"broken");
  if(broken.Count>0){
   Gold("无法读取配置  ·  "+broken.Count);
   Hint("请在 Penumbra 核对版本或重新导入完整包。以下项目未参加文件扫描。");
   HealthPaths(broken,"broken",3);
  }
  var legacy=Arr(diagnosis,"legacy");
  if(legacy.Count>0){
   Div();Gold($"疑似旧模型或旧材质  ·  {legacy.Count} 个模组");
   Hint("依据模型版本和材质色表初筛。先补齐缺失文件，再尝试升级。特殊分组请用原包。");
   if(B("准备转换组件"))Navigate("升级旧包");
   if(legacy.Count>1){
    Same();
    if(B("批量升级副本")){
     var selected=legacy.Take(250).Select(row=>Str(row,"folder")).ToArray();
     var initial=path;
     Ask($"逐个备份并升级 {selected.Length} 个可信模组，失败项将跳过。可能需要较长时间和额外磁盘空间，是否继续？",()=>{
      if(initial!=path)throw new Exception("请重新体检");
      Run("upgradeMany",null,selected);
     });ImGui.SetScrollY(0);
    }
   }
   if(legacy.Count>3)Pager("legacy",ref legacyPage,legacy.Count,3);
   foreach(var row in legacy.Skip(legacyPage*3).Take(3)){
    var k=Str(row,"folder");var root=path;
    if(B("升级副本##"+k)){
     Ask("备份「"+Str(row,"name")+"」并尝试生成独立的 DT 副本？请只处理来源可信的模组。",()=>{
      if(root!=path)throw new Exception("目录已变化，请重新检测");
      Run("upgradeInstalled",null,new[]{k});
     });
     ImGui.SetScrollY(0);
    }
    Same();Wrap(Str(row,"name"));
    HealthPaths(Arr(row,"paths"),"legacy/"+k,2);
   }
  }
  if(upgradeFile!=""&&File.Exists(upgradeFile)){
   Gold("已生成  "+Path.GetFileName(upgradeFile));
   if(B("导入升级副本")){DropPackage(upgradeFile);Navigate("下载中心");}
   Same();DataButton("升级副本","打开升级目录");
  }
 }
}
