using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Dalamud.Bindings.ImGui;
namespace StarBridge;
// Talks to the browser extension. Bound to this computer only, and every request needs the
// random key that is written into the extension's own folder.
internal sealed class WebBridge:IDisposable {
 const int Limit=12*1024*1024;
 readonly TcpListener listener;
 readonly byte[] key;
 readonly CancellationTokenSource stop=new();
 readonly SemaphoreSlim slots=new(4);
 public readonly ConcurrentQueue<JsonObject> Inbox=new();
 public volatile string Installed="{\"mods\":[]}";
 public long LastSeen;
 public readonly int Port;
 public WebBridge(int port,string secret){
  key=Encoding.ASCII.GetBytes(secret);
  listener=new TcpListener(IPAddress.Loopback,port);listener.ExclusiveAddressUse=true;listener.Start(8);
  Port=((IPEndPoint)listener.LocalEndpoint).Port;_=Loop();
 }
 async Task Loop(){
  while(!stop.IsCancellationRequested){
   TcpClient client;
   try{client=await listener.AcceptTcpClientAsync(stop.Token).ConfigureAwait(false);}
   catch(SocketException){await Task.Delay(200).ConfigureAwait(false);continue;}
   catch{return;}
   _=Task.Run(()=>Serve(client));
  }
 }
 async Task Serve(TcpClient client){
  using(client){
   if(!await slots.WaitAsync(2000).ConfigureAwait(false))return;
   try{
    using var limit=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);limit.CancelAfter(12000);
    var stream=client.GetStream();
    var (code,body)=await Answer(stream,limit.Token).ConfigureAwait(false);
    var data=Encoding.UTF8.GetBytes(body);
    var head=Encoding.ASCII.GetBytes("HTTP/1.1 "+code+(code==200?" OK":" Refused")+"\r\nContent-Type: application/json; charset=utf-8\r\nCache-Control: no-store\r\nContent-Length: "+data.Length+"\r\nConnection: close\r\n\r\n");
    await stream.WriteAsync(head,limit.Token).ConfigureAwait(false);await stream.WriteAsync(data,limit.Token).ConfigureAwait(false);
   }catch{}
   finally{slots.Release();}
  }
 }
 async Task<(int,string)> Answer(NetworkStream stream,CancellationToken token){
  var buffer=new byte[16384];int have=0,end=-1;
  while(end<0){
   if(have==buffer.Length)return (431,"{}");
   int n=await stream.ReadAsync(buffer.AsMemory(have),token).ConfigureAwait(false);if(n==0)return (400,"{}");
   have+=n;end=buffer.AsSpan(0,have).IndexOf("\r\n\r\n"u8);
  }
  var lines=Encoding.ASCII.GetString(buffer,0,end).Split("\r\n");var first=lines[0].Split(' ');
  if(first.Length!=3)return (400,"{}");
  var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
  foreach(var line in lines.Skip(1)){int at=line.IndexOf(':');if(at>0)headers[line[..at].Trim()]=line[(at+1)..].Trim();}
  // A web page can neither set the key nor hide its origin.
  string origin=headers.GetValueOrDefault("Origin","");
  if(origin!=""&&!origin.StartsWith("chrome-extension://")&&!origin.StartsWith("extension://"))return (403,"{}");
  if(headers.GetValueOrDefault("Host")!="127.0.0.1:"+Port)return (403,"{}");
  if(!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(headers.GetValueOrDefault("X-Star-Key","")),key))return (401,"{}");
  Interlocked.Exchange(ref LastSeen,Environment.TickCount64);
  if(first[0]=="GET")return first[1]=="/installed"?(200,Installed):first[1]=="/ping"?(200,"{\"ok\":true}"):(404,"{}");
  if(first[0]!="POST"||first[1] is not ("/download" or "/cover" or "/confirm"))return (404,"{}");
  if(!int.TryParse(headers.GetValueOrDefault("Content-Length"),out int size)||size<2||size>Limit)return (413,"{}");
  if(Inbox.Count>=30)return (503,"{}");
  var body=new byte[size];int got=Math.Min(size,have-end-4);
  Array.Copy(buffer,end+4,body,0,got);
  while(got<size){int n=await stream.ReadAsync(body.AsMemory(got),token).ConfigureAwait(false);if(n==0)return (400,"{}");got+=n;}
  try{
   if(JsonNode.Parse(body) is not JsonObject message)return (400,"{}");
   message["kind"]=first[1][1..];Inbox.Enqueue(message);return (200,"{\"ok\":true}");
  }catch(JsonException){return (400,"{}");}
 }
 public void Dispose(){stop.Cancel();listener.Stop();}
}
public sealed partial class Plugin {
 internal sealed record WebMod(string Url,string Title,string Author,string Affects);
 sealed record WebArrival(string File,WebMod Mod,string Image,bool Sure,bool Chosen,long Time,string Near="");
 WebBridge web;
 long webNext,webList;
 string webError="",webSeen="";
 bool webChoice,coverLater,coverMore;
 string coverQuery="";
 readonly List<WebArrival> arrivals=new(),asking=new();
 readonly Queue<(string folder,string image,bool onlyEmpty)> coverQueue=new();
 string PluginDir=>Path.GetDirectoryName(Path.GetDirectoryName(exe))??"";
 string WebFolder=>Path.Combine(dir,"浏览器组件");
 string CoverTemp{get{var d=Path.Combine(data,"临时封面");Directory.CreateDirectory(d);return d;}}
 static string WebId(string url){
  var m=Regex.Match(url??"",@"^https://(?:www\.)?xivmodarchive\.com/modid/(\d{1,9})(?:[/?#]|$)",RegexOptions.IgnoreCase);
  return m.Success?m.Groups[1].Value:"";
 }
 static void OpenWeb(string url){
  if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme is not ("https" or "http"))throw new Exception("网址无效");
  Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true});
 }
 string SourcePage(string k){
  if(cfg.Web.TryGetValue(TrackKey(k),out var known)&&WebId(known.Url)!="")return known.Url;
  return focus==k?Str(detail,"site"):Str(cards.GetValueOrDefault(k),"site");
 }
 void ExportExtension(){
  string from=Path.Combine(PluginDir,"browser");
  if(!Directory.Exists(from))throw new Exception("插件里缺少 browser 文件夹，请重新安装星匣");
  Directory.CreateDirectory(WebFolder);
  foreach(var f in Directory.EnumerateFiles(from))File.Copy(f,Path.Combine(WebFolder,Path.GetFileName(f)),true);
  File.WriteAllText(Path.Combine(WebFolder,"key.json"),new JsonObject{{"port",cfg.WebPort},{"key",cfg.WebKey}}.ToJsonString());
 }
 void SetWebMode(int mode){
  webChoice=false;
  if(mode==2){
   if(cfg.WebPort==0)cfg.WebPort=RandomNumberGenerator.GetInt32(41000,48999);
   if(cfg.WebKey=="")cfg.WebKey=Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
   ExportExtension();
  }else{web?.Dispose();web=null;}
  cfg.WebCover=mode;webNext=0;Save();
 }
 void WebTick(){
  long now=Environment.TickCount64;
  if(cfg.WebCover==2&&web==null&&now>=webNext){
   webNext=now+30000;
   try{ExportExtension();web=new WebBridge(cfg.WebPort,cfg.WebKey);webError="";webList=0;}
   catch(Exception e){webError=e is SocketException?"连接口被别的程序占着，或另一个游戏窗口正在用，半分钟后再试":e.Message;}
  }
  if(web!=null&&now>=webList){
   webList=now+4000;
   var rows=new JsonArray();
   foreach(var (k,name) in list){
    var card=cards.GetValueOrDefault(k);var known=cfg.Web.GetValueOrDefault(TrackKey(k));
    string id=known!=null?WebId(known.Url):WebId(Str(card,"site"));
    string raw=known?.Title??Str(card,"raw");if(string.IsNullOrEmpty(raw))raw=name;
    string by=known?.Author??Str(card,"a");
    rows.Add(new JsonObject{{"id",id},{"name",raw},{"author",by=="未知作者"?"":by},{"folder",k}});
   }
   web.Installed=new JsonObject{{"mods",rows}}.ToJsonString();
  }
  while(web!=null&&path!=""&&web.Inbox.TryDequeue(out var message))try{WebMessage(message);}catch(Exception e){log.Debug(e,"浏览器组件的消息没有处理");}
  arrivals.RemoveAll(a=>now-a.Time>3600000);
  if(coverQueue.Count>0&&!Busy&&connected&&confirm==null&&shot==null){
   var (folder,image,onlyEmpty)=coverQueue.Dequeue();
   if(list.ContainsKey(folder)&&File.Exists(image))Run("cover",new JsonObject{{"file",image},{"onlyEmpty",onlyEmpty}},new[]{folder});
  }
 }
 static string Cut(JsonNode n,string key,int max){var s=Str(n,key).Trim();return s.Length>max?s[..max]:s;}
 void WebMessage(JsonObject m){
  string kind=Str(m,"kind"),url=Cut(m,"url",300);
  if(WebId(url)=="")return;
  var mod=new WebMod(url,Cut(m,"title",200),Cut(m,"author",100),Cut(m,"affects",800));
  if(kind=="confirm"){
   string k=Str(m,"folder");if(!list.ContainsKey(k))return;
   cfg.Web[TrackKey(k)]=mod;webList=0;Save();return;
  }
  string image="";
  if(Str(m,"image") is {Length:>0} raw){
   var bytes=Convert.FromBase64String(raw);
   bool jpg=bytes.Length>3&&bytes[0]==0xff&&bytes[1]==0xd8,png=bytes.Length>8&&bytes[0]==0x89&&bytes[1]==0x50;
   if(jpg||png){image=Path.Combine(CoverTemp,Guid.NewGuid().ToString("N")+(jpg?".jpg":".png"));File.WriteAllBytes(image,bytes);}
  }
  long now=Environment.TickCount64;
  if(kind=="cover"){
   if(image=="")return;
   var owners=list.Keys.Where(k=>WebId(SourcePage(k))==WebId(url)).ToArray();
   if(owners.Length==1){coverQueue.Enqueue((owners[0],image,false));Notice("网站图片已设为「"+list[owners[0]]+"」的封面");}
   else AskArrival(new("",mod,image,false,true,now,owners.OrderByDescending(InstalledAt).FirstOrDefault()??""));
   return;
  }
  string file=Cut(m,"file",1000);
  var arrival=new WebArrival(file,mod,image,Yes(m,"sure"),false,now);
  // The package may already be installed when the browser reports it.
  var done=cfg.Receipts.Where(r=>r.Root==path&&r.Kind=="done"&&r.Folder!=""&&SameDownload(r.File,file)&&list.ContainsKey(r.Folder)).Select(r=>r.Folder).Distinct().ToArray();
  if(done.Length>0){if(arrival.Sure)foreach(var k in done)LinkWeb(k,arrival);else AskArrival(arrival with{Near=done[0]});}
  else{arrivals.RemoveAll(a=>SameDownload(a.File,file));arrivals.Add(arrival);if(arrivals.Count>30)arrivals.RemoveAt(0);}
 }
 void AskArrival(WebArrival a){
  if(asking.Any(x=>x.File!=""&&SameDownload(x.File,a.File)))return;
  if(a.Image==""){Notice("网站图片没取到。想要封面，可以在网页上复制图片，再到模组详情粘贴",false);return;}
  asking.Add(a);if(asking.Count>10)asking.RemoveAt(0);
  if(asking.Count==1){coverMore=false;coverQuery="";}
  coverLater=false;Notice("浏览器传来一张封面，确认一下给哪个模组");
 }
 void LinkWeb(string k,WebArrival a){
  cfg.Web[TrackKey(k)]=a.Mod;webList=0;
  if(a.Image!="")coverQueue.Enqueue((k,a.Image,!a.Chosen));
  Save();
 }
 // Called for every mod that Penumbra has just accepted.
 void WebInstalled(string folder,string source){
  if(source=="")return;
  var hit=arrivals.FirstOrDefault(a=>SameDownload(a.File,source));if(hit==null)return;
  if(hit.Sure)LinkWeb(folder,hit);else AskArrival(hit with{Near=folder,Time=Environment.TickCount64});
 }
 void ClearCoverTemp(){
  try{foreach(var f in Directory.EnumerateFiles(CoverTemp))if(DateTime.UtcNow-File.GetLastWriteTimeUtc(f)>TimeSpan.FromDays(2)&&!Link(f))File.Delete(f);}catch(Exception e){log.Debug(e,"清理临时封面");}
 }
 // ---- cover row on the detail page ----
 bool CoverRow(string k,float width){
  if(cfg.WebCover==0){
   if(WideButton("webCover",webChoice?"先选一种方式":"用原网站的封面","ArrowUpRight",width,false,38))webChoice=!webChoice;
   return false;
  }
  var p=P();float half=(width-9*u)/2;
  if(WideButton("openPage","打开原网页","",half,false,38)){
   var page=SourcePage(k);
   OpenWeb(page!=""?page:"https://www.xivmodarchive.com/");
   message=page!=""?"已在浏览器打开原网页。对着图片点右键，选「复制图像」":"不知道这个模组的具体网页，已打开网站首页，可以搜名字";
  }
  At(p+Pt(half+9*u,0));
  if(WideButton("pasteCover","粘贴为封面","",half,false,38)){PasteCover(k);return true;}
  return false;
 }
 void CoverChoice(string k){
  if(cfg.WebCover==0&&webChoice){
   Gold("封面想怎么弄？选一次就记住，以后可在「系统设置 → 目录与监听」改");
   if(Primary("自己复制粘贴")){SetWebMode(1);return;}
   Same();Hint("打开网页，右键复制图片，回来点「粘贴为封面」。");
   if(B("装浏览器组件")){SetWebMode(2);Navigate("浏览器组件");return;}
   Same();Hint("装在 Edge 里，下载模组时自动把网站大图带过来。");
   Gap(4*u);
  }else if(Str(detail,"pic")==""){
   Hint("想用原网站的封面？打开网页复制图片，再点「粘贴为封面」。下载模组时顺手复制一张，装好就能直接贴。");Gap(4*u);
  }
 }
 void PasteCover(string k){
  string file=ClipboardImage(CoverTemp);
  if(file==""){message="剪贴板里没有图片。先在网页上右键图片，选「复制图像」";return;}
  bool mine=Path.GetDirectoryName(file)==CoverTemp;
  Run("cover",new JsonObject{{"file",file},{"discard",mine}},new[]{k});
 }
 // Waits for a quiet moment, and briefly for a mod that was added a second ago to be listed.
 bool CoverAsking{get{
  if(asking.Count==0||coverLater||!connected||list.Count==0||shot!=null)return false;
  if(condition13!=null&&(condition13[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat]||Loading14))return false;
  var a=asking[0];return a.Near==""||list.ContainsKey(a.Near)||Environment.TickCount64-a.Time>20000;
 }}
 string CoverGuess(WebArrival a)=>list.ContainsKey(a.Near)?a.Near:list.Keys.OrderByDescending(InstalledAt).FirstOrDefault()??"";
 void NextCover(){if(asking.Count>0)asking.RemoveAt(0);coverMore=false;coverQuery="";}
 void GiveCover(string k){
  if(asking.Count==0||!list.ContainsKey(k))return;
  var a=asking[0];NextCover();LinkWeb(k,a with{Chosen=true});message="已设为「"+list[k]+"」的封面";
 }
 void CoverAskWindow(){
  var a=asking[0];string guess=CoverGuess(a);bool open=true;
  var view=ImGui.GetMainViewport();
  ImGui.SetNextWindowPos(view.WorkPos+view.WorkSize/2,ImGuiCond.Appearing,Pt(.5f,.5f));
  ImGui.SetNextWindowSize(Pt(500*u,0),ImGuiCond.Always);
  ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding,Pt(20*u,17*u));
  bool visible=ImGui.Begin("浏览器传来一张封面"+(asking.Count>1?"，还有 "+(asking.Count-1)+" 张":"")+"###star14Cover",ref open,ImGuiWindowFlags.AlwaysAutoResize|ImGuiWindowFlags.NoCollapse|ImGuiWindowFlags.NoSavedSettings);
  try{
   if(!visible)return;
   var p=P();float width=W(),tall=Math.Min(290*u,view.WorkSize.Y*.36f);
   ImageBox(a.Image,p,Pt(width,tall),9*u,"Image",true);At(p+Pt(0,tall+9*u));
   if(a.Mod.Title!="")Hint("网页上的名字："+Brief(a.Mod.Title,60));
   if(coverMore){
    Gold("选一下给哪个模组");
    ImGui.SetNextItemWidth(W());ImGui.InputTextWithHint("##coverFind","搜名字，下面是最近安装的",ref coverQuery,100);
    var near=list.Keys.Where(k=>SearchMatch(k,coverQuery)).OrderByDescending(InstalledAt).Take(6).ToArray();
    if(near.Length==0)Hint("没找到，换个名字试试");
    foreach(var k in near)if(WideButton("cover/"+k,Brief(list[k],40),"",W(),false,36)){GiveCover(k);return;}
    Gap(3*u);if(B("返回"))coverMore=false;
   }else{
    Gold(a.Near==guess&&a.File!=""?"是刚刚安装的这件吗？":"是给这件模组的吗？");
    var q=P();var box=Pt(W(),62*u);Rect(q,box,panel,8*u);
    ImageBox(Str(cards.GetValueOrDefault(guess),"pic"),q+Pt(8*u,7*u),Pt(64*u,48*u),6*u,"Shirt",false,false);
    Label(q+Pt(86*u,(box.Y-F)/2),list.GetValueOrDefault(guess)??"",ink,F*1.05f,false,box.X-98*u,true);
    At(q+Pt(0,box.Y+10*u));
    if(Primary("是，设为封面")){GiveCover(guess);return;}
    Same();if(B("不是，选别的"))coverMore=true;
   }
   Same();if(B("不要这张"))NextCover();
  }finally{ImGui.End();ImGui.PopStyleVar();if(!open){coverLater=true;message="封面先留着，打开星匣点顶部的提示可以再选";}}
 }
 void WebPage(){
  Gold("网站封面的方式");
  if(Tab("自己复制粘贴",cfg.WebCover==1))SetWebMode(1);
  Same();if(Tab("Edge 浏览器组件",cfg.WebCover==2)&&cfg.WebCover!=2)SetWebMode(2);
  if(cfg.WebCover!=2){
   Hint("在模组详情页点「打开原网页」，右键图片选「复制图像」，回来点「粘贴为封面」。剪贴板只记得最后一次复制，所以下一个、贴一个。");return;
  }
  long seen=web==null?0:Interlocked.Read(ref web.LastSeen);
  Div();Gold(webError!=""?"没启动   ·   "+webError:seen==0?"等着浏览器连上来":Environment.TickCount64-seen<90000?"浏览器已连上":"装好了，浏览器上次联系是 "+(Environment.TickCount64-seen)/60000+" 分钟前");
  Hint("只在 xivmodarchive.com 上起作用。数据只在这台电脑里传，不会发到别处。");
  Wrap("第一次要手动装，一分钟：");
  Wrap("1. 点「打开组件文件夹」，记住这个位置");if(B("打开组件文件夹")){ExportExtension();OpenDir(WebFolder);}
  Same();if(B("复制文件夹位置")){ImGui.SetClipboardText(WebFolder);message="已复制，在选文件夹的窗口里粘贴就行";}
  Wrap("2. 打开 Edge，在地址栏输入下面这行，回车");if(B("复制  edge://extensions")){ImGui.SetClipboardText("edge://extensions");message="已复制，到 Edge 地址栏粘贴";}
  Wrap("3. 打开左侧的「开发人员模式」，点「加载解压缩的扩展」，选刚才的文件夹");
  Wrap("4. 打开 xivmodarchive.com 随便一个模组页面，这里会显示「浏览器已连上」");
  Div();Gold("装好以后");
  Wrap("下载模组时，网页中间的大图自动变成封面。模组包自带图片的，用自带的。你自己设过的封面不会动。");
  Wrap("在图片上点右键，可以选「设为星匣封面」。");
  Wrap("网站上装过的模组会标「已安装」。以前装的按名字认，标「可能已装」，点一下可以确认。");
  Hint("游戏和星匣开着时标记才是最新的，没开时显示上一次的记录。");
 }
 // ---- clipboard ----
 [DllImport("user32.dll",SetLastError=true)] static extern bool OpenClipboard(IntPtr owner);
 [DllImport("user32.dll")] static extern bool CloseClipboard();
 [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormatW(string name);
 [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr handle);
 [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr handle);
 [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr handle);
 [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern uint DragQueryFileW(IntPtr drop,uint index,[Out] char[] name,uint size);
 static byte[] ClipBytes(uint format){
  var handle=GetClipboardData(format);if(handle==IntPtr.Zero)return null;
  ulong size=(ulong)GlobalSize(handle);if(size<40||size>200*1024*1024)return null;
  var at=GlobalLock(handle);if(at==IntPtr.Zero)return null;
  try{var data=new byte[size];Marshal.Copy(at,data,0,data.Length);return data;}finally{GlobalUnlock(handle);}
 }
 // A clipboard bitmap is a BMP file without its first 14 bytes.
 internal static byte[] BitmapFile(byte[] dib){
  int header=BitConverter.ToInt32(dib,0),bits=BitConverter.ToInt16(dib,14),packing=BitConverter.ToInt32(dib,16),colors=BitConverter.ToInt32(dib,32);
  if(header is <40 or >200||header>dib.Length)return null;
  if(colors==0&&bits<=8)colors=1<<bits;
  if(colors is <0 or >256)colors=0;
  int start=14+header+(header==40&&packing==3?12:header==40&&packing==6?16:0)+colors*4;
  if(start>=dib.Length+14)return null;
  var file=new byte[dib.Length+14];file[0]=(byte)'B';file[1]=(byte)'M';
  BitConverter.TryWriteBytes(file.AsSpan(2),file.Length);BitConverter.TryWriteBytes(file.AsSpan(10),start);
  dib.CopyTo(file,14);return file;
 }
 static string ClipboardImage(string folder){
  bool open=false;
  for(int i=0;i<5&&!open;i++){open=OpenClipboard(IntPtr.Zero);if(!open)Thread.Sleep(15);}
  if(!open)throw new Exception("剪贴板正被别的程序占用，再点一次试试");
  try{
   string name=Path.Combine(folder,Guid.NewGuid().ToString("N"));
   var png=ClipBytes(RegisterClipboardFormatW("PNG"));
   if(png!=null&&png[0]==0x89&&png[1]==0x50){File.WriteAllBytes(name+".png",png);return name+".png";}
   var dib=ClipBytes(8);var bmp=dib==null?null:BitmapFile(dib);
   if(bmp!=null){File.WriteAllBytes(name+".bmp",bmp);return name+".bmp";}
   // A picture file copied in the file explorer.
   var drop=GetClipboardData(15);
   if(drop!=IntPtr.Zero){
    var text=new char[1024];uint n=DragQueryFileW(drop,0,text,(uint)text.Length);
    var file=new string(text,0,(int)n);
    if(n>0&&IsDropPath(file,true)&&File.Exists(file))return file;
   }
   return "";
  }finally{CloseClipboard();}
 }
}
