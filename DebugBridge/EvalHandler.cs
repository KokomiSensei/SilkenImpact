#if DEBUG
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace SilkenImpact.DebugBridge {
    internal static class EvalHandler {
        private static readonly HashSet<string> StdLibNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "mscorlib", "System", "System.Core", "System.Xml", "completions"
        };

        private static readonly string[] DefaultUsings = {
            "System",
            "System.Linq",
            "System.Collections.Generic",
            "UnityEngine",
            "UnityEngine.SceneManagement",
            "HutongGames.PlayMaker",
            "HarmonyLib",
            "SilkenImpact"
        };

        private static object _evaluator;
        private static object _reportPrinter;
        private static StringBuilder _outputBuffer;
        private static StringWriter _outputWriter;
        private static MethodInfo _evaluateMethod;
        private static MethodInfo _runMethod;
        private static MethodInfo _referenceAssemblyMethod;
        private static PropertyInfo _errorsCountProp;
        private static HashSet<Assembly> _referencedAssemblies;

        public static HttpResult HandleEval(JObject body) {
            string code = body.Value<string>("code");
            if (string.IsNullOrWhiteSpace(code)) {
                return new HttpResult(400, new { error = "Missing required non-empty string field 'code'." });
            }

            bool reset = body.Value<bool?>("reset") ?? false;
            if (!EnsureEvaluator(reset, out string initError)) {
                return new HttpResult(200, new {
                    ok = false,
                    resultSet = false,
                    resultType = (string)null,
                    result = (object)null,
                    output = string.Empty,
                    error = initError
                });
            }

            ReferenceNewAssemblies();
            _outputBuffer.Clear();
            int errorsBefore = GetErrorsCount();

            try {
                object[] evalArgs = { code, null, false };
                string remainder = (string)_evaluateMethod.Invoke(_evaluator, evalArgs);
                object result = evalArgs[1];
                bool resultSet = evalArgs[2] is bool b && b;
                int errorsAfter = GetErrorsCount();

                if (errorsAfter == errorsBefore && !resultSet && remainder != null) {
                    bool runOk = _runMethod.Invoke(_evaluator, new object[] { code }) is bool rb && rb;
                    errorsAfter = GetErrorsCount();
                    if (runOk && errorsAfter == errorsBefore) {
                        remainder = null;
                    }
                }

                string output = _outputBuffer.ToString().Trim();
                if (errorsAfter > errorsBefore) {
                    return new HttpResult(200, new {
                        ok = false,
                        resultSet = false,
                        resultType = (string)null,
                        result = (object)null,
                        output,
                        error = string.IsNullOrEmpty(output) ? "Compilation failed." : output
                    });
                }

                if (remainder != null) {
                    return new HttpResult(200, new {
                        ok = false,
                        resultSet = false,
                        resultType = (string)null,
                        result = (object)null,
                        output,
                        error = $"Incomplete expression or statement; unparsed remainder: {remainder}"
                    });
                }

                return new HttpResult(200, new {
                    ok = true,
                    resultSet,
                    resultType = resultSet && result != null ? result.GetType().FullName : null,
                    result = resultSet ? DebugHttpIO.ProjectValue(result) : null,
                    output,
                    error = (string)null
                });
            } catch (TargetInvocationException tie) {
                Exception inner = tie.InnerException ?? tie;
                return new HttpResult(200, new {
                    ok = false,
                    resultSet = false,
                    resultType = (string)null,
                    result = (object)null,
                    output = _outputBuffer.ToString().Trim(),
                    error = $"{inner.GetType().FullName}: {inner.Message}\n{inner.StackTrace}"
                });
            } catch (Exception ex) {
                return new HttpResult(200, new {
                    ok = false,
                    resultSet = false,
                    resultType = (string)null,
                    result = (object)null,
                    output = _outputBuffer.ToString().Trim(),
                    error = $"{ex.GetType().FullName}: {ex.Message}"
                });
            }
        }

        private static bool EnsureEvaluator(bool reset, out string error) {
            error = null;
            if (!reset && _evaluator != null) {
                return true;
            }

            _evaluator = null;
            _reportPrinter = null;
            _outputWriter?.Dispose();
            _outputWriter = null;
            _referencedAssemblies = new HashSet<Assembly>();

            Assembly mcAsm = FindMonoCSharpAssembly();
            if (mcAsm == null) {
                error = "Mono.CSharp.Evaluator is not loaded in this AppDomain (install/enable UnityExplorer to use POST /eval).";
                return false;
            }

            try {
                Type evaluatorType = mcAsm.GetType("Mono.CSharp.Evaluator", throwOnError: true);
                Type contextType = mcAsm.GetType("Mono.CSharp.CompilerContext", throwOnError: true);
                Type settingsType = mcAsm.GetType("Mono.CSharp.CompilerSettings", throwOnError: true);
                Type printerBaseType = mcAsm.GetType("Mono.CSharp.ReportPrinter", throwOnError: true);
                Type streamPrinterType = mcAsm.GetType("Mono.CSharp.StreamReportPrinter", throwOnError: true);

                _outputBuffer = new StringBuilder();
                _outputWriter = new StringWriter(_outputBuffer);
                _reportPrinter = Activator.CreateInstance(streamPrinterType, _outputWriter);

                object settings = Activator.CreateInstance(settingsType);
                SetField(settingsType, settings, "Version", 100);
                SetField(settingsType, settings, "GenerateDebugInfo", false);
                SetField(settingsType, settings, "StdLib", true);
                SetField(settingsType, settings, "Target", 0);
                SetField(settingsType, settings, "WarningLevel", 0);
                SetField(settingsType, settings, "EnhancedWarnings", false);

                ConstructorInfo ctxCtor = contextType.GetConstructor(new[] { settingsType, printerBaseType });
                object context = ctxCtor.Invoke(new[] { settings, _reportPrinter });

                ConstructorInfo evalCtor = evaluatorType.GetConstructor(new[] { contextType });
                _evaluator = evalCtor.Invoke(new[] { context });

                _evaluateMethod = evaluatorType.GetMethod("Evaluate", new[] { typeof(string), typeof(object).MakeByRefType(), typeof(bool).MakeByRefType() });
                _runMethod = evaluatorType.GetMethod("Run", new[] { typeof(string) });
                _referenceAssemblyMethod = evaluatorType.GetMethod("ReferenceAssembly", new[] { typeof(Assembly) });
                _errorsCountProp = printerBaseType.GetProperty("ErrorsCount");

                if (_evaluateMethod == null || _runMethod == null || _referenceAssemblyMethod == null) {
                    _evaluator = null;
                    error = "Failed to bind required Mono.CSharp.Evaluator methods.";
                    return false;
                }

                ReferenceNewAssemblies();
                foreach (string ns in DefaultUsings) {
                    try { _runMethod.Invoke(_evaluator, new object[] { $"using {ns};" }); } catch { }
                }
                _outputBuffer.Clear();
                return true;
            } catch (Exception ex) {
                _evaluator = null;
                error = $"Failed to initialize Mono.CSharp.Evaluator: {ex.GetType().Name}: {ex.Message}";
                return false;
            }
        }

        private static Assembly FindMonoCSharpAssembly() {
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies()) {
                if (asm == null || asm.IsDynamic) continue;
                try {
                    if (asm.GetType("Mono.CSharp.Evaluator", throwOnError: false) != null) {
                        return asm;
                    }
                } catch { }
            }
            return null;
        }

        private static void ReferenceNewAssemblies() {
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies()) {
                if (asm == null || asm.IsDynamic || !_referencedAssemblies.Add(asm)) continue;
                string name = asm.GetName().Name;
                if (string.IsNullOrEmpty(name) || StdLibNames.Contains(name)) continue;
                try { _referenceAssemblyMethod.Invoke(_evaluator, new object[] { asm }); } catch { }
            }
        }

        private static void SetField(Type type, object target, string fieldName, object value) {
            FieldInfo fi = type.GetField(fieldName);
            if (fi == null) return;
            object converted = fi.FieldType.IsEnum ? Enum.ToObject(fi.FieldType, value) : value;
            fi.SetValue(target, converted);
        }

        private static int GetErrorsCount() {
            return _errorsCountProp != null && _reportPrinter != null && _errorsCountProp.GetValue(_reportPrinter) is int n ? n : 0;
        }
    }
}
#endif
