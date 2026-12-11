using System.Collections.Generic;
using System.Reflection;
using GlobalEnums;
using HarmonyLib;
using UnityEngine;

namespace SilksongAutoParry.Logic
{
    /// <summary>
    /// 自动攻击：每帧看一次「现在挥针能不能砍到敌人」，能就替玩家挥。
    ///
    /// 「砍得到」怎么判断：大黄蜂每个方向的挥针（NailSlash）都挂着一个多边形判定框（PolygonCollider2D），
    /// 平时是关着的，但形状数据一直在。把它按当前位置换算成世界坐标的矩形，查这个矩形里有没有带 HealthManager
    /// （血量组件）、没死、不处于无敌的东西。用的是当前护符真实的刀形，换护符、刀变长变短都自动跟着变，不用手调距离。
    ///
    /// 出手用的是原版的 Attack()，和玩家按攻击键走同一条路，所以攻速、伤害、各护符的特殊效果都和手动一样；
    /// 是否允许出手也用原版的 CanAttack()（含攻击冷却），不会比手按得更快。
    /// </summary>
    internal static class AutoAttack
    {
        public static int Count;

        private static FieldInfo normalSlash, upSlash, downSlash, downSpike;
        private static MethodInfo canDownAttack;
        private static MethodInfo attack;
        private static FieldInfo moveInput;

        private static readonly Collider2D[] hits = new Collider2D[64];
        private static ContactFilter2D filter;

        public static bool Init(out string why)
        {
            normalSlash = AccessTools.Field(typeof(HeroController), "normalSlash");
            upSlash = AccessTools.Field(typeof(HeroController), "upSlash");
            downSlash = AccessTools.Field(typeof(HeroController), "downSlash");
            downSpike = AccessTools.Field(typeof(HeroController), "downSpike");
            canDownAttack = AccessTools.Method(typeof(HeroController), "CanDownAttack");
            attack = AccessTools.Method(typeof(HeroController), "Attack", new[] { typeof(AttackDirection) });
            moveInput = AccessTools.Field(typeof(HeroController), "move_input");
            filter = new ContactFilter2D();
            filter.NoFilter(); // 所有层、包括触发器：敌人的受击框通常是触发器
            why = normalSlash == null || upSlash == null || downSlash == null ? "找不到 HeroController 的挥针字段"
                : attack == null ? "找不到 HeroController.Attack(AttackDirection)"
                : moveInput == null ? "找不到 HeroController.move_input"
                : null;
            return why == null;
        }

        /// <summary>为什么这一帧不出手（null 表示可以出手）。自检命令 scan 也用它。</summary>
        public static string Blocker(HeroController hc)
        {
            var gm = GameManager.instance;
            if (hc == null || gm == null || !gm.IsGameplayScene()) return "不在游戏场景";
            if (gm.GameState != GameState.PLAYING) return "游戏状态 " + gm.GameState;
            if (!hc.acceptingInput || hc.IsPaused() || hc.IsInputBlocked()) return "不接受输入/暂停/菜单";
            var cs = hc.cState;
            // 这些状态下挥针会打断玩家正在做的事：疾跑（会打断疾跑）、贴墙、回血（缚丝）、游泳、过场
            if (cs.isSprinting || cs.isBackSprinting) return "疾跑中";
            if (cs.wallSliding || cs.wallScrambling) return "贴墙";
            if (cs.isBinding) return "回血中";
            if (cs.swimming) return "游泳";
            if (cs.isInCutsceneMovement) return "过场";
            if (!hc.CanAttack()) return "原版不允许出手（冷却/冲刺/硬直）";
            return null;
        }

        public static void Tick()
        {
            SampleDownspikes();
            FlushAudit();
            if (!Settings.AutoAttack.Value) return;
            var hc = HeroController.instance;
            string blocker = Blocker(hc);

            // —— 下劈机会统计：空中、下劈路线上（不管离地高低）有怪，就算一次「机会」，记录这一帧下没下劈、为什么 ——
            bool downGeo = false;
            if (Settings.AutoAttackDown.Value && hc != null && !hc.cState.onGround && blocker != "不在游戏场景" && blocker != "不接受输入/暂停/菜单"
                && !(hc.Config != null && hc.Config.DownSlashType == HeroControllerConfig.DownSlashTypes.Custom))
            {
                downGeo = FindDownTarget(hc, false, true, out _) || (Settings.AutoAttackBehind.Value && FindDownTarget(hc, true, true, out _));
            }

            string fired = null;
            if (blocker == null) fired = TryFire(hc);
            if (downGeo) NoteDownOpportunity(hc, blocker, fired);
            else EndDownEpisodeIfStale();
        }

        /// <summary>按优先级找目标并出手；返回出手方向（没出手返回 null）。</summary>
        private static string TryFire(HeroController hc)
        {
            var normal = normalSlash.GetValue(hc) as NailSlash;
            bool facingRight = hc.cState.facingRight;
            HealthManager t;
            // 优先级：空中先看下劈（能打到就下劈，弹跳续空）> 正前方 > 头顶 > 身后（要转身）
            if (Settings.AutoAttackDown.Value && !hc.cState.onGround && CanDown(hc))
            {
                if (FindDownTarget(hc, mirror: false, out t)) { Fire(hc, AttackDirection.downward, null, t); return "downward"; }
                if (Settings.AutoAttackBehind.Value && FindDownTarget(hc, mirror: true, out t)) { Fire(hc, AttackDirection.downward, !facingRight, t); return "downward"; }
            }
            if (FindTarget(hc, normal, mirror: false, out t)) { Fire(hc, AttackDirection.normal, null, t); return "normal"; }
            if (Settings.AutoAttackUp.Value && FindTarget(hc, upSlash.GetValue(hc) as NailSlash, false, out t)) { Fire(hc, AttackDirection.upward, null, t); return "upward"; }
            if (Settings.AutoAttackBehind.Value && FindTarget(hc, normal, mirror: true, out t)) { Fire(hc, AttackDirection.normal, !facingRight, t); return "normal（转身）"; }
            return null;
        }

        // ---------- 下劈机会统计 ----------
        private static readonly FieldInfo attackCooldownF = AccessTools.Field(typeof(HeroController), "attack_cooldown");
        private static readonly FieldInfo downRecTimerF = AccessTools.Field(typeof(HeroController), "downSpikeRecoveryTimer");
        private static readonly FieldInfo allowCancelF = AccessTools.Field(typeof(HeroController), "allowAttackCancellingDownspikeRecovery");
        private static float epStart = -1f, epLast;
        private static int epId, epDowns;
        private static readonly Dictionary<string, int> epReasons = new Dictionary<string, int>();
        private static readonly Dictionary<string, string> epReasonDetail = new Dictionary<string, string>();

        private static void NoteDownOpportunity(HeroController hc, string blocker, string fired)
        {
            float now = Time.unscaledTime;
            if (epStart < 0f) { epStart = now; epId++; epDowns = 0; epReasons.Clear(); epReasonDetail.Clear(); }
            epLast = now;
            var cs = hc.cState;
            if (fired == "downward") { epDowns++; return; }
            if (cs.downSpikeAntic || cs.downSpiking) return;   // 正在下劈，不算错过

            string reason, detail;
            float cd = attackCooldownF != null ? (float)attackCooldownF.GetValue(hc) : -1f;
            if (fired != null) { reason = "改用了 " + fired; detail = $"恢复中={cs.downSpikeRecovery} 弹跳中={cs.downSpikeBouncing}"; }
            else if (blocker != null)
            {
                reason = blocker.StartsWith("原版不允许出手") ? (cd > 0f ? "攻击冷却中" : (cs.attacking ? "上一刀还没收招" : "原版不允许出手（其他）")) : blocker;
                detail = $"冷却剩 {cd:F3}s 出手中={cs.attacking} 恢复中={cs.downSpikeRecovery} 弹跳中={cs.downSpikeBouncing}";
            }
            else if (!CanDown(hc))
            {
                reason = cs.downSpikeBouncing ? "下劈弹跳中（原版禁止再下劈）" : cs.downSpikeRecovery ? "下劈恢复中（原版禁止再下劈）" : "原版不允许下劈";
                float rt = downRecTimerF != null ? (float)downRecTimerF.GetValue(hc) : -1f;
                detail = $"恢复计时 {rt:F3}/{(hc.Config != null ? hc.Config.DownspikeRecoveryTime : -1f):F3}s 允许取消={(allowCancelF != null && (bool)allowCancelF.GetValue(hc))} 冷却剩 {cd:F3}s";
            }
            else { reason = "离地太近"; detail = $"离地 {GroundGap(hc):F2} 下落速度 {HeroVelocity(hc).y:F1}"; }

            epReasons.TryGetValue(reason, out int n);
            epReasons[reason] = n + 1;
            if (!epReasonDetail.ContainsKey(reason)) epReasonDetail[reason] = detail;
        }

        private static void EndDownEpisodeIfStale()
        {
            if (epStart < 0f || Time.unscaledTime - epLast < 0.3f) return;
            if (epReasons.Count > 0 && Settings.LogAutoAttack.Value)
            {
                var parts = new List<string>();
                foreach (var kv in epReasons) parts.Add($"{kv.Key} {kv.Value} 帧（{epReasonDetail[kv.Key]}）");
                Entry.Log.LogInfo($"下劈机会 #{epId} 持续 {epLast - epStart:F2}s，下劈 {epDowns} 次；没下劈的帧：" + string.Join("；", parts));
            }
            epStart = -1f;
        }

        private static readonly List<Vector2> polyWorld = new List<Vector2>();

        /// <summary>
        /// 把这一刀的判定多边形换算到世界坐标（mirror = 按大黄蜂位置左右翻转，即转身后那一刀），存进 polyWorld，顺便给出外接矩形。
        /// </summary>
        public static bool SlashArea(HeroController hc, Component slash, bool mirror, out Vector2 min, out Vector2 max)
        {
            min = max = Vector2.zero;
            polyWorld.Clear();
            if (slash == null) return false;
            var poly = slash.GetComponent<PolygonCollider2D>();
            if (poly == null || poly.pathCount == 0) return false;
            Transform tf = poly.transform;
            float heroX = hc.transform.position.x;
            // 只取第 0 条路径（挥针的刀形就是一个多边形）
            foreach (Vector2 local in poly.GetPath(0))
            {
                Vector2 w = tf.TransformPoint(local + poly.offset);
                if (mirror) w.x = 2f * heroX - w.x;
                polyWorld.Add(w);
            }
            if (polyWorld.Count == 0) return false;
            min = max = polyWorld[0];
            foreach (var w in polyWorld) { min = Vector2.Min(min, w); max = Vector2.Max(max, w); }
            return true;
        }

        /// <summary>
        /// 先用外接矩形粗查（Physics2D.OverlapArea），再用真正的刀形多边形和敌人受击框的矩形精确比对：
        /// 刀形是弧形，外接矩形的角落其实砍不到，只用矩形会在角落里空挥。
        /// </summary>
        public static bool FindTarget(HeroController hc, Component slash, bool mirror, out HealthManager target)
        {
            target = null;
            if (!SlashArea(hc, slash, mirror, out var min, out var max)) return false;
            return FindInPoly(slash.gameObject.layer, min, max, SlashLead, HeroVelocity(hc), out target);
        }

        // 从调用 Attack() 到刀的判定框真正打开大约要几帧；用来预判敌人那时在哪
        private const float SlashLead = 0.06f;
        // 只算「稳稳够得着」的：把敌人受击框每边缩一点，贴边的不出手
        private const float Margin = 0.15f;

        private static FieldInfo rb2dField = AccessTools.Field(typeof(HeroController), "rb2d");
        private static int terrainMask = -1;

        private static Vector2 HeroVelocity(HeroController hc)
        {
            var rb = rb2dField?.GetValue(hc) as Rigidbody2D;
            return rb != null ? rb.linearVelocity : Vector2.zero;
        }

        /// <summary>大黄蜂脚下离地面还有多高（往下 20 格内没地面就返回 20）。</summary>
        private static float GroundGap(HeroController hc)
        {
            if (terrainMask < 0) terrainMask = LayerMask.GetMask("Terrain");
            var col = hc.GetComponent<BoxCollider2D>();
            Vector2 feet = col != null ? new Vector2(col.bounds.center.x, col.bounds.min.y) : (Vector2)hc.transform.position;
            var hit = Physics2D.Raycast(feet + Vector2.up * 0.05f, Vector2.down, 20f, terrainMask);
            return hit.collider != null ? Mathf.Max(0f, hit.distance - 0.05f) : 20f;
        }

        private static BoxCollider2D heroBox;

        /// <summary>目标在起手期间会不会碰到大黄蜂的受击框（HeroBox）。按双方速度推算起手开始和结束两个时刻，受击框放大 0.3 格。</summary>
        private static bool WillTouchHeroDuringAntic(HeroController hc, Collider2D target, Vector2 heroAnticMove, float anticT)
        {
            if (target == null) return false;
            if (heroBox == null || !heroBox) { var hb = hc.GetComponentInChildren<HeroBox>(true); heroBox = hb ? hb.GetComponent<BoxCollider2D>() : null; }
            if (heroBox == null) return false;
            Bounds h = heroBox.bounds; h.Expand(0.6f);
            Bounds t = target.bounds;
            Vector2 tv = target.attachedRigidbody != null ? target.attachedRigidbody.linearVelocity : Vector2.zero;
            if (h.Intersects(t)) return true;
            h.center += (Vector3)heroAnticMove;
            t.center += (Vector3)(tv * anticT);
            return h.Intersects(t);
        }

        private static bool CanDown(HeroController hc)
        {
            var cs = hc.cState;
            if (cs.downSpikeAntic || cs.downSpiking) return false;
            return canDownAttack == null || (bool)canDownAttack.Invoke(hc, null);
        }

        private static readonly List<Vector2> basePoly = new List<Vector2>();

        /// <summary>
        /// 下劈能不能打到。分护符的两种下劈：
        ///  · Slash 型：原地往下挥一刀，和其他方向一样看刀形；
        ///  · DownSpike 型（例如猎人护符）：先停顿 DownSpikeAnticTime，再以 (±DownspikeSpeed, −DownspikeSpeed) 斜向下冲 DownSpikeTime 秒，
        ///    判定框跟着人走。这里把刀形沿整段冲刺路线平移采样，任何一个位置能碰到敌人就算打得到。
        ///  · Custom 型由护符自己的状态机处理，算不出路线，不自动下劈。
        /// 数值都从当前护符的 HeroControllerConfig 读，换护符自动跟着变。
        /// </summary>
        public static bool FindDownTarget(HeroController hc, bool mirror, out HealthManager target) => FindDownTarget(hc, mirror, false, out target);

        public static bool FindDownTarget(HeroController hc, bool mirror, bool ignoreGap, out HealthManager target)
        {
            target = null;
            var cfg = hc.Config;
            if (cfg == null) return false;
            switch (cfg.DownSlashType)
            {
                case HeroControllerConfig.DownSlashTypes.Slash:
                    return FindTarget(hc, downSlash.GetValue(hc) as NailSlash, mirror, out target);
                case HeroControllerConfig.DownSlashTypes.DownSpike:
                    break;
                default:
                    return false;
            }
            var spike = downSpike.GetValue(hc) as Component;
            if (!SlashArea(hc, spike, mirror, out var min0, out var max0)) return false;
            basePoly.Clear(); basePoly.AddRange(polyWorld);

            // 朝向：localScale.x > 0 表示面朝左，下冲时往左；mirror 表示转身后再下劈
            bool facingRight = hc.cState.facingRight ^ mirror;
            Vector2 sweep = Vector2.zero;
            if (cfg.DownspikeThrusts)
                sweep = new Vector2(facingRight ? 1f : -1f, -1f) * (cfg.DownspikeSpeed * cfg.DownSpikeTime);

            // 起手停顿期间如果就落地了，原版会取消下劈，一刀都不会出。
            // 停顿时按当前下落速度估算会掉多少（往上飞时不算），离地太近就不劈；冲刺路线也只算到落地为止。
            // 起手停顿期间（DownspikeThrusts 时）原版关掉重力，把竖直速度钳在 DOWNSPIKE_ANTIC_CLAMP_VEL_Y 范围内匀速运动。
            // 往上跳时起手，这 0.1 秒里她还会往上飘一点，下劈够得着的深度就少了这么多。
            float gap = GroundGap(hc);
            float vy = HeroVelocity(hc).y;
            float anticVy = cfg.DownspikeThrusts ? Mathf.Clamp(vy, hc.DOWNSPIKE_ANTIC_CLAMP_VEL_Y.Start, hc.DOWNSPIKE_ANTIC_CLAMP_VEL_Y.End) : vy;
            // 实测：起手倒计时按画面帧走，冲刺要等下一次物理更新才开始，实际起手比配置的停顿长约 0.015s；
            // 起手期间水平速度不清零，会继续按原来的速度横移。
            float anticT = cfg.DownSpikeAnticTime + 0.015f;
            float anticDy = anticVy * anticT;          // 正数=往上飘，负数=往下掉
            float anticDx = HeroVelocity(hc).x * anticT;
            float gapAfterAntic = gap + anticDy;
            lastAnticDy = anticDy; lastAnticDx = anticDx; lastSweep = sweep;
            if (ignoreGap) gapAfterAntic = float.MaxValue;
            // 实测：起手结束时离地不到 1 格左右，原版常会判定已落地、直接取消下劈（v0.5.7 测试里一次在 0.7 格时被打断）
            if (gapAfterAntic < 1.0f) return false;

            const int Steps = 6;
            for (int s = 0; s <= Steps; s++)
            {
                if (-sweep.y * (s / (float)Steps) > gapAfterAntic) break;   // 冲到这里之前已经落地
                Vector2 off = new Vector2(anticDx, anticDy) + sweep * (s / (float)Steps);
                polyWorld.Clear();
                foreach (var p in basePoly) polyWorld.Add(p + off);
                // 冲到这个位置的时刻 = 起手停顿 + 冲刺进度；敌人也按它的速度挪到那时的位置
                float lead = anticT + cfg.DownSpikeTime * (s / (float)Steps);
                if (FindInPoly(spike.gameObject.layer, min0 + off, max0 + off, lead, Vector2.zero, DownMargin, out target))
                {
                    // 实测：怪贴在身边时，0.1 秒起手还没做完就被它的身体撞上，受击会打断下劈。这种情况不下劈，留给出刀更快的横砍/上挑。
                    if (!ignoreGap && WillTouchHeroDuringAntic(hc, lastTargetColliderRef, new Vector2(anticDx, anticDy), anticT)) { target = null; return false; }
                    return true;
                }
            }
            return false;
        }

        private static bool FindInPoly(int slashLayer, Vector2 min, Vector2 max, float lead, Vector2 heroVel, out HealthManager target) => FindInPoly(slashLayer, min, max, lead, heroVel, Margin, out target);

        // 下劈预测的不确定性比横砍大（起手 0.1 秒里双方都在动），边缘留得更多
        private const float DownMargin = 0.35f;

        private static bool FindInPoly(int slashLayer, Vector2 min, Vector2 max, float lead, Vector2 heroVel, float margin, out HealthManager target)
        {
            target = null;
            // 粗查范围放大一些，把「现在还没进来、但很快会进来」的敌人也查到
            Vector2 pad = new Vector2(2f, 2f);
            int n = Physics2D.OverlapArea(min - pad, max + pad, filter, hits);
            for (int i = 0; i < n; i++)
            {
                var c = hits[i];
                if (c == null || !c.enabled) continue;
                // 和原版的针用同一套规则筛选碰撞体：
                // 1) 物理层碰撞矩阵里和刀的层不相碰的（警戒范围、探测器之类）根本不会被针碰到；
                // 2) DamageEnemies.OnTriggerEnter2D 明确跳过的几层；
                // 3) 用原版 HitTaker.TryGetHealthManager 从碰撞体往上找受击对象（最多 3 层，遇到刚体就停）。
                int layer = c.gameObject.layer;
                if (Physics2D.GetIgnoreLayerCollision(slashLayer, layer)) continue;
                var pl = (GlobalEnums.PhysLayers)layer;
                if (pl == GlobalEnums.PhysLayers.HERO_BOX || pl == GlobalEnums.PhysLayers.PLAYER || pl == GlobalEnums.PhysLayers.ENEMY_ATTACK
                    || pl == GlobalEnums.PhysLayers.CORPSE || pl == GlobalEnums.PhysLayers.ATTACK_DETECTOR) continue;
                if (!HitTaker.TryGetHealthManager(c.gameObject, out var hm)) continue;
                if (hm.IsPartOfSendToTarget && hm.SendDamageTo) hm = hm.SendDamageTo;
                if (hm == null || !hm.isActiveAndEnabled || hm.isDead || hm.hp <= 0 || hm.IsInvincible) continue;
                // 有的敌人被打一下后会有一小段「闪避」时间，这期间原版 Hit() 直接无视攻击
                if (evasion != null && evasion.GetValue(hm) is float ev && ev > 0f) continue;
                // 预判：敌人刚体的速度 × 出刀所需时间 = 那时受击框的位置；再每边缩 Margin
                Vector2 vel = Vector2.zero;
                var rb = c.attachedRigidbody;
                if (rb != null) vel = rb.linearVelocity;
                // 相对速度：刀跟着大黄蜂走，所以要减去她自己的速度
                Vector2 shift = (vel - heroVel) * lead;
                Vector2 bmin = (Vector2)c.bounds.min + shift + new Vector2(margin, margin);
                Vector2 bmax = (Vector2)c.bounds.max + shift - new Vector2(margin, margin);
                if (bmax.x <= bmin.x || bmax.y <= bmin.y) { bmin = (Vector2)c.bounds.center + shift; bmax = bmin; }
                if (!PolyIntersectsRect(polyWorld, bmin, bmax)) continue;
                target = hm;
                lastTargetBounds = c.bounds;
                lastTargetColliderRef = c;
                lastTargetCollider = $"{c.name}@{(GlobalEnums.PhysLayers)layer}";
                return true;
            }
            return false;
        }

        private static Bounds lastTargetBounds;
        private static Collider2D lastTargetColliderRef;
        private static float lastAnticDy, lastAnticDx;
        private static Vector2 lastSweep;
        private static string lastTargetCollider;
        private static FieldInfo evasion = AccessTools.Field(typeof(HealthManager), "evasionByHitRemaining");

        /// <summary>多边形和矩形是否相交：任一顶点在对方里面，或者有边相交。</summary>
        public static bool PolyIntersectsRect(List<Vector2> poly, Vector2 rmin, Vector2 rmax)
        {
            if (poly.Count < 3) return false;
            foreach (var p in poly)
                if (p.x >= rmin.x && p.x <= rmax.x && p.y >= rmin.y && p.y <= rmax.y) return true;
            var corners = new[] { rmin, new Vector2(rmax.x, rmin.y), rmax, new Vector2(rmin.x, rmax.y) };
            foreach (var c in corners) if (PointInPoly(poly, c)) return true;
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % poly.Count];
                for (int j = 0; j < 4; j++)
                    if (SegmentsIntersect(a, b, corners[j], corners[(j + 1) % 4])) return true;
            }
            return false;
        }

        private static bool PointInPoly(List<Vector2> poly, Vector2 p)
        {
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                if ((poly[i].y > p.y) != (poly[j].y > p.y) &&
                    p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x)
                    inside = !inside;
            }
            return inside;
        }

        private static float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);

        private static bool SegmentsIntersect(Vector2 p1, Vector2 p2, Vector2 q1, Vector2 q2)
        {
            float d1 = Cross(q1, q2, p1), d2 = Cross(q1, q2, p2), d3 = Cross(p1, p2, q1), d4 = Cross(p1, p2, q2);
            return ((d1 > 0) != (d2 > 0)) && ((d3 > 0) != (d4 > 0));
        }

        // ---------- 命中统计：每次自动出手后 0.6 秒内，看有没有敌人真的挨了这一针 ----------
        private class Pending
        {
            public int Id; public float T; public AttackDirection Dir; public bool Turned;
            public HealthManager Target; public string TargetName; public Vector3 HeroPos; public Bounds TargetBounds; public string Collider; public float Gap;
            // 下劈轨迹测量：预测 vs 实际
            public Collider2D TargetCol; public Vector2 PredAnticEnd, PredEnd; public Vector2? AnticEnd; public Vector2 End;
            public float MinDist = float.MaxValue; public Bounds PolyAtMin, TargetAtMin; public bool SawSpike;
            public bool SawAntic; public string AnticExit; public string SpikeInfo; public int ParryCountAtFire;
            public bool Hit; public string HitWhat; public float Window;
        }
        private static readonly List<Pending> pending = new List<Pending>();
        public static int Hits, Misses, HitOther;
        private const float HitWindow = 0.6f;

        /// <summary>HealthManager.Hit 的后置补丁调用：大黄蜂的针打中了某个敌人。</summary>
        public static void OnEnemyHit(HealthManager hm, HitInstance hi, string response)
        {
            if (!hi.IsHeroDamage || hi.AttackType != AttackTypes.Nail) return;
            float now = Time.unscaledTime;
            foreach (var p in pending)
            {
                if (p.Hit || now - p.T > p.Window) continue;
                p.Hit = true;
                p.HitWhat = (hm == p.Target ? "目标 " : "另一只 ") + hm.name + "（" + response + "）";
                if (hm != p.Target) HitOther++;
                break;
            }
        }

        private static readonly FieldInfo currentDownspikeF = AccessTools.Field(typeof(HeroController), "currentDownspike");

        /// <summary>下劈进行中每帧记录：起手结束时的位置、冲刺终点、判定框和目标受击框最近的距离。</summary>
        private static void SampleDownspikes()
        {
            var hc = HeroController.instance;
            if (hc == null) return;
            foreach (var p in pending)
            {
                if (p.Hit || p.Dir != AttackDirection.downward) continue;
                var cs = hc.cState;
                if (cs.downSpikeAntic) { p.SawAntic = true; continue; }
                if (!cs.downSpiking)
                {
                    // 起手结束却没进入冲刺：记下那一刻的状态，看是被什么打断的
                    if (p.SawAntic && !p.SawSpike && p.AnticExit == null)
                        p.AnticExit = $"受击后退={cs.recoiling} 无敌={cs.Invulnerable} 在地上={cs.onGround} 贴墙={cs.touchingWall} 出手中={cs.attacking} 格挡={AutoParry.Count != p.ParryCountAtFire} 受伤硬直={cs.hazardRespawning}";
                    continue;
                }
                if (p.SpikeInfo == null) p.SpikeInfo = $"冲刺开始速度 {V(HeroVelocity(hc))} 贴墙={cs.touchingWall}";
                Vector2 pos = hc.transform.position;
                if (!p.AnticEnd.HasValue) p.AnticEnd = pos;
                p.End = pos;
                p.SawSpike = true;
                var ds = currentDownspikeF?.GetValue(hc) as Component;
                var poly = ds ? ds.GetComponent<PolygonCollider2D>() : null;
                if (poly != null && poly.enabled && p.TargetCol != null && p.TargetCol.enabled)
                {
                    Bounds a = poly.bounds, b = p.TargetCol.bounds;
                    float dx = Mathf.Max(a.min.x - b.max.x, b.min.x - a.max.x);
                    float dy = Mathf.Max(a.min.y - b.max.y, b.min.y - a.max.y);
                    float d = Mathf.Max(dx, dy);   // <0 表示两个矩形重叠
                    if (d < p.MinDist) { p.MinDist = d; p.PolyAtMin = a; p.TargetAtMin = b; }
                }
            }
        }

        private static string V(Vector2 v) => $"({v.x:F2},{v.y:F2})";

        private static void FlushAudit()
        {
            float now = Time.unscaledTime;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var p = pending[i];
                if (!p.Hit && now - p.T <= p.Window) continue;
                pending.RemoveAt(i);
                if (p.Hit) Hits++; else Misses++;
                if (!Settings.LogAutoAttack.Value) continue;
                if (p.Hit)
                    Entry.Log.LogInfo($"自动攻击 #{p.Id} {p.Dir}{(p.Turned ? "（转身）" : "")} 命中 {p.HitWhat}  [累计 命中 {Hits} / 落空 {Misses}]" +
                        (p.Dir == AttackDirection.downward && p.AnticEnd.HasValue ? $"  轨迹：预测起手后 {V(p.PredAnticEnd)} 实际 {V(p.AnticEnd.Value)}" : ""));
                else
                {
                    string now2 = p.Target ? $"现在位置 {p.Target.transform.position}，死亡={p.Target.isDead}" : "已销毁";
                    if (p.Dir == AttackDirection.downward)
                        Entry.Log.LogWarning($"  下劈轨迹 #{p.Id}：出手 {V(p.HeroPos)} 预测起手后 {V(p.PredAnticEnd)} 实际 {(p.AnticEnd.HasValue ? V(p.AnticEnd.Value) : (p.SawAntic ? "起手被打断（" + (p.AnticExit ?? "?") + "）" : "没进入起手"))}；{p.SpikeInfo}；" +
                            $"预测终点 {V(p.PredEnd)} 实际 {(p.SawSpike ? V(p.End) : "—")}；判定框与目标最近距离 {(p.MinDist < float.MaxValue ? p.MinDist.ToString("F2") : "无数据")}" +
                            (p.MinDist < float.MaxValue ? $"（判定框 {V(p.PolyAtMin.min)}~{V(p.PolyAtMin.max)} 目标 {V(p.TargetAtMin.min)}~{V(p.TargetAtMin.max)}）" : ""));
                    Entry.Log.LogWarning($"自动攻击 #{p.Id} {p.Dir}{(p.Turned ? "（转身）" : "")} 落空：目标 {p.TargetName}（碰撞体 {p.Collider}）出手时受击框 {p.TargetBounds.min}~{p.TargetBounds.max}，大黄蜂 {p.HeroPos}{(p.Gap >= 0 ? $"（离地 {p.Gap:F2}）" : "")}；{now2}  [累计 命中 {Hits} / 落空 {Misses}]");
                }
            }
        }

        private static void Fire(HeroController hc, AttackDirection dir, bool? faceRight, HealthManager target)
        {
            if (faceRight.HasValue) { if (faceRight.Value) hc.FaceRight(); else hc.FaceLeft(); }
            // Attack() 开头会按左右方向键转身；玩家正往反方向跑时会背对敌人挥。挥的那一下把方向输入清零，挥完还原
            object saved = moveInput.GetValue(hc);
            moveInput.SetValue(hc, 0f);
            try { attack.Invoke(hc, new object[] { dir }); }
            finally { moveInput.SetValue(hc, saved); }
            Count++;
            pending.Add(new Pending
            {
                Id = Count, T = Time.unscaledTime, Dir = dir, Turned = faceRight.HasValue,
                Target = target, TargetName = target.name, HeroPos = hc.transform.position, TargetBounds = lastTargetBounds, Collider = lastTargetCollider, Gap = dir == AttackDirection.downward ? GroundGap(hc) : -1f,
                TargetCol = lastTargetColliderRef, ParryCountAtFire = AutoParry.Count,
                PredAnticEnd = (Vector2)hc.transform.position + new Vector2(lastAnticDx, lastAnticDy),
                PredEnd = (Vector2)hc.transform.position + new Vector2(lastAnticDx, lastAnticDy) + lastSweep,   // lastSweep 已按转身后的朝向算好
                Window = dir == AttackDirection.downward && hc.Config != null ? hc.Config.DownSpikeAnticTime + hc.Config.DownSpikeTime + 0.3f : HitWindow,
            });
        }
    }

    [HarmonyPatch(typeof(HealthManager), nameof(HealthManager.Hit))]
    internal static class EnemyHitPatch
    {
        private static void Postfix(HealthManager __instance, HitInstance hitInstance, IHitResponder.HitResponse __result)
        {
            try { AutoAttack.OnEnemyHit(__instance, hitInstance, __result.ToString()); } catch { }
        }
    }
}
