# 丝之歌自动格挡 + 自动攻击（Silksong Auto Parry）

《空洞骑士：丝之歌》（Hollow Knight: Silksong）的 BepInEx 5 插件。玩家只管走位：

- **自动格挡**：敌人的攻击打到大黄蜂的那一刻，如果原版这一下能用针拼刀，就改成「刚好拼刀成功」。大黄蜂会真的挥一针，播放原版的火花和音效，敌人也会收到被格挡的事件。
- **自动攻击**：针够得着敌人就自动挥。空中优先下劈，劈中后弹起，可以接着劈。攻速遵守原版冷却，不会比手按更快。
- **测试工具**：大黄蜂不扣血、敌人不掉血、复制生成场景里的怪物、命中统计日志。
- **热更新**：游戏开着也能重新编译逻辑，1~2 秒内生效。

> 只适用于单人游戏。与 Team Cherry 无关。仓库不包含任何游戏代码或资源，反编译输出只放在本地的 `ref/` 里，已被 .gitignore 忽略。

## 安装

1. 在游戏目录里装好 [BepInEx 5](https://github.com/BepInEx/BepInEx/releases)（Mono x64，5.4.23.x），然后启动一次游戏，让它生成文件夹。
2. 可选：装 [BepInEx.ConfigurationManager](https://github.com/BepInEx/BepInEx.ConfigurationManager/releases)，就能在游戏里按 F1 改设置。
3. 编译并部署（需要 .NET SDK 8 或更新的版本）：

```powershell
dotnet build src/SilksongAutoParry -c Release        # 加载器 → BepInEx/plugins/SilksongAutoParry/
dotnet build src/SilksongAutoParry.Logic -c Release  # 逻辑   → BepInEx/autoparry-logic/
```

游戏不在 `C:\Program Files (x86)\Steam\steamapps\common\Hollow Knight Silksong` 时，在仓库根目录建 `GameDir.local.props`（已被 .gitignore 忽略）：

```xml
<Project>
  <PropertyGroup>
    <GameDir Condition="'$(GameDir)' == ''">D:\你的路径\Hollow Knight Silksong</GameDir>
  </PropertyGroup>
</Project>
```

也可以每次编译时加参数 `-p:GameDir=...`。编译时直接引用本机游戏的 `Assembly-CSharp.dll`，所以编译结果总是和你装的游戏版本一致。

## 快捷键与设置

设置文件在 `BepInEx/config/local.silksong.autoparry.cfg`，也可以在游戏里按 F1 修改。

| 键 | 默认 | 说明 |
|---|---|---|
| F8 | — | 自动格挡 开/关 |
| F9 | — | 自动攻击 开/关 |
| F10 | — | 大黄蜂不扣血 开/关（测试用） |
| F11 | — | 敌人不掉血 开/关（测试用） |
| F6 | — | 生成怪物菜单 |
| `General.Scope` | ParryableOnly | `ParryableOnly` 只挡原版能拼刀的攻击；`AllEnemyAttacks` 所有敌人伤害都挡 |
| `General.PlaySwing` | true | 格挡时真的挥一针（有动作）；关掉则只播拼刀特效 |
| `AutoAttack.Up` / `Behind` / `Down` | true / true / false | 头顶上挑、身后转身砍、空中下劈（开启后在空中优先使用） |
| `Debug.LogAutoAttack` | false | 逐刀记录命中/落空、下劈轨迹、「下劈机会」统计 |

## 原理

所有判断都用游戏运行时自己的数据（攻击框标记、刀形、护符配置、物理层），不按怪物或招式调参，换怪、换护符都能自动适应。

### 自动格挡

- 敌人攻击框上的 `DamageHero` 组件碰到大黄蜂后，原版最终会调用 `HeroController.TakeDamage`。原版拼刀的入口是 `DamageHero.TryClashTinkCollider`，它会启动私有协程 `DamageHero.NailClash`，负责音效、火花、`NailParry()` 无敌、后弹，并发出 `PARRIED` 事件。
- Harmony 前置补丁挂在 `TakeDamage` 上。先照抄原版的前置判断，原版本来就不掉血的情况（无敌帧、闪避、十字绣招架等）一律不插手。攻击框标了 `canClashTink`（也就是原版能拼刀）时，就先调用原版 `Attack()` 挥一针，再运行原版的 `NailClash`，然后跳过这次受伤。

### 自动攻击

- **够不够得着**：每个方向的挥针（`NailSlash` / `Downspike`）都有一个多边形判定框，平时关着，但形状数据一直在。把它换算到世界坐标后，按原版针的规则筛选目标：物理层碰撞矩阵、`DamageEnemies` 忽略的层、用 `HitTaker.TryGetHealthManager` 找受击对象、跳过处于闪避中的敌人。然后拿真实刀形和敌人受击框做精确的相交检测，并预判出刀那一刻双方的相对位置。
- **怎么出手**：先问原版 `CanAttack()`（包含攻击冷却），可以出手才调用 `Attack()`，和按攻击键走同一条路。
- **下劈**：按护符的 `HeroControllerConfig` 计算路线。DownSpike 型先起手停顿，再斜向下冲刺，模型里计入起手期间的横移和上下飘动、离地高度，以及怪会不会在起手期间撞上来。Slash 型直接看刀形。Custom 型不自动下劈。这些常数都是用日志里的实际轨迹对照校准的。
- **不出手的情况**：疾跑、贴墙、回血（缚丝）、游泳、过场动画、暂停或菜单打开。

### 测试工具

- **不扣血**：使用游戏自带但发售版没开放的 `CheatManager`。大黄蜂设为 `Invincibility = TestInvincible`，照样挨打、有硬直，只是不扣血。敌人设为 `NailDamage = NoDamage`。
- **生成怪物**：做法和 Silksong DebugMod 的 Clone 相同。进场景时，把每种带 `HealthManager` 的敌人复制一份「样本」，放进一个未激活的 `DontDestroyOnLoad` 容器，并删掉 `Persistent*` 存档组件，然后从样本 `Instantiate`。只能生成这次启动后去过的场景里出现过的敌人。

## 结构与热更新

| 项目 | 部署到 | 作用 |
|---|---|---|
| `src/SilksongAutoParry` | `BepInEx/plugins/SilksongAutoParry/` | 很薄的加载器。改它要重启游戏才生效（游戏开着也能部署：旧文件会被改名成 `.old`） |
| `src/SilksongAutoParry.Logic` | `BepInEx/autoparry-logic/` | 全部逻辑。游戏开着直接编译，1~2 秒内生效 |

加载器每秒检查一次逻辑 dll 的修改时间。发现变化后，把文件读进内存（不锁文件），用 Mono.Cecil 给程序集改一个唯一的名字再加载，新版加载成功后才撤掉旧版的 Harmony 补丁。设置项只用 bool、string、KeyboardShortcut：热更新后新版用同样的键重新绑定设置项，类型一致才能拿回原来的值。

## 自检命令（开发用）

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

## 游戏更新后

重新反编译 `Assembly-CSharp.dll`，核对用到的私有成员是否还在：

```powershell
dotnet tool install -g ilspycmd
ilspycmd -p -o ref/Assembly-CSharp "<游戏>/Hollow Knight Silksong_Data/Managed/Assembly-CSharp.dll"
```

找不到成员时，mod 会在日志里写「初始化失败」，然后不生效，游戏按原版运行。

## 许可证

[MIT](LICENSE)
