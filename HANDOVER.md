# 交接文档：基础图片查看器（WPF / .NET 8 / 插件化解码器）

> 本文件是项目唯一副本的入口说明。本地工作区（`D:\WorkFiles\Code\DoubaoCreate`）已按用户要求清理，源码只存在于 GitHub。读完本文就能从零拉起来、能接着往下改、也能定位当年踩过的坑。

- 仓库：https://github.com/alfhbert/DoubaoCreate_WinImageViewer（公开，默认分支 `main`）
- 版本：1.1.0（AssemblyVersion / FileVersion 均 1.1.0.0）
- 状态：在 Windows 10/11 真机完成 `dotnet build` / `publish` / 运行验证，0 警告 0 错误；插件接入、回退、失败提示均实测通过。
- 方案依据：用户提供的《基础 Windows 图片查看器-分析报告》。

---

## 1. 一句话说明它是什么

一个轻量 Windows 图片查看器：内置格式只依赖 WPF 自带的 WIC 解码链路（`BitmapDecoder`），不引任何第三方图像库；其他格式（HEIF/WebP/RAW/自有格式）全部以**插件 DLL** 的形式在运行时接入，主程序不改一行代码就能“长”出新格式。

技术选型与原报告的偏差：报告指定 WinUI 3 + Windows App SDK，但目标机无 Windows SDK、无 Windows App SDK 运行包、无管理员权限，固降为 **WPF(.NET 8)**。关键决策“解码走 WIC、不引第三方库”不变（WPF 的 `BitmapDecoder` 就是 WIC 封装），代价是没有 Mica/亚克力等 WinUI 视觉特效。

---

## 2. 代码地图

```
ImageViewer.sln                    三工程解决方案（应用 / 契约 / 示例插件）
build.ps1                          一键构建 + 把示例插件拷到 exe 旁 plugins\
.gitignore                         bin/obj/dist/pack/.vs/*.user/*.suo
README.md                          仓库首页（特性、构建、插件开发、快捷键、已验证结论）
HANDOVER.md                        本文
tools/make-sample-pxv.ps1          生成示例 .pxv（二进制样例未入仓，靠它重建）
src/
  ImageViewer.DecoderContracts/    插件契约（net8.0-windows + UseWPF，命名空间 ImageViewer.Decoding）
  ImageViewer/                     主程序（MVVM 四层）
    Services/                      解码注册表、插件加载、WIC 解码、缓存、目录扫描、设置、导航
    Models/                        不可变数据模型
    ViewModels/                    MainViewModel（浏览状态机 + 缩略图队列）
    Views/                         MainWindow.xaml + 3 个 partial（交互 / 命令 / 壳）
  plugins/PxvDecoder/              示例解码器插件 + samples/（.pxv 二进制未入仓）
```

### 文件与职责（字节数为权威基准，可用于校验拉下来的副本是否完整）

| 文件 | 字节 | 职责 |
| --- | --- | --- |
| `src/ImageViewer.DecoderContracts/DecoderPluginApi.cs` | 654 | 插件入口约定（版本/工厂接口） |
| `.../IImageDecoder.cs` | 2668 | `ProbeAsync` / `DecodeAsync` / `ThumbnailAsync` 抽象 |
| `.../DecoderBase.cs` | 1872 | 默认基类（缩略图默认走解码后缩放、异常包装） |
| `.../DecoderInfo.cs` | 3414 | Id / DisplayName / Priority / Extensions / Version / Description |
| `.../ImageMeta.cs` | 2033 | 宽高、容器格式、像素格式、DPI、文件大小 |
| `.../ImageViewer.DecoderContracts.csproj` | 534 | 契约工程（`UseWPF=true`，因需返回 `BitmapSource`） |
| `src/ImageViewer/Services/DecoderRegistry.cs` | 12157 | 按扩展名索引 + `*` 通配桶；优先级降序、同优先级后注册优先；Probe/Decode/Thumbnail 逐个回退并写日志 |
| `.../PluginLoader.cs` | 6054 | 扫 `*.dll`、`Assembly.LoadFrom` + 反射实例化、跳过主程序/契约程序集、`ReflectionTypeLoadException` 容错 |
| `.../WicImageDecoder.cs` | 12906 | 内置 `builtin.wic`：WIC 解码 + 按目标宽度降采样 + 元信息 |
| `.../FormatCatalog.cs` | 3926 | 支持集来自注册表：对话框过滤器、目录扫描、拖放校验自动含插件格式 |
| `.../LruImageCache.cs` | 7445 | 位图 LRU 缓存（按字节预算淘汰） |
| `.../DirectoryScanner.cs` | 4864 | 目录扫描 + 自然排序 |
| `.../NavigationService.cs` | 958 | 上一张/下一张游标 |
| `.../SettingsService.cs` | 1971 | `%LOCALAPPDATA%\ImageViewer\settings.json` 读写 |
| `src/ImageViewer/ViewModels/MainViewModel.cs` | 23640 | 浏览状态机、预解码、缩略图双向排队（`ThumbnailBatchLimit=320`）、预览解码宽度注入 |
| `.../ViewModels/ThumbItem.cs` | 1196 | 缩略图条目（异步加载状态） |
| `src/ImageViewer/Views/MainWindow.xaml` | 12546 | 布局：视口 + 右侧信息面板 + 底部缩略图条 + 状态栏 + 右键菜单 |
| `.../MainWindow.xaml.cs` | 21469 | 壳：初始化、空态、Toast、拖放、窗口尺寸/DPI 修正、缩略图事件 |
| `.../MainWindow.Interaction.cs` | 12940 | 缩放/平移/适应窗口/实际大小、采样质量切换、解码器菜单、D 键摘要 |
| `.../MainWindow.Commands.cs` | 20216 | 打开/翻页/全屏/复制路径/删除到回收站/快捷键 |
| `src/ImageViewer/Utilities/*.cs` | 3433 / 1498 / 1251 | 日志（`%LOCALAPPDATA%\ImageViewer\logs\app.log`）、主题跟随、格式化 |
| `src/ImageViewer/Models/*.cs` | 1007 / 930 | `ImageEntry`、`ViewerState` |
| `src/plugins/PxvDecoder/PxvImageDecoder.cs` | 9201 | 示例插件：`PXV1` + 宽高 + w*h 个 RRGGBB 文本；支持按目标宽度降采样 |
| `src/plugins/PxvDecoder/PxvDecoder.csproj` | 931 | `Private=false` 引用契约，避免版本冲突 |

> 代码后置原本是一个 52KB 的 `MainWindow.xaml.cs`，为绕开 GitHub MCP 单次推送体积限制才按“节标题”机械切分为三个 partial。切分是零改代码的，但后续改动要注意：三个文件同属 `partial class MainWindow`，改之前先想清楚该放哪个文件。

---

## 3. 从零恢复（大约 3 分钟）

环境要求：Windows 10/11 x64 + .NET 8 SDK（仅运行已发布包只需 .NET 8 Desktop Runtime）。无需 Windows SDK、无需管理员权限。

```powershell
# 1) 拉代码
git clone https://github.com/alfhbert/DoubaoCreate_WinImageViewer.git
echo "注意：这台机器历史上无法直连 github.com:443（下载超时），若 clone 失败请在能联网的机器拉取后拷贝，或用 GitHub 网页 Download ZIP"

# 2) 构建（会自动把示例插件拷到 exe 旁的 plugins 目录）
powershell -ExecutionPolicy Bypass -File .\build.ps1

# 3) 跑
dotnet run --project .\src\ImageViewer\ImageViewer.csproj -c Release

# 4) 发布（framework-dependent，产物约 0.72MB）
dotnet publish .\src\ImageViewer\ImageViewer.csproj -c Release -r win-x64 --self-contained false -o .\dist\ImageViewer

# 5) 生成示例文件（二进制样例未入仓）
powershell -ExecutionPolicy Bypass -File .\tools\make-sample-pxv.ps1 -Width 160 -Height 120
# 产物：src\plugins\PxvDecoder\samples\sample.pxv
```

### 验收清单（逐条都应成立）

1. `dotnet build` 0 警告 0 错误。
2. 打开任一 jpg/png：信息面板显示「解码器：WIC 内置解码器（builtin.wic）」。
3. 把 `sample.pxv` 拖进窗口：信息面板显示「解码器：示例 PXV 解码器（sample.pxv，优先级 300）」，缩放显示 400% 以上（160×120 小图适配大视口）。
4. 按 `D`：Toast 显示「当前解码器 … | 共 2 个解码器（插件 1 个），支持 N 种扩展名」。
5. 把 `plugins\PxvDecoder.dll` 改名/移走，重启后打开同一个 `.pxv`：视口中央琥珀色文字提示“不支持的图片格式”（常驻，不是一闪而过的 Toast）。
6. `%LOCALAPPDATA%\ImageViewer\logs\app.log` 里能看到「已注册解码器」「插件加载：…注册 1 个解码器」「共注册 2 个解码器」三段。

---

## 4. 插件机制（项目的核心资产）

### 4.1 加载与选择

1. 启动时 `PluginLoader` 扫描两处：`exe\plugins` 与 `%LOCALAPPDATA%\ImageViewer\plugins`。
2. 对每个 `*.dll` 做 `Assembly.LoadFrom` + 反射找 `IImageDecoder` 实现，跳过主程序与契约程序集；`ReflectionTypeLoadException` 只记警告不中断。
3. 实例化后交给 `DecoderRegistry`：按 `Info.Extensions` 建索引，同时进 `*` 通配桶（用于不靠扩展名的嗅探）。
4. 解析顺序：该扩展名桶内按 `Priority` 降序、同优先级按注册顺序；全部失败再走通配桶；仍失败才报“不支持的图片格式”。
5. 每种失败都写日志，`D` 键/右键菜单能看到“谁在处理、谁加载失败、一共多少解码器”。

### 4.2 写一个新插件

新建 `net8.0-windows` + `UseWPF` 类库，引用 `ImageViewer.DecoderContracts` 并设 `Private=false`（契约 DLL 由主程序提供），实现：

```csharp
public sealed class MyDecoder : DecoderBase
{
    public override DecoderInfo Info { get; } =
        new DecoderInfo("vendor.format", "显示名", 200, ".abc", ".abd"); // Id / 名称 / 优先级 / 扩展名

    public override Task<ImageMeta> ProbeAsync(string path, CancellationToken ct) { ... }

    public override Task<DecodedImage> DecodeAsync(string path, int? targetWidth, CancellationToken ct) { ... }
}
```

四条硬约定：

1. `Info.Id` 全局唯一（建议 `vendor.format`），`Priority` 越大越先试。
2. 返回的 `BitmapSource` 必须 `Freeze()`，否则跳线程会抛“另一个线程拥有该对象”。
3. `targetWidth` 是视图按“视口 × 1.5（夹 1024..4096）”算出的够用解码宽度；大图必须按它降采样，否则 1 亿像素图会把内存打爆。
4. 异常信息要写人话（“头部魔数不对”“像素数据不足：需要 16 个，实际 2 个”），它会被直接显示到视口中央。

> 安全：插件在**进程内**运行，权限等同主程序，可读任意用户文件。只放可信 DLL；README 已写明这条。

### 4.3 示例插件 PXV（可直接照抄的模板）

格式极简：第一行 `PXV1`，第二行 `<宽> <高>`，之后 `w*h` 个 `RRGGBB` 十六进制文本（空白分隔、可跨行）。插件 240 行内完成了“探测元信息 / 按目标宽度最近邻降采样 / 可读报错”三件事，是新增格式时最短的参考路径。

---

## 5. 1.1.0 做过的 8 项真机优化（为什么这么写）

| # | 优化 | 解决的真实问题 |
| --- | --- | --- |
| 1 | 解码失败原因**常驻**视口中央（`UpdateEmptyState`，琥珀色） | 原来只靠 6 秒 Toast，用户错过就只看到黑屏 |
| 2 | `D` 键 / 右键菜单看解码器摘要 | 插件一多，“这个文件到底谁解的”无从得知 |
| 3 | 预览解码宽度按“视口×1.5（1024..4096）”注入 | 原来固定 4096，小窗口看大图白解几倍像素 |
| 4 | 缩略图按“离当前图距离”双向排队，单轮上限 320 | 360 张目录一次建 360 个解码任务会卡顿 |
| 5 | 缩放/平移期间切 `Linear`，220ms 后恢复 `HighQuality` | 高质量重采样拖拽时掉帧 |
| 6 | `EnsureWindowFitsScreen()`：`MonitorFromWindow` + `GetMonitorInfo` 物理像素 + `GetDpiForWindow`/96 换算 | `SystemParameters.WorkArea` 在 150% 缩放下按系统 DPI 算，导致“记忆尺寸”超出屏幕 |
| 7 | `ClampPan()`：小于视口强制居中，大于视口不留白边 | 最大化/还原后图会偏到角落 |
| 8 | `RefitAfterLayout()`（`DispatcherPriority.Loaded`） | 最大化/还原后布局尺寸还是旧值 |

另加：右键菜单 `MenuDecoders` 打开时重建（● 当前解码器、各解码器优先级/扩展名、✕ 失败插件、合计行）与“打开插件目录”。

---

## 6. 排障手册

| 现象 | 先看哪里 | 真正原因（已踩过） |
| --- | --- | --- |
| 黑屏 + 琥珀字“不支持的图片格式” | `plugins\` 目录、`D` 键摘要 | 插件 DLL 不在，或插件 `Info.Extensions` 没声明该扩展名 |
| 黑屏 + “PXV 像素数据不足：需要 16 个，实际 2 个” | 样例文件本身 | 生成器写坏了；错误提示链路反而是正常的 |
| 某像素“颜色值非法：124CA84” | —— | 生成器没把 RGB 夹紧到 0..255，`%02X` 输出了 7 位。已在 `tools/make-sample-pxv.ps1` 里 `Math::Min/ Max` 夹紧 |
| 窗口比屏幕大 / 记不住位置 | `EnsureWindowFitsScreen`、`settings.json` | 150% 缩放下按系统 DPI 算工作区。删 `settings.json` 可复位 |
| 缩略图只出了一部分 | 日志“缩略图队列：N 张，本轮先加载 320 张” | 设计如此，滚动时会补；尚未做虚拟化 |
| 拖 360 张目录卡一下 | `ThumbnailBatchLimit` | 调小可更跟手，代价是远端缩略图更慢出现 |
| `git push` 卡住/超时 | —— | **这台机器访问不了 github.com:443**。历史结论：gh CLI 下载也超时，GCM device 登录在非交互 shell 不可用。只能用 GitHub MCP（`push_files`） |
| MCP 推大文件报 `Tool "" was not found` | —— | 不是工具丢了，是 payload 太大。经验阈值：单文件 20–25KB 内稳，52KB 必挂 |

运行态位置：

- 日志：`%LOCALAPPDATA%\ImageViewer\logs\app.log`
- 设置：`%LOCALAPPDATA%\ImageViewer\settings.json`
- 插件：`exe\plugins`、`%LOCALAPPDATA%\ImageViewer\plugins`

---

## 7. 已知边界与建议下一步

未做（按原报告约定不做）：图片编辑、批量处理、云同步、人脸识别。

未完成（优先级从高到低）：

1. **缩略图列表虚拟化**：现在上千张会一次性创建全部 `ListBox` 项，内存与首屏会拉长。建议 `VirtualizingStackPanel.IsVirtualizing=True` + `VirtualizationMode=Recycling`，并把 `ThumbItem` 的位图改成按需加载。
2. **缩略图滚动到远端补加载**：目前只在初始化时排队，滚动到未见区域不会追加。
3. **self-contained 发布**：现为 framework-dependent，目标机需 .NET 8 Desktop Runtime；自包含包体约 60–70MB，按交付场景取舍。
4. **插件热卸载 / 失败重试**：当前只能重启进程；`Assembly.LoadFrom` 加载后无法卸载，真要支持需改 `AssemblyLoadContext` + 可回收上下文。
5. **HEIF / WebP / RAW**：均应按本文 §4 以插件形式补，不进主程序（原报告也如此要求）。

---

## 8. 未入仓的二进制资产（清理前已确认可重建）

GitHub MCP 只能推文本，以下内容当时只存在本地，清理后按右列方法重建：

| 资产 | 原体积 | 重建方式 |
| --- | --- | --- |
| `preview.png`（窗口截图 1770×1170） | 329450 B | 跑起来后 PowerShell + `SetProcessDPIAware()` + `GetWindowRect` + `PrintWindow(hwnd, hdc, 2)`；150% 缩放必须按物理像素抓 |
| `samples/sample.pxv`（160×120） | 135615 B | `tools/make-sample-pxv.ps1` 一条命令 |
| `test-images/photo-1..6.png`、`photo-7.jpg` | 1.21 MB | 任意图片；用于测试目录浏览/缩略图/大图 |
| `test-images/broken.pxv` | 24 B | 手写 `PXV1 / 2 2 / 一个颜色` 即可复现“数据不足”提示 |
| `dist/ImageViewer/`（可运行目录） | 0.72 MB | `dotnet publish … -o .\dist\ImageViewer`，再把 `PxvDecoder.dll` 拷进 `plugins\` |
| `pack/*.zip`（可运行版 / 源码包） | 438 KB / 96 KB | `Compress-Archive` 同上产物 |

---

## 9. 本次清理记录

清理原则：GitHub（本仓库，含完整文本源码与构建脚本）为唯一副本；本地只删不建。

- ALAPTAP-HP11：`D:\WorkFiles\Code\DoubaoCreate`（296 文件 / 5.98 MB，含 `src` 2.45 MB、`dist` 0.72 MB、`pack` 0.51 MB、`test-images` 1.21 MB、`.git` 0.76 MB）
- ALAPTAP-HP11：`%LOCALAPPDATA%\ImageViewer`（日志/设置/缓存 3 文件 / 0.23 MB）
- 未动：`%LOCALAPPDATA%\Temp`、`%USERPROFILE%\.nuget\packages` 等系统级共享缓存（不属于本项目，删了会拖慢其他项目的还原与构建）

恢复：`git clone` 后按 §3 执行，五分钟内可回到可运行状态。

---

## 10. 经验沉淀

1. **先可行性再动手**：报告要求 WinUI 3，但目标机没有 App SDK 与管理员权限；先把“能用 WPF 的 WIC 满足核心解码需求”确认下来，再写代码，省掉了一整轮返工。
2. **契约先行**：先定 `IImageDecoder`（返回 `BitmapSource` 决定了契约工程必须 `UseWPF`），再写注册表，最后才写 UI。插件能“直接接入”靠的是这一步。
3. **真实数据驱动优化**：360 张目录、150% DPI、坏样例，三个真机场景分别催生了缩略图分批、窗口尺寸修正、错误原因常驻。
4. **错误信息要能当产品用**：“第 1744 个像素颜色值非法：124CA84”这种提示既完成了报错，又直接定位了生成器的夹紧 bug。
5. **工具限制要当成设计约束**：MCP 只能传文本、payload 有隐形上限 → 二进制资产用脚本重建、大文件按语义切分 partial。这比反复重试更省时间。
6. **交付前对齐字节数**：远端与本地逐文件比 `size` 是成本最低的完整性校验，比读全文可靠得多。

---

维护者：alfhbert　｜　最后更新：2026-12-05
