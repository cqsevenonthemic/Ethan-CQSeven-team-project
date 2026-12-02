using System;
using UnityEngine;
using UnityEngine.UI;

namespace Ethan.CQSeven.RobotSim
{
    /// <summary>
    /// Callbacks invoked by interactive dashboard controls (speed buttons, view toggle, trajectory layer toggle, retry).
    /// </summary>
    public sealed class DashboardCallbacks
    {
        public Action<float> OnSpeedChanged;
        public Action OnViewToggleClicked;
        public Action OnLayerToggleClicked;
        public Action OnRestartClicked;
        public Action OnRetryClicked;
    }

    /// <summary>
    /// Compact UGUI element references for a single station slot card (s1 or s2).
    /// </summary>
    public sealed class StationSlotCardRefs
    {
        public Image CardBackground;
        public Outline CardOutline;
        public RawImage Photo;
        public Text PhotoPlaceholder;
        public Image ScanLineImage;
        public RectTransform ScanLineTransform;
        public Text SlotIdBadgeText;
        public Image StatusBadgeBg;
        public Text StatusBadgeText;
        public Text RoleNameText;
        public Text ConfidenceText;
        public Image ConfidenceFill;
        public Text MetaInfoText;
    }

    /// <summary>
    /// Bundled references to dynamically generated dashboard UGUI elements.
    /// </summary>
    public sealed class DashboardViewRefs
    {
        // Top bar
        public Text ActBadgeText;
        public Image ActBadgeBg;
        public Text ModeBadgeText;
        public Image ModeBadgeBg;
        public Text StepStatsText;
        public Text StatusText;
        public GameObject ErrorBanner;
        public Text ErrorText;
        public Button RetryButton;

        // Restart, Layer, View & Speed controls
        public Button BtnRestart;
        public Image BgRestart;
        public Text TextRestart;
        public Button BtnLayer;
        public Text TextLayer;
        public Button BtnView;
        public Text TextView;
        public Button Btn1x;
        public Button Btn2x;
        public Button Btn20x;
        public Image Bg1x;
        public Image Bg2x;
        public Image Bg20x;

        // Left-Top LiDAR Radar Scope elements
        public RawImage RadarImage;
        public Text LidarHitCountText;
        public Text LidarPoseText;
        public Text LidarStatusText;

        // Right-Top Dual-Slot Station Recognition Pipeline elements
        public GameObject StationPanel;
        public Image[] PipelineCapsuleBgs = new Image[4];
        public Text[] PipelineCapsuleTexts = new Text[4];
        public StationSlotCardRefs SlotS1;
        public StationSlotCardRefs SlotS2;
        public Text StationCarryText;
        public Text StationErrorText;

        // Right-Bottom Progress-Bar Decision Comparison card
        public GameObject DecisionPanel;
        public Text DecisionKeepText;
        public Image DecisionKeepFill;
        public Outline DecisionKeepTrackOutline;
        public Text DecisionSwitchText;
        public Image DecisionSwitchFill;
        public Outline DecisionSwitchTrackOutline;
        public Text DecisionResultText;
        public Text DecisionReasonText;

        // Rejection alert
        public GameObject RejectionAlert;
        public Text RejectionText;

        // Left-Bottom Q-Learning Convergence Curve & Qualification card
        public Text RlHeader;
        public RawImage RlCurveImage;
        public Text RlEpisodesText;
        public Text RlConvergenceText;
        public Text RlExactText;
        public Image RlQualBannerBg;
        public Outline RlQualBannerOutline;
        public Text RlDetailText;

        public StationSlotCardRefs GetSlotCard(string slotId)
        {
            if (string.Equals(slotId, ProtocolConstants.SlotIds.S1, StringComparison.OrdinalIgnoreCase))
                return SlotS1;
            if (string.Equals(slotId, ProtocolConstants.SlotIds.S2, StringComparison.OrdinalIgnoreCase))
                return SlotS2;
            return null;
        }
    }

    /// <summary>
    /// Procedural UGUI builder and view-updater for the scientific digital-twin HUD.
    /// Applies unified deep-space glassmorphism, dual-slot vision cards, Q-Learning convergence chart,
    /// and proportional KEEP/SWITCH cost comparison bars.
    /// </summary>
    public static class DashboardLayoutBuilder
    {
        public const int RadarWidth = 312;
        public const int RadarHeight = 190;

        // Unified Deep-Space Frosted Glass Palette
        public static readonly Color GlassPanelBg = new Color(0.047f, 0.078f, 0.125f, 0.86f);
        public static readonly Color GlassIceCyanOutline = new Color(0.43f, 0.69f, 0.88f, 0.28f);
        public static readonly Color ElectricCyan = new Color(0.220f, 0.910f, 1.000f, 1f);   // #38E8FF
        public static readonly Color AmberGold = new Color(1.000f, 0.745f, 0.231f, 1f);      // #FFBE3B
        public static readonly Color EmeraldGreen = new Color(0.173f, 0.910f, 0.533f, 1f);   // #2CE888

        private const float SideCardWidth = 340f;
        private const float SlotPhotoHeight = 141f;

        public static class SlotVisualStates
        {
            public const string Undiscovered = "undiscovered";
            public const string Recognizing = "recognizing";
            public const string Waiting = ProtocolConstants.SlotStates.Waiting;
            public const string Carrying = "carrying";
            public const string Delivered = ProtocolConstants.SlotStates.Delivered;
        }

        public static DashboardViewRefs Build(Transform canvasRoot, Font font, Texture2D radarTexture, DashboardCallbacks callbacks)
        {
            return Build(canvasRoot, font, radarTexture, null, callbacks);
        }

        public static DashboardViewRefs Build(Transform canvasRoot, Font font, Texture2D radarTexture,
            Texture2D rlCurveTexture, DashboardCallbacks callbacks)
        {
            var refs = new DashboardViewRefs();

            BuildTopBar(canvasRoot, font, callbacks, refs);
            BuildLidarCard(canvasRoot, font, radarTexture, refs);
            BuildStationPipelineCard(canvasRoot, font, refs);
            BuildDecisionCard(canvasRoot, font, refs);
            BuildRejectionAlert(canvasRoot, font, refs);
            BuildRlProgressCard(canvasRoot, font, rlCurveTexture, refs);
            BuildLegendBar(canvasRoot, font);

            return refs;
        }

        private static void BuildTopBar(Transform root, Font font, DashboardCallbacks callbacks, DashboardViewRefs refs)
        {
            var topBar = CreateEmptyPanel(root, "TopBar", new Vector2(0, 1), new Vector2(1, 1),
                new Vector2(0.5f, 1), new Vector2(0, 0), new Vector2(0, 54));
            var topImg = topBar.AddComponent<Image>();
            topImg.color = GlassPanelBg;
            var outline = topBar.AddComponent<Outline>();
            outline.effectColor = GlassIceCyanOutline;
            outline.effectDistance = new Vector2(0, -1);

            // Act Badge (Left)
            var actObj = CreateEmptyPanel(topBar.transform, "ActBadge", new Vector2(0, 0.5f), new Vector2(0, 0.5f),
                new Vector2(0, 0.5f), new Vector2(16, 0), new Vector2(186, 34));
            refs.ActBadgeBg = actObj.AddComponent<Image>();
            refs.ActBadgeBg.color = new Color(0.06f, 0.44f, 0.66f, 0.92f);
            var actOutline = actObj.AddComponent<Outline>();
            actOutline.effectColor = new Color(0.35f, 0.85f, 1f, 0.35f);
            refs.ActBadgeText = CreateFittedText(actObj.transform, font, "Text", "第一幕: 全自主探索", 13,
                TextAnchor.MiddleCenter, Color.white, true);

            // Mode Badge
            var modeObj = CreateEmptyPanel(topBar.transform, "ModeBadge", new Vector2(0, 0.5f), new Vector2(0, 0.5f),
                new Vector2(0, 0.5f), new Vector2(208, 0), new Vector2(86, 34));
            refs.ModeBadgeBg = modeObj.AddComponent<Image>();
            refs.ModeBadgeBg.color = new Color(0.14f, 0.18f, 0.25f, 0.92f);
            refs.ModeBadgeText = CreateFittedText(modeObj.transform, font, "Text", "CONNECTING", 11,
                TextAnchor.MiddleCenter, AmberGold, true);

            // Real-time Step Telemetry
            var statsObj = CreateEmptyPanel(topBar.transform, "StepStats", new Vector2(0, 0.5f), new Vector2(0, 0.5f),
                new Vector2(0, 0.5f), new Vector2(300, 0), new Vector2(396, 34));
            var statsImg = statsObj.AddComponent<Image>();
            statsImg.color = new Color(0.06f, 0.10f, 0.16f, 0.78f);
            var statsOutline = statsObj.AddComponent<Outline>();
            statsOutline.effectColor = GlassIceCyanOutline;
            refs.StepStatsText = CreateFittedText(statsObj.transform, font, "Text", "探索步数: 0 | 直行: 0 | 左转: 0 | 右转: 0", 12,
                TextAnchor.MiddleCenter, new Color(0.86f, 0.93f, 1f));

            // Controls panel (Restart [R] + Layer [T] + View [V] + Speed 1x/2x/20x, anchored top-right)
            var controls = CreateEmptyPanel(topBar.transform, "ControlsPanel", new Vector2(1, 0.5f), new Vector2(1, 0.5f),
                new Vector2(1, 0.5f), new Vector2(-16, 0), new Vector2(486, 34));
            var controlsImg = controls.AddComponent<Image>();
            controlsImg.color = new Color(0.06f, 0.10f, 0.16f, 0.78f);
            var controlsOutline = controls.AddComponent<Outline>();
            controlsOutline.effectColor = GlassIceCyanOutline;

            refs.BtnRestart = CreateButton(controls.transform, font, "BtnRestart", "↻ 重跑 [R]",
                new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f),
                new Vector2(6, 0), new Vector2(96, 25), () => callbacks?.OnRestartClicked?.Invoke());
            refs.BgRestart = refs.BtnRestart.GetComponent<Image>();
            refs.BgRestart.color = new Color(0.08f, 0.36f, 0.28f, 0.92f);
            var restartOutline = refs.BtnRestart.GetComponent<Outline>();
            if (restartOutline != null)
                restartOutline.effectColor = new Color(0.17f, 0.91f, 0.53f, 0.45f);
            refs.TextRestart = refs.BtnRestart.GetComponentInChildren<Text>();
            refs.TextRestart.fontSize = 11;
            refs.TextRestart.color = new Color(0.68f, 1f, 0.86f, 1f);

            refs.BtnLayer = CreateButton(controls.transform, font, "BtnLayer", "图层: 全部叠加 [T]",
                new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f),
                new Vector2(108, 0), new Vector2(136, 25), () => callbacks?.OnLayerToggleClicked?.Invoke());
            refs.BtnLayer.GetComponent<Image>().color = new Color(0.10f, 0.24f, 0.36f, 0.92f);
            refs.TextLayer = refs.BtnLayer.GetComponentInChildren<Text>();
            refs.TextLayer.fontSize = 11;
            refs.TextLayer.color = new Color(0.75f, 0.95f, 1f, 1f);

            refs.BtnView = CreateButton(controls.transform, font, "BtnView", "视角: 俯视",
                new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f),
                new Vector2(250, 0), new Vector2(96, 25), () => callbacks?.OnViewToggleClicked?.Invoke());
            refs.TextView = refs.BtnView.GetComponentInChildren<Text>();
            refs.TextView.fontSize = 11;

            refs.Btn1x = CreateButton(controls.transform, font, "Btn1x", "1x",
                new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f),
                new Vector2(352, 0), new Vector2(38, 25), () => callbacks?.OnSpeedChanged?.Invoke(1f));
            refs.Bg1x = refs.Btn1x.GetComponent<Image>();

            refs.Btn2x = CreateButton(controls.transform, font, "Btn2x", "2x",
                new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f),
                new Vector2(394, 0), new Vector2(38, 25), () => callbacks?.OnSpeedChanged?.Invoke(2f));
            refs.Bg2x = refs.Btn2x.GetComponent<Image>();

            refs.Btn20x = CreateButton(controls.transform, font, "Btn20x", "20x",
                new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f),
                new Vector2(436, 0), new Vector2(44, 25), () => callbacks?.OnSpeedChanged?.Invoke(20f));
            refs.Bg20x = refs.Btn20x.GetComponent<Image>();

            // Status message (Centered cleanly between StepStats and ControlsPanel)
            var statusObj = CreateEmptyPanel(topBar.transform, "StatusBanner", new Vector2(0, 0.5f), new Vector2(1, 0.5f),
                new Vector2(0, 0.5f), new Vector2(704, 0), new Vector2(-1212, 34));
            var statusImg = statusObj.AddComponent<Image>();
            statusImg.color = new Color(0.05f, 0.08f, 0.13f, 0.72f);
            refs.StatusText = CreateFittedText(statusObj.transform, font, "Text", "系统准备就绪", 12,
                TextAnchor.MiddleLeft, EmeraldGreen);

            // Error Banner (Centered pop-down below top bar)
            refs.ErrorBanner = CreateEmptyPanel(root, "ErrorBanner", new Vector2(0.5f, 1), new Vector2(0.5f, 1),
                new Vector2(0.5f, 1), new Vector2(0, -60), new Vector2(860, 42));
            var errImg = refs.ErrorBanner.AddComponent<Image>();
            errImg.color = new Color(0.75f, 0.12f, 0.14f, 0.94f);
            var errOutline = refs.ErrorBanner.AddComponent<Outline>();
            errOutline.effectColor = new Color(1f, 0.45f, 0.45f, 0.65f);

            refs.ErrorText = CreateFittedText(refs.ErrorBanner.transform, font, "ErrorText", "错误信息", 13,
                TextAnchor.MiddleLeft, Color.white);
            refs.ErrorText.rectTransform.offsetMin = new Vector2(16, 0);
            refs.ErrorText.rectTransform.offsetMax = new Vector2(-110, 0);

            refs.RetryButton = CreateButton(refs.ErrorBanner.transform, font, "RetryBtn", "重试 (Retry)",
                new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(1, 0.5f),
                new Vector2(-12, 0), new Vector2(90, 30), () => callbacks?.OnRetryClicked?.Invoke());
            refs.ErrorBanner.SetActive(false);
        }

        private static void BuildLidarCard(Transform root, Font font, Texture2D radarTexture, DashboardViewRefs refs)
        {
            var card = CreateCard(root, "LidarCard", new Vector2(0, 1), new Vector2(0, 1),
                new Vector2(0, 1), new Vector2(16, -68), SideCardWidth);

            CreateCardHeader(card.transform, font, "LIDAR POLAR SCOPE · 激光雷达实时感知", ElectricCyan);

            var scopeContainer = CreateEmptyPanel(card.transform, "RadarScopeContainer",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(RadarWidth, RadarHeight));
            var scopeLe = scopeContainer.AddComponent<LayoutElement>();
            scopeLe.preferredWidth = RadarWidth;
            scopeLe.preferredHeight = RadarHeight;

            var scopeBg = scopeContainer.AddComponent<Image>();
            scopeBg.color = new Color(0.027f, 0.051f, 0.086f, 1f);
            var scopeOutline = scopeContainer.AddComponent<Outline>();
            scopeOutline.effectColor = GlassIceCyanOutline;

            var rawGo = new GameObject("RadarTextureImage");
            rawGo.transform.SetParent(scopeContainer.transform, false);
            refs.RadarImage = rawGo.AddComponent<RawImage>();
            refs.RadarImage.texture = radarTexture;
            refs.RadarImage.rectTransform.anchorMin = Vector2.zero;
            refs.RadarImage.rectTransform.anchorMax = Vector2.one;
            refs.RadarImage.rectTransform.offsetMin = Vector2.zero;
            refs.RadarImage.rectTransform.offsetMax = Vector2.zero;

            CreateRadarMarker(scopeContainer.transform, font, "-90°", new Vector2(0, 1), new Vector2(0, 1), new Vector2(6, -4), TextAnchor.UpperLeft);
            CreateRadarMarker(scopeContainer.transform, font, "0° (4.5m)", new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -4), TextAnchor.UpperCenter);
            CreateRadarMarker(scopeContainer.transform, font, "+90°", new Vector2(1, 1), new Vector2(1, 1), new Vector2(-6, -4), TextAnchor.UpperRight);
            CreateRadarMarker(scopeContainer.transform, font, "0.15m 盲区", new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 4), TextAnchor.LowerCenter);

            CreateCardText(card.transform, font, "Model", "传感器型号: Hokuyo URG-04LX · 180° 前向扇区 (0.15~4.50m)", 11, new Color(0.75f, 0.84f, 0.92f), false, 16);
            refs.LidarHitCountText = CreateCardText(card.transform, font, "Hits", "点云状态: 121 束激光 | 有效点云: 0 点", 12, AmberGold, true, 18);
            refs.LidarPoseText = CreateCardText(card.transform, font, "Pose", "位姿监控: 坐标 (0, 0) | 朝向 0° (North)", 12, EmeraldGreen, true, 18);
            refs.LidarStatusText = CreateCardText(card.transform, font, "Status", "感知状态: 实时法线防假墙建图中", 11, new Color(0.62f, 0.78f, 0.90f), false, 16);
        }

        private static void BuildStationPipelineCard(Transform root, Font font, DashboardViewRefs refs)
        {
            refs.StationPanel = CreateCard(root, "StationPipelineCard", new Vector2(1, 1), new Vector2(1, 1),
                new Vector2(1, 1), new Vector2(-16, -68), SideCardWidth);

            var panelVlg = refs.StationPanel.GetComponent<VerticalLayoutGroup>();
            if (panelVlg != null)
            {
                panelVlg.padding = new RectOffset(12, 12, 10, 12);
                panelVlg.spacing = 7;
            }

            CreateCardHeader(refs.StationPanel.transform, font, "DUAL-TARGET VISION · 双目标识别", AmberGold);

            // Section A: 4 Compact Step Status Indicator Pills (踩格 / 采图 / 推理 / 映射)
            var stepsContainer = CreateEmptyPanel(refs.StationPanel.transform, "PipelineSteps",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(316, 22));
            var stepsLe = stepsContainer.AddComponent<LayoutElement>();
            stepsLe.flexibleWidth = 1f;
            stepsLe.preferredHeight = 22;
            stepsLe.minHeight = 22;

            var hlg = stepsContainer.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            string[] stepTitles = { "● 踩格", "● 采图", "● 推理", "● 映射" };
            for (var i = 0; i < 4; i++)
            {
                var cap = new GameObject("StepCapsule_" + i);
                cap.transform.SetParent(stepsContainer.transform, false);
                refs.PipelineCapsuleBgs[i] = cap.AddComponent<Image>();
                refs.PipelineCapsuleBgs[i].color = new Color(0.08f, 0.13f, 0.20f, 0.85f);
                var capOutline = cap.AddComponent<Outline>();
                capOutline.effectColor = GlassIceCyanOutline;

                refs.PipelineCapsuleTexts[i] = CreateFittedText(cap.transform, font, "Text", stepTitles[i], 10,
                    TextAnchor.MiddleCenter, new Color(0.60f, 0.68f, 0.76f), true);
                refs.PipelineCapsuleTexts[i].rectTransform.offsetMin = new Vector2(2, 0);
                refs.PipelineCapsuleTexts[i].rectTransform.offsetMax = new Vector2(-2, 0);
            }

            // Section B: Side-by-side Equal-Width Dual Character Slots (SlotS1 | SlotS2)
            var slotsRow = CreateEmptyPanel(refs.StationPanel.transform, "SlotsRow",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(316, 224));
            var slotsHlg = slotsRow.AddComponent<HorizontalLayoutGroup>();
            slotsHlg.padding = new RectOffset(0, 0, 0, 0);
            slotsHlg.spacing = 10;
            slotsHlg.childAlignment = TextAnchor.UpperCenter;
            slotsHlg.childControlWidth = true;
            slotsHlg.childControlHeight = true;
            slotsHlg.childForceExpandWidth = true;
            slotsHlg.childForceExpandHeight = true;

            refs.SlotS1 = BuildStationSlotCard(slotsRow.transform, font, ProtocolConstants.SlotIds.S1);
            refs.SlotS2 = BuildStationSlotCard(slotsRow.transform, font, ProtocolConstants.SlotIds.S2);

            // Section C: Deep-Cyan Carry Status Bar & Error Line
            var carryBox = CreateEmptyPanel(refs.StationPanel.transform, "CarryBox",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(316, 24));
            var carryBoxLe = carryBox.AddComponent<LayoutElement>();
            carryBoxLe.flexibleWidth = 1f;
            carryBoxLe.preferredHeight = 24;
            carryBoxLe.minHeight = 24;
            var carryBoxImg = carryBox.AddComponent<Image>();
            carryBoxImg.color = new Color(0.05f, 0.18f, 0.25f, 0.85f);
            var carryBoxOutline = carryBox.AddComponent<Outline>();
            carryBoxOutline.effectColor = new Color(0.22f, 0.78f, 0.92f, 0.35f);
            carryBoxOutline.effectDistance = new Vector2(1, -1);

            refs.StationCarryText = CreateFittedText(carryBox.transform, font, "Carry", "携带状态: 未携带人物", 11,
                TextAnchor.MiddleLeft, ElectricCyan, true);
            refs.StationCarryText.rectTransform.offsetMin = new Vector2(8, 0);
            refs.StationCarryText.rectTransform.offsetMax = new Vector2(-8, 0);

            refs.StationErrorText = CreateCardText(refs.StationPanel.transform, font, "Error", "", 11, new Color(1f, 0.38f, 0.38f), true, 18);
            refs.StationErrorText.gameObject.SetActive(false);
        }

        private static StationSlotCardRefs BuildStationSlotCard(Transform parent, Font font, string slotId)
        {
            var slot = new StationSlotCardRefs();

            var cardGo = CreateEmptyPanel(parent, "SlotCard_" + slotId,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(153, 224));
            var cardLe = cardGo.AddComponent<LayoutElement>();
            cardLe.preferredWidth = 153f;
            cardLe.flexibleWidth = 1f;

            slot.CardBackground = cardGo.AddComponent<Image>();
            slot.CardOutline = cardGo.AddComponent<Outline>();

            var vlg = cardGo.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(6, 6, 6, 6);
            vlg.spacing = 5;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // 1. 1:1 Square Photo Frame (141x141)
            var photoFrame = CreateEmptyPanel(cardGo.transform, "PhotoFrame",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(SlotPhotoHeight, SlotPhotoHeight));
            var frameLe = photoFrame.AddComponent<LayoutElement>();
            frameLe.flexibleWidth = 1f;
            frameLe.preferredHeight = SlotPhotoHeight;
            frameLe.minHeight = SlotPhotoHeight;

            var frameBg = photoFrame.AddComponent<Image>();
            frameBg.color = new Color(0.03f, 0.05f, 0.085f, 1f);
            var frameOutline = photoFrame.AddComponent<Outline>();
            frameOutline.effectColor = new Color(0.28f, 0.46f, 0.64f, 0.35f);

            slot.PhotoPlaceholder = CreateFittedText(photoFrame.transform, font, "Placeholder",
                "待踩格触发", 11, TextAnchor.MiddleCenter,
                new Color(0.42f, 0.50f, 0.60f, 0.88f));

            var photoGo = new GameObject("Photo");
            photoGo.transform.SetParent(photoFrame.transform, false);
            var photoRt = photoGo.AddComponent<RectTransform>();
            photoRt.anchorMin = Vector2.zero;
            photoRt.anchorMax = Vector2.one;
            photoRt.offsetMin = Vector2.zero;
            photoRt.offsetMax = Vector2.zero;
            slot.Photo = photoGo.AddComponent<RawImage>();
            slot.Photo.raycastTarget = false;
            var photoArf = photoGo.AddComponent<AspectRatioFitter>();
            photoArf.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            photoArf.aspectRatio = 1f;
            slot.Photo.enabled = false;

            // Oscillating scan line during ONNX inference
            var scanLineGo = new GameObject("ScanLine");
            scanLineGo.transform.SetParent(photoFrame.transform, false);
            slot.ScanLineTransform = scanLineGo.AddComponent<RectTransform>();
            slot.ScanLineTransform.anchorMin = new Vector2(0, 0.5f);
            slot.ScanLineTransform.anchorMax = new Vector2(1, 0.5f);
            slot.ScanLineTransform.sizeDelta = new Vector2(0, 2.5f);
            slot.ScanLineImage = scanLineGo.AddComponent<Image>();
            slot.ScanLineImage.color = new Color(0.22f, 0.91f, 1f, 0.88f);
            slot.ScanLineImage.raycastTarget = false;
            var scanGlow = scanLineGo.AddComponent<Outline>();
            scanGlow.effectColor = new Color(0.15f, 0.80f, 1f, 0.90f);
            scanGlow.effectDistance = new Vector2(0, 2);
            scanLineGo.SetActive(false);

            // Top-Left Slot ID Badge (s1 / s2)
            var idBadge = CreateEmptyPanel(photoFrame.transform, "SlotIdBadge",
                new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1),
                new Vector2(4, -4), new Vector2(26, 17));
            var idBg = idBadge.AddComponent<Image>();
            idBg.color = new Color(0.04f, 0.08f, 0.14f, 0.88f);
            idBg.raycastTarget = false;
            var idOutline = idBadge.AddComponent<Outline>();
            idOutline.effectColor = GlassIceCyanOutline;
            slot.SlotIdBadgeText = CreateFittedText(idBadge.transform, font, "Text", slotId, 10,
                TextAnchor.MiddleCenter, ElectricCyan, true);
            slot.SlotIdBadgeText.rectTransform.offsetMin = new Vector2(2, 0);
            slot.SlotIdBadgeText.rectTransform.offsetMax = new Vector2(-2, 0);

            // Bottom-Right Dynamic Status Badge
            var statusBadge = CreateEmptyPanel(photoFrame.transform, "StatusBadge",
                new Vector2(1, 0), new Vector2(1, 0), new Vector2(1, 0),
                new Vector2(-4, 4), new Vector2(72, 18));
            slot.StatusBadgeBg = statusBadge.AddComponent<Image>();
            slot.StatusBadgeBg.raycastTarget = false;
            slot.StatusBadgeText = CreateFittedText(statusBadge.transform, font, "Text", "未发现", 10,
                TextAnchor.MiddleCenter, Color.white, true);
            slot.StatusBadgeText.rectTransform.offsetMin = new Vector2(3, 0);
            slot.StatusBadgeText.rectTransform.offsetMax = new Vector2(-3, 0);

            // 2. Role Name + Confidence Percentage Row (18px)
            var roleRow = CreateEmptyPanel(cardGo.transform, "RoleRow",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(SlotPhotoHeight, 18));
            var roleRowLe = roleRow.AddComponent<LayoutElement>();
            roleRowLe.flexibleWidth = 1f;
            roleRowLe.preferredHeight = 18;
            roleRowLe.minHeight = 18;

            var roleHlg = roleRow.AddComponent<HorizontalLayoutGroup>();
            roleHlg.padding = new RectOffset(0, 0, 0, 0);
            roleHlg.spacing = 4;
            roleHlg.childControlWidth = true;
            roleHlg.childControlHeight = true;
            roleHlg.childForceExpandWidth = false;
            roleHlg.childForceExpandHeight = true;

            var roleGo = new GameObject("RoleName");
            roleGo.transform.SetParent(roleRow.transform, false);
            var roleLe = roleGo.AddComponent<LayoutElement>();
            roleLe.flexibleWidth = 1f;
            slot.RoleNameText = roleGo.AddComponent<Text>();
            slot.RoleNameText.font = font;
            slot.RoleNameText.text = "未识别";
            slot.RoleNameText.fontSize = 12;
            slot.RoleNameText.fontStyle = FontStyle.Bold;
            slot.RoleNameText.color = new Color(0.55f, 0.62f, 0.70f, 1f);
            slot.RoleNameText.alignment = TextAnchor.MiddleLeft;
            slot.RoleNameText.horizontalOverflow = HorizontalWrapMode.Overflow;
            slot.RoleNameText.verticalOverflow = VerticalWrapMode.Overflow;
            slot.RoleNameText.raycastTarget = false;

            var confGo = new GameObject("Confidence");
            confGo.transform.SetParent(roleRow.transform, false);
            var confLe = confGo.AddComponent<LayoutElement>();
            confLe.preferredWidth = 44f;
            slot.ConfidenceText = confGo.AddComponent<Text>();
            slot.ConfidenceText.font = font;
            slot.ConfidenceText.text = "--";
            slot.ConfidenceText.fontSize = 11;
            slot.ConfidenceText.fontStyle = FontStyle.Bold;
            slot.ConfidenceText.color = new Color(0.55f, 0.62f, 0.70f, 1f);
            slot.ConfidenceText.alignment = TextAnchor.MiddleRight;
            slot.ConfidenceText.horizontalOverflow = HorizontalWrapMode.Overflow;
            slot.ConfidenceText.verticalOverflow = VerticalWrapMode.Overflow;
            slot.ConfidenceText.raycastTarget = false;

            // 3. 6px Confidence Progress Bar
            var track = CreateEmptyPanel(cardGo.transform, "ConfTrack",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(SlotPhotoHeight, 6));
            var trackLe = track.AddComponent<LayoutElement>();
            trackLe.flexibleWidth = 1f;
            trackLe.preferredHeight = 6;
            trackLe.minHeight = 6;
            var trackImg = track.AddComponent<Image>();
            trackImg.color = new Color(0.08f, 0.12f, 0.18f, 1f);
            trackImg.raycastTarget = false;

            var fill = CreateEmptyPanel(track.transform, "Fill",
                new Vector2(0, 0), new Vector2(0, 1),
                new Vector2(0, 0.5f), Vector2.zero, Vector2.zero);
            fill.GetComponent<RectTransform>().offsetMin = Vector2.zero;
            fill.GetComponent<RectTransform>().offsetMax = Vector2.zero;
            slot.ConfidenceFill = fill.AddComponent<Image>();
            slot.ConfidenceFill.raycastTarget = false;

            // 4. Compact 2-Line Meta Info (发现格 + 目标)
            var metaGo = new GameObject("MetaInfo");
            metaGo.transform.SetParent(cardGo.transform, false);
            var metaLe = metaGo.AddComponent<LayoutElement>();
            metaLe.flexibleWidth = 1f;
            metaLe.preferredHeight = 32;
            metaLe.minHeight = 32;
            slot.MetaInfoText = metaGo.AddComponent<Text>();
            slot.MetaInfoText.font = font;
            slot.MetaInfoText.fontSize = 11;
            slot.MetaInfoText.lineSpacing = 1.10f;
            slot.MetaInfoText.alignment = TextAnchor.UpperLeft;
            slot.MetaInfoText.color = new Color(0.62f, 0.70f, 0.78f, 1f);
            slot.MetaInfoText.text = "发现格: 待探索\n目标: 待定";
            slot.MetaInfoText.horizontalOverflow = HorizontalWrapMode.Overflow;
            slot.MetaInfoText.verticalOverflow = VerticalWrapMode.Overflow;
            slot.MetaInfoText.raycastTarget = false;

            SetSlotVisualState(slot, SlotVisualStates.Undiscovered);
            return slot;
        }

        private static void BuildDecisionCard(Transform root, Font font, DashboardViewRefs refs)
        {
            refs.DecisionPanel = CreateCard(root, "DecisionCard", new Vector2(1, 0), new Vector2(1, 0),
                new Vector2(1, 0), new Vector2(-16, 16), SideCardWidth);

            CreateCardHeader(refs.DecisionPanel.transform, font, "COST EVALUATION · 原地换人代价评估", ElectricCyan);

            refs.DecisionKeepFill = BuildCostComparisonBar(
                refs.DecisionPanel.transform, font, "KeepCostBar",
                "KEEP · 保持当前派送", AmberGold,
                out refs.DecisionKeepText, out refs.DecisionKeepTrackOutline);

            refs.DecisionSwitchFill = BuildCostComparisonBar(
                refs.DecisionPanel.transform, font, "SwitchCostBar",
                "SWITCH · 原地换人派送", EmeraldGreen,
                out refs.DecisionSwitchText, out refs.DecisionSwitchTrackOutline);

            refs.DecisionResultText = CreateCardText(refs.DecisionPanel.transform, font, "Result",
                "决策判定: 等待双站点激活代价评估", 12, new Color(0.75f, 0.85f, 0.95f), true, 18);
            refs.DecisionReasonText = CreateCardText(refs.DecisionPanel.transform, font, "Reason",
                "决策依据: 机器鼠携载首个人物途经第二站点时实时对比", 11, new Color(0.60f, 0.70f, 0.82f), false, 16);
        }

        private static Image BuildCostComparisonBar(Transform parent, Font font, string name, string leftLabel,
            Color barColor, out Text rightValueText, out Outline trackOutline)
        {
            var container = CreateEmptyPanel(parent, name, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(312, 31));
            var containerLe = container.AddComponent<LayoutElement>();
            containerLe.flexibleWidth = 1f;
            containerLe.preferredHeight = 31;
            containerLe.minHeight = 31;

            var vlg = container.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(0, 0, 0, 0);
            vlg.spacing = 4;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var labelRow = CreateEmptyPanel(container.transform, "LabelRow",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(312, 17));
            var labelRowLe = labelRow.AddComponent<LayoutElement>();
            labelRowLe.flexibleWidth = 1f;
            labelRowLe.preferredHeight = 17;
            labelRowLe.minHeight = 17;

            var hlg = labelRow.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(0, 0, 0, 0);
            hlg.spacing = 4;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;

            var titleGo = new GameObject("Title");
            titleGo.transform.SetParent(labelRow.transform, false);
            var titleLe = titleGo.AddComponent<LayoutElement>();
            titleLe.flexibleWidth = 1f;
            var titleTxt = titleGo.AddComponent<Text>();
            titleTxt.font = font;
            titleTxt.text = leftLabel;
            titleTxt.fontSize = 11;
            titleTxt.fontStyle = FontStyle.Bold;
            titleTxt.color = new Color(0.84f, 0.90f, 0.96f, 1f);
            titleTxt.alignment = TextAnchor.MiddleLeft;
            titleTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
            titleTxt.raycastTarget = false;

            var valGo = new GameObject("Value");
            valGo.transform.SetParent(labelRow.transform, false);
            var valLe = valGo.AddComponent<LayoutElement>();
            valLe.preferredWidth = 128f;
            rightValueText = valGo.AddComponent<Text>();
            rightValueText.font = font;
            rightValueText.text = "-- 步";
            rightValueText.fontSize = 11;
            rightValueText.fontStyle = FontStyle.Bold;
            rightValueText.color = new Color(0.65f, 0.72f, 0.80f, 1f);
            rightValueText.alignment = TextAnchor.MiddleRight;
            rightValueText.horizontalOverflow = HorizontalWrapMode.Overflow;
            rightValueText.raycastTarget = false;

            var track = CreateEmptyPanel(container.transform, "Track",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(312, 10));
            var trackLe = track.AddComponent<LayoutElement>();
            trackLe.flexibleWidth = 1f;
            trackLe.preferredHeight = 10;
            trackLe.minHeight = 10;
            var trackImg = track.AddComponent<Image>();
            trackImg.color = new Color(0.07f, 0.11f, 0.17f, 0.95f);
            trackImg.raycastTarget = false;
            trackOutline = track.AddComponent<Outline>();
            trackOutline.effectColor = new Color(0.30f, 0.48f, 0.65f, 0.25f);
            trackOutline.effectDistance = new Vector2(1, -1);

            var fill = CreateEmptyPanel(track.transform, "Fill",
                new Vector2(0, 0), new Vector2(0, 1),
                new Vector2(0, 0.5f), Vector2.zero, Vector2.zero);
            var fillRt = fill.GetComponent<RectTransform>();
            fillRt.offsetMin = new Vector2(1, 1);
            fillRt.offsetMax = new Vector2(-1, -1);
            var fillImg = fill.AddComponent<Image>();
            fillImg.color = new Color(barColor.r, barColor.g, barColor.b, 0.35f);
            fillImg.raycastTarget = false;

            return fillImg;
        }

        private static void BuildRejectionAlert(Transform root, Font font, DashboardViewRefs refs)
        {
            refs.RejectionAlert = CreateEmptyPanel(root, "RejectionAlert", new Vector2(0.5f, 0), new Vector2(0.5f, 0),
                new Vector2(0.5f, 0), new Vector2(0, 140), new Vector2(560, 68));
            var bg = refs.RejectionAlert.AddComponent<Image>();
            bg.color = new Color(0.78f, 0.14f, 0.16f, 0.94f);
            var outline = refs.RejectionAlert.AddComponent<Outline>();
            outline.effectColor = new Color(1f, 0.45f, 0.45f, 0.75f);

            refs.RejectionText = CreateFittedText(refs.RejectionAlert.transform, font, "Text",
                "⚠ 目的地拒收：角色身份不符！\n已记录拒收事件并向规划服务请求自动纠偏路径。", 14,
                TextAnchor.MiddleCenter, Color.white, true);
            refs.RejectionText.rectTransform.offsetMin = new Vector2(16, 0);
            refs.RejectionText.rectTransform.offsetMax = new Vector2(-16, 0);

            refs.RejectionAlert.SetActive(false);
        }

        private static void BuildRlProgressCard(Transform root, Font font, Texture2D rlCurveTexture, DashboardViewRefs refs)
        {
            var panel = CreateCard(root, "RlCard", new Vector2(0, 0), new Vector2(0, 0),
                new Vector2(0, 0), new Vector2(16, 16), SideCardWidth);

            refs.RlHeader = CreateCardHeader(panel.transform, font, "Q-LEARNING · 离线寻优与收敛监测", ElectricCyan);

            // Middle row: Left 160x76 Convergence Curve + Right Telemetry Metrics
            var midRow = CreateEmptyPanel(panel.transform, "CurveAndStatsRow",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(312, 76));
            var midRowLe = midRow.AddComponent<LayoutElement>();
            midRowLe.flexibleWidth = 1f;
            midRowLe.preferredHeight = 76;
            midRowLe.minHeight = 76;

            var midHlg = midRow.AddComponent<HorizontalLayoutGroup>();
            midHlg.padding = new RectOffset(0, 0, 0, 0);
            midHlg.spacing = 10;
            midHlg.childAlignment = TextAnchor.MiddleLeft;
            midHlg.childControlWidth = true;
            midHlg.childControlHeight = true;
            midHlg.childForceExpandWidth = false;
            midHlg.childForceExpandHeight = true;

            // Left 160x76 Curve Viewport
            var curveFrame = CreateEmptyPanel(midRow.transform, "CurveFrame",
                new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f),
                Vector2.zero, new Vector2(160, 76));
            var curveFrameLe = curveFrame.AddComponent<LayoutElement>();
            curveFrameLe.preferredWidth = 160;
            curveFrameLe.minWidth = 160;
            curveFrameLe.preferredHeight = 76;
            curveFrameLe.minHeight = 76;

            var curveFrameBg = curveFrame.AddComponent<Image>();
            curveFrameBg.color = new Color(0.027f, 0.051f, 0.086f, 1f);
            var curveFrameOutline = curveFrame.AddComponent<Outline>();
            curveFrameOutline.effectColor = GlassIceCyanOutline;

            var curveRawGo = new GameObject("RlCurveRawImage");
            curveRawGo.transform.SetParent(curveFrame.transform, false);
            refs.RlCurveImage = curveRawGo.AddComponent<RawImage>();
            refs.RlCurveImage.texture = rlCurveTexture;
            refs.RlCurveImage.raycastTarget = false;
            refs.RlCurveImage.rectTransform.anchorMin = Vector2.zero;
            refs.RlCurveImage.rectTransform.anchorMax = Vector2.one;
            refs.RlCurveImage.rectTransform.offsetMin = Vector2.zero;
            refs.RlCurveImage.rectTransform.offsetMax = Vector2.zero;

            CreateRadarMarker(curveFrame.transform, font, "STEPS", new Vector2(0, 1), new Vector2(0, 1), new Vector2(5, -3), TextAnchor.UpperLeft);
            CreateRadarMarker(curveFrame.transform, font, "EPISODE →", new Vector2(1, 0), new Vector2(1, 0), new Vector2(-5, 2), TextAnchor.LowerRight);

            // Right Compact Telemetry Column (EPISODES / CONVERGENCE / EXACT_STEPS)
            var metricsCol = CreateEmptyPanel(midRow.transform, "MetricsColumn",
                new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f),
                Vector2.zero, new Vector2(142, 76));
            var metricsLe = metricsCol.AddComponent<LayoutElement>();
            metricsLe.flexibleWidth = 1f;
            metricsLe.preferredHeight = 76;

            var metricsVlg = metricsCol.AddComponent<VerticalLayoutGroup>();
            metricsVlg.padding = new RectOffset(0, 0, 1, 1);
            metricsVlg.spacing = 3;
            metricsVlg.childControlWidth = true;
            metricsVlg.childControlHeight = true;
            metricsVlg.childForceExpandWidth = true;
            metricsVlg.childForceExpandHeight = true;

            refs.RlEpisodesText = CreateCardText(metricsCol.transform, font, "EpisodesMetric",
                "<color=#7296B8>EPISODES</color>  <b>待触发</b>", 11, Color.white, false, 22);
            refs.RlConvergenceText = CreateCardText(metricsCol.transform, font, "ConvergenceMetric",
                "<color=#7296B8>CONVERGENCE</color>  <b>--</b>", 11, Color.white, false, 22);
            refs.RlExactText = CreateCardText(metricsCol.transform, font, "ExactMetric",
                "<color=#7296B8>EXACT</color>  <b>--</b>", 11, Color.white, false, 22);

            // Bottom Dynamic Route Qualification Banner with Glowing Emerald/Amber Border
            var banner = CreateEmptyPanel(panel.transform, "QualificationBanner",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(312, 26));
            var bannerLe = banner.AddComponent<LayoutElement>();
            bannerLe.flexibleWidth = 1f;
            bannerLe.preferredHeight = 26;
            bannerLe.minHeight = 26;

            refs.RlQualBannerBg = banner.AddComponent<Image>();
            refs.RlQualBannerBg.color = new Color(0.05f, 0.14f, 0.22f, 0.85f);
            refs.RlQualBannerOutline = banner.AddComponent<Outline>();
            refs.RlQualBannerOutline.effectColor = GlassIceCyanOutline;
            refs.RlQualBannerOutline.effectDistance = new Vector2(1.2f, -1.2f);

            refs.RlDetailText = CreateFittedText(banner.transform, font, "QualificationText",
                "● 16×16 迷宫在线探索建图中 · 待双目标核验后寻优", 11,
                TextAnchor.MiddleCenter, new Color(0.75f, 0.90f, 1f), true);
            refs.RlDetailText.rectTransform.offsetMin = new Vector2(6, 0);
            refs.RlDetailText.rectTransform.offsetMax = new Vector2(-6, 0);
        }

        private static void BuildLegendBar(Transform root, Font font)
        {
            var bar = CreateEmptyPanel(root, "BottomLegendBar",
                new Vector2(0.5f, 0), new Vector2(0.5f, 0),
                new Vector2(0.5f, 0), new Vector2(0, 16), new Vector2(620, 30));

            var barImg = bar.AddComponent<Image>();
            barImg.color = GlassPanelBg;

            var outline = bar.AddComponent<Outline>();
            outline.effectColor = GlassIceCyanOutline;
            outline.effectDistance = new Vector2(1, -1);

            var hlg = bar.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(16, 16, 4, 4);
            hlg.spacing = 14;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            var qyDestName = MazeLayout.GetDestinationDisplayName(ProtocolConstants.Roles.QuYuan);
            var zjDestName = MazeLayout.GetDestinationDisplayName(ProtocolConstants.Roles.ZhaoJun);

            CreateLegendItem(bar.transform, font, "■ " + qyDestName, AmberGold);
            CreateLegendItem(bar.transform, font, "■ " + zjDestName, EmeraldGreen);
            CreateLegendItem(bar.transform, font, "■ 已探索格", new Color(0.28f, 0.56f, 0.82f));
            CreateLegendItem(bar.transform, font, "━ 探索痕迹网", ElectricCyan);
            CreateLegendItem(bar.transform, font, "━ 最优/最佳路线", AmberGold);
            CreateLegendItem(bar.transform, font, "● 激光点云", new Color(1f, 0.43f, 0.19f));
        }

        // ======================= VIEW UPDATE HELPERS =======================

        public static void SetPipelineStage(DashboardViewRefs refs, PipelineStepStage stage, string error = null)
        {
            if (refs == null) return;

            var idleBg = new Color(0.08f, 0.13f, 0.20f, 0.85f);
            var activeGreenBg = new Color(0.08f, 0.46f, 0.30f, 0.92f);
            var activeAmberBg = new Color(0.68f, 0.44f, 0.08f, 0.92f);
            var errorRedBg = new Color(0.72f, 0.14f, 0.16f, 0.94f);

            switch (stage)
            {
                case PipelineStepStage.Standby:
                    for (var i = 0; i < 4; i++)
                    {
                        if (refs.PipelineCapsuleBgs[i] != null) refs.PipelineCapsuleBgs[i].color = idleBg;
                        if (refs.PipelineCapsuleTexts[i] != null) refs.PipelineCapsuleTexts[i].color = new Color(0.58f, 0.66f, 0.75f);
                    }
                    if (refs.PipelineCapsuleTexts[2] != null) refs.PipelineCapsuleTexts[2].text = "● 推理";
                    break;

                case PipelineStepStage.Discovered:
                case PipelineStepStage.Recognizing:
                    if (refs.PipelineCapsuleBgs[0] != null) refs.PipelineCapsuleBgs[0].color = activeGreenBg;
                    if (refs.PipelineCapsuleTexts[0] != null) refs.PipelineCapsuleTexts[0].color = EmeraldGreen;
                    if (refs.PipelineCapsuleBgs[1] != null) refs.PipelineCapsuleBgs[1].color = activeGreenBg;
                    if (refs.PipelineCapsuleTexts[1] != null) refs.PipelineCapsuleTexts[1].color = EmeraldGreen;
                    if (refs.PipelineCapsuleBgs[2] != null) refs.PipelineCapsuleBgs[2].color = activeAmberBg;
                    if (refs.PipelineCapsuleTexts[2] != null)
                    {
                        refs.PipelineCapsuleTexts[2].text = "● 推理中";
                        refs.PipelineCapsuleTexts[2].color = AmberGold;
                    }
                    if (refs.PipelineCapsuleBgs[3] != null) refs.PipelineCapsuleBgs[3].color = idleBg;
                    if (refs.PipelineCapsuleTexts[3] != null) refs.PipelineCapsuleTexts[3].color = new Color(0.58f, 0.66f, 0.75f);
                    break;

                case PipelineStepStage.Completed:
                    for (var i = 0; i < 4; i++)
                    {
                        if (refs.PipelineCapsuleBgs[i] != null) refs.PipelineCapsuleBgs[i].color = activeGreenBg;
                        if (refs.PipelineCapsuleTexts[i] != null) refs.PipelineCapsuleTexts[i].color = EmeraldGreen;
                    }
                    if (refs.PipelineCapsuleTexts[2] != null) refs.PipelineCapsuleTexts[2].text = "● 推理";
                    break;

                case PipelineStepStage.Failed:
                    if (refs.PipelineCapsuleBgs[0] != null) refs.PipelineCapsuleBgs[0].color = activeGreenBg;
                    if (refs.PipelineCapsuleBgs[1] != null) refs.PipelineCapsuleBgs[1].color = activeGreenBg;
                    if (refs.PipelineCapsuleBgs[2] != null) refs.PipelineCapsuleBgs[2].color = errorRedBg;
                    if (refs.PipelineCapsuleTexts[2] != null)
                    {
                        refs.PipelineCapsuleTexts[2].text = "● 501异常";
                        refs.PipelineCapsuleTexts[2].color = Color.white;
                    }
                    if (refs.PipelineCapsuleBgs[3] != null) refs.PipelineCapsuleBgs[3].color = idleBg;
                    if (refs.StationErrorText != null)
                    {
                        refs.StationErrorText.text = "⚠ " + (error ?? "图像识别服务暂未就绪 (501)");
                        refs.StationErrorText.gameObject.SetActive(true);
                    }
                    break;
            }
        }

        public static Texture2D LoadSlotPhoto(StationSlotCardRefs slotRefs, Texture2D oldTexture, byte[] imageBytes)
        {
            if (slotRefs?.Photo == null || imageBytes == null || imageBytes.Length == 0)
                return oldTexture;

            var newTex = new Texture2D(2, 2, TextureFormat.RGB24, false);
            if (newTex.LoadImage(imageBytes))
            {
                if (oldTexture != null)
                    UnityEngine.Object.Destroy(oldTexture);
                slotRefs.Photo.texture = newTex;
                slotRefs.Photo.enabled = true;
                if (slotRefs.PhotoPlaceholder != null)
                    slotRefs.PhotoPlaceholder.gameObject.SetActive(false);
                return newTex;
            }

            UnityEngine.Object.Destroy(newTex);
            return oldTexture;
        }

        public static void UpdateSlotDiscovered(StationSlotCardRefs slotRefs, StationRuntimeState station)
        {
            if (slotRefs == null || station == null)
                return;

            SetSlotVisualState(slotRefs, SlotVisualStates.Recognizing);
            if (slotRefs.ScanLineImage != null)
                slotRefs.ScanLineImage.gameObject.SetActive(true);

            if (slotRefs.RoleNameText != null)
            {
                slotRefs.RoleNameText.text = "识别中...";
                slotRefs.RoleNameText.color = AmberGold;
            }
            if (slotRefs.ConfidenceText != null)
            {
                slotRefs.ConfidenceText.text = "--";
                slotRefs.ConfidenceText.color = new Color(0.75f, 0.82f, 0.90f, 1f);
            }
            if (slotRefs.ConfidenceFill != null)
                slotRefs.ConfidenceFill.rectTransform.anchorMax = new Vector2(0f, 1f);

            var cell = station.HasRecognitionCell ? station.RecognitionCell : station.Cell;
            if (slotRefs.MetaInfoText != null)
            {
                slotRefs.MetaInfoText.color = new Color(0.82f, 0.88f, 0.95f, 1f);
                slotRefs.MetaInfoText.text =
                    "发现格: (" + cell.x + ", " + cell.y + ")\n" +
                    "目标: 推理中...";
            }
        }

        public static void UpdateSlotRecognized(StationSlotCardRefs slotRefs, StationRuntimeState station)
        {
            if (slotRefs == null || station == null)
                return;

            if (slotRefs.ScanLineImage != null)
                slotRefs.ScanLineImage.gameObject.SetActive(false);

            var roleCh = ProtocolConstants.Roles.ToDisplayName(station.PredictedRole, "未知");
            var conf = Mathf.Clamp01(station.Confidence);

            if (slotRefs.RoleNameText != null)
            {
                slotRefs.RoleNameText.text = roleCh;
                slotRefs.RoleNameText.color = Color.white;
            }
            if (slotRefs.ConfidenceText != null)
            {
                slotRefs.ConfidenceText.text = (conf * 100f).ToString("F1") + "%";
                slotRefs.ConfidenceText.color = AmberGold;
            }
            if (slotRefs.ConfidenceFill != null)
                slotRefs.ConfidenceFill.rectTransform.anchorMax = new Vector2(conf, 1f);

            var cell = station.HasRecognitionCell ? station.RecognitionCell : station.Cell;
            var destDisplay = MazeLayout.GetDestinationDisplayName(station.PredictedRole);
            if (string.IsNullOrEmpty(destDisplay))
                destDisplay = "--";

            if (slotRefs.MetaInfoText != null)
            {
                slotRefs.MetaInfoText.color = new Color(0.84f, 0.90f, 0.96f, 1f);
                slotRefs.MetaInfoText.text =
                    "发现格: (" + cell.x + ", " + cell.y + ")\n" +
                    "目标: " + destDisplay;
            }
        }

        public static void SetSlotVisualState(StationSlotCardRefs slotRefs, string visualState)
        {
            if (slotRefs == null)
                return;

            if (string.Equals(visualState, SlotVisualStates.Carrying, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(visualState, ProtocolConstants.SlotStates.Carried, StringComparison.OrdinalIgnoreCase))
            {
                if (slotRefs.CardBackground != null) slotRefs.CardBackground.color = new Color(0.16f, 0.12f, 0.05f, 0.92f);
                if (slotRefs.CardOutline != null)
                {
                    slotRefs.CardOutline.effectColor = AmberGold; // #FFBE3B
                    slotRefs.CardOutline.effectDistance = new Vector2(2f, -2f);
                }
                if (slotRefs.ConfidenceFill != null) slotRefs.ConfidenceFill.color = AmberGold;
                if (slotRefs.StatusBadgeBg != null) slotRefs.StatusBadgeBg.color = AmberGold;
                if (slotRefs.StatusBadgeText != null)
                {
                    slotRefs.StatusBadgeText.text = "★ 携载中";
                    slotRefs.StatusBadgeText.color = new Color(0.08f, 0.06f, 0.01f, 1f);
                }
            }
            else if (string.Equals(visualState, SlotVisualStates.Delivered, StringComparison.OrdinalIgnoreCase))
            {
                if (slotRefs.CardBackground != null) slotRefs.CardBackground.color = new Color(0.05f, 0.16f, 0.11f, 0.92f);
                if (slotRefs.CardOutline != null)
                {
                    slotRefs.CardOutline.effectColor = EmeraldGreen; // #2CE888
                    slotRefs.CardOutline.effectDistance = new Vector2(2f, -2f);
                }
                if (slotRefs.ConfidenceFill != null) slotRefs.ConfidenceFill.color = EmeraldGreen;
                if (slotRefs.StatusBadgeBg != null) slotRefs.StatusBadgeBg.color = EmeraldGreen;
                if (slotRefs.StatusBadgeText != null)
                {
                    slotRefs.StatusBadgeText.text = "✓ 已送达";
                    slotRefs.StatusBadgeText.color = new Color(0.03f, 0.11f, 0.06f, 1f);
                }
            }
            else if (string.Equals(visualState, SlotVisualStates.Waiting, StringComparison.OrdinalIgnoreCase))
            {
                if (slotRefs.CardBackground != null) slotRefs.CardBackground.color = new Color(0.07f, 0.12f, 0.19f, 0.90f);
                if (slotRefs.CardOutline != null)
                {
                    slotRefs.CardOutline.effectColor = new Color(0.35f, 0.62f, 0.86f, 0.65f);
                    slotRefs.CardOutline.effectDistance = new Vector2(1.2f, -1.2f);
                }
                if (slotRefs.ConfidenceFill != null) slotRefs.ConfidenceFill.color = ElectricCyan;
                if (slotRefs.StatusBadgeBg != null) slotRefs.StatusBadgeBg.color = new Color(0.14f, 0.30f, 0.46f, 0.94f);
                if (slotRefs.StatusBadgeText != null)
                {
                    slotRefs.StatusBadgeText.text = "等待接回";
                    slotRefs.StatusBadgeText.color = new Color(0.86f, 0.94f, 1f, 1f);
                }
            }
            else if (string.Equals(visualState, SlotVisualStates.Recognizing, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(visualState, ProtocolConstants.SlotStates.Discovered, StringComparison.OrdinalIgnoreCase))
            {
                if (slotRefs.CardBackground != null) slotRefs.CardBackground.color = new Color(0.08f, 0.13f, 0.20f, 0.92f);
                if (slotRefs.CardOutline != null)
                {
                    slotRefs.CardOutline.effectColor = ElectricCyan;
                    slotRefs.CardOutline.effectDistance = new Vector2(1.5f, -1.5f);
                }
                if (slotRefs.ConfidenceFill != null) slotRefs.ConfidenceFill.color = AmberGold;
                if (slotRefs.StatusBadgeBg != null) slotRefs.StatusBadgeBg.color = new Color(0.80f, 0.50f, 0.08f, 0.94f);
                if (slotRefs.StatusBadgeText != null)
                {
                    slotRefs.StatusBadgeText.text = "推理中";
                    slotRefs.StatusBadgeText.color = Color.white;
                }
            }
            else
            {
                // Undiscovered
                if (slotRefs.CardBackground != null) slotRefs.CardBackground.color = new Color(0.06f, 0.09f, 0.14f, 0.82f);
                if (slotRefs.CardOutline != null)
                {
                    slotRefs.CardOutline.effectColor = new Color(0.24f, 0.30f, 0.38f, 0.45f);
                    slotRefs.CardOutline.effectDistance = new Vector2(1f, -1f);
                }
                if (slotRefs.ConfidenceFill != null) slotRefs.ConfidenceFill.color = new Color(0.25f, 0.30f, 0.38f, 0.55f);
                if (slotRefs.StatusBadgeBg != null) slotRefs.StatusBadgeBg.color = new Color(0.14f, 0.18f, 0.24f, 0.90f);
                if (slotRefs.StatusBadgeText != null)
                {
                    slotRefs.StatusBadgeText.text = "未发现";
                    slotRefs.StatusBadgeText.color = new Color(0.58f, 0.64f, 0.72f, 1f);
                }
            }
        }

        public static void UpdateActDisplay(DashboardViewRefs refs, DemoAct act, PlanSummaryResponseDto summary, Action<float> onHighlightSpeed)
        {
            if (refs == null) return;

            var isCompleted = act == DemoAct.Completed;
            if (refs.BgRestart != null)
            {
                refs.BgRestart.color = isCompleted
                    ? new Color(0.11f, 0.62f, 0.36f, 0.96f)
                    : new Color(0.08f, 0.36f, 0.28f, 0.92f);
            }
            if (refs.TextRestart != null)
            {
                refs.TextRestart.text = isCompleted ? "↻ 再次演示 [R]" : "↻ 重跑 [R]";
                refs.TextRestart.color = isCompleted ? Color.white : new Color(0.68f, 1f, 0.86f, 1f);
            }

            switch (act)
            {
                case DemoAct.Act1_OnlineMission:
                    refs.ActBadgeBg.color = new Color(0.06f, 0.44f, 0.66f, 0.92f);
                    refs.ActBadgeText.text = "第一幕: 全自主探索";
                    if (refs.RlHeader != null)
                    {
                        refs.RlHeader.color = ElectricCyan;
                        refs.RlHeader.text = "Q-LEARNING · 离线寻优与收敛监测";
                    }
                    if (summary == null)
                    {
                        if (refs.RlEpisodesText != null) refs.RlEpisodesText.text = "<color=#7296B8>EPISODES</color>  <b>待触发</b>";
                        if (refs.RlConvergenceText != null) refs.RlConvergenceText.text = "<color=#7296B8>CONVERGENCE</color>  <b>建图中</b>";
                        if (refs.RlExactText != null) refs.RlExactText.text = "<color=#7296B8>EXACT</color>  <b>--</b>";
                        SetQualificationBanner(refs, null, "● 16×16 迷宫在线探索建图中 · 待双目标送达后寻优");
                    }
                    break;

                case DemoAct.Act2_RlExploration:
                    refs.ActBadgeBg.color = new Color(0.46f, 0.18f, 0.72f, 0.94f);
                    refs.ActBadgeText.text = "第二幕: RL 强化学习寻优";
                    if (refs.RlHeader != null)
                    {
                        refs.RlHeader.color = ElectricCyan;
                        refs.RlHeader.text = "Q-LEARNING · 强化学习轨迹寻优 (20x)";
                    }
                    UpdatePlanSummaryDisplay(refs, act, summary);
                    onHighlightSpeed?.Invoke(20f);
                    break;

                case DemoAct.Act3_OptimalReplay:
                    var act3Title = DashboardTextFormatter.GetRouteQualificationTitle(summary);
                    refs.ActBadgeBg.color = new Color(0.80f, 0.56f, 0.08f, 0.94f);
                    refs.ActBadgeText.text = DashboardTextFormatter.GetRouteQualificationBadgeTitle(summary);
                    if (refs.RlHeader != null)
                    {
                        refs.RlHeader.color = AmberGold;
                        refs.RlHeader.text = "Q-LEARNING · " + act3Title + "复盘";
                    }
                    UpdatePlanSummaryDisplay(refs, act, summary);
                    onHighlightSpeed?.Invoke(2f);
                    break;

                case DemoAct.Completed:
                    refs.ActBadgeBg.color = new Color(0.10f, 0.58f, 0.30f, 0.94f);
                    refs.ActBadgeText.text = "三幕全流程演练完成";
                    if (refs.RlHeader != null)
                    {
                        refs.RlHeader.color = EmeraldGreen;
                        refs.RlHeader.text = "Q-LEARNING · 三幕演示闭环完成";
                    }
                    UpdatePlanSummaryDisplay(refs, act, summary);
                    break;
            }
        }

        public static void UpdateRlLiveEpisodeMetrics(DashboardViewRefs refs, int currentEpisode, int totalEpisodes,
            int currentSteps, int bestSteps, PlanSummaryResponseDto summary)
        {
            if (refs == null) return;
            if (refs.RlEpisodesText != null)
                refs.RlEpisodesText.text = "<color=#7296B8>EPISODES</color>  <b>" + currentEpisode + "/" + totalEpisodes + "</b>";
            if (refs.RlConvergenceText != null)
                refs.RlConvergenceText.text = "<color=#7296B8>CONVERGENCE</color>  <color=#38E8FF><b>" + bestSteps + " 步</b></color>";
            if (refs.RlExactText != null)
            {
                var exactStr = (summary != null && summary.exact_steps.HasValue)
                    ? "<color=#2CE888><b>" + summary.exact_steps.Value + " 步</b></color>"
                    : "<b>" + currentSteps + " 步</b>";
                refs.RlExactText.text = "<color=#7296B8>EXACT</color>  " + exactStr;
            }
        }

        public static void UpdatePlanSummaryDisplay(DashboardViewRefs refs, DemoAct currentAct, PlanSummaryResponseDto summary)
        {
            if (refs == null || summary == null) return;

            var routeTitle = DashboardTextFormatter.GetRouteQualificationTitle(summary);
            if (currentAct == DemoAct.Act3_OptimalReplay)
            {
                if (refs.ActBadgeText != null)
                    refs.ActBadgeText.text = DashboardTextFormatter.GetRouteQualificationBadgeTitle(summary);
                if (refs.RlHeader != null)
                    refs.RlHeader.text = "Q-LEARNING · " + routeTitle + "复盘";
            }

            var totalEpisodes = summary.training_episodes
                ?? (summary.episode_steps != null && summary.episode_steps.Count > 0 ? summary.episode_steps.Count : 40);

            if (refs.RlEpisodesText != null)
            {
                var epSuffix = summary.optimal_episode > 0 ? " (#" + summary.optimal_episode + ")" : "";
                refs.RlEpisodesText.text = "<color=#7296B8>EPISODES</color>  <b>" + totalEpisodes + " 轮" + epSuffix + "</b>";
            }

            if (refs.RlConvergenceText != null && summary.optimal_steps != null)
            {
                refs.RlConvergenceText.text =
                    "<color=#7296B8>CONVERGENCE</color>  <color=#38E8FF><b>" + summary.optimal_steps.total + " 步</b></color>";
            }

            if (refs.RlExactText != null)
            {
                var scopeShort = summary.map_scope == ProtocolConstants.MapScopes.CompleteMap ? "全图" : "子图";
                if (summary.exact_steps.HasValue)
                    refs.RlExactText.text = "<color=#7296B8>EXACT (" + scopeShort + ")</color>  <color=#2CE888><b>" + summary.exact_steps.Value + " 步</b></color>";
                else
                    refs.RlExactText.text = "<color=#7296B8>EXACT (" + scopeShort + ")</color>  <b>未证下界</b>";
            }

            SetQualificationBanner(refs, summary, null);
        }

        private static void SetQualificationBanner(DashboardViewRefs refs, PlanSummaryResponseDto summary, string fallbackText)
        {
            if (refs?.RlDetailText == null) return;

            if (summary == null)
            {
                if (refs.RlQualBannerBg != null) refs.RlQualBannerBg.color = new Color(0.05f, 0.14f, 0.22f, 0.85f);
                if (refs.RlQualBannerOutline != null) refs.RlQualBannerOutline.effectColor = GlassIceCyanOutline;
                refs.RlDetailText.color = new Color(0.75f, 0.90f, 1f, 1f);
                refs.RlDetailText.text = fallbackText ?? string.Empty;
                return;
            }

            var routeTitle = DashboardTextFormatter.GetRouteQualificationTitle(summary);
            var stepInfo = summary.optimal_steps != null
                ? " · " + summary.optimal_steps.total + "步 (直" + summary.optimal_steps.forward + "/转" + summary.optimal_steps.turn + ")"
                : string.Empty;

            if (summary.optimality_proven)
            {
                if (refs.RlQualBannerBg != null) refs.RlQualBannerBg.color = new Color(0.045f, 0.185f, 0.125f, 0.90f);
                if (refs.RlQualBannerOutline != null) refs.RlQualBannerOutline.effectColor = new Color(0.173f, 0.910f, 0.533f, 0.80f);
                refs.RlDetailText.color = EmeraldGreen;
                refs.RlDetailText.text = "✓ [理论最优·已数学证明] " + routeTitle + stepInfo;
            }
            else
            {
                if (refs.RlQualBannerBg != null) refs.RlQualBannerBg.color = new Color(0.18f, 0.13f, 0.05f, 0.90f);
                if (refs.RlQualBannerOutline != null) refs.RlQualBannerOutline.effectColor = new Color(1.0f, 0.745f, 0.231f, 0.75f);
                refs.RlDetailText.color = AmberGold;
                refs.RlDetailText.text = "◆ " + routeTitle + stepInfo;
            }
        }

        public static void UpdateDecisionDisplay(DashboardViewRefs refs, PlannerDecisionDto decision)
        {
            if (refs?.DecisionPanel == null || decision == null) return;

            refs.DecisionPanel.SetActive(true);

            var keepVal = decision.cost_keep ?? 0;
            var switchVal = decision.cost_switch ?? 0;
            var maxCost = Mathf.Max(1f, Mathf.Max(keepVal, switchVal));

            var keepRatio = decision.cost_keep.HasValue ? Mathf.Clamp(keepVal / maxCost, 0.12f, 1f) : 0f;
            var switchRatio = decision.cost_switch.HasValue ? Mathf.Clamp(switchVal / maxCost, 0.12f, 1f) : 0f;

            var keepWins = !decision.switched;
            var switchWins = decision.switched;

            if (refs.DecisionKeepFill != null)
            {
                refs.DecisionKeepFill.rectTransform.anchorMax = new Vector2(keepRatio, 1f);
                refs.DecisionKeepFill.color = keepWins
                    ? AmberGold
                    : new Color(AmberGold.r, AmberGold.g, AmberGold.b, 0.42f);
            }
            if (refs.DecisionKeepTrackOutline != null)
            {
                refs.DecisionKeepTrackOutline.effectColor = keepWins
                    ? new Color(AmberGold.r, AmberGold.g, AmberGold.b, 0.85f)
                    : GlassIceCyanOutline;
            }
            if (refs.DecisionKeepText != null)
            {
                var keepStr = decision.cost_keep.HasValue ? decision.cost_keep.Value + " 步" : "-- 步";
                refs.DecisionKeepText.text = keepWins ? keepStr + " · ★ OPTIMAL" : keepStr;
                refs.DecisionKeepText.color = keepWins ? AmberGold : new Color(0.72f, 0.80f, 0.88f, 1f);
            }

            if (refs.DecisionSwitchFill != null)
            {
                refs.DecisionSwitchFill.rectTransform.anchorMax = new Vector2(switchRatio, 1f);
                refs.DecisionSwitchFill.color = switchWins
                    ? EmeraldGreen
                    : new Color(EmeraldGreen.r, EmeraldGreen.g, EmeraldGreen.b, 0.42f);
            }
            if (refs.DecisionSwitchTrackOutline != null)
            {
                refs.DecisionSwitchTrackOutline.effectColor = switchWins
                    ? new Color(EmeraldGreen.r, EmeraldGreen.g, EmeraldGreen.b, 0.85f)
                    : GlassIceCyanOutline;
            }
            if (refs.DecisionSwitchText != null)
            {
                var switchStr = decision.cost_switch.HasValue ? decision.cost_switch.Value + " 步" : "-- 步";
                refs.DecisionSwitchText.text = switchWins ? switchStr + " · ★ OPTIMAL" : switchStr;
                refs.DecisionSwitchText.color = switchWins ? EmeraldGreen : new Color(0.72f, 0.80f, 0.88f, 1f);
            }

            if (switchWins)
            {
                refs.DecisionResultText.color = EmeraldGreen;
                refs.DecisionResultText.text = "决策判定: 执行原地换人 [SWITCH · OPTIMAL]";
            }
            else
            {
                refs.DecisionResultText.color = AmberGold;
                refs.DecisionResultText.text = "决策判定: 保持当前目标 [KEEP · OPTIMAL]";
            }

            refs.DecisionReasonText.text = "决策依据: " + (string.IsNullOrEmpty(decision.reason) ? "已知拓扑全局代价更低" : decision.reason);
        }

        public static void AnimateScanLine(DashboardViewRefs refs, ref float timer, float deltaTime)
        {
            if (refs == null) return;
            var s1Active = refs.SlotS1?.ScanLineImage != null && refs.SlotS1.ScanLineImage.gameObject.activeSelf;
            var s2Active = refs.SlotS2?.ScanLineImage != null && refs.SlotS2.ScanLineImage.gameObject.activeSelf;
            if (!s1Active && !s2Active)
                return;

            timer += deltaTime * 2.5f;
            var norm = Mathf.PingPong(timer, 1f);
            var y = Mathf.Lerp(-58f, 58f, norm);

            if (s1Active && refs.SlotS1.ScanLineTransform != null)
                refs.SlotS1.ScanLineTransform.anchoredPosition = new Vector2(0f, y);
            if (s2Active && refs.SlotS2.ScanLineTransform != null)
                refs.SlotS2.ScanLineTransform.anchoredPosition = new Vector2(0f, y);
        }

        public static void HighlightSpeedButton(DashboardViewRefs refs, float multiplier)
        {
            if (refs == null) return;
            var activeColor = new Color(0.16f, 0.62f, 0.92f, 0.96f);
            var inactiveColor = new Color(0.12f, 0.18f, 0.26f, 0.82f);

            if (refs.Bg1x != null) refs.Bg1x.color = Mathf.Approximately(multiplier, 1f) ? activeColor : inactiveColor;
            if (refs.Bg2x != null) refs.Bg2x.color = Mathf.Approximately(multiplier, 2f) ? activeColor : inactiveColor;
            if (refs.Bg20x != null) refs.Bg20x.color = Mathf.Approximately(multiplier, 20f) ? activeColor : inactiveColor;
        }

        // ======================= UGUI PRIMITIVE FACTORIES =======================

        public static GameObject CreateCard(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax,
            Vector2 pivot, Vector2 pos, float width)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(width, 0);

            var img = go.AddComponent<Image>();
            img.color = GlassPanelBg;

            var outline = go.AddComponent<Outline>();
            outline.effectColor = GlassIceCyanOutline;
            outline.effectDistance = new Vector2(1f, -1f);

            var vlg = go.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(14, 14, 10, 11);
            vlg.spacing = 6;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var csf = go.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;

            return go;
        }

        public static Text CreateCardHeader(Transform parent, Font font, string title, Color titleColor)
        {
            var headerText = CreateCardText(parent, font, "Header", title, 13, titleColor, true, 20);

            var sep = new GameObject("Separator");
            sep.transform.SetParent(parent, false);
            var sepLe = sep.AddComponent<LayoutElement>();
            sepLe.minHeight = 1;
            sepLe.preferredHeight = 1;
            var sepImg = sep.AddComponent<Image>();
            sepImg.color = GlassIceCyanOutline;

            return headerText;
        }

        public static Text CreateCardText(Transform parent, Font font, string name, string initialText, int fontSize = 12,
            Color? color = null, bool bold = false, int preferredHeight = 18)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var le = go.AddComponent<LayoutElement>();
            le.preferredHeight = preferredHeight;
            le.flexibleWidth = 1f;

            var txt = go.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = fontSize;
            txt.alignment = TextAnchor.MiddleLeft;
            txt.color = color ?? new Color(0.84f, 0.90f, 0.96f, 1f);
            txt.text = initialText;
            txt.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            txt.supportRichText = true;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.raycastTarget = false;
            return txt;
        }

        public static GameObject CreateEmptyPanel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax,
            Vector2 pivot, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return go;
        }

        public static Text CreateFittedText(Transform parent, Font font, string name, string text, int fontSize,
            TextAnchor alignment, Color color, bool bold = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(6, 0);
            rt.offsetMax = new Vector2(-6, 0);

            var txt = go.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = fontSize;
            txt.alignment = alignment;
            txt.color = color;
            txt.text = text;
            txt.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            txt.supportRichText = true;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.raycastTarget = false;
            return txt;
        }

        public static Button CreateButton(Transform parent, Font font, string name, string label, Vector2 anchorMin,
            Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 size, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var img = go.AddComponent<Image>();
            img.color = new Color(0.12f, 0.18f, 0.26f, 0.88f);
            var btnOutline = go.AddComponent<Outline>();
            btnOutline.effectColor = GlassIceCyanOutline;

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            if (onClick != null)
                btn.onClick.AddListener(onClick);

            var txt = CreateFittedText(go.transform, font, "Label", label, 12, TextAnchor.MiddleCenter, Color.white, true);
            txt.raycastTarget = false;

            return btn;
        }

        public static void CreateRadarMarker(Transform parent, Font font, string text, Vector2 anchor, Vector2 pivot, Vector2 pos, TextAnchor alignment)
        {
            var go = new GameObject("RadarMarker_" + text);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(90, 14);

            var txt = go.AddComponent<Text>();
            txt.font = font;
            txt.text = text;
            txt.fontSize = 9;
            txt.color = new Color(0.55f, 0.76f, 0.90f, 0.82f);
            txt.alignment = alignment;
            txt.raycastTarget = false;
        }

        public static void CreateLegendItem(Transform parent, Font font, string text, Color color)
        {
            var item = new GameObject("LegendItem");
            item.transform.SetParent(parent, false);
            var txt = item.AddComponent<Text>();
            txt.font = font;
            txt.text = text;
            txt.fontSize = 11;
            txt.fontStyle = FontStyle.Normal;
            txt.color = color;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.raycastTarget = false;
        }

        public static GameObject CreateCardSeparator(Transform parent)
        {
            var sep = new GameObject("Separator");
            sep.transform.SetParent(parent, false);
            var sepLe = sep.AddComponent<LayoutElement>();
            sepLe.minHeight = 1;
            sepLe.preferredHeight = 1;
            var sepImg = sep.AddComponent<Image>();
            sepImg.color = GlassIceCyanOutline;
            return sep;
        }
    }
}
