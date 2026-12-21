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

## 玩家注册、登录与密码找回

已有开发库先用 gp_owner 再次执行 migrate，并构建新版 Console。浏览器打开 [HTTPS 入口](https://127.0.0.1:5187/)，选择注册账号。先提交邮箱，再通过邮件链接设置用户名和 16 至 128 个字符的密码。只允许注册 player。登录支持用户名或已验证的邮箱。忘记密码时输入已验证的玩家邮箱，通过邮件链接设置新密码。所有旧浏览器会话和设备授权随重置失效，需重新登录和授权。未绑定邮箱的命令行账号及管理账号由维护人员重置。

本机默认将测试邮件写入服务工作目录的 local/mail，也可通过 GP_MAIL_DIR 指定私有目录，禁止放到静态站点中。只使用合成地址，不发送外部邮件。收到邮件后在可信浏览器打开其中的链接，勿将含凭证的邮件或链接转发、截图或提交到仓库。测试邮件过期后在后续投递时清理。云端设置见[预发布检查](aliyun.md)。

- 注册和重置链接按用途隔离，15 分钟有效，仅能成功使用一次。链接凭证位于 URL 片段，页面读取后清除片段，数据库只保存摘要。同一邮箱同一用途 60 秒内不重复发信。提交成功只表示已接收请求。未注册邮箱的找回请求返回相同提示。
- 登录管理显示当前和其他会话的登录时间与活动时间，支持结束其他会话及退出当前登录。Cookie 启用 Secure、HttpOnly 和 SameSite Strict。空闲 30 分钟或累计 7 天后失效。登录时清理过期会话及超过最近 10 条的旧记录。退出浏览器登录不撤销设备令牌。
- POST /api/auth/email、complete、login 和 logout 使用 JSON 或空请求体，并要求 X-GamePilot-Local 请求头为 1。GET /api/auth/status 返回当前会话身份或空值。GET /api/me/sessions 和 DELETE /api/me/sessions/{id} 仅能操作自己的会话。请求来源必须与配置匹配。账号限流返回 429。

## PostgreSQL 账号

按[数据库手册](postgresql.md)准备好 gp_owner、库名、工具路径和 $server。已有库也要先执行 migrate，创建独立 gp_identity 结构及权限。用户名为 3 到 32 位小写字母、数字、下划线或短横线，以字母开头。密码为 16 到 128 位可打印 ASCII，不能含空格。通过标准输入传入，不写入命令参数。

```powershell
dotnet $server migrate
Read-Host 'Operator password' -MaskInput | dotnet $server account create analyst viewer
Read-Host 'Player password' -MaskInput | dotnet $server account create driver player
Read-Host 'Admin password' -MaskInput | dotnet $server account create manager admin
```

运行终端使用 GP_STORAGE=postgres、gp_runtime 及其专用密码、上述 PFX 配置，执行 `dotnet $server`。浏览器使用 analyst 及对应密码访问看板。浏览器使用会话登录。仅本地开发工具保留 Basic 兼容。单进程每分钟最多接受 120 次登录、凭证完成与 Basic 校验，另设每分钟 30 次邮件请求限制。

在独立管理终端用 gp_owner 维护账号。下列命令按需单独执行。停用或重置会同时撤销该用户全部设备。重新启用后需重新签发。此命令行流程独立于玩家邮箱注册。

```powershell
dotnet $server account disable driver
Read-Host 'New password' -MaskInput | dotnet $server account reset driver
dotnet $server account enable driver
```

## 浏览器入口

更新已有开发库时重新运行 migrate 并重新构建 Console。服务启动后访问 [本机 HTTPS 入口](https://127.0.0.1:5187/)。不同账号测试使用独立浏览器上下文，避免复用已有会话。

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

管理写入要求 X-GamePilot-Local 请求头为 1。本机命令行工具使用 HTTPS Basic，浏览器使用会话 Cookie，设备使用 Bearer。服务端只保存高熵随机令牌的摘要，每次上报查库。撤销生效后后续请求遭拒，已受理请求可能完成。令牌可复制，不提供硬件绑定。按日统计不写入用户名或设备管理编号。上报数据仍是开发调试样本。

## 桌面端与本地玩家

1. 对已有开发库重新执行 migrate，身份结构随权限脚本幂等更新。启动本机 PostgreSQL 模式的 HTTPS 服务。使用可信证书，或仅在本机开发进程中指定 GP_TLS_SHA256。桌面默认连接 https://127.0.0.1:5187/ ，不会启动服务或接管采集。
2. 打开「设置 → 账号」，用账号或邮箱登录。注册与重置密码入口打开同源网页。记住会话默认关闭，启用后使用 Windows DPAPI CurrentUser 保护会话和本机关联，文件位于 %LOCALAPPDATA%/GamePilot/identity，按服务隔离。请勿提交、共享或复制到其他用户。密码不写入文件。恢复前向服务端确认，空闲 30 分钟或累计 7 天后需重新登录。退出会尝试撤销服务端会话并在本地清除，断网时可稍后从网页管理会话。
3. 以玩家身份选择现有驾驶档案，点击「关联所选档案」，再点「查看我的驾驶档案」。更换关联需先在原账号解除。此操作只切换本机筛选，解绑保留所有比赛。多人共用同一个 Windows 用户时请在换人前退出，避免勾选记住会话。
4. 本地测试运行 tests/Analytics/postgres.ps1，提供 PgBin 与 Dotnet，附加 Browser 检查网页注册、重置和会话撤销。它在临时目录运行 tests/DesktopIdentity，使用合成账号、Windows DPAPI 和内存模拟微信响应。

### 个人资料和跨设备同步

已有开发库需重新执行 migrate。两台客户端必须使用同一服务、同一玩家账号。默认回环地址只连接本机，两台电脑各自启动独立服务无法共享资料。请勿将本机调试端口暴露到公网。

1. 登录后进入「设置 → 账号 → 个人资料中心 → 编辑资料与同步」。昵称最多 24 个 UTF-16 单元。可选择 8 MB 和 2400 万像素以内的 PNG、JPEG，或恢复默认头像。服务端只接收裁剪后的缩略图。
2. 默认只保存昵称和头像。要上传训练目标，先关联本机驾驶档案，再选择「上传已关联档案的名称和训练目标」。该操作不包含比赛、原始遥测、识别结果、设备设置和本机档案 ID。可单独移除服务端驾驶档案副本。
3. 在另一客户端登录或点击「刷新资料与会话」。查看服务端快照后点「对比并导入」。已关联时经确认更新该档案的名称和目标，未关联时创建并关联新档案。同名冲突时先手动关联已有档案或改名。删除服务端副本不会清空其他电脑的本机档案。
4. 同时编辑时，互不影响的字段自动合并，例如一台改头像、另一台改昵称。双方改成相同内容时无需选择。同一项改成不同值时逐项选择，关闭选择窗口可取消保存并保留当前编辑窗口里的草稿。删除驾驶档案与另一台编辑它也需选择。断网可重试，关闭编辑器会丢弃草稿。

### 插件偏好与授权

1. 在「设置 → 账号 → 插件与玩家偏好」中选择已启用的插件。打开「偏好与授权」查看服务端选项。未声明玩家能力的插件不会出现。
2. 选择「同步偏好并授权」后，宿主保存设置，向该插件提供专属代号和允许的选项。另一台登录同一账号的电脑需单独确认授权。运行中的 API 2 插件在后续快照生效，游戏库插件在下次扫描时生效。
3. 「刷新资料与会话」重新读取本机仍在授权期内的插件偏好。授权保留在进程内，最长 30 分钟。撤销或退出登录停止后续提供；已发往插件的消息无法收回。授权到期或重开客户端需重新确认。远端撤销会话不会主动推送到离线客户端，刷新或到期后停止。
4. 撤销授权会保留服务端偏好。要清除某项，选择「跟随默认」并保存。插件选项按键独立合并，不跨插件复制。账号关联、统计上报和社区分享分别控制。

GET /api/me/profile 读取资料，初始修订号为 0。POST 到相同路径提交完整快照，修订号不符返回 409。只接受玩家会话。统计逻辑备份不含这些资料，物理副本包含个人数据，需限制访问。验证方法见[决策 020](decisions/020-player-profile.md)。已准备 Console 测试依赖时，可在仓库根目录执行 `dotnet run --project tests/DesktopIdentity -c Release -- --browser src/Console/tests/wechat-return.mjs`，使用独立无界面浏览器和模拟 HTTPS 页面测试回传。

### 微信登录的启用边界

默认构建连接本机，微信入口关闭。正式联调需获批的网站应用和回调域名，参见[部署配置](aliyun.md)。受控构建通过 MSBuild 属性 GamePilotAccountOrigin 固定服务 HTTPS 根地址，不接受运行时传入任意回调站点。远端构建需主动点击「检查连接」或登录。应用密钥仅保存在服务端。

首次以玩家身份登录，点击「绑定微信」，在系统浏览器按微信提示确认或扫码，浏览器会尝试自动回传到发起操作的桌面端。若浏览器限制回环导航，可返回上一页查看 8 位确认码并手动输入。启动监听失败时直接使用手工流程。之后可使用「微信登录」。POST /api/auth/wechat/start 可附加本机系统分配的临时端口（49152–65535），返回授权地址、随机路径和仅供桌面持有的证明。接收器仅监听 127.0.0.1，核验 Host 和随机路径，收到短码、取消或超时后关闭。GET /api/auth/wechat/callback 在 3 分钟内单次消费 state。POST /api/auth/wechat/finish 在 2 分钟内核验桌面证明、一次性短码及发起账号。单实例内存状态随重启失效，重新发起即可。数据库仅保存应用标识与 OpenID 组合的摘要和关联。DELETE /api/me/wechat 解除关联，已有会话仍需单独注销。密码重置或账号代次变更时清除绑定。

### 邮件故障处理

验证与重置任务随凭证同事务写入 gp_identity.outbox。本机 Windows 的 local/mail-keys 由当前用户 DPAPI 保护，云端使用持久化密钥目录与服务证书。保留相同的运行身份和密钥，隔离目录与 Web 根目录。队列加密，测试投递生成的 .mail 文件含明文链接，请只使用合成邮箱。

工作进程用 SKIP LOCKED 领取任务，租约 60 秒。失败后按 5、10、20、40、80 秒退避，共最多 6 次。过期、已消费和被新链接替换的任务在领取前清理。已发、失效和失败的任务清除正文，记录保留 7 天。可按 status 分组统计数量和最早创建时间，检查 failed、持续增长的 pending 与超出租约的 sending。修复目录权限、证书或邮件服务后，已永久失败的用户需重新申请链接。稳定 Message-ID 有助于识别重复，sent 仅表示投递接口接受。恢复隔离会清空待发邮件和微信关联。

## 恢复隔离

逻辑备份只包含 gamepilot，恢复到空库后需要重新开通用户。物理恢复会连同旧身份一起恢复。若数据库时间线改变，服务启动被阻止。先核对副本端口、库名和业务标记，仅在确定要使用的新副本上以 gp_owner 执行 `dotnet $server account quarantine-recovery`。该操作会清空该库恢复出的应用密码摘要、禁用全部应用账号、撤销全部设备并绑定新时间线。逐个核实用户，再 reset 和 enable。数据库角色自身密码需单独轮换。相同时间线的文件复制不触发该机制，禁止直接接管未经验证的副本。

## SQLite 兼容测试

只用于历史基线比对。保留 GP_VIEW_KEY、GP_INGEST_KEY 两个不同的 64 位十六进制随机值，用户名 viewer。仍需 HTTPS。SQLite 不提供账号与设备接口。自动化测试自行设置并恢复环境变量。
