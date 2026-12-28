using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Linq;
using System.Text.Json.Nodes;
using System.Diagnostics;
using Dalamud.Bindings.ImGui;
namespace StarBridge;
public sealed partial class Plugin {
 void Selected(){
  if(B("去衣柜勾选")){Navigate("我的衣柜");batch=true;}
  Same();if(Mini("清空勾选"))selection.Clear();
  Wrap(selection.Count==0?"尚未选择模组":string.Join("  /  ",selection.Take(8).Select(x=>list.GetValueOrDefault(x,x)))+(selection.Count>8?" 等":""));Div();
 }
 void Inspect(string id,bool swap=false){roomQueue="";chooseTarget=swap;Run("detail",null,new[]{id});}
 string Author(string id)=>Str(cards.GetValueOrDefault(id),"a","");
 void FlipFav(string k){
  if(!cfg.Favorites.Remove(k))cfg.Favorites.Add(k);Save();
 }
 void ToggleOne(string k,bool enabled){
  var col=current;EnsureCollection(col);Toggle(k,enabled);if(enabled){MarkUsed(k);WatchClash(k);}Notice((enabled?"已启用  ":"已停用  ")+list[k]+"  ·  "+currentName);
 }
 void SplitOptions(){
  var groups=Arr(detail,"groups");if(groups.Count==0)return;
  Gold("拆出单组和默认资源");for(int i=0;i<groups.Count;i++){
   if(Mini("导出##g"+i))Run("pack",new JsonObject{{"group",i}},new[]{focus});
   Same();Wrap(groups[i].ToString());
  }
 }
 List<JsonNode> targetRows=new();
 void Workshop(){
  Selected();Wrap("勾选一个模组，读取可换的同部位装备、舞蹈或同族发型。不会解锁新动作。");
  if(selection.Count!=1)return;
  string k=selection.First();
  if(focus!=k||detail["sources"]==null){
   if(Primary("识别模组目标")){Inspect(k,true);return;}
   return;
  }
  var sources=detail["sources"].AsObject();
  if(sources.Count==0){Wrap("没有适配的目标。");return;}
  bool Matches(string s)=>section=="更换发型"?s.StartsWith("h")&&!s.Contains(':'):section=="更换舞蹈"?s.StartsWith("dance:"):!s.StartsWith("dance:")&&s.Contains(':');
  if(!sources.Any(k=>Matches(k.Key))){Wrap("此模组没有该类目标。请选择相应的工坊栏目。");return;}
  foreach(var kv in sources.Where(k=>Matches(k.Key))){
   if(Mini("选择来源##"+kv.Key)){source=kv.Key;freeTargets=Array.Empty<string>();targets=new();targetQuery="";targetPage=0;Run("targets",new JsonObject{{"src",source}},new[]{k});}
   Same();Wrap(kv.Value.ToString());
  }
  if(source==""||!Matches(source))return;
  FreePanel(k);
  Gold("目标搜索  ·  "+Str(sources,source));if(Edit("target",ref targetQuery,0,100))targetPage=0;
  var results=Folded(targetRows,x=>Str(x,"look"),_=>false,targetQuery==""?null:x=>Str(x,"name").Contains(targetQuery,StringComparison.OrdinalIgnoreCase),openLooks);
  if(results.Count==0){Hint("没有匹配的目标，可试试装备编号或名称中的一个词。");return;}
  Pager("move",ref targetPage,results.Count,9);int idx=0;
  foreach(var row in results.Skip(targetPage*9).Take(9)){
   string t=Str(row.Row,"name");
   int act=FoldLine("t"+idx++,row,"",t,"生成副本","把这个模组另做一份，换到 "+t,false,"");
   if(act==2)return;
   if(act==1)Ask("将副本换到 "+t+"，保留原包。完成后请关闭原版再启用副本。",()=>Run("move",new JsonObject{{"src",source},{"target",t}},new[]{k}));
  }
 }
 void Packing(){
  Selected();
  Wrap("把一件模组导出成完整 PMP。只想要其中一组选项时点「拆分选项」。");
  if(Primary("导出完整 PMP")){if(selection.Count!=1)throw new Exception("请只勾选一个模组");Run("pack");}
  Same();if(B("打开导出目录")){var d=Path.Combine(data,"导出");Directory.CreateDirectory(d);OpenDir(d);}
  if(selection.Count==1&&B("拆分选项"))Inspect(selection.First());
 }
 void Looks(){
  DressPage();Div();
  if(B((showOldLooks?"收起":"展开")+"旧版搭配   ·   只切换模组和选项  ("+(cfg.Looks.Count+outfits.Count)+")"))showOldLooks=!showOldLooks;
  if(!showOldLooks)return;
  Selected();Gold("新搭配   ·   仅保存编辑合集的模组选项");Edit("look",ref lookName,W()-90*u,80);Same();
  if(B("保存")){
   var name=lookName.Trim();var keys=selection.ToArray();var id=current;
   if(name==""||keys.Length==0||keys.Length>250)throw new Exception("请填写名称并选择 1 到 250 个模组");
   Ask("保存搭配 "+name+"？同名搭配会被替换。",()=>{
    EnsureCollection(id);cfg.Looks[name]=keys.Select(x=>new Item(x,State(x).settings)).ToList();Save();message="搭配已保存";lookName="";
   });
  }
  Div();Wrap("下方为旧式搭配，只切换当前编辑合集中的模组和选项。");
  int i=0;
  void Look(string name,List<Item> items,bool desktop){
   ImGui.PushID(i++);
   try{
    if(Mini("切换")){
     Guid id=current;
     Ask("将 "+name+" 应用到 "+currentName+"？",()=>{EnsureCollection(id);Notice(Apply(items,true));});
    }
    if(!desktop){Same();if(Mini("移除"))Ask("删除搭配记录 "+name+"？",()=>{cfg.Looks.Remove(name);Save();});}
    Same();Wrap((desktop?"桌面   ":"游戏   ")+name+"   ·   "+items.Count+" 件");
   }finally{ImGui.PopID();}
  }
  foreach(var kv in cfg.Looks)Look(kv.Key,kv.Value,false);
  foreach(var item in outfits)Look(item.Name,item.Items,true);
 }
 void Api(){
  Gold(useApi?"接口已启用    ·    "+model:"尚未启用接口    ·    使用 API 无需下载离线模型");
  ApiPrivacy();
  if(B("DeepSeek")){RevokeDownloadApi();endpoint="https://api.deepseek.com/chat/completions";model="deepseek-flash";token="";useApi=false;}
  Same();if(B("Ollama 本机")){RevokeDownloadApi();endpoint="http://127.0.0.1:11434/v1/chat/completions";model="";token="";useApi=false;}
  Gold("Chat Completions 完整地址");
  if(Edit("ep",ref endpoint)){RevokeDownloadApi();token="";useApi=false;}
  Wrap("模型名");if(Edit("model",ref model,0,200)){useApi=false;RevokeDownloadApi();}
  Wrap("API Key   ·   本机可留空");if(Edit("api",ref token,0,512,true)){RevokeDownloadApi();useApi=false;}
  if(B("测试模型列表"))Ask("连接 "+endpoint+" 查询模型？",()=>Run("test",api:true));
  Same();if(B("查询 DeepSeek 余额"))Ask("使用本次密钥查询官方余额？",()=>Run("balance",api:true));
  if(Primary(useApi?"停用接口并清空密钥":"使用此接口")){
   RevokeDownloadApi();
   if(useApi){useApi=false;token="";}
   else if(!Uri.TryCreate(endpoint.Trim(),UriKind.Absolute,out var url)||!url.AbsolutePath.EndsWith("/chat/completions")||url.UserInfo!=""||url.Query!=""||url.Fragment!=""||url.Scheme!="https"&&!(url.IsLoopback&&url.Scheme=="http"))message="请填写兼容的完整接口地址，远程服务仅支持 HTTPS";
   else if(string.IsNullOrWhiteSpace(model))message="请输入模型名";
   else if(!url.IsLoopback&&string.IsNullOrWhiteSpace(token))message="请输入 API Key";
   else{if(!cfg.Chosen32)SetMode(2);useApi=true;message="已选择 "+model+"。自动下载需另行授权。";}
  }
  Div();if(B("下载翻译设置"))Navigate("目录与监听");
  Same();if(B("切换翻译方式"))Navigate("翻译方式");
  Same();if(B("免责声明"))Navigate("免责声明");
  if(cfg.Translate==2)Hint("自动 API 翻译需要到「目录与监听」单独授权。未授权时会先等待你确认。");
 }
 void Words(){
  Gold(wordText);if(B("刷新词库"))Run("word");Same();if(B("导出 JSON"))Run("word",new JsonObject{{"mode","export"}});Same();if(B("导入 JSON"))ChooseFile("导入个人术语",s=>dictFile=s,".json");
  if(dictFile.Length>0){Wrap(dictFile);if(B("确认合并术语"))Ask("同名术语会覆盖，确认合并？",()=>{Run("word",new JsonObject{{"mode","import"},{"file",dictFile}});dictFile="";});}
  Wrap("原文和译文");Edit("en",ref srcWord,W()*.45f,4096);Same();Edit("zh",ref dstWord,0,4096);
  if(Primary("保存术语"))Run("word",new JsonObject{{"mode","save"},{"src",srcWord},{"dst",dstWord}});
  Same();if(B("删除个人术语"))Ask("删除此个人术语？已缓存的 API 译文会保留。",()=>Run("word",new JsonObject{{"mode","del"},{"src",srcWord}}));
  Div();Wrap("搜索词条");if(Edit("qword",ref termQ,0,200))wordPage=0;
  var found=words.Where(x=>(section=="翻译记忆"?x[2].ToString()=="记忆":x[2].ToString()=="术语")&&(termQ==""||x[0].ToString().Contains(termQ,StringComparison.OrdinalIgnoreCase)||x[1].ToString().Contains(termQ,StringComparison.OrdinalIgnoreCase))).ToList();
  Pager("dict",ref wordPage,found.Count,10);int i=0;
  foreach(var row in found.Skip(10*wordPage).Take(10)){
   if(Mini("编辑##"+i++)){srcWord=row[0].ToString();dstWord=row[1].ToString();}
   Same();Wrap(row[2]+"   "+row[0]+"  →  "+row[1]);
  }
 }
}

