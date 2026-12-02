using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;

namespace Ethan.CQSeven.RobotSim
{
    /// <summary>Loads local station data after the planner mode is known and handles cell-entry events.</summary>
    public sealed class StateMachineTrigger : MonoBehaviour
    {
        private const string EvaluationFileName = "eval.json";
        private const string MockEvaluationFileName = "mock_evaluation.json";
        private const string TriggerDiscoveredType = ProtocolConstants.EventTypes.TriggerDiscovered;
        private const string DeliveryRejectedType = ProtocolConstants.EventTypes.DeliveryRejected;

        [SerializeField] private RobotController robot;
        [SerializeField] private PlannerHttpClient plannerClient;
        [SerializeField] private LidarSimulator lidar;
        [SerializeField] private Camera recognitionCamera;
        [SerializeField, Range(64, 1920)] private int recognitionImageWidth = 320;
        [SerializeField, Range(64, 1920)] private int recognitionImageHeight = 240;

        private readonly List<StationRuntimeState> _stations = new List<StationRuntimeState>(2);
        private readonly Dictionary<string, string> _truthRoles = new Dictionary<string, string>();
        private readonly Queue<NextActionEventDto> _pendingEvents = new Queue<NextActionEventDto>();
        private PlannerProgressDto _progress;
        private long _observationSequence;
        private bool _runtimeEventsSubscribed;
        private int _recognitionsInFlight;
        private bool _isReady;
        private Vector2Int? _rejectedCellUntilLeave;
        private RobotPose _initialPose;

        public event Action<StationDiscovery> StationDiscovered;
        public event Action<StationRuntimeState> RecognitionCompleted;
        public event Action<SlotSwitchEvent> SlotSwitched;
        public event Action<DeliveryValidationEvent> DeliveryValidated;
        public event Action SlotsStateChanged;
        public event Action<string> StatusChanged;
        public event Action<bool, string> InitializationCompleted;
        public event Action<string> ReplayCarryStateUpdated;
        public event Action<string, bool, bool> ReplaySlotsVisualStateChanged;
        public event Action<ReplayAuditEventDto> ReplayEventLogged;

        private string _replayCarrySlot;
        private readonly Dictionary<string, GameObject> _replayStands = new Dictionary<string, GameObject>();
        private readonly List<Material> _replayStandMaterials = new List<Material>();
        private readonly Dictionary<string, Vector2Int> _replayStationCells = new Dictionary<string, Vector2Int>();
        private readonly Dictionary<string, bool> _replayDelivered = new Dictionary<string, bool>();
        private readonly List<ReplayAuditEventDto> _replayAuditEvents = new List<ReplayAuditEventDto>();

        private sealed class StationWorldVisual
        {
            public string SlotId;
            public GameObject Root;
            public Outline FloorOutline;
            public Image FloorStateBadgeBg;
            public Text FloorStateBadgeText;
            public GameObject PerspectiveBeaconRoot;
            public Transform PerspectiveBillboard;
            public Outline BeaconOutline;
            public LineRenderer GuideBeam;
        }

        private readonly List<StationWorldVisual> _worldVisuals = new List<StationWorldVisual>(2);
        private readonly List<Texture2D> _worldTextures = new List<Texture2D>(2);
        private readonly List<Material> _worldMaterials = new List<Material>(2);

        public List<ReplayAuditEventDto> ReplayAuditEvents { get { return _replayAuditEvents; } }

        public bool IsReady { get { return _isReady; } }
        public long ObservationSequence { get { return _observationSequence; } }
        public string StatusMessage { get; private set; } = "Waiting for planner service availability check.";
        public string ErrorMessage { get; private set; }
        public string CarrySlot { get; private set; }
        public RobotPose InitialPose { get { return _initialPose; } }
        public IEnumerable<StationRuntimeState> Stations { get { return _stations; } }
        public int PendingEventCount { get { return _pendingEvents.Count; } }
        public bool IsReplayMode { get; set; }

        private void Start()
        {
            if (robot == null)
                robot = FindFirstObjectByType<RobotController>();
            if (plannerClient == null)
                plannerClient = FindFirstObjectByType<PlannerHttpClient>();
            if (lidar == null)
                lidar = FindFirstObjectByType<LidarSimulator>();

            if (robot == null || plannerClient == null || lidar == null)
            {
                SetError("StateMachineTrigger requires RobotController, PlannerHttpClient, and LidarSimulator references.");
                InitializationCompleted?.Invoke(false, ErrorMessage);
                return;
            }

            plannerClient.InitialModeResolved += OnInitialModeResolved;
            if (plannerClient.IsInitialModeResolved)
                LoadConfiguration(plannerClient.Mode);
            else
            {
                SetStatus("Checking planner service availability to choose Live or Mock station data.");
                StartCoroutine(plannerClient.ResolveInitialMode());
            }
        }

        private void LateUpdate()
        {
            if (_worldVisuals.Count == 0)
                return;

            var cam = Camera.main;
            var isPerspective = cam != null && !cam.orthographic;
            for (var i = 0; i < _worldVisuals.Count; i++)
            {
                var v = _worldVisuals[i];
                if (v == null || v.PerspectiveBeaconRoot == null)
                    continue;
                if (v.PerspectiveBeaconRoot.activeSelf != isPerspective)
                    v.PerspectiveBeaconRoot.SetActive(isPerspective);
                if (isPerspective && v.PerspectiveBillboard != null)
                {
                    var fwd = cam.transform.forward;
                    fwd.y = 0f;
                    if (fwd.sqrMagnitude < 0.0001f)
                        fwd = Vector3.forward;
                    v.PerspectiveBillboard.rotation = Quaternion.LookRotation(fwd.normalized, Vector3.up);
                }
            }
        }

        private void OnDestroy()
        {
            if (plannerClient != null)
                plannerClient.InitialModeResolved -= OnInitialModeResolved;
            if (robot != null && _runtimeEventsSubscribed)
                robot.PoseChanged -= OnPoseChanged;
            ClearReplayStands();
            ClearStationWorldVisuals();
        }

        /// <summary>
        /// Builds a request from the robot's current pose and observed masks only. A slot is included only
        /// after its cell has been entered and its image has been recognized.
        /// </summary>
        public NextActionRequestDto BuildNextActionRequest(ObservedMaskSnapshot snapshot, int stepCount)
        {
            return BuildNextActionRequest(snapshot, stepCount, _observationSequence, _progress);
        }

        public NextActionRequestDto BuildNextActionRequest(ObservedMaskSnapshot snapshot, int stepCount,
            long observationSequence, PlannerProgressDto progress)
        {
            if (!_isReady)
                throw new InvalidOperationException("Station configuration is not ready: " + StatusMessage);
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            if (robot == null || robot.Map == null || snapshot.Width != robot.Map.Width ||
                snapshot.Height != robot.Map.Height)
                throw new InvalidOperationException("Observed wall snapshot dimensions do not match the maze.");

            var pose = robot.CurrentPose;
            var request = new NextActionRequestDto
            {
                pose = new PoseDto { x = pose.Cell.x, z = pose.Cell.y, theta = pose.HeadingDegrees },
                seen_walls = ToXMajor(snapshot.CopySeenWalls(), snapshot.Width, snapshot.Height),
                known_walls = ToXMajor(snapshot.CopyKnownWalls(), snapshot.Width, snapshot.Height),
                step_count = stepCount,
                carry_slot = CarrySlot,
                slots = new Dictionary<string, SlotDto>(),
                @event = _pendingEvents.Count == 0 ? null : _pendingEvents.Peek(),
                visited_cells = ToCellPairs(robot.Map.CopyVisitedCells()),
                observation_seq = observationSequence,
                progress = progress
            };

            for (var i = 0; i < _stations.Count; i++)
            {
                var station = _stations[i];
                if (!station.IsDiscovered || !station.IsRecognized || string.IsNullOrEmpty(station.PredictedRole))
                    continue;

                if (station.SlotId == CarrySlot && station.State == ProtocolConstants.SlotStates.Carried)
                {
                    station.Cell = pose.Cell;
                }

                request.slots[station.SlotId] = new SlotDto
                {
                    x = station.Cell.x,
                    z = station.Cell.y,
                    pred_role = station.PredictedRole,
                    verified = station.IsVerified,
                    state = station.State,
                    recognition_id = station.RecognitionId,
                    recognition_source = station.RecognitionSource
                };
            }
            return request;
        }

        /// <summary>Removes an event only after a valid planner response has been applied.</summary>
        public bool AcknowledgePendingEvent(NextActionEventDto submittedEvent)
        {
            if (submittedEvent == null || _pendingEvents.Count == 0 ||
                !ReferenceEquals(_pendingEvents.Peek(), submittedEvent))
                return false;
            _pendingEvents.Dequeue();
            return true;
        }

        public bool HasPendingRecognition
        {
            get
            {
                for (var i = 0; i < _stations.Count; i++)
                    if (_stations[i].IsDiscovered && !_stations[i].IsRecognized &&
                        string.IsNullOrEmpty(_stations[i].ImageError))
                        return true;
                return false;
            }
        }

        public bool ValidateCurrentDelivery()
        {
            if (IsReplayMode)
                return true;
            if (string.IsNullOrEmpty(CarrySlot) || robot == null || robot.Map == null)
                return false;
            var cell = robot.CurrentPose.Cell;
            if (cell != robot.Map.FirstDestination && cell != robot.Map.SecondDestination)
                return false;
            var previousCarry = CarrySlot;
            ValidateDeliveryAt(cell);
            return CarrySlot != previousCarry || PendingEventCount > 0;
        }

        public void ReportPlannerStatus(string message)
        {
            SetStatus(message);
        }

        public void ReportPlannerError(string message)
        {
            SetError(message);
        }

        public void StorePlannerSnapshot(long observationSequence, PlannerProgressDto progress)
        {
            _observationSequence = observationSequence;
            _progress = progress;
        }

        public void RetryErrorState()
        {
            ErrorMessage = null;
            SetStatus("Retrying the current planner snapshot.");
            for (var i = 0; i < _stations.Count; i++)
            {
                var station = _stations[i];
                if (!station.IsDiscovered || station.IsRecognized || string.IsNullOrEmpty(station.ImageError))
                    continue;
                station.ImageError = null;
                StartCoroutine(RecognizeStation(station));
            }
        }

        public void ClearPlannerError()
        {
            ErrorMessage = null;
        }

        /// <summary>Builds the summary request using recognized station data after both slots are discovered.</summary>
        public PlanSummaryRequestDto BuildPlanSummaryRequest(ObservedMaskSnapshot snapshot)
        {
            if (!_isReady)
                throw new InvalidOperationException("Station configuration is not ready: " + StatusMessage);
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));

            var targets = new Dictionary<string, PoseCellDto>();
            for (var i = 0; i < _stations.Count; i++)
            {
                var station = _stations[i];
                if (!station.IsDiscovered || !station.IsRecognized || string.IsNullOrEmpty(station.PredictedRole))
                    throw new InvalidOperationException("Both station locations must be discovered and recognized before requesting a summary.");
                if (targets.ContainsKey(station.PredictedRole))
                    throw new InvalidOperationException("The recognized slots do not have distinct roles; summary targets are ambiguous.");
                var targetCell = station.HasRecognitionCell ? station.RecognitionCell : station.Cell;
                targets.Add(station.PredictedRole, new PoseCellDto(targetCell.x, targetCell.y));
            }

            return new PlanSummaryRequestDto
            {
                start_pose = new PoseDto
                {
                    x = _initialPose.Cell.x,
                    z = _initialPose.Cell.y,
                    theta = _initialPose.HeadingDegrees
                },
                seen_walls = ToXMajor(snapshot.CopySeenWalls(), snapshot.Width, snapshot.Height),
                known_walls = ToXMajor(snapshot.CopyKnownWalls(), snapshot.Width, snapshot.Height),
                initial_targets = targets
            };
        }

        /// <summary>Applies backend carry and slot state, exposing switch details to the UI layer.</summary>
        public void ApplyNextActionResponse(NextActionResponseDto response)
        {
            if (response == null)
                throw new ArgumentNullException(nameof(response));

            var previousCarry = CarrySlot;
            CarrySlot = response.carry_slot;
            var currentCell = robot == null ? Vector2Int.zero : robot.CurrentPose.Cell;

            if (response.decision != null && response.decision.switched &&
                !string.IsNullOrEmpty(previousCarry) && previousCarry != response.carry_slot)
            {
                var previousStation = FindStation(previousCarry);
                if (previousStation != null)
                {
                    previousStation.Cell = currentCell;
                    previousStation.State = ProtocolConstants.SlotStates.Waiting;
                }
            }

            if (response.slots != null)
            {
                foreach (var entry in response.slots)
                {
                    var station = FindStation(entry.Key);
                    var backendSlot = entry.Value;
                    if (station == null || !station.IsDiscovered || backendSlot == null)
                        continue;
                    station.Cell = new Vector2Int(backendSlot.x, backendSlot.z);
                    if (!string.IsNullOrEmpty(backendSlot.pred_role))
                        station.PredictedRole = backendSlot.pred_role;
                    station.IsVerified = backendSlot.verified;
                    station.State = backendSlot.state;
                    if (!string.IsNullOrEmpty(backendSlot.recognition_id))
                        station.RecognitionId = backendSlot.recognition_id;
                    if (!string.IsNullOrEmpty(backendSlot.recognition_source))
                        station.RecognitionSource = backendSlot.recognition_source;
                }
            }

            if (!string.IsNullOrEmpty(CarrySlot))
            {
                var carriedStation = FindStation(CarrySlot);
                if (carriedStation == null)
                    throw new InvalidOperationException("Planner returned an unknown carried slot: " + CarrySlot);
                carriedStation.Cell = currentCell;
                carriedStation.State = ProtocolConstants.SlotStates.Carried;
            }

            if (response.decision != null && response.decision.switched)
            {
                var detail = new SlotSwitchEvent(previousCarry, response.carry_slot,
                    currentCell, response.decision);
                SlotSwitched?.Invoke(detail);
                SetStatus("Planner switched carried slot at (" + currentCell.x + "," + currentCell.y + ").");
            }

            SlotsStateChanged?.Invoke();
            RefreshAct1WorldVisuals();
        }

        private void OnInitialModeResolved(PlannerClientMode mode)
        {
            LoadConfiguration(mode);
        }

        private void LoadConfiguration(PlannerClientMode mode)
        {
            if (_isReady || !string.IsNullOrEmpty(ErrorMessage))
                return;

            var fileName = mode == PlannerClientMode.Mock ? MockEvaluationFileName : EvaluationFileName;
            var path = Path.Combine(Application.streamingAssetsPath,
                mode == PlannerClientMode.Mock ? "Mock" : string.Empty, fileName);
            string json;
            try
            {
                if (!File.Exists(path))
                {
                    if (mode == PlannerClientMode.Mock)
                        throw new FileNotFoundException("Fixed Mock station fixture is missing.", path);
                    throw new FileNotFoundException(
                        "Local evaluation config is missing. Copy eval.example.json to eval.json and fill both stations.", path);
                }
                json = File.ReadAllText(path, Encoding.UTF8);
            }
            catch (Exception exception)
            {
                SetError("Could not load station configuration " + path + ": " + exception.Message);
                InitializationCompleted?.Invoke(false, ErrorMessage);
                return;
            }

            try
            {
                var config = JsonConvert.DeserializeObject<EvaluationConfig>(json);
                ValidateConfig(config, mode == PlannerClientMode.Mock);
                AddStation(ProtocolConstants.SlotIds.S1, config.s1);
                AddStation(ProtocolConstants.SlotIds.S2, config.s2);
                BuildStationWorldVisuals();
                _initialPose = robot.CurrentPose;
                _isReady = true;
                robot.PoseChanged += OnPoseChanged;
                _runtimeEventsSubscribed = true;
                SetStatus(mode == PlannerClientMode.Mock
                    ? "MOCK mode ready with fixed illustrative station fixtures."
                    : "Live mode ready with local evaluation station config.");
                OnPoseChanged(robot.CurrentPose);
                InitializationCompleted?.Invoke(true, StatusMessage);
                lidar.Scan();
            }
            catch (Exception exception)
            {
                SetError("Invalid station configuration " + path + ": " + exception.Message);
                InitializationCompleted?.Invoke(false, ErrorMessage);
            }
        }

        private void AddStation(string slotId, EvaluationStationConfig config)
        {
            var state = new StationRuntimeState(slotId, new Vector2Int(config.x.Value, config.z.Value),
                config.image_path);
            _stations.Add(state);
            _truthRoles.Add(slotId, config.role);
        }

        private void ValidateConfig(EvaluationConfig config, bool requireFixtureMarker)
        {
            if (config == null)
                throw new JsonSerializationException("The configuration contains JSON null.");
            if (config.template_only == true)
                throw new JsonSerializationException("This file is a template. Fill it and set _template_only to false.");
            if (requireFixtureMarker && config.fixture_only != true)
                throw new JsonSerializationException("Mock station data must set _fixture_only to true.");
            if (config.s1 == null || config.s2 == null)
                throw new JsonSerializationException("Both s1 and s2 station entries are required.");
            ValidateStation(ProtocolConstants.SlotIds.S1, config.s1);
            ValidateStation(ProtocolConstants.SlotIds.S2, config.s2);
            if (config.s1.x == config.s2.x && config.s1.z == config.s2.z)
                throw new JsonSerializationException("The two state-machine positions must be distinct.");
        }

        private void ValidateStation(string slotId, EvaluationStationConfig station)
        {
            if (!station.x.HasValue || !station.z.HasValue)
                throw new JsonSerializationException(slotId + " needs integer x and z coordinates.");
            var cell = new Vector2Int(station.x.Value, station.z.Value);
            if (!robot.Map.IsInBounds(cell))
                throw new JsonSerializationException(slotId + " coordinates are outside the " +
                    robot.Map.Width + "x" + robot.Map.Height + " maze.");
            if (!robot.Map.IsReachableFromStart(cell))
                throw new JsonSerializationException(slotId + " coordinates (" + cell.x + "," + cell.y +
                    ") are inside a sealed unreachable block of the 16x16 maze. Please choose a cell reachable from (0,0).");
            if (station.role != ProtocolConstants.Roles.QuYuan && station.role != ProtocolConstants.Roles.ZhaoJun)
                throw new JsonSerializationException(slotId + " role must be exactly quyuan or zhaojun.");
            if (recognitionCamera == null && string.IsNullOrWhiteSpace(station.image_path))
                throw new JsonSerializationException(slotId + " needs image_path when no recognition camera is assigned.");
        }

        private void OnPoseChanged(RobotPose pose)
        {
            if (!_isReady || IsReplayMode)
                return;

            if (!string.IsNullOrEmpty(CarrySlot))
            {
                var carried = FindStation(CarrySlot);
                if (carried != null && carried.State == ProtocolConstants.SlotStates.Carried)
                {
                    carried.Cell = pose.Cell;
                }
            }

            if (_rejectedCellUntilLeave.HasValue && pose.Cell != _rejectedCellUntilLeave.Value)
                _rejectedCellUntilLeave = null;
            DiscoverStationsAt(pose.Cell);
            ValidateDeliveryAt(pose.Cell);
        }

        private void DiscoverStationsAt(Vector2Int cell)
        {
            for (var i = 0; i < _stations.Count; i++)
            {
                var station = _stations[i];
                if (station.IsDiscovered || station.Cell != cell)
                    continue;

                station.IsDiscovered = true;
                station.State = "discovered";
                station.RecognitionId = Guid.NewGuid().ToString("N");
                station.RecognitionCell = cell;
                station.HasRecognitionCell = true;
                StartCoroutine(RecognizeStation(station));
            }
        }

        private IEnumerator RecognizeStation(StationRuntimeState station)
        {
            _recognitionsInFlight++;
            byte[] imageBytes = null;
            string imageError = null;
            if (recognitionCamera != null)
                yield return CaptureCameraImage(recognitionCamera,
                    value => imageBytes = value, error => imageError = error);
            else if (!TryReadImageBytes(station.ImagePath, out imageBytes, out imageError))
                imageBytes = null;

            if (imageBytes == null || imageBytes.Length == 0)
            {
                station.ImageError = imageError ?? "The captured station image is empty.";
                StationDiscovered?.Invoke(new StationDiscovery(station, null, station.ImageError));
                _recognitionsInFlight--;
                SetError(station.ImageError);
                yield break;
            }

            station.ImageBytes = imageBytes;
            StationDiscovered?.Invoke(new StationDiscovery(station, imageBytes, null));
            var request = new RecognizeRequestDto { image_base64 = Convert.ToBase64String(imageBytes) };
            ApiResult<RecognizeResponseDto> result = null;
            yield return plannerClient.Recognize(request, value => result = value);
            if (result == null || !result.Succeeded || result.Value == null)
            {
                var detail = result == null ? "Recognition request did not return a result." : result.Error;
                station.ImageError = detail;
                _recognitionsInFlight--;
                SetError("Could not recognize " + station.SlotId + ": " + detail);
                yield break;
            }

            if (result.Value.pred_role != ProtocolConstants.Roles.QuYuan && result.Value.pred_role != ProtocolConstants.Roles.ZhaoJun)
            {
                _recognitionsInFlight--;
                SetError("Recognition returned an unsupported role for " + station.SlotId + ".");
                yield break;
            }

            station.PredictedRole = result.Value.pred_role;
            station.Confidence = result.Value.confidence;
            station.RecognitionSource = plannerClient.Mode == PlannerClientMode.Mock ? ProtocolConstants.RecognitionSources.Mock : ProtocolConstants.RecognitionSources.Onnx;
            station.IsRecognized = true;
            station.State = ProtocolConstants.SlotStates.Waiting;
            _pendingEvents.Enqueue(new NextActionEventDto
            {
                type = TriggerDiscoveredType,
                slot_id = station.SlotId,
                x = station.Cell.x,
                z = station.Cell.y,
                pred_role = station.PredictedRole,
                confidence = station.Confidence,
                recognition_id = station.RecognitionId
            });
            RecognitionCompleted?.Invoke(station);
            RefreshAct1WorldVisuals();
            SetStatus("Recognized " + station.SlotId + " as " + station.PredictedRole + " (" +
                      station.Confidence.ToString("P1") + ").");
            _recognitionsInFlight--;
        }

        private IEnumerator CaptureCameraImage(Camera source, Action<byte[]> completed, Action<string> failed)
        {
            yield return new WaitForEndOfFrame();

            var width = Mathf.Clamp(recognitionImageWidth, 64, 1920);
            var height = Mathf.Clamp(recognitionImageHeight, 64, 1920);
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var previousTarget = source.targetTexture;
            var previousActive = RenderTexture.active;
            Texture2D image = null;
            try
            {
                source.targetTexture = target;
                source.Render();
                RenderTexture.active = target;
                image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                image.Apply(false, false);
                completed?.Invoke(image.EncodeToPNG());
            }
            catch (Exception exception)
            {
                failed?.Invoke("Could not capture the recognition camera frame: " + exception.Message);
            }
            finally
            {
                source.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                if (image != null)
                    Destroy(image);
                target.Release();
                Destroy(target);
            }
        }

        private void ValidateDeliveryAt(Vector2Int cell)
        {
            if (string.IsNullOrEmpty(CarrySlot) ||
                (cell != robot.Map.FirstDestination && cell != robot.Map.SecondDestination) ||
                (_rejectedCellUntilLeave.HasValue && cell == _rejectedCellUntilLeave.Value))
                return;

            var station = FindStation(CarrySlot);
            if (station == null || !station.IsRecognized)
                return;

            var destinationRole = cell == robot.Map.FirstDestination ? ProtocolConstants.Roles.QuYuan : ProtocolConstants.Roles.ZhaoJun;

            // Only validate when this destination belongs to the carried figure's PREDICTED role.
            // Passing through the other figure's destination is ordinary transit: no delivery, no rejection.
            if (!string.Equals(station.PredictedRole, destinationRole, StringComparison.OrdinalIgnoreCase))
                return;

            var truthRole = _truthRoles[station.SlotId];
            var accepted = truthRole == destinationRole;
            if (accepted)
            {
                station.State = ProtocolConstants.SlotStates.Delivered;
                station.IsVerified = true;
                CarrySlot = null;
                RefreshAct1WorldVisuals();
                DeliveryValidated?.Invoke(new DeliveryValidationEvent(station.SlotId, cell, true, null));
                SetStatus(station.SlotId + " accepted at its local destination.");
                return;
            }

            _pendingEvents.Enqueue(new NextActionEventDto
            {
                type = DeliveryRejectedType,
                slot_id = station.SlotId,
                rejected_at = new PoseCellDto(cell.x, cell.y)
            });
            _rejectedCellUntilLeave = cell;
            station.State = ProtocolConstants.SlotStates.Carried;
            var message = "Delivery rejected for " + station.SlotId + " at (" + cell.x + "," + cell.y + ").";
            DeliveryValidated?.Invoke(new DeliveryValidationEvent(station.SlotId, cell, false, message));
            SetStatus(message);
        }

        private bool TryReadImageBytes(string relativePath, out byte[] bytes, out string error)
        {
            bytes = null;
            error = null;
            if (Path.IsPathRooted(relativePath))
            {
                error = "Image path must be relative to StreamingAssets: " + relativePath;
                return false;
            }

            try
            {
                var root = Path.GetFullPath(Application.streamingAssetsPath)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var imagePath = Path.GetFullPath(Path.Combine(root, relativePath));
                var rootPrefix = root + Path.DirectorySeparatorChar;
                if (!imagePath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    error = "Image path must stay under StreamingAssets: " + relativePath;
                    return false;
                }
                if (!File.Exists(imagePath))
                {
                    error = "Station image is missing: " + imagePath;
                    return false;
                }
                bytes = File.ReadAllBytes(imagePath);
                if (bytes.Length == 0)
                {
                    error = "Station image is empty: " + imagePath;
                    bytes = null;
                    return false;
                }
                return true;
            }
            catch (Exception exception)
            {
                error = "Could not read station image " + relativePath + ": " + exception.Message;
                return false;
            }
        }

        private StationRuntimeState FindStation(string slotId)
        {
            for (var i = 0; i < _stations.Count; i++)
                if (_stations[i].SlotId == slotId)
                    return _stations[i];
            return null;
        }

        private static int[][] ToXMajor(byte[] flattened, int width, int height)
        {
            if (flattened == null || flattened.Length != width * height)
                throw new InvalidOperationException("Observed mask snapshot has an invalid flattened length.");

            var result = new int[width][];
            for (var x = 0; x < width; x++)
            {
                result[x] = new int[height];
                for (var z = 0; z < height; z++)
                    result[x][z] = flattened[z * width + x];
            }
            return result;
        }

        private static int[][] ToCellPairs(Vector2Int[] cells)
        {
            if (cells == null)
                return new int[0][];
            var result = new int[cells.Length][];
            for (var i = 0; i < cells.Length; i++)
                result[i] = new[] { cells[i].x, cells[i].y };
            return result;
        }

        private void SetStatus(string message)
        {
            StatusMessage = message;
            StatusChanged?.Invoke(message);
        }

        private void SetError(string message)
        {
            ErrorMessage = message;
            SetStatus(message);
        }

        public void BeginReplayStationVisuals()
        {
            _replayCarrySlot = null;
            _replayDelivered.Clear();
            _replayStationCells.Clear();
            _replayAuditEvents.Clear();

            InitReplayStands();

            for (var i = 0; i < _stations.Count; i++)
            {
                var s = _stations[i];
                var cell = s.HasRecognitionCell ? s.RecognitionCell : s.Cell;
                _replayStationCells[s.SlotId] = cell;
                _replayDelivered[s.SlotId] = false;

                if (_replayStands.TryGetValue(s.SlotId, out var stand) && stand != null)
                {
                    stand.transform.position = GetReplayStandWorldPos(cell, false);
                    stand.SetActive(true);
                }
            }

            ReplayCarryStateUpdated?.Invoke("复盘携带: 未携带人物");
            NotifyReplaySlotsVisualState();
        }

        public void StepReplayStationVisuals(Vector2Int currentCell, bool isSwitchStep)
        {
            var pose = robot != null ? robot.CurrentPose : new RobotPose(currentCell, RobotHeading.North);
            StepReplayStationVisuals(currentCell, isSwitchStep, -1, pose);
        }

        public void StepReplayStationVisuals(Vector2Int currentCell, bool isSwitchStep, int stepNumber, RobotPose pose)
        {
            if (isSwitchStep)
            {
                // Switch requested before action stepNumber
                string stationAtCell = null;
                for (var i = 0; i < _stations.Count; i++)
                {
                    var s = _stations[i];
                    var sId = s.SlotId;
                    if (_replayDelivered.TryGetValue(sId, out var del) && del)
                        continue;
                    if (_replayCarrySlot == sId)
                        continue;
                    if (_replayStationCells.TryGetValue(sId, out var sCell) && sCell == currentCell)
                    {
                        stationAtCell = sId;
                        break;
                    }
                }

                if (!string.IsNullOrEmpty(_replayCarrySlot) && !string.IsNullOrEmpty(stationAtCell) && _replayCarrySlot != stationAtCell)
                {
                    // Execute swap
                    var oldSlot = _replayCarrySlot;
                    var oldRole = GetStationRole(oldSlot);
                    var newRole = GetStationRole(stationAtCell);

                    _replayStationCells[oldSlot] = currentCell;
                    if (_replayStands.TryGetValue(oldSlot, out var oldStand) && oldStand != null)
                    {
                        oldStand.transform.position = GetReplayStandWorldPos(currentCell, false);
                        oldStand.SetActive(true);
                    }

                    _replayCarrySlot = stationAtCell;
                    if (_replayStands.TryGetValue(stationAtCell, out var newStand) && newStand != null)
                    {
                        newStand.SetActive(false);
                    }

                    var switchEvt = CreateAuditEvent("switch", stepNumber, pose, true,
                        string.Format("Swapped {0} ({1}) for {2} ({3}) at {4} before action {5}.",
                            oldSlot, oldRole, stationAtCell, newRole, MazeLayout.FormatCellCoord(currentCell), stepNumber), null);
                    _replayAuditEvents.Add(switchEvt);
                    ReplayEventLogged?.Invoke(switchEvt);
                    Debug.Log(string.Format("[Act3 Replay Audit] Step {0} (1-based) | SWITCH | Pose: ({1},{2},{3}°) | Dropped: {4} ({5}) | Picked: {6} ({7}) | Success: True",
                        stepNumber, pose.Cell.x, pose.Cell.y, pose.HeadingDegrees, oldSlot, oldRole, stationAtCell, newRole));

                    // Immediate delivery check if newly carried figure has currentCell as destination
                    var dest = GetDestinationForRole(newRole);
                    if (dest == currentCell)
                    {
                        _replayDelivered[stationAtCell] = true;
                        _replayStationCells[stationAtCell] = currentCell;
                        if (_replayStands.TryGetValue(stationAtCell, out var dStand) && dStand != null)
                        {
                            dStand.transform.position = GetReplayStandWorldPos(currentCell, true);
                            dStand.SetActive(true);
                        }
                        _replayCarrySlot = null;

                        var deliverEvt = CreateAuditEvent("deliver", stepNumber, pose, true,
                            string.Format("Immediately delivered {0} ({1}) to destination {2} upon switch at step {3}.",
                                stationAtCell, newRole, MazeLayout.FormatCellCoord(dest), stepNumber), null);
                        _replayAuditEvents.Add(deliverEvt);
                        ReplayEventLogged?.Invoke(deliverEvt);
                        Debug.Log(string.Format("[Act3 Replay Audit] Step {0} (1-based) | DELIVER | Pose: ({1},{2},{3}°) | Delivered: {4} ({5}) to {6} | Success: True",
                            stepNumber, pose.Cell.x, pose.Cell.y, pose.HeadingDegrees, stationAtCell, newRole, MazeLayout.FormatCellCoord(dest)));
                    }
                }
                else
                {
                    var errorMsg = string.Format("Switch requested before step {0}, but cannot swap: carry={1}, stationAtCell={2}.",
                        stepNumber, _replayCarrySlot ?? "none", stationAtCell ?? "none");
                    var switchFailEvt = CreateAuditEvent("switch", stepNumber, pose, false,
                        "Switch condition unfulfilled.", errorMsg);
                    _replayAuditEvents.Add(switchFailEvt);
                    ReplayEventLogged?.Invoke(switchFailEvt);
                    Debug.LogWarning("[Act3 Replay Audit] " + errorMsg);
                }
            }
            else
            {
                // 1. Delivery check
                if (!string.IsNullOrEmpty(_replayCarrySlot))
                {
                    var role = GetStationRole(_replayCarrySlot);
                    var dest = GetDestinationForRole(role);
                    if (dest == currentCell)
                    {
                        var deliveredSlot = _replayCarrySlot;
                        _replayDelivered[deliveredSlot] = true;
                        _replayStationCells[deliveredSlot] = currentCell;
                        if (_replayStands.TryGetValue(deliveredSlot, out var stand) && stand != null)
                        {
                            stand.transform.position = GetReplayStandWorldPos(currentCell, true);
                            stand.SetActive(true);
                        }
                        _replayCarrySlot = null;

                        var deliverEvt = CreateAuditEvent("deliver", stepNumber, pose, true,
                            string.Format("Delivered {0} ({1}) to destination {2} at step {3}.",
                                deliveredSlot, role, MazeLayout.FormatCellCoord(dest), stepNumber), null);
                        _replayAuditEvents.Add(deliverEvt);
                        ReplayEventLogged?.Invoke(deliverEvt);
                        Debug.Log(string.Format("[Act3 Replay Audit] Step {0} (1-based) | DELIVER | Pose: ({1},{2},{3}°) | Delivered: {4} ({5}) to {6} | Success: True",
                            stepNumber, pose.Cell.x, pose.Cell.y, pose.HeadingDegrees, deliveredSlot, role, MazeLayout.FormatCellCoord(dest)));
                    }
                }

                // 2. Pickup check
                if (string.IsNullOrEmpty(_replayCarrySlot))
                {
                    string stationAtCell = null;
                    for (var i = 0; i < _stations.Count; i++)
                    {
                        var s = _stations[i];
                        var sId = s.SlotId;
                        if (_replayDelivered.TryGetValue(sId, out var del) && del)
                            continue;
                        if (_replayStationCells.TryGetValue(sId, out var sCell) && sCell == currentCell)
                        {
                            stationAtCell = sId;
                            break;
                        }
                    }

                    if (stationAtCell != null)
                    {
                        _replayCarrySlot = stationAtCell;
                        if (_replayStands.TryGetValue(stationAtCell, out var stand) && stand != null)
                        {
                            stand.SetActive(false);
                        }
                        var r = GetStationRole(stationAtCell);
                        var pickupEvt = CreateAuditEvent("pickup", stepNumber, pose, true,
                            string.Format("Picked up {0} ({1}) at {2} (step {3}).",
                                stationAtCell, r, MazeLayout.FormatCellCoord(currentCell), stepNumber), null);
                        _replayAuditEvents.Add(pickupEvt);
                        ReplayEventLogged?.Invoke(pickupEvt);
                        Debug.Log(string.Format("[Act3 Replay Audit] Step {0} (1-based) | PICKUP | Pose: ({1},{2},{3}°) | Picked: {4} ({5}) | Success: True",
                            stepNumber, pose.Cell.x, pose.Cell.y, pose.HeadingDegrees, stationAtCell, r));

                        var dest = GetDestinationForRole(r);
                        if (dest == currentCell)
                        {
                            _replayDelivered[stationAtCell] = true;
                            _replayStationCells[stationAtCell] = currentCell;
                            if (_replayStands.TryGetValue(stationAtCell, out var dStand) && dStand != null)
                            {
                                dStand.transform.position = new Vector3((currentCell.x + 0.5f) * MazeLayout.CellSize, 0.22f, (currentCell.y + 0.5f) * MazeLayout.CellSize);
                                dStand.SetActive(true);
                            }
                            _replayCarrySlot = null;

                            var deliverEvt = CreateAuditEvent("deliver", stepNumber, pose, true,
                                string.Format("Immediately delivered {0} ({1}) to destination {2} at step {3}.",
                                    stationAtCell, r, MazeLayout.FormatCellCoord(dest), stepNumber), null);
                            _replayAuditEvents.Add(deliverEvt);
                            ReplayEventLogged?.Invoke(deliverEvt);
                            Debug.Log(string.Format("[Act3 Replay Audit] Step {0} (1-based) | DELIVER | Pose: ({1},{2},{3}°) | Delivered: {4} ({5}) to {6} | Success: True",
                                stepNumber, pose.Cell.x, pose.Cell.y, pose.HeadingDegrees, stationAtCell, r, MazeLayout.FormatCellCoord(dest)));
                        }
                    }
                }
            }

            // 3. UI Carry state update
            if (!string.IsNullOrEmpty(_replayCarrySlot))
            {
                var r = GetStationRole(_replayCarrySlot);
                var name = ProtocolConstants.Roles.ToDisplayName(r, _replayCarrySlot);
                var destStr = !string.IsNullOrEmpty(r) ? " [目标 " + MazeLayout.GetDestinationDisplayName(r) + "]" : "";
                ReplayCarryStateUpdated?.Invoke("复盘携带: " + name + destStr);
            }
            else
            {
                ReplayCarryStateUpdated?.Invoke("复盘携带: 未携带人物");
            }

            NotifyReplaySlotsVisualState();
        }

        public bool ValidateAllStationsDelivered(out string failureReason)
        {
            failureReason = null;
            if (_stations == null || _stations.Count == 0)
            {
                failureReason = "No station configuration loaded in StateMachineTrigger.";
                return false;
            }

            var undeliveredList = new List<string>();
            for (var i = 0; i < _stations.Count; i++)
            {
                var s = _stations[i];
                var slotId = s.SlotId;
                if (!_replayDelivered.TryGetValue(slotId, out var delivered) || !delivered)
                {
                    var role = GetStationRole(slotId);
                    var roleName = ProtocolConstants.Roles.ToDisplayName(role, slotId);
                    var dest = GetDestinationForRole(role);
                    undeliveredList.Add(string.Format("{0} (Slot: {1}, Target: {2})", roleName, slotId, MazeLayout.FormatCellCoord(dest)));
                }
            }

            if (undeliveredList.Count > 0)
            {
                var carriedInfo = string.IsNullOrEmpty(_replayCarrySlot)
                    ? "Robot is empty-handed"
                    : string.Format("Robot is still carrying {0} (Slot: {1})",
                        ProtocolConstants.Roles.ToDisplayName(GetStationRole(_replayCarrySlot), _replayCarrySlot),
                        _replayCarrySlot);
                failureReason = string.Format("Undelivered figures: [{0}]. Current carry state: {1}",
                    string.Join(", ", undeliveredList), carriedInfo);
                return false;
            }

            if (!string.IsNullOrEmpty(_replayCarrySlot))
            {
                var role = GetStationRole(_replayCarrySlot);
                failureReason = string.Format("Both figures marked delivered, but robot is still carrying {0} (Slot: {1}).",
                    ProtocolConstants.Roles.ToDisplayName(role, _replayCarrySlot), _replayCarrySlot);
                return false;
            }

            return true;
        }

        private ReplayAuditPoseDto BuildPoseDto(RobotPose pose)
        {
            return new ReplayAuditPoseDto
            {
                cell = new[] { pose.Cell.x, pose.Cell.y },
                world_position = new[] { (pose.Cell.x + 0.5f) * MazeLayout.CellSize, 0f, (pose.Cell.y + 0.5f) * MazeLayout.CellSize },
                heading = pose.Heading.ToString(),
                heading_degrees = pose.HeadingDegrees
            };
        }

        private ReplayAuditStateDto BuildStateDto(bool isSuccess, string error)
        {
            var stationCellsCopy = new Dictionary<string, int[]>();
            foreach (var kvp in _replayStationCells)
                stationCellsCopy[kvp.Key] = new[] { kvp.Value.x, kvp.Value.y };

            var deliveredCopy = new Dictionary<string, bool>(_replayDelivered);
            var carriedRole = !string.IsNullOrEmpty(_replayCarrySlot) ? GetStationRole(_replayCarrySlot) : null;
            var targetName = !string.IsNullOrEmpty(carriedRole) ? MazeLayout.GetDestinationDisplayName(carriedRole) : "None";

            return new ReplayAuditStateDto
            {
                carried_slot = _replayCarrySlot,
                carried_role = carriedRole,
                target_character = targetName,
                station_cells = stationCellsCopy,
                delivered_status = deliveredCopy,
                is_success = isSuccess,
                rejection_or_error = error
            };
        }

        private ReplayAuditEventDto CreateAuditEvent(string eventType, int stepNumber, RobotPose pose, bool isSuccess, string details, string error)
        {
            return new ReplayAuditEventDto
            {
                event_type = eventType,
                step_index = stepNumber,
                step_index_0based = stepNumber > 0 ? stepNumber - 1 : -1,
                step_index_basis = "1-based action step (0 indicates pre-action initial state)",
                timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
                details = details,
                pose = BuildPoseDto(pose),
                state = BuildStateDto(isSuccess, error)
            };
        }

        public void EndReplayStationVisuals(bool replaySuccess = true)
        {
            _replayCarrySlot = null;
            if (replaySuccess)
            {
                // Ensure both stands remain active and clearly displayed at their destinations
                for (var i = 0; i < _stations.Count; i++)
                {
                    var s = _stations[i];
                    _replayDelivered[s.SlotId] = true;
                    var role = GetStationRole(s.SlotId);
                    var dest = GetDestinationForRole(role);
                    if (dest.x >= 0 && _replayStands.TryGetValue(s.SlotId, out var stand) && stand != null)
                    {
                        stand.transform.position = GetReplayStandWorldPos(dest, true);
                        stand.SetActive(true);
                    }
                }
                ReplayCarryStateUpdated?.Invoke("复盘携带: 未携带人物 (均已送达)");
            }
            else
            {
                foreach (var kvp in _replayStands)
                {
                    if (kvp.Value != null)
                        Destroy(kvp.Value);
                }
                _replayStands.Clear();
                _replayStationCells.Clear();
                _replayDelivered.Clear();
                ReplayCarryStateUpdated?.Invoke("复盘携带: 未携带人物 (复盘未通过)");
            }

            NotifyReplaySlotsVisualState();
        }

        private void NotifyReplaySlotsVisualState()
        {
            var s1Delivered = _replayDelivered.TryGetValue(ProtocolConstants.SlotIds.S1, out var d1) && d1;
            var s2Delivered = _replayDelivered.TryGetValue(ProtocolConstants.SlotIds.S2, out var d2) && d2;
            ReplaySlotsVisualStateChanged?.Invoke(_replayCarrySlot, s1Delivered, s2Delivered);
            RefreshReplayWorldVisuals(_replayCarrySlot, s1Delivered, s2Delivered);
        }

        private static Vector3 GetReplayStandWorldPos(Vector2Int cell, bool isDeliveredAtDest)
        {
            if (isDeliveredAtDest)
                return new Vector3((cell.x + 0.5f) * MazeLayout.CellSize, 0.14f, (cell.y + 0.5f) * MazeLayout.CellSize);
            // Offset slightly toward top-right corner of station cell so floor portrait face stays 100% visible
            return new Vector3((cell.x + 0.78f) * MazeLayout.CellSize, 0.12f, (cell.y + 0.78f) * MazeLayout.CellSize);
        }

        private void ClearReplayStands()
        {
            foreach (var kvp in _replayStands)
            {
                if (kvp.Value != null)
                    Destroy(kvp.Value);
            }
            _replayStands.Clear();
            for (var i = 0; i < _replayStandMaterials.Count; i++)
            {
                if (_replayStandMaterials[i] != null)
                    Destroy(_replayStandMaterials[i]);
            }
            _replayStandMaterials.Clear();
        }

        private void InitReplayStands()
        {
            ClearReplayStands();

            var shader = Shader.Find("Standard") ?? Shader.Find("Sprites/Default");

            for (var i = 0; i < _stations.Count; i++)
            {
                var station = _stations[i];
                var stand = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                stand.name = "ReplayStand_" + station.SlotId;
                var col = stand.GetComponent<Collider>();
                if (col != null)
                {
                    col.enabled = false;
                    Destroy(col);
                }

                stand.transform.localScale = new Vector3(0.18f, 0.12f, 0.18f);

                var renderer = stand.GetComponent<Renderer>();
                if (renderer != null && shader != null)
                {
                    var mat = new Material(shader);
                    var role = GetStationRole(station.SlotId);
                    if (role == ProtocolConstants.Roles.QuYuan)
                        mat.color = new Color(1.0f, 0.75f, 0.23f, 1f);
                    else if (role == ProtocolConstants.Roles.ZhaoJun)
                        mat.color = new Color(0.17f, 0.91f, 0.53f, 1f);
                    else
                        mat.color = i == 0 ? new Color(1.0f, 0.75f, 0.23f, 1f) : new Color(0.17f, 0.91f, 0.53f, 1f);
                    renderer.sharedMaterial = mat;
                    _replayStandMaterials.Add(mat);
                }

                _replayStands[station.SlotId] = stand;
            }
        }

        // ======================= 3D FLOOR PORTRAITS & PERSPECTIVE BEACONS =======================

        private void ClearStationWorldVisuals()
        {
            for (var i = 0; i < _worldVisuals.Count; i++)
            {
                if (_worldVisuals[i]?.Root != null)
                    Destroy(_worldVisuals[i].Root);
            }
            _worldVisuals.Clear();

            for (var i = 0; i < _worldTextures.Count; i++)
            {
                if (_worldTextures[i] != null)
                    Destroy(_worldTextures[i]);
            }
            _worldTextures.Clear();

            for (var i = 0; i < _worldMaterials.Count; i++)
            {
                if (_worldMaterials[i] != null)
                    Destroy(_worldMaterials[i]);
            }
            _worldMaterials.Clear();
        }

        private void BuildStationWorldVisuals()
        {
            ClearStationWorldVisuals();

            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")
                ?? Resources.GetBuiltinResource<Font>("Arial.ttf")
                ?? Font.CreateDynamicFontFromOSFont("Arial", 24);
            var beamShader = Shader.Find("Sprites/Default") ?? Shader.Find("Standard");

            for (var i = 0; i < _stations.Count; i++)
            {
                var station = _stations[i];
                if (station == null) continue;

                Texture2D portraitTex = null;
                if (!string.IsNullOrWhiteSpace(station.ImagePath) &&
                    TryReadImageBytes(station.ImagePath, out var bytes, out _) &&
                    bytes != null && bytes.Length > 0)
                {
                    var tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
                    if (tex.LoadImage(bytes))
                    {
                        tex.wrapMode = TextureWrapMode.Clamp;
                        tex.filterMode = FilterMode.Bilinear;
                        portraitTex = tex;
                        _worldTextures.Add(tex);
                    }
                    else
                    {
                        Destroy(tex);
                    }
                }

                var cell = station.Cell;
                var truthRole = _truthRoles.TryGetValue(station.SlotId, out var r) ? r : string.Empty;
                var displayName = ProtocolConstants.Roles.ToDisplayName(truthRole, station.SlotId);
                var coordLabel = displayName + " (" + cell.x + "," + cell.y + ")";

                var cx = (cell.x + 0.5f) * MazeLayout.CellSize;
                var cz = (cell.y + 0.5f) * MazeLayout.CellSize;
                var isOnDestPad = (robot != null && robot.Map != null) &&
                                  (cell == robot.Map.FirstDestination || cell == robot.Map.SecondDestination);
                var floorY = isOnDestPad ? 0.037f : 0.021f;

                var rootGo = new GameObject("StationWorldVisual_" + station.SlotId);
                rootGo.transform.SetParent(transform, false);
                rootGo.transform.position = new Vector3(cx, 0f, cz);

                var visual = new StationWorldVisual
                {
                    SlotId = station.SlotId,
                    Root = rootGo
                };

                // 1. Flat Floor World-Space Canvas (0.86m x 0.86m inside 1.0m cell)
                var floorCanvasGo = new GameObject("FloorPortraitCanvas");
                floorCanvasGo.transform.SetParent(rootGo.transform, false);
                floorCanvasGo.transform.localPosition = new Vector3(0f, floorY, 0f);
                floorCanvasGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                floorCanvasGo.transform.localScale = Vector3.one * (0.86f * MazeLayout.CellSize / 200f);

                var floorCanvas = floorCanvasGo.AddComponent<Canvas>();
                floorCanvas.renderMode = RenderMode.WorldSpace;
                floorCanvas.sortingOrder = 4;
                var floorRt = floorCanvasGo.GetComponent<RectTransform>();
                floorRt.sizeDelta = new Vector2(200f, 200f);

                var cardBgGo = new GameObject("CardFrame");
                cardBgGo.transform.SetParent(floorCanvasGo.transform, false);
                var cardBgRt = cardBgGo.AddComponent<RectTransform>();
                cardBgRt.anchorMin = Vector2.zero;
                cardBgRt.anchorMax = Vector2.one;
                cardBgRt.offsetMin = Vector2.zero;
                cardBgRt.offsetMax = Vector2.zero;
                var cardBgImg = cardBgGo.AddComponent<Image>();
                cardBgImg.color = new Color(0.035f, 0.060f, 0.105f, 0.96f);
                cardBgImg.raycastTarget = false;
                visual.FloorOutline = cardBgGo.AddComponent<Outline>();
                visual.FloorOutline.effectDistance = new Vector2(4f, -4f);

                if (portraitTex != null)
                {
                    var photoGo = new GameObject("PortraitImage");
                    photoGo.transform.SetParent(cardBgGo.transform, false);
                    var photoRt = photoGo.AddComponent<RectTransform>();
                    photoRt.anchorMin = Vector2.zero;
                    photoRt.anchorMax = Vector2.one;
                    photoRt.offsetMin = new Vector2(6f, 6f);
                    photoRt.offsetMax = new Vector2(-6f, -6f);
                    var raw = photoGo.AddComponent<RawImage>();
                    raw.texture = portraitTex;
                    raw.raycastTarget = false;
                }

                // Top-left slot pill (s1 / s2)
                var slotPillGo = new GameObject("SlotPill");
                slotPillGo.transform.SetParent(cardBgGo.transform, false);
                var slotPillRt = slotPillGo.AddComponent<RectTransform>();
                slotPillRt.anchorMin = new Vector2(0f, 1f);
                slotPillRt.anchorMax = new Vector2(0f, 1f);
                slotPillRt.pivot = new Vector2(0f, 1f);
                slotPillRt.anchoredPosition = new Vector2(8f, -8f);
                slotPillRt.sizeDelta = new Vector2(42f, 26f);
                var slotPillImg = slotPillGo.AddComponent<Image>();
                slotPillImg.color = new Color(0.04f, 0.09f, 0.16f, 0.88f);
                slotPillImg.raycastTarget = false;
                CreateWorldText(slotPillGo.transform, font, station.SlotId, 18, new Color(0.35f, 0.92f, 1f, 1f));

                // Top-right state badge
                var statePillGo = new GameObject("StatePill");
                statePillGo.transform.SetParent(cardBgGo.transform, false);
                var statePillRt = statePillGo.AddComponent<RectTransform>();
                statePillRt.anchorMin = new Vector2(1f, 1f);
                statePillRt.anchorMax = new Vector2(1f, 1f);
                statePillRt.pivot = new Vector2(1f, 1f);
                statePillRt.anchoredPosition = new Vector2(-8f, -8f);
                statePillRt.sizeDelta = new Vector2(76f, 26f);
                visual.FloorStateBadgeBg = statePillGo.AddComponent<Image>();
                visual.FloorStateBadgeBg.raycastTarget = false;
                visual.FloorStateBadgeText = CreateWorldText(statePillGo.transform, font, "待识别", 16, Color.white);

                // Bottom name + coordinate strip
                var bottomStripGo = new GameObject("CoordStrip");
                bottomStripGo.transform.SetParent(cardBgGo.transform, false);
                var bottomStripRt = bottomStripGo.AddComponent<RectTransform>();
                bottomStripRt.anchorMin = new Vector2(0f, 0f);
                bottomStripRt.anchorMax = new Vector2(1f, 0f);
                bottomStripRt.pivot = new Vector2(0.5f, 0f);
                bottomStripRt.anchoredPosition = new Vector2(0f, 6f);
                bottomStripRt.sizeDelta = new Vector2(-12f, 38f);
                var bottomStripImg = bottomStripGo.AddComponent<Image>();
                bottomStripImg.color = new Color(0.02f, 0.05f, 0.10f, 0.86f);
                bottomStripImg.raycastTarget = false;
                CreateWorldText(bottomStripGo.transform, font, coordLabel, 22, Color.white);

                // 2. 3D Perspective Floating Signpost (visible in ThirdPersonFollow & FirstPerson above 1.0m walls)
                var beaconRoot = new GameObject("PerspectiveBeacon");
                beaconRoot.transform.SetParent(rootGo.transform, false);
                visual.PerspectiveBeaconRoot = beaconRoot;

                if (beamShader != null)
                {
                    var beamGo = new GameObject("GuideBeam");
                    beamGo.transform.SetParent(beaconRoot.transform, false);
                    var line = beamGo.AddComponent<LineRenderer>();
                    line.useWorldSpace = false;
                    line.positionCount = 2;
                    line.SetPosition(0, new Vector3(0f, floorY + 0.01f, 0f));
                    line.SetPosition(1, new Vector3(0f, 1.05f, 0f));
                    line.startWidth = 0.016f;
                    line.endWidth = 0.008f;
                    var beamMat = new Material(beamShader) { color = new Color(0.22f, 0.91f, 1f, 0.55f) };
                    _worldMaterials.Add(beamMat);
                    line.sharedMaterial = beamMat;
                    visual.GuideBeam = line;
                }

                var bbGo = new GameObject("BillboardCanvas");
                bbGo.transform.SetParent(beaconRoot.transform, false);
                bbGo.transform.localPosition = new Vector3(0f, 1.32f, 0f);
                bbGo.transform.localScale = Vector3.one * 0.0026f;
                visual.PerspectiveBillboard = bbGo.transform;

                var bbCanvas = bbGo.AddComponent<Canvas>();
                bbCanvas.renderMode = RenderMode.WorldSpace;
                bbCanvas.sortingOrder = 6;
                var bbRt = bbGo.GetComponent<RectTransform>();
                bbRt.sizeDelta = new Vector2(176f, 206f);

                var bbBgGo = new GameObject("BeaconCard");
                bbBgGo.transform.SetParent(bbGo.transform, false);
                var bbBgRt = bbBgGo.AddComponent<RectTransform>();
                bbBgRt.anchorMin = Vector2.zero;
                bbBgRt.anchorMax = Vector2.one;
                bbBgRt.offsetMin = Vector2.zero;
                bbBgRt.offsetMax = Vector2.zero;
                var bbBgImg = bbBgGo.AddComponent<Image>();
                bbBgImg.color = new Color(0.04f, 0.07f, 0.13f, 0.92f);
                bbBgImg.raycastTarget = false;
                visual.BeaconOutline = bbBgGo.AddComponent<Outline>();
                visual.BeaconOutline.effectDistance = new Vector2(3.5f, -3.5f);

                if (portraitTex != null)
                {
                    var bbPhotoGo = new GameObject("BeaconPortrait");
                    bbPhotoGo.transform.SetParent(bbBgGo.transform, false);
                    var bbPhotoRt = bbPhotoGo.AddComponent<RectTransform>();
                    bbPhotoRt.anchorMin = new Vector2(0.5f, 1f);
                    bbPhotoRt.anchorMax = new Vector2(0.5f, 1f);
                    bbPhotoRt.pivot = new Vector2(0.5f, 1f);
                    bbPhotoRt.anchoredPosition = new Vector2(0f, -8f);
                    bbPhotoRt.sizeDelta = new Vector2(156f, 150f);
                    var bbRaw = bbPhotoGo.AddComponent<RawImage>();
                    bbRaw.texture = portraitTex;
                    bbRaw.raycastTarget = false;
                }

                var bbLabelGo = new GameObject("BeaconLabel");
                bbLabelGo.transform.SetParent(bbBgGo.transform, false);
                var bbLabelRt = bbLabelGo.AddComponent<RectTransform>();
                bbLabelRt.anchorMin = new Vector2(0f, 0f);
                bbLabelRt.anchorMax = new Vector2(1f, 0f);
                bbLabelRt.pivot = new Vector2(0.5f, 0f);
                bbLabelRt.anchoredPosition = new Vector2(0f, 6f);
                bbLabelRt.sizeDelta = new Vector2(-10f, 38f);
                CreateWorldText(bbLabelGo.transform, font, "▼ " + coordLabel, 21, new Color(0.88f, 0.96f, 1f, 1f));

                beaconRoot.SetActive(false);
                _worldVisuals.Add(visual);
                ApplyStationWorldVisualState(visual, false, false, false);
            }
        }

        private static Text CreateWorldText(Transform parent, Font font, string content, int fontSize, Color color)
        {
            var txtGo = new GameObject("Text");
            txtGo.transform.SetParent(parent, false);
            var rt = txtGo.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(3f, 0f);
            rt.offsetMax = new Vector2(-3f, 0f);
            var txt = txtGo.AddComponent<Text>();
            txt.font = font;
            txt.text = content;
            txt.fontSize = fontSize;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = color;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.raycastTarget = false;
            return txt;
        }

        private void RefreshAct1WorldVisuals()
        {
            if (IsReplayMode)
                return;

            for (var i = 0; i < _worldVisuals.Count; i++)
            {
                var v = _worldVisuals[i];
                if (v == null) continue;
                var st = FindStation(v.SlotId);
                if (st == null) continue;

                var isDelivered = string.Equals(st.State, ProtocolConstants.SlotStates.Delivered, StringComparison.OrdinalIgnoreCase);
                var isCarried = !string.IsNullOrEmpty(CarrySlot) &&
                                string.Equals(st.SlotId, CarrySlot, StringComparison.OrdinalIgnoreCase);
                ApplyStationWorldVisualState(v, st.IsRecognized, isCarried, isDelivered);
            }
        }

        private void RefreshReplayWorldVisuals(string carrySlotId, bool s1Delivered, bool s2Delivered)
        {
            for (var i = 0; i < _worldVisuals.Count; i++)
            {
                var v = _worldVisuals[i];
                if (v == null) continue;
                var isDelivered = string.Equals(v.SlotId, ProtocolConstants.SlotIds.S1, StringComparison.OrdinalIgnoreCase)
                    ? s1Delivered
                    : s2Delivered;
                var isCarried = !string.IsNullOrEmpty(carrySlotId) &&
                                string.Equals(v.SlotId, carrySlotId, StringComparison.OrdinalIgnoreCase);
                ApplyStationWorldVisualState(v, true, isCarried, isDelivered);
            }
        }

        private static void ApplyStationWorldVisualState(StationWorldVisual v, bool isRecognized, bool isCarried, bool isDelivered)
        {
            if (v == null) return;

            var cyan = new Color(0.22f, 0.91f, 1.00f, 0.95f);
            var gold = new Color(1.00f, 0.745f, 0.231f, 1.00f);
            var green = new Color(0.173f, 0.910f, 0.533f, 1.00f);

            Color borderCol;
            Color badgeBg;
            Color badgeFg;
            string badgeLabel;

            if (isDelivered)
            {
                borderCol = green;
                badgeBg = green;
                badgeFg = new Color(0.03f, 0.12f, 0.06f, 1f);
                badgeLabel = "✓ 已送达";
            }
            else if (isCarried)
            {
                borderCol = gold;
                badgeBg = gold;
                badgeFg = new Color(0.10f, 0.07f, 0.01f, 1f);
                badgeLabel = "★ 携载中";
            }
            else if (isRecognized)
            {
                borderCol = new Color(0.38f, 0.70f, 0.95f, 0.92f);
                badgeBg = new Color(0.12f, 0.28f, 0.44f, 0.94f);
                badgeFg = Color.white;
                badgeLabel = "等待接回";
            }
            else
            {
                borderCol = cyan;
                badgeBg = new Color(0.08f, 0.34f, 0.48f, 0.92f);
                badgeFg = new Color(0.82f, 0.96f, 1f, 1f);
                badgeLabel = "待识别";
            }

            if (v.FloorOutline != null) v.FloorOutline.effectColor = borderCol;
            if (v.BeaconOutline != null) v.BeaconOutline.effectColor = borderCol;
            if (v.FloorStateBadgeBg != null) v.FloorStateBadgeBg.color = badgeBg;
            if (v.FloorStateBadgeText != null)
            {
                v.FloorStateBadgeText.text = badgeLabel;
                v.FloorStateBadgeText.color = badgeFg;
            }
            if (v.GuideBeam != null && v.GuideBeam.sharedMaterial != null)
            {
                v.GuideBeam.sharedMaterial.color = new Color(borderCol.r, borderCol.g, borderCol.b, 0.55f);
            }
        }

        private string GetStationRole(string slotId)
        {
            var station = FindStation(slotId);
            if (station != null && !string.IsNullOrEmpty(station.PredictedRole))
                return station.PredictedRole.ToLowerInvariant();
            if (_truthRoles.TryGetValue(slotId, out var truthRole) && !string.IsNullOrEmpty(truthRole))
                return truthRole.ToLowerInvariant();
            return "";
        }

        private static Vector2Int GetDestinationForRole(string role)
        {
            return MazeLayout.GetDestinationForRole(role);
        }
    }

    public sealed class StationRuntimeState
    {
        public string SlotId { get; private set; }
        public Vector2Int Cell { get; internal set; }
        public string ImagePath { get; private set; }
        public byte[] ImageBytes { get; internal set; }
        public string RecognitionId { get; internal set; }
        public string RecognitionSource { get; internal set; }
        public Vector2Int RecognitionCell { get; internal set; }
        public bool HasRecognitionCell { get; internal set; }
        public string PredictedRole { get; internal set; }
        public float Confidence { get; internal set; }
        public bool IsDiscovered { get; internal set; }
        public bool IsRecognized { get; internal set; }
        public bool IsVerified { get; internal set; }
        public string State { get; internal set; }
        public string ImageError { get; internal set; }

        internal StationRuntimeState(string slotId, Vector2Int cell, string imagePath)
        {
            SlotId = slotId;
            Cell = cell;
            ImagePath = imagePath;
            State = ProtocolConstants.SlotStates.Waiting;
        }
    }

    public sealed class StationDiscovery
    {
        public StationRuntimeState Station { get; private set; }
        public byte[] ImageBytes { get; private set; }
        public string Error { get; private set; }
        public string RecognitionId { get { return Station == null ? null : Station.RecognitionId; } }
        public Vector2Int RecognitionCell { get { return Station == null ? Vector2Int.zero : Station.RecognitionCell; } }

        internal StationDiscovery(StationRuntimeState station, byte[] imageBytes, string error)
        {
            Station = station;
            ImageBytes = imageBytes;
            Error = error;
        }
    }

    public sealed class SlotSwitchEvent
    {
        public string PreviousCarrySlot { get; private set; }
        public string NewCarrySlot { get; private set; }
        public Vector2Int Cell { get; private set; }
        public PlannerDecisionDto Decision { get; private set; }

        internal SlotSwitchEvent(string previousCarrySlot, string newCarrySlot,
            Vector2Int cell, PlannerDecisionDto decision)
        {
            PreviousCarrySlot = previousCarrySlot;
            NewCarrySlot = newCarrySlot;
            Cell = cell;
            Decision = decision;
        }
    }

    public sealed class DeliveryValidationEvent
    {
        public string SlotId { get; private set; }
        public Vector2Int Cell { get; private set; }
        public bool Accepted { get; private set; }
        public string Message { get; private set; }

        internal DeliveryValidationEvent(string slotId, Vector2Int cell, bool accepted, string message)
        {
            SlotId = slotId;
            Cell = cell;
            Accepted = accepted;
            Message = message;
        }
    }

    [JsonObject(MemberSerialization.OptIn)]
    internal sealed class EvaluationConfig
    {
        [JsonProperty("_template_only")] public bool? template_only;
        [JsonProperty("_fixture_only")] public bool? fixture_only;
        [JsonProperty("s1")] public EvaluationStationConfig s1;
        [JsonProperty("s2")] public EvaluationStationConfig s2;
    }

    [JsonObject(MemberSerialization.OptIn)]
    internal sealed class EvaluationStationConfig
    {
        [JsonProperty("x")] public int? x;
        [JsonProperty("z")] public int? z;
        [JsonProperty("role")] public string role;
        [JsonProperty("image_path")] public string image_path;
    }
}
