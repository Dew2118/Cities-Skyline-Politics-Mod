// ============================================================================
// File: CabinetPanel.cs
// ============================================================================
using System;
using System.Collections.Generic;
using ColossalFramework.UI;
using UnityEngine;

namespace PoliticsMod
{
    public class CabinetPanel : UIPanel
    {
        private static CabinetPanel _instance;
        private UIPanel _body;
        private UIPanel _candidatePicker;
        private int _lastCheckedDay = int.MinValue;
        private int _lastViewSignature;
        private MinistryRole _editingRole;

        private readonly Dictionary<MinistryRole, MemberOfParliament> _stagedCabinet =
            new Dictionary<MinistryRole, MemberOfParliament>();
        private bool _hasStagedChanges = false;

        public static void OpenPanel()
        {
            var view = UIView.GetAView();
            if (view == null) return;
            if (_instance == null)
                _instance = view.AddUIComponent(typeof(CabinetPanel)) as CabinetPanel;
            if (_instance == null) return;
            _instance.isVisible = true;
            CabinetEngine.EnsureAppointments();
            _instance.SyncStageWithLiveCabinet();
            _instance.Refresh();
        }

        public override void Start()
        {
            base.Start();
            width = 820;
            height = 720;
            backgroundSprite = "MenuPanel2";
            canFocus = true;
            isInteractive = true;
            relativePosition = new Vector3(90, 45);
            _instance = this;
            UIHelpers.MakeDraggable(this);

            var title = AddUIComponent<UILabel>();
            title.text = "Cabinet & Caucuses";
            title.textScale = 1.15f;
            title.relativePosition = new Vector3(15, 10);

            var close = AddUIComponent<UIButton>();
            close.text = "X";
            close.size = new Vector2(28, 24);
            close.relativePosition = new Vector3(width - 35, 8);
            close.normalBgSprite = "ButtonMenu";
            close.hoveredBgSprite = "ButtonMenuHovered";
            close.pressedBgSprite = "ButtonMenuPressed";
            close.eventClick += (c, p) =>
            {
                _hasStagedChanges = false;
                isVisible = false;
            };

            _body = AddUIComponent<UIPanel>();
            _body.relativePosition = new Vector3(15, 78);
            _body.size = new Vector2(width - 30, height - 92);
            _body.clipChildren = false;

            _candidatePicker = AddUIComponent<UIPanel>();
            _candidatePicker.relativePosition = new Vector3(15, 78);
            _candidatePicker.size = new Vector2(width - 30, height - 92);
            _candidatePicker.backgroundSprite = "MenuPanel2";
            _candidatePicker.isVisible = false;

            SyncStageWithLiveCabinet();
            Refresh();
        }

        public override void OnDestroy()
        {
            if (_instance == this) _instance = null;
            base.OnDestroy();
        }

        public override void Update()
        {
            base.Update();
            if (!isVisible) return;
            var simulation = SimulationManager.instance;
            if (simulation == null) return;
            int currentDay = (int)(simulation.m_currentGameTime.Ticks /
                TimeSpan.TicksPerDay);
            if (currentDay == _lastCheckedDay) return;

            _lastCheckedDay = currentDay;
            if (GetViewSignature() != _lastViewSignature)
            {
                if (!_hasStagedChanges)
                    SyncStageWithLiveCabinet();
                Refresh();
            }
        }

        private void SyncStageWithLiveCabinet()
        {
            _stagedCabinet.Clear();
            for (int i = 0; i < CabinetEngine.Roles.Count; i++)
            {
                MinistryRole role = CabinetEngine.Roles[i];
                _stagedCabinet[role] = CabinetEngine.FindMinister(role);
            }
            _hasStagedChanges = false;
        }

        private void RecomputeHasStagedChanges()
        {
            _hasStagedChanges = false;
            for (int i = 0; i < CabinetEngine.Roles.Count; i++)
            {
                MinistryRole role = CabinetEngine.Roles[i];
                MemberOfParliament liveHolder = CabinetEngine.FindMinister(role);
                MemberOfParliament stagedHolder = GetStagedMinister(role);
                if (liveHolder != stagedHolder)
                {
                    _hasStagedChanges = true;
                    return;
                }
            }
        }

        private MemberOfParliament GetStagedMinister(MinistryRole role)
        {
            if (!_hasStagedChanges && !_stagedCabinet.ContainsKey(role))
                return CabinetEngine.FindMinister(role);

            MemberOfParliament holder;
            return _stagedCabinet.TryGetValue(role, out holder) ? holder : null;
        }

        private MinistryRole GetStagedRoleForMp(MemberOfParliament mp)
        {
            if (mp == null) return MinistryRole.None;
            foreach (KeyValuePair<MinistryRole, MemberOfParliament> kvp in _stagedCabinet)
            {
                if (kvp.Value != null && kvp.Value.Id == mp.Id && kvp.Value.PartyId == mp.PartyId)
                    return kvp.Key;
            }
            return MinistryRole.None;
        }

        private void GetStagedFactionCountsForParty(int partyId, out int[] posts, out int[] prestige)
        {
            posts = new int[3];
            prestige = new int[3];
            for (int i = 0; i < CabinetEngine.Roles.Count; i++)
            {
                MinistryRole role = CabinetEngine.Roles[i];
                MemberOfParliament holder = GetStagedMinister(role);
                if (holder == null || holder.PartyId != partyId) continue;
                int fId = Mathf.Clamp(holder.FactionId, 0, 2);
                posts[fId]++;
                prestige[fId] += MemberOfParliament.GetRolePrestige(role);
            }
        }

        private void StageAssignment(MinistryRole targetRole, MemberOfParliament candidate)
        {
            if (_stagedCabinet.Count == 0)
                SyncStageWithLiveCabinet();

            if (candidate != null)
            {
                for (int i = 0; i < CabinetEngine.Roles.Count; i++)
                {
                    MinistryRole r = CabinetEngine.Roles[i];
                    MemberOfParliament existing = GetStagedMinister(r);
                    if (existing != null && existing.Id == candidate.Id && existing.PartyId == candidate.PartyId)
                    {
                        _stagedCabinet[r] = null;
                    }
                }
            }

            _stagedCabinet[targetRole] = candidate;
            RecomputeHasStagedChanges();
        }

        private static string ShortRoleLabel(MinistryRole role)
        {
            switch (role)
            {
                case MinistryRole.Chancellor: return "Chancellor";
                case MinistryRole.HomeSecretary: return "Home Sec";
                default: return CabinetEngine.RoleName(role);
            }
        }

        private void Refresh()
        {
            if (_body == null) return;
            var children = new List<GameObject>();
            foreach (Transform child in _body.transform)
                children.Add(child.gameObject);
            for (int i = 0; i < children.Count; i++)
                UnityEngine.Object.Destroy(children[i]);

            var st = PoliticsState.Instance;
            if (st == null)
            {
                _lastViewSignature = 0;
                return;
            }
            CaucusEngine.EnsureCaucuses();
            if (!_hasStagedChanges)
                SyncStageWithLiveCabinet();

            float y = 0f;
            bool isGovernment = st.Phase == ElectionPhase.Governing &&
                st.CoalitionPartyIds != null && st.CoalitionPartyIds.Count > 0;

            // The body has no scrollbar, so the panel is sized to its content.
            // When the screen has no room for that, the rows are packed tighter.
            int roleCount = CabinetEngine.Roles.Count;
            int coalitionCount = isGovernment ? st.CoalitionPartyIds.Count : 0;
            float normalHeight = 54f + (isGovernment
                ? 26f + 29f + 23f * coalitionCount + 30f + 34f * roleCount + 10f
                : 25f + 23f * roleCount) + 30f + 78f;
            float compactHeight = 28f + (isGovernment
                ? 26f + 27f + 20f * coalitionCount + 30f + 29f * roleCount + 6f
                : 25f + 23f * roleCount) + 26f + 66f;
            float maxBodyHeight = GetMaxBodyHeight();
            bool compact = normalHeight > maxBodyHeight;
            float bodyHeight = Mathf.Min(compact ? compactHeight : normalHeight, maxBodyHeight);
            float coalitionLinePitch = compact ? 20f : 23f;
            float cabinetRowPitch = compact ? 29f : 34f;
            height = bodyHeight + 92f;
            _body.size = new Vector2(width - 30f, bodyHeight);

            AddLabel(y, isGovernment
                ? "Draft cabinet changes freely, then click 'Submit Cabinet Reshuffle' to apply appointments and happiness effects."
                : "Official Opposition Shadow Cabinet & Caucus Factions. Prestige ranks from Chancellor (9) down to Culture (1).");
            y += 28f;
            if (!compact)
            {
                AddLabel(y,
                    "Shortlists prioritize 1) MP Seniority and 2) Faction Underrepresentation (Posts & Prestige, total pool: 45).");
                y += 26f;
            }

            if (isGovernment)
            {
                MemberOfParliament primeMinister = CabinetEngine.GetPrimeMinister();
                AddLabel(y, "Prime Minister: " +
                    (primeMinister != null
                        ? CabinetEngine.FormatMemberWithPartyAndFaction(primeMinister)
                        : "Not appointed"));
                y += 26f;
                AddCoalitionSatisfaction(y, st.CoalitionPartyIds, coalitionLinePitch);
                y += 25f + st.CoalitionPartyIds.Count * coalitionLinePitch + 4f;

                AddSectionTitle(y, _hasStagedChanges
                    ? "Government cabinet (Unsaved Draft Changes)"
                    : "Government cabinet");

                var submitBtn = MakeButton("Submit Cabinet Reshuffle", 185f, y);
                submitBtn.relativePosition = new Vector3(475f, y);
                submitBtn.isEnabled = _hasStagedChanges;
                submitBtn.textColor = _hasStagedChanges
                    ? new Color32(140, 255, 160, 255)
                    : new Color32(160, 160, 160, 255);
                submitBtn.eventClick += (c, p) =>
                {
                    string reason;
                    if (!CabinetEngine.SubmitCabinetReshuffle(_stagedCabinet, out reason))
                    {
                        ElectionEngine.ShowToast(reason);
                    }
                    else
                    {
                        SyncStageWithLiveCabinet();
                        Refresh(); // Only refresh once on success!
                    }
                };


                var resetBtn = MakeButton("Reset Draft", 95f, y);
                resetBtn.relativePosition = new Vector3(665f, y);
                resetBtn.isEnabled = _hasStagedChanges;
                resetBtn.eventClick += (c, p) =>
                {
                    SyncStageWithLiveCabinet();
                    Refresh();
                };

                y += 30f;
                for (int i = 0; i < CabinetEngine.Roles.Count; i++)
                {
                    MinistryRole role = CabinetEngine.Roles[i];
                    MemberOfParliament stagedMinister = GetStagedMinister(role);
                    MemberOfParliament liveMinister = CabinetEngine.FindMinister(role);
                    AddCabinetRow(role, stagedMinister, liveMinister, y, compact);
                    y += cabinetRowPitch;
                }
                y += compact ? 6f : 10f;
            }

            if (Config.Parties.Length == 0)
            {
                _lastViewSignature = GetViewSignature();
                return;
            }

            int partyId = CampaignFinance.GetPlayerPartyId();
            if (partyId < 0 || partyId >= Config.Parties.Length) partyId = 0;
            PartyCaucus selectedCaucus = CaucusEngine.GetCaucus(partyId);
            MemberOfParliament selectedLeader = selectedCaucus != null
                ? selectedCaucus.GetLeader()
                : null;

            int officialOppId = CabinetEngine.GetOfficialOppositionPartyId();
            PartyCaucus oppCaucus = officialOppId >= 0 ? CaucusEngine.GetCaucus(officialOppId) : null;

            MemberOfParliament currentPrimeMinister = CabinetEngine.GetPrimeMinister();
            int pmPartyId = currentPrimeMinister != null ? currentPrimeMinister.PartyId : -1;

            AddSectionTitle(y, Config.Parties[partyId].ShortName +
                " caucus factions — entitlement tracker (posts & prestige)");

            if (selectedLeader != null && selectedLeader.IsLeader)
            {
                var resign = MakeButton("Resign", 100f, y);
                resign.relativePosition = new Vector3(680f, y);
                resign.isEnabled = st.Phase != ElectionPhase.Campaign;
                resign.eventClick += (c, p) =>
                {
                    string failureReason;
                    if (!CaucusEngine.ResignAsLeader(partyId,
                        out failureReason))
                        ElectionEngine.ShowToast(failureReason);
                    SyncStageWithLiveCabinet();
                    Refresh();
                };
            }
            y += compact ? 26f : 30f;

            if (selectedCaucus == null || selectedCaucus.Members == null ||
                selectedCaucus.Members.Count == 0)
            {
                AddLabel(y, "No MPs currently hold seats for this party.");
                _lastViewSignature = GetViewSignature();
                return;
            }

            if (!isGovernment && oppCaucus != null)
            {
                AddPartyMinistry(oppCaucus, y);
                y += CabinetEngine.Roles.Count * 23f + 32f;
            }

            for (int factionId = 0; factionId < 3; factionId++)
            {
                int count = 0;
                float satisfaction = 0f;
                for (int i = 0; i < selectedCaucus.Members.Count; i++)
                {
                    MemberOfParliament mp = selectedCaucus.Members[i];
                    if (mp == null || mp.FactionId != factionId) continue;
                    count++;
                    satisfaction += mp.PmSatisfaction;
                }
                if (count == 0) continue;

                MemberOfParliament factionLeader = selectedCaucus.GetFactionLeader(factionId);
                int actualPosts = CabinetEngine.GetActualFactionPortfolioCount(partyId, factionId);
                float expectedPosts = CabinetEngine.GetExpectedFactionPortfolioCount(partyId, factionId);
                int actualPrestige = CabinetEngine.GetActualFactionPrestige(partyId, factionId);
                float expectedPrestige = CabinetEngine.GetExpectedFactionPrestige(partyId, factionId);

                // In the PM's own party the useful number is whether the faction
                // would back the PM in a spill, not how content its MPs are.
                string satisfactionText;
                if (isGovernment && partyId == pmPartyId)
                {
                    satisfactionText = "Spill vote " +
                        (CaucusEngine.EstimateLeaderSupportInSpill(partyId, factionId) * 100f).ToString("F0") + "%";
                }
                else
                {
                    satisfactionText = "Leader sat " + (satisfaction / count * 100f).ToString("F0") + "%";
                }

                int[] draftPosts;
                int[] draftPrestige;
                GetStagedFactionCountsForParty(partyId, out draftPosts, out draftPrestige);
                bool showDraft = _hasStagedChanges &&
                    (draftPosts[factionId] != actualPosts || draftPrestige[factionId] != actualPrestige);

                var fLabel = _body.AddUIComponent<UILabel>();
                fLabel.text = CabinetEngine.FactionName(factionId) +
                    " (" + Config.Parties[partyId].ShortName + ":" +
                    CabinetEngine.FactionShortCode(factionId) + " · " + count +
                    " MPs · lead: " + (factionLeader != null ? factionLeader.Name : "—") + ") · " +
                    "Posts " + actualPosts + "/" + expectedPosts.ToString("F1") + " · " +
                    "Prestige " + actualPrestige + "/" + expectedPrestige.ToString("F1") + " · " +
                    satisfactionText +
                    (showDraft
                        ? " · draft " + draftPosts[factionId] + "/" + expectedPosts.ToString("F1") +
                          ", " + draftPrestige[factionId] + "/" + expectedPrestige.ToString("F1")
                        : "");
                fLabel.textScale = showDraft ? 0.66f : 0.78f;
                fLabel.textColor = showDraft
                    ? new Color32(255, 235, 145, 255)
                    : new Color32(190, 215, 245, 255);
                fLabel.tooltip = showDraft
                    ? "Draft figures show posts and prestige if the draft reshuffle is applied."
                    : null;
                fLabel.relativePosition = new Vector3(4f, y + (compact ? 2f : 4f));
                fLabel.size = new Vector2(770f, 24f);
                y += compact ? 22f : 26f;
            }
            _lastViewSignature = GetViewSignature();
        }

        private float GetMaxBodyHeight()
        {
            float screenHeight = parent != null ? parent.height : 812f;
            return Mathf.Max(400f, screenHeight - relativePosition.y - 102f);
        }

        private static int GetViewSignature()
        {
            var st = PoliticsState.Instance;
            if (st == null) return 0;
            int partyId = CampaignFinance.GetPlayerPartyId();
            unchecked
            {
                int signature = 17;
                signature = signature * 31 + (int)st.Phase;
                signature = signature * 31 + partyId;
                MemberOfParliament primeMinister = CabinetEngine.GetPrimeMinister();
                signature = signature * 31 +
                    (primeMinister != null ? primeMinister.Id : -1);
                if (st.CoalitionPartyIds != null)
                    for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
                    {
                        int coalitionPartyId = st.CoalitionPartyIds[i];
                        signature = signature * 31 + coalitionPartyId;
                        signature = signature * 31 + Mathf.RoundToInt(
                            CabinetEngine.GetPartySatisfaction(
                                coalitionPartyId) * 100f);
                        signature = signature * 31 +
                            CabinetEngine.GetActualCabinetPortfolioCount(
                                coalitionPartyId);
                        signature = signature * 31 +
                            CabinetEngine.GetActualCabinetPrestige(
                                coalitionPartyId);
                        // The panel shows spill support and exit risk, so it must
                        // refresh when either moves.
                        signature = signature * 31 + Mathf.RoundToInt(
                            CaucusEngine.EstimateLeaderSupportInSpill(coalitionPartyId, -1) * 100f);
                        float satisfactionRisk, pollingRisk;
                        signature = signature * 31 + Mathf.RoundToInt(
                            AdaptiveAI.GetCoalitionExitRisk(st, coalitionPartyId, null,
                                out satisfactionRisk, out pollingRisk) * 100f);
                    }

                if (st.Phase == ElectionPhase.Governing)
                {
                    for (int i = 0; i < CabinetEngine.Roles.Count; i++)
                    {
                        MemberOfParliament minister =
                            CabinetEngine.FindMinister(CabinetEngine.Roles[i]);
                        signature = signature * 31 +
                            (minister != null ? minister.Id : -1);
                        signature = signature * 31 +
                            (minister != null && minister.HasMinistryRequest
                                ? 1 : 0);
                        signature = signature * 31 +
                            (minister != null
                                ? (int)minister.RequestedMinistryRole
                                : 0);
                    }
                }

                PartyCaucus caucus = CaucusEngine.GetCaucus(partyId);
                signature = signature * 31 +
                    (caucus != null && caucus.GetLeader() != null
                        ? caucus.GetLeader().Id
                        : -1);
                if (caucus?.Members == null) return signature;
                for (int f = 0; f < 3; f++)
                {
                    signature = signature * 31 +
                        CabinetEngine.GetActualFactionPortfolioCount(partyId, f);
                    signature = signature * 31 +
                        CabinetEngine.GetActualFactionPrestige(partyId, f);
                }
                return signature;
            }
        }

        private void AddPartyMinistry(PartyCaucus caucus, float y)
        {
            string oppPartyName = (caucus != null && caucus.PartyId >= 0 && caucus.PartyId < Config.Parties.Length)
                ? Config.Parties[caucus.PartyId].ShortName
                : "Opposition";
            AddSectionTitle(y, "Official Opposition Shadow Cabinet (" + oppPartyName + ")");
            y += 25f;
            for (int i = 0; i < CabinetEngine.Roles.Count; i++)
            {
                MinistryRole role = CabinetEngine.Roles[i];
                MemberOfParliament holder = FindPartyRoleHolder(caucus, role);
                string request = CabinetEngine.GetMinistryRequestText(holder);
                AddLabel(y, CabinetEngine.RoleName(role) + " (Prestige " +
                    MemberOfParliament.GetRolePrestige(role) + "): " +
                    (holder != null ? CabinetEngine.FormatMemberWithPartyAndFaction(holder) : "—") +
                    (string.IsNullOrEmpty(request) ? "" : " — " + request));
                y += 23f;
            }
        }

        private static MemberOfParliament FindPartyRoleHolder(PartyCaucus caucus,
            MinistryRole role)
        {
            if (caucus?.Members == null) return null;
            for (int i = 0; i < caucus.Members.Count; i++)
                if (caucus.Members[i] != null &&
                    caucus.Members[i].MinistryRole == role)
                    return caucus.Members[i];
            return null;
        }

        private void AddCabinetRow(MinistryRole role, MemberOfParliament stagedMinister,
            MemberOfParliament liveMinister, float y, bool compact)
        {
            string holder = stagedMinister == null
                ? "Vacant"
                : CabinetEngine.FormatMemberWithPartyAndFaction(stagedMinister);
            if (stagedMinister != liveMinister)
            {
                holder += liveMinister != null
                    ? " [was " + CabinetEngine.FormatMemberWithPartyAndFaction(liveMinister) + "]"
                    : " [pending]";
            }

            string request = CabinetEngine.GetMinistryRequestText(stagedMinister);
            var label = _body.AddUIComponent<UILabel>();
            label.text = CabinetEngine.RoleName(role) + ": " + holder +
                (string.IsNullOrEmpty(request) ? "" : "\n" + request);
            label.textScale = string.IsNullOrEmpty(request) ? 0.78f : 0.62f;
            if (stagedMinister != liveMinister)
                label.textColor = new Color32(255, 235, 145, 255);
            label.relativePosition = new Vector3(4f, y + (compact ? 2f : 3f));
            label.size = new Vector2(525f, compact ? 26f : 29f);

            var appoint = MakeButton("Appoint / replace", 130f, y, compact);
            appoint.relativePosition = new Vector3(540f, y);
            appoint.eventClick += (c, p) => ShowAppointmentPicker(role);

            var dismiss = MakeButton("Dismiss", 85f, y, compact);
            dismiss.relativePosition = new Vector3(675f, y);
            dismiss.eventClick += (c, p) =>
            {
                StageAssignment(role, null);
                Refresh();
            };
        }

        private void AddCoalitionSatisfaction(float y, IList<int> coalitionPartyIds,
            float linePitch)
        {
            AddSectionTitle(y, "Coalition allocation & support (posts & prestige)");
            var st = PoliticsState.Instance;
            int pmPartyId = CabinetEngine.GetPrimeMinister() != null
                ? CabinetEngine.GetPrimeMinister().PartyId
                : -1;
            float[] projectedPolling = st != null && st.CurrentSupport != null
                ? CampaignFinance.EstimatePollingAfterSpendingAvailableFunds(st.CurrentSupport)
                : null;

            for (int i = 0; i < coalitionPartyIds.Count; i++)
            {
                int partyId = coalitionPartyIds[i];
                if (partyId < 0 || partyId >= Config.Parties.Length) continue;
                var label = _body.AddUIComponent<UILabel>();
                int actualPortfolios =
                    CabinetEngine.GetActualCabinetPortfolioCount(partyId);
                float expectedPortfolios =
                    CabinetEngine.GetExpectedCabinetPortfolioCount(partyId);
                int actualPrestige =
                    CabinetEngine.GetActualCabinetPrestige(partyId);
                float expectedPrestige =
                    CabinetEngine.GetExpectedCabinetPrestige(partyId);
                int draftPortfolios;
                int draftPrestige;
                GetStagedPartyTotals(partyId, out draftPortfolios, out draftPrestige);

                string expectedText = expectedPortfolios.ToString("F1");
                string expectedPrestigeText = expectedPrestige.ToString("F1");
                string allocation = "Posts " + actualPortfolios + "/" + expectedText +
                    " · Prestige " + actualPrestige + "/" + expectedPrestigeText;
                if (_hasStagedChanges &&
                    (draftPortfolios != actualPortfolios || draftPrestige != actualPrestige))
                {
                    allocation += " · draft " + draftPortfolios + "/" + expectedText +
                        ", " + draftPrestige + "/" + expectedPrestigeText;
                }

                string support;
                string tooltip;
                if (partyId == pmPartyId)
                {
                    // The PM's own party is not a coalition partner that can walk
                    // out; what matters is whether its MPs would keep the PM.
                    support = "PM support " +
                        (CaucusEngine.EstimateLeaderSupportInSpill(partyId, -1) * 100f).ToString("F0") + "%";
                    tooltip = "Estimated share of the party's MPs who would vote for the PM in a leadership spill. " +
                        "Falls with MPs voting against the party or faction line, with low satisfaction, " +
                        "and with a faction getting fewer posts than its share of the party entitles it to.";
                }
                else
                {
                    float satisfactionRisk, pollingRisk;
                    float exitRisk = AdaptiveAI.GetCoalitionExitRisk(st, partyId, projectedPolling,
                        out satisfactionRisk, out pollingRisk);
                    support = "Leave risk " + (exitRisk * 100f).ToString("F0") + "%";
                    tooltip = "How likely the party is to walk out of the government: its discontent (" +
                        (satisfactionRisk * 100f).ToString("F0") + "%) combined with the rise in its own " +
                        "polling since the election (" + (pollingRisk * 100f).ToString("F0") +
                        "%). A content party still leaves if an early election would pay off.";
                }

                label.text = Config.Parties[partyId].ShortName + " · " + support + " · " + allocation;
                label.textScale = 0.72f;
                label.tooltip = tooltip;
                label.relativePosition = new Vector3(8f, y + 25f + i * linePitch);
                label.size = new Vector2(730f, 22f);
            }
        }

        private void GetStagedPartyTotals(int partyId, out int portfolios, out int prestige)
        {
            portfolios = 0;
            prestige = 0;
            for (int i = 0; i < CabinetEngine.Roles.Count; i++)
            {
                MinistryRole role = CabinetEngine.Roles[i];
                MemberOfParliament holder = GetStagedMinister(role);
                if (holder == null || holder.PartyId != partyId) continue;
                portfolios++;
                prestige += MemberOfParliament.GetRolePrestige(role);
            }
        }

        private void ShowAppointmentPicker(MinistryRole role)
        {
            if (_candidatePicker == null) return;
            _editingRole = role;
            ClearChildren(_candidatePicker);
            _candidatePicker.isVisible = true;

            var title = _candidatePicker.AddUIComponent<UILabel>();
            title.text = "Appoint " + CabinetEngine.RoleName(role) +
                " — choose an MP (draft)";
            title.textScale = 1f;
            title.relativePosition = new Vector3(12f, 10f);
            title.size = new Vector2(700f, 28f);

            var close = MakePickerButton("Cancel", 80f);
            close.relativePosition = new Vector3(_candidatePicker.width - 95f, 8f);
            close.eventClick += (c, p) => _candidatePicker.isVisible = false;

            var st = PoliticsState.Instance;
            if (st?.CoalitionPartyIds == null || st.CoalitionPartyIds.Count == 0)
            {
                AddPickerLabel(48f, "No governing coalition is available.");
                return;
            }

            int playerPartyId = CampaignFinance.GetPlayerPartyId();
            if (!st.CoalitionPartyIds.Contains(playerPartyId))
                playerPartyId = st.CoalitionPartyIds[0];
            if (playerPartyId < 0 || playerPartyId >= Config.Parties.Length)
            {
                AddPickerLabel(48f, "No valid lead party is available.");
                return;
            }

            float y = 44f;
            AddPickerLabel(y, "Current & outgoing cabinet members — reassigning vacates their staged post");
            y += 27f;

            // 1. Build the Current & Outgoing Ministers pool and track their keys so they are excluded from the lower shortlist
            var cabinetAndOutgoingPool = new List<MemberOfParliament>();
            var excludedFromShortlist = new HashSet<long>();

            // Also exclude whoever is currently staged in _editingRole from the lower shortlist
            MemberOfParliament editingHolder = GetStagedMinister(_editingRole);
            if (editingHolder != null)
            {
                excludedFromShortlist.Add(((long)editingHolder.PartyId << 32) | (uint)editingHolder.Id);
            }

            for (int i = 0; i < CabinetEngine.Roles.Count; i++)
            {
                MinistryRole r = CabinetEngine.Roles[i];
                if (r == _editingRole) continue;
                MemberOfParliament stagedHolder = GetStagedMinister(r);
                if (stagedHolder == null) continue;
                long key = ((long)stagedHolder.PartyId << 32) | (uint)stagedHolder.Id;
                if (excludedFromShortlist.Add(key))
                    cabinetAndOutgoingPool.Add(stagedHolder);
            }

            for (int i = 0; i < CabinetEngine.Roles.Count; i++)
            {
                MinistryRole r = CabinetEngine.Roles[i];
                MemberOfParliament liveHolder = CabinetEngine.FindMinister(r);
                if (liveHolder == null) continue;
                MinistryRole stagedRole = GetStagedRoleForMp(liveHolder);
                if (stagedRole == _editingRole) continue;

                long key = ((long)liveHolder.PartyId << 32) | (uint)liveHolder.Id;
                if (excludedFromShortlist.Add(key))
                    cabinetAndOutgoingPool.Add(liveHolder);
            }

            int poolCount = 0;
            for (int i = 0; i < cabinetAndOutgoingPool.Count; i++)
            {
                MemberOfParliament minister = cabinetAndOutgoingPool[i];
                float x = (poolCount % 2 == 0) ? 8f : 377f;
                AddCandidateButton(minister, x, y, 360f);
                poolCount++;
                if (poolCount % 2 == 0) y += 29f;
            }
            if (poolCount % 2 != 0) y += 29f;
            if (poolCount == 0)
                AddPickerLabel(y, "No other current or outgoing cabinet ministers are available.");
            y += 2f;

            // 2. Non-Cabinet Shortlist (Excludes all Current & Outgoing Ministers; ranked by Seniority + Faction Underrepresentation)
            AddPickerLabel(y, Config.Parties[playerPartyId].ShortName +
                " — backbench shortlist (by seniority & faction entitlement)");
            y += 25f;

            int[] stagedPosts;
            int[] stagedPrestige;
            GetStagedFactionCountsForParty(playerPartyId, out stagedPosts, out stagedPrestige);

            List<MemberOfParliament> primaryCandidates;
            List<MemberOfParliament> tokenFactionCandidates;
            CabinetEngine.GetAppointmentCandidatesForPartyWithFactionCoverage(
                playerPartyId, role, 5,
                out primaryCandidates, out tokenFactionCandidates,
                excludedFromShortlist, stagedPosts, stagedPrestige);
            for (int i = 0; i < primaryCandidates.Count; i++)
            {
                AddCandidateButton(primaryCandidates[i], 8f, y, 735f);
                y += 29f;
            }
            if (tokenFactionCandidates.Count > 0)
            {
                AddPickerLabel(y, Config.Parties[playerPartyId].ShortName +
                    " — other faction options (best available pick)");
                y += 23f;
                for (int i = 0; i < tokenFactionCandidates.Count; i++)
                {
                    AddCandidateButton(tokenFactionCandidates[i], 8f, y, 735f);
                    y += 29f;
                }
            }

            bool hasPartners = false;
            for (int p = 0; p < st.CoalitionPartyIds.Count; p++)
            {
                int partnerId = st.CoalitionPartyIds[p];
                if (partnerId == playerPartyId || partnerId < 0 ||
                    partnerId >= Config.Parties.Length) continue;

                int[] partnerPosts;
                int[] partnerPrestige;
                GetStagedFactionCountsForParty(partnerId, out partnerPosts, out partnerPrestige);

                List<MemberOfParliament> partnerCandidates =
                    CabinetEngine.GetAppointmentCandidatesForParty(
                        partnerId, role, 2, excludedFromShortlist, partnerPosts, partnerPrestige);
                if (!hasPartners)
                {
                    AddPickerLabel(y, "Coalition partners — backbench shortlist");
                    y += 25f;
                    hasPartners = true;
                }

                var partnerLabel = _candidatePicker.AddUIComponent<UILabel>();
                partnerLabel.text = Config.Parties[partnerId].ShortName;
                partnerLabel.textScale = 0.78f;
                partnerLabel.relativePosition = new Vector3(12f, y + 2f);
                partnerLabel.size = new Vector2(135f, 23f);
                for (int i = 0; i < partnerCandidates.Count; i++)
                    AddCandidateButton(partnerCandidates[i],
                        155f + i * 295f, y, 280f);
                if (partnerCandidates.Count == 0)
                    AddPickerLabel(y + 2f, "No available MPs",
                        new Vector3(155f, y + 2f));
                y += 32f;
            }

            if (primaryCandidates.Count == 0 && tokenFactionCandidates.Count == 0 && !hasPartners)
                AddPickerLabel(y, "No eligible MPs are available for this post.");
        }

        private void AddCandidateButton(MemberOfParliament candidate,
            float x, float y, float buttonWidth)
        {
            MinistryRole liveRole = candidate.MinistryRole;
            MinistryRole stagedRole = GetStagedRoleForMp(candidate);

            // Base identity is always "FirstName LastName (PARTY:L/C/R)"
            string identity = CabinetEngine.FormatMemberWithPartyAndFaction(candidate);

            string roleTag = "";
            if (stagedRole != MinistryRole.None)
            {
                roleTag = " (cur " + ShortRoleLabel(stagedRole) + ")";
            }
            else if (liveRole != MinistryRole.None)
            {
                roleTag = " (outgoing " + ShortRoleLabel(liveRole) + ")";
            }

            string text = identity + roleTag;

            if (buttonWidth >= 500f)
            {
                text += " · " + candidate.TermsServed + "t";
                string reqText = CabinetEngine.GetMinistryRequestText(candidate);
                if (!string.IsNullOrEmpty(reqText))
                    text += " · " + reqText;
            }

            var button = MakePickerButton(text, buttonWidth);
            button.relativePosition = new Vector3(x, y);
            button.eventClick += (c, p) =>
            {
                StageAssignment(_editingRole, candidate);
                _candidatePicker.isVisible = false;
                Refresh();
            };
        }

        private void AddPickerLabel(float y, string text)
        {
            AddPickerLabel(y, text, new Vector3(12f, y));
        }

        private void AddPickerLabel(float y, string text, Vector3 position)
        {
            var label = _candidatePicker.AddUIComponent<UILabel>();
            label.text = text;
            label.textScale = 0.78f;
            label.relativePosition = position;
            label.size = new Vector2(700f, 23f);
        }

        private UIButton MakePickerButton(string text, float buttonWidth)
        {
            var button = _candidatePicker.AddUIComponent<UIButton>();
            button.text = text;
            button.size = new Vector2(buttonWidth, 25f);
            button.normalBgSprite = "ButtonMenu";
            button.hoveredBgSprite = "ButtonMenuHovered";
            button.pressedBgSprite = "ButtonMenuPressed";
            button.textColor = Color.white;
            button.textScale = 0.72f;
            return button;
        }

        private static void ClearChildren(UIComponent parent)
        {
            var children = new List<GameObject>();
            foreach (Transform child in parent.transform)
                children.Add(child.gameObject);
            for (int i = 0; i < children.Count; i++)
                UnityEngine.Object.Destroy(children[i]);
        }

        private void AddSectionTitle(float y, string text)
        {
            var label = _body.AddUIComponent<UILabel>();
            label.text = text;
            label.textScale = 0.9f;
            label.textColor = new Color32(190, 215, 245, 255);
            label.relativePosition = new Vector3(4f, y + 4f);
            label.size = new Vector2(465f, 24f);
        }

        private void AddLabel(float y, string text)
        {
            AddLabelAt(y, text);
        }

        private void AddLabelAt(float y, string text)
        {
            var label = _body.AddUIComponent<UILabel>();
            label.text = text;
            label.textScale = 0.78f;
            label.relativePosition = new Vector3(45f, y + 5f);
            label.size = new Vector2(640f, 24f);
        }

        private UIButton MakeButton(string text, float width, float y, bool compact = false)
        {
            var button = _body.AddUIComponent<UIButton>();
            button.text = text;
            button.size = new Vector2(width, compact ? 23f : 25f);
            button.relativePosition = new Vector3(0f, y);
            button.normalBgSprite = "ButtonMenu";
            button.hoveredBgSprite = "ButtonMenuHovered";
            button.pressedBgSprite = "ButtonMenuPressed";
            button.textColor = Color.white;
            button.textScale = 0.75f;
            return button;
        }
    }
}
