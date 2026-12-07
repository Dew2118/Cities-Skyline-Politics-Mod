// ============================================================================
// File: CabinetEngine.cs
// ============================================================================
using System;
using System.Collections.Generic;
using ColossalFramework;
using UnityEngine;

namespace PoliticsMod
{
    public static class CabinetEngine
    {
        private static readonly MinistryRole[] _roles =
        {
            MinistryRole.Chancellor,
            MinistryRole.Industry,
            MinistryRole.Health,
            MinistryRole.Transport,
            MinistryRole.Energy,
            MinistryRole.Water,
            MinistryRole.HomeSecretary,
            MinistryRole.Education,
            MinistryRole.Culture
        };

        private static readonly System.Random _rng = new System.Random();
        private static readonly float[] _portfolioIssues =
            new float[(int)MinistryRole.Culture + 1];
        private static readonly float[] _portfolioIssueScan =
            new float[(int)MinistryRole.Culture + 1];
        private static readonly bool[] _portfolioActions =
            new bool[(int)MinistryRole.Culture + 1];
        private static readonly Dictionary<ushort, List<string>>
            _transitLinesByStop = new Dictionary<ushort, List<string>>();
        private const uint PortfolioScanBatchSize = 1024;
        private static readonly int[] _trafficFlowByDay = new int[8];
        private static readonly int[] _trafficSampleDay = new int[8];
        private static readonly int[] _sickResidentsByDay = new int[16];
        private static readonly int[] _sickResidentsSampleDay = new int[16];
        private static PoliticsState _lastAdvancedState;
        private static int _portfolioDataDay = int.MinValue;
        private static uint _buildingScanIndex;
        private static uint _buildingScanCount;
        private static uint _citizenScanIndex;
        private static uint _citizenScanCount;
        private static int _scanHighestTransitWaiting;
        private static int _scanSickResidentCount;
        private static bool _portfolioScanActive;
        private static float _pendingDays;
        private static int _highestTransitWaiting;
        private static string _highestTransitWaitingDescription;
        private static string _scanHighestTransitWaitingDescription;
        private static float _weeklyTrafficDecline = -1f;
        private static int _weeklySickIncrease;
        private static bool _hasWeeklySickIncrease;
        private static int _scanChancellorTaxAlerts;
        private static int _scanChancellorLandValueAlerts;
        private static int _chancellorTaxAlerts;
        private static int _chancellorLandValueAlerts;
        private static int _cityAttractiveness = -1;
        private static bool _hasRestoredHistory;

        static CabinetEngine()
        {
            ResetSampleHistory();
        }

        public static IList<MinistryRole> Roles { get { return _roles; } }

        /// <summary>
        /// Total prestige points across all 9 cabinet roles (9 + 8 + ... + 1 = 45).
        /// </summary>
        public static int TotalCabinetPrestigePool
        {
            get { return (_roles.Length * (_roles.Length + 1)) / 2; }
        }

        public static void CaptureSampleHistory(out int[] trafficFlowByDay,
            out int[] trafficSampleDay, out int[] sickResidentsByDay,
            out int[] sickResidentsSampleDay)
        {
            trafficFlowByDay = (int[])_trafficFlowByDay.Clone();
            trafficSampleDay = (int[])_trafficSampleDay.Clone();
            sickResidentsByDay = (int[])_sickResidentsByDay.Clone();
            sickResidentsSampleDay = (int[])_sickResidentsSampleDay.Clone();
        }

        public static void RestoreSampleHistory(int[] trafficFlowByDay,
            int[] trafficSampleDay, int[] sickResidentsByDay,
            int[] sickResidentsSampleDay)
        {
            ResetSampleHistory();
            if (trafficFlowByDay != null && trafficSampleDay != null &&
                trafficFlowByDay.Length == _trafficFlowByDay.Length &&
                trafficSampleDay.Length == _trafficSampleDay.Length)
            {
                Array.Copy(trafficFlowByDay, _trafficFlowByDay,
                    _trafficFlowByDay.Length);
                Array.Copy(trafficSampleDay, _trafficSampleDay,
                    _trafficSampleDay.Length);
            }
            if (sickResidentsByDay != null && sickResidentsSampleDay != null &&
                sickResidentsByDay.Length == _sickResidentsByDay.Length &&
                sickResidentsSampleDay.Length == _sickResidentsSampleDay.Length)
            {
                Array.Copy(sickResidentsByDay, _sickResidentsByDay,
                    _sickResidentsByDay.Length);
                Array.Copy(sickResidentsSampleDay, _sickResidentsSampleDay,
                    _sickResidentsSampleDay.Length);
            }
            _hasRestoredHistory = true;
            _portfolioDataDay = int.MinValue;
        }

        public static void ResetSampleHistory()
        {
            Array.Clear(_trafficFlowByDay, 0, _trafficFlowByDay.Length);
            for (int i = 0; i < _trafficSampleDay.Length; i++)
                _trafficSampleDay[i] = int.MinValue;
            _weeklyTrafficDecline = -1f;
            Array.Clear(_sickResidentsByDay, 0, _sickResidentsByDay.Length);
            for (int i = 0; i < _sickResidentsSampleDay.Length; i++)
                _sickResidentsSampleDay[i] = int.MinValue;
            _weeklySickIncrease = 0;
            _hasWeeklySickIncrease = false;
            _hasRestoredHistory = false;
        }

        public static MemberOfParliament GetPrimeMinister()
        {
            var st = PoliticsState.Instance;
            if (st == null || st.Phase != ElectionPhase.Governing ||
                st.CoalitionPartyIds == null || st.CoalitionPartyIds.Count == 0)
                return null;
            int partyId = ElectionEngine.GetCoalitionLeadPartyId();
            PartyCaucus caucus = CaucusEngine.GetCaucus(partyId);
            return caucus != null ? caucus.GetLeader() : null;
        }

        /// <summary>
        /// Returns the single Official Opposition party ID (largest party not in government).
        /// </summary>
        public static int GetOfficialOppositionPartyId()
        {
            var st = PoliticsState.Instance;
            if (st == null || Config.Parties.Length == 0) return -1;

            int bestPartyId = -1;
            int bestSeats = -1;
            float bestSupport = -1f;

            for (int pId = 0; pId < Config.Parties.Length; pId++)
            {
                if (IsGovernmentParty(pId)) continue;

                int seats = (st.CurrentSeats != null && pId < st.CurrentSeats.Length)
                    ? st.CurrentSeats[pId]
                    : 0;
                float support = (st.CurrentSupport != null && pId < st.CurrentSupport.Length)
                    ? st.CurrentSupport[pId]
                    : 0f;

                if (seats > bestSeats || (seats == bestSeats && support > bestSupport))
                {
                    bestSeats = seats;
                    bestSupport = support;
                    bestPartyId = pId;
                }
            }

            return bestSeats > 0 ? bestPartyId : -1;
        }

        public static string RoleName(MinistryRole role)
        {
            switch (role)
            {
                case MinistryRole.Chancellor: return "Chancellor of the Exchequer";
                case MinistryRole.Energy: return "Energy";
                case MinistryRole.Water: return "Water";
                case MinistryRole.Health: return "Health";
                case MinistryRole.Industry: return "Industry";
                case MinistryRole.Transport: return "Transport";
                case MinistryRole.HomeSecretary: return "Home Secretary";
                case MinistryRole.Education: return "Education";
                case MinistryRole.Culture: return "Culture";
                default: return "No portfolio";
            }
        }

        public static string FactionName(int factionId)
        {
            switch (factionId)
            {
                case 0: return "Economic left";
                case 2: return "Economic right";
                default: return "Centre";
            }
        }

        public static string FactionShortCode(int factionId)
        {
            switch (factionId)
            {
                case 0: return "L";
                case 2: return "R";
                default: return "C";
            }
        }

        /// <summary>
        /// Formats any MP as "FirstName LastName (PARTY:L/C/R)", e.g. "John Doe (LIB:R)".
        /// </summary>
        public static string FormatMemberWithPartyAndFaction(MemberOfParliament member)
        {
            if (member == null) return "";
            string name = member.Name ?? "";
            if (member.PartyId < 0 || member.PartyId >= Config.Parties.Length)
                return name;

            string partyShort = Config.Parties[member.PartyId].ShortName;
            string factionCode = FactionShortCode(member.FactionId);
            return string.IsNullOrEmpty(partyShort)
                ? name + " (" + factionCode + ")"
                : name + " (" + partyShort + ":" + factionCode + ")";
        }

        private static string FormatArchiveMemberName(MemberOfParliament member)
        {
            return FormatMemberWithPartyAndFaction(member);
        }

        public static void EnsureAppointments()
        {
            var st = PoliticsState.Instance;
            if (st == null) return;
            CaucusEngine.EnsureCaucuses();
            if (!st.CabinetInitialized && st.Phase == ElectionPhase.Governing &&
                st.CoalitionPartyIds != null && st.CoalitionPartyIds.Count > 0)
                FormInitialCabinet();
            EnsurePrimeMinisterIsNotMinister();
            EnsureShadowCabinets();
        }

        /// <summary>
        /// Populates the very first cabinet on Day 1 of a new save so the initial
        /// government starts with sitting ministers.
        /// </summary>
        public static void FormInitialCabinet()
        {
            var st = PoliticsState.Instance;
            if (st == null || st.CoalitionPartyIds == null ||
                st.CoalitionPartyIds.Count == 0) return;

            ClearAppointments();
            var coalition = st.CoalitionPartyIds;
            int totalSeats = 0;
            for (int i = 0; i < coalition.Count; i++)
                if (IsValidParty(coalition[i])) totalSeats += st.CurrentSeats[coalition[i]];

            int[] ministriesByParty = new int[Config.Parties.Length];
            int leadPartyId = coalition[0];
            MemberOfParliament chancellor = GetBestCandidate(leadPartyId, null);
            AssignInitial(chancellor, MinistryRole.Chancellor, true);
            if (chancellor != null) ministriesByParty[leadPartyId]++;

            for (int roleIndex = 1; roleIndex < _roles.Length; roleIndex++)
            {
                int selectedParty = -1;
                float highestUnderrepresentation = float.MinValue;
                for (int partyIndex = 0; partyIndex < coalition.Count; partyIndex++)
                {
                    int partyId = coalition[partyIndex];
                    if (!IsValidParty(partyId)) continue;
                    PartyCaucus caucus = CaucusEngine.GetCaucus(partyId);
                    if (caucus == null || FindUnappointedMember(caucus) == null) continue;

                    float seatShare = totalSeats > 0
                        ? (float)st.CurrentSeats[partyId] / totalSeats
                        : 0f;
                    float portfolioShare = (float)ministriesByParty[partyId] /
                        (roleIndex + 1);
                    float underrepresentation = seatShare - portfolioShare +
                        (float)_rng.NextDouble() * 0.01f;
                    if (underrepresentation > highestUnderrepresentation)
                    {
                        highestUnderrepresentation = underrepresentation;
                        selectedParty = partyId;
                    }
                }

                if (selectedParty < 0) break;
                MemberOfParliament minister = GetBestCandidate(selectedParty, null);
                AssignInitial(minister, _roles[roleIndex], false);
                if (minister != null) ministriesByParty[selectedParty]++;
            }

            st.CabinetInitialized = true;
            EnsureShadowCabinets();
        }

        /// <summary>
        /// Sets up the cabinet for a government that has just taken office,
        /// without deciding the distribution for the player. A retained
        /// government keeps its ministers, a party arriving from the Official
        /// Opposition benches keeps its shadow cabinet, and anyone else starts
        /// with the lead party alone. Coalition partners get no posts; the
        /// player is told to reshuffle.
        /// </summary>
        public static void FormPostElectionCabinet(bool retainedGovernment)
        {
            var st = PoliticsState.Instance;
            if (st == null || st.CoalitionPartyIds == null ||
                st.CoalitionPartyIds.Count == 0) return;

            int leadPartyId = st.CoalitionPartyIds[0];
            PartyCaucus leadCaucus = CaucusEngine.GetCaucus(leadPartyId);

            bool leadHasShadowCabinet = false;
            if (!retainedGovernment && leadCaucus?.Members != null)
            {
                for (int m = 0; m < leadCaucus.Members.Count; m++)
                {
                    MemberOfParliament mp = leadCaucus.Members[m];
                    if (mp != null && mp.MinistryRole != MinistryRole.None)
                    {
                        leadHasShadowCabinet = true;
                        break;
                    }
                }
            }

            string outcome;
            if (retainedGovernment)
            {
                outcome = "the previous ministers stay in post";
            }
            else if (leadHasShadowCabinet)
            {
                outcome = "the Shadow Cabinet moves into government";
            }
            else
            {
                ClearAppointments();
                for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
                {
                    PartyCaucus caucus = CaucusEngine.GetCaucus(st.CoalitionPartyIds[i]);
                    if (caucus?.Members == null) continue;
                    for (int m = 0; m < caucus.Members.Count; m++)
                    {
                        MemberOfParliament mp = caucus.Members[m];
                        if (mp == null) continue;
                        mp.ClearMinistryRequest();
                        mp.NextMinistryRequestDay = -1;
                    }
                }
                for (int i = 0; i < _roles.Length; i++)
                    AssignInitial(GetBestCandidate(leadPartyId, null), _roles[i], i == 0);
                outcome = "ministers come from " + Config.Parties[leadPartyId].ShortName + " alone";
            }

            // Nobody outside the new coalition keeps a post.
            if (st.Caucuses != null)
            {
                for (int c = 0; c < st.Caucuses.Count; c++)
                {
                    PartyCaucus caucus = st.Caucuses[c];
                    if (caucus?.Members == null || st.CoalitionPartyIds.Contains(caucus.PartyId))
                        continue;
                    for (int m = 0; m < caucus.Members.Count; m++)
                    {
                        MemberOfParliament mp = caucus.Members[m];
                        if (mp == null) continue;
                        mp.MinistryRole = MinistryRole.None;
                        mp.ClearMinistryRequest();
                        mp.NextMinistryRequestDay = -1;
                    }
                }
            }

            st.CabinetInitialized = true;
            ElectionEngine.ShowToast("Cabinet ready: " + outcome +
                " - open Cabinet & Caucuses and reshuffle it yourself.");
        }

        /// <summary>
        /// Commits a staged cabinet reshuffle from CabinetPanel and evaluates the
        /// happiness/annoyance outcome for every affected MP in a single batch.
        /// </summary>
        public static bool SubmitCabinetReshuffle(
            IDictionary<MinistryRole, MemberOfParliament> stagedAssignments,
            out string failureReason)
        {
            failureReason = null;
            var st = PoliticsState.Instance;
            if (st == null || st.Phase != ElectionPhase.Governing ||
                st.CoalitionPartyIds == null || st.CoalitionPartyIds.Count == 0)
            {
                failureReason = "A cabinet can only be reshuffled while a government is in office.";
                return false;
            }
            if (stagedAssignments == null)
            {
                failureReason = "No cabinet changes were provided.";
                return false;
            }

            // 1. Validate all proposed holders and ensure no MP holds two portfolios
            var seenMps = new HashSet<long>();
            for (int i = 0; i < _roles.Length; i++)
            {
                MinistryRole role = _roles[i];
                MemberOfParliament holder;
                if (!stagedAssignments.TryGetValue(role, out holder) || holder == null)
                    continue;

                if (!st.CoalitionPartyIds.Contains(holder.PartyId))
                {
                    failureReason = holder.Name + " is not in the governing coalition.";
                    return false;
                }
                if (IsPrimeMinister(holder))
                {
                    failureReason = "The Prime Minister cannot hold a ministerial portfolio.";
                    return false;
                }

                long mpKey = ((long)holder.PartyId << 32) | (uint)holder.Id;
                if (!seenMps.Add(mpKey))
                {
                    failureReason = holder.Name + " cannot hold multiple cabinet portfolios at once.";
                    return false;
                }
            }

            // 2. Snapshot previous roles for all coalition MPs before applying changes
            var affectedMps = new List<MemberOfParliament>();
            var previousRoles = new Dictionary<MemberOfParliament, MinistryRole>();

            for (int p = 0; p < st.CoalitionPartyIds.Count; p++)
            {
                PartyCaucus caucus = CaucusEngine.GetCaucus(st.CoalitionPartyIds[p]);
                if (caucus?.Members == null) continue;
                for (int m = 0; m < caucus.Members.Count; m++)
                {
                    MemberOfParliament mp = caucus.Members[m];
                    if (mp == null || IsPrimeMinister(mp)) continue;
                    previousRoles[mp] = mp.MinistryRole;
                    if (mp.MinistryRole != MinistryRole.None || mp.HasMinistryRequest)
                        affectedMps.Add(mp);
                }
            }

            // 3. Clear current coalition cabinet roles and apply the staged assignments
            for (int p = 0; p < st.CoalitionPartyIds.Count; p++)
            {
                PartyCaucus caucus = CaucusEngine.GetCaucus(st.CoalitionPartyIds[p]);
                if (caucus?.Members == null) continue;
                for (int m = 0; m < caucus.Members.Count; m++)
                {
                    if (caucus.Members[m] != null)
                        caucus.Members[m].MinistryRole = MinistryRole.None;
                }
            }

            int currentDay = GetCurrentDayIndex();
            int changedPositionsCount = 0;

            for (int i = 0; i < _roles.Length; i++)
            {
                MinistryRole role = _roles[i];
                MemberOfParliament newHolder;
                if (!stagedAssignments.TryGetValue(role, out newHolder) || newHolder == null)
                    continue;

                newHolder.MinistryRole = role;
                if (!affectedMps.Contains(newHolder))
                    affectedMps.Add(newHolder);
            }

            // 4. Evaluate happiness/annoyance for every MP who was moved, dismissed, or had an active request
            var visited = new HashSet<MemberOfParliament>();
            for (int i = 0; i < affectedMps.Count; i++)
            {
                MemberOfParliament mp = affectedMps[i];
                if (mp == null || !visited.Add(mp)) continue;

                MinistryRole oldRole;
                if (!previousRoles.TryGetValue(mp, out oldRole))
                    oldRole = MinistryRole.None;
                MinistryRole newRole = mp.MinistryRole;

                if (oldRole != newRole)
                    changedPositionsCount++;

                mp.EvaluateReshuffleOutcome(oldRole, newRole);

                if (oldRole != newRole && newRole != MinistryRole.None)
                {
                    mp.PortfolioPressure = 0f;
                    ScheduleNextMinistryRequest(mp, currentDay);
                }
                else if (oldRole != newRole && newRole == MinistryRole.None)
                {
                    mp.NextMinistryRequestDay = -1;
                }
            }

            // 5. Record each appointment/dismissal in the Parliament Archive with "Name (PARTY:L/C/R)"
            for (int i = 0; i < _roles.Length; i++)
            {
                MinistryRole role = _roles[i];
                MemberOfParliament oldHolder = null;
                foreach (KeyValuePair<MemberOfParliament, MinistryRole> kvp in previousRoles)
                {
                    if (kvp.Value == role)
                    {
                        oldHolder = kvp.Key;
                        break;
                    }
                }

                MemberOfParliament newHolder;
                stagedAssignments.TryGetValue(role, out newHolder);

                if (oldHolder == newHolder) continue;

                if (newHolder != null)
                {
                    ElectionArchive.RecordParliamentEvent(
                        RoleName(role) + " appointed: " + FormatMemberWithPartyAndFaction(newHolder));
                }
                else if (oldHolder != null)
                {
                    ElectionArchive.RecordParliamentEvent(
                        RoleName(role) + " dismissed: " + FormatMemberWithPartyAndFaction(oldHolder));
                }
            }

            // 6. Recompute faction moods across all coalition parties
            for (int p = 0; p < st.CoalitionPartyIds.Count; p++)
            {
                PartyCaucus caucus = CaucusEngine.GetCaucus(st.CoalitionPartyIds[p]);
                if (caucus != null)
                    caucus.FactionMood = CalculateFactionMood(caucus);
            }

            if (changedPositionsCount > 0)
            {
                ElectionEngine.ShowToast("Cabinet reshuffle submitted (" +
                    changedPositionsCount + " changes applied).");
            }

            return true;
        }

        public static bool AssignMinister(MinistryRole role, int partyId,
            int memberId, out string failureReason)
        {
            failureReason = null;
            var st = PoliticsState.Instance;
            if (st == null || st.Phase != ElectionPhase.Governing ||
                st.CoalitionPartyIds == null || !ContainsRole(role))
            {
                failureReason = "A cabinet can only be changed while a government is in office.";
                return false;
            }

            MemberOfParliament current = FindMinister(role);
            MemberOfParliament replacement = memberId < 0
                ? null
                : FindMember(partyId, memberId);
            if (memberId >= 0 && (replacement == null ||
                replacement.PartyId != partyId ||
                !st.CoalitionPartyIds.Contains(replacement.PartyId)))
            {
                failureReason = "Choose an MP from the governing coalition.";
                return false;
            }
            if (replacement != null && IsPrimeMinister(replacement))
            {
                failureReason = "The Prime Minister cannot hold a ministerial portfolio.";
                return false;
            }
            if (current == replacement) return true;

            if (current != null)
            {
                MinistryRole oldRole = current.MinistryRole;
                current.MinistryRole = MinistryRole.None;
                current.EvaluateReshuffleOutcome(oldRole, MinistryRole.None);
                current.NextMinistryRequestDay = -1;
            }

            if (replacement != null)
            {
                MinistryRole prevRole = replacement.MinistryRole;
                replacement.MinistryRole = role;
                replacement.EvaluateReshuffleOutcome(prevRole, role);
                replacement.PortfolioPressure = 0f;
                ScheduleNextMinistryRequest(replacement, GetCurrentDayIndex());
            }

            if (current != null)
            {
                var currentCaucus = CaucusEngine.GetCaucus(current.PartyId);
                if (currentCaucus != null)
                    currentCaucus.FactionMood = CalculateFactionMood(currentCaucus);
            }
            if (replacement != null && (current == null ||
                replacement.PartyId != current.PartyId))
            {
                var replacementCaucus = CaucusEngine.GetCaucus(replacement.PartyId);
                if (replacementCaucus != null)
                    replacementCaucus.FactionMood = CalculateFactionMood(replacementCaucus);
            }

            ElectionArchive.RecordParliamentEvent(replacement == null
                ? RoleName(role) + " dismissed: " + FormatArchiveMemberName(current)
                : RoleName(role) + " appointed: " + FormatArchiveMemberName(replacement));
            return true;
        }

        public static void ResignForLeadershipChallenge(
            MemberOfParliament challenger)
        {
            if (challenger == null ||
                challenger.MinistryRole == MinistryRole.None)
                return;

            MinistryRole formerRole = challenger.MinistryRole;
            challenger.MinistryRole = MinistryRole.None;
            challenger.ClearMinistryRequest();
            challenger.NextMinistryRequestDay = -1;
            challenger.PositionSatisfaction = Mathf.Clamp01(
                challenger.PositionSatisfaction - 0.05f);
            challenger.PmSatisfaction = Mathf.Clamp01(
                challenger.PmSatisfaction - 0.015f);
            var st = PoliticsState.Instance;
            bool isShadowMinister = st?.CoalitionPartyIds == null ||
                !st.CoalitionPartyIds.Contains(challenger.PartyId);
            ElectionArchive.RecordParliamentEvent(
                FormatArchiveMemberName(challenger) +
                " resigned as " + (isShadowMinister ? "Shadow " : "") +
                RoleName(formerRole) +
                " to challenge the party leadership");
        }

        /// <summary>
        /// Handles post-election and coalition-change cabinet transitions:
        /// - If the government is re-elected, preserves current cabinet holders (stripping only dropped coalition partners).
        /// - If the Official Opposition is elected, promotes their Shadow Cabinet into the provisional government cabinet.
        /// - If a 3rd-place or lower party takes power (with no returning government party), starts all vacant.
        /// </summary>
        public static void ReconcileCoalitionCabinet(IList<int> previousCoalition)
        {
            var st = PoliticsState.Instance;
            if (st == null || st.CoalitionPartyIds == null || st.CoalitionPartyIds.Count == 0)
                return;

            int newLeadPartyId = st.CoalitionPartyIds[0];
            bool leadWasInPreviousGovernment = previousCoalition != null &&
                previousCoalition.Contains(newLeadPartyId);

            bool leadHasShadowCabinet = false;
            if (!leadWasInPreviousGovernment)
            {
                PartyCaucus leadCaucus = CaucusEngine.GetCaucus(newLeadPartyId);
                if (leadCaucus?.Members != null)
                {
                    for (int m = 0; m < leadCaucus.Members.Count; m++)
                    {
                        if (leadCaucus.Members[m] != null &&
                            leadCaucus.Members[m].MinistryRole != MinistryRole.None)
                        {
                            leadHasShadowCabinet = true;
                            break;
                        }
                    }
                }
            }

            // 1. Strip roles from all parties NOT in the new governing coalition
            if (st.Caucuses != null)
            {
                for (int c = 0; c < st.Caucuses.Count; c++)
                {
                    PartyCaucus caucus = st.Caucuses[c];
                    if (caucus?.Members == null) continue;
                    if (st.CoalitionPartyIds.Contains(caucus.PartyId)) continue;

                    bool wasInPreviousCoalition = previousCoalition != null &&
                        previousCoalition.Contains(caucus.PartyId);

                    for (int m = 0; m < caucus.Members.Count; m++)
                    {
                        MemberOfParliament mp = caucus.Members[m];
                        if (mp == null || mp.MinistryRole == MinistryRole.None) continue;

                        MinistryRole oldRole = mp.MinistryRole;
                        mp.MinistryRole = MinistryRole.None;
                        if (wasInPreviousCoalition)
                        {
                            mp.EvaluateReshuffleOutcome(oldRole, MinistryRole.None);
                        }
                        else
                        {
                            mp.ClearMinistryRequest();
                        }
                    }
                }
            }

            // 2. Handle parties INSIDE the new governing coalition
            if (leadHasShadowCabinet)
            {
                for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
                {
                    int coalitionPartyId = st.CoalitionPartyIds[i];
                    PartyCaucus caucus = CaucusEngine.GetCaucus(coalitionPartyId);
                    if (caucus?.Members == null) continue;

                    for (int m = 0; m < caucus.Members.Count; m++)
                    {
                        MemberOfParliament mp = caucus.Members[m];
                        if (mp == null) continue;

                        if (coalitionPartyId == newLeadPartyId)
                        {
                            mp.ClearMinistryRequest();
                            if (mp.MinistryRole != MinistryRole.None)
                                ScheduleNextMinistryRequest(mp, GetCurrentDayIndex());
                        }
                        else
                        {
                            mp.MinistryRole = MinistryRole.None;
                            mp.ClearMinistryRequest();
                        }
                    }
                }
            }
            else
            {
                if (previousCoalition != null)
                {
                    for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
                    {
                        int partyId = st.CoalitionPartyIds[i];
                        if (previousCoalition.Contains(partyId)) continue;

                        PartyCaucus joiningCaucus = CaucusEngine.GetCaucus(partyId);
                        if (joiningCaucus?.Members == null) continue;
                        for (int m = 0; m < joiningCaucus.Members.Count; m++)
                        {
                            if (joiningCaucus.Members[m] != null)
                            {
                                joiningCaucus.Members[m].MinistryRole = MinistryRole.None;
                                joiningCaucus.Members[m].ClearMinistryRequest();
                            }
                        }
                    }
                }
            }

            EnsurePrimeMinisterIsNotMinister();
            st.CabinetInitialized = true;
            EnsureShadowCabinets();

            ElectionEngine.ShowToast(leadHasShadowCabinet
                ? "Shadow Cabinet sworn in — open Cabinet & Caucuses to reshuffle for coalition partners."
                : "Cabinet ready — open Cabinet & Caucuses to fill vacancies and reshuffle.");
        }

        // ====================================================================
        // PARTY & FACTION ALLOCATION SATISFACTION (POST COUNT + PRESTIGE)
        // ====================================================================

        public static float GetPartyDissatisfaction(int partyId)
        {
            PartyCaucus caucus = CaucusEngine.GetCaucus(partyId);
            if (caucus?.Members == null || caucus.Members.Count == 0) return 0f;

            float dissatisfaction = 0f;
            int count = 0;
            for (int i = 0; i < caucus.Members.Count; i++)
            {
                MemberOfParliament mp = caucus.Members[i];
                if (mp == null) continue;
                dissatisfaction += (1f - mp.PmSatisfaction) * 0.175f +
                    (1f - mp.PositionSatisfaction) * 0.25f +
                    mp.Discontent * 0.35f +
                    mp.CareerFrustration * 0.05f;
                count++;
            }

            float memberDissatisfaction = count > 0
                ? dissatisfaction / count
                : 0f;

            return Mathf.Clamp01(memberDissatisfaction +
                GetCabinetRepresentationDissatisfaction(partyId) +
                GetGovernmentUnpopularityDissatisfaction(partyId));
        }

        public static float GetPartySatisfaction(int partyId)
        {
            return Mathf.Clamp01(1f - GetPartyDissatisfaction(partyId));
        }

        public static int GetActualCabinetPortfolioCount(int partyId)
        {
            PartyCaucus caucus = CaucusEngine.GetCaucus(partyId);
            if (caucus?.Members == null) return 0;
            int count = 0;
            for (int i = 0; i < caucus.Members.Count; i++)
            {
                MemberOfParliament member = caucus.Members[i];
                if (member != null && member.MinistryRole != MinistryRole.None)
                    count++;
            }
            return count;
        }

        public static float GetExpectedCabinetPortfolioCount(int partyId)
        {
            return Roles.Count * GetCoalitionSeatShare(partyId);
        }

        public static int GetActualCabinetPrestige(int partyId)
        {
            PartyCaucus caucus = CaucusEngine.GetCaucus(partyId);
            if (caucus?.Members == null) return 0;
            int prestige = 0;
            for (int i = 0; i < caucus.Members.Count; i++)
            {
                MemberOfParliament member = caucus.Members[i];
                if (member != null && member.MinistryRole != MinistryRole.None)
                    prestige += MemberOfParliament.GetRolePrestige(member.MinistryRole);
            }
            return prestige;
        }

        public static float GetExpectedCabinetPrestige(int partyId)
        {
            return TotalCabinetPrestigePool * GetCoalitionSeatShare(partyId);
        }

        private static float GetCoalitionSeatShare(int partyId)
        {
            var st = PoliticsState.Instance;
            if (st?.CoalitionPartyIds == null || st.CurrentSeats == null ||
                !st.CoalitionPartyIds.Contains(partyId))
                return 0f;

            int coalitionSeats = 0;
            for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
            {
                int memberPartyId = st.CoalitionPartyIds[i];
                if (memberPartyId >= 0 &&
                    memberPartyId < st.CurrentSeats.Length)
                    coalitionSeats += st.CurrentSeats[memberPartyId];
            }
            if (coalitionSeats <= 0) return 0f;
            int partySeats = partyId >= 0 && partyId < st.CurrentSeats.Length
                ? st.CurrentSeats[partyId]
                : 0;
            return (float)partySeats / coalitionSeats;
        }

        public static int GetActualFactionPortfolioCount(int partyId, int factionId)
        {
            PartyCaucus caucus = CaucusEngine.GetCaucus(partyId);
            if (caucus?.Members == null) return 0;
            int count = 0;
            for (int i = 0; i < caucus.Members.Count; i++)
            {
                MemberOfParliament mp = caucus.Members[i];
                if (mp != null && mp.FactionId == factionId && mp.MinistryRole != MinistryRole.None)
                    count++;
            }
            return count;
        }

        public static float GetExpectedFactionPortfolioCount(int partyId, int factionId)
        {
            PartyCaucus caucus = CaucusEngine.GetCaucus(partyId);
            if (caucus?.Members == null || caucus.Members.Count == 0) return 0f;

            float factionShare = GetFactionMemberShare(caucus, factionId);
            float partyTotalPosts = IsGovernmentParty(partyId)
                ? Mathf.Max(GetActualCabinetPortfolioCount(partyId), GetExpectedCabinetPortfolioCount(partyId))
                : (partyId == GetOfficialOppositionPartyId() ? Roles.Count : 0f);

            return partyTotalPosts * factionShare;
        }

        public static int GetActualFactionPrestige(int partyId, int factionId)
        {
            PartyCaucus caucus = CaucusEngine.GetCaucus(partyId);
            if (caucus?.Members == null) return 0;
            int prestige = 0;
            for (int i = 0; i < caucus.Members.Count; i++)
            {
                MemberOfParliament mp = caucus.Members[i];
                if (mp != null && mp.FactionId == factionId && mp.MinistryRole != MinistryRole.None)
                    prestige += MemberOfParliament.GetRolePrestige(mp.MinistryRole);
            }
            return prestige;
        }

        public static float GetExpectedFactionPrestige(int partyId, int factionId)
        {
            PartyCaucus caucus = CaucusEngine.GetCaucus(partyId);
            if (caucus?.Members == null || caucus.Members.Count == 0) return 0f;

            float factionShare = GetFactionMemberShare(caucus, factionId);
            float partyTotalPrestige = IsGovernmentParty(partyId)
                ? Mathf.Max(GetActualCabinetPrestige(partyId), GetExpectedCabinetPrestige(partyId))
                : (partyId == GetOfficialOppositionPartyId() ? TotalCabinetPrestigePool : 0f);

            return partyTotalPrestige * factionShare;
        }

        private static float GetFactionMemberShare(PartyCaucus caucus, int factionId)
        {
            if (caucus?.Members == null || caucus.Members.Count == 0) return 0f;
            int eligibleTotal = 0;
            int factionCount = 0;
            for (int i = 0; i < caucus.Members.Count; i++)
            {
                MemberOfParliament mp = caucus.Members[i];
                if (mp == null || IsPrimeMinister(mp)) continue;
                eligibleTotal++;
                if (mp.FactionId == factionId)
                    factionCount++;
            }
            return eligibleTotal > 0 ? (float)factionCount / eligibleTotal : 0f;
        }

        private static float GetCabinetRepresentationDissatisfaction(int partyId)
        {
            var st = PoliticsState.Instance;
            if (st?.Phase != ElectionPhase.Governing ||
                st.CoalitionPartyIds == null ||
                !st.CoalitionPartyIds.Contains(partyId))
                return 0f;

            float expectedCount = GetExpectedCabinetPortfolioCount(partyId);
            float countShortfall = Mathf.Max(0f, expectedCount - GetActualCabinetPortfolioCount(partyId));
            float countRatio = countShortfall / Mathf.Max(1f, expectedCount);

            float expectedPrestige = GetExpectedCabinetPrestige(partyId);
            float prestigeShortfall = Mathf.Max(0f, expectedPrestige - GetActualCabinetPrestige(partyId));
            float prestigeRatio = prestigeShortfall / Mathf.Max(1f, expectedPrestige);

            float combinedShortfall = (countRatio * 0.50f) + (prestigeRatio * 0.50f);
            return Mathf.Clamp01(combinedShortfall) * 0.45f;
        }

        public static float GetFactionRepresentationDissatisfaction(int partyId, int factionId)
        {
            float expectedCount = GetExpectedFactionPortfolioCount(partyId, factionId);
            float expectedPrestige = GetExpectedFactionPrestige(partyId, factionId);
            if (expectedCount <= 0.05f && expectedPrestige <= 0.1f) return 0f;

            float countShortfall = Mathf.Max(0f, expectedCount - GetActualFactionPortfolioCount(partyId, factionId));
            float countRatio = countShortfall / Mathf.Max(0.5f, expectedCount);

            float prestigeShortfall = Mathf.Max(0f, expectedPrestige - GetActualFactionPrestige(partyId, factionId));
            float prestigeRatio = prestigeShortfall / Mathf.Max(1f, expectedPrestige);

            return Mathf.Clamp01((countRatio * 0.50f) + (prestigeRatio * 0.50f)) * 0.35f;
        }

        private static float GetGovernmentUnpopularityDissatisfaction(int partyId)
        {
            var st = PoliticsState.Instance;
            if (st?.Phase != ElectionPhase.Governing ||
                st.CoalitionPartyIds == null ||
                !st.CoalitionPartyIds.Contains(partyId) ||
                st.LastResult?.VoteShareByParty == null ||
                st.CurrentSupport == null)
                return 0f;

            float electionCoalitionShare = 0f;
            float currentCoalitionShare = 0f;
            for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
            {
                int coalitionPartyId = st.CoalitionPartyIds[i];
                if (coalitionPartyId < 0 ||
                    coalitionPartyId >= st.LastResult.VoteShareByParty.Length ||
                    coalitionPartyId >= st.CurrentSupport.Length)
                    continue;
                electionCoalitionShare +=
                    st.LastResult.VoteShareByParty[coalitionPartyId];
                currentCoalitionShare += st.CurrentSupport[coalitionPartyId];
            }

            float popularityLoss = Mathf.Max(0f,
                electionCoalitionShare - currentCoalitionShare);
            return Mathf.Clamp01((popularityLoss - 0.02f) / 0.18f) * 0.35f;
        }

        // ====================================================================
        // CHANCELLOR BUDGET & BILL RESPONSES
        // ====================================================================

        public static string GetChancellorBudgetResponse(PolicyModifiers proposal,
            PolicyModifiers partyLine, int ideologicalObjections = 0)
        {
            MemberOfParliament chancellor = FindMinister(MinistryRole.Chancellor);
            if (chancellor == null || proposal == null || partyLine == null)
                return "No Chancellor's assessment is available.";

            float taxChange =
                (proposal.TaxDeltaRes - partyLine.TaxDeltaRes +
                 proposal.TaxDeltaCom - partyLine.TaxDeltaCom +
                 proposal.TaxDeltaInd - partyLine.TaxDeltaInd +
                 proposal.TaxDeltaOff - partyLine.TaxDeltaOff) / 4f;
            float spendingChange =
                (proposal.BudgetDeltaElectricity - partyLine.BudgetDeltaElectricity +
                 proposal.BudgetDeltaWater - partyLine.BudgetDeltaWater +
                 proposal.BudgetDeltaGarbage - partyLine.BudgetDeltaGarbage +
                 proposal.BudgetDeltaHealth - partyLine.BudgetDeltaHealth +
                 proposal.BudgetDeltaFire - partyLine.BudgetDeltaFire +
                 proposal.BudgetDeltaPolice - partyLine.BudgetDeltaPolice +
                 proposal.BudgetDeltaEducation - partyLine.BudgetDeltaEducation +
                 proposal.BudgetDeltaTransport - partyLine.BudgetDeltaTransport +
                 proposal.BudgetDeltaBeautification - partyLine.BudgetDeltaBeautification +
                 proposal.BudgetDeltaRoads - partyLine.BudgetDeltaRoads +
                 proposal.BudgetDeltaIndustry - partyLine.BudgetDeltaIndustry) / 11f;

            float moreTaxAndSpending = (taxChange + spendingChange) * 0.5f;
            float alignment = -chancellor.EconX * moreTaxAndSpending;
            chancellor.EnsurePortfolioAlertThreshold();
            bool highTaxWarnings = _chancellorTaxAlerts >=
                Mathf.RoundToInt(chancellor.PortfolioAlertThreshold);
            bool lowLandValueWarnings = _chancellorLandValueAlerts >=
                Mathf.RoundToInt(chancellor.PortfolioAlertThreshold);
            string proposalDirection = moreTaxAndSpending >= 0f
                ? "more tax-and-spend"
                : "more austere";
            string issueResponse = "";
            if (highTaxWarnings)
            {
                if (taxChange < 0f)
                    issueResponse += " Widespread high-tax warnings make the proposed tax relief welcome.";
                else if (taxChange > 0f)
                    issueResponse += " Widespread high-tax warnings make the proposed tax increase concerning.";
            }
            if (lowLandValueWarnings)
            {
                if (spendingChange > 0f)
                    issueResponse += " Low land-value warnings make the proposed investment welcome.";
                else if (spendingChange < 0f)
                    issueResponse += " Low land-value warnings make the proposed spending cuts concerning.";
            }

            if (ideologicalObjections >= 2)
                return chancellor.Name +
                    " pushes back on the proposal's fiscal direction." +
                    issueResponse;
            if (alignment > 1.5f)
                return chancellor.Name + " favors the proposal's " +
                    proposalDirection + " position." + issueResponse;
            if (alignment < -1.5f)
            {
                string preferredDirection = chancellor.EconX < 0f
                    ? "more tax-and-spend"
                    : "more austere";
                return chancellor.Name + " would prefer a " +
                    preferredDirection + " position than the proposal." +
                    issueResponse;
            }
            if (ideologicalObjections == 1)
                return chancellor.Name +
                    " has some ideological reservations about the proposal." +
                    issueResponse;
            if (!string.IsNullOrEmpty(issueResponse))
                return chancellor.Name +
                    " weighs the current citywide tax and land-value warnings." +
                    issueResponse;
            return chancellor.Name +
                " sees little reason to move from the party's fiscal position.";
        }

        public static string GetChancellorBillResponse(long weeklyBalanceChange,
            int ideologicalObjections = 0)
        {
            MemberOfParliament chancellor = FindMinister(MinistryRole.Chancellor);
            if (chancellor == null)
                return "No Chancellor's assessment is available.";

            float alignment = chancellor.EconX * weeklyBalanceChange / 10000f;
            if (ideologicalObjections >= 2)
                return chancellor.Name + " pushes back on the bill's fiscal and ideological direction.";
            if (alignment > 0.15f)
                return chancellor.Name + " favors the bill's fiscal effect.";
            if (alignment < -0.15f)
                return chancellor.Name + " pushes back on the bill's fiscal effect.";
            if (ideologicalObjections == 1)
                return chancellor.Name + " has some ideological reservations about the bill.";
            return chancellor.Name + " has no strong fiscal objection to the bill.";
        }

        // ====================================================================
        // SHORTLIST RANKING: 1) SENIORITY + 2) FACTION LACK OF REPRESENTATION
        // ====================================================================

        public static float GetFactionLackOfRepresentationScore(
            int partyId,
            int factionId,
            int? overrideActualPosts = null,
            int? overrideActualPrestige = null)
        {
            float expectedPosts = GetExpectedFactionPortfolioCount(partyId, factionId);
            float expectedPrestige = GetExpectedFactionPrestige(partyId, factionId);

            int actualPosts = overrideActualPosts.HasValue
                ? overrideActualPosts.Value
                : GetActualFactionPortfolioCount(partyId, factionId);
            int actualPrestige = overrideActualPrestige.HasValue
                ? overrideActualPrestige.Value
                : GetActualFactionPrestige(partyId, factionId);

            float postDeficit = Mathf.Max(0f, expectedPosts - actualPosts);
            float prestigeDeficit = Mathf.Max(0f, expectedPrestige - actualPrestige) / 5f;

            return (postDeficit * 0.55f) + (prestigeDeficit * 0.45f);
        }

        public static float GetCandidateShortlistScore(
            MemberOfParliament mp,
            PartyCaucus caucus,
            int? overrideFactionPosts = null,
            int? overrideFactionPrestige = null)
        {
            if (mp == null) return float.MinValue;

            int fId = Mathf.Clamp(mp.FactionId, 0, 2);
            bool isFactionLeader = caucus != null && caucus.GetFactionLeader(fId) == mp;

            // 1. Seniority (Primary: TermsServed + Faction Leader status)
            float seniorityScore = (mp.TermsServed * 2.5f) + (isFactionLeader ? 4.0f : 0f);

            // 2. Lack of representation of that faction (Secondary)
            float factionUnderrep = GetFactionLackOfRepresentationScore(
                mp.PartyId, fId, overrideFactionPosts, overrideFactionPrestige);
            float representationScore = factionUnderrep * 3.2f;

            return seniorityScore + representationScore;
        }

        private static List<MemberOfParliament> GetRankedCandidatesForParty(
            int partyId,
            HashSet<long> excludedMpKeys,
            int[] stagedFactionPosts,
            int[] stagedFactionPrestige)
        {
            var candidates = new List<MemberOfParliament>();
            PartyCaucus caucus = CaucusEngine.GetCaucus(partyId);
            if (caucus?.Members == null) return candidates;

            // Pre-cache the 3 faction leaders and 3 faction representation scores ONCE before sorting!
            var factionLeaderIds = new int[3];
            var factionRepScores = new float[3];
            for (int f = 0; f < 3; f++)
            {
                MemberOfParliament fl = caucus.GetFactionLeader(f);
                factionLeaderIds[f] = fl != null ? fl.Id : -1;

                int? oPosts = (stagedFactionPosts != null && f < stagedFactionPosts.Length)
                    ? (int?)stagedFactionPosts[f] : null;
                int? oPrestige = (stagedFactionPrestige != null && f < stagedFactionPrestige.Length)
                    ? (int?)stagedFactionPrestige[f] : null;
                factionRepScores[f] = GetFactionLackOfRepresentationScore(partyId, f, oPosts, oPrestige) * 3.2f;
            }

            var precomputedScores = new Dictionary<int, float>(caucus.Members.Count);
            for (int i = 0; i < caucus.Members.Count; i++)
            {
                MemberOfParliament mp = caucus.Members[i];
                if (mp == null || IsPrimeMinister(mp)) continue;

                long mpKey = ((long)mp.PartyId << 32) | (uint)mp.Id;
                if (excludedMpKeys != null && excludedMpKeys.Contains(mpKey))
                    continue;
                if (excludedMpKeys == null && mp.MinistryRole != MinistryRole.None)
                    continue;

                int fId = Mathf.Clamp(mp.FactionId, 0, 2);
                float seniority = (mp.TermsServed * 2.5f) + (factionLeaderIds[fId] == mp.Id ? 4.0f : 0f);
                precomputedScores[mp.Id] = seniority + factionRepScores[fId];
                candidates.Add(mp);
            }

            candidates.Sort((left, right) =>
            {
                int cmp = precomputedScores[right.Id].CompareTo(precomputedScores[left.Id]);
                return cmp != 0 ? cmp : left.Id.CompareTo(right.Id);
            });

            return candidates;
        }

        public static List<MemberOfParliament> GetAppointmentCandidatesForParty(
            int partyId,
            MinistryRole role,
            int limit,
            HashSet<long> excludedMpKeys = null,
            int[] stagedFactionPosts = null,
            int[] stagedFactionPrestige = null)
        {
            if (limit <= 0) return new List<MemberOfParliament>();

            List<MemberOfParliament> candidates = GetRankedCandidatesForParty(
                partyId, excludedMpKeys, stagedFactionPosts, stagedFactionPrestige);

            if (candidates.Count > limit)
                candidates.RemoveRange(limit, candidates.Count - limit);

            return candidates;
        }

        public static void GetAppointmentCandidatesForPartyWithFactionCoverage(
            int partyId,
            MinistryRole role,
            int limit,
            out List<MemberOfParliament> rankedCandidates,
            out List<MemberOfParliament> tokenFactionCandidates,
            HashSet<long> excludedMpKeys = null,
            int[] stagedFactionPosts = null,
            int[] stagedFactionPrestige = null)
        {
            rankedCandidates = new List<MemberOfParliament>();
            tokenFactionCandidates = new List<MemberOfParliament>();
            if (limit <= 0) return;

            List<MemberOfParliament> allCandidates = GetRankedCandidatesForParty(
                partyId, excludedMpKeys, stagedFactionPosts, stagedFactionPrestige);
            if (allCandidates.Count == 0) return;

            int topCount = Math.Min(limit, allCandidates.Count);
            bool[] covered = new bool[3];
            int[] factionCounts = new int[3];
            for (int i = 0; i < topCount; i++)
            {
                MemberOfParliament mp = allCandidates[i];
                rankedCandidates.Add(mp);
                int fId = Mathf.Clamp(mp.FactionId, 0, 2);
                covered[fId] = true;
                factionCounts[fId]++;
            }

            if (allCandidates.Count <= limit || (covered[0] && covered[1] && covered[2]))
                return;

            for (int i = topCount; i < allCandidates.Count; i++)
            {
                MemberOfParliament mp = allCandidates[i];
                int fId = Mathf.Clamp(mp.FactionId, 0, 2);
                if (!covered[fId])
                {
                    covered[fId] = true;
                    tokenFactionCandidates.Add(mp);
                    if (covered[0] && covered[1] && covered[2]) break;
                }
            }

            if (tokenFactionCandidates.Count == 0) return;

            int toDrop = rankedCandidates.Count + tokenFactionCandidates.Count - limit;
            // Drop lowest-ranked redundant-faction picks first so no covered faction is lost.
            for (int i = rankedCandidates.Count - 1; i >= 0 && toDrop > 0; i--)
            {
                int fId = Mathf.Clamp(rankedCandidates[i].FactionId, 0, 2);
                if (factionCounts[fId] > 1)
                {
                    rankedCandidates.RemoveAt(i);
                    factionCounts[fId]--;
                    toDrop--;
                }
            }
            while (toDrop > 0 && rankedCandidates.Count > 0)
            {
                rankedCandidates.RemoveAt(rankedCandidates.Count - 1);
                toDrop--;
            }
        }
        public static void OnLeaderChanged(PartyCaucus caucus,
            MemberOfParliament formerLeader, MemberOfParliament newLeader,
            bool isPrimeMinisterParty)
        {
            if (!isPrimeMinisterParty || caucus == null)
                return;

            if (newLeader != null && newLeader.MinistryRole != MinistryRole.None)
            {
                newLeader.MinistryRole = MinistryRole.None;
                newLeader.ClearMinistryRequest();
            }

            if (formerLeader != null && formerLeader.MinistryRole != MinistryRole.None)
            {
                MinistryRole formerRole = formerLeader.MinistryRole;
                formerLeader.MinistryRole = MinistryRole.None;
                formerLeader.EvaluateReshuffleOutcome(formerRole, MinistryRole.None);
            }
        }

        public static bool ReshuffleCabinet(out string failureReason)
        {
            failureReason = null;
            var st = PoliticsState.Instance;
            if (st == null || st.Phase != ElectionPhase.Governing ||
                st.CoalitionPartyIds == null || st.CoalitionPartyIds.Count == 0)
            {
                failureReason = "There is no government to reshuffle.";
                return false;
            }

            var staged = new Dictionary<MinistryRole, MemberOfParliament>();
            int totalSeats = 0;
            for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
            {
                int partyId = st.CoalitionPartyIds[i];
                if (IsValidParty(partyId)) totalSeats += st.CurrentSeats[partyId];
            }

            int[] ministriesByParty = new int[Config.Parties.Length];
            var chosenMps = new HashSet<MemberOfParliament>();

            for (int roleIndex = 0; roleIndex < _roles.Length; roleIndex++)
            {
                int selectedParty = -1;
                if (roleIndex == 0)
                    selectedParty = st.CoalitionPartyIds[0];
                else
                {
                    float highestUnderrepresentation = float.MinValue;
                    for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
                    {
                        int partyId = st.CoalitionPartyIds[i];
                        if (!IsValidParty(partyId)) continue;
                        PartyCaucus caucus = CaucusEngine.GetCaucus(partyId);
                        if (caucus == null) continue;
                        float seatShare = totalSeats > 0
                            ? (float)st.CurrentSeats[partyId] / totalSeats
                            : 0f;
                        float portfolioShare = (float)ministriesByParty[partyId] /
                            (roleIndex + 1);
                        float representation = seatShare - portfolioShare +
                            (float)_rng.NextDouble() * 0.01f;
                        if (representation > highestUnderrepresentation)
                        {
                            highestUnderrepresentation = representation;
                            selectedParty = partyId;
                        }
                    }
                }

                if (!IsValidParty(selectedParty)) continue;
                PartyCaucus partyCaucus = CaucusEngine.GetCaucus(selectedParty);
                if (partyCaucus?.Members == null) continue;

                var pool = new List<MemberOfParliament>();
                for (int m = 0; m < partyCaucus.Members.Count; m++)
                {
                    MemberOfParliament mp = partyCaucus.Members[m];
                    if (mp != null && !IsPrimeMinister(mp) && !chosenMps.Contains(mp))
                        pool.Add(mp);
                }
                if (pool.Count == 0) continue;

                MemberOfParliament replacement = pool[_rng.Next(pool.Count)];
                staged[_roles[roleIndex]] = replacement;
                chosenMps.Add(replacement);
                ministriesByParty[selectedParty]++;
            }

            return SubmitCabinetReshuffle(staged, out failureReason);
        }

        public static MemberOfParliament FindMinister(MinistryRole role)
        {
            var st = PoliticsState.Instance;
            if (st?.Caucuses == null) return null;
            for (int i = 0; i < st.Caucuses.Count; i++)
            {
                var caucus = st.Caucuses[i];
                if (caucus == null) continue;
                if (st.Phase == ElectionPhase.Governing &&
                    (st.CoalitionPartyIds == null ||
                     !st.CoalitionPartyIds.Contains(caucus.PartyId)))
                    continue;
                if (caucus.Members == null) continue;
                for (int j = 0; j < caucus.Members.Count; j++)
                    if (caucus.Members[j] != null &&
                        caucus.Members[j].MinistryRole == role)
                        return caucus.Members[j];
            }
            return null;
        }

        public static float CalculateFactionMood(PartyCaucus caucus)
        {
            if (caucus?.Members == null || caucus.Members.Count == 0) return 0f;
            float total = 0f;
            int count = 0;
            for (int i = 0; i < caucus.Members.Count; i++)
            {
                var mp = caucus.Members[i];
                if (mp == null) continue;
                total += mp.PmSatisfaction * 0.55f +
                    mp.PositionSatisfaction * 0.25f +
                    (1f - mp.Discontent) * 0.20f;
                count++;
            }
            return count > 0 ? total / count : 0f;
        }

        // ====================================================================
        // DAILY SIMULATION LOOP
        // ====================================================================

        public static void Advance(float dayDelta)
        {
            var st = PoliticsState.Instance;
            if (st == null || dayDelta <= 0f) return;
            if (_lastAdvancedState != st)
            {
                _lastAdvancedState = st;
                _pendingDays = 0f;
                _portfolioDataDay = int.MinValue;
                _portfolioScanActive = false;
                if (!_hasRestoredHistory)
                    ResetSampleHistory();
                _hasRestoredHistory = false;
            }

            _pendingDays += dayDelta;
            AdvanceDailyPortfolioSampling(GetCurrentDayIndex());
            if (_pendingDays < 1f) return;

            dayDelta = _pendingDays;
            _pendingDays = 0f;
            EnsureAppointments();

            int currentDay = GetCurrentDayIndex();
            float electionProximity = GetElectionProximity(st);
            int officialOppositionId = GetOfficialOppositionPartyId();

            for (int c = 0; c < st.Caucuses.Count; c++)
            {
                PartyCaucus caucus = st.Caucuses[c];
                if (caucus?.Members == null) continue;
                bool isGovernmentParty = st.Phase == ElectionPhase.Governing &&
                    st.CoalitionPartyIds != null &&
                    st.CoalitionPartyIds.Contains(caucus.PartyId);
                bool isOfficialOpposition = st.Phase == ElectionPhase.Governing &&
                    caucus.PartyId == officialOppositionId;

                float pollingPressure = GetPollingPressure(st,
                    caucus.PartyId);
                float promisePressure = isGovernmentParty
                    ? GetBrokenPromisePressure(st, caucus.PartyId) : 0f;
                MemberOfParliament partyLeader = caucus.GetLeader();
                float leadershipFatigue = partyLeader != null
                    ? Mathf.Clamp01(partyLeader.LeadershipFatigue)
                    : 0f;

                for (int m = 0; m < caucus.Members.Count; m++)
                {
                    MemberOfParliament mp = caucus.Members[m];
                    if (mp == null) continue;

                    if (mp.MinistryRole == MinistryRole.None)
                    {
                        mp.CareerFrustration = Mathf.Clamp01(mp.CareerFrustration +
                            0.00012f * dayDelta);
                    }
                    else
                    {
                        mp.CareerFrustration = Mathf.Max(0f,
                            mp.CareerFrustration - 0.0003f * dayDelta);
                        if (isGovernmentParty)
                            AdvanceMinister(mp, dayDelta, currentDay);
                        if (isOfficialOpposition)
                        {
                            mp.Discontent = Mathf.Clamp01(mp.Discontent +
                                Mathf.Max(0f, 0.30f - mp.PmSatisfaction) * 0.0004f * dayDelta);
                            if (mp.MinistryRole != MinistryRole.None)
                                AdvanceMinistryRequest(mp, currentDay, dayDelta);
                        }
                    }

                    float dailySatisfactionChange =
                        0.00008f - mp.Discontent * 0.00008f -
                        leadershipFatigue * 0.00012f -
                        pollingPressure * 0.00010f;
                    if (isGovernmentParty)
                    {
                        dailySatisfactionChange -= electionProximity * 0.00010f;
                        dailySatisfactionChange -= pollingPressure *
                            (0.00004f + electionProximity * 0.00018f);
                        dailySatisfactionChange -= promisePressure *
                            (0.00010f + electionProximity * 0.00012f);
                    }

                    mp.PmSatisfaction = Mathf.Clamp01(mp.PmSatisfaction +
                        dailySatisfactionChange * dayDelta);
                }

                caucus.FactionMood = CalculateFactionMood(caucus);
                if (isOfficialOpposition)
                    AdvanceShadowLeader(caucus, dayDelta);
            }

            AdvancePortfolioAllocationSatisfaction(st, dayDelta);
        }

        public static void RecordVoteOutcome(MemberOfParliament mp, int objections,
            int leaderStance, int vote)
        {
            if (mp == null || objections <= 0 || leaderStance != 1 || vote != 1)
                return;
            float penalty = objections * (mp.MinistryRole == MinistryRole.Chancellor
                ? 0.035f : 0.018f);
            mp.PmSatisfaction = Mathf.Clamp01(mp.PmSatisfaction - penalty);
            mp.PositionSatisfaction = Mathf.Clamp01(
                mp.PositionSatisfaction - penalty * 0.65f);
        }

        private static void AdvanceMinister(MemberOfParliament mp,
            float dayDelta, int currentDay)
        {
            int roleIndex = (int)mp.MinistryRole;
            if (roleIndex < 0 || roleIndex >= _portfolioIssues.Length) return;

            bool actionUnderway = _portfolioActions[roleIndex];
            mp.EnsurePortfolioAlertThreshold();
            AdvanceMinistryRequest(mp, currentDay, dayDelta);

            string transportPerformanceDescription =
                mp.MinistryRole == MinistryRole.Transport
                    ? GetTransportPerformanceDescription(mp)
                    : null;
            string issueDescription = GetPortfolioAlertDescription(mp);
            if (actionUnderway &&
                !string.IsNullOrEmpty(transportPerformanceDescription))
                issueDescription = transportPerformanceDescription;

            if (!string.IsNullOrEmpty(issueDescription))
            {
                mp.PortfolioPressure = 0f;
                mp.PositionSatisfaction = Mathf.Clamp01(
                    mp.PositionSatisfaction - 0.0005f * dayDelta);
                mp.PmSatisfaction = Mathf.Clamp01(
                    mp.PmSatisfaction - 0.000125f * dayDelta);

                if (mp.LastPortfolioAlertDay < 0 ||
                    currentDay - mp.LastPortfolioAlertDay >= 30)
                {
                    string action = actionUnderway
                        ? "additional action"
                        : GetMatchingProgramPortfolio(mp.MinistryRole) ==
                            InfraPortfolioType.None
                            ? "a relevant budget increase"
                            : "a capital program or relevant budget increase";
                    string message = RoleName(mp.MinistryRole) + " " +
                        mp.Name + " reports " + issueDescription +
                        " and requests " + action + ".";
                    ElectionEngine.ShowToast(message);
                    uint senderId = (uint)(mp.PartyId * 100000 + mp.Id + 1);
                    ElectionEngine.PostChirp(mp.Name, message,
                        senderId == 0u ? 1u : senderId);
                    mp.LastPortfolioAlertDay = currentDay;
                    mp.PortfolioPressure = 0.04f;
                }
            }
            else
            {
                mp.PortfolioPressure = Mathf.Max(0f,
                    mp.PortfolioPressure - 0.004f * dayDelta);
                mp.PositionSatisfaction = Mathf.Clamp01(
                    mp.PositionSatisfaction + 0.00025f * dayDelta);
            }
        }

        private static void AdvanceMinistryRequest(MemberOfParliament mp,
            int currentDay, float dayDelta)
        {
            if (mp.NextMinistryRequestDay < 0)
                ScheduleNextMinistryRequest(mp, currentDay);

            if (!mp.HasMinistryRequest &&
                currentDay >= mp.NextMinistryRequestDay)
            {
                if (mp.MinistryRole == MinistryRole.Chancellor &&
                    _rng.NextDouble() >= 0.03)
                {
                    ScheduleNextMinistryRequest(mp, currentDay);
                    return;
                }

                MinistryRole requestedRole = (_rng.NextDouble() < 0.20)
                    ? MinistryRole.None
                    : ChooseRequestedMinistry(mp.MinistryRole);

                mp.StartMinistryRequest(requestedRole);
            }

            if (mp.HasMinistryRequest)
            {
                mp.PositionSatisfaction = Mathf.Clamp01(
                    mp.PositionSatisfaction - 0.00015f * dayDelta);
                mp.PmSatisfaction = Mathf.Clamp01(
                    mp.PmSatisfaction - 0.00003f * dayDelta);
                mp.Discontent = Mathf.Clamp01(
                    mp.Discontent + 0.00004f * dayDelta);
            }
        }

        private static void ScheduleNextMinistryRequest(MemberOfParliament mp,
            int currentDay)
        {
            if (mp == null) return;
            mp.NextMinistryRequestDay = currentDay + 25 + _rng.Next(50);
        }

        private static MinistryRole ChooseRequestedMinistry(
            MinistryRole currentRole)
        {
            int currentRank = Array.IndexOf(_roles, currentRole);
            if (currentRank < 0) return MinistryRole.None;

            int upCount = 0;
            int downCount = 0;
            for (int i = 1; i < _roles.Length; i++)
            {
                if (i == currentRank) continue;
                if (i < currentRank) upCount++;
                else downCount++;
            }

            bool chooseUp = upCount > 0 &&
                (downCount == 0 || _rng.NextDouble() < 0.75);
            bool includeChancellor = currentRank > 1 &&
                _rng.NextDouble() < 0.05;
            int eligibleCount = includeChancellor ? 1 :
                (chooseUp ? upCount : downCount);
            if (eligibleCount == 0)
                return currentRole == MinistryRole.Chancellor
                    ? _roles[_roles.Length - 1]
                    : MinistryRole.Chancellor;

            int selected = _rng.Next(eligibleCount);
            if (includeChancellor) return MinistryRole.Chancellor;
            for (int i = 1; i < _roles.Length; i++)
            {
                if (i == currentRank || (chooseUp ? i >= currentRank : i <= currentRank))
                    continue;
                if (selected-- == 0) return _roles[i];
            }
            return currentRole;
        }

        public static string GetMinistryRequestText(MemberOfParliament mp)
        {
            if (mp == null || !mp.HasMinistryRequest) return null;
            return mp.RequestedMinistryRole == MinistryRole.None
                ? "requests to leave the cabinet"
                : "requests a move to " + RoleName(mp.RequestedMinistryRole);
        }

        private static void AdvancePortfolioAllocationSatisfaction(PoliticsState st,
            float dayDelta)
        {
            if (st.Phase != ElectionPhase.Governing || st.CoalitionPartyIds == null)
                return;

            for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
            {
                int partyId = st.CoalitionPartyIds[i];
                PartyCaucus caucus = CaucusEngine.GetCaucus(partyId);
                if (caucus?.Members == null) continue;

                float partyPenalty = GetCabinetRepresentationDissatisfaction(partyId) * 0.0012f * dayDelta;

                float[] factionPenalties = new float[3];
                for (int f = 0; f < 3; f++)
                {
                    factionPenalties[f] = GetFactionRepresentationDissatisfaction(partyId, f) * 0.0010f * dayDelta;
                }

                for (int m = 0; m < caucus.Members.Count; m++)
                {
                    MemberOfParliament mp = caucus.Members[m];
                    if (mp == null || mp.IsLeader) continue;

                    int fId = Mathf.Clamp(mp.FactionId, 0, 2);
                    float totalPenalty = partyPenalty + factionPenalties[fId];
                    if (totalPenalty <= 0f) continue;

                    mp.PmSatisfaction = Mathf.Clamp01(mp.PmSatisfaction - totalPenalty);
                    mp.Discontent = Mathf.Clamp01(mp.Discontent +
                        Mathf.Max(0f, 0.35f - mp.PmSatisfaction) *
                        0.0005f * dayDelta + totalPenalty * 0.5f);
                }
            }
        }

        // ====================================================================
        // SINGLE OFFICIAL OPPOSITION SHADOW CABINET (LEAST-UNHAPPY AI SOLVER)
        // ====================================================================

        private static void EnsureShadowCabinets()
        {
            var st = PoliticsState.Instance;
            if (st?.Caucuses == null) return;
            // While a government is being formed after an election, hold every
            // post where it is: FormPostElectionCabinet decides what survives.
            if (st.Phase == ElectionPhase.Forming) return;

            int officialOppositionId = GetOfficialOppositionPartyId();

            for (int i = 0; i < st.Caucuses.Count; i++)
            {
                PartyCaucus caucus = st.Caucuses[i];
                if (caucus?.Members == null || IsGovernmentParty(caucus.PartyId)) continue;

                if (caucus.PartyId != officialOppositionId)
                {
                    for (int m = 0; m < caucus.Members.Count; m++)
                    {
                        if (caucus.Members[m] != null)
                        {
                            caucus.Members[m].MinistryRole = MinistryRole.None;
                            caucus.Members[m].ClearMinistryRequest();
                        }
                    }
                    continue;
                }

                bool hasVacancy = false;
                for (int r = 0; r < _roles.Length; r++)
                {
                    bool found = false;
                    for (int m = 0; m < caucus.Members.Count; m++)
                    {
                        if (caucus.Members[m] != null && caucus.Members[m].MinistryRole == _roles[r])
                        {
                            found = true;
                            break;
                        }
                    }
                    if (!found) { hasVacancy = true; break; }
                }

                if (hasVacancy && caucus.Members.Count > 0)
                {
                    ReshuffleShadowCabinetLeastUnhappy(caucus, false);
                }
            }
        }

        private static void AdvanceShadowLeader(PartyCaucus caucus, float dayDelta)
        {
            if (caucus == null || caucus.PartyId != GetOfficialOppositionPartyId())
                return;

            caucus.DaysUntilShadowReview -= dayDelta;
            if (caucus.DaysUntilShadowReview > 0f) return;

            caucus.DaysUntilShadowReview = 25f + (float)_rng.NextDouble() * 25f;

            bool needsReshuffle = false;
            for (int i = 0; i < caucus.Members.Count; i++)
            {
                MemberOfParliament mp = caucus.Members[i];
                if (mp != null && (mp.HasMinistryRequest || mp.PositionSatisfaction < 0.50f))
                {
                    needsReshuffle = true;
                    break;
                }
            }

            if (needsReshuffle || _rng.NextDouble() < 0.25)
            {
                ReshuffleShadowCabinetLeastUnhappy(caucus, true);
            }
        }

        private static void ReshuffleShadowCabinetLeastUnhappy(PartyCaucus caucus, bool applyOutcomes)
        {
            if (caucus?.Members == null || caucus.Members.Count == 0) return;

            MemberOfParliament leader = caucus.GetLeader();
            var previousRoles = new Dictionary<MemberOfParliament, MinistryRole>(caucus.Members.Count);
            for (int i = 0; i < caucus.Members.Count; i++)
            {
                MemberOfParliament mp = caucus.Members[i];
                if (mp != null)
                {
                    previousRoles[mp] = mp.MinistryRole;
                    mp.MinistryRole = MinistryRole.None;
                }
            }

            // Pre-cache faction expected shares & faction leader IDs ONCE outside the role loop
            float[] expectedFactionPosts = new float[3];
            float[] expectedFactionPrestige = new float[3];
            int[] factionLeaderIds = new int[3];
            for (int f = 0; f < 3; f++)
            {
                float share = GetFactionMemberShare(caucus, f);
                expectedFactionPosts[f] = _roles.Length * share;
                expectedFactionPrestige[f] = TotalCabinetPrestigePool * share;
                MemberOfParliament fl = caucus.GetFactionLeader(f);
                factionLeaderIds[f] = fl != null ? fl.Id : -1;
            }

            int[] currentFactionPosts = new int[3];
            int[] currentFactionPrestige = new int[3];
            var assignedMps = new HashSet<MemberOfParliament>();

            for (int r = 0; r < _roles.Length; r++)
            {
                MinistryRole role = _roles[r];
                int rolePrestige = MemberOfParliament.GetRolePrestige(role);

                MemberOfParliament bestCandidate = null;
                float bestUtility = float.MinValue;

                for (int m = 0; m < caucus.Members.Count; m++)
                {
                    MemberOfParliament mp = caucus.Members[m];
                    if (mp == null || assignedMps.Contains(mp)) continue;
                    if (mp == leader && r > 0) continue;

                    MinistryRole oldRole = previousRoles[mp];
                    int oldPrestige = MemberOfParliament.GetRolePrestige(oldRole);
                    int fId = Mathf.Clamp(mp.FactionId, 0, 2);

                    // Fast O(1) Seniority + Faction Deficit calculation
                    float seniority = (mp.TermsServed * 2.5f) + (factionLeaderIds[fId] == mp.Id ? 4.0f : 0f);
                    float postDeficit = Mathf.Max(0f, expectedFactionPosts[fId] - currentFactionPosts[fId]);
                    float prestigeDeficit = Mathf.Max(0f, expectedFactionPrestige[fId] - currentFactionPrestige[fId]) / 5f;
                    float underrep = (postDeficit * 0.55f + prestigeDeficit * 0.45f) * 3.2f;

                    float utility = (seniority + underrep) * 4.0f;

                    if (mp.HasMinistryRequest)
                    {
                        if (mp.RequestedMinistryRole == MinistryRole.None)
                            utility -= 100f;
                        else if (mp.RequestedMinistryRole == role)
                            utility += 45f;
                        else
                        {
                            int reqPrestige = MemberOfParliament.GetRolePrestige(mp.RequestedMinistryRole);
                            if (reqPrestige > oldPrestige && rolePrestige > oldPrestige)
                                utility += 25f;
                            else if (reqPrestige > oldPrestige && rolePrestige < oldPrestige)
                                utility -= 40f;
                            else if (reqPrestige < oldPrestige && rolePrestige > reqPrestige)
                                utility += 18f;
                        }
                    }
                    else
                    {
                        if (oldRole == role)
                            utility += 18f;
                        else if (oldRole != MinistryRole.None && rolePrestige >= oldPrestige)
                            utility += 12f;
                        else if (oldRole != MinistryRole.None && rolePrestige < oldPrestige)
                            utility -= 15f;
                    }

                    if (utility > bestUtility)
                    {
                        bestUtility = utility;
                        bestCandidate = mp;
                    }
                }

                if (bestCandidate != null)
                {
                    bestCandidate.MinistryRole = role;
                    assignedMps.Add(bestCandidate);
                    int fId = Mathf.Clamp(bestCandidate.FactionId, 0, 2);
                    currentFactionPosts[fId]++;
                    currentFactionPrestige[fId] += rolePrestige;
                }
            }

            int changes = 0;
            int currentDay = GetCurrentDayIndex();
            var archiveLogs = applyOutcomes ? new List<string>() : null;

            for (int m = 0; m < caucus.Members.Count; m++)
            {
                MemberOfParliament mp = caucus.Members[m];
                if (mp == null) continue;
                MinistryRole oldRole = previousRoles[mp];
                MinistryRole newRole = mp.MinistryRole;
                if (oldRole != newRole)
                {
                    changes++;
                    if (applyOutcomes)
                    {
                        if (newRole != MinistryRole.None)
                        {
                            archiveLogs.Add("Shadow " + RoleName(newRole) + " appointed: " +
                                FormatMemberWithPartyAndFaction(mp));
                        }
                        else if (oldRole != MinistryRole.None)
                        {
                            archiveLogs.Add("Shadow " + RoleName(oldRole) + " dismissed: " +
                                FormatMemberWithPartyAndFaction(mp));
                        }
                    }
                }

                if (applyOutcomes)
                {
                    mp.EvaluateReshuffleOutcome(oldRole, newRole);
                    if (oldRole != newRole && newRole != MinistryRole.None)
                        ScheduleNextMinistryRequest(mp, currentDay);
                }
                else if (newRole != MinistryRole.None)
                {
                    mp.PositionSatisfaction = 0.78f;
                }
            }

            if (applyOutcomes && changes > 0)
            {
                if (archiveLogs != null && archiveLogs.Count > 0)
                    ElectionArchive.RecordParliamentEventsBatch(archiveLogs);

                caucus.FactionMood = CalculateFactionMood(caucus);
                ElectionEngine.ShowToast(Config.Parties[caucus.PartyId].ShortName +
                    " leader reshuffles the Shadow Cabinet.");
            }
        }

        // ====================================================================
        // CITYWIDE PORTFOLIO ISSUE SAMPLING
        // ====================================================================

        private static void AdvanceDailyPortfolioSampling(int currentDay)
        {
            if (!_portfolioScanActive)
            {
                if (_portfolioDataDay == currentDay) return;
                _portfolioScanActive = true;
                _buildingScanIndex = 1;
                _citizenScanIndex = 1;
                Array.Clear(_portfolioIssueScan, 0, _portfolioIssueScan.Length);
                _scanHighestTransitWaiting = 0;
                _scanHighestTransitWaitingDescription = null;
                _scanSickResidentCount = 0;
                BuildTransitLineIndex();
                _scanChancellorTaxAlerts = 0;
                _scanChancellorLandValueAlerts = 0;

                BuildingManager buildings = Singleton<BuildingManager>.instance;
                _buildingScanCount = buildings != null
                    ? buildings.m_buildings.m_size
                    : 1;
                CitizenManager citizens = Singleton<CitizenManager>.instance;
                _citizenScanCount = citizens != null
                    ? citizens.m_citizens.m_size
                    : 1;
                SampleTransportTrends(currentDay);
            }

            BuildingManager buildingManager =
                Singleton<BuildingManager>.instance;
            if (buildingManager == null)
            {
                _buildingScanIndex = _buildingScanCount;
            }
            else if (_buildingScanIndex < _buildingScanCount)
            {
                uint end = Math.Min(_buildingScanIndex +
                    PortfolioScanBatchSize, _buildingScanCount);
                SamplePortfolioIssues(buildingManager, _portfolioIssueScan,
                    _buildingScanIndex, end);
                _buildingScanIndex = end;
            }

            CitizenManager citizenManager = Singleton<CitizenManager>.instance;
            if (citizenManager == null)
            {
                _citizenScanIndex = _citizenScanCount;
            }
            else if (_citizenScanIndex < _citizenScanCount)
            {
                uint end = Math.Min(_citizenScanIndex +
                    PortfolioScanBatchSize, _citizenScanCount);
                SampleSickResidents(citizenManager, _citizenScanIndex, end);
                _citizenScanIndex = end;
            }

            if (_buildingScanIndex < _buildingScanCount ||
                _citizenScanIndex < _citizenScanCount)
                return;

            Array.Copy(_portfolioIssueScan, _portfolioIssues,
                _portfolioIssues.Length);
            _highestTransitWaiting = _scanHighestTransitWaiting;
            _highestTransitWaitingDescription =
                _scanHighestTransitWaitingDescription;
            UpdateWeeklySickIncrease(currentDay, _scanSickResidentCount);
            _chancellorTaxAlerts = _scanChancellorTaxAlerts;
            _chancellorLandValueAlerts = _scanChancellorLandValueAlerts;
            SampleCityAttractiveness();
            for (int i = 0; i < _roles.Length; i++)
                _portfolioActions[(int)_roles[i]] = HasRelevantAction(_roles[i]);
            _portfolioDataDay = currentDay;
            _portfolioScanActive = false;
        }

        private static void SamplePortfolioIssues(BuildingManager buildings,
            float[] issues, uint start, uint end)
        {
            for (uint index = start; index < end; index++)
            {
                Building building = buildings.m_buildings.m_buffer[index];
                if ((building.m_flags & Building.Flags.Created) == 0) continue;

                Notification.Problem1 problems = building.m_problems.m_Problems1;
                Notification.Problem2 problems2 = building.m_problems.m_Problems2;
                bool highTaxes = HasProblem(problems,
                    Notification.Problem1.TaxesTooHigh);
                bool lowLandValue = HasProblem(problems,
                    Notification.Problem1.LandValueLow);
                if (highTaxes)
                    _scanChancellorTaxAlerts++;
                if (lowLandValue)
                    _scanChancellorLandValueAlerts++;
                if (highTaxes || lowLandValue)
                    issues[(int)MinistryRole.Chancellor]++;
                if (HasProblem(problems,
                    Notification.Problem1.Electricity |
                    Notification.Problem1.ElectricityNotConnected))
                    issues[(int)MinistryRole.Energy]++;
                if (HasProblem(problems,
                    Notification.Problem1.Water |
                    Notification.Problem1.WaterNotConnected |
                    Notification.Problem1.Sewage))
                    issues[(int)MinistryRole.Water]++;
                if (HasProblem(problems,
                    Notification.Problem1.Pollution |
                    Notification.Problem1.DirtyWater |
                    Notification.Problem1.FishFarmWaterDirty |
                    Notification.Problem1.FishingRouteWaterDirty |
                    Notification.Problem1.Noise |
                    Notification.Problem1.Death))
                    issues[(int)MinistryRole.Health]++;

                bool industryProblem = HasProblem(problems,
                    Notification.Problem1.Garbage |
                    Notification.Problem1.NoCustomers |
                    Notification.Problem1.NoGoods |
                    Notification.Problem1.NoPlaceforGoods |
                    Notification.Problem1.NoResources |
                    Notification.Problem1.NoInputProducts |
                    Notification.Problem1.NoWorkers |
                    Notification.Problem1.TooFewServices);
                if (industryProblem)
                    issues[(int)MinistryRole.Industry]++;
                if (HasProblem(problems,
                    Notification.Problem1.RoadNotConnected |
                    Notification.Problem1.LineNotConnected |
                    Notification.Problem1.DepotNotConnected |
                    Notification.Problem1.TrackNotConnected |
                    Notification.Problem1.TooLong |
                    Notification.Problem1.NoTrolleybusWires) ||
                    HasProblem(problems2,
                    Notification.Problem2.PedestrianZoneHighCargoTraffic |
                    Notification.Problem2.PedestrianZoneHighGarbageTraffic))
                    issues[(int)MinistryRole.Transport]++;
                if (HasProblem(problems,
                        Notification.Problem1.Crime |
                        Notification.Problem1.Fire) ||
                    (building.m_flags & Building.Flags.BurnedDown) != 0)
                    issues[(int)MinistryRole.HomeSecretary]++;
                if (HasProblem(problems, Notification.Problem1.NoEducatedWorkers))
                    issues[(int)MinistryRole.Education]++;
                if (HasProblem(problems, Notification.Problem1.NoPark))
                    issues[(int)MinistryRole.Culture]++;

                if (building.Info != null)
                {
                    TransportStationAI station =
                        building.Info.m_buildingAI as TransportStationAI;
                    if (station != null)
                    {
                        int waiting = station.GetPassengerCount((ushort)index,
                            ref building);
                        List<string> servingLines;
                        if (waiting > _scanHighestTransitWaiting &&
                            _transitLinesByStop.TryGetValue((ushort)index,
                                out servingLines) && servingLines.Count > 0)
                        {
                            _scanHighestTransitWaiting = waiting;
                            _scanHighestTransitWaitingDescription =
                                DescribeTransitQueue((ushort)index, building,
                                    station, waiting);
                        }
                    }
                }
            }
        }

        private static void BuildTransitLineIndex()
        {
            _transitLinesByStop.Clear();
            TransportManager transportManager =
                Singleton<TransportManager>.instance;
            if (transportManager == null ||
                transportManager.m_lines.m_buffer == null)
                return;

            uint lineCount = transportManager.m_lines.m_size;
            for (uint lineIndex = 1; lineIndex < lineCount; lineIndex++)
            {
                TransportLine line =
                    transportManager.m_lines.m_buffer[lineIndex];
                if ((line.m_flags & TransportLine.Flags.Created) == 0) continue;

                TransportInfo transportInfo = line.Info;
                string mode = transportInfo != null
                    ? transportInfo.m_transportType.ToString()
                    : "Transit";
                string lineName = transportManager.GetLineName(
                    (ushort)lineIndex);
                if (string.IsNullOrEmpty(lineName))
                    lineName = "Line " + line.m_lineNumber;
                string label = mode + " " + lineName;

                int stopCount = line.CountStops((ushort)lineIndex);
                for (int stopIndex = 0; stopIndex < stopCount; stopIndex++)
                {
                    ushort buildingId = line.GetStop(stopIndex);
                    if (buildingId == 0) continue;
                    List<string> lineLabels;
                    if (!_transitLinesByStop.TryGetValue(buildingId,
                        out lineLabels))
                    {
                        lineLabels = new List<string>();
                        _transitLinesByStop.Add(buildingId, lineLabels);
                    }
                    if (!lineLabels.Contains(label))
                        lineLabels.Add(label);
                }
            }
        }

        private static string DescribeTransitQueue(ushort buildingId,
            Building building, TransportStationAI station, int waiting)
        {
            TransportInfo transportInfo = station.GetTransportLineInfo();
            string mode = transportInfo != null
                ? transportInfo.m_transportType.ToString()
                : "Transit";
            string stationName = building.Info.GetLocalizedTitle();
            if (string.IsNullOrEmpty(stationName))
                stationName = building.Info.name;
            if (string.IsNullOrEmpty(stationName))
                stationName = "station " + buildingId;
            List<string> lines;
            string lineDescription = _transitLinesByStop.TryGetValue(
                buildingId, out lines) && lines.Count > 0
                ? string.Join(", ", lines.ToArray())
                : "an active line";
            return mode + " station \"" + stationName + "\" has " +
                waiting + " passengers waiting in the station-wide queue " +
                "served by " + lineDescription +
                " (not a per-line ridership count)";
        }

        private static void SampleSickResidents(CitizenManager citizens,
            uint start, uint end)
        {
            for (uint index = start; index < end; index++)
            {
                Citizen citizen = citizens.m_citizens.m_buffer[index];
                if ((citizen.m_flags & Citizen.Flags.Created) == 0 ||
                    (citizen.m_flags & (Citizen.Flags.DummyTraffic |
                        Citizen.Flags.Dead)) != 0)
                    continue;
                if ((citizen.m_flags & (Citizen.Flags.Sick |
                    Citizen.Flags.BadHealth)) != 0)
                    _scanSickResidentCount++;
            }
        }

        private static void UpdateWeeklySickIncrease(int currentDay,
            int sickResidentCount)
        {
            _hasWeeklySickIncrease = false;
            // Falls back to the 8- or 9-day-old sample, scaled to a week, when a city scan spans more than one day.
            for (int span = 7; span <= 9 && currentDay >= span; span++)
            {
                int previousDay = currentDay - span;
                int index = previousDay % _sickResidentsSampleDay.Length;
                if (_sickResidentsSampleDay[index] != previousDay) continue;
                int increase = sickResidentCount - _sickResidentsByDay[index];
                _weeklySickIncrease = span == 7
                    ? increase
                    : Mathf.RoundToInt(increase * 7f / span);
                _hasWeeklySickIncrease = true;
                break;
            }

            int sampleIndex = currentDay % _sickResidentsByDay.Length;
            _sickResidentsByDay[sampleIndex] = sickResidentCount;
            _sickResidentsSampleDay[sampleIndex] = currentDay;
        }

        private static void SampleCityAttractiveness()
        {
            ImmaterialResourceManager resources =
                Singleton<ImmaterialResourceManager>.instance;
            _cityAttractiveness = resources != null
                ? resources.CheckActualTourismResource()
                : -1;
        }

        private static bool HasProblem(Notification.Problem1 problems,
            Notification.Problem1 relevant)
        {
            return (problems & relevant) != Notification.Problem1.None;
        }

        private static bool HasProblem(Notification.Problem2 problems,
            Notification.Problem2 relevant)
        {
            return (problems & relevant) != Notification.Problem2.None;
        }

        private static void SampleTransportTrends(int currentDay)
        {
            float previousTraffic = -1f;
            if (currentDay >= 7)
            {
                int previousDay = currentDay - 7;
                int previousIndex = previousDay % _trafficFlowByDay.Length;
                if (_trafficSampleDay[previousIndex] == previousDay)
                    previousTraffic = _trafficFlowByDay[previousIndex];
            }

            StatisticsManager statistics = Singleton<StatisticsManager>.instance;
            if (statistics == null)
            {
                _weeklyTrafficDecline = -1f;
                return;
            }

            StatisticBase traffic =
                statistics.Acquire<StatisticInt32>(StatisticType.TrafficFlow);
            if (traffic == null)
            {
                _weeklyTrafficDecline = -1f;
                return;
            }

            int currentTraffic = traffic.GetLatestInt32();
            int sampleIndex = currentDay % _trafficFlowByDay.Length;
            _trafficFlowByDay[sampleIndex] = currentTraffic;
            _trafficSampleDay[sampleIndex] = currentDay;
            _weeklyTrafficDecline = previousTraffic < 0f
                ? -1f
                : Mathf.Max(0f, previousTraffic - currentTraffic);
        }

        private static bool HasRelevantAction(MinistryRole role)
        {
            var st = PoliticsState.Instance;
            InfraPortfolioType portfolio = GetMatchingProgramPortfolio(role);
            if (portfolio != InfraPortfolioType.None &&
                st?.ActiveCapitalPrograms != null)
            {
                for (int i = 0; i < st.ActiveCapitalPrograms.Count; i++)
                {
                    CapitalProgramInstance program = st.ActiveCapitalPrograms[i];
                    bool masterExpansionApplies = role == MinistryRole.Energy ||
                        role == MinistryRole.Water ||
                        role == MinistryRole.Transport;
                    if (program != null && program.IsActive &&
                        (program.Portfolio == portfolio ||
                         (masterExpansionApplies &&
                          program.Portfolio == InfraPortfolioType.MasterExpansion)))
                        return true;
                }
            }

            switch (role)
            {
                case MinistryRole.Energy:
                    return HasBudgetIncrease(ItemClass.Service.Electricity);
                case MinistryRole.Water:
                    return HasBudgetIncrease(ItemClass.Service.Water);
                case MinistryRole.Health:
                    return HasBudgetIncrease(ItemClass.Service.HealthCare);
                case MinistryRole.Industry:
                    return HasBudgetIncrease(ItemClass.Service.Garbage);
                case MinistryRole.Transport:
                    return HasBudgetIncrease(ItemClass.Service.Road) ||
                        HasBudgetIncrease(ItemClass.Service.PublicTransport);
                case MinistryRole.HomeSecretary:
                    return HasBudgetIncrease(ItemClass.Service.PoliceDepartment) ||
                        HasBudgetIncrease(ItemClass.Service.FireDepartment);
                case MinistryRole.Education:
                    return HasBudgetIncrease(ItemClass.Service.Education);
                case MinistryRole.Culture:
                    return HasBudgetIncrease(ItemClass.Service.Beautification);
                default:
                    return false;
            }
        }

        private static string GetIssueName(MinistryRole role)
        {
            switch (role)
            {
                case MinistryRole.Chancellor: return "high-tax and low-land-value warnings";
                case MinistryRole.Energy: return "electricity and fuel warnings";
                case MinistryRole.Water: return "water and sewage warnings";
                case MinistryRole.Health: return "illness, pollution, noise and deathcare warnings";
                case MinistryRole.Industry: return "garbage and industry problems";
                case MinistryRole.Transport: return "road and transit warnings";
                case MinistryRole.HomeSecretary: return "crime and fire warnings";
                case MinistryRole.Education: return "education-related worker warnings";
                case MinistryRole.Culture: return "noise, park and land-value warnings";
                default: return "portfolio warnings";
            }
        }

        private static string GetPortfolioAlertDescription(
            MemberOfParliament minister)
        {
            int buildingAlerts = Mathf.RoundToInt(
                _portfolioIssues[(int)minister.MinistryRole]);
            int buildingThreshold = Mathf.RoundToInt(
                minister.PortfolioAlertThreshold);
            string description = buildingAlerts >= buildingThreshold
                ? buildingAlerts + " buildings have " +
                    GetIssueName(minister.MinistryRole) +
                    " (personal threshold " + buildingThreshold + ")"
                : null;

            if (minister.MinistryRole == MinistryRole.Health &&
                _hasWeeklySickIncrease)
            {
                int sickThreshold = 100 + Mathf.RoundToInt(
                    GetPersonalAlertTolerance(minister) * 300f);
                if (_weeklySickIncrease > sickThreshold)
                {
                    if (!string.IsNullOrEmpty(description)) description += "; ";
                    description += "residents sick or with poor healthcare coverage rose by " +
                        _weeklySickIncrease + " in seven days (personal threshold " +
                        sickThreshold + ")";
                }
            }
            if (minister.MinistryRole == MinistryRole.Culture &&
                _cityAttractiveness >= 0 && _cityAttractiveness < 50)
            {
                if (!string.IsNullOrEmpty(description)) description += "; ";
                description += "city attractiveness is low (" +
                    _cityAttractiveness + "%; low threshold 50%)";
            }
            string transportDescription =
                GetTransportPerformanceDescription(minister);
            if (!string.IsNullOrEmpty(transportDescription))
            {
                if (!string.IsNullOrEmpty(description)) description += "; ";
                description += transportDescription;
            }
            return description;
        }

        private static string GetTransportPerformanceDescription(
            MemberOfParliament minister)
        {
            if (minister == null ||
                minister.MinistryRole != MinistryRole.Transport)
                return null;

            float tolerance = GetPersonalAlertTolerance(minister);
            float trafficThreshold = 10f + tolerance * 10f;
            int waitingThreshold = 800 + Mathf.RoundToInt(tolerance * 200f);
            string description = null;
            if (_weeklyTrafficDecline >= trafficThreshold)
            {
                description = "traffic flow fell " +
                    _weeklyTrafficDecline.ToString("F0") +
                    " percentage points in seven days (threshold " +
                    trafficThreshold.ToString("F0") + ")";
            }
            if (_highestTransitWaiting > waitingThreshold)
            {
                if (!string.IsNullOrEmpty(description)) description += "; ";
                description += (_highestTransitWaitingDescription ??
                    "a transit station has " + _highestTransitWaiting +
                    " passengers waiting") + " (threshold " +
                    waitingThreshold + ")";
            }
            return description;
        }

        private static float GetPersonalAlertTolerance(
            MemberOfParliament minister)
        {
            return Mathf.Clamp01(
                (minister.PortfolioAlertThreshold - 40f) / 40f);
        }

        private static bool HasBudgetIncrease(ItemClass.Service service)
        {
            var economy = Singleton<EconomyManager>.instance;
            if (economy == null) return false;
            ItemClass.SubService[] subServices =
                ElectionEngine.GetBudgetSubservices(service);
            if (subServices == null || subServices.Length == 0)
                return economy.GetBudget(service, ItemClass.SubService.None, false) > 100;
            for (int i = 0; i < subServices.Length; i++)
                if (economy.GetBudget(service, subServices[i], false) > 100)
                    return true;
            return false;
        }

        private static InfraPortfolioType GetMatchingProgramPortfolio(MinistryRole role)
        {
            switch (role)
            {
                case MinistryRole.Energy: return InfraPortfolioType.Electricity;
                case MinistryRole.Water: return InfraPortfolioType.WaterAndSewage;
                case MinistryRole.Health:
                case MinistryRole.HomeSecretary: return InfraPortfolioType.CivicServices;
                case MinistryRole.Industry: return InfraPortfolioType.CampusAndIndustries;
                case MinistryRole.Transport: return InfraPortfolioType.PublicTransit;
                case MinistryRole.Education: return InfraPortfolioType.Education;
                case MinistryRole.Culture: return InfraPortfolioType.ParksAndMonuments;
                default: return InfraPortfolioType.None;
            }
        }

        // ====================================================================
        // INTERNAL HELPERS
        // ====================================================================

        private static void AssignInitial(MemberOfParliament mp, MinistryRole role,
            bool isChancellor)
        {
            if (mp == null || IsPrimeMinister(mp)) return;
            mp.MinistryRole = role;
            mp.PositionSatisfaction = isChancellor ? 0.96f : 0.86f;
            mp.PmSatisfaction = isChancellor ? 0.95f : 0.82f;
            mp.CareerFrustration = 0f;
            mp.ClearMinistryRequest();
            if (mp.NextMinistryRequestDay < 0)
                ScheduleNextMinistryRequest(mp, GetCurrentDayIndex());
        }

        private static MemberOfParliament GetBestCandidate(int partyId,
            HashSet<int> excluded)
        {
            PartyCaucus caucus = CaucusEngine.GetCaucus(partyId);
            if (caucus?.Members == null) return null;
            MemberOfParliament best = null;
            float bestScore = float.MinValue;
            for (int i = 0; i < caucus.Members.Count; i++)
            {
                MemberOfParliament mp = caucus.Members[i];
                if (mp == null || mp.MinistryRole != MinistryRole.None ||
                    IsPrimeMinister(mp) ||
                    (excluded != null && excluded.Contains(mp.Id))) continue;
                float score = GetCandidateShortlistScore(mp, caucus);
                if (score > bestScore)
                {
                    best = mp;
                    bestScore = score;
                }
            }
            return best;
        }

        private static MemberOfParliament FindUnappointedMember(PartyCaucus caucus)
        {
            if (caucus?.Members == null) return null;
            for (int i = 0; i < caucus.Members.Count; i++)
                if (caucus.Members[i] != null &&
                    !IsPrimeMinister(caucus.Members[i]) &&
                    caucus.Members[i].MinistryRole == MinistryRole.None)
                    return caucus.Members[i];
            return null;
        }

        private static void ClearAppointments()
        {
            var st = PoliticsState.Instance;
            if (st?.Caucuses == null) return;
            for (int c = 0; c < st.Caucuses.Count; c++)
            {
                var caucus = st.Caucuses[c];
                if (caucus?.Members == null) continue;
                for (int m = 0; m < caucus.Members.Count; m++)
                    if (caucus.Members[m] != null)
                        caucus.Members[m].MinistryRole = MinistryRole.None;
            }
        }

        private static MemberOfParliament FindMember(int partyId, int memberId)
        {
            PartyCaucus caucus = CaucusEngine.GetCaucus(partyId);
            if (caucus?.Members == null) return null;
            for (int m = 0; m < caucus.Members.Count; m++)
            {
                MemberOfParliament member = caucus.Members[m];
                if (member != null && member.Id == memberId)
                    return member;
            }
            return null;
        }

        private static bool IsGovernmentParty(int partyId)
        {
            var st = PoliticsState.Instance;
            return st?.Phase == ElectionPhase.Governing &&
                st.CoalitionPartyIds != null &&
                st.CoalitionPartyIds.Contains(partyId);
        }

        private static bool IsPrimeMinister(MemberOfParliament mp)
        {
            MemberOfParliament primeMinister = GetPrimeMinister();
            return mp != null && primeMinister != null &&
                mp.PartyId == primeMinister.PartyId && mp.Id == primeMinister.Id;
        }

        private static void EnsurePrimeMinisterIsNotMinister()
        {
            var st = PoliticsState.Instance;
            MemberOfParliament primeMinister = GetPrimeMinister();
            if (st == null || primeMinister == null ||
                primeMinister.MinistryRole == MinistryRole.None) return;

            primeMinister.MinistryRole = MinistryRole.None;
            primeMinister.ClearMinistryRequest();
            ElectionArchive.RecordParliamentEvent(
                "Prime Minister " + FormatArchiveMemberName(primeMinister) +
                " removed from ministerial office");
        }

        private static bool IsValidParty(int partyId)
        {
            var st = PoliticsState.Instance;
            return st != null && st.CurrentSeats != null && partyId >= 0 &&
                partyId < Config.Parties.Length && partyId < st.CurrentSeats.Length;
        }

        private static float GetElectionProximity(PoliticsState st)
        {
            if (st == null) return 0f;
            if (st.Phase == ElectionPhase.Campaign) return 1f;
            float termProgress = Mathf.Clamp01(st.DaysSinceLastElection /
                Mathf.Max(1f, RuntimeConfig.TermLengthDays));
            return Mathf.Clamp01((termProgress - 0.65f) / 0.35f);
        }

        private static float GetPollingPressure(PoliticsState st, int partyId)
        {
            if (st == null || st.CurrentSupport == null ||
                partyId < 0 || partyId >= st.CurrentSupport.Length)
                return 0f;
            float electionShare = st.LastResult != null &&
                st.LastResult.VoteShareByParty != null &&
                partyId < st.LastResult.VoteShareByParty.Length
                ? st.LastResult.VoteShareByParty[partyId]
                : 0f;
            if (electionShare <= 0f) return 0f;
            float drop = electionShare - st.CurrentSupport[partyId];
            return Mathf.Clamp01((drop - 0.03f) / 0.10f);
        }

        private static float GetBrokenPromisePressure(PoliticsState st, int partyId)
        {
            if (st?.BrokenPromises == null || partyId < 0 ||
                partyId >= st.BrokenPromises.Length)
                return 0f;
            return Mathf.Clamp01(st.BrokenPromises[partyId] / 2f);
        }

        private static bool ContainsRole(MinistryRole role)
        {
            for (int i = 0; i < _roles.Length; i++)
                if (_roles[i] == role) return true;
            return false;
        }

        private static int GetCurrentDayIndex()
        {
            var simulation = SimulationManager.instance;
            return simulation == null ? 0 :
                (int)(simulation.m_currentGameTime.Ticks / TimeSpan.TicksPerDay);
        }
    }
}
