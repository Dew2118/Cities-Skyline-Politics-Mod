using System;
using System.Collections.Generic;
using ColossalFramework;

namespace PoliticsMod
{
    public class PoliticsState
    {
        public static PoliticsState Instance;

        public float DaysSinceLastElection;
        public float DaysSinceCampaignStart;
        public ElectionPhase Phase = ElectionPhase.Idle;
        public int[] CurrentSeats = new int[PartyCountRef.Value];
        public float[] CurrentSupport = new float[PartyCountRef.Value];
        public float[] PoliticalMomentum = new float[PartyCountRef.Value];
        public List<PoliticalEventEffect> PoliticalEventEffects = new List<PoliticalEventEffect>();
        public float[] CampaignFunds = new float[PartyCountRef.Value];
        public float[] LobbyistFunding = new float[PartyCountRef.Value];
        public float[] UnionFunding = new float[PartyCountRef.Value];
        public float[] MemberFunding = new float[PartyCountRef.Value];
        public float[] AdMomentum = new float[PartyCountRef.Value];
        public float[] AdStrengthByTier = new float[PartyCountRef.Value * 3];
        public float[] AdDaysRemainingByTier = new float[PartyCountRef.Value * 3];
        public float[] AdDurationByTier = new float[PartyCountRef.Value * 3];
        public float[] AdRampUpDaysByTier = new float[PartyCountRef.Value * 3];
        public float[] AdPeakDaysByTier = new float[PartyCountRef.Value * 3];
        public float[] AdDaysSinceAiredByTier = new float[PartyCountRef.Value * 3];
        public int[] AdUsesByTier = new int[PartyCountRef.Value * 3];
        public List<CampaignAdInstance> ActiveCampaignAds = new List<CampaignAdInstance>();
        public float DaysSinceLastFunding;
        public float DaysSinceLastAIAd;
        public float NoConfidenceVoteCooldownRemaining;
        public int SelectedCampaignPartyId = -1;
        public float DaysUntilNextPoliticalEvent = 8f;
        public bool IsSnapElection;
        public SnapElectionCause SnapElectionCause = SnapElectionCause.None;
        public List<int> CoalitionPartyIds = new List<int>();
        public int[] ApprovalByParty = new int[PartyCountRef.Value];

        // Parliamentary Caucuses & MP Records (v34)
        public List<PartyCaucus> Caucuses = new List<PartyCaucus>();
        public bool CabinetInitialized;

        // City & Building Spatial Polling Buffers
        public byte[] DominantPartyByBuilding;

        // Each building's split between the parties at the last election, as
        // fractions: party p of building b is at b * partyCount + p.
        public float[] PartyVoteShareByBuilding;
        public byte[] TurnoutByBuilding;         
        public byte[] SatisfactionByBuilding;   

        public List<ElectionResult> History = new List<ElectionResult>();
        public List<ParliamentBillRecord> ParliamentBillHistory = new List<ParliamentBillRecord>();
        public List<ParliamentPollSummary> ParliamentPollingHistory = new List<ParliamentPollSummary>();
        public List<ParliamentPollPoint> ParliamentPollTimeline = new List<ParliamentPollPoint>();
        public List<ParliamentTimelineEvent> ParliamentTimelineEvents = new List<ParliamentTimelineEvent>();

        public List<DistrictPolicies.Policies> AppliedVanillaPolicies = new List<DistrictPolicies.Policies>();
        public bool PoliciesApplied;
        public OverlayMode Overlay = OverlayMode.Off;
        public ElectionResult LastResult;
        public bool Initialized;
        public int NextBillNumber = 1;
        public float FailedCooldownRemaining;

        // Budget & Coalition Governance
        public float DaysSinceLastBudget = 0f;
        public bool NeedsEmergencyBudget = false;
        public bool IsBudgetPanelOpen = false;
        public bool HasBudgetBaseline;
        public int[] BrokenPromises = new int[PartyCountRef.Value];
        public float[] IncumbentFatigue = new float[PartyCountRef.Value];
        public int TermLeaderRotationsCount = 0;

        // Parliament numbers at which the archive files were split into parts
        public List<int> ArchiveSplits = new List<int>();

        // Infrastructure Capital Programs
        public List<CapitalProgramInstance> ActiveCapitalPrograms = new List<CapitalProgramInstance>();
        public long LastBudgetSurplus = 0;

        public PartyDef MajorCoalitionParty
        {
            get
            {
                if (CoalitionPartyIds == null || CoalitionPartyIds.Count == 0) return null;
                int best = CoalitionPartyIds[0];
                int bestSeats = CurrentSeats != null && best < CurrentSeats.Length ? CurrentSeats[best] : 0;
                for (int i = 1; i < CoalitionPartyIds.Count; i++)
                {
                    int p = CoalitionPartyIds[i];
                    if (CurrentSeats != null && p < CurrentSeats.Length && CurrentSeats[p] > bestSeats)
                    {
                        best = p;
                        bestSeats = CurrentSeats[p];
                    }
                }
                return (Config.Parties != null && best >= 0 && best < Config.Parties.Length) ? Config.Parties[best] : null;
            }
        }
    }
}
