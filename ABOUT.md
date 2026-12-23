# LightCut · 轻剪

**一个只做剪辑核心四件事的本地视频剪辑器：多轨拼接、片段裁剪、片段变速、基础音频。**

给「不想为了剪三分钟视频装一个 2 GB 软件」的人。

## 一句话卖点

- 打开就剪，不登录、不联网、不上传素材
- 程序本体 < 2 MB，FFmpeg 可手动指定或按需下载
- 工程文件是 JSON，能读能改能 diff
- 渲染管线透明：`--dumpgraph` 直接把完整 filter_complex 打出来

## 功能清单

多轨时间线 · 片段入出点裁剪 · 0.25×–4× 变速（不变调）· 多轨视频叠加 · 音频混音 / 音量 / 淡入淡出 / 静音 · 单帧定位和 480p 代理预览 · H.264 + AAC 导出 · 撤销重做 · 崩溃日志

## 技术栈

`.NET 9` · `WinForms` · `WPF MediaElement`（预览）· `FFmpeg`（渲染 / 探测 / 抓帧）

## GitHub About 建议文案

> 轻量本地视频剪辑器：多轨、裁剪、变速、混音，只做剪辑该做的事。Windows / .NET 9 / FFmpeg。

## Topics 建议

`video-editor` `ffmpeg` `winforms` `dotnet` `csharp` `lightweight` `non-linear-editing` `windows-desktop`
