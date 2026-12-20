# GamePilot

Windows 桌面游戏助手。集中管理 Steam 和手动添加的游戏，记录本机游玩时长，通过会话插件和可组合 HUD 显示游戏信息。

[GitHub](https://github.com/MrShadowalker/GamePilot) · [Gitee](https://gitee.com/Mr_Shadowalker/GamePilot) · [插件开发指南](docs/plugins.md)

## v0.4.0 · 插件能力与数据分发

[架构设计](docs/architecture.md) · [开发路线](docs/roadmap.md) · [插件协议](docs/plugins.md)

游戏详情页展示会话插件的依赖状态，插件中心列出能力声明。游玩计时和休息提醒使用同一个游戏会话时钟。关闭其中一个不会重置另一个的时钟。API 1 插件保持原有通信方式。

在 DiRT Rally 2.0 详情中选择「读取 CSV」可本地分析已保存的 Rally Pilot 样本。显示帧数、最高速度和刹车输入超过 5% 的有效样本占比。比例按样本计数，不代表制动时长或驾驶评分。未采集的指标显示未知。该操作不启动采集，不写回档案。

## 快速开始

需要 Windows x64 和 .NET 8 Desktop Runtime。使用发布包时完整解压，保留 plugins 和 catalog 目录，运行 GamePilot.exe。升级前先从托盘退出旧版。同一 Windows 会话只允许运行一个实例。

1. 在游戏库选择封面进入游戏详情页。非 Steam 游戏请添加实际游戏的 exe，避免选择启动器。
2. 在插件市场选择随包提供的可选插件。安装会在本机注册并启用插件，卸载会关闭实例并取消注册。离线包仍保留。插件中心提供全局开关，详情页可单独停用会话插件。
3. 在 HUD 管理中选择组件、顺序和每行数量，切换到显示样式调整位置、背景、颜色及缩放。预览使用示例数值。游戏在前台且组件有数据时才显示，适合窗口及无边框模式。独占全屏或无法确定程序路径时可能不显示。
4. 关闭窗口默认收进托盘，仍可检测游戏。完全退出后停止检测和计时。程序不注册开机自启。

## 游戏库排序和筛选

选择最近游玩、累计时长、名称或占用空间，再点同一项可反向排序。缺少时间或容量信息的游戏排在最后。累计时长只统计 GamePilot 本机记录。可组合来源、收藏、运行状态和多个搜索词。筛选和排序自动保存，搜索词只在当次运行保留。清空筛选会保留排序。

## 数据中心

按最近 7 天、30 天或全部历史查看时长、会话、活跃天数和游戏排行。全部历史视图中的图表展示最近 30 天。每款游戏详情展示今日和累计时长。

- GamePilot 每约 2 秒读取 Steam 运行标志及手动添加程序的路径。统计从本版首次识别开始，含后台和暂停时间，不导入 Steam 历史。并发游戏分别计时。会话次数是观察到的连续运行次数。
- 时长按本地日期跨日拆分。超过 15 秒的采样空档会切断会话，避免把睡眠时间计算在内。约每 30 秒、观察到游戏退出和正常关闭时保存。异常中断可能损失尚未保存的时长。
- 设置和记录保存在 %LOCALAPPDATA%\GamePilot 下的 settings.json 与 playtime.json。关闭自动识别会同时停止计时、会话插件和 HUD。仅停用计时插件会隐藏对应实时组件，仍保留独立历史统计。
- 游戏库读取本地清单和封面缓存。容量来自清单，不扫描游戏目录计算总量。游戏记录不会自动发送到网络。

## 插件

| 插件 | 来源 | 用途 |
| --- | --- | --- |
| Rally | 内置 | 只读查看 Rally Pilot 训练报告，可在设置中指定含 runs.json 的目录 |
| Storage | 内置 | Steam 游戏占用排行 |
| Session | 内置 | 本次插件运行时长和本地时间 |
| Break | 离线市场 | 循环显示 45 分钟游玩和 5 分钟休息倒计时 |
| Calendar | 离线市场 | 本地日期与星期 |

DiRT Rally 2.0 默认关闭 GamePilot HUD。原 Rally Pilot 独立运行，不需要迁移原工具或修改外设。插件进程拥有当前用户权限，请仅使用可信来源。

## 从源码构建

安装 .NET 8 SDK 和 PowerShell 7。在项目根目录运行以下命令。

```powershell
dotnet build GamePilot.sln -c Release
./build.ps1 -Preview
dotnet run --project tests/Checks -c Release -- "$PWD\artifacts\releases\GamePilot-0.4.0"
```

构建脚本优先使用 .tools/dotnet 中的本地 SDK，找不到时使用 PATH。预览会离屏渲染页面到 artifacts/previews/0.4.0，包含本机游戏库信息，请勿直接公开。

## 文件结构

```text
src/
  Desktop/        WPF 主窗口、托盘和叠加窗口
    Pages/        游戏库、详情、数据中心、市场和 HUD 编辑器
  Core/           游戏识别、插件管理和组件布局
    Activity/     时长记录与存储
    Runtime/      依赖规划、会话进程、数据分发
    Adapters/     离线 CSV 适配与回放
    Analytics/    公共序列统计
    Domains/      驾驶等领域规则
  Plugins/        各插件的独立项目
  Sdk/            插件运行辅助
    Contracts/    版本化帧、会话及驾驶数据契约
tests/Checks/     本地集成检查
docs/             开发说明
```

本机验证材料、开发环境、个人记录、快捷方式和构建输出不进入仓库。

## 许可证

GamePilot 原创代码和随附文档采用 [MIT 许可证](LICENSE)。分发时请保留版权和许可声明。游戏本体、商标、封面、独立的 Rally Pilot 和第三方插件不包含在本项目授权范围内。
