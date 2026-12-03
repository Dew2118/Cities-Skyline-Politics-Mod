// ============================================================================
// File: PartyCaucus.cs
// ============================================================================
using System;
using System.Collections.Generic;
using UnityEngine;

namespace PoliticsMod
{
    [Serializable]
    public class PartyCaucus
    {
        public int PartyId;
        public int LeaderMpId;
        public List<MemberOfParliament> Members = new List<MemberOfParliament>();
        public float ConsecutivePanicDays;
        public float SpillCooldownDays;
        public float FactionMood = 0.75f;
        public float DaysUntilShadowReview;
        public int LeaderTenureMpId = -1;
        public float LeaderTenureDays;

        private static int _nextMpId = 1000;
        private static readonly System.Random _rng = new System.Random();

        #region Name Pool (65 First Names x 65 Last Names = 4,225 Unique Combinations)
        private static readonly string[] FirstNames = new string[]
        {
            "Alexander", "Alice", "Andrew", "Arthur", "Beatrice", "Benjamin", "Catherine", "Charles",
            "Charlotte", "Christopher", "Clara", "Daniel", "David", "Dominic", "Eleanor", "Edward",
            "Elizabeth", "Emily", "Felix", "Fiona", "George", "Grace", "Gregory", "Hannah",
            "Harold", "Henry", "Hugh", "Ian", "Isabella", "James", "Jonathan", "Joseph",
            "Julian", "Katherine", "Lawrence", "Leo", "Lucas", "Marcus", "Margaret", "Martin",
            "Mary", "Michael", "Nathaniel", "Nicholas", "Oliver", "Patrick", "Penelope", "Peter",
            "Philip", "Rachel", "Richard", "Robert", "Robin", "Samuel", "Sarah", "Sebastian",
            "Simon", "Sophia", "Stephen", "Theodore", "Thomas", "Victoria", "Vincent", "William", "Zachary"
        };

        private static readonly string[] LastNames = new string[]
        {
            "Ashford", "Barcroft", "Beaumont", "Blackwood", "Bradley", "Calloway", "Carmichael", "Chambers",
            "Collingwood", "Cromwell", "Danvers", "Davenport", "Ellsworth", "Fairfax", "Falconer", "Finch",
            "Fletcher", "Gallagher", "Garrison", "Gladstone", "Graves", "Hargreaves", "Harrington", "Hawthorne",
            "Holloway", "Huntington", "Ingram", "Kensington", "Lancaster", "Langley", "Livingston", "MacIntyre",
            "Maitland", "Marchmont", "Montgomery", "Morley", "Newbury", "Oakhaven", "Pembroke", "Pennington",
            "Prescott", "Radcliffe", "Ramsey", "Redmond", "Rutherford", "Salisbury", "Sinclair", "Somerset",
            "Stanhope", "Sterling", "Stratford", "Talbot", "Thornfield", "Trevelyan", "Underwood", "Vance",
            "Wakefield", "Waldegrave", "Wellington", "Westwood", "Whitmore", "Willoughby", "Windsor", "Winterbourne", "Woodward"
        };
        #endregion

        public PartyCaucus() { }
        public float LeaderGrievanceScore
        {
            get
            {
                if (Members == null || Members.Count <= 1) return 0f;

                MemberOfParliament leader = GetLeader();
                if (leader == null) return 0f;

                float accumulatedGrievance = 0f;
                int evaluableMembers = 0;

                for (int i = 0; i < Members.Count; i++)
                {
                    var mp = Members[i];
                    if (mp == null || mp.IsLeader) continue;

                    // Ideological drift between this backbencher and the leader
                    float divergence = mp.IdeologyDistanceSquared(leader);

                    // Whipped votes penalty (each vote against their platform accumulates friction)
                    float whipGrievance = Mathf.Clamp01(mp.WhippedAgainstCount * 0.05f);

                    // Combine them (60% ideology divergence, 40% whip friction)
                    float mpGrievance = (divergence * 0.60f) + (whipGrievance * 0.40f);
                    accumulatedGrievance += Mathf.Clamp01(mpGrievance);
                    evaluableMembers++;
                }

                return evaluableMembers > 0 ? (accumulatedGrievance / evaluableMembers) : 0f;
            }
        }
        public PartyCaucus(int partyId, int seats)
        {
            PartyId = partyId;
            ConsecutivePanicDays = 0f;
            SpillCooldownDays = 0f;
            DaysUntilShadowReview = 20f + (float)_rng.NextDouble() * 20f;
            SynchronizeSeats(seats);
        }

        public MemberOfParliament GetLeader()
        {
            if (Members == null || Members.Count == 0)
            {
                LeaderMpId = -1;
                return null;
            }

            for (int i = 0; i < Members.Count; i++)
            {
                if (Members[i] != null && Members[i].IsLeader)
                {
                    LeaderMpId = Members[i].Id;
                    return Members[i];
                }
            }

            Members[0].IsLeader = true;
            Members[0].Discontent = 0f;
            LeaderMpId = Members[0].Id;
            return Members[0];
        }

        public MemberOfParliament GetChallenger()
        {
            if (Members == null || Members.Count <= 1) return null;

            MemberOfParliament currentLeader = GetLeader();
            MemberOfParliament bestChallenger = null;
            float highestAmbition = -1f;

            for (int i = 0; i < Members.Count; i++)
            {
                var mp = Members[i];
                if (mp == null || mp == currentLeader ||
                    !IsFactionPowerbroker(mp)) continue;

                float whipFactor = Mathf.Clamp01(mp.WhippedAgainstCount * 0.05f);
                float divergenceFactor = currentLeader != null ? Mathf.Clamp01(mp.IdeologyDistanceSquared(currentLeader) * 0.5f) : 0f;
                float positionFrustration = Mathf.Clamp01(
                    (1f - mp.PositionSatisfaction) * 0.65f +
                    mp.CareerFrustration * 0.35f);
                float leaderFatigue = currentLeader != null
                    ? currentLeader.LeadershipFatigue
                    : 0f;
                float factionChallenge = currentLeader != null &&
                    mp.FactionId != currentLeader.FactionId ? 0.15f : 0f;
                float ambitionScore = mp.Discontent * 0.40f +
                    whipFactor * 0.15f + divergenceFactor * 0.15f +
                    positionFrustration * 0.20f +
                    leaderFatigue * 0.10f + factionChallenge;

                if (ambitionScore > highestAmbition)
                {
                    highestAmbition = ambitionScore;
                    bestChallenger = mp;
                }
            }

            return bestChallenger;
        }

        public bool IsFactionPowerbroker(MemberOfParliament mp)
        {
            if (mp == null || Members == null ||
                !Members.Contains(mp))
                return false;

            return GetFactionLeader(mp.FactionId) == mp;
        }

        public static void GenerateUniqueName(out string firstName, out string lastName, System.Random rng)
        {
            var st = PoliticsState.Instance;
            var activeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (st != null && st.Caucuses != null)
            {
                for (int c = 0; c < st.Caucuses.Count; c++)
                {
                    var caucus = st.Caucuses[c];
                    if (caucus?.Members == null) continue;

                    for (int m = 0; m < caucus.Members.Count; m++)
                    {
                        var mp = caucus.Members[m];
                        if (mp != null && !string.IsNullOrEmpty(mp.Name))
                        {
                            activeNames.Add(mp.Name);
                        }
                    }
                }
            }

            for (int attempt = 0; attempt < 150; attempt++)
            {
                firstName = FirstNames[rng.Next(FirstNames.Length)];
                lastName = LastNames[rng.Next(LastNames.Length)];
                string candidate = $"{firstName} {lastName}";

                if (!activeNames.Contains(candidate)) return;
            }

            firstName = FirstNames[rng.Next(FirstNames.Length)];
            lastName = LastNames[rng.Next(LastNames.Length)] + " II";
        }

        public void SynchronizeSeats(int targetSeats)
        {
            if (Members == null) Members = new List<MemberOfParliament>();

            if (targetSeats <= 0)
            {
                Members.Clear();
                LeaderMpId = -1;
                ConsecutivePanicDays = 0f;
                return;
            }

            PartyDef party = (Config.Parties != null && PartyId >= 0 && PartyId < Config.Parties.Length)
                ? Config.Parties[PartyId]
                : null;

            if (Members.Count < targetSeats)
                EnsureNextMpId();

            while (Members.Count < targetSeats)
            {
                bool isFirst = Members.Count == 0;
                int id = ++_nextMpId;
                string firstName, lastName;

                GenerateUniqueName(out firstName, out lastName, _rng);

                MemberOfParliament newMp = party != null
                    ? MemberOfParliament.Generate(id, firstName, lastName, PartyId, party, isFirst, _rng)
                    : new MemberOfParliament(id, firstName, lastName, PartyId, 0f, 0f, isFirst);

                newMp.EnsurePortfolioAlertThreshold();
                Members.Add(newMp);
            }

            if (Members.Count > targetSeats)
            {
                var leader = GetLeader();
                var nonLeaders = new List<MemberOfParliament>();
                for (int i = 0; i < Members.Count; i++)
                {
                    if (Members[i] != leader) nonLeaders.Add(Members[i]);
                }

                nonLeaders.Sort((a, b) => b.Discontent.CompareTo(a.Discontent));

                Members.Clear();
                if (leader != null) Members.Add(leader);

                int remainingNeeded = targetSeats - Members.Count;
                for (int i = 0; i < remainingNeeded && i < nonLeaders.Count; i++)
                {
                    Members.Add(nonLeaders[i]);
                }
            }

            GetLeader();
            EnsureMemberNames();
            AssignFactionIds();
        }

        private void EnsureNextMpId()
        {
            int highestId = _nextMpId;
            var caucuses = PoliticsState.Instance?.Caucuses;
            if (caucuses != null)
            {
                for (int c = 0; c < caucuses.Count; c++)
                {
                    PartyCaucus caucus = caucuses[c];
                    if (caucus?.Members == null) continue;
                    for (int m = 0; m < caucus.Members.Count; m++)
                        if (caucus.Members[m] != null &&
                            caucus.Members[m].Id > highestId)
                            highestId = caucus.Members[m].Id;
                }
            }

            if (Members != null)
            {
                for (int m = 0; m < Members.Count; m++)
                    if (Members[m] != null && Members[m].Id > highestId)
                        highestId = Members[m].Id;
            }
            _nextMpId = highestId;
        }

        public void EnsureMemberNames()
        {
            if (Members == null) return;
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Members.Count; i++)
            {
                var mp = Members[i];
                if (mp == null) continue;
                mp.EnsurePortfolioAlertThreshold();

                string existingName = (mp.Name ?? "").Trim();
                bool placeholder = existingName.Length == 0 ||
                    existingName.IndexOf(" MP - ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    existingName.IndexOf(" MP-", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    existingName.StartsWith("MP ", StringComparison.OrdinalIgnoreCase);
                if (!placeholder && !usedNames.Contains(existingName))
                {
                    if (string.IsNullOrEmpty(mp.FirstName) || string.IsNullOrEmpty(mp.LastName))
                    {
                        int split = existingName.IndexOf(' ');
                        if (split > 0)
                        {
                            mp.FirstName = existingName.Substring(0, split);
                            mp.LastName = existingName.Substring(split + 1);
                        }
                        else
                        {
                            mp.FirstName = existingName;
                            mp.LastName = "Member";
                        }
                    }
                    mp.Name = existingName;
                    usedNames.Add(existingName);
                    continue;
                }

                string firstName;
                string lastName;
                GenerateUniqueName(out firstName, out lastName, _rng);
                mp.FirstName = firstName;
                mp.LastName = lastName;
                mp.Name = firstName + " " + lastName;
                usedNames.Add(mp.Name);
            }
        }

        public void AssignFactionIds()
        {
            PartyDef party = Config.Parties != null && PartyId >= 0 &&
                PartyId < Config.Parties.Length ? Config.Parties[PartyId] : null;
            float partyEconomicCenter = party != null ? party.Ideology.x : 0f;
            if (Members == null) return;

            for (int i = 0; i < Members.Count; i++)
            {
                var mp = Members[i];
                if (mp == null) continue;
                float economicDifference = mp.EconX - partyEconomicCenter;
                mp.FactionId = economicDifference < -0.10f ? 0 :
                    economicDifference > 0.10f ? 2 : 1;
            }
        }

        public MemberOfParliament GetFactionLeader(int factionId)
        {
            if (Members == null) return null;
            MemberOfParliament leader = null;
            float highestInfluence = float.MinValue;
            for (int i = 0; i < Members.Count; i++)
            {
                var mp = Members[i];
                if (mp == null || mp.FactionId != factionId) continue;
                float influence = mp.TermsServed * 0.025f +
                    mp.WhippedAgainstCount * 0.01f +
                    mp.Discontent * 0.15f +
                    mp.CareerFrustration * 0.10f +
                    (mp.MinistryRole != MinistryRole.None ? 0.10f : 0f) +
                    (1f - mp.PositionSatisfaction) * 0.05f +
                    (mp.IsLeader ? 0.1f : 0f);
                if (influence > highestInfluence)
                {
                    highestInfluence = influence;
                    leader = mp;
                }
            }
            return leader;
        }

        public float GetRebelRatio()
        {
            if (Members == null || Members.Count == 0) return 0f;

            int rebels = 0;
            for (int i = 0; i < Members.Count; i++)
            {
                if (Members[i] != null && Members[i].Discontent >= 0.55f) rebels++;
            }
            return (float)rebels / Members.Count;
        }

        public float GetAverageDiscontent()
        {
            if (Members == null || Members.Count == 0) return 0f;

            float total = 0f;
            for (int i = 0; i < Members.Count; i++)
            {
                if (Members[i] != null) total += Members[i].Discontent;
            }
            return total / Members.Count;
        }
    }
}
