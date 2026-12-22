# Console 插件投稿与分发

本功能适用于 Windows 本机 PostgreSQL 联调环境。按 [PostgreSQL 初始化](postgresql.md)、[账号与证书](identity.md) 和 [Console 构建](analytics.md)准备专用测试库与 HTTPS 服务。已有开发库需先用所有者执行 migrate，再用 gp_runtime 启动。确认 /api/health 的 market 为 true。SQLite 分析模式与云配置均不开放市场。

## 开发者

1. 在 Console 使用玩家账号登录，打开「开发者后台」，选择「领取发布编号」。每个账号获得一个公开编号，后续投稿复用它。
2. 将页面显示的 PublisherCode 属性写入插件项目的 plugin.json，保持合法的 JSON 格式。填写发布者名称、版本、权限与发行说明。按 [PluginKit 指南](plugin-kit.md)重新构建、签名、打包。签名私钥仅留在开发机。
3. 选择 .gppkg 并提交。服务校验包体、签名、编号归属和版本冲突。每包最多 16 MiB，每个开发者最多 12 个在审包和累计 100 条记录。首次投稿将签名公钥关联到发布编号和发布者名称。
4. 可以搜索版本、查看理由和撤回待审提交。纠正被驳回的版本后重新构建并签名，完全相同的内容不能重复提交。已上架版本不能替换，即使下架也保留版本号。

## 管理员

打开「审核工作台」，筛选待审核，核对发布者、签名指纹、依赖和权限，必要时下载待审样本，在隔离环境进行独立复核。服务器不会启动包中的程序。填写可向作者展示的理由，批准或驳回。现有管理员兼任审查人，只读运营账号无审核权限。

下架会停止指定版本的后续分发。吊销公钥会阻止该密钥的后续投稿，并停止所有相关上架和在审版本的分发。现有副本不会被远程删除或强制停用。玩家可按[本机吊销指南](plugin-kit.md#本机审核与吊销)处理。已登录用户停用后，其包不再出现在公开目录，恢复账号后仍在架的包可再次访问。

## 玩家

在开发构建打开「插件中心 → 插件市场 → 在线目录」。客户端只连接配置的 HTTPS 回环地址，默认主机为 127.0.0.1，端口 5187。开发证书需受信或按本机联调流程配置证书指纹。选择版本并下载到本机，核对本机审核与安装计划后再启用。未打开目录时无后台市场轮询。离线导入仍可用。

## 接口与存储

| 路径 | 用途 |
| --- | --- |
| GET /api/catalog | 无需登录，仅列出有效账号的已上架版本 |
| GET /api/catalog/{ticket} | 重新检查上架状态并返回校验过的包 |
| GET /api/me/market | 本人发布编号、提交记录和处理理由 |
| POST /api/me/market/enroll | 幂等领取编号 |
| POST /api/me/market/upload | application/octet-stream，原始包体，需 Content-Length |
| POST /api/me/market/{ticket} | 作者撤回待审包，动作 withdraw |
| GET /api/admin/market | 管理员队列 |
| GET /api/admin/market/{ticket} | 管理员下载待审样本或在架包 |
| POST /api/admin/market/{ticket} | approve、reject、remove 或 revoke |

变更请求使用现有登录会话、同源检查和 X-GamePilot-Local 请求头。审核和撤回请求包含 action、reason，理由须为 2 至 400 字单行文本。公开下载仅在本地回环服务可用。

gp_market 保存发布编号、版本占用记录、包体、审核历史和公钥吊销记录。统计逻辑备份不覆盖该 schema，完整恢复依赖包含市场与身份记录的整库物理备份。恢复旧快照后请先离线核对下架和吊销记录，再恢复分发。测试阶段没有自动清理历史包，也没有连接对象存储。

## 隔离验证

在项目根目录运行下列命令，提供本机已安装的 PostgreSQL 工具目录。浏览器测试需要已安装的 Console 开发依赖与 Chrome。脚本要求 5187 空闲，使用临时口令、测试签名密钥和本地临时集群。

```powershell
./tests/Analytics/postgres.ps1 -PgBin $PgBin -MarketOnly -Browser
```

设计取舍与后续事项见[决策 026](decisions/026-console-market.md)。
