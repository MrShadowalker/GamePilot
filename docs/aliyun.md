# 阿里云预发布准备

本阶段只生成本地产物，未开通实例、配置域名、外发邮件或修改任何云资源。准备首次云上联调时，先提醒项目负责人并列出用途、预计费用和回收日期。没有实际测试窗口时无需提前购买 RDS。

## 本地验收

使用 .NET 8 SDK、PowerShell 7.4+、Node.js 24 和 PostgreSQL 17 完整工具目录。在仓库根目录准备 npm 依赖。浏览器测试使用本机 Chrome。

```powershell
npm --prefix src/Console ci
./tests/Analytics/aliyun.ps1
./tests/Analytics/postgres.ps1 -PgBin $bin -Browser
./deploy/aliyun/bundle.ps1
```

第一项脚本临时生成证书和模拟配置，验证预检成功及错误域名、无效 CA、错误角色等失败路径。preflight 在创建数据库连接、邮件服务和监听端口前返回。它不验证 DNS、私网可达性、RDS 实际权限、真实证书链或邮件收件率。第二项使用临时数据库和本地邮件目录。第三项产生 artifacts/ecs-* 框架依赖包，无系统任务、远程复制或发布步骤。

## 架构

浏览器通过 HTTPS 访问 ECS 上的 Nginx，Nginx 使用受信任的同域名证书转发至本机 Kestrel 的 127.0.0.1:5187。公网只需业务 HTTPS 入口。Server 经私网访问 RDS PostgreSQL。邮件由后台进程通过 STARTTLS 发送。桌面统计 SDK 仍固定访问本机，没有将现有客户端改接公网。

[配置样例](../deploy/aliyun/server.env.example)、[systemd 单元](../deploy/aliyun/gamepilot.service)和 [Nginx 样例](../deploy/aliyun/nginx.conf.example) 是待审阅模板。使用仍受支持的 Linux、ASP.NET Core 8 运行时及独立非特权用户。按发行版核对 dotnet 路径、CA 包路径及文件权限。Nginx 与 Kestrel 使用匹配 GP_PUBLIC_HOST 的证书，保留原 Host。配置中的域名必须替换。Nginx 配置包含按来源地址的认证限流，上游若有其他代理，需先核验实际来源地址。服务启动前运行 `dotnet GamePilot.Server.dll preflight`。真实环境还应执行 systemd-analyze verify、nginx -t 和内部 HTTPS 冒烟测试。

## 配置与权限

| 变量 | 预发布要求 |
|---|---|
| GP_PROFILE、GP_STORAGE | aliyun、postgres，禁止 SQLite 回退 |
| GP_PUBLIC_HOST | 实际 HTTPS 域名，不带路径或端口，决定请求校验和邮件链接 |
| GP_TLS_PFX、GP_TLS_PASSWORD | 带私钥的服务证书及独立口令 |
| GP_PG_HOST、GP_PG_PORT | 专用私网地址和端口，当前支持以 .rds.aliyuncs.com 结尾的域名 |
| GP_PG_CA | RDS CA 证书 PEM 绝对路径，首张证书需为有效 CA |
| GP_PG_DATABASE、GP_PG_USER、GP_PG_PASSWORD | 独立 gp_ 前缀库，运行账号 gp_runtime，独立密码 |
| GP_RECOVERY_ID | 每个独立数据库环境的恢复标记，8 至 48 位小写字母、数字、下划线或短横线 |
| GP_MAIL_KEY_DIR | 私有持久化目录，服务账号独占读写，示例使用 systemd StateDirectory。证书轮换前应先排空队列并验证密钥解密 |
| GP_WECHAT_APP_ID、GP_WECHAT_SECRET | 可选，默认留空。网站应用通过审核后才配置，回调地址使用同一 HTTPS 域名下的 /api/auth/wechat/callback。反向代理及监控不要记录查询串 |
| GP_SMTP_FROM、GP_SMTP_PASSWORD | 已核验的杭州邮件推送发信地址及 SMTP 专用密码 |

敏感值不应写入 Git、镜像或命令行。样例仅列键名，运行时通过受限配置文件或密钥服务注入。服务进程只使用运行角色，维护凭据分开保管。云配置禁止本地邮件文件目录。杭州站点使用 smtpdm.aliyun.com 的 80 端口并强制 STARTTLS，协商失败时不降级明文。外部联调前核实发信域名、DNS、退信与额度。参考[阿里云发信端点](https://help.aliyun.com/zh/direct-mail/smtp-endpoints)。

## 首轮真实联调前的确认项

1. 复核 ECS 系统支持周期、内存、磁盘、地域和 VPC。优先选择同地域同 VPC 的独立测试库，白名单仅允许必要私网来源。确认私网域名匹配 RDS 证书，使用 VerifyFull。域名后缀本身不能证明地址是私网。参考[私网连接](https://help.aliyun.com/zh/rds/apsaradb-rds-for-postgresql/how-do-i-connect-to-an-apsaradb-rds-instance)与[证书校验](https://help.aliyun.com/zh/rds/apsaradb-rds-for-postgresql/connect-to-an-apsaradb-rds-for-postgresql-instance-over-ssl-connections)。
2. 不要在 RDS 上执行本地集群的 roles.sql。用独立 gp_owner 作为库所有者，gp_runtime 为普通登录。维护终端配置同一 RDS、CA 和恢复标记，以所有者执行 migrate 和 account。确认角色成员、public schema 和建函数权限符合服务检查。若 RDS 限制导致不兼容，停止联调并记录差异，不向应用授予管理员权限。
3. 云配置仅提供迁移与账号维护。备份、日志留存和恢复在托管侧安排。不要对托管实例运行本地物理轮换。正常重启与托管故障切换沿用原恢复标记。由历史备份恢复的库必须先隔离、更换标记，再以所有者执行 account quarantine-recovery，核对旧授权全部失效后按需重设账号。复用旧标记会使恢复隔离失效。
4. 先用限制访问的测试域名和合成账号检查真实收件、链接域名、登录、权限、退出和回滚。上云前另行安排监控、投递告警和密钥恢复演练、管理员二次验证、证书续期和可撤销的客户端联网授权。未完成这些验收时不开放公众注册。
