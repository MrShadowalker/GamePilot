# GamePilot

<img src="src/Desktop/Brand/mark.svg" width="80" alt="GamePilot" />

开发中 · [品牌标识与封面优化](docs/decisions/009-brand.md)、[内置训练报告与逐游戏 HUD](docs/decisions/010-hud-reports.md) 尚未随正式版发布。

Windows 桌面游戏助手。集中管理 Steam 和手动添加的游戏，记录本机游玩时长，通过会话插件和可组合 HUD 显示游戏信息。

[GitHub](https://github.com/MrShadowalker/GamePilot) · [Gitee](https://gitee.com/Mr_Shadowalker/GamePilot) · [插件开发指南](docs/plugin-kit.md) · [通信协议](docs/plugins.md)

## v0.7.5 · 分类设置

打开「设置」选择分类。常规管理窗口关闭行为和退出，外观提供主题预览与动效开关，游戏与插件管理识别和目录，数据与存储管理备份、恢复和缓存，软件更新管理下载、安装与通道。[设置设计记录](docs/decisions/007-settings.md)

## v0.7.4 · 极光与故障

在「设置 → 外观」切换「极光科技」和「故障艺术」，也可开启「减少动态效果」。主题仅作用于桌面窗口。首页用封面右下角的箭头切换游戏，点击统计项进入相应页面。详情页将平台累计时长与本机今日记录分开。

运行中的 v0.7.4 起可用 `GamePilot.exe --check-updates` 请求检查更新，沿用已启用的更新选项和空闲保护。详见[外观与交互](docs/decisions/006-appearance.md)。

## v0.7.3 · 游戏库浏览

按 Ctrl+F 搜索，在搜索框按 Esc 清空关键词。游戏详情中按 Alt+左方向键返回游戏库，保留页码和滚动位置。游戏库根据宽度显示 3 至 6 列，每页最多 24 款。[设计记录](docs/decisions/005-library.md)

## v0.7.2 · 固定启动入口与中断恢复

通过更新升级后，从开始菜单或原有 GamePilot 快捷方式启动。可查看最近备份、扫描和清理缓存、打开安装目录。更新中断时请从固定入口重新启动，详见[恢复设计](docs/decisions/004-installation.md)。

设置页显示下载进度、暂停与续传状态。安装期间保留旧文件与数据库，新版启动并完成首次界面加载后确认交接。详见[发布验证记录](docs/decisions/003-upgrade.md)。

[产品规划](docs/product.md) · [决策记录](docs/decisions/README.md) · [升级和备份指南](docs/maintenance.md)

在设置中检查签名版本、选择是否空闲下载及自动重启。首次启动会保留旧文件并迁入 SQLite，恢复前自动创建快照。

[攻略知识库](docs/guides.md) · [社区与商业化提案](docs/business.md)

成就页支持筛选隐藏项、单独揭晓和再次隐藏。金色标记在揭晓后保留。本地攻略直接展开，Steam 搜攻略会打开社区搜索。

[设计依据](docs/design-decisions.md) · [平台接入](docs/platforms.md) · [架构设计](docs/architecture.md) · [开发路线](docs/roadmap.md) · [插件协议](docs/plugins.md)

开发分支支持[本机 Console 开发者后台、审核工作台和插件分发](docs/plugin-distribution.md)。玩家在插件中心手动打开在线目录，下载验签后仍需本机授权。开发分支已接入[目录签名、吊销同步和批量审核](docs/decisions/027-market-trust.md)。

开发分支使用 PluginKit 创建、校验、签名、调试和打包第三方插件。先在插件市场导入 .gppkg 并完成[本机入驻与逐包审核](docs/plugin-kit.md#本机审核与吊销)，再打开「插件中心 → 从本地安装或升级」选择已审核的包，可同时导入依赖。详见[安装与回滚指南](docs/plugin-kit.md)。启用前应从独立渠道核对公钥指纹，旧版未签名插件需由作者适配。使用 `./build.ps1 -Development -Preview` 可生成带内置组件索引的隔离开发构建。

游戏详情页展示会话插件的依赖状态，插件中心列出能力声明。游玩计时和休息提醒使用同一个游戏会话时钟。关闭其中一个不会重置另一个的时钟。API 1 插件保持原有通信方式。

进入[驾驶中心](docs/driving.md)管理跨游戏玩家、训练目标和已结束的驾驶记录。独立 Rally Pilot 通过本地文件只读接入。[WRC 和地平线 5](docs/live-driving.md) 支持按游戏启停的本机 UDP 接收、HUD 和自动归档，实际游戏联调待验证。驾驶数据可按标准 CSV 导入，个人归属修正仅写入本机档案。

## 快速开始

首次构建需要访问 NuGet。运行需要 Windows x64 和 .NET 8 Desktop Runtime。使用发布包时完整解压，保留 plugins 和 catalog 目录，运行 GamePilot.exe。从 0.6.x 手动升级前先从托盘退出旧版。同一 Windows 会话只允许运行一个实例。

1. 在游戏库选择封面进入游戏详情页。非 Steam 游戏请添加实际游戏的 exe，避免选择启动器。
2. 开发分支的[离线插件市场](docs/plugin-kit.md#离线市场)提供详情、开发者主页、版本历史、收藏与个人评分。导入 .gppkg 后可检查本地更新并复核安装计划。随附的可选插件可直接安装和卸载，第三方插件需另行启用，运行时使用 Windows AppContainer 隔离。
3. 在 HUD 管理中选择组件、顺序和每行数量，切换到显示样式调整位置、背景、颜色及缩放。预览使用示例数值。游戏在前台且组件有数据时才显示，适合窗口及无边框模式。独占全屏或无法确定程序路径时可能不显示。
4. 关闭窗口默认收进托盘，仍可检测游戏。完全退出后停止检测和计时。程序不注册开机自启。

## 游戏库排序和筛选

卡片优先使用 Steam 本地横幅，兼容 header、library_header、中文版本和旧式文件名。无法解码时继续尝试背景图及竖版封面，排除模糊图和标志。没有可用图片时保留文字底图。

选择最近游玩、累计时长、名称或占用空间，再点同一项可反向排序。缺少时间或容量信息的游戏排在最后。累计时长优先读取当前 Steam 账号本地缓存的 Playtime。没有平台数据时回退到 GamePilot 本机计时，并标注来源。缺少两种记录时显示暂无记录。可组合来源、收藏、运行状态和多个搜索词。筛选和排序自动保存，搜索词只在当次运行保留。清空筛选会保留排序。

## 数据中心

游玩时长、成就与攻略、驾驶中心共用数据中心。后两者可单独固定到侧栏。Steam 游戏详情提供成就入口，驾驶分析仅在已支持的驾驶游戏中显示。[成就缓存和攻略说明](docs/platforms.md)。

Steam 累计页展示当前登录账号在本机已安装游戏中可读取的时长排行。数据来自客户端缓存，可能滞后。不会合并其他账号，不会补造历史日期，不需要 API 密钥。其他平台目前仅支持本机计时。

本机统计页按最近 7 天、30 天或全部历史查看时长、会话、活跃天数和游戏排行。全部历史视图中的图表展示最近 30 天。每款游戏详情展示今日和累计时长。

- GamePilot 每约 2 秒读取 Steam 运行标志及手动添加程序的路径。统计从本版首次识别开始，含后台和暂停时间，不叠加 Steam 历史。并发游戏分别计时。会话次数是观察到的连续运行次数。
- 时长按本地日期跨日拆分。超过 15 秒的采样空档会切断会话，避免把睡眠时间计算在内。约每 30 秒、观察到游戏退出和正常关闭时保存。异常中断可能损失尚未保存的时长。
- 设置和记录保存在 %LOCALAPPDATA%\GamePilot 下的 pilot.sqlite。关闭自动识别会同时停止计时、会话插件和 HUD。仅停用计时插件会隐藏对应实时组件，仍保留独立历史统计。
- 游戏库读取本地清单和封面缓存。容量来自清单，不扫描游戏目录计算总量。游戏记录不会自动发送到网络。

## 插件

| 插件 | 来源 | 用途 |
| --- | --- | --- |
| Rally | 内置 | 训练报告、跑次索引、低频实时快照，可在设置中指定 reports/training 目录 |
| Storage | 内置 | Steam 游戏占用排行 |
| Session | 内置 | 本次插件运行时长和本地时间 |
| Break | 离线市场 | 循环显示 45 分钟游玩和 5 分钟休息倒计时 |
| Calendar | 离线市场 | 本地日期与星期 |

DiRT Rally 2.0 默认关闭 GamePilot HUD。可选择[由 GamePilot 托管 Rally Pilot](docs/rally-managed.md)，在游戏启停时控制采集，保留原有导航、HUD 和外设设置。插件进程拥有当前用户权限，请仅使用可信来源。

## 从源码构建

安装 .NET 8 SDK 和 PowerShell 7。Node.js 22 或更高版本用于桥接及诊断脚本测试。在项目根目录运行以下命令。

```powershell
dotnet build GamePilot.sln -c Release
./build.ps1 -Preview
node --test tests/managed.test.mjs tests/wrc-capture.test.mjs
dotnet run --project tests/Checks -c Release -- "$PWD\artifacts\releases\GamePilot-0.7.5"
```

构建脚本优先使用 .tools/dotnet 中的本地 SDK，找不到时使用 PATH。预览会离屏渲染页面到 artifacts/previews/0.7.5，包含本机游戏库信息，请勿直接公开。

## 文件结构

```text
src/
  Launcher/       固定启动入口和升级中断恢复
  Desktop/        WPF 主窗口、托盘和叠加窗口
    Pages/        游戏库、详情、数据中心、市场和 HUD 编辑器
  Core/           游戏识别、插件管理和组件布局
    Storage/      SQLite、迁移与逻辑快照
    Updates/      版本验证、下载与回退
    Activity/     时长记录与存储
    Runtime/      依赖规划、会话进程、数据分发
    Adapters/     只读桥接、标准 CSV、平台时长
    Analytics/    公共序列统计
    Domains/      驾驶等领域规则
  Plugins/        各插件的独立项目
  Sdk/            插件运行辅助
    Contracts/    版本化帧、会话及驾驶数据契约
tests/Checks/     本地集成检查
docs/             产品规划、决策和开发说明
tools/release/    发布清单签名脚本
updates/          正式与测试通道签名清单
knowledge/steam/  离线成就攻略
```

本机验证材料、开发环境、个人记录、快捷方式和构建输出不进入仓库。

## 许可证

GamePilot 原创代码和随附文档采用 [MIT 许可证](LICENSE)。分发时请保留版权和许可声明。游戏本体、商标、封面、独立的 Rally Pilot 和第三方插件不包含在本项目授权范围内。

### 本机开发工具

[GamePilot Server 与 Console](docs/analytics.md) 提供 Analytics 回环联调、模拟数据、玩家账号中心、玩家管理和运营看板。它们独立于桌面客户端，默认不启动。已完成[登录注册与会话管理](docs/identity.md)本机验证，并提供[阿里云离线预检](docs/aliyun.md)。开发分支可从「设置 → 账号」登录、管理本地档案关联并选择记住会话。[玩家通用能力](docs/decisions/021-player-platform.md)支持逐插件授权、跨设备偏好和字段级自动合并。[个人资料中心](docs/decisions/020-player-profile.md)支持昵称、头像、驾驶档案快照同步及微信授权自动回传。[微信与邮件投递](docs/decisions/019-native-account.md)使用本地模拟验证，微信默认关闭。尚未部署云端。参阅 [PostgreSQL 迁移、备份和恢复手册](docs/postgresql.md)及[HTTPS、账号与设备授权](docs/identity.md)及[自动轮换和时间点恢复](docs/server-operations.md)。
