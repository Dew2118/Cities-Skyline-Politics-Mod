using System;
using UnityEngine;

namespace PoliticsMod
{
    public static class CampaignFinance
    {
        private static int _lastEstimateDayIndex = int.MinValue;
        private static float[] _pollingEstimateCache;
        private static PoliticsState _pollingEstimateCacheState;

        private const float DailyFundingIntervalDays = 1f;
        private const float AiAdReviewIntervalDays = 1f;
        private const float AiBigAdLeadDays = 30f;
        private const float DonationRateScaleDays = 7f;
        private const float AiTermSpendingMultiplier = 1f;
        private const float ElectionReserveTermFraction = 1f / 3f;

        public static void EnsureState()
        {
            var st = PoliticsState.Instance;
            if (st == null) return;

            int count = PartyCountRef.Value;
            bool adStateResized = st.AdMomentum == null || st.AdMomentum.Length != count ||
                st.AdStrengthByTier == null || st.AdStrengthByTier.Length != count * 3 ||
                st.AdDaysRemainingByTier == null || st.AdDaysRemainingByTier.Length != count * 3 ||
                st.AdDurationByTier == null || st.AdDurationByTier.Length != count * 3 ||
                st.AdRampUpDaysByTier == null || st.AdRampUpDaysByTier.Length != count * 3 ||
                st.AdPeakDaysByTier == null || st.AdPeakDaysByTier.Length != count * 3 ||
                st.AdDaysSinceAiredByTier == null || st.AdDaysSinceAiredByTier.Length != count * 3 ||
                st.AdUsesByTier == null || st.AdUsesByTier.Length != count * 3;

            st.CampaignFunds = Resize(st.CampaignFunds, count);
            st.LobbyistFunding = Resize(st.LobbyistFunding, count);
            st.UnionFunding = Resize(st.UnionFunding, count);
            st.MemberFunding = Resize(st.MemberFunding, count);
            st.AdMomentum = Resize(st.AdMomentum, count);
            st.AdStrengthByTier = Resize(st.AdStrengthByTier, count * 3);
            st.AdDaysRemainingByTier = Resize(st.AdDaysRemainingByTier, count * 3);
            st.AdDurationByTier = Resize(st.AdDurationByTier, count * 3);
            st.AdRampUpDaysByTier = Resize(st.AdRampUpDaysByTier, count * 3);
            st.AdPeakDaysByTier = Resize(st.AdPeakDaysByTier, count * 3);
            st.AdDaysSinceAiredByTier = Resize(st.AdDaysSinceAiredByTier, count * 3);
            st.AdUsesByTier = Resize(st.AdUsesByTier, count * 3);
            if (st.ActiveCampaignAds == null)
                st.ActiveCampaignAds = new System.Collections.Generic.List<CampaignAdInstance>();

            bool migratedLegacyAds = MigrateLegacyAds(st);
            if (adStateResized || migratedLegacyAds)
                SyncLegacyAdState(st);

            st.SelectedCampaignPartyId = GetPlayerPartyId();
            if (adStateResized || migratedLegacyAds) RefreshAdInfluence();
        }

        public static int GetPlayerPartyId()
        {
            var st = PoliticsState.Instance;
            int count = PartyCountRef.Value;
            if (st == null || count == 0) return -1;

            if (st.CoalitionPartyIds != null && st.CoalitionPartyIds.Count > 0)
            {
                int lead = st.CoalitionPartyIds[0];
                if (lead >= 0 && lead < count) return lead;
            }

            int bestParty = 0;
            int bestSeats = st.CurrentSeats != null && st.CurrentSeats.Length > 0
                ? st.CurrentSeats[0] : 0;
            for (int i = 1; st.CurrentSeats != null && i < count && i < st.CurrentSeats.Length; i++)
            {
                if (st.CurrentSeats[i] > bestSeats)
                {
                    bestParty = i;
                    bestSeats = st.CurrentSeats[i];
                }
            }
            return bestParty;
        }

        public static void Advance(float dayDelta)
        {
            var st = PoliticsState.Instance;
            if (st == null || dayDelta <= 0f) return;
            EnsureState();

            for (int i = st.ActiveCampaignAds.Count - 1; i >= 0; i--)
            {
                CampaignAdInstance ad = st.ActiveCampaignAds[i];
                ad.DaysRemaining = Mathf.Max(0f, ad.DaysRemaining - dayDelta);
                ad.DaysSinceAired += dayDelta;
                if (ad.DaysRemaining <= 0f)
                {
                    st.ActiveCampaignAds.RemoveAt(i);
                }
            }
            SyncLegacyAdState(st);
            RefreshAdInfluence();

            st.DaysSinceLastFunding += dayDelta;
            st.DaysSinceLastAIAd += dayDelta;

            while (st.DaysSinceLastFunding >= DailyFundingIntervalDays)
            {
                st.DaysSinceLastFunding -= DailyFundingIntervalDays;
                AccrueDailyDonations();
            }

            int aiAdReviewsProcessed = 0;
            while (st.DaysSinceLastAIAd >= AiAdReviewIntervalDays)
            {
                st.DaysSinceLastAIAd -= AiAdReviewIntervalDays;
                RunAiAdCampaigns(aiAdReviewsProcessed);
                aiAdReviewsProcessed++;
            }
        }

        public static long GetAdCost(int tier)
        {
            float baseCost = GetFundingBase();
            float multiplier = tier == 0 ? 1f : tier == 1 ? 3f : 7f;
            return Math.Max(250L, (long)Math.Ceiling(baseCost * multiplier));
        }

        public static bool TryAirAd(int partyId, int tier)
        {
            EnsureState();
            var st = PoliticsState.Instance;
            if (st == null || partyId != GetPlayerPartyId() ||
                partyId < 0 || partyId >= PartyCountRef.Value || tier < 0 || tier > 2)
                return false;

            return TrySpendAd(partyId, tier);
        }

        private static bool TryAirAdForAI(int partyId, int tier)
        {
            if (tier < 0 || tier > 2) return false;
            return TrySpendAd(partyId, tier);
        }

        private static bool TrySpendAd(int partyId, int tier)
        {
            EnsureState();
            var st = PoliticsState.Instance;
            if (st == null || partyId < 0 || partyId >= PartyCountRef.Value) return false;
            long cost = GetAdCost(tier);
            if (st.CampaignFunds[partyId] < cost) return false;

            st.CampaignFunds[partyId] -= cost;
            float impact = GetRandomAdImpact(tier);
            int adIndex = partyId * 3 + tier;
            int partyAdIndex = partyId * 3;

            int tierUses = st.AdUsesByTier[adIndex];
            int totalPartyUses = 0;
            for (int adTier = 0; adTier < 3; adTier++)
                totalPartyUses += st.AdUsesByTier[partyAdIndex + adTier];

            st.AdUsesByTier[adIndex]++;

            float diminishingReturns = GetAdDiminishingReturns(tier, tierUses,
                totalPartyUses);

            float rampUpDays = GetRandomAdPeakTime(tier);
            float declineDays = GetRandomAdDeclineDays(tier);
            float peakFraction = UnityEngine.Random.Range(0.12f, 0.22f);
            float peakDays = (rampUpDays + declineDays) * peakFraction / (1f - peakFraction);
            float durationDays = rampUpDays + peakDays + declineDays;
            st.ActiveCampaignAds.Add(new CampaignAdInstance
            {
                PartyId = partyId,
                Tier = tier,
                Strength = impact * diminishingReturns,
                DaysRemaining = durationDays,
                DurationDays = durationDays,
                RampUpDays = rampUpDays,
                PeakDays = peakDays,
                DaysSinceAired = 0f
            });

            SyncLegacyAdState(st);
            RefreshAdInfluence();
            _lastEstimateDayIndex = int.MinValue;
            _pollingEstimateCache = null;
            return true;
        }

        public static float GetDaysUntilExpectedElection()
        {
            var st = PoliticsState.Instance;
            if (st == null) return 999f;

            if (st.Phase == ElectionPhase.Campaign)
            {
                float campaignLen = Mathf.Max(1f, RuntimeConfig.CampaignLengthDays);
                return Mathf.Max(0f, campaignLen - st.DaysSinceCampaignStart);
            }
            else
            {
                float termDays = Mathf.Max(1f, RuntimeConfig.TermLengthDays);
                return Mathf.Max(0f, termDays - st.DaysSinceLastElection);
            }
        }

        private static int GetCurrentSimulationDayIndex()
        {
            try
            {
                var sim = ColossalFramework.Singleton<SimulationManager>.instance;
                if (sim != null)
                    return (int)(sim.m_currentGameTime.Ticks / TimeSpan.TicksPerDay);
            }
            catch { }

            var st = PoliticsState.Instance;
            return st != null ? Mathf.FloorToInt(st.DaysSinceLastElection) : 0;
        }

        public static float[] EstimatePollingAfterSpendingAvailableFunds(float[] shares)
        {
            if (shares == null) return null;

            EnsureState();
            var st = PoliticsState.Instance;
            if (st == null) return (float[])shares.Clone();

            int currentDayIndex = GetCurrentSimulationDayIndex();

            // Cache check: Run only once per in-game day to eliminate UI-frame lag
            if (_pollingEstimateCache != null && _pollingEstimateCacheState == st &&
                currentDayIndex == _lastEstimateDayIndex)
            {
                return (float[])_pollingEstimateCache.Clone();
            }

            var additionalAdInfluence = new float[shares.Length];

            for (int partyId = 0; partyId < shares.Length; partyId++)
            {
                if (partyId >= PartyCountRef.Value || partyId >= st.CampaignFunds.Length)
                    continue;

                float funds = Mathf.Max(0f, st.CampaignFunds[partyId]);
                int partyAdIndex = partyId * 3;

                int tierUses0 = st.AdUsesByTier[partyAdIndex + 0];
                int tierUses1 = st.AdUsesByTier[partyAdIndex + 1];
                int tierUses2 = st.AdUsesByTier[partyAdIndex + 2];
                int totalUses = tierUses0 + tierUses1 + tierUses2;

                float forecastTier0 = GetActiveTierInfluence(partyAdIndex + 0);
                float forecastTier1 = GetActiveTierInfluence(partyAdIndex + 1);
                float forecastTier2 = GetActiveTierInfluence(partyAdIndex + 2);

                // Simulate strategic spending on optimal election timing
                if (funds >= GetAdCost(2))
                {
                    float dim = GetAdDiminishingReturns(2, tierUses2, totalUses);
                    forecastTier2 += GetAverageAdImpact(2) * dim;
                    tierUses2++;
                    totalUses++;
                    funds -= GetAdCost(2);
                }
                if (funds >= GetAdCost(1))
                {
                    float dim = GetAdDiminishingReturns(1, tierUses1, totalUses);
                    forecastTier1 += GetAverageAdImpact(1) * dim;
                    tierUses1++;
                    totalUses++;
                    funds -= GetAdCost(1);
                }
                if (funds >= GetAdCost(0))
                {
                    float dim = GetAdDiminishingReturns(0, tierUses0, totalUses);
                    forecastTier0 += GetAverageAdImpact(0) * dim;
                    tierUses0++;
                    totalUses++;
                    funds -= GetAdCost(0);
                }

                // Simulate remaining fund blitz
                while (funds >= GetAdCost(0))
                {
                    int tier = GetMostExpensiveAffordableAdTier(funds);
                    if (tier < 0) break;

                    int u = tier == 0 ? tierUses0 : (tier == 1 ? tierUses1 : tierUses2);
                    float dim = GetAdDiminishingReturns(tier, u, totalUses);
                    float impact = GetAverageAdImpact(tier) * dim;

                    if (tier == 2) { forecastTier2 += impact; tierUses2++; }
                    else if (tier == 1) { forecastTier1 += impact; tierUses1++; }
                    else { forecastTier0 += impact; tierUses0++; }

                    totalUses++;
                    funds -= GetAdCost(tier);
                }

                float simulatedTotal = forecastTier0 + forecastTier1 + forecastTier2;

                float currentActive = GetAdInfluence(partyId);
                additionalAdInfluence[partyId] = Mathf.Max(0f, simulatedTotal - currentActive);
            }

            var estimate = (float[])shares.Clone();
            PoliticalTrends.ApplyTrendDeltas(estimate, additionalAdInfluence, currentDayIndex);

            _lastEstimateDayIndex = currentDayIndex;
            _pollingEstimateCache = (float[])estimate.Clone();
            _pollingEstimateCacheState = st;

            return estimate;
        }

        public static void OnPartyAdded()
        {
            EnsureState();
            _lastEstimateDayIndex = int.MinValue;
        }

        public static void OnPartyRemoved(int removedPartyId)
        {
            var st = PoliticsState.Instance;
            if (st == null) return;
            EnsureState();

            int count = PartyCountRef.Value;
            st.CampaignFunds = Shift(st.CampaignFunds, removedPartyId, count);
            st.LobbyistFunding = Shift(st.LobbyistFunding, removedPartyId, count);
            st.UnionFunding = Shift(st.UnionFunding, removedPartyId, count);
            st.MemberFunding = Shift(st.MemberFunding, removedPartyId, count);
            st.AdMomentum = Shift(st.AdMomentum, removedPartyId, count);
            st.AdStrengthByTier = ShiftByTier(st.AdStrengthByTier, removedPartyId, count);
            st.AdDaysRemainingByTier = ShiftByTier(st.AdDaysRemainingByTier, removedPartyId, count);
            st.AdDurationByTier = ShiftByTier(st.AdDurationByTier, removedPartyId, count);
            st.AdRampUpDaysByTier = ShiftByTier(st.AdRampUpDaysByTier, removedPartyId, count);
            st.AdPeakDaysByTier = ShiftByTier(st.AdPeakDaysByTier, removedPartyId, count);
            st.AdDaysSinceAiredByTier = ShiftByTier(st.AdDaysSinceAiredByTier, removedPartyId, count);
            st.AdUsesByTier = ShiftByTier(st.AdUsesByTier, removedPartyId, count);
            for (int i = st.ActiveCampaignAds.Count - 1; i >= 0; i--)
            {
                CampaignAdInstance ad = st.ActiveCampaignAds[i];
                if (ad.PartyId == removedPartyId)
                    st.ActiveCampaignAds.RemoveAt(i);
                else if (ad.PartyId > removedPartyId)
                    ad.PartyId--;
            }

            if (st.SelectedCampaignPartyId == removedPartyId)
                st.SelectedCampaignPartyId = -1;
            else if (st.SelectedCampaignPartyId > removedPartyId)
                st.SelectedCampaignPartyId--;

            _lastEstimateDayIndex = int.MinValue;
            SyncLegacyAdState(st);
            EnsureState();
        }

        public static float PopularityForParty(int partyId)
        {
            var st = PoliticsState.Instance;
            if (st == null || partyId < 0 || partyId >= PartyCountRef.Value) return 0f;

            if (partyId < st.CurrentSupport.Length && st.CurrentSupport[partyId] > 0f)
                return Mathf.Clamp01(st.CurrentSupport[partyId]);

            if (st.LastResult != null && st.LastResult.VoteShareByParty != null &&
                partyId < st.LastResult.VoteShareByParty.Length)
                return Mathf.Clamp01(st.LastResult.VoteShareByParty[partyId]);

            return PartyCountRef.Value > 0 ? 1f / PartyCountRef.Value : 0f;
        }

        public static float GetCampaignReadiness(int partyId)
        {
            var st = PoliticsState.Instance;
            if (st == null || partyId < 0 || partyId >= PartyCountRef.Value ||
                partyId >= st.CampaignFunds.Length)
                return 0f;

            float termDays = Mathf.Max(1f, RuntimeConfig.TermLengthDays);
            float requiredReserve = EstimateDailyFunding(partyId) * termDays * ElectionReserveTermFraction;
            return requiredReserve > 0f
                ? Mathf.Clamp01(st.CampaignFunds[partyId] / requiredReserve)
                : 0f;
        }

        private static void AccrueDailyDonations()
        {
            var st = PoliticsState.Instance;
            if (st == null) return;

            for (int i = 0; i < Config.Parties.Length; i++)
            {
                float dailyFunding = UpdateFundingBreakdown(i);
                float cap = dailyFunding * Mathf.Max(1f, RuntimeConfig.TermLengthDays) * AiTermSpendingMultiplier;
                st.CampaignFunds[i] = Mathf.Min(cap, st.CampaignFunds[i] + dailyFunding);
            }
        }

        public static void OnElectionCompleted()
        {
            var st = PoliticsState.Instance;
            if (st == null) return;
            for (int i = 0; i < st.AdUsesByTier.Length; i++)
                st.AdUsesByTier[i] = 0;
            _lastEstimateDayIndex = int.MinValue;
        }

        private static void GetDonorAffinities(PartyDef party, out float business, out float unions)
        {
            var modifiers = party.Modifiers ?? new PolicyModifiers();
            float businessPolicy = 0f;
            float unionPolicy = 0f;
            int businessPolicyCount = 0;
            int unionPolicyCount = 0;
            AddPolicyAlignment(party.VanillaPolicies, 1f, ref businessPolicy, ref unionPolicy,
                ref businessPolicyCount, ref unionPolicyCount);
            AddPolicyAlignment(party.OpposedPolicies, -1f, ref businessPolicy, ref unionPolicy,
                ref businessPolicyCount, ref unionPolicyCount);

            if (businessPolicyCount > 0) businessPolicy /= businessPolicyCount;
            if (unionPolicyCount > 0) unionPolicy /= unionPolicyCount;

            float averageBusinessTax = (modifiers.TaxDeltaCom + modifiers.TaxDeltaInd) * 0.5f;
            float unionServices = modifiers.BudgetDeltaHealth + modifiers.BudgetDeltaEducation +
                                  modifiers.BudgetDeltaTransport + modifiers.BudgetDeltaIndustry;
            float averageTax = (modifiers.TaxDeltaRes + modifiers.TaxDeltaCom +
                                modifiers.TaxDeltaInd + modifiers.TaxDeltaOff) * 0.25f;

            business = Mathf.Clamp01(0.5f + party.Ideology.x * 0.25f
                - Mathf.Clamp(averageBusinessTax / 15f, -1f, 1f) * 0.15f
                + Mathf.Clamp(modifiers.BudgetDeltaIndustry / 30f, -1f, 1f) * 0.08f
                + businessPolicy * 0.15f);
            unions = Mathf.Clamp01(0.5f - party.Ideology.x * 0.25f
                + Mathf.Clamp(unionServices / 120f, -1f, 1f) * 0.12f
                + Mathf.Clamp(averageTax / 15f, -1f, 1f) * 0.08f
                + unionPolicy * 0.15f);
        }

        private static float EstimateDailyFunding(int partyId)
        {
            if (partyId < 0 || partyId >= Config.Parties.Length) return 0f;
            float businessAffinity, unionAffinity;
            GetDonorAffinities(Config.Parties[partyId], out businessAffinity, out unionAffinity);
            float baseFunding = GetFundingBase();
            float popularity = PopularityForParty(partyId);
            float lobbyist = baseFunding * 0.35f * (0.4f + 1.2f * businessAffinity) / DonationRateScaleDays;
            float union = baseFunding * 0.30f * (0.4f + 1.2f * unionAffinity) / DonationRateScaleDays;
            float members = baseFunding * 0.35f * (0.25f + 1.5f * popularity) / DonationRateScaleDays;
            return lobbyist + union + members;
        }

        private static float UpdateFundingBreakdown(int partyId)
        {
            var st = PoliticsState.Instance;
            if (st == null || partyId < 0 || partyId >= Config.Parties.Length) return 0f;

            float businessAffinity, unionAffinity;
            GetDonorAffinities(Config.Parties[partyId], out businessAffinity, out unionAffinity);
            float baseFunding = GetFundingBase();
            float popularity = PopularityForParty(partyId);
            float lobbyist = baseFunding * 0.35f * (0.4f + 1.2f * businessAffinity) / DonationRateScaleDays;
            float union = baseFunding * 0.30f * (0.4f + 1.2f * unionAffinity) / DonationRateScaleDays;
            float members = baseFunding * 0.35f * (0.25f + 1.5f * popularity) / DonationRateScaleDays;

            st.LobbyistFunding[partyId] = lobbyist;
            st.UnionFunding[partyId] = union;
            st.MemberFunding[partyId] = members;
            return lobbyist + union + members;
        }

        private static void AddPolicyAlignment(DistrictPolicies.Policies[] policies, float stance,
            ref float businessScore, ref float unionScore, ref int businessCount, ref int unionCount)
        {
            if (policies == null) return;
            for (int i = 0; i < policies.Length; i++)
            {
                string name = policies[i].ToString().ToLowerInvariant();
                bool businessRelevant = name.Contains("business") || name.Contains("commercial") ||
                                        name.Contains("industrial") || name.Contains("industry");
                bool unionRelevant = name.Contains("union") || name.Contains("worker") ||
                                     name.Contains("education") || name.Contains("health") ||
                                     name.Contains("publictransport");
                if (businessRelevant)
                {
                    businessScore += stance;
                    businessCount++;
                }
                if (unionRelevant)
                {
                    unionScore += stance;
                    unionCount++;
                }
            }
        }

        private static void RunAiAdCampaigns(int reviewsProcessed)
        {
            var st = PoliticsState.Instance;
            if (st == null) return;

            if (st.Phase != ElectionPhase.Campaign && st.Phase != ElectionPhase.Governing && st.Phase != ElectionPhase.Idle)
                return;

            float daysUntilElection = GetDaysUntilExpectedElection();
            float mediumAdDecisionDay = Mathf.Min(2f,
                Mathf.Max(0f, RuntimeConfig.CampaignLengthDays * 0.5f));
            bool mediumAdWindow = st.Phase == ElectionPhase.Campaign &&
                st.DaysSinceCampaignStart >= mediumAdDecisionDay;
            // AI parties read an election as coming once it is a month away, or
            // sooner while a no-confidence motion could be tabled any day.
            bool electionExpected = daysUntilElection <= AiBigAdLeadDays ||
                AdaptiveAI.IsConfidenceVoteImminent();

            int aiPartyCount = 0;
            int adsAired = 0;
            int stockpilers = 0;
            float totalSpent = 0f;
            var actions = new System.Text.StringBuilder();

            for (int partyId = 0; partyId < Config.Parties.Length; partyId++)
            {
                if (partyId == st.SelectedCampaignPartyId) continue;
                aiPartyCount++;

                int partyAdIndex = partyId * 3;
                int partyAdsAired = 0;

                // Conserve funds until the election is in sight, unless the
                // campaign-day-three medium-ad review is due.
                if (!electionExpected && !mediumAdWindow)
                {
                    AppendAction(actions, Config.Parties[partyId].ShortName + " holds war chest ($" +
                        st.CampaignFunds[partyId].ToString("N0") + ", " + Mathf.RoundToInt(daysUntilElection) + "d to election)");
                    continue;
                }

                string stockpileReason;
                if (AiStockpiles(partyId, out stockpileReason))
                {
                    stockpilers++;
                    AppendAction(actions, Config.Parties[partyId].ShortName + " saves its war chest ($" +
                        st.CampaignFunds[partyId].ToString("N0") + ", " + stockpileReason + ")");
                    continue;
                }

                // 2. A month out: Big ad (Tier 2 - mass-media), aired so it peaks on election day
                if (st.AdDaysRemainingByTier[partyAdIndex + 2] <= 0f)
                {
                    if (st.CampaignFunds[partyId] >= GetAdCost(2) && TryAirAdForAI(partyId, 2))
                    {
                        long cost = GetAdCost(2);
                        partyAdsAired++;
                        adsAired++;
                        totalSpent += cost;
                        AppendAction(actions, Config.Parties[partyId].ShortName + " airs 30-day Big Ad ($" + cost.ToString("N0") + ")");
                    }
                }

                // On campaign day three, buy medium ads while their expected
                // score gain per cost remains competitive with other tiers.
                if (mediumAdWindow)
                {
                    int mediumAds = AirCostEffectiveMediumAds(partyId);
                    if (mediumAds > 0)
                    {
                        long cost = GetAdCost(1);
                        partyAdsAired += mediumAds;
                        adsAired += mediumAds;
                        totalSpent += cost * mediumAds;
                        AppendAction(actions, Config.Parties[partyId].ShortName +
                            " airs " + mediumAds + " value-checked Medium Ad(s) on campaign day three ($" +
                            (cost * mediumAds).ToString("N0") + ")");
                    }
                }

                // 4. Around 3 days out: Smallest ad (Tier 0 - local)
                if (daysUntilElection <= 3.5f && st.AdDaysRemainingByTier[partyAdIndex + 0] <= 0f)
                {
                    if (st.CampaignFunds[partyId] >= GetAdCost(0) && TryAirAdForAI(partyId, 0))
                    {
                        long cost = GetAdCost(0);
                        partyAdsAired++;
                        adsAired++;
                        totalSpent += cost;
                        AppendAction(actions, Config.Parties[partyId].ShortName + " airs 3-day Small Ad ($" + cost.ToString("N0") + ")");
                    }
                }

                // 5. Final stretch (3 days or less): Exhaust any remaining pooled war chest
                if (daysUntilElection <= 3.5f)
                {
                    while (st.CampaignFunds[partyId] >= GetAdCost(0))
                    {
                        int tier = GetMostExpensiveAffordableAdTier(st.CampaignFunds[partyId]);
                        if (tier < 0) break;
                        long cost = GetAdCost(tier);
                        if (!TryAirAdForAI(partyId, tier)) break;

                        partyAdsAired++;
                        adsAired++;
                        totalSpent += cost;
                        AppendAction(actions, Config.Parties[partyId].ShortName + " final push: " + AdTierName(tier) + " ad ($" + cost.ToString("N0") + ")");
                    }
                }

                if (partyAdsAired == 0)
                {
                    AppendAction(actions, Config.Parties[partyId].ShortName + " holds ($" +
                        st.CampaignFunds[partyId].ToString("N0") + " reserved)");
                }
            }

            if (aiPartyCount > 0 && (adsAired > 0 || stockpilers > 0))
            {
                PoliticsUserMod.LogAlways("[Campaign AI] Timed ad review (" +
                    Mathf.RoundToInt(daysUntilElection) + "d to election): " +
                    adsAired + " ad(s) aired, $" + totalSpent.ToString("N0") + " spent. " + actions);
            }
        }

        /// <summary>
        /// Whether an AI party keeps its money and runs no ads: it is too far
        /// behind to win, or it leads comfortably and either cannot reach a
        /// majority or already has one. The roll lasts a week so the decision
        /// does not flip daily, while the odds follow today's polling.
        /// </summary>
        private static bool AiStockpiles(int partyId, out string reason)
        {
            reason = "";
            var st = PoliticsState.Instance;
            int partyCount = Config.Parties.Length;
            if (st == null || st.CurrentSupport == null || partyCount < 2 ||
                partyId < 0 || partyId >= partyCount || st.CurrentSupport.Length < partyCount)
                return false;

            float[] polling = SmoothedPolling(partyCount);
            float share = polling[partyId];
            float bestOther = float.MinValue;
            for (int other = 0; other < partyCount; other++)
            {
                if (other != partyId && polling[other] > bestOther) bestOther = polling[other];
            }

            float odds;
            if (share >= bestOther)
            {
                if (share >= TrendSettings.SafeMajorityShare)
                    reason = "majority already secure";
                else if (share < TrendSettings.NoMajorityShare)
                    reason = "no realistic shot at a majority";
                else
                    return false;
                odds = Mathf.Clamp01((share - bestOther - TrendSettings.ComfortLeadStart) /
                    Mathf.Max(0.001f, TrendSettings.ComfortLeadFull - TrendSettings.ComfortLeadStart));
            }
            else
            {
                reason = "too far behind to win";
                odds = Mathf.Clamp01((bestOther - share - TrendSettings.HopelessGapStart) /
                    Mathf.Max(0.001f, TrendSettings.HopelessGapFull - TrendSettings.HopelessGapStart));
            }
            if (odds <= 0f || TrendSettings.AiStockpileChance <= 0f) return false;

            int week = GetCurrentSimulationDayIndex() / 7;
            var roll = new System.Random(partyId * 977 + week * 811 + 13);
            return roll.NextDouble() < odds * TrendSettings.AiStockpileChance;
        }

        private static float[] SmoothedPolling(int partyCount)
        {
            var st = PoliticsState.Instance;
            var polling = new float[partyCount];
            Array.Copy(st.CurrentSupport, polling, partyCount);
            float total = 2f;
            for (int partyId = 0; partyId < partyCount; partyId++) polling[partyId] *= 2f;

            var history = OpinionPolling.History;
            int used = 0;
            for (int i = history.Count - 1; i >= 0 && used < 2; i--, used++)
            {
                float[] sample = history[i].ShareByParty;
                if (sample == null || sample.Length != partyCount) break;
                for (int partyId = 0; partyId < partyCount; partyId++) polling[partyId] += sample[partyId];
                total += 1f;
            }

            for (int partyId = 0; partyId < partyCount; partyId++) polling[partyId] /= total;
            return polling;
        }

        private static int AirCostEffectiveMediumAds(int partyId)
        {
            var st = PoliticsState.Instance;
            if (st == null || partyId < 0 ||
                partyId >= st.CampaignFunds.Length) return 0;

            long mediumCost = GetAdCost(1);
            long localReserve = GetAdCost(0);
            int adsAired = 0;
            int partyAdIndex = partyId * 3;
            while (st.CampaignFunds[partyId] >= mediumCost + localReserve)
            {
                int mediumUses = st.AdUsesByTier[partyAdIndex + 1];
                int totalUses = st.AdUsesByTier[partyAdIndex] +
                    mediumUses + st.AdUsesByTier[partyAdIndex + 2];
                float mediumValue = GetAverageAdImpact(1) *
                    GetAdDiminishingReturns(1, mediumUses, totalUses) /
                    mediumCost;

                float bestAlternativeValue = 0f;
                if (st.CampaignFunds[partyId] >= localReserve)
                {
                    bestAlternativeValue = GetAverageAdImpact(0) *
                        GetAdDiminishingReturns(0,
                            st.AdUsesByTier[partyAdIndex], totalUses) /
                        GetAdCost(0);
                }
                if (st.CampaignFunds[partyId] >= GetAdCost(2) + localReserve)
                {
                    float massMediaValue = GetAverageAdImpact(2) *
                        GetAdDiminishingReturns(2,
                            st.AdUsesByTier[partyAdIndex + 2], totalUses) /
                        GetAdCost(2);
                    bestAlternativeValue = Mathf.Max(bestAlternativeValue,
                        massMediaValue);
                }

                // Allow a modest timing/duration premium for citywide ads,
                // but stop when their expected return per currency falls off.
                if (bestAlternativeValue > 0f &&
                    mediumValue < bestAlternativeValue * 0.90f)
                    break;
                if (!TryAirAdForAI(partyId, 1)) break;
                adsAired++;
            }
            return adsAired;
        }

        private static void RefreshAdInfluence()
        {
            var st = PoliticsState.Instance;
            if (st == null) return;
            int partyCount = Math.Min(st.AdMomentum.Length, PartyCountRef.Value);
            for (int partyId = 0; partyId < partyCount; partyId++)
                st.AdMomentum[partyId] = CalculateAdInfluence(partyId);
        }

        private static float CalculateAdInfluence(int partyId)
        {
            var st = PoliticsState.Instance;
            int firstAdIndex = partyId * 3;
            if (st == null || partyId < 0 || firstAdIndex + 2 >= st.AdStrengthByTier.Length)
                return 0f;

            float inf0 = GetActiveTierInfluence(firstAdIndex + 0);
            float inf1 = GetActiveTierInfluence(firstAdIndex + 1);
            float inf2 = GetActiveTierInfluence(firstAdIndex + 2);

            return inf0 + inf1 + inf2;
        }

        public static float GetAdInfluence(int partyId)
        {
            var st = PoliticsState.Instance;
            if (st == null || st.AdMomentum == null ||
                partyId < 0 || partyId >= st.AdMomentum.Length) return 0f;
            return st.AdMomentum[partyId];
        }

        private static int GetMostExpensiveAffordableAdTier(float funds)
        {
            for (int tier = 2; tier >= 0; tier--)
            {
                if (funds >= GetAdCost(tier)) return tier;
            }
            return -1;
        }

        private static float GetRandomAdImpact(int tier)
        {
            float costFraction = (float)GetAdCost(tier) / GetAdCost(2);
            float impactMin = TrendSettings.AdImpactMin;
            float impactMax = TrendSettings.AdImpactMax;
            TrendSettings.Range(ref impactMin, ref impactMax);
            float minimum = impactMin * 0.2f * costFraction;
            float maximum = impactMax * 0.075f * costFraction;
            return UnityEngine.Random.Range(minimum, maximum) * 5f;
        }

        private static float GetAverageAdImpact(int tier)
        {
            float costFraction = (float)GetAdCost(tier) / GetAdCost(2);
            float impactMin = TrendSettings.AdImpactMin;
            float impactMax = TrendSettings.AdImpactMax;
            TrendSettings.Range(ref impactMin, ref impactMax);
            float minimum = impactMin * 0.2f * costFraction;
            float maximum = impactMax * 0.075f * costFraction;
            return (minimum + maximum) * 2.5f;
        }

        private static float GetRandomAdPeakTime(int tier)
        {
            return tier == 0
                ? UnityEngine.Random.Range(5f, 9f)
                : tier == 1
                    ? UnityEngine.Random.Range(10f, 18f)
                    : UnityEngine.Random.Range(20f, 40f);
        }

        private static float GetAverageAdPeakTime(int tier)
        {
            return tier == 0 ? 7f : tier == 1 ? 14f : 30f;
        }

        private static float GetRandomAdDeclineDays(int tier)
        {
            return tier == 0
                ? UnityEngine.Random.Range(7f, 21f)
                : tier == 1
                    ? UnityEngine.Random.Range(14f, 35f)
                    : UnityEngine.Random.Range(21f, 60f);
        }

        private static float GetAverageAdDeclineDays(int tier)
        {
            return tier == 0 ? 14f : tier == 1 ? 24.5f : 40.5f;
        }

        private static float GetAdInfluenceFactor(float age, float rampUpDays,
            float peakDays, float durationDays)
        {
            if (age < 0f || age >= durationDays) return 0f;
            if (rampUpDays > 0f && age < rampUpDays)
                return SmoothStep(age / rampUpDays);

            age -= rampUpDays;
            if (age < peakDays) return 1f;

            age -= peakDays;
            float declineDays = durationDays - rampUpDays - peakDays;
            float declineProgress = declineDays > 0f
                ? Mathf.Clamp01(age / declineDays)
                : 1f;
            return 1f - SmoothStep(declineProgress);
        }

        private static float SmoothStep(float value)
        {
            float t = Mathf.Clamp01(value);
            return t * t * (3f - 2f * t);
        }

        private static float GetActiveTierInfluence(int adIndex)
        {
            var st = PoliticsState.Instance;
            if (st == null || adIndex < 0 || adIndex >= PartyCountRef.Value * 3)
                return 0f;
            int partyId = adIndex / 3;
            int tier = adIndex % 3;
            float influence = 0f;
            if (st.ActiveCampaignAds == null) return influence;
            for (int i = 0; i < st.ActiveCampaignAds.Count; i++)
            {
                CampaignAdInstance ad = st.ActiveCampaignAds[i];
                if (ad == null || ad.PartyId != partyId || ad.Tier != tier ||
                    ad.DaysRemaining <= 0f || ad.DurationDays <= 0f) continue;
                influence += ad.Strength * GetAdInfluenceFactor(
                    ad.DaysSinceAired, ad.RampUpDays, ad.PeakDays, ad.DurationDays);
            }
            return influence;
        }

        private static float GetAdDiminishingReturns(int tier, int tierUses,
            int totalPartyUses)
        {
            float perTierUseDecay = tier == 0 ? 0.92f : tier == 1 ? 0.72f : 0.52f;
            float perCampaignUseDecay = tier == 0 ? 0.985f : tier == 1 ? 0.93f : 0.87f;
            return Mathf.Pow(perTierUseDecay, tierUses) *
                Mathf.Pow(perCampaignUseDecay, totalPartyUses);
        }

        private static bool MigrateLegacyAds(PoliticsState st)
        {
            if (st.ActiveCampaignAds.Count > 0) return false;
            bool migratedAny = false;
            for (int adIndex = 0; adIndex < st.AdStrengthByTier.Length; adIndex++)
            {
                if (st.AdStrengthByTier[adIndex] <= 0f ||
                    st.AdDaysRemainingByTier[adIndex] <= 0f) continue;
                float duration = st.AdDurationByTier[adIndex];
                float rampUp = st.AdRampUpDaysByTier[adIndex];
                float peak = st.AdPeakDaysByTier[adIndex];
                if (duration <= 0f) continue;
                if (peak <= 0f)
                    peak = Mathf.Max(0f, duration - rampUp) * 0.2f;
                st.ActiveCampaignAds.Add(new CampaignAdInstance
                {
                    PartyId = adIndex / 3,
                    Tier = adIndex % 3,
                    Strength = st.AdStrengthByTier[adIndex],
                    DaysRemaining = st.AdDaysRemainingByTier[adIndex],
                    DurationDays = duration,
                    RampUpDays = rampUp,
                    PeakDays = peak,
                    DaysSinceAired = st.AdDaysSinceAiredByTier[adIndex]
                });
                migratedAny = true;
            }
            return migratedAny;
        }

        private static void SyncLegacyAdState(PoliticsState st)
        {
            if (st == null) return;
            Array.Clear(st.AdStrengthByTier, 0, st.AdStrengthByTier.Length);
            Array.Clear(st.AdDaysRemainingByTier, 0, st.AdDaysRemainingByTier.Length);
            Array.Clear(st.AdDurationByTier, 0, st.AdDurationByTier.Length);
            Array.Clear(st.AdRampUpDaysByTier, 0, st.AdRampUpDaysByTier.Length);
            Array.Clear(st.AdPeakDaysByTier, 0, st.AdPeakDaysByTier.Length);
            Array.Clear(st.AdDaysSinceAiredByTier, 0, st.AdDaysSinceAiredByTier.Length);
            if (st.ActiveCampaignAds == null) return;

            for (int i = 0; i < st.ActiveCampaignAds.Count; i++)
            {
                CampaignAdInstance ad = st.ActiveCampaignAds[i];
                if (ad == null || ad.PartyId < 0 ||
                    ad.PartyId >= PartyCountRef.Value || ad.Tier < 0 || ad.Tier > 2)
                    continue;
                int adIndex = ad.PartyId * 3 + ad.Tier;
                st.AdStrengthByTier[adIndex] += ad.Strength;
                st.AdDaysRemainingByTier[adIndex] = Mathf.Max(
                    st.AdDaysRemainingByTier[adIndex], ad.DaysRemaining);
                st.AdDurationByTier[adIndex] = Mathf.Max(
                    st.AdDurationByTier[adIndex], ad.DurationDays);
                if (st.AdDaysRemainingByTier[adIndex] == ad.DaysRemaining)
                {
                    st.AdRampUpDaysByTier[adIndex] = ad.RampUpDays;
                    st.AdPeakDaysByTier[adIndex] = ad.PeakDays;
                    st.AdDaysSinceAiredByTier[adIndex] = ad.DaysSinceAired;
                }
            }
        }

        private static void AppendAction(System.Text.StringBuilder actions, string action)
        {
            if (actions.Length > 0) actions.Append("; ");
            actions.Append(action);
        }

        private static string AdTierName(int tier)
        {
            return tier == 0 ? "local" : tier == 1 ? "citywide" : "mass-media";
        }

        private static float GetFundingBase()
        {
            return Math.Max(250f, Math.Max(0, CitizenManagerUtil.GetPopulation()) * 0.02f);
        }

        private static float[] Resize(float[] values, int length)
        {
            if (values != null && values.Length == length) return values;
            var resized = new float[length];
            if (values != null) Array.Copy(values, resized, Math.Min(values.Length, length));
            return resized;
        }

        private static float[] Shift(float[] values, int removedPartyId, int length)
        {
            var shifted = new float[length];
            if (values == null) return shifted;
            int target = 0;
            for (int i = 0; i < values.Length && target < length; i++)
            {
                if (i == removedPartyId) continue;
                shifted[target++] = values[i];
            }
            return shifted;
        }

        private static int[] Resize(int[] values, int length)
        {
            if (values != null && values.Length == length) return values;
            var resized = new int[length];
            if (values != null) Array.Copy(values, resized, Math.Min(values.Length, length));
            return resized;
        }

        private static float[] ShiftByTier(float[] values, int removedPartyId, int partyCount)
        {
            var shifted = new float[partyCount * 3];
            if (values == null) return shifted;
            int newParty = 0;
            for (int oldParty = 0; oldParty < values.Length / 3 && newParty < partyCount; oldParty++)
            {
                if (oldParty == removedPartyId) continue;
                Array.Copy(values, oldParty * 3, shifted, newParty * 3, 3);
                newParty++;
            }
            return shifted;
        }

        private static int[] ShiftByTier(int[] values, int removedPartyId, int partyCount)
        {
            var shifted = new int[partyCount * 3];
            if (values == null) return shifted;
            int newParty = 0;
            for (int oldParty = 0; oldParty < values.Length / 3 && newParty < partyCount; oldParty++)
            {
                if (oldParty == removedPartyId) continue;
                Array.Copy(values, oldParty * 3, shifted, newParty * 3, 3);
                newParty++;
            }
            return shifted;
        }
    }
}
