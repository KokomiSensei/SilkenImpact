using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SilkenImpact {
    class VisibilityController : IVisibilityController {
        static private readonly int enemyLayer = LayerMask.NameToLayer("Enemies");

        static private readonly float maxZ = Configs.Instance.maxZPosition.Value;
        static private readonly float visibleCacheTime = Configs.Instance.visibleCacheSeconds.Value;
        static private readonly float invisibleCacheTime = Configs.Instance.invisibleCacheSeconds.Value;

        private GameObject gameObject;
        private HealthManager hm;
        private Collider2D defaultCollider = null;
        private Renderer renderer = null;
        private Collider2D physicalPusherCollider = null;
        private Collider2D[] conductorBodyColliders = Array.Empty<Collider2D>();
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
            foreach (var body in conductorBodyColliders) {
                if (body && body.isActiveAndEnabled)
                    return true;
            }
            return !defaultCollider && !physicalPusherCollider && conductorBodyColliders.Length == 0;
        }

        public void Inspect(HealthManager healthManager) {
            hm = healthManager;
            gameObject = hm.gameObject;
            defaultCollider = hm.GetComponent<Collider2D>();
            renderer = hm.GetComponent<Renderer>();
            physicalPusherCollider = hm.GetPhysicalPusher()?.GetComponent<Collider2D>();
            // Unravelled switches from its root collider to a body collider during these attacks.
            conductorBodyColliders = gameObject.name == "Conductor Boss"
                ? Array.FindAll(hm.GetComponentsInChildren<Collider2D>(true), collider =>
                    collider.name == "Body" && collider.transform.parent &&
                    (collider.transform.parent.name == "Roar Collider" || collider.transform.parent.name == "Charge Collider"))
                : Array.Empty<Collider2D>();
        }
    }
}
