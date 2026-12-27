using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
namespace StarBridge;
public sealed partial class Plugin {
 string parsedQuery;
 string[] queryParts=Array.Empty<string>();
 bool Smart13(string k,string text,JsonObject c){
  if(c==null)return false;
  if(text!=parsedQuery){
   parsedQuery=text;
   string q=text.Replace("龙娘","敖龙女").Replace("傲龙","敖龙").Replace("猫娘","猫魅女").Replace("兔娘","维埃拉女").Replace("猫男","猫魅男").Replace("上衣","上装").Replace("裤子","下装");
   q=Regex.Replace(q,"适合|可以穿|能穿|想找|帮我找|穿的|的|一件|一套|适用|[,，、+]+"," ");
   q=Regex.Replace(q,"(敖龙女|敖龙男|猫魅女|猫魅男|维埃拉女|维埃拉男|黑色|白色|红色|粉色|蓝色|绿色|紫色|金色|短裙|裙子|长裙|泳装|连衣裙|上装|下装|日常|哥特|制服|女装|男装|可爱|鞋子|手套|饰品|发型|礼服)"," $1 ");
   queryParts=q.Split(' ',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
  }
  string hay=string.Join(" ",k,list.GetValueOrDefault(k),Author(k),Part(k),Gender(k),Tag(k),Str(c,"cat"),Str(c,"body"),Str(c,"sizes"),Str(c,"smart"),Str(c,"blurb"));
  return queryParts.Length>0&&queryParts.All(p=>hay.Contains(p,StringComparison.OrdinalIgnoreCase));
 }
 void Suggestions13(){
  Gold("智能标签");Hint("从名称和描述提取风格。封面取色在本机完成，背景和肤色可能影响判断。");
  if(Check("同时识别封面主色",ref cfg.ReadPics))Save();Same();if(B("生成建议"))Run("tags13",new JsonObject{{"image",cfg.ReadPics}},Array.Empty<string>());
  if(suggest13!=null){
   FindBox("tagSuggest",ref tagQ,"按名称或建议标签搜索",W());
   var matches=suggest13.Where(x=>list.ContainsKey(x.Key)&&(tagQ==""||list[x.Key].Contains(tagQ,StringComparison.OrdinalIgnoreCase)||x.Value.AsArray().Any(t=>t.ToString().Contains(tagQ)))).ToList();
   void Accept(string k){foreach(var t in suggest13[k].AsArray())UpdateTag(k,t.ToString(),true);suggest13.Remove(k);}
   if(B("添加筛选结果"))Ask("将这 "+matches.Count+" 组建议追加到个人标签？",()=>{foreach(var kv in matches)Accept(kv.Key);Save();});
   Same();if(B("收起建议")){suggest13=null;return;}
   Pager("suggest",ref tagPage,matches.Count,4);
   foreach(var kv in matches.Skip(tagPage*4).Take(4)){
    if(Mini("添加##"+kv.Key)){Accept(kv.Key);Save();}
    Same();Wrap(Brief(list[kv.Key],23)+"   ·   "+string.Join(" / ",kv.Value.AsArray().Select(x=>x.ToString())));
   }
  }
  Div();
 }
 void SelectMissing13(){
  if(cards.Count==0){message="请等衣柜读取完成后再试";return;}
  var visible=DisplayOrder(true).Where(k=>Remaining(k)>0).ToArray();
  selection.Clear();selection.UnionWith(visible.Take(250));editPage=0;
  message="已勾选 "+selection.Count+" 件含待译文字的模组，按上方翻译范围预览。"+(visible.Length>250?"本次最多 250 件。":"");
 }
 void Price13(){
  Gold("填写服务商单价   ·   每百万 Token 人民币");
  Wrap("输入单价");if(Edit("price13i",ref cfg.PriceIn,145*u,16))Save();
  Same();Wrap("输出单价");Same();if(Edit("price13o",ref cfg.PriceOut,145*u,16))Save();
  PriceSummary();Hint("估算不发起 API 请求。词库命中、缓存、分词方式和服务商计价会影响实际账单。");
 }
 bool prebill;
 (string,string,bool,bool,bool) billingContext;
 string Estimate13(){
  bool Read(string s,out decimal val)=>decimal.TryParse(s,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out val)&&val>=0;
  if(Read(cfg.PriceIn,out var a)&&Read(cfg.PriceOut,out var b))
   return "预计费用约 ¥ "+((a*Num(bill13,"inTok")+b*Num(bill13,"outTok"))/1000000m).ToString("0.######");
  return "可在「用量与预估」填写输入、输出单价，使用小数点。";
 }
 void PromptCost13(Job j){
  if(!prebill)return;
  prebill=false;var context=billingContext;
  if(section!="批量汉化"||confirm!=null||!useApi||context!=(endpoint,model,cfg.Title,cfg.Description,cfg.Options))return;
  Ask(Str(bill13,"msg")+" "+Estimate13()+" 将 "+j.Ids.Length+" 件模组的待译文字发送到 "+endpoint+"，服务商可能收费。继续？",()=>{
   if(!useApi||context!=(endpoint,model,cfg.Title,cfg.Description,cfg.Options)||path!=j.Root)throw new Exception("翻译设置或目录已改变，请重新估算");
   Run("preview",null,j.Ids,api:true);
  });
 }
 void PriceSummary(){
  if(bill13==null)return;
  Hint("上次估算    "+Str(bill13,"msg"));
  Gold(Estimate13());
 }
 void Hover13(string value){
  if(!ImGui.IsItemHovered())return;
  var original=Arr(detail,"zh").FirstOrDefault(x=>Str(x,"src")==value);
  if(original!=null)ImGui.SetTooltip("原文 · "+Brief(Str(original,"original"),550));
 }
 bool showZh;
 bool CheckNeeds(string k){
  if(!B("检查前置"))return false;
  {
   var c=ActorCollection();depContext=c.name;
   Navigate("前置检测");filterDeps=k;
   Run("deps13",new JsonObject{{"enabled",J(All13(c.id).Where(x=>x.Value.on).Select(x=>x.Key))}},Array.Empty<string>());
  }
  return true;
 }
 void Detail13(string k){
  var data=Arr(detail,"zh");if(data.Count==0)return;
  Div();if(B(showZh?"收起原文":"原文与纠错")){showZh=!showZh;zhPage=0;}
  if(!showZh)return;
  Hint("悬停译文查看原文。纠错后需要点「写入模组」，修改将记入个人词库。");
  if(B("编辑这些译文")){
   if(rows.Count>0)throw new Exception("先处理上一次汉化预览");
   rows=data.DeepClone().AsArray();editIds.Clear();editIds.Add(k);selection.Clear();selection.Add(k);Navigate("批量汉化");
  }
  Pager("zh13",ref zhPage,data.Count,6);
  foreach(var line in data.Skip(zhPage*6).Take(6)){
   Wrap(Str(line,"kind")+"   ·   "+Brief(Str(line,"src"),80));if(ImGui.IsItemHovered())ImGui.SetTooltip("原文 · "+Brief(Str(line,"original"),600));
  }
 }
}
