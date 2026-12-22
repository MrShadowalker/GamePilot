# 在 Windows 上开发第一个 GamePilot 插件

需要 .NET 8 SDK 和 PowerShell 7。下列命令在仓库根目录执行，使用独立开发目录。调试会启动你编译的程序，请只运行自己编写或确认可信的代码。

## 创建与编译

```powershell
dotnet build tools/PluginKit -c Release
$kit = "tools/PluginKit/bin/Release/net8.0-windows/GamePilot.PluginKit.dll"
$work = Join-Path $PWD ("artifacts/demo-" + [guid]::NewGuid().ToString("N"))
$project = Join-Path $work "src/MyClock"
$package = Join-Path $work "plugins/MyClock"
dotnet $kit new session MyClock DemoStudio $project
dotnet publish $project -c Release --no-self-contained -o $package
dotnet $kit check $package
```

| 模板 | 协议 | 默认样例 |
| --- | --- | --- |
| library | API 1 | 对无安装路径的游戏列表计数 |
| report | API 1 | 只读加载报告 JSON 数组 |
| session | API 2 | 读取会话时钟并支持玩家计时格式偏好 |

new 创建项目文件、程序、清单和 SDK 引用。已有目录不会被覆盖。外部插件最终应放进与 Id 同名的目录。check 只核对包结构、清单和当前工具对应的宿主版本，不证明发布者身份。修改清单后请重新编译和签名。模板自身不要求连接服务器。

## 本机签名与调试

```powershell
$key = Join-Path $work "demo.dpapi"
$identity = dotnet $kit keygen $key
if ($LASTEXITCODE) { throw "Cannot create development key" }
$fingerprint = $identity.Split(" ")[-1]
dotnet $kit sign $package $key
dotnet $kit verify $package
dotnet $kit debug $package $fingerprint
$archive = Join-Path $work "MyClock-1.0.0.gppkg"
dotnet $kit pack $package $archive
dotnet $kit inspect $archive
```

示例密钥只用于临时调试。正式作者应将密钥保存在仓库、构建产物和插件目录之外的受限持久目录。keygen 仅创建新文件。重新生成会改变身份。私钥采用 Windows 当前用户 DPAPI 保护，该文件不能当作可跨机器还原的备份。不要提交密钥或发送给玩家。发布者应通过独立可信渠道公布指纹。调试别人的插件时应从该渠道获取预期指纹。

verify 输出公钥指纹、包摘要、权限和版本。debug 校验指纹后按实际协议启动进程并打印首个结果。它只提供一款合成游戏、临时训练报告或 core.session 时钟，不提供真实玩家、驾驶遥测或其他依赖。依赖不可用时查看阻塞原因。工具不启动桌面客户端，也不会把插件安装到用户目录。

开发者可按 [Console 投稿指南](plugin-distribution.md)领取 PublisherCode，写入清单后再签名打包。该字段仅在线投稿需要。平台审核后，桌面下载仍走下述流程。

开发者双签换钥、审核工具 audit 与批处理脚本见[分发操作指南](plugin-distribution.md)。

## 本机审核与吊销

1. 导入作者提供的签名 .gppkg，到「插件市场 → 待处理 → 详情 → 版本历史」找到相应版本。已安装的第三方插件也可从「查看审核」进入。开发者可用已有签名工具准备申请材料。
2. 选择「申请入驻」。通过另一个可信渠道比对作者名称和完整公钥指纹，再选择「确认入驻」或「驳回入驻」。本机操作者负责记录判断，所有决定需写明依据。开发者主页展示该指纹最近 12 条记录。
3. 选择「提交审核」。核对内容摘要、版本、权限、依赖与测试结果，再批准或驳回。驳回可以重提。每个新包单独审核，批准后还需确认安装并授权启用。旧版已信任的第三方插件也要补审。审核数据库不可用时阻止第三方运行。
4. 临时停用请选「停用」。确认存在问题时选择「吊销该包」或「吊销公钥」。前者按密钥和内容摘要生效，后者覆盖同一密钥的全部版本。两种操作在本机记录内不可撤销。卸载、重装、恢复偏好和版本回滚都不解除吊销。各设备单独操作。

本机审核库单独存放在应用数据的 extensions/policy/review.db，不随普通数据备份迁移。新设备需重新审核。本机决定独立保存，配置可信目录后可同步平台公钥吊销。请勿在审核理由中写入凭据。PluginKit debug 是开发调试入口，仅按显式指纹运行测试包，同样使用容器，不会授予桌面运行权。

## 安装与升级

1. 完成所有相关包的本机审核后，在开发构建中打开「插件中心 → 从本地安装或升级」。选择一个或多个 .gppkg 文件，每批最多 16 个。关联插件可以一起选择，无需手工排序。缺少依赖时按提示补齐版本或先从本地插件市场安装所需内置组件。
2. 逐项核对名称、发布者、完整公钥指纹、版本、权限和依赖。确认后写入当前用户目录，安装过程不执行插件。单独启用所需依赖，然后启用目标插件。玩家偏好仍需单独授权。
3. 升级沿用同一 Id 和签名密钥，提高 PluginVersion，重新编译、签名并打包，再通过同一入口选择新文件。无关插件可以分批安装，减少一同回滚的范围。无需重启主程序。旧式手工安装目录不自动接管，同名冲突时先备份并迁出旧目录，重启后再导入。
4. 首次运行失败会尝试撤销整批操作，包括移除同批新装的插件。首个有效结果之后的故障可在插件卡片选择「回滚上一版」。手动回滚会列出受影响的插件。若后来安装的插件依赖当前版本，先处理这些依赖。回滚后重新核对并启用。
5. 点击「卸载」移除托管插件。有其他插件依赖它时会阻止卸载。卸载保留偏好和插件生成的用户数据。仅切换程序文件，作者需自行保证新旧数据格式兼容。

### 归档与实现边界

.gppkg v1 是 ZIP 文件，所有普通文件位于 GamePilot.Plugin.v1/ 下，包含原始 plugin.json、plugin.sig、可执行文件及依赖。pack 要求签名有效，创建后会重新提取核对，拒绝覆盖已有目标。inspect 只在临时目录验包、打印信息并清理。安装目录由宿主分配，包内没有执行脚本和安装目标指令。格式、权限与依赖约束详见[插件协议](plugins.md)。

当前用户的 %LOCALAPPDATA%/GamePilot/extensions 包含 staging、versions 和 installed.json。请勿手改索引或覆盖版本目录。启动时验证活动包，发现损坏会尝试恢复前版。若索引本身不可读，托管插件暂停加载，宿主保留其余功能。中断写入或文件被锁定可能留下未使用目录，当前不自动清除来源不明的文件。

签名清单包含除根目录 plugin.sig 外的所有普通文件，按区分大小写的相对路径排序，统一使用正斜杠，记录每个文件的 SHA-256。签名输入为格式标识 GamePilot.Plugin.v1 与排序文件表的 UTF-8 JSON。使用 .NET ECDSA P-256、SHA-256、64 字节固定长度签名。更改文本换行、依赖或添加文件都会影响验签。禁止目录链接，最多 1024 个文件系统项、10 层子目录、256 MiB 内容，plugin.json 最多 64 KiB。不要把运行日志写到包目录中。

## 兼容性和权限

- PluginVersion、MinHost、MaxHostExclusive 均为 x.y.z。比较规则为 MinHost ≤ 当前宿主版本 < MaxHostExclusive。Api 单独选择通信方式。
- Scope 对应 library.read、report.read 或 session.read。报告插件会得到报告文件路径。PlayerOptions 需要 player.preferences，提供输出需要 signals.publish。每个必需或可选输入都声明 signal.read.加上完整主题，例如 signal.read.activity.elapsed。会话时钟 core.session 已由 session.read 包含。
- 仅允许匹配声明的权限集合，不接受缺失、冗余或重复权限。签名有效并不验证作者真实姓名。第三方进程使用 AppContainer，未授予网络能力。请只信任经过核对的插件，清单无法保证程序行为。

## 本地验证

```powershell
./tests/PluginKit/check.ps1
./build.ps1 -Development -Preview
```

第二条命令把插件索引嵌入独立桌面构建，并输出 Development output 路径。在此路径运行桌面回归可用 `dotnet run --project tests/Checks -c Release -- <开发构建目录>`。直接编译 Desktop 项目不会生成受信的内置索引。保留开发输出的原始目录名以便验证安装目录结构。

## 离线市场

1. 打开「插件中心 → 插件市场」，选择「导入包」。每次最多选 16 个 .gppkg，目录最多 256 个。原文件保留，重复导入同一内容只保存一份。首次进入和点击「检查更新」会在后台重新验包。结果仅代表本机可见的版本。
2. 按作者、名称或标签搜索，点作者查看同一签名密钥下的作品。详情展示兼容范围、权限、依赖和版本说明。列表星标用于收藏，详情里的五颗星用于个人评分，可单独清除。
3. 在「可更新」中查看升级计划，核对发布者、权限差异和依赖，再决定是否安装。需要同时更新多个依赖时使用「从本地安装或升级」多选。升级后的第三方插件仍需授权启用。
4. 同版本出现不同内容时先核对来源。点导入旁的文件夹按钮打开本机包目录，将不需要的副本移出，再检查更新。移出目录不会卸载已安装的插件。上一版备份仍由安装仓库管理。

作者可在 plugin.json 中添加 ReleaseNotes（最多 1200 字符）、PublisherBio（最多 360 字符）和 ReleaseDate（yyyy-MM-dd）。这些可选字段须在签名前写入。缺失日期不以文件时间代填。
