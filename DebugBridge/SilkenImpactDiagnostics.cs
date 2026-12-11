#if DEBUG
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace SilkenImpact.DebugBridge {
    internal static class SilkenImpactDiagnostics {
        private static readonly FieldInfo InitHpField = AccessTools.Field(typeof(HealthManager), "initHp");

        public static BossHealthBarController GetBossController() {
            return UnityEngine.Object.FindFirstObjectByType<BossHealthBarController>(FindObjectsInactive.Include);
        }

        public static MobHealthBarController GetMobController() {
            return UnityEngine.Object.FindFirstObjectByType<MobHealthBarController>(FindObjectsInactive.Include);
        }

        public static Dictionary<GameObject, HealthBar> GetHealthBarMap(object controller) {
            return controller == null
                ? null
                : Traverse.Create(controller).Field<Dictionary<GameObject, HealthBar>>("healthBarOf").Value;
        }

        public static int? ReadInitHp(HealthManager hm) {
            if (InitHpField == null || hm == null) {
                return null;
            }
            try {
                return InitHpField.GetValue(hm) is int val ? val : (int?)null;
            } catch {
                return null;
            }
        }

        public static IVisibilityController GetVisibilityController(IHealthBarOwner owner) {
            return owner == null
                ? null
                : Traverse.Create(owner).Field<IVisibilityController>("visibilityController").Value;
        }

        public static object BuildEnemySilkenImpactDto(
            GameObject go,
            Dictionary<GameObject, HealthBar> bossMap,
            Dictionary<GameObject, HealthBar> mobMap
        ) {
            IHealthBarOwner owner = go.GetComponent<IHealthBarOwner>();
            IVisibilityController visController = GetVisibilityController(owner);

            string trackedInController = null;
            HealthBar bar = null;
            if (bossMap != null && bossMap.TryGetValue(go, out HealthBar bossBar)) {
                trackedInController = nameof(BossHealthBarController);
                bar = bossBar;
            } else if (mobMap != null && mobMap.TryGetValue(go, out HealthBar mobBar)) {
                trackedInController = nameof(MobHealthBarController);
                bar = mobBar;
            }

            return new {
                ownerType = owner?.GetType().Name,
                hasVisibilityController = visController != null,
                isVisible = visController != null ? (bool?)visController.IsVisible : null,
                visibilityDetails = BuildVisibilityDiagnostics(visController),
                trackedInController,
                barName = bar != null ? bar.gameObject.name : null,
                barActive = bar != null ? (bool?)bar.gameObject.activeInHierarchy : null,
                barVisible = bar != null ? ReadHealthBarVisibility(bar) : null,
                barCurrentHp = bar != null ? (float?)bar.CurrentHealth : null,
                barMaxHp = bar != null ? (float?)bar.MaxHealth : null
            };
        }

        public static object BuildVisibilityDiagnostics(IVisibilityController controller) {
            if (controller == null) {
                return null;
            }
            if (controller is VisibilityController) {
                return BuildSingleVisibilityDiagnostics(controller);
            }
            if (controller is LinkedVisibilityController) {
                Traverse t = Traverse.Create(controller);
                List<IVisibilityController> children = t.Field<List<IVisibilityController>>("controllers").Value;
                bool cachedIsVisible = t.Field<bool>("visibilityCache").Value;

                var details = new List<object>(children?.Count ?? 0);
                bool anyVisible = false;
                if (children != null) {
                    foreach (IVisibilityController child in children) {
                        if (child != null && child.IsVisible) {
                            anyVisible = true;
                        }
                        details.Add(BuildVisibilityDiagnostics(child));
                    }
                }

                return new {
                    controllerType = nameof(LinkedVisibilityController),
                    cachedIsVisible,
                    isVisible = anyVisible,
                    failingStep = anyVisible ? null : "all_linked_hidden",
                    linkedCount = details.Count,
                    linkedControllers = details
                };
            }

            return new { controllerType = controller.GetType().Name, isVisible = controller.IsVisible };
        }

        private static object BuildSingleVisibilityDiagnostics(IVisibilityController controller) {
            Traverse t = Traverse.Create(controller);
            HealthManager hm = t.Field<HealthManager>("hm").Value;
            GameObject go = t.Field<GameObject>("gameObject").Value;
            Collider2D defaultCol = t.Field<Collider2D>("defaultCollider").Value;
            Collider2D pusherCol = t.Field<Collider2D>("physicalPusherCollider").Value;
            Collider2D[] extraCols = t.Field<Collider2D[]>("extraColliders").Value ?? Array.Empty<Collider2D>();
            Renderer rend = t.Field<Renderer>("renderer").Value;
            bool visibilityCache = t.Field<bool>("visibilityCache").Value;
            float timeSinceLastCheck = t.Field<float>("timeSinceLastCheck").Value;

            if (!hm) {
                return new {
                    controllerType = nameof(VisibilityController),
                    targetName = go ? go.name : null,
                    cachedIsVisible = visibilityCache,
                    liveWouldBeVisible = false,
                    failingStep = "hm_null",
                    timeSinceLastCheck
                };
            }

            int enemyLayer = LayerMask.NameToLayer("Enemies");
            bool activeAndEnabled = hm.isActiveAndEnabled;
            bool isDead = hm.isDead;
            int currentLayer = go.layer;
            bool layerPassed = currentLayer == enemyLayer;
            float z = go.transform.position.z;
            float absZ = Mathf.Abs(z);
            float maxZ = Configs.Instance.maxZPosition.Value;
            bool zPassed = absZ <= maxZ;
            bool colliderPassed = t.Method("HasVisibleCollider").GetValue<bool>();
            bool rendererPassed = !(rend && (!rend.enabled || !rend.isVisible));

            string failingStep = !activeAndEnabled ? "inactive_or_disabled"
                : isDead ? "is_dead"
                : !layerPassed ? "layer"
                : !zPassed ? "z"
                : !colliderPassed ? "collider"
                : !rendererPassed ? "renderer"
                : null;

            int enabledExtraCols = 0;
            for (int i = 0; i < extraCols.Length; i++) {
                if (extraCols[i] && extraCols[i].isActiveAndEnabled) {
                    enabledExtraCols++;
                }
            }

            return new {
                controllerType = nameof(VisibilityController),
                targetName = go ? go.name : null,
                cachedIsVisible = visibilityCache,
                liveWouldBeVisible = failingStep == null,
                failingStep,
                timeSinceLastCheck,
                checks = new {
                    activeAndAlive = new { passed = activeAndEnabled && !isDead, isActiveAndEnabled = activeAndEnabled, isDead },
                    layer = new { passed = layerPassed, current = currentLayer, currentName = LayerMask.LayerToName(currentLayer), expected = enemyLayer, expectedName = LayerMask.LayerToName(enemyLayer) },
                    z = new { passed = zPassed, value = z, absValue = absZ, maxZ },
                    collider = new {
                        passed = colliderPassed,
                        hasDefaultCollider = (bool)defaultCol,
                        defaultColliderActiveAndEnabled = defaultCol ? (bool?)defaultCol.isActiveAndEnabled : null,
                        hasPhysicalPusherCollider = (bool)pusherCol,
                        physicalPusherColliderActiveAndEnabled = pusherCol ? (bool?)pusherCol.isActiveAndEnabled : null,
                        extraCollidersCount = extraCols.Length,
                        extraCollidersActiveAndEnabled = enabledExtraCols
                    },
                    renderer = new {
                        passed = rendererPassed,
                        hasRenderer = (bool)rend,
                        rendererName = rend ? rend.gameObject.name : null,
                        enabled = rend ? (bool?)rend.enabled : null,
                        isVisible = rend ? (bool?)rend.isVisible : null
                    }
                }
            };
        }

        public static bool? ReadHealthBarVisibility(HealthBar bar) {
            if (bar == null) {
                return null;
            }
            if (bar is UIHealthBar) {
                CanvasGroup cg = Traverse.Create(bar).Field<CanvasGroup>("canvasGroup").Value;
                if (cg != null) {
                    return cg.alpha > 0f;
                }
            }
            Bar hpBar = Traverse.Create(bar).Field<Bar>("hp").Value;
            if (hpBar is SpriteBar) {
                SpriteRenderer sr = Traverse.Create(hpBar).Field<SpriteRenderer>("spriteRenderer").Value
                    ?? hpBar.GetComponent<SpriteRenderer>();
                return sr != null ? (bool?)sr.enabled : null;
            }
            if (hpBar is UIBar) {
                CanvasGroup cg = Traverse.Create(hpBar).Field<CanvasGroup>("canvasGroup").Value
                    ?? hpBar.GetComponent<CanvasGroup>();
                return cg != null ? (bool?)(cg.alpha > 0f) : null;
            }
            return null;
        }

        public static void ForceVisibilityOnOwners<TOwner>(
            TOwner[] owners,
            ref int totalActiveOwners,
            ref int checkedCount,
            ref int changedCount
        ) where TOwner : MonoBehaviour, IHealthBarOwner {
            for (int i = 0; i < owners.Length; i++) {
                TOwner owner = owners[i];
                if (owner == null) {
                    continue;
                }
                totalActiveOwners++;
                IVisibilityController vc = GetVisibilityController(owner);
                if (vc == null) {
                    continue;
                }
                bool before = vc.IsVisible;
                checkedCount++;
                Traverse.Create(owner).Method("updateVisibilityImmediate").GetValue();
                if (vc.IsVisible != before) {
                    changedCount++;
                }
            }
        }
    }
}
#endif
