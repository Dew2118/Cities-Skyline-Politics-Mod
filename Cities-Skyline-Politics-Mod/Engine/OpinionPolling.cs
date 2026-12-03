using System;
using System.Collections.Generic;
using ColossalFramework;
using UnityEngine;

namespace PoliticsMod
{
    /// <summary>
    /// Approximate opinion polls sampled from a random cross-section of the
    /// population. Routine polls use fewer citizens than election counts.
    /// </summary>
    public static class OpinionPolling
    {
        /// <summary>One poll result: the day it was taken and the per-party
        /// share (values 0..1 summing to ~1).</summary>
        public struct PollSample
        {
            public int     DayIndex;        // monotonically increasing in-game day counter
            public float[] ShareByParty;    // length = Config.Parties.Length at sample time
        }

        public const int MaxHistoryDays = 30;
        public const int PollIntervalDays = 1;
        public const int SampleSize     = 250;

        // Rolling history: newest at the end. Capped at MaxHistoryDays.
        public static readonly List<PollSample> History = new List<PollSample>();

        // Day counter we pin polls against. Bumps when a full in-game day has
        // elapsed in PoliticsThreading.
        public static int LastPolledDay = -1;

        /// <summary>
        /// Take a single opinion poll sample and append it to History,
        /// trimming old entries past MaxHistoryDays. Returns the sample
        /// taken, or null if no eligible citizens were found.
        /// </summary>
        public static PollSample? RunDailyPoll(int dayIndex)
        {
            int n = PartyCountRef.Value;
            if (n <= 0) return null;

            var tally = new float[n];
            int sampled = SampleRandomCitizens(SampleSize, tally);
            if (sampled == 0) return null;

            float total = 0f;
            for (int i = 0; i < n; i++) total += tally[i];
            if (total <= 0f) return null;

            var share = new float[n];
            for (int i = 0; i < n; i++) share[i] = tally[i] / total;
            PoliticalTrends.ApplyUniversalTrends(share, dayIndex);

            var sample = new PollSample { DayIndex = dayIndex, ShareByParty = share };
            History.Add(sample);
            LastPolledDay = dayIndex;

            // Trim: drop any entry older than MaxHistoryDays relative to now.
            int cutoff = dayIndex - MaxHistoryDays + 1;
            while (History.Count > 0 && History[0].DayIndex < cutoff) History.RemoveAt(0);

            // Write dynamic live polling shares directly into PoliticsState
            var st = PoliticsState.Instance;
            if (st != null)
            {
                if (st.CurrentSupport != null && st.CurrentSupport.Length == n)
                {
                    for (int i = 0; i < n; i++)
                    {
                        st.CurrentSupport[i] = share[i];
                    }
                }

                // FIXED: Record polls unconditionally across all phases (FormingGovernment, Governing, Campaign)
                // so the timeline starts immediately without waiting for cabinet formation!
                RecordParliamentPoll(st, share, dayIndex);
            }

            return sample;
        }

        private static void RecordParliamentPoll(PoliticsState st, float[] shares, int dayIndex)
        {
            if (st == null || shares == null || shares.Length == 0) return;

            int parliamentNumber = st.History != null ? st.History.Count : 0;
            if (st.ParliamentPollTimeline == null)
                st.ParliamentPollTimeline = new List<ParliamentPollPoint>();

            // Avoid duplicate poll points for the same parliament and day
            if (st.ParliamentPollTimeline.Count > 0)
            {
                var lastPoint = st.ParliamentPollTimeline[st.ParliamentPollTimeline.Count - 1];
                if (lastPoint != null && lastPoint.ParliamentNumber == parliamentNumber && lastPoint.DayIndex == dayIndex)
                    return;
            }

            st.ParliamentPollTimeline.Add(new ParliamentPollPoint
            {
                ParliamentNumber = parliamentNumber,
                DayIndex = dayIndex,
                ShareByParty = (float[])shares.Clone()
            });

            if (st.ParliamentPollingHistory == null)
                st.ParliamentPollingHistory = new List<ParliamentPollSummary>();

            ParliamentPollSummary summary = null;
            for (int i = st.ParliamentPollingHistory.Count - 1; i >= 0; i--)
            {
                if (st.ParliamentPollingHistory[i].ParliamentNumber == parliamentNumber)
                {
                    summary = st.ParliamentPollingHistory[i];
                    break;
                }
            }

            if (summary == null)
            {
                summary = new ParliamentPollSummary
                {
                    ParliamentNumber = parliamentNumber,
                    TotalShareByParty = new float[shares.Length]
                };
                st.ParliamentPollingHistory.Add(summary);
            }
            else if (summary.TotalShareByParty == null ||
                summary.TotalShareByParty.Length != shares.Length)
            {
                var resized = new float[shares.Length];
                if (summary.TotalShareByParty != null)
                    Array.Copy(summary.TotalShareByParty, resized,
                        Math.Min(summary.TotalShareByParty.Length, resized.Length));
                summary.TotalShareByParty = resized;
            }

            for (int i = 0; i < shares.Length; i++)
                summary.TotalShareByParty[i] += shares[i];
            summary.SampleCount++;
        }

        private static int SampleRandomCitizens(int maxSamples, float[] tally)
        {
            var cm = Singleton<CitizenManager>.instance;
            var bm = Singleton<BuildingManager>.instance;
            if (cm == null || bm == null) return 0;
            uint bufSize = cm.m_citizens.m_size;
            if (bufSize <= 1) return 0;

            int sampled = 0;
            int tries   = 0;
            int limit   = maxSamples * 8;
            var rng = ElectionEngine.Rng;
            ElectionEngine.VoteScoringContext scoring =
                ElectionEngine.CreateVoteScoringContext();
            while (sampled < maxSamples && tries < limit)
            {
                tries++;
                uint idx = (uint)rng.Next(1, (int)bufSize);
                var c = cm.m_citizens.m_buffer[idx];
                if ((c.m_flags & Citizen.Flags.Created) == 0) continue;
                if ((c.m_flags & Citizen.Flags.DummyTraffic) != 0) continue;
                Grievance _unused;
                int party = ElectionEngine.DecideVote(ref c, bm, out _unused,
                    scoring, rng);
                
                if (party < 0) continue;
                if (party >= tally.Length) continue;
                tally[party] += 1f;
                sampled++;
            }
            return sampled;
        }

        public static void Reset()
        {
            History.Clear();
            LastPolledDay = -1;

            var st = PoliticsState.Instance;
            if (st != null && st.LastResult != null && st.CurrentSupport != null)
            {
                for (int i = 0; i < st.CurrentSupport.Length; i++)
                {
                    if (i < st.LastResult.VoteShareByParty.Length)
                    {
                        st.CurrentSupport[i] = st.LastResult.VoteShareByParty[i];
                    }
                }
            }
        }

        public static void OnPartyAdded()
        {
            int partyCount = PartyCountRef.Value;
            for (int i = 0; i < History.Count; i++)
            {
                var sample = History[i];
                if (sample.ShareByParty == null || sample.ShareByParty.Length == partyCount)
                    continue;

                var resized = new float[partyCount];
                Array.Copy(sample.ShareByParty, resized, Math.Min(sample.ShareByParty.Length, partyCount));
                sample.ShareByParty = resized;
                History[i] = sample;
            }
            LastPolledDay = -1;
            OpinionPollingPanel.OnPartyConfigurationChanged();
        }

        public static void OnPartyRemoved(int removedPartyId)
        {
            int partyCount = PartyCountRef.Value;
            for (int i = 0; i < History.Count; i++)
            {
                var sample = History[i];
                float[] shares = sample.ShareByParty;
                if (shares == null || removedPartyId < 0)
                    continue;

                var resized = new float[partyCount];
                for (int oldId = 0; oldId < shares.Length; oldId++)
                {
                    if (oldId == removedPartyId) continue;
                    int newPartyId = oldId > removedPartyId ? oldId - 1 : oldId;
                    if (newPartyId < resized.Length)
                        resized[newPartyId] = shares[oldId];
                }

                float total = 0f;
                for (int partyId = 0; partyId < resized.Length; partyId++)
                    total += resized[partyId];
                if (total > 0f)
                {
                    for (int partyId = 0; partyId < resized.Length; partyId++)
                        resized[partyId] /= total;
                }

                sample.ShareByParty = resized;
                History[i] = sample;
            }
            LastPolledDay = -1;
            OpinionPollingPanel.OnPartyConfigurationChanged();
        }
    }
}
