using HarmonyLib;
using UnityEngine;

namespace SilkenImpact.Patch {
    [HarmonyPatch(typeof(RespawnEnemyInScene))]
    public class RespawnEnemyInScenePatch {
        [HarmonyPatch("Respawn")]
        [HarmonyPrefix]
        public static void Respawn_Prefix(RespawnEnemyInScene __instance, ref bool __state) {
            if (__instance == null) {
                __state = false;
                return;
            }
            var hm = __instance.GetComponent<HealthManager>();
            __state = hm != null && !__instance.gameObject.activeInHierarchy && hm.isDead;
        }

        [HarmonyPatch("Respawn")]
        [HarmonyPostfix]
        public static void Respawn_Postfix(RespawnEnemyInScene __instance, bool __state) {
            if (!__state || __instance == null) {
                return;
            }
            var hm = __instance.GetComponent<HealthManager>();
            if (hm == null || hm.isDead || !__instance.gameObject.activeInHierarchy) {
                return;
            }
            if (SpawnPreventionPolicy.ShouldPreventSpawn(hm)) {
                PluginLogger.LogInfo($"[RespawnEnemyInScenePatch][RespawnPostfix] HealthBar spawn prevented by SpawnPreventionPolicy: enemy={hm.gameObject.name} hp={hm.hp}");
                return;
            }
            PluginLogger.LogInfo($"[RespawnEnemyInScenePatch][RespawnPostfix] Respawning HealthBar for enemy={hm.gameObject.name} hp={hm.hp}");
            SpawnManager.instance.SpawnHealthBar(hm);
        }
    }
}
