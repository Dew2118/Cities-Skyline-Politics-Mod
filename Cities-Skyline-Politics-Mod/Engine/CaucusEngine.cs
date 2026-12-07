// ============================================================================
// File: CaucusEngine.cs
// ============================================================================
using System;
using System.Collections.Generic;
using ColossalFramework;
using UnityEngine;

namespace PoliticsMod
{
    public static class CaucusEngine
    {
        private static readonly System.Random _spillRng = new System.Random();
        private static readonly Queue<ElectionLeadershipReview>
            _pendingElectionLeadershipReviews =
                new Queue<ElectionLeadershipReview>();
        private static float _electionLeadershipReviewDays;
        private static readonly HashSet<PartyCaucus> _normalizedCaucuses =
            new HashSet<PartyCaucus>();
        private static readonly float[] _factionCenters =
            new float[PartyCountRef.Value];
        private static readonly bool[] _hasFactionCenters =
            new bool[PartyCountRef.Value];
        private static PoliticsState _normalizationState;

        public const float SpillCooldownDurationDays = 60f;

        private sealed class ElectionLeadershipReview
        {
            public int PartyId;
            public float VoteShareChange;
            public float SeatLoss;
        }

        public static void EnsureCaucuses()
        {
            var st = PoliticsState.Instance;
            if (st == null) return;
            if (_normalizationState != st)
            {
                _normalizationState = st;
                _normalizedCaucuses.Clear();
                Array.Clear(_hasFactionCenters, 0, _hasFactionCenters.Length);
                _pendingElectionLeadershipReviews.Clear();
                _electionLeadershipReviewDays = 0f;
            }

            if (st.Caucuses == null)
            {
                st.Caucuses = new List<PartyCaucus>();
            }

            for (int pId = 0; pId < Config.Parties.Length; pId++)
            {
                int seats = (st.CurrentSeats != null && pId < st.CurrentSeats.Length) ? st.CurrentSeats[pId] : 0;
                var caucus = GetCaucus(pId);
                bool membershipChanged = false;

                if (caucus == null)
                {
                    caucus = new PartyCaucus(pId, seats);
                    st.Caucuses.Add(caucus);
                    membershipChanged = true;
                }
                else if (caucus.Members == null || caucus.Members.Count != seats)
                {
                    caucus.SynchronizeSeats(seats);
                    membershipChanged = true;
                }

                float factionCenter = Config.Parties[pId].Ideology.x;
                bool factionCenterChanged = !_hasFactionCenters[pId] ||
                    Mathf.Abs(_factionCenters[pId] - factionCenter) > 0.0001f;
                if (membershipChanged || !_normalizedCaucuses.Contains(caucus))
                    caucus.EnsureMemberNames();
                if (membershipChanged || factionCenterChanged ||
                    !_normalizedCaucuses.Contains(caucus))
                    caucus.AssignFactionIds();
                _normalizedCaucuses.Add(caucus);
                _factionCenters[pId] = factionCenter;
                _hasFactionCenters[pId] = true;
            }
        }

        public static PartyCaucus GetCaucus(int partyId)
        {
            var st = PoliticsState.Instance;
            if (st == null || st.Caucuses == null) return null;

            for (int i = 0; i < st.Caucuses.Count; i++)
            {
                if (st.Caucuses[i] != null && st.Caucuses[i].PartyId == partyId)
                    return st.Caucuses[i];
            }
            return null;
        }

        /// <summary>
        /// Daily simulation loop: calculates dynamic seat-loss panic, majority loss threats, 
        /// rank slippage penalties, election proximity multipliers, and random noise.
        /// </summary>
        /// <summary>
        /// Daily simulation loop: calculates dynamic seat-loss panic, majority loss threats, 
        /// rank slippage penalties, election proximity multipliers, and random noise.
        /// </summary>
        public static void Advance(float dayDelta)
        {
            var st = PoliticsState.Instance;
            if (st == null || dayDelta <= 0f) return;

            EnsureCaucuses();
            AdvanceElectionLeadershipReviews(dayDelta);

            float[] liveSupport = st.CurrentSupport;
            if (liveSupport == null || liveSupport.Length < Config.Parties.Length) return;

            // --- 1. Compute Parliament Size & Majority Threshold ---
            int totalParliamentSeats = 0;
            if (st.CurrentSeats != null)
            {
                for (int i = 0; i < st.CurrentSeats.Length; i++) totalParliamentSeats += st.CurrentSeats[i];
            }
            if (totalParliamentSeats <= 0) totalParliamentSeats = 100;

            // --- 2. Live Polling Normalization & 1st Place Identification ---
            float totalSupportSum = 0f;
            float maxLiveSupport = 0f;

            for (int i = 0; i < Config.Parties.Length; i++)
            {
                float supp = liveSupport[i];
                totalSupportSum += supp;
                if (supp > maxLiveSupport)
                {
                    maxLiveSupport = supp;
                }
            }
            if (totalSupportSum <= 0.0001f) totalSupportSum = 1f;

            float topSupportPct = (maxLiveSupport / totalSupportSum) * 100f;

            // Estimate Projected Seats from Live Polling
            int[] projectedSeats = new int[Config.Parties.Length];
            for (int i = 0; i < Config.Parties.Length; i++)
            {
                projectedSeats[i] = Mathf.RoundToInt((liveSupport[i] / totalSupportSum) * totalParliamentSeats);
            }

            // --- 3. Ranks & Election Proximity Curve ---
            int[] pastSeats = (st.LastResult != null && st.LastResult.SeatsByParty != null)
                ? st.LastResult.SeatsByParty
                : st.CurrentSeats;

            int[] lastElectionRank = CalculateRanks(pastSeats);
            int[] projectedRank = CalculateRanks(projectedSeats);

            bool isCampaign = st.Phase == ElectionPhase.Campaign;
            float termLength = Mathf.Max(1f, RuntimeConfig.TermLengthDays);
            float termProgress = Mathf.Clamp01(st.DaysSinceLastElection / termLength);
            float electionProximity = Mathf.Clamp01((termProgress - 0.8f) / 0.2f);
            float killingSeasonMultiplier = Mathf.Pow(electionProximity, 3f) * (isCampaign ? 0.5f : 1f);
            int incumbentPmPartyId = st.CoalitionPartyIds != null &&
                st.CoalitionPartyIds.Count > 0
                ? st.CoalitionPartyIds[0]
                : -1;

            // --- 4. Evaluate Each Party Caucus ---
            for (int pId = 0; pId < Config.Parties.Length; pId++)
            {
                var caucus = GetCaucus(pId);
                if (caucus == null || caucus.Members.Count <= 1) continue;

                var party = Config.Parties[pId];
                MemberOfParliament partyLeader = caucus.GetLeader();
                bool isPmParty = pId == incumbentPmPartyId &&
                    (st.Phase == ElectionPhase.Governing ||
                     st.Phase == ElectionPhase.Campaign);

                // PM Rotation Penalty: Each leadership change in the PM's party during this term
                // accelerates incumbent fatigue and tenure wear-and-tear by +50%
                float pmRotationMultiplier = isPmParty
                    ? 1.0f + (Mathf.Max(0, st.TermLeaderRotationsCount) * 0.10f)
                    : 1.0f;

                if (partyLeader != null)
                {
                    partyLeader.EnsureCharisma();
                    float charismaFatigueRate = Mathf.Lerp(1.25f, 0.65f, partyLeader.Charisma);
                    float effectiveFatigueRate = charismaFatigueRate * pmRotationMultiplier;

                    for (int memberIndex = 0; memberIndex < caucus.Members.Count; memberIndex++)
                    {
                        MemberOfParliament member = caucus.Members[memberIndex];
                        if (member == null) continue;
                        member.EnsureCharisma();

                        if (member == partyLeader)
                        {
                            member.LeadershipFatigue = Mathf.Clamp01(
                                member.LeadershipFatigue +
                                (dayDelta * effectiveFatigueRate) / (7.5f * termLength));
                        }
                        else
                        {
                            member.LeadershipFatigue = Mathf.Max(0f,
                                member.LeadershipFatigue -
                                member.LeadershipFatigue / termLength * dayDelta);
                        }
                    }

                    if (caucus.LeaderTenureMpId != partyLeader.Id)
                    {
                        caucus.LeaderTenureMpId = partyLeader.Id;
                        caucus.LeaderTenureDays = 0f;
                    }
                    if (isPmParty)
                    {
                        // Public tenure fatigue also ticks faster when the government keeps rotating PMs
                        caucus.LeaderTenureDays += dayDelta * effectiveFatigueRate;
                    }
                }

                // Tick spill cooldown
                if (caucus.SpillCooldownDays > 0f)
                {
                    caucus.SpillCooldownDays = Mathf.Max(0f, caucus.SpillCooldownDays - dayDelta);
                }

                int currentSeats = (st.CurrentSeats != null && pId < st.CurrentSeats.Length) ? st.CurrentSeats[pId] : 0;
                int projSeats = projectedSeats[pId];

                float seatLossRatio = 0f;
                if (currentSeats > 0 && projSeats < currentSeats)
                {
                    seatLossRatio = (float)(currentSeats - projSeats) / currentSeats;
                }

                // --- Polling Gap & Rank Pressure Calculation ---
                float mySupportPct = (liveSupport[pId] / totalSupportSum) * 100f;
                float pollingGapPct = Mathf.Max(0f, topSupportPct - mySupportPct);
                float pollDeclinePct = 0f;
                if (st.LastResult != null &&
                    st.LastResult.VoteShareByParty != null &&
                    pId < st.LastResult.VoteShareByParty.Length)
                {
                    float electionSharePct = st.LastResult.VoteShareByParty[pId] * 100f;
                    pollDeclinePct = Mathf.Max(0f, electionSharePct - mySupportPct);
                }

                int lastRank = (lastElectionRank != null && pId < lastElectionRank.Length) ? lastElectionRank[pId] : 0;
                int projRank = (projectedRank != null && pId < projectedRank.Length) ? projectedRank[pId] : 0;
                int rankDrop = Mathf.Max(0, projRank - lastRank);

                const float StrikingDistanceBuffer = 3.5f;
                const float BlowoutDeficit = 12.0f;
                float gapThreat = Mathf.Clamp01((pollingGapPct - StrikingDistanceBuffer) / (BlowoutDeficit - StrikingDistanceBuffer));

                bool isMajorContender = (lastRank <= 1) || (mySupportPct >= 20f);
                bool isWayBehind = isMajorContender
                    ? pollingGapPct >= 12f
                    : seatLossRatio >= 0.30f;
                float effectiveElectoralPressure = 0f;

                if (isMajorContender)
                {
                    float rankPenalty = rankDrop * gapThreat * 0.04f;
                    float wideDeficitPressure = Mathf.Max(0f, pollingGapPct - 6.0f) * 0.005f;
                    effectiveElectoralPressure = rankPenalty + wideDeficitPressure;
                }
                else
                {
                    effectiveElectoralPressure = Mathf.Max(0f, seatLossRatio - 0.20f) * 0.05f;
                }

                // Leadership rotations in the PM's party also lower the threshold before tenure fatigue kicks in
                float rotationTenureOffset = isPmParty ? Mathf.Max(0, st.TermLeaderRotationsCount) * 110f : 0f;
                float tenurePressure = Mathf.Clamp01(
                    ((caucus.LeaderTenureDays + rotationTenureOffset) - 500f) / 160f);
                float poorPollingPressure = Mathf.Clamp01(
                    (Mathf.Max(pollingGapPct, pollDeclinePct * 0.75f) - 4f) / 10f);
                float currentLeaderPollingPressure = Mathf.Clamp01(
                    (Mathf.Max(pollingGapPct, pollDeclinePct * 0.75f) - 2f) / 10f);
                float leaderFatiguePressure = partyLeader != null
                    ? Mathf.Clamp01(partyLeader.LeadershipFatigue)
                    : 0f;
                float fatigueElectionWindow = Mathf.Clamp01(
                    (termProgress - 0.60f) / 0.25f);
                float incumbentFatiguePressure = isPmParty
                    ? Mathf.Clamp01(tenurePressure * poorPollingPressure * fatigueElectionWindow * pmRotationMultiplier)
                    : 0f;

                // --- Leader Alienation / Blunder Factor (0.0 to 1.0) ---
                float leaderAlienation = Mathf.Clamp01(caucus.LeaderGrievanceScore);
                float blunderPanicRate = Mathf.Pow(leaderAlienation, 2.0f) * 0.05f;

                float electoralPanicRate = 0.25f * effectiveElectoralPressure * killingSeasonMultiplier;
                float fatiguePanicRate = incumbentFatiguePressure * 0.006f;

                bool isElectorallyPanicked = isWayBehind &&
                    (effectiveElectoralPressure > 0.02f) && (killingSeasonMultiplier > 0.05f);
                bool isExperiencingPanic = isElectorallyPanicked ||
                    incumbentFatiguePressure > 0.05f ||
                    (leaderAlienation > 0.45f);

                if (isExperiencingPanic)
                {
                    caucus.ConsecutivePanicDays += dayDelta;
                }
                else
                {
                    caucus.ConsecutivePanicDays = Mathf.Max(0f, caucus.ConsecutivePanicDays - (dayDelta * 2f));
                }

                float dailyDiscontentGain = (electoralPanicRate +
                    fatiguePanicRate + blunderPanicRate) * dayDelta;
                float dailyCooling = (isExperiencingPanic ? 0.002f : 0.012f) * dayDelta;

                // --- Update Backbenchers & Ministers ---
                for (int m = 0; m < caucus.Members.Count; m++)
                {
                    var mp = caucus.Members[m];
                    if (mp == null) continue;

                    if (mp.IsLeader)
                    {
                        mp.Discontent = 0f;
                        mp.CareerFrustration = 0f;
                        mp.PositionSatisfaction = 1f;
                    }
                    else
                    {
                        mp.EnsureCharisma();

                        // 1. Tick 1/3 full term cap for active ministry requests
                        mp.AdvanceMinistryRequestTimer(dayDelta, termLength);

                        // 2. Drift satisfaction toward annoyed (0.48f) while waiting on an unfulfilled request,
                        // or gradually heal toward neutral baseline (0.65f) over a full term
                        if (mp.HasMinistryRequest && mp.MinistryRole == mp.MinistryRoleAtRequest)
                        {
                            mp.PositionSatisfaction = Mathf.MoveTowards(mp.PositionSatisfaction, 0.48f, 0.02f * dayDelta);
                        }
                        else
                        {
                            mp.PositionSatisfaction = Mathf.MoveTowards(mp.PositionSatisfaction, 0.65f, (0.35f / termLength) * dayDelta);
                            mp.CabinetActionSatisfactionModifier = Mathf.MoveTowards(mp.CabinetActionSatisfactionModifier, 0f, (0.25f / termLength) * dayDelta);
                        }

                        // 3. Low PositionSatisfaction drives CareerFrustration and Discontent
                        if (mp.PositionSatisfaction < 0.55f)
                        {
                            float frustrationGain = (0.55f - mp.PositionSatisfaction) * 0.010f * dayDelta;
                            mp.CareerFrustration = Mathf.Clamp01(mp.CareerFrustration + frustrationGain);
                        }
                        else
                        {
                            mp.CareerFrustration = Mathf.Max(0f, mp.CareerFrustration - 0.006f * dayDelta);
                        }

                        float careerDiscontentBoost = Mathf.Max(0f, 0.55f - mp.PositionSatisfaction) * 0.015f * dayDelta;
                        float noise = (float)(_spillRng.NextDouble() * 0.004 - 0.002) * dayDelta;
                        mp.Discontent = Mathf.Clamp01(mp.Discontent - dailyCooling + dailyDiscontentGain + careerDiscontentBoost + noise);
                    }
                }

                // --- 5. Leadership Challenge Trigger Check ---
                if (caucus.SpillCooldownDays <= 0f && caucus.Members.Count >= 3)
                {
                    float rebelRatio = caucus.GetRebelRatio();
                    bool spillTriggered = false;

                    if (isWayBehind && termProgress >= 0.70f && rebelRatio >= 0.45f)
                    {
                        spillTriggered = true;
                    }
                    else if (isWayBehind && termProgress >= 0.70f &&
                        caucus.ConsecutivePanicDays >= 35f && caucus.GetAverageDiscontent() >= 0.45f)
                    {
                        spillTriggered = true;
                    }
                    else if (incumbentFatiguePressure >= 0.35f &&
                        termProgress >= 0.70f &&
                        (rebelRatio >= 0.35f ||
                         (caucus.ConsecutivePanicDays >= 35f &&
                          caucus.GetAverageDiscontent() >= 0.40f)))
                    {
                        spillTriggered = true;
                    }

                    MemberOfParliament prospectiveChallenger = caucus.GetChallenger();
                    if (!spillTriggered && !isCampaign && prospectiveChallenger != null)
                    {
                        float expectedSupport = EstimateLeadershipChallengeSupport(
                            caucus, partyLeader, prospectiveChallenger, currentLeaderPollingPressure);
                        bool dissatisfiedCandidate =
                            prospectiveChallenger.Discontent >= 0.35f ||
                            prospectiveChallenger.PositionSatisfaction <= 0.45f ||
                            prospectiveChallenger.CareerFrustration >= 0.60f;
                        spillTriggered = dissatisfiedCandidate &&
                            expectedSupport >= 0.47f &&
                            (leaderFatiguePressure >= 0.35f ||
                             currentLeaderPollingPressure >= 0.45f ||
                             prospectiveChallenger.Discontent >= 0.60f);
                    }

                    if (spillTriggered)
                    {
                        RunLeadershipSpill(caucus, party, null, false);
                    }
                }
            }
        }

        public static void ApplyElectionPerformance(ElectionResult result,
            ElectionResult previousResult)
        {
            if (result == null || result.SeatsByParty == null) return;
            EnsureCaucuses();

            int winnerPartyId = -1;
            for (int partyId = 0; partyId < result.SeatsByParty.Length; partyId++)
            {
                if (winnerPartyId < 0 ||
                    result.SeatsByParty[partyId] > result.SeatsByParty[winnerPartyId])
                    winnerPartyId = partyId;
            }

            _pendingElectionLeadershipReviews.Clear();
            _electionLeadershipReviewDays = 0f;
            if (winnerPartyId < 0 || result.VoteShareByParty == null)
                return;

            for (int partyId = 0; partyId < Config.Parties.Length; partyId++)
            {
                int previousSeats = previousResult?.SeatsByParty != null &&
                    partyId < previousResult.SeatsByParty.Length
                    ? previousResult.SeatsByParty[partyId]
                    : 0;
                int currentSeats = partyId < result.SeatsByParty.Length
                    ? result.SeatsByParty[partyId]
                    : 0;
                float previousShare = previousResult?.VoteShareByParty != null &&
                    partyId < previousResult.VoteShareByParty.Length
                    ? previousResult.VoteShareByParty[partyId]
                    : 0f;
                float currentShare = result.VoteShareByParty != null &&
                    partyId < result.VoteShareByParty.Length
                    ? result.VoteShareByParty[partyId]
                    : 0f;
                float seatLoss = previousSeats > 0
                    ? Mathf.Clamp01((float)(previousSeats - currentSeats) /
                        previousSeats)
                    : 0f;
                bool lostElection = partyId != winnerPartyId &&
                    partyId < result.VoteShareByParty.Length;
                if (!lostElection) continue;

                _pendingElectionLeadershipReviews.Enqueue(
                    new ElectionLeadershipReview
                    {
                        PartyId = partyId,
                        VoteShareChange = currentShare - previousShare,
                        SeatLoss = seatLoss
                    });
            }
        }

        private static void AdvanceElectionLeadershipReviews(float dayDelta)
        {
            if (_pendingElectionLeadershipReviews.Count == 0) return;

            _electionLeadershipReviewDays += dayDelta;
            if (_electionLeadershipReviewDays < 1f) return;
            _electionLeadershipReviewDays -= 1f;

            ElectionLeadershipReview review =
                _pendingElectionLeadershipReviews.Dequeue();
            PartyCaucus caucus = GetCaucus(review.PartyId);
            if (caucus?.Members == null || caucus.Members.Count <= 1)
                return;

            float swingPercentagePoints = review.VoteShareChange * 100f;
            float discontentIncrease = Mathf.Clamp01(
                Mathf.Max(0f, -swingPercentagePoints) * 0.025f +
                review.SeatLoss * 0.12f);
            if (discontentIncrease > 0f)
            {
                for (int i = 0; i < caucus.Members.Count; i++)
                {
                    MemberOfParliament member = caucus.Members[i];
                    if (member == null || member.IsLeader) continue;
                    member.Discontent = Mathf.Clamp01(member.Discontent +
                        discontentIncrease);
                }
            }

            float challengerVoteProbability;
            if (swingPercentagePoints >= 0f)
            {
                challengerVoteProbability = Mathf.Clamp(
                    0.18f - swingPercentagePoints * 0.025f,
                    0.02f, 0.18f);
            }
            else
            {
                challengerVoteProbability = Mathf.Clamp01(
                    0.35f + -swingPercentagePoints * 0.055f);
            }

            bool landslideVoteLoss = swingPercentagePoints <= -10f;
            if (landslideVoteLoss)
                challengerVoteProbability = 1f;
            RunLeadershipSpill(caucus, Config.Parties[review.PartyId],
                challengerVoteProbability, landslideVoteLoss);
        }

        private static float EstimateLeadershipChallengeSupport(
            PartyCaucus caucus, MemberOfParliament leader,
            MemberOfParliament challenger, float pollingPressure)
        {
            if (caucus?.Members == null || leader == null ||
                challenger == null || caucus.Members.Count <= 1)
                return 0f;

            float challengerVotes = 1f;
            float eligibleVotes = 1f;
            for (int i = 0; i < caucus.Members.Count; i++)
            {
                MemberOfParliament member = caucus.Members[i];
                if (member == null || member == leader) continue;
                eligibleVotes++;
                if (member == challenger) continue;
                challengerVotes += GetChallengerVoteProbability(member,
                    leader, challenger, pollingPressure);
            }
            return eligibleVotes > 0f
                ? challengerVotes / eligibleVotes
                : 0f;
        }

        private static float GetChallengerVoteProbability(
            MemberOfParliament member, MemberOfParliament leader,
            MemberOfParliament challenger, float pollingPressure)
        {
            float leaderSatisfaction = Mathf.Clamp01(member.PmSatisfaction);
            float candidateStanding = challenger.PmSatisfaction -
                leader.PmSatisfaction;
            float factionLean = member.FactionId == challenger.FactionId
                ? 0.05f
                : member.FactionId == leader.FactionId ? -0.05f : 0f;
            float ideologicalLean = Mathf.Clamp(
                (member.IdeologyDistanceSquared(leader) -
                 member.IdeologyDistanceSquared(challenger)) * 0.18f,
                -0.16f, 0.16f);
            float probability = 0.5f +
                (0.5f - leaderSatisfaction) * 0.75f +
                Mathf.Clamp(candidateStanding, -1f, 1f) * 0.12f +
                factionLean + ideologicalLean +
                Mathf.Clamp01(pollingPressure) * 0.16f +
                Mathf.Clamp01(leader.LeadershipFatigue) * 0.14f;
            return Mathf.Clamp01(probability);
        }

        private static int[] CalculateRanks(int[] seats)
        {
            int count = Config.Parties.Length;
            int[] ranks = new int[count];
            if (seats == null || seats.Length < count) return ranks;

            for (int i = 0; i < count; i++)
            {
                int rank = 1;
                for (int j = 0; j < count; j++)
                {
                    if (j != i && seats[j] > seats[i]) rank++;
                }
                ranks[i] = rank;
            }
            return ranks;
        }
        private static float SpillRange(float min, float max)
        {
            return min + (float)_spillRng.NextDouble() * (max - min);
        }

        /// <summary>
        /// Applies a leadership change to the party's fatigue and polling: the
        /// incumbent fatigue is multiplied (by more when the old leader was
        /// forced out than when they resigned) and a new-leader bounce is
        /// added as a trend. Each PM change while the same party leads shrinks
        /// the bounce range toward a floor. All the numbers are in TrendSettings.
        /// </summary>
        /// <summary>
        /// Estimated share of a party's MPs, or of one faction's MPs, who would
        /// back the leader if a leadership spill were held now. With no possible
        /// challenger there is no contest, so support is 1.
        /// </summary>
        public static float EstimateLeaderSupportInSpill(int partyId, int factionId)
        {
            PartyCaucus caucus = GetCaucus(partyId);
            if (caucus?.Members == null || caucus.Members.Count == 0) return 1f;

            MemberOfParliament leader = caucus.GetLeader();
            MemberOfParliament challenger = caucus.GetChallenger();
            if (leader == null || challenger == null || challenger == leader) return 1f;

            float pollingPressure = GetPartyPollingPressure(partyId);
            float support = 0f;
            int counted = 0;
            for (int i = 0; i < caucus.Members.Count; i++)
            {
                MemberOfParliament member = caucus.Members[i];
                if (member == null) continue;
                if (factionId >= 0 && member.FactionId != factionId) continue;
                if (member == leader || member == challenger) continue;
                support += 1f - GetChallengerVoteProbability(member, leader, challenger, pollingPressure);
                counted++;
            }
            return counted > 0 ? support / counted : 1f;
        }

        private static void ApplyLeaderChangeTrend(int partyId, MemberOfParliament newLeader,
            bool isGovernmentParty, bool forcedOut)
        {
            // Votes cast against the old leader's whip are not held against the new one.
            PartyCaucus changedCaucus = GetCaucus(partyId);
            if (changedCaucus?.Members != null)
            {
                for (int i = 0; i < changedCaucus.Members.Count; i++)
                {
                    MemberOfParliament member = changedCaucus.Members[i];
                    if (member != null) member.WhippedAgainstCount = 0;
                }
            }

            if (newLeader != null) newLeader.EnsureCharisma();
            float charisma = newLeader != null ? Mathf.Clamp01(newLeader.Charisma) : 0.5f;

            // Only a government party's incumbent fatigue is multiplied; an
            // opposition party's leader change leaves its fatigue alone.
            var st = PoliticsState.Instance;
            bool isPmParty = st != null && isGovernmentParty &&
                st.CoalitionPartyIds != null && st.CoalitionPartyIds.Count > 0 &&
                st.CoalitionPartyIds[0] == partyId;
            if (st != null && isGovernmentParty && partyId >= 0 &&
                partyId < st.IncumbentFatigue.Length)
            {
                float fatigueMult = isPmParty
                    ? (forcedOut ? TrendSettings.ForcedOutFatigueMultiplier : TrendSettings.ResignedFatigueMultiplier)
                    : (forcedOut ? TrendSettings.PartnerForcedOutFatigueMultiplier : TrendSettings.PartnerResignedFatigueMultiplier);
                st.IncumbentFatigue[partyId] = Mathf.Max(0f, st.IncumbentFatigue[partyId]) * fatigueMult;
            }

            bool leadsGovernment = st != null && st.Phase == ElectionPhase.Governing &&
                ElectionEngine.GetCoalitionLeadPartyId() == partyId;
            float minAmount = TrendSettings.OtherBounceMin;
            float maxAmount = TrendSettings.OtherBounceMax;
            if (leadsGovernment)
            {
                minAmount = forcedOut ? TrendSettings.ForcedOutPmBounceMin : TrendSettings.ResignedPmBounceMin;
                maxAmount = forcedOut ? TrendSettings.ForcedOutPmBounceMax : TrendSettings.ResignedPmBounceMax;

                int previousChanges = Mathf.Max(0, st.TermLeaderRotationsCount);
                st.TermLeaderRotationsCount = previousChanges + 1;
                float floor = TrendSettings.PmBounceFloor;
                float reach = Mathf.Clamp01(1f - previousChanges / (float)Mathf.Max(1, TrendSettings.PmChangesToFloor));
                minAmount = Mathf.Lerp(floor, minAmount, reach);
                maxAmount = Mathf.Lerp(floor, maxAmount, reach);
            }
            TrendSettings.Range(ref minAmount, ref maxAmount);
            float charismaMin = TrendSettings.BounceCharismaMin;
            float charismaMax = TrendSettings.BounceCharismaMax;
            TrendSettings.Range(ref charismaMin, ref charismaMax);
            float amount = Mathf.Clamp(
                SpillRange(minAmount, maxAmount) * Mathf.Lerp(charismaMin, charismaMax, charisma),
                minAmount, maxAmount);

            float rampUpDays;
            float peakDays;
            float declineDays;

            if (isGovernmentParty)
            {
                // GOVERNMENT: Short burst honeymoon
                rampUpDays = 20f + SpillRange(-18f, 18f);

                float charismaPeakBonus = (charisma - 0.5f) * 16f;
                peakDays = Mathf.Clamp(30f + SpillRange(-20f, 20f) + charismaPeakBonus, 10f, 55f);

                // Fall duration: Peak + 30 days, with asymmetric margin of -10 to +30 days
                float fallMargin = SpillRange(-10f, 30f) + (charisma * 12f);
                declineDays = Mathf.Max(15f, peakDays + 30f + fallMargin);
            }
            else
            {
                // OPPOSITION: stretched over ~half a full term (~180d)
                rampUpDays = 55f + SpillRange(-20f, 25f);
                peakDays = (45f + SpillRange(-15f, 25f)) * Mathf.Lerp(0.8f, 1.35f, charisma);
                declineDays = peakDays + 35f + SpillRange(-10f, 35f) + (charisma * 20f);
            }

            PoliticalTrends.ApplyTrendShift(partyId, amount, rampUpDays, peakDays, declineDays, true);
        }


        /// <summary>
        /// A failed leadership spill adds a few points (set in TrendSettings)
        /// straight onto the party's incumbent fatigue.
        /// </summary>
        private static void ApplyFailedSpill(int partyId)
        {
            var st = PoliticsState.Instance;
            if (st == null || partyId < 0 || partyId >= st.IncumbentFatigue.Length) return;

            float pointsMin = TrendSettings.FailedSpillMin;
            float pointsMax = TrendSettings.FailedSpillMax;
            TrendSettings.Range(ref pointsMin, ref pointsMax);
            st.IncumbentFatigue[partyId] += SpillRange(pointsMin, pointsMax) /
                Mathf.Max(0.01f, TrendSettings.IncumbentFatiguePerUnit);
        }

        private static void RunLeadershipSpill(PartyCaucus caucus,
            PartyDef party, float? electoralChallengeProbability,
            bool landslideElectionLoss)
        {
            var st = PoliticsState.Instance;
            if (st != null && st.Phase == ElectionPhase.Campaign &&
                !electoralChallengeProbability.HasValue) return;

            var leader = caucus.GetLeader();
            var challenger = caucus.GetChallenger();

            if (leader == null || challenger == null) return;
            CabinetEngine.ResignForLeadershipChallenge(challenger);

            int leaderVotes = 0;
            int challengerVotes = 0;
            float pollingPressure = GetPartyPollingPressure(party.Id);
            MemberOfParliament wingman = null;
            float highestWingmanScore = float.MinValue;
            if (landslideElectionLoss)
            {
                for (int i = 0; i < caucus.Members.Count; i++)
                {
                    MemberOfParliament member = caucus.Members[i];
                    if (member == null || member == leader ||
                        member == challenger) continue;
                    float wingmanScore = member.PmSatisfaction +
                        (member.FactionId == leader.FactionId ? 0.15f : 0f) -
                        member.IdeologyDistanceSquared(leader) * 0.1f;
                    if (wingmanScore > highestWingmanScore)
                    {
                        highestWingmanScore = wingmanScore;
                        wingman = member;
                    }
                }
            }

            for (int i = 0; i < caucus.Members.Count; i++)
            {
                var mp = caucus.Members[i];
                if (mp == null) continue;

                if (mp == leader)
                {
                    leaderVotes++;
                    continue;
                }
                if (mp == challenger)
                {
                    challengerVotes++;
                    continue;
                }

                if (landslideElectionLoss)
                {
                    if (mp == wingman) leaderVotes++;
                    else challengerVotes++;
                    continue;
                }

                float challengeProb = GetChallengerVoteProbability(mp, leader,
                    challenger, pollingPressure);
                if (electoralChallengeProbability.HasValue)
                    challengeProb = Mathf.Clamp01(challengeProb +
                        electoralChallengeProbability.Value - 0.5f);
                if (_spillRng.NextDouble() < challengeProb) challengerVotes++;
                else leaderVotes++;
            }

            // Truce Cooldown
            caucus.SpillCooldownDays = SpillCooldownDurationDays;
            caucus.ConsecutivePanicDays = 0f;

            bool isGovernmentParty = st != null &&
                st.CoalitionPartyIds != null &&
                st.CoalitionPartyIds.Contains(party.Id);
            bool isPmParty = isGovernmentParty &&
                ElectionEngine.GetCoalitionLeadPartyId() == party.Id;

            if (challengerVotes > leaderVotes)
            {
                string oldLeaderName = leader.Name;
                
                leader.IsLeader = false;
                leader.Discontent = 0.5f;

                challenger.IsLeader = true;
                challenger.Discontent = 0f;
                caucus.LeaderMpId = challenger.Id;
                caucus.LeaderTenureMpId = challenger.Id;
                caucus.LeaderTenureDays = 0f;

                for (int i = 0; i < caucus.Members.Count; i++)
                {
                    var mp = caucus.Members[i];
                    if (mp != null && !mp.IsLeader)
                    {
                        mp.Discontent = Mathf.Clamp01(mp.Discontent * 0.35f);
                    }
                }
                ApplyLeaderChangeTrend(party.Id, challenger, isGovernmentParty, true);
                CabinetEngine.OnLeaderChanged(caucus, leader, challenger, isPmParty);

                string voteDetail = "Leadership vote: " + challenger.Name +
                    " " + challengerVotes + ", " + leader.Name + " " +
                    leaderVotes;
                string eventLabel = isPmParty
                    ? "PM OUSTED: " + challenger.Name + " replaces " +
                        oldLeaderName + " | " + voteDetail
                    : "NEW LEADER: " + party.ShortName + " (" +
                        challenger.Name + ") replaces " + oldLeaderName +
                        " | " + voteDetail;
                ElectionArchive.RecordParliamentEvent(eventLabel);
                string alert = "ALERT: " + party.ShortName +
                    " has a new leader, " + challenger.Name +
                    ". Leadership vote " + challengerVotes + "-" +
                    leaderVotes + ".";
                ElectionEngine.ShowToast(alert);
                ElectionEngine.PostChirp("Leadership Desk", alert,
                    (uint)(party.Id + 1));
                
                DispatchSpillChirps(party.ShortName, oldLeaderName, challenger.Name, isPmParty, true);
            }
            else
            {
                challenger.Discontent = Mathf.Clamp01(challenger.Discontent + 0.2f);

                for (int i = 0; i < caucus.Members.Count; i++)
                {
                    var mp = caucus.Members[i];
                    if (mp != null && !mp.IsLeader && mp != challenger)
                    {
                        mp.Discontent = Mathf.Clamp01(mp.Discontent * 0.75f);
                    }
                }

                ApplyFailedSpill(party.Id);

                string alert = "Leadership challenge: " + party.ShortName +
                    " leader " + leader.Name + " survives " +
                    challengerVotes + "-" + leaderVotes + ".";
                ElectionEngine.ShowToast(alert);
                ElectionEngine.PostChirp("Leadership Desk", alert,
                    (uint)(party.Id + 1));
                if (isGovernmentParty)
                    ElectionArchive.RecordParliamentEvent(
                        "LEADERSHIP SPILL FAILED: " + party.ShortName +
                        " leader " + leader.Name + " survives | " +
                        "Leadership vote: " + challenger.Name + " " +
                        challengerVotes + ", " + leader.Name + " " +
                        leaderVotes);

                DispatchSpillChirps(party.ShortName, leader.Name, challenger.Name, isPmParty, false);
            }
        }

        private static float GetPartyPollingPressure(int partyId)
        {
            PoliticsState st = PoliticsState.Instance;
            if (st?.CurrentSupport == null ||
                partyId < 0 || partyId >= st.CurrentSupport.Length)
                return 0f;

            float totalSupport = 0f;
            for (int i = 0; i < st.CurrentSupport.Length; i++)
                totalSupport += st.CurrentSupport[i];
            if (totalSupport <= 0f) return 0f;

            float currentShare = st.CurrentSupport[partyId] / totalSupport;
            float priorShare = st.LastResult?.VoteShareByParty != null &&
                partyId < st.LastResult.VoteShareByParty.Length
                ? st.LastResult.VoteShareByParty[partyId]
                : currentShare;
            float topShare = 0f;
            for (int i = 0; i < st.CurrentSupport.Length; i++)
                topShare = Mathf.Max(topShare,
                    st.CurrentSupport[i] / totalSupport);
            float deficit = Mathf.Max(topShare - currentShare,
                (priorShare - currentShare) * 0.75f);
            return Mathf.Clamp01((deficit - 0.02f) / 0.10f);
        }

        public static bool ResignAsLeader(int partyId, out string failureReason)
        {
            failureReason = null;
            PoliticsState st = PoliticsState.Instance;
            if (st == null || st.Phase == ElectionPhase.Campaign)
            {
                failureReason = "Leaders cannot resign during an election campaign.";
                return false;
            }

            PartyCaucus caucus = GetCaucus(partyId);
            MemberOfParliament outgoingLeader = caucus?.GetLeader();
            if (caucus?.Members == null || outgoingLeader == null ||
                caucus.Members.Count < 2)
            {
                failureReason = "There are not enough caucus members to elect a successor.";
                return false;
            }

            var votesByCandidate = new Dictionary<MemberOfParliament, int>();
            for (int i = 0; i < caucus.Members.Count; i++)
            {
                MemberOfParliament candidate = caucus.Members[i];
                if (candidate == null || candidate == outgoingLeader ||
                    !caucus.IsFactionPowerbroker(candidate)) continue;
                votesByCandidate[candidate] = 0;
            }
            if (votesByCandidate.Count == 0)
            {
                failureReason = "No successor is available for the leadership vote.";
                return false;
            }

            float pollingPressure = GetPartyPollingPressure(partyId);
            foreach (MemberOfParliament voter in caucus.Members)
            {
                if (voter == null || voter == outgoingLeader) continue;
                MemberOfParliament preferredCandidate = null;
                float bestScore = float.MinValue;
                foreach (KeyValuePair<MemberOfParliament, int> entry
                    in votesByCandidate)
                {
                    MemberOfParliament candidate = entry.Key;
                    float ideologicalFit = 1f -
                        Mathf.Clamp01(voter.IdeologyDistanceSquared(candidate) /
                            2f);
                    float factionFit = voter.FactionId == candidate.FactionId
                        ? 0.20f
                        : -0.05f;
                    float antiIncumbentLean =
                        Mathf.Clamp01(0.5f - voter.PmSatisfaction) *
                        Mathf.Clamp01(candidate.IdeologyDistanceSquared(
                            outgoingLeader) / 2f) *
                        (0.15f + pollingPressure * 0.20f +
                         outgoingLeader.LeadershipFatigue * 0.15f);
                    float score = ideologicalFit * 0.30f + factionFit +
                        candidate.PositionSatisfaction * 0.12f +
                        (1f - candidate.Discontent) * 0.08f +
                        antiIncumbentLean -
                        candidate.LeadershipFatigue * 0.10f +
                        (float)_spillRng.NextDouble() * 0.12f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        preferredCandidate = candidate;
                    }
                }

                if (preferredCandidate != null)
                    votesByCandidate[preferredCandidate]++;
            }

            MemberOfParliament newLeader = null;
            int highestVotes = -1;
            foreach (KeyValuePair<MemberOfParliament, int> entry
                in votesByCandidate)
            {
                if (entry.Value > highestVotes ||
                    (entry.Value == highestVotes &&
                     _spillRng.NextDouble() < 0.5))
                {
                    highestVotes = entry.Value;
                    newLeader = entry.Key;
                }
            }
            if (newLeader == null)
            {
                failureReason = "The leadership vote did not produce a successor.";
                return false;
            }

            if (newLeader.MinistryRole != MinistryRole.None)
                CabinetEngine.ResignForLeadershipChallenge(newLeader);
            outgoingLeader.IsLeader = false;
            newLeader.IsLeader = true;
            newLeader.Discontent = 0f;
            caucus.LeaderMpId = newLeader.Id;
            caucus.LeaderTenureMpId = newLeader.Id;
            caucus.LeaderTenureDays = 0f;
            caucus.SpillCooldownDays = SpillCooldownDurationDays;
            caucus.ConsecutivePanicDays = 0f;
            for (int i = 0; i < caucus.Members.Count; i++)
            {
                MemberOfParliament member = caucus.Members[i];
                if (member != null && member != newLeader &&
                    member != outgoingLeader)
                    member.Discontent = Mathf.Clamp01(member.Discontent * 0.35f);
            }

            bool isGovernmentParty = st.CoalitionPartyIds != null && st.CoalitionPartyIds.Contains(partyId);
            bool isPrimeMinisterParty = ElectionEngine.GetCoalitionLeadPartyId() == partyId;
            CabinetEngine.OnLeaderChanged(caucus, outgoingLeader, newLeader, isPrimeMinisterParty);
            ApplyLeaderChangeTrend(partyId, newLeader, isGovernmentParty, false);

            var voteSummary = new List<string>();
            foreach (KeyValuePair<MemberOfParliament, int> entry
                in votesByCandidate)
            {
                if (entry.Value > 0)
                    voteSummary.Add(entry.Key.Name + " " + entry.Value);
            }
            string voteDetails = "Leadership vote: " +
                string.Join(", ", voteSummary.ToArray());
            string eventLabel = isPrimeMinisterParty
                ? "PM LEADERSHIP CHANGE: " + newLeader.Name + " replaces " +
                    outgoingLeader.Name + " | " + voteDetails
                : "NEW LEADER: " + Config.Parties[partyId].ShortName + " (" +
                    newLeader.Name + ") replaces " + outgoingLeader.Name +
                    " | " + voteDetails;
            ElectionArchive.RecordParliamentEvent(eventLabel);
            string alert = "ALERT: " +
                Config.Parties[partyId].ShortName + " has a new leader, " +
                newLeader.Name + ". Leadership vote: " + voteDetails.Substring(
                    "Leadership vote: ".Length) + ".";
            ElectionEngine.ShowToast(alert);
            ElectionEngine.PostChirp("Leadership Desk", alert,
                (uint)(partyId + 1));
            return true;
        }

        private static void DispatchSpillChirps(string partyShort, string leaderName, string challengerName, bool isPm, bool ousted)
        {
            try
            {
                if (ousted)
                {
                    if (isPm)
                    {
                        PostChirp($"BREAKING: Prime Minister {leaderName} has been rolled by the {partyShort} caucus! {challengerName} is our new PM! #LeadershipSpill #CityHallDrama");
                        PostChirp($"Can't believe {challengerName} actually had the numbers against {leaderName}. Hope the new PM fixes city traffic! #NewPM");
                    }
                    else
                    {
                        PostChirp($"Drama in the {partyShort} party room! {leaderName} is OUT and {challengerName} is IN as leader after polling slump. #CityPolitics");
                    }
                }
                else
                {
                    PostChirp($"{leaderName} survives the {partyShort} party room challenge against {challengerName}! Backbench rebellion crushed for now. #PartyInfighting");
                }
            }
            catch (Exception ex)
            {
                PoliticsUserMod.Log("[PoliticsMod] Spill chirp dispatch error: " + ex.Message);
            }
        }

        private static void PostChirp(string text)
        {
            var mm = Singleton<MessageManager>.instance;
            if (mm != null)
            {
                mm.QueueMessage(new SpillChirperMessage(text));
            }
        }
        
    }

    public class SpillChirperMessage : MessageBase
    {
        private readonly string _text;

        public SpillChirperMessage(string text)
        {
            _text = text;
        }

        public override string GetSenderName() => "City Politics Live";
        public override string GetText() => _text;
        public override uint GetSenderID() => 0;
        public override bool IsSimilarMessage(MessageBase other) => false;
    }
}
