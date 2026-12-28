# 第三方依赖与资源边界

本说明为星匣 1.4 源码的依赖索引。仓库中的 GPL-3.0-only 声明仅适用于项目有权许可的自有源码。第三方项目、游戏数据、标识和用户模组不因本仓库的许可声明而改变权属。

- [Dalamud](https://github.com/goatcorp/Dalamud) 提供宿主与界面绑定。[Penumbra](https://github.com/xivdev/Penumbra) 与 [Glamourer](https://github.com/Ottermandias/Glamourer) 提供运行时 IPC。源码包未附带这些项目的 DLL。
- [xivModdingFramework](https://github.com/TexTools/xivModdingFramework) 采用 GPL-3.0。StarConvert 直接引用该框架，源码在 src/StarConvert，编译命令在 build.ps1。框架来自使用者的 TexTools 安装或按需下载的[官方便携包](https://github.com/TexTools/FFXIV_TexTools_UI/releases/tag/v3.1.0.0)。未包含 TexTools 源码、框架 DLL 或转换器二进制。
- [Lucide](https://lucide.dev/) 图标授权见 [Lucide-LICENSE.txt](Lucide-LICENSE.txt)。星匣星徽另计。
- [Argos Translate](https://github.com/argosopentech/argos-translate) 英译中模型独立下载，原始 OPUS 模型的署名和许可见 [OPUS-MT.txt](OPUS-MT.txt)。源码包不含模型权重。
- [腾讯混元 Hy-MT2 1.8B](https://huggingface.co/tencent/Hy-MT2-1.8B-GGUF) 翻译模型采用 Apache-2.0。由用户在「翻译方式」中自行下载，发行包和源码包都不含模型权重。星匣与腾讯没有隶属或合作关系。
- [llama.cpp](https://github.com/ggml-org/llama.cpp) 采用 MIT 许可，用于在本机运行上述模型。发行包中的 llama-server.exe 由 PyPI 上 llama-cpp-python 0.3.38 源码包内附的 llama.cpp 编译，许可文本同在 StarCore/_internal/llama。
- 本地引擎依赖 Python、Pillow、NumPy、CTranslate2、SentencePiece 和 PyYAML，使用 PyInstaller 构建。版本见 requirements.txt。原发行包中部分许可文本位于 StarCore/_internal/notices。若重发二进制，需按实际分发版本重新核对依赖、原生运行库、许可文本和相应源码提供义务。
- 官方译名库 src/StarCore/ffnames.json 由 [ffxiv-datamining-cn](https://github.com/thewakingsands/ffxiv-datamining-cn) 与 [ffxiv-datamining](https://github.com/xivapi/ffxiv-datamining) 的同编号数据对照生成，仅含名称文字。游戏名称的权利归原权利人所有，不适用本仓库的 GPL 许可。
- 其余装备、动作与发型目录数据，以及游戏原始资源、Mod 和第三方预览图不随此源码快照提供。构建所用目录数据取自既有发行包。请在另行分发前确认相关权利。
