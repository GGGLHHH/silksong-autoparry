using System;
using System.Collections;
using System.Reflection;
using GlobalEnums;
using HarmonyLib;
using UnityEngine;

namespace SilksongAutoParry.Logic
{
    internal static class AutoParry
    {
        public static int Count;
        public static bool LastSwung;

        // 挥针用到的 HeroController 私有成员
        private static MethodInfo attack;            // Attack(AttackDirection)：原版按攻击键后真正执行挥针的函数
        private static MethodInfo canAttackAction;   // CanAttackAction()：原版「现在能不能出手」的判断（不含攻击冷却）
        private static FieldInfo moveInput;          // move_input：当前左右方向输入，Attack 会按它转身
        private static FieldInfo currentSlashDamager;// 这一针的伤害组件
        private static FieldInfo dhHealthManager;    // DamageHero.healthManager：攻击框所属敌人的血量组件

        // DamageHero 里这两个是私有的：nailClashRoutine 是「正在拼刀」的协程句柄，NailClash 是拼刀成功后的整套表现
        private static FieldInfo nailClashRoutine;
        private static MethodInfo nailClash;

        public static bool Init(out string why)
        {
            nailClashRoutine = AccessTools.Field(typeof(DamageHero), "nailClashRoutine");
            nailClash = AccessTools.Method(typeof(DamageHero), "NailClash", new[] { typeof(float), typeof(string), typeof(Vector3) });
            attack = AccessTools.Method(typeof(HeroController), "Attack", new[] { typeof(AttackDirection) });
            canAttackAction = AccessTools.Method(typeof(HeroController), "CanAttackAction");
            moveInput = AccessTools.Field(typeof(HeroController), "move_input");
            currentSlashDamager = AccessTools.Field(typeof(HeroController), "currentSlashDamager");
            dhHealthManager = AccessTools.Field(typeof(DamageHero), "healthManager");
            why = nailClashRoutine == null ? "找不到 DamageHero.nailClashRoutine"
                : nailClash == null ? "找不到 DamageHero.NailClash(float,string,Vector3)"
                : null;
            if (why == null && (attack == null || canAttackAction == null || moveInput == null || currentSlashDamager == null || dhHealthManager == null))
            {
                // 挥针只是表现，缺了不影响格挡本身
                Entry.Log.LogWarning("找不到挥针用的内部成员，格挡时不会有挥针动作");
                attack = null;
            }
            return why == null;
        }

        /// <summary>
        /// 在大黄蜂受伤的那一刻判断：如果这一击能挡，就改成「刚好用针拼刀成功」，返回 true 表示伤害已被吃掉。
        /// 条件照抄原版 HeroController.TakeDamage 里的前置判断，保证只拦「原本真的会掉血」的那一下。
        /// </summary>
        public static bool TryParry(HeroController hc, GameObject go, int damageAmount, HazardType hazardType)
        {
            if (!Settings.Enabled.Value) return false;
            if (hazardType != HazardType.ENEMY || damageAmount <= 0 || go == null) return false;

            // 敌人攻击判定框上挂的 DamageHero 组件；没有它（老式 FSM 伤害）就没法走拼刀流程，交给原版
            DamageHero dh = go.GetComponent<DamageHero>();
            if (dh == null || !dh.isActiveAndEnabled) return false;
            if (!Settings.ParryAll && !dh.canClashTink) return false;

            var cs = hc.cState;
            // 原版这些情况本来就不掉血（无敌帧、闪避、下劈弹跳等），不用我们插手
            if (!hc.CanTakeDamage() || cs.dead) return false;
            if (hc.damageMode == DamageMode.HAZARD_ONLY || cs.shadowDashing) return false;
            if (cs.evading && go.layer != 11) return false;
            if (cs.whipLashing && go.layer == 11) return false;
            if (cs.downspikeInvulnerabilitySteps > 0 && !dh.noBounceCooldown) return false;
            // 正在用十字绣招架：让原版十字绣自己处理（它有反击）
            if (cs.parrying || cs.parryAttack) return false;
            // 这个攻击框已经在拼刀流程里了，不重复触发
            if (nailClashRoutine.GetValue(dh) != null) return false;

            // 方向：攻击主要从头顶来就向上挥（90°），否则朝敌人那一侧横挥（右 0° / 左 180°）。
            // NailClash 会据此把大黄蜂往反方向弹开
            Vector3 d = go.transform.position - hc.transform.position;
            bool fromAbove = d.y > Mathf.Abs(d.x);
            bool enemyOnRight = d.x > 0f;
            if (enemyOnRight) hc.FaceRight(); else hc.FaceLeft();
            float direction = fromAbove ? 90f : (enemyOnRight ? 0f : 180f);

            // 先真的挥一针（动作、刀光、挥针声都是原版的），再接拼刀。顺序很重要：
            // NailClash 里的 NailParry() 会记下「这是第几刀」，0.1 秒后把这一刀收掉，跟原版拼刀后的硬直一样
            LastSwung = TrySwing(hc, dh, fromAbove);

            // 原版拼刀时的顿帧（TryClashTinkCollider 里同样的条件）
            if (!dh.noClashFreeze && hc.parryInvulnTimer < Mathf.Epsilon)
                GameManager.instance.FreezeMoment(FreezeMomentTypes.NailClashEffect);

            // 直接跑原版的拼刀协程：音效、火花、大黄蜂短暂无敌（NailParry）、后弹、给敌人发 PARRIED 事件
            var routine = (IEnumerator)nailClash.Invoke(dh, new object[] { direction, "Nail Attack", hc.transform.position });
            nailClashRoutine.SetValue(dh, dh.StartCoroutine(routine));

            Count++;
            if (Settings.LogEachParry.Value)
                Entry.Log.LogInfo($"自动格挡 #{Count}：{go.name}（伤害 {damageAmount}，原版可拼刀={dh.canClashTink}，挥针={LastSwung}）");
            return true;
        }

        private static bool TrySwing(HeroController hc, DamageHero dh, bool upward)
        {
            if (!Settings.PlaySwing.Value || attack == null) return false;
            var cs = hc.cState;
            // 已经在挥了：原版拼刀本来就是这种情况，不用再挥
            if (cs.attacking) return false;
            // 贴墙时原版是背对墙挥，方向和我们要的对不上，就不挥
            if (cs.wallSliding || cs.wallScrambling) return false;
            // 原版此刻不允许出手（冲刺中、被控制、受硬直等）：不硬挥，免得打断原版状态
            if (!(bool)canAttackAction.Invoke(hc, null)) return false;

            // Attack() 一开头会按方向键转身，玩家按着反方向时会背对敌人挥。挥的那一下先把方向输入清零，挥完再还原
            object savedInput = moveInput.GetValue(hc);
            moveInput.SetValue(hc, 0f);
            try { attack.Invoke(hc, new object[] { upward ? AttackDirection.upward : AttackDirection.normal }); }
            finally { moveInput.SetValue(hc, savedInput); }

            // 原版拼刀时这一针不会伤到那个敌人（TryClashTinkCollider 里的 PreventDamage），这里照做
            if (currentSlashDamager.GetValue(hc) is DamageEnemies slash && dhHealthManager.GetValue(dh) is HealthManager hm && hm)
                slash.PreventDamage(hm);
            return true;
        }
    }

    [HarmonyPatch(typeof(HeroController), nameof(HeroController.TakeDamage))]
    internal static class TakeDamagePatch
    {
        private static bool errorLogged;

        // 前置补丁：返回 false 表示跳过原版 TakeDamage（这一下不掉血）
        private static bool Prefix(HeroController __instance, GameObject go, int damageAmount, HazardType hazardType)
        {
            try
            {
                return !AutoParry.TryParry(__instance, go, damageAmount, hazardType);
            }
            catch (Exception e)
            {
                if (!errorLogged) { errorLogged = true; Entry.Log.LogError("自动格挡出错，本次按原版受伤处理：" + e); }
                return true;
            }
        }
    }
}
