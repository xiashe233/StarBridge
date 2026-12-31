using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Newtonsoft.Json.Linq;
namespace StarBridge;
// What the character is shown wearing, slot by slot: take a piece off, put it back, swap or dye it.
// Laid out like Glamourer's own equipment list. Everything is a step of the same trial record, so it can be undone.
public sealed partial class Plugin {
 sealed record Gear(uint Id,string Name,uint Icon,int Level){
  public int Model,Variant;
  // False for gear that also fills or hides other slots, or that only some characters can wear.
  public bool Plain=true;
 }
 Dictionary<byte,Gear[]> gearLists;
 Dictionary<uint,Gear> gearNames;
 readonly Dictionary<byte,(ulong actor,Piece piece,string mod)> tookOff=new();
 readonly Dictionary<string,bool> looksOn=new();
 long wornNext;
 byte wornSlot;
 string wornQuery="",wornSeen;
 Gear[] wornFound=Array.Empty<Gear>();
 // Glamourer's own number for "nothing here". Both hands share the number of the right ring.
 static ulong Bare(byte slot)=>uint.MaxValue-128-(uint)SlotKind(slot);
 static bool IsBare(Piece p)=>p.Id==0||p.Id==Bare(p.Slot);
 // The game sorts one-piece outfits separately. They all sit in the slot of their main part.
 static byte SlotOf(uint category)=>category switch{3 or 4 or 5 or 7 or 8 or 9 or 10 or 11 or 12=>(byte)category,15 or 16 or 19 or 20 or 21 or 22 or 23=>4,18=>7,_=>0};
 bool gearAsked;
 void LoadGear(){
  if(gearAsked||gameData==null)return;
  // Tens of thousands of rows, so not on the thread that draws the game.
  gearAsked=true;Task.Run(()=>{try{ReadGear();}catch(Exception e){log.Error(e,"读取装备表");}});
 }
 void ReadGear(){
  var all=new List<(byte slot,Gear gear)>();
  foreach(var item in gameData.GetExcelSheet<Lumina.Excel.Sheets.Item>()){
   byte slot=SlotOf(item.EquipSlotCategory.RowId);if(slot==0)continue;
   string name=item.Name.ExtractText().Trim();if(name=="")continue;
   all.Add((slot,new Gear(item.RowId,name,item.Icon,(int)item.LevelItem.RowId){
    Model=(int)(item.ModelMain&0xffff),Variant=(int)(item.ModelMain>>16&0xffff),Plain=item.EquipSlotCategory.RowId is <=12 or 18&&item.EquipRestriction.RowId<=1}));
  }
  gearNames=all.ToDictionary(x=>x.gear.Id,x=>x.gear);
  gearLists=all.GroupBy(x=>x.slot).ToDictionary(g=>g.Key,g=>g.Select(x=>x.gear).OrderByDescending(x=>x.Level).ThenByDescending(x=>x.Id).ToArray());
 }
 string GearName(Piece p){
  if(IsBare(p))return "没穿";
  if(p.Id<=uint.MaxValue&&gearNames?.GetValueOrDefault((uint)p.Id) is {} g)return g.Name;
  return p.Id==uint.MaxValue-256-(uint)SlotKind(p.Slot)?"内衣":"外观 #"+p.Id;
 }
 void GameIcon(uint id,Vector2 p,float side,string fallback="Shirt"){
  Rect(p,new Vector2(side),low,7*u);
  try{
   if(id!=0&&textures!=null){
    var tex=textures.GetFromGameIcon(new Dalamud.Interface.Textures.GameIconLookup(id)).GetWrapOrEmpty();
    if(tex.Width>1){DL.AddImageRounded(tex.Handle,p,p+new Vector2(side),Vector2.Zero,Vector2.One,0xffffffff,7*u*roundness);return;}
   }
  }catch{}
  Icon(fallback,p+new Vector2(side*.24f),side*.52f,muted);
 }
 // One step, whichever slots it covers. The trial record notices that a removed piece no longer belongs to a mod.
 void ChangeWorn(IEnumerable<Piece> pieces,string done){
  SameActor();if(comparing)Compare(false);
  var moved=WearAll(pieces,ReadEquipment());Record("",moved);
  foreach(var (_,to) in moved)fit.Owners.Remove(to.Slot);
  offNext=0;wornNext=dyeNext=0;message=moved.Count==0?"没有变化":done;
 }
 void TakeOff(params byte[] slots){
  SameActor();if(comparing)Compare(false);
  var on=ReadEquipment().Values.Where(p=>slots.Contains(p.Slot)&&!IsBare(p)).ToArray();
  if(on.Length==0){message="这些部位本来就没穿";return;}
  var owners=on.ToDictionary(p=>p.Slot,p=>fit!=null&&fit.After.TryGetValue(p.Slot,out var a)&&a.Id==p.Id?fit.Owners.GetValueOrDefault(p.Slot,""):"");
  ChangeWorn(on.Select(p=>new Piece(p.Slot,Bare(p.Slot),0,0)),on.Length==1?"已卸下"+partNames[on[0].Slot]:"已卸下 "+on.Length+" 件");
  foreach(var p in on)tookOff[p.Slot]=(player.ContentId,p,owners[p.Slot]);
 }
 bool Kept(byte slot,out Piece piece){
  bool ok=tookOff.TryGetValue(slot,out var x)&&x.actor==(player?.ContentId??0);piece=ok?x.piece:null;return ok;
 }
 void PutBack(params byte[] slots){
  var now=ReadEquipment();
  var back=slots.Where(s=>Kept(s,out _)&&now.TryGetValue(s,out var cur)&&IsBare(cur)).Select(s=>tookOff[s]).ToArray();
  if(back.Length==0){message="没有可以穿回的";return;}
  ChangeWorn(back.Select(x=>x.piece),back.Length==1?"已穿回"+partNames[back[0].piece.Slot]:"已穿回 "+back.Length+" 件");
  foreach(var x in back){tookOff.Remove(x.piece.Slot);if(x.mod!="")fit.Owners[x.piece.Slot]=x.mod;}
 }
 static readonly (string key,string field,string text,ulong flag)[] showParts={("Hat","Show","显示头部装备",2),("Visor","IsToggled","翻动面罩",4),("Weapon","Show","显示武器",8)};
 void SetShown(string key,ulong flag,bool on){
  int code;
  try{code=pi.GetIpcSubscriber<int,ulong,bool,uint,ulong,int>("Glamourer.SetMetaState").InvokeFunc(0,flag,on,0,1);}
  catch{throw new Exception("你的 Glamourer 版本不支持这个开关，请先更新");}
  if(code!=0&&code!=1)throw new Exception("Glamourer 没有改成功，返回码 "+code);
  looksOn[key]=on;wornNext=Environment.TickCount64+600;
 }
 void ReadWorn(){
  if(Environment.TickCount64<wornNext)return;
  wornNext=Environment.TickCount64+1200;
  try{
   LoadGear();
   var state=CurrentState();dyeGear=ReadEquipment(state);dyeNext=wornNext;
   looksOn.Clear();
   var gear=state["Equipment"] as JObject;
   foreach(var (key,field,_,_) in showParts)if((gear?[key] as JObject)?[field] is JValue{Type:JTokenType.Boolean} v)looksOn[key]=(bool)v;
  }catch(Exception e){dyeGear=null;wornSeen=e.Message;}
 }
 void WornPage(){
  ReadWorn();
  if(dyeGear==null){Hint(wornSeen??"正在读取");return;}
  var gear=dyeGear;Action go=null;
  var on=gear.Values.Where(p=>!IsBare(p)).Select(p=>p.Slot).ToArray();
  var off=gear.Values.Where(p=>IsBare(p)&&Kept(p.Slot,out _)).Select(p=>p.Slot).ToArray();
  ImGui.BeginDisabled(on.Length==0);if(B("全部卸下"))go=()=>TakeOff(on);ImGui.EndDisabled();
  Same();ImGui.BeginDisabled(!on.Any(s=>s>=9));if(B("卸下首饰"))go=()=>TakeOff(on.Where(s=>s>=9).ToArray());ImGui.EndDisabled();
  Same();ImGui.BeginDisabled(off.Length==0);if(B("全部穿回"))go=()=>PutBack(off);ImGui.EndDisabled();
  foreach(var (key,_,text,flag) in showParts)if(looksOn.TryGetValue(key,out bool shown)){
   if(W()>0&&key!="Hat")Same();
   if(Check(text+"##worn",ref shown)){bool to=shown;go=()=>SetShown(key,flag,to);}
  }
  Hint("只改自己看到的外观，背包里的装备不会动。点名字可以换一件，点色块可以染色。");
  if(OffHint())return;
  float full=W(),gap=12*u;bool two=full>720*u;float width=two?(full-gap)/2:full,h=62*u;
  var columns=two?new[]{new byte[]{3,4,5,7,8},new byte[]{9,10,11,12,13}}:new[]{new byte[]{3,4,5,7,8,9,10,11,12,13}};
  var a=P();bool dye=false,swap=false;int longest=0;
  for(int c=0;c<columns.Length;c++){
   int row=0;
   foreach(var slot in columns[c])if(gear.TryGetValue(slot,out var piece))WornRow(piece,a+Pt(c*(width+gap),row++*(h+7*u)),Pt(width,h),ref go,ref dye,ref swap);
   longest=Math.Max(longest,row);
  }
  At(a+Pt(0,longest*(h+7*u)));ImGui.Dummy(Vector2.One);
  FitBar();
  if(dye)ImGui.OpenPopup("dyes14");
  if(swap){wornQuery="";wornSeen=null;ImGui.OpenPopup("worn15");}
  DyePopup();SwapPopup(ref go);
  // Acts last, so an error cannot leave half a row on screen.
  go?.Invoke();
 }
 void WornRow(Piece piece,Vector2 p,Vector2 s,ref Action go,ref bool dye,ref bool swap){
  byte slot=piece.Slot;bool bare=IsBare(piece);
  var known=!bare&&piece.Id<=uint.MaxValue?gearNames?.GetValueOrDefault((uint)piece.Id):null;
  Paint(p,s,bare?low:panel,9*u);
  GameIcon(known?.Icon??0,p+Pt(9*u,9*u),s.Y-18*u);
  bool back=bare&&Kept(slot,out _),button=!bare||back;
  float bw=62*u,side=25*u,right=s.X-12*u,x=s.Y+3*u;
  if(button){
   var bp=p+Pt(right-bw,(s.Y-34*u)/2);var bs=Pt(bw,34*u);
   if(Hit("wornBtn"+slot,bp,bs,out var hot))go=back?()=>PutBack(slot):()=>TakeOff(slot);
   Rect(bp,bs,hot?active:low,7*u);Border(bp,bs,hot?teal:edge,7*u);Label(bp+bs/2,back?"穿回":"卸下",back?gold:ink,F,true);
   if(hot&&back)ImGui.SetTooltip("穿回刚才卸下的  "+GearName(tookOff[slot].piece));
  }
  right-=bw+12*u;
  if(!bare){
   float top=(s.Y-side)/2;
   if(Swatch("wornB"+slot,p+Pt(right-side,top),side,piece.Second,false,out _)){dyeSlot=slot;dyeSecond=true;dye=true;}
   if(Swatch("wornA"+slot,p+Pt(right-side*2-7*u,top),side,piece.First,false,out _)){dyeSlot=slot;dyeSecond=false;dye=true;}
  }
  right-=side*2+17*u;
  if(Hit("wornName"+slot,p+Pt(4*u,4*u),Pt(right-4*u,s.Y-8*u),out var over)){wornSlot=slot;swap=true;}
  if(over){Border(p,s,rim,9*u,1.4f*u);ImGui.SetTooltip(GearName(piece)+"\n点一下换成别的");}
  string mod=fit!=null&&!comparing&&fit.After.TryGetValue(slot,out var now)&&now.Id==piece.Id?fit.Owners.GetValueOrDefault(slot,""):"";
  Label(p+Pt(x,s.Y/2-F*1.18f),GearName(piece),bare?muted:ink,F,false,right-x);
  Label(p+Pt(x,s.Y/2+F*.2f),partNames[slot]+(mod==""?"":"  ·  "+list.GetValueOrDefault(mod,mod)),muted,F*.86f,false,right-x);
 }
 void SwapPopup(ref Action go){
  ImGui.SetNextWindowSize(Pt(430*u,460*u));
  if(!ImGui.BeginPopup("worn15"))return;
  try{
   byte slot=wornSlot;Gold("换"+partNames[slot]);
   if(gearLists==null){Hint("正在读取游戏的装备表，稍等一下");return;}
   if(ImGui.IsWindowAppearing())ImGui.SetKeyboardFocusHere();
   FindBox("wornFind",ref wornQuery,"搜索装备名或编号",W());
   string key=slot+"/"+wornQuery.Trim();
   if(wornSeen!=key){
    wornSeen=key;string q=wornQuery.Trim();
    wornFound=gearLists.GetValueOrDefault(SlotKind(slot),Array.Empty<Gear>()).Where(g=>q==""||g.Name.Contains(q,StringComparison.OrdinalIgnoreCase)||g.Id.ToString()==q).ToArray();
   }
   if(wornFound.Length==0){Hint("没有找到，换个词试试。");return;}
   ulong now=dyeGear?.GetValueOrDefault(slot)?.Id??0;
   ImGui.BeginChild("wornItems",Vector2.Zero,false,ImGuiWindowFlags.NoBackground);
   try{
    float h=42*u,line=W();var a=P();
    int from=(int)(ImGui.GetScrollY()/h),to=Math.Min(wornFound.Length,(int)((ImGui.GetScrollY()+ImGui.GetWindowHeight())/h)+1);
    for(int i=from;i<to;i++){
     var g=wornFound[i];var p=a+Pt(0,i*h);bool same=g.Id==now;
     if(Hit("wornItem"+g.Id,p,Pt(line,h-3*u),out var over))go=()=>ChangeWorn(new[]{SwapPiece(slot,g.Id)},"已换上  "+g.Name);
     if(same||over)Rect(p,Pt(line,h-3*u),same?active:panel,7*u);
     GameIcon(g.Icon,p+Pt(4*u,3*u),h-9*u);
     string level=g.Level+" 品级";Label(p+Pt(line-Measure(level)-8*u,(h-3*u-F)/2),level,muted,F);
     Label(p+Pt(h+4*u,(h-3*u-F)/2),g.Name,same?teal:ink,F,false,line-h-Measure(level)-22*u);
    }
    At(a+Pt(0,wornFound.Length*h));ImGui.Dummy(Vector2.One);
   }finally{ImGui.EndChild();}
  }finally{ImGui.EndPopup();}
 }
 // Keeps the dyes of the piece that was there, like every other swap.
 Piece SwapPiece(byte slot,uint id)=>dyeGear?.GetValueOrDefault(slot) is {} cur?cur with{Id=id}:new Piece(slot,id,0,0);
}
