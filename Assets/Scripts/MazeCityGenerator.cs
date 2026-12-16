using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

public enum TileType { Building, Corridor, Turn, Intersection, DeadEnd, Start, Goal }
public enum CollectiblePlacement { DeadEnds, SpreadOut, Manual }

/// <summary>
/// Builds a city maze for a VR behaviour study. Buildings are walls, roads are paths.
/// The layout comes from a fixed seed, so every participant gets the identical maze.
/// Optional collectibles must all be picked up before the exit unlocks.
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

    [Header("Collectibles")]
    [Tooltip("How many objectives must be collected before the exit unlocks. 0 = none.")]
    [Min(0)] public int collectibleCount = 4;
    [Tooltip("DeadEnds: in dead ends, spread out (forces exploration). SpreadOut: any road tile, spread out. Manual: the tiles listed below.")]
    public CollectiblePlacement collectiblePlacement = CollectiblePlacement.DeadEnds;
    [Tooltip("Only for Manual placement: road tiles (x, z). Use 'Print Tile Map' to see which tiles are road.")]
    public List<Vector2Int> manualCollectibleTiles = new List<Vector2Int>();
    public float collectibleHeight = 1.3f;
    public float collectibleSize = 0.6f;
    [Tooltip("Spin and bob. Movement attracts the eye, so keep this the same for every participant.")]
    public bool animateCollectibles = true;
    public GameObject collectiblePrefab;
    public AudioClip collectSound;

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
    public Material goalLockedMaterial;
    public Material collectibleMaterial;

    [Header("Player")]
    [Tooltip("The XR Origin (XR Rig). It is moved to the start tile.")]
    public Transform xrOrigin;

    // ---- Public data for the logger ----
    public int GridWidth => gw;
    public int GridDepth => gd;
    public Vector2Int StartTile { get; private set; }
    public Vector2Int GoalTile { get; private set; }
    /// <summary>Shortest route from start straight to the exit (tiles).</summary>
    public int ShortestPathTiles { get; private set; }
    public float ShortestPathMetres => ShortestPathTiles * tileSize;
    /// <summary>Shortest route start -> all collectibles (best order) -> exit (tiles).</summary>
    public int OptimalRouteTiles { get; private set; }
    public float OptimalRouteMetres => OptimalRouteTiles * tileSize;
    /// <summary>False if there were too many collectibles to test every order (then it is a good approximation).</summary>
    public bool OptimalRouteExact { get; private set; }
    public MazeGoal Goal { get; private set; }
    public IReadOnlyList<MazeCollectible> Collectibles => collectibles;
    public IReadOnlyList<Vector2Int> CollectibleTiles => collectibleTiles;
    public int CollectibleTotal => collectibles.Count;
    public int CollectedCount { get { int n = 0; foreach (var c in collectibles) if (c.collected) n++; return n; } }
    public bool AllCollected => CollectedCount == collectibles.Count;

    bool[,] open;          // true = road
    bool[,] landmark;
    TileType[,] types;
    int[,] distFromStart;  // BFS steps from start (-1 = unreachable / building)
    int[,] distToGoal;     // BFS steps to goal
    int gw, gd;
    System.Random rng;
    bool quiet; // suppresses warnings during the seed search
    Transform root;
    readonly List<Material> runtimeBuildingMats = new List<Material>();
    readonly List<Vector2Int> collectibleTiles = new List<Vector2Int>();
    readonly List<int[,]> collectibleDist = new List<int[,]>();
    readonly List<MazeCollectible> collectibles = new List<MazeCollectible>();

    static readonly Vector2Int[] N4 = { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };

    [Header("Startup")]
    [Tooltip("Build the maze when Play starts. ConditionSession turns this off and builds the mazes itself.")]
    public bool generateOnAwake = true;

    [Header("Seed search (right-click the component > Find Matched Seeds)")]
    public int seedSearchStart = 1;
    public int seedSearchCount = 3000;

    void Awake()
    {
        if (generateOnAwake) Generate();
    }

    /// <summary>Builds the maze for the given seed (used by ConditionSession).</summary>
    public void Generate(int newSeed)
    {
        seed = newSeed;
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
        PickCollectibleTiles();
        ComputeOptimalRoute();
        BuildCity();
        PlacePlayer();

        Debug.Log($"Maze seed {seed}: direct route {ShortestPathMetres:0} m, " +
                  $"route via {collectibleTiles.Count} collectible(s) {OptimalRouteMetres:0} m" +
                  (OptimalRouteExact ? "" : " (approximate)"));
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
    // Collectibles: placement and optimal route
    // =====================================================================

    void PickCollectibleTiles()
    {
        collectibleTiles.Clear();
        collectibleDist.Clear();

        if (collectiblePlacement == CollectiblePlacement.Manual)
        {
            foreach (var t in manualCollectibleTiles)
            {
                if (!IsOpen(t.x, t.y) || t == StartTile || t == GoalTile || collectibleTiles.Contains(t))
                {
                    if (!quiet) Debug.LogWarning($"Collectible tile ({t.x}, {t.y}) is not a free road tile and was skipped. Use 'Print Tile Map'.");
                    continue;
                }
                collectibleTiles.Add(t);
            }
        }
        else if (collectibleCount > 0)
        {
            var preferred = new List<Vector2Int>();
            var backup = new List<Vector2Int>();
            for (int x = 0; x < gw; x++)
                for (int z = 0; z < gd; z++)
                {
                    TileType t = types[x, z];
                    if (t == TileType.Building || t == TileType.Start || t == TileType.Goal) continue;
                    bool wanted = collectiblePlacement == CollectiblePlacement.SpreadOut || t == TileType.DeadEnd;
                    (wanted ? preferred : backup).Add(new Vector2Int(x, z));
                }

            SelectSpread(preferred, collectibleCount);
            if (collectibleTiles.Count < collectibleCount)
            {
                if (!quiet) Debug.LogWarning($"Only {collectibleTiles.Count} dead ends available; the rest go on other road tiles.");
                SelectSpread(backup, collectibleCount - collectibleTiles.Count);
            }
        }

        foreach (var t in collectibleTiles) collectibleDist.Add(Bfs(t));
    }

    /// <summary>
    /// Farthest-point selection: each new collectible goes on the candidate tile that is
    /// furthest (walking distance) from the start and from the collectibles already placed.
    /// </summary>
    void SelectSpread(List<Vector2Int> candidates, int needed)
    {
        var maps = new List<int[,]> { distFromStart };
        foreach (var t in collectibleTiles) maps.Add(Bfs(t));
        var pool = new List<Vector2Int>(candidates);

        while (needed > 0 && pool.Count > 0)
        {
            int bestScore = -1;
            var best = new List<int>();
            for (int i = 0; i < pool.Count; i++)
            {
                int s = int.MaxValue;
                foreach (var m in maps) s = Mathf.Min(s, m[pool[i].x, pool[i].y]);
                if (s > bestScore) { bestScore = s; best.Clear(); best.Add(i); }
                else if (s == bestScore) best.Add(i);
            }

            int pick = best[rng.Next(best.Count)];
            Vector2Int tile = pool[pick];
            pool.RemoveAt(pick);
            collectibleTiles.Add(tile);
            maps.Add(Bfs(tile));
            needed--;
        }
    }

    void ComputeOptimalRoute()
    {
        int k = collectibleTiles.Count;
        OptimalRouteExact = true;
        if (k == 0) { OptimalRouteTiles = ShortestPathTiles; return; }

        var fromStart = new int[k];
        var toGoal = new int[k];
        var between = new int[k, k];
        for (int i = 0; i < k; i++)
        {
            fromStart[i] = distFromStart[collectibleTiles[i].x, collectibleTiles[i].y];
            toGoal[i] = distToGoal[collectibleTiles[i].x, collectibleTiles[i].y];
            for (int j = 0; j < k; j++)
                between[i, j] = collectibleDist[i][collectibleTiles[j].x, collectibleTiles[j].y];
        }

        int best = int.MaxValue;

        if (k <= 9)
        {
            // Try every order (9! = 362 880 at most, with pruning it is fast)
            int full = (1 << k) - 1;
            void Search(int cur, int visited, int length)
            {
                if (length >= best) return;
                if (visited == full) { best = Mathf.Min(best, length + toGoal[cur]); return; }
                for (int j = 0; j < k; j++)
                    if ((visited & (1 << j)) == 0)
                        Search(j, visited | (1 << j), length + between[cur, j]);
            }
            for (int i = 0; i < k; i++) Search(i, 1 << i, fromStart[i]);
        }
        else
        {
            // Too many to test every order: always go to the nearest remaining collectible
            OptimalRouteExact = false;
            var done = new bool[k];
            int cur = -1, length = 0;
            for (int step = 0; step < k; step++)
            {
                int next = -1, nd = int.MaxValue;
                for (int j = 0; j < k; j++)
                {
                    if (done[j]) continue;
                    int d = cur < 0 ? fromStart[j] : between[cur, j];
                    if (d < nd) { nd = d; next = j; }
                }
                done[next] = true; length += nd; cur = next;
            }
            best = length + toGoal[cur];
        }

        OptimalRouteTiles = best;
    }

    // =====================================================================
    // Scene building
    // =====================================================================

    void ClearScene()
    {
        collectibles.Clear();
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

        CreateCollectibles();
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

    void CreateCollectibles()
    {
        if (collectibleTiles.Count == 0) return;
        var parent = new GameObject("Collectibles").transform;
        parent.SetParent(root, false);

        for (int i = 0; i < collectibleTiles.Count; i++)
        {
            Vector2Int t = collectibleTiles[i];
            string id = $"Collectible_{i + 1}";

            // Pivot object: spins around the vertical axis, holds the trigger collider and the ids
            var pivot = new GameObject(id);
            pivot.transform.SetParent(parent, false);
            pivot.transform.localPosition = TilePos(t.x, t.y) + Vector3.up * collectibleHeight;

            if (collectiblePrefab != null)
            {
                var vis = Instantiate(collectiblePrefab, pivot.transform);
                vis.transform.localPosition = Vector3.zero;
                foreach (var c in vis.GetComponentsInChildren<Collider>()) RemoveComponent(c);
            }
            else
            {
                // Upright disc, like a large coin
                var coin = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                coin.name = "Visual";
                coin.transform.SetParent(pivot.transform, false);
                coin.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                coin.transform.localScale = new Vector3(collectibleSize, 0.04f, collectibleSize);
                coin.GetComponent<Renderer>().sharedMaterial = collectibleMaterial;
                RemoveComponent(coin.GetComponent<Collider>());
            }

            // Trigger sphere: walkable, but the gaze ray hits it.
            // Slightly larger than the object to allow for eye-tracking error (~1 degree).
            var sphere = pivot.AddComponent<SphereCollider>();
            sphere.isTrigger = true;
            sphere.radius = collectibleSize * 0.65f;

            Tag(pivot, id, AOICategory.Collectible, t, makeStatic: false);
            var mc = pivot.AddComponent<MazeCollectible>();
            mc.id = id;
            mc.index = i + 1;
            mc.tile = t;
            mc.animate = animateCollectibles;
            collectibles.Add(mc);
        }
    }

    void CreateGoal()
    {
        Vector3 pos = TilePos(GoalTile.x, GoalTile.y);
        var goal = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        goal.name = "Goal";
        goal.transform.SetParent(root, false);
        goal.transform.localPosition = pos + Vector3.up * 0.02f;
        goal.transform.localScale = new Vector3(tileSize * 0.6f, 0.02f, tileSize * 0.6f);

        // Trigger collider: can't be bumped into, but the gaze ray still hits it
        goal.GetComponent<Collider>().isTrigger = true;

        Tag(goal, "Goal", AOICategory.Goal, GoalTile);
        Goal = goal.AddComponent<MazeGoal>();
        Goal.unlockedMaterial = goalMaterial;
        Goal.lockedMaterial = goalLockedMaterial;
        Goal.SetLocked(collectibles.Count > 0);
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
    // Collecting (called by StudyLogger)
    // =====================================================================

    /// <summary>Makes every collectible available again and locks the goal (called at trial start).</summary>
    public void ResetCollectibles()
    {
        foreach (var c in collectibles)
        {
            c.collected = false;
            c.gameObject.SetActive(true);
        }
        if (Goal != null) Goal.SetLocked(collectibles.Count > 0);
    }

    public void Collect(MazeCollectible c)
    {
        if (c == null || c.collected) return;
        c.collected = true;
        if (collectSound != null) AudioSource.PlayClipAtPoint(collectSound, c.transform.position);
        c.gameObject.SetActive(false); // hidden, so the gaze ray can no longer hit it
        if (AllCollected && Goal != null) Goal.SetLocked(false);
    }

    /// <summary>
    /// Walking distance (tiles) from a tile to the nearest collectible still to be picked up,
    /// or to the exit once everything is collected. Used to judge route decisions.
    /// </summary>
    public int DistanceToNextTarget(Vector2Int t)
    {
        if (!InGrid(t.x, t.y)) return -1;
        int best = int.MaxValue;
        for (int i = 0; i < collectibles.Count; i++)
        {
            if (collectibles[i].collected) continue;
            int d = collectibleDist[i][t.x, t.y];
            if (d >= 0 && d < best) best = d;
        }
        return best == int.MaxValue ? distToGoal[t.x, t.y] : best;
    }

    // =====================================================================
    // Public helpers used by StudyLogger
    // =====================================================================

    public bool InGrid(int x, int z) => open != null && x >= 0 && z >= 0 && x < gw && z < gd;
    public bool IsOpen(int x, int z) => InGrid(x, z) && open[x, z];
    public TileType GetTileType(Vector2Int t) => InGrid(t.x, t.y) ? types[t.x, t.y] : TileType.Building;
    public int DistanceToGoal(Vector2Int t) => InGrid(t.x, t.y) ? distToGoal[t.x, t.y] : -1;

    /// <summary>True if the tile lies on at least one shortest route from start straight to the exit.</summary>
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
        sb.AppendLine("tile_x,tile_z,centre_x,centre_z,type,is_landmark,on_shortest_path,steps_from_start,steps_to_goal,collectible");
        for (int z = 0; z < gd; z++)
            for (int x = 0; x < gw; x++)
            {
                var t = new Vector2Int(x, z);
                int ci = collectibleTiles.IndexOf(t);
                sb.Append(x).Append(',').Append(z).Append(',')
                  .Append((x * tileSize).ToString("0.###", c)).Append(',')
                  .Append((z * tileSize).ToString("0.###", c)).Append(',')
                  .Append(types[x, z]).Append(',')
                  .Append(landmark[x, z] ? 1 : 0).Append(',')
                  .Append(IsOnShortestPath(t) ? 1 : 0).Append(',')
                  .Append(distFromStart[x, z]).Append(',')
                  .Append(distToGoal[x, z]).Append(',')
                  .Append(ci >= 0 ? $"Collectible_{ci + 1}" : "none").AppendLine();
            }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    /// <summary>Prints the maze as text in the Console: # building, . road, S start, G goal, C collectible.</summary>
    [ContextMenu("Print Tile Map")]
    public void PrintTileMap()
    {
        if (open == null) Generate();
        var sb = new StringBuilder("Tile map (top row = highest z, x increases to the right):\n");
        for (int z = gd - 1; z >= 0; z--)
        {
            sb.Append(z.ToString("00")).Append(' ');
            for (int x = 0; x < gw; x++)
            {
                var t = new Vector2Int(x, z);
                char ch = !open[x, z] ? '#' : t == StartTile ? 'S' : t == GoalTile ? 'G'
                        : collectibleTiles.Contains(t) ? 'C' : '.';
                sb.Append(ch);
            }
            sb.AppendLine();
        }
        Debug.Log(sb.ToString());
    }

    // =====================================================================
    // Difficulty statistics and seed matching
    // =====================================================================

    public struct MazeStats
    {
        public int seed, optimalRoute, directRoute, intersections, deadEnds, roadTiles;
        public override string ToString() =>
            $"seed {seed,6} | route via collectibles {optimalRoute,3} tiles | direct route {directRoute,3} | " +
            $"intersections {intersections,2} | dead ends {deadEnds,2} | road tiles {roadTiles,3}";
    }

    /// <summary>Computes difficulty measures for a seed with the current settings, without building anything.</summary>
    public MazeStats ComputeStats(int s)
    {
        rng = new System.Random(s);
        gw = width * 2 + 1;
        gd = depth * 2 + 1;
        StartTile = new Vector2Int(1, 1);
        GoalTile = new Vector2Int(gw - 2, gd - 1);
        CarveMaze();
        AnalyseLayout();
        PickLandmarks();
        PickCollectibleTiles();
        ComputeOptimalRoute();

        var st = new MazeStats { seed = s, optimalRoute = OptimalRouteTiles, directRoute = ShortestPathTiles };
        for (int x = 0; x < gw; x++)
            for (int z = 0; z < gd; z++)
            {
                if (!open[x, z]) continue;
                st.roadTiles++;
                if (types[x, z] == TileType.Intersection) st.intersections++;
                if (types[x, z] == TileType.DeadEnd) st.deadEnds++;
            }
        return st;
    }

    [ContextMenu("Print Maze Stats")]
    public void PrintStats()
    {
        Debug.Log(ComputeStats(seed).ToString());
    }

    /// <summary>
    /// Searches for seeds whose mazes are as similar as possible to the current seed
    /// (route length via all collectibles, direct route, dead ends, intersections)
    /// and prints the best 10. Uses the current size and collectible settings.
    /// </summary>
    [ContextMenu("Find Matched Seeds")]
    public void FindMatchedSeeds()
    {
        MazeStats target = ComputeStats(seed);
        quiet = true;
        var found = new List<(float score, MazeStats st)>();

        for (int s = seedSearchStart; s < seedSearchStart + seedSearchCount; s++)
        {
            if (s == seed) continue;
            MazeStats st = ComputeStats(s);
            float score =
                3f * Mathf.Abs(st.optimalRoute - target.optimalRoute) / Mathf.Max(1, target.optimalRoute) +
                1f * Mathf.Abs(st.directRoute - target.directRoute) / Mathf.Max(1, target.directRoute) +
                1f * Mathf.Abs(st.deadEnds - target.deadEnds) / (float)Mathf.Max(1, target.deadEnds) +
                1f * Mathf.Abs(st.intersections - target.intersections) / (float)Mathf.Max(1, target.intersections);
            found.Add((score, st));
        }
        quiet = false;
        found.Sort((a, b) => a.score.CompareTo(b.score));

        var sb = new StringBuilder();
        sb.AppendLine($"Reference  {target}");
        sb.AppendLine("Best matches (lower score = more similar):");
        for (int i = 0; i < Mathf.Min(10, found.Count); i++)
            sb.AppendLine($"score {found[i].score:0.000} | {found[i].st}");
        Debug.Log(sb.ToString());

        ComputeStats(seed); // put the layout data back to the current seed
    }

    // =====================================================================
    // Internal helpers
    // =====================================================================

    static void Tag(GameObject go, string id, AOICategory cat, Vector2Int tile, bool makeStatic = true)
    {
        var gt = go.GetComponent<GazeTarget>();
        if (gt == null) gt = go.AddComponent<GazeTarget>();
        gt.targetId = id;
        gt.category = cat;
        gt.tile = tile;
        go.isStatic = makeStatic;
    }

    static void EnsureColliders(GameObject go)
    {
        if (go.GetComponentInChildren<Collider>() != null) return;
        foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
            mf.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
    }

    static void RemoveComponent(Component c)
    {
        if (c == null) return;
        if (Application.isPlaying) Destroy(c); else DestroyImmediate(c);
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
        if (goalLockedMaterial == null) goalLockedMaterial = NewMat(new Color(0.5f, 0.15f, 0.15f));
        if (collectibleMaterial == null) collectibleMaterial = NewMat(new Color(1f, 0.8f, 0.1f));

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
