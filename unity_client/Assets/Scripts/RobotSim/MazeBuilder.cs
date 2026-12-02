using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Ethan.CQSeven.RobotSim
{
    /// <summary>Builds the fixed Unity maze and owns the simulation's observed-map state.</summary>
    [DefaultExecutionOrder(-100)]
    public sealed class MazeBuilder : MonoBehaviour
    {
        [SerializeField] private float wallHeight = 1.0f;
        [SerializeField] private float wallThickness = 0.08f;
        [SerializeField] private Color wallColor = new Color(0.24f, 0.31f, 0.39f, 1f);
        [SerializeField] private Color unexploredColor = new Color(0.08f, 0.13f, 0.20f, 1f);
        [SerializeField] private Color exploredColor = new Color(0.14f, 0.29f, 0.44f, 1f);
        [SerializeField] private Color destinationColor = new Color(1.00f, 0.75f, 0.23f, 1f);
        [SerializeField] private Color secondDestinationColor = new Color(0.17f, 0.91f, 0.53f, 1f);

        private static readonly Color DeepSpaceWallColor = new Color(0.24f, 0.31f, 0.39f, 1f);
        private static readonly Color DeepSpaceUnexploredColor = new Color(0.08f, 0.13f, 0.20f, 1f);
        private static readonly Color DeepSpaceExploredColor = new Color(0.14f, 0.29f, 0.44f, 1f);
        private static readonly Color DeepSpaceDestAColor = new Color(1.00f, 0.75f, 0.23f, 1f);
        private static readonly Color DeepSpaceDestBColor = new Color(0.17f, 0.91f, 0.53f, 1f);

        private readonly byte[,] _seenWalls = new byte[MazeLayout.Height, MazeLayout.Width];
        private readonly byte[,] _knownWalls = new byte[MazeLayout.Height, MazeLayout.Width];
        private readonly bool[,] _visited = new bool[MazeLayout.Height, MazeLayout.Width];
        private readonly bool[,] _reachableFromStart = new bool[MazeLayout.Height, MazeLayout.Width];
        private Renderer[,] _cellRenderers;
        private Transform _geometryRoot;
        private Material _wallMaterial;
        private Material _unexploredMaterial;
        private Material _exploredMaterial;
        private Material _destinationMaterial;
        private Material _secondDestinationMaterial;
        private readonly List<Transform> _destPerspectiveBillboards = new List<Transform>(2);
        private bool _built;

        public int Width { get { return MazeLayout.Width; } }
        public int Height { get { return MazeLayout.Height; } }
        public float CellSize { get { return MazeLayout.CellSize; } }
        public Vector2Int StartCell { get { return MazeLayout.StartCell; } }
        public Vector2Int FirstDestination { get { return MazeLayout.GetDestination(0); } }
        public Vector2Int SecondDestination { get { return MazeLayout.GetDestination(1); } }

        private void Awake()
        {
            MarkVisited(MazeLayout.StartCell);
            BuildMap();
        }

        /// <summary>Cell.x is world +x; Cell.y is world +z. The returned center has y=0.</summary>
        public bool TryCellToWorld(Vector2Int cell, out Vector3 worldPosition)
        {
            if (!IsInBounds(cell))
            {
                worldPosition = Vector3.zero;
                return false;
            }

            worldPosition = new Vector3((cell.x + 0.5f) * CellSize, 0f, (cell.y + 0.5f) * CellSize);
            return true;
        }

        /// <summary>Converts a world x/z position to the containing cell; points outside the map fail.</summary>
        public bool TryWorldToCell(Vector3 worldPosition, out Vector2Int cell)
        {
            var x = Mathf.FloorToInt(worldPosition.x / CellSize);
            var z = Mathf.FloorToInt(worldPosition.z / CellSize);
            cell = new Vector2Int(x, z);
            return IsInBounds(cell);
        }

        public bool IsInBounds(Vector2Int cell)
        {
            return cell.x >= 0 && cell.x < Width && cell.y >= 0 && cell.y < Height;
        }

        /// <summary>
        /// Unity simulation-only truth query. Keep this data inside Unity; never place it in network DTOs.
        /// </summary>
        private bool TryGetActualWalls(Vector2Int cell, out byte wallMask)
        {
            if (!IsInBounds(cell))
            {
                wallMask = 0;
                return false;
            }

            wallMask = MazeLayout.GetWallMask(cell);
            return true;
        }

        internal bool IsPassageOpen(Vector2Int cell, RobotHeading heading)
        {
            var wall = WallDirection.FromHeading(heading);
            int dx;
            int dz;
            if (!IsInBounds(cell) || wall == 0 || !WallDirection.TryGetOffset(wall, out dx, out dz))
                return false;

            var neighbor = new Vector2Int(cell.x + dx, cell.y + dz);
            byte currentMask;
            byte neighborMask;
            if (!IsInBounds(neighbor) || !TryGetActualWalls(cell, out currentMask) ||
                !TryGetActualWalls(neighbor, out neighborMask))
                return false;

            return (currentMask & wall) == 0 && (neighborMask & WallDirection.Opposite(wall)) == 0;
        }

        /// <summary>Marks both sides of a crossed edge as observed, and records whether it has a wall.</summary>
        public bool UpdateObservedEdge(Vector2Int cell, byte direction, bool hasWall)
        {
            var opposite = WallDirection.Opposite(direction);
            int dx;
            int dz;
            if (!IsInBounds(cell) || opposite == 0 || !WallDirection.TryGetOffset(direction, out dx, out dz))
                return false;

            var neighbor = new Vector2Int(cell.x + dx, cell.y + dz);
            var isOuterBoundary = !IsInBounds(neighbor);
            var effectiveHasWall = isOuterBoundary || hasWall;

            ApplyObservedMask(_seenWalls, cell, direction, true);
            ApplyObservedMask(_knownWalls, cell, direction, effectiveHasWall);

            if (!isOuterBoundary)
            {
                ApplyObservedMask(_seenWalls, neighbor, opposite, true);
                ApplyObservedMask(_knownWalls, neighbor, opposite, effectiveHasWall);
            }
            return true;
        }

        public bool TryGetObservedWalls(Vector2Int cell, out byte seenWalls, out byte knownWalls)
        {
            if (!IsInBounds(cell))
            {
                seenWalls = 0;
                knownWalls = 0;
                return false;
            }

            seenWalls = _seenWalls[cell.y, cell.x];
            knownWalls = _knownWalls[cell.y, cell.x];
            return true;
        }

        public ObservedMaskSnapshot GetObservedMaskSnapshot()
        {
            var seen = new byte[Width * Height];
            var known = new byte[Width * Height];
            for (var z = 0; z < Height; z++)
            for (var x = 0; x < Width; x++)
            {
                var index = z * Width + x;
                var s = _seenWalls[z, x];
                var k = _knownWalls[z, x];

                // Outer boundary invariant guard: an observed outer boundary must always be a wall
                if (z == Height - 1 && (s & WallDirection.North) != 0) k |= WallDirection.North;
                if (x == Width - 1 && (s & WallDirection.East) != 0) k |= WallDirection.East;
                if (z == 0 && (s & WallDirection.South) != 0) k |= WallDirection.South;
                if (x == 0 && (s & WallDirection.West) != 0) k |= WallDirection.West;

                seen[index] = s;
                known[index] = k;
            }
            return new ObservedMaskSnapshot(Width, Height, seen, known);
        }

        public bool MarkVisited(Vector2Int cell)
        {
            if (!IsInBounds(cell))
                return false;

            _visited[cell.y, cell.x] = true;
            if (_cellRenderers != null && _cellRenderers[cell.y, cell.x] != null)
                _cellRenderers[cell.y, cell.x].sharedMaterial = _exploredMaterial;
            return true;
        }

        public bool IsVisited(Vector2Int cell)
        {
            return IsInBounds(cell) && _visited[cell.y, cell.x];
        }

        public bool IsReachableFromStart(Vector2Int cell)
        {
            return IsInBounds(cell) && _reachableFromStart[cell.y, cell.x];
        }

        /// <summary>Returns cells the robot actually entered, sorted by x then z for stable API snapshots.</summary>
        public Vector2Int[] CopyVisitedCells()
        {
            var cells = new List<Vector2Int>(Width * Height);
            for (var x = 0; x < Width; x++)
            for (var z = 0; z < Height; z++)
                if (_visited[z, x])
                    cells.Add(new Vector2Int(x, z));
            return cells.ToArray();
        }

        private static void ApplyObservedMask(byte[,] masks, Vector2Int cell, byte direction, bool set)
        {
            if (set)
                masks[cell.y, cell.x] |= direction;
            else
                masks[cell.y, cell.x] &= (byte)~direction;
        }

        private void LateUpdate()
        {
            if (_destPerspectiveBillboards.Count == 0)
                return;

            var cam = Camera.main;
            var isPerspective = cam != null && !cam.orthographic;
            for (var i = 0; i < _destPerspectiveBillboards.Count; i++)
            {
                var bb = _destPerspectiveBillboards[i];
                if (bb == null) continue;
                if (bb.gameObject.activeSelf != isPerspective)
                    bb.gameObject.SetActive(isPerspective);
                if (isPerspective)
                {
                    var fwd = cam.transform.forward;
                    fwd.y = 0f;
                    if (fwd.sqrMagnitude < 0.0001f)
                        fwd = Vector3.forward;
                    bb.rotation = Quaternion.LookRotation(fwd.normalized, Vector3.up);
                }
            }
        }

        private void OnDestroy()
        {
            _destPerspectiveBillboards.Clear();
            if (_geometryRoot != null)
                DestroyRuntimeObject(_geometryRoot.gameObject);
            DestroyRuntimeMaterial(_wallMaterial);
            DestroyRuntimeMaterial(_unexploredMaterial);
            DestroyRuntimeMaterial(_exploredMaterial);
            DestroyRuntimeMaterial(_destinationMaterial);
            DestroyRuntimeMaterial(_secondDestinationMaterial);
        }

        private void BuildMap()
        {
            if (_built)
                return;
            if (!ValidateFixedLayout())
            {
                Debug.LogError("The fixed maze masks failed boundary, symmetry, or connectivity validation.", this);
                enabled = false;
                return;
            }

            CreateMaterials();
            _geometryRoot = new GameObject("GeneratedMaze").transform;
            _geometryRoot.SetParent(transform, false);
            _cellRenderers = new Renderer[Height, Width];

            CreatePrimitive("Floor", PrimitiveType.Cube,
                new Vector3(Width * CellSize * 0.5f, -0.05f, Height * CellSize * 0.5f),
                new Vector3(Width * CellSize, 0.1f, Height * CellSize), _unexploredMaterial, true);

            for (var z = 0; z < Height; z++)
            for (var x = 0; x < Width; x++)
            {
                var cell = new Vector2Int(x, z);
                var tile = CreatePrimitive("Cell_" + x + "_" + z, PrimitiveType.Cube,
                    new Vector3((x + 0.5f) * CellSize, 0.008f, (z + 0.5f) * CellSize),
                    new Vector3(CellSize * 0.94f, 0.016f, CellSize * 0.94f),
                    _visited[z, x] ? _exploredMaterial : _unexploredMaterial, false);
                _cellRenderers[z, x] = tile.GetComponent<Renderer>();

                byte walls;
                TryGetActualWalls(cell, out walls);
                if ((walls & WallDirection.North) != 0)
                    CreateWall("Wall_N_" + x + "_" + z,
                        new Vector3((x + 0.5f) * CellSize, wallHeight * 0.5f, (z + 1f) * CellSize),
                        new Vector3(CellSize, wallHeight, wallThickness));
                if ((walls & WallDirection.East) != 0)
                    CreateWall("Wall_E_" + x + "_" + z,
                        new Vector3((x + 1f) * CellSize, wallHeight * 0.5f, (z + 0.5f) * CellSize),
                        new Vector3(wallThickness, wallHeight, CellSize));
                if (z == 0 && (walls & WallDirection.South) != 0)
                    CreateWall("Wall_S_" + x, new Vector3((x + 0.5f) * CellSize, wallHeight * 0.5f, 0f),
                        new Vector3(CellSize, wallHeight, wallThickness));
                if (x == 0 && (walls & WallDirection.West) != 0)
                    CreateWall("Wall_W_" + z, new Vector3(0f, wallHeight * 0.5f, (z + 0.5f) * CellSize),
                        new Vector3(wallThickness, wallHeight, CellSize));
            }

            var labelFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")
                ?? Resources.GetBuiltinResource<Font>("Arial.ttf")
                ?? Font.CreateDynamicFontFromOSFont("Arial", 22);

            for (var i = 0; i < MazeLayout.DestinationCount; i++)
            {
                var cell = MazeLayout.GetDestination(i);
                var colorMaterial = i == 0 ? _destinationMaterial : _secondDestinationMaterial;
                CreatePrimitive("Destination_" + (i + 1), PrimitiveType.Cube,
                    new Vector3((cell.x + 0.5f) * CellSize, 0.022f, (cell.y + 0.5f) * CellSize),
                    new Vector3(CellSize * 0.68f, 0.025f, CellSize * 0.68f), colorMaterial, false);

                var role = i == 0 ? ProtocolConstants.Roles.QuYuan : ProtocolConstants.Roles.ZhaoJun;
                var destTitle = MazeLayout.GetDestinationDisplayName(role);
                var accent = i == 0 ? DeepSpaceDestAColor : DeepSpaceDestBColor;
                BuildDestinationWorldLabels(cell, destTitle, accent, labelFont);
            }
            Physics.SyncTransforms();
            _built = true;
        }

        private void BuildDestinationWorldLabels(Vector2Int cell, string title, Color accent, Font font)
        {
            if (string.IsNullOrEmpty(title) || _geometryRoot == null)
                return;

            var cx = (cell.x + 0.5f) * CellSize;
            var cz = (cell.y + 0.5f) * CellSize;

            // 1. Flat floor plaque on destination pad
            var floorGo = new GameObject("DestFloorLabel_" + cell.x + "_" + cell.y);
            floorGo.transform.SetParent(_geometryRoot, false);
            floorGo.transform.position = new Vector3(cx, 0.036f, cz);
            floorGo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            floorGo.transform.localScale = Vector3.one * (0.64f * CellSize / 160f);

            var floorCanvas = floorGo.AddComponent<Canvas>();
            floorCanvas.renderMode = RenderMode.WorldSpace;
            floorCanvas.sortingOrder = 3;
            floorGo.GetComponent<RectTransform>().sizeDelta = new Vector2(160f, 44f);

            var floorBgGo = new GameObject("Bg");
            floorBgGo.transform.SetParent(floorGo.transform, false);
            var floorBgRt = floorBgGo.AddComponent<RectTransform>();
            floorBgRt.anchorMin = Vector2.zero;
            floorBgRt.anchorMax = Vector2.one;
            floorBgRt.offsetMin = Vector2.zero;
            floorBgRt.offsetMax = Vector2.zero;
            var floorBgImg = floorBgGo.AddComponent<Image>();
            floorBgImg.color = new Color(0.03f, 0.06f, 0.11f, 0.82f);
            floorBgImg.raycastTarget = false;

            var floorTxtGo = new GameObject("Text");
            floorTxtGo.transform.SetParent(floorBgGo.transform, false);
            var floorTxtRt = floorTxtGo.AddComponent<RectTransform>();
            floorTxtRt.anchorMin = Vector2.zero;
            floorTxtRt.anchorMax = Vector2.one;
            floorTxtRt.offsetMin = Vector2.zero;
            floorTxtRt.offsetMax = Vector2.zero;
            var floorTxt = floorTxtGo.AddComponent<Text>();
            floorTxt.font = font;
            floorTxt.text = title;
            floorTxt.fontSize = 21;
            floorTxt.fontStyle = FontStyle.Bold;
            floorTxt.alignment = TextAnchor.MiddleCenter;
            floorTxt.color = accent;
            floorTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
            floorTxt.verticalOverflow = VerticalWrapMode.Overflow;
            floorTxt.raycastTarget = false;

            // 2. Perspective signpost above walls when viewing in 3D Follow / FirstPerson
            var bbGo = new GameObject("DestPerspectiveSign_" + cell.x + "_" + cell.y);
            bbGo.transform.SetParent(_geometryRoot, false);
            bbGo.transform.position = new Vector3(cx, 1.18f, cz);
            bbGo.transform.localScale = Vector3.one * 0.0028f;

            var bbCanvas = bbGo.AddComponent<Canvas>();
            bbCanvas.renderMode = RenderMode.WorldSpace;
            bbCanvas.sortingOrder = 5;
            bbGo.GetComponent<RectTransform>().sizeDelta = new Vector2(174f, 44f);

            var bbBgGo = new GameObject("SignBg");
            bbBgGo.transform.SetParent(bbGo.transform, false);
            var bbBgRt = bbBgGo.AddComponent<RectTransform>();
            bbBgRt.anchorMin = Vector2.zero;
            bbBgRt.anchorMax = Vector2.one;
            bbBgRt.offsetMin = Vector2.zero;
            bbBgRt.offsetMax = Vector2.zero;
            var bbBgImg = bbBgGo.AddComponent<Image>();
            bbBgImg.color = new Color(0.04f, 0.07f, 0.13f, 0.90f);
            bbBgImg.raycastTarget = false;
            var bbOutline = bbBgGo.AddComponent<Outline>();
            bbOutline.effectColor = accent;
            bbOutline.effectDistance = new Vector2(2.5f, -2.5f);

            var bbTxtGo = new GameObject("Text");
            bbTxtGo.transform.SetParent(bbBgGo.transform, false);
            var bbTxtRt = bbTxtGo.AddComponent<RectTransform>();
            bbTxtRt.anchorMin = Vector2.zero;
            bbTxtRt.anchorMax = Vector2.one;
            bbTxtRt.offsetMin = Vector2.zero;
            bbTxtRt.offsetMax = Vector2.zero;
            var bbTxt = bbTxtGo.AddComponent<Text>();
            bbTxt.font = font;
            bbTxt.text = "⚑ " + title;
            bbTxt.fontSize = 21;
            bbTxt.fontStyle = FontStyle.Bold;
            bbTxt.alignment = TextAnchor.MiddleCenter;
            bbTxt.color = accent;
            bbTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
            bbTxt.verticalOverflow = VerticalWrapMode.Overflow;
            bbTxt.raycastTarget = false;

            bbGo.SetActive(false);
            _destPerspectiveBillboards.Add(bbGo.transform);
        }

        private GameObject CreateWall(string objectName, Vector3 position, Vector3 scale)
        {
            return CreatePrimitive(objectName, PrimitiveType.Cube, position, scale, _wallMaterial, true);
        }

        private GameObject CreatePrimitive(string objectName, PrimitiveType type, Vector3 position,
            Vector3 scale, Material material, bool keepCollider)
        {
            var instance = GameObject.CreatePrimitive(type);
            instance.name = objectName;
            instance.transform.SetParent(_geometryRoot, false);
            instance.transform.position = position;
            instance.transform.localScale = scale;
            var renderer = instance.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            if (!keepCollider)
            {
                var collider = instance.GetComponent<Collider>();
                if (collider != null)
                    Destroy(collider);
            }
            return instance;
        }

        private void CreateMaterials()
        {
            // Enforce unified deep-space digital twin contrast without modifying Main.unity
            wallColor = DeepSpaceWallColor;
            unexploredColor = DeepSpaceUnexploredColor;
            exploredColor = DeepSpaceExploredColor;
            destinationColor = DeepSpaceDestAColor;
            secondDestinationColor = DeepSpaceDestBColor;

            _wallMaterial = NewMaterial("Maze_Wall", wallColor, 0.28f, false);
            _unexploredMaterial = NewMaterial("Maze_Unexplored", unexploredColor, 0.12f, false);
            _exploredMaterial = NewMaterial("Maze_Explored", exploredColor, 0.22f, false);
            _destinationMaterial = NewMaterial("Maze_Destination_A", destinationColor, 0.45f, true);
            _secondDestinationMaterial = NewMaterial("Maze_Destination_B", secondDestinationColor, 0.45f, true);
        }

        private static Material NewMaterial(string materialName, Color color, float smoothness, bool emissive)
        {
            var shader = Shader.Find("Standard");
            if (shader == null)
                shader = Shader.Find("Unlit/Color");
            var material = new Material(shader) { name = materialName, color = color };
            if (material.HasProperty("_Glossiness"))
                material.SetFloat("_Glossiness", smoothness);
            if (emissive && material.HasProperty("_EmissionColor"))
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", color * 0.32f);
            }
            return material;
        }

        private void DestroyRuntimeMaterial(Material material)
        {
            if (material == null)
                return;
            if (Application.isPlaying)
                Destroy(material);
            else
                DestroyImmediate(material);
        }

        private static void DestroyRuntimeObject(GameObject instance)
        {
            if (instance == null)
                return;
            if (Application.isPlaying)
                Destroy(instance);
            else
                DestroyImmediate(instance);
        }

        private bool ValidateFixedLayout()
        {
            // Verify boundary closure and symmetric shared walls across all 256 cells
            // (competition mazes such as 2022 Tohoku Freshman contain sealed filler cells).
            for (var z = 0; z < Height; z++)
            for (var x = 0; x < Width; x++)
            {
                var cell = new Vector2Int(x, z);
                byte mask;
                TryGetActualWalls(cell, out mask);
                for (var bit = WallDirection.North; bit <= WallDirection.West; bit <<= 1)
                {
                    int dx;
                    int dz;
                    WallDirection.TryGetOffset(bit, out dx, out dz);
                    var neighbor = new Vector2Int(cell.x + dx, cell.y + dz);
                    if (!IsInBounds(neighbor))
                    {
                        if ((mask & bit) == 0)
                            return false;
                        continue;
                    }

                    byte neighborMask;
                    TryGetActualWalls(neighbor, out neighborMask);
                    var neighborWall = WallDirection.Opposite(bit);
                    if (((mask & bit) != 0) != ((neighborMask & neighborWall) != 0))
                        return false;
                }
            }

            System.Array.Clear(_reachableFromStart, 0, _reachableFromStart.Length);
            var queue = new Queue<Vector2Int>();
            var start = MazeLayout.StartCell;
            queue.Enqueue(start);
            _reachableFromStart[start.y, start.x] = true;

            while (queue.Count > 0)
            {
                var cell = queue.Dequeue();
                byte mask;
                TryGetActualWalls(cell, out mask);
                for (var bit = WallDirection.North; bit <= WallDirection.West; bit <<= 1)
                {
                    if ((mask & bit) != 0)
                        continue;
                    int dx;
                    int dz;
                    WallDirection.TryGetOffset(bit, out dx, out dz);
                    var neighbor = new Vector2Int(cell.x + dx, cell.y + dz);
                    if (IsInBounds(neighbor) && !_reachableFromStart[neighbor.y, neighbor.x])
                    {
                        _reachableFromStart[neighbor.y, neighbor.x] = true;
                        queue.Enqueue(neighbor);
                    }
                }
            }

            for (var i = 0; i < MazeLayout.DestinationCount; i++)
            {
                var dest = MazeLayout.GetDestination(i);
                if (!IsReachableFromStart(dest))
                    return false;
            }
            return true;
        }
    }
}
