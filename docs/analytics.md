# GamePilot Server 与 Console 本机联调

仅供单用户 Windows 开发机使用。服务与看板同源，只使用 IPv4 回环地址。PostgreSQL 登录页、会话状态、注册及找回入口允许匿名访问，业务数据要求[身份验证](identity.md)。勿开放端口、反向代理、映射公网或放入真实用户数据。桌面默认启动不发送，原有本地统计不受影响。

服务端选用 [PostgreSQL](postgresql.md)。以下快速验证使用独立 SQLite 基线，日常联调未指定 GP_STORAGE 时保留 SQLite 行为。两种存储共用同一套 HTTPS 统计接口。

## 快速验证

使用 .NET 8 SDK、PowerShell 7、Node.js 22.12+ 或 24 和 npm，在仓库根目录运行。浏览器测试使用已安装的 Chrome，也可以将 GP_BROWSER 环境变量设为 msedge。预留本机 5187 端口。

```powershell
npm --prefix src/Console ci
./tests/Analytics/check.ps1
./tests/Analytics/check.ps1 -Browser
```

两次运行各自使用 artifacts 下的独立数据库，结束时自动关闭测试服务。第二次会构建前端、生成模拟日快照、通过实际 HTTPS 写入，再使用无头浏览器验证。截图和独立的 GamePilot-Console.html 位于 artifacts/analytics-preview，可离线切换周期和版本。离线副本只包含 demo 汇总。

## 交互运行

PostgreSQL 的同一入口按角色展示账号中心、只读洞察或玩家管理，见[身份手册](identity.md)。浏览器集成测试会额外创建临时管理员，角色页面截图位于 artifacts/portal-preview。

按[身份手册](identity.md)配置 HTTPS。PostgreSQL 用 gp_owner 完成迁移和账号创建，再以 gp_runtime 启动。SQLite 兼容环境使用独立临时凭据。自动化测试会自行生成证书及凭据。

```powershell
npm --prefix src/Console run build
dotnet run --project src/Server -c Release
```

在完成[设备授权](identity.md)并配置证书信任的客户端终端执行 `dotnet run --project tests/Analytics -c Release -- --demo`，打开 [本机看板](https://127.0.0.1:5187/)，使用运营账号登录。同一日重复生成使用稳定键。SQLite 模式的服务端数据库在 src/Server/local/analytics.sqlite。用 Ctrl+C 结束服务。前端产物在 src/Server/wwwroot，不进入桌面发布包。

只在隔离的开发环境联调桌面端。启动开发构建时附加 `--analytics-lab`，在设置的隐私页开启本地统计，再单独开启开发联调。完成新操作后选择立即同步，或等待一分钟的空闲检查。游戏、采集和维护期间延后。看板切换至本机联调并刷新。请勿为了联调中断正在运行的游戏或采集。联调不会从 SQLite 补传历史。关闭联调清空待发数据，已接收的记录继续按服务端保留规则处理。

## 接口与边界

- `GET /api/health` 返回服务名、协议版本和 storage 存储类型。
- `POST /api/v1/{source}/days` 使用 application/json 和请求头 `X-GamePilot-Local: 1`。还需 Authorization Bearer 上报密钥。X-GamePilot-Local 仅用于区分本机协议。请求体上限 8 KiB。格式见 [Protocol.cs](../src/Core/Analytics/Protocol.cs)。例如模拟请求如下，日期须替换为当前 UTC 日期，标识应使用新的随机 UUID。

```json
{
  "schema": 1, "installation": "7182b23c-6a94-4d54-a58e-f300663a9372",
  "version": "0.7.5", "revision": 1,
  "snapshot": {"day":"2026-01-01","items":[
    {"key":"guide.read","eligible":true,"attempted":true,"succeeded":true,"failures":0}
  ]}
}
```

- 每日快照是该日的完整状态。来源 demo 允许最近 30 个 UTC 日期，lab 允许最近 7 个。按来源、日期和标识唯一。新修订覆盖，旧修订返回 stale，相同内容重试返回 duplicate，同一修订内容不同返回 409。非法键、重复功能、未知字段、越界错误码、未来日期和无尝试快照拒绝写入。
- `GET /api/v1/{source}/overview?days=7` 支持 7 或 30 天，可选 version 参数，返回去重指标、补零趋势、版本列表与功能汇总。按日快照版本过滤，同一标识跨版本可能重叠。返回值没有单个安装标识。
- 活跃按周期至少完成一次任务的样本去重。主动与自动可以重叠，多日使用至少两天成功。适用覆盖率以适用且活跃样本为分母，复用率以该功能成功样本为分母，尝试成功率以尝试样本为分母。失败后成功可同时计入两列。无分母显示横线。
- 服务启动和跨日读写时清理超过 30 个 UTC 日期的记录。SQLite 只用于小规模本机验证，按窗口读取快照后在进程内聚合。PostgreSQL 直接在数据库中聚合，见[决策 014](decisions/014-postgresql.md)。
