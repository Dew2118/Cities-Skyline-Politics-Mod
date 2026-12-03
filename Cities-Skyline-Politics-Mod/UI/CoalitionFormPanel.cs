using System.Collections.Generic;
using ColossalFramework.UI;
using UnityEngine;

namespace PoliticsMod
{
    public class CoalitionFormPanel : UIPanel
    {
        private static CoalitionFormPanel _instance;
        private static ElectionResult _autoOpenedResult;

        private readonly HashSet<int> _selectedPartners = new HashSet<int>();
        private readonly List<UIButton> _partnerButtons = new List<UIButton>();
        private UILabel _title;
        private UILabel _instructions;
        private UILabel _seatSummary;
        private UIScrollablePanel _partnerList;
        private UIScrollbar _partnerScrollbar;
        private UIButton _formButton;
        private UIPanel _minorityConfirmation;
        private UILabel _minorityMessage;
        private UIButton _confirmMinorityButton;
        private UIButton _cancelMinorityButton;
        private int _leadPartyId = -1;
        private int _selectedSeatTotal;
        private bool _selectionInitialized;
        private bool _selectionIsMidterm;
        private float _submitCooldown = 0f;

        public static void CheckPending()
        {
            if (!ElectionEngine.HasPendingCoalitionSelection())
            {
                _autoOpenedResult = null;
                return;
            }

            var result = PoliticsState.Instance.LastResult;
            if (_autoOpenedResult == result) return;
            if (OpenPanel()) _autoOpenedResult = result;
        }

        public static bool OpenPanel()
        {
            var view = UIView.GetAView();
            if (view == null || !ElectionEngine.CanManageCoalition()) return false;

            if (_instance == null)
                _instance = view.AddUIComponent(typeof(CoalitionFormPanel)) as CoalitionFormPanel;
            if (_instance == null) return false;

            _instance.isVisible = true;
            _instance._selectionInitialized = false;
            _instance.RefreshChoices();
            return true;
        }

        public override void Start()
        {
            base.Start();
            width = 560;
            height = 500;
            backgroundSprite = "MenuPanel2";
            canFocus = true;
            isInteractive = true;
            relativePosition = new Vector3(180, 110);
            _instance = this;
            UIHelpers.MakeDraggable(this);

            _title = AddUIComponent<UILabel>();
            _title.text = "Form a Coalition Government";
            _title.textScale = 1.15f;
            _title.relativePosition = new Vector3(15, 12);

            var close = AddUIComponent<UIButton>();
            close.text = "X";
            close.size = new Vector2(28, 24);
            close.relativePosition = new Vector3(width - 35, 8);
            close.normalBgSprite = "ButtonMenu";
            close.hoveredBgSprite = "ButtonMenuHovered";
            close.pressedBgSprite = "ButtonMenuPressed";
            close.eventClick += (c, p) => { isVisible = false; };

            _instructions = AddUIComponent<UILabel>();
            _instructions.text = "The largest party leads. Select partners to reach a seat majority.";
            _instructions.textScale = 0.85f;
            _instructions.relativePosition = new Vector3(15, 45);
            _instructions.size = new Vector2(width - 30, 22);

            _seatSummary = AddUIComponent<UILabel>();
            _seatSummary.textScale = 0.9f;
            _seatSummary.relativePosition = new Vector3(15, 72);
            _seatSummary.size = new Vector2(width - 30, 24);

            _partnerList = AddUIComponent<UIScrollablePanel>();
            _partnerList.relativePosition = new Vector3(15, 105);
            _partnerList.size = new Vector2(width - 50, height - 175);
            _partnerList.autoLayout = false;
            _partnerList.clipChildren = true;
            _partnerList.scrollWheelDirection = UIOrientation.Vertical;

            _partnerScrollbar = AddUIComponent<UIScrollbar>();
            _partnerScrollbar.relativePosition = new Vector3(width - 28, 105);
            _partnerScrollbar.size = new Vector2(12, height - 175);
            _partnerScrollbar.orientation = UIOrientation.Vertical;
            _partnerScrollbar.stepSize = 36f;
            _partnerScrollbar.incrementAmount = 72f;
            var track = _partnerScrollbar.AddUIComponent<UISlicedSprite>();
            track.size = _partnerScrollbar.size;
            track.spriteName = "ScrollbarTrack";
            var thumb = track.AddUIComponent<UISlicedSprite>();
            thumb.size = new Vector2(12, 40);
            thumb.spriteName = "ScrollbarThumb";
            _partnerScrollbar.trackObject = track;
            _partnerScrollbar.thumbObject = thumb;
            _partnerList.verticalScrollbar = _partnerScrollbar;
            _partnerList.eventMouseWheel += (c, e) =>
                _partnerList.scrollPosition = new Vector2(0,
                    Mathf.Max(0f, _partnerList.scrollPosition.y - e.wheelDelta * 40f));

            var submit = AddUIComponent<UIButton>();
            submit.text = "Form Coalition";
            submit.size = new Vector2(240, 38);
            submit.relativePosition = new Vector3((width - 240) / 2, height - 55);
            submit.normalBgSprite = "ButtonMenu";
            submit.hoveredBgSprite = "ButtonMenuHovered";
            submit.pressedBgSprite = "ButtonMenuPressed";
            submit.textColor = Color.white;
            submit.eventClick += (c, p) => SubmitCoalition();
            _formButton = submit;

            _minorityConfirmation = AddUIComponent<UIPanel>();
            _minorityConfirmation.relativePosition = new Vector3(35, 150);
            _minorityConfirmation.size = new Vector2(width - 70, 180);
            _minorityConfirmation.backgroundSprite = "GenericPanel";
            _minorityConfirmation.color = new Color32(45, 45, 50, 245);
            _minorityConfirmation.isVisible = false;

            _minorityMessage = _minorityConfirmation.AddUIComponent<UILabel>();
            _minorityMessage.relativePosition = new Vector3(15, 15);
            _minorityMessage.size = new Vector2(_minorityConfirmation.width - 30, 70);
            _minorityMessage.wordWrap = true;
            _minorityMessage.textScale = 0.95f;

            _confirmMinorityButton = _minorityConfirmation.AddUIComponent<UIButton>();
            _confirmMinorityButton.text = "Yes, form a minority government";
            _confirmMinorityButton.size = new Vector2(260, 36);
            _confirmMinorityButton.relativePosition = new Vector3(
                (_minorityConfirmation.width - 260) / 2, 95);
            _confirmMinorityButton.normalBgSprite = "ButtonMenu";
            _confirmMinorityButton.hoveredBgSprite = "ButtonMenuHovered";
            _confirmMinorityButton.pressedBgSprite = "ButtonMenuPressed";
            _confirmMinorityButton.textColor = Color.white;
            _confirmMinorityButton.eventClick += (c, p) => ConfirmMinorityGovernment();

            _cancelMinorityButton = _minorityConfirmation.AddUIComponent<UIButton>();
            _cancelMinorityButton.text = "No, continue coalition talks";
            _cancelMinorityButton.size = new Vector2(260, 30);
            _cancelMinorityButton.relativePosition = new Vector3(
                (_minorityConfirmation.width - 260) / 2, 138);
            _cancelMinorityButton.normalBgSprite = "ButtonMenu";
            _cancelMinorityButton.hoveredBgSprite = "ButtonMenuHovered";
            _cancelMinorityButton.pressedBgSprite = "ButtonMenuPressed";
            _cancelMinorityButton.textColor = Color.white;
            _cancelMinorityButton.eventClick += (c, p) => ShowMinorityConfirmation(false);

            RefreshChoices();
        }

        public override void Update()
        {
            base.Update();
            if (_submitCooldown > 0f)
            {
                _submitCooldown -= Time.deltaTime;
                if (_submitCooldown <= 0f && _formButton != null)
                {
                    _formButton.isEnabled = _selectedSeatTotal > 0;
                }
            }
        }

        public override void OnDestroy()
        {
            if (_instance == this) _instance = null;
            base.OnDestroy();
        }

        private void RefreshChoices()
        {
            if (_partnerList == null || !ElectionEngine.CanManageCoalition()) return;

            var st = PoliticsState.Instance;
            _leadPartyId = ElectionEngine.GetCoalitionLeadPartyId();
            if (_leadPartyId < 0 || _leadPartyId >= Config.Parties.Length) return;
            bool managingGovernment = st.Phase == ElectionPhase.Governing;
            if (!_selectionInitialized || _selectionIsMidterm != managingGovernment)
            {
                _selectedPartners.Clear();
                if (managingGovernment && st.CoalitionPartyIds != null)
                {
                    for (int i = 0; i < st.CoalitionPartyIds.Count; i++)
                    {
                        int partyId = st.CoalitionPartyIds[i];
                        if (partyId != _leadPartyId) _selectedPartners.Add(partyId);
                    }
                }
                _selectionIsMidterm = managingGovernment;
                _selectionInitialized = true;
            }
            if (_title != null)
                _title.text = managingGovernment ? "Manage Coalition Government" : "Form a Coalition Government";
            if (_instructions != null)
                _instructions.text = managingGovernment
                    ? "Change partners during parliament. Invited parties may reject the offer."
                    : "The largest party leads. Select partners to reach a seat majority.";

            _selectedPartners.RemoveWhere(id => id < 0 || id >= st.CurrentSeats.Length ||
                id == _leadPartyId || st.CurrentSeats[id] <= 0);
            for (int i = 0; i < _partnerButtons.Count; i++)
                if (_partnerButtons[i] != null)
                    UnityEngine.Object.Destroy(_partnerButtons[i].gameObject);
            _partnerButtons.Clear();

            int selectedSeats = st.CurrentSeats[_leadPartyId];
            for (int i = 0; i < Config.Parties.Length && i < st.CurrentSeats.Length; i++)
                if (_selectedPartners.Contains(i)) selectedSeats += st.CurrentSeats[i];

            int y = 0;
            for (int partyId = 0; partyId < Config.Parties.Length && partyId < st.CurrentSeats.Length; partyId++)
            {
                if (partyId == _leadPartyId || st.CurrentSeats[partyId] <= 0) continue;
                int selectedPartyId = partyId;
                var button = _partnerList.AddUIComponent<UIButton>();
                button.size = new Vector2(_partnerList.width - 12, 34);
                button.relativePosition = new Vector3(0, y);
                button.normalBgSprite = "ButtonMenu";
                button.hoveredBgSprite = "ButtonMenuHovered";
                button.pressedBgSprite = "ButtonMenuPressed";
                button.textScale = 0.85f;
                button.text = (_selectedPartners.Contains(partyId) ? "[X] " : "[ ] ") +
                    Config.Parties[partyId].ShortName + " - " + st.CurrentSeats[partyId] +
                    " seats" + (managingGovernment && st.CoalitionPartyIds.Contains(partyId)
                        ? " (current partner)" : "");
                button.eventClick += (c, p) =>
                {
                    if (_selectedPartners.Contains(selectedPartyId))
                        _selectedPartners.Remove(selectedPartyId);
                    else if (_selectedPartners.Count + 1 < Config.MaxCoalitionPartners)
                        _selectedPartners.Add(selectedPartyId);
                    RefreshChoices();
                };
                _partnerButtons.Add(button);
                y += 38;
            }

            _seatSummary.text = Config.Parties[_leadPartyId].ShortName + " leads: " +
                selectedSeats + " / " + ElectionEngine.GetCurrentSeatCount() +
                " seats (majority: " +
                ElectionEngine.GetCurrentSeatMajorityThreshold() + "). Selected partners: " +
                _selectedPartners.Count + " / " + (Config.MaxCoalitionPartners - 1);

            if (_formButton != null)
            {
                _selectedSeatTotal = selectedSeats;
                _formButton.isEnabled = selectedSeats > 0 && _submitCooldown <= 0f;
                _formButton.text = selectedSeats >= ElectionEngine.GetCurrentSeatMajorityThreshold()
                    ? managingGovernment ? "Propose Coalition Changes" : "Form Coalition"
                    : managingGovernment ? "Propose Minority Government" : "Form Minority Government";
            }
        }

        private void SubmitCoalition()
        {
            if (_selectedSeatTotal < ElectionEngine.GetCurrentSeatMajorityThreshold())
            {
                ShowMinorityConfirmation(true);
                return;
            }
            CompleteCoalitionSelection(false);
        }

        private void ShowMinorityConfirmation(bool show)
        {
            if (_minorityConfirmation == null) return;
            _minorityConfirmation.isVisible = show;
            _partnerList.isVisible = !show;
            _partnerScrollbar.isVisible = !show;
            _seatSummary.isVisible = !show;
            _formButton.isVisible = !show;

            if (show)
            {
                _minorityMessage.text = "This government would have " + _selectedSeatTotal +
                    " of " + ElectionEngine.GetCurrentSeatMajorityThreshold() +
                    " seats needed for a majority. Do you really want to continue with a minority government?";
                _confirmMinorityButton.text = _selectionIsMidterm
                    ? "Yes, continue as a minority government"
                    : "Yes, form a minority government";
            }
        }

        private void ConfirmMinorityGovernment()
        {
            CompleteCoalitionSelection(true);
        }

        private void CompleteCoalitionSelection(bool allowMinority)
        {
            var partners = new List<int>(_selectedPartners);
            bool managingGovernment = PoliticsState.Instance != null &&
                PoliticsState.Instance.Phase == ElectionPhase.Governing;
            string failureMessage;

            // Debounce click
            _submitCooldown = 1.0f;
            if (_formButton != null) _formButton.isEnabled = false;

            bool changed = managingGovernment
                ? ElectionEngine.TryChangeCoalition(partners, allowMinority, out failureMessage)
                : ElectionEngine.TryFormCoalition(partners, allowMinority, out failureMessage);

            if (!changed)
            {
                ElectionEngine.ShowToast(string.IsNullOrEmpty(failureMessage)
                    ? managingGovernment
                        ? "Coalition change not made. Review the proposed partners and try again."
                        : "Coalition not formed. Review the selected partners and try again."
                    : failureMessage);
                ShowMinorityConfirmation(false);
                RefreshChoices();
                return;
            }

            _selectedPartners.Clear();
            _selectionInitialized = false;
            isVisible = false;
        }
    }
}
