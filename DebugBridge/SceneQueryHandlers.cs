#if DEBUG
using HutongGames.PlayMaker;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SilkenImpact.DebugBridge {
    internal static class SceneQueryHandlers {
        public static HttpResult HandleStatus(bool stepPending) {
            Scene activeScene = SceneManager.GetActiveScene();
            int sceneCount = SceneManager.sceneCount;
            var loadedScenes = new List<object>(sceneCount);
            for (int i = 0; i < sceneCount; i++) {
                Scene s = SceneManager.GetSceneAt(i);
                loadedScenes.Add(new { s.name, s.path, s.buildIndex, s.isLoaded, rootCount = s.isLoaded ? s.rootCount : 0 });
            }

            Dictionary<GameObject, HealthBar> bossMap = SilkenImpactDiagnostics.GetHealthBarMap(SilkenImpactDiagnostics.GetBossController());
            Dictionary<GameObject, HealthBar> mobMap = SilkenImpactDiagnostics.GetHealthBarMap(SilkenImpactDiagnostics.GetMobController());

            return new HttpResult(200, new {
                activeScene = activeScene.name,
                loadedSceneCount = sceneCount,
                loadedScenes,
                timeScale = Time.timeScale,
                frameCount = Time.frameCount,
                stepPending,
                pluginVersion = MyPluginInfo.PLUGIN_VERSION,
                trackedCounts = new { boss = bossMap?.Count, mob = mobMap?.Count },
                player = BuildPlayerInfo()
            });
        }

        private static object BuildPlayerInfo() {
            try {
                HeroController hero = HeroController.instance;
                if (hero == null || hero.gameObject == null) {
                    return new { available = false };
                }
                return new {
                    available = true,
                    name = hero.gameObject.name,
                    instanceId = hero.gameObject.GetInstanceID(),
                    activeSelf = hero.gameObject.activeSelf,
                    activeInHierarchy = hero.gameObject.activeInHierarchy,
                    position = DebugHttpIO.ToVec3Dto(hero.transform.position)
                };
            } catch (Exception ex) {
                return new { available = false, error = ex.Message };
            }
        }

        public static HttpResult HandleEnemies(string filter, bool includeInactive) {
            Dictionary<GameObject, HealthBar> bossMap = SilkenImpactDiagnostics.GetHealthBarMap(SilkenImpactDiagnostics.GetBossController());
            Dictionary<GameObject, HealthBar> mobMap = SilkenImpactDiagnostics.GetHealthBarMap(SilkenImpactDiagnostics.GetMobController());
            var enemies = new List<object>();

            foreach (HealthManager hm in Resources.FindObjectsOfTypeAll<HealthManager>()) {
                if (hm == null || hm.gameObject == null) continue;
                Scene scene = hm.gameObject.scene;
                if (!scene.IsValid() || !scene.isLoaded) continue;
                if (!includeInactive && !hm.gameObject.activeInHierarchy) continue;

                string path = DebugHttpIO.GetHierarchyPath(hm.transform);
                if (!string.IsNullOrEmpty(filter)
                    && hm.gameObject.name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0
                    && path.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) {
                    continue;
                }

                enemies.Add(BuildEnemyDto(hm, path, scene, bossMap, mobMap));
            }

            return new HttpResult(200, new { count = enemies.Count, filter, includeInactive, enemies });
        }

        private static object BuildEnemyDto(
            HealthManager hm,
            string hierarchyPath,
            Scene scene,
            Dictionary<GameObject, HealthBar> bossMap,
            Dictionary<GameObject, HealthBar> mobMap
        ) {
            GameObject go = hm.gameObject;
            HealthManager relay = hm.SendDamageTo;
            Collider2D defaultCol = hm.GetComponent<Collider2D>();
            Collider2D pusherCol = hm.GetPhysicalPusher()?.GetComponent<Collider2D>();

            var childColliders = new List<object>();
            foreach (Collider2D col in hm.GetComponentsInChildren<Collider2D>(includeInactive: true)) {
                if (col == null) continue;
                childColliders.Add(new {
                    name = col.gameObject.name,
                    parent = col.transform.parent != null ? col.transform.parent.name : null,
                    isRoot = col.gameObject == go,
                    layer = LayerMask.LayerToName(col.gameObject.layer),
                    type = col.GetType().Name,
                    col.enabled,
                    col.isActiveAndEnabled,
                    col.isTrigger,
                    hasDamageHero = col.GetComponent<DamageHero>() != null
                });
            }

            var renderers = new List<object>();
            foreach (Renderer r in hm.GetComponentsInChildren<Renderer>(includeInactive: true)) {
                if (r == null) continue;
                renderers.Add(new { name = r.gameObject.name, type = r.GetType().Name, isRoot = r.gameObject == go, r.enabled, r.isVisible });
            }

            return new {
                instanceId = go.GetInstanceID(),
                go.name,
                path = hierarchyPath,
                scene = scene.name,
                go.activeSelf,
                go.activeInHierarchy,
                layer = LayerMask.LayerToName(go.layer),
                layerIndex = go.layer,
                position = DebugHttpIO.ToVec3Dto(go.transform.position),
                hm.hp,
                initHp = SilkenImpactDiagnostics.ReadInitHp(hm),
                hm.isDead,
                sendDamageTo = relay != null ? new {
                    name = relay.gameObject != null ? relay.gameObject.name : relay.name,
                    instanceId = relay.gameObject != null ? (int?)relay.gameObject.GetInstanceID() : null,
                    relay.hp,
                    relay.isDead
                } : null,
                colliders = new {
                    defaultCollider = defaultCol != null ? new { type = defaultCol.GetType().Name, defaultCol.enabled, defaultCol.isActiveAndEnabled, defaultCol.isTrigger } : null,
                    physicalPusherCollider = pusherCol != null ? new { name = pusherCol.gameObject.name, type = pusherCol.GetType().Name, pusherCol.enabled, pusherCol.isActiveAndEnabled, pusherCol.isTrigger } : null,
                    childColliders
                },
                renderers,
                silkenImpact = SilkenImpactDiagnostics.BuildEnemySilkenImpactDto(go, bossMap, mobMap)
            };
        }

        public static HttpResult HandleObject(int? targetInstanceId, string pathQuery) {
            GameObject target = FindSceneGameObject(targetInstanceId, pathQuery, out int matchCount);
            if (target == null) {
                return new HttpResult(404, new { error = "GameObject not found in loaded scenes", id = targetInstanceId, path = pathQuery });
            }

            var components = new List<string>();
            foreach (Component c in target.GetComponents<Component>()) {
                components.Add(c != null ? c.GetType().FullName : "<missing>");
            }

            Transform tf = target.transform;
            var children = new List<object>(tf.childCount);
            for (int i = 0; i < tf.childCount; i++) {
                GameObject cgo = tf.GetChild(i).gameObject;
                children.Add(new { instanceId = cgo.GetInstanceID(), cgo.name, cgo.activeSelf, cgo.activeInHierarchy });
            }

            var fsms = new List<object>();
            foreach (PlayMakerFSM fsm in target.GetComponents<PlayMakerFSM>()) {
                if (fsm != null) fsms.Add(BuildFsmDto(fsm));
            }

            return new HttpResult(200, new {
                instanceId = target.GetInstanceID(),
                target.name,
                path = DebugHttpIO.GetHierarchyPath(tf),
                scene = target.scene.name,
                target.tag,
                layer = LayerMask.LayerToName(target.layer),
                layerIndex = target.layer,
                target.activeSelf,
                target.activeInHierarchy,
                position = DebugHttpIO.ToVec3Dto(tf.position),
                localPosition = DebugHttpIO.ToVec3Dto(tf.localPosition),
                localScale = DebugHttpIO.ToVec3Dto(tf.localScale),
                matchCount,
                components,
                children,
                fsms
            });
        }

        private static object BuildFsmDto(PlayMakerFSM fsm) {
            FsmVariables vars = fsm.FsmVariables;
            return new {
                fsmName = fsm.FsmName,
                fsm.enabled,
                fsm.isActiveAndEnabled,
                activeStateName = fsm.ActiveStateName,
                variables = new {
                    bools = ToVarDict(vars?.BoolVariables, v => v.Value),
                    ints = ToVarDict(vars?.IntVariables, v => v.Value),
                    floats = ToVarDict(vars?.FloatVariables, v => v.Value),
                    strings = ToVarDict(vars?.StringVariables, v => v.Value),
                    gameObjects = ToVarDict(vars?.GameObjectVariables, v => v.Value != null ? (object)new {
                        v.Value.name,
                        instanceId = v.Value.GetInstanceID(),
                        path = DebugHttpIO.GetHierarchyPath(v.Value.transform),
                        v.Value.activeInHierarchy
                    } : null)
                }
            };
        }

        private static Dictionary<string, TOut> ToVarDict<TVar, TOut>(TVar[] items, Func<TVar, TOut> selector) where TVar : NamedVariable {
            var dict = new Dictionary<string, TOut>();
            if (items == null) return dict;
            foreach (TVar item in items) {
                if (item != null && !string.IsNullOrEmpty(item.Name)) {
                    dict[item.Name] = selector(item);
                }
            }
            return dict;
        }

        private static GameObject FindSceneGameObject(int? targetInstanceId, string pathQuery, out int matchCount) {
            matchCount = 0;
            string trimmedQuery = pathQuery?.Trim().TrimStart('/');
            GameObject exactPath = null, exactName = null, bestSub = null;
            int bestSubLen = int.MaxValue;

            foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>()) {
                if (go == null || !go.scene.IsValid() || !go.scene.isLoaded) continue;
                if (targetInstanceId.HasValue) {
                    if (go.GetInstanceID() == targetInstanceId.Value) {
                        matchCount = 1;
                        return go;
                    }
                    continue;
                }

                string fullPath = DebugHttpIO.GetHierarchyPath(go.transform);
                if (string.Equals(fullPath, trimmedQuery, StringComparison.OrdinalIgnoreCase)) {
                    exactPath = go;
                    matchCount++;
                } else if (string.Equals(go.name, trimmedQuery, StringComparison.OrdinalIgnoreCase)) {
                    exactName ??= go;
                    matchCount++;
                } else if (fullPath.IndexOf(trimmedQuery, StringComparison.OrdinalIgnoreCase) >= 0) {
                    matchCount++;
                    if (fullPath.Length < bestSubLen) {
                        bestSub = go;
                        bestSubLen = fullPath.Length;
                    }
                }
            }

            return exactPath ?? exactName ?? bestSub;
        }
    }
}
#endif
