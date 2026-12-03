using System;
using System.Collections.Generic;
using ColossalFramework.UI;
using UnityEngine;

namespace PoliticsMod
{
    public class LiveGrievancePanel : UIPanel
    {
        private static LiveGrievancePanel _instance;

        public static void Toggle()
        {
            var view = UIView.GetAView();
            if (view == null) return;

            bool justCreated = false;
            if (_instance == null)
            {
                _instance = view.AddUIComponent(typeof(LiveGrievancePanel)) as LiveGrievancePanel;
                justCreated = true;
            }

            if (_instance != null)
            {
                _instance.isVisible = justCreated ? true : !_instance.isVisible;
                if (_instance.isVisible) _instance.Refresh();
            }
        }

        private UILabel _title;
        private UIButton _closeBtn;
        private UIScrollablePanel _scrollBody;
        private UIScrollbar _scrollBar;
        private int _lastRefreshDayIndex = int.MinValue;
        private float[,] _weightedContributions;

        public override void Start()
        {
            base.Start();
            width = 640;
            height = 520;
            backgroundSprite = "MenuPanel2";
            canFocus = true;
            isInteractive = true;
            relativePosition = new Vector3(170, 80);
            BuildUI();
            Refresh();
        }

        public override void OnDestroy()
        {
            base.OnDestroy();
        }

        public override void Update()
        {
            base.Update();
            if (!isVisible) return;
            var simulation = SimulationManager.instance;
            if (simulation == null) return;
            int currentDay = (int)(simulation.m_currentGameTime.Ticks / TimeSpan.TicksPerDay);
            if (currentDay != _lastRefreshDayIndex) Refresh();
        }

        private void BuildUI()
        {
            _title = AddUIComponent<UILabel>();
            _title.text = "Political Diagnostics & Grievance Debugger";
            _title.textScale = 1.1f;
            _title.relativePosition = new Vector3(15, 10);

            UIHelpers.MakeDraggable(this);

            var close = AddUIComponent<UIButton>();
            close.text = "X";
            close.size = new Vector2(28, 24);
            close.relativePosition = new Vector3(width - 35, 8);
            close.normalBgSprite = "ButtonMenu";
            close.hoveredBgSprite = "ButtonMenuHovered";
            close.pressedBgSprite = "ButtonMenuPressed";
            close.eventClick += (c, p) => { isVisible = false; };
            _closeBtn = close;

            _scrollBody = AddUIComponent<UIScrollablePanel>();
            _scrollBody.relativePosition = new Vector3(15, 48);
            _scrollBody.size = new Vector2(width - 30, height - 58);
            _scrollBody.autoLayout = false;
            _scrollBody.clipChildren = true;
            _scrollBody.scrollWheelDirection = UIOrientation.Vertical;
            _scrollBody.builtinKeyNavigation = true;

            _scrollBar = AddUIComponent<UIScrollbar>();
            _scrollBar.relativePosition = new Vector3(width - 25, 48);
            _scrollBar.size = new Vector2(12, height - 58);
            _scrollBar.orientation = UIOrientation.Vertical;
            _scrollBar.stepSize = 20f;
            _scrollBar.incrementAmount = 40f;
            var sbTrack = _scrollBar.AddUIComponent<UISlicedSprite>();
            sbTrack.relativePosition = Vector3.zero;
            sbTrack.size = _scrollBar.size;
            sbTrack.spriteName = "ScrollbarTrack";
            _scrollBar.trackObject = sbTrack;
            var sbThumb = sbTrack.AddUIComponent<UISlicedSprite>();
            sbThumb.relativePosition = Vector3.zero;
            sbThumb.spriteName = "ScrollbarThumb";
            sbThumb.size = new Vector2(12, 40);
            _scrollBar.thumbObject = sbThumb;
            _scrollBody.verticalScrollbar = _scrollBar;
            _scrollBody.eventMouseWheel += (c, e) =>
            {
                _scrollBody.scrollPosition = new Vector2(
                    _scrollBody.scrollPosition.x,
                    Mathf.Max(0f, _scrollBody.scrollPosition.y - e.wheelDelta * 40f));
            };
        }

        public void Refresh()
        {
            if (_scrollBody == null) return;

            var kids = new List<GameObject>();
            foreach (Transform t in _scrollBody.transform) kids.Add(t.gameObject);
            foreach (var g in kids) UnityEngine.Object.Destroy(g);

            var st = PoliticsState.Instance;
            float y = 0f;
            if (st == null)
            {
                var msg = _scrollBody.AddUIComponent<UILabel>();
                msg.text = "No live state yet.";
                msg.textScale = 0.8f;
                msg.relativePosition = new Vector3(10f, y + 5f);
                return;
            }

            // Ensure caucus state is synchronized before rendering
            CaucusEngine.EnsureCaucuses();

            int currentDayIndex = int.MinValue;
            var simulation = SimulationManager.instance;
            if (simulation != null)
                currentDayIndex = (int)(simulation.m_currentGameTime.Ticks / TimeSpan.TicksPerDay);

            if (_weightedContributions == null ||
                _weightedContributions.GetLength(0) != Config.Parties.Length ||
                _weightedContributions.GetLength(1) != Enum.GetValues(typeof(Grievance)).Length ||
                currentDayIndex != _lastRefreshDayIndex)
            {
                _weightedContributions = Grievances.SampleWeightedVoteScoreContributions(
                    OpinionPolling.SampleSize);
                _lastRefreshDayIndex = currentDayIndex;
            }

            if (_weightedContributions == null)
            {
                var unavailable = _scrollBody.AddUIComponent<UILabel>();
                unavailable.text = "No eligible voters to sample.";
                unavailable.textScale = 0.8f;
                unavailable.relativePosition = new Vector3(10f, y + 5f);
                return;
            }

            float[] estimatedPolling = CampaignFinance.EstimatePollingAfterSpendingAvailableFunds(
                st.CurrentSupport);

            foreach (var party in Config.Parties)
            {
                var partyId = party.Id;
                var entries = new List<KeyValuePair<string, float>>();

                foreach (Grievance g in Enum.GetValues(typeof(Grievance)))
                {
                    if (g == Grievance.None) continue;
                    float contribution = _weightedContributions[partyId, (int)g];
                    if (Mathf.Abs(contribution) >= 0.00005f)
                    {
                        entries.Add(new KeyValuePair<string, float>(
                            GetGrievanceName(g), contribution));
                    }
                }

                entries.Sort((a, b) => Mathf.Abs(b.Value).CompareTo(Mathf.Abs(a.Value)));

                // 1. Universal trends, in percentage points of vote share
                string trendsText = " | Trend " + FormatPoints(PoliticalTrends.GetPollingTrend(partyId)) +
                    " | Incumbent fatigue " + FormatPoints(PoliticalTrends.GetIncumbentFatigueTrend(partyId)) +
                    " | Leader fatigue " + FormatPoints(PoliticalTrends.GetLeaderFatigueTrend(partyId));

                // 2. LIVE active ad influence
                string adText = " | Active ads " + FormatPoints(CampaignFinance.GetAdInfluence(partyId));

                // 3. Current vs Projected polling
                float currentPolling = st.CurrentSupport != null &&
                    partyId >= 0 && partyId < st.CurrentSupport.Length
                    ? st.CurrentSupport[partyId]
                    : 0f;
                float forecastPolling = estimatedPolling != null &&
                    partyId >= 0 && partyId < estimatedPolling.Length
                    ? estimatedPolling[partyId]
                    : currentPolling;

                string pollingEstimate = "Polling " + (currentPolling * 100f).ToString("F3") +
                    "% -> " + (forecastPolling * 100f).ToString("F3") + "% (" +
                    ((forecastPolling - currentPolling) * 100f).ToString("+0.000;-0.000;0.000") +
                    " pp)";

                // 4. Live Caucus Discontent & Dissatisfaction Metrics
                float caucusDiscontent = 0f;
                int rebelMps = 0;
                int totalMps = 0;
                var caucus = CaucusEngine.GetCaucus(partyId);
                if (caucus != null && caucus.Members != null && caucus.Members.Count > 0)
                {
                    totalMps = caucus.Members.Count;
                    float sumDiscontent = 0f;
                    for (int m = 0; m < caucus.Members.Count; m++)
                    {
                        sumDiscontent += caucus.Members[m].Discontent;
                        if (caucus.Members[m].Discontent > 0.55f) rebelMps++;
                    }
                    caucusDiscontent = sumDiscontent / totalMps;
                }

                string discontentText;
                if (totalMps > 0)
                {
                    float rebelRatio = (float)rebelMps / totalMps;
                    string warningTag = rebelRatio >= 0.45f
                        ? " <color=#ff4444>[SPILL IMMINENT]</color>"
                        : (rebelRatio >= 0.30f ? " <color=#ffbb33>[STAB RISK]</color>" : "");

                    string discontentColor = caucusDiscontent >= 0.50f ? "#ff4444" : (caucusDiscontent >= 0.25f ? "#ffbb33" : "#00C851");
                    discontentText = $" | Caucus discontent: <color={discontentColor}>{(caucusDiscontent * 100f):F1}%</color> ({rebelMps}/{totalMps} rebels){warningTag}";
                }
                else
                {
                    discontentText = " | Caucus: 0 seats";
                }

                // 5. Citizen Approval
                string approvalText = "";
                if (st.ApprovalByParty != null && partyId < st.ApprovalByParty.Length)
                {
                    int approval = st.ApprovalByParty[partyId];
                    approvalText = $" | Approval: {approval}%";
                }

                string govTag = (st.CoalitionPartyIds != null && st.CoalitionPartyIds.Contains(partyId)) ? "[Gov] " : "";
                string grievancesSummary = "no material grievance effect";
                if (entries.Count > 0)
                {
                    var summary = new System.Text.StringBuilder();
                    for (int i = 0; i < entries.Count; i++)
                    {
                        if (i > 0) summary.Append(" | ");
                        summary.Append(entries[i].Key).Append(" ")
                            .Append(entries[i].Value.ToString("+0.0000;-0.0000;0.0000"));
                    }
                    grievancesSummary = summary.ToString();
                }

                string text = govTag + party.ShortName + ": " + grievancesSummary
                    + trendsText
                    + adText
                    + discontentText
                    + approvalText
                    + " | " + pollingEstimate;

                var row = _scrollBody.AddUIComponent<UILabel>();
                row.textScale = 0.72f;
                row.wordWrap = true;
                row.autoSize = false;
                row.size = new Vector2(_scrollBody.width - 20f, 76f);
                row.relativePosition = new Vector3(8f, y + 4f);
                row.textColor = party.Color;
                row.processMarkup = true;
                row.text = text;

                y += 82f;
            }

            if (y <= 0f)
            {
                var none = _scrollBody.AddUIComponent<UILabel>();
                none.text = "No active grievance penalties.";
                none.textScale = 0.8f;
                none.relativePosition = new Vector3(10f, 8f);
            }
        }

        private static string FormatPoints(float share)
        {
            return (share * 100f).ToString("+0.0;-0.0;0.0") + " pp";
        }

        private static string GetGrievanceName(Grievance g)
        {
            switch (g)
            {
                case Grievance.HighTaxes: return "High Taxes";
                case Grievance.PoorHealth: return "Poor Health";
                case Grievance.HighCrime: return "High Crime";
                case Grievance.PoorEducation: return "Poor Education";
                case Grievance.Unemployed: return "Unemployment";
                case Grievance.Pollution: return "Pollution";
                case Grievance.LowLandValue: return "Low Land Value";
                case Grievance.NoiseOrTrash: return "Noise/Trash";
                case Grievance.IncumbentFatigue: return "Incumbent Fatigue";
                case Grievance.LeaderFatigue: return "Leader Fatigue";
                case Grievance.BrokenPromises: return "Broken Promises";
                default: return g.ToString();
            }
        }
    }
}
