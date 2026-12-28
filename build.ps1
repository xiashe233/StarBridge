# SPDX-License-Identifier: GPL-3.0-only
param([Parameter(Mandatory)][string]$DalamudDir,[string]$TexToolsDir='',[Parameter(Mandatory)][string]$ReleaseZip,[string]$Python='python',[string]$ConvertExe='',[string]$LlamaDir='',[string]$RefDir="$PSHOME/ref")
$ErrorActionPreference='Stop'
$dal=(Resolve-Path -LiteralPath $DalamudDir).Path
if(!$ConvertExe -and !$TexToolsDir){throw 'Give -TexToolsDir, or -ConvertExe with a ready StarConvert.exe'}
if($TexToolsDir){$tt=(Resolve-Path -LiteralPath $TexToolsDir).Path}
$zip=(Resolve-Path -LiteralPath $ReleaseZip).Path
$py=(Get-Command $Python -CommandType Application|Select-Object -First 1).Source
if((Get-FileHash -LiteralPath $zip).Hash -ne '221104DCF27562D979FA41A18BFEAF8561FAF2730A7EF907292874AA2741633D'){throw 'Expected v1.0.0.0 Release asset StarBridge.zip'}
$base=Join-Path $PSScriptRoot 'build'
$out="$base/dist/StarBridge"
$resources="$base/data"
foreach($d in $out,$resources){New-Item -ItemType Directory -Force -Path $d|Out-Null}
$archive=[IO.Compression.ZipFile]::OpenRead($zip)
try{
 foreach($item in $archive.Entries){
  $key=$item.FullName
  if($key -in 'Icons.png','Lucide-LICENSE.txt'){$dest="$out/$key"}
  elseif($key -match '^StarCore/_internal/(catalog.json|anim.json|hair.json|expanded.flag|notices/[\w.-]+)$'){$dest="$resources/$($Matches[1])"}
  else{continue}
  New-Item -ItemType Directory -Path (Split-Path $dest) -Force|Out-Null
  [IO.Compression.ZipFileExtensions]::ExtractToFile($item,$dest,$true)
 }
}finally{$archive.Dispose()}
$libs=@('Dalamud','Dalamud.Bindings.ImGui','Dalamud.Bindings.ImGuizmo','Dalamud.Bindings.ImPlot','HexaGen.Runtime','FFXIVClientStructs','Lumina','Lumina.Excel','Newtonsoft.Json','Serilog')|ForEach-Object { "$dal/$_.dll" }|Where-Object {Test-Path -LiteralPath $_}
$libs=@($libs)+@(Get-ChildItem "$RefDir/*.dll"|ForEach-Object {$_.FullName})
$refs=[Microsoft.CodeAnalysis.MetadataReference[]]@($libs|ForEach-Object {[Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($_)})
$trees=[Microsoft.CodeAnalysis.SyntaxTree[]]@(Get-ChildItem "$PSScriptRoot/src/StarBridge" -File -Filter *.cs | Where-Object {$_.Name -ne 'bridgeTest.cs'}| ForEach-Object {[Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText((Get-Content $_.FullName -Raw -Encoding UTF8),$null,$_.Name)})
$opt=[Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary).WithAllowUnsafe($true)
$c=[Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('StarBridge',$trees,$refs,$opt)
$f=[IO.MemoryStream]::new()
$r=$c.Emit($f)
$r.Diagnostics|Where-Object {$_.Severity -eq 'Error' -or $_.Id -in ('CS0618','CS0162')}|ForEach-Object {$_.ToString()}
if(!$r.Success){throw 'plugin compile failed'}
[IO.File]::WriteAllBytes("$out\StarBridge.dll",$f.ToArray())
$f.Dispose()
[Reflection.AssemblyName]::GetAssemblyName("$out\StarBridge.dll").FullName


Copy-Item "$PSScriptRoot/src/StarBridge/StarBridge.json" $out
Copy-Item "$PSScriptRoot/使用说明.md","$PSScriptRoot/LICENSE","$PSScriptRoot/THIRD_PARTY_NOTICES.md" $out
foreach($d in 'assets','browser'){if(Test-Path "$out/$d"){Remove-Item "$out/$d" -Recurse -Force};Copy-Item "$PSScriptRoot/$d" $out -Recurse}
if(Test-Path -LiteralPath "$PSScriptRoot/icon.png"){Copy-Item "$PSScriptRoot/icon.png" $out}
if($ConvertExe){Copy-Item -LiteralPath $ConvertExe "$resources/StarConvert.exe" -Force}else{
$csc="$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
& $csc /nologo /utf8output "/reference:$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\netstandard.dll" /target:exe /platform:x64 /optimize+ "/out:$resources\StarConvert.exe" "/reference:$tt\lib\xivModdingFramework.dll" "$PSScriptRoot\src\StarConvert\StarConvert.cs"
if($LASTEXITCODE){throw 'StarConvert compilation failed'}
}
Write-Output 'StarConvert ready'
$deps=& $py -c "import sysconfig;print(sysconfig.get_path('purelib'))"
if($LASTEXITCODE){throw 'Missing Python'}
$llama=@()
if($LlamaDir){$llama=@('--add-binary',"$((Resolve-Path -LiteralPath $LlamaDir).Path)/llama-server.exe:llama",'--add-data',"$((Resolve-Path -LiteralPath $LlamaDir).Path)/LICENSE:llama")}
else{Write-Warning 'No -LlamaDir. This build cannot run the Tencent model.'}
Push-Location $base
try{
# Some Python runtimes load a bundled certificate distrust list next to ssl.py
# for every SSLContext. Preserve that data file in the frozen runtime as well.
$runtimeData=@()
$sslData=& $py -X utf8 -c "import ssl,pathlib; print(pathlib.Path(ssl.__file__).with_name('codex-rejected-cas.pem'))"
if($LASTEXITCODE -ne 0){throw 'unable to locate SSL runtime files'}
if(Test-Path -LiteralPath $sslData -PathType Leaf){$runtimeData+=@('--add-data',"${sslData}:.")}
& $py -X utf8 -m PyInstaller --onedir --console --noupx --noconfirm --name StarCore --log-level WARN @runtimeData @llama --add-data "data/notices:notices" --add-data "data/StarConvert.exe:." --add-data "data/catalog.json:." --add-data "data/anim.json:." --add-data "data/hair.json:." --add-data "data/expanded.flag:." --add-data "$PSScriptRoot/src/StarCore/ffnames.json:." --add-binary "$deps/sentencepiece.libs/*.dll:sentencepiece.libs" --add-binary "$deps/sentencepiece.libs/msvcp*.dll:." --collect-binaries ctranslate2 --exclude-module tkinter --exclude-module torch --exclude-module transformers --distpath $out "$PSScriptRoot/src/StarCore/core.py"
if($LASTEXITCODE -ne 0){throw 'engine build failed'}



 if($LASTEXITCODE){throw 'StarCore build failed'}
}finally{Pop-Location}
Write-Output "Local build: $out"
