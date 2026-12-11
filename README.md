# 丝之歌自动格挡 + 自动攻击（Silksong Auto Parry）

[![CI](https://github.com/GGGLHHH/silksong-autoparry/actions/workflows/ci.yml/badge.svg)](https://github.com/GGGLHHH/silksong-autoparry/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/GGGLHHH/silksong-autoparry)](https://github.com/GGGLHHH/silksong-autoparry/releases/latest)

《空洞骑士：丝之歌》（Hollow Knight: Silksong）的 BepInEx 5 插件。装上之后，你只需要专心走位：

- **自动格挡**：敌人的攻击打到大黄蜂的那一刻，只要原版这一下能用针拼刀，就自动挥针拼刀，用的是原版的动作、火花和音效。
- **自动攻击**：针够得着敌人就自动挥；在空中优先下劈，劈中弹起后可以接着劈。攻速遵守原版冷却，不会比手按更快。
- **测试工具**：大黄蜂不扣血、敌人不掉血、在身边生成怪物、逐刀命中日志。
- **热更新**（开发用）：游戏开着也能重新编译逻辑，1~2 秒内生效。

> 只适用于单人游戏。与 Team Cherry 无关。仓库和发布包都不包含任何游戏代码或资源。

---

## 安装

### 1. 安装 BepInEx 5（只需一次）

1. 下载 [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) 的 `BepInEx_win_x64_5.4.23.x.zip`（Windows，Mono，64 位）。
2. 解压到游戏根目录，也就是和 `Hollow Knight Silksong.exe` 同一层。Steam 默认路径是 `C:\Program Files (x86)\Steam\steamapps\common\Hollow Knight Silksong`，可以在 Steam 里右键游戏 → 管理 → 浏览本地文件 打开。
3. 启动一次游戏再退出，BepInEx 会生成 `BepInEx/config`、`BepInEx/plugins` 等文件夹。

### 2. 安装本 mod

1. 到 [Releases](https://github.com/GGGLHHH/silksong-autoparry/releases/latest) 下载 `SilksongAutoParry-<版本>.zip`。
2. 解压到**游戏根目录**，解压后应该有这两个文件：
   ```
   BepInEx/plugins/SilksongAutoParry/SilksongAutoParry.dll     加载器
   BepInEx/autoparry-logic/SilksongAutoParry.Logic.dll         功能逻辑
   ```
3. 启动游戏。

**可选**：装 [BepInEx.ConfigurationManager](https://github.com/BepInEx/BepInEx.ConfigurationManager/releases) 的 BepInEx5 版本，就能在游戏里按 **F1** 打开设置面板。

### 3. 确认装好了

打开 `BepInEx/LogOutput.log`，能看到下面两行就说明装好了：

```
[Info   :Auto Parry] 逻辑 v0.6.0 已加载，开关=True，范围=ParryableOnly ...
[Info   :Auto Parry] 已加载逻辑：... 编译的版本
```

如果看到「初始化失败」，通常是游戏更新后内部代码变了，mod 会自动停用，游戏按原版运行，请等新版本。

### 卸载

删除 `BepInEx/plugins/SilksongAutoParry/` 和 `BepInEx/autoparry-logic/` 即可。mod 不写存档，随时可以装上或卸掉。

### 版本兼容

| 组件 | 版本 |
|---|---|
| 游戏 | 1.0.30000（Steam build 22479045），Unity 6000.0.50 |
| BepInEx | 5.4.23.x（Mono x64） |

---

## 使用方式

### 快捷键

| 键 | 功能 | 默认 |
|---|---|---|
| **F8** | 自动格挡 开/关 | 开 |
| **F9** | 自动攻击 开/关 | 开 |
| **F10** | 大黄蜂不扣血（测试用；照样挨打、有硬直，只是不扣血） | 关 |
| **F11** | 敌人不掉血（测试用；照样有受击反馈，不会死） | 关 |
| **F6** | 生成怪物菜单（点名字就在大黄蜂前方生成一只） | — |
| F1 | 设置面板（需要装 ConfigurationManager） | — |

切换时屏幕左上角会提示当前状态。

### 设置项

设置文件在 `BepInEx/config/local.silksong.autoparry.cfg`，也可以在 F1 面板里改，改完立即生效。

| 设置 | 默认 | 说明 |
|---|---|---|
| `General.Enabled` | true | 自动格挡总开关 |
| `General.Scope` | ParryableOnly | `ParryableOnly`：只挡原版本来就能拼刀的攻击；`AllEnemyAttacks`：所有敌人伤害都挡（包括撞身体、飞弹） |
| `General.PlaySwing` | true | 格挡时让大黄蜂真的挥一针；关掉则只播拼刀特效 |
| `AutoAttack.Enabled` | true | 自动攻击开关 |
| `AutoAttack.Up` | true | 头顶的敌人自动上挑 |
| `AutoAttack.Behind` | true | 身后的敌人自动转身砍 |
| `AutoAttack.Down` | false | 空中优先下劈（打得到才劈，劈中会弹起）。下劈会改变下落轨迹，喜欢自己控制空中走位的话就保持关闭 |
| `Testing.HeroNoHealthLoss` / `EnemyNoHealthLoss` | false | 同 F10 / F11。**会写进设置文件，下次启动时保持**，测完记得关掉 |
| `Debug.LogEachParry` / `LogAutoAttack` | false | 逐次记录格挡、逐刀记录命中或落空，排查问题时打开 |

### 什么时候会、什么时候不会自动出手

- 自动攻击只砍敌人（带血量的对象），不砍草、罐子这类场景物件。
- 出手前会用当前护符真实的刀形算一遍「这一刀能不能砍到」，砍不到就不挥，换护符后自动适应。
- **不会出手**的情况：疾跑、贴墙、回血（缚丝）、游泳、过场动画、暂停或菜单打开，以及原版此刻不允许出手时（攻击冷却、冲刺、受击硬直）。
- 下劈会在这些情况下改用别的方向或不劈：离地不到 1 格（原版会判定落地并取消下劈）、怪贴在身边（起手期间会被撞断），或者护符的下劈是特殊动作（Custom 类型）。
- 攻击冷却是原版规则：猎人护符每次出手后要等 0.41 秒，下劈后还有 0.25 秒恢复期，这期间不能再下劈。mod 不会突破这些限制。

### 测试玩法

1. 按 F10、F11 打开不扣血。
2. 按 F6 生成几只怪。只能生成**这次启动游戏后去过的场景里出现过的怪**，去的地方越多，能选的越多；菜单里也可以「清除已生成」。
3. 打开 `Debug.LogAutoAttack`，就能在 `BepInEx/LogOutput.log` 里看到每一刀打中还是落空，以及落空时双方的位置。

---

## 原理

所有判断都用游戏运行时自己的数据：攻击框标记、刀形、护符配置、物理层。不按怪物或招式调参，换怪、换护符都能自动适应。

### 自动格挡

- 原版里，敌人攻击框上的 `DamageHero` 组件碰到大黄蜂后，最终会调用 `HeroController.TakeDamage`。原版拼刀的入口是 `DamageHero.TryClashTinkCollider`，它会启动私有协程 `DamageHero.NailClash`，负责音效、火花、`NailParry()` 无敌、后弹，并发出 `PARRIED` 事件。
- mod 用 Harmony 前置补丁挂在 `TakeDamage` 上。先照抄原版的前置判断，原版本来就不掉血的情况（无敌帧、闪避、十字绣招架等）一律不插手。攻击框标了 `canClashTink`（原版能拼刀）时，就先调用原版 `Attack()` 挥一针，再运行原版的 `NailClash`，然后跳过这次受伤。

### 自动攻击

- **够不够得着**：每个方向的挥针（`NailSlash` / `Downspike`）都有一个多边形判定框，平时关着，但形状数据一直在。把它换算到世界坐标后，按原版针的规则筛选目标：物理层碰撞矩阵、`DamageEnemies` 忽略的层、用 `HitTaker.TryGetHealthManager` 找受击对象、跳过处于闪避中的敌人。然后拿真实刀形和敌人受击框做精确的相交检测，并按双方的相对速度预判出刀那一刻的位置。
- **怎么出手**：先问原版 `CanAttack()`（包含攻击冷却），可以出手才调用 `Attack()`，和按攻击键走同一条路。
- **下劈**：按护符的 `HeroControllerConfig` 计算路线。DownSpike 型是先起手停顿、再斜向下冲刺，模型里计入了起手期间的横移和上下飘动、离地高度，以及怪会不会在起手期间撞上来。这些常数都是用日志里的实际轨迹对照校准的。
- **命中统计**：用 `HealthManager.Hit` 的后置补丁确认每一刀是否真的打中。

### 测试工具

- **不扣血**：使用游戏自带但发售版没开放的 `CheatManager`。大黄蜂设为 `Invincibility = TestInvincible`，敌人设为 `NailDamage = NoDamage`。
- **生成怪物**：做法和 Silksong DebugMod 的 Clone 相同。进场景时把每种敌人复制一份样本，放进一个未激活的 `DontDestroyOnLoad` 容器，并删掉负责写存档的 `Persistent*` 组件，然后从样本 `Instantiate`。

---

## 从源码编译

需要 [.NET SDK](https://dotnet.microsoft.com/download) 10（或 9.0.200 以上，用来打开 `.slnx`）。

```powershell
dotnet build SilksongAutoParry.slnx -c Release
```

- 本机装了游戏和 BepInEx：直接引用游戏目录里的程序集，编译后**自动部署进游戏**。
- 没装游戏：自动改用 NuGet 上的引用程序集（见下文「基础设施」），只编译、不部署。

游戏不在 Steam 默认路径时，在仓库根目录建 `GameDir.local.props`（已被 .gitignore 忽略）：

```xml
<Project>
  <PropertyGroup>
    <GameDir Condition="'$(GameDir)' == ''">D:\你的路径\Hollow Knight Silksong</GameDir>
  </PropertyGroup>
</Project>
```

也可以每次编译时加参数 `-p:GameDir=...`。

### 结构与热更新

| 项目 | 部署到 | 作用 |
|---|---|---|
| `src/SilksongAutoParry` | `BepInEx/plugins/SilksongAutoParry/` | 很薄的加载器，基本不改。改了要重启游戏才生效（游戏开着也能部署：旧文件会被改名成 `.old`） |
| `src/SilksongAutoParry.Logic` | `BepInEx/autoparry-logic/` | 全部功能逻辑。**游戏开着直接编译，1~2 秒内生效** |

加载器每秒检查一次逻辑 dll 的修改时间。发现变化后，把文件读进内存（不锁文件），用 Mono.Cecil 给程序集改一个唯一的名字再加载，新版加载成功后才撤掉旧版的 Harmony 补丁。设置项只用 bool、string、KeyboardShortcut：热更新后新版用同样的键重新绑定设置项，类型一致才能拿回原来的值。

### 自检命令

在 `BepInEx/config/` 下新建 `autoparry.selftest`，写入一行命令。mod 读到后执行并删除这个文件，结果写进 `BepInEx/LogOutput.log`，以 `[自检]` 开头：

| 命令 | 作用 |
|---|---|
| `state` | 场景、血量、各开关状态、命中统计 |
| `load N` | 在主菜单读第 N 个存档位 |
| `test` / `test 3` | 在大黄蜂身边生成假攻击，走真实的 `TakeDamage`，检查格挡和挥针（可以加延迟秒数） |
| `hurt` | 临时关掉格挡，用不可拼刀的假攻击真打一下，检查扣不扣血 |
| `scan` | 自动攻击这一帧的判断过程：出手限制、各方向判定框、目标、冷却和下劈参数 |
| `enemies` / `spawn 名字` / `despawn` | 列出怪物样本 / 生成一只 / 清除已生成的 |
| `hop 22` | 把大黄蜂往上抛（测下劈用） |
| `set Section.Key true/false` | 改一个开关类设置 |

---

## 基础设施

### 两种编译模式

由 `Directory.Build.props` 自动判断，也可以用 `-p:UseGameLibs=true/false` 强制指定：

| 模式 | 什么时候 | 引用来源 | 编译后 |
|---|---|---|---|
| 本机游戏 | 游戏目录里有 `Assembly-CSharp.dll` 和 BepInEx | 游戏的 `Managed/`、`BepInEx/core/` | 自动部署进游戏 |
| GameLibs | 没有游戏（CI） | NuGet 引用程序集，见下表 | 只输出到 `bin/` |

GameLibs 模式用到的包（`nuget.config` 里配了 nuget.org 和 BepInEx 源）：

| 包 | 版本 | 说明 |
|---|---|---|
| `Silksong.GameLibs` | `1.2.0-silksong1.0.30000` | 社区维护的游戏引用程序集，去掉了方法体、成员全部公开，不含游戏代码 |
| `UnityEngine.Modules` | `6000.0.50` | 和游戏的 Unity 版本一致 |
| `BepInEx.Core` | `5.4.21` | BepInEx 5 和 HarmonyX |
| `Mono.Cecil` | `0.10.4` | 和 BepInEx 5.4.23 自带的版本一致（加载器在运行时用的就是它） |

版本号由 `$(Version)` 决定：`Directory.Build.targets` 会生成 `BuildInfo.Version`，BepInPlugin 的版本和日志里的版本都用它。发布时由 tag 传入。

### CI（`.github/workflows/ci.yml`）

推送到 `main`、提交 PR、或手动触发时运行：在 Ubuntu 上用 GameLibs 模式编译并打包，zip 作为 Actions artifact 上传，版本号是 `0.0.0-ci.<运行编号>`。

### 发布（`.github/workflows/release.yml`）

推送 `v` 开头的 tag 时运行：用 tag 里的版本号编译、打包，然后创建 GitHub Release，附上 zip 和自动生成的更新说明。

```bash
git tag v0.6.1
git push origin v0.6.1
```

### 打包脚本（`build/package.sh`）

```bash
bash build/package.sh 0.6.1          # → dist/SilksongAutoParry-0.6.1.zip
```

用 GameLibs 模式编译，再按游戏目录结构打包成 zip（`BepInEx/plugins/...`、`BepInEx/autoparry-logic/...`、README、LICENSE）。有 `zip` 命令时用 `zip`，没有时用 Python（Windows 的 Git Bash 下也能跑）。

### 游戏更新后

1. 等 `Silksong.GameLibs` 发布对应新游戏版本的包，修改 `Directory.Build.targets` 里的版本号。
2. 重新反编译，核对用到的私有成员是否还在：
   ```powershell
   dotnet tool install -g ilspycmd
   ilspycmd -p -o ref/Assembly-CSharp "<游戏>/Hollow Knight Silksong_Data/Managed/Assembly-CSharp.dll"
   ```
   `ref/` 已被 .gitignore 忽略，不会提交。
3. 在本机游戏里跑一遍自检（`test`、`scan`），再打 tag 发布。

找不到成员时，mod 会在日志里写「初始化失败」，然后不生效，游戏按原版运行。

---

## 许可证

[MIT](LICENSE)
