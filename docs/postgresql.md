# GamePilot Server 本机 PostgreSQL 操作手册

仅用于 Windows 本机开发，数据库和 HTTPS 均固定连接 IPv4 回环。无公网鉴权。勿导入真实玩家数据。服务器与桌面程序独立，以下操作不需要退出游戏或修改桌面数据库。设计依据见[决策 014](decisions/014-postgresql.md)。

## 一键演练

准备 .NET 8 SDK、PowerShell 7.4+ 和 PostgreSQL 17 的完整 bin 目录。预留 5187 端口。以下命令在仓库根目录执行，示例路径按安装位置调整。

```powershell
$bin = 'C:\Program Files\PostgreSQL\17\bin'
./tests/Analytics/postgres.ps1 -PgBin $bin
# 可选浏览器验收，另需 Node.js 24、npm 和 Chrome
npm --prefix src/Console ci
./tests/Analytics/postgres.ps1 -PgBin $bin -Browser -Timed
```

脚本使用合成数据、随机数据库端口、临时口令和独立目录。结束时关闭测试服务并清理已停机的临时数据目录。日志和演练用归档在 artifacts/pg-check-*。同机请勿并行运行联调脚本。此流程不会给日常联调切库。

## 准备独立开发库

使用独立开发集群。先按[权限与运维手册](server-operations.md)创建四个角色，再由本机管理员建立空 UTF8 数据库 gp_dev，所有者为 gp_owner。migrate 会撤销当前数据库的 PUBLIC 权限，不可在共享业务库操作。使用本机 SCRAM 密码认证，避免使用超级用户运行服务。准备与数据库同主版本的客户端工具。库名须匹配 gp_ 加 1 到 60 个小写字母、数字或下划线。下列变量只设在本次 PowerShell 会话，口令不要写入仓库、命令行参数或日志。

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
dotnet build src/Server -c Release
$server = (Resolve-Path src/Server/bin/Release/net8.0/GamePilot.Server.dll).Path
$env:GP_STORAGE = 'postgres'
$env:GP_PG_BIN = $bin
$env:GP_PG_PORT = '5432'
$env:GP_PG_DATABASE = 'gp_dev'
$env:GP_PG_USER = 'gp_owner'
$env:GP_PG_PASSWORD = Read-Host 'Local database password' -MaskInput
dotnet $server migrate
```

维护命令始终指向 GP_PG_* 指定的 PostgreSQL。HTTPS 服务未设置 GP_STORAGE 时使用 SQLite。显式选用 postgres 后若配置、连接或迁移历史校验失败，服务拒绝启动。结构升级前先用原版本备份，保留匹配的程序和归档。

## 从旧服务端迁移

暂停旧 Server 的写入，保留完整源库。确认路径对应旧服务端的 snapshots 表。不要传入桌面配置库。新环境没有历史数据可跳过导入。

```powershell
$source = (Resolve-Path src/Server/local/analytics.sqlite).Path
dotnet $server import-sqlite $source --dry-run
# 核对 saved、duplicate、stale 和 expired 后再提交
dotnet $server import-sqlite $source --apply
```

试跑会真实执行写入再回滚。源库以只读方式打开。早于 UTC 今天往前 29 天的行跳过。窗口内校验失败或同修订冲突会回滚整批。重复导入不会增加重复行。启动服务前改用 gp_runtime 并按[身份手册](identity.md)配置证书和账号，核对计数，再按[联调说明](analytics.md)构建前端并运行服务。检查 /api/health 的 storage 为 postgres，核对 lab、demo 的 7 天和 30 天窗口以及版本筛选。

## 备份和恢复

```powershell
$archive = Join-Path $PWD "artifacts/backup-$(Get-Date -Format yyyyMMdd-HHmmss).dump"
$env:GP_PG_USER = 'gp_backup'
$env:GP_PG_PASSWORD = Read-Host 'Backup password' -MaskInput
dotnet $server backup $archive
$env:GP_PG_USER = 'gp_owner'
$env:GP_PG_PASSWORD = Read-Host 'Owner password' -MaskInput
# 预建独立空库，切勿先执行 migrate
$env:GP_PG_DATABASE = 'gp_recovery'
dotnet $server restore $archive
```

- 保管同名 .dump 和 .dump.json 文件。仅备份 gamepilot schema，不含角色、访问授权、实例参数和桌面文件。使用受限、加密的目录并单独管理到期删除。文件哈希不能验证发布者身份，只恢复可信来源的归档。
- 恢复要求结构版本匹配。先检查文件摘要和目标库，再用 pg_restore 单事务导入。拒绝带有用户表或自定义 schema 的目标。导入提交后再核对迁移历史、行数和有序全行摘要。任何一步失败都禁止切换。后验检查失败时保留隔离目标排查，重试使用另一个全新空库。
- 看到 Restore verified 后逻辑归档不含 gp_identity，先用 gp_owner 在新库创建账号，再切换到 gp_runtime 启动恢复库对应的 Server，复核上述看板。服务启动会清理过期行。旧版本归档先用相应程序恢复，再用新版本执行 migrate。切换前保留原库并暂停写入。回退时恢复原服务配置和原库。切换后若已有新写入，先停写、保全新库并核对增量，直接回退会遗漏新数据。
- 联调结束后关闭专用终端或清除本次会话的 GP_PG_PASSWORD 等变量。定时轮换和时间点恢复见[运维手册](server-operations.md)。尚未验证跨机容灾。
