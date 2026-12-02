using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Ethan.CQSeven.RobotSim
{
    public enum TrajectoryLayerMode
    {
        All,
        ExploreOnly,
        OptimalOnly
    }

    /// <summary>
    /// Renders three-act dual-layer trajectories with interactive layer switching (Key T / TopBar):
    /// - Exploration Layer (Act 1 live path + Act 2 RL exploration mesh): retained permanently as cyan backdrop.
    /// - Optimal Layer (Act 3 high-contrast amber-gold route): overlaid at y = 0.09f, width = 0.11f.
    /// </summary>
    public sealed class TrajectoryVisualizer : MonoBehaviour
    {
        [SerializeField] private PlannerTaskDriver driver;
        [SerializeField] private MazeBuilder maze;

        [Header("Act 1 Visuals")]
        [SerializeField] private Color actualPathColor = new Color(0.22f, 0.91f, 1f, 0.92f);
        [SerializeField] private Color previewPathColor = new Color(0.75f, 0.92f, 1f, 0.38f);
        [SerializeField] private float actualPathWidth = 0.038f;
        [SerializeField] private float previewPathWidth = 0.02f;
        [SerializeField] private float actualPathHeight = 0.04f;
        [SerializeField] private float previewPathHeight = 0.045f;

        [Header("Act 2 RL Visuals")]
        [SerializeField] private Color rlPathColor = new Color(0.22f, 0.91f, 1f, 0.45f);
        [SerializeField] private float rlPathWidth = 0.018f;
        [SerializeField] private float rlBaseHeight = 0.05f;

        [Header("Act 3 Optimal Visuals")]
        [SerializeField] private Color optimalPathColor = new Color(1f, 0.78f, 0.27f, 1f);
        [SerializeField] private float optimalPathWidth = 0.11f;
        [SerializeField] private float optimalPathHeight = 0.09f;

        private static readonly Color ExploreDimmedBackdropColor = new Color(0.22f, 0.91f, 1f, 0.30f);
        private static readonly Color ExploreBrightFocusColor = new Color(0.22f, 0.91f, 1f, 0.85f);
        private static readonly Color AmberGoldOptimalColor = new Color(1f, 0.78f, 0.27f, 1f);

        private Transform _visualRoot;
        private Transform _rlContainer;
        private LineRenderer _actualPathLine;
        private LineRenderer _previewPathLine;
        private LineRenderer _optimalPathLine;
        private Material _actualPathMaterial;
        private Material _previewPathMaterial;
        private Material _rlPathMaterial;
        private Material _exploreDimmedMaterial;
        private Material _exploreBrightMaterial;
        private Material _optimalPathMaterial;
        private readonly List<LineRenderer> _rlLines = new List<LineRenderer>();

        private TrajectoryLayerMode _layerMode = TrajectoryLayerMode.All;
        private bool _hasActualPath;
        private bool _hasPreviewPath;
        private bool _hasOptimalPath;
        private bool _subscribed;

        public TrajectoryLayerMode CurrentLayerMode => _layerMode;
        public event Action<TrajectoryLayerMode> LayerModeChanged;

        private void Awake()
        {
            if (driver == null)
                driver = FindFirstObjectByType<PlannerTaskDriver>();
            if (maze == null)
                maze = FindFirstObjectByType<MazeBuilder>();
            InitializeVisuals();
        }

        private void Start()
        {
            Subscribe();
        }

        private void OnEnable()
        {
            Subscribe();
        }

        private void OnDisable()
        {
            Unsubscribe();
        }

        private void OnDestroy()
        {
            Unsubscribe();
            if (_visualRoot != null)
                DestroyRuntimeObject(_visualRoot.gameObject);
            DestroyRuntimeMaterial(_actualPathMaterial);
            DestroyRuntimeMaterial(_previewPathMaterial);
            DestroyRuntimeMaterial(_rlPathMaterial);
            DestroyRuntimeMaterial(_exploreDimmedMaterial);
            DestroyRuntimeMaterial(_exploreBrightMaterial);
            DestroyRuntimeMaterial(_optimalPathMaterial);
        }

        public void SetLayerMode(TrajectoryLayerMode mode)
        {
            _layerMode = mode;
            ApplyLayerVisibilityAndMaterials();
            LayerModeChanged?.Invoke(_layerMode);
        }

        public TrajectoryLayerMode CycleLayerMode()
        {
            TrajectoryLayerMode next;
            switch (_layerMode)
            {
                case TrajectoryLayerMode.All:
                    next = TrajectoryLayerMode.ExploreOnly;
                    break;
                case TrajectoryLayerMode.ExploreOnly:
                    next = TrajectoryLayerMode.OptimalOnly;
                    break;
                default:
                    next = TrajectoryLayerMode.All;
                    break;
            }
            SetLayerMode(next);
            return _layerMode;
        }

        public static string FormatLayerButtonLabel(TrajectoryLayerMode mode)
        {
            switch (mode)
            {
                case TrajectoryLayerMode.ExploreOnly:
                    return "图层: 仅探索网 [T]";
                case TrajectoryLayerMode.OptimalOnly:
                    return "图层: 仅最优线 [T]";
                default:
                    return "图层: 全部叠加 [T]";
            }
        }

        private void Subscribe()
        {
            if (_subscribed || driver == null)
                return;

            driver.ActualPathChanged += OnActualPathChanged;
            driver.PlannerTrajectoryPreviewChanged += OnPreviewChanged;
            _subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!_subscribed || driver == null)
                return;

            driver.ActualPathChanged -= OnActualPathChanged;
            driver.PlannerTrajectoryPreviewChanged -= OnPreviewChanged;
            _subscribed = false;
        }

        private void InitializeVisuals()
        {
            if (_visualRoot != null)
                return;

            optimalPathColor = AmberGoldOptimalColor;
            optimalPathWidth = 0.11f;
            optimalPathHeight = 0.09f;

            _visualRoot = new GameObject("TrajectoryVisualizerRoot").transform;
            _visualRoot.SetParent(transform, false);

            _actualPathMaterial = CreateMaterial("ActualPath_Mat", actualPathColor);
            _previewPathMaterial = CreateMaterial("PreviewPath_Mat", previewPathColor);
            _rlPathMaterial = CreateMaterial("RLPath_Mat", rlPathColor);
            _exploreDimmedMaterial = CreateMaterial("Explore_Dimmed_Mat", ExploreDimmedBackdropColor);
            _exploreBrightMaterial = CreateMaterial("Explore_Bright_Mat", ExploreBrightFocusColor);
            _optimalPathMaterial = CreateMaterial("OptimalPath_Mat", AmberGoldOptimalColor);

            _actualPathLine = CreateLine("ActualPathLine", _visualRoot, _actualPathMaterial, actualPathWidth);
            _previewPathLine = CreateLine("PreviewPathLine", _visualRoot, _previewPathMaterial, previewPathWidth);
            _optimalPathLine = CreateLine("OptimalPathLine", _visualRoot, _optimalPathMaterial, optimalPathWidth);

            var rlObj = new GameObject("RL_ExplorationContainer");
            rlObj.transform.SetParent(_visualRoot, false);
            _rlContainer = rlObj.transform;
        }

        private void OnActualPathChanged(RobotPose[] poses)
        {
            if (_actualPathLine == null || poses == null || poses.Length == 0 || maze == null)
                return;

            _actualPathLine.positionCount = poses.Length;
            for (var i = 0; i < poses.Length; i++)
            {
                Vector3 worldCenter;
                maze.TryCellToWorld(poses[i].Cell, out worldCenter);
                worldCenter.y = actualPathHeight;
                _actualPathLine.SetPosition(i, worldCenter);
            }
            _hasActualPath = poses.Length > 1;
            ApplyLayerVisibilityAndMaterials();
        }

        private void OnPreviewChanged(TrajectoryDto trajectory)
        {
            if (_previewPathLine == null)
                return;

            if (trajectory == null || trajectory.poses == null || trajectory.poses.Count <= 1 || maze == null)
            {
                _hasPreviewPath = false;
                _previewPathLine.enabled = false;
                return;
            }

            _previewPathLine.positionCount = trajectory.poses.Count;
            for (var i = 0; i < trajectory.poses.Count; i++)
            {
                var p = trajectory.poses[i];
                Vector3 worldCenter;
                maze.TryCellToWorld(new Vector2Int(p.x, p.z), out worldCenter);
                worldCenter.y = previewPathHeight;
                _previewPathLine.SetPosition(i, worldCenter);
            }
            _hasPreviewPath = true;
            ApplyLayerVisibilityAndMaterials();
        }

        /// <summary>
        /// Act 2: Dynamically grows all RL exploration episodes into an intertwined cyan mesh while keeping Act 1 path.
        /// </summary>
        public IEnumerator PlayRlTrajectories(PlanSummaryResponseDto summary,
            Action<int, int, int, int> onEpisodeProgress)
        {
            if (summary == null || summary.explored_trajectories == null || summary.explored_trajectories.Count == 0)
                yield break;

            _hasPreviewPath = false;
            if (_previewPathLine != null)
                _previewPathLine.enabled = false;

            ClearRlLines();

            var trajectories = summary.explored_trajectories;
            var episodeSteps = summary.episode_steps;
            var total = trajectories.Count;
            var bestSteps = int.MaxValue;

            for (var k = 0; k < total; k++)
            {
                var traj = trajectories[k];
                var curSteps = (episodeSteps != null && k < episodeSteps.Count) ? episodeSteps[k] : traj.Length;
                if (curSteps < bestSteps)
                    bestSteps = curSteps;

                onEpisodeProgress?.Invoke(k + 1, total, curSteps, bestSteps);

                if (traj.Length > 1 && maze != null)
                {
                    var yOffset = rlBaseHeight + (k % 25) * 0.0012f;
                    var activeMat = _layerMode == TrajectoryLayerMode.ExploreOnly ? _exploreBrightMaterial : _rlPathMaterial;
                    var showExplore = _layerMode != TrajectoryLayerMode.OptimalOnly;
                    var line = CreateLine("RL_Episode_" + (k + 1), _rlContainer, activeMat, rlPathWidth);
                    _rlLines.Add(line);

                    line.positionCount = traj.Length;
                    var worldPoints = new Vector3[traj.Length];
                    for (var i = 0; i < traj.Length; i++)
                    {
                        Vector3 worldCenter;
                        maze.TryCellToWorld(new Vector2Int(traj[i][0], traj[i][1]), out worldCenter);
                        worldCenter.y = yOffset;
                        worldPoints[i] = worldCenter;
                    }

                    var stepBatch = Mathf.Max(1, traj.Length / 6);
                    for (var step = stepBatch; step <= traj.Length; step += stepBatch)
                    {
                        line.positionCount = step;
                        for (var p = 0; p < step; p++)
                            line.SetPosition(p, worldPoints[p]);
                        line.enabled = showExplore;
                        yield return new WaitForSeconds(0.015f);
                    }

                    line.positionCount = traj.Length;
                    line.SetPositions(worldPoints);
                    line.enabled = showExplore;
                }

                yield return new WaitForSeconds(0.02f);
            }

            ApplyLayerVisibilityAndMaterials();
        }

        /// <summary>
        /// Act 3 & Completed: Preserves both Act 1 live trajectory and Act 2 RL mesh as a cyan backdrop,
        /// and overlays the high-contrast amber-gold optimal route at y = 0.09f.
        /// </summary>
        public void ShowOptimalPath(int[][] optimalPath)
        {
            _hasPreviewPath = false;
            if (_previewPathLine != null)
                _previewPathLine.enabled = false;

            if (_optimalPathLine == null || optimalPath == null || optimalPath.Length <= 1 || maze == null)
            {
                _hasOptimalPath = false;
                ApplyLayerVisibilityAndMaterials();
                return;
            }

            _optimalPathLine.startWidth = optimalPathWidth;
            _optimalPathLine.endWidth = optimalPathWidth;
            _optimalPathLine.positionCount = optimalPath.Length;
            for (var i = 0; i < optimalPath.Length; i++)
            {
                Vector3 worldCenter;
                maze.TryCellToWorld(new Vector2Int(optimalPath[i][0], optimalPath[i][1]), out worldCenter);
                worldCenter.y = optimalPathHeight;
                _optimalPathLine.SetPosition(i, worldCenter);
            }
            _hasOptimalPath = true;
            ApplyLayerVisibilityAndMaterials();
        }

        public void ClearRlLines()
        {
            for (var i = 0; i < _rlLines.Count; i++)
            {
                if (_rlLines[i] != null)
                    DestroyRuntimeObject(_rlLines[i].gameObject);
            }
            _rlLines.Clear();
            _hasOptimalPath = false;
            if (_optimalPathLine != null)
                _optimalPathLine.enabled = false;
        }

        private void ApplyLayerVisibilityAndMaterials()
        {
            var showExplore = _layerMode == TrajectoryLayerMode.All || _layerMode == TrajectoryLayerMode.ExploreOnly;
            var showOptimal = _layerMode == TrajectoryLayerMode.All || _layerMode == TrajectoryLayerMode.OptimalOnly;

            // Choose exploration material:
            // - ExploreOnly: always bright 0.85f cyan
            // - All with Optimal overlay present: dimmed 0.30f cyan backdrop so golden route stands out
            // - All during Act 1 / Act 2 (before Optimal exists): original live / RL cyan materials
            Material actualMat;
            Material rlMat;
            if (_layerMode == TrajectoryLayerMode.ExploreOnly)
            {
                actualMat = _exploreBrightMaterial;
                rlMat = _exploreBrightMaterial;
            }
            else if (_hasOptimalPath)
            {
                actualMat = _exploreDimmedMaterial;
                rlMat = _exploreDimmedMaterial;
            }
            else
            {
                actualMat = _actualPathMaterial;
                rlMat = _rlPathMaterial;
            }

            if (_actualPathLine != null)
            {
                if (actualMat != null)
                    _actualPathLine.sharedMaterial = actualMat;
                _actualPathLine.enabled = _hasActualPath && showExplore;
            }

            if (_previewPathLine != null)
            {
                _previewPathLine.enabled = _hasPreviewPath && !_hasOptimalPath && showExplore;
            }

            for (var i = 0; i < _rlLines.Count; i++)
            {
                var rlLine = _rlLines[i];
                if (rlLine == null) continue;
                if (rlMat != null)
                    rlLine.sharedMaterial = rlMat;
                rlLine.enabled = showExplore;
            }

            if (_optimalPathLine != null)
            {
                if (_optimalPathMaterial != null)
                    _optimalPathLine.sharedMaterial = _optimalPathMaterial;
                _optimalPathLine.enabled = _hasOptimalPath && showOptimal;
            }
        }

        private static LineRenderer CreateLine(string name, Transform parent, Material mat, float width)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.sharedMaterial = mat;
            line.startWidth = width;
            line.endWidth = width;
            line.numCapVertices = 4;
            line.numCornerVertices = 4;
            line.enabled = false;
            return line;
        }

        private static Material CreateMaterial(string name, Color color)
        {
            var shader = Shader.Find("Sprites/Default");
            if (shader == null)
                shader = Shader.Find("Unlit/Color");
            if (shader == null)
                shader = Shader.Find("Standard");
            return new Material(shader) { name = name, color = color };
        }

        private static void DestroyRuntimeObject(GameObject obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        private static void DestroyRuntimeMaterial(Material mat)
        {
            if (mat == null) return;
            if (Application.isPlaying) Destroy(mat);
            else DestroyImmediate(mat);
        }
    }
}
