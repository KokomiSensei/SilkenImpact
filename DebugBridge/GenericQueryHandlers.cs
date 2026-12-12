#if DEBUG
using HarmonyLib;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SilkenImpact.DebugBridge {
    internal static class GenericQueryHandlers {
        private const int DefaultFindLimit = 50;
        private const int MaxFindLimit = 200;

        public static HttpResult HandleFind(string nameFilter, string typeFilter, string sceneFilter, bool includeInactive, int limit) {
            int clampedLimit = Mathf.Clamp(limit <= 0 ? DefaultFindLimit : limit, 1, MaxFindLimit);
            string resolvedTypeName = null;
            IEnumerable<GameObject> candidates;

            if (!string.IsNullOrWhiteSpace(typeFilter)) {
                Type targetType = ResolveType(typeFilter.Trim(), preferComponent: true);
                if (targetType == null) {
                    return new HttpResult(400, new { error = $"Type not found: {typeFilter}" });
                }
                if (!typeof(UnityEngine.Object).IsAssignableFrom(targetType)) {
                    return new HttpResult(400, new { error = $"Type '{targetType.FullName}' is not a UnityEngine.Object." });
                }
                resolvedTypeName = targetType.FullName;
                candidates = ExtractSceneGameObjects(Resources.FindObjectsOfTypeAll(targetType));
            } else {
                candidates = ExtractSceneGameObjects(Resources.FindObjectsOfTypeAll<Transform>());
            }

            var objects = new List<object>();
            var seenIds = new HashSet<int>();
            int totalMatched = 0;

            foreach (GameObject go in candidates) {
                if (go == null || !seenIds.Add(go.GetInstanceID())) continue;
                Scene scene = go.scene;
                if (!scene.IsValid() || !scene.isLoaded) continue;
                if (!includeInactive && !go.activeInHierarchy) continue;
                if (!string.IsNullOrEmpty(sceneFilter) && scene.name.IndexOf(sceneFilter, StringComparison.OrdinalIgnoreCase) < 0) continue;

                string path = DebugHttpIO.GetHierarchyPath(go.transform);
                if (!string.IsNullOrEmpty(nameFilter)
                    && go.name.IndexOf(nameFilter, StringComparison.OrdinalIgnoreCase) < 0
                    && path.IndexOf(nameFilter, StringComparison.OrdinalIgnoreCase) < 0) {
                    continue;
                }

                totalMatched++;
                if (objects.Count < clampedLimit) {
                    objects.Add(new {
                        instanceId = go.GetInstanceID(),
                        go.name,
                        path,
                        scene = scene.name,
                        go.activeSelf,
                        go.activeInHierarchy,
                        layer = LayerMask.LayerToName(go.layer),
                        position = DebugHttpIO.ToVec3Dto(go.transform.position),
                        components = GetComponentNames(go)
                    });
                }
            }

            return new HttpResult(200, new {
                totalMatched,
                count = objects.Count,
                limit = clampedLimit,
                type = resolvedTypeName,
                name = nameFilter,
                scene = sceneFilter,
                includeInactive,
                objects
            });
        }

        public static HttpResult HandleReflect(JObject body) {
            string member = body.Value<string>("member")?.Trim();
            if (string.IsNullOrEmpty(member)) {
                return new HttpResult(400, new { error = "Missing required string field 'member'." });
            }

            string action = (body.Value<string>("action") ?? "get").Trim().ToLowerInvariant();
            int? id = body.Value<int?>("id");
            string componentName = body.Value<string>("component")?.Trim();
            string typeName = body.Value<string>("type")?.Trim();

            Traverse current;
            if (id.HasValue) {
                GameObject go = FindLoadedGameObjectById(id.Value);
                if (go == null) {
                    return new HttpResult(404, new { error = $"GameObject with instanceId {id.Value} not found in loaded scenes." });
                }
                object root = go;
                if (!string.IsNullOrEmpty(componentName)) {
                    Component comp = FindComponentByName(go, componentName);
                    if (comp == null) {
                        return new HttpResult(404, new { error = $"Component '{componentName}' not found on '{go.name}'." });
                    }
                    root = comp;
                }
                current = Traverse.Create(root);
            } else if (!string.IsNullOrEmpty(typeName)) {
                Type staticType = ResolveType(typeName, preferComponent: false);
                if (staticType == null) {
                    return new HttpResult(404, new { error = $"Static type not found: {typeName}" });
                }
                current = Traverse.Create(staticType);
            } else {
                return new HttpResult(400, new { error = "Specify either 'id' (GameObject instanceId) or 'type' (static type name)." });
            }

            string[] segments = member.Split('.');
            for (int i = 0; i < segments.Length - 1; i++) {
                string seg = segments[i];
                Traverse step = ResolveFieldOrProperty(current, seg);
                if (step == null) {
                    return new HttpResult(404, new { error = $"Intermediate member '{seg}' not found in path '{member}'." });
                }
                object intermediate = step.GetValue();
                if (intermediate == null) {
                    return new HttpResult(404, new { error = $"Intermediate member '{seg}' evaluated to null in path '{member}'." });
                }
                current = Traverse.Create(intermediate);
            }

            string leafName = segments[segments.Length - 1];
            switch (action) {
                case "get": {
                        Traverse leaf = ResolveFieldOrProperty(current, leafName);
                        if (leaf == null) {
                            return new HttpResult(404, new { error = $"Field or property '{leafName}' not found." });
                        }
                        object val = leaf.GetValue();
                        return new HttpResult(200, new { ok = true, action, member, valueType = val?.GetType().FullName, value = DebugHttpIO.ProjectValue(val) });
                    }

                case "set": {
                        JToken valueToken = body["value"];
                        if (valueToken == null) {
                            return new HttpResult(400, new { error = "Missing required field 'value' for action 'set'." });
                        }
                        Traverse leaf = ResolveFieldOrProperty(current, leafName);
                        if (leaf == null) {
                            return new HttpResult(404, new { error = $"Field or property '{leafName}' not found." });
                        }
                        Type targetType = leaf.GetValueType();
                        if (!TryConvertValue(valueToken, targetType, out object converted, out string convertErr)) {
                            return new HttpResult(400, new { error = convertErr });
                        }
                        leaf.SetValue(converted);
                        object updated = leaf.GetValue();
                        return new HttpResult(200, new { ok = true, action, member, valueType = updated?.GetType().FullName, value = DebugHttpIO.ProjectValue(updated) });
                    }

                case "invoke": {
                        Traverse method = current.Method(leafName, Type.EmptyTypes);
                        if (!method.MethodExists()) {
                            method = current.Method(leafName);
                        }
                        if (!method.MethodExists()) {
                            return new HttpResult(404, new { error = $"0-arg method '{leafName}' not found." });
                        }
                        object ret = method.GetValue();
                        return new HttpResult(200, new { ok = true, action, member, valueType = ret?.GetType().FullName, value = DebugHttpIO.ProjectValue(ret) });
                    }

                default:
                    return new HttpResult(400, new { error = $"Unknown action '{action}'. Expected: get | set | invoke" });
            }
        }

        private static IEnumerable<GameObject> ExtractSceneGameObjects(UnityEngine.Object[] raw) {
            foreach (UnityEngine.Object obj in raw) {
                if (obj is GameObject go) yield return go;
                else if (obj is Component comp && comp.gameObject != null) yield return comp.gameObject;
            }
        }

        private static List<string> GetComponentNames(GameObject go) {
            var list = new List<string>();
            foreach (Component c in go.GetComponents<Component>()) {
                list.Add(c != null ? c.GetType().Name : "<missing>");
            }
            return list;
        }

        private static GameObject FindLoadedGameObjectById(int instanceId) {
            foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>()) {
                if (go != null && go.scene.IsValid() && go.scene.isLoaded && go.GetInstanceID() == instanceId) {
                    return go;
                }
            }
            return null;
        }

        private static Component FindComponentByName(GameObject go, string name) {
            foreach (Component c in go.GetComponents<Component>()) {
                if (c == null) continue;
                Type t = c.GetType();
                if (string.Equals(t.FullName, name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) {
                    return c;
                }
            }
            return null;
        }

        private static Type ResolveType(string name, bool preferComponent) {
            Type exact = Type.GetType(name, throwOnError: false, ignoreCase: true);
            if (exact != null) return exact;

            Type fullMatch = null;
            Type shortComponentMatch = null;
            Type shortAnyMatch = null;

            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies()) {
                if (asm == null) continue;
                Type[] types;
                try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException ex) { types = ex.Types; } catch { continue; }
                if (types == null) continue;

                foreach (Type t in types) {
                    if (t == null) continue;
                    if (string.Equals(t.FullName, name, StringComparison.OrdinalIgnoreCase)) {
                        fullMatch = t;
                        break;
                    }
                    if (string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) {
                        if (typeof(Component).IsAssignableFrom(t) && shortComponentMatch == null) shortComponentMatch = t;
                        shortAnyMatch ??= t;
                    }
                }
                if (fullMatch != null) break;
            }

            return fullMatch ?? (preferComponent ? shortComponentMatch ?? shortAnyMatch : shortAnyMatch);
        }

        private static Traverse ResolveFieldOrProperty(Traverse parent, string name) {
            Traverse prop = parent.Property(name);
            if (prop.PropertyExists()) return prop;
            Traverse field = parent.Field(name);
            if (field.FieldExists()) return field;
            return null;
        }

        private static bool TryConvertValue(JToken token, Type targetType, out object value, out string error) {
            value = null;
            error = null;
            if (token.Type == JTokenType.Null) {
                if (targetType != null && targetType.IsValueType && Nullable.GetUnderlyingType(targetType) == null) {
                    error = $"Cannot assign null to value type '{targetType.FullName}'.";
                    return false;
                }
                return true;
            }
            if (targetType == null || targetType == typeof(object)) {
                value = token.ToObject<object>();
                return true;
            }
            try {
                Type underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;
                if (underlying.IsEnum) {
                    value = token.Type == JTokenType.String ? Enum.Parse(underlying, token.Value<string>(), ignoreCase: true) : Enum.ToObject(underlying, token.Value<long>());
                } else if (underlying == typeof(Vector2) && token is JObject v2) {
                    value = new Vector2(v2.Value<float>("x"), v2.Value<float>("y"));
                } else if (underlying == typeof(Vector3) && token is JObject v3) {
                    value = new Vector3(v3.Value<float>("x"), v3.Value<float>("y"), v3.Value<float>("z"));
                } else if (underlying == typeof(Color) && token is JObject c) {
                    value = new Color(c.Value<float>("r"), c.Value<float>("g"), c.Value<float>("b"), c["a"] != null ? c.Value<float>("a") : 1f);
                } else {
                    value = token.ToObject(underlying);
                }
                return true;
            } catch (Exception ex) {
                error = $"Failed to convert value to '{targetType.FullName}': {ex.Message}";
                return false;
            }
        }
    }
}
#endif