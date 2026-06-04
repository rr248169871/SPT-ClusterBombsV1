using BepInEx.Logging;
using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace ClusterBombsV1.Patches
{
    /// <summary>
    /// Harmony patch that intercepts grenade projectile spawning to create
    /// a "cluster bomb" effect — one grenade splits into multiple.
    /// </summary>
    [HarmonyPatch]
    internal class GrenadeClusterPatch
    {
        // ================================================================
        // State tracking — prevent recursive/infinite splitting
        // ================================================================

        /// <summary>
        /// Set of grenade instance IDs that were created by this mod.
        /// Child grenades should NOT split further.
        /// </summary>
        private static readonly HashSet<int> ChildGrenadeIds = new HashSet<int>();
        private static readonly object Lock = new object();

        /// <summary>
        /// When true, ALL splitting is suppressed. Used to prevent recursive splits
        /// during Instantiate() when Awake() fires before we can mark child IDs.
        /// </summary>
        private static bool SuppressAllSplits = false;

        // ================================================================
        // Cached reflection info for Grenade proper initialization
        // ================================================================

        /// <summary>The EFT.Grenade type, resolved at patch time.</summary>
        private static Type GrenadeType;

        /// <summary>Grenade.Init(GrenadeSettings, string, ThrowWeapItemClass, float, ISharedBallisticsCalculator, bool)</summary>
        private static MethodInfo InitMethod;

        /// <summary>Grenade.StartTimer()</summary>
        private static MethodInfo StartTimerMethod;

        /// <summary>Grenade.SetThrowForce(Vector3)</summary>
        private static MethodInfo SetThrowForceMethod;

        /// <summary>Field on Grenade that stores the ISharedBallisticsCalculator.</summary>
        private static FieldInfo CalculatorField;

        // ================================================================
        // Method discovery
        // ================================================================

        /// <summary>
        /// Dynamically discovers the target method at runtime.
        /// Looks for the grenade projectile's init/spawn method.
        /// </summary>
        private static MethodBase TargetMethod()
        {
            var types = PatchConstants.EftTypes;
            var log = ClusterBombsPlugin.Log;

            // Always dump grenade-related types for diagnostics
            DumpGrenadeTypes(types);

            // ================================================================
            // Strategy 1: Find ThowGrenadePlaceInner (or similar) and look
            // for the best lifecycle/init method on it.
            // ================================================================
            var grenadeMBTypes = types
                .Where(t => t != null && t.IsSubclassOf(typeof(MonoBehaviour)))
                .Where(t => t.Name.IndexOf("Grenade", StringComparison.OrdinalIgnoreCase) >= 0
                         && !t.Name.Contains("Template")
                         && !t.Name.Contains("Class")
                         && !t.Name.Contains("Item"))
                .OrderBy(t => t.Name.Length) // Prefer shorter, more direct names
                .ToList();

            if (grenadeMBTypes.Count > 0)
            {
                // Try lifecycle methods in order of preference
                string[] lifecycleMethods = { "Start", "Awake", "OnEnable" };

                foreach (var grenType in grenadeMBTypes)
                {
                    foreach (var methodName in lifecycleMethods)
                    {
                        var method = AccessTools.Method(grenType, methodName);
                        if (method != null)
                        {
                            log?.LogInfo(
                                $"[ClusterBombs] ✅ Strategy 1 — Patching {grenType.Name}.{methodName}()");
                            LogMethods(grenType); // Log all methods for debugging

                            // Cache key methods for proper child grenade initialization
                            // Use try-catch: caching failures should NOT prevent the patch
                            try
                            {
                                GrenadeType = grenType;

                                // Init has overloads — find by name + 6 params
                                InitMethod = grenType.GetMethods(
                                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                                    .FirstOrDefault(m => m.Name == "Init" && m.GetParameters().Length == 6);

                                // These should be unambiguous, but use same safe pattern
                                StartTimerMethod = grenType.GetMethods(
                                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                                    .FirstOrDefault(m => m.Name == "StartTimer" && m.GetParameters().Length == 0);

                                SetThrowForceMethod = grenType.GetMethods(
                                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                                    .FirstOrDefault(m => m.Name == "SetThrowForce" && m.GetParameters().Length == 1);

                                // Find the calculator field by type name
                                CalculatorField = grenType
                                    .GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                                    .FirstOrDefault(f =>
                                        f.FieldType.Name.IndexOf("Ballistic", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                        f.FieldType.Name.IndexOf("Calculator", StringComparison.OrdinalIgnoreCase) >= 0);

                                log?.LogInfo($"[ClusterBombs] Cached: Init(6p)={InitMethod != null}, " +
                                    $"StartTimer(0p)={StartTimerMethod != null}, " +
                                    $"SetThrowForce(1p)={SetThrowForceMethod != null}, " +
                                    $"CalcField={CalculatorField?.Name ?? "NOT FOUND"}");
                            }
                            catch (Exception cacheEx)
                            {
                                log?.LogWarning(
                                    $"[ClusterBombs] Method caching failed: {cacheEx.Message}. " +
                                    "Child grenades will use basic velocity fallback.");
                            }

                            if (InitMethod == null)
                                log?.LogError("[ClusterBombs] ⚠️ Init(6p) not found! Child grenades won't initialize properly!");
                            if (StartTimerMethod == null)
                                log?.LogError("[ClusterBombs] ⚠️ StartTimer(0p) not found! Child grenades won't have a fuse!");
                            if (CalculatorField == null)
                                log?.LogWarning("[ClusterBombs] ⚠️ BallisticsCalculator field not found! Child grenades may have physics issues.");

                            return method;
                        }
                    }

                    // Fallback: find any declared instance method that looks like init
                    // (not get_/set_, takes 0-2 params, void or doesn't matter)
                    var initMethod = grenType
                        .GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                    BindingFlags.Instance | BindingFlags.DeclaredOnly)
                        .Where(m => !m.Name.StartsWith("get_") && !m.Name.StartsWith("set_"))
                        .OrderBy(m => m.GetParameters().Length) // prefer simpler methods
                        .FirstOrDefault(m =>
                            m.Name.IndexOf("Init", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            m.Name.IndexOf("Setup", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            m.Name.IndexOf("Spawn", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            m.Name.IndexOf("Throw", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            m.Name.IndexOf("Launch", StringComparison.OrdinalIgnoreCase) >= 0);

                    if (initMethod != null)
                    {
                        log?.LogWarning(
                            $"[ClusterBombs] ⚠️ Strategy 1 fallback — Patching {grenType.Name}.{initMethod.Name}() " +
                            $"(not a standard lifecycle method, may or may not work)");
                        LogMethods(grenType);
                        return initMethod;
                    }

                    // Log that we found the type but couldn't find a good method
                    log?.LogWarning(
                        $"[ClusterBombs] Found grenade MB type '{grenType.Name}' but no suitable method. " +
                        $"Methods listed below:");
                    LogMethods(grenType);
                }
            }

            // ================================================================
            // Strategy 2: Search for types with BOTH "Grenade" AND "Throw" in
            // the name (like Player.ThrowGrenadeController or similar).
            // Look for methods with Vector3 params (position/velocity).
            // ================================================================
            var throwGrenadeTypes = types
                .Where(t => t != null)
                .Where(t => t.Name.IndexOf("Grenade", StringComparison.OrdinalIgnoreCase) >= 0
                         || t.Name.IndexOf("ThrowWeap", StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();

            foreach (var type in throwGrenadeTypes)
            {
                foreach (var method in type.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Instance | BindingFlags.Static))
                {
                    if (method.Name.StartsWith("get_") || method.Name.StartsWith("set_"))
                        continue;

                    var parms = method.GetParameters();

                    // Look for methods that take position + direction/velocity (2+ Vector3 params)
                    // OR methods that take a Grenade item + position
                    if (parms.Length >= 2 && parms.Length <= 5 &&
                        parms.Any(p => p.ParameterType == typeof(Vector3)))
                    {
                        log?.LogInfo(
                            $"[ClusterBombs] ✅ Strategy 2 — Patching {type.Name}.{method.Name}() " +
                            $"[{parms.Length} params]");
                        return method;
                    }
                }
            }

            // ================================================================
            // Strategy 3: Find the method that creates/handles projectiles.
            // Look for "Grenade" prefab or factory patterns.
            // ================================================================
            var projectileTypes = types
                .Where(t => t != null && !t.IsAbstract)
                .Where(t => t.Name.IndexOf("Grenade", StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();

            foreach (var type in projectileTypes)
            {
                foreach (var method in type.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Instance | BindingFlags.Static))
                {
                    if (method.Name.StartsWith("get_") || method.Name.StartsWith("set_"))
                        continue;

                    // Pick any reasonable-looking method (not too many params)
                    var parms = method.GetParameters();
                    if (parms.Length >= 1 && parms.Length <= 4 &&
                        !method.Name.Contains("ToString") &&
                        !method.Name.Contains("Equals") &&
                        !method.Name.Contains("GetHash") &&
                        !method.Name.Contains("GetType"))
                    {
                        log?.LogWarning(
                            $"[ClusterBombs] ⚠️ Strategy 3 — Last resort: Patching {type.Name}.{method.Name}() " +
                            $"[{parms.Length} params]. This may target the wrong method!");
                        return method;
                    }
                }
            }

            // Dead end
            log?.LogError("[ClusterBombs] ❌ All strategies failed! Dumping full diagnostic info:");
            DumpGrenadeTypes(types);
            DumpFullSearch(types);

            throw new InvalidOperationException(
                "[ClusterBombs] Unable to find grenade spawn method. " +
                "Check BepInEx console for diagnostic info (enable Debug Logging)."
            );
        }

        /// <summary>
        /// Logs all methods of a type for debugging.
        /// </summary>
        private static void LogMethods(Type type)
        {
            var log = ClusterBombsPlugin.Log;
            if (log == null || type == null) return;

            var methods = type.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.DeclaredOnly);

            log.LogInfo($"[ClusterBombs]   Methods of {type.Name} ({methods.Length} total):");
            foreach (var m in methods.Take(30))
            {
                var parms = string.Join(", ",
                    m.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}"));
                log.LogInfo($"      {m.ReturnType.Name} {m.Name}({parms})");
            }
            if (methods.Length > 30)
                log.LogInfo($"      ... and {methods.Length - 30} more methods.");
        }

        /// <summary>
        /// Logs all grenade-related types for diagnostics.
        /// </summary>
        private static void DumpGrenadeTypes(IEnumerable<Type> types)
        {
            var log = ClusterBombsPlugin.Log;
            if (log == null) return;

            var grenadeTypes = types
                .Where(t => t != null &&
                    t.Name.IndexOf("Grenade", StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();

            log.LogInfo($"[ClusterBombs] === {grenadeTypes.Count} grenade-related types found ===");
            foreach (var t in grenadeTypes)
            {
                bool isMB = t.IsSubclassOf(typeof(MonoBehaviour));
                log.LogInfo($"  - {t.FullName} (MB:{isMB}, Abstract:{t.IsAbstract})");

                // Always log method count, list methods when debugging
                var methods = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                log.LogInfo($"      {methods.Length} declared methods");

                if (ClusterBombsPlugin.DebugLogging.Value)
                {
                    foreach (var m in methods.Take(40))
                    {
                        var parms = string.Join(", ",
                            m.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}"));
                        log.LogInfo($"      {m.ReturnType.Name} {m.Name}({parms})");
                    }
                    if (methods.Length > 40)
                        log.LogInfo($"      ... and {methods.Length - 40} more.");
                }
            }

            var throwTypes = types
                .Where(t => t != null &&
                    (t.Name.IndexOf("Throw", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     t.Name.IndexOf("Fuse", StringComparison.OrdinalIgnoreCase) >= 0))
                .ToList();
            if (throwTypes.Count > 0)
            {
                log.LogInfo($"[ClusterBombs] === {throwTypes.Count} throw/fuse-related types ===");
                foreach (var t in throwTypes.Take(20))
                    log.LogInfo($"  - {t.FullName} (MB:{t.IsSubclassOf(typeof(MonoBehaviour))})");
                if (throwTypes.Count > 20)
                    log.LogInfo($"  ... and {throwTypes.Count - 20} more.");
            }
        }

        /// <summary>
        /// Last-resort diagnostic: dump types with "Projectile", "Ballistic", "Shell" etc.
        /// </summary>
        private static void DumpFullSearch(IEnumerable<Type> types)
        {
            var log = ClusterBombsPlugin.Log;
            if (log == null) return;

            var keywords = new[] { "Projectile", "Ballistic", "Shell", "Mine", "Explosive",
                                   "Smoke", "Stun", "Flash", "Frag", "M67", "F1", "RGD", "VOG" };
            foreach (var kw in keywords)
            {
                var matches = types
                    .Where(t => t != null && t.Name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    .ToList();
                if (matches.Count > 0)
                {
                    log.LogInfo($"[ClusterBombs] '{kw}' → {matches.Count} types: " +
                        string.Join(", ", matches.Take(10).Select(t => t.Name)));
                }
            }
        }

        // ================================================================
        // Harmony Prefix — mark original grenade
        // ================================================================

        /// <summary>
        /// Prefix on the grenade init method.
        /// Marks grenade as "seen" so the postfix knows it's a new original.
        /// </summary>
        private static bool Prefix(object __instance)
        {
            // Fast-path: if splitting is globally suppressed (during Instantiate), skip
            if (SuppressAllSplits)
                return true;

            if (!ClusterBombsPlugin.Enabled.Value)
                return true; // Run original method

            int instanceId = ((UnityEngine.Object)__instance).GetInstanceID();

            lock (Lock)
            {
                // If this is a child grenade, let it initialize normally (no further splitting)
                if (ChildGrenadeIds.Contains(instanceId))
                {
                    ChildGrenadeIds.Remove(instanceId);
                    return true;
                }
            }

            // Original grenade — allow the init method to run
            return true;
        }

        // ================================================================
        // Harmony Postfix — spawn cluster grenades
        // ================================================================

        private static void Postfix(object __instance)
        {
            // Fast-path: skip if splitting is globally suppressed
            if (SuppressAllSplits)
                return;

            if (!ClusterBombsPlugin.Enabled.Value)
                return;

            int clusterCount = ClusterBombsPlugin.ClusterCount.Value;
            if (clusterCount <= 1) return;

            int instanceId = ((UnityEngine.Object)__instance).GetInstanceID();

            lock (Lock)
            {
                // Skip if child grenade
                if (ChildGrenadeIds.Contains(instanceId))
                {
                    ChildGrenadeIds.Remove(instanceId);
                    return;
                }
            }

            // Start the cluster spawn coroutine on the MonoBehaviour
            var mb = __instance as MonoBehaviour;
            if (mb != null && mb.gameObject.activeInHierarchy)
            {
                mb.StartCoroutine(SpawnClusterGrenades(__instance));
            }
        }

        // ================================================================
        // Cluster Grenade Spawning
        // ================================================================

        /// <summary>
        /// Spawns the cluster child grenades around the original.
        /// Waits for SplitDelay seconds before spawning for a mid-air burst effect.
        /// </summary>
        private static IEnumerator SpawnClusterGrenades(object originalGrenade)
        {
            // Capture the original grenade component immediately
            var originalMB = originalGrenade as MonoBehaviour;
            if (originalMB == null)
            {
                ClusterBombsPlugin.Log?.LogWarning(
                    "[ClusterBombs] Original grenade is not a MonoBehaviour — cannot spawn children.");
                yield break;
            }

            // Get the Grenade component (might be the same as originalMB or a sibling)
            object grenadeComp = originalGrenade;
            if (GrenadeType != null && GrenadeType != originalMB.GetType())
            {
                grenadeComp = originalMB.GetComponent(GrenadeType);
            }

            // Wait for split delay
            float delay = ClusterBombsPlugin.SplitDelay.Value;
            if (delay > 0f)
            {
                yield return new WaitForSeconds(delay);
            }

            int childCount = ClusterBombsPlugin.ClusterCount.Value;
            bool keepOriginal = ClusterBombsPlugin.KeepOriginal.Value;
            float spreadAngle = ClusterBombsPlugin.SpreadAngle.Value;

            int spawnCount = keepOriginal ? childCount - 1 : childCount;
            if (spawnCount <= 0) yield break;

            ClusterBombsPlugin.Log?.LogDebug(
                $"[ClusterBombs] Spawning {spawnCount} child grenades (keepOriginal={keepOriginal}, spread={spreadAngle}°)");

            // Bail out if original was destroyed during the delay
            if (originalMB == null || originalMB.gameObject == null)
                yield break;

            Vector3 position = originalMB.transform.position;
            Rigidbody originalRb = originalMB.GetComponent<Rigidbody>();
            Vector3 baseVelocity = originalRb != null ? originalRb.velocity : Vector3.zero;

            // Spawn child grenades — pass grenadeComp for Init params reading
            for (int i = 0; i < spawnCount; i++)
            {
                Vector3 spreadVelocity = ComputeSpreadVelocity(baseVelocity, spreadAngle);
                SpawnChildGrenade(
                    grenadeComp ?? originalGrenade, originalMB,
                    position, spreadVelocity, i);
            }

            // Destroy original if not keeping it
            if (!keepOriginal && originalMB != null && originalMB.gameObject != null)
            {
                try
                {
                    UnityEngine.Object.Destroy(originalMB.gameObject);
                    ClusterBombsPlugin.Log?.LogDebug(
                        "[ClusterBombs] Original grenade destroyed (KeepOriginal=false)");
                }
                catch (Exception ex)
                {
                    ClusterBombsPlugin.Log?.LogWarning(
                        $"[ClusterBombs] Could not destroy original grenade: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Computes a spread velocity by randomly offsetting the base velocity direction.
        /// </summary>
        private static Vector3 ComputeSpreadVelocity(Vector3 baseVelocity, float maxSpreadDegrees)
        {
            if (baseVelocity.magnitude < 0.01f)
            {
                // Grenade is stationary (dropped?) — spread radially from position
                float speed = UnityEngine.Random.Range(1.5f, 4f);
                return UnityEngine.Random.onUnitSphere * speed;
            }

            float spreadRad = maxSpreadDegrees * Mathf.Deg2Rad;

            // Random angles within spread cone
            float yawOffset = UnityEngine.Random.Range(-spreadRad, spreadRad);
            float pitchOffset = UnityEngine.Random.Range(-spreadRad * 0.6f, spreadRad * 0.6f);

            // Rotate the base velocity direction
            Quaternion yawRot = Quaternion.AngleAxis(yawOffset * Mathf.Rad2Deg, Vector3.up);
            Quaternion pitchRot = Quaternion.AngleAxis(pitchOffset * Mathf.Rad2Deg, Vector3.right);

            Vector3 direction = yawRot * pitchRot * baseVelocity.normalized;

            // Slight random speed variation (±15%)
            float speedVariation = UnityEngine.Random.Range(0.85f, 1.15f);

            return direction * (baseVelocity.magnitude * speedVariation);
        }

        /// <summary>
        /// Spawns a single child grenade by cloning the original and properly
        /// initializing it with Init() + SetThrowForce() + StartTimer().
        /// </summary>
        private static void SpawnChildGrenade(
            object originalGrenadeComp, MonoBehaviour originalMB,
            Vector3 position, Vector3 velocity, int index)
        {
            try
            {
                // Slight position offset so grenades don't clip into each other
                Vector3 spawnPos = position + UnityEngine.Random.insideUnitSphere * 0.25f;

                // --- CRITICAL: Suppress splitting during Instantiate ---
                SuppressAllSplits = true;

                // Clone the grenade GameObject
                GameObject childGo = UnityEngine.Object.Instantiate(
                    originalMB.gameObject,
                    spawnPos,
                    originalMB.transform.rotation
                );

                SuppressAllSplits = false;

                // Mark ALL MonoBehaviours on the child as "child" to prevent re-splitting
                lock (Lock)
                {
                    foreach (var comp in childGo.GetComponents<MonoBehaviour>())
                    {
                        if (comp != null)
                            ChildGrenadeIds.Add(comp.GetInstanceID());
                    }
                    ChildGrenadeIds.Add(childGo.GetInstanceID());
                }

                // ============================================================
                // Properly initialize the child grenade
                // ============================================================
                if (GrenadeType != null)
                {
                    var childGrenade = childGo.GetComponent(GrenadeType);
                    if (childGrenade != null)
                    {
                        // 1. Get Init parameters from the original grenade
                        var settings = GetPropertyValue(originalGrenadeComp, "get_GrenadeSettings");
                        var profileId = GetPropertyValue(originalGrenadeComp, "get_ProfileId");
                        var weaponSource = GetPropertyValue(originalGrenadeComp, "get_WeaponSource");
                        var calculator = CalculatorField?.GetValue(originalGrenadeComp);
                        float timeSpent = 0.0f; // Fresh fuse for child grenades
                        bool isBeingPlanted = false;

                        // 2. Call Init() to fully set up the grenade
                        if (InitMethod != null)
                        {
                            InitMethod.Invoke(childGrenade, new[]
                            {
                                settings, profileId, weaponSource,
                                timeSpent, calculator, isBeingPlanted
                            });
                        }

                        // 3. Apply throw force with spread velocity
                        if (SetThrowForceMethod != null)
                        {
                            SetThrowForceMethod.Invoke(childGrenade, new object[] { velocity });
                        }
                        else
                        {
                            // Fallback: apply velocity directly to Rigidbody
                            var childRb = childGo.GetComponent<Rigidbody>();
                            if (childRb != null) childRb.velocity = velocity;
                        }

                        // 4. Start the fuse timer!
                        if (StartTimerMethod != null)
                        {
                            StartTimerMethod.Invoke(childGrenade, null);
                        }

                        if (ClusterBombsPlugin.DebugLogging.Value)
                        {
                            ClusterBombsPlugin.Log?.LogDebug(
                                $"[ClusterBombs] Child #{index} fully initialized: " +
                                $"Init ✓ SetThrow ✓ StartTimer ✓");
                        }
                    }
                    else
                    {
                        ClusterBombsPlugin.Log?.LogWarning(
                            $"[ClusterBombs] Child #{index}: GetComponent<{GrenadeType.Name}> returned null!");
                    }
                }
                else
                {
                    // No Grenade type cached — fallback to basic velocity set
                    ClusterBombsPlugin.Log?.LogWarning(
                        "[ClusterBombs] GrenadeType not cached! Using basic velocity fallback.");
                    var childRb = childGo.GetComponent<Rigidbody>();
                    if (childRb != null)
                    {
                        childRb.velocity = velocity;
                        childRb.angularVelocity = UnityEngine.Random.insideUnitSphere * 3f;
                    }
                }
            }
            catch (Exception ex)
            {
                ClusterBombsPlugin.Log?.LogError(
                    $"[ClusterBombs] Failed to spawn child grenade #{index}: {ex.Message}\n{ex.StackTrace}");
            }
        }

        /// <summary>
        /// Reads a property value by method name using reflection.
        /// </summary>
        private static object GetPropertyValue(object obj, string getterName)
        {
            if (obj == null) return null;
            var method = obj.GetType().GetMethod(getterName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (method != null)
                return method.Invoke(obj, null);
            return null;
        }
    }

    /// <summary>
    /// Provides access to SPT.Reflection.Utils.PatchConstants at runtime.
    /// Uses lazy resolution since the spt-reflection assembly loads at game startup.
    /// </summary>
    internal static class PatchConstants
    {
        public static Type[] EftTypes => _eftTypes.Value;

        private static readonly Lazy<Type[]> _eftTypes = new Lazy<Type[]>(() =>
        {
            try
            {
                // Primary: use spt-reflection's PatchConstants.EftTypes
                var patchConstantsType = Type.GetType(
                    "SPT.Reflection.Utils.PatchConstants, spt-reflection");

                if (patchConstantsType != null)
                {
                    var property = patchConstantsType.GetProperty(
                        "EftTypes",
                        BindingFlags.Public | BindingFlags.Static);

                    if (property != null)
                    {
                        return property.GetValue(null) as Type[] ?? Array.Empty<Type>();
                    }
                }
            }
            catch (Exception ex)
            {
                ClusterBombsPlugin.Log?.LogWarning(
                    $"[ClusterBombs] Failed to resolve SPT.Reflection.Utils.PatchConstants: {ex.Message}");
            }

            // Fallback: load types from Assembly-CSharp directly
            try
            {
                var asmCSharp = AppDomain.CurrentDomain
                    .GetAssemblies()
                    .FirstOrDefault(a => a.GetName().Name == "Assembly-CSharp");

                if (asmCSharp != null)
                {
                    return asmCSharp.GetTypes();
                }
            }
            catch (Exception ex)
            {
                ClusterBombsPlugin.Log?.LogError(
                    $"[ClusterBombs] Failed to load Assembly-CSharp types: {ex.Message}");
            }

            return Array.Empty<Type>();
        });
    }
}
