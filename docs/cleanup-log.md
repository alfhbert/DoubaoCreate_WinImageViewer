# 2026-12-05 本地清理记录

清理原则：GitHub 仓库（含 `HANDOVER.md` 与 `docs/design-v1.0.md`）为唯一副本；两处本地工作区已删除，本机未留镜像。

## 已删除

| 位置 | 内容 | 体积 |
| --- | --- | --- |
| ALAPTAP-HP11 | `D:\WorkFiles\Code\DoubaoCreate`（含 `src`、`dist`、`pack`、`test-images`、`preview.png`、`.git`@33f6d81） | 296 文件 / 5.98 MB |
| ALAPTAP-HP11 | `%LOCALAPPDATA%\ImageViewer`（`error.log`、`settings.json`、`logs\app.log`） | 3 文件 / 0.23 MB |
| 云主机 | `/home/user/Doubao/chats/38454331864780290/` 下的 `src`、`README.md`、`build.ps1`、`ImageViewer.sln`、`ImageViewer-插件化源码.zip` | v1.0 快照约 0.2 MB |

v1.0 的设计文档已归档到 `docs/design-v1.0.md`；v1.0 的源码快照本身未归档（已被 1.1.0 完全取代，差异见 `HANDOVER.md` §5）。

## 故意保留

- 云主机 `…/38454331864780290/.tmp-tool-results/`：会话工具输出临时目录，由框架管理，删除会影响当前会话。
- ALAPTAP-HP11 的 `%LOCALAPPDATA%\Temp`（1.3 GB）与 `%USERPROFILE%\.nuget\packages`（753 MB）：系统级共享缓存，不属于本项目，清掉只会拖慢其他项目的还原与构建。
- ALAPTAP-MB14：核查后确认无项目副本，未做任何操作。

## 二进制资产（未入仓，按需重建）

`preview.png`、`test-images/*`、`samples.pxv`、`dist/`、`pack/*.zip` 均已在 `HANDOVER.md` §8 给出重建方式；其中 `.pxv` 可用 `tools/make-sample-pxv.ps1` 一条命令生成。
