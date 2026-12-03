// ============================================================================
// File: MemberOfParliament.cs
// ============================================================================
using System;
using ColossalFramework;
using UnityEngine;

namespace PoliticsMod
{
    [Serializable]
    public class MemberOfParliament
    {
        public int Id;
        public string FirstName;
        public string LastName;
        public string Name;
        public int PartyId;

        public float EconX;
        public float SocialY;

        public float Discontent;
        public int TermsServed;
        public int WhippedAgainstCount;
        public bool IsLeader;
        public float LeadershipFatigue;
        public float Charisma = -1f; // 0.0 to 1.0 (-1f = uninitialized for legacy saves)
        public int FactionId = 1;
        public MinistryRole MinistryRole;

        // Soft satisfaction modifiers applied by cabinet actions (demotions, promotions, ignored requests)
        // These can be reset dynamically when a new leader is sworn in.
        public float CabinetActionSatisfactionModifier = 0f;

        // Dynamic PM/Leader satisfaction property. It calculates its baseline relative
        // to the CURRENT leader's traits, ensuring no carry-over grudges from ousted PMs!
        // Dynamic PM/Leader satisfaction property. It calculates its baseline relative
        // to the CURRENT leader's traits, ensuring no carry-over grudges from ousted PMs!
        public float PmSatisfaction
        {
            get
            {
                if (IsLeader) return 1.0f; // Leaders are always satisfied with themselves

                MemberOfParliament activeLeader = GetActiveLeader();
                if (activeLeader == null) return 0.75f; // Fallback baseline if leader cannot be resolved

                // 1. Calculate ideological fit (further distance = lower baseline satisfaction)
                float maxDistanceSquared = 8.0f; // Max theoretical distance is dx^2 + dy^2 = 2^2 + 2^2 = 8
                float distanceSquared = IdeologyDistanceSquared(activeLeader);
                float ideologicalFit = Mathf.Clamp01(1f - (distanceSquared / maxDistanceSquared));

                // 2. Faction alignment bonus (+0.15f for same faction, +0.05f baseline leeway for other factions)
                float factionFit = (FactionId == activeLeader.FactionId) ? 0.15f : 0.05f;

                // 3. Position satisfaction contribution (centered around 0.65 baseline)
                float positionBonus = (MinistryRole != MinistryRole.None ? 0.15f : 0f) +
                                      (PositionSatisfaction - 0.65f) * 0.30f;

                // 4. Combine baseline traits with soft modifiers from physical actions
                float finalSatisfaction = (ideologicalFit * 0.60f) + factionFit + positionBonus +
                                          CabinetActionSatisfactionModifier - LeaderGrievancePenalty;

                return Mathf.Clamp01(finalSatisfaction);
            }
            set
            {
                // To maintain compatibility with older code that manually assigns satisfaction values
                // (like cabinet demotions/appointments), we convert absolute assignments into relative modifiers.
                MemberOfParliament activeLeader = GetActiveLeader();
                if (activeLeader == null) return;

                float maxDistanceSquared = 8.0f;
                float distanceSquared = IdeologyDistanceSquared(activeLeader);
                float ideologicalFit = Mathf.Clamp01(1f - (distanceSquared / maxDistanceSquared));
                float factionFit = (FactionId == activeLeader.FactionId) ? 0.15f : 0.05f;
                float positionBonus = (MinistryRole != MinistryRole.None ? 0.15f : 0f) +
                                      (PositionSatisfaction - 0.65f) * 0.30f;

                float baseline = (ideologicalFit * 0.60f) + factionFit + positionBonus -
                                 LeaderGrievancePenalty;
                CabinetActionSatisfactionModifier = value - baseline;
            }
        }

        // What the MP holds against the current leader on top of ideology and
        // their own post: having voted against the party line under the whip,
        // and, in government, their faction getting fewer posts than its share
        // of the party's MPs entitles it to.
        private float LeaderGrievancePenalty
        {
            get
            {
                float penalty = Mathf.Min(0.15f, WhippedAgainstCount * 0.02f);
                var st = PoliticsState.Instance;
                if (st != null && st.Phase == ElectionPhase.Governing &&
                    st.CoalitionPartyIds != null && st.CoalitionPartyIds.Contains(PartyId))
                    penalty += CabinetEngine.GetFactionRepresentationDissatisfaction(PartyId, FactionId) * 0.5f;
                return penalty;
            }
        }

        public float PositionSatisfaction = 0.65f;
        public float CareerFrustration;
        public float PortfolioPressure;
        public float PortfolioAlertThreshold = -1f;
        public int LastPortfolioAlertDay = -1;

        public bool HasMinistryRequest;
        public MinistryRole RequestedMinistryRole;
        public int NextMinistryRequestDay = -1;

        // Tracks the role held when the request was made and how long they've waited
        public MinistryRole MinistryRoleAtRequest = MinistryRole.None;
        public float RequestElapsedDays = 0f;
        public bool RequestOriginInitialized = false;

        public MemberOfParliament() { }

        public MemberOfParliament(int id, string firstName, string lastName, int partyId, float econX, float socialY, bool isLeader = false, float charisma = -1f)
        {
            Id = id;
            FirstName = firstName ?? "";
            LastName = lastName ?? "";
            Name = string.IsNullOrEmpty(FirstName) ? LastName : $"{FirstName} {LastName}".Trim();
            PartyId = partyId;
            EconX = Mathf.Clamp(econX, -1f, 1f);
            SocialY = Mathf.Clamp(socialY, -1f, 1f);
            Discontent = 0f;
            TermsServed = 1;
            WhippedAgainstCount = 0;
            IsLeader = isLeader;
            FactionId = 1;
            MinistryRole = MinistryRole.None;
            CabinetActionSatisfactionModifier = 0f;
            PositionSatisfaction = 0.65f;
            CareerFrustration = 0f;
            PortfolioPressure = 0f;
            PortfolioAlertThreshold = -1f;
            LastPortfolioAlertDay = -1;
            HasMinistryRequest = false;
            RequestedMinistryRole = MinistryRole.None;
            NextMinistryRequestDay = -1;
            MinistryRoleAtRequest = MinistryRole.None;
            RequestElapsedDays = 0f;
            RequestOriginInitialized = false;

            Charisma = charisma;
            EnsureCharisma();
        }

        /// <summary>
        /// Converts CabinetEngine.Roles (ordered highest to lowest) into a numerical prestige score.
        /// MinistryRole.None = 0 (Backbench).
        /// Lowest role in CabinetEngine.Roles = 1, ..., Highest role (index 0) = Roles.Count.
        /// </summary>
        public static int GetRolePrestige(MinistryRole role)
        {
            if (role == MinistryRole.None || CabinetEngine.Roles == null)
                return 0;

            int index = CabinetEngine.Roles.IndexOf(role);
            if (index < 0) return 0;

            // Index 0 is highest prestige (Roles.Count), last index is 1
            return CabinetEngine.Roles.Count - index;
        }

        /// <summary>
        /// Call when an MP initiates a new ministry request (including MinistryRole.None to ask to leave).
        /// </summary>
        public void StartMinistryRequest(MinistryRole requestedRole)
        {
            HasMinistryRequest = true;
            RequestedMinistryRole = requestedRole;
            MinistryRoleAtRequest = MinistryRole;
            RequestElapsedDays = 0f;
            RequestOriginInitialized = true;
        }

        /// <summary>
        /// Clears active request state and resets waiting timers.
        /// </summary>
        public void ClearMinistryRequest()
        {
            HasMinistryRequest = false;
            RequestedMinistryRole = MinistryRole.None;
            MinistryRoleAtRequest = MinistryRole.None;
            RequestElapsedDays = 0f;
            RequestOriginInitialized = false;
        }

        /// <summary>
        /// Ticks daily in CaucusEngine.Advance.
        /// If an MP has waited 1/3 of a full term without their post changing, they accept staying where they are.
        /// </summary>
        public void AdvanceMinistryRequestTimer(float dayDelta, float fullTermDays)
        {
            if (!HasMinistryRequest)
            {
                RequestOriginInitialized = false;
                RequestElapsedDays = 0f;
                return;
            }

            // Auto-latch origin role if CabinetEngine set HasMinistryRequest = true directly
            if (!RequestOriginInitialized)
            {
                MinistryRoleAtRequest = MinistryRole;
                RequestElapsedDays = 0f;
                RequestOriginInitialized = true;
            }

            // If their position already changed outside EvaluateReshuffleOutcome, reset waiting state immediately
            if (MinistryRole != MinistryRoleAtRequest)
            {
                EvaluateReshuffleOutcome(MinistryRoleAtRequest, MinistryRole);
                return;
            }

            RequestElapsedDays += dayDelta;
            float acceptanceCapDays = Mathf.Max(10f, fullTermDays / 3f);

            // Time cap reached (1/3 of full term): MP accepts that the PM is leaving them where they are
            if (RequestElapsedDays >= acceptanceCapDays)
            {
                ClearMinistryRequest();
                PositionSatisfaction = (MinistryRole != MinistryRole.None) ? 0.68f : 0.65f;
                CabinetActionSatisfactionModifier = Mathf.MoveTowards(CabinetActionSatisfactionModifier, 0f, 0.15f);
            }
        }

        /// <summary>
        /// Evaluates an MP's happiness when a cabinet appointment or reshuffle occurs.
        /// Immediately resets any "remained in same post" waiting state the moment their position changes.
        /// </summary>
        public void EvaluateReshuffleOutcome(MinistryRole previousRole, MinistryRole newRole)
        {
            int prevPrestige = GetRolePrestige(previousRole);
            int newPrestige = GetRolePrestige(newRole);
            bool roleChanged = (previousRole != newRole);

            // ====================================================================
            // CASE A: MP HAD AN ACTIVE MINISTRY REQUEST
            // ====================================================================
            if (HasMinistryRequest)
            {
                MinistryRole baselineRole = RequestOriginInitialized ? MinistryRoleAtRequest : previousRole;
                int originPrestige = GetRolePrestige(baselineRole);
                int reqPrestige = GetRolePrestige(RequestedMinistryRole);

                bool askedToLeave = (RequestedMinistryRole == MinistryRole.None);
                bool askedForPromotion = (reqPrestige > originPrestige);
                bool askedForDemotion = (reqPrestige < originPrestige) && !askedToLeave;

                // 1. EXACT MATCH: Got the exact portfolio they wanted (including asking to leave and leaving)
                if (newRole == RequestedMinistryRole)
                {
                    PositionSatisfaction = 1.00f;
                    CabinetActionSatisfactionModifier = 0.22f;
                    CareerFrustration = 0f;
                    ClearMinistryRequest();
                    return;
                }

                // 2. NEGATIVE #1 (Worst): Left out of cabinet when they DID NOT ask to leave
                if (newRole == MinistryRole.None && !askedToLeave && previousRole != MinistryRole.None)
                {
                    PositionSatisfaction = 0.02f;
                    CabinetActionSatisfactionModifier = -0.45f;
                    CareerFrustration = Mathf.Clamp01(CareerFrustration + 0.55f);
                    ClearMinistryRequest(); // Position changed; reset request
                    return;
                }

                // 3. NEGATIVE #2 (2nd Worst): Remained in cabinet when they asked to leave
                if (askedToLeave && newRole != MinistryRole.None)
                {
                    PositionSatisfaction = 0.12f;
                    CabinetActionSatisfactionModifier = -0.32f;
                    CareerFrustration = Mathf.Clamp01(CareerFrustration + 0.40f);

                    // If moved to a different cabinet post instead of released, reset waiting state
                    if (roleChanged)
                    {
                        ClearMinistryRequest();
                    }
                    return;
                }

                // 4. ASKED FOR A HIGHER PORTFOLIO (Promotion)
                if (askedForPromotion)
                {
                    if (newPrestige > originPrestige)
                    {
                        // Got promoted, just not to the exact role they wanted -> Still happy!
                        PositionSatisfaction = 0.82f;
                        CabinetActionSatisfactionModifier = 0.10f;
                        CareerFrustration = Mathf.Max(0f, CareerFrustration - 0.25f);
                        ClearMinistryRequest(); // Position changed; reset waiting state
                        return;
                    }

                    if (newPrestige < originPrestige)
                    {
                        // NEGATIVE #3 (3rd Worst): Got demoted to a lower portfolio when asking for a promotion
                        PositionSatisfaction = 0.22f;
                        CabinetActionSatisfactionModifier = -0.24f;
                        CareerFrustration = Mathf.Clamp01(CareerFrustration + 0.35f);
                        ClearMinistryRequest(); // Position changed; reset waiting state
                        return;
                    }

                    // Remained in same post: annoyed while waiting for the 1/3 term cap
                    PositionSatisfaction = 0.48f;
                    CabinetActionSatisfactionModifier = -0.06f;
                    return;
                }

                // 5. ASKED FOR A LOWER PORTFOLIO (Demotion / Lighter Brief)
                if (askedForDemotion)
                {
                    if (newPrestige > reqPrestige)
                    {
                        // Got a result different from request, but higher than the lower portfolio they asked for -> Positive!
                        PositionSatisfaction = 0.76f;
                        CabinetActionSatisfactionModifier = 0.06f;
                        CareerFrustration = Mathf.Max(0f, CareerFrustration - 0.15f);
                        if (roleChanged)
                            ClearMinistryRequest(); // Position changed; reset waiting state
                        return;
                    }

                    if (newPrestige < reqPrestige)
                    {
                        // NEGATIVE #5 (5th Worst / Least Severe):
                        // Asked for a demotion, but got demoted to a portfolio EVEN LOWER than they asked for
                        PositionSatisfaction = 0.42f;
                        CabinetActionSatisfactionModifier = -0.10f;
                        CareerFrustration = Mathf.Clamp01(CareerFrustration + 0.15f);
                        ClearMinistryRequest(); // Position changed; reset waiting state
                        return;
                    }
                }

                // Any other position change immediately clears the "remained in same post" state
                if (roleChanged)
                {
                    ClearMinistryRequest();
                }
            }

            // ====================================================================
            // CASE B: MP DID NOT ASK FOR ANYTHING
            // ====================================================================
            if (previousRole != MinistryRole.None && newRole == MinistryRole.None)
            {
                // NEGATIVE #1 (Worst): Left out of cabinet when they didn't ask to leave
                PositionSatisfaction = 0.02f;
                CabinetActionSatisfactionModifier = -0.45f;
                CareerFrustration = Mathf.Clamp01(CareerFrustration + 0.55f);
            }
            else if (newPrestige < prevPrestige)
            {
                // NEGATIVE #4 (4th Worst): Got demoted when they didn't ask for anything
                PositionSatisfaction = 0.32f;
                CabinetActionSatisfactionModifier = -0.16f;
                CareerFrustration = Mathf.Clamp01(CareerFrustration + 0.25f);
            }
            else if (newPrestige > prevPrestige)
            {
                // Unsolicited promotion!
                PositionSatisfaction = 0.90f;
                CabinetActionSatisfactionModifier = 0.14f;
                CareerFrustration = 0f;
            }
        }

        public MemberOfParliament GetActiveLeader()
        {
            var st = PoliticsState.Instance;
            if (st == null) return null;

            bool inGovernment = st.Phase == ElectionPhase.Governing &&
                                st.CoalitionPartyIds != null &&
                                st.CoalitionPartyIds.Contains(PartyId);

            if (inGovernment)
            {
                return CabinetEngine.GetPrimeMinister();
            }
            else
            {
                PartyCaucus caucus = CaucusEngine.GetCaucus(PartyId);
                return caucus != null ? caucus.GetLeader() : null;
            }
        }

        public void EnsureCharisma()
        {
            if (Charisma >= 0f && Charisma <= 1f)
                return;

            unchecked
            {
                uint hash = (uint)Id ^ ((uint)PartyId * 0x85ebca6b);
                hash ^= hash >> 13;
                hash *= 0xc2b2ae35;
                hash ^= hash >> 16;
                Charisma = Mathf.Clamp01(0.15f + (hash / (float)uint.MaxValue) * 0.75f);
            }
        }

        public void EnsurePortfolioAlertThreshold()
        {
            if (PortfolioAlertThreshold >= 40f &&
                PortfolioAlertThreshold <= 80f)
                return;

            unchecked
            {
                uint hash = (uint)Id ^ ((uint)PartyId * 0x9e3779b9);
                hash ^= hash >> 16;
                hash *= 0x7feb352d;
                hash ^= hash >> 15;
                hash *= 0x846ca68b;
                hash ^= hash >> 16;
                PortfolioAlertThreshold = 40f +
                    (hash / (float)uint.MaxValue) * 40f;
            }
        }

        public static MemberOfParliament Generate(int id, string firstName, string lastName, int partyId, PartyDef party, bool isLeader, System.Random rng)
        {
            float coreEcon = party != null ? party.Ideology.x : 0f;
            float coreSocial = party != null ? party.Ideology.y : 0f;
            float variance = isLeader ? 0.04f : 0.14f;

            float econOffset = NextGaussian(rng, 0f, variance);
            float socialOffset = NextGaussian(rng, 0f, variance);

            float mpEcon = Mathf.Clamp(coreEcon + econOffset, -1f, 1f);
            float mpSocial = Mathf.Clamp(coreSocial + socialOffset, -1f, 1f);

            float charismaMean = isLeader ? 0.58f : 0.50f;
            float charisma = Mathf.Clamp01(NextGaussian(rng, charismaMean, 0.18f));

            return new MemberOfParliament(id, firstName, lastName, partyId, mpEcon, mpSocial, isLeader, charisma);
        }

        public float IdeologyDistanceSquared(MemberOfParliament other)
        {
            if (other == null) return 4f;
            float dx = EconX - other.EconX;
            float dy = SocialY - other.SocialY;
            return dx * dx + dy * dy;
        }

        private static float NextGaussian(System.Random rng, float mean, float standardDeviation)
        {
            double u1 = 1.0 - rng.NextDouble();
            double u2 = 1.0 - rng.NextDouble();
            double randStdNormal = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
            return (float)(mean + standardDeviation * randStdNormal);
        }
    }
}
