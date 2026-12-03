using System;
using System.Collections.Generic;
using System.Linq;
using ColossalFramework;
using ColossalFramework.UI;
using UnityEngine;

namespace PoliticsMod
{
    public class PolicyBillPanel : UIPanel
    {
        private static PolicyBillPanel _instance;

        private static readonly string[] PortfolioNames = {
            "1. Electricity Generation & Storage", 
            "2. Water & Sewage Facilities", 
            "3. Civic Services (Health, Fire, Police, Garbage)",
            "4. Public Transit Networks", 
            "5. Campus & Industry DLC Zones", 
            "6. Parks, Plazas, & Monuments",
            "7. Highways & System Interchanges", 
            "8. Master City Expansion Act",
            "9. Education & Academic Facilities"
        };

        private UIButton _tabBtnPolicies, _tabBtnCapital;
        private UIPanel _policyTab, _capitalTab;
        private int _currentTabIndex = 0;

        private UITextField _policySearchBar;
        private UIScrollablePanel _policyScrollBody;
        private HashSet<DistrictPolicies.Policies> _draftPolicies = new HashSet<DistrictPolicies.Policies>();
        private bool _isConfidenceMotion = false;
        private UIButton _confBtn, _capConfBtn;
        private class PolicyRow { public DistrictPolicies.Policies Policy; public string Name; public string Category; public UIButton Button; public UILabel CostLabel; }
        private List<PolicyRow> _policyRows = new List<PolicyRow>();
        private Dictionary<string, UILabel> _categoryHeaders = new Dictionary<string, UILabel>();

        private UITextField _capTitleField;
        private UITextField _capBudgetField;
        private UILabel _capWeeklyRateLabel;
        private InfraPortfolioType _selectedPortfolio = InfraPortfolioType.Electricity;
        private long _enteredCapBudget = 250000;
        private List<UIButton> _portfolioButtons = new List<UIButton>();

        private UILabel _financialSummaryCol;
        private UILabel _coalitionWhipCol;

        private long _liveTotalNetBalance = 0;
        private bool _baselineEconomicsAvailable = false;

        public static void OpenPanel()
        {
            if (_instance == null)
            {
                var view = UIView.GetAView();
                _instance = view.AddUIComponent(typeof(PolicyBillPanel)) as PolicyBillPanel;
            }
            _instance.isVisible = true;
            _instance.BringToFront();
            _instance.RefreshData();
        }

        public override void Start()
        {
            base.Start();
            width = 890;
            height = 660;
            backgroundSprite = "MenuPanel2";
            canFocus = true;
            isInteractive = true;
            relativePosition = new Vector3(160, 80);

            MakeDraggable();

            var title = AddUIComponent<UILabel>();
            title.text = "Parliamentary Legislative Chamber";
            title.textScale = 1.15f;
            title.relativePosition = new Vector3(15, 12);
            title.isInteractive = false;

            var closeButton = AddUIComponent<UIButton>();
            closeButton.size = new Vector2(30, 30);
            closeButton.relativePosition = new Vector3(width - 38, 5);
            closeButton.normalBgSprite = "buttonclose";
            closeButton.eventClick += (c, p) => isVisible = false;

            SetupNavigation();
            SetupPanelContainers();
            SetupRightHandWhipLayout(); 
            SetupPolicyTab();
            SetupCapitalTab();
            BuildPolicyRowsOnce();
            
            SwitchTab(0);
        }

        private void SetupNavigation()
        {
            _tabBtnPolicies = CreateButton(this, "Policy Mandates", new Vector2(215, 30), new Vector3(15, 45));
            _tabBtnPolicies.eventClick += (c, p) => SwitchTab(0);

            _tabBtnCapital = CreateButton(this, "Capital Programs", new Vector2(235, 30), new Vector3(235, 45));
            _tabBtnCapital.eventClick += (c, p) => SwitchTab(1);
        }
        
        private void SetupPanelContainers()
        {
            _policyTab = AddUIComponent<UIPanel>();
            _policyTab.size = new Vector2(455, height - 90);
            _policyTab.relativePosition = new Vector3(15, 85);

            _capitalTab = AddUIComponent<UIPanel>();
            _capitalTab.size = new Vector2(455, height - 90);
            _capitalTab.relativePosition = new Vector3(15, 85);
        }

        private void SwitchTab(int index)
        {
            _currentTabIndex = index;
            _policyTab.isVisible = (index == 0);
            _capitalTab.isVisible = (index == 1);
            _tabBtnPolicies.normalBgSprite = (index == 0) ? "ButtonMenuFocused" : "ButtonMenu";
            _tabBtnCapital.normalBgSprite = (index == 1) ? "ButtonMenuFocused" : "ButtonMenu";
            RefreshData();
        }
        
        private void SetupRightHandWhipLayout()
        {
            var divider = AddUIComponent<UIPanel>();
            divider.size = new Vector2(2, height - 105);
            divider.relativePosition = new Vector3(480, 85);
            divider.backgroundSprite = "GenericPanel";
            divider.isInteractive = false;

            _financialSummaryCol = CreateLabel(this, "", new Vector3(495, 90), new Vector2(185, 480));
            _coalitionWhipCol = CreateLabel(this, "", new Vector3(685, 90), new Vector2(190, 480));
        }

        private void SetupPolicyTab()
        {
            _policySearchBar = CreateTextField(_policyTab, "", new Vector2(435, 28), new Vector3(0, 5));
            _policySearchBar.eventTextChanged += (c, txt) => FilterPolicies();

            _policyScrollBody = _policyTab.AddUIComponent<UIScrollablePanel>();
            _policyScrollBody.relativePosition = new Vector3(0, 40);
            _policyScrollBody.size = new Vector2(435, height - 205);
            _policyScrollBody.clipChildren = true;
            
            var scrollBar = CreateScrollbar(_policyTab, new Vector3(440, 40), _policyScrollBody.height);
            _policyScrollBody.verticalScrollbar = scrollBar;
            _policyScrollBody.eventMouseWheel += (c, e) => _policyScrollBody.scrollPosition += new Vector2(0, -e.wheelDelta * 30f);

            _confBtn = CreateButton(_policyTab, "", new Vector2(210, 32), new Vector3(0, height - 150));
            _confBtn.eventClick += (c, p) => { _isConfidenceMotion = !_isConfidenceMotion; UpdateConfidenceButton(); };
            UpdateConfidenceButton();

            var submitPolicyBtn = CreateButton(_policyTab, "Present Policy Package", new Vector2(215, 32), new Vector3(220, height - 150));
            submitPolicyBtn.eventClick += (c, p) => SubmitPolicyBill();
        }
        
        private void SetupCapitalTab()
        {
            var titleLbl = CreateLabel(_capitalTab, "Program Bill Title (Editable):", new Vector3(0, 5));
            _capTitleField = CreateTextField(_capitalTab, "", new Vector2(435, 26), new Vector3(0, 24));

            var portLbl = CreateLabel(_capitalTab, "Select Infrastructure Portfolio:", new Vector3(0, 54));
            float py = 74f;
            for (int i = 0; i < PortfolioNames.Length; i++)
            {
                int pIndex = i + 1;
                var pBtn = CreateButton(_capitalTab, $"[ ] {PortfolioNames[i]}", new Vector2(435, 22), new Vector3(0, py));
                pBtn.textHorizontalAlignment = UIHorizontalAlignment.Left;
                pBtn.textScale = 0.76f;
                pBtn.processMarkup = true;
                pBtn.eventClick += (c, p) => SelectPortfolio((InfraPortfolioType)pIndex);
                _portfolioButtons.Add(pBtn);
                py += 24f;
            }

            var budLbl = CreateLabel(_capitalTab, "Authorized CapEx Budget (₡):", new Vector3(0, py + 6));
            _capBudgetField = CreateTextField(_capitalTab, _enteredCapBudget.ToString(), new Vector2(170, 26), new Vector3(0, py + 26));
            _capBudgetField.eventTextChanged += (c, txt) => { 
                if (long.TryParse(txt, out long val)) _enteredCapBudget = Math.Max(10000, val); 
                UpdateCapWeeklyRate(); 
                UpdateWhipFeedback(); 
            };

            _capWeeklyRateLabel = CreateLabel(_capitalTab, "", new Vector3(185, py + 30));
            _capWeeklyRateLabel.processMarkup = true; 

            _capConfBtn = CreateButton(_capitalTab, "", new Vector2(210, 32), new Vector3(0, height - 190));
            _capConfBtn.eventClick += (c, p) => { _isConfidenceMotion = !_isConfidenceMotion; UpdateConfidenceButton(); };
            UpdateConfidenceButton();
            
            var submitCapBtn = CreateButton(_capitalTab, "Enact Capital Program", new Vector2(215, 32), new Vector3(220, height - 190));
            submitCapBtn.eventClick += (c, p) => SubmitCapitalBill();

            SelectPortfolio(InfraPortfolioType.Electricity);
            UpdateCapWeeklyRate();
        }

        /// <summary>
        /// Reads the budget's baseline surplus/deficit and piles on active policies.
        /// </summary>
        private void EstablishBaselineEconomics() 
        {
            _baselineEconomicsAvailable = true;
            var st = PoliticsState.Instance;
            if (st != null)
            {
                ElectionEngine.RefreshActiveCityPolicies(st);

                // Retrieve the surplus/deficit recorded by the last budget vote
                long baseline = st.LastBudgetSurplus;

                // Fallback to real-time engine balance if no budget has been presented yet
                if (!st.HasBudgetBaseline)
                {
                    try { baseline = ElectionEngine.GetCurrentWeeklyBalance(); } catch { }
                }

                // Deduct any already enacted capital program amortizations
                _liveTotalNetBalance = baseline - GetOngoingCapitalWeeklyCost(st);

                // Initialize draft policies from current active policies
                if (st.AppliedVanillaPolicies != null && _draftPolicies.Count == 0)
                {
                    _draftPolicies = new HashSet<DistrictPolicies.Policies>(st.AppliedVanillaPolicies);
                }
            }

            else
            {
                try { _liveTotalNetBalance = ElectionEngine.GetCurrentWeeklyBalance(); } catch { }
            }
        }

        private static long GetOngoingCapitalWeeklyCost(PoliticsState st)
        {
            long weeklyCost = 0;
            if (st == null || st.ActiveCapitalPrograms == null) return weeklyCost;
            for (int i = 0; i < st.ActiveCapitalPrograms.Count; i++)
            {
                CapitalProgramInstance program = st.ActiveCapitalPrograms[i];
                if (program != null && program.IsActive)
                    weeklyCost += program.AuthorizedBudget / 12;
            }
            return weeklyCost;
        }

        public void RefreshData()
        {
            EstablishBaselineEconomics();
            if (_currentTabIndex == 0)
            {
                if (_policyRows.Count == 0) BuildPolicyRowsOnce();
                foreach (var row in _policyRows) UpdatePolicyRowVisuals(row);
                FilterPolicies();
            }
            UpdateWhipFeedback();
        }
        
        private void BuildPolicyRowsOnce()
        {
            if (_policyRows.Count > 0) return;
            var categories = GetCategorizedPolicies();

            foreach (var category in categories)
            {
                var catHeader = CreateLabel(_policyScrollBody, $"--- {category.Key.ToUpper()} ---", Vector3.zero);
                _categoryHeaders[category.Key] = catHeader;

                foreach (var policy in category.Value.OrderBy(p => p.ToString()))
                {
                    var row = new PolicyRow { Policy = policy, Name = policy.ToString(), Category = category.Key };
                    row.Button = CreateButton(_policyScrollBody, $"[ ] {row.Name}", new Vector2(285, 22), Vector3.zero);
                    row.Button.textHorizontalAlignment = UIHorizontalAlignment.Left;
                    row.CostLabel = CreateLabel(_policyScrollBody, FormatSignedBalanceChange(GetPolicyCost(policy), true), Vector3.zero);
                    
                    row.Button.eventClick += (c, p) => { TogglePolicy(row); };
                    _policyRows.Add(row);
                }
            }
        }
        
        private void TogglePolicy(PolicyRow row)
        {
            if (_draftPolicies.Contains(row.Policy)) _draftPolicies.Remove(row.Policy);
            else _draftPolicies.Add(row.Policy);
            UpdatePolicyRowVisuals(row);
            UpdateWhipFeedback();
        }

        private void FilterPolicies()
        {
            string search = (_policySearchBar.text ?? "").ToLowerInvariant().Trim();
            float y = 5f;
            foreach (var cat in _categoryHeaders.Keys)
            {
                bool isCatVisible = false;
                float headerY = y;
                y += 20f;

                foreach (var row in _policyRows.Where(r => r.Category == cat))
                {
                    bool match = string.IsNullOrEmpty(search) || row.Name.ToLowerInvariant().Contains(search);
                    row.Button.isVisible = match;
                    row.CostLabel.isVisible = match;
                    if (match)
                    {
                        isCatVisible = true;
                        row.Button.relativePosition = new Vector3(5, y);
                        row.CostLabel.relativePosition = new Vector3(295, y + 3);
                        y += 26f;
                    }
                }
                _categoryHeaders[cat].isVisible = isCatVisible;
                if (isCatVisible)
                {
                    _categoryHeaders[cat].relativePosition = new Vector3(5, headerY);
                    y += 6f;
                }
                else
                {
                    y = headerY;
                }
            }
        }

        private void UpdateWhipFeedback()
        {
            var st = PoliticsState.Instance;
            if (st == null || !_baselineEconomicsAvailable || _financialSummaryCol == null) return;

            long weeklyCapitalCost = (_currentTabIndex == 1) ? (_enteredCapBudget / 12) : 0;
            long policyBalanceImpact = (_currentTabIndex == 0) ? CalculatePackageBalanceChange() : 0;
            long netWeeklyProjected = _liveTotalNetBalance + policyBalanceImpact - weeklyCapitalCost;

            string col1 = "<color=#ffff99><b>FISCAL IMPACT</b></color>\n\n";
            string curColor = _liveTotalNetBalance >= 0 ? "#00C851" : "#ff4444";
            col1 += $"Weekly Base:\n<color={curColor}><b>₡{_liveTotalNetBalance:N0}/wk</b></color>\n\n";
            if (_currentTabIndex == 0)
                col1 += $"Policy Change:\n<b>{FormatSignedBalanceChange(policyBalanceImpact)}</b>\n\n";
            else
                col1 += $"CapEx Amortize:\n<color=#ff4444><b>-₡{weeklyCapitalCost:N0}/wk</b></color>\n(over 12 wks)\n\n";
            col1 += "--------------------\n";
            string statusColor = netWeeklyProjected >= 0 ? "#00C851" : "#ff4444";
            string statusLabel = netWeeklyProjected >= 0 ? "SURPLUS" : "DEFICIT";
            col1 += $"Net Projected:\n<color={statusColor}><b>{statusLabel}\n₡{Math.Abs(netWeeklyProjected):N0}/wk</b></color>";
            _financialSummaryCol.text = col1;
            
            string col2 = "<color=#ffff99><b>COALITION WHIP</b></color>\n\n";
            if (st.CoalitionPartyIds != null && st.CoalitionPartyIds.Count > 0)
            {
                int leadPartyId = st.CoalitionPartyIds[0];
                foreach (int pId in st.CoalitionPartyIds)
                {
                    if (pId < 0 || pId >= Config.Parties.Length) continue;
                    var party = Config.Parties[pId];
                    bool isPmParty = (pId == leadPartyId);

                    // Scrutinize the proposal using identical ideological criteria across ALL parties:
                    string baseStance = (_currentTabIndex == 1) 
                        ? EvaluateCapitalStance(party, _selectedPortfolio, netWeeklyProjected)
                        : EvaluatePolicyStance(party);

                    string stance;
                    if (isPmParty)
                    {
                        long weeklyFiscalChange = _currentTabIndex == 1
                            ? -weeklyCapitalCost
                            : policyBalanceImpact;
                        MemberOfParliament chancellor =
                            CabinetEngine.FindMinister(MinistryRole.Chancellor);
                        int objections = Parliament.CalculateMpObjections(
                            chancellor,
                            null,
                            _currentTabIndex == 0 ? _draftPolicies : null,
                            _currentTabIndex == 1 ? _selectedPortfolio :
                                InfraPortfolioType.None,
                            netWeeklyProjected,
                            _currentTabIndex == 1 ? _enteredCapBudget : 0);
                        stance = CabinetEngine.GetChancellorBillResponse(
                            weeklyFiscalChange, objections);
                    }
                    else
                    {
                        stance = baseStance;
                    }

                    col2 += $"<b>{party.ShortName}:</b>\n  {stance}\n\n";
                }
            }
            else
            {
                col2 += "<color=#888888>No active coalition.</color>";
            }
            _coalitionWhipCol.text = col2;
        }

        private void SubmitPolicyBill()
        {
            isVisible = false;
            var st = PoliticsState.Instance;
            int bNo = st.NextBillNumber++;
            VoteType vType = _isConfidenceMotion ? VoteType.ConfidencePolicy : VoteType.StandardBill;
            long projectedNet = _liveTotalNetBalance + CalculatePackageBalanceChange();
            bool passed = Parliament.RunVote($"Bill C-{bNo} (Policy Package)", vType, null, _draftPolicies, projectedNet);
            if (passed)
            {
                ElectionEngine.ApplyPolicyPackage(_draftPolicies);
                // Persist the pre-capital baseline; capital amortization is applied
                // separately whenever the effective weekly balance is calculated.
                st.LastBudgetSurplus = projectedNet +
                    GetOngoingCapitalWeeklyCost(st);
                st.HasBudgetBaseline = true;
            }
            _isConfidenceMotion = false;
            UpdateConfidenceButton();
        }

        private void SubmitCapitalBill()
        {
            isVisible = false;
            var st = PoliticsState.Instance;
            int bNo = st.NextBillNumber++;
            string title = string.IsNullOrEmpty(_capTitleField.text) ? CapitalPrograms.GetDefaultBillName(_selectedPortfolio, bNo) : _capTitleField.text;
            
            long projectedNet = _liveTotalNetBalance - (_enteredCapBudget / 12);
            
            VoteType voteType = _isConfidenceMotion ? VoteType.ConfidenceCapitalProgram : VoteType.CapitalProgram;
            bool passed = Parliament.RunVote(title, voteType, null, null, projectedNet, -1, _selectedPortfolio, _enteredCapBudget);
            if (passed)
            {
                if (st.ActiveCapitalPrograms == null) st.ActiveCapitalPrograms = new List<CapitalProgramInstance>();
                st.ActiveCapitalPrograms.Add(new CapitalProgramInstance
                {
                    BillId = bNo,
                    Title = title,
                    Portfolio = _selectedPortfolio,
                    AuthorizedBudget = _enteredCapBudget,
                    SpentAmount = 0,
                    TotalDays = 84f, // 12 weeks
                    DaysRemaining = 84f
                });
                ElectionEngine.ShowToast($"CAPITAL PROGRAM ENACTED: {title} (₡{_enteredCapBudget:N0})");
                if (InfraTrackerUI.Instance != null)
                    InfraTrackerUI.Instance.IsDirty = true;
            }
            _isConfidenceMotion = false;
            UpdateConfidenceButton();
        }

        private long CalculatePackageBalanceChange()
        {
            long change = 0;
            var prev = PoliticsState.Instance?.AppliedVanillaPolicies ?? new List<DistrictPolicies.Policies>();
            foreach (var p in _draftPolicies) if (!prev.Contains(p)) change -= GetPolicyCost(p);
            foreach (var p in prev) if (!_draftPolicies.Contains(p)) change += GetPolicyCost(p);
            return change;
        }

        private string EvaluateCapitalStance(PartyDef party, InfraPortfolioType port, long projectedNet)
        {
            float econ = party.Ideology.x;
            if (projectedNet < -10000 && econ > 0f) return "<color=#ff4444>Opposes (Deficit)</color>";
            if (port == InfraPortfolioType.PublicTransit && econ < 0f) return "<color=#00C851>Favors Transit</color>";
            if (port == InfraPortfolioType.HighwaysAndInterchanges && econ > 0f) return "<color=#00C851>Favors Roads</color>";
            if (port == InfraPortfolioType.ParksAndMonuments && party.Ideology.y < 0f) return "<color=#00C851>Favors Parks</color>";
            if (port == InfraPortfolioType.Education && (econ < 0f || party.Ideology.y > 0f)) return "<color=#00C851>Favors Education</color>";
            return "<color=#00C851>Supports</color>";
        }

        private string EvaluatePolicyStance(PartyDef party)
        {
            int reversals = 0;
            if (party.VanillaPolicies != null) foreach (var p in party.VanillaPolicies) if (!_draftPolicies.Contains(p)) reversals++;
            if (party.OpposedPolicies != null) foreach (var p in party.OpposedPolicies) if (_draftPolicies.Contains(p)) reversals++;

            if (reversals >= 2) return "<color=#ff4444>Will Rebel</color>";
            if (reversals == 1) return "<color=#ffbb33>Unhappy (Risk)</color>";
            return "<color=#00C851>Supports</color>";
        }

        private long GetPolicyCost(DistrictPolicies.Policies p) 
        {
            long weeklyCost = 0;
            var em = EconomyManager.instance;
            if (em == null) return 0;
            
            if (p == DistrictPolicies.Policies.FreeTransport) em.GetIncomeAndExpenses(ItemClass.Service.PublicTransport, ItemClass.SubService.None, ItemClass.Level.None, out _, out weeklyCost);
            if (p == DistrictPolicies.Policies.EducationBoost) em.GetIncomeAndExpenses(ItemClass.Service.Education, ItemClass.SubService.None, ItemClass.Level.None, out _, out weeklyCost);

            return weeklyCost / 100;
        }
        
        private void SelectPortfolio(InfraPortfolioType port) 
        {
            _selectedPortfolio = port;
            int bNo = PoliticsState.Instance != null ? PoliticsState.Instance.NextBillNumber : 101;
            if (_capTitleField != null) _capTitleField.text = CapitalPrograms.GetDefaultBillName(_selectedPortfolio, bNo);
            
            for (int i = 0; i < _portfolioButtons.Count; i++)
            {
                bool isSel = (i + 1) == (int)_selectedPortfolio;
                _portfolioButtons[i].text = isSel ? $"<color=#00C851>[X] {PortfolioNames[i]}</color>" : $"[ ] {PortfolioNames[i]}";
            }
            UpdateWhipFeedback();
        }

        private void UpdateCapWeeklyRate() 
        {
            if (_capWeeklyRateLabel != null)
                _capWeeklyRateLabel.text = $"Rate: <color=#ffbb33>≈₡{_enteredCapBudget / 12:N0}/wk</color> (12 wks)";
        }
        
        private void UpdateConfidenceButton()
        {
            string text = _isConfidenceMotion
                ? "<color=#ff4444>[X] Matter of Confidence</color>"
                : "[ ] Matter of Confidence";
            if (_confBtn != null) _confBtn.text = text;
            if (_capConfBtn != null) _capConfBtn.text = text;
        }
        private void UpdatePolicyRowVisuals(PolicyRow row) { if (row?.Button != null) row.Button.text = _draftPolicies.Contains(row.Policy) ? $"[X] {row.Name}" : $"[ ] {row.Name}"; }
        
        private Dictionary<string, List<DistrictPolicies.Policies>> GetCategorizedPolicies() 
        {
            var categories = new Dictionary<string, List<DistrictPolicies.Policies>> { { "Services", new List<DistrictPolicies.Policies>() }, { "Taxation", new List<DistrictPolicies.Policies>() }, { "City Planning", new List<DistrictPolicies.Policies>() } };
            foreach (DistrictPolicies.Policies pol in Enum.GetValues(typeof(DistrictPolicies.Policies)))
            {
                if (pol == DistrictPolicies.Policies.None || pol == DistrictPolicies.Policies.Reserved) continue;
                string pName = pol.ToString();
                if (pName.Contains("Tax")) categories["Taxation"].Add(pol);
                else if (pName.Contains("HeavyTraffic") || pName.Contains("Transport") || pName.Contains("Housing") || pName.Contains("Ban")) categories["City Planning"].Add(pol);
                else categories["Services"].Add(pol);
            }
            return categories;
        }

        private string FormatSignedBalanceChange(long change, bool invertColor = false)
        {
            if (change == 0) return "<color=#888888>₡0/wk</color>";
            bool isPositive = change > 0;
            bool green = invertColor ? !isPositive : isPositive;
            string color = green ? "#00C851" : "#ff4444";
            string sign = isPositive ? "+" : "-";
            return $"<color={color}>{sign}₡{Math.Abs(change):N0}/wk</color>";
        }
        
        private void MakeDraggable()
        {
            var handle = AddUIComponent<UIDragHandle>();
            handle.target = this;
            handle.size = this.size;
            handle.relativePosition = Vector3.zero;
        }

        private UIButton CreateButton(UIComponent parent, string text, Vector2 size, Vector3 pos)
        {
            var btn = parent.AddUIComponent<UIButton>();
            btn.text = text;
            btn.size = size;
            btn.relativePosition = pos;
            btn.normalBgSprite = "ButtonMenu";
            btn.hoveredBgSprite = "ButtonMenuHovered";
            btn.pressedBgSprite = "ButtonMenuPressed";
            btn.textScale = 0.85f;
            btn.processMarkup = true;
            return btn;
        }

        private UILabel CreateLabel(UIComponent parent, string text, Vector3 pos, Vector2? size = null)
        {
            var lbl = parent.AddUIComponent<UILabel>();
            lbl.relativePosition = pos;
            if (size.HasValue)
            {
                lbl.autoSize = false;
                lbl.size = size.Value;
            }
            lbl.wordWrap = true;
            lbl.processMarkup = true;
            lbl.text = text;
            lbl.isInteractive = false;
            return lbl;
        }

        private UITextField CreateTextField(UIComponent parent, string text, Vector2 size, Vector3 pos)
        {
            var tf = parent.AddUIComponent<UITextField>();
            tf.text = text;
            tf.size = size;
            tf.relativePosition = pos;
            tf.normalBgSprite = "TextFieldPanel";
            tf.hoveredBgSprite = "TextFieldPanelHovered";
            tf.focusedBgSprite = "TextFieldPanel";
            tf.selectionSprite = "EmptySprite";
            tf.builtinKeyNavigation = true;
            tf.isInteractive = true;
            tf.readOnly = false;
            tf.canFocus = true;
            tf.textColor = new Color32(0, 0, 0, 255);
            tf.padding = new RectOffset(6, 6, 6, 6);
            return tf;
        }
        
        private UIScrollbar CreateScrollbar(UIComponent parent, Vector3 pos, float height)
        {
            var scrollbar = parent.AddUIComponent<UIScrollbar>();
            scrollbar.relativePosition = pos;
            scrollbar.size = new Vector2(12, height);
            scrollbar.orientation = UIOrientation.Vertical;
            
            var track = scrollbar.AddUIComponent<UISlicedSprite>();
            track.relativePosition = Vector3.zero; 
            track.size = scrollbar.size; 
            track.spriteName = "ScrollbarTrack";
            
            var thumb = track.AddUIComponent<UISlicedSprite>();
            thumb.relativePosition = Vector3.zero; 
            thumb.size = new Vector2(12, 40); 
            thumb.spriteName = "ScrollbarThumb";
            
            scrollbar.trackObject = track;
            scrollbar.thumbObject = thumb;
            return scrollbar;
        }
    }
}
