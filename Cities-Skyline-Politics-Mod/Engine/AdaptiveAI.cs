using System;
using System.Collections.Generic;
using ColossalFramework;
using UnityEngine;

namespace PoliticsMod
{
    public static class AdaptiveAI
    {
        /// <summary>
        /// Evaluates current city-wide grievances and makes AI parties adjust 
        /// their tax and budget modifiers according to their economic/social ideology.
        /// </summary>
        public static void RunPlatformAdaptation()
        {
            var st = PoliticsState.Instance;
            if (st == null || Config.Parties == null) return;

            // Determine the player's party (lead party of the current coalition)
            int playerPartyId = -1;
            if (st.Phase == ElectionPhase.Governing && st.CoalitionPartyIds != null && st.CoalitionPartyIds.Count > 0)
            {
                playerPartyId = st.CoalitionPartyIds[0];
            }

            if (st.LastResult == null || st.LastResult.VotesByGrievance == null) return;
            int[] grievanceVotes = st.LastResult.VotesByGrievance;

            // Find the top two grievances driving voters right now
            var sortedGrievances = new List<KeyValuePair<Grievance, int>>();
            for (int i = 1; i < grievanceVotes.Length; i++) // Skip Grievance.None (0)
            {
                sortedGrievances.Add(new KeyValuePair<Grievance, int>((Grievance)i, grievanceVotes[i]));
            }
            sortedGrievances.Sort((x, y) => y.Value.CompareTo(x.Value));

            if (sortedGrievances.Count < 2) return;
            Grievance topG1 = sortedGrievances[0].Key;
            Grievance topG2 = sortedGrievances[1].Key;

            PoliticsUserMod.Log($"[Adaptive AI] Top election grievances were {topG1} and {topG2}. Adjusting AI platforms...");

            for (int i = 0; i < Config.Parties.Length; i++)
            {
                // The player is bound by their own choices, do not auto-adapt them!
                if (i == playerPartyId) continue; 

                AdaptPartyPlatform(Config.Parties[i], topG1, topG2);
            }
        }

        private static void AdaptPartyPlatform(PartyDef party, Grievance g1, Grievance g2)
        {
            float econ = party.Ideology.x;  // -1 (Left) to +1 (Right)
            float social = party.Ideology.y;// -1 (Progressive) to +1 (Traditional)
            var m = party.Modifiers;

            Action<Grievance> applyShift = (g) =>
            {
                switch (g)
                {
                    case Grievance.HighTaxes:
                        if (econ > -0.2f) // Centrist & Right-wing cut taxes
                        {
                            m.TaxDeltaRes = Mathf.Clamp(m.TaxDeltaRes - 1, -15, 15);
                            m.TaxDeltaCom = Mathf.Clamp(m.TaxDeltaCom - 1, -15, 15);
                            m.TaxDeltaInd = Mathf.Clamp(m.TaxDeltaInd - 1, -15, 15);
                        }
                        else // Left-wing trims luxury spending slightly instead of cutting taxes
                        {
                            m.BudgetDeltaBeautification = Mathf.Clamp(m.BudgetDeltaBeautification - 2, -30, 30);
                        }
                        break;

                    case Grievance.PoorHealth:
                        if (econ < 0.2f) // Left/Centrists boost healthcare spending, fund it with residential tax
                        {
                            m.BudgetDeltaHealth = Mathf.Clamp(m.BudgetDeltaHealth + 3, -25, 40);
                            if (m.BudgetDeltaHealth > 10) m.TaxDeltaRes = Mathf.Clamp(m.TaxDeltaRes + 1, -15, 15);
                        }
                        else // Right-wing cuts taxes to facilitate private care
                        {
                            m.TaxDeltaRes = Mathf.Clamp(m.TaxDeltaRes - 1, -15, 15);
                        }
                        break;

                    case Grievance.HighCrime:
                        if (econ < 0.2f) // Left-wing funds police increases
                        {
                            m.BudgetDeltaPolice = Mathf.Clamp(m.BudgetDeltaPolice + 3, -25, 40);
                        }
                        else // Right-wing pumps police budgets, offset by welfare/beauty cuts
                        {
                            m.BudgetDeltaPolice = Mathf.Clamp(m.BudgetDeltaPolice + 4, -25, 40);
                            m.BudgetDeltaBeautification = Mathf.Clamp(m.BudgetDeltaBeautification - 3, -30, 30);
                        }
                        break;

                    case Grievance.PoorEducation:
                        if (econ < 0.3f) // Progressives/Centrists increase educational spending
                        {
                            m.BudgetDeltaEducation = Mathf.Clamp(m.BudgetDeltaEducation + 3, -25, 40);
                        }
                        else // Right-wing reduces commercial taxes to stimulate jobs instead of funding schools
                        {
                            m.TaxDeltaCom = Mathf.Clamp(m.TaxDeltaCom - 1, -15, 15);
                        }
                        break;

                    case Grievance.Unemployed:
                        if (econ > -0.1f) // Right-wing cuts commercial/industrial taxes to spark employment
                        {
                            m.TaxDeltaInd = Mathf.Clamp(m.TaxDeltaInd - 2, -15, 15);
                            m.TaxDeltaOff = Mathf.Clamp(m.TaxDeltaOff - 2, -15, 15);
                        }
                        else // Left-wing directly funds public jobs through road/industry investments
                        {
                            m.BudgetDeltaIndustry = Mathf.Clamp(m.BudgetDeltaIndustry + 3, -25, 40);
                            m.BudgetDeltaRoads = Mathf.Clamp(m.BudgetDeltaRoads + 2, -25, 40);
                        }
                        break;

                    case Grievance.Pollution:
                        if (social < 0f) // Social progressives / environmentalists lower pollution via platforms
                        {
                            m.BudgetDeltaIndustry = Mathf.Clamp(m.BudgetDeltaIndustry - 3, -30, 30);
                            m.PollutionMultiplier = Mathf.Clamp(m.PollutionMultiplier - 0.05f, 0.5f, 1.5f);
                        }
                        break;
                }
            };

            applyShift(g1);
            applyShift(g2);

            ReinInOverpromise(party);
        }

        private struct PlatformLine
        {
            public int Value;
            public float Excess;
            public bool IsTax;
            public Action<int> Set;
        }

        /// <summary>
        /// Pulls a party's maxed-out promises back toward what voters find
        /// believable. Each party tolerates roughly one maxed-out line, with
        /// some spread, and gives up whichever lines chance picks.
        /// </summary>
        private static void ReinInOverpromise(PartyDef party)
        {
            var m = party.Modifiers;
            if (m == null) return;

            float tolerated = Grievances.OverpromiseFreeLines *
                (0.5f + 0.8f * (float)ElectionEngine.Rng.NextDouble());

            var lines = new List<PlatformLine>();
            AddLine(lines, m.BudgetDeltaEducation, false, v => m.BudgetDeltaEducation = v);
            AddLine(lines, m.BudgetDeltaHealth, false, v => m.BudgetDeltaHealth = v);
            AddLine(lines, m.BudgetDeltaPolice, false, v => m.BudgetDeltaPolice = v);
            AddLine(lines, m.BudgetDeltaTransport, false, v => m.BudgetDeltaTransport = v);
            AddLine(lines, m.BudgetDeltaBeautification, false, v => m.BudgetDeltaBeautification = v);
            AddLine(lines, m.BudgetDeltaGarbage, false, v => m.BudgetDeltaGarbage = v);
            AddLine(lines, m.BudgetDeltaWater, false, v => m.BudgetDeltaWater = v);
            AddLine(lines, m.BudgetDeltaElectricity, false, v => m.BudgetDeltaElectricity = v);
            AddLine(lines, m.BudgetDeltaFire, false, v => m.BudgetDeltaFire = v);
            AddLine(lines, m.BudgetDeltaRoads, false, v => m.BudgetDeltaRoads = v);
            AddLine(lines, m.BudgetDeltaIndustry, false, v => m.BudgetDeltaIndustry = v);
            AddLine(lines, m.TaxDeltaRes, true, v => m.TaxDeltaRes = v);
            AddLine(lines, m.TaxDeltaCom, true, v => m.TaxDeltaCom = v);
            AddLine(lines, m.TaxDeltaInd, true, v => m.TaxDeltaInd = v);
            AddLine(lines, m.TaxDeltaOff, true, v => m.TaxDeltaOff = v);

            float excess = 0f;
            for (int i = 0; i < lines.Count; i++) excess += lines[i].Excess;

            while (excess > tolerated && lines.Count > 0)
            {
                // Choose a line to soften, weighted by how maxed out it is.
                float roll = (float)ElectionEngine.Rng.NextDouble() * excess;
                int pick = 0;
                while (pick < lines.Count - 1 && roll >= lines[pick].Excess)
                {
                    roll -= lines[pick].Excess;
                    pick++;
                }

                PlatformLine line = lines[pick];
                lines.RemoveAt(pick);
                excess -= line.Excess;

                int believable = line.IsTax
                    ? (int)Grievances.BelievableTaxDelta
                    : (int)Grievances.BelievableBudgetDelta;
                int magnitude = (int)(believable * (0.4f + 0.6f * (float)ElectionEngine.Rng.NextDouble()));
                line.Set(line.Value < 0 ? -magnitude : magnitude);
            }
        }

        private static void AddLine(List<PlatformLine> lines, int value, bool isTax, Action<int> set)
        {
            float excess = isTax
                ? Grievances.GetTaxExcess(value)
                : Grievances.GetBudgetExcess(value);
            if (excess <= 0f) return;
            lines.Add(new PlatformLine { Value = value, Excess = excess, IsTax = isTax, Set = set });
        }

        /// <summary>
        /// Coalition partners judge whether their cabinet share and association
        /// with the government justify risking a confidence vote.
        /// </summary>
        public static void CheckCoalitionStability()
        {
            var st = PoliticsState.Instance;
            if (st == null || st.Phase != ElectionPhase.Governing) return;
            if (st.CoalitionPartyIds == null || st.CoalitionPartyIds.Count == 0) return;
            if (st.CurrentSupport == null || st.CurrentSupport.Length == 0) return;

            int leadPartyId = st.CoalitionPartyIds[0];
            if (leadPartyId < 0 || leadPartyId >= Config.Parties.Length ||
                leadPartyId >= st.CurrentSupport.Length)
                return;
            float coalitionElectionShare = 0f;
            float coalitionCurrentShare = 0f;
            for (int coalitionIndex = 0;
                coalitionIndex < st.CoalitionPartyIds.Count;
                coalitionIndex++)
            {
                int coalitionPartyId = st.CoalitionPartyIds[coalitionIndex];
                if (coalitionPartyId < 0 ||
                    coalitionPartyId >= st.CurrentSupport.Length)
                    continue;
                coalitionCurrentShare += st.CurrentSupport[coalitionPartyId];
                if (st.LastResult?.VoteShareByParty != null &&
                    coalitionPartyId < st.LastResult.VoteShareByParty.Length)
                    coalitionElectionShare +=
                        st.LastResult.VoteShareByParty[coalitionPartyId];
                else
                    coalitionElectionShare += st.CurrentSupport[coalitionPartyId];
            }
            float coalitionPopularityDecline = Mathf.Max(0f,
                coalitionElectionShare - coalitionCurrentShare);
            float[] projectedPolling =
                CampaignFinance.EstimatePollingAfterSpendingAvailableFunds(st.CurrentSupport);

            for (int i = 1; i < st.CoalitionPartyIds.Count; i++)
            {
                int partnerId = st.CoalitionPartyIds[i];
                if (partnerId < 0 || partnerId >= Config.Parties.Length ||
                    partnerId >= st.CurrentSupport.Length || partnerId >= st.CurrentSeats.Length)
                    continue;
                var partnerDef = Config.Parties[partnerId];

                if (!IsPartnerPoisedToDefect(st, partnerId, projectedPolling)) continue;

                bool confidenceLikelyPass =
                    Parliament.CanCallNoConfidenceVote(partnerId);

                float satisfactionRisk, pollingRisk;
                float exitRisk = GetCoalitionExitRisk(st, partnerId, projectedPolling,
                    out satisfactionRisk, out pollingRisk);
                float dailyExitChance = 0.005f + exitRisk * 0.05f +
                    (confidenceLikelyPass ? 0.025f : 0f) +
                    Mathf.Clamp01(coalitionPopularityDecline / 0.20f) * 0.02f;
                if (ElectionEngine.Rng.NextDouble() >= dailyExitChance) continue;
                
                // Tabling a confidence vote ends the partner's coalition membership
                // before the house vote is counted.
                bool motionPassed = Parliament.RunVote("Vote of No Confidence",
                    VoteType.NoConfidence, null, null, betrayingPartyId: partnerId);
                if (motionPassed)
                    return;

                if (st.Phase != ElectionPhase.Governing ||
                    st.CoalitionPartyIds == null ||
                    !st.CoalitionPartyIds.Contains(partnerId))
                    return;

                var previousCoalition = new List<int>(st.CoalitionPartyIds);
                st.CoalitionPartyIds.RemoveAt(i);
                ElectionEngine.RecordCoalitionTimelineChanges(st, previousCoalition,
                    st.CoalitionPartyIds);
                int coalitionSeats = 0;
                for (int memberIndex = 0; memberIndex < st.CoalitionPartyIds.Count; memberIndex++)
                {
                    int memberId = st.CoalitionPartyIds[memberIndex];
                    if (memberId >= 0 && memberId < st.CurrentSeats.Length)
                        coalitionSeats += st.CurrentSeats[memberId];
                }

                bool minorityGovernment = coalitionSeats < ElectionEngine.GetCurrentSeatMajorityThreshold();
                string message = partnerDef.ShortName + " leaves the coalition. The government " +
                    (minorityGovernment
                        ? "is now a minority government (" + coalitionSeats + " seats)."
                        : "retains its majority with " + coalitionSeats + " seats.");
                ElectionEngine.ShowToast(message);
                ElectionEngine.PostChirp("City News", message, 1u);
                PoliticsUserMod.LogAlways("[Coalition] " + message);
                HarmonyPatcher.RefreshBuildingColors();
                ElectionArchive.Write(st.History);
                break;
            }

            if (projectedPolling == null) return;

            int challengerId = FindConfidenceChallenger(st, projectedPolling);
            if (challengerId < 0 ||
                ElectionEngine.Rng.NextDouble() >= 0.08)
                return;

            // Silently call the vote. The player will only be notified by the result.
            Parliament.RunVote("Vote of No Confidence", VoteType.NoConfidence,
                null, null, betrayingPartyId: challengerId);
        }

        /// <summary>
        /// True when an AI party could table a no-confidence motion today: a
        /// coalition partner is poised to walk out, or an opposition party is
        /// positioned to call one.
        /// </summary>
        public static bool IsConfidenceVoteImminent()
        {
            var st = PoliticsState.Instance;
            if (st == null || st.Phase != ElectionPhase.Governing) return false;
            if (st.CoalitionPartyIds == null || st.CoalitionPartyIds.Count == 0) return false;
            if (st.CurrentSeats == null || st.CurrentSupport == null) return false;
            if (st.NoConfidenceVoteCooldownRemaining > 0f) return false;

            for (int i = 1; i < st.CoalitionPartyIds.Count; i++)
            {
                if (IsPartnerPoisedToDefect(st, st.CoalitionPartyIds[i],
                    CampaignFinance.EstimatePollingAfterSpendingAvailableFunds(st.CurrentSupport))) return true;
            }

            return FindConfidenceChallenger(st,
                CampaignFinance.EstimatePollingAfterSpendingAvailableFunds(st.CurrentSupport)) >= 0;
        }

        // Below this a partner is not thinking about leaving at all.
        private const float MinimumExitRisk = 0.08f;

        /// <summary>
        /// How likely a coalition party is to walk out of the government. It
        /// combines two risks so that either alone can be enough: how
        /// discontented the party is, and how much its own polling has risen
        /// since the election. A happy party still leaves if an early election
        /// would pay off handsomely.
        /// </summary>
        public static float GetCoalitionExitRisk(PoliticsState st, int partyId,
            float[] projectedPolling, out float satisfactionRisk, out float pollingRisk)
        {
            satisfactionRisk = 0f;
            pollingRisk = 0f;
            if (st == null || st.CurrentSupport == null || partyId < 0 ||
                partyId >= st.CurrentSupport.Length || partyId >= Config.Parties.Length)
                return 0f;

            satisfactionRisk = Mathf.Clamp01(
                (CabinetEngine.GetPartyDissatisfaction(partyId) - 0.25f) / 0.45f);

            float electionShare = st.LastResult != null &&
                st.LastResult.VoteShareByParty != null &&
                partyId < st.LastResult.VoteShareByParty.Length
                ? st.LastResult.VoteShareByParty[partyId]
                : st.CurrentSupport[partyId];
            float forecastShare = projectedPolling != null && partyId < projectedPolling.Length
                ? projectedPolling[partyId]
                : st.CurrentSupport[partyId];
            float surge = forecastShare - electionShare;

            bool pollingLeader = projectedPolling != null;
            for (int otherParty = 0; pollingLeader && otherParty < projectedPolling.Length; otherParty++)
            {
                if (otherParty != partyId && projectedPolling[otherParty] >= forecastShare)
                    pollingLeader = false;
            }

            pollingRisk = Mathf.Clamp01(
                Mathf.Clamp01((surge - 0.03f) / 0.12f) + (pollingLeader ? 0.10f : 0f));
            return 1f - (1f - satisfactionRisk) * (1f - pollingRisk);
        }

        private static bool IsPartnerPoisedToDefect(PoliticsState st, int partnerId,
            float[] projectedPolling)
        {
            if (partnerId < 0 || partnerId >= Config.Parties.Length ||
                partnerId >= st.CurrentSupport.Length || partnerId >= st.CurrentSeats.Length)
                return false;

            float satisfactionRisk, pollingRisk;
            float exitRisk = GetCoalitionExitRisk(st, partnerId, projectedPolling,
                out satisfactionRisk, out pollingRisk);
            if (exitRisk < MinimumExitRisk) return false;
            if (st.NoConfidenceVoteCooldownRemaining > 0f) return false;

            // A party that is fairly content only walks out when its own polling
            // makes an early election worth the risk.
            if (satisfactionRisk < 0.5f && pollingRisk < 0.5f)
                return false;

            return CampaignFinance.GetCampaignReadiness(partnerId) >= 1f;
        }

        private static int FindConfidenceChallenger(PoliticsState st,
            float[] projectedPolling)
        {
            int challengerId = -1;
            float challengerPolling = float.MinValue;
            if (projectedPolling == null) return challengerId;

            for (int partyId = 0; partyId < Config.Parties.Length; partyId++)
            {
                if (st.CoalitionPartyIds.Contains(partyId) ||
                    partyId >= st.CurrentSeats.Length || st.CurrentSeats[partyId] <= 0 ||
                    partyId >= projectedPolling.Length)
                    continue;

                float electionShare = st.LastResult != null &&
                    st.LastResult.VoteShareByParty != null &&
                    partyId < st.LastResult.VoteShareByParty.Length
                    ? st.LastResult.VoteShareByParty[partyId]
                    : st.CurrentSupport[partyId];
                float forecastShare = projectedPolling[partyId];
                bool significantGain = forecastShare - electionShare >= 0.03f;
                bool pollingLeader = true;
                for (int otherParty = 0; otherParty < projectedPolling.Length; otherParty++)
                {
                    if (otherParty != partyId && projectedPolling[otherParty] >= forecastShare)
                    {
                        pollingLeader = false;
                        break;
                    }
                }

                if ((!significantGain && !pollingLeader) ||
                    forecastShare <= challengerPolling)
                    continue;
                challengerId = partyId;
                challengerPolling = forecastShare;
            }

            return challengerId;
        }

    }
}
