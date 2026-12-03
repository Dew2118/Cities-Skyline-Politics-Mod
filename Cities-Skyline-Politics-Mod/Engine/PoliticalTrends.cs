using System;
using System.Collections.Generic;
using UnityEngine;

namespace PoliticsMod
{
    public class PoliticalEventEffect
    {
        public int PartyId;
        public float Change;
        public float RampUpDays;
        public float PeakDays;
        public float DeclineDays;
        public float ElapsedDays;
        public bool IsLeaderBounce;
    }

    public static class PoliticalTrends
    {
        private static readonly System.Random _rng = new System.Random();
        private static PoliticsState _rollState;

        // Trends are expressed straight in vote share: 0.01 is one percentage
        // point. The sizes live in TrendSettings.

        public static void Advance(float dayDelta)
        {
            var st = PoliticsState.Instance;
            if (st == null || dayDelta <= 0f) return;

            int partyCount = Config.Parties.Length;
            if (st.PoliticalMomentum == null || st.PoliticalMomentum.Length != partyCount)
            {
                var resized = new float[partyCount];
                if (st.PoliticalMomentum != null)
                    Array.Copy(st.PoliticalMomentum, resized, Math.Min(st.PoliticalMomentum.Length, partyCount));
                st.PoliticalMomentum = resized;
            }

            if (st.PoliticalEventEffects == null)
                st.PoliticalEventEffects = new List<PoliticalEventEffect>();

            for (int i = st.PoliticalEventEffects.Count - 1; i >= 0; i--)
            {
                PoliticalEventEffect effect = st.PoliticalEventEffects[i];
                effect.ElapsedDays += dayDelta;
                if (effect.ElapsedDays >= effect.RampUpDays +
                    effect.PeakDays + effect.DeclineDays)
                    st.PoliticalEventEffects.RemoveAt(i);
            }
            RebuildMomentum(st);

            float termScale = GetTermScale();
            // One roll per in-game day. DaysUntilNextPoliticalEvent counts down
            // to the next roll, so it never needs to exceed one day.
            if (_rollState != st)
            {
                _rollState = st;
                st.DaysUntilNextPoliticalEvent = Mathf.Min(st.DaysUntilNextPoliticalEvent, 1f);
            }
            st.DaysUntilNextPoliticalEvent -= dayDelta;
            while (st.DaysUntilNextPoliticalEvent <= 0f)
            {
                st.DaysUntilNextPoliticalEvent += 1f;
                if (_rng.NextDouble() < TrendSettings.DailyTrendChance)
                    GenerateEvent(st, termScale);
            }
            RebuildMomentum(st);
        }

        /// <summary>Polling trend events for a party, in vote share.</summary>
        public static float GetPollingTrend(int partyId)
        {
            var st = PoliticsState.Instance;
            if (st == null || st.PoliticalMomentum == null || partyId < 0 || partyId >= st.PoliticalMomentum.Length)
                return 0f;
            return Mathf.Clamp(st.PoliticalMomentum[partyId],
                -TrendSettings.MaxTrendPerParty, TrendSettings.MaxTrendPerParty);
        }

        /// <summary>The one conversion from stored fatigue to a vote-share trend, zero or negative.</summary>
        public static float IncumbentFatigueTrend(float fatigue)
        {
            return -Mathf.Max(0f, fatigue) * TrendSettings.IncumbentFatiguePerUnit;
        }

        /// <summary>Incumbent fatigue for a party, in vote share, zero or negative.</summary>
        public static float GetIncumbentFatigueTrend(int partyId)
        {
            var st = PoliticsState.Instance;
            if (st == null || st.IncumbentFatigue == null || partyId < 0 || partyId >= st.IncumbentFatigue.Length)
                return 0f;
            return IncumbentFatigueTrend(st.IncumbentFatigue[partyId]);
        }

        /// <summary>Leader fatigue for a party, in vote share, zero or negative.</summary>
        public static float GetLeaderFatigueTrend(int partyId)
        {
            var st = PoliticsState.Instance;
            PartyCaucus caucus = st != null ? CaucusEngine.GetCaucus(partyId) : null;
            MemberOfParliament leader = caucus != null ? caucus.GetLeader() : null;
            // A mid-charisma leader accrues fatigue at 0.95 / 7.5 per term.
            return leader != null
                ? -Mathf.Clamp01(leader.LeadershipFatigue) * TrendSettings.LeaderFatiguePerTerm /
                    (0.95f / 7.5f)
                : 0f;
        }

        /// <summary>Everything that moves a party's share once votes are counted.</summary>
        public static float GetUniversalTrend(int partyId)
        {
            return GetPollingTrend(partyId) + GetIncumbentFatigueTrend(partyId) +
                GetLeaderFatigueTrend(partyId) + CampaignFinance.GetAdInfluence(partyId);
        }

        /// <summary>
        /// Adds each party's universal trend straight to its share in percentage
        /// points.
        /// </summary>
        public static void ApplyUniversalTrends(float[] shares, int dayIndex)
        {
            var trend = new float[shares != null ? shares.Length : 0];
            for (int p = 0; p < trend.Length; p++)
                trend[p] = GetUniversalTrend(p);
            ApplyTrendDeltas(shares, trend, dayIndex);
        }

        /// <summary>
        /// Moves each party's share by its given trend, in percentage points. A
        /// party that loses hands its points to the others, mostly to
        /// ideologically close ones, with a strong random element that is
        /// re-rolled daily; a party that gains takes its points the same way.
        /// A party can only hand over what it actually has.
        /// </summary>
        public static void ApplyTrendDeltas(float[] shares, float[] trend, int dayIndex)
        {
            int count = shares != null ? shares.Length : 0;
            int partyCount = Config.Parties.Length;
            if (count < 2 || partyCount == 0 || trend == null || trend.Length < count) return;

            var rng = new System.Random(dayIndex * 811 + 17);
            float randomMin = TrendSettings.RedistributionRandomMin;
            float randomMax = TrendSettings.RedistributionRandomMax;
            TrendSettings.Range(ref randomMin, ref randomMax);
            var delta = new float[count];
            var flow = new float[count, count];
            for (int p = 0; p < count; p++)
            {
                delta[p] = Mathf.Clamp(trend[p], -shares[p], TrendSettings.MaxTrendPerParty);

                float weightTotal = 0f;
                for (int q = 0; q < count; q++)
                {
                    if (q == p) continue;
                    float distance = p < partyCount && q < partyCount
                        ? Vector3.Distance(Config.Parties[p].Ideology, Config.Parties[q].Ideology)
                        : 1f;
                    flow[p, q] = (1f / (TrendSettings.RedistributionCloseness + distance)) *
                        Mathf.Lerp(randomMin, randomMax, (float)rng.NextDouble());
                    weightTotal += flow[p, q];
                }
                if (weightTotal > 0f)
                    for (int q = 0; q < count; q++)
                        flow[p, q] /= weightTotal;
            }

            // Losses first: every losing party hands over its points.
            for (int p = 0; p < count; p++)
            {
                if (delta[p] >= 0f) continue;
                float loss = -delta[p];
                for (int q = 0; q < count; q++)
                {
                    if (q != p) shares[q] += loss * flow[p, q];
                }
                shares[p] -= loss;
            }

            // Then gains: a gaining party takes what the others have left, and
            // settles for less if they cannot cover it.
            for (int p = 0; p < count; p++)
            {
                if (delta[p] <= 0f) continue;
                float taken = 0f;
                for (int q = 0; q < count; q++)
                {
                    if (q == p) continue;
                    float take = Mathf.Min(delta[p] * flow[p, q], Mathf.Max(0f, shares[q]));
                    shares[q] -= take;
                    taken += take;
                }
                shares[p] += taken;
            }

            // Shares have to add back up to 100%. Scaling each one on its own in
            // float leaves a rounding residue, so scale all but the largest in
            // double and give the largest what is left over.
            int largest = 0;
            double total = 0d;
            for (int q = 0; q < count; q++)
            {
                shares[q] = Mathf.Max(0f, shares[q]);
                total += shares[q];
                if (shares[q] > shares[largest]) largest = q;
            }
            if (total <= 0d || double.IsNaN(total)) return;

            double remainder = 1d;
            for (int q = 0; q < count; q++)
            {
                if (q == largest) continue;
                shares[q] = (float)(shares[q] / total);
                remainder -= shares[q];
            }
            shares[largest] = (float)Math.Max(0d, remainder);
        }

        /// <summary>
        /// Directly applies a trend shift with smooth ramp-up, peak, and decay curves.
        /// </summary>
        public static void ApplyTrendShift(
            int partyId,
            float amount,
            float rampUpDays = 10f,
            float peakDays = 30f,
            float declineDays = 60f,
            bool isLeaderBounce = false)
        {
            var st = PoliticsState.Instance;
            if (st == null || partyId < 0 || partyId >= Config.Parties.Length) return;
            if (Mathf.Abs(amount) <= 0.001f) return;

            if (st.PoliticalEventEffects == null)
                st.PoliticalEventEffects = new List<PoliticalEventEffect>();

            // A party carries at most one new-leader bounce, because incumbent
            // fatigue now survives leadership changes and cannot limit them.
            if (isLeaderBounce)
                st.PoliticalEventEffects.RemoveAll(effect =>
                    effect != null && effect.PartyId == partyId && effect.IsLeaderBounce);

            float termScale = GetTermScale();

            st.PoliticalEventEffects.Add(new PoliticalEventEffect
            {
                PartyId = partyId,
                Change = amount,
                RampUpDays = Mathf.Max(1f, rampUpDays) * termScale,
                PeakDays = Mathf.Max(1f, peakDays) * termScale,
                DeclineDays = Mathf.Max(1f, declineDays) * termScale,
                ElapsedDays = 0f,
                IsLeaderBounce = isLeaderBounce
            });

            RebuildMomentum(st);
        }

        public static void RestoreLegacyMomentum(PoliticsState st)
        {
            if (st == null) return;
            if (st.PoliticalEventEffects == null)
                st.PoliticalEventEffects = new List<PoliticalEventEffect>();
            if (st.PoliticalEventEffects.Count > 0) return;

            float declineDays = 30f * GetTermScale();
            for (int partyId = 0; st.PoliticalMomentum != null &&
                partyId < st.PoliticalMomentum.Length; partyId++)
            {
                float change = st.PoliticalMomentum[partyId];
                if (Mathf.Abs(change) <= 0.0001f) continue;
                st.PoliticalEventEffects.Add(new PoliticalEventEffect
                {
                    PartyId = partyId,
                    Change = change,
                    DeclineDays = declineDays
                });
            }
            RebuildMomentum(st);
        }

        public static void RestorePoliticalEventEffects(PoliticsState st)
        {
            if (st == null) return;
            if (st.PoliticalEventEffects == null)
                st.PoliticalEventEffects = new List<PoliticalEventEffect>();

            for (int i = st.PoliticalEventEffects.Count - 1; i >= 0; i--)
            {
                PoliticalEventEffect effect = st.PoliticalEventEffects[i];
                float duration = effect != null
                    ? effect.RampUpDays + effect.PeakDays + effect.DeclineDays
                    : 0f;
                if (effect == null || effect.PartyId < 0 ||
                    effect.PartyId >= Config.Parties.Length ||
                    float.IsNaN(effect.Change) || float.IsInfinity(effect.Change) ||
                    effect.RampUpDays < 0f || effect.PeakDays < 0f ||
                    effect.DeclineDays < 0f || effect.ElapsedDays < 0f ||
                    float.IsNaN(effect.ElapsedDays) ||
                    float.IsInfinity(effect.ElapsedDays) ||
                    float.IsNaN(duration) || float.IsInfinity(duration) ||
                    effect.ElapsedDays >= duration)
                    st.PoliticalEventEffects.RemoveAt(i);
            }
            RebuildMomentum(st);
        }

        public static void OnPartyRemoved(int removedPartyId)
        {
            var st = PoliticsState.Instance;
            if (st == null || st.PoliticalEventEffects == null) return;

            for (int i = st.PoliticalEventEffects.Count - 1; i >= 0; i--)
            {
                PoliticalEventEffect effect = st.PoliticalEventEffects[i];
                if (effect.PartyId == removedPartyId)
                    st.PoliticalEventEffects.RemoveAt(i);
                else if (effect.PartyId > removedPartyId)
                    effect.PartyId--;
            }
            RebuildMomentum(st);
        }

        private static void GenerateEvent(PoliticsState st, float termScale)
        {
            int partyCount = Config.Parties.Length;
            if (partyCount == 0) return;

            int eventType = _rng.Next(0, 4);
            int partyId;

            if (eventType == 0)
            {
                partyId = PickGovernmentLeadParty(st, partyCount);
                AddEventEffect(st, partyId, RandomRange(0.025f, 0.075f),
                    RandomRange(10f, 50f) * termScale);
                if (st.CoalitionPartyIds != null)
                {
                    for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
                    {
                        int partnerId = st.CoalitionPartyIds[i];
                        if (partnerId != partyId && partnerId >= 0 && partnerId < partyCount)
                            AddEventEffect(st, partnerId, RandomRange(0.015f, 0.0325f),
                                RandomRange(10f, 50f) * termScale);
                    }
                }
            }
            else if (eventType == 1)
            {
                partyId = _rng.Next(0, partyCount);
                AddEventEffect(st, partyId, -RandomRange(0.01f, 0.03f),
                    RandomRange(3f, 14f) * termScale);
            }
            else if (eventType == 2)
            {
                partyId = _rng.Next(0, partyCount);
                bool backlash = _rng.Next(0, 2) == 0;
                float change = RandomRange(0.03f, 0.13f) * (backlash ? -1f : 1f);
                AddEventEffect(st, partyId, change,
                    RandomRange(30f, 90f) * termScale);
            }
            else
            {
                partyId = _rng.Next(0, partyCount);
                bool setback = _rng.Next(0, 2) == 0;
                float trendMin = TrendSettings.RandomTrendMin;
                float trendMax = TrendSettings.RandomTrendMax;
                TrendSettings.Range(ref trendMin, ref trendMax);
                float change = RandomRange(trendMin, trendMax) *
                    (setback ? -1f : 1f);
                AddEventEffect(st, partyId, change,
                    RandomRange(1f, 365f) * termScale);
            }
        }

        private static int PickGovernmentLeadParty(PoliticsState st, int partyCount)
        {
            if (st.CoalitionPartyIds == null || st.CoalitionPartyIds.Count == 0)
                return _rng.Next(0, partyCount);

            int lead = -1;
            int mostSeats = -1;
            for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
            {
                int partyId = st.CoalitionPartyIds[i];
                if (partyId < 0 || partyId >= partyCount) continue;
                int seats = st.CurrentSeats != null && partyId < st.CurrentSeats.Length ? st.CurrentSeats[partyId] : 0;
                if (seats > mostSeats)
                {
                    lead = partyId;
                    mostSeats = seats;
                }
            }
            return lead >= 0 ? lead : _rng.Next(0, partyCount);
        }

        private static void AddEventEffect(PoliticsState st, int partyId,
            float amount, float durationDays)
        {
            if (partyId < 0 || partyId >= st.PoliticalMomentum.Length ||
                durationDays <= 0f || CountActiveTrends(st) >= TrendSettings.MaxActiveTrends)
                return;

            float sameDirectionMomentum = 0f;
            for (int i = 0; i < st.PoliticalEventEffects.Count; i++)
            {
                PoliticalEventEffect activeEffect = st.PoliticalEventEffects[i];
                if (activeEffect.PartyId != partyId) continue;

                float currentChange = GetCurrentChange(activeEffect);
                if (currentChange * amount > 0f)
                    sameDirectionMomentum += Mathf.Abs(currentChange);
            }

            float remainingCapacity = Mathf.Clamp01(
                1f - sameDirectionMomentum / Mathf.Max(0.01f, TrendSettings.MaxTrendPerParty));
            amount *= remainingCapacity * remainingCapacity;
            if (sameDirectionMomentum > 0f)
                amount *= 0.25f;
            if (Mathf.Abs(amount) <= 0.001f) return;

            float rampUpDays = durationDays * RandomRange(0.15f, 0.4f);
            float peakDays = durationDays * RandomRange(0.1f, 0.25f);
            float declineDays = durationDays - rampUpDays - peakDays;
            st.PoliticalEventEffects.Add(new PoliticalEventEffect
            {
                PartyId = partyId,
                Change = amount,
                RampUpDays = rampUpDays,
                PeakDays = peakDays,
                DeclineDays = declineDays
            });
        }

        private static int CountActiveTrends(PoliticsState st)
        {
            int count = 0;
            for (int i = 0; i < st.PoliticalEventEffects.Count; i++)
            {
                PoliticalEventEffect effect = st.PoliticalEventEffects[i];
                if (effect != null && !effect.IsLeaderBounce)
                    count++;
            }
            return count;
        }

        private static void RebuildMomentum(PoliticsState st)
        {
            if (st.PoliticalMomentum == null)
                st.PoliticalMomentum = new float[Config.Parties.Length];
            Array.Clear(st.PoliticalMomentum, 0, st.PoliticalMomentum.Length);
            if (st.PoliticalEventEffects == null) return;
            for (int i = 0; i < st.PoliticalEventEffects.Count; i++)
            {
                PoliticalEventEffect effect = st.PoliticalEventEffects[i];
                if (effect == null || effect.PartyId < 0 ||
                    effect.PartyId >= st.PoliticalMomentum.Length)
                    continue;
                st.PoliticalMomentum[effect.PartyId] += GetCurrentChange(effect);
            }
            for (int i = 0; i < st.PoliticalMomentum.Length; i++)
                st.PoliticalMomentum[i] = Mathf.Clamp(st.PoliticalMomentum[i],
                    -TrendSettings.MaxTrendPerParty, TrendSettings.MaxTrendPerParty);
        }

        private static float GetCurrentChange(PoliticalEventEffect effect)
        {
            float age = effect.ElapsedDays;
            if (age >= effect.RampUpDays + effect.PeakDays + effect.DeclineDays)
                return 0f;

            if (effect.RampUpDays > 0f && age < effect.RampUpDays)
                return effect.Change * SmoothStep(age / effect.RampUpDays);

            age -= effect.RampUpDays;
            if (age < effect.PeakDays)
                return effect.Change;

            age -= effect.PeakDays;
            float declineProgress = effect.DeclineDays > 0f
                ? Mathf.Clamp01(age / effect.DeclineDays)
                : 1f;
            return effect.Change * (1f - SmoothStep(declineProgress));
        }

        private static float SmoothStep(float value)
        {
            float t = Mathf.Clamp01(value);
            return t * t * (3f - 2f * t);
        }

        private static float GetTermScale()
        {
            return RuntimeConfig.TermLengthDays > 0f
                ? RuntimeConfig.TermLengthDays / 365f
                : 1f;
        }

        private static float RandomRange(float min, float max)
        {
            return min + (float)_rng.NextDouble() * (max - min);
        }
    }
}
