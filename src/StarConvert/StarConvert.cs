using System;
using System.IO;
using System.Reflection;
using xivModdingFramework;
using xivModdingFramework.Cache;
using xivModdingFramework.Mods;
using xivModdingFramework.General.Enums;
class StarConvert {
 static int Main(string[] a){
  try {
   if(a.Length!=4 || File.Exists(a[3]) || !a[3].EndsWith(".pmp"))return 4;
   XivCache.FrameworkSettings.TempDirectory=Path.Combine(Path.GetDirectoryName(a[3]),"scratch");
   Directory.CreateDirectory(XivCache.FrameworkSettings.TempDirectory);
   var gi=new GameInfo(new DirectoryInfo(a[0]),XivLanguage.Chinese);
   typeof(XivCache).GetField("_gameInfo",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,gi);
   if(a[1]=="upgrade"){
    if(!ModpackUpgrader.UpgradeModpack(a[2],a[3],true,false).GetAwaiter().GetResult())return 3;
   } else if(a[1]=="convert"){
    var data=WizardData.FromModpack(a[2]).GetAwaiter().GetResult();
    data.WriteModpack(a[3],true).GetAwaiter().GetResult();
   }else return 4;
   return File.Exists(a[3])?0:2;
  }catch(Exception e){Console.Error.WriteLine(e.ToString());return 1;}
 }
}
