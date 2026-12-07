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


    public static class RuntimeConfig
    {
        public static float TermLengthDays         = Config.DefaultTermLengthDays;
        public static float CampaignLengthDays     = Config.DefaultCampaignLengthDays;
        public static float ReElectionCooldownDays = Config.DefaultReElectionCooldownDays;

        // How strongly a sustained budget deficit nudges voters toward the
        // economic right. 1.0 = vanilla curve; 0 = feature disabled;
        // 2.0 = twice as sensitive. See ElectionEngine.DeficitPressure.
        public static float DeficitPressureMultiplier = 1.0f;
        public const float MinDeficitMult = 0f;
        public const float MaxDeficitMult = 3f;

        // Probability (0..1) that a HAPPY voter (happiness >= 60) hands
        // their vote to a random coalition party instead of their best-
        // ideology-fit. 0 = incumbency has no effect. 0.05 = default
        // (1 in 20 happy voters); 0.06 = maximum, so a change of government
        // only ever bounces the new government by a few points.
        public static float IncumbencyBonus = 0.05f;
        public const float MinIncumbency = 0f;
        public const float MaxIncumbency = 0.06f;

        // Hotkey that toggles the main Politics panel.
        // RequireCtrl = true means the user must hold Ctrl + key.
        public static KeyCode TogglePanelKey = Config.DefaultTogglePanelKey;
        public static bool    TogglePanelRequireCtrl = true;

        // Info-view overlay legend position (top-left corner, screen pixels).
        // The legend is draggable by its right-edge dotted handle; the final
        // position is persisted to ModSettings XML so it survives restarts.
        public static float OverlayLegendX = 15f;
        public static float OverlayLegendY = 115f;

        // "Politics: <mode>" info-view button position (top-left, screen px).
        // -1f means "never been placed" - the button falls back to its auto
        // anchor (top-right) on first launch, then this value tracks the
        // last user-dragged position.
        public static float InfoButtonX = -1f;
        public static float InfoButtonY = -1f;

        // Capital-program tracker position in screen pixels. Negative values
        // mean the tracker should use its default top-right position.
        public static float InfraTrackerX = -1f;
        public static float InfraTrackerY = -1f;

        // Locked UI language. Empty string = follow the game language
        // (Auto). Any other value must be a registered catalog code
        // ("en", "zh", "ja", "pt", "ru"). Edited via the mod settings UI
        // and persisted in the XML.
        public static string LanguageOverride = "";

        // Hard bounds so sliders stay sane. Change only if you need longer/shorter.
        public const float MinTerm     = 7f;    public const float MaxTerm     = 1825f; // 1 week .. 5 years
        public const float MinCampaign = 1f;    public const float MaxCampaign = 180f;  // 1 day .. 6 months
        public const float MinCooldown = 0f;    public const float MaxCooldown = 90f;   // 0 .. 3 months

        public static void ClampAll()
        {
            TermLengthDays         = Mathf.Clamp(TermLengthDays,         MinTerm,     MaxTerm);
            CampaignLengthDays     = Mathf.Clamp(CampaignLengthDays,     MinCampaign, MaxCampaign);
            ReElectionCooldownDays = Mathf.Clamp(ReElectionCooldownDays, MinCooldown, MaxCooldown);
            DeficitPressureMultiplier = Mathf.Clamp(DeficitPressureMultiplier, MinDeficitMult, MaxDeficitMult);
            IncumbencyBonus           = Mathf.Clamp(IncumbencyBonus,           MinIncumbency,  MaxIncumbency);
            // Campaign can't exceed term length
            if (CampaignLengthDays > TermLengthDays * 0.9f)
                CampaignLengthDays = TermLengthDays * 0.9f;
        }
    }

    // ========================================================================
    //  TREND SETTINGS - the numbers behind universal trends, fatigue and
    //  leadership changes. Editable on the Voter Traits panel and persisted
    //  in the savegame. Amounts are vote share: 0.01 is one percentage point.
    // ========================================================================
    public static class TrendSettings
    {
        // Fatigue. IncumbentFatiguePerUnit is what one unit of stored fatigue
        // costs; a government builds 1.0 unit per FatigueLoadTerms terms. The
        // panel edits it as points per term. FatigueHealPerTerm is the share of
        // one full load that an opposition party recovers per term.
        // LeaderFatiguePerTerm is the cost for a mid-charisma leader after one
        // full term.
        public const float FatigueLoadTerms = 2.5f;
        public static float IncumbentFatiguePerUnit;
        public static float FatigueHealPerTerm;
        public static float LeaderFatiguePerTerm;

        // Random polling trends
        public static float RandomTrendMin;
        public static float RandomTrendMax;
        public static float DailyTrendChance;
        public static int MaxActiveTrends;
        public static float MaxTrendPerParty;

        // How points move between parties: weight = closeness x random factor
        public static float RedistributionRandomMin;
        public static float RedistributionRandomMax;
        public static float RedistributionCloseness;

        // Ads
        public static float AdImpactMin;
        public static float AdImpactMax;

        // Leadership change
        public static float ForcedOutFatigueMultiplier;
        public static float ResignedFatigueMultiplier;
        public static float PartnerForcedOutFatigueMultiplier;
        public static float PartnerResignedFatigueMultiplier;
        public static float ForcedOutPmBounceMin;
        public static float ForcedOutPmBounceMax;
        public static float ResignedPmBounceMin;
        public static float ResignedPmBounceMax;
        public static float OtherBounceMin;
        public static float OtherBounceMax;
        public static float PmBounceFloor;
        public static int PmChangesToFloor;
        public static float BounceCharismaMin;
        public static float BounceCharismaMax;
        public static float FailedSpillMin;
        public static float FailedSpillMax;

        // AI parties that have nothing to gain from advertising save their money
        public static float AiStockpileChance;
        public static float HopelessGapStart;
        public static float HopelessGapFull;
        public static float ComfortLeadStart;
        public static float ComfortLeadFull;
        public static float NoMajorityShare;
        public static float SafeMajorityShare;

        public const int SettingCount = 36;

        static TrendSettings()
        {
            ResetToDefaults();
        }

        public static void ResetToDefaults()
        {
            IncumbentFatiguePerUnit = 0.12f;
            FatigueHealPerTerm = 0.40f;
            LeaderFatiguePerTerm = 0.05f;
            RandomTrendMin = 0.01f;
            RandomTrendMax = 0.20f;
            DailyTrendChance = 0.10f;
            MaxActiveTrends = 10;
            MaxTrendPerParty = 0.40f;
            RedistributionRandomMin = 0.5f;
            RedistributionRandomMax = 1.5f;
            RedistributionCloseness = 0.25f;
            AdImpactMin = 0.01f;
            AdImpactMax = 0.20f;
            ForcedOutFatigueMultiplier = 1.50f;
            ResignedFatigueMultiplier = 1.40f;
            PartnerForcedOutFatigueMultiplier = 1.25f;
            PartnerResignedFatigueMultiplier = 1.20f;
            ForcedOutPmBounceMin = 0.05f;
            ForcedOutPmBounceMax = 0.30f;
            ResignedPmBounceMin = 0f;
            ResignedPmBounceMax = 0.05f;
            OtherBounceMin = 0.01f;
            OtherBounceMax = 0.15f;
            PmBounceFloor = 0.05f;
            PmChangesToFloor = 3;
            BounceCharismaMin = 0.8f;
            BounceCharismaMax = 1.2f;
            FailedSpillMin = 0f;
            FailedSpillMax = 0.03f;
            AiStockpileChance = 0.80f;
            HopelessGapStart = 0.10f;
            HopelessGapFull = 0.25f;
            ComfortLeadStart = 0.05f;
            ComfortLeadFull = 0.10f;
            NoMajorityShare = 0.42f;
            SafeMajorityShare = 0.55f;
        }

        public static float[] Export()
        {
            return new float[]
            {
                IncumbentFatiguePerUnit, LeaderFatiguePerTerm,
                RandomTrendMin, RandomTrendMax, DailyTrendChance, MaxActiveTrends, MaxTrendPerParty,
                RedistributionRandomMin, RedistributionRandomMax, RedistributionCloseness,
                AdImpactMin, AdImpactMax,
                ForcedOutFatigueMultiplier, ResignedFatigueMultiplier,
                ForcedOutPmBounceMin, ForcedOutPmBounceMax,
                ResignedPmBounceMin, ResignedPmBounceMax,
                OtherBounceMin, OtherBounceMax,
                PmBounceFloor, PmChangesToFloor,
                BounceCharismaMin, BounceCharismaMax,
                FailedSpillMin, FailedSpillMax,
                AiStockpileChance, HopelessGapStart, HopelessGapFull,
                ComfortLeadStart, ComfortLeadFull, NoMajorityShare, SafeMajorityShare,
                PartnerForcedOutFatigueMultiplier, PartnerResignedFatigueMultiplier,
                FatigueHealPerTerm
            };
        }

        /// <summary>
        /// Loads saved values, or restores the defaults when there are none
        /// (a save from before the settings existed).
        /// </summary>
        public static void Import(float[] values)
        {
            ResetToDefaults();
            // Saves from before a setting existed carry fewer values.
            if (values == null || values.Length < 26) return;
            int count = Mathf.Min(values.Length, SettingCount);

            IncumbentFatiguePerUnit = values[0];
            LeaderFatiguePerTerm = values[1];
            RandomTrendMin = values[2];
            RandomTrendMax = values[3];
            DailyTrendChance = values[4];
            MaxActiveTrends = (int)values[5];
            MaxTrendPerParty = values[6];
            RedistributionRandomMin = values[7];
            RedistributionRandomMax = values[8];
            RedistributionCloseness = values[9];
            AdImpactMin = values[10];
            AdImpactMax = values[11];
            ForcedOutFatigueMultiplier = values[12];
            ResignedFatigueMultiplier = values[13];
            ForcedOutPmBounceMin = values[14];
            ForcedOutPmBounceMax = values[15];
            ResignedPmBounceMin = values[16];
            ResignedPmBounceMax = values[17];
            OtherBounceMin = values[18];
            OtherBounceMax = values[19];
            PmBounceFloor = values[20];
            PmChangesToFloor = (int)values[21];
            BounceCharismaMin = values[22];
            BounceCharismaMax = values[23];
            FailedSpillMin = values[24];
            FailedSpillMax = values[25];
            if (count > 26) AiStockpileChance = values[26];
            if (count > 27) HopelessGapStart = values[27];
            if (count > 28) HopelessGapFull = values[28];
            if (count > 29) ComfortLeadStart = values[29];
            if (count > 30) ComfortLeadFull = values[30];
            if (count > 31) NoMajorityShare = values[31];
            if (count > 32) SafeMajorityShare = values[32];
            PartnerForcedOutFatigueMultiplier = count > 33
                ? values[33]
                : 1f + (ForcedOutFatigueMultiplier - 1f) * 0.5f;
            PartnerResignedFatigueMultiplier = count > 34
                ? values[34]
                : 1f + (ResignedFatigueMultiplier - 1f) * 0.5f;
            if (count > 35) FatigueHealPerTerm = values[35];
            Clamp();
        }

        public static void Clamp()
        {
            IncumbentFatiguePerUnit = NonNegative(IncumbentFatiguePerUnit);
            FatigueHealPerTerm = NonNegative(FatigueHealPerTerm);
            LeaderFatiguePerTerm = NonNegative(LeaderFatiguePerTerm);
            Range(ref RandomTrendMin, ref RandomTrendMax);
            DailyTrendChance = Mathf.Clamp01(DailyTrendChance);
            MaxActiveTrends = Mathf.Clamp(MaxActiveTrends, 0, 100);
            MaxTrendPerParty = NonNegative(MaxTrendPerParty);
            Range(ref RedistributionRandomMin, ref RedistributionRandomMax);
            RedistributionCloseness = Mathf.Max(0.01f, NonNegative(RedistributionCloseness));
            Range(ref AdImpactMin, ref AdImpactMax);
            ForcedOutFatigueMultiplier = NonNegative(ForcedOutFatigueMultiplier);
            ResignedFatigueMultiplier = NonNegative(ResignedFatigueMultiplier);
            PartnerForcedOutFatigueMultiplier = NonNegative(PartnerForcedOutFatigueMultiplier);
            PartnerResignedFatigueMultiplier = NonNegative(PartnerResignedFatigueMultiplier);
            Range(ref ForcedOutPmBounceMin, ref ForcedOutPmBounceMax);
            Range(ref ResignedPmBounceMin, ref ResignedPmBounceMax);
            Range(ref OtherBounceMin, ref OtherBounceMax);
            PmBounceFloor = NonNegative(PmBounceFloor);
            PmChangesToFloor = Mathf.Clamp(PmChangesToFloor, 0, 20);
            Range(ref BounceCharismaMin, ref BounceCharismaMax);
            Range(ref FailedSpillMin, ref FailedSpillMax);
            AiStockpileChance = Mathf.Clamp01(NonNegative(AiStockpileChance));
            Range(ref HopelessGapStart, ref HopelessGapFull);
            Range(ref ComfortLeadStart, ref ComfortLeadFull);
            NoMajorityShare = Mathf.Clamp01(NonNegative(NoMajorityShare));
            SafeMajorityShare = Mathf.Clamp01(NonNegative(SafeMajorityShare));
        }

        /// <summary>
        /// Puts a min/max pair the right way round, whichever order the
        /// sliders left them in.
        /// </summary>
        public static void Range(ref float low, ref float high)
        {
            low = NonNegative(Mathf.Min(low, high));
            high = Mathf.Max(low, NonNegative(high));
        }

        private static float NonNegative(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? 0f : Mathf.Max(0f, value);
        }
    }
}
