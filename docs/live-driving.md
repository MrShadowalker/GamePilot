# WRC 与地平线 5 实时采集

GamePilot 0.6 使用 Windows 桌面端接收游戏发出的本机 UDP，不需要额外启动 Node 工具。程序在托盘中也会检测游戏。先在设置中启用自动识别，再在游戏详情检查「驾驶遥测」和 HUD。

| 游戏 | 发送配置 | 解析范围 |
| --- | --- | --- |
| EA SPORTS WRC | 127.0.0.1，20778，标准 wrc / session_update | 237 字节，车身速度、辅助处理后的输入、赛段时间和距离 |
| Forza Horizon 5 | 127.0.0.1，20779，Data Out | 324 字节 Dash，毫秒时钟、车速、油门、制动、转向 |
| DiRT Rally 2.0 | 延续现有 Rally Pilot 的 20777 | [托管和只读桥接](rally-managed.md)，新接收器不会绑定此端口 |

### 首次配置

- WRC 关闭游戏后备份文档目录下 My Games/WRC/telemetry/config.json。在 udp.packets 中选择 structure 为 wrc 且 packet 为 session_update 的条目，设置 ip 为 127.0.0.1、port 为 20778、frequencyHz 为 -1、bEnabled 为 true。不要启用同端口的实验格式。重开游戏后生效。参见 [EA 官方指南](https://forums.ea.com/t5/s/tghpe58374/attachments/tghpe58374/wrc-general-discussion-en/2667/1/EA%20SPORTS%20WRC%20-%20UDP%20Telemetry%20Guide%20%28v1.3%29.pdf)。
- 地平线 5 打开「设置 → HUD 和游戏玩法」，启用 Data Out，设置上述 IP 与 20779 并保存。已有其他接收器时先核对原设置，改端口会改变数据去向。参考 [MOZA 设置说明](https://support.mozaracing.com/en/support/solutions/articles/70000625637-forza-horizon-4-5-telemetry-configuration)，端口以本项目为准。[社区 Dash 布局](https://github.com/shoal-rat/Horizon_FSD/blob/master/docs/telemetry_format.md)用于交叉核对偏移。尚未支持 Sled、Motorsport 或其他长度。
- Steam 跟随客户端运行标志，手动添加时选择实际 WRC.exe 或 ForzaHorizon5.exe。游戏处于前台且路径匹配时，HUD 才会显示。建议窗口化或无边框模式。可调整各组件顺序、显示、位置、缩放和透明度。

### 生命周期与文件

启动游戏后约每两秒检测一次，接收器仅绑定回环地址。重复和迟到的包被丢弃。超过 1.5 秒未收到有效包时，驾驶组件撤下，时长等通用组件可继续显示。超过 5 秒后收到新包会另开片段。WRC 计时重置或赛段长度改变、FH5 非驾驶状态、单文件接近 64 MiB、停用采集或结束进程时收尾。

原始数据在 %LOCALAPPDATA%\GamePilot\driving\captures 下按游戏存放，写入时为 .partial，正常关闭后为 .wrcbin 或 .fh5bin。成功入档后生成 .indexed 标记。关闭主机时未入档的完整文件在下次启动补入。未正常结束的 .partial 不自动分析。片段不等于完赛，玩家默认待确认，可在驾驶中心更正。原始文件持续占用磁盘，当前无自动删除。文件名和 Steam 账号不用于推断玩家。

### 实跑验收

检查菜单等待、上赛道时车速和制动方向、左右转向、切回桌面隐藏、断流清空、重新发车分段、退出后文件和端口释放。再检查驾驶中心的场次、覆盖率和归属。回环合成包测试验证了接收、字段、去重、收尾与回放，尚需在实际游戏中核对帧、启停时机与可见位置。离线工具见 [WRC 文件导入](wrc.md)，请勿与桌面端同时监听同一端口。
