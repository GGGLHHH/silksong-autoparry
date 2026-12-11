using System;
using System.Collections;
using System.IO;
using BepInEx;
using GlobalEnums;
using UnityEngine;
using UnityEngine.Events;

namespace SilksongAutoParry.Logic
{
    /// <summary>
    /// 开发自检：在 BepInEx/config/ 下放一个 autoparry.selftest 文件（内容是一行命令），mod 每秒检查一次，读到就执行并删掉文件。
    ///   load N  —— 从主菜单读第 N 个存档位
    ///   state   —— 把当前状态写进日志
    ///   test    —— 在大黄蜂身边生成假的敌人攻击，走一遍真实的 TakeDamage，检查自动格挡是否生效
    /// 没有这个文件时什么都不做。
    /// </summary>
    internal static class SelfTest
    {
        private static float nextCheck;
        private static string TriggerPath => Path.Combine(Paths.ConfigPath, "autoparry.selftest");

        private static void L(string s) => Entry.Log.LogInfo("[自检] " + s);

        public static void Poll(MonoBehaviour host)
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 1f;
            if (!File.Exists(TriggerPath)) return;
            string cmd;
            try { cmd = File.ReadAllText(TriggerPath).Trim(); File.Delete(TriggerPath); }
            catch (Exception e) { L("读取触发文件失败：" + e.Message); return; }
            L("收到命令：" + cmd);
            try
            {
                if (cmd.StartsWith("load ")) GameManager.instance.LoadGameFromUI(int.Parse(cmd.Substring(5).Trim()));
                else if (cmd == "state") LogState();
                else if (cmd == "scan") Scan();
                else if (cmd == "hurt") host.StartCoroutine(Hurt());
                else if (cmd == "enemies") L($"capture 新增 {Spawner.Capture()}；样本：" + string.Join(" | ", Spawner.Names));
                else if (cmd.StartsWith("spawn ")) host.StartCoroutine(SpawnCheck(cmd.Substring(6).Trim()));
                else if (cmd.StartsWith("hop"))
                {
                    // 测试用：把大黄蜂往上抛（设置刚体速度），让她进入空中，测下劈
                    float v = cmd.Length > 4 ? float.Parse(cmd.Substring(4).Trim()) : 20f;
                    var hc = HeroController.instance;
                    var rb = HarmonyLib.AccessTools.Field(typeof(HeroController), "rb2d").GetValue(hc) as Rigidbody2D;
                    rb.linearVelocity = new Vector2(0f, v);
                    L($"hop：v={v} 位置={hc.transform.position}");
                }
                else if (cmd == "despawn") L("清除 " + Spawner.DespawnAll() + " 只");
                else if (cmd.StartsWith("set ")) SetBool(cmd.Substring(4).Trim());
                else if (cmd == "test" || cmd.StartsWith("test ")) host.StartCoroutine(Run(cmd.Length > 5 ? float.Parse(cmd.Substring(5).Trim()) : 0f));
                else L("未知命令");
            }
            catch (Exception e) { L("命令执行出错：" + e); }
        }

        private static void LogState()
        {
            var gm = GameManager.instance;
            var hc = HeroController.instance;
            var pd = PlayerData.instance;
            L($"场景={(gm ? gm.sceneName : "null")} gameState={(gm ? gm.GameState.ToString() : "null")} 游戏场景={(gm && gm.IsGameplayScene())} " +
              $"hero={(hc != null)} 可受伤={(hc != null && hc.CanTakeDamage())} 血={(pd != null ? pd.health : -1)}/{(pd != null ? pd.maxHealth : -1)} 开关={Settings.Enabled.Value} 已格挡={AutoParry.Count} 自动攻击={Settings.AutoAttack.Value} 已攻击={AutoAttack.Count}（命中 {AutoAttack.Hits} / 落空 {AutoAttack.Misses} / 打到别的 {AutoAttack.HitOther}） 作弊：Invincibility={CheatManager.Invincibility} NailDamage={CheatManager.NailDamage}");
        }

        /// <summary>把自动攻击这一帧的判断过程写进日志：能不能出手、每个方向的判定框、找到的目标。</summary>
        /// <summary>set Section.Key true|false：改一个开关类设置（会写回 cfg 文件）。</summary>
        private static void SetBool(string arg)
        {
            var parts = arg.Split(' ');
            var key = parts[0].Split('.');
            if (parts.Length != 2 || key.Length != 2 || !bool.TryParse(parts[1], out bool v)) { L("用法：set Section.Key true|false"); return; }
            if (Entry.Config.TryGetEntry<bool>(key[0], key[1], out var entry)) { entry.Value = v; L($"{arg} 已设置"); }
            else L("找不到设置项 " + parts[0]);
        }

        /// <summary>hurt：临时关掉自动格挡，用一个不可拼刀的假攻击真打大黄蜂一下，看血量变不变（验证「不扣血」）。</summary>
        private static IEnumerator Hurt()
        {
            var hc = HeroController.instance; var pd = PlayerData.instance;
            if (hc == null || pd == null) { L("hurt：没有 hero"); yield break; }
            yield return WaitCanTakeDamage(hc, 5f);
            bool saved = Settings.Enabled.Value;
            Settings.Enabled.Value = false;
            var go = MakeDamager("AutoParrySelfTest_Hurt", hc, false);
            int hp0 = pd.health;
            hc.TakeDamage(go, CollisionSide.right, 1, HazardType.ENEMY);
            bool recoiled = hc.cState.recoiling || hc.cState.Invulnerable;
            yield return new WaitForSecondsRealtime(0.6f);
            Settings.Enabled.Value = saved;
            L($"hurt：血 {hp0}→{pd.health}，有受击反应={recoiled}，Invincibility={CheatManager.Invincibility}");
            UnityEngine.Object.Destroy(go);
        }

        private static IEnumerator SpawnCheck(string name)
        {
            var go = Spawner.Spawn(name);
            if (go == null) { L("spawn：没有这个样本：" + name); yield break; }
            yield return new WaitForSecondsRealtime(1.5f);
            if (go == null) { L("spawn：生成后 1.5 秒内被销毁了"); yield break; }
            var hm = go.GetComponent<HealthManager>();
            var hc = HeroController.instance;
            L($"spawn：{go.name} 激活={go.activeInHierarchy} 位置={go.transform.position}（大黄蜂 {hc.transform.position}） hp={(hm ? hm.hp : -1)} 死亡={(hm && hm.isDead)}");
        }

        private static void Scan()
        {
            var hc = HeroController.instance;
            if (hc == null) { L("scan：没有 hero"); return; }
            L("scan：出手限制=" + (AutoAttack.Blocker(hc) ?? "无") + $"，朝向={(hc.cState.facingRight ? "右" : "左")}，位置={hc.transform.position}，在地上={hc.cState.onGround}");
            var cfg = hc.Config;
            if (cfg != null)
            {
                var ds = HarmonyLib.AccessTools.Field(typeof(HeroController), "downSpike").GetValue(hc) as Component;
                AutoAttack.SlashArea(hc, ds, false, out var dmin, out var dmax);
                AutoAttack.FindDownTarget(hc, false, out var dhm);
                L($"  冷却：AttackCooldownTime={cfg.AttackCooldownTime:F3} QuickAttackCooldownTime={cfg.QuickAttackCooldownTime:F3} AttackDuration={cfg.AttackDuration:F3} AttackRecoveryTime={cfg.AttackRecoveryTime:F3} DownspikeRecoveryTime={cfg.DownspikeRecoveryTime:F3}");
                L($"  下劈：类型={cfg.DownSlashType} 停顿={cfg.DownSpikeAnticTime:F3}s 冲刺={cfg.DownSpikeTime:F3}s 速度={cfg.DownspikeSpeed:F1} 冲刺={cfg.DownspikeThrusts} 起手竖直速度钳制={hc.DOWNSPIKE_ANTIC_CLAMP_VEL_Y.Start:F1}~{hc.DOWNSPIKE_ANTIC_CLAMP_VEL_Y.End:F1} 判定框={(ds ? ds.name : "null")} {dmin}~{dmax} 目标={(dhm ? dhm.name : "无")}");
            }
            var t = typeof(HeroController);
            foreach (var (label, field, mirror) in new[] { ("前", "normalSlash", false), ("后", "normalSlash", true), ("上", "upSlash", false), ("下", "downSlash", false) })
            {
                var slash = HarmonyLib.AccessTools.Field(t, field).GetValue(hc) as NailSlash;
                bool ok = AutoAttack.SlashArea(hc, slash, mirror, out var min, out var max);
                AutoAttack.FindTarget(hc, slash, mirror, out var hm);
                L($"  {label}：{(slash ? slash.name : "null")} 判定框={(ok ? min + "~" + max : "无")} 目标={(hm ? hm.name + " hp" + hm.hp : "无")}");
            }
        }

        private static GameObject MakeDamager(string name, HeroController hc, bool clashable)
        {
            var go = new GameObject(name);
            go.transform.position = hc.transform.position + new Vector3(1.5f, 0f, 0f);
            var dh = go.AddComponent<DamageHero>();
            dh.damageDealt = 1;
            dh.hazardType = HazardType.ENEMY;
            dh.canClashTink = clashable;
            // 用 AddComponent 生成的组件不一定有序列化出来的事件对象，补上，免得 NailClash 里空引用
            if (dh.ClashEvents == null) dh.ClashEvents = new DamageHero.ClashEventsWrapper();
            dh.ClashEvents.OnClashUp ??= new UnityEvent();
            dh.ClashEvents.OnClashDown ??= new UnityEvent();
            dh.ClashEvents.OnClashLeft ??= new UnityEvent();
            dh.ClashEvents.OnClashRight ??= new UnityEvent();
            dh.OnDamagedHero ??= new UnityEvent();
            return go;
        }

        private static IEnumerator WaitCanTakeDamage(HeroController hc, float timeout)
        {
            float t0 = Time.unscaledTime;
            while (!hc.CanTakeDamage() && Time.unscaledTime - t0 < timeout) yield return null;
        }

        private static string Clip(HeroController hc)
        {
            var ac = hc.GetComponent<HeroAnimationController>();
            var clip = ac != null && ac.animator != null ? ac.animator.CurrentClip : null;
            return clip != null ? clip.name : "null";
        }

        private static IEnumerator Run(float delay)
        {
            if (delay > 0f) { L($"{delay} 秒后开始"); yield return new WaitForSecondsRealtime(delay); }
            var hc = HeroController.instance;
            var gm = GameManager.instance;
            var pd = PlayerData.instance;
            if (hc == null || gm == null || pd == null || !gm.IsGameplayScene()) { L("FAIL 不在游戏场景里"); LogState(); yield break; }

            bool savedEnabled = Settings.Enabled.Value;
            var savedScope = Settings.Scope.Value;
            int pass = 0, total = 0;
            void Check(string what, bool ok, string detail) { total++; if (ok) pass++; L((ok ? "PASS " : "FAIL ") + what + "（" + detail + "）"); }

            GameObject a = null, b = null;
            try { a = MakeDamager("AutoParrySelfTest_Clashable", hc, true); b = MakeDamager("AutoParrySelfTest_NotClashable", hc, false); }
            catch (Exception e) { L("FAIL 生成测试对象出错：" + e); yield break; }

            // 1) 真实路径：调用原版 TakeDamage，经过 Harmony 前置补丁
            Settings.Enabled.Value = true;
            Settings.Scope.Value = Settings.ScopeParryable;
            yield return WaitCanTakeDamage(hc, 10f);
            if (!hc.CanTakeDamage()) { L("FAIL 大黄蜂 10 秒内一直不可受伤，无法测试"); }
            else
            {
                int hp0 = pd.health, c0 = AutoParry.Count;
                string clip0 = Clip(hc);
                Exception err = null;
                L("出招前动画=" + clip0 + "，出手中=" + hc.cState.attacking);
                try { hc.TakeDamage(a, CollisionSide.right, 1, HazardType.ENEMY); } catch (Exception e) { err = e; }
                float inv = hc.parryInvulnTimer;
                bool attacking = hc.cState.attacking;
                yield return null;
                string clip1 = Clip(hc);
                yield return new WaitForSecondsRealtime(0.05f);
                string clip2 = Clip(hc);
                Check("格挡时挥了一针", AutoParry.LastSwung && attacking, $"挥针={AutoParry.LastSwung} 出手中={attacking} 动画 {clip0}→{clip1}→{clip2}");
                Check("TakeDamage 没抛异常", err == null, err?.Message ?? "ok");
                Check("拼刀后进入格挡无敌（parryInvulnTimer>0）", inv > 0f, inv.ToString("F3"));
                Check("计数 +1", AutoParry.Count == c0 + 1, $"{c0}→{AutoParry.Count}");
                yield return new WaitForSecondsRealtime(0.6f);
                Check("可拼刀的攻击不掉血", pd.health == hp0, $"{hp0}→{pd.health}");
            }

            // 2) 只调判断函数，不真的造成伤害
            yield return WaitCanTakeDamage(hc, 5f);
            Check("测试 2~4 前大黄蜂可受伤", hc.CanTakeDamage(), "CanTakeDamage");
            if (hc.CanTakeDamage())
            {
                Check("默认范围下，不可拼刀的攻击不拦", !AutoParry.TryParry(hc, b, 1, HazardType.ENEMY), "TryParry=false");
                Settings.Enabled.Value = false;
                Check("关掉开关后不拦", !AutoParry.TryParry(hc, a, 1, HazardType.ENEMY), "TryParry=false");
                Settings.Enabled.Value = true;
                Check("环境伤害（SPIKES）不拦", !AutoParry.TryParry(hc, a, 1, HazardType.SPIKES), "TryParry=false");
                // 3) AllEnemyAttacks：不可拼刀的也挡（这里会真的播一次拼刀，不掉血）
                Settings.Scope.Value = Settings.ScopeAll;
                Check("AllEnemyAttacks 范围下，不可拼刀的攻击也拦", AutoParry.TryParry(hc, b, 1, HazardType.ENEMY), "TryParry=true");
            }

            Settings.Enabled.Value = savedEnabled;
            Settings.Scope.Value = savedScope;
            yield return new WaitForSecondsRealtime(0.5f);
            if (a) UnityEngine.Object.Destroy(a);
            if (b) UnityEngine.Object.Destroy(b);
            L($"结束：{pass}/{total} 通过");
            LogState();
        }
    }
}
