using System;
using HarmonyLib;
using ColossalFramework;

namespace PoliticsMod.Patches
{
    /// <summary>
    /// This is the definitive patch to capture all construction spending. It hooks into the
    /// game's wallet at the last possible moment, guaranteeing we get the true final cost
    /// of any asset being built.
    /// </summary>
    [HarmonyPatch(typeof(EconomyManager), "FetchResource", new[] { typeof(EconomyManager.Resource), typeof(int), typeof(ItemClass) })]
    public static class EconomyManager_FetchResource_Patch
    {
        private static bool _loggedTrackingFailure;

        public static void Postfix(int __result, EconomyManager.Resource resource, ItemClass itemClass)
        {
            // We only care about successful, non-zero construction costs.
            if (resource != EconomyManager.Resource.Construction || __result <= 0 || itemClass == null)
            {
                return;
            }

            // Convert from the game's internal cents to whole credits.
            long cost = __result / 100;
            if (cost <= 0) return;

            try
            {
                CapitalPrograms.RegisterSpending(itemClass, cost);
            }
            catch (Exception ex)
            {
                if (_loggedTrackingFailure) return;
                _loggedTrackingFailure = true;
                PoliticsUserMod.LogAlways(
                    "[Capital Programs] Construction spending tracking failed; " +
                    "the building placement was allowed to continue. " +
                    ex.GetType().Name + ": " + ex.Message);
            }
        }
    }
}
