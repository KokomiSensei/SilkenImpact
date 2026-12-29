using HarmonyLib;
using HutongGames.PlayMaker.Actions;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using UnityEngine;
using UnityEngine.UI;
using static HealthManager;

namespace SilkenImpact.Patch {
    [HarmonyPatch]
    [HarmonyPatch(typeof(HealthManager))]
    public class HealthManagerPatch {

        #region Exposed Private Thingys
        private static readonly MethodInfo isImmuneToMethod = AccessTools.Method(typeof(HealthManager), "IsImmuneTo");
        private static bool IsImmune(HealthManager __instance, HitInstance hitInstance) {
            return (bool)isImmuneToMethod.Invoke(__instance, new object[] { hitInstance, true });
        }
        public static string LocalisedName(HealthManager instance) {
            return BossResolver.BossName(instance) ?? JournalRecordResolver.ResolveLocalizedEnemyName(instance);
        }
        #endregion


        [HarmonyPatch("Awake")]
        [HarmonyPostfix]
        public static void HealthManager_Awake_Postfix(HealthManager __instance) {
            PluginLogger.LogInfo($"[HealthManagerPatch][AwakePostfix] enemy={__instance.gameObject.name} hp={__instance.hp}");
            if (SpawnPreventionPolicy.ShouldPreventSpawn(__instance)) {
                PluginLogger.LogInfo($"[HealthManagerPatch][AwakePostfix] HealthBar spawn prevented by SpawnPreventionPolicy: enemy={__instance.gameObject.name} hp={__instance.hp}");
                return;
            }
            SpawnManager.instance.SpawnHealthBar(__instance);
        }



        #region Cursed Patches
        /* 
         * 1. 
         * HealToMax 和 RefillHP: hp = initHp
         * AddHp(hpAdd, hpMax): hp = min(hp + hpAdd, hpMax) 理论上说可以让hp超过initHp (wtf)
         * initHp是永远不变的
         * 
         * 2.
         * 有的（很多）时候会不走这几个接口，转而直接调整hp，气笑了
         * 
         * 3.
         * HealToMax 只在 Awake 和 HutongGames.PlayMaker.Actions.AddHP.OnEnter() 调用
         * AddHp 会把 isDead 置为 false 【 wait，无人调用说是？】
         * RefillHP 也会把 isDead 置为 false
         * 
         */
        [HarmonyPatch("SendDeathEvent")]
        [HarmonyPrefix]
        public static void HealthManager_SendDeathEvent_Prefix(HealthManager __instance) {
            PluginLogger.LogInfo($"[HealthManagerPatch][SendDeathEventPrefix] Calling Die on HealthBarOwner of enemy={__instance.gameObject.name} hp={__instance.hp} isDead={__instance.isDead}");
            __instance.GetComponent<IHealthBarOwner>()?.Die();
        }
        /*
        [HarmonyPatch("HealToMax")]
        [HarmonyPrefix]
        public static void HealthManager_HealToMax_Prefix(HealthManager __instance, ref int __state) {
            __state = __instance.hp;
        }

        [HarmonyPatch("HealToMax")]
        [HarmonyPostfix]
        public static void HealthManager_HealToMax_Postfix(HealthManager __instance, ref int __state) {
            int healAmount = __instance.hp - __state;
            SpawnHealText(__instance, healAmount);
            __instance.GetComponent<IHealthBarOwner>()?.Heal(healAmount);
        }
        */
        [HarmonyPatch("RefillHP")]
        [HarmonyPrefix]
        public static void HealthManager_RefillHP_Prefix(HealthManager __instance, ref Tuple<int, int> __state) {
            PluginLogger.LogInfo($"[HealthManagerPatch][RefillHP Prefix] Enqueuing HealEvent for enemy={__instance.gameObject.name} hpBefore={__instance.hp}");
            int currentHP = Mathf.Max(__instance.hp, 0);
            int? handle = __instance.GetComponent<IHealthBarOwner>()?.Dispatcher.Enqueue<HealEventArgs>();
            __state = new Tuple<int, int>(currentHP, handle ?? -1);
        }

        [HarmonyPatch("RefillHP")]
        [HarmonyPostfix]
        public static void HealthManager_RefillHP_Postfix(HealthManager __instance, Tuple<int, int> __state) {
            int healAmount = __instance.hp - __state.Item1;
            if (!__instance.isDead)
                DamageTextSpawnUtils.SpawnHealText(__instance, healAmount);
            __instance.GetComponent<IHealthBarOwner>()?.Dispatcher.Submit(__state.Item2, new HealEventArgs(healAmount));
            PluginLogger.LogInfo($"[HealthManagerPatch][RefillHP Postfix] Submited HealEvent to Dispatcher for enemy={__instance.gameObject.name}, hpBefore={__state.Item1} hpAfter={__instance.hp} heal={healAmount} isDead={__instance.isDead}");
        }

        [HarmonyPatch("AddHP")]
        [HarmonyPrefix]
        public static void HealthManager_AddHP_Prefix(HealthManager __instance, int hpAdd, int hpMax, ref Tuple<int, int> __state) {
            PluginLogger.LogInfo($"[HealthManagerPatch][AddHP Prefix] Enqueuing HealEvent for enemy={__instance.gameObject.name} hpBefore={__instance.hp}");
            int currentHP = Mathf.Max(__instance.hp, 0);
            int? handle = __instance.GetComponent<IHealthBarOwner>()?.Dispatcher.Enqueue<HealEventArgs>();
            __state = new Tuple<int, int>(currentHP, handle ?? -1);
        }

        [HarmonyPatch("AddHP")]
        [HarmonyPostfix]
        public static void HealthManager_AddHP_Postfix(HealthManager __instance, int hpAdd, int hpMax, ref Tuple<int, int> __state) {
            int healAmount = __instance.hp - __state.Item1;
            // TODO: if hp > bar.hpMax? bruh there is no backward reference...
            if (!__instance.isDead)
                DamageTextSpawnUtils.SpawnHealText(__instance, healAmount);
            __instance.GetComponent<IHealthBarOwner>()?.Dispatcher.Submit(__state.Item2, new HealEventArgs(healAmount));
            PluginLogger.LogInfo($"[HealthManagerPatch][AddHP Postfix] Submited HealEvent to Dispatcher for enemy={__instance.gameObject.name}, hpBefore={__state.Item1} hpAfter={__instance.hp} heal={healAmount} isDead={__instance.isDead}");
        }
        #endregion

        #region Damage Tracking Helpers
        public class DamageCallState {
            public int DispatcherHandle = -1;
            public int? ActualDamage;
            public bool Active;
            public bool Pushed;
            public bool Completed;
        }

        [ThreadStatic]
        private static Stack<DamageCallState> activeDamageStack;

        private static bool takeDamageTranspilerReady = false;
        private static bool applyExtraDamage1TranspilerReady = false;

        private static readonly MethodInfo mathfMaxIntMethod = AccessTools.Method(typeof(Mathf), nameof(Mathf.Max), new[] { typeof(int), typeof(int) });
        private static readonly FieldInfo healthManagerHpField = AccessTools.Field(typeof(HealthManager), nameof(HealthManager.hp));
        private static readonly MethodInfo recordHpWriteMethod = AccessTools.Method(typeof(HealthManagerPatch), nameof(RecordHpWrite));

        private static Stack<DamageCallState> GetActiveDamageStack() {
            activeDamageStack ??= new Stack<DamageCallState>();
            return activeDamageStack;
        }

        private static int RecordHpWrite(HealthManager target, int newHp) {
            if (target != null && activeDamageStack != null && activeDamageStack.Count > 0) {
                activeDamageStack.Peek().ActualDamage = target.hp - newHp;
            }
            return newHp;
        }

        private static IEnumerable<CodeInstruction> InsertActualDamageHooks(
            IEnumerable<CodeInstruction> instructions,
            ILGenerator il,
            int expectedMatches,
            string methodName,
            out bool succeeded) {
            List<CodeInstruction> list = new List<CodeInstruction>(instructions);
            if (mathfMaxIntMethod == null || healthManagerHpField == null || recordHpWriteMethod == null) {
                PluginLogger.LogError($"[HealthManagerPatch][{methodName}][Transpiler] Missing reflection target (Mathf.Max={mathfMaxIntMethod != null}, HealthManager.hp={healthManagerHpField != null}, RecordHpWrite={recordHpWriteMethod != null}). Falling back to legacy damage calculation.");
                succeeded = false;
                return list;
            }

            List<int> matchIndices = new List<int>();
            for (int i = 1; i < list.Count; i++) {
                if (list[i].StoresField(healthManagerHpField) && list[i - 1].Calls(mathfMaxIntMethod)) {
                    matchIndices.Add(i);
                }
            }

            if (matchIndices.Count == 0) {
                PluginLogger.LogError($"[HealthManagerPatch][{methodName}][Transpiler] Found 0 Mathf.Max -> stfld HealthManager.hp patterns (expected {expectedMatches}). Falling back to legacy damage calculation.");
                succeeded = false;
                return list;
            }

            if (matchIndices.Count != expectedMatches) {
                PluginLogger.LogWarning($"[HealthManagerPatch][{methodName}][Transpiler] Found {matchIndices.Count} Mathf.Max -> stfld HealthManager.hp patterns (expected {expectedMatches}). Hooking all matches.");
            }

            LocalBuilder tmpNewHp = il.DeclareLocal(typeof(int));
            for (int m = matchIndices.Count - 1; m >= 0; m--) {
                int idx = matchIndices[m];
                CodeInstruction storeInstruction = list[idx];
                CodeInstruction stloc = new CodeInstruction(OpCodes.Stloc, tmpNewHp);
                stloc.labels.AddRange(storeInstruction.labels);
                storeInstruction.labels.Clear();
                stloc.blocks.AddRange(storeInstruction.blocks);
                storeInstruction.blocks.Clear();

                list.InsertRange(idx, new[] {
                    stloc,
                    new CodeInstruction(OpCodes.Dup),
                    new CodeInstruction(OpCodes.Ldloc, tmpNewHp),
                    new CodeInstruction(OpCodes.Call, recordHpWriteMethod),
                });
            }

            succeeded = true;
            PluginLogger.LogInfo($"[HealthManagerPatch][{methodName}][Transpiler] Installed {matchIndices.Count} actual-damage observation hook(s).");
            return list;
        }

        private static void CleanupDamageCall(HealthManager instance, DamageCallState state) {
            if (state == null) {
                return;
            }
            if (state.Pushed) {
                Stack<DamageCallState> stack = GetActiveDamageStack();
                if (stack.Count > 0 && ReferenceEquals(stack.Peek(), state)) {
                    stack.Pop();
                } else if (stack.Count > 0) {
                    PluginLogger.LogWarning($"[HealthManagerPatch][CleanupDamageCall] Stack mismatch on enemy={instance?.gameObject?.name}. Unwinding until matching state.");
                    while (stack.Count > 0) {
                        DamageCallState popped = stack.Pop();
                        if (ReferenceEquals(popped, state)) {
                            break;
                        }
                    }
                }
                state.Pushed = false;
            }
            if (state.Active && !state.Completed) {
                instance?.GetComponent<IHealthBarOwner>()?.Dispatcher.Cancel(state.DispatcherHandle);
                state.Completed = true;
            }
        }
        #endregion

        #region Damage Patches
        [HarmonyPatch("TakeDamage")]
        [HarmonyPrefix]
        public static void HealthManager_TakeDamage_Prefix(HitInstance hitInstance, HealthManager __instance, ref DamageCallState __state) {
            __state = new DamageCallState();
            PluginLogger.LogDebug($"[HealthManagerPatch][TakeDamagePrefix] enemy={__instance.gameObject.name} hp={__instance.hp} tag={__instance.gameObject.tag} displayName={LocalisedName(__instance)}");
            if (IsImmune(__instance, hitInstance)) {
                PluginLogger.LogInfo($"[HealthManagerPatch][TakeDamagePrefix] Enemy is immune to this hit, skipping DamageEvent enqueue. enemy={__instance.gameObject.name} hp={__instance.hp} tag={__instance.gameObject.tag} displayName={LocalisedName(__instance)}");
                return;
            }
            int? handle = __instance.GetComponent<IHealthBarOwner>()?.Dispatcher.Enqueue<DamageEventArgs>();
            PluginLogger.LogInfo($"[HealthManagerPatch][TakeDamagePrefix] Enqueuing DamageEvent for enemy={__instance.gameObject.name} hpBefore={__instance.hp} handle={handle}");
            __state.DispatcherHandle = handle ?? -1;
            __state.Active = true;
            GetActiveDamageStack().Push(__state);
            __state.Pushed = true;
        }

        [HarmonyPatch("TakeDamage")]
        [HarmonyTranspiler]
        [HarmonyPriority(Priority.Last)]
        public static IEnumerable<CodeInstruction> HealthManager_TakeDamage_Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il) {
            return InsertActualDamageHooks(instructions, il, expectedMatches: 2, methodName: "TakeDamage", out takeDamageTranspilerReady);
        }

        [HarmonyPatch("TakeDamage")]
        [HarmonyPostfix]
        public static void HealthManager_TakeDamage_Postfix(HitInstance hitInstance, HealthManager __instance, ref DamageCallState __state, bool __runOriginal) {
            if (__state == null || !__state.Active) {
                return;
            }
            __state.Completed = true;
            if (!__runOriginal) {
                __instance.GetComponent<IHealthBarOwner>()?.Dispatcher.Cancel(__state.DispatcherHandle);
                return;
            }

            int damage;
            if (takeDamageTranspilerReady) {
                if (!__state.ActualDamage.HasValue) {
                    PluginLogger.LogInfo($"[HealthManagerPatch][TakeDamage] No HP write observed (early return), canceling DamageEvent. enemy={__instance.gameObject.name} hp={__instance.hp}");
                    __instance.GetComponent<IHealthBarOwner>()?.Dispatcher.Cancel(__state.DispatcherHandle);
                    return;
                }
                damage = __state.ActualDamage.Value;
            } else {
                // Fallback if the transpiler could not hook TakeDamage (e.g. after a game update).
                damage = Mathf.RoundToInt((float)hitInstance.DamageDealt * hitInstance.Multiplier);
            }

            DamageTextSpawnUtils.SpawnDamageText(__instance, damage, hitInstance.CriticalHit, hitInstance.NailElement);
            __instance.GetComponent<IHealthBarOwner>()?.Dispatcher.Submit(__state.DispatcherHandle, new DamageEventArgs(damage));
            __instance.GetComponent<IHealthBarOwner>()?.CheckHP();
            PluginLogger.LogInfo($"[HealthManagerPatch][TakeDamage] enemy={__instance.gameObject.name} damage={damage} hpAfter={__instance.hp} isDead={__instance.isDead} nailElement={hitInstance.NailElement}");
        }

        [HarmonyPatch("TakeDamage")]
        [HarmonyFinalizer]
        public static void HealthManager_TakeDamage_Finalizer(HealthManager __instance, ref DamageCallState __state) {
            CleanupDamageCall(__instance, __state);
        }


        [HarmonyPatch("ApplyExtraDamage", new[] { typeof(HitInstance) })]
        [HarmonyPrefix]
        public static void ApplyExtraDamage1_Pre(HealthManager __instance, HitInstance hitInstance, ref DamageCallState __state) {
            __state = new DamageCallState();
            int? handle = __instance.GetComponent<IHealthBarOwner>()?.Dispatcher.Enqueue<DamageEventArgs>();
            __state.DispatcherHandle = handle ?? -1;
            __state.Active = true;
            GetActiveDamageStack().Push(__state);
            __state.Pushed = true;
        }

        [HarmonyPatch("ApplyExtraDamage", new[] { typeof(HitInstance) })]
        [HarmonyTranspiler]
        [HarmonyPriority(Priority.Last)]
        public static IEnumerable<CodeInstruction> ApplyExtraDamage1_Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il) {
            return InsertActualDamageHooks(instructions, il, expectedMatches: 1, methodName: "ApplyExtraDamage(HitInstance)", out applyExtraDamage1TranspilerReady);
        }

        [HarmonyPatch("ApplyExtraDamage", new[] { typeof(HitInstance) })]
        [HarmonyPostfix]
        public static void ApplyExtraDamage1_Post(HealthManager __instance, HitInstance hitInstance, ref DamageCallState __state, bool __runOriginal) {
            if (__state == null || !__state.Active) {
                return;
            }
            __state.Completed = true;
            if (!__runOriginal) {
                __instance.GetComponent<IHealthBarOwner>()?.Dispatcher.Cancel(__state.DispatcherHandle);
                return;
            }

            int damage;
            if (applyExtraDamage1TranspilerReady) {
                if (!__state.ActualDamage.HasValue) {
                    __instance.GetComponent<IHealthBarOwner>()?.Dispatcher.Cancel(__state.DispatcherHandle);
                    return;
                }
                damage = __state.ActualDamage.Value;
            } else {
                damage = hitInstance.DamageDealt;
            }

            PluginLogger.LogInfo($"[HealthManagerPatch][ApplyExtraDamageHitInstance] enemy={__instance.gameObject.name} damage={damage} hpAfter={__instance.hp} nailElement={hitInstance.NailElement}");
            DamageTextSpawnUtils.SpawnDamageText(__instance, damage, false, hitInstance.NailElement);
            __instance.GetComponent<IHealthBarOwner>()?.Dispatcher.Submit(__state.DispatcherHandle, new DamageEventArgs(damage));
        }

        [HarmonyPatch("ApplyExtraDamage", new[] { typeof(HitInstance) })]
        [HarmonyFinalizer]
        public static void ApplyExtraDamage1_Finalizer(HealthManager __instance, ref DamageCallState __state) {
            CleanupDamageCall(__instance, __state);
        }


        [HarmonyPatch("ApplyExtraDamage", new[] { typeof(int) })]
        [HarmonyPostfix]
        public static void ApplyExtraDamage2(HealthManager __instance, int damageAmount) {
            int damage = damageAmount;
            PluginLogger.LogInfo($"[HealthManagerPatch][ApplyExtraDamageInt] enemy={__instance.gameObject.name} damage={damage} hpAfter={__instance.hp}");
            DamageTextSpawnUtils.SpawnDamageText(__instance, damage, false);
            __instance.GetComponent<IHealthBarOwner>()?.Dispatcher.EnqueueReady(new DamageEventArgs(damage));
        }

        //TODO stun damage? -> take damage!

        #endregion


    }
}
