using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Plugin.Services;
using GameItem=Lumina.Excel.Sheets.Item;
namespace StarBridge;
public sealed partial class Plugin {
 IClientState client;
 IObjectTable actors;
 Fitting fitting;
 Task<Dictionary<(string,int),List<Fitting.Choice>>> itemIndex;
 bool glamourer;
 long redrawUntil;
 string[] fitOrder=Array.Empty<string>();
 string fitMessage="",photoAfterDetail="";
 bool Fitted=>fitting?.Active==true;
 void LoadFitting(IClientState state,IObjectTable objects,IDataManager gameData){
  client=state;actors=objects;fitting=new Fitting(pi);
  itemIndex=Task.Run(()=>IndexItems(gameData));
 }
 // Every wearable item by slot and model number, named in the language of the game client.
 static Dictionary<(string,int),List<Fitting.Choice>> IndexItems(IDataManager gameData){
  var index=new Dictionary<(string,int),List<Fitting.Choice>>();
  foreach(var item in gameData.GetExcelSheet<GameItem>()){
   var kind=item.EquipSlotCategory.ValueNullable;int set=(int)(item.ModelMain&0xffff);
   if(kind==null||set==0)continue;
   var name=item.Name.ExtractText();if(name=="")continue;
   var k=kind.Value;
   foreach(var (slot,fits) in new[]{("met",k.Head),("top",k.Body),("glv",k.Gloves),("dwn",k.Legs),("sho",k.Feet),("ear",k.Ears),("nek",k.Neck),("wrs",k.Wrists),("rir",k.FingerR),("ril",k.FingerL)}){
    if(fits!=1)continue;
    if(!index.TryGetValue((slot,set),out var items))index[(slot,set)]=items=new();
    items.Add(new Fitting.Choice(item.RowId,name));
   }
  }
  return index;
 }
 // StarCore lists the best matching model first. One entry per slot, all targets selectable.
 internal static List<Fitting.Part> FitParts(JsonArray wear,Dictionary<(string,int),List<Fitting.Choice>> index){
  var parts=new List<Fitting.Part>();
  foreach(var row in wear){
   string slot=row[0].ToString();int set=row[1].GetValue<int>();
   if(!Fitting.Slots.ContainsKey(slot)||!index.TryGetValue((slot,set),out var items))continue;
   var best=((JsonArray)row[2]).Select(x=>x.GetValue<uint>()).ToList();
   var part=parts.FirstOrDefault(x=>x.Slot==slot);
   if(part==null)parts.Add(part=new Fitting.Part{Slot=slot});
   foreach(var item in items.OrderBy(x=>{int i=best.IndexOf(x.Id);return i<0?best.Count:i;}).Take(8))
    if(part.Items.Count<40&&part.Items.All(x=>x.Id!=item.Id))part.Items.Add(item);
  }
  return parts.OrderBy(x=>Fitting.Slots[x.Slot].Id).ToList();
 }
 bool CanFit(string k)=>Arr(cards.GetValueOrDefault(k),"wear").Count>0;
 void StartFitting(string k){
  fitOrder=DisplayOrder(false).Where(CanFit).ToArray();
  if(!fitOrder.Contains(k))fitOrder=new[]{k};
  TryOn(k);
 }
 void TryOn(string k){
  EnsureConnection();
  glamourer=Fitting.Connected(pi);
  if(!glamourer){Show();Navigate("试穿与重绘");message="试穿需要 Glamourer，请先安装并启用。";return;}
  if(!list.TryGetValue(k,out var name))throw new Exception("模组已更新，请重新选择。");
  if(client?.IsLoggedIn!=true||actors.LocalPlayer is not {} self)throw new Exception("请先登录角色，等画面加载完再试穿。");
  if(!itemIndex.IsCompleted)throw new Exception("正在读取装备目录，请稍等几秒再试。");
  if(!Fitted)fitting.Player=self.Name.TextValue;
  fitting.Begin(k,name,FitParts(Arr(cards.GetValueOrDefault(k),"wear"),itemIndex.GetAwaiter().GetResult()));
  fitMessage="";message="正在试穿  "+name;
 }
 void StepFitting(int by){
  int i=Array.IndexOf(fitOrder,fitting.Folder),n=fitOrder.Length;
  // Skip mods that were removed since the list was made.
  for(int step=1;step<n;step++){
   var k=fitOrder[((i+by*step)%n+n)%n];
   if(list.ContainsKey(k)){TryOn(k);return;}
  }
  fitMessage="列表里没有其他可以试穿的模组。";
 }
 void FittingTick(){
  if(Fitted&&client?.IsLoggedIn!=true)fitting.Abandon();
 }
 void StopFitting(){
  if(!Fitted)return;
  void Finish(){try{fitting.End();}catch{fitting.Abandon();}}
  try{
   if(fw.IsInFrameworkUpdateThread)Finish();
   else fw.RunOnFrameworkThread(Finish).Wait(2000);
  }catch(Exception e){log.Debug(e,"星匣结束试穿");}
 }
 void Redraw(bool everyone){
  if(Environment.TickCount64<redrawUntil)return;
  if(!connected){message="请先启用 Penumbra。";return;}
  redrawUntil=Environment.TickCount64+1500;
  try{
   if(everyone)pi.GetIpcSubscriber<int,object>("Penumbra.RedrawAll.V5").InvokeAction(0);
   else fitting.Redraw();
  }catch(Exception e){message="重绘失败  "+e.Message;return;}
  message=everyone?"已请求重绘周围所有角色。":"已请求重绘自己的角色。";
 }
 void AutoRedraw(){
  if(cfg.AutoRedraw)try{fitting.Redraw();}catch(Exception e){log.Debug(e,"星匣自动重绘");}
 }
 void RedrawPanel(Vector2 p,float width){
  bool waiting=Environment.TickCount64<redrawUntil;
  ImGui.BeginDisabled(waiting||!connected);
  try{
   At(p);if(WideButton("redrawSelf",waiting?"正在重绘…":"个人重绘","RefreshCw",width,true,42))Redraw(false);
   if(ImGui.IsItemHovered())ImGui.SetTooltip("重新加载自己的角色，让模组改动立刻显示");
   At(p+Pt(width*.14f,49*u));if(WideButton("redrawAll","全体重绘","Users",width*.72f,false,29))Redraw(true);
   if(ImGui.IsItemHovered())ImGui.SetTooltip("重新加载周围所有角色，人多时会短暂卡顿");
  }finally{ImGui.EndDisabled();}
 }
 void FittingWindow(){
  var vp=ImGui.GetMainViewport();float width=344*u;
  ImGui.SetNextWindowViewport(vp.ID);
  ImGui.SetNextWindowPos(vp.WorkPos+Pt(24*u,vp.WorkSize.Y*.3f),ImGuiCond.FirstUseEver);
  ImGui.SetNextWindowSizeConstraints(Pt(width,0),Pt(width,vp.WorkSize.Y*.9f));
  ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,Pt(18*u,15*u));
  bool visible=ImGui.Begin("星匣 · 当前试穿###XaesStarFitting",ImGuiWindowFlags.NoTitleBar|ImGuiWindowFlags.NoCollapse|ImGuiWindowFlags.AlwaysAutoResize);
  ImGui.PopStyleVar();
  try{
   if(!visible)return;
   string k=fitting.Folder;
   Gold("当前试穿");Wrap(fitting.Title);
   if(fitMessage!="")Gold(fitMessage);
   Hint("临时启用，合集「"+fitting.CollectionName+"」未改动");
   try{
    if(fitOrder.Length>1){
     if(B("上一件")){StepFitting(-1);return;}
     Same();if(B("下一件")){StepFitting(1);return;}
     Same();
    }
    if(B("重绘"))Redraw(false);
    foreach(var part in fitting.Parts){
     ImGui.SetNextItemWidth(W()-72*u);
     if(ImGui.BeginCombo(Fitting.Slots[part.Slot].Label+"##fit"+part.Slot,part.Items[part.Pick].Name)){
      try{
       for(int i=0;i<part.Items.Count;i++)
        if(ImGui.Selectable(part.Items[i].Name+"##"+i,i==part.Pick)&&i!=part.Pick)fitting.Change(part,i);
      }finally{ImGui.EndCombo();}
     }
    }
    if(B("拍摄封面")){
     if(Busy)fitMessage="请等待当前任务完成。";
     else{Show();Inspect(k);photoAfterDetail=k;}
    }
    Same();if(B(cfg.Favorites.Contains(k)?"取消收藏":"收藏"))FlipFav(k);
    if(Primary("保留穿搭")){
     var kept=fitting.Title;fitting.Keep();
     Sync();Notice("已保留试穿，并在角色合集中启用  "+kept);return;
    }
    if(ImGui.IsItemHovered())ImGui.SetTooltip("在角色使用的合集中启用这个模组，外观保持到你换装或还原");
    Same();if(B("恢复原样")){fitting.End();message="已恢复试穿前的外观。";return;}
   }catch(Exception e){
    fitMessage=e.Message;
    // The window closes when a try-on had to be undone, so report it elsewhere.
    if(Fitted)message=fitMessage;else Notice("试穿已结束  "+e.Message);
    return;
   }
  }finally{ImGui.End();}
 }
 void FittingSettings(){
  Gold("连接状态");
  Wrap("Penumbra    "+(connected?"已连接":"未连接"));
  Wrap("Glamourer    "+(glamourer?"已连接":"未连接"));
  if(!glamourer){
   Hint("一键试穿需要 Glamourer。在卫月插件安装器中搜索 Glamourer，安装并启用后，这里会自动变为已连接。重绘只需要 Penumbra。");
   if(Primary("打开插件安装器"))pi.OpenPluginInstallerTo(PluginInstallerOpenKind.AllPlugins,"Glamourer");
  }
  Div();Gold("角色重绘");
  if(Switch("启用或停用模组后，自动重绘自己",ref cfg.AutoRedraw))Save();
  Hint("只在星匣里切换模组或搭配时生效。重绘时角色会短暂消失再出现。");
  Div();Gold("一键试穿");
  Wrap("在模组详情点「立即试穿」，或点衣柜封面上的衣服图标。星匣会临时启用这个模组，并用 Glamourer 换上它替换的装备。");
  Hint("点「恢复原样」会还原装备外观并取消临时启用。点「保留穿搭」才会写入合集。退出登录或关闭插件时会自动结束试穿。");
 }
}
