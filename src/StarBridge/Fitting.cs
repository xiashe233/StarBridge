using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc.Exceptions;
namespace StarBridge;

// One try-on session. Mods are switched on through Penumbra's temporary settings, so the
// saved collection is never written. Glamourer changes the look, and its state before the
// first try-on is kept until the session ends.
internal sealed class Fitting {
 internal sealed record Choice(uint Id,string Name);
 internal sealed class Part{
  public string Slot="";
  public List<Choice> Items=new();
  public int Pick;
 }
 // Slot codes in game paths, their Glamourer slot number and label.
 internal static readonly Dictionary<string,(byte Id,string Label)> Slots=new(){
  ["met"]=(3,"头部"),["top"]=(4,"身体"),["glv"]=(5,"手部"),["dwn"]=(7,"腿部"),["sho"]=(8,"脚部"),
  ["ear"]=(9,"耳饰"),["nek"]=(10,"项链"),["wrs"]=(11,"手镯"),["rir"]=(12,"右戒指"),["ril"]=(14,"左戒指")
 };
 const ulong Once=1,Equipment=2,HatVisible=2;
 const int Priority=10000;
 readonly IDalamudPluginInterface pi;
 public Fitting(IDalamudPluginInterface pi)=>this.pi=pi;
 public string Folder="",Title="",CollectionName="",Player="";
 public List<Part> Parts=new();
 public bool Active{get;private set;}
 Guid collection;
 string look="";
 bool worn;
 (bool inherit,bool enabled,int priority,Dictionary<string,List<string>> settings)? prior;
 string priorSource="";

 public static bool Connected(IDalamudPluginInterface pi){
  try{pi.GetIpcSubscriber<(int,int)>("Glamourer.ApiVersion.V2").InvokeFunc();return true;}catch{return false;}
 }
 static string Why(int code)=>code switch{
  2=>"没有找到角色，请等画面加载完再试。",3=>"当前变身状态不能试穿。",5=>"Glamourer 不认识这件装备，请换一个目标。",
  6=>"外观正被其他插件锁定，请先解除锁定。",_=>"Glamourer 返回码 "+code
 };
 // Moving on to another mod first undoes the previous one, but keeps the original look.
 public void Begin(string folder,string title,List<Part> parts){
  if(parts.Count==0)throw new Exception("没有识别到可以试穿的装备或饰品。");
  if(!Active){
   var (valid,_,col)=pi.GetIpcSubscriber<int,(bool,bool,(Guid,string))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(0);
   if(!valid)throw new Exception(Why(2));
   if(col.Item1==Guid.Empty)throw new Exception("当前角色没有使用 Penumbra 合集，请先为角色分配一个合集。");
   var (code,state)=pi.GetIpcSubscriber<int,uint,(int,string)>("Glamourer.GetStateBase64").InvokeFunc(0,0);
   if(code!=0||string.IsNullOrEmpty(state))throw new Exception(Why(code));
   collection=col.Item1;CollectionName=col.Item2;look=state;Active=true;
  }else{
   int code=Look();
   if(code!=0)throw new Exception(Why(code));
   Unwear();
  }
  Folder=folder;Title=title;Parts=parts;
  try{
   Wear();
   int fail=0,done=0;
   foreach(var part in parts){int code=Put(part);if(code==0)done++;else fail=code;}
   if(done==0)throw new Exception(Why(fail));
   if(parts.Any(x=>x.Slot=="met"))
    try{pi.GetIpcSubscriber<int,ulong,bool,uint,ulong,int>("Glamourer.SetMetaState").InvokeFunc(0,HatVisible,true,0,Once);}catch{}
   Redraw();
  }catch{
   // Never leave a half applied try-on behind.
   try{End();}catch{}
   throw;
  }
 }
 int Put(Part part){
  var item=part.Items[Math.Clamp(part.Pick,0,part.Items.Count-1)];
  return pi.GetIpcSubscriber<int,byte,ulong,IReadOnlyList<byte>,uint,ulong,int>("Glamourer.SetItem.V3").InvokeFunc(0,Slots[part.Slot].Id,item.Id,new byte[]{0,0},0,Once);
 }
 public void Change(Part part,int pick){
  int old=part.Pick;part.Pick=pick;
  int code=Put(part);
  if(code!=0){part.Pick=old;throw new Exception(Why(code));}
 }
 int SetTemp(bool inherit,bool enabled,int priority,Dictionary<string,List<string>> settings,string source)
  =>pi.GetIpcSubscriber<Guid,string,string,(bool,bool,int,IReadOnlyDictionary<string,IReadOnlyList<string>>),string,int,int>("Penumbra.SetTemporaryModSettings.V5")
   .InvokeFunc(collection,Folder,"",(inherit,enabled,priority,settings.ToDictionary(x=>x.Key,x=>(IReadOnlyList<string>)x.Value)),source,0);
 void Wear(){
  prior=null;priorSource="";
  var (code,temp,source)=pi.GetIpcSubscriber<Guid,string,string,int,(int,(bool,bool,int,Dictionary<string,List<string>>)?,string)>("Penumbra.QueryTemporaryModSettings.V5").InvokeFunc(collection,Folder,"",0);
  if(code!=0)throw new Exception(code==19?"这个模组正被其他插件临时控制，暂时不能试穿。":"Penumbra 返回码 "+code);
  if(temp.HasValue){prior=temp.Value;priorSource=source??"";}
  var (_,saved)=pi.GetIpcSubscriber<Guid,string,string,bool,(int,(bool,int,Dictionary<string,List<string>>,bool)?)>("Penumbra.GetCurrentModSettings.V5").InvokeFunc(collection,Folder,"",false);
  int ec=SetTemp(false,true,Priority,saved?.Item3??new(),"星匣试穿");
  if(ec!=0&&ec!=1)throw new Exception("Penumbra 未能临时启用模组，返回码 "+ec);
  worn=true;
 }
 // A mod removed in the meantime has no temporary settings left to clear.
 void Unwear(){
  if(!worn)return;
  int ec=prior is {} p?SetTemp(p.inherit,p.enabled,p.priority,p.settings,priorSource)
   :pi.GetIpcSubscriber<Guid,string,string,int,int>("Penumbra.RemoveTemporaryModSettings.V5").InvokeFunc(collection,Folder,"",0);
  if(ec is not (0 or 1 or 2 or 3))throw new Exception("Penumbra 未能取消临时启用，返回码 "+ec);
  worn=false;
 }
 int Look()=>pi.GetIpcSubscriber<object,int,uint,ulong,int>("Glamourer.ApplyState").InvokeFunc(look,0,0,Once|Equipment);
 public void Redraw()=>pi.GetIpcSubscriber<int,int,object>("Penumbra.RedrawObject.V5").InvokeAction(0,0);
 void Clear(){Active=worn=false;prior=null;look=Folder=Title="";Parts=new();}
 // Put back both the temporary switch and the look. Stays active when the character is not
 // available or another plugin holds the look, so that the user can try again.
 public void End(){
  if(!Active)return;
  // A plugin that was switched off in the meantime has already dropped its changes.
  int code=0;
  try{code=Look();}catch(IpcNotReadyError){}
  if(code!=0)throw new Exception(Why(code));
  try{Unwear();}catch(IpcNotReadyError){}
  Clear();
  try{Redraw();}catch(IpcNotReadyError){}
 }
 // The character is gone (logout). Glamourer still remembers the look, so put it back by name.
 public void Abandon(){
  if(!Active)return;
  try{pi.GetIpcSubscriber<object,string,uint,ulong,int>("Glamourer.ApplyStateName").InvokeFunc(look,Player,0,Once|Equipment);}catch{}
  try{Unwear();}catch{}
  Clear();
 }
 // Keep the outfit: turn the mod on in the collection and leave the look alone.
 public void Keep(){
  if(!Active)return;
  int ec=pi.GetIpcSubscriber<Guid,string,string,bool,int>("Penumbra.TrySetMod.V5").InvokeFunc(collection,Folder,"",true);
  if(ec!=0&&ec!=1)throw new Exception("启用状态写入失败 "+ec);
  Unwear();
  Clear();Redraw();
 }
}
