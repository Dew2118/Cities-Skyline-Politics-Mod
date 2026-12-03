using System;
using System.Collections.Generic;
using ColossalFramework.UI;
using ColossalFramework;
using UnityEngine;
using System.Reflection;

namespace PoliticsMod
{
    public class BudgetPanel : UIPanel
    {
        private static BudgetPanel _instance;

        public static void OpenPanel()
        {
            if (_instance == null)
            {
                var view = UIView.GetAView();
                _instance = view.AddUIComponent(typeof(BudgetPanel)) as BudgetPanel;
            }
            else
            {
                _instance.LoadBaseline();
            }
            PoliticsState.Instance.IsBudgetPanelOpen = true;
            _instance.isVisible = true;
            _instance.BringToFront();
        }

        private UILabel _feedbackLabel;
        private UILabel _projectionLabel;
        private PolicyModifiers _draftMods;
        private Dictionary<string, UILabel> _valueLabels = new Dictionary<string, UILabel>();
        private Dictionary<string, UILabel> _flatLabels = new Dictionary<string, UILabel>();
        private Dictionary<string, UILabel> _impactLabels = new Dictionary<string, UILabel>();
        private UIScrollablePanel _scrollBody;
        private long _liveResTax, _liveComTax, _liveIndTax, _liveOffTax;
        private long _liveEduExp, _liveHeaExp, _livePolExp, _liveFirExp;
        private long _liveEleExp, _liveWatExp, _liveGarExp, _liveTraExp;
        private long _liveBeaExp, _liveRoaExp, _liveInBExp;
        private long _livePolicyExp;
        private long _liveTraInc, _liveRoaInc, _livePlayerIndInc, _livePlayerIndExp;
        private MethodInfo _getIncomeAndExpensesMethod;

        public override void Start()
        {
            base.Start();
            width = 850;
            height = 700;
            backgroundSprite = "MenuPanel2";
            canFocus = true;
            isInteractive = true;
            relativePosition = new Vector3(200, 100);

            var handle = AddUIComponent<UIDragHandle>();
            handle.target = this;
            handle.size = this.size;
            handle.relativePosition = Vector3.zero;

            var title = AddUIComponent<UILabel>();
            title.text = "Draft Mid-Term Budget (Confidence Vote)";
            title.textScale = 1.1f;
            title.relativePosition = new Vector3(15, 15);

            _feedbackLabel = AddUIComponent<UILabel>();
            _feedbackLabel.relativePosition = new Vector3(500, 60);
            _feedbackLabel.size = new Vector2(330, height - 160);
            _feedbackLabel.wordWrap = true;
            _feedbackLabel.textScale = 0.9f;
            _feedbackLabel.processMarkup = true;

            _scrollBody = AddUIComponent<UIScrollablePanel>();
            _scrollBody.relativePosition = new Vector3(15, 60);
            _scrollBody.size = new Vector2(460, height - 160);
            _scrollBody.clipChildren = true;
            _scrollBody.scrollWheelDirection = UIOrientation.Vertical;
            _scrollBody.builtinKeyNavigation = true;

            var scrollBar = AddUIComponent<UIScrollbar>();
            scrollBar.relativePosition = new Vector3(480, 60);
            scrollBar.size = new Vector2(12, height - 160);
            scrollBar.orientation = UIOrientation.Vertical;
            scrollBar.stepSize = 35f;
            scrollBar.incrementAmount = 70f;
            var track = scrollBar.AddUIComponent<UISlicedSprite>();
            track.relativePosition = Vector3.zero; track.size = scrollBar.size; track.spriteName = "ScrollbarTrack";
            var thumb = track.AddUIComponent<UISlicedSprite>();
            thumb.relativePosition = Vector3.zero; thumb.size = new Vector2(12, 40); thumb.spriteName = "ScrollbarThumb";
            scrollBar.trackObject = track; scrollBar.thumbObject = thumb;
            _scrollBody.verticalScrollbar = scrollBar;
            _scrollBody.eventMouseWheel += (c, e) => _scrollBody.scrollPosition = new Vector2(0, Mathf.Max(0f, _scrollBody.scrollPosition.y - e.wheelDelta * 40f));

            _projectionLabel = AddUIComponent<UILabel>();
            _projectionLabel.relativePosition = new Vector3(15, height - 90);
            _projectionLabel.size = new Vector2(460, 30);
            _projectionLabel.textScale = 0.9f;
            _projectionLabel.processMarkup = true;

            var submitBtn = AddUIComponent<UIButton>();
            submitBtn.text = "Present Budget to Parliament";
            submitBtn.size = new Vector2(300, 40);
            submitBtn.relativePosition = new Vector3((width - 300) / 2, height - 50);
            submitBtn.normalBgSprite = "ButtonMenu";
            submitBtn.hoveredBgSprite = "ButtonMenuHovered";
            submitBtn.pressedBgSprite = "ButtonMenuPressed";
            submitBtn.eventClick += (c, p) => SubmitBudget();

            LoadBaseline();
        }

        public void LoadBaseline()
        {
            if (_scrollBody == null) return;
            _scrollBody.scrollPosition = Vector2.zero;
            
            GetNativeEconomy(ItemClass.Service.Residential, out _liveResTax, out _);
            GetNativeEconomy(ItemClass.Service.Commercial, out _liveComTax, out _);
            GetNativeEconomy(ItemClass.Service.Industrial, out _liveIndTax, out _liveInBExp);
            GetNativeEconomy(ItemClass.Service.Office, out _liveOffTax, out _);
            GetNativeEconomy(ItemClass.Service.Education, out _, out _liveEduExp);
            GetNativeEconomy(ItemClass.Service.HealthCare, out _, out _liveHeaExp);
            GetNativeEconomy(ItemClass.Service.PoliceDepartment, out _, out _livePolExp);
            GetNativeEconomy(ItemClass.Service.FireDepartment, out _, out _liveFirExp);
            GetNativeEconomy(ItemClass.Service.Electricity, out _, out _liveEleExp);
            GetNativeEconomy(ItemClass.Service.Water, out _, out _liveWatExp);
            GetNativeEconomy(ItemClass.Service.Garbage, out _, out _liveGarExp);
            GetNativeEconomy(ItemClass.Service.Beautification, out _, out _liveBeaExp);
            GetNativeEconomy(ItemClass.Service.PublicTransport, out _liveTraInc, out _liveTraExp);
            GetNativeEconomy(ItemClass.Service.Road, out _liveRoaInc, out _liveRoaExp);
            GetNativeEconomy(ItemClass.Service.PlayerIndustry, out _livePlayerIndInc, out _livePlayerIndExp);
            _livePolicyExp = GetLivePolicyExpenses();

            var st = PoliticsState.Instance;
            _draftMods = new PolicyModifiers();
            if (st.CoalitionPartyIds != null && st.CoalitionPartyIds.Count > 0)
            {
                var main = Config.Parties[st.CoalitionPartyIds[0]].Modifiers;
                _draftMods.TaxDeltaRes = main.TaxDeltaRes / 4; _draftMods.TaxDeltaCom = main.TaxDeltaCom / 4;
                _draftMods.TaxDeltaInd = main.TaxDeltaInd / 4; _draftMods.TaxDeltaOff = main.TaxDeltaOff / 4;
                _draftMods.BudgetDeltaEducation = main.BudgetDeltaEducation / 4; _draftMods.BudgetDeltaHealth = main.BudgetDeltaHealth / 4;
                _draftMods.BudgetDeltaPolice = main.BudgetDeltaPolice / 4; _draftMods.BudgetDeltaFire = main.BudgetDeltaFire / 4;
                _draftMods.BudgetDeltaElectricity = main.BudgetDeltaElectricity / 4; _draftMods.BudgetDeltaWater = main.BudgetDeltaWater / 4;
                _draftMods.BudgetDeltaGarbage = main.BudgetDeltaGarbage / 4; _draftMods.BudgetDeltaTransport = main.BudgetDeltaTransport / 4;
                _draftMods.BudgetDeltaBeautification = main.BudgetDeltaBeautification / 4; _draftMods.BudgetDeltaRoads = main.BudgetDeltaRoads / 4;
                _draftMods.BudgetDeltaIndustry = main.BudgetDeltaIndustry / 4;
            }

            foreach (Transform t in _scrollBody.transform) Destroy(t.gameObject);
            _valueLabels.Clear(); _flatLabels.Clear(); _impactLabels.Clear();

            float y = 5f;
            
            CreateSlider("Residential Tax", ref y, () => _draftMods.TaxDeltaRes, (v) => _draftMods.TaxDeltaRes = v, GetTax(ItemClass.Service.Residential, ItemClass.SubService.ResidentialLow));
            CreateSlider("Commercial Tax", ref y, () => _draftMods.TaxDeltaCom, (v) => _draftMods.TaxDeltaCom = v, GetTax(ItemClass.Service.Commercial, ItemClass.SubService.CommercialLow));
            CreateSlider("Industrial Tax", ref y, () => _draftMods.TaxDeltaInd, (v) => _draftMods.TaxDeltaInd = v, GetTax(ItemClass.Service.Industrial));
            CreateSlider("Office Tax", ref y, () => _draftMods.TaxDeltaOff, (v) => _draftMods.TaxDeltaOff = v, GetTax(ItemClass.Service.Office));
            y += 10f;

            CreateSlider("Electricity Budget", ref y, () => _draftMods.BudgetDeltaElectricity, (v) => _draftMods.BudgetDeltaElectricity = v, GetBud(ItemClass.Service.Electricity));
            CreateSlider("Water Budget", ref y, () => _draftMods.BudgetDeltaWater, (v) => _draftMods.BudgetDeltaWater = v, GetBud(ItemClass.Service.Water));
            CreateSlider("Garbage Budget", ref y, () => _draftMods.BudgetDeltaGarbage, (v) => _draftMods.BudgetDeltaGarbage = v, GetBud(ItemClass.Service.Garbage));
            CreateSlider("Healthcare Budget", ref y, () => _draftMods.BudgetDeltaHealth, (v) => _draftMods.BudgetDeltaHealth = v, GetBud(ItemClass.Service.HealthCare));
            CreateSlider("Fire Dept. Budget", ref y, () => _draftMods.BudgetDeltaFire, (v) => _draftMods.BudgetDeltaFire = v, GetBud(ItemClass.Service.FireDepartment));
            CreateSlider("Police Dept. Budget", ref y, () => _draftMods.BudgetDeltaPolice, (v) => _draftMods.BudgetDeltaPolice = v, GetBud(ItemClass.Service.PoliceDepartment));
            CreateSlider("Education Budget", ref y, () => _draftMods.BudgetDeltaEducation, (v) => _draftMods.BudgetDeltaEducation = v, GetBud(ItemClass.Service.Education));
            CreateSlider("Parks/Plazas Budget", ref y, () => _draftMods.BudgetDeltaBeautification, (v) => _draftMods.BudgetDeltaBeautification = v, GetBud(ItemClass.Service.Beautification));
            CreateSlider("DLC Industry Budget", ref y, () => _draftMods.BudgetDeltaIndustry, (v) => _draftMods.BudgetDeltaIndustry = v, GetBud(ItemClass.Service.PlayerIndustry));
            CreateSlider("Roads Budget", ref y, () => _draftMods.BudgetDeltaRoads, (v) => _draftMods.BudgetDeltaRoads = v, GetBud(ItemClass.Service.Road));
            CreateSlider("Transit Budget", ref y, () => _draftMods.BudgetDeltaTransport, (v) => _draftMods.BudgetDeltaTransport = v, GetBud(ItemClass.Service.PublicTransport));
            y += 10f;
            
            CreateReadOnlyRow("DLC Industry Income", ref y, _livePlayerIndInc, "Fixed / External");
            CreateReadOnlyRow("Transit Income", ref y, _liveTraInc, "Fixed / External");
            CreateReadOnlyRow("Toll Road Income", ref y, _liveRoaInc, "Fixed / External");
            
            UpdateUI();
        }
        
        #region Helper Methods
        private int GetTax(ItemClass.Service s, ItemClass.SubService ss = ItemClass.SubService.None) => Singleton<EconomyManager>.instance.GetTaxRate(s, ss, ItemClass.Level.None);
        
        private int GetBud(ItemClass.Service service)
        {
            var economy = Singleton<EconomyManager>.instance;
            ItemClass.SubService[] subServices = ElectionEngine.GetBudgetSubservices(service);
            if (subServices.Length == 0)
                return economy.GetBudget(service, ItemClass.SubService.None, false);

            int total = 0;
            int count = 0;
            foreach (ItemClass.SubService subService in subServices)
            {
                int budget = economy.GetBudget(service, subService, false);
                if (budget <= 0) continue;
                total += budget;
                count++;
            }
            return count > 0 ? Mathf.RoundToInt((float)total / count) : 0;
        }

        private long GetLivePolicyExpenses()
        {
            try
            {
                var em = Singleton<EconomyManager>.instance;
                if (em == null) return 0;
                
                MethodInfo policyMethod = typeof(EconomyManager).GetMethod("GetPolicyExpenses", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (policyMethod != null)
                {
                    long rawPolicyCents = (long)policyMethod.Invoke(em, null);
                    return rawPolicyCents / 100;
                }
            }
            catch (Exception ex)
            {
                PoliticsUserMod.Log("[PoliticsMod ERROR] GetLivePolicyExpenses Failed: " + ex.Message);
            }
            return 0;
        }

        private void CreateSlider(string label, ref float y, Func<int> getter, Action<int> setter, int currentVal)
        {
            var lbl = _scrollBody.AddUIComponent<UILabel>();
            lbl.text = $"{label} ({currentVal})";
            lbl.relativePosition = new Vector3(10, y + 5);
            lbl.textScale = 0.75f;
            lbl.size = new Vector2(150, 20);

            var slider = _scrollBody.AddUIComponent<UISlider>();
            slider.size = new Vector2(110, 12);
            slider.relativePosition = new Vector3(165, y + 8);
            slider.backgroundSprite = "ScrollbarTrack";
            slider.minValue = -30; slider.maxValue = 30; slider.stepSize = 1;
            var thumb = slider.AddUIComponent<UISlicedSprite>();
            thumb.size = new Vector2(12, 16); thumb.relativePosition = Vector3.zero; thumb.spriteName = "ScrollbarThumb";
            slider.thumbObject = thumb;

            var valLbl = _scrollBody.AddUIComponent<UILabel>();
            valLbl.text = getter().ToString("+0;-#;0");
            valLbl.relativePosition = new Vector3(285, y + 5);
            valLbl.textScale = 0.75f;
            _valueLabels[label] = valLbl;

            var flatLbl = _scrollBody.AddUIComponent<UILabel>();
            flatLbl.text = "";
            flatLbl.relativePosition = new Vector3(320, y + 5);
            flatLbl.textScale = 0.75f;
            _flatLabels[label] = flatLbl;

            var impactLbl = _scrollBody.AddUIComponent<UILabel>();
            impactLbl.text = "";
            impactLbl.relativePosition = new Vector3(395, y + 5);
            impactLbl.textScale = 0.75f;
            impactLbl.processMarkup = true;
            _impactLabels[label] = impactLbl;

            slider.value = getter();
            
            slider.eventValueChanged += (c, val) => 
            {
                int intVal = Mathf.RoundToInt(val);
                setter(intVal);
                valLbl.text = intVal.ToString("+0;-#;0");
                UpdateUI();
            };
            y += 35f;
        }

        private void CreateReadOnlyRow(string label, ref float y, long currentVal, string subText)
        {
            var lbl = _scrollBody.AddUIComponent<UILabel>();
            lbl.text = label;
            lbl.relativePosition = new Vector3(10, y + 5);
            lbl.textScale = 0.75f;
            lbl.size = new Vector2(150, 20);

            var placeholder = _scrollBody.AddUIComponent<UILabel>();
            placeholder.text = subText;
            placeholder.textColor = new Color32(150, 150, 150, 255);
            placeholder.relativePosition = new Vector3(165, y + 5);
            placeholder.textScale = 0.65f;

            var flatLbl = _scrollBody.AddUIComponent<UILabel>();
            flatLbl.text = $"₡{currentVal:N0}";
            flatLbl.relativePosition = new Vector3(320, y + 5);
            flatLbl.textScale = 0.75f;
            _flatLabels[label] = flatLbl;

            var impactLbl = _scrollBody.AddUIComponent<UILabel>();
            impactLbl.text = "";
            impactLbl.relativePosition = new Vector3(395, y + 5);
            impactLbl.textScale = 0.75f;
            impactLbl.processMarkup = true;
            _impactLabels[label] = impactLbl;

            y += 30f;
        }
        
        private void SubmitBudget()
        {
            isVisible = false;
            var st = PoliticsState.Instance;
            st.IsBudgetPanelOpen = false;

            PolicyModifiers diff = _draftMods;

            CalculateEconomics(out long _, out long finalProj);
            int billNo = st.NextBillNumber++;
            
            bool passed = Parliament.RunVote($"Bill C-{billNo} (Mid-Term Budget)", VoteType.Budget, _draftMods, null, finalProj);

            if (passed)
            {
                for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
                {
                    int pId = st.CoalitionPartyIds[i];
                    var party = Config.Parties[pId];
                    int reversals = CountBudgetReversals(_draftMods, party.Modifiers);
                    
                    st.BrokenPromises[pId] += reversals;
                }
                st.LastBudgetSurplus = finalProj;
                st.HasBudgetBaseline = true;
                ElectionEngine.ShowToast("BUDGET PASSED! Parliament approved the bill.");
                ElectionEngine.ApplyBudgetDeltas(diff);
            }
        }
        
        private void GetNativeEconomy(ItemClass.Service service, out long income, out long expense)
        {
            income = 0;
            expense = 0;
            try
            {
                var em = Singleton<EconomyManager>.instance;
                if (em == null) return;

                if (_getIncomeAndExpensesMethod == null)
                {
                    Type[] parameterTypes = { typeof(ItemClass.Service), typeof(ItemClass.SubService), typeof(ItemClass.Level), typeof(long).MakeByRefType(), typeof(long).MakeByRefType() };
                    _getIncomeAndExpensesMethod = typeof(EconomyManager).GetMethod("GetIncomeAndExpenses", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, parameterTypes, null);
                }

                if (_getIncomeAndExpensesMethod == null)
                    throw new MissingMethodException(typeof(EconomyManager).FullName, "GetIncomeAndExpenses");

                long totalIncomeCents = 0;
                long totalExpenseCents = 0;
                if (service == ItemClass.Service.PublicTransport)
                {
                    foreach (ItemClass.SubService subService in ElectionEngine.GetBudgetSubservices(service))
                    {
                        object[] parameters = { service, subService, ItemClass.Level.None, 0L, 0L };
                        _getIncomeAndExpensesMethod.Invoke(em, parameters);
                        totalIncomeCents += (long)parameters[3];
                        totalExpenseCents += (long)parameters[4];
                    }
                }
                else
                {
                    object[] parameters = { service, ItemClass.SubService.None, ItemClass.Level.None, 0L, 0L };
                    _getIncomeAndExpensesMethod.Invoke(em, parameters);
                    totalIncomeCents = (long)parameters[3];
                    totalExpenseCents = (long)parameters[4];
                }

                income = totalIncomeCents / 100;
                expense = totalExpenseCents / 100;
            }
            catch (Exception ex)
            {
                PoliticsUserMod.Log("[PoliticsMod ERROR] GetNativeEconomy Failed: " + ex.Message);
            }
        }

        private void CalculateEconomics(out long projectedChange, out long finalProj)
        {
            var st = PoliticsState.Instance;
            Func<long, int, float> calcTaxChange = (liveVal, delta) => { int curRate = GetTax(ItemClass.Service.Residential, ItemClass.SubService.ResidentialLow); if (curRate <= 0) curRate = 12; return liveVal * ((float)delta / curRate); };
            Func<long, int, float> calcBudChange = (liveVal, delta) => liveVal * ((float)delta / 100f);
            
            long dRes = (long)calcTaxChange(_liveResTax, _draftMods.TaxDeltaRes);
            long dCom = (long)calcTaxChange(_liveComTax, _draftMods.TaxDeltaCom);
            long dInd = (long)calcTaxChange(_liveIndTax, _draftMods.TaxDeltaInd);
            long dOff = (long)calcTaxChange(_liveOffTax, _draftMods.TaxDeltaOff);
            long dEdu = (long)calcBudChange(_liveEduExp, _draftMods.BudgetDeltaEducation);
            long dHea = (long)calcBudChange(_liveHeaExp, _draftMods.BudgetDeltaHealth);
            long dPol = (long)calcBudChange(_livePolExp, _draftMods.BudgetDeltaPolice);
            long dFir = (long)calcBudChange(_liveFirExp, _draftMods.BudgetDeltaFire);
            long dEle = (long)calcBudChange(_liveEleExp, _draftMods.BudgetDeltaElectricity);
            long dWat = (long)calcBudChange(_liveWatExp, _draftMods.BudgetDeltaWater);
            long dGar = (long)calcBudChange(_liveGarExp, _draftMods.BudgetDeltaGarbage);
            long dTra = (long)calcBudChange(_liveTraExp, _draftMods.BudgetDeltaTransport);
            long dBea = (long)calcBudChange(_liveBeaExp, _draftMods.BudgetDeltaBeautification);
            long dRoa = (long)calcBudChange(_liveRoaExp, _draftMods.BudgetDeltaRoads);
            long dIndustry = (long)calcBudChange(_livePlayerIndExp, _draftMods.BudgetDeltaIndustry);
            
            long totalTaxChange = dRes + dCom + dInd + dOff;
            long totalBudChange = dEdu + dHea + dPol + dFir + dEle + dWat + dGar + dTra + dBea + dRoa + dIndustry;
            projectedChange = totalTaxChange - totalBudChange;
            
            long liveTotalIncome = _liveResTax + _liveComTax + _liveIndTax + _liveOffTax + _liveTraInc + _liveRoaInc + _livePlayerIndInc;
            long liveTotalExpense = _liveEduExp + _liveHeaExp + _livePolExp + _liveFirExp + _liveEleExp + _liveWatExp + _liveGarExp + _liveTraExp + _liveBeaExp + _liveRoaExp + _livePolicyExp + _livePlayerIndExp;
            finalProj = (liveTotalIncome - liveTotalExpense) + projectedChange;

            if (_impactLabels.TryGetValue("Residential Tax", out UILabel lbRes)) lbRes.text = FormatImpact(dRes, false);
            if (_impactLabels.TryGetValue("Commercial Tax", out UILabel lbCom)) lbCom.text = FormatImpact(dCom, false);
            if (_impactLabels.TryGetValue("Industrial Tax", out UILabel lbInd)) lbInd.text = FormatImpact(dInd, false);
            if (_impactLabels.TryGetValue("Office Tax", out UILabel lbOff)) lbOff.text = FormatImpact(dOff, false);
            
            if (_impactLabels.TryGetValue("Electricity Budget", out UILabel lEle)) lEle.text = FormatImpact(dEle, true);
            if (_impactLabels.TryGetValue("Water Budget", out UILabel lWat)) lWat.text = FormatImpact(dWat, true);
            if (_impactLabels.TryGetValue("Garbage Budget", out UILabel lGar)) lGar.text = FormatImpact(dGar, true);
            if (_impactLabels.TryGetValue("Healthcare Budget", out UILabel lHea)) lHea.text = FormatImpact(dHea, true);
            if (_impactLabels.TryGetValue("Fire Dept. Budget", out UILabel lFir)) lFir.text = FormatImpact(dFir, true);
            if (_impactLabels.TryGetValue("Police Dept. Budget", out UILabel lPol)) lPol.text = FormatImpact(dPol, true);
            if (_impactLabels.TryGetValue("Education Budget", out UILabel lEdu)) lEdu.text = FormatImpact(dEdu, true);
            if (_impactLabels.TryGetValue("Parks/Plazas Budget", out UILabel lBea)) lBea.text = FormatImpact(dBea, true);
            if (_impactLabels.TryGetValue("DLC Industry Budget", out UILabel lIndustry)) lIndustry.text = FormatImpact(dIndustry, true);
            if (_impactLabels.TryGetValue("Roads Budget", out UILabel lRoa)) lRoa.text = FormatImpact(dRoa, true);
            if (_impactLabels.TryGetValue("Transit Budget", out UILabel lTra)) lTra.text = FormatImpact(dTra, true);
            
            if (_impactLabels.TryGetValue("Transit Income", out UILabel lTraInc)) lTraInc.text = FormatImpact(0, false);
            if (_impactLabels.TryGetValue("Toll Road Income", out UILabel lRoaInc)) lRoaInc.text = FormatImpact(0, false);
        }

        private void UpdateUI()
        {
            if (_valueLabels.TryGetValue("Residential Tax", out UILabel lblRes)) lblRes.text = _draftMods.TaxDeltaRes.ToString("+0;-#;0");
            if (_valueLabels.TryGetValue("Commercial Tax", out UILabel lblCom)) lblCom.text = _draftMods.TaxDeltaCom.ToString("+0;-#;0");
            if (_valueLabels.TryGetValue("Industrial Tax", out UILabel lblInd)) lblInd.text = _draftMods.TaxDeltaInd.ToString("+0;-#;0");
            if (_valueLabels.TryGetValue("Office Tax", out UILabel lblOff)) lblOff.text = _draftMods.TaxDeltaOff.ToString("+0;-#;0");
            
            if (_valueLabels.TryGetValue("Electricity Budget", out UILabel lblEle)) lblEle.text = _draftMods.BudgetDeltaElectricity.ToString("+0;-#;0");
            if (_valueLabels.TryGetValue("Water Budget", out UILabel lblWat)) lblWat.text = _draftMods.BudgetDeltaWater.ToString("+0;-#;0");
            if (_valueLabels.TryGetValue("Garbage Budget", out UILabel lblGar)) lblGar.text = _draftMods.BudgetDeltaGarbage.ToString("+0;-#;0");
            if (_valueLabels.TryGetValue("Healthcare Budget", out UILabel lblHea)) lblHea.text = _draftMods.BudgetDeltaHealth.ToString("+0;-#;0");
            if (_valueLabels.TryGetValue("Fire Dept. Budget", out UILabel lblFir)) lblFir.text = _draftMods.BudgetDeltaFire.ToString("+0;-#;0");
            if (_valueLabels.TryGetValue("Police Dept. Budget", out UILabel lblPol)) lblPol.text = _draftMods.BudgetDeltaPolice.ToString("+0;-#;0");
            if (_valueLabels.TryGetValue("Education Budget", out UILabel lblEdu)) lblEdu.text = _draftMods.BudgetDeltaEducation.ToString("+0;-#;0");
            if (_valueLabels.TryGetValue("Parks/Plazas Budget", out UILabel lblBea)) lblBea.text = _draftMods.BudgetDeltaBeautification.ToString("+0;-#;0");
            if (_valueLabels.TryGetValue("DLC Industry Budget", out UILabel lblInB)) lblInB.text = _draftMods.BudgetDeltaIndustry.ToString("+0;-#;0");
            if (_valueLabels.TryGetValue("Roads Budget", out UILabel lblRoa)) lblRoa.text = _draftMods.BudgetDeltaRoads.ToString("+0;-#;0");
            if (_valueLabels.TryGetValue("Transit Budget", out UILabel lblTra)) lblTra.text = _draftMods.BudgetDeltaTransport.ToString("+0;-#;0");
            
            if (_flatLabels.TryGetValue("Residential Tax", out UILabel fRes)) fRes.text = $"₡{_liveResTax:N0}";
            if (_flatLabels.TryGetValue("Commercial Tax", out UILabel fCom)) fCom.text = $"₡{_liveComTax:N0}";
            if (_flatLabels.TryGetValue("Industrial Tax", out UILabel fInd)) fInd.text = $"₡{_liveIndTax:N0}";
            if (_flatLabels.TryGetValue("Office Tax", out UILabel fOff)) fOff.text = $"₡{_liveOffTax:N0}";
            
            if (_flatLabels.TryGetValue("Electricity Budget", out UILabel fEle)) fEle.text = $"₡{_liveEleExp:N0}";
            if (_flatLabels.TryGetValue("Water Budget", out UILabel fWat)) fWat.text = $"₡{_liveWatExp:N0}";
            if (_flatLabels.TryGetValue("Garbage Budget", out UILabel fGar)) fGar.text = $"₡{_liveGarExp:N0}";
            if (_flatLabels.TryGetValue("Healthcare Budget", out UILabel fHea)) fHea.text = $"₡{_liveHeaExp:N0}";
            if (_flatLabels.TryGetValue("Fire Dept. Budget", out UILabel fFir)) fFir.text = $"₡{_liveFirExp:N0}";
            if (_flatLabels.TryGetValue("Police Dept. Budget", out UILabel fPol)) fPol.text = $"₡{_livePolExp:N0}";
            if (_flatLabels.TryGetValue("Education Budget", out UILabel fEdu)) fEdu.text = $"₡{_liveEduExp:N0}";
            if (_flatLabels.TryGetValue("Parks/Plazas Budget", out UILabel fBea)) fBea.text = $"₡{_liveBeaExp:N0}";
            if (_flatLabels.TryGetValue("DLC Industry Budget", out UILabel fInB)) fInB.text = $"₡{_livePlayerIndExp:N0}";
            if (_flatLabels.TryGetValue("Roads Budget", out UILabel fRoa)) fRoa.text = $"₡{_liveRoaExp:N0}";
            if (_flatLabels.TryGetValue("Transit Budget", out UILabel fTra)) fTra.text = $"₡{_liveTraExp:N0}";
            
            if (_flatLabels.TryGetValue("DLC Industry Income", out UILabel fDlcInc)) fDlcInc.text = $"₡{_livePlayerIndInc:N0}";
            if (_flatLabels.TryGetValue("Transit Income", out UILabel fTraInc)) fTraInc.text = $"₡{_liveTraInc:N0}";
            if (_flatLabels.TryGetValue("Toll Road Income", out UILabel fRoaInc)) fRoaInc.text = $"₡{_liveRoaInc:N0}";
            
            CalculateEconomics(out long _, out long finalProj);
            string projColor = finalProj >= 0 ? "#00C851" : "#ff4444";
            string projSign = finalProj >= 0 ? "+" : "";
            _projectionLabel.text = $"Projected Weekly Balance: <color={projColor}><b>{projSign}{finalProj:N0} ₡</b></color>";
            UpdateWhipFeedback();
        }

        private string FormatImpact(long val, bool invertColor = false)
        {
            if (val == 0) return "<color=#888888>₡0</color>";
            bool isPositive = val > 0;
            bool green = invertColor ? !isPositive : isPositive;
            string color = green ? "#00C851" : "#ff4444";
            string sign = isPositive ? "+" : "-";
            return $"<color={color}>{sign}₡{Math.Abs(val):N0}</color>";
        }

        private void UpdateWhipFeedback()
        {
            var st = PoliticsState.Instance;
            if (st.CoalitionPartyIds == null || st.CoalitionPartyIds.Count == 0) return;
            string feedback = "<color=#ffffff><b>COALITION WHIP FEEDBACK:</b></color>\n\n";
            for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
            {
                var party = Config.Parties[st.CoalitionPartyIds[i]];
                int reversals = CountBudgetReversals(_draftMods, party.Modifiers);

                string stance;
                if (i == 0)
                {
                    MemberOfParliament chancellor =
                        CabinetEngine.FindMinister(MinistryRole.Chancellor);
                    int objections = Parliament.CalculateMpObjections(
                        chancellor, _draftMods, null, InfraPortfolioType.None,
                        0, 0);
                    stance = CabinetEngine.GetChancellorBudgetResponse(
                        _draftMods, party.Modifiers, objections);
                }
                else
                {
                    stance = reversals >= 3 ? "<color=#ff4444>Will Rebel (Opposes)</color>" : reversals >= 1 ? "<color=#ffbb33>Unhappy (May Abstain/Rebel)</color>" : "<color=#00C851>Supports</color>";
                }

                feedback += $"<b>{party.ShortName}:</b>\n  {stance}\n\n";
            }
            _feedbackLabel.text = feedback;
        }

        private int CountBudgetReversals(PolicyModifiers draft, PolicyModifiers party)
        {
            int reversals = 0;
            if (IsBrokenBudgetPromise(party.TaxDeltaRes, draft.TaxDeltaRes)) reversals++;
            if (IsBrokenBudgetPromise(party.TaxDeltaCom, draft.TaxDeltaCom)) reversals++;
            if (IsBrokenBudgetPromise(party.TaxDeltaInd, draft.TaxDeltaInd)) reversals++;
            if (IsBrokenBudgetPromise(party.TaxDeltaOff, draft.TaxDeltaOff)) reversals++;
            if (IsBrokenBudgetPromise(party.BudgetDeltaEducation, draft.BudgetDeltaEducation)) reversals++;
            if (IsBrokenBudgetPromise(party.BudgetDeltaHealth, draft.BudgetDeltaHealth)) reversals++;
            if (IsBrokenBudgetPromise(party.BudgetDeltaPolice, draft.BudgetDeltaPolice)) reversals++;
            if (IsBrokenBudgetPromise(party.BudgetDeltaFire, draft.BudgetDeltaFire)) reversals++;
            if (IsBrokenBudgetPromise(party.BudgetDeltaElectricity, draft.BudgetDeltaElectricity)) reversals++;
            if (IsBrokenBudgetPromise(party.BudgetDeltaWater, draft.BudgetDeltaWater)) reversals++;
            if (IsBrokenBudgetPromise(party.BudgetDeltaGarbage, draft.BudgetDeltaGarbage)) reversals++;
            if (IsBrokenBudgetPromise(party.BudgetDeltaTransport, draft.BudgetDeltaTransport)) reversals++;
            if (IsBrokenBudgetPromise(party.BudgetDeltaBeautification, draft.BudgetDeltaBeautification)) reversals++;
            if (IsBrokenBudgetPromise(party.BudgetDeltaRoads, draft.BudgetDeltaRoads)) reversals++;
            if (IsBrokenBudgetPromise(party.BudgetDeltaIndustry, draft.BudgetDeltaIndustry)) reversals++;
            return reversals;
        }

        private bool IsBrokenBudgetPromise(int campaignValue, int budgetValue)
        {
            bool reversed = (campaignValue < 0 && budgetValue > 0) || (campaignValue > 0 && budgetValue < 0);
            return reversed || Math.Abs((campaignValue / 4f) - budgetValue) >= 20f;
        }
        #endregion
    }
}
