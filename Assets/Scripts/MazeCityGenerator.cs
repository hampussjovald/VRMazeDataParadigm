using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

public enum TileType { Building, Corridor, Turn, Intersection, DeadEnd, Start, Goal }

/// <summary>
/// Builds a city maze for a VR behaviour study. Buildings are walls, roads are paths.
/// The layout comes from a fixed seed, so every participant gets the identical maze.
///
/// Coordinates: 1 Unity unit = 1 metre. Tile (x, z) has its centre at
/// (x * tileSize, 0, z * tileSize) in this object's local space. Keep this object at
/// the world origin with no rotation/scale and world coordinates = maze coordinates.
/// </summary>
[DefaultExecutionOrder(-100)] // build the maze before the logger starts
public class MazeCityGenerator : MonoBehaviour
{
    [Header("Maze layout")]
    [Min(2)] public int width = 8;
    [Min(2)] public int depth = 8;
    [Tooltip("Keep this fixed so every participant gets the identical maze. Report it in your method section.")]
    public int seed = 2026;
    [Tooltip("Chance to remove extra walls, which creates loops and therefore real route choices.")]
    [Range(0f, 0.3f)] public float loopChance = 0.08f;

    [Header("Dimensions (metres)")]
    [Tooltip("Width of one tile. 6 m gives a road plus sidewalks that feels like a narrow city street in VR.")]
    public float tileSize = 6f;
    public Vector2 buildingHeightRange = new Vector2(10f, 30f);
    [Tooltip("How far buildings sit back from the tile edge (the sidewalk).")]
    public float sidewalkInset = 1.2f;
    public float sidewalkHeight = 0.12f;
    [Tooltip("Extra ground around the maze so nothing looks like it is floating in a void.")]
    public int groundMarginTiles = 4;

    [Header("Landmarks (optional)")]
    [Tooltip("Number of distinct landmark buildings placed next to intersections. 0 = none.")]
    [Min(0)] public int landmarkCount = 0;
    public GameObject[] landmarkPrefabs;

    [Header("Optional prefabs (leave empty for plain boxes)")]
    public GameObject[] buildingPrefabs;
    public GameObject streetLightPrefab;

    [Header("Materials (assign these before making a build!)")]
    [Tooltip("If left empty, materials are created at runtime. That works in the Editor, but the shader can be stripped from builds.")]
    public Material roadMaterial;
    public Material sidewalkMaterial;
    public Material[] buildingMaterials;
    public Material landmarkMaterial;
    public Material goalMaterial;

    [Header("Player")]
    [Tooltip("The XR Origin (XR Rig). It is moved to the start tile.")]
    public Transform xrOrigin;

    // ---- Public data for the logger ----
    public int GridWidth => gw;
    public int GridDepth => gd;
    public Vector2Int StartTile { get; private set; }
    public Vector2Int GoalTile { get; private set; }
    public int ShortestPathTiles { get; private set; }
    public float ShortestPathMetres => ShortestPathTiles * tileSize;
    public MazeGoal Goal { get; private set; }

    bool[,] open;          // true = road
    bool[,] landmark;
    TileType[,] types;
    int[,] distFromStart;  // BFS steps from start (-1 = unreachable / building)
    int[,] distToGoal;     // BFS steps to goal
    int gw, gd;
    System.Random rng;
    Transform root;
    readonly List<Material> runtimeBuildingMats = new List<Material>();

    static readonly Vector2Int[] N4 = { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };

    void Awake()
    {
        Generate();
    }

    [ContextMenu("Generate")]
    public void Generate()
    {
        rng = new System.Random(seed);
        gw = width * 2 + 1;
        gd = depth * 2 + 1;
        StartTile = new Vector2Int(1, 1);
        GoalTile = new Vector2Int(gw - 2, gd - 1);

        ClearScene();
        CarveMaze();
        AnalyseLayout();
        PickLandmarks();
        BuildCity();
        PlacePlayer();
    }

    // =====================================================================
    // Maze logic
    // =====================================================================

    void CarveMaze()
    {
        open = new bool[gw, gd];
        var stack = new Stack<Vector2Int>();
        open[StartTile.x, StartTile.y] = true;
        stack.Push(StartTile);

        Vector2Int[] dirs = { new Vector2Int(2, 0), new Vector2Int(-2, 0), new Vector2Int(0, 2), new Vector2Int(0, -2) };

        // Recursive backtracker (depth-first search)
        while (stack.Count > 0)
        {
            Vector2Int cur = stack.Peek();
            var options = new List<Vector2Int>();
            foreach (var d in dirs)
            {
                Vector2Int n = cur + d;
                if (n.x > 0 && n.x < gw - 1 && n.y > 0 && n.y < gd - 1 && !open[n.x, n.y])
                    options.Add(n);
            }

            if (options.Count == 0) { stack.Pop(); continue; }

            Vector2Int next = options[rng.Next(options.Count)];
            Vector2Int between = new Vector2Int((cur.x + next.x) / 2, (cur.y + next.y) / 2);
            open[between.x, between.y] = true;
            open[next.x, next.y] = true;
            stack.Push(next);
        }

        // Extra openings -> loops -> several possible routes
        for (int x = 1; x < gw - 1; x++)
            for (int z = 1; z < gd - 1; z++)
            {
                bool wallBetweenCells = (x % 2 == 1 && z % 2 == 0) || (x % 2 == 0 && z % 2 == 1);
                if (wallBetweenCells && !open[x, z] && rng.NextDouble() < loopChance)
                    open[x, z] = true;
            }

        open[GoalTile.x, GoalTile.y] = true; // exit in the outer wall
    }

    void AnalyseLayout()
    {
        distFromStart = Bfs(StartTile);
        distToGoal = Bfs(GoalTile);
        ShortestPathTiles = distFromStart[GoalTile.x, GoalTile.y];

        types = new TileType[gw, gd];
        for (int x = 0; x < gw; x++)
            for (int z = 0; z < gd; z++)
                types[x, z] = ClassifyTile(x, z);
    }

    TileType ClassifyTile(int x, int z)
    {
        if (!open[x, z]) return TileType.Building;
        if (x == StartTile.x && z == StartTile.y) return TileType.Start;
        if (x == GoalTile.x && z == GoalTile.y) return TileType.Goal;

        bool horizontal = IsOpen(x - 1, z) || IsOpen(x + 1, z);
        bool vertical = IsOpen(x, z - 1) || IsOpen(x, z + 1);
        int n = 0;
        foreach (var d in N4) if (IsOpen(x + d.x, z + d.y)) n++;

        if (n >= 3) return TileType.Intersection;
        if (n <= 1) return TileType.DeadEnd;
        return horizontal && vertical ? TileType.Turn : TileType.Corridor;
    }

    int[,] Bfs(Vector2Int from)
    {
        var d = new int[gw, gd];
        for (int x = 0; x < gw; x++)
            for (int z = 0; z < gd; z++)
                d[x, z] = -1;

        var q = new Queue<Vector2Int>();
        d[from.x, from.y] = 0;
        q.Enqueue(from);
        while (q.Count > 0)
        {
            var c = q.Dequeue();
            foreach (var o in N4)
            {
                var n = c + o;
                if (IsOpen(n.x, n.y) && d[n.x, n.y] < 0)
                {
                    d[n.x, n.y] = d[c.x, c.y] + 1;
                    q.Enqueue(n);
                }
            }
        }
        return d;
    }

    void PickLandmarks()
    {
        landmark = new bool[gw, gd];
        if (landmarkCount <= 0) return;

        // Inner building tiles that touch an intersection
        var candidates = new List<Vector2Int>();
        for (int x = 1; x < gw - 1; x++)
            for (int z = 1; z < gd - 1; z++)
            {
                if (open[x, z]) continue;
                foreach (var d in N4)
                    if (InGrid(x + d.x, z + d.y) && types[x + d.x, z + d.y] == TileType.Intersection)
                    { candidates.Add(new Vector2Int(x, z)); break; }
            }

        // Deterministic shuffle
        for (int i = candidates.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
        }

        for (int i = 0; i < Mathf.Min(landmarkCount, candidates.Count); i++)
            landmark[candidates[i].x, candidates[i].y] = true;
    }

    // =====================================================================
    // Scene building
    // =====================================================================

    void ClearScene()
    {
        Transform old = transform.Find("MazeCity");
        if (old != null)
        {
            if (Application.isPlaying) Destroy(old.gameObject);
            else DestroyImmediate(old.gameObject);
        }
        root = new GameObject("MazeCity").transform;
        root.SetParent(transform, false);
    }

    void BuildCity()
    {
        SetupMaterials();

        // Ground / road
        float m = groundMarginTiles * tileSize;
        var road = GameObject.CreatePrimitive(PrimitiveType.Cube);
        road.name = "Road";
        road.transform.SetParent(root, false);
        road.transform.localScale = new Vector3(gw * tileSize + 2 * m, 0.1f, gd * tileSize + 2 * m);
        road.transform.localPosition = new Vector3((gw - 1) * tileSize * 0.5f, -0.05f, (gd - 1) * tileSize * 0.5f);
        road.GetComponent<Renderer>().sharedMaterial = roadMaterial;
        Tag(road, "Road", AOICategory.Road, new Vector2Int(-1, -1));

        var buildings = new GameObject("Buildings").transform;
        buildings.SetParent(root, false);
        var props = new GameObject("StreetProps").transform;
        props.SetParent(root, false);

        int landmarkIndex = 0, lightIndex = 0;
        for (int x = 0; x < gw; x++)
            for (int z = 0; z < gd; z++)
            {
                if (!open[x, z])
                {
                    CreateBlock(x, z, buildings, ref landmarkIndex);
                }
                else if (streetLightPrefab != null && types[x, z] == TileType.Intersection)
                {
                    var p = Spawn(streetLightPrefab, TilePos(x, z) + new Vector3(tileSize * 0.4f, 0, tileSize * 0.4f), Quaternion.identity, props);
                    Tag(p, $"StreetLight_{++lightIndex}", AOICategory.StreetProp, new Vector2Int(x, z));
                }
            }

        CreateGoal();
        CreateExitBarrier();

        if (Application.isPlaying)
            StaticBatchingUtility.Combine(buildings.gameObject); // fewer draw calls, important on standalone VR
    }

    void CreateBlock(int x, int z, Transform parent, ref int landmarkIndex)
    {
        Vector3 pos = TilePos(x, z);
        var tile = new Vector2Int(x, z);

        // Sidewalk slab
        var walk = GameObject.CreatePrimitive(PrimitiveType.Cube);
        walk.name = $"Sidewalk_{x}_{z}";
        walk.transform.SetParent(parent, false);
        walk.transform.localScale = new Vector3(tileSize, sidewalkHeight, tileSize);
        walk.transform.localPosition = pos + Vector3.up * sidewalkHeight * 0.5f;
        walk.GetComponent<Renderer>().sharedMaterial = sidewalkMaterial;
        Tag(walk, walk.name, AOICategory.Sidewalk, tile);

        float baseY = sidewalkHeight;
        bool isLandmark = landmark[x, z];
        string id = isLandmark ? $"Landmark_{++landmarkIndex}" : $"Building_{x}_{z}";
        AOICategory cat = isLandmark ? AOICategory.Landmark : AOICategory.Building;

        // Prefab version
        GameObject[] pool = isLandmark ? landmarkPrefabs : buildingPrefabs;
        if (pool != null && pool.Length > 0)
        {
            var prefab = pool[rng.Next(pool.Length)];
            var rot = Quaternion.Euler(0, 90 * rng.Next(4), 0);
            var go = Spawn(prefab, pos + Vector3.up * baseY, rot, parent);
            go.name = id;
            EnsureColliders(go);
            Tag(go, id, cat, tile);
            return;
        }

        // Plain box version
        float h = Mathf.Lerp(buildingHeightRange.x, buildingHeightRange.y, (float)rng.NextDouble());
        float w = tileSize - sidewalkInset * 2f;
        if (isLandmark) { h = buildingHeightRange.y * 1.4f; w *= 0.8f; }

        var b = GameObject.CreatePrimitive(isLandmark ? PrimitiveType.Cylinder : PrimitiveType.Cube);
        b.name = id;
        b.transform.SetParent(parent, false);
        // Unity's cylinder is 2 units tall, the cube 1 unit
        float yScale = isLandmark ? h * 0.5f : h;
        b.transform.localScale = new Vector3(w, yScale, w);
        b.transform.localPosition = pos + Vector3.up * (baseY + h * 0.5f);
        b.GetComponent<Renderer>().sharedMaterial = isLandmark
            ? landmarkMaterial
            : runtimeBuildingMats[rng.Next(runtimeBuildingMats.Count)];
        Tag(b, id, cat, tile);
    }

    void CreateGoal()
    {
        Vector3 pos = TilePos(GoalTile.x, GoalTile.y);
        var goal = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        goal.name = "Goal";
        goal.transform.SetParent(root, false);
        goal.transform.localPosition = pos + Vector3.up * 0.02f;
        goal.transform.localScale = new Vector3(tileSize * 0.6f, 0.02f, tileSize * 0.6f);
        goal.GetComponent<Renderer>().sharedMaterial = goalMaterial;

        // Trigger collider: can't be bumped into, but the gaze ray still hits it
        var col = goal.GetComponent<Collider>();
        col.isTrigger = true;

        Tag(goal, "Goal", AOICategory.Goal, GoalTile);
        Goal = goal.AddComponent<MazeGoal>();
    }

    void CreateExitBarrier()
    {
        // Invisible wall just past the exit so nobody walks out of the maze.
        var barrier = new GameObject("ExitBarrier");
        barrier.transform.SetParent(root, false);
        barrier.transform.localPosition = TilePos(GoalTile.x, GoalTile.y) + new Vector3(0, 2.5f, tileSize * 0.5f);
        barrier.layer = 2; // "Ignore Raycast" so gaze passes through it
        var box = barrier.AddComponent<BoxCollider>();
        box.size = new Vector3(tileSize, 5f, 0.5f);
    }

    void PlacePlayer()
    {
        if (xrOrigin == null) return;

        // Face along the first open road
        Vector3 localDir = IsOpen(StartTile.x + 1, StartTile.y) ? Vector3.right : Vector3.forward;

        var cc = xrOrigin.GetComponent<CharacterController>();
        if (cc != null) cc.enabled = false; // otherwise it overrides the teleport
        xrOrigin.position = transform.TransformPoint(TilePos(StartTile.x, StartTile.y));
        xrOrigin.rotation = transform.rotation * Quaternion.LookRotation(localDir);
        if (cc != null) cc.enabled = true;
    }

    // =====================================================================
    // Public helpers used by StudyLogger
    // =====================================================================

    public bool InGrid(int x, int z) => open != null && x >= 0 && z >= 0 && x < gw && z < gd;
    public bool IsOpen(int x, int z) => InGrid(x, z) && open[x, z];
    public TileType GetTileType(Vector2Int t) => InGrid(t.x, t.y) ? types[t.x, t.y] : TileType.Building;
    public int DistanceToGoal(Vector2Int t) => InGrid(t.x, t.y) ? distToGoal[t.x, t.y] : -1;

    /// <summary>True if the tile lies on at least one shortest route from start to goal.</summary>
    public bool IsOnShortestPath(Vector2Int t)
    {
        if (!IsOpen(t.x, t.y)) return false;
        int a = distFromStart[t.x, t.y], b = distToGoal[t.x, t.y];
        return a >= 0 && b >= 0 && a + b == ShortestPathTiles;
    }

    public Vector3 TilePos(int x, int z) => new Vector3(x * tileSize, 0f, z * tileSize);

    public Vector2Int WorldToTile(Vector3 world)
    {
        Vector3 local = transform.InverseTransformPoint(world);
        return new Vector2Int(Mathf.RoundToInt(local.x / tileSize), Mathf.RoundToInt(local.z / tileSize));
    }

    /// <summary>Writes every tile with its type, position and distance info. Used for the analysis.</summary>
    public void WriteLayoutCsv(string path)
    {
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("tile_x,tile_z,centre_x,centre_z,type,is_landmark,on_shortest_path,steps_from_start,steps_to_goal");
        for (int z = 0; z < gd; z++)
            for (int x = 0; x < gw; x++)
            {
                var t = new Vector2Int(x, z);
                sb.Append(x).Append(',').Append(z).Append(',')
                  .Append((x * tileSize).ToString("0.###", c)).Append(',')
                  .Append((z * tileSize).ToString("0.###", c)).Append(',')
                  .Append(types[x, z]).Append(',')
                  .Append(landmark[x, z] ? 1 : 0).Append(',')
                  .Append(IsOnShortestPath(t) ? 1 : 0).Append(',')
                  .Append(distFromStart[x, z]).Append(',')
                  .Append(distToGoal[x, z]).AppendLine();
            }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    // =====================================================================
    // Internal helpers
    // =====================================================================

    static void Tag(GameObject go, string id, AOICategory cat, Vector2Int tile)
    {
        var gt = go.GetComponent<GazeTarget>();
        if (gt == null) gt = go.AddComponent<GazeTarget>();
        gt.targetId = id;
        gt.category = cat;
        gt.tile = tile;
        go.isStatic = true;
    }

    static void EnsureColliders(GameObject go)
    {
        if (go.GetComponentInChildren<Collider>() != null) return;
        foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
            mf.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
    }

    GameObject Spawn(GameObject prefab, Vector3 localPos, Quaternion rot, Transform parent)
    {
        var go = Instantiate(prefab, parent);
        go.transform.localPosition = localPos;
        go.transform.localRotation = rot;
        return go;
    }

    void SetupMaterials()
    {
        if (roadMaterial == null) roadMaterial = NewMat(new Color(0.18f, 0.18f, 0.2f));
        if (sidewalkMaterial == null) sidewalkMaterial = NewMat(new Color(0.55f, 0.55f, 0.55f));
        if (landmarkMaterial == null) landmarkMaterial = NewMat(new Color(0.85f, 0.25f, 0.15f));
        if (goalMaterial == null) goalMaterial = NewMat(new Color(0.2f, 0.9f, 0.3f));

        runtimeBuildingMats.Clear();
        if (buildingMaterials != null)
            foreach (var mat in buildingMaterials)
                if (mat != null) runtimeBuildingMats.Add(mat);

        if (runtimeBuildingMats.Count == 0)
        {
            // Muted, similar colours so no single building pulls attention by colour alone
            Color[] palette =
            {
                new Color(0.45f, 0.47f, 0.52f), new Color(0.60f, 0.57f, 0.52f),
                new Color(0.40f, 0.42f, 0.47f), new Color(0.66f, 0.64f, 0.60f),
                new Color(0.52f, 0.46f, 0.42f)
            };
            foreach (var col in palette) runtimeBuildingMats.Add(NewMat(col));
        }
    }

    static Material NewMat(Color c)
    {
        Shader s = Shader.Find("Universal Render Pipeline/Lit");
        if (s == null) s = Shader.Find("Standard");
        return new Material(s) { color = c };
    }
}
