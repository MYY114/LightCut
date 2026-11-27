# LightCut · 轻剪

> 一个只做剪辑核心几件事的本地视频剪辑器：**多轨拼接、片段裁剪、片段变速、基础音频**。
> Windows / .NET 9 / WinForms + WPF 播放 / FFmpeg 渲染。程序本体不到 2 MB（不含 FFmpeg）。

![LightCut 界面](docs/screenshot.png)

## 为什么是它

剪辑软件越做越重，但大部分时间我们只需要：把几段素材接起来、掐掉不要的头尾、把某段放慢、叠一层画面、调一下音量。

LightCut 就只保留这些：**没有转场库、没有滤镜商店、没有关键帧、没有字幕动画**。打开就能剪，剪完就能导出，工程文件是一个可读的 JSON。

## 功能

| 能力 | 说明 |
| --- | --- |
| 多轨时间线 | 任意添加视频轨 / 音频轨；视频轨从下往上叠加，上层画面覆盖下层，空隙处透出下层或画布底色 |
| 片段裁剪 | 拖动片段左右边缘修改入点 / 出点（`InPoint` / `OutPoint`），不改变源文件 |
| 片段变速 | 0.25× – 4×，视频用 `setpts`、音频用 `atempo` 串联，**变速不变调** |
| 基础音频 | 音量 0–100%、淡入 / 淡出 0–10 秒、整段静音、统一混音为 48 kHz 立体声 |
| 代理预览 | 一键把整条时间线渲染成 480p 低清代理，WPF `MediaElement` 播放，可拖动定位 |
| 导出 | H.264（libx264 / veryfast / CRF 20）+ AAC 192k，`+faststart`，带进度与取消 |
| 工程文件 | `.lcproj`（JSON，可读可手改），支持撤销 / 重做 |
| 稳定性 | 未处理异常写入 `%LOCALAPPDATA%\LightCut\ui-error.log`，不弹系统崩溃框 |

## 快速开始

### 方式一：安装包（推荐）

到 [Releases](https://github.com/MYY114/LightCut/releases) 下载 `LightCut-1.0.0-Setup.exe`（约 2.5 MB），双击安装：

- 默认装进当前用户目录，不需要管理员权限，也不会污染系统盘
- 自动创建开始菜单与桌面快捷方式，之后可在「设置 → 应用」里正常卸载
- 安装时会检测 .NET 9 桌面运行时，缺了会提示并打开微软官方下载页

![安装向导](docs/installer.png)

### 方式二：免安装压缩包

下载 `LightCut-1.0.0-win-x64.zip`，解压后直接双击 `LightCut.exe`。

### 方式三：自己构建

```powershell
.\build.ps1                 # 发布到 dist\LightCut-1.0.0-win-x64\
.\dist\LightCut-1.0.0-win-x64\LightCut.exe
```

需要 **.NET 9 Desktop Runtime**（开发机装 SDK 即可）。想做成绿色包、目标机器不用装运行时：

```powershell
.\build.ps1 -SelfContained   # 体积约 150 MB
```

### 从源码跑

```powershell
dotnet build src\LightCut\LightCut.csproj -c Release
dotnet run --project src\LightCut\LightCut.csproj
```

### 打安装包

```powershell
.\installer\build-installer.ps1              # 先发布，再编译 setup
.\installer\build-installer.ps1 -SkipPublish # 直接用已有 dist 编译
```

需要 Inno Setup 6（`winget install JRSoftware.InnoSetup`）。产物在 `dist\LightCut-1.0.0-Setup.exe`。

也可以直接把工程文件当参数传进去：

```powershell
LightCut.exe D:\剪辑\demo.lcproj
```

### 关于 FFmpeg

程序不捆绑 FFmpeg。首次启动会检测以下位置，找不到就弹窗自动下载：

1. `%LOCALAPPDATA%\LightCut\bin\ffmpeg.exe`
2. 程序目录下的 `bin\`、`tools\`
3. 系统 `PATH`

下载源按「GitHub 官方构建 → npmmirror 镜像」顺序尝试，单个源 150 秒超时后自动切换，国内网络一般 1 分钟内完成（两个包合计约 56 MB，解压后约 160 MB）。

公司网络完全下不动时，也可以手动把 `ffmpeg.exe` 和 `ffprobe.exe` 放进 `%LOCALAPPDATA%\LightCut\bin\`，重启即可。

## 怎么剪

1. **导入素材**：点「导入素材」，或把文件直接拖进左侧素材库（支持 mp4 / mov / mkv / webm / m4a / mp3 / wav 等 FFmpeg 能解的东西）。
2. **铺到时间线**：从素材库把条目拖到某条轨道上；同一条轨道内不允许重叠，落点会自动找空位。
3. **裁剪**：拖动片段左右边缘的把手。片段时长 = `(出点 - 入点) / 速度`，裁完即时更新。
4. **变速**：选中片段，在右侧属性面板改「速度」，或点 `0.5× / 1× / 2×` 快捷键；范围 0.25–4。
5. **音频**：拖属性面板的「音量」滑条（0–100%），填淡入 / 淡出秒数；整段静音把音量拉到 0 即可（时间线上会显示 🔇）。
6. **叠加**：加一条视频轨，把素材放到上层，它就盖住下层；想露出下层，就让上层留空。
7. **预览**：点预览区的「生成预览」，等进度跑完自动加载，空格播放 / 暂停，拖进度条定位。改动之后预览会标记为「已过期」，重新生成即可。
8. **导出**：右上角「导出视频」，选路径和分辨率，跑完直接得到 MP4。

### 快捷键

| 按键 | 作用 |
| --- | --- |
| `Space` | 播放 / 暂停代理预览 |
| `S` | 在播放头位置分割选中片段 |
| `Delete` | 删除选中片段 |
| `Ctrl + Z` / `Ctrl + Y` | 撤销 / 重做 |
| `Ctrl + N` / `Ctrl + O` / `Ctrl + S` | 新建 / 打开 / 保存工程 |
| `Ctrl + I` | 导入素材 |
| `Ctrl + E` | 导出视频 |
| `Ctrl + 滚轮` | 以鼠标位置为锚点缩放时间线（12–400 px/s） |
| 滚轮 | 横向滚动时间线 |
| 拖拽 + 吸附 | 移动片段时自动吸附到播放头、片段边缘、0 秒 |

## 命令行

GUI 之外保留了一套 CLI，方便批处理和自检（WinExe 附加控制台不稳定，建议加 `--log` 读日志）：

```powershell
LightCut.exe --export <工程.lcproj> --out <输出.mp4> [--preview] [--height 480] [--log run.log]
LightCut.exe --probe <媒体文件> --log probe.log
LightCut.exe --dumpgraph <工程.lcproj> [--out graph.txt]     # 打印完整 filter_complex
LightCut.exe --selftest [--dir <工作目录>]                     # 合成素材 + 渲染 + 抽帧校验
LightCut.exe --playtest <视频文件>                             # 验证 WPF 播放链路
LightCut.exe --ffmpeg                                          # 显示 FFmpeg 定位结果
LightCut.exe --version
```

`--selftest` 会自建测试素材（两条不同分辨率 / 帧率的视频 + 一段音频），渲染 9 秒成片，并校验时长、音轨、代理分辨率，适合改完渲染代码后快速回归。

## 实现要点

- **渲染**：整条时间线一次 `filter_complex` 搞定。输入 0 是 `lavfi` 纯色画布（长度 = 工程总时长），每个片段一个 `-i`。
  - 视频链：`trim → setpts=(PTS-STARTPTS)/speed → fps → scale(保持比例) → pad(画布色) → setsar=1 → format=yuv420p → settb=1/90000 → setpts=PTS+offset`
  - 音频链：`atrim → asetpts → atempo(串联) → volume → afade in/out → aformat(48k/stereo/fltp) → adelay(ms)`
  - 合成：视频逐层 `overlay`（上层盖下层），音频 `amix(normalize=0)` 混音。偏移量用 1/90000 时基的 tick 计算，避免 `TB` 变量在不同滤镜里的取值差异。
- **预览**：复用同一套渲染管线，`height=480` 输出代理到 `%LOCALAPPDATA%\LightCut\previews\p_<hash>.mp4`；WPF `MediaElement` 通过 `ElementHost` 嵌进 WinForms。
- **缩略图**：后台单线程队列，`ffmpeg -ss <入点> -frames:v 1 -f image2pipe` 抓帧，内存缓存；时间线按片段高度铺成胶片条。
- **FFmpeg 定位**：`settings.json` → `%LOCALAPPDATA%\LightCut\bin` → 程序目录 → PATH，逐级回退。
- **进度**：解析 `ffmpeg -progress pipe:1` 的 `out_time_us`，先写 `.part.mp4`，成功后原子替换目标文件，失败不留半成品。

## 目录结构

```
LightCut/
├─ src/LightCut/
│  ├─ Core/            # 模型、工程 IO、FFmpeg 定位、探测、滤镜图、渲染、缩略图、崩溃日志
│  ├─ UI/              # 主题、时间线、预览、素材库、属性面板、主窗体、自定义滚动条
│  ├─ UI/Dialogs/      # 工程设置、FFmpeg 安装、导出、进度
│  ├─ Assets/          # 应用图标
│  ├─ Cli/             # 命令行入口与自检
│  ├─ Program.cs
│  └─ LightCut.csproj
├─ installer/          # Inno Setup 脚本、中文语言包、打包脚本
├─ docs/               # 截图
├─ build.ps1           # 一键发布（可选 self-contained / 打包 zip）
├─ README.md
├─ ABOUT.md            # 仓库简介（可直接贴 GitHub About）
├─ LICENSE
└─ .gitignore
```

## 已知边界

- 只支持 Windows（WinForms + WPF）。
- 刻意不做转场、滤镜、字幕、关键帧、画中画动画——这些会让项目迅速变重。
- 代理预览固定 480p，预览里看到的清晰度和成片无关。
- 音频统一重采样到 48 kHz 立体声；多轨混音不做自动增益（`normalize=0`，叠加多轨时请自行控制音量）。
- 导出为单进程 FFmpeg，长工程会吃满 CPU，属正常现象。
- UI 只做了浅色标题栏 + 深色工作区，未适配高 DPI 缩放的非整数比例（100% / 150% 下正常）。

## 常见问题

**双击没反应 / 提示缺少 .NET？**
装 [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0)，或用 `.\build.ps1 -SelfContained` 打自带运行时的包。

**FFmpeg 下载卡住？**
程序会在 150 秒后自动切镜像；仍失败就手动放 `ffmpeg.exe`、`ffprobe.exe` 到 `%LOCALAPPDATA%\LightCut\bin\`。

**预览很糊？**
代理就是 480p，为了拖动跟手。导出仍是工程分辨率。

**导出比源文件还大？**
默认 CRF 20 偏质量优先。要更小可以改 `RenderOptions.Crf`（代码里）或后续加导出档位。

**时间线拖不动？**
同轨不允许重叠；拖到已被占用的区间会被拒绝并回到原位，换条轨道或先挪开邻居。

## License

MIT，见 [LICENSE](LICENSE)。
