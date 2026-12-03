# 基础图片查看器（Windows / WPF / .NET 8）

一个轻量、启动快、能自己“长”格式的 Windows 图片查看器。应用本体只依赖 WPF 自带的 WIC 解码链路，不引任何第三方图像库；其他格式（HEIF/WebP/RAW/自定义）全部通过**插件**在运行时接入，不改主程序一行代码。

方案来自《基础 Windows 图片查看器-分析报告》，目标环境为无 Windows SDK / 无管理员权限的普通 Windows 10 办公机，因此技术选型从 WinUI 3 回落为 **WinUI 3 同族的 WPF（.NET 8）**：WPF 的 `BitmapDecoder` 就是 WIC 的官方封装，报告里“解码走 WIC”这一关键决策不变，同时免去 App SDK 运行包安装。

## 特性

- **插件化解码器**：扫描 `plugins` 目录下 `*.dll`，反射实例化 `IImageDecoder`；按扩展名索引 + `*` 通配桶，优先级降序、同优先级后注册优先，失败自动回退。
- **格式集随插件自动扩张**：打开对话框过滤器、目录扫描、拖放校验都从注册表实时生成，新格式不需要改 UI。
- **快速浏览**：目录内上一张/下一张、缩略图条（按离当前图距离双向排队批量加载）、LRU 位图缓存、预解码下一张。
- **可观测**：解码失败原因常驻视口中央；`D` 键或右键菜单随时查看“当前文件由谁解码 / 一共几个解码器 / 支持多少种扩展名 / 哪些插件加载失败”。
- **交互手感**：滚轮以鼠标为锚点缩放、拖拽平移、双击在适应窗口与实际大小间切换；缩放/平移期间降为线性采样，停顿后恢复高质量；小图强制居中、大图不留空白边。
- **真机细节**：按显示器物理分辨率纠正 DPI 缩放下的窗口尺寸（解决 150% 缩放下“记忆尺寸超出屏幕”），最大化/还原后复核布局；预览解码宽度跟视口走（1024–4096），大图不再固定按 4096 宽解码。

## 快速开始

环境要求：Windows 10/11 + .NET 8 SDK（运行已发布的包只需 .NET 8 Desktop Runtime）。

```powershell
# 构建 + 把示例插件拷到 exe 旁的 plugins 目录
powershell -ExecutionPolicy Bypass -File .\build.ps1

# 直接跑
dotnet run --project .\src\ImageViewer\ImageViewer.csproj -c Release

# 发布
 dotnet publish .\src\ImageViewer\ImageViewer.csproj -c Release -r win-x64 --self-contained false -o .\dist\ImageViewer
```

验证插件：先生成示例文件，再把它拖进窗口。

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\make-sample-pxv.ps1 -Width 160 -Height 120
# 产物：src\plugins\PxvDecoder\samples\sample.pxv
```

窗口右侧信息面板应显示「解码器：示例 PXV 解码器（sample.pxv，优先级 300）」；把 `plugins\PxvDecoder.dll` 移走再打开同一个文件，应提示“不支持的图片格式”。

## 写一个解码器插件

插件是一个普通类库：引用 `ImageViewer.DecoderContracts`（并设 `Private=false`，契约 DLL 由主程序提供），实现 `IImageDecoder`，默认基类 `DecoderBase` 已经给了合理的默认行为。

```csharp
public sealed class MyDecoder : DecoderBase
{
    public override DecoderInfo Info { get; } =
        new DecoderInfo("my.format", "我的解码器", 200, ".abc", ".abd");

    public override Task<ImageMeta> ProbeAsync(string path, CancellationToken ct) { ... }

    public override Task<DecodedImage> DecodeAsync(
        string path, int? targetWidth, CancellationToken ct) { ... }
}
```

几点约定：

1. `Id` 全局唯一，建议 `vendor.format` 形式；`Priority` 越大越先尝试，同一扩展名被多个插件声明时按此回退。
2. 返回的 `BitmapSource` 要 `Freeze()`，否则跳线程会抛异常。
3. `targetWidth` 是视图根据视口算出的“够用就行”解码宽度，大图请按它降采样，不要无条件全尺寸解码。
4. 把编译好的 DLL 丢进 `plugins`（`exe\plugins` 或 `%LOCALAPPDATA%\ImageViewer\plugins`）重启即生效。

> 安全提示：插件在进程内运行，权限与主程序一致。只放可信程序集，不要从不可信来源加载 DLL。

仓库里的 `src/plugins/PxvDecoder` 是一个可编译的最小示例：`.pxv` 为纯文本像素格式（`PXV1` + 宽高 + w*h 个 `RRGGBB`），9000 行不到 250 行代码，覆盖了“探测元信息 / 按目标宽度降采样 / 出错抛出可读信息”三件事。

## 目录结构

```
ImageViewer.sln
build.ps1                       一键构建 + 部署示例插件
tools/make-sample-pxv.ps1       生成示例 .pxv
src/
  ImageViewer/                  应用（WPF，四层：Models / Services / ViewModels / Views）
    Services/                   DecoderRegistry、PluginLoader、WicImageDecoder、LruImageCache、DirectoryScanner ...
    Views/                      MainWindow.xaml + 3 个 partial（Interaction / Commands）
  ImageViewer.DecoderContracts/ 插件契约（IImageDecoder、DecoderBase、ImageMeta、DecodedImage）
  plugins/PxvDecoder/           示例解码器插件
```

## 快捷键

| 按键 | 作用 |
| --- | --- |
| `←` `→` / `PageUp` `PageDown` | 上一张 / 下一张 |
| `+` `-` | 放大 / 缩小 |
| `0` | 适应窗口 |
| `1` | 实际大小（100%） |
| `F11` / `Esc` | 全屏 / 退出全屏 |
| `D` | 查看解码器摘要 |
| `Ctrl+O` | 打开文件夹或文件 |
| 滚轮 / 拖拽 / 双击 | 以鼠标为中心缩放 / 平移 / 切换适应窗口 |

## 已验证

- `dotnet build` / `dotnet publish`：0 警告 0 错误。
- 插件链路：日志确认“已注册解码器：WIC 内置解码器 (builtin.wic)”“示例 PXV 解码器 (sample.pxv)，优先级 300”“插件加载：…\plugins\PxvDecoder.dll，注册 1 个解码器”；移走 DLL 后同一文件提示“不支持的图片格式”。
- 失败排查：故意构造的错误文件会给出具体原因（如“PXV 像素数据不足：需要 16 个，实际 2 个”），而非笼统的“打不开”。
- 大目录：360 张图目录下缩略图队列首轮加载 320 张，其余按滚动位置补。

## 已知边界

- 不做编辑、批量处理、云同步、人脸识别。
- MVP 不内置 HEIF / WebP 原生支持：它们应当以插件形式出现（或等 WIC 在系统上具备对应解码器）。
- 插件不支持热卸载；加载失败的插件会被记录并通过 `D` 键可见，但不会自动重试。
- 缩略图列表尚未虚拟化，上千张时建议先按目录分组浏览。

## 许可

本仓库未声明开源许可，如需要请补充 LICENSE。
