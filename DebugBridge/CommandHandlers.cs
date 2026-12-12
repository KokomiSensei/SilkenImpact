#if DEBUG
using Newtonsoft.Json.Linq;
using System;
using UnityEngine;

namespace SilkenImpact.DebugBridge {
    internal static class CommandHandlers {
        public static HttpResult HandleTime(JObject body, Action cancelStep, Func<float, int> scheduleStep) {
            string action = body.Value<string>("action")?.Trim();
            if (string.IsNullOrEmpty(action)) {
                return new HttpResult(400, new { error = "Missing required field 'action'. Expected: pause | resume | setScale | step" });
            }

            float previousTimeScale = Time.timeScale;
            switch (action.ToLowerInvariant()) {
                case "pause":
                    cancelStep();
                    Time.timeScale = 0f;
                    return new HttpResult(200, new { ok = true, action = "pause", previousTimeScale, timeScale = Time.timeScale, frameCount = Time.frameCount });

                case "resume":
                    cancelStep();
                    Time.timeScale = 1f;
                    return new HttpResult(200, new { ok = true, action = "resume", previousTimeScale, timeScale = Time.timeScale, frameCount = Time.frameCount });

                case "setscale": {
                        if (!TryParseScale(body["scale"], out float scale, out string err) || scale < 0f) {
                            return new HttpResult(400, new { error = err ?? "Field 'scale' must be a finite non-negative number." });
                        }
                        cancelStep();
                        Time.timeScale = scale;
                        return new HttpResult(200, new { ok = true, action = "setScale", previousTimeScale, timeScale = Time.timeScale, frameCount = Time.frameCount });
                    }

                case "step": {
                        float stepScale = 1f;
                        JToken scaleToken = body["scale"];
                        if (scaleToken != null && scaleToken.Type != JTokenType.Null) {
                            if (!TryParseScale(scaleToken, out float parsed, out string err) || parsed <= 0f) {
                                return new HttpResult(400, new { error = err ?? "Optional field 'scale' must be a finite positive number." });
                            }
                            stepScale = parsed;
                        }
                        int pauseRestoreAtFrame = scheduleStep(stepScale);
                        return new HttpResult(200, new { ok = true, action = "step", wasPaused = previousTimeScale == 0f, previousTimeScale, stepScale, frameCount = Time.frameCount, pauseRestoreAtFrame });
                    }

                default:
                    return new HttpResult(400, new { error = $"Unknown action '{action}'. Expected: pause | resume | setScale | step" });
            }
        }

        public static HttpResult HandleCommand(JObject body) {
            string action = body.Value<string>("action")?.Trim();
            if (string.IsNullOrEmpty(action)) {
                return new HttpResult(400, new { error = "Missing required field 'action'. Expected: forceVisibilityCheck | reloadBundle" });
            }

            switch (action.ToLowerInvariant()) {
                case "forcevisibilitycheck": {
                        int totalActiveOwners = 0, checkedCount = 0, changedCount = 0;
                        SilkenImpactDiagnostics.ForceVisibilityOnOwners(
                            UnityEngine.Object.FindObjectsByType<BossHealthBarOwner>(FindObjectsInactive.Exclude, FindObjectsSortMode.None),
                            ref totalActiveOwners, ref checkedCount, ref changedCount);
                        SilkenImpactDiagnostics.ForceVisibilityOnOwners(
                            UnityEngine.Object.FindObjectsByType<MobHealthBarOwner>(FindObjectsInactive.Exclude, FindObjectsSortMode.None),
                            ref totalActiveOwners, ref checkedCount, ref changedCount);
                        return new HttpResult(200, new { ok = true, action = "forceVisibilityCheck", totalActiveOwners, checkedCount, changedCount });
                    }

                case "reloadbundle": {
                        if (Plugin.Instance == null) {
                            return new HttpResult(500, new { error = "Plugin.Instance is null" });
                        }
                        PluginLogger.LogDebug("[DebugHttpBridge] Reloading AssetBundle...");
                        PooledObjectService.Instance.ClearAll();
                        Plugin.Instance.LoadAssetBundle();
                        PooledObjectService.Instance.InitializeAndPrewarm();
                        return new HttpResult(200, new { ok = true, action = "reloadBundle", bundleLoaded = Plugin.bundle != null, bundleName = Plugin.bundle != null ? Plugin.bundle.name : null });
                    }

                default:
                    return new HttpResult(400, new { error = $"Unknown command action '{action}'. Expected: forceVisibilityCheck | reloadBundle" });
            }
        }

        private static bool TryParseScale(JToken token, out float value, out string error) {
            value = 0f;
            error = null;
            if (token == null || token.Type == JTokenType.Null) {
                error = "Missing required numeric field 'scale'.";
                return false;
            }
            try {
                value = token.Value<float>();
            } catch {
                error = "Field 'scale' must be a valid number.";
                return false;
            }
            if (float.IsNaN(value) || float.IsInfinity(value)) {
                error = "Field 'scale' must be finite.";
                return false;
            }
            return true;
        }
    }
}
#endif