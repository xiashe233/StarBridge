using System;
using System.Linq;
using System.Numerics;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
namespace StarBridge;
// Dyes inside the fitting window. Each one is a step that can be undone.
public sealed partial class Plugin {
 sealed record Dye(byte Id,string Name,Vector4 Color,int Shade,int Order);
 Dye[] dyes;
 Dictionary<byte,Piece> dyeGear;
 long dyeNext;
 byte dyeSlot;
 bool dyeSecond,dyeAll;
 Dye[] Dyes(){
  if(dyes!=null)return dyes;
  if(gameData==null)return Array.Empty<Dye>();
  return dyes=gameData.GetExcelSheet<Lumina.Excel.Sheets.Stain>().Where(s=>s.RowId is >0 and <256)
   .Select(s=>new Dye((byte)s.RowId,s.Name.ExtractText().Trim(),Col((int)s.Color),s.Shade,s.SubOrder)).Where(s=>s.Name!="")
   .OrderBy(s=>s.Shade).ThenBy(s=>s.Order).ToArray();
 }
 void SetDyes(byte slot,byte first,byte second){
  SameActor();
  var now=ReadEquipment();if(!now.TryGetValue(slot,out var cur))throw new Exception("没读到这个部位的装备");
  var moved=WearAll(new[]{cur with{First=first,Second=second}},now);
  if(moved.Count==0)return;
  Record("",moved);var next=moved[0].to;
  dyeGear=now;dyeGear[slot]=next;dyeNext=Environment.TickCount64+600;
 }
 bool Swatch(string id,Vector2 p,float side,byte dye,bool chosen,out bool over){
  bool hit=Hit(id,p,new Vector2(side),out over);
  var color=Dyes().FirstOrDefault(d=>d.Id==dye);var size=new Vector2(side);
  if(color!=null)Rect(p,size,color.Color,5*u);
  else{Rect(p,size,low,5*u);Line(p+Pt(5*u,side-5*u),p+Pt(side-5*u,5*u),danger,1.6f*u);}
  Border(p,size,chosen?teal:over?gold:edge,5*u,chosen?2.4f*u:1.2f);
  if(over)ImGui.SetTooltip(dye==0?"没有染色":color?.Name??"染剂 "+dye);
  return hit;
 }
 void DyePanel(){
  if(Environment.TickCount64>=dyeNext){
   dyeNext=Environment.TickCount64+1200;
   try{dyeGear=ReadEquipment();}catch{dyeGear=null;}
  }
  Fade(P()+Pt(0,2*u),W(),edge);Gap(5*u);
  if(fit==null)return;
  if(dyeGear==null){Hint("暂时读不到染色");return;}
  var slots=dyeGear.Keys.Where(s=>dyeAll||fit.After.Count==0||fit.After.ContainsKey(s)).OrderBy(s=>s).ToArray();
  bool open=false;float side=27*u;
  foreach(var slot in slots){
   var piece=dyeGear[slot];var p=P();float w=W();
   Label(p+Pt(0,(side-F)/2),partNames[slot],ink,F);
   if(Swatch("dyeA"+slot,p+Pt(76*u,0),side,piece.First,false,out _)){dyeSlot=slot;dyeSecond=false;open=true;}
   if(Swatch("dyeB"+slot,p+Pt(112*u,0),side,piece.Second,false,out _)){dyeSlot=slot;dyeSecond=true;open=true;}
   if(fit.Owners.TryGetValue(slot,out var mod)&&fit.After.TryGetValue(slot,out var on)&&on.Id==piece.Id){
    bool kept=FindPick(mod,slot,piece.Id)!=null;
    string word=kept?"已收藏":"收藏";var pill=Pt(StarWidth(word),side);
    bool tap=Hit("pickW"+slot,p+Pt(150*u,0),pill,out var hot);
    StarPill(p+Pt(150*u,0),pill,word,kept,hot);
    if(hot)ImGui.SetTooltip(kept?"移出我的精选":"只收藏这一件，收进「我的精选」");
    if(tap){FlipWorn(mod,piece);fitNote=message;}
   }
   if(piece.First!=0||piece.Second!=0){
    float t=Measure("清除");
    if(Hit("dyeX"+slot,p+Pt(w-t-12*u,0),Pt(t+12*u,side),out var over))SetDyes(slot,0,0);
    Label(p+Pt(w-t-4*u,(side-F)/2),"清除",over?ink:gold,F);
   }
   At(p+Pt(0,side+6*u));
  }
  ImGui.Dummy(Vector2.One);
  if(slots.Any(s=>dyeGear[s].First!=0||dyeGear[s].Second!=0)){if(B("全部清除"))foreach(var s in slots)SetDyes(s,0,0);Same();}
  if(B(dyeAll?"只看试穿的部位":"其他部位"))dyeAll=!dyeAll;
  if(ImGui.IsItemHovered())ImGui.SetTooltip("左边是第一染色区，右边是第二染色区。\n有些模组的颜色是写死的，染了不变色是正常的。");
  if(open)ImGui.OpenPopup("dyes14");
  DyePopup();
 }
 void DyePopup(){
  if(!ImGui.BeginPopup("dyes14"))return;
  try{
   if(dyeGear==null||!dyeGear.TryGetValue(dyeSlot,out var piece))return;
   byte now=dyeSecond?piece.Second:piece.First;
   Gold(partNames[dyeSlot]+(dyeSecond?"  ·  第二染色区":"  ·  第一染色区"));
   var a=P();float cell=30*u;int column=0,row=0,shade=-1;
   void Put(byte id){
    if(Swatch("dye"+id,a+Pt(column*cell,row*cell),25*u,id,id==now,out _))SetDyes(dyeSlot,dyeSecond?piece.First:id,dyeSecond?id:piece.Second);
    if(++column==12){column=0;row++;}
   }
   Put(0);
   foreach(var dye in Dyes()){
    if(shade!=-1&&dye.Shade!=shade&&column>0){column=0;row++;}
    shade=dye.Shade;Put(dye.Id);
   }
   At(a+Pt(0,(row+(column>0?1:0))*cell));ImGui.Dummy(Pt(12*cell,1));
   Hint("点一下马上换色，点窗口外面收起。");
  }finally{ImGui.EndPopup();}
 }
}
