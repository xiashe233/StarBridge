using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;

namespace StarBridge;

// The Tencent Hy-MT2 model. One big file, fetched from its official pages and checked before use.
internal static class FineStore {
 internal const string FileName="Hy-MT2-1.8B-Q4_K_M.gguf";
 internal const long Bytes=1133080448;
 const string Folder="hy-mt2-1.8b",Digest="dc5f44fcf1fa496ee7ad725982c0c8c553a4de00259b53af84c4b89fb0c06699";
 // Both sites carry the same file. The first one is quick inside China.
 static readonly string[] Sources={
  "https://modelscope.cn/models/Tencent-Hunyuan/Hy-MT2-1.8B-GGUF/resolve/master/"+FileName,
  "https://huggingface.co/tencent/Hy-MT2-1.8B-GGUF/resolve/6c541cd9ceb0f6ae60efb2c29fb597a498203db1/"+FileName};
 internal static string Location(string data)=>Path.Combine(data,Folder);
 static string Target(string data)=>Path.Combine(Location(data),FileName);
 static string Seal(string data)=>Path.Combine(Location(data),"已校验.txt");
 static string Stamp(string file)=>Digest+" "+new FileInfo(file).LastWriteTimeUtc.Ticks;
 static bool Regular(string path)=>(File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
 // Hashing a gigabyte on every start is slow, so a checked file is remembered by its write time.
 internal static bool Ready(string data){
  try{
   var f=Target(data);
   return File.Exists(f)&&Regular(Location(data))&&Regular(f)&&new FileInfo(f).Length==Bytes&&File.Exists(Seal(data))&&File.ReadAllText(Seal(data))==Stamp(f);
  }catch{return false;}
 }
 static async Task<bool> Match(string file,Action<int> progress,CancellationToken token){
  if(new FileInfo(file).Length!=Bytes)return false;
  using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
  using var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read,1<<20,true);
  var buf=new byte[1<<20];long done=0;int n;
  while((n=await input.ReadAsync(buf.AsMemory(),token).ConfigureAwait(false))>0){hash.AppendData(buf,0,n);done+=n;progress(100+(int)(done*100/Bytes));}
  return Convert.ToHexString(hash.GetHashAndReset()).Equals(Digest,StringComparison.OrdinalIgnoreCase);
 }
 static void Room(string data,long need){
  var free=new DriveInfo(Path.GetPathRoot(Path.GetFullPath(data))).AvailableFreeSpace;
  if(free<need+300L*1024*1024)throw new IOException("磁盘空间不够，还需要约 "+((need-free)/1048576+300)+" MB。");
 }
 static async Task Fetch(string url,string part,Action<int> progress,CancellationToken token){
  using var client=new HttpClient(new HttpClientHandler{UseCookies=false,MaxAutomaticRedirections=6}){Timeout=TimeSpan.FromSeconds(45)};
  long have=File.Exists(part)?new FileInfo(part).Length:0;
  if(have>Bytes){File.Delete(part);have=0;}
  if(have==Bytes)return;
  using var ask=new HttpRequestMessage(HttpMethod.Get,url);
  if(have>0)ask.Headers.Range=new RangeHeaderValue(have,null);
  using var reply=await client.SendAsync(ask,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
  reply.EnsureSuccessStatusCode();
  if(reply.RequestMessage.RequestUri.Scheme!="https")throw new InvalidDataException("下载地址不安全，已停止。");
  bool goOn=reply.StatusCode==HttpStatusCode.PartialContent&&reply.Content.Headers.ContentRange?.From==have;
  if(!goOn)have=0;
  if(reply.Content.Headers.ContentLength is long left&&left+have!=Bytes)throw new InvalidDataException("网站返回的文件大小不对。");
  using var input=await reply.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
  using var output=new FileStream(part,goOn?FileMode.Append:FileMode.Create,FileAccess.Write,FileShare.None,1<<18,true);
  var buf=new byte[1<<18];
  while(have<Bytes){
   // A connection that falls silent is given up after a minute and can be continued later.
   using var quiet=CancellationTokenSource.CreateLinkedTokenSource(token);quiet.CancelAfter(TimeSpan.FromMinutes(1));
   int n;
   try{n=await input.ReadAsync(buf.AsMemory(),quiet.Token).ConfigureAwait(false);}
   catch(OperationCanceledException) when(!token.IsCancellationRequested){throw new IOException("网络中断。");}
   if(n==0)break;
   have+=n;if(have>Bytes)throw new InvalidDataException("网站返回的文件大小不对。");
   await output.WriteAsync(buf.AsMemory(0,n),token).ConfigureAwait(false);
   progress((int)(have*100/Bytes));
  }
  if(have!=Bytes)throw new IOException("下载中断。");
 }
 internal static async Task Install(string data,string source,Action<int> progress,CancellationToken token){
  var folder=Location(data);Directory.CreateDirectory(folder);
  if(!Regular(folder))throw new IOException("模型目录为链接，无法使用。");
  if(Ready(data))return;
  string part=Path.Combine(folder,"下载中.part"),target=Target(data);
  if(source!=""){
   if(new FileInfo(source).Length!=Bytes)throw new InvalidDataException("不是这个模型。请选择 "+FileName+"。");
   part=Path.Combine(folder,"导入中.part");Room(data,Bytes);
   using(var from=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read,1<<20,true))
   using(var to=new FileStream(part,FileMode.Create,FileAccess.Write,FileShare.None,1<<20,true))await from.CopyToAsync(to,1<<20,token).ConfigureAwait(false);
  }else{
   Room(data,Bytes-(File.Exists(part)?new FileInfo(part).Length:0));
   Exception last=null;
   // Each site gets two goes. What is already here is kept between them.
   foreach(var url in Sources.SelectMany(x=>new[]{x,x})){
    try{await Fetch(url,part,progress,token).ConfigureAwait(false);last=null;break;}
    catch(Exception ex) when(!token.IsCancellationRequested&&ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException){last=ex;}
   }
   if(last!=null)throw new IOException("两个下载地址都没下完："+last.GetBaseException().Message+" 已下载的部分会保留，再点一次会接着下。");
  }
  if(!await Match(part,progress,token).ConfigureAwait(false)){File.Delete(part);throw new InvalidDataException("文件校验没有通过，已删除，请重新下载。");}
  File.Move(part,target,true);
  File.WriteAllText(Seal(data),Stamp(target));
 }
 internal static void Remove(string data){
  var folder=Location(data);if(!Directory.Exists(folder)||!Regular(folder))return;
  foreach(var f in new[]{Target(data),Seal(data),Path.Combine(folder,"下载中.part"),Path.Combine(folder,"导入中.part")})if(File.Exists(f))File.Delete(f);
 }
}
public sealed partial class Plugin {
 Task fineInstall;
 CancellationTokenSource fineCancel;
 volatile int fineProgress;
 volatile bool readyFine;
 string fineStatus="";
 bool trAgain;
 bool UseFine=>readyFine&&(cfg.Fine||!readyLocal);
 string LocalName=>UseFine?"腾讯混元":"小模型";
 void SetupFine(string source){
  if(fineInstall!=null)return;
  fineCancel=new CancellationTokenSource();var cancel=fineCancel.Token;
  fineProgress=0;fineStatus="";
  fineInstall=Task.Run(()=>FineStore.Install(data,source,n=>fineProgress=n,cancel),cancel);
 }
 void CheckFine(){
  if(fineInstall?.IsCompleted!=true)return;
  var t=fineInstall;fineInstall=null;bool cancelled=fineCancel.IsCancellationRequested;
  fineCancel.Dispose();fineCancel=null;
  if(t.IsCompletedSuccessfully){readyFine=true;UseLocal(true);fineStatus="";message="腾讯混元已装好，以后本地翻译都用它。";}
  else if(cancelled)fineStatus="已暂停。再点「下载并使用」会接着下。";
  else{fineStatus=Brief(t.Exception?.GetBaseException().Message??"没有装好，请重试。",160);Fail("腾讯混元没有装好\n"+fineStatus);}
 }
 void UseLocal(bool fine){cfg.Fine=fine;SetMode(0);if(cfg.Translate==0)message="本地翻译改用"+LocalName+"。";}
 void FinePanel(){
  bool on=cfg.Translate==0&&cfg.Chosen32&&UseFine;
  ModePanel("Star","腾讯混元    ·    "+(readyFine?on?"使用中":"已安装":fineInstall!=null?"安装中":"更准，约 1.06 GB"),"Hy-MT2 1.8B   /   在你电脑上运行，不联网，不收费。翻译时约占 1.5 GB 内存，比小模型慢。");
  if(fineInstall!=null){
   int n=fineProgress;
   ImGui.ProgressBar(Math.Min(100,n)/100f,Pt(Math.Max(100*u,W()-135*u),34*u),n>=100?"检查文件是否完整…":"正在下载   "+n+"%");
   Same();if(B("暂停下载"))fineCancel.Cancel();
  }else if(readyFine){
   if(!on&&Primary("使用腾讯混元"))UseLocal(true);
   if(!on)Same();
   if(B("删除模型文件")&&!Busy)Ask("删除腾讯混元的模型文件？能腾出约 1.06 GB，以后要用需重新下载。",()=>{
    try{FineStore.Remove(data);readyFine=false;cfg.Fine=false;Save();ProbeModel();message="已删除腾讯混元模型";}catch(Exception ex){Fail("没删掉："+Brief(ex.Message,120));}
   },"删除");
  }else{
   if(Primary("下载腾讯混元"))SetupFine("");
   Same();if(B("导入 .gguf 文件"))ChooseFile("选择 "+FineStore.FileName,SetupFine,".gguf");
   Hint("从腾讯在魔搭（modelscope.cn）的官方页面下载，连不上时改用 huggingface.co。下载时可以继续玩，中断了能接着下。");
  }
  if(fineStatus!="")Gold(fineStatus);
  Gap(2);
 }
}
