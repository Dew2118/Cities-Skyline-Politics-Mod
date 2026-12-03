using System;

namespace PoliticsMod
{
    [Serializable]
    public class CampaignAdInstance
    {
        public int PartyId;
        public int Tier;
        public float Strength;
        public float DaysRemaining;
        public float DurationDays;
        public float RampUpDays;
        public float PeakDays;
        public float DaysSinceAired;
    }

    [Serializable] // Add Serializable attribute for save/load compatibility
    public class ParliamentBillRecord
    {
        public int ParliamentNumber;
        public int Year;
        public int Month;
        public int Day;
        public int DayIndex;
        public string BillName;
        public string VoteType;
        public bool Passed;
        public int YesVotes;
        public int NoVotes;
        public int AbstainVotes;
        public bool HasVoteTally;
        public string[] PartyNames;
        public int[] YesVotesByParty;
        public int[] NoVotesByParty;
        public int[] AbstainVotesByParty;
        public bool HasPartyVoteBreakdown;
        public bool SpeakerTieBreak;
    }

    [Serializable] // Add Serializable attribute
    public class ParliamentPollSummary
    {
        public int ParliamentNumber;
        public int SampleCount;
        public float[] TotalShareByParty;
    }

    [Serializable] // Add Serializable attribute
    public class ParliamentPollPoint
    {
        public int ParliamentNumber;
        public int DayIndex;
        public float[] ShareByParty;
    }

    [Serializable] // Add Serializable attribute
    public class ParliamentTimelineEvent
    {
        public int ParliamentNumber;
        public int DayIndex;
        public int Year;
        public int Month;
        public int Day;
        public string Label;
    }
}
