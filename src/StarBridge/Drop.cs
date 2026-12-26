using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.DragDrop;

namespace StarBridge;

public sealed partial class Plugin {
 // This is Dalamud's external Windows file service. Never register a second OS drop target.
 IDragDropManager dropManager;
 const string PackPayload = "XaesStar31Packages", ImagePayload = "XaesStar31Cover";
 int lastPackFrame = -10, lastImageFrame = -10;
 bool DropAvailable {
  get { try { return dropManager?.ServiceAvailable == true; } catch { return false; } }
 }
 static bool IsDropPath(string path,bool image){
  if(string.IsNullOrWhiteSpace(path)||path.Length<4||!char.IsAsciiLetter(path[0])||
     path[1]!=':'||path[2] is not ('/' or '\\')||path.IndexOf(':',2)>=0||path.Any(char.IsControl))return false;
  string ext=Path.GetExtension(path).ToLowerInvariant();
  return image ? ext is ".jpg" or ".jpeg" or ".png" or ".webp"
               : ext is ".pmp" or ".ttmp2" or ".zip" or ".rar" or ".7z";
 }
 static bool CanDrop(IDragDropManager d,bool image){
  var fs=d.Files;
  if(fs==null || fs.Count==0 || (d.Directories?.Count??0)!=0)return false;
  if(image)return fs.Count==1 && IsDropPath(fs[0],true);
  return fs.All(f=>IsDropPath(f,false));
 }
 static bool DropTip(string s){ImGui.TextUnformatted(s);return true;}
 static void DropBorder(Vector2 a,Vector2 b){
  if(b.X-a.X<8||b.Y-a.Y<8)return;
  ImGui.GetForegroundDrawList(ImGui.GetWindowViewport()).AddRect(a+new Vector2(2),b-new Vector2(2),
   ImGui.GetColorU32(ImGuiCol.CheckMark),7f,2.5f);
 }
 // Called directly after Begin(). Preserve the cursor so no permanent row or hit box is added.
 void DropWindow(){
  if(!DropAvailable)return;
  try{
   int frame=ImGui.GetFrameCount();
   bool hovered=ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows|ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
   if(hovered && dropManager.IsDragging){
    if(CanDrop(dropManager,false)){
     lastPackFrame=frame;lastImageFrame=-10;
     dropManager.CreateImGuiSource(PackPayload,d=>CanDrop(d,false),
      d=>DropTip("松开后将 "+d.Files.Count+" 个包加入星匣处理队列"));
    }else if(section=="模组详情" && CanDrop(dropManager,true)){
     lastImageFrame=frame;lastPackFrame=-10;
     dropManager.CreateImGuiSource(ImagePayload,d=>CanDrop(d,true),
      d=>DropTip(Busy||confirm!=null?"等待当前任务结束后再拖入封面":"将图片放在模组封面上替换"));
    }
   }
   // IsDragging may clear before ImGui delivers the release. Keep the target for that frame.
   if(frame-lastPackFrame>2)return;
   var a=ImGui.GetCursorScreenPos();var size=ImGui.GetContentRegionAvail();
   if(size.X<1||size.Y<1)return;
   ImGui.Dummy(size);
   try{
    if(hovered && frame==lastPackFrame)DropBorder(a,a+size);
    if(!dropManager.CreateImGuiTarget(PackPayload,out var files,out var dirs))return;
    lastPackFrame=-10;
    if(files==null||files.Count==0||(dirs?.Count??0)!=0||files.Any(x=>!IsDropPath(x,false)))return;
    foreach(var f in files.Distinct(StringComparer.OrdinalIgnoreCase).ToArray())DropPackage(f);
   }finally{ImGui.SetCursorScreenPos(a);}
  }catch(Exception ex){message="未接收拖放，请用「选择文件」。"+ex.Message;}
 }
 // Called immediately after the actual cover item, including its no-image placeholder.
 void DropCover(string key){
  if(!DropAvailable||string.IsNullOrEmpty(key)||section!="模组详情")return;
  try{
   int frame=ImGui.GetFrameCount();
   if(frame-lastImageFrame>2)return;
   if(frame==lastImageFrame)DropBorder(ImGui.GetItemRectMin(),ImGui.GetItemRectMax());
   if(!dropManager.CreateImGuiTarget(ImagePayload,out var files,out var dirs))return;
   lastImageFrame=-10;
   if(Busy||confirm!=null){message="请等待当前任务结束，再拖入封面。";return;}
   if(files==null||files.Count!=1||(dirs?.Count??0)!=0||!IsDropPath(files[0],true)){
    message="一次只接受一张 PNG、JPG、JPEG 或 WebP 图片。";return;
   }
   Run("cover",new JsonObject{{"file",files[0]}},new[]{key});
  }catch(Exception ex){message="未接收封面，请用「设置封面」。"+ex.Message;}
 }
}
