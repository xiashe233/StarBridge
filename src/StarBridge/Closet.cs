using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dalamud.Bindings.ImGui;
namespace StarBridge;
public sealed partial class Plugin {
 static readonly string[] parts={"所有部位","上装","下装","连体","成套","手套","鞋子","头部","耳饰","项链","手镯","戒指","眼睛","纹身","皮肤","尾巴","耳朵","舞蹈","待机","行走","奔跑","其他动作","坐骑","宠物","界面"};
 static readonly string[] genders={"所有性别","女装","男装","男女通用","未识别"};
 static readonly string[] states={"全部状态","已启用","未启用","待译","已备份","近七天","最近试穿"};
 static readonly string[] figures={"所有体型","Bibo","TBSE","YAB","Lithe","LavaBod","Rue","Gen3"};
 static readonly string[] sizes={"全部尺码","XS","S","M","L","XL","XXL"};
 static readonly string[] races={"所有种族","中原","高地","精灵","猫魅","鲁加","拉拉菲尔","敖龙","硌狮","维埃拉"};
 static readonly string[] colors={"金色","青色","蓝色","粉色","紫色"};
 static readonly char[] separators={',','，','、',';','；','\n'};
 string part=parts[0],gender=genders[0],stateFilter=states[0],figure=figures[0],sizeFilter=sizes[0],race=races[0],tagFilter="所有标签";
 string newTag="",renameTag="",tagChoice="",rule="",saveFilter="",preset="选择方案",batchTag="",rightKey="";
 bool expanded;
 string Part(string k)=>cfg.Parts.GetValueOrDefault(k,Str(cards.GetValueOrDefault(k),"parts"));
 string Gender(string k)=>cfg.Genders.GetValueOrDefault(k,Str(cards.GetValueOrDefault(k),"gender","未识别"));
 static string[] ParseTags(string value)=>value.Split(separators,StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
 string[] AllTags()=>cfg.LabelNames.Concat(cfg.Tags.Values.SelectMany(ParseTags)).Distinct().OrderByDescending(t=>cfg.Pinned.Contains(t)).ThenBy(t=>t).ToArray();
 void UpdateTag(string key,string tag,bool add){
  var labels=ParseTags(Tag(key)).ToList();
  if(add&&!labels.Contains(tag))labels.Add(tag);
  if(!add)labels.Remove(tag);
  cfg.Tags[key]=string.Join("，",labels);
 }
 void ResetFilters(){
  part=parts[0];gender=genders[0];stateFilter=states[0];figure=figures[0];sizeFilter=sizes[0];race=races[0];tagFilter="所有标签";
  preset="选择方案";page=0;InvalidateOrder();
 }
 bool MatchesFilters(string k,JsonObject c){
  if(part!=parts[0]&&!Part(k).Split(' ').Contains(part))return false;
  if(gender!=genders[0]&&gender!=Gender(k)&&!(Gender(k)=="男女通用"&&gender is "男装" or "女装"))return false;
  if(figure!=figures[0]&&!Str(c,"body").Contains(figure))return false;
  if(race!=races[0]&&!Str(c,"body").Contains(race))return false;
  if(sizeFilter!=sizes[0]&&!Str(c,"sizes").Split(' ').Contains(sizeFilter))return false;
  if(tagFilter!="所有标签"&&!ParseTags(Tag(k)).Contains(tagFilter))return false;
  return stateFilter switch{
   "已启用"=>EnabledNow(k)==true,"未启用"=>EnabledNow(k)==false,
   "近七天"=>InstalledAt(k)>DateTimeOffset.UtcNow.AddDays(-7).ToUnixTimeSeconds(),
   "待译"=>Remaining(k)>0,"已备份"=>Yes(c,"bk"),"最近试穿"=>cfg.RecentFits.Contains(k),_=>true
  };
 }
 // Name, current value, default value and how to reset it. Used by the counter and the chips.
 IEnumerable<(string value,Action reset)> ActiveFilters(){
  if(filter!="全部")yield return (filter,()=>filter="全部");
  if(part!=parts[0])yield return (part,()=>part=parts[0]);
  if(gender!=genders[0])yield return (gender,()=>gender=genders[0]);
  if(figure!=figures[0])yield return (figure,()=>figure=figures[0]);
  if(sizeFilter!=sizes[0])yield return ("尺码 "+sizeFilter,()=>sizeFilter=sizes[0]);
  if(race!=races[0])yield return (race,()=>race=races[0]);
  if(stateFilter!=states[0])yield return (stateFilter,()=>stateFilter=states[0]);
  if(tagFilter!="所有标签")yield return ("标签 "+tagFilter,()=>tagFilter="所有标签");
 }
 void Filters(){
  if(expanded){
   var width=(W()-33*u)/4;
   void ChooseFilter(string name,ref string value,string[] options){
    if(MenuChoice(name,ref value,options,width)){page=0;InvalidateOrder();}
   }
   ChooseFilter("part",ref part,parts);Same();ChooseFilter("gender",ref gender,genders);
   Same();ChooseFilter("body",ref figure,figures);Same();ChooseFilter("size",ref sizeFilter,sizes);
   ChooseFilter("race",ref race,races);Same();ChooseFilter("state",ref stateFilter,states);
   Same();ChooseFilter("tagFilter",ref tagFilter,new[]{"所有标签"}.Concat(AllTags()).ToArray());
   Same();if(ImGui.Button("管理标签",Pt(width,0)))Navigate("我的标签");
   if(MenuChoice("presets",ref preset,cfg.Presets.Keys.ToArray(),width)){
    var values=JsonSerializer.Deserialize<string[]>(cfg.Presets[preset]);
    if(values.Length==9){
     (filter,part,gender,figure,sizeFilter,race,stateFilter,tagFilter,search)=(values[0],values[1],values[2],values[3],values[4],values[5],values[6],values[7],values[8]);
     page=0;InvalidateOrder();
    }
   }
   Same();ImGui.SetNextItemWidth(width);ImGui.InputTextWithHint("##presetName","给当前筛选起名",ref saveFilter,70);Same();
   if(ImGui.Button("保存方案",Pt(width,0))&&saveFilter.Trim()!=""){
    preset=saveFilter.Trim();
    cfg.Presets[preset]=JsonSerializer.Serialize(new[]{filter,part,gender,figure,sizeFilter,race,stateFilter,tagFilter,search});
    Save();saveFilter="";
   }
   Same();if(ImGui.Button("删除方案",Pt(width,0))){cfg.Presets.Remove(preset);preset="选择方案";Save();}
  }
  var on=ActiveFilters().ToArray();
  if(on.Length==0)return;
  float left=W();int n=0;
  foreach(var (value,reset) in on){
   float need=ImGui.CalcTextSize(value).X+62*u;
   if(n>0&&left>need)Same();else left=W();
   left-=need;
   if(B(value+"   ×##chip"+n++)){reset();page=0;InvalidateOrder();}
  }
  Same();if(B("全部清除")){ResetFilters();filter="全部";search="";}
 }
 void BatchLabels(){
  ImGui.SetNextItemWidth(Math.Min(220*u,W()*.36f));ImGui.InputTextWithHint("##batchTag","给所选模组加标签，逗号分隔",ref batchTag,100);
  void Change(bool add){
   var tags=ParseTags(batchTag);
   if(tags.Length==0||selection.Count==0){message="请先勾选模组并输入标签";return;}
   foreach(var key in selection)foreach(var label in tags)UpdateTag(key,label,add);
   Save();message="已更新 "+selection.Count+" 个模组的标签";
  }
  Same();if(B("添加标签"))Change(true);
  Same();if(B("移除标签"))Change(false);
  Same();if(B("备份"))Navigate("备份管理");
 }
 void CorrectProfile(string k){
  var c=cards.GetValueOrDefault(k)??detail;
  var a=cfg.Parts.GetValueOrDefault(k,"自动部位");
  var b=cfg.Genders.GetValueOrDefault(k,"自动性别");
  Gold("分类与标签");
  Hint("自动识别   "+string.Join("  ",new[]{Str(c,"parts"),Str(c,"gender"),Str(c,"body"),Str(c,"sizes")})+"   ·   模型有共用，下面可手动修正。");
  if(MenuChoice("correctPart",ref a,new[]{"自动部位"}.Concat(parts.Skip(1)).ToArray(),142*u)){
   if(a=="自动部位")cfg.Parts.Remove(k);else cfg.Parts[k]=a;
   Save();
  }
  Same();if(MenuChoice("correctGender",ref b,new[]{"自动性别"}.Concat(genders.Skip(1)).ToArray(),142*u)){
   if(b=="自动性别")cfg.Genders.Remove(k);else cfg.Genders[k]=b;
   Save();
  }
  Hint("标签之间用逗号分开，也可以在衣柜中右键添加。");
  Edit("tags",ref tags,W()-125*u,1024);Same();
  if(B("保存标签")){cfg.Tags[k]=string.Join("，",ParseTags(tags));Save();message="个人标签已保存";}
 }
 void ApplyTagRules(){
  if(cfg.Rules.Count==0)return;
  foreach(var (label,pattern) in cfg.Rules){
   var words=ParseTags(pattern);
   foreach(var (key,card) in cards){
    var text=string.Join(" ",list.GetValueOrDefault(key),Author(key),Str(card,"cat"),Part(key),Str(card,"body"),Gender(key),Remaining(key)>0?"待译":"");
    if(words.Any(word=>text.Contains(word,StringComparison.OrdinalIgnoreCase)))UpdateTag(key,label,true);
   }
  }
  Save();
 }
 void RenameLabel(string old,string value){
  if(value!=""&&AllTags().Contains(value)){message="该标签已存在";return;}
  foreach(var k in cfg.Tags.Keys.ToArray()){
   if(!ParseTags(Tag(k)).Contains(old))continue;
   UpdateTag(k,old,false);if(value!="")UpdateTag(k,value,true);
  }
  cfg.LabelNames.Remove(old);
  if(value!="")cfg.LabelNames.Add(value);
  if(cfg.Rules.Remove(old,out var expression)&&value!="")cfg.Rules[value]=expression;
  if(cfg.Colors.Remove(old,out var color)&&value!="")cfg.Colors[value]=color;
  if(cfg.Pinned.Remove(old)&&value!="")cfg.Pinned.Add(value);
  if(tagFilter==old)tagFilter=value==""?"所有标签":value;
  foreach(var key in cfg.Presets.Keys.ToArray()){
   var v=JsonSerializer.Deserialize<string[]>(cfg.Presets[key]);
   if(v.Length==9&&v[7]==old){v[7]=value==""?"所有标签":value;cfg.Presets[key]=JsonSerializer.Serialize(v);}
  }
  tagChoice="";Save();
 }
 void TagManager(){
  Hint("点标签查看衣柜，点编辑调整规则。手动标签和分类保存在本机。");
  Edit("newTag",ref newTag,200*u,90);Same();
  if(Primary("创建标签")){
   foreach(var t in ParseTags(newTag))if(!AllTags().Contains(t)&&t!="所有标签")cfg.LabelNames.Add(t);
   Save();newTag="";
  }
  Same();if(B("导出")){
   var folder=Directory.CreateDirectory(Path.Combine(data,"导出")).FullName;
   File.WriteAllText(Path.Combine(folder,"标签-"+Guid.NewGuid().ToString("N")[..8]+".json"),JsonSerializer.Serialize(cfg.Tags));
   OpenDir(folder);
  }
  Same();if(B("导入"))ChooseFile("合并星匣标签",f=>{
   try{
    if(new FileInfo(f).Length>4000000)throw new Exception("标签文件过大");
    var map=JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(f));
    foreach(var (k,v) in map)if(list.ContainsKey(k)&&v!=null)foreach(var tag in ParseTags(v))UpdateTag(k,tag,true);
    Save();message="已合并匹配的模组标签";
   }catch{message="无法读取标签文件，请选星匣导出的 JSON";}
  },".json");
  if(tagChoice!=""){
   Div();Gold("编辑   "+tagChoice);
   Edit("renameTag",ref renameTag,182*u,90);Same();
   if(B("重命名")&&ParseTags(renameTag).Length==1){RenameLabel(tagChoice,ParseTags(renameTag)[0]);return;}
   Same();if(B("删除标签")){var t=tagChoice;Ask("从所有模组移除「"+t+"」并删除规则？",()=>RenameLabel(t,""));}
   var shade=colors[cfg.Colors.GetValueOrDefault(tagChoice)];
   if(MenuChoice("shade",ref shade,colors,128*u)){cfg.Colors[tagChoice]=Array.IndexOf(colors,shade);Save();}
   Same();if(B(cfg.Pinned.Contains(tagChoice)?"取消置顶":"置顶")){
    if(!cfg.Pinned.Remove(tagChoice))cfg.Pinned.Add(tagChoice);Save();
   }
   Hint("在名称、作者、分类、体型中匹配任一关键词后自动添加，逗号分隔。清空规则可停止自动添加。");
   Edit("rule",ref rule,W()-162*u,240);Same();
   if(B("应用规则")){
    if(rule.Trim()=="")cfg.Rules.Remove(tagChoice);else cfg.Rules[tagChoice]=rule;
    ApplyTagRules();Save();
   }
  }
  Div();
  var labels=AllTags();
  if(labels.Length>10)Pager("labels",ref page,labels.Length,10);
  foreach(var label in labels.Skip(page*10).Take(10)){
   ImGui.PushID(label);
   try{
    int count=cfg.Tags.Count(kv=>list.ContainsKey(kv.Key)&&ParseTags(kv.Value).Contains(label));
    if(B("编辑")){tagChoice=renameTag=label;rule=cfg.Rules.GetValueOrDefault(label,"");}
    Same();var color=new[]{gold,teal,Col(0x659bee),Col(0xd17198),Col(0x9975d1)}[cfg.Colors.GetValueOrDefault(label)];
    Icon(cfg.Pinned.Contains(label)?"Star":"BookMarked",P()+Pt(0,6*u),22*u,color);
    ImGui.Dummy(Pt(23*u,25*u));Same();
    if(B(label+"  ·  "+count)){Navigate("我的衣柜");tagFilter=label;InvalidateOrder();}
   }finally{ImGui.PopID();}
  }
 }
 void QuickTags(){
  if(!ImGui.BeginPopup("cardTools"))return;
  try{
   if(!list.ContainsKey(rightKey))return;
   if(B("查看详情与试穿")){Inspect(rightKey);ImGui.CloseCurrentPopup();}
   if(B("在 Penumbra 中查看"))Jump(rightKey);
   if(B(cfg.Favorites.Contains(rightKey)?"取消收藏":"收藏"))FlipFav(rightKey);
   Div();Gold("我的标签");
   foreach(var label in AllTags()){
    bool marked=ParseTags(Tag(rightKey)).Contains(label);
    if(ImGui.Checkbox(label,ref marked)){UpdateTag(rightKey,label,marked);Save();}
   }
   if(B("管理标签")){Navigate("我的标签");ImGui.CloseCurrentPopup();}
  }finally{ImGui.EndPopup();}
 }
}
