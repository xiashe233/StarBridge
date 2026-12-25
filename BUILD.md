# 星匣 StarBridge 1.0.0.0 源码与构建

维护者为夏舍 · Xaes。这里提供 1.0 的公开源码快照。普通用户请按仓库首页安装插件。

| 目录 | 用途 |
| --- | --- |
| src/StarBridge | 卫月界面、Penumbra 联动、监听、截图和操作流程 |
| src/StarCore | 模组包处理、翻译、词库、修复与转换调度 |
| src/StarConvert | 调用本机 xivModdingFramework 的独立转换器 |

本项目自有源码以 GNU GPL 第 3 版（GPL-3.0-only）提供，详见 [LICENSE](LICENSE)。不提供担保。第三方材料保留各自许可，见 [第三方说明](THIRD_PARTY_NOTICES.md)。

## 与发布版本的差异

公开副本将关于页的个人联系方式改为公开仓库名称，将本机游戏默认路径改为可通过 FFXIV_GAME 环境变量覆盖的通用示例路径。构建脚本为公开目录结构重新整理。用户可在设置中手动选择 game 目录。版本号未变，本快照不保证生成与已发二进制逐字节相同的结果。

## 构建条件

- Windows x64，PowerShell 7.6（含 Roslyn 与 ref 目录）、.NET Framework 4.8 及其 64 位 C# 编译器和 netstandard.dll。
- Dalamud API 15 的本地引用程序集目录，含 Dalamud.dll、Dalamud.Bindings.ImGui.dll 及相应依赖。运行时需要 Penumbra。
- 本机 TexTools 安装目录，含 lib/xivModdingFramework.dll。本次测试程序集版本 3.1.0.0。运行转换时还要有完整 TexTools 相关资源和 FF14 游戏目录。
- 64 位 CPython 3.12。requirements.txt 记录本机已用版本，未在全新电脑验证各版本的在线可用性。
- 下载 [原始 1.0 发布附件 StarBridge.zip](https://github.com/xiashe233/StarBridge/releases/download/v1.0.0.0/StarBridge.zip)，放在源码目录外。构建脚本校验其 SHA-256，只取图标、目录数据、标志文件、许可和使用说明。不会复用包内的 DLL、EXE 或模型。缺少这份附件时不能完成整包构建。

## 步骤

在含有 build.ps1 的目录打开 PowerShell 7。将下面三个示例路径换成本机实际路径。

```powershell
py -3.12 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
.\build.ps1 -DalamudDir 'D:\DalamudRefs' -TexToolsDir 'D:\TexTools' -ReleaseZip 'D:\Downloads\StarBridge.zip' -Python '.\.venv\Scripts\python.exe'
```

结果在 build/dist/StarBridge。每次构建会重建本地输出，请勿直接在正在运行的插件目录内构建。先用隔离的测试目录和模组副本验证。仅供本机测试的构建内容请勿直接提交。

## 自检

在同一目录运行以下命令，预期最后返回带 words 的 JSON。只在当前 PowerShell 会话临时改变数据目录。

```powershell
$prev = $env:LOCALAPPDATA
try {
    $env:LOCALAPPDATA = (New-Item -ItemType Directory -Force -Path ./build/check).FullName
    '{"op":"word"}' | & ./build/dist/StarBridge/StarCore/StarCore.exe
} finally { $env:LOCALAPPDATA = $prev }
```

## 测试

StarCore 的自动测试不需要游戏、Penumbra 或联网，只需安装 Pillow。数据写在临时目录，不会碰到本机的星匣数据。

```powershell
.\.venv\Scripts\python.exe -m unittest discover -s tests
```
