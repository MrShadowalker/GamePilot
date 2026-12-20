# Rally Pilot 托管

默认只读取历史和心跳。托管是单独启用的本机功能，需要已有可信的 Rally Pilot 安装。GamePilot 不分发原采集器、游戏文件或个人记录。

## 切换步骤

1. 先退出游戏，等当前记录写完。备份原来的 cli.mjs 和自启动快捷方式。确认 Node.js 安装在 `%ProgramFiles%\nodejs\node.exe`，原工具能运行 cli.mjs record 和 training-report.mjs --watch。
2. 若采集器已经支持下述 --gamepilot 协议，跳过本步。对于具备 sock、stop() 和 report(true) 的旧版，在原工具目录建立 gamepilot 子目录，将 [managed.mjs](../src/Plugins/Rally/bridge/managed.mjs) 放入其中。在 cli.mjs 顶部导入函数，在 record 的 listening 回调首次写入活动心跳后调用一次。不要和已有的标准输入监听或报告启动逻辑叠加。

```js
import { attachManagedRecorder } from './gamepilot/managed.mjs'

// In the listening callback, immediately after report(true)
if (process.argv[3] === '--gamepilot') {
  attachManagedRecorder(import.meta.dirname, sock, stop)
}
```

3. 在 GamePilot 设置里选择同一安装下的 reports/training，启用自动识别和 Rally 插件。将该安装的绝对根目录以 UTF-8 单行纯文本写入 `%LOCALAPPDATA%\GamePilot\rally-runtime.txt`，不带引号。该文件授权启动本机脚本，只使用自己信任的目录。单独设置报告路径不会执行代码。
4. 停止旧 SteamLink，移走它的登录启动项。需要登录自启时，在当前用户启动文件夹建立指向 GamePilot.exe 的快捷方式，参数为 `--tray`。用 `--driving` 打开驾驶中心，已有实例也可使用。首次启动可用 `--stats` 查看时长。

## 运行和排查

检测到游戏运行且当前 Windows 会话出现 dirtrally2 进程后，宿主从注册目录启动 `node cli.mjs record --gamepilot`，通过标准输入管道管理生命周期。采集器负责原有 UDP、导航、HUD 和报告。游戏退出、关闭识别、停用插件或退出宿主时，管道关闭，采集器应正常保存并停止。关闭到托盘仍会保持监测。没有适配管道的旧脚本可能无法退出，请先完成第 2 步。

驾驶中心的进程提示不能证明实时采集成功。上赛道后检查心跳和数值是否更新，并确认 HUD 可见。退出后检查 status.json 的 active 已变为 false 及新增的比赛记录。如果采集异常退出，宿主至少等待 4 秒再尝试，连续 3 次后暂停至退出游戏或停用再启用。排查 Node、脚本版本和 20777 端口是否被旧工具占用。请勿同时启动两套采集器。

回退时先退出游戏并等待保存，退出 GamePilot，移走 rally-runtime.txt 及对应自启动快捷方式，再恢复原脚本和 SteamLink。无需删除任何比赛记录。

在仓库根目录执行 `node --test tests/managed.test.mjs` 可离线验证管道结束、异常及采集器先关闭三种情况。真实游戏采集与 HUD 需要另行验证。
