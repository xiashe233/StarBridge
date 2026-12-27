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
  ImGui.PushStyleColor(ImGuiCol.Button,main);ImGui.PushStyleColor(ImGuiCol.Text,onMain);
  ImGui.PushStyleColor(ImGuiCol.ButtonHovered,mainOver);
  ImGui.PushStyleColor(ImGuiCol.ButtonActive,mainOver);
  try{return B(t);}finally{ImGui.PopStyleColor(4);}
 }
 static bool Edit(string id,ref string value,float len=0,int max=1024,bool masked=false){
  ImGui.SetNextItemWidth(len<=0?-1:len);
  return ImGui.InputText("##"+id,ref value,max,masked?ImGuiInputTextFlags.Password:ImGuiInputTextFlags.None);
 }
 bool Check(string n,ref bool b){
  int cut=n.IndexOf("##");string text=cut<0?n:n[..cut];
  float h=ImGui.GetFrameHeight(),box=19*u;var p=P();
  bool click=ImGui.InvisibleButton("check/"+n,Pt(box+(text==""?2*u:Measure(text)+13*u),h));
  bool over=ImGui.IsItemHovered();if(click)b=!b;
  var a=p+Pt(1,(h-box)/2);
  // Read the style alpha so a disabled box fades together with the native widgets.
  float fade=ImGui.GetStyle().Alpha;Vector4 Dim(Vector4 c)=>new(c.X,c.Y,c.Z,c.W*fade);
  Rect(a,new Vector2(box),Dim(b?teal:low),6*u);Border(a,new Vector2(box),Dim(b?teal:over?gold:edge),6*u,1.2f);
  if(b){var t=Dim(Glass?Vector4.One:Col(0x10151d));Line(a+Pt(4.5f*u,9.8f*u),a+Pt(8*u,13.4f*u),t,2*u);Line(a+Pt(8*u,13.4f*u),a+Pt(14.6f*u,5.8f*u),t,2*u);}
  if(text!="")Label(p+Pt(box+9*u,(h-F)/2),text,Dim(ink),F);
  return click;
 }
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
  if(count<=size)return false;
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
 void UndoPage(){
  Hint("把这次打开游戏后装的模组撤掉。会先打包一份备份，再从 Penumbra 移除。");
  var able=undo.Reverse().Where(kv=>list.ContainsKey(kv.Key)).ToList();
  if(able.Count==0)Wrap("这次还没有可以撤销的安装。更早装的模组请到「空间清理」移入回收站。");
  foreach(var kv in able){
   if(Mini("撤销安装##"+kv.Key))Run("undo",new JsonObject{{"marker",kv.Value}},new[]{kv.Key});
   Same();Wrap(list[kv.Key]);
  }
  if(undoFile.Length>0||Directory.Exists(Path.Combine(data,"撤销备份"))){
   Div();
   if(undoFile.Length>0){if(B("重新装回刚撤销的模组")){file=undoFile;pass="";Navigate("下载中心");}Same();}
   if(Directory.Exists(Path.Combine(data,"撤销备份"))&&B("打开备份文件夹"))OpenDir(Path.Combine(data,"撤销备份"));
  }
 }
}
