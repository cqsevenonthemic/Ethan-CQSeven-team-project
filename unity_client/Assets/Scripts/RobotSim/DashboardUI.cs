using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace Ethan.CQSeven.RobotSim
{
    public enum PipelineStepStage
    {
        Standby,
        Discovered,
        Recognizing,
        Completed,
        Failed
    }

    /// <summary>
    /// Streamlined facade orchestrator for the RobotSim Digital-Twin Dashboard UI.
    /// Coordinates domain events across LidarRadarRenderer, RlCurveRenderer,
    /// DashboardTextFormatter, and DashboardLayoutBuilder.
    /// </summary>
    public sealed class DashboardUI : MonoBehaviour
    {
        [SerializeField] private PlannerTaskDriver driver;
        [SerializeField] private RobotController robot;
        [SerializeField] private LidarSimulator lidar;
        [SerializeField] private StateMachineTrigger stateMachine;
        [SerializeField] private PlannerHttpClient plannerClient;
        [SerializeField] private CameraAndSpeedController cameraController;

        private Canvas _canvas;
        private Font _font;
        private LidarRadarRenderer _radarRenderer;
        private RlCurveRenderer _rlCurveRenderer;
        private DashboardViewRefs _refs;

        private readonly Dictionary<string, Texture2D> _slotTextures =
            new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private readonly List<int> _progressiveEpisodeSteps = new List<int>(256);
        private string _lastDisplayedCarrySlot;
        private float _scanLineTimer;
        private Coroutine _rejectionCoroutine;
        private PlanSummaryResponseDto _lastSummary;
        private DemoAct _currentAct = DemoAct.Act1_OnlineMission;
        private bool _subscribed;

        private void Awake()
        {
            FindDependencies();
            LoadDefaultFont();
            _radarRenderer = new LidarRadarRenderer();
            _radarRenderer.InitRadarTexture();
            _rlCurveRenderer = new RlCurveRenderer();
            _rlCurveRenderer.InitTexture();
            BuildCanvasUI();
        }

        private void Start()
        {
            FindDependencies();
            SetEventSubscriptions(true);
            UpdateInitialDisplay();
            _radarRenderer.DrawEmptyRadarScope();
        }

        private void OnEnable() => SetEventSubscriptions(true);
        private void OnDisable() => SetEventSubscriptions(false);

        private void OnDestroy()
        {
            SetEventSubscriptions(false);
            if (_radarRenderer != null) { _radarRenderer.Dispose(); _radarRenderer = null; }
            if (_rlCurveRenderer != null) { _rlCurveRenderer.Dispose(); _rlCurveRenderer = null; }
            foreach (var kvp in _slotTextures)
            {
                if (kvp.Value != null)
                    Destroy(kvp.Value);
            }
            _slotTextures.Clear();
        }

        private void Update()
        {
            if (_refs != null)
                DashboardLayoutBuilder.AnimateScanLine(_refs, ref _scanLineTimer, Time.deltaTime);
        }

        private void FindDependencies()
        {
            if (driver == null) driver = FindFirstObjectByType<PlannerTaskDriver>();
            if (robot == null) robot = FindFirstObjectByType<RobotController>();
            if (lidar == null) lidar = FindFirstObjectByType<LidarSimulator>();
            if (stateMachine == null) stateMachine = FindFirstObjectByType<StateMachineTrigger>();
            if (plannerClient == null) plannerClient = FindFirstObjectByType<PlannerHttpClient>();
            if (cameraController == null) cameraController = FindFirstObjectByType<CameraAndSpeedController>();
        }

        private void LoadDefaultFont()
        {
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")
                ?? Resources.GetBuiltinResource<Font>("Arial.ttf")
                ?? Font.CreateDynamicFontFromOSFont("Arial", 14);
        }

        private void BuildCanvasUI()
        {
            if (EventSystem.current == null)
            {
                var esGo = new GameObject("Dashboard_EventSystem");
                esGo.transform.SetParent(transform, false);
                esGo.AddComponent<EventSystem>();
                esGo.AddComponent<StandaloneInputModule>();
            }

            var canvasGo = new GameObject("Dashboard_Canvas");
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 100;

            var scaler = canvasGo.AddComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<UnityEngine.UI.GraphicRaycaster>();

            _refs = DashboardLayoutBuilder.Build(
                canvasGo.transform,
                _font,
                _radarRenderer.RadarTexture,
                _rlCurveRenderer.CurveTexture,
                new DashboardCallbacks
                {
                    OnSpeedChanged = SetSpeed,
                    OnViewToggleClicked = OnViewToggleClicked,
                    OnLayerToggleClicked = OnLayerToggleClicked,
                    OnRestartClicked = OnRestartClicked,
                    OnRetryClicked = OnRetryClicked
                });
            HighlightSpeedButton(robot != null ? robot.SpeedMultiplier : 1f);
        }

        private void SetEventSubscriptions(bool subscribe)
        {
            if (_subscribed == subscribe) return;
            _subscribed = subscribe;

            if (driver != null)
            {
                if (subscribe)
                {
                    driver.ActChanged += OnActChanged;
                    driver.StatusChanged += OnStatusChanged;
                    driver.DecisionEvaluated += OnDecisionEvaluated;
                    driver.RlProgressUpdated += OnRlProgressUpdated;
                    driver.PlanSummaryLoaded += OnPlanSummaryLoaded;
                }
                else
                {
                    driver.ActChanged -= OnActChanged;
                    driver.StatusChanged -= OnStatusChanged;
                    driver.DecisionEvaluated -= OnDecisionEvaluated;
                    driver.RlProgressUpdated -= OnRlProgressUpdated;
                    driver.PlanSummaryLoaded -= OnPlanSummaryLoaded;
                }
            }
            if (robot != null)
            {
                if (subscribe) { robot.ActionCompleted += OnRobotActionCompleted; robot.PoseChanged += OnRobotPoseChanged; }
                else { robot.ActionCompleted -= OnRobotActionCompleted; robot.PoseChanged -= OnRobotPoseChanged; }
            }
            if (lidar != null)
            {
                if (subscribe) lidar.ScanCompleted += OnLidarScanCompleted;
                else lidar.ScanCompleted -= OnLidarScanCompleted;
            }
            if (stateMachine != null)
            {
                if (subscribe)
                {
                    stateMachine.StationDiscovered += OnStationDiscovered;
                    stateMachine.RecognitionCompleted += OnRecognitionCompleted;
                    stateMachine.DeliveryValidated += OnDeliveryValidated;
                    stateMachine.SlotSwitched += OnSlotSwitched;
                    stateMachine.SlotsStateChanged += OnSlotsStateChanged;
                    stateMachine.ReplayCarryStateUpdated += OnReplayCarryStateUpdated;
                    stateMachine.ReplaySlotsVisualStateChanged += OnReplaySlotsVisualStateChanged;
                }
                else
                {
                    stateMachine.StationDiscovered -= OnStationDiscovered;
                    stateMachine.RecognitionCompleted -= OnRecognitionCompleted;
                    stateMachine.DeliveryValidated -= OnDeliveryValidated;
                    stateMachine.SlotSwitched -= OnSlotSwitched;
                    stateMachine.SlotsStateChanged -= OnSlotsStateChanged;
                    stateMachine.ReplayCarryStateUpdated -= OnReplayCarryStateUpdated;
                    stateMachine.ReplaySlotsVisualStateChanged -= OnReplaySlotsVisualStateChanged;
                }
            }
            if (plannerClient != null)
            {
                if (subscribe) plannerClient.InitialModeResolved += OnInitialModeResolved;
                else plannerClient.InitialModeResolved -= OnInitialModeResolved;
            }
        }

        private void UpdateInitialDisplay()
        {
            OnActChanged(driver != null ? driver.CurrentAct : DemoAct.Act1_OnlineMission);
            if (plannerClient != null && plannerClient.IsInitialModeResolved)
                OnInitialModeResolved(plannerClient.Mode);
            UpdateStepStats();
            if (robot != null) OnRobotPoseChanged(robot.CurrentPose);
            DashboardLayoutBuilder.SetPipelineStage(_refs, PipelineStepStage.Standby);
            SyncExistingStationsFromStateMachine();
        }

        private void SyncExistingStationsFromStateMachine()
        {
            if (_refs == null || stateMachine == null) return;
            foreach (var station in stateMachine.Stations)
            {
                if (station == null || !station.IsDiscovered) continue;
                var slotCard = _refs.GetSlotCard(station.SlotId);
                if (slotCard == null) continue;
                LoadTextureIntoSlot(station.SlotId, slotCard, station.ImageBytes);
                if (station.IsRecognized)
                    DashboardLayoutBuilder.UpdateSlotRecognized(slotCard, station);
                else
                    DashboardLayoutBuilder.UpdateSlotDiscovered(slotCard, station);
            }
            RefreshAct1SlotsVisualState();
        }

        // ======================= EVENT HANDLERS =======================

        private void OnLidarScanCompleted(LidarScan scan)
        {
            if (scan == null) return;
            var hitCount = 0;
            var rays = scan.CopyRays();
            for (var i = 0; i < rays.Length; i++)
                if (rays[i].HasHit) hitCount++;

            if (_refs?.LidarHitCountText != null)
                _refs.LidarHitCountText.text = "点云状态: " + scan.RayCount + " 束激光 | 有效点云: " + hitCount + " 点";

            _radarRenderer?.RenderRadarScope(rays, scan.MaximumRange, scan.MinimumRange);
        }

        private void OnStationDiscovered(StationDiscovery discovery)
        {
            if (discovery == null || discovery.Station == null || _refs == null) return;

            var slotId = discovery.Station.SlotId;
            var slotCard = _refs.GetSlotCard(slotId);
            if (slotCard == null) return;

            DashboardLayoutBuilder.SetPipelineStage(_refs, PipelineStepStage.Discovered);
            if (_refs.StationErrorText != null)
                _refs.StationErrorText.gameObject.SetActive(false);

            LoadTextureIntoSlot(slotId, slotCard, discovery.ImageBytes);
            DashboardLayoutBuilder.UpdateSlotDiscovered(slotCard, discovery.Station);
        }

        private void OnRecognitionCompleted(StationRuntimeState station)
        {
            if (station == null || _refs == null) return;

            var slotCard = _refs.GetSlotCard(station.SlotId);
            if (slotCard != null)
            {
                if (slotCard.ScanLineImage != null)
                    slotCard.ScanLineImage.gameObject.SetActive(false);
                DashboardLayoutBuilder.UpdateSlotRecognized(slotCard, station);
                LoadTextureIntoSlot(station.SlotId, slotCard, station.ImageBytes);
            }

            DashboardLayoutBuilder.SetPipelineStage(_refs, PipelineStepStage.Completed);
            RefreshAct1SlotsVisualState();
        }

        private void LoadTextureIntoSlot(string slotId, StationSlotCardRefs slotCard, byte[] imageBytes)
        {
            if (string.IsNullOrEmpty(slotId) || slotCard == null || imageBytes == null || imageBytes.Length == 0)
                return;
            _slotTextures.TryGetValue(slotId, out var oldTex);
            var newTex = DashboardLayoutBuilder.LoadSlotPhoto(slotCard, oldTex, imageBytes);
            if (newTex != null)
                _slotTextures[slotId] = newTex;
        }

        private void StopAllSlotScanLines()
        {
            if (_refs?.SlotS1?.ScanLineImage != null)
                _refs.SlotS1.ScanLineImage.gameObject.SetActive(false);
            if (_refs?.SlotS2?.ScanLineImage != null)
                _refs.SlotS2.ScanLineImage.gameObject.SetActive(false);
        }

        private void RefreshAct1SlotsVisualState()
        {
            if (_refs == null || stateMachine == null || stateMachine.IsReplayMode)
                return;

            var carrySlot = stateMachine.CarrySlot;
            foreach (var station in stateMachine.Stations)
            {
                if (station == null) continue;
                var slotCard = _refs.GetSlotCard(station.SlotId);
                if (slotCard == null) continue;

                if (!station.IsDiscovered)
                {
                    DashboardLayoutBuilder.SetSlotVisualState(slotCard, DashboardLayoutBuilder.SlotVisualStates.Undiscovered);
                }
                else if (!station.IsRecognized)
                {
                    DashboardLayoutBuilder.SetSlotVisualState(slotCard, DashboardLayoutBuilder.SlotVisualStates.Recognizing);
                }
                else
                {
                    DashboardLayoutBuilder.UpdateSlotRecognized(slotCard, station);

                    if (string.Equals(station.State, ProtocolConstants.SlotStates.Delivered, StringComparison.OrdinalIgnoreCase))
                        DashboardLayoutBuilder.SetSlotVisualState(slotCard, DashboardLayoutBuilder.SlotVisualStates.Delivered);
                    else if (!string.IsNullOrEmpty(carrySlot) && string.Equals(station.SlotId, carrySlot, StringComparison.OrdinalIgnoreCase))
                        DashboardLayoutBuilder.SetSlotVisualState(slotCard, DashboardLayoutBuilder.SlotVisualStates.Carrying);
                    else
                        DashboardLayoutBuilder.SetSlotVisualState(slotCard, DashboardLayoutBuilder.SlotVisualStates.Waiting);
                }
            }
        }

        private StationRuntimeState FindStationState(string slotId)
        {
            if (stateMachine == null || string.IsNullOrEmpty(slotId)) return null;
            foreach (var s in stateMachine.Stations)
            {
                if (s != null && string.Equals(s.SlotId, slotId, StringComparison.OrdinalIgnoreCase))
                    return s;
            }
            return null;
        }

        private bool AreAllStationsDeliveredInAct1()
        {
            if (stateMachine == null) return false;
            var count = 0;
            foreach (var s in stateMachine.Stations)
            {
                if (s == null) continue;
                count++;
                if (!string.Equals(s.State, ProtocolConstants.SlotStates.Delivered, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return count >= 2;
        }

        private void OnActChanged(DemoAct act)
        {
            _currentAct = act;
            if (act == DemoAct.Act2_RlExploration || act == DemoAct.Act3_OptimalReplay || act == DemoAct.Completed)
            {
                if (_refs?.RejectionAlert != null && _refs.RejectionAlert.activeSelf)
                {
                    if (_rejectionCoroutine != null) { StopCoroutine(_rejectionCoroutine); _rejectionCoroutine = null; }
                    _refs.RejectionAlert.SetActive(false);
                }
            }
            if ((act == DemoAct.Act3_OptimalReplay || act == DemoAct.Completed) && _lastSummary != null)
            {
                _rlCurveRenderer?.DrawCurve(_lastSummary.episode_steps, _lastSummary.exact_steps);
            }
            DashboardLayoutBuilder.UpdateActDisplay(_refs, act, _lastSummary, HighlightSpeedButton);
        }

        private void OnInitialModeResolved(PlannerClientMode mode)
        {
            if (_refs == null) return;
            var isLive = mode == PlannerClientMode.Live;
            _refs.ModeBadgeBg.color = isLive ? new Color(0.08f, 0.52f, 0.24f, 0.94f) : new Color(0.78f, 0.44f, 0.06f, 0.94f);
            _refs.ModeBadgeText.text = isLive ? "LIVE API" : "MOCK";
            _refs.ModeBadgeText.color = Color.white;
        }

        private void OnStatusChanged(string message)
        {
            if (_refs == null) return;
            var translated = DashboardTextFormatter.TranslateStatusMessage(message, _lastSummary);
            if (_refs.StatusText != null && translated != null) _refs.StatusText.text = translated;

            if (DashboardTextFormatter.IsErrorStatus(message))
            {
                if (_refs.ErrorText != null) { _refs.ErrorText.color = Color.white; _refs.ErrorText.text = "⚠ " + (translated ?? message); }
                _refs.ErrorBanner?.SetActive(true);

                if (message != null && (message.Contains("501") || message.Contains("recognize")))
                {
                    StopAllSlotScanLines();
                    DashboardLayoutBuilder.SetPipelineStage(_refs, PipelineStepStage.Failed, translated ?? message);
                }
            }
            else if (_refs.ErrorBanner != null && _refs.ErrorBanner.activeSelf &&
                     message != null && !message.Contains("error") && !message.Contains("failed") && !message.Contains("失败"))
            {
                _refs.ErrorBanner.SetActive(false);
            }
        }

        private void OnDecisionEvaluated(PlannerDecisionDto decision, RobotPose pose) =>
            DashboardLayoutBuilder.UpdateDecisionDisplay(_refs, decision);

        private void OnSlotsStateChanged()
        {
            RefreshAct1SlotsVisualState();

            if (_refs?.StationCarryText == null || stateMachine == null || stateMachine.IsReplayMode)
                return;

            var currentCarry = stateMachine.CarrySlot;
            if (!string.Equals(currentCarry, _lastDisplayedCarrySlot, StringComparison.OrdinalIgnoreCase))
            {
                _lastDisplayedCarrySlot = currentCarry;
                if (!string.IsNullOrEmpty(currentCarry))
                {
                    var carried = FindStationState(currentCarry);
                    var roleName = carried != null
                        ? ProtocolConstants.Roles.ToDisplayName(carried.PredictedRole, currentCarry)
                        : currentCarry;
                    var destDisplay = carried != null
                        ? MazeLayout.GetDestinationDisplayName(carried.PredictedRole)
                        : string.Empty;
                    _refs.StationCarryText.text = string.IsNullOrEmpty(destDisplay)
                        ? "当前携载: " + roleName + " (" + currentCarry + ")"
                        : "当前携载: " + roleName + " (" + currentCarry + ") → " + destDisplay;
                }
            }
        }

        private void OnSlotSwitched(SlotSwitchEvent evt)
        {
            RefreshAct1SlotsVisualState();
            if (_refs?.StationCarryText != null && evt != null)
            {
                _lastDisplayedCarrySlot = evt.NewCarrySlot;
                var carried = FindStationState(evt.NewCarrySlot);
                var roleName = carried != null
                    ? ProtocolConstants.Roles.ToDisplayName(carried.PredictedRole, evt.NewCarrySlot)
                    : evt.NewCarrySlot;
                var destDisplay = carried != null
                    ? MazeLayout.GetDestinationDisplayName(carried.PredictedRole)
                    : string.Empty;
                _refs.StationCarryText.text = string.IsNullOrEmpty(destDisplay)
                    ? "原地换人: 当前携带已切换至 [" + roleName + "]"
                    : "原地换人: 改携 " + roleName + " (" + evt.NewCarrySlot + ") → " + destDisplay;
            }
        }

        private void OnDeliveryValidated(DeliveryValidationEvent evt)
        {
            if (evt == null) return;
            RefreshAct1SlotsVisualState();

            if (!evt.Accepted)
            {
                if (_rejectionCoroutine != null) StopCoroutine(_rejectionCoroutine);
                _rejectionCoroutine = StartCoroutine(ShowRejectionAlertCoroutine());
            }
            else if (_refs?.StationCarryText != null)
            {
                _lastDisplayedCarrySlot = null;
                if (AreAllStationsDeliveredInAct1())
                {
                    _refs.StationCarryText.text = "派送完成: 双目标人物均已核验送达正确终点！";
                }
                else
                {
                    var deliveredStation = FindStationState(evt.SlotId);
                    var roleName = deliveredStation != null
                        ? ProtocolConstants.Roles.ToDisplayName(deliveredStation.PredictedRole, evt.SlotId)
                        : evt.SlotId;
                    _refs.StationCarryText.text = "派送完成: " + roleName + " (" + evt.SlotId + ") 已送达，前往接回下一位";
                }
            }
        }

        private void OnReplayCarryStateUpdated(string text)
        {
            if (_refs?.StationCarryText != null && !string.IsNullOrEmpty(text))
                _refs.StationCarryText.text = text;
        }

        private void OnReplaySlotsVisualStateChanged(string carrySlotId, bool s1Delivered, bool s2Delivered)
        {
            if (_refs == null) return;
            ApplyReplaySlotVisual(_refs.SlotS1, ProtocolConstants.SlotIds.S1, carrySlotId, s1Delivered);
            ApplyReplaySlotVisual(_refs.SlotS2, ProtocolConstants.SlotIds.S2, carrySlotId, s2Delivered);
        }

        private static void ApplyReplaySlotVisual(StationSlotCardRefs slotCard, string slotId, string carrySlotId, bool isDelivered)
        {
            if (slotCard == null) return;
            if (isDelivered)
                DashboardLayoutBuilder.SetSlotVisualState(slotCard, DashboardLayoutBuilder.SlotVisualStates.Delivered);
            else if (!string.IsNullOrEmpty(carrySlotId) && string.Equals(slotId, carrySlotId, StringComparison.OrdinalIgnoreCase))
                DashboardLayoutBuilder.SetSlotVisualState(slotCard, DashboardLayoutBuilder.SlotVisualStates.Carrying);
            else
                DashboardLayoutBuilder.SetSlotVisualState(slotCard, DashboardLayoutBuilder.SlotVisualStates.Waiting);
        }

        private IEnumerator ShowRejectionAlertCoroutine()
        {
            if (_refs?.RejectionAlert == null) yield break;
            _refs.RejectionAlert.SetActive(true);
            yield return new WaitForSeconds(4f);
            _refs.RejectionAlert.SetActive(false);
        }

        private void OnRobotActionCompleted(RobotActionResult result) => UpdateStepStats();

        private void OnRobotPoseChanged(RobotPose pose)
        {
            if (_refs?.LidarPoseText != null)
                _refs.LidarPoseText.text = DashboardTextFormatter.FormatPoseText(pose);
        }

        private void OnRlProgressUpdated(int currentEpisode, int totalEpisodes, int currentSteps, int bestSteps)
        {
            DashboardLayoutBuilder.UpdateRlLiveEpisodeMetrics(_refs, currentEpisode, totalEpisodes, currentSteps, bestSteps, _lastSummary);

            if (_rlCurveRenderer != null && _lastSummary?.episode_steps != null && _lastSummary.episode_steps.Count > 0)
            {
                var count = Mathf.Clamp(currentEpisode, 1, _lastSummary.episode_steps.Count);
                _progressiveEpisodeSteps.Clear();
                for (var i = 0; i < count; i++)
                    _progressiveEpisodeSteps.Add(_lastSummary.episode_steps[i]);
                _rlCurveRenderer.DrawCurve(_progressiveEpisodeSteps, _lastSummary.exact_steps);
            }
        }

        public static string GetRouteQualificationTitle(PlanSummaryResponseDto summary) =>
            DashboardTextFormatter.GetRouteQualificationTitle(summary);

        public static string GetRouteQualificationBadgeTitle(PlanSummaryResponseDto summary) =>
            DashboardTextFormatter.GetRouteQualificationBadgeTitle(summary);

        private void OnPlanSummaryLoaded(PlanSummaryResponseDto summary)
        {
            _lastSummary = summary;
            if (summary != null)
                _rlCurveRenderer?.DrawCurve(summary.episode_steps, summary.exact_steps);
            DashboardLayoutBuilder.UpdatePlanSummaryDisplay(_refs, _currentAct, summary);
        }

        private void UpdateStepStats()
        {
            if (robot == null || _refs?.StepStatsText == null) return;
            _refs.StepStatsText.text = DashboardTextFormatter.FormatStepStats(robot);
        }

        // ======================= CONTROLS & HELPERS =======================

        public void HighlightSpeedButton(float multiplier) =>
            DashboardLayoutBuilder.HighlightSpeedButton(_refs, multiplier);

        public void UpdateViewButtonLabel(string viewName)
        {
            if (_refs?.TextView != null) _refs.TextView.text = "视角: " + viewName;
        }

        public void UpdateLayerButtonLabel(string label)
        {
            if (_refs?.TextLayer != null && !string.IsNullOrEmpty(label))
                _refs.TextLayer.text = label;
        }

        private void SetSpeed(float mult)
        {
            if (cameraController != null) cameraController.SetSpeed(mult);
            else if (robot != null)
            {
                robot.TrySetSpeedMultiplier(mult);
                HighlightSpeedButton(mult);
            }
        }

        private void OnViewToggleClicked() => cameraController?.CycleView();

        private void OnLayerToggleClicked()
        {
            if (cameraController != null)
            {
                cameraController.CycleTrajectoryLayer();
            }
            else
            {
                var vis = FindFirstObjectByType<TrajectoryVisualizer>();
                if (vis != null)
                    UpdateLayerButtonLabel(TrajectoryVisualizer.FormatLayerButtonLabel(vis.CycleLayerMode()));
            }
        }

        private void OnRestartClicked()
        {
            if (cameraController != null)
            {
                cameraController.RestartExperiment();
            }
            else if (!Application.isBatchMode)
            {
                var scene = SceneManager.GetActiveScene();
                SceneManager.LoadScene(scene.name);
            }
        }

        private void OnRetryClicked()
        {
            driver?.RetryAfterError();
            _refs?.ErrorBanner?.SetActive(false);
        }
    }
}
