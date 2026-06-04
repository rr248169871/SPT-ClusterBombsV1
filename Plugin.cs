using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace ClusterBombsV1
{
    /// <summary>
    /// Cluster Bombs V1 - EFT Mod
    /// When you throw a grenade, it splits into multiple grenades (cluster bomb effect).
    /// Configurable via F12 menu (BepInEx Configuration Manager).
    /// </summary>
    [BepInPlugin(PluginInfo.GUID, PluginInfo.Name, PluginInfo.Version)]
    public class ClusterBombsPlugin : BaseUnityPlugin
    {
        // ============================================================
        // F12 Config Entries
        // ============================================================

        /// <summary>
        /// Number of grenades the original splits into (including the original).
        /// Total grenades = ClusterCount. Set to 1 to disable splitting.
        /// </summary>
        public static ConfigEntry<int> ClusterCount;

        /// <summary>
        /// Maximum random spread angle in degrees for child grenades.
        /// </summary>
        public static ConfigEntry<float> SpreadAngle;

        /// <summary>
        /// Delay in seconds before child grenades spawn after the throw.
        /// 0 = spawn immediately. 0.5 = mid-air burst feel.
        /// </summary>
        public static ConfigEntry<float> SplitDelay;

        /// <summary>
        /// Whether the original grenade still explodes (true) or is consumed (false).
        /// </summary>
        public static ConfigEntry<bool> KeepOriginal;

        /// <summary>
        /// Master toggle for the mod.
        /// </summary>
        public static ConfigEntry<bool> Enabled;

        /// <summary>
        /// Debug logging toggle.
        /// </summary>
        public static ConfigEntry<bool> DebugLogging;

        // ============================================================
        // Static accessors for patches
        // ============================================================
        public static ManualLogSource Log { get; private set; }
        public static Harmony Harmony { get; private set; }

        // ============================================================
        // BepInEx Lifecycle
        // ============================================================

        private void Awake()
        {
            Log = Logger;

            // -- Bind F12 config entries --
            ClusterCount = Config.Bind(
                "💣 集束手雷",
                "1. 分裂数量",
                5,
                new ConfigDescription(
                    "手雷分裂后的总数量（1 = 不分裂，仅原手雷）。\n范围: 1 - 99",
                    new AcceptableValueRange<int>(1, 99)
                )
            );

            SpreadAngle = Config.Bind(
                "💣 集束手雷",
                "2. 散布角度",
                25.0f,
                new ConfigDescription(
                    "子手雷随机散布的最大角度（度）。\n范围: 5 - 90",
                    new AcceptableValueRange<float>(5.0f, 90.0f)
                )
            );

            SplitDelay = Config.Bind(
                "💣 集束手雷",
                "3. 分裂延迟（秒）",
                0.15f,
                new ConfigDescription(
                    "子手雷生成的延迟时间。0 = 立即分裂，0.3+ = 空中爆裂感。\n范围: 0.0 - 2.0",
                    new AcceptableValueRange<float>(0.0f, 2.0f)
                )
            );

            KeepOriginal = Config.Bind(
                "💣 集束手雷",
                "4. 保留原手雷",
                true,
                "开启：原手雷和子手雷一起爆炸。\n关闭：原手雷被消耗，仅子手雷爆炸。"
            );

            Enabled = Config.Bind(
                "💣 集束手雷",
                "5. 启用模组",
                true,
                "总开关。关闭后恢复原版手雷行为。"
            );

            DebugLogging = Config.Bind(
                "💣 集束手雷",
                "6. 调试日志",
                false,
                "开启详细调试日志（可能会刷屏控制台）。"
            );

            // -- Apply Harmony patches --
            if (Enabled.Value)
            {
                ApplyPatches();
            }

            // -- Listen for config changes at runtime --
            Enabled.SettingChanged += (_, _) =>
            {
                if (Enabled.Value)
                    ApplyPatches();
                else
                    UnapplyPatches();
            };

            Logger.LogInfo($"集束手雷 版本{PluginInfo.Version} (GUID: {PluginInfo.GUID} | targets SPT: ~4.0.0) 作者：兔子奶糖 已加载");
        }

        // ============================================================
        // Patch Management
        // ============================================================

        private void ApplyPatches()
        {
            if (Harmony == null)
            {
                Harmony = new Harmony(PluginInfo.GUID);
                try
                {
                    // Discover and apply all patches with [HarmonyPatch] attributes
                    Harmony.PatchAll(typeof(Patches.GrenadeClusterPatch).Assembly);
                    Logger.LogInfo("Harmony patches applied successfully.");
                }
                catch (System.Exception ex)
                {
                    Logger.LogError($"Failed to apply patches: {ex}");
                }
            }
        }

        private void UnapplyPatches()
        {
            if (Harmony != null)
            {
                Harmony.UnpatchSelf();
                Harmony = null;
                Logger.LogInfo("Harmony patches removed. Mod disabled.");
            }
        }

        private void OnDestroy()
        {
            UnapplyPatches();
        }
    }

    /// <summary>
    /// Plugin metadata constants.
    /// </summary>
    public static class PluginInfo
    {
        public const string GUID = "com.rainsun.clusterbombs";
        public const string Name = "Cluster Bombs V1";
        public const string Version = "1.0.0";
    }
}
