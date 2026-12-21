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
```

示例密钥只用于临时调试。正式作者应将密钥保存在仓库、构建产物和插件目录之外的受限持久目录。keygen 仅创建新文件。重新生成会改变身份。私钥采用 Windows 当前用户 DPAPI 保护，该文件不能当作可跨机器还原的备份。不要提交密钥或发送给玩家。发布者应通过独立可信渠道公布指纹。调试别人的插件时应从该渠道获取预期指纹。

verify 输出公钥指纹、包摘要、权限和版本。debug 校验指纹后按实际协议启动进程并打印首个结果。它只提供一款合成游戏、临时训练报告或 core.session 时钟，不提供真实玩家、驾驶遥测或其他依赖。依赖不可用时查看阻塞原因。工具不启动桌面客户端，也不会把插件安装到用户目录。

## 安装与升级

把完整的已签名目录复制到受信开发构建的 plugins 目录，重新启动该开发构建。在「插件中心」核对清单、完整公钥指纹和数据范围，再确认启用。被阻止的包在列表上方显示原因。需要玩家偏好的插件还需玩家单独授权。旧版无签名第三方插件需补齐清单并由原作者重新签名。

签名清单包含除根目录 plugin.sig 外的所有普通文件，按区分大小写的相对路径排序，统一使用正斜杠，记录每个文件的 SHA-256。签名输入为格式标识 GamePilot.Plugin.v1 与排序文件表的 UTF-8 JSON。使用 .NET ECDSA P-256、SHA-256、64 字节固定长度签名。更改文本换行、依赖或添加文件都会影响验签。禁止目录链接，最多 1024 个文件系统项、10 层子目录、256 MiB 内容，plugin.json 最多 64 KiB。不要把运行日志写到包目录中。

## 兼容性和权限

- PluginVersion、MinHost、MaxHostExclusive 均为 x.y.z。比较规则为 MinHost ≤ 当前宿主版本 < MaxHostExclusive。Api 单独选择通信方式。
- Scope 对应 library.read、report.read 或 session.read。报告插件会得到报告文件路径。PlayerOptions 需要 player.preferences，提供输出需要 signals.publish。每个必需或可选输入都声明 signal.read.加上完整主题，例如 signal.read.activity.elapsed。会话时钟 core.session 已由 session.read 包含。
- 仅允许匹配声明的权限集合，不接受缺失、冗余或重复权限。签名有效并不验证作者真实姓名。进程沿用 Windows 用户权限，请勿依赖清单阻止任意文件或网络访问。

## 本地验证

```powershell
./tests/PluginKit/check.ps1
./build.ps1 -Development -Preview
```

第二条命令把插件索引嵌入独立桌面构建，并输出 Development output 路径。在此路径运行桌面回归可用 `dotnet run --project tests/Checks -c Release -- <开发构建目录>`。直接编译 Desktop 项目不会生成受信的内置索引。保留开发输出的原始目录名以便验证安装目录结构。
