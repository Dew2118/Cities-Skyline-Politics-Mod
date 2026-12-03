using ColossalFramework.UI;
using UnityEngine;
using System; 
using System.Collections.Generic;

namespace PoliticsMod
{
    public class InfraTrackerUI : UIPanel
    {
        private sealed class ProgramRowUI
        {
            public CapitalProgramInstance Program;
            public UIPanel Panel;
            public UILabel Label;
            public UIButton FinishButton;
        }

        private const float MaxTrackerWidth = 520f;
        private const float MaxTrackerHeight = 420f;
        private const float ProgramRowHeight = 38f;
        private const float HeaderHeight = 30f;
        private const float MinTrackerHeight = 72f;

        public static InfraTrackerUI Instance { get; private set; }
        public bool IsDirty = true;

        private UIScrollablePanel _scrollBody;
        private UIScrollbar _scrollBar;
        private UIDragHandle _dragHandle;
        private UISprite _headerBackground;
        private readonly List<ProgramRowUI> _programRows = new List<ProgramRowUI>();
        private bool _positionInitialized;

        public static void EnsureVisible()
        {
            if (Instance == null)
            {
                var view = UIView.GetAView();
                Instance = view.AddUIComponent(typeof(InfraTrackerUI)) as InfraTrackerUI;
            }
        }

        public override void Start()
        {
            base.Start();
            Instance = this;
            backgroundSprite = "MenuPanel2";
            canFocus = true;
            isInteractive = true;

            _headerBackground = AddUIComponent<UISprite>();
            _headerBackground.spriteName = "GenericPanel";
            _headerBackground.color = new Color32(35, 44, 49, 255);
            _headerBackground.relativePosition = Vector3.zero;
            _headerBackground.size = new Vector2(width, HeaderHeight);
            _headerBackground.isInteractive = false;

            var title = AddUIComponent<UILabel>();
            title.text = "Capital Programs";
            title.textScale = 0.8f;
            title.relativePosition = new Vector3(10f, 6f);
            title.isInteractive = false;

            _scrollBody = AddUIComponent<UIScrollablePanel>();
            _scrollBody.clipChildren = true;
            _scrollBody.autoLayout = false;
            _scrollBody.scrollWheelDirection = UIOrientation.Vertical;
            _scrollBody.builtinKeyNavigation = true;
            _scrollBody.eventMouseWheel += (c, e) =>
            {
                _scrollBody.scrollPosition = new Vector2(0f,
                    Mathf.Max(0f, _scrollBody.scrollPosition.y -
                        e.wheelDelta * 40f));
            };

            _scrollBar = AddUIComponent<UIScrollbar>();
            _scrollBar.orientation = UIOrientation.Vertical;
            _scrollBar.stepSize = ProgramRowHeight;
            _scrollBar.incrementAmount = ProgramRowHeight * 2f;
            var track = _scrollBar.AddUIComponent<UISlicedSprite>();
            track.relativePosition = Vector3.zero;
            track.spriteName = "ScrollbarTrack";
            var thumb = track.AddUIComponent<UISlicedSprite>();
            thumb.spriteName = "ScrollbarThumb";
            thumb.size = new Vector2(12f, 40f);
            _scrollBar.trackObject = track;
            _scrollBar.thumbObject = thumb;
            _scrollBody.verticalScrollbar = _scrollBar;

            _dragHandle = AddUIComponent<UIDragHandle>();
            _dragHandle.target = this;
            _dragHandle.relativePosition = Vector3.zero;
            _dragHandle.size = new Vector2(width, HeaderHeight);
            _dragHandle.isInteractive = true;
            _dragHandle.canFocus = true;
            _dragHandle.name = "CapitalProgramsDragHandle";
            _dragHandle.eventMouseUp += (c, p) => SavePosition();

            var dragGrip = _dragHandle.AddUIComponent<UILabel>();
            dragGrip.text = "DRAG";
            dragGrip.textScale = 0.65f;
            dragGrip.textAlignment = UIHorizontalAlignment.Center;
            dragGrip.relativePosition = new Vector3(width - 50f, 5f);
            dragGrip.size = new Vector2(40f, 20f);
            dragGrip.isInteractive = false;

            ResizeToScreen(1);
        }

        public override void Update()
        {
            base.Update();

            var st = PoliticsState.Instance;
            bool shouldBeVisible = st?.Phase == ElectionPhase.Governing && st.ActiveCapitalPrograms != null && st.ActiveCapitalPrograms.Count > 0;

            if (!shouldBeVisible)
            {
                if (isVisible) isVisible = false;
                return;
            }

            if (IsDirty)
            {
                RefreshContent();
                IsDirty = false;
            }
        }

        private void RefreshContent()
        {
            var st = PoliticsState.Instance;
            if (st == null || st.ActiveCapitalPrograms == null) return;
            var activePrograms = new List<CapitalProgramInstance>();
            foreach (var prog in st.ActiveCapitalPrograms)
            {
                if (!prog.IsActive) continue;
                activePrograms.Add(prog);
            }

            // Keep the existing rows, and their buttons, while the program list
            // is unchanged: rebuilding destroyed the Finish button before a
            // click could complete.
            bool samePrograms = activePrograms.Count == _programRows.Count;
            for (int i = 0; samePrograms && i < activePrograms.Count; i++)
                samePrograms = ReferenceEquals(_programRows[i].Program, activePrograms[i]);

            if (!samePrograms)
            {
                ClearProgramRows();
                for (int i = 0; i < activePrograms.Count; i++)
                    AddProgramRow(activePrograms[i], i);
            }
            for (int i = 0; i < _programRows.Count; i++)
                _programRows[i].Label.text = DescribeProgram(_programRows[i].Program);

            int activeProgramCount = activePrograms.Count;

            if (activeProgramCount == 0)
            {
                isVisible = false;
                return;
            }

            isVisible = true;
            ResizeToScreen(activeProgramCount);
            _scrollBody.scrollPosition = new Vector2(0f,
                Mathf.Min(_scrollBody.scrollPosition.y,
                    Mathf.Max(0f, activeProgramCount * ProgramRowHeight -
                        _scrollBody.height)));
        }

        private static string DescribeProgram(CapitalProgramInstance program)
        {
            string title = program.Title ?? "Capital program";
            if (title.Length > 42) title = title.Substring(0, 39) + "...";
            int weeksLeft = Mathf.CeilToInt(program.DaysRemaining / 7f);
            string budgetText = program.IsOverspent
                ? $"-₡{Math.Abs(program.RemainingBudget):N0}"
                : $"₡{program.RemainingBudget:N0}";
            return $"{title}: {budgetText} ({weeksLeft} wks left)";
        }

        private void AddProgramRow(CapitalProgramInstance program, int rowIndex)
        {
            var row = _scrollBody.AddUIComponent<UIPanel>();
            row.relativePosition = new Vector3(0f, rowIndex * ProgramRowHeight);
            row.size = new Vector2(_scrollBody.width, ProgramRowHeight);
            row.isInteractive = false;

            var label = row.AddUIComponent<UILabel>();
            label.text = DescribeProgram(program);
            label.textScale = 0.72f;
            label.wordWrap = true;
            label.autoSize = false;
            label.relativePosition = new Vector3(0f, 1f);
            label.size = new Vector2(Mathf.Max(80f, row.width - 76f),
                ProgramRowHeight - 2f);
            label.isInteractive = false;

            var finish = row.AddUIComponent<UIButton>();
            finish.text = "Finish";
            finish.tooltip = "Finish this program and settle its remaining budget into the weekly base.";
            finish.size = new Vector2(66f, 24f);
            finish.relativePosition = new Vector3(row.width - 68f, 6f);
            finish.normalBgSprite = "ButtonMenu";
            finish.hoveredBgSprite = "ButtonMenuHovered";
            finish.pressedBgSprite = "ButtonMenuPressed";
            finish.textScale = 0.7f;
            finish.eventClick += (c, p) =>
            {
                if (CapitalPrograms.FinishProgram(program))
                    IsDirty = true;
            };
            _programRows.Add(new ProgramRowUI
            {
                Program = program,
                Panel = row,
                Label = label,
                FinishButton = finish
            });
        }

        private void ClearProgramRows()
        {
            for (int i = 0; i < _programRows.Count; i++)
            {
                if (_programRows[i].Panel != null)
                    UnityEngine.Object.Destroy(_programRows[i].Panel.gameObject);
            }
            _programRows.Clear();
        }

        private void ResizeToScreen(int activeProgramCount)
        {
            UIView view = GetUIView();
            if (view == null) return;

            Vector2 resolution = view.GetScreenResolution();
            float availableWidth = Mathf.Max(240f, resolution.x - 40f);
            width = Mathf.Min(MaxTrackerWidth, availableWidth);
            float availableHeight = Mathf.Max(MinTrackerHeight, resolution.y - 20f);
            float contentHeight = HeaderHeight + activeProgramCount * ProgramRowHeight + 10f;
            height = Mathf.Min(MaxTrackerHeight,
                Mathf.Min(availableHeight, Mathf.Max(MinTrackerHeight, contentHeight)));

            if (!_positionInitialized)
            {
                if (RuntimeConfig.InfraTrackerX < 0f ||
                    RuntimeConfig.InfraTrackerY < 0f)
                {
                    relativePosition = new Vector3(
                        Mathf.Max(10f, resolution.x - width - 20f),
                        120f);
                }
                else
                {
                    relativePosition = new Vector3(RuntimeConfig.InfraTrackerX,
                        RuntimeConfig.InfraTrackerY);
                }
                _positionInitialized = true;
            }

            relativePosition = new Vector3(
                Mathf.Clamp(relativePosition.x, 0f, Mathf.Max(0f, resolution.x - width)),
                Mathf.Clamp(relativePosition.y, 0f, Mathf.Max(0f, resolution.y - height)));
            RuntimeConfig.InfraTrackerX = relativePosition.x;
            RuntimeConfig.InfraTrackerY = relativePosition.y;

            _scrollBody.relativePosition = new Vector3(10f, HeaderHeight + 2f);
            _scrollBody.size = new Vector2(width - 30f, height - HeaderHeight - 8f);
            _scrollBar.relativePosition = new Vector3(width - 22f, HeaderHeight + 2f);
            _scrollBar.size = new Vector2(12f, height - HeaderHeight - 8f);
            _scrollBar.incrementAmount = ProgramRowHeight * 2f;
            if (_scrollBar.trackObject != null)
                _scrollBar.trackObject.size = _scrollBar.size;
            _dragHandle.size = new Vector2(width, HeaderHeight);
            _headerBackground.size = new Vector2(width, HeaderHeight);
            var dragGrip = _dragHandle.GetComponentInChildren<UILabel>();
            if (dragGrip != null)
                dragGrip.relativePosition = new Vector3(width - 50f, 5f);

            for (int i = 0; i < _programRows.Count; i++)
            {
                ProgramRowUI row = _programRows[i];
                if (row.Panel == null) continue;
                row.Panel.size = new Vector2(_scrollBody.width, ProgramRowHeight);
                row.Label.size = new Vector2(Mathf.Max(80f, row.Panel.width - 76f),
                    ProgramRowHeight - 2f);
                row.FinishButton.relativePosition =
                    new Vector3(row.Panel.width - 68f, 6f);
            }
        }

        private void SavePosition()
        {
            UIView view = GetUIView();
            if (view == null) return;

            Vector2 resolution = view.GetScreenResolution();
            RuntimeConfig.InfraTrackerX = Mathf.Clamp(
                relativePosition.x, 0f, Mathf.Max(0f, resolution.x - width));
            RuntimeConfig.InfraTrackerY = Mathf.Clamp(
                relativePosition.y, 0f, Mathf.Max(0f, resolution.y - height));
            relativePosition = new Vector3(RuntimeConfig.InfraTrackerX, RuntimeConfig.InfraTrackerY);
            ModSettings.Save();
        }
    }
}
