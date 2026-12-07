using System;
using System.Collections.Generic;
using System.Linq;
using ColossalFramework;
using UnityEngine;

namespace PoliticsMod
{
    public static class Grievances
    {
        private static readonly System.Random _samplingRng = new System.Random();
        private static readonly Grievance[] _grievanceValues =
            (Grievance[])Enum.GetValues(typeof(Grievance));

        // Believability: voters discount a party whose budget and tax promises are maxed out.
        public const float BelievabilityPenaltyMultiplier = 1.0f;
        public const float BelievabilityWeight = 0.35f;
        internal const float BelievableBudgetDelta = 20f;
        private const float BudgetSliderMax = 30f;
        internal const float BelievableTaxDelta = 4f;
        private const float TaxSliderMax = 10f;
        internal const float OverpromiseFreeLines = 1f;
        private const float OverpromiseSpanLines = 2f;

        internal struct SharedVoteContext
        {
            public float LowWealthTax;
            public float HighWealthTax;
            public float Crime;
            public float AverageBrokenPromises;
            public float Believability;
        }

        // Smoothly heals opposition parties and accumulates fatigue for governing parties every day
        public static void ProcessDailyPoliticalDrift(float dayDelta)
        {
            var st = PoliticsState.Instance;
            if (st == null) return;

            float termLength = RuntimeConfig.TermLengthDays;
            if (termLength <= 0f) termLength = 40f; // Safe fallback

            int coalitionSeats = 0;
            if (st.CoalitionPartyIds != null && st.CurrentSeats != null)
            {
                for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
                {
                    int partyId = st.CoalitionPartyIds[i];
                    if (partyId >= 0 && partyId < st.CurrentSeats.Length)
                        coalitionSeats += Math.Max(0, st.CurrentSeats[partyId]);
                }
            }

            bool governmentActive = st.Phase == ElectionPhase.Governing || st.Phase == ElectionPhase.Campaign;
            for (int i = 0; i < Config.Parties.Length; i++)
            {
                bool isGovt = governmentActive && st.CoalitionPartyIds != null && st.CoalitionPartyIds.Contains(i);

                if (isGovt)
                {
                    // The government as a whole tires at 1.0 per FatigueLoadTerms
                    // terms, with no ceiling, split between its parties by share
                    // of coalition seats.
                    float seatShare = coalitionSeats > 0 && i < st.CurrentSeats.Length
                        ? (float)Math.Max(0, st.CurrentSeats[i]) / coalitionSeats
                        : 1f / Math.Max(1, st.CoalitionPartyIds.Count);
                    float dailyFatigueRate = seatShare / (TrendSettings.FatigueLoadTerms * termLength);

                    st.IncumbentFatigue[i] = Mathf.Max(0f, st.IncumbentFatigue[i] + dailyFatigueRate * dayDelta);
                }
                else
                {
                    // Out of government, fatigue wears off linearly at
                    // FatigueHealPerTerm loads per term, and recorded breaches
                    // fade with it.
                    float promisesHealingRate = st.BrokenPromises[i] / termLength;
                    float fatigueHealingRate = TrendSettings.FatigueHealPerTerm / termLength;

                    st.BrokenPromises[i] = Mathf.Max(0, (int)(st.BrokenPromises[i] - promisesHealingRate * dayDelta));
                    st.IncumbentFatigue[i] = Mathf.Max(0f, st.IncumbentFatigue[i] - fatigueHealingRate * dayDelta);
                }
            }
        }

        /// <summary>
        /// Saves from before fatigue was split by coalition seat share carry
        /// every coalition party at the government-wide rate.
        /// </summary>
        public static void RescaleCoalitionFatigueBySeatShare(PoliticsState st)
        {
            if (st == null || st.CoalitionPartyIds == null || st.CoalitionPartyIds.Count < 2 ||
                st.CurrentSeats == null || st.IncumbentFatigue == null)
                return;

            int coalitionSeats = 0;
            for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
            {
                int partyId = st.CoalitionPartyIds[i];
                if (partyId >= 0 && partyId < st.CurrentSeats.Length)
                    coalitionSeats += Math.Max(0, st.CurrentSeats[partyId]);
            }
            if (coalitionSeats <= 0) return;

            for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
            {
                int partyId = st.CoalitionPartyIds[i];
                if (partyId < 0 || partyId >= st.IncumbentFatigue.Length ||
                    partyId >= st.CurrentSeats.Length)
                    continue;
                st.IncumbentFatigue[partyId] *= (float)Math.Max(0, st.CurrentSeats[partyId]) / coalitionSeats;
            }
        }

        /// <summary>
        /// Load-time check for any party, in government or not: incumbent
        /// fatigue worth more than 100 points cannot be real, so it is cleared
        /// rather than carried.
        /// </summary>

        public static List<KeyValuePair<Grievance, float>> Compute(ref Citizen c, BuildingManager bm, EconomyManager em)
        {
            return Compute(ref c, em, CreateSharedVoteContext(em));
        }

        internal static List<KeyValuePair<Grievance, float>> Compute(ref Citizen c,
            EconomyManager em, SharedVoteContext sharedContext)
        {
            var list = new List<KeyValuePair<Grievance, float>>();

            float taxWeight = (int)c.WealthLevel >= 2
                ? sharedContext.HighWealthTax
                : sharedContext.LowWealthTax;
            if (taxWeight > 0f)
                list.Add(new KeyValuePair<Grievance, float>(Grievance.HighTaxes, taxWeight));

            if (c.m_health < 50) list.Add(new KeyValuePair<Grievance, float>(Grievance.PoorHealth, (50 - c.m_health) / 50f));

            var ageG = Citizen.GetAgeGroup(c.m_age);
            if ((ageG == Citizen.AgeGroup.Young || ageG == Citizen.AgeGroup.Adult) && c.m_workBuilding == 0)
                list.Add(new KeyValuePair<Grievance, float>(Grievance.Unemployed, 0.9f));

            if ((int)c.EducationLevel == 0 && ageG != Citizen.AgeGroup.Child)
                list.Add(new KeyValuePair<Grievance, float>(Grievance.PoorEducation, 0.5f));

            if (sharedContext.Crime > 0f)
                list.Add(new KeyValuePair<Grievance, float>(Grievance.HighCrime, sharedContext.Crime));

            // Believability only matters to voters who are being promised something.
            bool hasPersonalGrievance = list.Count > 0;

            if (sharedContext.AverageBrokenPromises > 0f)
                list.Add(new KeyValuePair<Grievance, float>(Grievance.BrokenPromises, sharedContext.AverageBrokenPromises));

            if (hasPersonalGrievance && sharedContext.Believability > 0f)
                list.Add(new KeyValuePair<Grievance, float>(Grievance.Believability, sharedContext.Believability));

            return list;
        }

        internal static SharedVoteContext CreateSharedVoteContext(EconomyManager em)
        {
            SharedVoteContext context = new SharedVoteContext();
            try
            {
                int lowTaxRate = em.GetTaxRate(ItemClass.Service.Residential,
                    ItemClass.SubService.ResidentialLow, ItemClass.Level.None);
                if (lowTaxRate >= 12)
                    context.LowWealthTax = Mathf.Clamp01((lowTaxRate - 10) / 10f);
            }
            catch { }
            try
            {
                int highTaxRate = em.GetTaxRate(ItemClass.Service.Residential,
                    ItemClass.SubService.ResidentialHigh, ItemClass.Level.None);
                if (highTaxRate >= 12)
                    context.HighWealthTax = Mathf.Clamp01((highTaxRate - 10) / 10f);
            }
            catch { }
            try
            {
                int cityCrime = Singleton<DistrictManager>.instance.m_districts.m_buffer[0].m_finalCrimeRate;
                if (cityCrime > 15)
                    context.Crime = Mathf.Clamp01((cityCrime - 15) / 35f);
            }
            catch { }

            for (int i = 0; i < Config.Parties.Length; i++)
                context.Believability = Mathf.Max(context.Believability,
                    GetPartyOverpromise(Config.Parties[i]));
            context.Believability *= BelievabilityWeight;

            var st = PoliticsState.Instance;
            if (st == null || st.CurrentSeats == null) return context;

            int promiseCount = st.BrokenPromises != null
                ? Math.Min(Config.Parties.Length, Math.Min(st.CurrentSeats.Length, st.BrokenPromises.Length))
                : 0;
            int seatedForPromises = 0;

            for (int i = 0; i < Config.Parties.Length && i < st.CurrentSeats.Length; i++)
            {
                if (st.CurrentSeats[i] <= 0) continue;
                if (i < promiseCount)
                {
                    context.AverageBrokenPromises += Mathf.Clamp01(st.BrokenPromises[i] / 40f);
                    seatedForPromises++;
                }
            }

            if (seatedForPromises > 0) context.AverageBrokenPromises /= seatedForPromises;
            return context;
        }

        internal static float[,] BuildVoteScoreTable()
        {
            int partyCount = Config.Parties.Length;
            var scores = new float[partyCount, _grievanceValues.Length];
            for (int partyId = 0; partyId < partyCount; partyId++)
            {
                PartyDef party = Config.Parties[partyId];
                for (int i = 0; i < _grievanceValues.Length; i++)
                    scores[partyId, (int)_grievanceValues[i]] =
                        ScorePartyForGrievance(partyId, party, _grievanceValues[i]);
            }
            return scores;
        }

        public static float ScorePartyForGrievance(int partyId, PartyDef party, Grievance g)
        {
            var m = party.Modifiers;
            var st = PoliticsState.Instance;
            if (st == null) return 0f;

            float baseScore = 0f;
            int totalSeats = 0;
            for (int j = 0; j < st.CurrentSeats.Length; j++) totalSeats += st.CurrentSeats[j];
            if (totalSeats <= 0) totalSeats = 1;

            bool isRulingParty = st.CoalitionPartyIds != null && st.CoalitionPartyIds.Contains(partyId);

            // Calculate actual power share (baseShare) in the coalition
            float baseShare = isRulingParty ? (float)st.CurrentSeats[partyId] / totalSeats : 0f;
            float fatigue = Mathf.Max(0f, st.IncumbentFatigue[partyId]);

            switch (g)
            {
                case Grievance.HighTaxes:
                    baseScore = -(m.TaxDeltaRes + m.TaxDeltaCom + m.TaxDeltaInd + m.TaxDeltaOff) / 8f + (party.Ideology.x * 0.3f);
                    break;
                case Grievance.PoorHealth:
                    baseScore = (m.BudgetDeltaHealth / 20f) - (party.Ideology.x * 0.3f);
                    break;
                case Grievance.HighCrime:
                    baseScore = (m.BudgetDeltaPolice / 15f) + (party.Ideology.x * 0.15f);
                    break;
                case Grievance.PoorEducation:
                    baseScore = (m.BudgetDeltaEducation / 20f) - (party.Ideology.x * 0.3f);
                    if (party.VanillaPolicies != null && party.VanillaPolicies.Contains(DistrictPolicies.Policies.EducationBoost)) baseScore += 0.3f;
                    break;
                case Grievance.Unemployed:
                    baseScore = ((m.BudgetDeltaIndustry + m.BudgetDeltaRoads) / 20f) - ((m.TaxDeltaCom + m.TaxDeltaInd + m.TaxDeltaOff) / 8f);
                    break;

                case Grievance.BrokenPromises:
                    float storedPenalty = st.BrokenPromises[partyId] * 0.005f;
                    return -Mathf.Clamp(storedPenalty, 0f, 1f);

                case Grievance.Believability:
                    return -GetPartyOverpromise(party) * BelievabilityPenaltyMultiplier;
            }

            // General grievances increasingly attach to government parties.
            // Scaled dynamically by party's incumbent fatigue.
            if (isRulingParty)
            {
                baseScore += baseScore * (fatigue * 0.375f * baseShare);
            }

            return Mathf.Clamp(baseScore, -1f, 1f);
        }

        /// <summary>
        /// How far a party's budget and tax promises go beyond what voters take
        /// at face value, counted in maxed-out sliders: 0 up to
        /// OverpromiseFreeLines, 1 once OverpromiseSpanLines more are promised
        /// on top.
        /// </summary>
        public static float GetPartyOverpromise(PartyDef party)
        {
            var m = party?.Modifiers;
            if (m == null) return 0f;

            float excess = GetBudgetExcess(m.BudgetDeltaEducation) + GetBudgetExcess(m.BudgetDeltaHealth) +
                GetBudgetExcess(m.BudgetDeltaPolice) + GetBudgetExcess(m.BudgetDeltaTransport) +
                GetBudgetExcess(m.BudgetDeltaBeautification) + GetBudgetExcess(m.BudgetDeltaGarbage) +
                GetBudgetExcess(m.BudgetDeltaWater) + GetBudgetExcess(m.BudgetDeltaElectricity) +
                GetBudgetExcess(m.BudgetDeltaFire) + GetBudgetExcess(m.BudgetDeltaRoads) +
                GetBudgetExcess(m.BudgetDeltaIndustry) +
                GetTaxExcess(m.TaxDeltaRes) + GetTaxExcess(m.TaxDeltaCom) +
                GetTaxExcess(m.TaxDeltaInd) + GetTaxExcess(m.TaxDeltaOff);
            return Mathf.Clamp01((excess - OverpromiseFreeLines) / OverpromiseSpanLines);
        }

        internal static float GetBudgetExcess(int budgetDelta)
        {
            return Mathf.Max(0f, (Mathf.Abs(budgetDelta) - BelievableBudgetDelta) /
                (BudgetSliderMax - BelievableBudgetDelta));
        }

        internal static float GetTaxExcess(int taxDelta)
        {
            return Mathf.Max(0f, (Mathf.Abs(taxDelta) - BelievableTaxDelta) /
                (TaxSliderMax - BelievableTaxDelta));
        }

        /// <summary>
        /// Estimates each grievance's average contribution to the election vote score.
        /// Evaluates both Incumbent Fatigue and Leader Fatigue separately.
        /// </summary>
        public static float[,] SampleWeightedVoteScoreContributions(int maxSamples)
        {
            int partyCount = Config.Parties.Length;
            int grievanceCount = _grievanceValues.Length;
            var contributions = new float[partyCount, grievanceCount];
            if (maxSamples <= 0 || partyCount == 0) return null;

            var cm = Singleton<CitizenManager>.instance;
            var em = Singleton<EconomyManager>.instance;
            uint bufferSize = cm.m_citizens.m_size;
            if (bufferSize <= 1) return null;

            int sampled = 0;
            int tries = 0;
            var scoreTable = BuildVoteScoreTable();
            SharedVoteContext sharedContext =
                CreateSharedVoteContext(Singleton<EconomyManager>.instance);
            while (sampled < maxSamples && tries < maxSamples * 8)
            {
                tries++;
                uint citizenId = (uint)_samplingRng.Next(1, (int)bufferSize);
                var citizen = cm.m_citizens.m_buffer[citizenId];
                if ((citizen.m_flags & Citizen.Flags.Created) == 0 ||
                    (citizen.m_flags & Citizen.Flags.DummyTraffic) != 0)
                    continue;

                Citizen.AgeGroup ageGroup = Citizen.GetAgeGroup(citizen.m_age);
                if (ageGroup == Citizen.AgeGroup.Child || ageGroup == Citizen.AgeGroup.Teen)
                    continue;

                List<KeyValuePair<Grievance, float>> grievances =
                    Compute(ref citizen, em, sharedContext);
                float totalGrievanceWeight = 0f;
                for (int i = 0; i < grievances.Count; i++)
                    totalGrievanceWeight += grievances[i].Value;

                if (totalGrievanceWeight > 0f)
                {
                    for (int partyId = 0; partyId < partyCount; partyId++)
                    {
                        for (int i = 0; i < grievances.Count; i++)
                        {
                            KeyValuePair<Grievance, float> grievance = grievances[i];
                            float normalizedWeight = grievance.Value / totalGrievanceWeight;
                            contributions[partyId, (int)grievance.Key] +=
                                ElectionEngine.GrievanceVoteScoreWeight * normalizedWeight *
                                scoreTable[partyId, (int)grievance.Key];
                        }
                    }
                }
                sampled++;
            }

            if (sampled == 0) return null;
            for (int partyId = 0; partyId < partyCount; partyId++)
            {
                for (int grievanceId = 0; grievanceId < grievanceCount; grievanceId++)
                    contributions[partyId, grievanceId] /= sampled;
            }
            return contributions;
        }
    }
}
