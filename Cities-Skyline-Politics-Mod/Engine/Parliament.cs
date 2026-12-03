using System;
using System.Collections.Generic;
using System.Text;
using ColossalFramework;
using UnityEngine;

namespace PoliticsMod
{
    public enum VoteType { StandardBill, Budget, NoConfidence, ConfidencePolicy, CapitalProgram, ConfidenceCapitalProgram }

    public static class Parliament
    {
        private const float NoConfidenceVoteCooldownDays = 7f;

        private static bool SignDiff(int a, int b) => Math.Sign(a) != Math.Sign(b) && a != 0 && b != 0;

        /// <summary>
        /// Checks eligibility to table a vote of no confidence.
        /// </summary>
        public static bool CanCallNoConfidenceVote(int callingPartyId)
        {
            var st = PoliticsState.Instance;
            if (st == null || st.Phase != ElectionPhase.Governing) return false;
            if (st.CurrentSeats == null || callingPartyId < 0 || callingPartyId >= st.CurrentSeats.Length) return false;
            if (st.CurrentSeats[callingPartyId] <= 0) return false;

            if (st.NoConfidenceVoteCooldownRemaining > 0f) return false;

            int playerPartyId = st.CoalitionPartyIds != null && st.CoalitionPartyIds.Count > 0
                ? st.CoalitionPartyIds[0]
                : -1;
            if (callingPartyId == playerPartyId) return false;

            return EvaluateConfidenceVoteProspects(callingPartyId, playerPartyId);
        }

        private static bool EvaluateConfidenceVoteProspects(int betrayingPartyId, int playerPartyId)
        {
            var st = PoliticsState.Instance;
            int totalSeatsInHouse = ElectionEngine.GetCurrentSeatCount();
            if (totalSeatsInHouse <= 0) return false;

            int estimatedYes = 0;
            int estimatedNo = 0;

            float[] projectedPolling = CampaignFinance.EstimatePollingAfterSpendingAvailableFunds(st.CurrentSupport);

            for (int i = 0; i < Config.Parties.Length; i++)
            {
                int seats = st.CurrentSeats[i];
                if (seats <= 0) continue;

                var party = Config.Parties[i];
                bool isGovt = st.CoalitionPartyIds != null && st.CoalitionPartyIds.Contains(i);
                bool isPlayer = (i == playerPartyId);
                bool isBetrayer = (i == betrayingPartyId);

                float currentPolling = st.CurrentSupport != null && i < st.CurrentSupport.Length ? st.CurrentSupport[i] : 0f;
                float electionShare = st.LastResult != null && st.LastResult.VoteShareByParty != null && i < st.LastResult.VoteShareByParty.Length ? st.LastResult.VoteShareByParty[i] : 0f;
                float forecastPolling = projectedPolling != null && i < projectedPolling.Length ? projectedPolling[i] : currentPolling;
                float pollingSurge = forecastPolling - electionShare;

                bool pollingAdvantage = pollingSurge >= 0.03f;
                if (!pollingAdvantage && projectedPolling != null)
                {
                    pollingAdvantage = true;
                    for (int otherParty = 0; otherParty < projectedPolling.Length; otherParty++)
                    {
                        if (otherParty != i && projectedPolling[otherParty] >= forecastPolling)
                        {
                            pollingAdvantage = false;
                            break;
                        }
                    }
                }

                bool terrifiedOfElection = !pollingAdvantage;
                bool seeksEarlyElection = !isPlayer && pollingAdvantage;

                int leaderStance = -1;
                if (isPlayer) leaderStance = -1;
                else if (isGovt && !isBetrayer) leaderStance = -1;
                else leaderStance = 1;

                if (seeksEarlyElection && !isBetrayer) leaderStance = 1;
                if (terrifiedOfElection && !isBetrayer) leaderStance = -1;

                if (leaderStance == 1) estimatedYes += seats;
                else if (leaderStance == -1) estimatedNo += seats;
            }

            int acceptableMargin = Mathf.CeilToInt(totalSeatsInHouse * 0.05f);
            return estimatedYes >= (estimatedNo - acceptableMargin);
        }

        public static bool RunVote(string billName, VoteType type, PolicyModifiers proposedMods, 
            HashSet<DistrictPolicies.Policies> proposedPolicies = null, long projectedNetBalance = 0, 
            int betrayingPartyId = -1, InfraPortfolioType capitalPortfolio = InfraPortfolioType.None, long capitalBudget = 0)
        {
            var st = PoliticsState.Instance;
            if (st == null || st.Phase != ElectionPhase.Governing) return false;

            if (type == VoteType.NoConfidence && !CanCallNoConfidenceVote(betrayingPartyId))
            {
                return false;
            }

            // Ensure caucus models exist and align with current seat allocation
            CaucusEngine.EnsureCaucuses();

            bool betrayerLeftCoalition = false;
            string betrayerName = "";

            if (type == VoteType.NoConfidence)
            {
                st.NoConfidenceVoteCooldownRemaining = NoConfidenceVoteCooldownDays;

                // --- COALITION PARTNER DEPARTURE LOGIC ---
                // If a coalition partner tables a vote of no confidence against the PM,
                // they leave the governing coalition immediately upon tabling the motion.
                if (betrayingPartyId >= 0 && st.CoalitionPartyIds != null && st.CoalitionPartyIds.Contains(betrayingPartyId))
                {
                    var previousCoalition = new List<int>(st.CoalitionPartyIds);
                    betrayerLeftCoalition = true;
                    betrayerName = (betrayingPartyId < Config.Parties.Length) ? Config.Parties[betrayingPartyId].ShortName : "Coalition Partner";

                    st.CoalitionPartyIds.Remove(betrayingPartyId);
                    ElectionEngine.RecordCoalitionTimelineChanges(st,
                        previousCoalition, st.CoalitionPartyIds);

                    ElectionEngine.ShowToast($"COALITION RUPTURE: {betrayerName} has walked out of the government and tabled a Vote of No Confidence!");
                    ElectionEngine.PostChirp("City News", $"⚡ COALITION CRISIS: {betrayerName} has withdrawn from the governing coalition and tabled a motion of no confidence against the Prime Minister! #Collapse", 1u);
                    PoliticsUserMod.Log($"[Parliament] {betrayerName} walked out of the coalition and tabled a No Confidence vote.");
                }
            }

            // Auto-detect portfolio from bill title if not explicitly provided
            if (capitalPortfolio == InfraPortfolioType.None)
            {
                capitalPortfolio = DetectPortfolioFromName(billName);
            }

            int totalYes = 0, totalNo = 0, totalAbstain = 0;
            var rng = ElectionEngine.Rng;
            int playerPartyId = st.CoalitionPartyIds != null && st.CoalitionPartyIds.Count > 0
                ? st.CoalitionPartyIds[0]
                : -1;

            bool isConfidenceVote = (type == VoteType.Budget || type == VoteType.NoConfidence ||
                type == VoteType.ConfidencePolicy || type == VoteType.ConfidenceCapitalProgram);
            int callingPartyId = type == VoteType.NoConfidence
                ? betrayingPartyId
                : (type == VoteType.Budget || type == VoteType.ConfidencePolicy ||
                    type == VoteType.ConfidenceCapitalProgram ? playerPartyId : -1);

            int[] partyYes = new int[Config.Parties.Length];
            int[] partyNo = new int[Config.Parties.Length];
            int[] partyAbs = new int[Config.Parties.Length];
            float[] projectedPolling = CampaignFinance.EstimatePollingAfterSpendingAvailableFunds(st.CurrentSupport);
            int projectedLeader = -1;
            bool projectedLeaderIsUnique = false;
            float highestProjectedShare = float.MinValue;
            if (projectedPolling != null && projectedPolling.Length > 0)
            {
                for (int i = 0; i < projectedPolling.Length; i++)
                {
                    if (projectedPolling[i] > highestProjectedShare)
                    {
                        highestProjectedShare = projectedPolling[i];
                        projectedLeader = i;
                        projectedLeaderIsUnique = true;
                    }
                    else if (projectedPolling[i] == highestProjectedShare)
                    {
                        projectedLeaderIsUnique = false;
                    }
                }
            }

            for (int i = 0; i < Config.Parties.Length; i++)
            {
                int seats = (st.CurrentSeats != null && i < st.CurrentSeats.Length) ? st.CurrentSeats[i] : 0;
                if (seats <= 0) continue;

                var party = Config.Parties[i];
                bool isGovt = st.CoalitionPartyIds != null && st.CoalitionPartyIds.Contains(i);
                bool isPlayer = (i == playerPartyId);
                bool isBetrayer = (i == betrayingPartyId);

                // 1. Polling & Strategic Calculations
                float currentPolling = st.CurrentSupport != null && i < st.CurrentSupport.Length ? st.CurrentSupport[i] : 0f;
                float electionShare = st.LastResult != null && st.LastResult.VoteShareByParty != null && i < st.LastResult.VoteShareByParty.Length ? st.LastResult.VoteShareByParty[i] : 0f;
                float forecastPolling = projectedPolling != null && i < projectedPolling.Length ? projectedPolling[i] : currentPolling;
                float pollingSurge = forecastPolling - electionShare;

                bool pollingAdvantage = pollingSurge >= 0.03f;
                if (!pollingAdvantage && projectedPolling != null)
                {
                    if (i < projectedPolling.Length)
                        pollingAdvantage = projectedLeaderIsUnique && projectedLeader == i;
                    else
                        pollingAdvantage = projectedPolling.Length == 0 ||
                            highestProjectedShare < forecastPolling;
                }

                bool mpFearsForSeat = (pollingSurge <= -0.04f);
                bool terrifiedOfElection = !pollingAdvantage;
                bool seeksEarlyElection = !isPlayer && pollingAdvantage;

                // 2. Whip / Official Leader Stance
                int leaderStance = -1;

                if (type == VoteType.NoConfidence)
                {
                    if (isPlayer) leaderStance = -1; // Defend government
                    else if (isGovt && !isBetrayer) leaderStance = -1; // Defend government
                    else leaderStance = 1; // Opposition & Betrayer vote YEA to bring down PM

                    if (seeksEarlyElection && !isBetrayer) leaderStance = 1;
                    if (terrifiedOfElection && !isBetrayer) leaderStance = -1;
                }
                else
                {
                    if (isPlayer)
                    {
                        leaderStance = 1;
                    }
                    else if (isGovt)
                    {
                        int reversals = CalculatePartyReversals(party, proposedMods, proposedPolicies, capitalPortfolio, projectedNetBalance, capitalBudget);
                        if (reversals >= 3) leaderStance = -1;
                        else if (reversals == 2 && seeksEarlyElection) leaderStance = -1;
                        else if (reversals == 2) leaderStance = 0;
                        else leaderStance = 1;

                        if ((type == VoteType.Budget || type == VoteType.ConfidencePolicy ||
                            type == VoteType.ConfidenceCapitalProgram) && seeksEarlyElection)
                            leaderStance = -1;
                    }
                    else
                    {
                        int reversals = CalculatePartyReversals(party, proposedMods, proposedPolicies, capitalPortfolio, projectedNetBalance, capitalBudget);
                        if (seeksEarlyElection)
                        {
                            leaderStance = -1;
                        }
                        else if (reversals >= 1)
                        {
                            leaderStance = -1;
                        }
                        else
                        {
                            leaderStance = (party.Ideology.x < 0f && capitalPortfolio == InfraPortfolioType.PublicTransit) ? 1 : 0;
                        }

                        if (isConfidenceVote && terrifiedOfElection && leaderStance == -1)
                            leaderStance = 0;
                    }
                }

                // 3. Individual MP Conscience & Rebellion Check
                var caucus = (st.Caucuses != null && i < st.Caucuses.Count) ? st.Caucuses[i] : null;
                int caucusMembers = (caucus != null && caucus.Members != null) ? caucus.Members.Count : 0;

                for (int s = 0; s < seats; s++)
                {
                    MemberOfParliament mp = (s < caucusMembers) ? caucus.Members[s] : null;
                    int mpVote = leaderStance;
                    int objections = 0;

                    if (mp != null)
                    {
                        objections = CalculateMpObjections(mp, proposedMods, proposedPolicies, capitalPortfolio, projectedNetBalance, capitalBudget);
                        bool isRebel = false;

                        // --- SELF-PRESERVATION DOCTRINE ---
                        // On confidence & supply votes, government backbenchers refuse to bring down their own government.
                        // They prioritize survival in office and save their anger for an internal leadership challenge.
                        if (isConfidenceVote && isGovt)
                        {
                            int govSafeVote = (type == VoteType.NoConfidence) ? -1 : 1;

                            if (objections >= 3 && mp.Discontent >= 0.85f)
                            {
                                // At extreme discontent and multiple broken promises, they abstain in protest at most
                                mpVote = 0;
                                isRebel = true;
                            }
                            else
                            {
                                // Hold nose and vote with the government
                                mpVote = govSafeVote;
                                isRebel = false;
                            }

                            // Whipped vote discontent penalty: anger builds internally towards a spill
                            if (objections > 0)
                            {
                                mp.WhippedAgainstCount++;
                                float panicMultiplier = mpFearsForSeat ? 1.5f : 1.0f;
                                mp.Discontent = Mathf.Clamp01(mp.Discontent + (objections * 0.065f * panicMultiplier));
                            }
                        }
                        else
                        {
                            // Standard legislative conscience resolution for opposition or standard bills
                            mpVote = ResolveMpVote(mp, leaderStance, objections, seeksEarlyElection, mpFearsForSeat, out isRebel);

                            if (isRebel && mpVote != leaderStance && objections > 0)
                            {
                                mp.WhippedAgainstCount++;
                                float panicMultiplier = mpFearsForSeat ? 1.5f : 1.0f;
                                mp.Discontent = Mathf.Clamp01(mp.Discontent + (objections * 0.065f * panicMultiplier));
                            }
                        }
                    }
                    else
                    {
                        // Safe fallback if caucus is still initializing
                        float baseRebelChance = isPlayer ? 0.02f : (isGovt ? 0.06f : 0.12f);
                        float rebelChance = Mathf.Clamp(baseRebelChance + (mpFearsForSeat ? 0.10f : 0f), 0.02f, 0.95f);
                        if (rng.NextDouble() < rebelChance)
                        {
                            if (isConfidenceVote && isGovt)
                            {
                                // Government backbenchers abstain at most on confidence
                                mpVote = 0;
                            }
                            else
                            {
                                mpVote = (leaderStance == 1) ? (seeksEarlyElection ? -1 : 0) : ((leaderStance == -1) ? 0 : -1);
                            }
                        }
                    }

                    CabinetEngine.RecordVoteOutcome(mp, objections, leaderStance, mpVote);
                    if (mpVote == 1) { totalYes++; partyYes[i]++; }
                    else if (mpVote == -1) { totalNo++; partyNo[i]++; }
                    else { totalAbstain++; partyAbs[i]++; }
                }
            }

            // 4. Denison's Rule (Speaker tie breaker: NAY)
            bool isTie = (totalYes == totalNo);
            if (isTie)
            {
                totalNo++; 
            }

            bool passed = totalYes > totalNo;
            RecordBillVote(st, billName, type, passed, totalYes, totalNo,
                totalAbstain, partyYes, partyNo, partyAbs, isTie);

            // 5. Construct Popup UI
            var sb = new StringBuilder();
            sb.AppendLine("=== Parliament Vote ===");
            sb.AppendLine($"{billName}");
            sb.AppendLine($"Result: {(passed ? "PASSED" : "FAILED")}");
            sb.AppendLine($"Total: {totalYes} YEA | {totalNo} NAY | {totalAbstain} ABS");

            if (isConfidenceVote)
            {
                string callerName = callingPartyId >= 0 && callingPartyId < Config.Parties.Length
                    ? Config.Parties[callingPartyId].ShortName + " (" + Config.Parties[callingPartyId].FullName + ")"
                    : "Unknown";
                sb.AppendLine($"Called by: {callerName}");
            }

            if (betrayerLeftCoalition)
            {
                sb.AppendLine($"[!] {betrayerName} has broken the coalition agreement and left the government.");
            }

            if (isTie)
            {
                sb.AppendLine("-----------------------");
                sb.AppendLine("⚖️ TIE DETECTED!");
                sb.AppendLine("Speaker breaks tie: NAY (Denison's Rule)");
            }

            sb.AppendLine("-----------------------");

            for (int i = 0; i < Config.Parties.Length; i++)
            {
                if (st.CurrentSeats[i] <= 0) continue;
                sb.AppendLine(string.Format("{0,-5}: {1,3} Y, {2,3} N, {3,3} A", Config.Parties[i].ShortName, partyYes[i], partyNo[i], partyAbs[i]));
            }

            PoliticsPanel.ResultsPopupText = sb.ToString();
            PoliticsPanel.ResultsPopupShownUntil = Time.realtimeSinceStartup + 15f;

            string chirp = $"Parliament Vote: {billName} {(passed ? "PASSES" : "FAILS")} ({totalYes} Y, {totalNo} N).";
            ElectionEngine.PostChirp("City News", chirp, 44u);

            // 6. Evaluate Government Survival
            bool govtCollapsed = false;
            if ((type == VoteType.Budget || type == VoteType.ConfidencePolicy ||
                type == VoteType.ConfidenceCapitalProgram) && !passed) govtCollapsed = true;
            if (type == VoteType.NoConfidence && passed) govtCollapsed = true;

            if (govtCollapsed)
            {
                if (type == VoteType.Budget) st.NeedsEmergencyBudget = true;
                ElectionEngine.PostChirp("City News", "🚨 GOVERNMENT FALLS: Prime Minister lost confidence of the house. Snap elections! #Collapse", 1u);
                SnapElectionCause cause = type == VoteType.Budget
                    ? SnapElectionCause.FailedBudgetVote
                    : SnapElectionCause.ConfidenceVote;
                ElectionEngine.TriggerCampaign(force: true, cause: cause);
            }
            else if (type == VoteType.NoConfidence && !passed)
            {
                ElectionEngine.ShowToast("CONFIDENCE MOTION DEFEATED: The Prime Minister survived the vote!");
                ElectionEngine.PostChirp("City News", "🏛️ Government survives: The vote of no confidence was defeated in Parliament. The PM remains in office with a modified government.", 44u);
            }

            return passed;
        }

        /// <summary>
        /// Standard non-confidence conscience vote resolver for an individual MP.
        /// </summary>
        private static int ResolveMpVote(MemberOfParliament mp, int leaderStance, int objections, bool seeksEarlyElection, bool mpFearsForSeat, out bool isRebel)
        {
            isRebel = false;
            if (mp == null) return leaderStance;

            // Party leaders always vote with the official stance
            if (mp.IsLeader) return leaderStance;

            // Rebellion probability scales with accumulated discontent and ideological objections
            float rebelPressure = (mp.Discontent * 0.65f) + (objections * 0.12f);
            rebelPressure += (1f - mp.PmSatisfaction) * 0.20f +
                (1f - mp.PositionSatisfaction) * 0.10f +
                mp.CareerFrustration * 0.08f;
            if (mp.MinistryRole == MinistryRole.Chancellor)
                rebelPressure += (1f - mp.PmSatisfaction) * 0.15f;
            if (mpFearsForSeat) rebelPressure += 0.15f;

            bool willRebel = rebelPressure >= 0.50f;

            if (willRebel)
            {
                isRebel = true;
                if (leaderStance == 1)
                {
                    // If whipped to vote AYE, crossing the floor means voting NAY if hungry for an election, else abstaining
                    return (seeksEarlyElection || objections >= 2) ? -1 : 0;
                }
                else if (leaderStance == -1)
                {
                    // If whipped to vote NAY on a bill they like, they abstain or cross the floor to vote AYE
                    return (objections == 0 && mp.Discontent < 0.40f) ? 1 : 0;
                }
                else
                {
                    return -1;
                }
            }

            return leaderStance;
        }

        /// <summary>
        /// Evaluates objections for an individual MP against proposed legislation based on their personal ideological coordinates.
        /// </summary>
        public static int CalculateMpObjections(
            MemberOfParliament mp,
            PolicyModifiers proposedMods,
            HashSet<DistrictPolicies.Policies> proposedPolicies,
            InfraPortfolioType capitalPortfolio,
            long projectedNetBalance,
            long capitalBudget)
        {
            if (mp == null) return 0;
            int objections = 0;
            float econ = mp.EconX;
            float social = mp.SocialY;

            // 1. Deficit Objections (Fiscal Hawks)
            if (econ > 0.10f)
            {
                if (projectedNetBalance < -5000) objections += 1;
                if (projectedNetBalance < -25000) objections += 1;
            }

            // 2. Departmental & Tax Line Objections
            if (proposedMods != null)
            {
                // Tax rate checks
                if (econ > 0.05f)
                {
                    if (proposedMods.TaxDeltaRes > 0) objections++;
                    if (proposedMods.TaxDeltaCom > 0) objections++;
                    if (proposedMods.TaxDeltaOff > 0) objections++;
                    if (proposedMods.TaxDeltaInd > 0) objections++;
                }
                else if (econ < -0.10f)
                {
                    if (proposedMods.TaxDeltaCom < 0) objections++;
                    if (proposedMods.TaxDeltaInd < 0) objections++;
                }

                // Health budget checks
                if (proposedMods.BudgetDeltaHealth < 0 && econ < 0.10f) objections++;
                if (proposedMods.BudgetDeltaHealth > 15 && econ > 0.25f) objections++;

                // Police/Order budget checks
                if (proposedMods.BudgetDeltaPolice > 10 && (social < -0.10f || econ < -0.15f)) objections++;
                if (proposedMods.BudgetDeltaPolice < -10 && social > 0.10f) objections++;

                // Education budget checks
                if (proposedMods.BudgetDeltaEducation < 0 && (social < 0.05f || econ < 0.05f)) objections++;
                if (proposedMods.BudgetDeltaEducation > 20 && econ > 0.30f) objections++;

                // Road infrastructure checks
                if (proposedMods.BudgetDeltaRoads > 15 && social < -0.15f) objections++;
                if (proposedMods.BudgetDeltaRoads < -10 && econ > 0.15f) objections++;

                // Public transit checks
                if (proposedMods.BudgetDeltaTransport < 0 && (social < 0.0f || econ < 0.0f)) objections++;
                if (proposedMods.BudgetDeltaTransport > 20 && econ > 0.30f) objections++;
            }

            // 3. District Policies
            if (proposedPolicies != null)
            {
                if (social < -0.15f && !proposedPolicies.Contains(DistrictPolicies.Policies.Recycling)) objections++;
                if (econ > 0.20f && proposedPolicies.Contains(DistrictPolicies.Policies.HeavyTrafficBan)) objections++;
            }

            // 4. Capital Portfolios
            if (capitalPortfolio != InfraPortfolioType.None)
            {
                switch (capitalPortfolio)
                {
                    case InfraPortfolioType.HighwaysAndInterchanges:
                        if (social < -0.10f || econ < -0.10f) objections += 2;
                        break;
                    case InfraPortfolioType.CivicServices:
                        if (social < -0.15f || econ < -0.15f) objections += 2;
                        break;
                    case InfraPortfolioType.PublicTransit:
                        if (econ > 0.25f) objections += 2;
                        break;
                    case InfraPortfolioType.ParksAndMonuments:
                        if (econ > 0.20f || social > 0.20f) objections += 1;
                        break;
                    case InfraPortfolioType.CampusAndIndustries:
                        if (social < -0.20f) objections += 2;
                        break;
                    case InfraPortfolioType.Education:
                        if (econ > 0.30f && capitalBudget > 120000) objections += 2;
                        break;
                }
            }

            return objections;
        }


        private static int CalculatePartyReversals(PartyDef party, PolicyModifiers proposedMods, 
            HashSet<DistrictPolicies.Policies> proposedPolicies, InfraPortfolioType capitalPortfolio, 
            long projectedNetBalance, long capitalBudget)
        {
            int reversals = 0;
            if (proposedMods != null)
            {
                if (SignDiff(proposedMods.TaxDeltaRes, party.Modifiers.TaxDeltaRes)) reversals++;
                if (SignDiff(proposedMods.TaxDeltaCom, party.Modifiers.TaxDeltaCom)) reversals++;
                if (SignDiff(proposedMods.BudgetDeltaHealth, party.Modifiers.BudgetDeltaHealth)) reversals++;
                if (SignDiff(proposedMods.BudgetDeltaPolice, party.Modifiers.BudgetDeltaPolice)) reversals++;
                if (SignDiff(proposedMods.BudgetDeltaEducation, party.Modifiers.BudgetDeltaEducation)) reversals++;
            }
            if (proposedPolicies != null)
            {
                if (party.VanillaPolicies != null) foreach (var p in party.VanillaPolicies) if (!proposedPolicies.Contains(p)) reversals++;
                if (party.OpposedPolicies != null) foreach (var p in party.OpposedPolicies) if (proposedPolicies.Contains(p)) reversals++;
            }
            if (capitalPortfolio != InfraPortfolioType.None)
            {
                reversals += CalculateCapitalPortfolioReversals(party, capitalPortfolio, projectedNetBalance, capitalBudget);
            }
            return reversals;
        }

        public static int CalculateCapitalPortfolioReversals(PartyDef party, InfraPortfolioType portfolio, long projectedNetBalance, long capitalBudget)
        {
            int penalty = 0;
            float econ = party.Ideology.x;
            float social = party.Ideology.y;

            if (econ > 0.1f)
            {
                if (projectedNetBalance < -5000) penalty += 1;
                if (projectedNetBalance < -20000) penalty += 2;
            }

            switch (portfolio)
            {
                case InfraPortfolioType.HighwaysAndInterchanges:
                    if (social < -0.1f || econ < -0.1f) penalty += 2;
                    if (econ > 0.15f) penalty -= 1;
                    break;
                case InfraPortfolioType.CivicServices:
                    if (social < -0.15f || econ < -0.15f) penalty += 2;
                    if (econ > 0.1f && social > 0.1f) penalty -= 1;
                    break;
                case InfraPortfolioType.ParksAndMonuments:
                    if (econ > 0.15f || social > 0.15f) penalty += 2;
                    if (social < -0.1f) penalty -= 1;
                    break;
                case InfraPortfolioType.PublicTransit:
                    if (econ > 0.25f) penalty += 2;
                    if (econ < -0.1f) penalty -= 1;
                    break;
                case InfraPortfolioType.CampusAndIndustries:
                    if (social < -0.2f) penalty += 2;
                    if (econ > 0.15f) penalty -= 1;
                    break;
                case InfraPortfolioType.Education:
                    if (econ > 0.3f && capitalBudget > 120000) penalty += 2;
                    if (econ < 0f || social < 0f) penalty -= 1;
                    break;
                case InfraPortfolioType.MasterExpansion:
                    if (econ > 0.2f) penalty += 1;
                    break;
            }

            return Mathf.Max(0, penalty);
        }

        private static InfraPortfolioType DetectPortfolioFromName(string billName)
        {
            if (string.IsNullOrEmpty(billName)) return InfraPortfolioType.None;
            if (billName.IndexOf("Electricity", StringComparison.OrdinalIgnoreCase) >= 0) return InfraPortfolioType.Electricity;
            if (billName.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0) return InfraPortfolioType.WaterAndSewage;
            if (billName.IndexOf("Civic", StringComparison.OrdinalIgnoreCase) >= 0 || billName.IndexOf("Police", StringComparison.OrdinalIgnoreCase) >= 0) return InfraPortfolioType.CivicServices;
            if (billName.IndexOf("Transit", StringComparison.OrdinalIgnoreCase) >= 0) return InfraPortfolioType.PublicTransit;
            if (billName.IndexOf("Campus", StringComparison.OrdinalIgnoreCase) >= 0 || billName.IndexOf("Industr", StringComparison.OrdinalIgnoreCase) >= 0) return InfraPortfolioType.CampusAndIndustries;
            if (billName.IndexOf("Park", StringComparison.OrdinalIgnoreCase) >= 0 || billName.IndexOf("Monument", StringComparison.OrdinalIgnoreCase) >= 0) return InfraPortfolioType.ParksAndMonuments;
            if (billName.IndexOf("Highway", StringComparison.OrdinalIgnoreCase) >= 0 || billName.IndexOf("Road", StringComparison.OrdinalIgnoreCase) >= 0) return InfraPortfolioType.HighwaysAndInterchanges;
            if (billName.IndexOf("Master", StringComparison.OrdinalIgnoreCase) >= 0) return InfraPortfolioType.MasterExpansion;
            if (billName.IndexOf("Education", StringComparison.OrdinalIgnoreCase) >= 0 || billName.IndexOf("School", StringComparison.OrdinalIgnoreCase) >= 0) return InfraPortfolioType.Education;
            return InfraPortfolioType.None;
        }

        private static void RecordBillVote(PoliticsState st, string billName,
            VoteType type, bool passed, int yesVotes, int noVotes, int abstainVotes,
            int[] yesVotesByParty, int[] noVotesByParty, int[] abstainVotesByParty,
            bool speakerTieBreak)
        {
            var simulation = SimulationManager.instance;
            if (simulation == null)
            {
                PoliticsUserMod.Log("Bill vote was not archived: SimulationManager is unavailable.");
                return;
            }

            var gameDate = simulation.m_currentGameTime;
            if (st.ParliamentBillHistory == null)
                st.ParliamentBillHistory = new List<ParliamentBillRecord>();

            st.ParliamentBillHistory.Add(new ParliamentBillRecord
            {
                ParliamentNumber = st.History != null ? st.History.Count : 0,
                Year = gameDate.Year,
                Month = gameDate.Month,
                Day = gameDate.Day,
                DayIndex = (int)(gameDate.Ticks / TimeSpan.TicksPerDay),
                BillName = billName ?? "",
                VoteType = type == VoteType.Budget
                    ? "Budget"
                    : type == VoteType.ConfidencePolicy
                        ? "Confidence policy"
                        : type == VoteType.ConfidenceCapitalProgram
                            ? "Confidence capital program"
                        : type == VoteType.NoConfidence
                            ? "No-confidence vote"
                            : type == VoteType.CapitalProgram
                                ? "Capital program"
                                : "Standard bill",
                Passed = passed,
                YesVotes = yesVotes,
                NoVotes = noVotes,
                AbstainVotes = abstainVotes,
                HasVoteTally = true,
                PartyNames = GetPartyShortNames(),
                YesVotesByParty = yesVotesByParty != null
                    ? (int[])yesVotesByParty.Clone()
                    : new int[0],
                NoVotesByParty = noVotesByParty != null
                    ? (int[])noVotesByParty.Clone()
                    : new int[0],
                AbstainVotesByParty = abstainVotesByParty != null
                    ? (int[])abstainVotesByParty.Clone()
                    : new int[0],
                HasPartyVoteBreakdown = yesVotesByParty != null &&
                    noVotesByParty != null && abstainVotesByParty != null,
                SpeakerTieBreak = speakerTieBreak
            });

            ElectionArchive.Write(st.History);
        }

        private static string[] GetPartyShortNames()
        {
            if (Config.Parties == null) return new string[0];
            var names = new string[Config.Parties.Length];
            for (int i = 0; i < Config.Parties.Length; i++)
                names[i] = Config.Parties[i].ShortName;
            return names;
        }
    }
}
