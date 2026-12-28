using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace StarBridge;

// Only the four known model data files are copied. The archive is never extracted by path.
internal static class ModelStore {
 internal const string Source="https://argos-net.com/v1/translate-en_zh-1_9.argosmodel";
 const string ModelName="offline-en-zh-1.9";
 const long Bytes=70743021;
 const string ArchiveHash="433e7c4f034d87fbe2353161e05f18646d7999452f801a4e1f0378522b9850ab";
 static readonly (string File,long Size,string Digest)[] Parts={
  ("model.bin",82713318,"1a039114d9456b6528fabb65b455b6f156319634a0f984b1f6018f7737d67598"),
  ("sentencepiece.model",806370,"872224b85a11edc9d769a94949fd387b67ea85b50708db9f91f32f5b497a9af3"),
  ("shared_vocabulary.json",1367577,"c0b6e24705ec0489d5b810de365959c1013aecd644cfeca161b54ea1df6a7dc0"),
  ("config.json",216,"3a8660f12559a223969532ff191e5e6f50d4ff24164517edbd6a5090dc5144c6")
 };
 internal static string Location(string data)=>Path.Combine(data,ModelName);
 static bool Regular(string path)=>(File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
 static bool Match(string path,long size,string digest){
  if(!File.Exists(path)||!Regular(path)||new FileInfo(path).Length!=size)return false;
  using var file=File.OpenRead(path);
  return Convert.ToHexString(SHA256.HashData(file)).Equals(digest,StringComparison.OrdinalIgnoreCase);
 }
 internal static bool Ready(string data){
  try{return Verify(Location(data));}catch{return false;}
 }
 static bool Verify(string folder){
  if(!Directory.Exists(folder)||!Regular(folder))return false;
  foreach(var p in Parts)if(!Match(Path.Combine(folder,p.File),p.Size,p.Digest))return false;
  return true;
 }
 static async Task Download(string dest,Action<int> progress,CancellationToken token){
  using var client=new HttpClient(new HttpClientHandler{UseCookies=false,MaxAutomaticRedirections=4});
  using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
  timeout.CancelAfter(TimeSpan.FromMinutes(15));
  var ct=timeout.Token;
  client.Timeout=TimeSpan.FromMinutes(1);
  using var result=await client.GetAsync(Source,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);
  result.EnsureSuccessStatusCode();
  if(result.RequestMessage.RequestUri.Scheme!="https"||result.Content.Headers.ContentLength is long n&&n!=Bytes)
   throw new InvalidDataException("返回的文件与 1.9 版不符，请改用手动导入。");
  using var stream=await result.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
  using var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true);
  byte[] buf=new byte[131072];long done=0;
  while(true){
   int count=await stream.ReadAsync(buf.AsMemory(),ct).ConfigureAwait(false);
   if(count==0)break;
   done+=count;
   if(done>Bytes)throw new InvalidDataException("下载内容超出预期大小。");
   await output.WriteAsync(buf.AsMemory(0,count),ct).ConfigureAwait(false);
   progress((int)(done*100/Bytes));
  }
  if(done!=Bytes)throw new InvalidDataException("文件下载不完整，请重试。");
 }
 internal static async Task Install(string data,string source,Action<int> progress,CancellationToken token){
  token.ThrowIfCancellationRequested();
  Directory.CreateDirectory(data);
  var temp=Path.Combine(data,".model-"+Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(temp);
  try{
   var stage=Path.Combine(temp,"ready");
   Directory.CreateDirectory(stage);
   if(source==""){
    source=Path.Combine(temp,"model.part");
    await Download(source,progress,token).ConfigureAwait(false);
   }
   token.ThrowIfCancellationRequested();progress(100);
   if(Directory.Exists(source)){
    if(!Verify(source))throw new InvalidDataException("请选择 3.1 版 StarCore 下的 _internal/offline 文件夹。");
    foreach(var p in Parts)File.Copy(Path.Combine(source,p.File),Path.Combine(stage,p.File));
   }else{
    if(!Match(source,Bytes,ArchiveHash))throw new InvalidDataException("模型包校验未通过。请重新下载英译中 1.9 原包。");
    using var zip=ZipFile.OpenRead(source);
    foreach(var p in Parts){
     token.ThrowIfCancellationRequested();
     var item=zip.GetEntry("translate-en_zh-1_9/"+(p.File=="sentencepiece.model"?"":"model/")+p.File);
     if(item==null||item.Length!=p.Size)throw new InvalidDataException("模型文件有缺失。");
     item.ExtractToFile(Path.Combine(stage,p.File));
    }
   }
   if(!Verify(stage))throw new InvalidDataException("文件校验失败，未替换现有模型。");
   token.ThrowIfCancellationRequested();
   var target=Location(data);
   if(Ready(data))return;
   string backup=null;
   if(Directory.Exists(target)){
    if(!Regular(target))throw new IOException("模型目录为链接，无法替换。");
    backup=target+".old-"+Guid.NewGuid().ToString("N");
    Directory.Move(target,backup);
   }
   try{Directory.Move(stage,target);}
   catch{
    if(backup!=null&&!Directory.Exists(target))Directory.Move(backup,target);
    throw;
   }
  }finally{
   try{if(Directory.Exists(temp)&&Regular(temp))Directory.Delete(temp,true);}catch{}
  }
 }
}
