# 基础图片查看器（WPF · .NET 8 · 可插件化解码器）—— v1.0 设计文档归档

> 本文件是 1.0 版 README 的原样归档，保留其中更详细的契约与插件规则说明（优先级/回退/隔离约定）。当前实现已到 1.1.0，功能与验收口径以仓库根 `README.md` 和 `HANDOVER.md` 为准。

---

一个轻量、纯 Windows 原生实现的图片查看器。全部解码走 **WIC（Windows Imaging Component）**，像素统一为 **Bgra32**，不引入任何第三方图像库；解码器本身做成**插件契约**，第三方格式放进 `plugins` 目录即可直接接入，无需改主程序、无需重新编译。

---

## 1. 工程结构

```
ImageViewer.sln
├─ src/ImageViewer.DecoderContracts/     契约程序集（插件唯一需要引用的东西）
│    ├─ DecoderPluginApi.cs             契约版本（CurrentVersion = 1）
│    ├─ DecoderInfo.cs                  解码器自描述：Id / 显示名 / 优先级 / 扩展名 / ApiVersion
│    ├─ ImageMeta.cs                    元信息：尺寸、DPI、像素格式、EXIF
│    ├─ IImageDecoder.cs                契约接口 + DecodedImage（位图 + 元信息 + 产出它的解码器）
│    └─ DecoderBase.cs                  基类：默认按扩展名匹配、默认缩略图实现
│
├─ src/ImageViewer/                     应用（WPF net8.0-windows，MVVM 四层）
│    ├─ Services/DecoderRegistry.cs     解码器注册表（IDecoderHost）+ 优先级 + 失败回退
│    ├─ Services/PluginLoader.cs        扫描目录、反射实例化、容错加载
│    ├─ Services/FormatCatalog.cs       支持格式的唯一来源（对话框/扫描/拖放校验）
│    ├─ Services/WicImageDecoder.cs     内置解码器（DecoderBase 子类，优先级 100）
│    ├─ Services/LruImageCache.cs       LRU 位图缓存（8 张 / 512MB）+ 相邻预加载
│    ├─ Services/DirectoryScanner.cs    目录扫描 + 自然排序
│    ├─ ViewModels/MainViewModel.cs     打开/导航/缩放/幻灯片/信息面板
│    └─ Views/MainWindow.xaml(.cs)      界面、快捷键、拖放、右键菜单
│
└─ src/plugins/PxvDecoder/              示例插件（.pxv 文本格式）
     ├─ PxvImageDecoder.cs              DecoderBase 实现，仅 1 个文件
     └─ samples/sample.pxv              可直接拖进查看器验证
```

依赖方向是单向的：`应用 → 契约 ← 插件`。插件只认识契约，不认识主程序，因此契约版本稳定时插件永不因主程序升级而失效。

---

## 2. 插件怎么“直接接入”

### 2.1 放置位置

主程序启动时按顺序扫描两个目录（不存在则跳过）：

| 顺序 | 目录 | 用途 |
|---|---|---|
| 1 | `<exe 所在目录>\plugins` | 随程序分发的内置插件 |
| 2 | `%LOCALAPPDATA%\ImageViewer\plugins` | 用户自己安装的插件，升级程序不会覆盖 |

把插件 `*.dll` 丢进任一目录，**重启查看器**即生效：

- 新扩展名自动进入“打开文件”对话框过滤器；
- 新扩展名自动参与目录扫描与左右翻页序列；
- 新扩展名自动接受拖放（拖入即打开）；
- 信息面板会显示“解码器：xxx（id，优先级 n）”。

无需注册表、无需配置文件、无需改主程序代码。

### 2.2 写一个插件（最小三步）

```csharp
// 1) 新建 class library，引用 ImageViewer.DecoderContracts
// 2) 继承 DecoderBase，实现 Info / ProbeAsync / DecodeAsync
public sealed class MyDecoder : DecoderBase
{
    public override DecoderInfo Info { get; } = new DecoderInfo("my.fmt", "我的格式解码器", 300, ".myf", ".fmt");

    public override Task<ImageMeta> ProbeAsync(string path, CancellationToken ct) { /* 只读文件头 */ }

    public override Task<DecodedImage> DecodeAsync(string path, int? targetWidth, CancellationToken ct)
        { /* 返回 DecodedImage(bitmap, meta, isDownsampled, Info) */ }
}
// 3) 编译出的 dll 放进 plugins 目录
```

约定（主程序依赖这些约定保证显示正确）：

- 返回的位图请 `Freeze()`，像素格式用 `Bgra32`（`Bgr32` 也可）；
- 若格式自带方向信息，请在解码器内部就旋转好，并填 `ImageMeta.Orientation`；
- `targetWidth` 非空表示“只要这个宽度”，能降采样就降采样（大图省内存），并在 `DecodedImage.IsDownsampled` 里如实标记；
- 契约版本 `DecoderInfo.ApiVersion` 默认等于 `DecoderPluginApi.CurrentVersion`，不要手改成别的值，否则会被拒绝加载。

### 2.3 优先级与回退规则

| 规则 | 说明 |
|---|---|
| 优先级降序 | 数值大的先尝试。内置 WIC 解码器为 `100`，插件给 `>100` 即可覆盖个别扩展名 |
| 同优先级 | 后注册者优先（用户目录插件晚于程序目录插件加载），便于“我的插件盖过内置” |
| 失败自动回退 | `CanDecode` / `Probe` / `Decode` 任一阶段抛异常或返回空，注册表会自动换下一个候选解码器，并写日志 |
| 隔离 | 单个插件加载失败、实例化失败、类型加载失败都只影响它自己，内置功能不受影响 |
| 缩略图失败 | 只显示占位，不影响主图与导航 |

`Id` 必须全局唯一（重复会被拒绝注册）；`Extensions` 支持 `"*"`，表示“由 `CanDecode` 自行按文件头判定”。

### 2.4 示例插件（.pxv）

`src/plugins/PxvDecoder` 是一个完整可编译的示例，演示：

- 文本格式解析（`PXV1` + `宽 高` + `宽*高` 个 `RRGGBB`）；
- 用 `WriteableBitmap` 直接构造 `Bgra32` 位图；
- 按 `targetWidth` 做最近邻降采样（缩略图与大图共用一条路径）。

`src/plugins/PxvDecoder/samples/sample.pxv`（128×96 渐变+亮斑）可直接拖进查看器验证；把 `PxvDecoder.dll` 删掉后同一个文件会提示“没有可用的解码器”，放回去又能打开——这正好说明“解码能力完全由插件目录决定”。

### 2.5 安全提示

插件在**主程序进程内**运行，权限等同于主程序（可读写文件、可联网）。只应放置可信来源的插件；不要从不受控的目录加载。加载失败/被拒绝的原因都会写入 `%LOCALAPPDATA%\ImageViewer\logs\app.log`，启动时如有失败会用顶部 Toast 提示。

---

## 3. 构建与运行

环境要求：Windows 10 1809+ / Windows 11，**.NET 8 SDK**（本机 `dotnet.exe` 位于 `C:\Program Files\dotnet\dotnet.exe`，可能不在 PATH）。

```powershell
# 编译全部（应用 + 契约 + 示例插件）
& "C:\Program Files\dotnet\dotnet.exe" build .\ImageViewer.sln -c Release

# 运行
& "C:\Program Files\dotnet\dotnet.exe" run --project .\src\ImageViewer\ImageViewer.csproj -c Release

# 发布单目录可拷贝版本
& "C:\Program Files\dotnet\dotnet.exe" publish .\src\ImageViewer\ImageViewer.csproj -c Release -r win-x64 --self-contained false
```

或直接跑根目录脚本，它会编译并把示例插件复制到 `plugins` 目录：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

示例插件单独构建：

```powershell
& "C:\Program Files\dotnet\dotnet.exe" build .\src\plugins\PxvDecoder\PxvDecoder.csproj -c Release
# 产物：src\plugins\PxvDecoder\bin\Release\net8.0-windows\PxvDecoder.dll
# 复制到：src\ImageViewer\bin\Release\net8.0-windows\plugins\
```

---

## 4. 功能清单

打开与浏览

- 打开按钮 / Ctrl+O / 拖放文件 / 命令行参数 / 双击关联（`ImageViewer.exe <文件>`）
- 以当前文件所在目录为浏览序列，自然排序（`1.jpg, 2.jpg, 10.jpg`），首尾循环
- 左右方向键、滚轮翻页（Ctrl+滚轮）、缩略图栏点击跳转（3 并发异步生成）

显示与变换

- 适应窗口 / 1:1 / 滚轮以光标为锚点缩放（10%–1600%）/ 拖拽平移
- 双击切换“适应窗口 ↔ 1:1”
- 左右旋转 90°、水平镜像（仅视图，不改原文件）
- 幻灯片 2/3/5/8/10 秒可选，F11 全屏，Esc 退出

信息与性能

- 信息面板：尺寸、原始尺寸（EXIF 方向校正）、格式、像素格式、DPI、文件大小、修改时间、EXIF 相机/型号/拍摄时间/暴光/ISO、**解码器**
- >24MP 的图先按 4096px 降采样显示，信息面板明确标注
- LRU 缓存 8 张 / 512MB，相邻 ±1 预加载，同图并发只解码一次
- 解码异常隔离（单张失败不影响浏览），OOM 时自动清缓存重试
- 缺编解码器格式（heic/heif/webp/avif/jxl/jp2）给出“安装扩展”提示

状态与会话

- 窗口位置/大小/最大化、背景色（黑/深灰/白）、面板与缩略图栏开关、幻灯片间隔持久化到 `%LOCALAPPDATA%\ImageViewer\settings.json`
- 日志 `%LOCALAPPDATA%\ImageViewer\logs\app.log`，2MB 轮转
- PerMonitorV2 DPI、深色标题栏、右键菜单（复制路径 / 资源管理器定位 / 背景色 / 解码器列表）

---

## 5. 快捷键

| 键 | 功能 | 键 | 功能 |
|---|---|---|---|
| Ctrl+O | 打开 | ← / → | 上一张 / 下一张 |
| + / - | 放大 / 缩小 | Ctrl+0 | 适应窗口 |
| Ctrl+1 | 1:1 | 双击 | 适应窗口 ↔ 1:1 |
| L / R | 左转 / 右转 | M | 水平镜像 |
| Space | 幻灯片开关 | F11 | 全屏 |
| I | 信息面板 | T | 缩略图栏 |
| Esc | 退出全屏 | 右键 | 复制路径等 |

---

## 6. 已知边界

- 不做编辑、批量处理、云同步、人脸识别（与需求报告边界一致）。
- HEIF/WebP/AVIF 依赖系统扩展或插件；MVP 不内置这类编解码器。
- 插件为进程内加载，无沙箱隔离（见 2.5）。
- 契约版本升级（`DecoderPluginApi.CurrentVersion` 变更）后旧插件会被拒绝加载并写日志，需插件作者重新编译。

## 7. 验证状态（v1.0 时期）

- 三个工程（应用 / 契约 / 示例插件）已用 Roslyn `csc` 针对 .NET 8 + WPF 引用程序集做交叉类型编译：**0 error / 0 warning**。
- XAML 良构、`x:Name` 字段与事件处理器一一对应已校验。
- 未在 Windows 真机上 `dotnet build` + 运行截图验证（构建机当时离线）。
- 备选方案说明：需求报告指定 WinUI 3 + Windows App SDK，但目标机无 Windows SDK / Windows App SDK / 管理员权限，故改用 WPF(.NET 8)；WPF 的 `BitmapDecoder` 就是 WIC 封装，满足“解码走 WIC、不引第三方库”的关键决策，`Services/Models/ViewModels` 均可平移到 WinUI 3。
