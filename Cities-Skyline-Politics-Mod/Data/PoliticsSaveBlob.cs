using System;
using System.Collections.Generic;
using ColossalFramework.IO;
using UnityEngine;

namespace PoliticsMod
{
    public class PoliticsSaveBlob : IDataContainer
    {
        public float DaysSinceLastElection;
        public float DaysSinceCampaignStart;
        public int Phase;
        public int[] CurrentSeats;
        public float[] CurrentSupport;
        public float[] PoliticalMomentum;
        public List<PoliticalEventEffect> PoliticalEventEffects = new List<PoliticalEventEffect>();
        private bool HasPoliticalEventEffects;
        private bool RescaleCoalitionFatigue;
        public float[] CampaignFunds;
        public float[] LobbyistFunding;
        public float[] UnionFunding;
        public float[] MemberFunding;
        public float[] AdMomentum;
        public float[] AdStrengthByTier;
        public float[] AdDaysRemainingByTier;
        public float[] AdDurationByTier;
        public float[] AdRampUpDaysByTier;
        public float[] AdPeakDaysByTier;
        public float[] AdDaysSinceAiredByTier;
        public int[] AdUsesByTier;
        public List<CampaignAdInstance> ActiveCampaignAds = new List<CampaignAdInstance>();
        public float DaysSinceLastFunding;
        public float DaysSinceLastAIAd;
        public float NoConfidenceVoteCooldownRemaining;
        public int SelectedCampaignPartyId;
        public float DaysUntilNextPoliticalEvent;
        public bool IsSnapElection;
        public int SnapElectionCause;
        public List<int> CoalitionPartyIds = new List<int>();
        public int[] ApprovalByParty;
        public List<ElectionResult> History = new List<ElectionResult>();
        public List<ParliamentBillRecord> ParliamentBillHistory = new List<ParliamentBillRecord>();
        public List<ParliamentPollSummary> ParliamentPollingHistory = new List<ParliamentPollSummary>();
        public List<ParliamentPollPoint> ParliamentPollTimeline = new List<ParliamentPollPoint>();
        public List<ParliamentTimelineEvent> ParliamentTimelineEvents = new List<ParliamentTimelineEvent>();
        public bool PoliciesApplied;
        public List<int> AppliedVanillaPolicies = new List<int>();
        public int Overlay;
        public int[] BrokenPromises;
        public float[] IncumbentFatigue;
        public int TermLeaderRotationsCount;
        public float[] TrendSettingsValues;
        public List<int> ArchiveSplits = new List<int>();
        public float FailedCooldownRemaining;

        public float RcTermLengthDays;
        public float RcCampaignLengthDays;
        public float RcReElectionCooldownDays;
        public float RcDeficitPressureMultiplier = -1f;
        public float RcIncumbencyBonus = -1f;
        public List<PartyBlob> Parties = new List<PartyBlob>();
        public float[] VoterBiases;
        public bool MinimalChirps;
        public bool NeedsEmergencyBudget;
        public long LastBudgetSurplus;
        public bool HasBudgetBaseline;

        public List<CapitalProgramInstance> ActiveCapitalPrograms = new List<CapitalProgramInstance>();

        // v34: Party Caucus & Member of Parliament Persistence
        public List<PartyCaucus> Caucuses = new List<PartyCaucus>();
        public bool CabinetInitialized;
        public int[] TrafficFlowByDay = new int[8];
        public int[] TrafficSampleDay = new int[8];
        public int[] SickResidentsByDay = new int[16];
        public int[] SickResidentsSampleDay = new int[16];

        public static PoliticsSaveBlob From(PoliticsState st)
        {
            int[] trafficFlowByDay;
            int[] trafficSampleDay;
            int[] sickResidentsByDay;
            int[] sickResidentsSampleDay;
            CabinetEngine.CaptureSampleHistory(out trafficFlowByDay,
                out trafficSampleDay, out sickResidentsByDay,
                out sickResidentsSampleDay);
            var b = new PoliticsSaveBlob
            {
                DaysSinceLastElection = st.DaysSinceLastElection,
                DaysSinceCampaignStart = st.DaysSinceCampaignStart,
                Phase = (int)st.Phase,
                CurrentSeats = (int[])st.CurrentSeats?.Clone() ?? new int[PartyCountRef.Value],
                CurrentSupport = (float[])st.CurrentSupport?.Clone() ?? new float[PartyCountRef.Value],
                PoliticalMomentum = (float[])st.PoliticalMomentum?.Clone() ?? new float[PartyCountRef.Value],
                PoliticalEventEffects = ClonePoliticalEventEffects(st.PoliticalEventEffects),
                HasPoliticalEventEffects = true,
                CampaignFunds = (float[])st.CampaignFunds?.Clone() ?? new float[PartyCountRef.Value],
                LobbyistFunding = (float[])st.LobbyistFunding?.Clone() ?? new float[PartyCountRef.Value],
                UnionFunding = (float[])st.UnionFunding?.Clone() ?? new float[PartyCountRef.Value],
                MemberFunding = (float[])st.MemberFunding?.Clone() ?? new float[PartyCountRef.Value],
                AdMomentum = (float[])st.AdMomentum?.Clone() ?? new float[PartyCountRef.Value],
                AdStrengthByTier = (float[])st.AdStrengthByTier?.Clone() ?? new float[PartyCountRef.Value * 3],
                AdDaysRemainingByTier = (float[])st.AdDaysRemainingByTier?.Clone() ?? new float[PartyCountRef.Value * 3],
                AdDurationByTier = (float[])st.AdDurationByTier?.Clone() ?? new float[PartyCountRef.Value * 3],
                AdRampUpDaysByTier = (float[])st.AdRampUpDaysByTier?.Clone() ?? new float[PartyCountRef.Value * 3],
                AdPeakDaysByTier = (float[])st.AdPeakDaysByTier?.Clone() ?? new float[PartyCountRef.Value * 3],
                AdDaysSinceAiredByTier = (float[])st.AdDaysSinceAiredByTier?.Clone() ?? new float[PartyCountRef.Value * 3],
                AdUsesByTier = (int[])st.AdUsesByTier?.Clone() ?? new int[PartyCountRef.Value * 3],
                ActiveCampaignAds = CloneCampaignAds(st.ActiveCampaignAds),
                DaysSinceLastFunding = st.DaysSinceLastFunding,
                DaysSinceLastAIAd = st.DaysSinceLastAIAd,
                NoConfidenceVoteCooldownRemaining = st.NoConfidenceVoteCooldownRemaining,
                SelectedCampaignPartyId = st.SelectedCampaignPartyId,
                DaysUntilNextPoliticalEvent = st.DaysUntilNextPoliticalEvent,
                IsSnapElection = st.IsSnapElection,
                SnapElectionCause = (int)st.SnapElectionCause,
                CoalitionPartyIds = st.CoalitionPartyIds != null ? new List<int>(st.CoalitionPartyIds) : new List<int>(),
                ApprovalByParty = (int[])st.ApprovalByParty?.Clone() ?? new int[PartyCountRef.Value],
                History = st.History != null ? new List<ElectionResult>(st.History) : new List<ElectionResult>(),
                ParliamentBillHistory = st.ParliamentBillHistory != null ? new List<ParliamentBillRecord>(st.ParliamentBillHistory) : new List<ParliamentBillRecord>(),
                ParliamentPollingHistory = st.ParliamentPollingHistory != null ? new List<ParliamentPollSummary>(st.ParliamentPollingHistory) : new List<ParliamentPollSummary>(),
                ParliamentPollTimeline = st.ParliamentPollTimeline != null ? new List<ParliamentPollPoint>(st.ParliamentPollTimeline) : new List<ParliamentPollPoint>(),
                ParliamentTimelineEvents = st.ParliamentTimelineEvents != null ? new List<ParliamentTimelineEvent>(st.ParliamentTimelineEvents) : new List<ParliamentTimelineEvent>(),
                PoliciesApplied = st.PoliciesApplied,
                Overlay = (int)st.Overlay,
                FailedCooldownRemaining = st.FailedCooldownRemaining,
                RcTermLengthDays = RuntimeConfig.TermLengthDays,
                RcCampaignLengthDays = RuntimeConfig.CampaignLengthDays,
                RcReElectionCooldownDays = RuntimeConfig.ReElectionCooldownDays,
                RcDeficitPressureMultiplier = RuntimeConfig.DeficitPressureMultiplier,
                RcIncumbencyBonus = RuntimeConfig.IncumbencyBonus,
                NeedsEmergencyBudget = st.NeedsEmergencyBudget,
                LastBudgetSurplus = st.LastBudgetSurplus,
                HasBudgetBaseline = st.HasBudgetBaseline,
                BrokenPromises = (int[])st.BrokenPromises?.Clone() ?? new int[PartyCountRef.Value],
                IncumbentFatigue = (float[])st.IncumbentFatigue?.Clone() ?? new float[PartyCountRef.Value],
                TermLeaderRotationsCount = Mathf.Max(0, st.TermLeaderRotationsCount),
                TrendSettingsValues = TrendSettings.Export(),
                ArchiveSplits = st.ArchiveSplits != null ? new List<int>(st.ArchiveSplits) : new List<int>(),
                MinimalChirps = false,
                ActiveCapitalPrograms = CloneCapitalPrograms(st.ActiveCapitalPrograms),
                Caucuses = CloneCaucuses(st.Caucuses),
                CabinetInitialized = st.CabinetInitialized,
                TrafficFlowByDay = trafficFlowByDay,
                TrafficSampleDay = trafficSampleDay,
                SickResidentsByDay = sickResidentsByDay,
                SickResidentsSampleDay = sickResidentsSampleDay
            };

            if (st.AppliedVanillaPolicies != null)
            {
                foreach (var p in st.AppliedVanillaPolicies) b.AppliedVanillaPolicies.Add((int)p);
            }
            b.Parties = new List<PartyBlob>();
            if (Config.Parties != null)
            {
                foreach (var p in Config.Parties) b.Parties.Add(PartyBlob.FromParty(p));
            }
            b.VoterBiases = CaptureVoterBiases();
            return b;
        }

        private static List<CapitalProgramInstance> CloneCapitalPrograms(List<CapitalProgramInstance> list)
        {
            var clones = new List<CapitalProgramInstance>();
            if (list == null) return clones;
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                if (p == null) continue;
                clones.Add(new CapitalProgramInstance
                {
                    BillId = p.BillId,
                    Title = p.Title,
                    Portfolio = p.Portfolio,
                    AuthorizedBudget = p.AuthorizedBudget,
                    SpentAmount = p.SpentAmount,
                    TotalDays = p.TotalDays,
                    DaysRemaining = p.DaysRemaining,
                    HasTriggeredOverbudget = p.HasTriggeredOverbudget,
                    LastOverbudgetCost = p.LastOverbudgetCost,
                    IsFinanciallySettled = p.IsFinanciallySettled
                });
            }
            return clones;
        }

        private static List<CampaignAdInstance> CloneCampaignAds(
            List<CampaignAdInstance> list)
        {
            var clones = new List<CampaignAdInstance>();
            if (list == null) return clones;
            for (int i = 0; i < list.Count; i++)
            {
                CampaignAdInstance ad = list[i];
                if (ad == null) continue;
                clones.Add(new CampaignAdInstance
                {
                    PartyId = ad.PartyId,
                    Tier = ad.Tier,
                    Strength = ad.Strength,
                    DaysRemaining = ad.DaysRemaining,
                    DurationDays = ad.DurationDays,
                    RampUpDays = ad.RampUpDays,
                    PeakDays = ad.PeakDays,
                    DaysSinceAired = ad.DaysSinceAired
                });
            }
            return clones;
        }

        private static List<PartyCaucus> CloneCaucuses(List<PartyCaucus> list)
        {
            var clones = new List<PartyCaucus>();
            if (list == null) return clones;
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                if (c == null) continue;
                var caucusClone = new PartyCaucus
                {
                    PartyId = c.PartyId,
                    LeaderMpId = c.LeaderMpId,
                    SpillCooldownDays = c.SpillCooldownDays,
                    ConsecutivePanicDays = c.ConsecutivePanicDays,
                    FactionMood = c.FactionMood,
                    DaysUntilShadowReview = c.DaysUntilShadowReview,
                    LeaderTenureMpId = c.LeaderTenureMpId,
                    LeaderTenureDays = c.LeaderTenureDays,
                    Members = new List<MemberOfParliament>()
                };
                if (c.Members != null)
                {
                    for (int j = 0; j < c.Members.Count; j++)
                    {
                        var mp = c.Members[j];
                        if (mp == null) continue;
                        caucusClone.Members.Add(new MemberOfParliament
                        {
                            Id = mp.Id,
                            FirstName = mp.FirstName,
                            LastName = mp.LastName,
                            Name = mp.Name,
                            PartyId = mp.PartyId,
                            EconX = mp.EconX,
                            SocialY = mp.SocialY,
                            Discontent = mp.Discontent,
                            TermsServed = mp.TermsServed,
                            WhippedAgainstCount = mp.WhippedAgainstCount,
                            IsLeader = mp.IsLeader,
                            LeadershipFatigue = mp.LeadershipFatigue,
                            FactionId = mp.FactionId,
                            MinistryRole = mp.MinistryRole,
                            PmSatisfaction = mp.PmSatisfaction,
                            PositionSatisfaction = mp.PositionSatisfaction,
                            CareerFrustration = mp.CareerFrustration,
                            PortfolioPressure = mp.PortfolioPressure,
                            PortfolioAlertThreshold = mp.PortfolioAlertThreshold,
                            LastPortfolioAlertDay = mp.LastPortfolioAlertDay,
                            HasMinistryRequest = mp.HasMinistryRequest,
                            RequestedMinistryRole = mp.RequestedMinistryRole,
                            NextMinistryRequestDay = mp.NextMinistryRequestDay
                        });
                    }
                }
                clones.Add(caucusClone);
            }
            return clones;
        }

        private static float[] CaptureVoterBiases()
        {
            return new float[]
            {
                VoterTraits.BiasEduUneducated,
                VoterTraits.BiasEduEducated,
                VoterTraits.BiasEduWellEducated,
                VoterTraits.BiasEduHighlyEducated,
                VoterTraits.BiasWealthLow,
                VoterTraits.BiasWealthMedium,
                VoterTraits.BiasWealthHigh,
                VoterTraits.BiasEmployed,
                VoterTraits.BiasUnemployed,
                VoterTraits.BiasYoung,
                VoterTraits.BiasAdult,
                VoterTraits.BiasSenior,
                VoterTraits.BiasSick,
                VoterTraits.BiasHighPollution,
            };
        }

        private static void ApplyVoterBiases(float[] v)
        {
            if (v == null || v.Length < 14) return;
            VoterTraits.BiasEduUneducated = v[0];
            VoterTraits.BiasEduEducated = v[1];
            VoterTraits.BiasEduWellEducated = v[2];
            VoterTraits.BiasEduHighlyEducated = v[3];
            VoterTraits.BiasWealthLow = v[4];
            VoterTraits.BiasWealthMedium = v[5];
            VoterTraits.BiasWealthHigh = v[6];
            VoterTraits.BiasEmployed = v[7];
            VoterTraits.BiasUnemployed = v[8];
            VoterTraits.BiasYoung = v[9];
            VoterTraits.BiasAdult = v[10];
            VoterTraits.BiasSenior = v[11];
            VoterTraits.BiasSick = v[12];
            VoterTraits.BiasHighPollution = v[13];
        }

        public void Apply(PoliticsState st)
        {
            st.BrokenPromises = BrokenPromises ?? new int[PartyCountRef.Value];
            st.IncumbentFatigue = IncumbentFatigue ?? new float[PartyCountRef.Value];
            st.TermLeaderRotationsCount = TermLeaderRotationsCount;
            TrendSettings.Import(TrendSettingsValues);
            st.ArchiveSplits = ArchiveSplits != null ? new List<int>(ArchiveSplits) : new List<int>();
            st.DaysSinceLastElection = DaysSinceLastElection;
            st.DaysSinceCampaignStart = DaysSinceCampaignStart;
            st.Phase = (ElectionPhase)Phase;
            st.CurrentSeats = CurrentSeats ?? new int[PartyCountRef.Value];
            st.CurrentSupport = CurrentSupport ?? new float[PartyCountRef.Value];
            st.PoliticalMomentum = PoliticalMomentum ?? new float[PartyCountRef.Value];
            st.PoliticalEventEffects = ClonePoliticalEventEffects(PoliticalEventEffects);
            st.CampaignFunds = CampaignFunds ?? new float[PartyCountRef.Value];
            st.LobbyistFunding = LobbyistFunding ?? new float[PartyCountRef.Value];
            st.UnionFunding = UnionFunding ?? new float[PartyCountRef.Value];
            st.MemberFunding = MemberFunding ?? new float[PartyCountRef.Value];
            st.AdMomentum = AdMomentum ?? new float[PartyCountRef.Value];
            st.AdStrengthByTier = AdStrengthByTier ?? new float[PartyCountRef.Value * 3];
            st.AdDaysRemainingByTier = AdDaysRemainingByTier ?? new float[PartyCountRef.Value * 3];
            st.AdDurationByTier = AdDurationByTier ?? new float[PartyCountRef.Value * 3];
            st.AdRampUpDaysByTier = AdRampUpDaysByTier ?? new float[PartyCountRef.Value * 3];
            st.AdPeakDaysByTier = AdPeakDaysByTier ?? new float[PartyCountRef.Value * 3];
            st.AdDaysSinceAiredByTier = AdDaysSinceAiredByTier ?? new float[PartyCountRef.Value * 3];
            st.AdUsesByTier = AdUsesByTier ?? new int[PartyCountRef.Value * 3];
            st.ActiveCampaignAds = CloneCampaignAds(ActiveCampaignAds);
            st.DaysSinceLastFunding = DaysSinceLastFunding;
            st.DaysSinceLastAIAd = DaysSinceLastAIAd;
            st.NoConfidenceVoteCooldownRemaining = NoConfidenceVoteCooldownRemaining;
            st.SelectedCampaignPartyId = SelectedCampaignPartyId;
            st.DaysUntilNextPoliticalEvent = DaysUntilNextPoliticalEvent > 0f ? DaysUntilNextPoliticalEvent : 8f;
            st.IsSnapElection = IsSnapElection;
            st.SnapElectionCause = (SnapElectionCause)SnapElectionCause;
            st.ApprovalByParty = ApprovalByParty ?? new int[PartyCountRef.Value];
            st.CoalitionPartyIds = CoalitionPartyIds ?? new List<int>();
            st.History = History ?? new List<ElectionResult>();
            st.ParliamentBillHistory = ParliamentBillHistory ?? new List<ParliamentBillRecord>();
            st.ParliamentPollingHistory = ParliamentPollingHistory ?? new List<ParliamentPollSummary>();
            st.ParliamentPollTimeline = ParliamentPollTimeline ?? new List<ParliamentPollPoint>();
            st.ParliamentTimelineEvents = ParliamentTimelineEvents ?? new List<ParliamentTimelineEvent>();
            st.PoliciesApplied = PoliciesApplied;
            st.NeedsEmergencyBudget = NeedsEmergencyBudget;
            st.LastBudgetSurplus = LastBudgetSurplus;
            st.HasBudgetBaseline = HasBudgetBaseline ||
                LastBudgetSurplus != 0;
            st.Overlay = OverlayMode.Off;
            st.FailedCooldownRemaining = FailedCooldownRemaining;
            st.ActiveCapitalPrograms = ActiveCapitalPrograms ?? new List<CapitalProgramInstance>();

            // Apply restored caucuses or ensure they generate freshly for older saves
            st.Caucuses = Caucuses != null && Caucuses.Count > 0 
                ? CloneCaucuses(Caucuses) 
                : new List<PartyCaucus>();
            st.CabinetInitialized = CabinetInitialized;
            CabinetEngine.RestoreSampleHistory(TrafficFlowByDay,
                TrafficSampleDay, SickResidentsByDay,
                SickResidentsSampleDay);

            st.AppliedVanillaPolicies.Clear();
            if (AppliedVanillaPolicies != null)
            {
                foreach (var i in AppliedVanillaPolicies)
                    st.AppliedVanillaPolicies.Add((DistrictPolicies.Policies)i);
            }

            if (RcTermLengthDays > 0f) RuntimeConfig.TermLengthDays = RcTermLengthDays;
            if (RcCampaignLengthDays > 0f) RuntimeConfig.CampaignLengthDays = RcCampaignLengthDays;
            if (RcReElectionCooldownDays >= 0f) RuntimeConfig.ReElectionCooldownDays = RcReElectionCooldownDays;
            if (RcDeficitPressureMultiplier >= 0f) RuntimeConfig.DeficitPressureMultiplier = RcDeficitPressureMultiplier;
            if (RcIncumbencyBonus >= 0f) RuntimeConfig.IncumbencyBonus = RcIncumbencyBonus;
            RuntimeConfig.ClampAll();

            if (Parties != null && Parties.Count > 0)
            {
                var arr = new PartyDef[Parties.Count];
                for (int i = 0; i < Parties.Count; i++)
                {
                    arr[i] = Parties[i].ToParty();
                    arr[i].Id = i;
                }
                Config.Parties = arr;
            }

            if (VoterBiases != null && VoterBiases.Length >= 14) ApplyVoterBiases(VoterBiases);
            DebugFlags.MinimalChirps = false;

            if (HasPoliticalEventEffects)
                PoliticalTrends.RestorePoliticalEventEffects(st);
            else
                PoliticalTrends.RestoreLegacyMomentum(st);

            if (st.History.Count > 0) st.LastResult = st.History[st.History.Count - 1];
            CampaignFinance.EnsureState();

            // Reconcile and ensure complete caucuses for every party
            CaucusEngine.EnsureCaucuses();

            // Older saves carried every coalition party at the government-wide
            // rate; new ones accrue by seat share as they go, so they need no fix.
            if (RescaleCoalitionFatigue)
                Grievances.RescaleCoalitionFatigueBySeatShare(st);

            st.Initialized = true;
            if (InfraTrackerUI.Instance != null) InfraTrackerUI.Instance.IsDirty = true;
        }

        private static List<PoliticalEventEffect> ClonePoliticalEventEffects(List<PoliticalEventEffect> effects)
        {
            var clones = new List<PoliticalEventEffect>();
            if (effects == null) return clones;
            for (int i = 0; i < effects.Count; i++)
            {
                var e = effects[i];
                if (e == null) continue;
                clones.Add(new PoliticalEventEffect
                {
                    PartyId = e.PartyId,
                    Change = e.Change,
                    RampUpDays = e.RampUpDays,
                    PeakDays = e.PeakDays,
                    DeclineDays = e.DeclineDays,
                    ElapsedDays = e.ElapsedDays,
                    IsLeaderBounce = e.IsLeaderBounce
                });
            }
            return clones;
        }

        public void Serialize(DataSerializer s)
        {
            s.WriteFloat(DaysSinceLastElection);
            s.WriteFloat(DaysSinceCampaignStart);
            s.WriteInt32(Phase);

            s.WriteInt32(CurrentSeats.Length);
            for (int i = 0; i < CurrentSeats.Length; i++) s.WriteInt32(CurrentSeats[i]);
            for (int i = 0; i < CurrentSupport.Length; i++) s.WriteFloat(CurrentSupport[i]);
            for (int i = 0; i < ApprovalByParty.Length; i++) s.WriteInt32(ApprovalByParty[i]);

            s.WriteInt32(CoalitionPartyIds.Count);
            foreach (var id in CoalitionPartyIds) s.WriteInt32(id);

            s.WriteInt32(History.Count);
            foreach (var r in History) r.Serialize(s);

            s.WriteBool(PoliciesApplied);
            s.WriteInt32(AppliedVanillaPolicies.Count);
            foreach (var p in AppliedVanillaPolicies) s.WriteInt32(p);

            s.WriteInt32(Overlay);
            s.WriteFloat(FailedCooldownRemaining);

            if (s.version >= 2)
            {
                s.WriteFloat(RcTermLengthDays);
                s.WriteFloat(RcCampaignLengthDays);
                s.WriteFloat(RcReElectionCooldownDays);
            }

            if (s.version >= 3)
            {
                int pc = Parties != null ? Parties.Count : 0;
                s.WriteInt32(pc);
                for (int i = 0; i < pc; i++) Parties[i].Serialize(s);
            }

            if (s.version >= 4)
            {
                var vb = VoterBiases ?? new float[14];
                s.WriteInt32(vb.Length);
                for (int i = 0; i < vb.Length; i++) s.WriteFloat(vb[i]);
            }

            if (s.version >= 6) s.WriteBool(MinimalChirps);
            if (s.version >= 8) s.WriteFloat(RcDeficitPressureMultiplier);
            if (s.version >= 9) s.WriteFloat(RcIncumbencyBonus);
            if (s.version >= 11) s.WriteBool(NeedsEmergencyBudget);

            if (s.version >= 12)
            {
                s.WriteInt32(BrokenPromises.Length);
                for (int i = 0; i < BrokenPromises.Length; i++) s.WriteInt32(BrokenPromises[i]);
            }

            if (s.version >= 13)
            {
                int fatigueCount = IncumbentFatigue != null ? IncumbentFatigue.Length : 0;
                s.WriteInt32(fatigueCount);
                for (int i = 0; i < fatigueCount; i++) s.WriteFloat(IncumbentFatigue[i]);
            }

            if (s.version >= 15)
            {
                int momentumCount = PoliticalMomentum != null ? PoliticalMomentum.Length : 0;
                s.WriteInt32(momentumCount);
                for (int i = 0; i < momentumCount; i++) s.WriteFloat(PoliticalMomentum[i]);
                s.WriteFloat(DaysUntilNextPoliticalEvent);
            }

            if (s.version >= 16) s.WriteBool(IsSnapElection);

            if (s.version >= 18)
            {
                WriteFloatArray(s, CampaignFunds);
                WriteFloatArray(s, LobbyistFunding);
                WriteFloatArray(s, UnionFunding);
                WriteFloatArray(s, MemberFunding);
                WriteFloatArray(s, AdMomentum);
                s.WriteFloat(DaysSinceLastFunding);
                s.WriteFloat(DaysSinceLastAIAd);
                s.WriteInt32(SelectedCampaignPartyId);
            }

            if (s.version >= 19)
            {
                WriteFloatArray(s, AdStrengthByTier);
                WriteFloatArray(s, AdDaysRemainingByTier);
                WriteFloatArray(s, AdDurationByTier);
                WriteIntArray(s, AdUsesByTier);
            }

            if (s.version >= 20) s.WriteInt32(SnapElectionCause);

            if (s.version >= 21)
            {
                WriteFloatArray(s, AdRampUpDaysByTier);
                WriteFloatArray(s, AdDaysSinceAiredByTier);
            }

            if (s.version >= 28) WriteFloatArray(s, AdPeakDaysByTier);

            if (s.version >= 24)
            {
                int billCount = ParliamentBillHistory != null ? ParliamentBillHistory.Count : 0;
                s.WriteInt32(billCount);
                for (int i = 0; i < billCount; i++)
                {
                    var bill = ParliamentBillHistory[i];
                    s.WriteInt32(bill.ParliamentNumber);
                    s.WriteInt32(bill.Year);
                    s.WriteInt32(bill.Month);
                    s.WriteInt32(bill.Day);
                    if (s.version >= 26) s.WriteInt32(bill.DayIndex);
                    s.WriteUniqueStringArray(new[] { bill.BillName ?? "" });
                    s.WriteUniqueStringArray(new[] { bill.VoteType ?? "" });
                    s.WriteBool(bill.Passed);
                    if (s.version >= 25)
                    {
                        s.WriteBool(bill.HasVoteTally);
                        s.WriteInt32(bill.YesVotes);
                        s.WriteInt32(bill.NoVotes);
                        s.WriteInt32(bill.AbstainVotes);
                    }
                    if (s.version >= 38)
                    {
                        s.WriteBool(bill.HasPartyVoteBreakdown);
                        s.WriteUniqueStringArray(bill.PartyNames ?? new string[0]);
                        WriteIntArray(s, bill.YesVotesByParty);
                        WriteIntArray(s, bill.NoVotesByParty);
                        WriteIntArray(s, bill.AbstainVotesByParty);
                        s.WriteBool(bill.SpeakerTieBreak);
                    }
                }
            }

            if (s.version >= 29) s.WriteFloat(NoConfidenceVoteCooldownRemaining);

            if (s.version >= 30)
            {
                int programCount = ActiveCapitalPrograms != null ? ActiveCapitalPrograms.Count : 0;
                s.WriteInt32(programCount);
                for (int i = 0; i < programCount; i++)
                {
                    var prog = ActiveCapitalPrograms[i];
                    s.WriteInt32(prog.BillId);
                    s.WriteUniqueStringArray(new[] { prog.Title ?? "" });
                    s.WriteInt32((int)prog.Portfolio);
                    WriteInt64(s, prog.AuthorizedBudget);
                    WriteInt64(s, prog.SpentAmount);
                    s.WriteFloat(prog.TotalDays);
                    s.WriteFloat(prog.DaysRemaining);
                    s.WriteBool(prog.HasTriggeredOverbudget);
                    WriteInt64(s, prog.LastOverbudgetCost);
                    if (s.version >= 44)
                        s.WriteBool(prog.IsFinanciallySettled);
                }
            }

            // v32: Full Timeline & Polling Persistence
            if (s.version >= 32)
            {
                int ptCount = ParliamentPollTimeline != null ? ParliamentPollTimeline.Count : 0;
                s.WriteInt32(ptCount);
                for (int i = 0; i < ptCount; i++)
                {
                    var pt = ParliamentPollTimeline[i];
                    s.WriteInt32(pt.ParliamentNumber);
                    s.WriteInt32(pt.DayIndex);
                    WriteFloatArray(s, pt.ShareByParty);
                }

                int evCount = ParliamentTimelineEvents != null ? ParliamentTimelineEvents.Count : 0;
                s.WriteInt32(evCount);
                for (int i = 0; i < evCount; i++)
                {
                    var ev = ParliamentTimelineEvents[i];
                    s.WriteInt32(ev.ParliamentNumber);
                    s.WriteInt32(ev.DayIndex);
                    s.WriteInt32(ev.Year);
                    s.WriteInt32(ev.Month);
                    s.WriteInt32(ev.Day);
                    s.WriteUniqueStringArray(new[] { ev.Label ?? "" });
                }

                int sumCount = ParliamentPollingHistory != null ? ParliamentPollingHistory.Count : 0;
                s.WriteInt32(sumCount);
                for (int i = 0; i < sumCount; i++)
                {
                    var sum = ParliamentPollingHistory[i];
                    s.WriteInt32(sum.ParliamentNumber);
                    s.WriteInt32(sum.SampleCount);
                    WriteFloatArray(s, sum.TotalShareByParty);
                }
            }

            // v34: Party Caucus & Member of Parliament Persistence
            if (s.version >= 34)
            {
                int caucusCount = Caucuses != null ? Caucuses.Count : 0;
                s.WriteInt32(caucusCount);
                for (int i = 0; i < caucusCount; i++)
                {
                    var caucus = Caucuses[i];
                    s.WriteInt32(caucus.PartyId);
                    s.WriteInt32(caucus.LeaderMpId);
                    s.WriteFloat(caucus.SpillCooldownDays);
                    if (s.version >= 45)
                    {
                        s.WriteInt32(caucus.LeaderTenureMpId);
                        s.WriteFloat(caucus.LeaderTenureDays);
                    }

                    int memberCount = caucus.Members != null ? caucus.Members.Count : 0;
                    s.WriteInt32(memberCount);
                    for (int m = 0; m < memberCount; m++)
                    {
                        var mp = caucus.Members[m];
                        s.WriteInt32(mp.Id);
                        s.WriteUniqueStringArray(new[] { mp.Name ?? "" });
                        s.WriteInt32(mp.PartyId);
                        s.WriteFloat(mp.EconX);
                        s.WriteFloat(mp.SocialY);
                        s.WriteFloat(mp.Discontent);
                        s.WriteInt32(mp.TermsServed);
                        s.WriteInt32(mp.WhippedAgainstCount);
                        s.WriteBool(mp.IsLeader);
                    }
                    if (s.version >= 35) s.WriteFloat(caucus.ConsecutivePanicDays);
                    if (s.version >= 36)
                    {
                        s.WriteFloat(caucus.FactionMood);
                        s.WriteFloat(caucus.DaysUntilShadowReview);
                        for (int m = 0; m < memberCount; m++)
                        {
                            var mp = caucus.Members[m];
                            s.WriteInt32(mp.FactionId);
                            s.WriteInt32((int)mp.MinistryRole);
                            s.WriteFloat(mp.PmSatisfaction);
                            s.WriteFloat(mp.PositionSatisfaction);
                            s.WriteFloat(mp.CareerFrustration);
                            s.WriteFloat(mp.PortfolioPressure);
                            s.WriteInt32(mp.LastPortfolioAlertDay);
                            if (s.version >= 37)
                                s.WriteFloat(mp.PortfolioAlertThreshold);
                            if (s.version >= 42)
                            {
                                s.WriteBool(mp.HasMinistryRequest);
                                s.WriteInt32((int)mp.RequestedMinistryRole);
                                s.WriteInt32(mp.NextMinistryRequestDay);
                            }
                            if (s.version >= 46)
                                s.WriteFloat(mp.LeadershipFatigue);
                        }
                    }
                }
            }
            if (s.version >= 36) s.WriteBool(CabinetInitialized);
            if (s.version >= 39)
            {
                int adCount = ActiveCampaignAds != null ? ActiveCampaignAds.Count : 0;
                s.WriteInt32(adCount);
                for (int i = 0; i < adCount; i++)
                {
                    CampaignAdInstance ad = ActiveCampaignAds[i];
                    s.WriteInt32(ad.PartyId);
                    s.WriteInt32(ad.Tier);
                    s.WriteFloat(ad.Strength);
                    s.WriteFloat(ad.DaysRemaining);
                    s.WriteFloat(ad.DurationDays);
                    s.WriteFloat(ad.RampUpDays);
                    s.WriteFloat(ad.PeakDays);
                    s.WriteFloat(ad.DaysSinceAired);
                }
            }
            if (s.version >= 40)
            {
                WriteInt64(s, LastBudgetSurplus);
                s.WriteBool(HasBudgetBaseline);
            }
            if (s.version >= 43)
            {
                WriteIntArray(s, TrafficFlowByDay);
                WriteIntArray(s, TrafficSampleDay);
            }
            if (s.version >= 47)
            {
                WriteIntArray(s, SickResidentsByDay);
                WriteIntArray(s, SickResidentsSampleDay);
            }
            if (s.version >= 48)
            {
                int trendCount = PoliticalEventEffects != null ? PoliticalEventEffects.Count : 0;
                s.WriteInt32(trendCount);
                for (int i = 0; i < trendCount; i++)
                {
                    PoliticalEventEffect effect = PoliticalEventEffects[i];
                    s.WriteInt32(effect.PartyId);
                    s.WriteFloat(effect.Change);
                    s.WriteFloat(effect.RampUpDays);
                    s.WriteFloat(effect.PeakDays);
                    s.WriteFloat(effect.DeclineDays);
                    s.WriteFloat(effect.ElapsedDays);
                    s.WriteBool(effect.IsLeaderBounce);
                }
            }
            if (s.version >= 49) s.WriteInt32(TermLeaderRotationsCount);
            if (s.version >= 50) WriteFloatArray(s, TrendSettingsValues);
            if (s.version >= 50)
            {
                int splitCount = ArchiveSplits != null ? ArchiveSplits.Count : 0;
                s.WriteInt32(splitCount);
                for (int i = 0; i < splitCount; i++) s.WriteInt32(ArchiveSplits[i]);
            }
        }

        public void Deserialize(DataSerializer s)
        {
            RescaleCoalitionFatigue = s.version < 48;
            DaysSinceLastElection = s.ReadFloat();
            DaysSinceCampaignStart = s.ReadFloat();
            Phase = s.ReadInt32();

            int n = s.ReadInt32();
            CurrentSeats = new int[n];
            CurrentSupport = new float[n];
            ApprovalByParty = new int[n];
            for (int i = 0; i < n; i++) CurrentSeats[i] = s.ReadInt32();
            for (int i = 0; i < n; i++) CurrentSupport[i] = s.ReadFloat();
            for (int i = 0; i < n; i++) ApprovalByParty[i] = s.ReadInt32();

            int c = s.ReadInt32();
            CoalitionPartyIds = new List<int>(c);
            for (int i = 0; i < c; i++) CoalitionPartyIds.Add(s.ReadInt32());

            int h = s.ReadInt32();
            History = new List<ElectionResult>(h);
            for (int i = 0; i < h; i++)
            {
                var r = new ElectionResult();
                r.Deserialize(s);
                History.Add(r);
            }

            PoliciesApplied = s.ReadBool();
            int ap = s.ReadInt32();
            AppliedVanillaPolicies = new List<int>(ap);
            for (int i = 0; i < ap; i++) AppliedVanillaPolicies.Add(s.ReadInt32());

            Overlay = s.ReadInt32();
            FailedCooldownRemaining = s.ReadFloat();

            if (s.version >= 2)
            {
                RcTermLengthDays = s.ReadFloat();
                RcCampaignLengthDays = s.ReadFloat();
                RcReElectionCooldownDays = s.ReadFloat();
            }

            if (s.version >= 3)
            {
                int pc = s.ReadInt32();
                Parties = new List<PartyBlob>(pc);
                for (int i = 0; i < pc; i++)
                {
                    var pb = new PartyBlob();
                    pb.Deserialize(s);
                    Parties.Add(pb);
                }
            }

            if (s.version >= 4)
            {
                int vl = s.ReadInt32();
                VoterBiases = new float[vl];
                for (int i = 0; i < vl; i++) VoterBiases[i] = s.ReadFloat();
            }

            MinimalChirps = s.version >= 6 && s.ReadBool();
            RcDeficitPressureMultiplier = s.version >= 8 ? s.ReadFloat() : -1f;
            RcIncumbencyBonus = s.version >= 9 ? s.ReadFloat() : -1f;
            NeedsEmergencyBudget = s.version >= 11 && s.ReadBool();

            if (s.version >= 12)
            {
                int bp = s.ReadInt32();
                BrokenPromises = new int[bp];
                for (int i = 0; i < bp; i++) BrokenPromises[i] = s.ReadInt32();
            }
            else BrokenPromises = new int[PartyCountRef.Value];

            if (s.version >= 13)
            {
                int fatigueCount = s.ReadInt32();
                IncumbentFatigue = new float[fatigueCount];
                for (int i = 0; i < fatigueCount; i++) IncumbentFatigue[i] = s.ReadFloat();
            }
            else IncumbentFatigue = new float[PartyCountRef.Value];

            if (s.version >= 15)
            {
                int momentumCount = s.ReadInt32();
                PoliticalMomentum = new float[momentumCount];
                for (int i = 0; i < momentumCount; i++) PoliticalMomentum[i] = s.ReadFloat();
                DaysUntilNextPoliticalEvent = s.ReadFloat();
            }
            else
            {
                PoliticalMomentum = new float[PartyCountRef.Value];
                DaysUntilNextPoliticalEvent = 8f;
            }

            IsSnapElection = s.version >= 16 && s.ReadBool();

            if (s.version >= 18)
            {
                CampaignFunds = ReadFloatArray(s);
                LobbyistFunding = ReadFloatArray(s);
                UnionFunding = ReadFloatArray(s);
                MemberFunding = ReadFloatArray(s);
                AdMomentum = ReadFloatArray(s);
                DaysSinceLastFunding = s.ReadFloat();
                DaysSinceLastAIAd = s.ReadFloat();
                SelectedCampaignPartyId = s.ReadInt32();
            }

            if (s.version >= 19)
            {
                AdStrengthByTier = ReadFloatArray(s);
                AdDaysRemainingByTier = ReadFloatArray(s);
                AdDurationByTier = ReadFloatArray(s);
                AdUsesByTier = ReadIntArray(s);
            }

            SnapElectionCause = s.version >= 20 ? s.ReadInt32() : (int)PoliticsMod.SnapElectionCause.None;

            if (s.version >= 21)
            {
                AdRampUpDaysByTier = ReadFloatArray(s);
                AdDaysSinceAiredByTier = ReadFloatArray(s);
            }

            AdPeakDaysByTier = s.version >= 28 ? ReadFloatArray(s) : new float[AdStrengthByTier.Length];

            ParliamentBillHistory = new List<ParliamentBillRecord>();
            if (s.version >= 24)
            {
                int billCount = s.ReadInt32();
                for (int i = 0; i < billCount; i++)
                {
                    int pNum = s.ReadInt32();
                    int yr = s.ReadInt32();
                    int mo = s.ReadInt32();
                    int dy = s.ReadInt32();
                    int dyIdx = s.version >= 26 ? s.ReadInt32() : -1;
                    string[] bName = s.ReadUniqueStringArray();
                    string[] vType = s.ReadUniqueStringArray();
                    bool passed = s.ReadBool();
                    bool hasTally = s.version >= 25 && s.ReadBool();
                    int yes = hasTally ? s.ReadInt32() : 0;
                    int no = hasTally ? s.ReadInt32() : 0;
                    int abs = hasTally ? s.ReadInt32() : 0;
                    bool hasPartyBreakdown = false;
                    string[] partyNames = null;
                    int[] partyYes = null;
                    int[] partyNo = null;
                    int[] partyAbstain = null;
                    bool speakerTieBreak = false;
                    if (s.version >= 38)
                    {
                        hasPartyBreakdown = s.ReadBool();
                        partyNames = s.ReadUniqueStringArray();
                        partyYes = ReadIntArray(s);
                        partyNo = ReadIntArray(s);
                        partyAbstain = ReadIntArray(s);
                        speakerTieBreak = s.ReadBool();
                    }

                    ParliamentBillHistory.Add(new ParliamentBillRecord
                    {
                        ParliamentNumber = pNum,
                        Year = yr,
                        Month = mo,
                        Day = dy,
                        DayIndex = dyIdx,
                        BillName = bName != null && bName.Length > 0 ? bName[0] : "",
                        VoteType = vType != null && vType.Length > 0 ? vType[0] : "",
                        Passed = passed,
                        HasVoteTally = hasTally,
                        YesVotes = yes,
                        NoVotes = no,
                        AbstainVotes = abs,
                        HasPartyVoteBreakdown = hasPartyBreakdown,
                        PartyNames = partyNames,
                        YesVotesByParty = partyYes,
                        NoVotesByParty = partyNo,
                        AbstainVotesByParty = partyAbstain,
                        SpeakerTieBreak = speakerTieBreak
                    });
                }
            }

            NoConfidenceVoteCooldownRemaining = s.version >= 29 ? UnityEngine.Mathf.Max(0f, s.ReadFloat()) : 0f;

            if (s.version >= 30)
            {
                int programCount = s.ReadInt32();
                ActiveCapitalPrograms = new List<CapitalProgramInstance>(programCount);
                for (int i = 0; i < programCount; i++)
                {
                    int bId = s.ReadInt32();
                    string[] tArr = s.ReadUniqueStringArray();
                    string title = (tArr != null && tArr.Length > 0) ? tArr[0] : "";
                    var port = (InfraPortfolioType)s.ReadInt32();
                    long auth = ReadInt64(s);
                    long spent = ReadInt64(s);
                    float totDays = s.ReadFloat();
                    float remDays = s.ReadFloat();

                    bool overbudgetTriggered = spent > auth;
                    long lastOverbudgetCost = spent;

                    if (s.version >= 31)
                    {
                        overbudgetTriggered = s.ReadBool();
                        lastOverbudgetCost = ReadInt64(s);
                    }
                    bool financiallySettled = s.version >= 44 && s.ReadBool();

                    ActiveCapitalPrograms.Add(new CapitalProgramInstance
                    {
                        BillId = bId,
                        Title = title,
                        Portfolio = port,
                        AuthorizedBudget = auth,
                        SpentAmount = spent,
                        TotalDays = totDays,
                        DaysRemaining = remDays,
                        HasTriggeredOverbudget = overbudgetTriggered,
                        LastOverbudgetCost = lastOverbudgetCost,
                        IsFinanciallySettled = financiallySettled
                    });
                }
            }
            else
            {
                ActiveCapitalPrograms = new List<CapitalProgramInstance>();
            }

            // v32: Read Polling Timeline & Events safely
            if (s.version >= 32)
            {
                int ptCount = s.ReadInt32();
                ParliamentPollTimeline = new List<ParliamentPollPoint>(ptCount);
                for (int i = 0; i < ptCount; i++)
                {
                    int pNum = s.ReadInt32();
                    int dIdx = s.ReadInt32();
                    float[] shares = ReadFloatArray(s);
                    ParliamentPollTimeline.Add(new ParliamentPollPoint
                    {
                        ParliamentNumber = pNum,
                        DayIndex = dIdx,
                        ShareByParty = shares
                    });
                }

                int evCount = s.ReadInt32();
                ParliamentTimelineEvents = new List<ParliamentTimelineEvent>(evCount);
                for (int i = 0; i < evCount; i++)
                {
                    int pNum = s.ReadInt32();
                    int dIdx = s.ReadInt32();
                    int yr = s.ReadInt32();
                    int mo = s.ReadInt32();
                    int dy = s.ReadInt32();
                    string[] lbl = s.ReadUniqueStringArray();
                    ParliamentTimelineEvents.Add(new ParliamentTimelineEvent
                    {
                        ParliamentNumber = pNum,
                        DayIndex = dIdx,
                        Year = yr,
                        Month = mo,
                        Day = dy,
                        Label = (lbl != null && lbl.Length > 0) ? lbl[0] : ""
                    });
                }

                int sumCount = s.ReadInt32();
                ParliamentPollingHistory = new List<ParliamentPollSummary>(sumCount);
                for (int i = 0; i < sumCount; i++)
                {
                    int pNum = s.ReadInt32();
                    int sc = s.ReadInt32();
                    float[] totals = ReadFloatArray(s);
                    ParliamentPollingHistory.Add(new ParliamentPollSummary
                    {
                        ParliamentNumber = pNum,
                        SampleCount = sc,
                        TotalShareByParty = totals
                    });
                }
            }
            else
            {
                ParliamentPollTimeline = new List<ParliamentPollPoint>();
                ParliamentTimelineEvents = new List<ParliamentTimelineEvent>();
                ParliamentPollingHistory = new List<ParliamentPollSummary>();
            }

            // v34: Party Caucus & Member of Parliament Persistence
            if (s.version >= 34)
            {
                int caucusCount = s.ReadInt32();
                Caucuses = new List<PartyCaucus>(caucusCount);
                for (int i = 0; i < caucusCount; i++)
                {
                    int partyId = s.ReadInt32();
                    int leaderId = s.ReadInt32();
                    float spillCd = s.ReadFloat();
                    int leaderTenureMpId = s.version >= 45
                        ? s.ReadInt32()
                        : leaderId;
                    float leaderTenureDays = s.version >= 45
                        ? Mathf.Max(0f, s.ReadFloat())
                        : 0f;

                    int memberCount = s.ReadInt32();
                    var members = new List<MemberOfParliament>(memberCount);
                    for (int m = 0; m < memberCount; m++)
                    {
                        int mpId = s.ReadInt32();
                        string[] nameArr = s.ReadUniqueStringArray();
                        string mpName = (nameArr != null && nameArr.Length > 0) ? nameArr[0] : "";
                        int mpPartyId = s.ReadInt32();
                        float econX = s.ReadFloat();
                        float socialY = s.ReadFloat();
                        float discontent = s.ReadFloat();
                        int terms = s.ReadInt32();
                        int whipped = s.ReadInt32();
                        bool isLeader = s.ReadBool();

                        members.Add(new MemberOfParliament
                        {
                            Id = mpId,
                            Name = mpName,
                            PartyId = mpPartyId,
                            EconX = econX,
                            SocialY = socialY,
                            Discontent = discontent,
                            TermsServed = terms,
                            WhippedAgainstCount = whipped,
                            IsLeader = isLeader
                        });
                    }

                    float consecutivePanicDays = s.version >= 35 ? s.ReadFloat() : 0f;
                    float factionMood = 0f;
                    if (s.version >= 36)
                    {
                        factionMood = s.ReadFloat();
                        float daysUntilShadowReview = s.ReadFloat();
                        for (int m = 0; m < members.Count; m++)
                        {
                            MemberOfParliament mp = members[m];
                            mp.FactionId = s.ReadInt32();
                            mp.MinistryRole = (MinistryRole)s.ReadInt32();
                            mp.PmSatisfaction = s.ReadFloat();
                            mp.PositionSatisfaction = s.ReadFloat();
                            mp.CareerFrustration = s.ReadFloat();
                            mp.PortfolioPressure = s.ReadFloat();
                            mp.LastPortfolioAlertDay = s.ReadInt32();
                            if (s.version >= 37)
                                mp.PortfolioAlertThreshold = s.ReadFloat();
                            else
                                mp.EnsurePortfolioAlertThreshold();
                            if (s.version >= 42)
                            {
                                mp.HasMinistryRequest = s.ReadBool();
                                mp.RequestedMinistryRole =
                                    (MinistryRole)s.ReadInt32();
                                mp.NextMinistryRequestDay = s.ReadInt32();
                            }
                            if (s.version >= 46)
                                mp.LeadershipFatigue = Mathf.Clamp01(
                                    s.ReadFloat());
                        }
                        Caucuses.Add(new PartyCaucus
                        {
                            PartyId = partyId,
                            LeaderMpId = leaderId,
                            SpillCooldownDays = spillCd,
                            ConsecutivePanicDays = consecutivePanicDays,
                            FactionMood = factionMood,
                            DaysUntilShadowReview = daysUntilShadowReview,
                            LeaderTenureMpId = leaderTenureMpId,
                            LeaderTenureDays = leaderTenureDays,
                            Members = members
                        });
                    }
                    else
                    {
                        Caucuses.Add(new PartyCaucus
                        {
                            PartyId = partyId,
                            LeaderMpId = leaderId,
                            SpillCooldownDays = spillCd,
                            ConsecutivePanicDays = consecutivePanicDays,
                            FactionMood = factionMood,
                            LeaderTenureMpId = leaderTenureMpId,
                            LeaderTenureDays = leaderTenureDays,
                            Members = members
                        });
                    }
                }
            }
            else
            {
                Caucuses = new List<PartyCaucus>();
            }
            CabinetInitialized = s.version >= 36 && s.ReadBool();
            ActiveCampaignAds = new List<CampaignAdInstance>();
            if (s.version >= 39)
            {
                int adCount = s.ReadInt32();
                ActiveCampaignAds = new List<CampaignAdInstance>(adCount);
                for (int i = 0; i < adCount; i++)
                {
                    ActiveCampaignAds.Add(new CampaignAdInstance
                    {
                        PartyId = s.ReadInt32(),
                        Tier = s.ReadInt32(),
                        Strength = s.ReadFloat(),
                        DaysRemaining = s.ReadFloat(),
                        DurationDays = s.ReadFloat(),
                        RampUpDays = s.ReadFloat(),
                        PeakDays = s.ReadFloat(),
                        DaysSinceAired = s.ReadFloat()
                    });
                }
            }
            if (s.version >= 40)
            {
                LastBudgetSurplus = ReadInt64(s);
                HasBudgetBaseline = s.ReadBool();
            }
            else
            {
                LastBudgetSurplus = 0;
                HasBudgetBaseline = false;
            }
            if (s.version >= 43)
            {
                TrafficFlowByDay = ReadIntArray(s);
                TrafficSampleDay = ReadIntArray(s);
            }
            else
            {
                TrafficFlowByDay = new int[0];
                TrafficSampleDay = new int[0];
            }
            if (s.version >= 47)
            {
                SickResidentsByDay = ReadIntArray(s);
                SickResidentsSampleDay = ReadIntArray(s);
            }
            else
            {
                SickResidentsByDay = new int[0];
                SickResidentsSampleDay = new int[0];
            }
            PoliticalEventEffects = new List<PoliticalEventEffect>();
            if (s.version >= 48)
            {
                int trendCount = s.ReadInt32();
                for (int i = 0; i < trendCount; i++)
                {
                    PoliticalEventEffects.Add(new PoliticalEventEffect
                    {
                        PartyId = s.ReadInt32(),
                        Change = s.ReadFloat(),
                        RampUpDays = s.ReadFloat(),
                        PeakDays = s.ReadFloat(),
                        DeclineDays = s.ReadFloat(),
                        ElapsedDays = s.ReadFloat(),
                        IsLeaderBounce = s.ReadBool()
                    });
                }
            }
            else if (PoliticalMomentum != null)
            {
                // Older saves stored trends as vote-score modifiers, not vote share.
                Array.Clear(PoliticalMomentum, 0, PoliticalMomentum.Length);
            }
            TermLeaderRotationsCount = s.version >= 49 ? s.ReadInt32() : 0;
            TrendSettingsValues = s.version >= 50 ? ReadFloatArray(s) : null;
            ArchiveSplits = new List<int>();
            if (s.version >= 50)
            {
                int splitCount = s.ReadInt32();
                for (int i = 0; i < splitCount; i++) ArchiveSplits.Add(s.ReadInt32());
            }
        }

        private static void WriteInt64(DataSerializer s, long val)
        {
            s.WriteInt32((int)(val >> 32));
            s.WriteInt32((int)(val & 0xFFFFFFFFL));
        }

        private static long ReadInt64(DataSerializer s)
        {
            long high = (long)s.ReadInt32();
            long low = (long)(uint)s.ReadInt32();
            return (high << 32) | low;
        }

        private static void WriteFloatArray(DataSerializer s, float[] values)
        {
            int count = values != null ? values.Length : 0;
            s.WriteInt32(count);
            for (int i = 0; i < count; i++) s.WriteFloat(values[i]);
        }

        private static float[] ReadFloatArray(DataSerializer s)
        {
            int count = s.ReadInt32();
            var values = new float[count];
            for (int i = 0; i < count; i++) values[i] = s.ReadFloat();
            return values;
        }

        private static void WriteIntArray(DataSerializer s, int[] values)
        {
            int count = values != null ? values.Length : 0;
            s.WriteInt32(count);
            for (int i = 0; i < count; i++) s.WriteInt32(values[i]);
        }

        private static int[] ReadIntArray(DataSerializer s)
        {
            int count = s.ReadInt32();
            var values = new int[count];
            for (int i = 0; i < count; i++) values[i] = s.ReadInt32();
            return values;
        }

        public void AfterDeserialize(DataSerializer s) { }
    }
}
