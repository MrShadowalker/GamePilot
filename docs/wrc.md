# EA SPORTS WRC 采集与回放预览

桌面用户优先使用[游戏自动采集](live-driving.md)。下文是独立手动诊断工具的操作方式，使用前关闭游戏详情中的自动采集。支持 [EA SPORTS WRC](https://store.steampowered.com/app/1849250/EA_SPORTS_WRC/) 的固定格式 wrc / session_update。参考 [EA UDP 指南](https://forums.ea.com/t5/s/tghpe58374/attachments/tghpe58374/wrc-general-discussion-en/2667/1/EA%20SPORTS%20WRC%20-%20UDP%20Telemetry%20Guide%20%28v1.3%29.pdf)及游戏生成的 telemetry/readme/udp/wrc.json 和 channels.json。已核对 schema 1、data 3 的 237 字节布局，合成回放已覆盖解析与分析。真实游戏联调尚未完成。

1. 退出游戏并备份文档目录 My Games/WRC/telemetry/config.json。按 EA 指南将 wrc 的 session_update 输出配置到 127.0.0.1 的空闲 UDP 端口，例如 20778。不要使用 DR2 的 20777。保留现有其他输出，避免修改 readme 下自动生成的文件。下次启动游戏时配置生效。
2. 在仓库根目录用 Node.js 运行下方命令。每个赛段指定一个新文件。工具只绑定回环地址，在首个有效包到达时创建文件，拒绝覆盖。进入赛段后开始采集，冲线后按 Ctrl+C 结束。赛段时钟回退或长度改变也会停止，迟到和重复的包被跳过。若退出后仍需录制，请重新运行命令。
3. 打开驾驶中心 → 导入数据，选择 .wrcbin 文件。游戏自动限定为 EA SPORTS WRC，再选择玩家、填写路线和条件。文件仅含连续原始包，没有容器头，不支持 PCAP、wrc_experimental 或自定义通道顺序。单文件上限 64 MiB。停用时停止工具并恢复备份配置。

```powershell
node tools/Wrc/capture.mjs 20778 stage01.wrcbin
```

使用赛段时间和车身速度。踏板和转向是游戏辅助处理后的值，左负右正。赛段距离以米计。时间间隔超过 500 毫秒时驾驶引擎跳过该段。计时和距离无法证明官方完赛，导入的片段不进入完赛基准。原始文件保留在所选目录，请勿公开上传。桌面端按游戏状态监听，工具与桌面端都不会主动修改游戏配置。
