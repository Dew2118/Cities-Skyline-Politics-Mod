using System;
using System.Collections.Generic;
using ColossalFramework.UI;
using PoliticsMod.Localization;
using UnityEngine;

namespace PoliticsMod
{
    public class CampaignFinancePanel : UIPanel
    {
        private static CampaignFinancePanel _instance;

        private UILabel _title;
        private UILabel _selectedParty;
        private UILabel _treasury;
        private UILabel _donations;
        private UILabel _popularity;
        private UILabel _listHeader;
        private UILabel _status;
        private UILabel[] _partyRows;
        private UIButton _closeButton;
        private UIButton[] _adButtons;
        private float _refreshTimer;
        private int _lastRefreshDay = -1;

        public static void Toggle()
        {
            var view = UIView.GetAView();
            if (view == null) return;
            bool justCreated = false;
            if (_instance == null)
            {
                _instance = view.AddUIComponent(typeof(CampaignFinancePanel)) as CampaignFinancePanel;
                justCreated = true;
            }
            if (_instance != null)
            {
                _instance.isVisible = justCreated || !_instance.isVisible;
                if (_instance.isVisible) _instance.Refresh();
            }
        }

        public override void Start()
        {
            base.Start();
            width = 620;
            height = 620;
            backgroundSprite = "MenuPanel2";
            canFocus = true;
            isInteractive = true;
            relativePosition = new Vector3(150, 70);
            _instance = this;
            BuildUI();
            L10n.LanguageChanged += OnLanguageChanged;
        }

        public override void OnDestroy()
        {
            L10n.LanguageChanged -= OnLanguageChanged;
            if (_instance == this) _instance = null;
            base.OnDestroy();
        }

        public override void Update()
        {
            base.Update();
            if (!isVisible) return;
            _refreshTimer += Time.deltaTime;
            if (_refreshTimer >= 0.5f)
            {
                _refreshTimer = 0f;
                var simulation = SimulationManager.instance;
                if (simulation == null) return;
                int currentDay = (int)(simulation.m_currentGameTime.Ticks / TimeSpan.TicksPerDay);
                if (currentDay != _lastRefreshDay) Refresh();
            }
        }

        private void BuildUI()
        {
            _title = AddUIComponent<UILabel>();
            _title.text = L10n.T(L10nKeys.Finance_Title);
            _title.textScale = 1.1f;
            _title.relativePosition = new Vector3(15, 10);
            UIHelpers.MakeDraggable(this);

            _closeButton = AddUIComponent<UIButton>();
            _closeButton.text = L10n.T(L10nKeys.Common_CloseX);
            _closeButton.size = new Vector2(28, 24);
            _closeButton.relativePosition = new Vector3(width - 35, 8);
            _closeButton.normalBgSprite = "ButtonMenu";
            _closeButton.hoveredBgSprite = "ButtonMenuHovered";
            _closeButton.pressedBgSprite = "ButtonMenuPressed";
            _closeButton.eventClick += (c, p) => { isVisible = false; };

            var note = AddUIComponent<UILabel>();
            note.text = L10n.T(L10nKeys.Finance_Note);
            note.textScale = 0.75f;
            note.relativePosition = new Vector3(15, 39);
            note.size = new Vector2(width - 30, 38);
            note.autoSize = false;

            _selectedParty = AddUIComponent<UILabel>();
            _selectedParty.textScale = 0.95f;
            _selectedParty.relativePosition = new Vector3(15, 88);
            _selectedParty.size = new Vector2(width - 30, 24);

            _treasury = AddUIComponent<UILabel>();
            _treasury.textScale = 0.85f;
            _treasury.relativePosition = new Vector3(15, 119);
            _treasury.size = new Vector2(width - 30, 22);

            _donations = AddUIComponent<UILabel>();
            _donations.textScale = 0.78f;
            _donations.relativePosition = new Vector3(15, 143);
            _donations.size = new Vector2(width - 30, 22);

            _popularity = AddUIComponent<UILabel>();
            _popularity.textScale = 0.78f;
            _popularity.relativePosition = new Vector3(15, 165);
            _popularity.size = new Vector2(width - 30, 22);

            _listHeader = AddUIComponent<UILabel>();
            _listHeader.text = L10n.T(L10nKeys.Finance_AllParties);
            _listHeader.textScale = 0.85f;
            _listHeader.relativePosition = new Vector3(15, 195);

            _partyRows = new UILabel[PartyCountRef.Value];
            for (int i = 0; i < _partyRows.Length; i++)
            {
                var row = AddUIComponent<UILabel>();
                row.textScale = 0.76f;
                row.relativePosition = new Vector3(22, 220 + i * 22);
                row.size = new Vector2(width - 44, 21);
                _partyRows[i] = row;
            }

            _adButtons = new UIButton[3];
            for (int tier = 0; tier < _adButtons.Length; tier++)
            {
                int capturedTier = tier;
                var button = AddUIComponent<UIButton>();
                button.size = new Vector2(188, 34);
                button.relativePosition = new Vector3(15 + tier * 198, 505);
                button.textScale = 0.72f;
                StyleButton(button);
                button.eventClick += (c, p) => AirAd(capturedTier);
                _adButtons[tier] = button;
            }

            _status = AddUIComponent<UILabel>();
            _status.textScale = 0.78f;
            _status.relativePosition = new Vector3(15, 550);
            _status.size = new Vector2(width - 30, 40);
            Refresh();
        }

        private void OnLanguageChanged()
        {
            var children = new List<GameObject>();
            foreach (Transform child in transform) children.Add(child.gameObject);
            foreach (var child in children) UnityEngine.Object.Destroy(child);
            BuildUI();
        }

        private void StyleButton(UIButton button)
        {
            button.normalBgSprite = "ButtonMenu";
            button.hoveredBgSprite = "ButtonMenuHovered";
            button.pressedBgSprite = "ButtonMenuPressed";
            button.textColor = Color.white;
        }

        private void AirAd(int tier)
        {
            CampaignFinance.EnsureState();
            var st = PoliticsState.Instance;
            if (st == null || st.SelectedCampaignPartyId < 0) return;
            int partyId = st.SelectedCampaignPartyId;
            long cost = CampaignFinance.GetAdCost(tier);
            if (!CampaignFinance.TryAirAd(partyId, tier))
            {
                _status.text = L10n.T(L10nKeys.Finance_InsufficientFunds, cost);
                return;
            }

            _status.text = L10n.T(L10nKeys.Finance_AdAired,
                Config.Parties[partyId].ShortName, cost);
            Refresh();
        }

        private void Refresh()
        {
            if (_selectedParty == null) return;
            CampaignFinance.EnsureState();
            var st = PoliticsState.Instance;
            if (st == null || Config.Parties.Length == 0) return;
            var simulation = SimulationManager.instance;
            if (simulation != null)
                _lastRefreshDay = (int)(simulation.m_currentGameTime.Ticks / TimeSpan.TicksPerDay);

            int partyId = Mathf.Clamp(st.SelectedCampaignPartyId, 0, Config.Parties.Length - 1);
            st.SelectedCampaignPartyId = partyId;
            _selectedParty.text = L10n.T(L10nKeys.Finance_Representing,
                Config.Parties[partyId].FullName);
            _treasury.text = L10n.T(L10nKeys.Finance_Treasury, st.CampaignFunds[partyId]);
            _donations.text = L10n.T(L10nKeys.Finance_Donations,
                st.LobbyistFunding[partyId], st.UnionFunding[partyId], st.MemberFunding[partyId]);
            _popularity.text = L10n.T(L10nKeys.Finance_Popularity,
                PopularityForDisplay(CampaignFinance.PopularityForParty(partyId)),
                (CampaignFinance.GetAdInfluence(partyId) * 100f).ToString("F1", System.Globalization.CultureInfo.InvariantCulture));

            if (_partyRows.Length != Config.Parties.Length)
            {
                for (int i = 0; i < _partyRows.Length; i++)
                    if (_partyRows[i] != null) UnityEngine.Object.Destroy(_partyRows[i].gameObject);
                RebuildPartyRows();
            }

            for (int i = 0; i < _partyRows.Length; i++)
            {
                _partyRows[i].text = L10n.T(L10nKeys.Finance_PartyRow,
                    Config.Parties[i].ShortName, st.CampaignFunds[i]);
                _partyRows[i].textColor = Config.Parties[i].Color;
            }

            for (int tier = 0; tier < _adButtons.Length; tier++)
            {
                long cost = CampaignFinance.GetAdCost(tier);
                _adButtons[tier].text = L10n.T(L10nKeys.Finance_AdButton,
                    L10n.T(tier == 0 ? L10nKeys.Finance_Ad_Local :
                           tier == 1 ? L10nKeys.Finance_Ad_Citywide : L10nKeys.Finance_Ad_MassMedia), cost);
                _adButtons[tier].isEnabled = st.CampaignFunds[partyId] >= cost;
            }
        }

        private void RebuildPartyRows()
        {
            _listHeader.text = L10n.T(L10nKeys.Finance_AllParties);
            _partyRows = new UILabel[PartyCountRef.Value];
            for (int i = 0; i < _partyRows.Length; i++)
            {
                var row = AddUIComponent<UILabel>();
                row.textScale = 0.76f;
                row.relativePosition = new Vector3(22, 220 + i * 22);
                row.size = new Vector2(width - 44, 21);
                _partyRows[i] = row;
            }
        }

        private static float PopularityForDisplay(float value)
        {
            return value * 100f;
        }
    }
}
