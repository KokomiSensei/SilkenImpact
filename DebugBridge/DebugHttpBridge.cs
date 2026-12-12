namespace SilkenImpact.DebugBridge {
    public static class DebugHttpBridge {
        [System.Diagnostics.Conditional("DEBUG")]
        public static void Start() {
#if DEBUG
            DebugHttpBridgeBehaviour.StartBridge();
#endif
        }

        [System.Diagnostics.Conditional("DEBUG")]
        public static void Stop() {
#if DEBUG
            DebugHttpBridgeBehaviour.StopBridge();
#endif
        }
    }
}

#if DEBUG
namespace SilkenImpact.DebugBridge {
    using Newtonsoft.Json.Linq;
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Net;
    using System.Threading;
    using System.Threading.Tasks;
    using UnityEngine;

    internal sealed class DebugHttpBridgeBehaviour : MonoBehaviour {
        public const int Port = 27182;
        private const int MainThreadTimeoutMs = 5000;

        private static DebugHttpBridgeBehaviour _instance;

        private readonly ConcurrentQueue<Action> _mainThreadQueue = new ConcurrentQueue<Action>();
        private HttpListener _listener;
        private Thread _listenerThread;
        private CancellationTokenSource _cts;
        private int _stopped;

        private bool _stepPending;
        private int _stepRestoreAtFrame;

        internal static void StartBridge() {
            if (_instance != null) {
                return;
            }
            var bridgeGo = new GameObject("SilkenImpactDebugHttpBridge");
            _instance = bridgeGo.AddComponent<DebugHttpBridgeBehaviour>();
            DontDestroyOnLoad(bridgeGo);
        }

        internal static void StopBridge() {
            DebugHttpBridgeBehaviour instance = _instance;
            _instance = null;
            instance?.StopServer();
        }

        private void Awake() {
            if (_instance != null && _instance != this) {
                Destroy(gameObject);
                return;
            }
            _instance = this;
            StartServer();
        }

        private void StartServer() {
            string prefix = $"http://127.0.0.1:{Port}/";
            _cts = new CancellationTokenSource();
            _listener = new HttpListener();
            _listener.Prefixes.Add(prefix);

            try {
                _listener.Start();
            } catch (Exception ex) {
                PluginLogger.LogError($"[DebugHttpBridge] Failed to start HttpListener on {prefix}: {ex}");
                StopServer();
                return;
            }

            _listenerThread = new Thread(ListenLoop) {
                Name = "SilkenImpact.DebugHttpBridge",
                IsBackground = true
            };
            _listenerThread.Start();
            PluginLogger.LogInfo($"[DebugHttpBridge] Listening on {prefix}");
        }

        public void StopServer() {
            if (Interlocked.Exchange(ref _stopped, 1) != 0) {
                return;
            }

            try { _cts?.Cancel(); } catch { }

            try {
                if (_listener != null) {
                    if (_listener.IsListening) {
                        _listener.Stop();
                    }
                    _listener.Close();
                }
            } catch (Exception ex) {
                PluginLogger.LogWarning($"[DebugHttpBridge] Exception while closing HttpListener: {ex.Message}");
            } finally {
                _listener = null;
            }

            if (_instance == this) {
                _instance = null;
            }

            PluginLogger.LogInfo("[DebugHttpBridge] Stopped.");
        }

        private void OnDestroy() => StopServer();
        private void OnApplicationQuit() => StopServer();

        private void Update() {
            while (_mainThreadQueue.TryDequeue(out Action action)) {
                action();
            }
        }

        private void LateUpdate() {
            if (_stepPending && Time.frameCount >= _stepRestoreAtFrame) {
                Time.timeScale = 0f;
                _stepPending = false;
            }
        }

        private void ListenLoop() {
            while (Volatile.Read(ref _stopped) == 0) {
                HttpListener listener = _listener;
                if (listener == null || !listener.IsListening) {
                    break;
                }

                HttpListenerContext context;
                try {
                    context = listener.GetContext();
                } catch (HttpListenerException) {
                    break;
                } catch (ObjectDisposedException) {
                    break;
                } catch (InvalidOperationException) {
                    break;
                } catch (Exception ex) {
                    if (Volatile.Read(ref _stopped) == 0) {
                        PluginLogger.LogWarning($"[DebugHttpBridge] Listener loop exception: {ex.Message}");
                    }
                    break;
                }

                ThreadPool.QueueUserWorkItem(_ => HandleRequestSafe(context));
            }
        }

        private void HandleRequestSafe(HttpListenerContext context) {
            try {
                HttpResult result = RouteRequest(context.Request);
                DebugHttpIO.WriteJson(context.Response, result.StatusCode, result.Payload);
            } catch (TimeoutException ex) {
                DebugHttpIO.WriteJsonSafe(context.Response, 503, new { error = "Main thread timeout", detail = ex.Message, timeoutMs = MainThreadTimeoutMs });
            } catch (OperationCanceledException) {
                DebugHttpIO.WriteJsonSafe(context.Response, 503, new { error = "Bridge shutting down" });
            } catch (Exception ex) {
                DebugHttpIO.WriteJsonSafe(context.Response, 500, new { error = ex.GetType().Name, detail = ex.Message });
            } finally {
                try { context.Response.Close(); } catch { }
            }
        }

        private HttpResult RouteRequest(HttpListenerRequest request) {
            string method = (request.HttpMethod ?? "GET").ToUpperInvariant();
            string path = DebugHttpIO.NormalizePath(request.Url?.AbsolutePath);
            Dictionary<string, string> query = DebugHttpIO.ParseQueryString(request.Url?.Query);

            switch (path) {
                case "/":
                    return method != "GET"
                        ? DebugHttpIO.MethodNotAllowed(method, "GET")
                        : new HttpResult(200, new {
                            service = "SilkenImpact DebugHttpBridge",
                            version = MyPluginInfo.PLUGIN_VERSION,
                            port = Port,
                            endpoints = new[] {
                                "GET /status",
                                "GET /enemies?filter=<substring>&includeInactive=true|false",
                                "GET /object?id=<instanceId> | path=<hierarchyPathOrSubstring>",
                                "GET /find?name=<sub...>&type=<compOrType>&scene=<scene>&includeInactive=true|false&limit=50",
                                "POST /time  {\"action\":\"pause|resume|setScale|step\",\"scale\":1.0}",
                                "POST /command  {\"action\":\"forceVisibilityCheck|reloadBundle\"}",
                                "POST /eval  {\"code\":\"<C#>\",\"reset\":false}",
                                "POST /reflect  {\"id\":123,\"component\":\"...\",\"type\":\"...\",\"member\":\"a.b\",\"action\":\"get|set|invoke\",\"value\":...}"
                            }
                        });

                case "/status":
                    return method != "GET"
                        ? DebugHttpIO.MethodNotAllowed(method, "GET")
                        : RunOnMainThread(() => SceneQueryHandlers.HandleStatus(_stepPending));

                case "/enemies": {
                        if (method != "GET") return DebugHttpIO.MethodNotAllowed(method, "GET");
                        query.TryGetValue("filter", out string filter);
                        bool includeInactive = DebugHttpIO.ParseBool(query, "includeInactive", defaultValue: true);
                        return RunOnMainThread(() => SceneQueryHandlers.HandleEnemies(filter, includeInactive));
                    }

                case "/object": {
                        if (method != "GET") return DebugHttpIO.MethodNotAllowed(method, "GET");
                        query.TryGetValue("id", out string idRaw);
                        query.TryGetValue("path", out string objectPath);
                        if (string.IsNullOrWhiteSpace(idRaw) && string.IsNullOrWhiteSpace(objectPath)) {
                            return new HttpResult(400, new { error = "Missing required query parameter: specify 'id' or 'path'." });
                        }
                        int? parsedId = null;
                        if (!string.IsNullOrWhiteSpace(idRaw)) {
                            if (!int.TryParse(idRaw, out int idVal)) {
                                return new HttpResult(400, new { error = $"Invalid integer 'id': {idRaw}" });
                            }
                            parsedId = idVal;
                        }
                        return RunOnMainThread(() => SceneQueryHandlers.HandleObject(parsedId, objectPath));
                    }

                case "/time":
                    if (method != "POST") return DebugHttpIO.MethodNotAllowed(method, "POST");
                    if (!DebugHttpIO.TryReadJsonBody(request, out JObject timeBody, out string timeErr)) {
                        return new HttpResult(400, new { error = timeErr });
                    }
                    return RunOnMainThread(() => CommandHandlers.HandleTime(timeBody, CancelStep, ScheduleStep));

                case "/command":
                    if (method != "POST") return DebugHttpIO.MethodNotAllowed(method, "POST");
                    if (!DebugHttpIO.TryReadJsonBody(request, out JObject cmdBody, out string cmdErr)) {
                        return new HttpResult(400, new { error = cmdErr });
                    }
                    return RunOnMainThread(() => CommandHandlers.HandleCommand(cmdBody));

                case "/find": {
                        if (method != "GET") return DebugHttpIO.MethodNotAllowed(method, "GET");
                        query.TryGetValue("name", out string nameFilter);
                        query.TryGetValue("type", out string typeFilter);
                        query.TryGetValue("scene", out string sceneFilter);
                        bool includeInactive = DebugHttpIO.ParseBool(query, "includeInactive", defaultValue: true);
                        int limit = query.TryGetValue("limit", out string limitRaw) && int.TryParse(limitRaw, out int l) ? l : 50;
                        return RunOnMainThread(() => GenericQueryHandlers.HandleFind(nameFilter, typeFilter, sceneFilter, includeInactive, limit));
                    }

                case "/reflect":
                    if (method != "POST") return DebugHttpIO.MethodNotAllowed(method, "POST");
                    if (!DebugHttpIO.TryReadJsonBody(request, out JObject reflectBody, out string reflectErr)) {
                        return new HttpResult(400, new { error = reflectErr });
                    }
                    return RunOnMainThread(() => GenericQueryHandlers.HandleReflect(reflectBody));

                case "/eval":
                    if (method != "POST") return DebugHttpIO.MethodNotAllowed(method, "POST");
                    if (!DebugHttpIO.TryReadJsonBody(request, out JObject evalBody, out string evalErr)) {
                        return new HttpResult(400, new { error = evalErr });
                    }
                    return RunOnMainThread(() => EvalHandler.HandleEval(evalBody));

                default:
                    return new HttpResult(404, new { error = "Not found", path });
            }
        }

        private void CancelStep() => _stepPending = false;

        private int ScheduleStep(float stepScale) {
            Time.timeScale = stepScale;
            _stepRestoreAtFrame = Time.frameCount + 1;
            _stepPending = true;
            return _stepRestoreAtFrame;
        }

        private HttpResult RunOnMainThread(Func<HttpResult> func) {
            CancellationTokenSource cts = _cts;
            if (Volatile.Read(ref _stopped) != 0 || cts == null) {
                throw new OperationCanceledException("DebugHttpBridge is stopped.");
            }

            CancellationToken token = cts.Token;
            var tcs = new TaskCompletionSource<HttpResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _mainThreadQueue.Enqueue(() => {
                if (tcs.Task.IsCompleted) return;
                try {
                    tcs.TrySetResult(func());
                } catch (Exception ex) {
                    tcs.TrySetException(ex);
                }
            });

            if (!tcs.Task.Wait(MainThreadTimeoutMs, token)) {
                tcs.TrySetCanceled();
                throw new TimeoutException($"Unity main thread did not process request within {MainThreadTimeoutMs}ms.");
            }

            return tcs.Task.GetAwaiter().GetResult();
        }
    }
}
#endif