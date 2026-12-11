namespace SilksongAutoParry.Logic
{
    /// <summary>
    /// 测试用的两个开关，直接用游戏自带、发售版没开放的开发者作弊开关 CheatManager：
    ///   HeroNoHealthLoss  → Invincibility = TestInvincible：照样会被打中（有受击硬直、击退、受伤特效），只是不扣血。
    ///                         原版 TakeDamage 里只有 Off / PreventDeath 两档才会扣血；而 TestInvincible 不影响 CanTakeDamage，
    ///                         所以「这一下有没有被格挡掉」照样看得出来，自动格挡也照常触发。
    ///   EnemyNoHealthLoss → NailDamage = NoDamage：HealthManager.TakeDamage 里把伤害算成 0。敌人照样有受击反馈和硬直，
    ///                         就是不掉血、不会死。对针、工具、技能都有效（毒、雷这类持续伤害走另一条路，可能仍会扣血）。
    /// 每帧同步一次，关掉开关时只还原我们自己设过的值。
    /// </summary>
    internal static class Cheats
    {
        private static bool heroSet, enemySet;

        public static void Tick()
        {
            if (Settings.HeroNoHealthLoss.Value)
            {
                if (CheatManager.Invincibility != CheatManager.InvincibilityStates.TestInvincible)
                    CheatManager.Invincibility = CheatManager.InvincibilityStates.TestInvincible;
                heroSet = true;
            }
            else if (heroSet)
            {
                if (CheatManager.Invincibility == CheatManager.InvincibilityStates.TestInvincible)
                    CheatManager.Invincibility = CheatManager.InvincibilityStates.Off;
                heroSet = false;
            }

            if (Settings.EnemyNoHealthLoss.Value)
            {
                if (CheatManager.NailDamage != CheatManager.NailDamageStates.NoDamage)
                    CheatManager.NailDamage = CheatManager.NailDamageStates.NoDamage;
                enemySet = true;
            }
            else if (enemySet)
            {
                if (CheatManager.NailDamage == CheatManager.NailDamageStates.NoDamage)
                    CheatManager.NailDamage = CheatManager.NailDamageStates.Normal;
                enemySet = false;
            }
        }

        /// <summary>热更新卸载旧版本时把作弊状态还原，新版本会按设置重新打开。</summary>
        public static void Reset()
        {
            if (heroSet && CheatManager.Invincibility == CheatManager.InvincibilityStates.TestInvincible)
                CheatManager.Invincibility = CheatManager.InvincibilityStates.Off;
            if (enemySet && CheatManager.NailDamage == CheatManager.NailDamageStates.NoDamage)
                CheatManager.NailDamage = CheatManager.NailDamageStates.Normal;
            heroSet = enemySet = false;
        }
    }
}
