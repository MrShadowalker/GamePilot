# GamePilot 插件协议 · API 1 与 API 2

桌面端负责页面、用户选择和刷新时机。Core 负责清单发现和进程生命周期。Sdk 提供可序列化数据结构和 Worker.Run 帮助方法。Storage 与 Rally 是两个独立的参考实现。

## 复用玩家身份与偏好

在清单增加可选的 PlayerOptions。下列片段合并到已有清单中。省略此项时保持原协议。空数组表示只请求插件专属玩家代号。

```json
{
  "PlayerOptions": [
    {"Key":"clock","Title":"时间格式","Choices":["24h","12h"]}
  ]
}
```

每个插件最多 16 项，每项 1 至 16 个选项。键以英文字母开头，后续允许英文、数字和下划线。值使用英文、数字、下划线、点或连字符。键和值均不超过 32 字符。稳定值用于跨版本同步，避免复用含义已经改变的键。宿主忽略清单未声明或已移除的值。

- API 1 的 library 与 report 读取 Query.Player。API 2 的 session 每批读取 Snapshot.Player。API 1 持续流没有更新授权的通道，需升级为 API 2 才可声明此项。
- Player 为空时使用默认行为。授权后通过 Player.Alias 区分当前插件下的玩家，通过 Player.Get("clock") 读取选项。不要把代号发布到公共消息总线，也不要跨账号缓存上一次的偏好。
- 插件没有直接修改服务器资料的接口。宿主通过 GET 和 POST /api/me/plugins/{plugin}/preferences 读写。修订号为 0 表示首次创建，已有版本需匹配。服务端决定账号与代号，宿主负责按键合并和确认。已有开发库先执行 migrate。
- 第三方偏好使用公钥指纹和插件 ID 派生的独立命名空间。宿主按具体清单分发上下文，授权不会传给其他插件，第三方插件使用固定的最小环境，在无额外能力的 Windows AppContainer 内启动。参见[离线审核和吊销](plugin-kit.md#本机审核与吊销)。只运行可信来源的插件。

```csharp
var format = batch.Player?.Get("clock") == "12h" ? "hh:mm tt" : "HH:mm";
```

CompetitionRule 和 PerformanceSample 用于描述同条件成绩。本地 LocalDuel 要求双方分别同意才比较，拒绝不完整、非实测、模式、条件、单位或规则版本不同的记录。样例验证只检查规则，不验证比赛真伪。尚无公开发布接口。

构建解决方案后运行 `dotnet run --project tests/Checks -c Release -- --players src/Plugins` 检查三个实际插件与五类比较样例。tests/Analytics/postgres.ps1 另行覆盖双客户端的偏好、身份与冲突。

## 添加插件

请先按[离线开发指南](plugin-kit.md)生成项目、核对版本、编译、签名并验证完整目录。

推荐打包为 .gppkg，在插件中心使用本地安装向导。兼容旧式手工目录 plugins/<Id>，需包含签名、清单、GamePilot.<Id>.exe 和全部依赖。手工目录重启发现，不参与托管升级。第三方默认停用。Rally、Storage、Session、Calendar、Break 为内置保留名，请勿用外部程序覆盖。第三方启用授权绑定 ID、公钥指纹和包摘要。换包后重新确认，旧 ID 授权不会沿用。

```json
{
  "Id": "Example",
  "Publisher": "DemoStudio",
  "PluginVersion": "1.0.0",
  "MinHost": "0.7.5",
  "MaxHostExclusive": "1.0.0",
  "Permissions": ["library.read"],
  "Name": "游戏数量",
  "Description": "统计当前游戏库。",
  "Api": 1,
  "Scope": "library"
}
```

Scope 为 library 时提供游戏列表，Folder 字段置空。report 时提供空游戏列表。内置插件沿用配置的 runs.json 路径，第三方插件仅获得临时副本的路径，文件不存在时传空值，超过 32 MiB 拒绝启动。每个第三方进程独占临时容器与单进程 Job，内存限制 384 MiB，隔离失败时不降级执行。请只安装可信程序。

## 安装依赖与运行能力

可在签名前向清单添加 Dependencies。以下示例要求本机安装游玩计时组件。第三方依赖的 PublisherKey 使用发布者公钥的 64 位十六进制 SHA-256 指纹。GamePilot 保留给内置组件。

```json
{
  "Dependencies": [
    { "Id": "Session", "PublisherKey": "GamePilot", "MinVersion": "1.0.0", "MaxVersionExclusive": "2.0.0" }
  ]
}
```

每个插件最多声明 32 个直接依赖，标识不能重复或指向自身。版本下限包含，上限不包含。运行时仍需按主题声明输入和权限。依赖某个插件不等于获得其输出，也不会自动获得其玩家授权。当前从本地已安装项和用户选中的确定版本进行校验，不联网搜索版本。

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

## API 1 会话插件

参考 src/Plugins/Calendar。清单 Scope 设为 session，可用 GameIds 字符串数组限定适用的游戏 ID。省略时适用于全部游戏。全局开启并且游戏详情没有停用时，每个运行的游戏与插件组合拥有独立子进程。

宿主发送一行 Query，仅包含当前游戏，Folder 为空，保持标准输入打开。插件每秒输出一行 Result 并刷新缓冲区。每行最多 65536 字符，含 1 到 6 个指标，标签和值分别最多 24 和 48 字符。宿主按顺序合并指标，空间不足时截断，请优先输出关键数据。

超过 5 秒没有完整帧或返回非法数据时停止该实例，可在详情页停用并再启用重试。收到标准输入 EOF 时应立即退出，超过 400 毫秒宿主将尝试终止自己启动的插件进程。插件不要创建脱离宿主的后台进程。
## 离线目录

内置插件在 plugins 下，可选插件在 catalog 下。此版可选目录只识别随包提供的 Break 和 Calendar。其他插件放在 plugins 目录中，在插件中心确认来源后启用。参考 src/Plugins/Calendar 使用 StreamWorker.Run 每秒发送一个指标。第三方会话指标在 HUD 的其他插件组件中合并展示。

## API 2 会话插件

参考 src/Plugins/Session 和 src/Plugins/Break。新插件可按下例声明。API 1 继续用于 library、report 以及旧的单向 session。两种版本的会话插件均可通过 GameIds 限定游戏。

```json
{
  "Id": "MyTimer",
  "Publisher": "DemoStudio",
  "PluginVersion": "1.0.0",
  "MinHost": "0.7.5",
  "MaxHostExclusive": "1.0.0",
  "Permissions": ["session.read","signals.publish","signal.read.wellbeing.break"],
  "Name": "自定义计时",
  "Description": "显示本次游玩的分钟数",
  "Api": 2,
  "Scope": "session",
  "Domains": ["activity"],
  "Requires": ["core.session"],
  "Optional": ["wellbeing.break"],
  "Provides": ["example.minutes"]
}
```

能力名称使用小写英文标识符，分段用点连接，可含数字、下划线、连字符。每个名称最多 80 个字符。输入和输出共最多 48 个名称，不能重复。core. 前缀由宿主保留。Domains 是分类标签，API 1 也可声明，但只有 API 2 支持输入输出能力声明。

1. 宿主按游戏过滤未启用、未安装及不匹配的插件。两个提供者争用同一能力时两者都被阻止。仅必需依赖参与拓扑排序。可选依赖缺失时仍会启动。
2. 标准输入首行是 Query，Api 为 2，Games 仅含当前游戏，Folder 为空。此后宿主每次发送一行 Snapshot，插件回一行 Reply。响应后约 1 秒请求下一次。首行 Query 不需要响应。收到 EOF 应退出。
3. Snapshot.Frames 仅包含声明的输入。必需输入尚无值时宿主暂停请求、清空上次输出并显示等待状态。可选输入可能缺席。每个 Frame 带 Version（当前为 1）、GameId、SessionId、Source、Sequence、ElapsedMs 和 Data。Sequence 在一个游戏会话内递增，重复读取缓存可能得到相同序号。
4. Data 和 Reply.Outputs 的元素都是 Signal。Topic 是能力名，Value 是 JSON 对象，Quality 为 0 实测、1 推导或 2 不完整。宿主设置来源和时间。一次响应替换该插件上一批全部输出。空数组撤销全部输出。未声明或重复输出会使本次插件实例停止。
5. Reply.Display 是 Api 为 2 的 Result。整行最多 65536 字符，显示指标沿用 API 1 会话限制。请求超过 5 秒或协议错误会清除该来源。每次只保留最新值，不保证中间帧全部送达。

```csharp
using GamePilot.Sdk;
return SnapshotWorker.Run(batch =>
{
    var clock = batch.Get<SessionClock>(Topics.Clock)!;
    long minutes = clock.ElapsedMs / 60000;
    return new Reply(
        new Result(2, "计时", [new Metric("分钟", minutes.ToString())]),
        [Signal.From("example.minutes", new { minutes }, SampleQuality.Derived)]);
});
```

## 驾驶样本契约

driving.telemetry 对应 DrivingSample。SpeedMps 是非负米每秒，Throttle 和 Brake 范围为 0 至 1，Steering 为 -1 至 1，StagePositionM 是相对起点的有符号米数。所有字段可为空。缺失信息不能用于推断玩家没有操作。

离线适配器按列名读取数字 CSV，t 为赛段秒数，要求至少存在 kmh 或 brake 列，另支持 gas、steer、d。t 可重复但不能倒退。空字段表示未知。界面限制单文件 64 MiB，v0.5 起驾驶中心将分析摘要保存在 GamePilot 本机档案。可以在测试命令末尾追加一个或多个本地 CSV 文件路径，复用同一套回放代码。请勿把实跑数据提交到公开仓库。

## v0.5 实时输入

在 DR2 运行并启用 Rally 插件时，宿主为该游戏保留 driving.telemetry 能力。通过 Requires 或 Optional 订阅。v0.6 起宿主来源为 $driving，支持 DR2、WRC 和地平线 5，各游戏使用独立会话，仅提供最近有效样本，不保证每个原始帧都被传递。等待心跳、无样本或心跳过期时撤销输入，插件需处理缺失。缺少赛段位置时标为部分数据，断流时撤下快照。请勿重复监听游戏端口。[采集托管](rally-managed.md)由宿主管理，订阅本身不会启动脚本。详细口径见[驾驶中心](driving.md)。
