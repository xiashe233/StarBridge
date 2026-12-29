using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Collections.Generic;
namespace StarBridge;
// Work that used to happen while a frame was being drawn, moved aside or remembered.
public sealed partial class Plugin {
 // ---- small copies of cover pictures. Mods often ship 4K screenshots, far too big for a list ----
 readonly Queue<string> thumbWait=new();
 readonly HashSet<string> thumbTried=new();
 readonly CancellationTokenSource thumbStop=new();
 Task<JsonObject> thumbTask;
 string thumbRoot="";
 void QueueThumbs(JsonNode result){
  thumbWait.Clear();
  // Once per picture and session, so an unreadable one is not tried for ever.
  foreach(var k in Arr(result,"slow").Select(x=>x.ToString()))if(thumbTried.Add(path+"|"+k+"|"+Str(cards.GetValueOrDefault(k),"pic")))thumbWait.Enqueue(k);
 }
 void ThumbTick(){
  if(thumbTask?.IsCompleted==true){
   var done=thumbTask;thumbTask=null;
   if(!done.IsCompletedSuccessfully){log.Debug(done.Exception,"缩小封面");thumbWait.Clear();}
   else if(thumbRoot==path&&done.Result["pics"] is JsonObject pics)foreach(var (k,v) in pics)if(cards.TryGetValue(k,out var card))card["pic"]=v.ToString();
  }
  if(thumbTask!=null||thumbWait.Count==0||Busy||!connected||path=="")return;
  var ids=new List<string>();while(ids.Count<40&&thumbWait.TryDequeue(out var k))ids.Add(k);
  thumbRoot=path;var input=new JsonObject{{"op","thumbs"},{"path",path},{"ids",J(ids)}}.ToJsonString();
  thumbTask=Task.Run(()=>Execute(exe,input,_=>{},thumbStop.Token));
 }
 // ---- enabled or not: keep the last answer and check again bit by bit ----
 readonly HashSet<string> staleStates=new();
 long staleNext;
 void AgeStates(Guid was){
  if(was!=current){checkedStates.Clear();staleStates.Clear();InvalidateOrder();return;}
  if(ByState){ReadStates();return;}
  staleStates.UnionWith(checkedStates.Keys);
 }
 bool ByState=>stateFilter is "已启用" or "未启用";
 // One question for all mods instead of one per mod.
 void ReadStates(){
  if(!connected||current==Guid.Empty)return;
  try{
   var r=pi.GetIpcSubscriber<Guid,bool,bool,int,(int,Dictionary<string,(bool,int,Dictionary<string,List<string>>,bool,bool)>)>("Penumbra.GetAllModSettings").InvokeFunc(current,true,true,0);
   if(r.Item1>1||r.Item2==null)return;
   bool moved=false;
   foreach(var k in list.Keys){
    bool on=r.Item2.TryGetValue(k,out var s)&&s.Item1;
    if(!checkedStates.TryGetValue(k,out var old)||old!=on){checkedStates[k]=on;moved=true;}
   }
   staleStates.Clear();if(moved)InvalidateOrder();
  }catch(Exception e){log.Debug(e,"读取启用状态");}
 }
 // ---- answers that hold for a few seconds ----
 readonly Dictionary<string,(bool ok,long until)> onDisk=new();
 bool Present(string file){
  if(string.IsNullOrEmpty(file))return false;
  long now=Environment.TickCount64;
  if(onDisk.TryGetValue(file,out var x)&&now<x.until)return x.ok;
  if(onDisk.Count>2000)onDisk.Clear();
  bool ok=File.Exists(file);onDisk[file]=(ok,now+4000);return ok;
 }
 readonly Dictionary<(string,int,int,int),string> fitted=new();
 long fittedNext;
 string Fit(string s,float width,float px){
  if(string.IsNullOrEmpty(s))return "";
  // Cleared now and then, because a rebuilt font may measure differently at the same size.
  if(fitted.Count>4000||Environment.TickCount64>=fittedNext){fitted.Clear();fittedNext=Environment.TickCount64+15000;}
  var key=(s,(int)(width*8),(int)(px*8),(int)(F*8));
  return fitted.TryGetValue(key,out var t)?t:fitted[key]=FitNow(s,width,px);
 }
 // ---- new folders of our own, looked up beside the game ----
 Task<string[]> folderScan;
 static string[] OwnFolders(string root)=>Directory.EnumerateDirectories(root,"Star_*").Where(d=>Regex.IsMatch(Path.GetFileName(d),@"^Star_[0-9a-f]{12}_.{1,68}$")).ToArray();
}
