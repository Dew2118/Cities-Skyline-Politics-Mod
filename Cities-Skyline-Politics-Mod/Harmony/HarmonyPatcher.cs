using System;
using System.Reflection;
using ColossalFramework;
using ColossalFramework.UI;
using HarmonyLib;
using UnityEngine;

namespace PoliticsMod
{
    // ========================================================================
    //  HARMONY PATCHER - tints buildings natively when overlay is active.
    // ========================================================================
    public static class HarmonyPatcher
    {
        private const string HarmonyId = "com.shadijih.politicsmod";
        private static bool _patched = false;

        public static bool IsPatched { get { return _patched; } }

        public static void PatchAll()
        {
            if (_patched) return;
            try
            {
                var harmony = new Harmony(HarmonyId);

                // This single line finds ALL classes with a [HarmonyPatch] attribute
                // in your project and applies them. This includes the new spending patches
                // and the old building color patch.
                harmony.PatchAll(typeof(HarmonyPatcher).Assembly);
                
                // The old manual patch for BuildingAI.GetColor remains unchanged.
                var prefix = typeof(BuildingAI_GetColor_Patch).GetMethod("Prefix", BindingFlags.Public | BindingFlags.Static);
                var hmPrefix = new HarmonyMethod(prefix);
                int count = 0;

                foreach (var t in typeof(BuildingAI).Assembly.GetTypes())
                {
                    if (!typeof(BuildingAI).IsAssignableFrom(t) || t == typeof(BuildingAI) || t.IsAbstract) continue;
                    
                    var method = t.GetMethod("GetColor", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                    if (method == null) continue;

                    try
                    {
                        harmony.Patch(method, hmPrefix);
                        count++;
                    }
                    catch (Exception pe)
                    {
                        PoliticsUserMod.Log("Could not patch " + t.Name + ".GetColor: " + pe.Message);
                    }
                }

                _patched = true;
                PoliticsUserMod.Log($"Harmony patches applied ({count} BuildingAI overrides).");
            }
            catch (Exception e)
            {
                Debug.LogError(Config.LogPrefix + "Harmony patch failed (is CitiesHarmony installed?): " + e);
            }
        }

        public static void UnpatchAll()
        {
            if (!_patched) return;
            try
            {
                var harmony = new Harmony(HarmonyId);
                harmony.UnpatchAll(HarmonyId);
                _patched = false;
                PoliticsUserMod.Log("Harmony patches removed.");
            }
            catch (Exception e)
            {
                Debug.LogError(Config.LogPrefix + "Harmony unpatch failed: " + e);
            }
        }

        public static void RefreshBuildingColors()
        {
            try
            {
                var bm = Singleton<BuildingManager>.instance;
                uint n = bm.m_buildings.m_size;
                for (ushort i = 1; i < n; i++)
                {
                    var b = bm.m_buildings.m_buffer[i];
                    if ((b.m_flags & Building.Flags.Created) == 0 || b.Info == null || b.Info.GetService() != ItemClass.Service.Residential) continue;
                    bm.UpdateBuildingColors(i);
                }
            }
            catch (Exception e) { PoliticsUserMod.Log("RefreshBuildingColors failed: " + e.Message); }
        }

        public static void CycleOverlayAndSync()
        {
            var st = PoliticsState.Instance;
            if (st == null) return;

            OverlayMode prev = st.Overlay;
            st.Overlay = (OverlayMode)(((int)st.Overlay + 1) % 4);

            try
            {
                if (st.Overlay == OverlayMode.Off) ExitInfoView();
                else if (prev == OverlayMode.Off) EnterDensityInfoView();
            }
            catch (Exception e) { PoliticsUserMod.Log("Info view sync failed: " + e.Message); }

            RefreshBuildingColors();
        }

        private static void EnterDensityInfoView()
        {
            var im = InfoManager.instance;
            if (im != null) im.SetCurrentMode(InfoManager.InfoMode.Density, InfoManager.SubInfoMode.Default);
        }

        private static void ExitInfoView()
        {
            var im = InfoManager.instance;
            if (im != null) im.SetCurrentMode(InfoManager.InfoMode.None, InfoManager.SubInfoMode.Default);
        }
    }
}
