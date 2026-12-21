# GamePilot Server 本机认证与恢复演练

仅限 Windows、PowerShell 7.4+、专用 PostgreSQL 17 开发集群及合成数据。先看[迁移手册](postgresql.md)。完整测试会临时创建角色和数据库，无需提前配置任何密码或系统任务。

```powershell
npm --prefix src/Console ci
./tests/Analytics/postgres.ps1 -PgBin $bin -Browser -Timed
```

## HTTPS 与用户身份

服务端强制回环 HTTPS。先按下文建库和迁移，再参阅[证书、用户及设备手册](identity.md)。逻辑备份不含账号或设备授权，物理备份包含整个实例。

## 数据库权限

管理员在全新独立集群的 psql 中执行以下命令，确认使用 SCRAM。脚本创建角色，不修改已有同名身份。若发生冲突，先检查原角色及授权，避免直接复用旧超级用户。

```sql
\set ON_ERROR_STOP on
\i tools/postgres/roles.sql
\password gp_owner
\password gp_runtime
\password gp_backup
\password gp_physical
CREATE DATABASE gp_dev OWNER gp_owner ENCODING 'UTF8';
```

| 角色 | 用途 | 权限边界 |
|---|---|---|
| gp_owner | migrate、import-sqlite、restore、account | 独立数据库所有者，无管理员和复制权限 |
| gp_runtime | HTTPS 服务 | 读结构和快照、插入、更新指定列、调用过期清理函数 |
| gp_backup | backup、schedule | 读取迁移历史和快照，无业务写入权限 |
| gp_physical | pg_basebackup | 专用复制账号，能读取整个实例，禁止交给 API |

按[手册](postgresql.md)设置端口、库名和工具目录。每次换角色均替换 GP_PG_USER 和 GP_PG_PASSWORD。首次 migrate 及逻辑恢复时会重新应用授权，撤销当前库 PUBLIC 连接、临时表和 public schema 权限。不要使用共享库。旧库先用对应旧程序备份，在新独立集群创建同版本空目标后用 gp_owner 恢复。校验授权成功再启动 gp_runtime。若命令失败，隔离目标并排查，不能依据单条恢复行数日志判定成功。

## 定时备份与轮换

在单独的 gp_backup 终端执行。每个实例使用独立的、访问受限的本机绝对目录。下例启动后立即备份，此后每次完成后等待 1440 分钟，保留最近 7 份有效自动归档。Ctrl+C 请求停止。可追加正整数执行次数，例如 1 可由外部任务管理器调用一次。没有自动安装常驻服务。

```powershell
$folder = Join-Path $PWD 'artifacts/scheduled'
dotnet $server schedule $folder 1440 7
```

同库同目录只允许一个调度进程。间隔 1 至 10080 分钟，保留 2 到 365 份。自动文件使用 auto- 前缀和 UTC 时间戳，禁止手动复用此命名。先确认最新归档和清单哈希，再按新旧顺序轮换有效文件对。保留残缺、损坏或其他结构版本的文件供排查。持续模式将单轮失败写入标准错误，下个周期重试。监控进程退出、最后成功时间和磁盘空间。定期用独立空库做完整恢复演练。

## 时间点恢复

物理恢复涉及整个集群。仅支持默认参数的独立 PostgreSQL 17 主库、单时间线、无外部表空间、无自定义扩展依赖。基线及 WAL 可能包含所有角色信息和过期数据，必须隔离保管。不要将其加入版本控制。为同一集群预建独占 WAL 目录，允许数据库服务账号写入。以下是本机 postgresql.conf 示例，替换为实际目录并在维护窗口重启专用测试库。pg_hba.conf 需允许 gp_physical 从 127.0.0.1 通过 SCRAM 进行 replication 连接。

```ini
archive_mode = on
archive_library = 'basic_archive'
basic_archive.archive_directory = 'D:/gp-lab/wal'
```

1. 在可信终端执行物理备份。脚本使用流式 WAL 和 SHA-256 清单，调用 pg_verifybackup。使用新的基线目录。检查 pg_stat_archiver 和归档文件，定期重复备份。
2. 确认目标时刻晚于基线结束时间。保全从基线到目标之后的完整日志，记录 UTC 偏移。演练里管理员在后续事务提交后调用 pg_switch_wal() 并等待归档。源盘损坏时未归档的事务可能丢失。
3. 用空闲端口和全新目录准备副本。下例目标时间由操作者输入。脚本会重写副本的连接及恢复配置并关闭副本归档。原库与基线保持不变。

```powershell
$base = 'D:\gp-lab\base-01'
$env:GP_PHYSICAL_PASSWORD = Read-Host 'Replication password' -MaskInput
try {
  ./tools/postgres/pitr.ps1 -PgBin $bin -Port 5432 -Base $base
} finally { Remove-Item Env:GP_PHYSICAL_PASSWORD }

# 独立执行恢复阶段，选择已归档的目标时刻
$target = [datetimeoffset]::Parse((Read-Host 'Target ISO 8601 with UTC offset'))
$copy = 'D:\gp-lab\replay-01'
./tools/postgres/pitr.ps1 -PgBin $bin -Port 55439 -Base $base -Wal 'D:\gp-lab\wal' -Destination $copy -Target $target
& "$bin/pg_ctl.exe" -D $copy -l "$copy/recovery.log" -w start
& "$bin/pg_isready.exe" -h 127.0.0.1 -p 55439
```

4. 等待就绪。确认日志显示达到目标，查询 pg_is_in_recovery() 返回 false，检查目标前后的业务标记及看板。若目标无法达到，检查连续归档，使用新目录重试。不要放宽目标或切换线上连接。演练完成后执行 `& "$bin/pg_ctl.exe" -D $copy -m fast -w stop`，仅关闭副本。
5. 物理恢复会产生新时间线。若需在副本上启动 Server，应先按[恢复隔离](identity.md)使旧凭据失效。新时间线需单独制定归档计划。勿复用原库的 WAL 目录。

## 物理基线和 WAL 自动轮换

仅用于本机 Windows x64、PostgreSQL 17、时间线 1、16 MiB WAL、无外部表空间的专用集群。为单个实例准备独占本地目录，wal 子目录须为 basic_archive 实际写入位置。bases 子目录由脚本管理，勿放手工备份或链接。限制写入权限，轮换期间不要并行恢复或执行其他清理。以下命令以 gp_physical 凭据运行，不注册系统任务。

```powershell
$vault = 'D:\gp-lab'
$env:GP_PHYSICAL_PASSWORD = Read-Host 'Replication password' -MaskInput
try {
  ./tools/postgres/rotate.ps1 -PgBin $bin -Root $vault -Port 5432 -Keep 3 -Minutes 1440 -Cycles 0
} finally { Remove-Item Env:GP_PHYSICAL_PASSWORD }
```

默认执行一次。Cycles 为 0 时持续运行，每轮完成后等待指定分钟数。加 -CheckOnly 可以只验证已有链。异常会停止进程，需要监控退出及可用空间。运行前确认保留份数能覆盖期望时间窗口，手工连续执行也会推动淘汰。

每轮先生成 pending 基线，再验证各份清单、集群标识、时间线、各段头部及从最老起点至最新基线结束位置的 pg_waldump 结果。发现缺段、混库、异常目录或未完成归档时停止淘汰。只移除超出保留份数的受管基线及其起点至最早保留基线起点之前的完整 WAL 段。保留至少两份，窗口外的历史文件、首次接管前的日志、失败的 pending 目录和其他文件需另行审查。此检查不能代替定期恢复演练。

参考 [PostgreSQL 连续归档](https://www.postgresql.org/docs/17/continuous-archiving.html)、[basic_archive](https://www.postgresql.org/docs/17/basic-archive.html) 和 [HTTP 认证](https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/Authentication)。
