using System;
using ColossalFramework;
using UnityEngine;

namespace PoliticsMod
{
    public static class CapitalPrograms
    {
        public static bool FinishProgram(CapitalProgramInstance program)
        {
            var st = PoliticsState.Instance;
            if (st == null || program == null ||
                st.ActiveCapitalPrograms == null ||
                program.IsFinanciallySettled ||
                !st.ActiveCapitalPrograms.Contains(program))
                return false;

            if (!st.HasBudgetBaseline)
            {
                st.LastBudgetSurplus = ElectionEngine.GetCurrentWeeklyBalance();
                st.HasBudgetBaseline = true;
            }

            long settlement = program.RemainingBudget;
            if (settlement > 0 && st.LastBudgetSurplus > long.MaxValue - settlement)
                st.LastBudgetSurplus = long.MaxValue;
            else if (settlement < 0 && st.LastBudgetSurplus < long.MinValue - settlement)
                st.LastBudgetSurplus = long.MinValue;
            else
                st.LastBudgetSurplus += settlement;

            program.IsFinanciallySettled = true;
            program.DaysRemaining = 0f;
            if (InfraTrackerUI.Instance != null)
                InfraTrackerUI.Instance.IsDirty = true;

            string settlementMagnitude = settlement == long.MinValue
                ? "9,223,372,036,854,775,808"
                : Math.Abs(settlement).ToString("N0");
            string result = settlement >= 0
                ? $"₡{settlementMagnitude} remaining added to the weekly base."
                : $"₡{settlementMagnitude} overspend deducted from the weekly base.";
            ElectionEngine.ShowToast(
                $"Capital program '{program.Title}' finished. {result}");
            ElectionArchive.RecordParliamentEvent(
                "Capital program completed: " + (program.Title ?? "Capital program") +
                " (" + (settlement >= 0 ? "₡" : "-₡") +
                settlementMagnitude + " settlement)");
            return true;
        }

        /// <summary>
        /// Registers a broken promise to the PM/governing coalition parties.
        /// </summary>
        public static void AddBrokenPromise(int amount = 1)
        {
            var st = PoliticsState.Instance;
            if (st == null || st.BrokenPromises == null) return;

            if (st.CoalitionPartyIds != null && st.CoalitionPartyIds.Count > 0)
            {
                for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
                {
                    int pId = st.CoalitionPartyIds[i];
                    if (pId >= 0 && pId < st.BrokenPromises.Length)
                        st.BrokenPromises[pId] += amount;
                }
            }
            else if (st.SelectedCampaignPartyId >= 0 && st.SelectedCampaignPartyId < st.BrokenPromises.Length)
            {
                st.BrokenPromises[st.SelectedCampaignPartyId] += amount;
            }
        }

        /// <summary>
        /// Registers standard infrastructure construction spending and validates parliamentary approval.
        /// Pedestrian/bike paths can draw funds from ANY currently active capital program.
        /// </summary>
        public static void RegisterSpending(ItemClass itemClass, long cost)
        {
            if (itemClass == null || cost <= 0) return;

            var st = PoliticsState.Instance;
            bool isPath = IsPathAsset(itemClass);
            bool isRoad = itemClass.m_service == ItemClass.Service.Road;
            bool isGeneralRoad = isRoad &&
                !IsHighwayAsset(itemClass);

            // Check if player has any capital programs at all
            if (st?.ActiveCapitalPrograms == null || st.ActiveCapitalPrograms.Count == 0)
            {
                TriggerUnauthorizedSpending(ClassifyAsset(itemClass), cost,
                    GetAssetDisplayName(itemClass));
                return;
            }

            InfraPortfolioType portfolioType = InfraPortfolioType.None;
            bool anyPortfolio = isPath || isGeneralRoad;
            if (!anyPortfolio)
            {
                portfolioType = ClassifyAsset(itemClass);
                if (portfolioType == InfraPortfolioType.None) return;
            }

            CapitalProgramInstance programToUse = null;
            long highestRemainingBudget = long.MinValue;
            for (int i = 0; i < st.ActiveCapitalPrograms.Count; i++)
            {
                CapitalProgramInstance program = st.ActiveCapitalPrograms[i];
                if (program == null || !program.IsActive)
                    continue;

                bool eligible;
                if (program.Portfolio == InfraPortfolioType.MasterExpansion)
                {
                    eligible = isRoad || IsMasterExpansionUtilityAsset(itemClass);
                }
                else if (isPath || isGeneralRoad)
                {
                    eligible = true;
                }
                else
                {
                    eligible = IsPortfolioMatch(program.Portfolio, portfolioType);
                }
                if (!eligible)
                    continue;

                long remainingBudget = program.RemainingBudget;
                if (programToUse == null ||
                    remainingBudget > highestRemainingBudget)
                {
                    programToUse = program;
                    highestRemainingBudget = remainingBudget;
                }
            }

            if (programToUse == null)
            {
                if (isPath)
                    TriggerUnauthorizedSpending(InfraPortfolioType.None, cost,
                        "Pedestrian/Bike Path");
                else
                    TriggerUnauthorizedSpending(ClassifyAsset(itemClass), cost,
                        GetAssetDisplayName(itemClass));
                return;
            }

            programToUse.SpentAmount += cost;

            // Check if this spending triggers or escalates an overbudget state
            CheckBudgetExceeded(programToUse);

            if (InfraTrackerUI.Instance != null)
            {
                InfraTrackerUI.Instance.IsDirty = true;
            }
        }

        /// <summary>
        /// Registers terrain modification / terraforming costs.
        /// Terraforming can now draw funds from ANY active capital program.
        /// </summary>
        public static void RegisterTerraforming(long cost)
        {
            if (cost <= 0) return;

            var st = PoliticsState.Instance;

            // If no active capital programs exist at all, flag unauthorized spending
            if (st?.ActiveCapitalPrograms == null || st.ActiveCapitalPrograms.Count == 0)
            {
                TriggerUnauthorizedSpending(InfraPortfolioType.None, cost, "Terraforming");
                return;
            }

            // TERRAFORMING: Any active capital program can absorb terrain modification costs!
            CapitalProgramInstance programToUse = null;
            long highestRemainingBudget = long.MinValue;
            for (int i = 0; i < st.ActiveCapitalPrograms.Count; i++)
            {
                CapitalProgramInstance program = st.ActiveCapitalPrograms[i];
                if (program == null || !program.IsActive) continue;

                long remainingBudget = program.RemainingBudget;
                if (programToUse == null ||
                    remainingBudget > highestRemainingBudget)
                {
                    programToUse = program;
                    highestRemainingBudget = remainingBudget;
                }
            }

            if (programToUse == null)
            {
                TriggerUnauthorizedSpending(InfraPortfolioType.None, cost, "Terraforming");
                return;
            }

            programToUse.SpentAmount += cost;

            CheckBudgetExceeded(programToUse);

            if (InfraTrackerUI.Instance != null)
            {
                InfraTrackerUI.Instance.IsDirty = true;
            }
        }

        /// <summary>
        /// Detects if an asset is a pedestrian, park, bicycle, or trail path.
        /// </summary>
                /// <summary>
        /// Detects if an asset is a pedestrian, park, bicycle, or trail path.
        /// </summary>
        public static bool IsPathAsset(ItemClass itemClass)
        {
            if (itemClass == null) return false;

            // 1. Safe classification check: Beautification service assets that act as pedestrian trails
            if (itemClass.m_service == ItemClass.Service.Beautification)
            {
                // In C:S, beautification networks (like gravel paths, paved paths, park paths) 
                // use m_level == None or m_subService == None, but are categorized as networks rather than buildings.
                string beautificationName = itemClass.name ?? "";
                if (beautificationName.IndexOf("path",
                        StringComparison.OrdinalIgnoreCase) >= 0 ||
                    beautificationName.IndexOf("pedestrian",
                        StringComparison.OrdinalIgnoreCase) >= 0 ||
                    beautificationName.IndexOf("walkway",
                        StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            // 2. Name & description keyword fallback for DLC paths and custom Steam Workshop assets
            string name = itemClass.name ?? "";
            if (name.IndexOf("Path", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Pedestrian", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Walkway", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Trail", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Bicycle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Bike", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return false;
        }


        /// <summary>
        /// Handles unauthorized player expenditures by punishing with a broken promise
        /// and sending a visual warning notification in the game.
        /// </summary>
        private static void TriggerUnauthorizedSpending(InfraPortfolioType portfolio, long cost, string customName = null)
        {
            AddBrokenPromise(1);
            string name = customName ?? (portfolio == InfraPortfolioType.None ? "Infrastructure" : Enum.GetName(typeof(InfraPortfolioType), portfolio));
            ElectionEngine.ShowToast($"WARNING: Spending ₡{cost:N0} on {name} without Parliamentary approval! +1 Broken Promise.");
            PoliticsUserMod.Log($"[PoliticsMod] Unauthorized Spending! Spent ₡{cost:N0} on {name} with no matching active program. +1 Broken Promise.");
        }

        /// <summary>
        /// Reports the initial overbudget breach. Continued overruns are checked
        /// by the daily capital-program update rather than on every cost event.
        /// </summary>
        private static void CheckBudgetExceeded(CapitalProgramInstance program)
        {
            if (program.SpentAmount > program.AuthorizedBudget &&
                !program.HasTriggeredOverbudget)
            {
                program.HasTriggeredOverbudget = true;
                program.LastOverbudgetCost = program.SpentAmount;
                AddBrokenPromise(1);
                ElectionEngine.ShowToast($"BUDGET BREACH: {program.Title} went over budget! +1 Broken Promise.");
            }
        }

        private static bool IsPortfolioMatch(InfraPortfolioType programPortfolio, InfraPortfolioType assetPortfolio)
        {
            if (programPortfolio == assetPortfolio) return true;

            return false;
        }

        private static bool IsMasterExpansionUtilityAsset(ItemClass itemClass)
        {
            if (itemClass == null) return false;
            string assetName = itemClass.name ?? "";
            return assetName.IndexOf("electricity wire",
                       StringComparison.OrdinalIgnoreCase) >= 0 ||
                   assetName.IndexOf("water pipe",
                       StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsHighwayAsset(ItemClass itemClass)
        {
            string name = itemClass.name ?? "";
            return name.IndexOf("highway", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("motorway", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("freeway", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("interchange", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("toll road", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("tollroad", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string GetAssetDisplayName(ItemClass itemClass)
        {
            string assetName = itemClass.name;
            if (string.IsNullOrEmpty(assetName)) assetName = itemClass.ToString();
            return assetName + " (" + itemClass.m_service + ")";
        }

        public static InfraPortfolioType ClassifyAsset(ItemClass itemClass)
        {
            if (itemClass == null) return InfraPortfolioType.None;

            string assetName = itemClass.name ?? "";
            if (IsPostalServiceAsset(assetName))
                return InfraPortfolioType.CampusAndIndustries;

            var service = itemClass.m_service;

            switch (service)
            {
                case ItemClass.Service.Road:
                    return InfraPortfolioType.HighwaysAndInterchanges;

                case ItemClass.Service.Water:
                    return InfraPortfolioType.WaterAndSewage;

                case ItemClass.Service.Electricity:
                    return InfraPortfolioType.Electricity;

                case ItemClass.Service.Education:
                    return InfraPortfolioType.Education;
                    
                case ItemClass.Service.PoliceDepartment:
                case ItemClass.Service.FireDepartment:
                case ItemClass.Service.HealthCare:
                case ItemClass.Service.Garbage:
                case ItemClass.Service.Disaster:
                    return InfraPortfolioType.CivicServices;

                case ItemClass.Service.PublicTransport:
                    return InfraPortfolioType.PublicTransit;

                case ItemClass.Service.PlayerIndustry:
                case ItemClass.Service.PlayerEducation:
                    return InfraPortfolioType.CampusAndIndustries;

                case ItemClass.Service.Beautification:
                case ItemClass.Service.Monument:
                case ItemClass.Service.Tourism:
                    return InfraPortfolioType.ParksAndMonuments;

                default:
                    return InfraPortfolioType.None;
            }
        }

        private static bool IsPostalServiceAsset(string assetName)
        {
            return assetName.IndexOf("post office",
                       StringComparison.OrdinalIgnoreCase) >= 0 ||
                   assetName.IndexOf("postoffice",
                       StringComparison.OrdinalIgnoreCase) >= 0 ||
                   assetName.IndexOf("post sorting",
                       StringComparison.OrdinalIgnoreCase) >= 0 ||
                   assetName.IndexOf("postsorting",
                       StringComparison.OrdinalIgnoreCase) >= 0 ||
                   assetName.IndexOf("postal sorting",
                       StringComparison.OrdinalIgnoreCase) >= 0 ||
                   assetName.IndexOf("postalsorting",
                       StringComparison.OrdinalIgnoreCase) >= 0;
        }
        
        public static string GetDefaultBillName(InfraPortfolioType portfolio, int billNumber)
        {
            return $"Bill C-{billNumber}";
        }
    }
}
