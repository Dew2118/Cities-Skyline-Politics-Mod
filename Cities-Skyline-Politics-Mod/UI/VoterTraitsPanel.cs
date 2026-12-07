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
using PoliticsMod.Localization;
using UnityEngine;

namespace PoliticsMod
{


    // ========================================================================
    //  VOTER TRAITS PANEL - edit per-trait economic-axis biases with sliders.
    // ========================================================================
    public class VoterTraitsPanel : UIPanel
    {
        private static VoterTraitsPanel _instance;

        public static void Toggle()
        {
            var view = UIView.GetAView();
            if (view == null) return;
            bool justCreated = false;
            if (_instance == null)
            {
                _instance = view.AddUIComponent(typeof(VoterTraitsPanel)) as VoterTraitsPanel;
                justCreated = true;
            }
            if (_instance != null)
            {
                _instance.isVisible = justCreated ? true : !_instance.isVisible;
                if (_instance.isVisible) _instance.RefreshAll();
            }
        }

        private struct Row
        {
            public UILabel NameLabel;
            public UILabel ValueLabel;
            public UISlider Slider;
            public Func<float> Get;
            public Action<float> Set;
            public string Fmt;
            public int Page;
        }
        private List<Row> _rows = new List<Row>();

        // The panel has four pages; only one page's controls are shown at a time.
        private readonly List<UILabel> _sectionHeaders = new List<UILabel>();
        private readonly List<int> _sectionHeaderPages = new List<int>();
        private readonly List<UIButton> _pageButtons = new List<UIButton>();
        private int _buildPage;
        private int _page;

        public override void Start()
        {
            base.Start();
            width = 560;
            height = 720;
            backgroundSprite = "MenuPanel2";
            canFocus = true;
            isInteractive = true;
            relativePosition = new Vector3(180, 80);
            BuildUI();
            // Visibility controlled by Toggle()
            L10n.LanguageChanged += OnLanguageChanged;
        }

        public override void OnDestroy()
        {
            L10n.LanguageChanged -= OnLanguageChanged;
            base.OnDestroy();
        }

        private void OnLanguageChanged()
        {
            var kids = new List<GameObject>();
            foreach (Transform t in transform) kids.Add(t.gameObject);
            foreach (var g in kids) UnityEngine.Object.Destroy(g);
            _rows.Clear();
            _sectionHeaders.Clear();
            _sectionHeaderPages.Clear();
            _pageButtons.Clear();
            BuildUI();
        }

        private void BuildUI()
        {
            var title = AddUIComponent<UILabel>();
            title.text = L10n.T(L10nKeys.VoterTraits_Title);
            title.textScale = 1.0f;
            title.relativePosition = new Vector3(15, 10);

            UIHelpers.MakeDraggable(this);

            var close = AddUIComponent<UIButton>();
            close.text = L10n.T(L10nKeys.Common_CloseX);
            close.size = new Vector2(28, 24);
            close.relativePosition = new Vector3(width - 35, 8);
            close.normalBgSprite = "ButtonMenu";
            close.hoveredBgSprite = "ButtonMenuHovered";
            close.pressedBgSprite = "ButtonMenuPressed";
            close.eventClick += (c, p) => { isVisible = false; };

            var note = AddUIComponent<UILabel>();
            note.text = L10n.T(L10nKeys.VoterTraits_Note);
            note.textScale = 0.72f;
            note.textColor = new Color32(190, 190, 195, 255);
            note.relativePosition = new Vector3(15, 34);
            note.autoSize = false;
            note.wordWrap = true;
            note.size = new Vector2(width - 30, 60);

            float y = 100f;
            y = AddSection(L10n.T(L10nKeys.VoterTraits_Section_Education), y);
            y = AddRow(y, L10n.T(L10nKeys.VoterTraits_Edu_Uneducated),        () => VoterTraits.BiasEduUneducated,     v => VoterTraits.BiasEduUneducated     = v);
            y = AddRow(y, L10n.T(L10nKeys.VoterTraits_Edu_Educated),          () => VoterTraits.BiasEduEducated,       v => VoterTraits.BiasEduEducated       = v);
            y = AddRow(y, L10n.T(L10nKeys.VoterTraits_Edu_WellEducated),      () => VoterTraits.BiasEduWellEducated,   v => VoterTraits.BiasEduWellEducated   = v);
            y = AddRow(y, L10n.T(L10nKeys.VoterTraits_Edu_HighlyEducated),    () => VoterTraits.BiasEduHighlyEducated, v => VoterTraits.BiasEduHighlyEducated = v);
            y += 6f;
            y = AddSection(L10n.T(L10nKeys.VoterTraits_Section_Wealth), y);
            y = AddRow(y, L10n.T(L10nKeys.VoterTraits_Wealth_Low),            () => VoterTraits.BiasWealthLow,    v => VoterTraits.BiasWealthLow    = v);
            y = AddRow(y, L10n.T(L10nKeys.VoterTraits_Wealth_Medium),         () => VoterTraits.BiasWealthMedium, v => VoterTraits.BiasWealthMedium = v);
            y = AddRow(y, L10n.T(L10nKeys.VoterTraits_Wealth_High),           () => VoterTraits.BiasWealthHigh,   v => VoterTraits.BiasWealthHigh   = v);
            y += 6f;
            y = AddSection(L10n.T(L10nKeys.VoterTraits_Section_Employment), y);
            y = AddRow(y, L10n.T(L10nKeys.VoterTraits_Employment_Employed),   () => VoterTraits.BiasEmployed,   v => VoterTraits.BiasEmployed   = v);
            y = AddRow(y, L10n.T(L10nKeys.VoterTraits_Employment_Unemployed), () => VoterTraits.BiasUnemployed, v => VoterTraits.BiasUnemployed = v);
            y += 6f;
            y = AddSection(L10n.T(L10nKeys.VoterTraits_Section_Age), y);
            y = AddRow(y, L10n.T(L10nKeys.VoterTraits_Age_Young),             () => VoterTraits.BiasYoung,  v => VoterTraits.BiasYoung  = v);
            y = AddRow(y, L10n.T(L10nKeys.VoterTraits_Age_Adult),             () => VoterTraits.BiasAdult,  v => VoterTraits.BiasAdult  = v);
            y = AddRow(y, L10n.T(L10nKeys.VoterTraits_Age_Senior),            () => VoterTraits.BiasSenior, v => VoterTraits.BiasSenior = v);
            y += 6f;
            y = AddSection(L10n.T(L10nKeys.VoterTraits_Section_Life), y);
            y = AddRow(y, L10n.T(L10nKeys.VoterTraits_Life_Sick),             () => VoterTraits.BiasSick,          v => VoterTraits.BiasSick          = v);
            y = AddRow(y, L10n.T(L10nKeys.VoterTraits_Life_Pollution),        () => VoterTraits.BiasHighPollution, v => VoterTraits.BiasHighPollution = v);

            y += 6f;
            y = AddSection(L10n.T(L10nKeys.VoterTraits_Section_Deficit), y);
            y = AddCustomRow(y, L10n.T(L10nKeys.VoterTraits_Deficit_Label),
                RuntimeConfig.MinDeficitMult, RuntimeConfig.MaxDeficitMult, 0.1f,
                () => RuntimeConfig.DeficitPressureMultiplier,
                v => RuntimeConfig.DeficitPressureMultiplier = v,
                "0.00",
                L10n.T(L10nKeys.VoterTraits_Deficit_Tooltip));

            y += 6f;
            y = AddSection(L10n.T(L10nKeys.VoterTraits_Section_Incumbency), y);
            y = AddCustomRow(y, L10n.T(L10nKeys.VoterTraits_Incumbency_Label),
                RuntimeConfig.MinIncumbency, RuntimeConfig.MaxIncumbency, 0.01f,
                () => RuntimeConfig.IncumbencyBonus,
                v => RuntimeConfig.IncumbencyBonus = v,
                "0.00",
                L10n.T(L10nKeys.VoterTraits_Incumbency_Tooltip));

            // Page 2: leadership changes. All amounts are polling points.
            _buildPage = 1;
            y = 100f;
            y = AddSection("New-leader bounce", y);
            y = AddPointsRow(y, "Forced-out PM: min", 0f, 60f, 0.5f,
                () => TrendSettings.ForcedOutPmBounceMin, v => TrendSettings.ForcedOutPmBounceMin = v,
                "Smallest bounce in polling points when the PM is forced out by a leadership spill.");
            y = AddPointsRow(y, "Forced-out PM: max", 0f, 60f, 0.5f,
                () => TrendSettings.ForcedOutPmBounceMax, v => TrendSettings.ForcedOutPmBounceMax = v,
                "Largest bounce in polling points when the PM is forced out by a leadership spill.");
            y = AddPointsRow(y, "Resigned PM: min", 0f, 60f, 0.5f,
                () => TrendSettings.ResignedPmBounceMin, v => TrendSettings.ResignedPmBounceMin = v,
                "Smallest bounce in polling points when the PM resigns.");
            y = AddPointsRow(y, "Resigned PM: max", 0f, 60f, 0.5f,
                () => TrendSettings.ResignedPmBounceMax, v => TrendSettings.ResignedPmBounceMax = v,
                "Largest bounce in polling points when the PM resigns.");
            y = AddPointsRow(y, "Other parties: min", 0f, 60f, 0.5f,
                () => TrendSettings.OtherBounceMin, v => TrendSettings.OtherBounceMin = v,
                "Smallest bounce in polling points when any other party changes leader.");
            y = AddPointsRow(y, "Other parties: max", 0f, 60f, 0.5f,
                () => TrendSettings.OtherBounceMax, v => TrendSettings.OtherBounceMax = v,
                "Largest bounce in polling points when any other party changes leader.");
            y = AddPointsRow(y, "Bounce floor", 0f, 60f, 0.5f,
                () => TrendSettings.PmBounceFloor, v => TrendSettings.PmBounceFloor = v,
                "Point the PM bounce range shrinks towards each time the PM changes while the same party leads.");
            y = AddCustomRow(y, "PM changes to floor", 0f, 10f, 1f,
                () => TrendSettings.PmChangesToFloor,
                v => TrendSettings.PmChangesToFloor = Mathf.RoundToInt(v),
                "0",
                "How many PM changes it takes for the bounce to reach the floor.");
            y = AddCustomRow(y, "Charisma scale min", 0f, 3f, 0.05f,
                () => TrendSettings.BounceCharismaMin, v => TrendSettings.BounceCharismaMin = v,
                "0.00",
                "How much of the drawn bounce a leader with no charisma keeps.");
            y = AddCustomRow(y, "Charisma scale max", 0f, 3f, 0.05f,
                () => TrendSettings.BounceCharismaMax, v => TrendSettings.BounceCharismaMax = v,
                "0.00",
                "How much of the drawn bounce a fully charismatic leader keeps.");
            y += 6f;
            y = AddSection("Leadership change and fatigue", y);
            y = AddCustomRow(y, "PM fatigue x: forced", 0.5f, 3f, 0.05f,
                () => TrendSettings.ForcedOutFatigueMultiplier, v => TrendSettings.ForcedOutFatigueMultiplier = v,
                "0.00",
                "The PM party's incumbent fatigue is multiplied by this when the PM is forced out.");
            y = AddCustomRow(y, "PM fatigue x: resigned", 0.5f, 3f, 0.05f,
                () => TrendSettings.ResignedFatigueMultiplier, v => TrendSettings.ResignedFatigueMultiplier = v,
                "0.00",
                "The PM party's incumbent fatigue is multiplied by this when the PM resigns.");
            y = AddCustomRow(y, "Partner x: forced out", 0.5f, 3f, 0.05f,
                () => TrendSettings.PartnerForcedOutFatigueMultiplier, v => TrendSettings.PartnerForcedOutFatigueMultiplier = v,
                "0.00",
                "A non-PM government party's incumbent fatigue is multiplied by this when its leader is forced out. Opposition parties are unaffected.");
            y = AddCustomRow(y, "Partner x: resigned", 0.5f, 3f, 0.05f,
                () => TrendSettings.PartnerResignedFatigueMultiplier, v => TrendSettings.PartnerResignedFatigueMultiplier = v,
                "0.00",
                "A non-PM government party's incumbent fatigue is multiplied by this when its leader resigns. Opposition parties are unaffected.");
            y = AddPointsRow(y, "Failed spill: min", 0f, 50f, 0.5f,
                () => TrendSettings.FailedSpillMin, v => TrendSettings.FailedSpillMin = v,
                "Smallest number of fatigue points a failed leadership spill adds to the party.");
            y = AddPointsRow(y, "Failed spill: max", 0f, 50f, 0.5f,
                () => TrendSettings.FailedSpillMax, v => TrendSettings.FailedSpillMax = v,
                "Largest number of fatigue points a failed leadership spill adds to the party.");

            // Page 3: fatigue, random trends, redistribution and ads
            _buildPage = 2;
            y = 100f;
            y = AddSection("Fatigue", y);
            y = AddCustomRow(y, "Incumbent fatigue", 0f, 100f / TrendSettings.FatigueLoadTerms, 0.2f,
                () => TrendSettings.IncumbentFatiguePerUnit * 100f / TrendSettings.FatigueLoadTerms,
                v => TrendSettings.IncumbentFatiguePerUnit = v * TrendSettings.FatigueLoadTerms / 100f,
                "0.0",
                "Points of fatigue a government builds up per full term in office.");
            y = AddCustomRow(y, "Fatigue reclaimed in opposition", 0f, 100f, 5f,
                () => TrendSettings.FatigueHealPerTerm * 100f,
                v => TrendSettings.FatigueHealPerTerm = v / 100f,
                "0'%'",
                "Percentage of a full " + TrendSettings.FatigueLoadTerms + "-term load of incumbent fatigue that a party recovers for each full term it spends out of government.");
            y = AddPointsRow(y, "Leader fatigue", 0f, 50f, 0.5f,
                () => TrendSettings.LeaderFatiguePerTerm, v => TrendSettings.LeaderFatiguePerTerm = v,
                "Points of fatigue a mid-charisma leader builds up per full term.");
            y += 6f;
            y = AddSection("Random polling trends", y);
            y = AddPointsRow(y, "Trend size: min", 0f, 100f, 0.5f,
                () => TrendSettings.RandomTrendMin, v => TrendSettings.RandomTrendMin = v,
                "Smallest size in points of the open-ended random polling trend.");
            y = AddPointsRow(y, "Trend size: max", 0f, 100f, 0.5f,
                () => TrendSettings.RandomTrendMax, v => TrendSettings.RandomTrendMax = v,
                "Largest size in points of the open-ended random polling trend.");
            y = AddCustomRow(y, "Daily trend chance", 0f, 100f, 1f,
                () => TrendSettings.DailyTrendChance * 100f,
                v => TrendSettings.DailyTrendChance = v / 100f,
                "0'%'",
                "Chance in percent that a new random trend starts on each in-game day.");
            y = AddCustomRow(y, "Max active trends", 0f, 50f, 1f,
                () => TrendSettings.MaxActiveTrends,
                v => TrendSettings.MaxActiveTrends = Mathf.RoundToInt(v),
                "0",
                "Most random trends that can be running at the same time.");
            y = AddPointsRow(y, "Max net per party", 0f, 100f, 0.5f,
                () => TrendSettings.MaxTrendPerParty, v => TrendSettings.MaxTrendPerParty = v,
                "Cap in points on one party's net gain or loss from polling trends.");
            y += 6f;
            y = AddSection("Moving points between parties", y);
            y = AddCustomRow(y, "Random factor: min", 0f, 3f, 0.05f,
                () => TrendSettings.RedistributionRandomMin, v => TrendSettings.RedistributionRandomMin = v,
                "0.00",
                "Lowest multiplier on the random part of who gains or loses a party's points.");
            y = AddCustomRow(y, "Random factor: max", 0f, 3f, 0.05f,
                () => TrendSettings.RedistributionRandomMax, v => TrendSettings.RedistributionRandomMax = v,
                "0.00",
                "Highest multiplier on the random part of who gains or loses a party's points.");
            y = AddCustomRow(y, "Closeness weight", 0.01f, 2f, 0.01f,
                () => TrendSettings.RedistributionCloseness, v => TrendSettings.RedistributionCloseness = v,
                "0.00",
                "Lower values make ideological closeness matter more when points move between parties.");
            y += 6f;
            y = AddSection("Campaign ads", y);
            y = AddPointsRow(y, "Ad impact: min", 0f, 100f, 0.5f,
                () => TrendSettings.AdImpactMin, v => TrendSettings.AdImpactMin = v,
                "Smallest size in points of the biggest kind of campaign ad.");
            y = AddPointsRow(y, "Ad impact: max", 0f, 100f, 0.5f,
                () => TrendSettings.AdImpactMax, v => TrendSettings.AdImpactMax = v,
                "Largest size in points of the biggest kind of campaign ad.");

            _buildPage = 3;
            y = 100f;
            y = AddSection("AI parties saving their war chest", y);
            y = AddPointsRow(y, "Stockpile chance", 0f, 100f, 5f,
                () => TrendSettings.AiStockpileChance, v => TrendSettings.AiStockpileChance = v,
                "Chance, as a percentage, that an AI party with nothing to gain from advertising runs no ads that week.");
            y += 6f;
            y = AddSection("Too far behind to win", y);
            y = AddPointsRow(y, "Gap to leader: starts at", 0f, 50f, 0.5f,
                () => TrendSettings.HopelessGapStart, v => TrendSettings.HopelessGapStart = v,
                "Points behind the polling leader at which a party starts saving instead of advertising.");
            y = AddPointsRow(y, "Gap to leader: certain at", 0f, 50f, 0.5f,
                () => TrendSettings.HopelessGapFull, v => TrendSettings.HopelessGapFull = v,
                "Points behind the polling leader at which saving is as likely as it can be.");
            y += 6f;
            y = AddSection("Comfortably ahead", y);
            y = AddPointsRow(y, "Lead: starts at", 0f, 50f, 0.5f,
                () => TrendSettings.ComfortLeadStart, v => TrendSettings.ComfortLeadStart = v,
                "Points ahead of the second party at which the polling leader starts saving when it has nothing to gain.");
            y = AddPointsRow(y, "Lead: certain at", 0f, 50f, 0.5f,
                () => TrendSettings.ComfortLeadFull, v => TrendSettings.ComfortLeadFull = v,
                "Points ahead of the second party at which saving is as likely as it can be.");
            y = AddPointsRow(y, "No shot at a majority below", 0f, 100f, 0.5f,
                () => TrendSettings.NoMajorityShare, v => TrendSettings.NoMajorityShare = v,
                "Share in percent below which the polling leader is judged unable to win a majority, so it saves.");
            y = AddPointsRow(y, "Majority safe above", 0f, 100f, 0.5f,
                () => TrendSettings.SafeMajorityShare, v => TrendSettings.SafeMajorityShare = v,
                "Share in percent above which the polling leader already has a majority, so it saves.");

            // Page buttons, bottom left
            string[] pageNames = { "Voter traits", "Leaders", "Trends", "Campaign AI" };
            float[] pageWidths = { 94f, 68f, 66f, 94f };
            float pageX = 15f;
            for (int i = 0; i < pageNames.Length; i++)
            {
                int pageIndex = i;
                var pageButton = AddUIComponent<UIButton>();
                pageButton.text = pageNames[i];
                pageButton.size = new Vector2(pageWidths[i], 28f);
                pageButton.relativePosition = new Vector3(pageX, height - 40f);
                pageButton.normalBgSprite = "ButtonMenu";
                pageButton.hoveredBgSprite = "ButtonMenuHovered";
                pageButton.pressedBgSprite = "ButtonMenuPressed";
                pageButton.textScale = 0.8f;
                pageButton.eventClick += (c, p) => ShowPage(pageIndex);
                _pageButtons.Add(pageButton);
                pageX += pageWidths[i] + 5f;
            }

            // Reset button
            var reset = AddUIComponent<UIButton>();
            reset.text = L10n.T(L10nKeys.VoterTraits_Reset);
            reset.size = new Vector2(175f, 28f);
            reset.relativePosition = new Vector3(width - 190f, height - 40f);
            reset.normalBgSprite = "ButtonMenu";
            reset.hoveredBgSprite = "ButtonMenuHovered";
            reset.pressedBgSprite = "ButtonMenuPressed";
            reset.textScale = 0.8f;
            reset.textColor = Color.white;
            reset.eventClick += (c, p) =>
            {
                VoterTraits.ResetToDefaults();
                TrendSettings.ResetToDefaults();
                RefreshAll();
            };

            ShowPage(_page);
        }

        private void ShowPage(int page)
        {
            _page = page;
            for (int i = 0; i < _rows.Count; i++)
            {
                bool show = _rows[i].Page == page;
                _rows[i].NameLabel.isVisible = show;
                _rows[i].ValueLabel.isVisible = show;
                _rows[i].Slider.isVisible = show;
            }
            for (int i = 0; i < _sectionHeaders.Count; i++)
                _sectionHeaders[i].isVisible = _sectionHeaderPages[i] == page;
            for (int i = 0; i < _pageButtons.Count; i++)
                _pageButtons[i].textColor = i == page
                    ? Color.white
                    : new Color(0.67f, 0.67f, 0.71f);
        }

        private float AddSection(string text, float y)
        {
            var hdr = AddUIComponent<UILabel>();
            hdr.text = text;
            hdr.textScale = 0.9f;
            hdr.textColor = new Color32(220, 220, 230, 255);
            hdr.relativePosition = new Vector3(15, y);
            _sectionHeaders.Add(hdr);
            _sectionHeaderPages.Add(_buildPage);
            return y + 22f;
        }

        /// <summary>
        /// Slider row for an amount that is stored as vote share but shown in
        /// percentage points.
        /// </summary>
        private float AddPointsRow(float y, string label, float minPoints, float maxPoints,
                                  float stepPoints, Func<float> getShare, Action<float> setShare,
                                  string tooltip)
        {
            return AddCustomRow(y, label, minPoints, maxPoints, stepPoints,
                () => getShare() * 100f,
                v => setShare(v / 100f),
                "0.0",
                tooltip);
        }

        private float AddRow(float y, string label, Func<float> get, Action<float> set)
        {
            var nameLbl = AddUIComponent<UILabel>();
            nameLbl.text = label;
            nameLbl.textScale = 0.8f;
            nameLbl.relativePosition = new Vector3(25, y);

            var valLbl = AddUIComponent<UILabel>();
            valLbl.textScale = 0.8f;
            valLbl.relativePosition = new Vector3(width - 65, y);
            valLbl.text = get().ToString("+0.00;-0.00;0.00");

            var slider = AddUIComponent<UISlider>();
            slider.relativePosition = new Vector3(180, y + 4);
            slider.size = new Vector2(width - 260, 12);
            slider.minValue = VoterTraits.Min;
            slider.maxValue = VoterTraits.Max;
            slider.stepSize = 0.05f;
            slider.value = Mathf.Clamp(get(), VoterTraits.Min, VoterTraits.Max);

            var track = slider.AddUIComponent<UISlicedSprite>();
            track.relativePosition = new Vector3(0, 5);
            track.size = new Vector2(slider.width, 3);
            track.spriteName = "BudgetSlider";
            var thumb = slider.AddUIComponent<UISlicedSprite>();
            thumb.size = new Vector2(10, 12);
            thumb.spriteName = "SliderBudget";
            slider.thumbObject = thumb;

            slider.eventValueChanged += (c, v) =>
            {
                set(v);
                valLbl.text = v.ToString("+0.00;-0.00;0.00");
            };

            _rows.Add(new Row { NameLabel = nameLbl, ValueLabel = valLbl, Slider = slider, Get = get, Set = set, Fmt = "+0.00;-0.00;0.00", Page = _buildPage });
            return y + 22f;
        }

        /// <summary>
        /// Slider row with an explicit range + value-format string. Used by
        /// knobs that don't live on the -1..+1 voter-bias scale (e.g.
        /// deficit sensitivity).
        /// </summary>
        private float AddCustomRow(float y, string label,
                                   float min, float max, float step,
                                   Func<float> get, Action<float> set,
                                   string fmt, string tooltip = null)
        {
            var nameLbl = AddUIComponent<UILabel>();
            nameLbl.text = label;
            nameLbl.textScale = 0.8f;
            nameLbl.relativePosition = new Vector3(25, y);

            var valLbl = AddUIComponent<UILabel>();
            valLbl.textScale = 0.8f;
            valLbl.relativePosition = new Vector3(width - 65, y);
            valLbl.text = get().ToString(fmt);

            var slider = AddUIComponent<UISlider>();
            slider.relativePosition = new Vector3(180, y + 4);
            slider.size = new Vector2(width - 260, 12);
            slider.minValue = min;
            slider.maxValue = max;
            slider.stepSize = step;
            slider.value = Mathf.Clamp(get(), min, max);

            var track = slider.AddUIComponent<UISlicedSprite>();
            track.relativePosition = new Vector3(0, 5);
            track.size = new Vector2(slider.width, 3);
            track.spriteName = "BudgetSlider";
            var thumb = slider.AddUIComponent<UISlicedSprite>();
            thumb.size = new Vector2(10, 12);
            thumb.spriteName = "SliderBudget";
            slider.thumbObject = thumb;

            slider.eventValueChanged += (c, v) =>
            {
                set(v);
                valLbl.text = v.ToString(fmt);
            };

            if (!string.IsNullOrEmpty(tooltip))
            {
                nameLbl.tooltip = tooltip;
                valLbl.tooltip  = tooltip;
                slider.tooltip  = tooltip;
            }

            _rows.Add(new Row { NameLabel = nameLbl, ValueLabel = valLbl, Slider = slider, Get = get, Set = set, Fmt = fmt, Page = _buildPage });
            return y + 22f;
        }

        public void RefreshAll()
        {
            foreach (var r in _rows)
            {
                float v = r.Get();
                r.Slider.value = v;
                r.ValueLabel.text = v.ToString(r.Fmt ?? "+0.00;-0.00;0.00");
            }
        }
    }
}
