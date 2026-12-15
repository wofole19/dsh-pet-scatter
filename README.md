# dsh-pet-scatter · 大肥鱼碰撞散开

让 DeepSeek Harness（DSH）的桌面宠物「大肥鱼」把 Windows 桌面图标撞散；还可以把桌面图标**拖给它吃**，看它肚子变大、放气乱飞。

![大肥鱼吃掉图标](docs/images/eat-phase1-crop.jpg)

![放气乱飞](docs/images/eat-phase2-crop.jpg)

## 功能

- 🐟 **碰撞散开**：大肥鱼碰到桌面图标时，会把真实的桌面图标撞飞、互相碰撞并慢慢停下。
- 😋 **喂食**：在桌面上把一个图标拖到大肥鱼身上松手，大肥鱼会播放吃东西动画并显示「吃掉 <图标名>！」，肚子变大；约 1.8 秒后显示「噗——放气啦！」并乱飞出去，被吃掉的图标也会被甩出去到处乱弹、撞散其他图标。
- 🧲 **只吃你喂的**：只有**你手动拖动并松手在大肥鱼身上**的图标会被吃掉；大肥鱼自己溜达或飞过去撞到的图标只会被撞散，不会被吃。
- ↩️ **一键复原**：输入框下方的控制栏里有「一键复原」按钮，把图标放回原位并清空大肥鱼的肚子，功能保持开启。
- 🖱️ **仍是真实图标**：移动的是 Explorer 桌面列表里的真实图标项，散开或吐出来之后依然能双击打开对应软件。
- 🔌 **插件级开关**：关闭插件开关会停止功能并复原图标；在 DSH 插件管理里禁用或卸载插件也会复原图标并停止图标助手。

## 系统要求

| 项目 | 要求 |
| --- | --- |
| 系统 | Windows 10 / 11（x64） |
| DSH | DeepSeek Harness Desktop，已在 **0.3.0-rc.2** 上测试（`engines.dsh: ^0.3.0-rc.2`） |
| 桌宠 | [dsh-pet](https://github.com/PC2005-cloud/dsh-pet) **0.4.14**，并开启桌面宠物模式 |
| 运行时 | .NET Framework 4.8（Windows 10/11 通常已自带） |

> 本插件不是 dsh-pet 的官方插件，通过给它打一个很小的联动补丁实现联动。

## 安装

### 1. 准备 dsh-pet

在 DSH 中安装并启用 [dsh-pet](https://github.com/PC2005-cloud/dsh-pet)，确认桌面模式开启（桌面上能看到大肥鱼）。其他版本可能也能用，但补丁脚本目前只对 **0.4.14** 的 runtime 文件结构做了验证。

### 2. 下载本仓库并安装

```powershell
git clone https://github.com/wofole19/dsh-pet-scatter.git
```

在 DSH 里的 **插件 → 添加插件 → 本地目录** 中选择 `dsh-pet-scatter` 文件夹并安装/启用。

### 3. 给 dsh-pet 打联动补丁

```powershell
cd dsh-pet-scatter
node .\patch\apply-dsh-pet-bridge.mjs
```

脚本会找到当前 DSH profile 下的 dsh-pet helper（默认 `%USERPROFILE%\.dsh\profiles\desktop\node_modules\dsh-pet\runtime\electron-helper`），幂等地给它加入：

- `main/windows.js`：通过 `127.0.0.1:47831` 广播桌宠位置，并从 `127.0.0.1:47832` 接收喂食/放气/重置指令；
- `preload.js` + `renderer.js`：吃东西气泡、肚子变大/缩小、乱飞，以及阻止把桌面图标拖到宠物上时 Chromium 弹出空白窗口。

如果你的 profile 不叫 `desktop`，可以显式传入 helper 目录：

```powershell
node .\patch\apply-dsh-pet-bridge.mjs "C:\path\to\dsh-pet\runtime\electron-helper"
```

**然后重启 DSH**（或在 DSH 中把 dsh-pet 插件关闭再打开），让桌面 helper 进程重新加载。补丁没生效时，输入框下方的控制栏会提示「桌宠位置广播不可用」。

> dsh-pet 升级或重装会覆盖补丁，需要重新运行上面的脚本并重启 DSH。

### 4. 开始玩

回到对话页，输入框下方会出现控制栏：

> 🟢 大肥鱼碰撞散开　[已开启]　状态提示　[一键复原]

- 最小化 DSH 或显示桌面，才能看到和拖动桌面图标；
- 拖动桌面图标经过大肥鱼会碰撞散开；
- 把图标拖到大肥鱼身上再松手就会喂给它；
- 想让一切复原，点击控制栏的「一键复原」，或把开关切到「已关闭」。

## 它怎么工作

```text
dsh-pet 桌面 helper ──UDP 47831 桌宠实时命中框──▶ PetScatter.exe
       ▲                                               │
       └──────UDP 47832 eat / fart / reset────────────┘
                                                       │
                                Win32 ListView 消息（移动真实桌面图标）
                                                       ▼
                                               Explorer 桌面图标
DSH 控制栏 ──HTTP /pet-scatter/*──▶ Host 插件 ──stdin/stdout──▶ PetScatter.exe
```

- **Host 插件**（`index.js`）把 `native/PetScatter.exe` 复制到 `%USERPROFILE%\.dsh\pet-scatter\` 后运行，提供带鉴权的 `/pet-scatter/status` 和 `/pet-scatter/action` 接口。
- **原生助手**（`native/PetScatter.cs`，.NET Framework 4.8）使用 `LVM_SETITEMPOSITION32` 移动真实桌面图标。每帧用 `WM_SETREDRAW` 把批量更新包起来统一重绘，避免每移动一个图标就让 Explorer 重画一次；实测 56 个图标同时运动时仍能维持约 60fps（优化前约 15fps）。
- **喂食检测**完全在原生助手里完成：
  1. 鼠标按下时，最上层窗口必须是桌面图标列表（不是 DSH/其他窗口，也不是大肥鱼自己），并且光标下必须有一个桌面图标；
  2. 鼠标移动超过阈值后松手，松手位置必须落在大肥鱼当前命中框内；
  3. 满足条件才触发 `eat`。大肥鱼自己撞到的图标永远不经过这条路径，所以不会被吃。
- 图标被吃掉后会藏在肚子下跟随大肥鱼；`fart` 时它们和大肥鱼一起被甩出去，继续和别的图标发生刚体碰撞。
- 为什么要把 exe 复制到 `%USERPROFILE%\.dsh\pet-scatter\`：某些 DSH 工作区文件带 Low 完整性标签，直接从工作区启动的 Low 完整性进程无法向 Explorer 的桌面列表发送消息；复制到 `.dsh` 下以正常完整性运行即可。**不要**直接双击工作区里的 `native/PetScatter.exe` 做测试。

所有进程间通信都只走本机回环（`127.0.0.1`），不访问外网。

## 常见问题

- **控制栏提示「桌宠位置广播不可用」**：补丁没打，或打完没有重启 DSH/dsh-pet helper。重新运行 `node .\patch\apply-dsh-pet-bridge.mjs`，重启 DSH。
- **提示「未检测到桌宠位置」**：dsh-pet 没有运行，或没有开启桌面模式。
- **把图标拖到宠物上会弹出空白窗口**：dsh-pet 的旧版补丁缺少拖放拦截，重新运行补丁脚本并重启 DSH。
- **拖图标没有触发吃掉**：必须在大肥鱼身上松手（不是只是经过），并且图标不能是被 DSH 窗口遮住的；只有手动拖动的图标才算。
- **图标被鱼自己撞得乱七八糟**：点「一键复原」，或控制栏开关切到「已关闭」，或在插件管理里禁用插件。
- **助手启动失败 / 找不到 .NET**：安装 .NET Framework 4.8；或按下面的「构建」重新编译 `PetScatter.exe`。

## 卸载

1. 在 DSH 插件管理中禁用并移除 `dsh-pet-scatter`。禁用/卸载时会自动还原桌面图标并停掉 `PetScatter.exe`。
2. 想彻底还原 dsh-pet 的文件：重新安装 `dsh-pet@0.4.14`（会覆盖被补丁修改的三个 runtime 文件）。
3. 可删除 `%USERPROFILE%\.dsh\pet-scatter\` 目录（先移除插件）。

## 开发与构建

原生助手可以用系统自带的 C# 编译器重新编译：

```powershell
& "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" `
  /nologo /platform:x64 /target:exe /optimize+ `
  /out:native\PetScatter.exe /r:System.Web.Extensions.dll native\PetScatter.cs
```

JavaScript 不需要构建。校验和自测：

```powershell
node --check index.js
node --check client.js
node --check patch\apply-dsh-pet-bridge.mjs
node tests\test-helper.mjs
```

> `tests\` 里的脚本会真正移动桌面图标来验证物理和鼠标拖拽，运行前请确认桌面状态可以恢复；脚本结束时会尽量复原图标。

测试截图位于 `docs/images/`，`tests/` 里还包含图标探测和性能测试工具（`IconProbe.cs`、`IconNames.cs`、`MoveSpeed.cs`、`bench-sweep.mjs`）。

## 许可

[MIT](LICENSE)

感谢 [dsh-pet](https://github.com/PC2005-cloud/dsh-pet) 提供的大肥鱼；本仓库只是通过它的桌面 helper 运行时文件做联动补丁，不是官方项目。
