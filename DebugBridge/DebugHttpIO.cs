#if DEBUG
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using UnityEngine;

namespace SilkenImpact.DebugBridge {
    internal sealed class HttpResult {
        public int StatusCode { get; }
        public object Payload { get; }

        public HttpResult(int statusCode, object payload) {
            StatusCode = statusCode;
            Payload = payload;
        }
    }

    internal static class DebugHttpIO {
        private static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings {
            Formatting = Formatting.Indented,
            ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
            FloatFormatHandling = FloatFormatHandling.String
        };

        public static string NormalizePath(string rawPath) {
            if (string.IsNullOrEmpty(rawPath) || rawPath == "/") {
                return "/";
            }
            return rawPath.TrimEnd('/').ToLowerInvariant();
        }

        public static Dictionary<string, string> ParseQueryString(string query) {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(query)) {
                return result;
            }

            string trimmed = query.StartsWith("?") ? query.Substring(1) : query;
            if (string.IsNullOrEmpty(trimmed)) {
                return result;
            }

            foreach (string pair in trimmed.Split('&')) {
                if (string.IsNullOrEmpty(pair)) {
                    continue;
                }
                int eq = pair.IndexOf('=');
                if (eq < 0) {
                    result[UnescapeQueryPart(pair)] = string.Empty;
                } else {
                    result[UnescapeQueryPart(pair.Substring(0, eq))] = UnescapeQueryPart(pair.Substring(eq + 1));
                }
            }

            return result;
        }

        private static string UnescapeQueryPart(string raw) => Uri.UnescapeDataString(raw.Replace('+', ' '));

        public static bool ParseBool(Dictionary<string, string> query, string key, bool defaultValue) {
            if (!query.TryGetValue(key, out string raw) || string.IsNullOrWhiteSpace(raw)) {
                return defaultValue;
            }
            if (bool.TryParse(raw, out bool parsed)) {
                return parsed;
            }
            return raw == "1" ? true : raw == "0" ? false : defaultValue;
        }

        public static bool TryReadJsonBody(HttpListenerRequest request, out JObject obj, out string error) {
            obj = null;
            error = null;
            try {
                using var reader = new StreamReader(request.InputStream, request.ContentEncoding ?? Encoding.UTF8);
                string raw = reader.ReadToEnd();
                if (string.IsNullOrWhiteSpace(raw)) {
                    error = "Request body is empty; expected JSON object.";
                    return false;
                }
                obj = JObject.Parse(raw);
                return true;
            } catch (JsonException ex) {
                error = $"Invalid JSON body: {ex.Message}";
                return false;
            } catch (Exception ex) {
                error = $"Failed to read request body: {ex.Message}";
                return false;
            }
        }

        public static HttpResult MethodNotAllowed(string actual, string expected) {
            return new HttpResult(405, new {
                error = $"Method '{actual}' not allowed; expected '{expected}'."
            });
        }

        public static void WriteJson(HttpListenerResponse response, int statusCode, object payload) {
            byte[] bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(payload, JsonSettings));
            response.StatusCode = statusCode;
            response.ContentType = "application/json; charset=utf-8";
            response.ContentEncoding = Encoding.UTF8;
            response.ContentLength64 = bytes.Length;
            response.OutputStream.Write(bytes, 0, bytes.Length);
        }

        public static void WriteJsonSafe(HttpListenerResponse response, int statusCode, object payload) {
            try {
                WriteJson(response, statusCode, payload);
            } catch {
                // Ignore secondary write failures if client disconnected.
            }
        }

        public static string GetHierarchyPath(Transform transform) {
            if (transform == null) {
                return string.Empty;
            }
            var segments = new Stack<string>();
            for (Transform current = transform; current != null; current = current.parent) {
                segments.Push(current.name);
            }
            return string.Join("/", segments);
        }

        public static object ToVec3Dto(Vector3 v) => new { x = v.x, y = v.y, z = v.z };

        public static object ProjectValue(object value, int depth = 0) {
            if (value == null) return null;
            if (value is string || value is bool || value is char
                || value is byte || value is sbyte || value is short || value is ushort
                || value is int || value is uint || value is long || value is ulong
                || value is float || value is double || value is decimal) {
                return value;
            }
            if (value is Enum || value is DateTime || value is DateTimeOffset || value is TimeSpan || value is Guid) {
                return value.ToString();
            }
            if (value is Type t) return t.FullName;
            if (value is Vector2 v2) return new { x = v2.x, y = v2.y };
            if (value is Vector3 v3) return ToVec3Dto(v3);
            if (value is Vector4 v4) return new { x = v4.x, y = v4.y, z = v4.z, w = v4.w };
            if (value is Quaternion q) return new { x = q.x, y = q.y, z = q.z, w = q.w };
            if (value is Color c) return new { r = c.r, g = c.g, b = c.b, a = c.a };
            if (value is Bounds b) return new { center = ToVec3Dto(b.center), size = ToVec3Dto(b.size) };
            if (value is Rect r) return new { x = r.x, y = r.y, width = r.width, height = r.height };

            if (value is UnityEngine.Object uo) {
                if (uo == null) return null;
                if (uo is GameObject go) {
                    return new { type = "UnityEngine.GameObject", go.name, instanceId = go.GetInstanceID(), path = GetHierarchyPath(go.transform), go.activeInHierarchy };
                }
                if (uo is Component comp) {
                    return new {
                        type = comp.GetType().FullName,
                        name = comp.gameObject != null ? comp.gameObject.name : comp.name,
                        instanceId = comp.GetInstanceID(),
                        gameObjectInstanceId = comp.gameObject != null ? (int?)comp.gameObject.GetInstanceID() : null,
                        path = comp.transform != null ? GetHierarchyPath(comp.transform) : null
                    };
                }
                return new { type = uo.GetType().FullName, uo.name, instanceId = uo.GetInstanceID() };
            }

            const int maxItems = 100;
            if (value is IDictionary dict) {
                if (depth >= 3) return $"<{dict.GetType().Name} count={dict.Count}>";
                var map = new Dictionary<string, object>();
                int count = 0;
                foreach (DictionaryEntry entry in dict) {
                    if (count >= maxItems) {
                        map["...truncated"] = $"showing {maxItems} of {dict.Count}";
                        break;
                    }
                    map[SafeToString(entry.Key) ?? "<null>"] = ProjectValue(entry.Value, depth + 1);
                    count++;
                }
                return map;
            }

            if (value is IEnumerable seq) {
                if (depth >= 3) return SafeToString(value);
                var items = new List<object>();
                bool truncated = false;
                foreach (object item in seq) {
                    if (items.Count >= maxItems) {
                        truncated = true;
                        break;
                    }
                    items.Add(ProjectValue(item, depth + 1));
                }
                return truncated ? (object)new { truncated = true, shown = items.Count, items } : items;
            }

            return new { type = value.GetType().FullName, value = SafeToString(value) };
        }

        private static string SafeToString(object obj) {
            if (obj == null) return null;
            try { return obj.ToString(); } catch (Exception ex) { return $"<ToString threw {ex.GetType().Name}>"; }
        }
    }
}
#endif
