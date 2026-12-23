using System;
using System.Numerics;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
namespace StarBridge;
public sealed partial class Plugin {
 static void Wrap(string s){
  ImGui.PushTextWrapPos(0);ImGui.TextUnformatted(s??"");ImGui.PopTextWrapPos();
 }
 void Gold(string s){ImGui.PushStyleColor(ImGuiCol.Text,gold);Wrap(s);ImGui.PopStyleColor();}
 static void Same()=>ImGui.SameLine();
 static void Div(){ImGui.Spacing();ImGui.Separator();ImGui.Spacing();}
 bool B(string label)=>ImGui.Button(label);
 bool Primary(string t){
  ImGui.PushStyleColor(ImGuiCol.Button,gold);ImGui.PushStyleColor(ImGuiCol.Text,Glass?Vector4.One:Col(0x302216));
  ImGui.PushStyleColor(ImGuiCol.ButtonHovered,Glass?Col(0x0659c0):Col(0xffe8b4));
  ImGui.PushStyleColor(ImGuiCol.ButtonActive,Glass?Col(0x0750bf):Col(0xd2ab6b));
  try{return B(t);}finally{ImGui.PopStyleColor(4);}
 }
 static bool Edit(string id,ref string value,float len=0,int max=1024,bool masked=false){
  ImGui.SetNextItemWidth(len<=0?-1:len);
  return ImGui.InputText("##"+id,ref value,max,masked?ImGuiInputTextFlags.Password:ImGuiInputTextFlags.None);
 }
 static bool Check(string n,ref bool b)=>ImGui.Checkbox(n,ref b);
 void Picture(string f,float max){
  if(string.IsNullOrWhiteSpace(f)||textures==null)return;
  try{
   var tex=textures.GetFromFile(f).GetWrapOrEmpty();
   if(tex.Width<2||tex.Height<2)return;
   float scale=Math.Min(W()/tex.Width,max/tex.Height);
   ImGui.Image(tex.Handle,new Vector2(tex.Width,tex.Height)*scale);
  }catch{}
 }
 static void OpenDir(string path){
  if(!Path.IsPathFullyQualified(path)||!Directory.Exists(path))throw new Exception("文件夹不存在");
  Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
 }
 void Choose(string title,Action<string> action,string start=""){
  dialogs??=new FileDialogManager();
  dialogs.OpenFolderDialog(title,(ok,s)=>{if(ok)action(s);},Directory.Exists(start)?start:null,true);
 }
 void ChooseFile(string title,Action<string> action,string ext=".pmp,.ttmp2,.zip,.rar,.7z"){
  dialogs??=new FileDialogManager();
  dialogs.OpenFileDialog(title,ext,(bool ok,List<string> files)=>{if(ok&&files.Count>0)action(files[0]);},1,Directory.Exists(cfg.Drop)?cfg.Drop:null,true);
 }
 bool Tab(string t,bool selected,float width=0){
  if(selected)ImGui.PushStyleColor(ImGuiCol.Button,active);
  bool b=ImGui.Button(t,new Vector2(width,0));if(selected)ImGui.PopStyleColor();return b;
 }
 bool Pager(string id,ref int n,int count,int size){
  n=Math.Clamp(n,0,Math.Max(0,(count-1)/size));
  ImGui.PushID(id);
  bool change=false;
  if(Mini("上一页")&&n>0){n--;change=true;}
  Same();ImGui.TextUnformatted($"{n+1} / {Math.Max(1,(count+size-1)/size)}  ·  {count} 项");
  Same();if(Mini("下一页")&&(n+1)*size<count){n++;change=true;}
  ImGui.PopID();return change;
 }
 void DirRow(string n,string s,Action<string> set){
  Gold(n);
  void update(string v){set(v);watch=watchMods=false;RefreshWatch();}
  if(Edit(n,ref s,W()-92*u))update(s);
  Same();if(B("浏览##"+n))Choose(n,v=>{update(v);Save();},s);
 }
 void History(){
  Gold("任务队列  ·  "+queue.Count);
  if(Busy)Wrap(progress);
  if(review!=null)Wrap("等待确认   "+Path.GetFileName(Str(review,"file")));
  foreach(var k in queue.Take(10))Wrap("等待处理   "+(k.EndsWith("meta.json")?Path.GetFileName(Path.GetDirectoryName(k)):Path.GetFileName(k)));
  if(queue.Count>0&&B("跳过队列中的下一项"))SkipNextDownload();
  Div();
  if(section=="撤销安装"){
  Wrap("保留最近 100 条。仅能撤销本次插件运行中直接安装并登记的模组。");
  if(undo.Count>0){
   Gold("撤销安装   ·   先备份，再确认移除");
   foreach(var kv in undo.Reverse().ToList()){
    if(!list.TryGetValue(kv.Key,out var name))continue;
    if(Mini("备份并撤销##"+kv.Key))Run("undo",new JsonObject{{"marker",kv.Value}},new[]{kv.Key});
    Same();Wrap(name);
   }
  }
  if(undoFile.Length>0&&B("将恢复包填入下载中心")){file=undoFile;pass="";Navigate("下载中心");}
  if(Directory.Exists(Path.Combine(data,"撤销备份"))&&B("打开恢复包目录"))OpenDir(Path.Combine(data,"撤销备份"));
  return;}
  ReceiptHistory();
  if(B("最近安装的星匣模组")){Navigate("我的衣柜");search="Star_";}
  foreach(var row in cfg.History){Div();Wrap(row);}
 }
}
