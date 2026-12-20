# GamePilot 插件协议 v1

桌面端负责页面、用户选择和刷新时机。Core 负责清单发现和进程生命周期。Sdk 提供可序列化数据结构和 Worker.Run 帮助方法。Storage 与 Rally 是两个独立的参考实现。

## 添加插件

在应用的 plugins 文件夹创建与 Id 同名的子目录，放入 plugin.json、GamePilot.<Id>.exe 以及依赖。重启后在插件中心明确启用。第三方默认停用。Rally、Storage、Session、Calendar、Break 为内置保留名，请勿用外部程序覆盖。当前版本按 ID 保存启用状态，更新前应重新核对来源。

```json
{
  "Id": "Example",
  "Name": "游戏数量",
  "Description": "统计当前游戏库。",
  "Api": 1,
  "Scope": "library"
}
```

Scope 为 library 时提供游戏列表，Folder 字段置空。report 时只提供配置的 runs.json 路径和空游戏列表。插件与主进程同一用户权限，独立进程提供崩溃隔离，不构成安全沙箱。请只安装可信程序。

## 单次请求通信

主程序每次刷新为启用的插件创建一次进程，工作目录为该插件目录，标准输入写入单行 UTF-8 JSON 后关闭。插件应在 5 秒内以状态码 0 结束，标准输出只返回一行结果，其他信息写标准错误。API 版本必须为 1，最多 20 项指标，输出行最多 65536 个字符。Fraction 可选，按 0 到 1 渲染比例条。

请求示例

```json
{"Api":1,"Games":[],"Report":null}
```

响应示例

```json
{"Api":1,"Summary":"当前库中有 0 款游戏","Metrics":[]}
```

引用 src/Sdk 的 C# 示例

```csharp
using GamePilot.Sdk;
return Worker.Run(q => new Result(1, $"当前库中有 {q.Games.Length} 款游戏", []));
```

插件只返回数据，界面由宿主统一绘制。

## 会话插件

参考 src/Plugins/Session。清单 Scope 设为 session，可用 GameIds 字符串数组限定适用的游戏 ID。省略时适用于全部游戏。全局开启并且游戏详情没有停用时，每个运行的游戏与插件组合拥有独立子进程。

宿主发送一行 Query，仅包含当前游戏，Folder 为空，保持标准输入打开。插件每秒输出一行 Result 并刷新缓冲区。每行最多 65536 字符，含 1 到 6 个指标，标签和值分别最多 24 和 48 字符。宿主按顺序合并指标，空间不足时截断，请优先输出关键数据。

超过 5 秒没有完整帧或返回非法数据时停止该实例，可在详情页停用并再启用重试。收到标准输入 EOF 时应立即退出，超过 400 毫秒宿主将尝试终止自己启动的插件进程。插件不要创建脱离宿主的后台进程。
## 离线目录

内置插件在 plugins 下，可选插件在 catalog 下。此版可选目录只识别随包提供的 Break 和 Calendar。其他插件放在 plugins 目录中，在插件中心确认来源后启用。参考 src/Plugins/Calendar 使用 StreamWorker.Run 每秒发送一个指标。第三方会话指标在 HUD 的其他插件组件中合并展示。
