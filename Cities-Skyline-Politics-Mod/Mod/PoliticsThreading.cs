using System;
using ColossalFramework;
using UnityEngine;
using ICities;

namespace PoliticsMod
{
    public class PoliticsThreading : ThreadingExtensionBase
    {
        private double _lastGameDays = -1.0;
        private bool _haveBaseline = false;
        private bool _refreshedActivePolicies;
        private int _lastCampaignFinanceDay = -1;
        private float _daysSinceDeficitCheck = 0f;

        // Adaptive AI timers
        private float _daysSincePlatformAdaptation = 0f;
        private float _daysSinceStabilityCheck = 0f;

        public override void OnUpdate(float realTimeDelta, float simulationTimeDelta)
        {
            var st = PoliticsState.Instance;
            if (st == null || !st.Initialized) return;

            // Ensure the Capital Program tracker UI is active and updated
            InfraTrackerUI.EnsureVisible();

            var simMgr = SimulationManager.instance;
            if (simMgr == null) return;

            if (simMgr.SimulationPaused)
            {
                _haveBaseline = false;
                return;
            }

            if (!_refreshedActivePolicies &&
                ElectionEngine.RefreshActiveCityPolicies(st))
                _refreshedActivePolicies = true;

            double nowDays;
            try
            {
                nowDays = simMgr.m_currentGameTime.Ticks / (double)TimeSpan.TicksPerDay;
            }
            catch { return; }

            if (!_haveBaseline)
            {
                _lastGameDays = nowDays;
                _lastCampaignFinanceDay = (int)nowDays;
                _haveBaseline = true;
                return;
            }

            double delta = nowDays - _lastGameDays;
            _lastGameDays = nowDays;

            if (delta <= 0) return;
            st.NoConfidenceVoteCooldownRemaining = Mathf.Max(0f, st.NoConfidenceVoteCooldownRemaining - (float)delta);
            float dayDelta = (float)delta;
            CabinetEngine.Advance(dayDelta);
            if (delta > 30)
            {
                _lastCampaignFinanceDay = (int)nowDays;
                CatchUpElectionTimeline(st, dayDelta);
                return;
            }

            // --- Capital Program Timeline Management ---
            if (st.ActiveCapitalPrograms != null && st.ActiveCapitalPrograms.Count > 0)
            {
                bool stateChanged = false;
                for (int i = st.ActiveCapitalPrograms.Count - 1; i >= 0; i--)
                {
                    var prog = st.ActiveCapitalPrograms[i];
                    if (prog == null) continue;

                    // A: Handle Active Programs ticking down
                    if (prog.IsActive)
                    {
                        int weeksLeft = Mathf.CeilToInt(prog.DaysRemaining / 7f);
                        prog.DaysRemaining -= dayDelta;

                        // Check daily for budget overruns or price creep on active capital portfolios
                        if (prog.SpentAmount > prog.AuthorizedBudget)
                        {
                            if (!prog.HasTriggeredOverbudget)
                            {
                                prog.HasTriggeredOverbudget = true;
                                prog.LastOverbudgetCost = prog.SpentAmount;
                                CapitalPrograms.AddBrokenPromise(1);
                                ElectionEngine.ShowToast($"BUDGET BREACH: {prog.Title} went over budget! +1 Broken Promise.");
                            }
                            else if (prog.SpentAmount > prog.LastOverbudgetCost)
                            {
                                prog.LastOverbudgetCost = prog.SpentAmount;
                                CapitalPrograms.AddBrokenPromise(1);
                                ElectionEngine.ShowToast($"COST ESCALATION: {prog.Title} overrun increased! +1 Broken Promise.");
                            }
                        }

                        if (prog.DaysRemaining <= 0f)
                        {
                            CapitalPrograms.FinishProgram(prog);
                        }
                        else if (Mathf.CeilToInt(prog.DaysRemaining / 7f) != weeksLeft)
                        {
                            // The tracker only shows whole weeks, so it needs no
                            // refresh until one passes.
                            stateChanged = true;
                        }
                    }
                    // B: Allow concluded programs to linger for 1 day in UI to show "COMPLETED/EXPIRED" status, then clean up
                    else
                    {
                        if (!prog.IsFinanciallySettled)
                            CapitalPrograms.FinishProgram(prog);

                        // Subtracts time from the expired program's completed visibility buffer
                        prog.DaysRemaining -= dayDelta;
                        
                        // Delete program 1 game-day after its initial conclusion has been displayed
                        if (prog.DaysRemaining <= -1.0f)
                        {
                            st.ActiveCapitalPrograms.RemoveAt(i);
                            stateChanged = true;
                        }
                    }
                }

                if (stateChanged && InfraTrackerUI.Instance != null)
                {
                    InfraTrackerUI.Instance.IsDirty = true;
                }
            }

            PoliticalTrends.Advance(dayDelta);
            Grievances.ProcessDailyPoliticalDrift(dayDelta);

            // --- Caucus & Leadership Spill Loop ---
            // Ticks down spill cooldowns, naturally decays backbench discontent during quiet periods,
            // and triggers contested leadership spills if discontent crosses the revolt threshold.
            CaucusEngine.Advance(dayDelta);

            int dayToday = (int)nowDays;
            int financeDaysElapsed = dayToday - _lastCampaignFinanceDay;
            if (financeDaysElapsed > 0)
            {
                _lastCampaignFinanceDay = dayToday;
                CampaignFinance.Advance(financeDaysElapsed);
            }

            if (OpinionPolling.LastPolledDay < 0 || dayToday - OpinionPolling.LastPolledDay >= OpinionPolling.PollIntervalDays)
            {
                try { OpinionPolling.RunDailyPoll(dayToday); }
                catch (Exception ex) { PoliticsUserMod.Log("Poll failed: " + ex.Message); }
            }

            if (Config.MinPopulationForElections > 0 && CitizenManagerUtil.GetPopulation() < Config.MinPopulationForElections)
            {
                st.Phase = ElectionPhase.Idle;
                return;
            }

            if (st.Phase == ElectionPhase.Failed)
            {
                st.FailedCooldownRemaining -= dayDelta;
                if (st.FailedCooldownRemaining <= 0f)
                {
                    st.FailedCooldownRemaining = 0f;
                    st.Phase = ElectionPhase.Idle;
                    st.DaysSinceLastElection = RuntimeConfig.TermLengthDays;
                }
            }
            else if (st.Phase != ElectionPhase.Forming)
            {
                st.DaysSinceLastElection += dayDelta;
            }

            if (st.Phase == ElectionPhase.Governing || st.Phase == ElectionPhase.Idle)
            {
                _daysSincePlatformAdaptation += dayDelta;
                _daysSinceStabilityCheck += dayDelta;

                if (_daysSincePlatformAdaptation >= 30f)
                {
                    _daysSincePlatformAdaptation = 0f;
                    try { AdaptiveAI.RunPlatformAdaptation(); }
                    catch (Exception ex) { PoliticsUserMod.Log("[Adaptive AI] Error: " + ex.Message); }
                }

                if (_daysSinceStabilityCheck >= 1f && st.Phase == ElectionPhase.Governing)
                {
                    _daysSinceStabilityCheck = 0f;
                    try { AdaptiveAI.CheckCoalitionStability(); }
                    catch (Exception ex) { PoliticsUserMod.Log("[Adaptive AI] Stability Error: " + ex.Message); }
                }
            }

            if (!st.IsBudgetPanelOpen)
            {
                st.DaysSinceLastBudget += dayDelta;
                int budgetIntervalMonths = GetBudgetIntervalMonths();
                DateTime gameTime = simMgr.m_currentGameTime;

                if (gameTime.Day == 1 && ((gameTime.Month - 1) % budgetIntervalMonths == 0))
                {
                    if (st.DaysSinceLastBudget > 20f)
                    {
                        st.DaysSinceLastBudget = 0f;
                        if (st.Phase == ElectionPhase.Governing)
                        {
                            st.IsBudgetPanelOpen = true;
                            BudgetPanel.OpenPanel();
                        }
                        else
                        {
                            st.NeedsEmergencyBudget = true;
                        }
                    }
                }

                if (st.Phase == ElectionPhase.Governing && st.NeedsEmergencyBudget)
                {
                    st.NeedsEmergencyBudget = false;
                    st.DaysSinceLastBudget = 0f;
                    st.IsBudgetPanelOpen = true;
                    BudgetPanel.OpenPanel();
                }
            }

            ElectionEngine.DaysSinceLastDeficitChirp += dayDelta;
            _daysSinceDeficitCheck += dayDelta;
            if (_daysSinceDeficitCheck >= 7f)
            {
                _daysSinceDeficitCheck = 0f;
                try
                {
                    var em = Singleton<EconomyManager>.instance;
                    long cash = em.LastCashAmount;
                    long incomePerWeek = cash - (ElectionEngine.LastCashSeen == long.MinValue ? cash : ElectionEngine.LastCashSeen);
                    ElectionEngine.LastCashSeen = cash;
                    ElectionEngine.LastWeeklyNet = incomePerWeek;

                    if (ElectionEngine.LastCashSeen != long.MinValue && incomePerWeek < 0)
                        ElectionEngine.DeficitWeeks++;
                    else
                        ElectionEngine.DeficitWeeks = 0;
                }
                catch { /* ignore */ }
            }

            if (ElectionEngine.DeficitWeeks > 0 && RuntimeConfig.DeficitPressureMultiplier > 0f &&
                ElectionEngine.DaysSinceLastDeficitChirp >= 10f && !DebugFlags.MinimalChirps)
            {
                ElectionEngine.DaysSinceLastDeficitChirp = 0f;
                ElectionEngine.PostRandomCitizenDeficitChirp();
            }

            if (st.Phase == ElectionPhase.Idle || st.Phase == ElectionPhase.Governing)
            {
                if (st.DaysSinceLastElection >= RuntimeConfig.TermLengthDays - RuntimeConfig.CampaignLengthDays)
                {
                    ElectionEngine.TriggerCampaign(force: false);
                }
            }

            if (st.Phase == ElectionPhase.Campaign)
            {
                st.DaysSinceCampaignStart += dayDelta;
                ElectionEngine.DriftCampaign(dayDelta);
                if (st.DaysSinceCampaignStart >= RuntimeConfig.CampaignLengthDays)
                {
                    ElectionEngine.RunElection();
                }
            }
        }

        private static void CatchUpElectionTimeline(PoliticsState st, float dayDelta)
        {
            ElectionPhase phaseBeforeCatchUp = st.Phase;
            if (st.Phase == ElectionPhase.Failed)
            {
                st.FailedCooldownRemaining -= dayDelta;
                if (st.FailedCooldownRemaining <= 0f)
                {
                    st.FailedCooldownRemaining = 0f;
                    st.Phase = ElectionPhase.Idle;
                    st.DaysSinceLastElection = RuntimeConfig.TermLengthDays;
                }
            }
            else if (st.Phase != ElectionPhase.Forming)
            {
                st.DaysSinceLastElection += dayDelta;
            }

            if (phaseBeforeCatchUp == ElectionPhase.Campaign)
                st.DaysSinceCampaignStart += dayDelta;

            float campaignStartDay = RuntimeConfig.TermLengthDays - RuntimeConfig.CampaignLengthDays;
            if ((st.Phase == ElectionPhase.Idle || st.Phase == ElectionPhase.Governing) &&
                st.DaysSinceLastElection >= campaignStartDay)
            {
                float campaignElapsed = Mathf.Max(0f, st.DaysSinceLastElection - campaignStartDay);
                ElectionEngine.TriggerCampaign(force: false);
                st.DaysSinceCampaignStart = campaignElapsed;
            }

            if (st.Phase == ElectionPhase.Campaign)
            {
                float campaignDelta = phaseBeforeCatchUp == ElectionPhase.Campaign
                    ? dayDelta
                    : st.DaysSinceCampaignStart;
                campaignDelta = Mathf.Min(campaignDelta, RuntimeConfig.CampaignLengthDays);
                ElectionEngine.DriftCampaign(campaignDelta);
                if (st.DaysSinceCampaignStart >= RuntimeConfig.CampaignLengthDays)
                    ElectionEngine.RunElection();
            }
        }

        public static int GetBudgetIntervalMonths()
        {
            float termMonths = RuntimeConfig.TermLengthDays / 30f;
            int targetInterval = Mathf.RoundToInt(termMonths / 4f);
            if (targetInterval <= 1) return 1;
            if (targetInterval <= 3) return 3;
            if (targetInterval <= 6) return 6;
            return 12;
        }
    }
}
