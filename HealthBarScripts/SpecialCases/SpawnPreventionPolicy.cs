namespace SilkenImpact
{
    class SpawnPreventionPolicy
    {
        public static float minMobHealth => Configs.Instance.minMobHp.Value;
        public static float INF => Configs.Instance.infHp.Value;
        public static bool ShouldPreventSpawn(HealthManager hm)
        {
            // The invincible partner in the Clover Dancers fight shares its name with a Cogwork Dancer.
            if (hm.name == "Dancer B" && hm.gameObject.scene.name == "Clover_10")
                return true;

            if (hm.hp < minMobHealth)
            {
                if (hm.name == "Driller B") return true;
                return false;
            }
            if (hm.hp >= INF)
            {
                return true;
            }
            return false;
        }
    }

}
