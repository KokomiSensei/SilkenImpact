using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SilkenImpact {
    class VisibilityController : IVisibilityController {
        static private readonly int enemyLayer = LayerMask.NameToLayer("Enemies");

        private static float maxZ => Configs.Instance.maxZPosition.Value;
        private static float visibleCacheTime => Configs.Instance.visibleCacheSeconds.Value;
        private static float invisibleCacheTime => Configs.Instance.invisibleCacheSeconds.Value;

        private GameObject gameObject;
        private HealthManager hm;
        private Collider2D defaultCollider = null;
        private Renderer renderer = null;
        private Collider2D physicalPusherCollider = null;
        private Collider2D[] extraColliders = Array.Empty<Collider2D>();
        // private DamageHero damageHero = null;

        private bool visibilityCache = false;
        private float timeSinceLastCheck = 0f;
        void tryGetColliders() {
            if (!defaultCollider) {
                defaultCollider = hm.GetComponent<Collider2D>();
            }
            if (!physicalPusherCollider) {
                physicalPusherCollider = hm.GetPhysicalPusher()?.GetComponent<Collider2D>();
            }
        }

        void tryGetRenderer() {
            if (!renderer) {
                renderer = hm.GetComponent<Renderer>();
            }
            if (!renderer) {
                var renderers = hm.GetComponentsInChildren<Renderer>();
                // Pick the one that's enabled
                foreach (var r in renderers) {
                    if (r.enabled) {
                        renderer = r;
                        break;
                    }
                }
            }
        }


        public VisibilityController(HealthManager healthManager) {
            Inspect(healthManager);
        }
        public bool Update(bool forceCheck = false) {
            if (!hm) {
                if (!visibilityCache)
                    return false;
                visibilityCache = false;
                return true;
            }
            if (!forceCheck && timeSinceLastCheck < (visibilityCache ? visibleCacheTime : invisibleCacheTime)) {
                timeSinceLastCheck += Time.deltaTime;
                return false;
            }
            timeSinceLastCheck = 0f;
            tryGetColliders();
            tryGetRenderer();
            bool showHealthBar = mobIsShowing();
            if (showHealthBar == visibilityCache)
                return false;
            visibilityCache = showHealthBar;
            return true;
        }

        public bool IsVisible {
            get {
                return visibilityCache;
            }
            set {
                visibilityCache = value;
                timeSinceLastCheck = 0;
            }
        }

        private bool mobIsShowing() {
            if (!hm.isActiveAndEnabled || hm.isDead)
                return false;

            if (gameObject.layer != enemyLayer)
                return false;

            PluginLogger.LogDetail("[VisibilityController][mobIsShowing] 1. Layer Passed"); // 1600 / 2600
            if (Mathf.Abs(gameObject.transform.position.z) > maxZ)
                return false;


            PluginLogger.LogDetail("[VisibilityController][mobIsShowing] 2. Z Pos Passed"); // 500 / 1600
            if (!HasVisibleCollider())
                return false;



            PluginLogger.LogDetail("[VisibilityController][mobIsShowing] 3. Collider Passed"); // 223 / 500
            if (renderer && (!renderer.enabled || !renderer.isVisible))
                return false;

            PluginLogger.LogDetail("[VisibilityController][mobIsShowing] 4. Renderer Passed"); // 3 / 223

            // Garmond & Zaza (GameObject name: Garmond fighter)
            // NOTICE: Should use DamageHero as a predicate, as DamageHero is disabled when boss is stunned.
            // if (damageHero && !damageHero.isActiveAndEnabled)
            //     return false; 

            return true;
        }

        private bool HasVisibleCollider() {
            if (defaultCollider && defaultCollider.isActiveAndEnabled)
                return true;
            if (physicalPusherCollider && physicalPusherCollider.isActiveAndEnabled)
                return true;
            foreach (var collider in extraColliders) {
                if (collider && collider.isActiveAndEnabled)
                    return true;
            }
            return !defaultCollider && !physicalPusherCollider && extraColliders.Length == 0;
        }

        private static Collider2D[] FindExtraColliders(HealthManager healthManager) {
            return healthManager.gameObject.name switch {
                // Unravelled switches from its root collider to a body collider during these attacks.
                "Conductor Boss" => Array.FindAll(healthManager.GetComponentsInChildren<Collider2D>(true), collider =>
                    collider.name == "Body" &&
                    collider.transform.parent?.name is ("Roar Collider" or "Charge Collider")),
                // Bone Beast switches from its root collider to a child body collider during leap/attack moves.
                "Bone Beast" => Array.FindAll(healthManager.GetComponentsInChildren<Collider2D>(true), collider =>
                    collider.transform.parent == healthManager.transform &&
                    collider.name is ("LeapCollider" or "PolyCollider")),
                _ => Array.Empty<Collider2D>(),
            };
        }

        public void Inspect(HealthManager healthManager) {
            hm = healthManager;
            gameObject = hm.gameObject;
            defaultCollider = hm.GetComponent<Collider2D>();
            renderer = hm.GetComponent<Renderer>();
            physicalPusherCollider = hm.GetPhysicalPusher()?.GetComponent<Collider2D>();
            extraColliders = FindExtraColliders(hm);
        }
    }
}
