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


    /// <summary>Per-election results record.</summary>
    public class ElectionResult : IDataContainer
    {
        public int Year;
        public int Month;
        public int Day;
        public bool IsSnapElection;
        public SnapElectionCause SnapElectionCause;
        public int[] SeatsByParty = new int[Config.PartyCount()];
        public float[] VoteShareByParty = new float[Config.PartyCount()];
        public float Turnout;
        public List<int> CoalitionPartyIds = new List<int>();
        public int[] ApprovalByParty = new int[Config.PartyCount()]; // 0..100
        public int PreviousParliamentDays;
        public List<int> PreviousCoalitionPartyIds = new List<int>();
        public int PollingDaysBeforeElection = -1;
        public float[] PreElectionPollByParty = new float[0];
        public string[] PartyShortNames = new string[0];
        public string[] PartyFullNames = new string[0];
        public uint[] PartyColors = new uint[0];
        public string PrimeMinisterName;

        // v5: per-grievance vote tallies. Index = (int)Grievance.
        // Grievance.None captures "pure ideology" votes.
        public int[] VotesByGrievance = new int[11];

        // v6: demographic cross-tabs - votes by (bucket, party).
        // Age buckets: 0=Young, 1=Adult, 2=Senior (children/teens don't vote).
        public int[,] VotesByAgeParty;
        // Education: 0=Uneducated, 1=Educated, 2=WellEducated, 3=HighlyEducated.
        public int[,] VotesByEduParty;
        // Wealth: 0=Low, 1=Medium, 2=High.
        public int[,] VotesByWealthParty;

        // v51: stage 2 of the count. Stage1VoteShareByParty is what the raw count
        // gave before universal trends were applied. FinalVotesByGrievance is the
        // "why people voted" tally scaled to the actual result. The cause arrays
        // hold the votes that stage 2 moved, in ElectionEngine's trend-cause order.
        public float[] Stage1VoteShareByParty;
        public int[] FinalVotesByGrievance;
        public float[] TrendVotesLostByCause;
        public float[] TrendVotesGainedByCause;

        public void Serialize(DataSerializer s)
        {
            s.WriteInt32(Year);
            s.WriteInt32(Month);
            s.WriteInt32(SeatsByParty.Length);
            for (int i = 0; i < SeatsByParty.Length; i++) s.WriteInt32(SeatsByParty[i]);
            for (int i = 0; i < VoteShareByParty.Length; i++) s.WriteFloat(VoteShareByParty[i]);
            s.WriteFloat(Turnout);
            s.WriteInt32(CoalitionPartyIds.Count);
            foreach (var id in CoalitionPartyIds) s.WriteInt32(id);
            for (int i = 0; i < ApprovalByParty.Length; i++) s.WriteInt32(ApprovalByParty[i]);
            // v5 tail
            s.WriteInt32(VotesByGrievance.Length);
            for (int i = 0; i < VotesByGrievance.Length; i++) s.WriteInt32(VotesByGrievance[i]);

            // v6: demographic cross-tabs (age × party, edu × party, wealth × party).
            // Written as (bucketCount, partyCount, flattened ints).
            WriteMatrix(s, VotesByAgeParty,    3);
            WriteMatrix(s, VotesByEduParty,    4);
            WriteMatrix(s, VotesByWealthParty, 3);

            if (s.version >= 17)
            {
                s.WriteInt32(Day);
                s.WriteBool(IsSnapElection);
                s.WriteInt32(PreviousParliamentDays);
                s.WriteInt32(PreviousCoalitionPartyIds != null ? PreviousCoalitionPartyIds.Count : 0);
                if (PreviousCoalitionPartyIds != null)
                    foreach (var id in PreviousCoalitionPartyIds) s.WriteInt32(id);
                s.WriteInt32(PollingDaysBeforeElection);
                WriteFloatArray(s, PreElectionPollByParty);
                s.WriteUniqueStringArray(PartyShortNames ?? new string[0]);
                s.WriteUniqueStringArray(PartyFullNames ?? new string[0]);
                s.WriteInt32(PartyColors != null ? PartyColors.Length : 0);
                if (PartyColors != null)
                    for (int i = 0; i < PartyColors.Length; i++) s.WriteUInt32(PartyColors[i]);
            }
            if (s.version >= 20)
                s.WriteInt32((int)SnapElectionCause);
            if (s.version >= 41)
                s.WriteUniqueStringArray(new[] { PrimeMinisterName ?? "" });
            if (s.version >= 51)
            {
                WriteFloatArray(s, Stage1VoteShareByParty);
                WriteIntArray(s, FinalVotesByGrievance);
                WriteFloatArray(s, TrendVotesLostByCause);
                WriteFloatArray(s, TrendVotesGainedByCause);
            }
        }

        private static void WriteIntArray(DataSerializer s, int[] values)
        {
            int length = values != null ? values.Length : 0;
            s.WriteInt32(length);
            for (int i = 0; i < length; i++) s.WriteInt32(values[i]);
        }

        private static int[] ReadIntArray(DataSerializer s)
        {
            int length = s.ReadInt32();
            var values = new int[length];
            for (int i = 0; i < length; i++) values[i] = s.ReadInt32();
            return values;
        }

        private static void WriteFloatArray(DataSerializer s, float[] values)
        {
            int length = values != null ? values.Length : 0;
            s.WriteInt32(length);
            for (int i = 0; i < length; i++) s.WriteFloat(values[i]);
        }

        private static float[] ReadFloatArray(DataSerializer s)
        {
            int length = s.ReadInt32();
            var values = new float[length];
            for (int i = 0; i < length; i++) values[i] = s.ReadFloat();
            return values;
        }

        private static void WriteMatrix(DataSerializer s, int[,] m, int fallbackBuckets)
        {
            int rows = m != null ? m.GetLength(0) : fallbackBuckets;
            int cols = m != null ? m.GetLength(1) : 0;
            s.WriteInt32(rows);
            s.WriteInt32(cols);
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                    s.WriteInt32(m[r, c]);
        }

        private static int[,] ReadMatrix(DataSerializer s)
        {
            int rows = s.ReadInt32();
            int cols = s.ReadInt32();
            var m = new int[rows, cols];
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                    m[r, c] = s.ReadInt32();
            return m;
        }

        public void Deserialize(DataSerializer s)
        {
            Year  = s.ReadInt32();
            Month = s.ReadInt32();
            int n = s.ReadInt32();
            SeatsByParty     = new int[n];
            VoteShareByParty = new float[n];
            ApprovalByParty  = new int[n];
            for (int i = 0; i < n; i++) SeatsByParty[i]     = s.ReadInt32();
            for (int i = 0; i < n; i++) VoteShareByParty[i] = s.ReadFloat();
            Turnout = s.ReadFloat();
            int c = s.ReadInt32();
            CoalitionPartyIds = new List<int>(c);
            for (int i = 0; i < c; i++) CoalitionPartyIds.Add(s.ReadInt32());
            for (int i = 0; i < n; i++) ApprovalByParty[i]  = s.ReadInt32();
            // v5 tail (optional - old saves don't have it)
            if (s.version >= 5)
            {
                int gn = s.ReadInt32();
                VotesByGrievance = new int[gn];
                for (int i = 0; i < gn; i++) VotesByGrievance[i] = s.ReadInt32();
            }
            else
            {
                VotesByGrievance = new int[11];
            }

            // v6 tail - demographic cross-tabs
            if (s.version >= 6)
            {
                VotesByAgeParty    = ReadMatrix(s);
                VotesByEduParty    = ReadMatrix(s);
                VotesByWealthParty = ReadMatrix(s);
            }

            if (s.version >= 17)
            {
                Day = s.ReadInt32();
                IsSnapElection = s.ReadBool();
                PreviousParliamentDays = s.ReadInt32();
                int previousCoalitionCount = s.ReadInt32();
                PreviousCoalitionPartyIds = new List<int>(previousCoalitionCount);
                for (int i = 0; i < previousCoalitionCount; i++)
                    PreviousCoalitionPartyIds.Add(s.ReadInt32());
                PollingDaysBeforeElection = s.ReadInt32();
                PreElectionPollByParty = ReadFloatArray(s);
                PartyShortNames = s.ReadUniqueStringArray();
                PartyFullNames = s.ReadUniqueStringArray();
                int colorCount = s.ReadInt32();
                PartyColors = new uint[colorCount];
                for (int i = 0; i < colorCount; i++) PartyColors[i] = s.ReadUInt32();
            }
            if (s.version >= 20)
                SnapElectionCause = (SnapElectionCause)s.ReadInt32();
            else
                SnapElectionCause = SnapElectionCause.None;
            PrimeMinisterName = s.version >= 41
                ? ReadPrimeMinisterName(s)
                : null;
            if (s.version >= 51)
            {
                Stage1VoteShareByParty = ReadFloatArray(s);
                FinalVotesByGrievance = ReadIntArray(s);
                TrendVotesLostByCause = ReadFloatArray(s);
                TrendVotesGainedByCause = ReadFloatArray(s);
            }
        }

        private static string ReadPrimeMinisterName(DataSerializer s)
        {
            string[] name = s.ReadUniqueStringArray();
            return name != null && name.Length > 0 ? name[0] : null;
        }

        public void AfterDeserialize(DataSerializer s) { }
    }
}
