# LightCut · 轻剪

> 一个只做剪辑核心几件事的本地视频剪辑器：**多轨拼接、片段裁剪、片段变速、基础音频**。
> Windows / .NET 9 / WinForms + WPF 播放 / FFmpeg 渲染。程序本体不到 2 MB（不含 FFmpeg 和 .NET 运行时）。

![LightCut 界面](docs/screenshot.png)

## v1.1.0 更新

- 单击时间标尺就能查看当前位置的画面。左右方向键按工程帧率移动一帧，空格生成并播放连续预览。
- 素材在后台导入。预览生成可以取消，修改时间线或切换工程会使旧任务失效。
- 新增撤销、重做按钮和工程另存为。修复片段外分割、同轨裁剪越界、无效操作丢失重做记录。
- 导出前显示目标尺寸和帧率。自动避开重名文件，手动覆盖前再次确认，禁止覆盖时间线引用的源素材。
- 沿用 v1.0.0 工程格式。可用「设置 → 工程另存为」保留原工程副本。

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
| 导出 | H.264（画质优先 / 标准 / 小体积）+ 可选 AAC 192k，显示进度、速度和预计剩余时间，支持取消 |
| 工程文件 | `.lcproj`（JSON，可读可手改），支持撤销 / 重做 |
| 稳定性 | 未处理异常写入 `%LOCALAPPDATA%\LightCut\ui-error.log`，不弹系统崩溃框 |

## 快速开始

### 方式一：安装包（推荐）

下载 [LightCut-1.1.0-Setup.exe](https://github.com/MYY114/LightCut/releases/download/v1.1.0/LightCut-1.1.0-Setup.exe)（约 2.4 MB），双击安装：

- 默认安装到当前用户目录，不需要管理员权限
- 自动创建开始菜单与桌面快捷方式，之后可在「设置 → 应用」里正常卸载
- 安装时会检测 .NET 9 桌面运行时，缺了会提示并打开微软官方下载页

![安装向导](docs/installer.png)

### 方式二：免安装压缩包

下载 [LightCut-1.1.0-win-x64.zip](https://github.com/MYY114/LightCut/releases/download/v1.1.0/LightCut-1.1.0-win-x64.zip)，解压后直接双击 `LightCut.exe`。

### 方式三：自己构建

```powershell
.\build.ps1                 # 发布到 dist\LightCut-1.1.0-win-x64\
.\dist\LightCut-1.1.0-win-x64\LightCut.exe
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

需要 Inno Setup 6（`winget install JRSoftware.InnoSetup`）。产物在 `dist\LightCut-1.1.0-Setup.exe`。

也可以直接把工程文件当参数传进去：

```powershell
LightCut.exe D:\剪辑\demo.lcproj
```

### 关于 FFmpeg

程序不捆绑 FFmpeg。首次导入、预览或导出时，如果找不到 FFmpeg，点「设置 → FFmpeg 设置」下载或手动选择。请让 `ffmpeg.exe` 和 `ffprobe.exe` 放在同一目录。

1. 环境变量 `LIGHTCUT_FFMPEG` 指向的可执行文件
2. 在设置中手动指定的路径
3. 程序目录下的 `bin\`、`tools\`
4. `%LOCALAPPDATA%\LightCut\bin\`
5. 系统 `PATH`

自动下载会先尝试 BtbN 的 GitHub 构建，再尝试 npmmirror 镜像，每个源最多等待 150 秒。下载体积和时间随来源及网络而异。

如果下载失败，也可以手动把 `ffmpeg.exe` 和 `ffprobe.exe` 放进 `%LOCALAPPDATA%\LightCut\bin\`，重启即可。

## 怎么剪

1. **导入素材**：点「导入素材」，或把文件直接拖进左侧素材库（支持 mp4 / mov / mkv / webm / m4a / mp3 / wav 等 FFmpeg 能解的东西）。
2. **铺到时间线**：双击素材、选中后按 Enter，或把条目拖到轨道上。同一条轨道内不允许重叠，落点会自动找空位。
3. **裁剪**：拖动片段左右边缘的把手。片段时长 = `(出点 - 入点) / 速度`，裁剪时会在同轨相邻片段处停止。
4. **变速**：选中片段，在右侧属性面板改「速度」，或点 `0.5× / 1× / 2×` 快捷键；范围 0.25–4。
5. **音频**：拖属性面板的「音量」滑条（0–100%），填淡入 / 淡出秒数；整段静音把音量拉到 0 即可（时间线上会显示 🔇）。
6. **叠加**：加一条视频轨，把素材放到上层，它就盖住下层；想露出下层，就让上层留空。
7. **预览**：在标尺上定位会抽取最上层视频的当前帧。按空格生成并播放连续代理，或点「生成预览」只生成不播放。拖动下方进度条和时间线播放头可以相互定位。
8. **导出**：点右上角「导出视频」，确认目标文件、分辨率、帧率和画质。竖屏项目按短边选择规格，例如 9:16 的 720p 输出为 720×1280。导出完成后可直接打开所在文件夹。

### 快捷键

| 按键 | 作用 |
| --- | --- |
| `Space` | 生成并播放 / 暂停预览 |
| `←` / `→` | 按工程帧率后退 / 前进一帧 |
| `Home` / `End` | 定位到工程开头 / 结尾 |
| `Ctrl + D` | 复制片段 |
| `Ctrl + Shift + S` | 工程另存为 |
| `S` | 在播放头位置分割选中片段 |
| `Delete` | 删除选中片段。焦点在素材库时只移除素材条目 |
| `Ctrl + Z` / `Ctrl + Y` | 撤销 / 重做 |
| `Ctrl + N` / `Ctrl + O` / `Ctrl + S` | 新建 / 打开 / 保存工程 |
| `Ctrl + I` | 导入素材 |
| `Ctrl + E` | 导出视频 |
| `Ctrl + 滚轮` | 以鼠标位置为锚点缩放时间线（长项目可缩放到全览） |
| 滚轮 / `Shift + 滚轮` | 横向滚动时间线 / 纵向滚动轨道 |
| 拖拽 + 吸附 | 移动片段时自动吸附到播放头、片段边缘、0 秒 |

## 命令行

GUI 之外保留了一套 CLI，方便批处理和自检（WinExe 附加控制台不稳定，建议加 `--log` 读日志）：

```powershell
LightCut.exe --export <工程.lcproj> --out <输出.mp4> [--preview] [--height 480] [--log run.log]
LightCut.exe --probe <媒体文件> --log probe.log
LightCut.exe --dumpgraph <工程.lcproj> [--out graph.txt]     # 打印完整 filter_complex
LightCut.exe --selftest [--dir <工作目录>]                     # 合成素材 + 渲染 + 输出规格校验
LightCut.exe --playtest <视频文件>                             # 验证 WPF 播放链路
LightCut.exe --ffmpeg                                          # 显示 FFmpeg 定位结果
LightCut.exe --version
```

`--selftest` 会自建测试素材（两条不同分辨率 / 帧率的视频 + 一段音频），渲染 9 秒成片，并校验时长、音轨、代理分辨率，适合改完渲染代码后快速回归。

### 回归测试

在 Windows 和 .NET 9 SDK 环境运行，测试工程不依赖第三方测试框架。第一条命令检查工程读写、时间线、撤销、属性面板与导出规格。后两条命令用 FFmpeg 生成测试视频，再运行包含单帧定位、取消和文件保护的完整检查。

```powershell
dotnet run --project tests/LightCut.Tests -c Release
dotnet run --project src/LightCut -c Release -- --selftest --dir .tools/selftest
dotnet run --project tests/LightCut.Tests -c Release -- .tools/selftest/clip-a.mp4
```

## 实现要点

- **渲染**：整条时间线一次 `filter_complex` 搞定。输入 0 是 `lavfi` 纯色画布（长度 = 工程总时长），每个片段一个 `-i`。
  - 视频链：`trim → setpts=(PTS-STARTPTS)/speed → fps → scale(保持比例) → pad(画布色) → setsar=1 → format=yuv420p → settb=1/90000 → setpts=PTS+offset`
  - 音频链：`atrim → asetpts → atempo(串联) → volume → afade in/out → aformat(48k/stereo/fltp) → adelay(ms)`
  - 合成：视频逐层 `overlay`（上层盖下层），音频 `amix(normalize=0)` 混音。偏移量用 1/90000 时基的 tick 计算，避免 `TB` 变量在不同滤镜里的取值差异。
- **预览**：复用同一套渲染管线，`height=480` 输出代理到 `%LOCALAPPDATA%\LightCut\previews\p_<hash>.mp4`；WPF `MediaElement` 通过 `ElementHost` 嵌进 WinForms。
- **缩略图**：后台单线程队列，`ffmpeg -ss <入点> -frames:v 1 -f image2pipe` 抓帧，内存缓存；时间线按片段高度铺成胶片条。
- **FFmpeg 定位**：`settings.json` → `%LOCALAPPDATA%\LightCut\bin` → 程序目录 → PATH，逐级回退。
- **进度**：解析 `ffmpeg -progress pipe:1` 的 `out_time_us`，先在目标目录写入独立的临时文件，成功后再替换目标文件。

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
- 单帧定位用于参考剪切点。连续预览会生成最高 480p 的代理视频，导出时重新读取源素材。
- 音频统一重采样到 48 kHz 立体声；多轨混音不做自动增益（`normalize=0`，叠加多轨时请自行控制音量）。
- 导出为单进程 FFmpeg，长工程会吃满 CPU，属正常现象。
- 工作区最小窗口为 1024×660。部分控件使用固定像素尺寸，高 DPI 和多屏缩放下可能需要放大窗口。

## 常见问题

**双击没反应 / 提示缺少 .NET？**
装 [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0)，或用 `.\build.ps1 -SelfContained` 打自带运行时的包。

**FFmpeg 下载卡住？**
程序会在 150 秒后自动切镜像；仍失败就手动放 `ffmpeg.exe`、`ffprobe.exe` 到 `%LOCALAPPDATA%\LightCut\bin\`。

**预览很糊？**
连续播放使用最高 480p 的代理文件。正式导出直接读取源素材，按导出窗口中显示的尺寸生成。

**导出比源文件还大？**
界面默认使用「标准」（CRF 22）。选择「小体积」（CRF 26）可以进一步减小文件，选择「高」（CRF 18）则优先保留细节。命令行正式导出使用 CRF 20。

**时间线拖不动？**
移动片段会顺延到下一个空位，拖动边缘会停在相邻片段处。调整起点或变速后如有重叠，会保留原值并在底部说明原因。

## License

MIT，见 [LICENSE](LICENSE)。
