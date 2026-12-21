# 本机账号、设备授权和 HTTPS

适用于 Windows 开发环境和合成数据。服务只监听 https://127.0.0.1:5187/ 。不支持明文回退。以下操作不需要重启日常 GamePilot 或 Rally Pilot。

## 证书

服务端使用含私钥、有效期内、包含 127.0.0.1 地址的 PFX。浏览器交互使用受本机信任的证书。无受信证书时，自动化演练可用独立临时证书和特定证书指纹，不修改系统信任。不要忽略证书警告或全局关闭校验。

```powershell
$env:GP_TLS_PASSWORD = Read-Host 'PFX password' -MaskInput
$env:GP_TLS_PFX = Join-Path $PWD 'artifacts/loopback.pfx'
# 只在需要生成本机自签名测试证书时执行以下两行
$public = ./tools/postgres/local-tls.ps1 -Path $env:GP_TLS_PFX
$public.Sha256
```

生成器不覆盖已有文件，证书有效期 30 天。私钥和口令留在服务端，限制目录访问。独立调试客户端默认验证系统信任链。自签名测试时通过可信渠道取得上述 SHA-256 指纹，客户端设置 GP_TLS_SHA256，仍验证地址和有效期。轮换证书后更新指纹并重启调试进程。浏览器不读取此变量。

## PostgreSQL 账号

按[数据库手册](postgresql.md)准备好 gp_owner、库名、工具路径和 $server。已有库也要先执行 migrate，创建独立 gp_identity 结构及权限。用户名为 3 到 32 位小写字母、数字、下划线或短横线，以字母开头。密码为 16 到 128 位可打印 ASCII，不能含空格。通过标准输入传入，不写入命令参数。

```powershell
dotnet $server migrate
Read-Host 'Operator password' -MaskInput | dotnet $server account create analyst viewer
Read-Host 'Player password' -MaskInput | dotnet $server account create driver player
Read-Host 'Admin password' -MaskInput | dotnet $server account create manager admin
```

运行终端使用 GP_STORAGE=postgres、gp_runtime 及其专用密码、上述 PFX 配置，执行 `dotnet $server`。浏览器使用 analyst 及对应密码访问看板。Basic 凭据由浏览器缓存，建议使用独立隐私窗口并在结束后关闭。只有 GET /api/health 允许匿名访问。单进程每分钟最多接受 120 次 Basic 校验，限流时返回 429。

在独立管理终端用 gp_owner 维护账号。下列命令按需单独执行。停用或重置会同时撤销该用户全部设备。重新启用后需重新签发。账号只能由管理员创建，未提供公开注册或邮件找回。

```powershell
dotnet $server account disable driver
Read-Host 'New password' -MaskInput | dotnet $server account reset driver
dotnet $server account enable driver
```

## 浏览器入口

更新已有开发库时重新运行 migrate 并重新构建 Console。服务启动后访问 [本机 HTTPS 入口](https://127.0.0.1:5187/)。不同账号测试使用独立浏览器上下文，避免复用 Basic 凭据。

| 角色 | 登录后页面 | 操作 |
|---|---|---|
| player | 账号中心 | 查看本人的设备和历史，按 1、7、30 或 90 天签发令牌，撤销单台设备 |
| viewer | 产品洞察 | 查看统计，不能访问玩家管理 |
| admin | 玩家管理 | 搜索、按状态过滤、分页、停用与启用玩家、撤销全部设备、查看最近 12 条管理记录，切换产品洞察 |

设备令牌只在签发时提供，弹窗默认遮挡，关闭或两分钟后清除。复制后自行管理系统剪贴板。设备令牌不会写入网页持久存储。开发客户端可继续使用下方工具完成本次会话授权。网页签发不会自动连接桌面端。

管理员通过 GET /api/admin/players 获取玩家页面和操作记录。search 为账号子串，state 取 all、enabled 或 disabled，page 从 0 开始，每页 15 条。POST 同一路径提交 name、generation 和 action，要求 X-GamePilot-Local 为 1。可用操作为 disable、enable、revoke。停用同时撤销有效授权，启用不会恢复之前的令牌。恢复后待重置的账号须由所有者处理。管理记录与账号一起保存在 gp_identity，逻辑统计备份不含这些记录。

## 设备

在仅含客户端配置的 PowerShell 7.4+ 终端操作。玩家凭据用于设备管理，签发的设备令牌仅用于上报。脚本把新令牌写入当前会话的 GP_INGEST_KEY，输出设备编号和到期时间。仅从该会话启动需要联调的客户端，之后清除变量。不会自动开启统计。

```powershell
$credential = Get-Credential -UserName driver -Message 'GamePilot local'
$device = ./tools/analytics/device.ps1 -Credential $credential -Label 'Desktop' -Days 30
./tools/analytics/device.ps1 -Credential $credential
# 按需撤销，使用列表中的设备编号
./tools/analytics/device.ps1 -Credential $credential -Revoke $device.id
Remove-Item Env:GP_INGEST_KEY -ErrorAction SilentlyContinue
```

| 接口 | 作用 |
|---|---|
| GET /api/me | 当前账号与角色 |
| GET /api/me/devices | 自己的设备、签发及到期时间、撤销时间 |
| POST /api/me/devices | 玩家提交 label 和 days，1 到 90 天，只返回一次明文令牌 |
| DELETE /api/me/devices/{id} | 撤销自己的设备，跨账号和不存在的编号均返回 404 |

管理写入要求 X-GamePilot-Local 请求头为 1。账号使用 HTTPS Basic，设备使用 Bearer。服务端只保存高熵随机令牌的摘要，每次上报查库。撤销生效后后续请求遭拒，已受理请求可能完成。令牌可复制，不提供硬件绑定。按日统计不写入用户名或设备管理编号。上报数据仍是开发调试样本。

## 恢复隔离

逻辑备份只包含 gamepilot，恢复到空库后需要重新开通用户。物理恢复会连同旧身份一起恢复。若数据库时间线改变，服务启动被阻止。先核对副本端口、库名和业务标记，仅在确定要使用的新副本上以 gp_owner 执行 `dotnet $server account quarantine-recovery`。该操作会清空该库恢复出的应用密码摘要、禁用全部应用账号、撤销全部设备并绑定新时间线。逐个核实用户，再 reset 和 enable。数据库角色自身密码需单独轮换。相同时间线的文件复制不触发该机制，禁止直接接管未经验证的副本。

## SQLite 兼容测试

只用于历史基线比对。保留 GP_VIEW_KEY、GP_INGEST_KEY 两个不同的 64 位十六进制随机值，用户名 viewer。仍需 HTTPS。SQLite 不提供账号与设备接口。自动化测试自行设置并恢复环境变量。
