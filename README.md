# 宙斯与波塞冬游戏工具（ZeusTools）

面向 GOG 原版《宙斯：众神之王 + 波塞冬》（*Zeus: Master of Olympus & Poseidon*）的统一 C# / Windows Forms 游戏工具源码仓库（当前版本：`0.2-beta`）。

首版 `0.1-beta` 将早期汉化工具与修改工具整合为单一 C# 运行核心与玩家端单 EXE，运行时不调用旧工具或 Python。本公开仓库提供程序源码、原生载荷源码、契约元数据、离线测试、构建脚本与开源许可声明；**不包含任何原版游戏文件、存档、音频、预打包汉化/图像二进制载荷或本机内部证据**。

## 核心功能概览

四个一级页面共用同一游戏目录，功能开关、档位与自定义数值形成统一的待执行修改队列，提交后按事务校验与写入：

- **总览**：使用说明、游戏状态（按已开启主功能展示）、玩法方案导入/导出（不含汉化、显示与草稿）。
- **汉化与修复**：简体中文、游戏内十一档分辨率开关（800×600 至 4K）、动画修复、`cnc-ddraw`、解除帧率上限、数据上限翻倍（行走实体 4000 / 寻路 2000 / 建筑 8000 / 军队编组 200）、自定义冒险读取修复、自定义键位绑定、城市全景图导出。
- **修改与扩展**：生产/销售/存储类、单位类、住宅类、战斗类、扩展类和机制类 44 项主功能分组管理。
- **自定义编辑**：数值表格筛选、批量编辑、字段说明与实际值/待执行值分层。
- **浅色 / 深色主题**：默认跟随 Windows 应用主题，也可固定切换。

## 恢复语义

左下方“恢复与维护”提供三个预览后确认的入口：

- **还原使用前状态**：恢复首次实际写入前捕获的完整受管理文件备份（旧版已修改目录若缺少完整历史备份则禁用）。
- **仅保留汉化与修复**：将玩法与自定义数值还原为登记原版值，保留“汉化与修复”当前状态。
- **还原原版**：将本工具管理的 EXE、汉化与显示资源、玩法及自定义数值还原为 GOG 原版（保留存档、自制冒险与未管理文件；扩容存档不自动转换）。

## 仓库结构

- `src/ZeusTools/`：C# 主程序与核心运行源码（保留 `ZeusTweaker` 命名空间以复用已验证模块）。
- `src/ZeusTools.Native/`：原生载荷 C / 汇编源码（`MarketStockRuntime`、`QolRuntime`、`ResolutionRuntime`、`WorldMapRuntime`、`MapUiRuntime`、`DataLimitGuard`、`CityPanorama` 等）。
- `assets/`：已登记的 Model 能力/字段契约、双语标签、版本身份及历史恢复数据（不含原版图标，构建时需自行提供 `assets/Poseidon.ico`）。
- `tests/`：离线单元测试与回归验证脚本。
- `scripts/`：构建、编译原生载荷与资源准备脚本（已排除仅用于本地私有环境的远程同步与归档清理脚本）。
- `docs/`：设计说明、ADR 架构决策及专项技术文档。
- `licenses/`：本仓库及所复用上游开源组件的完整许可证与来源说明。

## 构建说明

- **运行环境与编译器**：Windows .NET Framework 64 位 `csc.exe`（通过 `scripts/build.ps1` 构建）；原生载荷编译与固定资源生成使用 `scripts/` 下对应 Python 脚本。
- **外部输入要求**：正式单 EXE 构建需要用户自行合法持有 GOG 原版《宙斯 + 波塞冬》并按 `scripts/prepare-payload.py`、`scripts/prepare-runtime-resolution.py` 等入口在本地准备固定汉化/图像资源载荷（`unified-payload`、`shared-mainmenu.jpg.gz` 等），本仓库不随附这些二进制资源。
- **开发边界**：原版游戏目录保持只读；所有游戏实测、部署及保存/重载验收建议在备份存档后自行执行。

> 本仓库的公开内容由本地开发目录按白名单导出整理，不包含开发期间的 `evidence/`、`.scratch/`、`reference/`、`dist/` 或任何本地私钥/内网配置。

## 许可证与第三方声明

- 本项目中基于上游 **Zeus QOL** 的程序代码遵循 **GNU General Public License v3.0 (GPL-3.0)**，完整原文见根目录 [LICENSE](LICENSE) 与 [licenses/GPL-3.0.txt](licenses/GPL-3.0.txt)。
- 复用及参考的上游组件许可详见 `licenses/`：
  - [licenses/Zeus-QOL-NOTICE.md](licenses/Zeus-QOL-NOTICE.md) — `andrehamon/zeus-qol`（GPL-3.0）
  - [licenses/zeus_mapper-MIT.txt](licenses/zeus_mapper-MIT.txt) — `zeus_mapper`（MIT）
  - [licenses/zeus-limit-patcher-MIT.txt](licenses/zeus-limit-patcher-MIT.txt) — `zeus-limit-patcher`（MIT）
- *Zeus: Master of Olympus* 与 *Poseidon: Master of Atlantis* 相关商标、游戏文件、原版图标及衍生素材版权归原权利人所有；本仓库不授予任何原版游戏资产的使用权或再分发权。
