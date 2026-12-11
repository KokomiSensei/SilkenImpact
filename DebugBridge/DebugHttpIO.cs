#if DEBUG
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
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
    }
}
#endif
