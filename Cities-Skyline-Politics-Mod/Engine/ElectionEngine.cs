using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using ColossalFramework;
using ColossalFramework.IO;
using ColossalFramework.Math;
using ColossalFramework.UI;
using HarmonyLib;
using ICities;
using UnityEngine;

namespace PoliticsMod
{
    public static class ElectionEngine
    {
        private static System.Random _rng = new System.Random();
        public static System.Random Rng { get { return _rng; } }
        // The fraction of each citizen's total vote score contributed by grievances.
        public const float GrievanceVoteScoreWeight = 0.25f;

        internal sealed class VoteScoringContext
        {
            public float[,] GrievanceScores;
            public Grievances.SharedVoteContext SharedGrievances;
        }

        private static int[] _lastGrievanceTally;
        private static int[,] _grievanceByPartyTally;
        private static int[,] _lastAgeTally, _lastEduTally, _lastWealthTally;

        public static int DeficitWeeks;          
        public static long LastCashSeen = long.MinValue; 
        public static long LastWeeklyNet = 0; 
        public static float DaysSinceLastDeficitChirp = 0f;

        public static float DeficitPressure
        {
            get
            {
                if (DeficitWeeks <= 0) return 0f;
                float t = Mathf.Clamp01(DeficitWeeks / 6f);
                return (0.05f + 0.30f * t) * RuntimeConfig.DeficitPressureMultiplier;
            }
        }

        private static void AdjustBudgetForSubservices(EconomyManager em, ItemClass.Service service, int delta)
        {
            ItemClass.SubService[] subServices = GetBudgetSubservices(service);
            if (subServices.Length == 0)
            {
                AdjustBudget(em, service, delta);
                return;
            }

            foreach (ItemClass.SubService subService in subServices)
                AdjustBudget(em, service, subService, delta);
        }

        public static ItemClass.SubService[] GetBudgetSubservices(ItemClass.Service service)
        {
            string prefix = service.ToString();
            var subServices = new List<ItemClass.SubService>();
            foreach (ItemClass.SubService subService in Enum.GetValues(typeof(ItemClass.SubService)))
            {
                if (subService.ToString().StartsWith(prefix, StringComparison.Ordinal))
                    subServices.Add(subService);
            }
            return subServices.ToArray();
        }

        public static void TriggerCampaign(bool force)
        {
            TriggerCampaign(force, force ? SnapElectionCause.PrimeMinister : SnapElectionCause.None);
        }

        public static void TriggerCampaign(bool force, SnapElectionCause cause)
        {
            var st = PoliticsState.Instance;
            if (st == null) return;

            st.Phase = ElectionPhase.Campaign;
            st.DaysSinceCampaignStart = 0f;
            st.IsSnapElection = force;
            st.SnapElectionCause = force ? cause : SnapElectionCause.None;
            if (force && cause == SnapElectionCause.PrimeMinister)
            {
                var simulation = SimulationManager.instance;
                if (simulation == null)
                {
                    PoliticsUserMod.Log("PM election call was not added to the parliament timeline: SimulationManager is unavailable.");
                }
                else
                {
                    var date = simulation.m_currentGameTime;
                    if (st.ParliamentTimelineEvents == null)
                        st.ParliamentTimelineEvents = new List<ParliamentTimelineEvent>();
                    st.ParliamentTimelineEvents.Add(new ParliamentTimelineEvent
                    {
                        ParliamentNumber = st.History != null ? st.History.Count : 0,
                        DayIndex = (int)(date.Ticks / TimeSpan.TicksPerDay),
                        Year = date.Year,
                        Month = date.Month,
                        Day = date.Day,
                        Label = "PM called election"
                    });
                    ElectionArchive.Write(st.History);
                }
            }

            if (st.LastResult != null)
            {
                for (int i = 0; i < st.CurrentSupport.Length; i++)
                    st.CurrentSupport[i] = st.LastResult.VoteShareByParty != null &&
                                           i < st.LastResult.VoteShareByParty.Length
                        ? st.LastResult.VoteShareByParty[i]
                        : 0f;
            }
            else
            {
                float u = 1f / PartyCountRef.Value;
                for (int i = 0; i < st.CurrentSupport.Length; i++) st.CurrentSupport[i] = u;
            }

            int days = (int)RuntimeConfig.CampaignLengthDays;
            string toastMsg = force
                ? "Snap election called! Campaign runs for " + days + " days."
                : "Campaign begins - elections in " + days + " days";
            ShowToast(toastMsg);

            string newsMsg = force
                ? "Snap election called! Campaign runs for " + days + " days. #Vote"
                : "Campaign season begins! Elections in " + days + " days. #Vote";
            PostChirp("City News", newsMsg, 1u);

            if (!DebugFlags.MinimalChirps)
            {
                for (int i = 0; i < Config.Parties.Length; i++)
                {
                    var p = Config.Parties[i];
                    string slogan = PickSloganForParty(i, "campaign");
                    PostChirp(p.FullName, slogan, (uint)(100 + i));
                }
            }
        }

        private static string PickSloganForParty(int partyId, string context)
        {
            var p = Config.Parties[partyId];
            string[] pool = SelectSloganPool(p.Ideology, context);

            if (pool == null || pool.Length == 0)
                return "#" + p.ShortName + " #Vote";

            string body = pool[UnityEngine.Random.Range(0, pool.Length)];
            return body + " #" + p.ShortName;
        }

        private static string[] SelectSloganPool(Vector3 ideology, string context)
        {
            float econ = ideology.x;
            float social = ideology.y;

            if (Mathf.Abs(econ) < 0.15f && Mathf.Abs(social) < 0.15f) return null;

            int econBucket = econ < -0.3f ? 0 : (econ > +0.3f ? 2 : 1);
            int socialBucket = social < 0f ? 0 : 1;

            string[][][] matrix;
            if (context == "campaign")     matrix = CampaignPools;
            else if (context == "victory") matrix = VictoryPools;
            else                           matrix = DefeatPools;

            return matrix[econBucket][socialBucket];
        }

        private static readonly string[][][] CampaignPools = new string[][][]
        {
            new string[][]
            {
                new string[] { "A greener, fairer city for all.", "Healthcare and housing are human rights." },
                new string[] { "Good jobs. Strong unions. Proud neighborhoods.", "The workers built this city. Time to take it back." }
            },
            new string[][]
            {
                new string[] { "Smart, pragmatic progress.", "Evidence-based policy for a modern city." },
                new string[] { "Steady hands. Sound judgment.", "Protect what works. Fix what doesn't." }
            },
            new string[][]
            {
                new string[] { "Lower taxes. Open markets. Open minds.", "Free citizens build the best cities." },
                new string[] { "Law, order, and lower taxes.", "Back to basics. Back to greatness." }
            }
        };

        private static readonly string[][][] VictoryPools = new string[][][]
        {
            new string[][]
            {
                new string[] { "A mandate for justice and the planet.", "Together we build the city we deserve." },
                new string[] { "A win for every family that works for a living.", "Hard work and solidarity carried the day." }
            },
            new string[][]
            {
                new string[] { "A mandate for competent, compassionate government.", "Reason and reform - starting today." },
                new string[] { "A vote for stability and common sense.", "We will govern for every citizen." }
            },
            new string[][]
            {
                new string[] { "A victory for liberty and prosperity.", "The future belongs to the free." },
                new string[] { "A clear mandate to restore our values.", "The silent majority has spoken." }
            }
        };

        private static readonly string[][][] DefeatPools = new string[][][]
        {
            new string[][]
            {
                new string[] { "The movement doesn't stop at an election.", "We keep organizing. We keep fighting." },
                new string[] { "The workers' fight never ends.", "We regroup. We organize. We come back." }
            },
            new string[][]
            {
                new string[] { "We accept the result. The work continues.", "Good ideas don't lose. They wait." },
                new string[] { "We thank our voters and stand as loyal opposition.", "Democracy spoke. We listen." }
            },
            new string[][]
            {
                new string[] { "Freedom is a long game. We're patient.", "Markets correct. So will politics." },
                new string[] { "We fight on for the heart of our city.", "We accept the result. The struggle for our values continues." }
            }
        };

        public static void DriftCampaign(float dayDelta)
        {
            var st = PoliticsState.Instance;
            int samples = Math.Max(50, (int)(Config.VoterSampleSize * dayDelta / RuntimeConfig.CampaignLengthDays));
            float[] tally = new float[PartyCountRef.Value];
            int actualSamples = SampleCitizenPreferences(samples, tally);
            if (actualSamples == 0) return;

            float total = 0f;
            for (int i = 0; i < tally.Length; i++) total += tally[i];
            if (total <= 0f) return;

            for (int i = 0; i < tally.Length; i++) tally[i] /= total;
            PoliticalTrends.ApplyUniversalTrends(tally, GetCurrentDayIndex());

            float alpha = Mathf.Clamp01(dayDelta * 0.2f);
            for (int i = 0; i < st.CurrentSupport.Length; i++)
            {
                st.CurrentSupport[i] = Mathf.Lerp(st.CurrentSupport[i], tally[i], alpha);
            }
        }

        public static void RunElection()
        {
            var st = PoliticsState.Instance;
            ElectionResult previousResult = st.LastResult;
            int incumbentPmPartyId = st.CoalitionPartyIds != null &&
                st.CoalitionPartyIds.Count > 0
                ? st.CoalitionPartyIds[0]
                : -1;
            int sampled = RunFullElectionSample();
            if (sampled == 0)
            {
                PoliticsUserMod.Log("No voters sampled - aborting election.");
                st.Phase = ElectionPhase.Idle;
                st.DaysSinceLastElection = 0f;
                st.DaysSinceCampaignStart = 0f;
                return;
            }

            // The count so far is ideology and personal grievances only; fatigue
            // and polling trends are applied on top, in percentage points.
            float[] stageOneShares = (float[])st.CurrentSupport.Clone();
            PoliticalTrends.ApplyUniversalTrends(st.CurrentSupport, GetCurrentDayIndex());

            var finalShares = (float[])st.CurrentSupport.Clone();
            ApplyFinalSharesToBuildings(stageOneShares, finalShares);
            float[] trendVotesLost;
            float[] trendVotesGained;
            int[] finalVotesByGrievance = ComputeStageTwoStats(sampled, stageOneShares, finalShares,
                out trendVotesLost, out trendVotesGained);
            AllocateSeats(finalShares, Config.ParliamentSeats, out st.CurrentSeats);

            var now = SimulationManager.instance.m_currentGameTime;
            OpinionPolling.PollSample? latestPoll = null;
            int currentDayIndex = (int)(now.Ticks / TimeSpan.TicksPerDay);
            for (int i = OpinionPolling.History.Count - 1; i >= 0; i--)
            {
                if (OpinionPolling.History[i].DayIndex <= currentDayIndex)
                {
                    latestPoll = OpinionPolling.History[i];
                    break;
                }
            }

            int partyCount = Config.Parties.Length;
            int previousParliamentDays = Mathf.Max(0,
                Mathf.RoundToInt(st.DaysSinceLastElection - st.DaysSinceCampaignStart));
            float[] turnoutPoll = latestPoll.HasValue
                ? latestPoll.Value.ShareByParty
                : finalShares;
            var result = new ElectionResult
            {
                Year  = now.Year,
                Month = now.Month,
                Day = now.Day,
                IsSnapElection = st.IsSnapElection,
                SnapElectionCause = st.SnapElectionCause,
                SeatsByParty     = (int[])st.CurrentSeats.Clone(),
                VoteShareByParty = (float[])finalShares.Clone(),
                Turnout          = ComputeTurnout(previousParliamentDays, turnoutPoll),
                PreviousParliamentDays = previousParliamentDays,
                PreviousCoalitionPartyIds = st.CoalitionPartyIds != null
                    ? new List<int>(st.CoalitionPartyIds)
                    : new List<int>(),
                PollingDaysBeforeElection = latestPoll.HasValue
                    ? Mathf.Max(0, currentDayIndex - latestPoll.Value.DayIndex)
                    : -1,
                PreElectionPollByParty = latestPoll.HasValue
                    ? (float[])latestPoll.Value.ShareByParty.Clone()
                    : new float[0],
                PartyShortNames = new string[partyCount],
                PartyFullNames = new string[partyCount],
                PartyColors = new uint[partyCount],
                VotesByGrievance = _lastGrievanceTally != null
                                   ? (int[])_lastGrievanceTally.Clone()
                                   : new int[11],
                Stage1VoteShareByParty = (float[])stageOneShares.Clone(),
                FinalVotesByGrievance = finalVotesByGrievance,
                TrendVotesLostByCause = trendVotesLost,
                TrendVotesGainedByCause = trendVotesGained,
                VotesByAgeParty    = _lastAgeTally    != null ? (int[,])_lastAgeTally.Clone()    : null,
                VotesByEduParty    = _lastEduTally    != null ? (int[,])_lastEduTally.Clone()    : null,
                VotesByWealthParty = _lastWealthTally != null ? (int[,])_lastWealthTally.Clone() : null,
            };
            for (int i = 0; i < partyCount; i++)
            {
                var party = Config.Parties[i];
                result.PartyShortNames[i] = party.ShortName ?? "";
                result.PartyFullNames[i] = party.FullName ?? "";
                result.PartyColors[i] = ((uint)party.Color.r << 24) |
                                        ((uint)party.Color.g << 16) |
                                        ((uint)party.Color.b << 8) |
                                        party.Color.a;
            }

            CaucusEngine.ApplyElectionPerformance(result, previousResult);
            st.LastResult = result;
            st.History.Add(result);
            ElectionArchive.SplitAtElectionIfRequested(st);
            CampaignFinance.OnElectionCompleted();
            st.DaysSinceLastElection = 0f;
            st.DaysSinceCampaignStart = 0f;
            st.Phase = ElectionPhase.Forming;
            FormCoalition(result);
            if (!HasPendingCoalitionSelection())
                ElectionArchive.Write(st.History);
        }

        // Causes, in order: polling trends, incumbent fatigue, leader fatigue,
        // campaign ads, and other parties' trends.
        public const int TrendCauseCount = 5;

        /// <summary>
        /// Scales each building's party split by the same party-wide change the
        /// universal trends made to the result, so the overlay blends colours by
        /// the final election percentages rather than the raw count.
        /// </summary>
        private static void ApplyFinalSharesToBuildings(float[] stageOneShares, float[] finalShares)
        {
            var st = PoliticsState.Instance;
            float[] shares = st != null ? st.PartyVoteShareByBuilding : null;
            byte[] dominant = st != null ? st.DominantPartyByBuilding : null;
            if (shares == null || dominant == null) return;

            int parties = PartyCountRef.Value;
            if (parties != Config.Parties.Length || shares.Length != dominant.Length * parties) return;

            var factor = new float[parties];
            for (int p = 0; p < parties; p++)
                factor[p] = p < stageOneShares.Length && p < finalShares.Length && stageOneShares[p] > 0f
                    ? finalShares[p] / stageOneShares[p]
                    : 0f;

            for (int b = 0; b < dominant.Length; b++)
            {
                if (dominant[b] >= parties) continue;
                int offset = b * parties;
                float scaledTotal = 0f;
                for (int p = 0; p < parties; p++)
                    scaledTotal += shares[offset + p] * factor[p];
                if (scaledTotal <= 0f) continue;
                for (int p = 0; p < parties; p++)
                    shares[offset + p] = shares[offset + p] * factor[p] / scaledTotal;
            }
        }

        /// <summary>
        /// Puts stage 2 into the election statistics. Every party's votes are
        /// scaled from its counted share to its final share, which gives the
        /// "why people voted" tally for the actual result, and the votes that
        /// moved are attributed to the cause that pushed them.
        /// </summary>
        private static int[] ComputeStageTwoStats(int sampledVoters, float[] stageOneShares,
            float[] finalShares, out float[] votesLostByCause, out float[] votesGainedByCause)
        {
            votesLostByCause = new float[TrendCauseCount];
            votesGainedByCause = new float[TrendCauseCount];
            var finalByGrievance = new int[11];
            if (_grievanceByPartyTally == null) return finalByGrievance;

            int parties = Config.Parties.Length;
            int grievanceRows = Math.Min(11, _grievanceByPartyTally.GetLength(0));
            int tallyParties = _grievanceByPartyTally.GetLength(1);
            var causes = new float[TrendCauseCount - 1];

            for (int p = 0; p < parties; p++)
            {
                float stageOneVotes = sampledVoters * ShareAt(stageOneShares, p);
                float finalVotes = sampledVoters * ShareAt(finalShares, p);
                float change = finalVotes - stageOneVotes;

                if (stageOneVotes > 0.5f)
                {
                    float ratio = finalVotes / stageOneVotes;
                    for (int g = 0; g < grievanceRows && p < tallyParties; g++)
                    {
                        int count = _grievanceByPartyTally[g, p];
                        if (count > 0)
                            finalByGrievance[g] += (int)Math.Round(count * ratio);
                    }
                }

                if (Math.Abs(change) < 0.5f) continue;

                causes[0] = PoliticalTrends.GetPollingTrend(p);
                causes[1] = PoliticalTrends.GetIncumbentFatigueTrend(p);
                causes[2] = PoliticalTrends.GetLeaderFatigueTrend(p);
                causes[3] = CampaignFinance.GetAdInfluence(p);
                float matching = 0f;
                for (int c = 0; c < causes.Length; c++)
                    if (causes[c] * change > 0f) matching += Math.Abs(causes[c]);

                if (matching <= 0f)
                {
                    AddMovedVotes(votesLostByCause, votesGainedByCause, TrendCauseCount - 1, change);
                    continue;
                }
                for (int c = 0; c < causes.Length; c++)
                    if (causes[c] * change > 0f)
                        AddMovedVotes(votesLostByCause, votesGainedByCause, c,
                            change * Math.Abs(causes[c]) / matching);
            }
            return finalByGrievance;
        }

        private static float ShareAt(float[] shares, int partyId)
        {
            return shares != null && partyId >= 0 && partyId < shares.Length ? shares[partyId] : 0f;
        }

        private static void AddMovedVotes(float[] votesLostByCause, float[] votesGainedByCause,
            int cause, float votes)
        {
            if (votes < 0f) votesLostByCause[cause] -= votes;
            else votesGainedByCause[cause] += votes;
        }

        private static float ComputeTurnout(int previousParliamentDays, float[] pollShares)
        {
            float happinessTurnout = Config.TurnoutBase;
            try
            {
                var dm = Singleton<DistrictManager>.instance;
                float happiness = dm.m_districts.m_buffer[0].m_finalHappiness / 100f;
                happinessTurnout = Config.TurnoutBase +
                    happiness * Config.TurnoutHappinessBoost;
            }
            catch (Exception ex)
            {
                PoliticsUserMod.Log("Could not read district happiness for turnout: " + ex.Message);
            }

            float termLength = Mathf.Max(1f, RuntimeConfig.TermLengthDays);
            float termParticipation = Mathf.Clamp01(previousParliamentDays / termLength);
            float shortTermPenalty = (1f - termParticipation) * 0.22f;

            float topShare = 0f;
            float secondShare = 0f;
            if (pollShares != null)
            {
                for (int i = 0; i < pollShares.Length; i++)
                {
                    float share = Mathf.Max(0f, pollShares[i]);
                    if (share > topShare)
                    {
                        secondShare = topShare;
                        topShare = share;
                    }
                    else if (share > secondShare)
                    {
                        secondShare = share;
                    }
                }
            }
            float pollingMargin = topShare - secondShare;
            float closeRaceMobilization = Mathf.Clamp01(1f - pollingMargin / 0.30f) * 0.20f;
            float foregoneRacePenalty =
                Mathf.Clamp01((pollingMargin - 0.10f) / 0.30f) * 0.12f;
            float electionNoise = UnityEngine.Random.Range(-0.035f, 0.035f);
            return Mathf.Clamp(happinessTurnout - shortTermPenalty +
                closeRaceMobilization - foregoneRacePenalty + electionNoise,
                0.10f, 0.95f);
        }

        private static void FormCoalition(ElectionResult result)
        {
            var st = PoliticsState.Instance;

            var parties = new List<int>();
            for (int i = 0; i < st.CurrentSeats.Length; i++) parties.Add(i);
            parties.Sort((a, b) => st.CurrentSeats[b].CompareTo(st.CurrentSeats[a]));

            int lead = parties.Count > 0 ? parties[0] : -1;
            if (lead >= 0 && st.CurrentSeats[lead] >= GetCurrentSeatMajorityThreshold())
            {
                CompleteCoalitionFormation(result, new List<int> { lead });
                return;
            }

            st.CoalitionPartyIds.Clear();
            st.Phase = ElectionPhase.Forming;
            result.CoalitionPartyIds.Clear();
            ShowToast("No party won a majority. Select coalition partners for " +
                Config.Parties[lead].ShortName + " to form a government.");
        }

        public static bool HasPendingCoalitionSelection()
        {
            var st = PoliticsState.Instance;
            return st != null && st.Phase == ElectionPhase.Forming &&
                st.LastResult != null && st.LastResult.CoalitionPartyIds != null &&
                st.LastResult.CoalitionPartyIds.Count == 0 &&
                GetCoalitionLeadPartyId() >= 0 &&
                st.CurrentSeats[GetCoalitionLeadPartyId()] < GetCurrentSeatMajorityThreshold();
        }

        public static int GetCurrentSeatMajorityThreshold()
        {
            var st = PoliticsState.Instance;
            if (st == null || st.CurrentSeats == null) return 1;

            return GetCurrentSeatCount() / 2 + 1;
        }

        public static int GetCurrentSeatCount()
        {
            var st = PoliticsState.Instance;
            if (st == null || st.CurrentSeats == null) return 0;

            int totalSeats = 0;
            for (int i = 0; i < st.CurrentSeats.Length; i++)
                totalSeats += st.CurrentSeats[i];
            return totalSeats;
        }

        public static bool CanManageCoalition()
        {
            var st = PoliticsState.Instance;
            return HasPendingCoalitionSelection() ||
                (st != null && st.Phase == ElectionPhase.Governing &&
                 st.CoalitionPartyIds != null && st.CoalitionPartyIds.Count > 0);
        }

        public static int GetCoalitionLeadPartyId()
        {
            var st = PoliticsState.Instance;
            if (st == null || st.CurrentSeats == null || st.CurrentSeats.Length == 0)
                return -1;

            if (st.Phase == ElectionPhase.Governing && st.CoalitionPartyIds != null &&
                st.CoalitionPartyIds.Count > 0)
            {
                int leadPartyId = st.CoalitionPartyIds[0];
                if (leadPartyId >= 0 && leadPartyId < st.CurrentSeats.Length)
                    return leadPartyId;
            }

            int lead = 0;
            for (int i = 1; i < st.CurrentSeats.Length; i++)
                if (st.CurrentSeats[i] > st.CurrentSeats[lead]) lead = i;
            return lead;
        }

// Inside ElectionEngine.cs

/// <summary>
/// Evaluates whether a proposed coalition partner agrees to join or remain in the coalition.
/// </summary>
    private static bool EvaluatePartnerWillingness(
        int leadPartyId, 
        int partnerId, 
        List<int> proposedPartners, 
        int majorityThreshold,
        out string refusalReason)
    {
        refusalReason = null;
        var st = PoliticsState.Instance;
        var leadParty = Config.Parties[leadPartyId];
        var partner = Config.Parties[partnerId];

        int seatsWithoutThisPartner = st.CurrentSeats[leadPartyId];
        for (int i = 0; i < proposedPartners.Count; i++)
        {
            int otherId = proposedPartners[i];
            if (otherId != partnerId && otherId >= 0 && otherId < st.CurrentSeats.Length)
                seatsWithoutThisPartner += st.CurrentSeats[otherId];
        }

        if (seatsWithoutThisPartner >= majorityThreshold)
        {
            refusalReason = $"{partner.ShortName} refused: A majority can already be formed without them.";
            return false;
        }

        float econDiff = Mathf.Abs(leadParty.Ideology.x - partner.Ideology.x);
        float socialDiff = Mathf.Abs(leadParty.Ideology.y - partner.Ideology.y);
        float totalIdeologyDistance = Mathf.Sqrt(econDiff * econDiff + socialDiff * socialDiff);

        float coalitionTension = 0f;
        for (int i = 0; i < proposedPartners.Count; i++)
        {
            int otherId = proposedPartners[i];
            if (otherId == partnerId) continue;
            var otherParty = Config.Parties[otherId];
            float interPartnerDist = Vector2.Distance(partner.Ideology, otherParty.Ideology);
            coalitionTension = Mathf.Max(coalitionTension, interPartnerDist);
        }

        // -------------------------------------------------------------------------
        // FIX FOR PROBLEM 1: Deterministic Daily Seed (No Spam-Click Exploit)
        // We base the RNG on the in-game day, lead party, and candidate party ID.
        // Spamming the button on the same day will ALWAYS produce the exact same outcome.
        // -------------------------------------------------------------------------
        int currentDay = (int)(SimulationManager.instance.m_currentGameTime.Ticks / TimeSpan.TicksPerDay);
        int seed = currentDay * 10007 + leadPartyId * 37 + partnerId * 101;
        var deterministicRng = new System.Random(seed);

        // Ideological differences and coalition tensions reduce acceptance without
        // making any otherwise valid partner an automatic refusal.
        float baseAcceptChance = Mathf.Clamp(0.9f - totalIdeologyDistance * 0.25f, 0.2f, 0.9f);
        baseAcceptChance -= Mathf.Max(0f, coalitionTension - 1.0f) * 0.1f;
        
        // Broken promises penalty: parties remember previous betrayal
        if (st.BrokenPromises != null && partnerId < st.BrokenPromises.Length && st.BrokenPromises[partnerId] > 0)
        {
            baseAcceptChance -= st.BrokenPromises[partnerId] * 0.04f;
        }
        baseAcceptChance = Mathf.Clamp01(baseAcceptChance);

        if (deterministicRng.NextDouble() > baseAcceptChance)
        {
            refusalReason = $"{partner.ShortName} members voted against coalition talks: Too much opposition to {leadParty.ShortName}'s platform.";
            return false;
        }

        return true;
    }

    public static bool TryFormCoalition(List<int> proposedPartners, bool allowMinority, out string failureMessage)
    {
        failureMessage = null;
        var st = PoliticsState.Instance;
        int leadId = GetCoalitionLeadPartyId();
        int majority = GetCurrentSeatMajorityThreshold();

        int totalSeats = st.CurrentSeats[leadId];
        foreach (var p in proposedPartners) totalSeats += st.CurrentSeats[p];

        if (!allowMinority && totalSeats < majority)
        {
            failureMessage = "Proposed coalition does not command a majority.";
            return false;
        }

        // Validate EVERY proposed partner (Checks Problem 1, 2, and 3)
        foreach (var partnerId in proposedPartners)
        {
            if (!EvaluatePartnerWillingness(leadId, partnerId, proposedPartners, majority, out failureMessage))
            {
                return false;
            }
        }

        // Successfully formed
        var newGov = new List<int> { leadId };
        newGov.AddRange(proposedPartners);
        st.CoalitionPartyIds = newGov;
        if (st.LastResult != null)
            st.LastResult.CoalitionPartyIds = new List<int>(newGov);
        st.Phase = ElectionPhase.Governing;
        // The government is "retained" when the party that led it before the
        // election leads it again.
        bool retainedGovernment = st.LastResult != null &&
            st.LastResult.PreviousCoalitionPartyIds != null &&
            st.LastResult.PreviousCoalitionPartyIds.Count > 0 &&
            st.LastResult.PreviousCoalitionPartyIds[0] == leadId;
        CabinetEngine.FormPostElectionCabinet(retainedGovernment);
        MemberOfParliament primeMinister = CabinetEngine.GetPrimeMinister();
        if (st.LastResult != null)
            st.LastResult.PrimeMinisterName = primeMinister != null
                ? primeMinister.Name
                : null;
        ElectionArchive.RecordParliamentEvent("Government formed: Prime Minister " +
            (primeMinister != null ? primeMinister.Name : "not appointed") +
            "; coalition: " +
            string.Join(" + ", newGov.Select(id =>
                Config.Parties[id].ShortName).ToArray()));
        return true;
    }

    public static bool TryChangeCoalition(List<int> proposedPartners, bool allowMinority, out string failureMessage)
    {
        failureMessage = null;
        var st = PoliticsState.Instance;
        int leadId = GetCoalitionLeadPartyId();
        int majority = GetCurrentSeatMajorityThreshold();

        int totalSeats = st.CurrentSeats[leadId];
        foreach (var p in proposedPartners) totalSeats += st.CurrentSeats[p];

        if (!allowMinority && totalSeats < majority)
        {
            failureMessage = "Proposed changes would leave the government in a minority.";
            return false;
        }

        // ALL proposed partners (new additions AND kept partners) must be evaluated!
        foreach (var partnerId in proposedPartners)
        {
            if (!EvaluatePartnerWillingness(leadId, partnerId, proposedPartners, majority, out failureMessage))
            {
                return false;
            }
        }

        var previousCoalition = st.CoalitionPartyIds != null
            ? new List<int>(st.CoalitionPartyIds)
            : new List<int>();
        var newGov = new List<int> { leadId };
        newGov.AddRange(proposedPartners);
        st.CoalitionPartyIds = newGov;
        CabinetEngine.ReconcileCoalitionCabinet(previousCoalition);
        MemberOfParliament primeMinister = CabinetEngine.GetPrimeMinister();
        ElectionArchive.RecordParliamentEvent("Government coalition changed; Prime Minister " +
            (primeMinister != null ? primeMinister.Name : "not appointed") +
            "; coalition: " +
            string.Join(" + ", newGov.Select(id =>
                Config.Parties[id].ShortName).ToArray()));
        return true;
    }

        public static void RecordCoalitionTimelineChanges(PoliticsState st,
            IList<int> previousCoalition, IList<int> newCoalition)
        {
            if (st == null || previousCoalition == null || newCoalition == null)
                return;

            for (int i = 0; i < previousCoalition.Count; i++)
            {
                int partyId = previousCoalition[i];
                if (newCoalition.Contains(partyId)) continue;
                string partyName = partyId >= 0 && partyId < Config.Parties.Length
                    ? Config.Parties[partyId].ShortName
                    : "A party";
                ElectionArchive.RecordParliamentEvent(partyName + " leaves coalition");
            }
            for (int i = 0; i < newCoalition.Count; i++)
            {
                int partyId = newCoalition[i];
                if (previousCoalition.Contains(partyId)) continue;
                string partyName = partyId >= 0 && partyId < Config.Parties.Length
                    ? Config.Parties[partyId].ShortName
                    : "A party";
                ElectionArchive.RecordParliamentEvent(partyName + " joins coalition");
            }
        }

        public static bool WouldAcceptCoalitionOffer(int leadPartyId, int candidatePartyId,
            out string rejectionReason)
        {
            rejectionReason = "";
            if (leadPartyId < 0 || leadPartyId >= Config.Parties.Length ||
                candidatePartyId < 0 || candidatePartyId >= Config.Parties.Length ||
                leadPartyId == candidatePartyId)
                return false;

            var st = PoliticsState.Instance;
            if (st != null && st.Phase == ElectionPhase.Governing &&
                st.CoalitionPartyIds != null && st.CurrentSeats != null &&
                !st.CoalitionPartyIds.Contains(candidatePartyId))
            {
                int currentCoalitionSeats = 0;
                for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
                {
                    int partyId = st.CoalitionPartyIds[i];
                    if (partyId >= 0 && partyId < st.CurrentSeats.Length)
                        currentCoalitionSeats += st.CurrentSeats[partyId];
                }
                if (currentCoalitionSeats >= GetCurrentSeatMajorityThreshold())
                {
                    rejectionReason = "the governing coalition already has a majority and they see no reason to join";
                    return false;
                }
            }

            float ideologicalDistance = Vector2.Distance(
                Config.Parties[leadPartyId].Ideology, Config.Parties[candidatePartyId].Ideology);
            float normalizedDistance = Mathf.Clamp01(ideologicalDistance / 2.828427f);

            float leadElectionShare = GetElectionShare(st, leadPartyId);
            float candidateElectionShare = GetElectionShare(st, candidatePartyId);
            float leadPolling = GetCurrentPolling(st, leadPartyId);
            float candidatePolling = GetCurrentPolling(st, candidatePartyId);
            int electionWinner = GetElectionWinnerPartyId(st);
            int pollingLeader = GetCurrentPollingLeaderPartyId(st);
            if (pollingLeader == candidatePartyId && electionWinner >= 0 &&
                pollingLeader != electionWinner)
            {
                rejectionReason = "they are leading the polls and will not serve as a junior partner after another party won the election";
                return false;
            }

            bool isStrongRival = candidateElectionShare >= leadElectionShare - 0.10f ||
                candidatePolling >= leadPolling - 0.05f;
            float incumbentDecline = Mathf.Max(0f, leadElectionShare - leadPolling);

            float acceptanceChance = Mathf.Clamp01(0.95f - normalizedDistance * 0.62f -
                (isStrongRival ? 0.18f : 0f) -
                Mathf.Clamp01(incumbentDecline * 2f) * 0.20f);
            if (Rng.NextDouble() < acceptanceChance) return true;

            if (ideologicalDistance >= 1.35f)
                rejectionReason = "the parties are too far apart ideologically";
            else if (isStrongRival && incumbentDecline >= 0.04f)
                rejectionReason = "they fear being blamed for an unpopular rival's government";
            else if (isStrongRival)
                rejectionReason = "they would rather compete for leadership than join a close rival";
            else
                rejectionReason = "their party members oppose the proposed partnership";
            return false;
        }

        private static int GetElectionWinnerPartyId(PoliticsState st)
        {
            if (st == null || st.LastResult == null ||
                st.LastResult.SeatsByParty == null ||
                st.LastResult.SeatsByParty.Length == 0)
                return -1;

            int winner = 0;
            for (int partyId = 1; partyId < st.LastResult.SeatsByParty.Length; partyId++)
                if (st.LastResult.SeatsByParty[partyId] >
                    st.LastResult.SeatsByParty[winner])
                    winner = partyId;
            return winner;
        }

        private static int GetCurrentPollingLeaderPartyId(PoliticsState st)
        {
            if (st == null || st.CurrentSupport == null ||
                st.CurrentSupport.Length == 0)
                return -1;

            int leader = -1;
            float highestShare = float.MinValue;
            bool tiedForLead = false;
            for (int partyId = 0; partyId < st.CurrentSupport.Length; partyId++)
            {
                if (st.CurrentSupport[partyId] > highestShare)
                {
                    leader = partyId;
                    highestShare = st.CurrentSupport[partyId];
                    tiedForLead = false;
                }
                else if (st.CurrentSupport[partyId] == highestShare)
                {
                    tiedForLead = true;
                }
            }
            return tiedForLead ? -1 : leader;
        }

        private static float GetElectionShare(PoliticsState st, int partyId)
        {
            return st != null && st.LastResult != null &&
                st.LastResult.VoteShareByParty != null &&
                partyId >= 0 && partyId < st.LastResult.VoteShareByParty.Length
                ? st.LastResult.VoteShareByParty[partyId]
                : 0f;
        }

        private static float GetCurrentPolling(PoliticsState st, int partyId)
        {
            return st != null && st.CurrentSupport != null &&
                partyId >= 0 && partyId < st.CurrentSupport.Length
                ? st.CurrentSupport[partyId]
                : GetElectionShare(st, partyId);
        }

        private static void CompleteCoalitionFormation(ElectionResult result, List<int> chosen)
        {
            var st = PoliticsState.Instance;
            int previousPmPartyId = st.CoalitionPartyIds != null &&
                st.CoalitionPartyIds.Count > 0
                ? st.CoalitionPartyIds[0]
                : -1;
            st.CoalitionPartyIds = new List<int>(chosen);
            result.CoalitionPartyIds = new List<int>(chosen);

            // The PM-change counter only starts over when another party becomes
            // the main governing party. After a hung parliament the old list is
            // already cleared, so fall back to the election result.
            int precedingLeadPartyId = previousPmPartyId >= 0 ? previousPmPartyId
                : result.PreviousCoalitionPartyIds != null && result.PreviousCoalitionPartyIds.Count > 0
                    ? result.PreviousCoalitionPartyIds[0]
                    : -1;
            if (precedingLeadPartyId != chosen[0])
                st.TermLeaderRotationsCount = 0;

            CampaignFinance.EnsureState();
            st.Phase = ElectionPhase.Governing;
            st.DaysSinceLastElection = 0f;
            st.DaysSinceCampaignStart = 0f;
            st.IsSnapElection = false;
            st.DaysSinceLastBudget = 0f;
            CabinetEngine.FormPostElectionCabinet(precedingLeadPartyId == chosen[0]);
            MemberOfParliament primeMinister = CabinetEngine.GetPrimeMinister();
            result.PrimeMinisterName = primeMinister != null
                ? primeMinister.Name
                : null;
            if (primeMinister != null &&
                previousPmPartyId != chosen[0])
            {
                PartyCaucus newPmCaucus =
                    CaucusEngine.GetCaucus(primeMinister.PartyId);
                if (newPmCaucus != null)
                {
                    newPmCaucus.LeaderTenureMpId = primeMinister.Id;
                    newPmCaucus.LeaderTenureDays = 0f;
                }
                PartyCaucus formerPmCaucus =
                    CaucusEngine.GetCaucus(previousPmPartyId);
                if (formerPmCaucus != null)
                    formerPmCaucus.LeaderTenureDays = 0f;
            }

            int[] nextBrokenPromises = new int[PartyCountRef.Value];
            if (st.BrokenPromises != null)
                Array.Copy(st.BrokenPromises, nextBrokenPromises,
                    Math.Min(st.BrokenPromises.Length, nextBrokenPromises.Length));
            st.BrokenPromises = nextBrokenPromises;

            ShowResultsPopup(result);
            int coalitionSeats = 0;
            for (int i = 0; i < chosen.Count; i++)
                coalitionSeats += st.CurrentSeats[chosen[i]];
            bool minorityGovernment = coalitionSeats < GetCurrentSeatMajorityThreshold();
            string governmentType = minorityGovernment ? " minority government" : " government";
            ShowToast(Config.Parties[chosen[0]].FullName + " forms a" +
                governmentType + " with " + (chosen.Count - 1) + " partner(s).");
            HarmonyPatcher.RefreshBuildingColors();
            PostChirp("City News", $"{Config.Parties[chosen[0]].ShortName} wins. " +
                (minorityGovernment ? "Minority government" : "Coalition") + " formed with " +
                (chosen.Count - 1) + " partner(s). Turnout " +
                (int)(result.Turnout * 100) + "%. #Election", 1u);
        }

        private static void AllocateSeats(float[] shares, int totalSeats, out int[] seats)
        {
            seats = new int[shares.Length];
            float[] quotas = new float[shares.Length];
            int allocated = 0;
            for (int i = 0; i < shares.Length; i++)
            {
                quotas[i] = shares[i] * totalSeats;
                seats[i] = (int)Math.Floor(quotas[i]);
                allocated += seats[i];
            }

            var remainders = new List<KeyValuePair<int, float>>();
            for (int i = 0; i < shares.Length; i++)
                remainders.Add(new KeyValuePair<int, float>(i, quotas[i] - seats[i]));
            remainders.Sort((a, b) => b.Value.CompareTo(a.Value));

            int idx = 0;
            while (allocated < totalSeats && idx < remainders.Count)
            {
                seats[remainders[idx].Key]++;
                allocated++;
                idx++;
            }
        }

        public static int[] ProjectSeats(float[] shares, int totalSeats)
        {
            int[] seats;
            AllocateSeats(shares, totalSeats, out seats);
            return seats;
        }

        private static int SampleCitizenPreferences(int maxSamples, float[] tally)
        {
            var cm = Singleton<CitizenManager>.instance;
            var bm = Singleton<BuildingManager>.instance;
            uint bufSize = cm.m_citizens.m_size;
            if (bufSize == 0) return 0;
            int sampled = 0;
            int tries = 0;
            int limit = maxSamples * 4;
            VoteScoringContext scoring = CreateVoteScoringContext();
            while (sampled < maxSamples && tries < limit)
            {
                tries++;
                uint idx = (uint)_rng.Next(1, (int)bufSize);
                var c = cm.m_citizens.m_buffer[idx];
                if ((c.m_flags & Citizen.Flags.Created) == 0) continue;
                if ((c.m_flags & Citizen.Flags.DummyTraffic) != 0) continue;
                Grievance _gUnused1;
                int party = DecideVote(ref c, bm, out _gUnused1, scoring, _rng);
                if (party < 0) continue;
                tally[party] += 1f;
                sampled++;
            }
            return sampled;
        }

        private static int GetCurrentDayIndex()
        {
            var simulation = SimulationManager.instance;
            return simulation == null ? 0 :
                (int)(simulation.m_currentGameTime.Ticks / TimeSpan.TicksPerDay);
        }

        private static int RunFullElectionSample()
        {
            var st = PoliticsState.Instance;
            var cm = Singleton<CitizenManager>.instance;
            var bm = Singleton<BuildingManager>.instance;
            uint bBuf = bm.m_buildings.m_size;
            if (bBuf <= 1) return 0;

            var perBuildingTally  = new int[bBuf, PartyCountRef.Value];
            var perBuildingVoters = new int[bBuf];
            var perBuildingHappy  = new int[bBuf];
            var overallTally      = new float[PartyCountRef.Value];
            int totalSampled = 0;

            var grievanceTally = new int[11];
            _grievanceByPartyTally = new int[11, PartyCountRef.Value];

            int _np = Config.Parties.Length;
            var ageTally    = new int[3, _np];
            var eduTally    = new int[4, _np];
            var wealthTally = new int[3, _np];
            VoteScoringContext scoring = CreateVoteScoringContext();

            int buildingCount = (int)bBuf - 1;
            int firstBuilding = _rng.Next(0, buildingCount);
            for (int buildingOffset = 0; buildingOffset < buildingCount; buildingOffset++)
            {
                int b = (firstBuilding + buildingOffset) % buildingCount + 1;
                var building = bm.m_buildings.m_buffer[b];
                if ((building.m_flags & Building.Flags.Created) == 0) continue;
                if (building.Info == null) continue;
                if (building.Info.GetService() != ItemClass.Service.Residential) continue;

                uint unit = building.m_citizenUnits;
                int  safety = 0;
                while (unit != 0u && safety < 256)
                {
                    safety++;
                    var cu = cm.m_units.m_buffer[unit];
                    if ((cu.m_flags & CitizenUnit.Flags.Home) != 0)
                    {
                        SampleCitizenInUnit(cu.m_citizen0, cm, bm, b, perBuildingTally, perBuildingVoters, perBuildingHappy, overallTally, grievanceTally, ageTally, eduTally, wealthTally, scoring, ref totalSampled);
                        SampleCitizenInUnit(cu.m_citizen1, cm, bm, b, perBuildingTally, perBuildingVoters, perBuildingHappy, overallTally, grievanceTally, ageTally, eduTally, wealthTally, scoring, ref totalSampled);
                        SampleCitizenInUnit(cu.m_citizen2, cm, bm, b, perBuildingTally, perBuildingVoters, perBuildingHappy, overallTally, grievanceTally, ageTally, eduTally, wealthTally, scoring, ref totalSampled);
                        SampleCitizenInUnit(cu.m_citizen3, cm, bm, b, perBuildingTally, perBuildingVoters, perBuildingHappy, overallTally, grievanceTally, ageTally, eduTally, wealthTally, scoring, ref totalSampled);
                        SampleCitizenInUnit(cu.m_citizen4, cm, bm, b, perBuildingTally, perBuildingVoters, perBuildingHappy, overallTally, grievanceTally, ageTally, eduTally, wealthTally, scoring, ref totalSampled);
                    }
                    unit = cu.m_nextUnit;
                }
            }

            if (totalSampled == 0) return 0;

            float total = 0f;
            for (int i = 0; i < overallTally.Length; i++) total += overallTally[i];
            for (int i = 0; i < st.CurrentSupport.Length; i++)
                st.CurrentSupport[i] = total > 0 ? overallTally[i] / total : 0f;

            var st2 = PoliticsState.Instance;
            int partyStride = PartyCountRef.Value;
            if (st2.DominantPartyByBuilding == null || st2.DominantPartyByBuilding.Length != bBuf ||
                st2.PartyVoteShareByBuilding == null ||
                st2.PartyVoteShareByBuilding.Length != (int)bBuf * partyStride)
            {
                st2.DominantPartyByBuilding = new byte[bBuf];
                st2.TurnoutByBuilding       = new byte[bBuf];
                st2.SatisfactionByBuilding  = new byte[bBuf];
                st2.PartyVoteShareByBuilding = new float[(int)bBuf * partyStride];
            }

            for (int b = 0; b < bBuf; b++)
            {
                int voters = perBuildingVoters[b];
                if (voters <= 0)
                {
                    st2.DominantPartyByBuilding[b] = 255;
                    st2.TurnoutByBuilding[b] = 0;
                    st2.SatisfactionByBuilding[b] = 0;
                    continue;
                }
                int best = 0; int bestCt = -1;
                int shareOffset = b * partyStride;
                for (int p = 0; p < partyStride; p++)
                {
                    int partyVotes = perBuildingTally[b, p];
                    st2.PartyVoteShareByBuilding[shareOffset + p] = partyVotes / (float)voters;
                    if (partyVotes > bestCt) { bestCt = partyVotes; best = p; }
                }
                st2.DominantPartyByBuilding[b] = (byte)best;
                var building = bm.m_buildings.m_buffer[b];
                int residents = BuildingResidentCount(building);
                st2.TurnoutByBuilding[b] = (byte)Mathf.Clamp(residents > 0 ? Math.Min(100, voters * 100 / residents) : 100, 0, 100);
                st2.SatisfactionByBuilding[b] = (byte)Mathf.Clamp(voters > 0 ? (perBuildingHappy[b] * 100 / voters) : 0, 0, 100);
            }

            _lastGrievanceTally = grievanceTally;
            _lastAgeTally       = ageTally;
            _lastEduTally       = eduTally;
            _lastWealthTally    = wealthTally;
            return totalSampled;
        }

        private static void SampleCitizenInUnit(uint citizenId, CitizenManager cm, BuildingManager bm,
                                                int buildingId, int[,] perBuildingTally,
                                                int[] perBuildingVoters, int[] perBuildingHappy,
                                                float[] overallTally, int[] grievanceTally,
                                                int[,] ageTally, int[,] eduTally, int[,] wealthTally,
                                                VoteScoringContext scoring,
                                                ref int totalSampled)
        {
            if (citizenId == 0u) return;
            var c = cm.m_citizens.m_buffer[citizenId];
            if ((c.m_flags & Citizen.Flags.Created) == 0) return;
            if ((c.m_flags & Citizen.Flags.DummyTraffic) != 0) return;

            Grievance reason;
            int party = DecideVote(ref c, bm, out reason, scoring, _rng);
            if (party < 0) return;

            overallTally[party] += 1f;
            perBuildingTally[buildingId, party]++;
            perBuildingVoters[buildingId]++;
            if ((c.m_flags & Citizen.Flags.NeedGoods) == 0) perBuildingHappy[buildingId]++;

            if (grievanceTally != null)
            {
                int gi = (int)reason;
                if (gi >= 0 && gi < grievanceTally.Length)
                {
                    grievanceTally[gi]++;
                    if (_grievanceByPartyTally != null && party < _grievanceByPartyTally.GetLength(1))
                        _grievanceByPartyTally[gi, party]++;
                }
            }

            int np = Config.Parties.Length;
            if (ageTally != null && party < np)
            {
                var age = Citizen.GetAgeGroup(c.m_age);
                int bucket = (age == Citizen.AgeGroup.Young)  ? 0 :
                             (age == Citizen.AgeGroup.Adult)  ? 1 :
                             (age == Citizen.AgeGroup.Senior) ? 2 : -1;
                if (bucket >= 0) ageTally[bucket, party]++;
            }
            if (eduTally != null && party < np)
            {
                int edu = (int)c.EducationLevel; 
                if (edu < 0) edu = 0; if (edu > 3) edu = 3;
                eduTally[edu, party]++;
            }
            if (wealthTally != null && party < np)
            {
                int w = (int)c.WealthLevel; 
                if (w < 0) w = 0; if (w > 2) w = 2;
                wealthTally[w, party]++;
            }
            totalSampled++;
        }

        private static int BuildingResidentCount(Building b)
        {
            var info = b.Info;
            if (info == null || info.m_buildingAI == null) return 0;
            return b.m_citizenCount;
        }

        public static int DecideVote(ref Citizen c, BuildingManager bm, out Grievance reason)
        {
            return DecideVote(ref c, bm, out reason, CreateVoteScoringContext(), _rng);
        }

        internal static VoteScoringContext CreateVoteScoringContext()
        {
            return new VoteScoringContext
            {
                GrievanceScores = Grievances.BuildVoteScoreTable(),
                SharedGrievances = Grievances.CreateSharedVoteContext(
                    Singleton<EconomyManager>.instance)
            };
        }

        internal static int DecideVote(ref Citizen c, BuildingManager bm, out Grievance reason,
            VoteScoringContext scoring, System.Random rng)
        {
            reason = Grievance.None;

            var ageGroup = Citizen.GetAgeGroup(c.m_age);
            if (ageGroup == Citizen.AgeGroup.Child || ageGroup == Citizen.AgeGroup.Teen)
                return -1;

            int wealth    = (int)c.WealthLevel;
            int education = (int)c.EducationLevel;
            bool employed = (c.m_workBuilding != 0);
            bool sick     = (c.m_flags & Citizen.Flags.Sick) != 0;

            float econ = 0f;
            switch (education)
            {
                case 0: econ += VoterTraits.BiasEduUneducated;     break;
                case 1: econ += VoterTraits.BiasEduEducated;       break;
                case 2: econ += VoterTraits.BiasEduWellEducated;   break;
                default: econ += VoterTraits.BiasEduHighlyEducated; break;
            }
            switch (wealth)
            {
                case 0: econ += VoterTraits.BiasWealthLow;    break;
                case 1: econ += VoterTraits.BiasWealthMedium; break;
                default: econ += VoterTraits.BiasWealthHigh;   break;
            }

            econ += employed ? VoterTraits.BiasEmployed : VoterTraits.BiasUnemployed;
            if (ageGroup == Citizen.AgeGroup.Young)       econ += VoterTraits.BiasYoung;
            else if (ageGroup == Citizen.AgeGroup.Adult)  econ += VoterTraits.BiasAdult;
            else if (ageGroup == Citizen.AgeGroup.Senior) econ += VoterTraits.BiasSenior;

            if (sick) econ += VoterTraits.BiasSick;

            econ += DeficitPressure;
            econ = Mathf.Clamp(econ, -1f, 1f);

            float ageF = Mathf.Clamp01(c.m_age / 240f);
            float soc  = Mathf.Clamp(ageF * 1.2f - 0.4f - (education * 0.15f), -1f, 1f);
            float gov  = Mathf.Clamp((rng.Next(0, 100) - 50) / 100f, -1f, 1f);

            econ += ((float)rng.NextDouble() - 0.5f) * Config.VoterNoise;
            soc  += ((float)rng.NextDouble() - 0.5f) * Config.VoterNoise;
            gov  += ((float)rng.NextDouble() - 0.5f) * Config.VoterNoise;

            var voterPoint = new Vector3(econ, soc, gov);

            var em = Singleton<EconomyManager>.instance;
            var st = PoliticsState.Instance;

            // Notice that time-in-office calculations were entirely moved to Grievances.cs
            // to support dynamic party-specific tracking and gradual fading!
            var grievances = Grievances.Compute(ref c, em, scoring.SharedGrievances);

            int best = -1;
            float bestScore = float.MinValue;
            Grievance bestReason = Grievance.None;
            int np = Config.Parties.Length;

            for (int i = 0; i < np; i++)
            {
                var party = Config.Parties[i];

                float dist = (party.Ideology - voterPoint).magnitude;
                float ideologyFit = Mathf.Clamp01(1f - dist / 3.46f);

                float grievScore = 0f;
                float grievWeight = 0f;
                Grievance localReason = Grievance.None;
                float localReasonFit = float.MinValue;

                foreach (var gv in grievances)
                {
                    float s = scoring.GrievanceScores[i, (int)gv.Key];
                    grievScore  += gv.Value * s;
                    grievWeight += gv.Value;

                    if (s > localReasonFit) { localReasonFit = s; localReason = gv.Key; }
                }

                if (grievWeight > 0f) grievScore /= grievWeight; 

                float noise = ((float)rng.NextDouble() - 0.5f) * 0.2f; 
                float total = 0.4f * ideologyFit + GrievanceVoteScoreWeight * (grievScore + 1f) + 0.1f * (noise + 0.1f);

                if (total > bestScore)
                {
                    bestScore = total;
                    best = i;
                    bestReason = (grievances.Count > 0 && localReasonFit > 0.2f)
                               ? localReason
                               : Grievance.None;
                }
            }

            int happiness = Citizen.GetHappiness(c.m_health, c.m_wellbeing);
            bool happy = happiness >= 60;

            // Worth about bonus x happy share of the vote, and it is the whole
            // bounce a new government gets between its result and the next poll.
            if (happy && st != null && st.CoalitionPartyIds != null && st.CoalitionPartyIds.Count > 0
                && RuntimeConfig.IncumbencyBonus > 0f
                && rng.NextDouble() < RuntimeConfig.IncumbencyBonus)
            {
                best = st.CoalitionPartyIds[rng.Next(0, st.CoalitionPartyIds.Count)];
                bestReason = Grievance.None; 
            }

            reason = bestReason;
            return best;
        }

        private static string FormatPolicyTitle(DistrictPolicies.Policies policy)
        {
            string raw = policy.ToString();
            switch (raw)
            {
                case "FreeTransport":    return "provide Free Public Transport";
                case "Recycling":        return "mandate City-Wide Recycling";
                case "SmokeDetectors":   return "require Smoke Detectors";
                case "EducationBoost":   return "fund an Education Boost";
                case "ExtraInsulation":  return "subsidize Home Insulation";
                case "BigBusiness":      return "support Big Business Benefits";
                case "HighTechHousing":  return "incentivize High-Tech Housing";
                case "DoubleTime":       return "enforce Double Time wages";
                case "NoHeavy":          return "ban Heavy Traffic downtown";
                case "OnlyAtNight":      return "permit Night-Only Operations";
                case "OldTown":          return "protect the Old Town Heritage";
                case "HeavyTrafficBan":  return "ban Heavy Traffic citywide";
            }
            var sb = new StringBuilder(); sb.Append("enact ");
            for (int i = 0; i < raw.Length; i++)
            {
                if (i > 0 && char.IsUpper(raw[i])) sb.Append(' ');
                sb.Append(raw[i]);
            }
            return sb.ToString();
        }

        public static void AdjustTax(EconomyManager em, ItemClass.Service svc, ItemClass.SubService sub, int delta)
        {
            if (delta == 0) return;
            try
            {
                int dayCur = em.GetTaxRate(svc, sub, ItemClass.Level.None);
                int newRate = Mathf.Clamp(dayCur + delta, 1, 29);
                var capSvc = svc; var capSub = sub; var capRate = newRate;
                Singleton<SimulationManager>.instance.AddAction(() =>
                {
                    try
                    {
                        Singleton<EconomyManager>.instance.SetTaxRate(capSvc, capSub, ItemClass.Level.None, capRate);
                    }
                    catch { }
                });
            }
            catch { }
        }

        public static void AdjustBudget(EconomyManager em, ItemClass.Service svc, int delta)
        {
            AdjustBudget(em, svc, ItemClass.SubService.None, delta);
        }

        private static void AdjustBudget(EconomyManager em, ItemClass.Service svc, ItemClass.SubService sub, int delta)
        {
            if (delta == 0) return;
            try
            {
                int dayCur = em.GetBudget(svc, sub, false);
                int newDay = Mathf.Clamp(dayCur + delta, 50, 150);
                int nightCur = em.GetBudget(svc, sub, true);
                int newNight = Mathf.Clamp(nightCur + delta, 50, 150);
                var capSvc = svc; var capSub = sub; var capDay = newDay; var capNight = newNight;
                Singleton<SimulationManager>.instance.AddAction(() =>
                {
                    try
                    {
                        Singleton<EconomyManager>.instance.SetBudget(capSvc, capSub, capDay, false);
                        Singleton<EconomyManager>.instance.SetBudget(capSvc, capSub, capNight, true);
                    }
                    catch { }
                });
            }
            catch { }
        }

        public static void ApplyBudgetDeltas(PolicyModifiers diff)
        {
            var em = Singleton<EconomyManager>.instance;

            // Apply Taxes
            AdjustTax(em, ItemClass.Service.Residential, ItemClass.SubService.ResidentialLow, diff.TaxDeltaRes);
            AdjustTax(em, ItemClass.Service.Residential, ItemClass.SubService.ResidentialHigh, diff.TaxDeltaRes);
            AdjustTax(em, ItemClass.Service.Commercial, ItemClass.SubService.CommercialLow, diff.TaxDeltaCom);
            AdjustTax(em, ItemClass.Service.Commercial, ItemClass.SubService.CommercialHigh, diff.TaxDeltaCom);
            AdjustTax(em, ItemClass.Service.Industrial, ItemClass.SubService.None, diff.TaxDeltaInd);
            AdjustTax(em, ItemClass.Service.Office, ItemClass.SubService.None, diff.TaxDeltaOff);

            // Apply Budgets
            AdjustBudget(em, ItemClass.Service.Education, diff.BudgetDeltaEducation);
            AdjustBudget(em, ItemClass.Service.HealthCare, diff.BudgetDeltaHealth);
            AdjustBudget(em, ItemClass.Service.PoliceDepartment, diff.BudgetDeltaPolice);
            AdjustBudget(em, ItemClass.Service.FireDepartment, diff.BudgetDeltaFire);
            AdjustBudget(em, ItemClass.Service.Electricity, diff.BudgetDeltaElectricity);
            AdjustBudget(em, ItemClass.Service.Water, diff.BudgetDeltaWater);
            AdjustBudget(em, ItemClass.Service.Garbage, diff.BudgetDeltaGarbage);
            AdjustBudgetForSubservices(em, ItemClass.Service.PublicTransport, diff.BudgetDeltaTransport);
            AdjustBudget(em, ItemClass.Service.Beautification, diff.BudgetDeltaBeautification);
            AdjustBudget(em, ItemClass.Service.Road, diff.BudgetDeltaRoads);
            AdjustBudgetForSubservices(em, ItemClass.Service.PlayerIndustry, diff.BudgetDeltaIndustry);

            RefreshEconomyPanel();
        }

        public static bool RefreshActiveCityPolicies(PoliticsState st)
        {
            if (st == null) return false;

            var districtManager = Singleton<DistrictManager>.instance;
            if (districtManager == null)
            {
                PoliticsUserMod.Log("[PoliticsMod] Could not refresh active city policies: DistrictManager is unavailable.");
                return false;
            }

            var activePolicies = new List<DistrictPolicies.Policies>();
            foreach (DistrictPolicies.Policies policy in Enum.GetValues(typeof(DistrictPolicies.Policies)))
            {
                if (policy == DistrictPolicies.Policies.None || policy == DistrictPolicies.Policies.Reserved)
                    continue;

                if (districtManager.IsCityPolicySet(policy))
                    activePolicies.Add(policy);
            }

            st.AppliedVanillaPolicies = activePolicies;
            return true;
        }

        public static void ApplyPolicyPackage(HashSet<DistrictPolicies.Policies> newPolicies)
        {
            var st = PoliticsState.Instance;
            var prevApplied = new HashSet<DistrictPolicies.Policies>(st.AppliedVanillaPolicies ?? new List<DistrictPolicies.Policies>());
            
            // Repeal removed policies
            foreach (var p in prevApplied) 
            {
                if (!newPolicies.Contains(p)) 
                {
                    var capture = p;
                    Singleton<SimulationManager>.instance.AddAction(() => { try { Singleton<DistrictManager>.instance.UnsetCityPolicy(capture); } catch {} });
                }
            }
            
            st.AppliedVanillaPolicies.Clear();
            
            // Enact new policies
            foreach (var p in newPolicies) 
            {
                var capture = p;
                if (!prevApplied.Contains(p)) 
                {
                    Singleton<SimulationManager>.instance.AddAction(() => { try { Singleton<DistrictManager>.instance.SetCityPolicy(capture); } catch {} });
                }
                st.AppliedVanillaPolicies.Add(p);
            }
            
            RefreshCityPoliciesPanel();
        }

        private static void RefreshEconomyPanel()
        {
            try
            {
                var type = Type.GetType("EconomyPanel, Assembly-CSharp", false);
                if (type != null)
                {
                    var obj = UnityEngine.Object.FindObjectOfType(type);
                    if (obj != null)
                    {
                        var t = obj.GetType();
                        string[] names = new[] { "PopulateData", "Populate", "PopulateTaxRate", "PopulateBudget", "RefreshTaxRate", "RefreshBudget", "Invalidate", "RefreshPanel" };
                        foreach (var n in names)
                        {
                            var m = t.GetMethod(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                            if (m != null && m.GetParameters().Length == 0) m.Invoke(obj, null);
                        }
                    }
                }
            }
            catch {}
        }

        private static void RefreshCityPoliciesPanel()
        {
            try
            {
                var type = Type.GetType("PoliciesPanel, Assembly-CSharp", false);
                if (type != null)
                {
                    var obj = UnityEngine.Object.FindObjectOfType(type);
                    if (obj != null)
                    {
                        var t = obj.GetType();
                        string[] names = new[] { "PopulateData", "Populate", "RefreshPanel", "RefreshContent", "Invalidate" };
                        foreach (var n in names)
                        {
                            var m = t.GetMethod(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                            if (m != null && m.GetParameters().Length == 0) m.Invoke(obj, null);
                        }
                    }
                }
            }
            catch {}
        }

        public static void ShowToast(string msg)
        {
            PoliticsUserMod.Log("TOAST: " + msg);
            PoliticsPanel.LatestToast = msg;
            PoliticsPanel.LatestToastTime = Time.realtimeSinceStartup;
        }

        public static void PostChirp(string sender, string text, uint senderSeed = 0)
        {
            try
            {
                if (senderSeed == 0u) senderSeed = (uint)(Math.Abs(sender.GetHashCode()) | 1);
                var panel = ChirpPanel.instance;
                if (panel == null) return;
                panel.AddMessage(new PoliticsTransientChirp(sender, text, senderSeed));
            }
            catch {}
        }

        public static string PickRandomCitizenName(out uint citizenId)
        {
            citizenId = 0u;
            try
            {
                var cm = Singleton<CitizenManager>.instance;
                uint size = cm.m_citizens.m_size;
                for (int tries = 0; tries < 30; tries++)
                {
                    uint idx = (uint)_rng.Next(1, (int)size);
                    var c = cm.m_citizens.m_buffer[idx];
                    if ((c.m_flags & Citizen.Flags.Created) == 0) continue;
                    if ((c.m_flags & Citizen.Flags.DummyTraffic) != 0) continue;
                    var g = Citizen.GetAgeGroup(c.m_age);
                    if (g == Citizen.AgeGroup.Child || g == Citizen.AgeGroup.Teen) continue;
                    citizenId = idx;
                    string name = cm.GetCitizenName(idx);
                    if (!string.IsNullOrEmpty(name)) return name;
                }
            }
            catch {}
            return "Concerned Citizen";
        }

        public static void PostRandomCitizenDeficitChirp()
        {
            int rightPartyId = -1; float bestX = float.MinValue;
            for (int i = 0; i < Config.Parties.Length; i++)
            {
                if (Config.Parties[i].Ideology.x > bestX) { bestX = Config.Parties[i].Ideology.x; rightPartyId = i; }
            }
            string tag = rightPartyId >= 0 ? "#" + Config.Parties[rightPartyId].ShortName : "";
            string[] pool = new[] { "My taxes are too high. Time for a change. " + tag, "This government can't balance a budget. Voting right next time." };
            uint cid; string name = PickRandomCitizenName(out cid);
            if (cid != 0u) PostChirp(name, pool[_rng.Next(0, pool.Length)], cid);
        }

        public static void PostBillReactionChirps(string billKey, int yes, int no)
        {
            int total = Math.Max(1, yes + no);
            float supportShare = yes / (float)total;
            int count = _rng.NextDouble() < 0.25 ? 1 : 0;
            if (count == 0) return;
            string[] supportive = new[] { "Finally! This was long overdue. #Win", "Great move by parliament today." };
            string[] opposed = new[] { "Waste of money. They don't listen to us.", "Wrong priorities. Again." };
            for (int i = 0; i < count; i++)
            {
                bool isSupport = _rng.NextDouble() < supportShare;
                uint cid; string name = PickRandomCitizenName(out cid);
                if (cid != 0u) PostChirp(name, isSupport ? supportive[_rng.Next(0, supportive.Length)] : opposed[_rng.Next(0, opposed.Length)], cid);
            }
        }

        public static void ShowResultsPopup(ElectionResult r)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== Election " + r.Year + "-" + r.Month + " ===");
            for (int i = 0; i < r.SeatsByParty.Length; i++)
            {
                sb.AppendLine(string.Format("  {0,-25} {1,3} seats  ({2:P1})", Config.Parties[i].FullName, r.SeatsByParty[i], r.VoteShareByParty[i]));
            }
            sb.Append("Turnout: " + (int)(r.Turnout * 100) + "%");
            PoliticsPanel.ResultsPopupText = sb.ToString();
            PoliticsPanel.ResultsPopupShownUntil = Time.realtimeSinceStartup + 15f;
            PoliticsUserMod.Log(sb.ToString());
        }
        public static long GetCurrentWeeklyBalance()
        {
            var em = Singleton<EconomyManager>.instance;
            if (em == null) return 0;

            long totalIncome = 0;
            long totalExpenses = 0;

            MethodInfo getIncomeAndExpensesMethod = typeof(EconomyManager).GetMethod(
                "GetIncomeAndExpenses",
                BindingFlags.NonPublic | BindingFlags.Instance,
                null,
                new Type[] { typeof(ItemClass.Service), typeof(ItemClass.SubService), typeof(ItemClass.Level), typeof(long).MakeByRefType(), typeof(long).MakeByRefType() },
                null
            );

            if (getIncomeAndExpensesMethod == null)
            {
                return 0;
            }

            // FIX: Iterate through the enum values correctly, skipping 'None' and the invalid 'All'.
            foreach (ItemClass.Service service in Enum.GetValues(typeof(ItemClass.Service)))
            {
                // The enum contains 'None' and 'PublicTransport' is counted in its own special way by the game sometimes.
                // We just need to ensure we don't try to calculate for 'None'.
                if (service == ItemClass.Service.None) continue;

                // The 'All' member does not exist, so the check is removed. The loop itself is sufficient.

                object[] parameters = { service, ItemClass.SubService.None, ItemClass.Level.None, 0L, 0L };
                getIncomeAndExpensesMethod.Invoke(em, parameters);

                totalIncome += (long)parameters[3];
                totalExpenses += (long)parameters[4];
            }

            return (totalIncome - totalExpenses) / 100;
        }
    }
}
