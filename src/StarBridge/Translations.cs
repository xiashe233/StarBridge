using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
namespace StarBridge;
public sealed partial class Plugin {
 void Translations(){
  if(rows.Count>0){
   if(!editIds.SetEquals(selection))Gold("当前仍是上次的预览。要翻译新勾选的模组，请先写入或放弃这份预览。");
   int n=rows.Count(r=>Yes(r,"selected"));
   Gold("核对译文     已选 "+n+" / "+rows.Count+" 条，取消勾选会保留原文。");
   if(Primary("备份并写入")){
    if(n==0){message="请勾选要保存的译文";return;}
    Ask("确认备份并写入 "+n+" 条译文？手动修正会记入个人词库。",()=>Run("commit",new JsonObject{{"rows",rows.DeepClone()}},editIds.ToArray()));
   }
   Same();if(B("选中全部"))foreach(var r in rows)r["selected"]=true;
   Same();if(B("取消全选"))foreach(var r in rows)r["selected"]=false;
   Same();if(B("放弃预览")){rows=new();editIds.Clear();editPage=0;return;}
   if(rows.Count>4)Pager("tr",ref editPage,rows.Count,4);
   int i=editPage*4;
   foreach(var row in rows.Skip(i).Take(4)){
    ImGui.PushID(i++);
    try{
     ImGui.Separator();bool yes=Yes(row,"selected");
     if(Check("##apply",ref yes))row["selected"]=yes;Same();Gold(Str(row,"kind")+"  /  "+Str(row,"name"));
     Hint(Str(row,"src"));string dst=Str(row,"dst");
     if(ImGui.InputTextMultiline("##dst",ref dst,Math.Max(4096,dst.Length*4+1024),Pt(-1,58*u)))row["dst"]=dst;
    }finally{ImGui.PopID();}
   }
   return;
  }
  Hint("选择要翻译的模组。预览可逐条校对，确认后才会写入。");
  float w=W();
  if(FindBox("trfind",ref trSearch,"搜索模组或作者",w-252*u))editPage=0;
  Same();if(B("本页全选"))trAll=true;
  Same();if(B("清空选择"))selection.Clear();
  var items=DisplayOrder(true);
  int npage=6;
  editPage=Math.Clamp(editPage,0,Math.Max(0,(items.Count-1)/npage));
  var shown=items.Skip(editPage*npage).Take(npage).ToList();
  if(trAll){selection.UnionWith(shown);trAll=false;}
  if(items.Count==0)Hint("没有找到模组，先在下载中心安装或更换搜索词。");
  float h=Math.Max(57*u,F*3.05f);
  ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing,Pt(0,1));
  try{
   foreach(var k in shown){
    var c=cards.GetValueOrDefault(k);
    var a=P();var sz=Pt(w,h);
    if(Hit("translate/"+k,a,sz,out var hover))Mark(k);
    Rect(a,sz,hover?active:panel,4*u);DrawCheck(a+Pt(14*u,h/2-11*u),selection.Contains(k));
    ImageBox(Str(c,"pic"),a+Pt(53*u,6*u),Pt(77*u,h-12*u),5*u);
    Label(a+Pt(145*u,(h-F)/2),list[k],ink,F,false,w-345*u,true);
    Label(a+Pt(w-182*u,(h-F)/2),Str(c,"cat"),muted,F*.91f);
    Rect(a+Pt(w-123*u,(h-30*u)/2),Pt(110*u,30*u),low,7*u);
    Label(a+Pt(w-68*u,h/2),c==null?"未统计":Remaining(k)+" 项待译",teal,F*.89f,true,108*u);
    if(hover)ImGui.SetTooltip(list[k]+"   ·   待译数按说明、分组与选项统计");
   }
  }finally{ImGui.PopStyleVar();}
  Gap(2*u);
  if(items.Count>npage)Pager("trlist",ref editPage,items.Count,npage);
  if(Check("标题",ref cfg.Title))Save();Same();
  if(Check("说明",ref cfg.Description))Save();Same();
  if(Check("分组与选项",ref cfg.Options))Save();
  Same();Gold("已选 "+selection.Count+" 个模组");
  void Preview(bool api){
   if(selection.Count==0){message="请先勾选模组";return;}
   if(!(cfg.Title||cfg.Description||cfg.Options)){message="请至少勾选一种汉化内容";return;}
   if(!api&&!LocalOK){Navigate("翻译方式");return;}
   if(api&&!useApi){Navigate("翻译接口");message="请填写模型并点击「使用此接口」";return;}
   if(api)Ask("将待译文字发送到 "+endpoint+"，服务商可能收费。继续？",()=>Run("preview",api:true));
   else Run("preview");
  }
  if(WideButton("localPreview","本地预览","Languages",128*u,true))Preview(false);
  Same();if(WideButton("apiPreview","API 预览","Plug",125*u))Preview(true);
  Same();if(B("估算用量"))Run("cost");Same();if(B("翻译接口"))Navigate("翻译接口");
  Hint("标题、说明和选项的勾选也适用于新下载的包。API 的译文会保存在本机。");
 }
 bool trAll;
}
