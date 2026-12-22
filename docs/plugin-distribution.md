# Console 插件投稿与分发

本功能适用于 Windows 本机 PostgreSQL 联调环境。按 [PostgreSQL 初始化](postgresql.md)、[账号与证书](identity.md) 和 [Console 构建](analytics.md)准备专用测试库与 HTTPS 服务。已有开发库需先用所有者执行 migrate，再用 gp_runtime 启动。确认 /api/health 的 market 为 true。SQLite 分析模式与云配置均不开放市场。

## 准备独立密钥

服务端必须先配置 GP_CATALOG_PASSWORD（由本机安全配置注入，至少 24 字符）。将 GP_CATALOG_KEY 指向站点、仓库及对象存储以外的全新绝对 .pem 路径。下面的命令仅在初始化时执行。目录密钥与 TLS、开发者、审核密钥分别保管。不要将口令或私钥写入仓库。

```powershell
dotnet build src/Server -c Release
dotnet src/Server/bin/Release/net8.0/GamePilot.Server.dll catalog-keygen $env:GP_CATALOG_KEY
dotnet build tools/PluginKit -c Release
$kit = 'tools/PluginKit/bin/Release/net8.0-windows/GamePilot.PluginKit.dll'
dotnet $kit keygen $ReviewKey
```

在审核机执行最后一条命令，$ReviewKey 为新的 .dpapi 路径。通过独立可信渠道把目录命令输出的公钥指纹设为桌面端 GP_CATALOG_PIN，把审核机输出的公钥指纹设为服务端 GP_REVIEW_PIN。两者均为 64 位大写十六进制。服务端未配置目录密钥时不签发目录，缺少有效试运行报告时不能上架。健康检查的 market 只表示路由已启用。目录签名与审核签名不替代本机 HTTPS 证书验证。

## 开发者

1. 在 Console 使用玩家账号登录，打开「开发者后台」，选择「领取发布编号」。每个账号获得一个公开编号，后续投稿复用它。
2. 将页面显示的 PublisherCode 属性写入插件项目的 plugin.json，保持合法的 JSON 格式。填写发布者名称、版本、权限与发行说明。按 [PluginKit 指南](plugin-kit.md)重新构建、签名、打包。签名私钥仅留在开发机。
3. 选择 .gppkg 并提交。服务校验包体、签名、编号归属和版本冲突。每包最多 16 MiB，每个开发者最多 12 个在审包和100 个未清理版本。首次投稿将签名公钥关联到发布编号和发布者名称。
4. 可以搜索版本、查看理由和撤回待审提交。纠正被驳回的版本后重新构建并签名，完全相同的内容不能重复提交。已上架版本不能替换，即使下架也保留版本号。

### 正常轮换开发者密钥

先处理旧钥全部在审投稿。新钥必须尚未使用，在开发机运行以下命令后，从「开发者后台 → 轮换发布密钥」上传生成的 JSON。证明 24 小时内有效。两把私钥都留在开发机。

```powershell
dotnet $kit keygen $NextKey
dotnet $kit rotate $PublisherCode $PreviousKey $NextKey $TransferFile
```

旧钥停止投稿，其历史版本仍可分发。密钥泄露时需另行吊销。新钥只继承已占用的标识，不继承启用授权、依赖指纹或玩家偏好。旧钥丢失、已被吊销或账号所有权变更均不支持自动迁移。轮换后用相同的发布编号重新签发更高版本。

## 管理员

打开「审核工作台」，筛选待审核，核对发布者、签名指纹、依赖和权限，核对静态检查结果并在独立审核机使用合成数据试运行。服务器不会启动包中的程序。填写可向作者展示的理由，批准或驳回。现有管理员兼任审查人，只读运营账号无审核权限。

批量任务按最早提交时间领取静态检查通过且缺少报告的样本，默认一次最多五个。审核机需使用本机 HTTPS 联调服务以及本地管理员测试账号，使用与生成密钥相同的 Windows 身份。脚本不自动上架，不安装常驻任务。

```powershell
./tools/PluginKit/audit-queue.ps1 -Credential (Get-Credential) -ReviewKey $ReviewKey -Limit 5
```

也可在工作台下载待审样本，手动执行下列命令并导入报告。工单标识在「导入试运行报告」内，指纹须核对完整值。

```powershell
dotnet $kit audit $Package $Ticket $PublisherFingerprint $ReviewKey $ReceiptFile
```

静态检查覆盖签名、权限、宿主版本、入口文件头和不支持的脚本等。试运行只检查受限合成输入的首个结果，复杂依赖需要另行测试。报告有效期七天，绑定当前宿主版本。试运行失败或缺少静态检查结果的旧在审包不能直接批准，需更正后提交新内容。已上架版本不做追溯性审批。

下架会停止指定版本的后续分发。吊销公钥会阻止该密钥的后续投稿，并停止所有相关上架和在审版本的分发。已同步有效目录的客户端将阻止该公钥的运行并停止相关会话，保留本地文件。玩家可按[本机吊销指南](plugin-kit.md#本机审核与吊销)处理。已登录用户停用后，其包不再出现在公开目录，恢复账号后仍在架的包可再次访问。

## 玩家

在开发构建打开「插件中心 → 插件市场 → 在线目录」。客户端只连接配置的 HTTPS 回环地址，默认主机为 127.0.0.1，端口 5187。开发证书需受信或按本机联调流程配置证书指纹。选择版本并下载到本机，核对本机审核与安装计划后再启用。配置目录指纹后，客户端在启动和每十分钟同步一次，也可手动刷新。未配置指纹时不主动同步。签名目录时间允许误差五分钟。客户端持久化序号和已知吊销，旧快照、未知签发者和记录缺失都会被拒绝。离线期间无法得知新增吊销。离线导入仍可用。

## 接口与存储

| 路径 | 用途 |
| --- | --- |
| GET /api/catalog?challenge={uuid} | 返回带签名的目录、吊销记录和换钥关系 |
| GET /api/catalog/{ticket} | 重新检查上架状态并返回校验过的包 |
| GET /api/me/market | 本人发布编号、提交记录和处理理由 |
| POST /api/me/market/enroll | 幂等领取编号 |
| POST /api/me/market/upload | application/octet-stream，原始包体，需 Content-Length |
| POST /api/me/market/{ticket} | 作者撤回待审包，动作 withdraw |
| POST /api/me/market/rotate | 新旧密钥双签的发布编号交接声明 |
| POST /api/admin/market/{ticket}/audit | 记录审核机签名的隔离报告 |
| GET /api/admin/market/storage | 包数量、体积、清理候选数 |
| POST /api/admin/market/cleanup | 清理满足保留期的包体 |
| GET /api/admin/market | 管理员队列 |
| GET /api/admin/market/{ticket} | 管理员下载待审样本或在架包 |
| POST /api/admin/market/{ticket} | approve、reject、remove 或 revoke |

变更请求使用现有登录会话、同源检查和 X-GamePilot-Local 请求头。审核和撤回请求包含 action、reason，理由须为 2 至 400 字单行文本。公开下载仅在本地回环服务可用。

gp_market 保存发布编号、版本占用记录、包体、审核历史和公钥吊销记录。统计逻辑备份不覆盖该 schema，完整恢复依赖包含市场与身份记录的整库物理备份。恢复旧快照后请先离线核对下架和吊销记录，再恢复分发。目录序号也需高于各客户端已接受值。默认使用 PostgreSQL 包体，配置 GP_MARKET_OBJECT_ROOT 后新包写入指定私有目录下的 gp-market-v1，旧包仍按原位置读取。不得将对象目录放入公开站点。使用该模式时须另行一致备份对象目录。异常退出可能留下孤立文件，应先与数据库核对再处理。

下载支持 ETag 和 Range，服务实例最多四个并发下载，每分钟最多 90 个下载请求。客户端对中断文件按摘要续传，下次下载时清理超过七天的残片。审核工作台可按需确认清理超过 30 天的撤回、驳回、下架或吊销包体，每次最多 50 个，保留历史及版本占用。

## 隔离验证

在项目根目录运行下列命令，提供本机已安装的 PostgreSQL 工具目录。浏览器测试需要已安装的 Console 开发依赖与 Chrome。脚本要求 5187 空闲，使用临时口令、测试签名密钥和本地临时集群。

```powershell
./tests/Analytics/postgres.ps1 -PgBin $PgBin -MarketOnly -Browser
./tests/Analytics/postgres.ps1 -PgBin $PgBin -MarketOnly -DatabasePackages
```

设计取舍与后续事项见[决策 026](decisions/026-console-market.md)与[决策 027](decisions/027-market-trust.md)。
