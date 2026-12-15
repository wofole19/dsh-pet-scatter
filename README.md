# dsh-pet-scatter

[中文](#中文) · [English](#english)

> **⚠️ 配套插件提示 / Companion plugin required**
>
> 本插件是 [dsh-pet](https://github.com/PC2005-cloud/dsh-pet) 的**配套插件，不能单独使用**。请先在 DSH 中安装并启用 dsh-pet，开启桌面宠物模式（桌面上能看到大肥鱼），再按下方步骤给 dsh-pet 打联动补丁并安装本插件。大肥鱼本体、桌宠实时位置和吃东西/放气动画都由 dsh-pet 提供；没有 dsh-pet 时本插件不会产生碰撞或喂食效果。
>
> This is a **companion plugin for [dsh-pet](https://github.com/PC2005-cloud/dsh-pet) and does not work on its own.** Install and enable dsh-pet in desktop mode first (the fish must be visible on the desktop), then apply the helper patch and install this plugin. The fish, its live hitbox and its eating/fart animations come from dsh-pet.

![大肥鱼吃掉图标](docs/images/eat-phase1-crop.jpg)

*吃掉图标 / Eating an icon*

![放气乱飞](docs/images/eat-phase2-crop.jpg)

*放气乱飞 / Farting and flying*

## 中文

### 功能

- 🐟 **碰撞散开**：大肥鱼碰到桌面图标时，会把真实的桌面图标撞飞、互相碰撞并慢慢停下。
- 😋 **喂食**：在桌面上把一个图标拖到大肥鱼身上松手，大肥鱼会播放吃东西动画并显示「吃掉 &lt;图标名&gt;！」，肚子变大；约 1.8 秒后显示「噗——放气啦！」并乱飞出去，被吃掉的图标也会被甩出去到处乱弹、撞散其他图标。
- 🧲 **只吃你喂的**：只有**你手动拖动并松手在大肥鱼身上**的图标会被吃掉；大肥鱼自己溜达或飞过去撞到的图标只会被撞散，不会被吃。
- ↩️ **一键复原**：输入框下方的控制栏里有「一键复原」按钮，把图标放回原位并清空大肥鱼的肚子，功能保持开启。
- 🖱️ **仍是真实图标**：移动的是 Explorer 桌面列表里的真实图标项，散开或吐出来之后依然能双击打开对应软件。
- 🔌 **插件级开关**：关闭插件开关会停止功能并复原图标；在 DSH 插件管理里禁用或卸载插件也会复原图标并停掉图标助手。

### 系统要求

| 项目 | 要求 |
| --- | --- |
| 系统 | Windows 10 / 11（x64） |
| DSH | DeepSeek Harness Desktop；已在 **0.3.0-rc.2** 上测试（`engines.dsh: ^0.3.0-rc.2`） |
| 必需配套插件 | [dsh-pet](https://github.com/PC2005-cloud/dsh-pet) **0.4.14**，并开启桌面宠物模式 |
| Node.js | >= 22.12.0（运行本插件和补丁脚本） |
| 运行时 | .NET Framework 4.8（Windows 10/11 通常已自带；运行预编译的 `PetScatter.exe` 需要） |

> 本插件不是 dsh-pet 的官方插件，通过给它打一个很小的联动补丁实现联动。

### 安装

> **前置条件：dsh-pet 已经安装、启用，并且大肥鱼显示在桌面上。** 只安装本插件但没有 dsh-pet 时，控制栏会提示没有桌宠位置，撞散和喂食都不会生效。

1. **安装 dsh-pet**：在 DSH 中安装并启用 [dsh-pet](https://github.com/PC2005-cloud/dsh-pet)，确认桌面模式开启（桌面上能看到大肥鱼）。补丁脚本目前只对 **0.4.14** 的 runtime 文件结构做了验证。
2. **下载本仓库**：

   ```powershell
   git clone https://github.com/wofole19/dsh-pet-scatter.git
   ```

3. **给 dsh-pet 打联动补丁**（本插件依赖这个补丁）：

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

   **然后重启 DSH**（或在 DSH 中把 dsh-pet 插件关闭再打开），让桌面 helper 进程重新加载。

   > dsh-pet 升级或重装会覆盖补丁，需要重新运行上面的脚本并重启 DSH。补丁没生效时，输入框下方的控制栏会提示「桌宠位置广播不可用」。

4. **安装本插件**：在 DSH 里的 **插件 → 添加插件 → 本地目录** 中选择 `dsh-pet-scatter` 文件夹并安装/启用。
5. **开始玩**：回到对话页，输入框下方会出现控制栏：

   > 🟢 大肥鱼碰撞散开　[已开启]　状态提示　[一键复原]

### 使用

- 最小化 DSH 或显示桌面，才能看到和拖动桌面图标。
- **碰撞散开**：拖动大肥鱼经过桌面图标（或等它自己溜达过去），被碰到的图标会像台球一样散开、互相碰撞并慢慢停下。
- **喂食**：拖动一个桌面图标，在大肥鱼身上松手。大肥鱼会显示「吃掉 &lt;图标名&gt;！」，播放吃东西动画并变大；约 1.8 秒后显示「噗——放气啦！」，肚子缩回去并乱飞，被吃掉的图标也会被甩出来在桌面上乱飞、撞散其他图标。连续喂多个图标会叠加肚子大小（最多 4 档）。
- **只有手动拖到它身上的才算**：图标只是在鱼身上经过、或大肥鱼自己撞到的，都只会触发碰撞散开，不会被吃掉。
- **一键复原**：把图标放回插件记录的位置并清空肚子，功能保持开启；控制栏开关切到「已关闭」或禁用插件也会停止功能并复原图标。
- 被吃掉的图标在消化期间藏在大肥鱼身下，放气后落地仍是真实的桌面图标，可以双击打开；「一键复原」也会把它放回原位。

### 工作原理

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

### 常见问题

- **控制栏提示「桌宠位置广播不可用」**：补丁没打，或打完没有重启 DSH/dsh-pet helper。重新运行 `node .\patch\apply-dsh-pet-bridge.mjs`，重启 DSH。
- **提示「未检测到桌宠位置」**：dsh-pet 没有运行，或没有开启桌面模式。
- **把图标拖到宠物上会弹出空白窗口**：dsh-pet 的旧版补丁缺少拖放拦截，重新运行补丁脚本并重启 DSH。
- **拖图标没有触发吃掉**：必须在大肥鱼身上松手（不是只是经过），并且图标不能是被 DSH 窗口遮住的；只有手动拖动的图标才算。
- **图标被鱼自己撞得乱七八糟**：点「一键复原」，或控制栏开关切到「已关闭」，或在插件管理里禁用插件。
- **助手启动失败 / 找不到 .NET**：安装 .NET Framework 4.8；或按下面的「构建」重新编译 `PetScatter.exe`。

### 卸载

1. 在 DSH 插件管理中禁用并移除 `dsh-pet-scatter`。禁用/卸载时会自动还原桌面图标并停掉 `PetScatter.exe`。
2. 想彻底还原 dsh-pet 的文件：重新安装 `dsh-pet@0.4.14`（会覆盖被补丁修改的三个 runtime 文件）。
3. 可删除 `%USERPROFILE%\.dsh\pet-scatter\` 目录（先移除插件）。

### 开发与构建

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

测试效果截图位于 `docs/images/`，`tests/` 里还包含图标探测和性能测试工具（`IconProbe.cs`、`IconNames.cs`、`MoveSpeed.cs`、`bench-sweep.mjs`）。

### 许可

[MIT](LICENSE) © 2026 Wisnwo

### 致谢

感谢 [dsh-pet](https://github.com/PC2005-cloud/dsh-pet) 提供的大肥鱼；本仓库只是通过它的桌面 helper 运行时文件做联动补丁，不是官方项目。

## English

### Features

- 🐟 **Collision scatter**: when the dsh-pet fish touches Windows desktop icons, it knocks the real desktop items aside; they collide with each other and slow to a stop.
- 😋 **Feeding**: drag a desktop icon onto the fish and release it. The fish plays an eating animation and says "吃掉 &lt;icon name&gt;!" (Ate &lt;icon name&gt;!), then grows its belly. About 1.8 seconds later it says "噗——放气啦！" (Farting!) and flies around; the eaten icon is flung out too and keeps bouncing into other icons.
- 🧲 **Only what you feed**: only icons that **you manually drag and release onto the fish** are eaten. Icons the fish bumps into by itself, or while flying, are only scattered — never eaten.
- ↩️ **One-click restore**: the control bar below the composer has a Restore button that returns all icons and resets the fish's belly while leaving the plugin enabled.
- 🖱️ **Real icons**: the plugin moves real items in Explorer's desktop list, so scattered or ejected icons can still be double-clicked to launch their apps.
- 🔌 **Plugin-level switch**: turning the switch off stops the behavior and restores icons; disabling or uninstalling the plugin also restores icons and stops the native helper.

### Requirements

| Item | Requirement |
| --- | --- |
| OS | Windows 10 / 11 (x64) |
| DSH | DeepSeek Harness Desktop; tested on **0.3.0-rc.2** (`engines.dsh: ^0.3.0-rc.2`) |
| Required companion plugin | [dsh-pet](https://github.com/PC2005-cloud/dsh-pet) **0.4.14**, with desktop-pet mode enabled |
| Node.js | >= 22.12.0 (to run this plugin and the patch script) |
| Runtime | .NET Framework 4.8 (normally included with Windows 10/11; required by the prebuilt `PetScatter.exe`) |

> This is not an official dsh-pet plugin. It works by applying a small bridge patch to dsh-pet's runtime helper.

### Installation

> **Prerequisite: dsh-pet must already be installed and enabled, and the fish must be visible on the desktop.** Installing this plugin without dsh-pet means there is no pet position to detect, so neither scattering nor feeding will work.

1. **Install dsh-pet**: install and enable [dsh-pet](https://github.com/PC2005-cloud/dsh-pet) in DSH and make sure desktop mode is on (the fish is visible on the desktop). The patch script has only been verified against **0.4.14**'s runtime file layout.
2. **Download this repository**:

   ```powershell
   git clone https://github.com/wofole19/dsh-pet-scatter.git
   ```

3. **Patch dsh-pet's runtime helper** (this plugin depends on the patch):

   ```powershell
   cd dsh-pet-scatter
   node .\patch\apply-dsh-pet-bridge.mjs
   ```

   The script finds the dsh-pet helper for the current DSH profile (default: `%USERPROFILE%\.dsh\profiles\desktop\node_modules\dsh-pet\runtime\electron-helper`) and idempotently adds:

   - `main/windows.js`: broadcasts the live pet hitbox on `127.0.0.1:47831` and listens for eat / fart / reset commands on `127.0.0.1:47832`;
   - `preload.js` + `renderer.js`: the eating bubble, belly scale, flying behavior, and drop handling that prevents Chromium from opening a blank window when a desktop icon is dropped on the pet.

   If your DSH profile is not named `desktop`, pass the helper directory explicitly:

   ```powershell
   node .\patch\apply-dsh-pet-bridge.mjs "C:\path\to\dsh-pet\runtime\electron-helper"
   ```

   **Then restart DSH** (or toggle the dsh-pet plugin off and on) so the desktop helper process reloads. If the bridge is missing, the control bar below the composer says "桌宠位置广播不可用" (pet position broadcast unavailable).

   > Upgrading or reinstalling dsh-pet overwrites the patch. Re-run the script and restart DSH afterward.

4. **Install this plugin**: in DSH, open **Plugins → Add plugin → Local directory**, select the `dsh-pet-scatter` folder, and install/enable it.
5. **Play**: return to the conversation view. A control bar appears below the composer:

   > 🟢 大肥鱼碰撞散开　[已开启]　status　[一键复原]

### Usage

- Minimize DSH (or show the desktop) to see and drag desktop icons.
- **Collision scatter**: drag the fish across desktop icons (or let it wander into them). Touched icons bounce apart like billiard balls and slow down.
- **Feeding**: drag a desktop icon and release it on the fish. The fish says it ate the icon, plays an eating animation and grows. After about 1.8 seconds it farts, shrinks back and flies away; the eaten icon is launched too and keeps bouncing into other icons. Feeding it several icons in a row stacks the belly scale (up to 4 levels).
- **Only manually dragged icons count**: an icon that merely passes over the fish, or that the fish bumps into by itself, is only scattered.
- **Restore**: the Restore button returns icons to the plugin's recorded positions and empties the fish's belly while keeping the feature on. Turning the control bar switch off, or disabling the plugin, also stops everything and restores icons.
- While digesting, an eaten icon is hidden under the fish. After being launched it is still a real desktop icon and can be double-clicked; Restore puts it back as well.

### How it works

```text
dsh-pet desktop helper ──UDP 47831 live hitbox──────▶ PetScatter.exe
       ▲                                                    │
       └──────UDP 47832 eat / fart / reset───────────────┘
                                                            │
                                   Win32 ListView messages (move real desktop icons)
                                                            ▼
                                                    Explorer desktop icons
DSH control bar ──HTTP /pet-scatter/*──▶ Host plugin ──stdin/stdout──▶ PetScatter.exe
```

- The **Host plugin** (`index.js`) copies `native/PetScatter.exe` into `%USERPROFILE%\.dsh\pet-scatter\` and runs it, and exposes authenticated `/pet-scatter/status` and `/pet-scatter/action` routes.
- The **native helper** (`native/PetScatter.cs`, .NET Framework 4.8) moves real desktop icons with `LVM_SETITEMPOSITION32`. Each frame wraps batch updates in `WM_SETREDRAW` so Explorer repaints once per frame instead of once per moved icon; with 56 icons moving at once it still holds about 60 fps (about 15 fps before this optimization).
- **Eating detection** happens entirely in the native helper:
  1. On mouse-down, the topmost window must be the desktop icon list (not DSH or another window, and not the fish itself), and there must be a desktop icon under the cursor;
  2. On mouse-up, the cursor must have moved past a threshold and be inside the fish's live hitbox;
  3. Only then does it send `eat`. Icons hit by the fish's own movement never go through this path.
- An eaten icon follows the fish under its belly. On `fart`, the icons are launched along with the fish and keep colliding with other icons.
- The executable is copied to `%USERPROFILE%\.dsh\pet-scatter\` because some DSH workspace files carry a Low integrity label, and a Low-integrity process cannot send messages to Explorer's desktop list. Do **not** test by double-clicking `native/PetScatter.exe` directly from the workspace.

All inter-process communication uses loopback only (`127.0.0.1`); nothing is sent to the internet.

### FAQ

- **Control bar says the pet position broadcast is unavailable**: the patch is missing or the helper was not restarted. Run `node .\patch\apply-dsh-pet-bridge.mjs` again and restart DSH.
- **Control bar says no pet position was detected**: dsh-pet is not running or desktop mode is off.
- **Dropping an icon on the pet opens a blank window**: the old dsh-pet patch is missing the drop guard. Re-run the patch script and restart DSH.
- **Dragging an icon does not trigger eating**: you must release it on the fish (not just pass over it), and the icon must not be covered by the DSH window. Only manually dragged icons count.
- **The fish scattered icons on its own**: click Restore, switch the control bar off, or disable the plugin.
- **The helper fails to start / .NET is missing**: install .NET Framework 4.8, or rebuild `PetScatter.exe` using the Build section below.

### Uninstall

1. Disable and remove `dsh-pet-scatter` in DSH's plugin manager. Disabling/uninstalling restores desktop icons and stops `PetScatter.exe`.
2. To fully revert dsh-pet, reinstall `dsh-pet@0.4.14` (this overwrites the three patched runtime files).
3. You may delete `%USERPROFILE%\.dsh\pet-scatter\` after removing the plugin.

### Development and build

Rebuild the native helper with the C# compiler included with Windows:

```powershell
& "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" `
  /nologo /platform:x64 /target:exe /optimize+ `
  /out:native\PetScatter.exe /r:System.Web.Extensions.dll native\PetScatter.cs
```

No JavaScript build is required. Syntax checks and tests:

```powershell
node --check index.js
node --check client.js
node --check patch\apply-dsh-pet-bridge.mjs
node tests\test-helper.mjs
```

> The scripts under `tests\` really move desktop icons to verify the physics and drag detection. Make sure your desktop can be restored before running them; they try to restore icons when they finish.

Effect screenshots live in `docs/images/`. `tests/` also contains the icon probing and performance tools (`IconProbe.cs`, `IconNames.cs`, `MoveSpeed.cs`, `bench-sweep.mjs`).

### License

[MIT](LICENSE) © 2026 Wisnwo

### Credits

Thanks to [dsh-pet](https://github.com/PC2005-cloud/dsh-pet) for the fish. This repository is not an official dsh-pet project; it only patches dsh-pet's desktop helper at runtime.
