using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace SilksongAutoParry.Logic
{
    /// <summary>
    /// 设置项。只用 BepInEx 认识的基本类型（bool / string / KeyboardShortcut）：
    /// 热更新后新版本会用同样的键重新 Bind，类型一致才能拿回同一个设置项；自定义枚举每次加载都是「新类型」，会冲突。
    /// </summary>
    internal static class Settings
    {
        public const string ScopeParryable = "ParryableOnly";
        public const string ScopeAll = "AllEnemyAttacks";

        public static ConfigEntry<bool> Enabled;
        public static ConfigEntry<KeyboardShortcut> ToggleKey;
        public static ConfigEntry<string> Scope;
        public static ConfigEntry<bool> PlaySwing;
        public static ConfigEntry<bool> LogEachParry;
        public static ConfigEntry<bool> AutoAttack;
        public static ConfigEntry<KeyboardShortcut> AutoAttackKey;
        public static ConfigEntry<bool> AutoAttackUp;
        public static ConfigEntry<bool> AutoAttackBehind;
        public static ConfigEntry<bool> AutoAttackDown;
        public static ConfigEntry<bool> LogAutoAttack;
        public static ConfigEntry<bool> HeroNoHealthLoss;
        public static ConfigEntry<KeyboardShortcut> HeroNoHealthLossKey;
        public static ConfigEntry<bool> EnemyNoHealthLoss;
        public static ConfigEntry<KeyboardShortcut> EnemyNoHealthLossKey;
        public static ConfigEntry<KeyboardShortcut> SpawnMenuKey;

        public static bool ParryAll => Scope.Value == ScopeAll;

        public static void Bind(ConfigFile cfg)
        {
            Enabled = cfg.Bind("General", "Enabled", true, "自动格挡总开关");
            ToggleKey = cfg.Bind("General", "ToggleKey", new KeyboardShortcut(KeyCode.F8), "游戏里按这个键切换开/关");
            Scope = cfg.Bind("General", "Scope", ScopeParryable, new ConfigDescription(
                "ParryableOnly = 只挡原版能拼刀的攻击；AllEnemyAttacks = 所有敌人伤害都挡",
                new AcceptableValueList<string>(ScopeParryable, ScopeAll)));
            PlaySwing = cfg.Bind("General", "PlaySwing", true, "格挡时让大黄蜂真的挥一针（有动作）；关掉则只有拼刀特效");
            LogEachParry = cfg.Bind("Debug", "LogEachParry", false, "每次自动格挡都写一行日志（排查问题时打开）");
            AutoAttack = cfg.Bind("AutoAttack", "Enabled", true, "自动攻击：针够得着敌人就自动挥");
            AutoAttackKey = cfg.Bind("AutoAttack", "ToggleKey", new KeyboardShortcut(KeyCode.F9), "游戏里按这个键切换自动攻击开/关");
            AutoAttackUp = cfg.Bind("AutoAttack", "Up", true, "头顶的敌人自动上挑");
            AutoAttackBehind = cfg.Bind("AutoAttack", "Behind", true, "身后的敌人自动转身砍");
            AutoAttackDown = cfg.Bind("AutoAttack", "Down", false, "空中时优先下劈（打得到才劈，劈中会弹起）");
            LogAutoAttack = cfg.Bind("Debug", "LogAutoAttack", false, "每次自动攻击都写一行日志");
            HeroNoHealthLoss = cfg.Bind("Testing", "HeroNoHealthLoss", false, "大黄蜂受伤不扣血（照样会被打中、有硬直，只是血不少）");
            HeroNoHealthLossKey = cfg.Bind("Testing", "HeroNoHealthLossKey", new KeyboardShortcut(KeyCode.F10), "切换「大黄蜂不扣血」");
            EnemyNoHealthLoss = cfg.Bind("Testing", "EnemyNoHealthLoss", false, "所有敌人受伤不掉血（照样有受击反馈，不会死）");
            EnemyNoHealthLossKey = cfg.Bind("Testing", "EnemyNoHealthLossKey", new KeyboardShortcut(KeyCode.F11), "切换「敌人不掉血」");
            SpawnMenuKey = cfg.Bind("Testing", "SpawnMenuKey", new KeyboardShortcut(KeyCode.F6), "打开/关闭生成怪物菜单");
        }
    }

    /// <summary>
    /// 加载器（SilksongAutoParry.dll）通过反射调用这里的 Load / Unload / Update / OnGUI。
    /// 这个 dll 可以在游戏运行中重新编译替换，加载器发现文件变了就先 Unload 旧版、再 Load 新版。
    /// </summary>
    public static class Entry
    {
        public const string Version = BuildInfo.Version;
        private const string HarmonyId = "local.silksong.autoparry.logic";

        internal static MonoBehaviour Host;
        internal static ManualLogSource Log;
        internal static ConfigFile Config;
        private static Harmony harmony;

        private static float toastUntil;
        private static string toastText;
        private static bool inputBroken;

        public static void Load(MonoBehaviour host, ConfigFile cfg, ManualLogSource log)
        {
            Host = host;
            Log = log;
            Config = cfg;
            Settings.Bind(cfg);
            // 游戏更新后私有成员可能改名：找不到就不打补丁，游戏按原版运行，而不是半生效出怪事
            if (!AutoParry.Init(out string why))
            {
                Log.LogError("初始化失败，自动格挡未启用：" + why);
                return;
            }
            if (!AutoAttack.Init(out string whyAa))
            {
                Log.LogWarning("自动攻击初始化失败，只启用自动格挡：" + whyAa);
                Settings.AutoAttack.Value = false;
            }
            try { Spawner.Init(); } catch (Exception e) { Log.LogWarning("生成怪物初始化失败：" + e.Message); }
            harmony = new Harmony(HarmonyId);
            harmony.PatchAll(typeof(TakeDamagePatch));
            harmony.PatchAll(typeof(EnemyHitPatch));
            Log.LogInfo($"逻辑 v{Version} 已加载，开关={Settings.Enabled.Value}，范围={Settings.Scope.Value}，挥针={Settings.PlaySwing.Value}，切换键={Settings.ToggleKey.Value}；自动攻击={Settings.AutoAttack.Value}（{Settings.AutoAttackKey.Value}）；大黄蜂不扣血={Settings.HeroNoHealthLoss.Value}（{Settings.HeroNoHealthLossKey.Value}），敌人不掉血={Settings.EnemyNoHealthLoss.Value}（{Settings.EnemyNoHealthLossKey.Value}）");
        }

        public static void Unload()
        {
            // 撤掉本版本打的补丁，新版本会重新打
            harmony?.UnpatchSelf();
            Cheats.Reset();
            Spawner.Unload();
            harmony = null;
        }

        public static void Update()
        {
            SelfTest.Poll(Host);
            Cheats.Tick();
            AutoAttack.Tick();
            if (inputBroken) return;
            try
            {
                if (Settings.ToggleKey.Value.IsDown())
                {
                    Settings.Enabled.Value = !Settings.Enabled.Value;
                    Toast("自动格挡：" + (Settings.Enabled.Value ? "开" : "关"));
                    Log.LogInfo("切换 → " + (Settings.Enabled.Value ? "开" : "关") + $"（本次加载后已自动格挡 {AutoParry.Count} 次）");
                }
                if (Settings.HeroNoHealthLossKey.Value.IsDown())
                {
                    Settings.HeroNoHealthLoss.Value = !Settings.HeroNoHealthLoss.Value;
                    Toast("大黄蜂不扣血：" + (Settings.HeroNoHealthLoss.Value ? "开" : "关"));
                }
                if (Settings.EnemyNoHealthLossKey.Value.IsDown())
                {
                    Settings.EnemyNoHealthLoss.Value = !Settings.EnemyNoHealthLoss.Value;
                    Toast("敌人不掉血：" + (Settings.EnemyNoHealthLoss.Value ? "开" : "关"));
                }
                if (Settings.SpawnMenuKey.Value.IsDown()) Spawner.ToggleMenu();
                if (Settings.AutoAttackKey.Value.IsDown())
                {
                    Settings.AutoAttack.Value = !Settings.AutoAttack.Value;
                    Toast("自动攻击：" + (Settings.AutoAttack.Value ? "开" : "关"));
                    Log.LogInfo("自动攻击 → " + (Settings.AutoAttack.Value ? "开" : "关") + $"（本次加载后已自动攻击 {AutoAttack.Count} 次）");
                }
            }
            catch (Exception e)
            {
                // 游戏若关掉了旧版输入系统，这里会抛异常；那就只能用 F1 面板或改 cfg 来开关
                inputBroken = true;
                Log.LogWarning("读取按键失败，热键停用（可以用 F1 面板开关）：" + e.Message);
            }
        }

        public static void Toast(string text)
        {
            toastText = text;
            toastUntil = Time.unscaledTime + 1.5f;
        }

        public static void OnGUI()
        {
            Spawner.OnGUI();
            if (Time.unscaledTime > toastUntil) return;
            var style = new GUIStyle(GUI.skin.box) { fontSize = 22 };
            GUI.Box(new Rect(20, 20, 320, 40), toastText, style);
        }
    }
}
