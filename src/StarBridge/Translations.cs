using System;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
namespace StarBridge;
public sealed partial class Plugin {
 bool trArrive,trOnly;
 bool? trApi;
 string trDone="";
 bool trDoneOk,keepDone;
 // A bar that never scrolls away. It always says what has happened so far and holds the one next step.
 bool StepBar(float height,string lead,string sub,string action,bool ready,bool strong){
  var p=P();float w=W();var size=Pt(w,height);
  Rect(p,size,strong?active:panel,10*u);Border(p,size,strong?teal:edge,10*u,strong?2*u:1);
  float go=Math.Max(150*u,Measure(action)+50*u);
  float mid=height/2;
  Star(p+Pt(26*u,mid),(strong?10:8)*u,strong?teal:muted);
  Label(p+Pt(50*u,sub==""?mid-F/2:mid-F*1.16f),lead,ink,F*(strong?1.14f:1),false,w-go-90*u,true);
  if(sub!="")Label(p+Pt(50*u,mid+F*.22f),sub,muted,F*.9f,false,w-go-90*u);
  At(p+Pt(w-go-12*u,mid-21*u));
  ImGui.BeginDisabled(!ready);
  try{return WideButton("stepgo",action,"",go,ready,42)&&ready;}finally{ImGui.EndDisabled();At(p+Pt(0,height));}
 }
 void Steps(int now){
  var p=P();string[] names={"选模组","校对译文","写入模组"};float x=0;
  for(int i=0;i<3;i++){
   bool done=i<now,on=i==now;var c=p+Pt(x+11*u,F*.6f);
   if(done)Icon("CircleCheck",c-new Vector2(10*u),20*u,good);
   else{DL.AddCircle(c,9.5f*u,C(on?teal:edge),24,1.5f*u);Label(c,(i+1).ToString(),on?teal:muted,F*.9f,true);}
   Label(p+Pt(x+28*u,F*.1f),names[i],on?ink:muted,F);
   x+=28*u+Measure(names[i])+14*u;
   if(i<2){Line(p+Pt(x,F*.62f),p+Pt(x+34*u,F*.62f),done?good:edge,1.4f);x+=48*u;}
  }
  ImGui.Dummy(Pt(1,F*1.3f));Gap(4*u);
 }
 void Translations(){
  if(trArrive){if(!keepDone)trDone="";keepDone=false;trOnly=rows.Count==0&&selection.Count>0;trArrive=false;}
  if(rows.Count>0){CheckTranslations();return;}
  Steps(0);
  float w=W(),bar=66*u;
  if(trDone!=""){
   var p=P();var size=Pt(w,52*u);var tint=trDoneOk?good:danger;
   Rect(p,size,panel,9*u);Border(p,size,tint,9*u,1.5f*u);
   Icon(trDoneOk?"CircleCheck":"TriangleAlert",p+Pt(15*u,16*u),20*u,tint);
   Label(p+Pt(46*u,(size.Y-F)/2),trDone,ink,F,false,w-320*u,true);
   At(p+Pt(w-246*u,8*u));if(WideButton("undoZh","还原成原文","",126*u,false,36)){trDone="";Navigate("备份还原");return;}
   At(p+Pt(w-112*u,8*u));if(WideButton("moreZh","继续翻译","",104*u,false,36)){trDone="";selection.Clear();trOnly=false;}
   At(p+Pt(0,size.Y+9*u));
  }
  bool api=trApi??(cfg.Translate==2||cfg.Translate!=0&&useApi);
  if(FindBox("trfind",ref trSearch,"搜索模组或作者",w-(selection.Count>0?330:172)*u))editPage=0;
  if(selection.Count>0){Same();if(Tab("只看已选 "+selection.Count,trOnly,148*u))trOnly=!trOnly;}else trOnly=false;
  Same();if(ImGui.Button("勾选全部待译",Pt(W(),0))){SelectMissing13();trOnly=false;}
  var items=DisplayOrder(true);if(trOnly)items=items.Where(selection.Contains).ToList();
  float options=ImGui.GetFrameHeight()+12*u;
  float room=Math.Max(150*u,ImGui.GetContentRegionAvail().Y-bar-options-42*u);
  ImGui.BeginChild("trRows",Pt(w,room),false,ImGuiWindowFlags.NoBackground);
  try{
   if(items.Count==0)Hint(trSearch!=""?"没有找到，换个词试试。":"还没有模组，先到下载中心安装。");
   float line=W()-(items.Count*56*u>room?10*u:0),h=54*u,step=h+4*u;var a=P();
   int from=(int)(ImGui.GetScrollY()/step),to=Math.Min(items.Count,(int)((ImGui.GetScrollY()+room)/step)+1);
   for(int i=from;i<to;i++){
    var k=items[i];var c=cards.GetValueOrDefault(k);var p=a+Pt(0,i*step);var sz=Pt(line,h);
    bool on=selection.Contains(k);int left=Remaining(k);
    if(Hit("translate/"+k,p,sz,out var hover))Mark(k);
    Rect(p,sz,on?active:hover?panel:Faint(panel),7*u);if(hover)Border(p,sz,rim,7*u);
    DrawCheck(p+Pt(14*u,h/2-11*u),on);
    ImageBox(Str(c,"pic"),p+Pt(50*u,6*u),Pt(66*u,h-12*u),5*u);
    Label(p+Pt(131*u,(h-F)/2),list[k],ink,F,false,line-275*u,true);
    string state=c==null?"读取中":left>0?left+" 项待译":"已经是中文";
    Label(p+Pt(line-16*u-Measure(state),(h-F)/2),state,left>0?teal:muted,F);
   }
   At(a+Pt(0,items.Count*step));ImGui.Dummy(Vector2.One);
  }finally{ImGui.EndChild();}
  ImGui.AlignTextToFramePadding();Hint("翻译哪些内容");Same();
  if(Check("标题",ref cfg.Title))Save();Same();
  if(Check("说明",ref cfg.Description))Save();Same();
  if(Check("分组与选项",ref cfg.Options))Save();Same();
  Check("重译已汉化的",ref trAgain);if(ImGui.IsItemHovered())ImGui.SetTooltip("用备份里的英文原文重新翻一遍，写入前可以和现在的中文对比。\n只对星匣汉化过、之后没再改动的模组有效。");
  string method=api?"用 API · "+model:"用"+LocalName,other=api?"改用本地机翻":"改用 API";
  Same();float tail=Measure(method)+Measure(other)+52*u;
  if(W()>tail){At(P()+Pt(W()-tail,0));ImGui.AlignTextToFramePadding();Hint(method);Same();if(B(other))SwitchMethod(!api);}
  Gap(1);
  int count=selection.Count,total=selection.Sum(Remaining);
  if(StepBar(bar,count==0?"先勾选要翻译的模组":total==0&&!trAgain?"选中的 "+count+" 件没有待译的英文":trAgain?"已选 "+count+" 件，已汉化的也会重译":"已选 "+count+" 件，共 "+total+" 项待译",count==0?"可以一次选多件，最多 250 件":"先生成译文给你检查，这一步不会改动模组",
    count==0?"翻译所选":"翻译这 "+count+" 件",count>0&&(total>0||trAgain),false)&&count>0)Preview(api);
 }
 static Vector4 Faint(Vector4 c)=>new(c.X,c.Y,c.Z,c.W*.55f);
 void SwitchMethod(bool api){
  if(api&&!useApi){Navigate("翻译接口");message="填好接口和密钥，点「使用此接口」，再回来翻译";return;}
  if(!api&&!LocalOK){Navigate("翻译方式");message="本地机翻需要先下载离线模型";return;}
  trApi=api; // Only for this page, so the API key and the download setting stay as they are.
 }
 void Preview(bool api){
  if(!(cfg.Title||cfg.Description||cfg.Options)){message="至少勾选一种要翻译的内容";return;}
  if(!api&&!LocalOK){Navigate("翻译方式");message="本地机翻需要先下载离线模型，也可以改用 API";return;}
  if(api&&!useApi){Navigate("翻译接口");message="填好接口和密钥，点「使用此接口」，再回来翻译";return;}
  if(api){Run("cost");prebill=true;billingContext=(endpoint,model,cfg.Title,cfg.Description,cfg.Options);}
  else Run("preview");
 }
 void CheckTranslations(){
  Steps(1);
  float w=W(),bar=74*u;int n=rows.Count(r=>Yes(r,"selected")),mods=rows.Where(r=>Yes(r,"selected")).Select(r=>Str(r,"mod")).Distinct().Count();
  ImGui.AlignTextToFramePadding();Hint("右边的中文可以直接改。不想翻译的就取消勾选，会保留原文。");
  bool all=n==rows.Count;float side=Measure(all?"全部取消":"全部勾选")+Measure("放弃译文")+63*u;
  Same();if(W()>side)At(P()+Pt(W()-side,0));
  if(B(all?"全部取消":"全部勾选"))foreach(var r in rows)r["selected"]=!all;
  Same();if(B("放弃译文"))Ask("放弃这 "+rows.Count+" 条译文？模组不会有任何改动。翻译过的内容还在缓存里，下次会很快。",()=>{rows=new();editIds.Clear();},"放弃");
  float room=Math.Max(150*u,ImGui.GetContentRegionAvail().Y-bar-34*u);
  ImGui.BeginChild("trCheck",Pt(w,room),false,ImGuiWindowFlags.NoBackground);
  try{
   float line=W()-10*u,h=94*u,step=h+6*u;var a=P();
   int from=(int)(ImGui.GetScrollY()/step),to=Math.Min(rows.Count,(int)((ImGui.GetScrollY()+room)/step)+1);
   for(int i=from;i<to;i++){
    var row=rows[i];var p=a+Pt(0,i*step);bool yes=Yes(row,"selected");
    ImGui.PushID(i);
    try{
     Rect(p,Pt(line,h),yes?panel:Faint(panel),8*u);
     if(Hit("apply",p,Pt(44*u,h),out _)){yes=!yes;row["selected"]=yes;}
     DrawCheck(p+Pt(12*u,12*u),yes);
     float half=(line-60*u)/2;
     Label(p+Pt(48*u,12*u),Str(row,"kind")+"   ·   "+(Str(row,"kind").Contains("重译")?"现在是  "+Brief(Str(row,"src"),60):Str(row,"name")),muted,F*.9f,false,half-20*u);
     At(p+Pt(48*u,36*u));
     string src=Str(row,"original",Str(row,"src"));
     ImGui.PushClipRect(p+Pt(48*u,34*u),p+Pt(48*u+half-18*u,h-6*u),true);
     ImGui.PushTextWrapPos(ImGui.GetCursorPosX()+half-20*u);ImGui.PushStyleColor(ImGuiCol.Text,yes?ink:muted);ImGui.TextUnformatted(src);ImGui.PopStyleColor();ImGui.PopTextWrapPos();ImGui.PopClipRect();
     if(ImGui.IsItemHovered())ImGui.SetTooltip(Brief(src,600));
     At(p+Pt(48*u+half,9*u));string dst=Str(row,"dst");
     ImGui.BeginDisabled(!yes);
     if(ImGui.InputTextMultiline("##dst",ref dst,Math.Max(4096,dst.Length*4+1024),Pt(half,h-18*u)))row["dst"]=dst;
     ImGui.EndDisabled();
    }finally{ImGui.PopID();}
   }
   At(a+Pt(0,rows.Count*step));ImGui.Dummy(Vector2.One);
  }finally{ImGui.EndChild();}
  Gap(1);
  if(StepBar(bar,"译文还没写进模组",n==0?"至少勾选一条才能写入":"检查好后点右边的按钮。原文会自动备份，随时能还原",n==0?"写入模组":"写入 "+n+" 条中文",n>0,true)){
   var ids=editIds.ToArray();
   Ask("把 "+n+" 条中文写进 "+mods+" 件模组？原文会先备份，之后可以在「检测修复 → 备份与恢复」里还原。你改过的词会记进个人词库。",()=>Run("commit",new JsonObject{{"rows",rows.DeepClone()}},ids),"写入模组");
  }
 }
}
