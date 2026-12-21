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
///
/// Coordinates: 1 Unity unit = 1 metre. Tile (x, z) has its centre at
/// (TilePos(x, z)) in this object's local space (with Realistic Scale off: x * tileSize, z * tileSize). Keep this object at
/// the world origin with no rotation/scale and world coordinates = maze coordinates.
/// </summary>
[DefaultExecutionOrder(-100)] // build the maze before the logger starts
public partial class MazeCityGenerator : MonoBehaviour
{
    [Header("Maze layout")]
    [Tooltip("Study map 1-4: four fixed layouts picked to be equally hard (a full 12 x 12 square, shortest route 0.38-0.41 km, 38-41 junctions, 11-15 dead ends, 14-15 loops (shortcuts), no dead-end branch deeper than 4 sections so every long arm connects back into the maze, no straight stretch longer than 2 sections, each leaving the city on another side). While this is 1-4, Width, Depth, Seed, Loop Chance, Windiness, Max Straight and Irregular Shape (off) are replaced by the values the maps were picked with. 0 = use those settings as they are.")]
    [Range(0, 4)] public int map = 1;
    [Tooltip("The seeds of study maps 1 to 4.")]
    public int[] mapSeeds = { 4013, 3680, 2912, 221 };
    [Min(2)] public int width = 8;
    [Min(2)] public int depth = 8;
    [Tooltip("Keep this fixed so every participant gets the identical maze. Report it in your method section.")]
    public int seed = 2026;
    [Tooltip("Chance to remove extra walls, which creates loops (shortcuts). 0 = a perfect maze: one route, every wrong turn is a dead end. 0.03 = about 90% maze with a rare shortcut. 0.25 = a city grid with many alternative routes. 0.7 = loops all over the city, which is what the study maps use. 1 = as many loops as the Max Straight rule allows.")]
    [Range(0f, 1f)] public float loopChance = 0.03f;
    [Tooltip("How winding the maze is. 1 = long winding corridors with few side streets, lower = a more branching maze with more dead ends and more choices at every crossing.")]
    [Range(0.2f, 1f)] public float windiness = 0.4f;
    [Tooltip("The longest straight stretch of open street, counted in street sections from crossing to crossing. 2 means the maze has to turn at least every second section, so you never see far down a street. 0 = no limit.")]
    [Range(0, 8)] public int maxStraight = 2;

    [Header("Dimensions (metres)")]
    [Tooltip("Old uniform tiles. Only used when Realistic Scale is off (see the City scale section).")]
    public float tileSize = 9f;
    [Tooltip("Only used when Realistic Scale is off. With Realistic Scale the storeys decide the height.")]
    public Vector2 buildingHeightRange = new Vector2(10f, 30f);
    [Tooltip("Only used when Realistic Scale is off: how far buildings sit back from the tile edge.")]
    public float sidewalkInset = 2.5f;
    public float sidewalkHeight = 0.15f;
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

    [Header("Kerb (granite kerbstones along every road edge)")]
    public bool buildKerbs = true;
    [Tooltip("Material for the kerbstones (and the hidden sides of the sidewalk slabs). Empty = no kerbs.")]
    public Material kerbMaterial;
    [Tooltip("How many metres one copy of the kerb texture covers.")]
    public float kerbTextureMetres = 2f;
    [Tooltip("Width of the kerbstone top. Swedish granite kerbs are about 15 cm wide.")]
    public float kerbWidth = 0.16f;
    [Tooltip("How far the stones stand above the paving. 0 = flush, which is how kerbs are laid.")]
    public float kerbRaise = 0f;
    [Tooltip("Radius of the rounded top edge on the road side.")]
    public float kerbRound = 0.035f;
    [Tooltip("Stone length range in metres. Real kerbstones are 1 to 2.5 m long.")]
    public Vector2 kerbStoneLength = new Vector2(1.6f, 2.4f);
    [Tooltip("Gap between two stones.")]
    public float kerbJoint = 0.006f;
    [Tooltip("Radius of the rounded kerb corners at junctions and road bends. 0 = sharp square corners.")]
    public float kerbCornerRadius = 3.5f;

    [Header("Texture size (world-aligned UVs)")]
    [Tooltip("Map textures at real-world size on every face, so they line up from tile to tile and the sides are textured too.")]
    public bool tileTextures = true;
    [Tooltip("How many metres one copy of the asphalt texture covers.")]
    public float roadTextureMetres = 3f;
    [Tooltip("How many metres one copy of the sidewalk texture covers. The paving texture shows about 4 slabs across, so 2 m = 0.5 m slabs.")]
    public float sidewalkTextureMetres = 2f;
    [Tooltip("How many metres one copy of a building texture covers.")]
    public float buildingTextureMetres = 2.2f;

    [Header("Landmarks (optional)")]
    [Tooltip("Number of distinct landmark buildings placed next to intersections. 0 = none.")]
    [Min(0)] public int landmarkCount = 0;
    public GameObject[] landmarkPrefabs;

    [Header("Optional prefabs (leave empty for plain boxes)")]
    public GameObject[] buildingPrefabs;
    public GameObject streetLightPrefab;

    [Header("Street spacing")]
    [Tooltip("On: neighbouring buildings touch (like a real street block) and only keep the sidewalk gap on sides that face a road. Off: every building is inset on all four sides.")]
    public bool mergeAdjacentBuildings = true;

    [Header("Prefab building options")]
    [Tooltip("Rotate each prefab so its front (local +Z) faces a neighbouring road tile, instead of a random 90 degree turn.")]
    public bool faceNearestRoad = true;
    [Tooltip("Extra yaw (degrees) if your prefab's front is not local +Z. Use 90, 180 or 270.")]
    public float prefabFrontYawOffset = 0f;
    [Tooltip("Random vertical scale of regular building prefabs (min, max). 1,1 = no variation. Landmarks are never scaled.")]
    public Vector2 prefabHeightScale = new Vector2(1f, 1f);
    [Tooltip("Replace the prefab's materials with a random one from Building Materials. Off keeps the prefab's own materials. Landmarks are never changed.")]
    public bool applyMaterialsToPrefabs = false;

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
    public int ShortestPathTiles { get; private set; }
    public float ShortestPathMetres => shortestMetres;
    /// <summary>Shortest route start -> all collectibles (best order) -> exit (tiles).</summary>
    public int OptimalRouteTiles { get; private set; }
    /// <summary>Route via all collectibles in metres. Approximate: tiles are not all the same size, so the tiles of the
    /// route are converted with the average metres per tile of the direct route.</summary>
    public float OptimalRouteMetres => ShortestPathTiles > 0 ? OptimalRouteTiles * (ShortestPathMetres / ShortestPathTiles) : 0f;
    /// <summary>False if there were too many collectibles to test every order (then it is a good approximation).</summary>
    public bool OptimalRouteExact { get; private set; }
    public MazeGoal Goal { get; private set; }
    public IReadOnlyList<MazeCollectible> Collectibles => collectibles;
    public IReadOnlyList<Vector2Int> CollectibleTiles => collectibleTiles;
    public int CollectibleTotal => collectibles.Count;
    public int CollectedCount { get { int n = 0; foreach (var c in collectibles) if (c.collected) n++; return n; } }
    public bool AllCollected => CollectedCount == collectibles.Count;
    /// <summary>Direction (in tile steps) in which the exit road leaves the maze.</summary>
    public Vector2Int GoalOut { get; private set; }
    /// <summary>Number of street crossings (maze nodes) that belong to the city. All of them if the shape is not irregular.</summary>
    public int ActiveCrossings { get; private set; }

    bool[,] open;          // true = road
    bool[,] landmark;
    TileType[,] types;
    int[,] distFromStart;  // BFS steps from start (-1 = unreachable / building)
    int[,] distToGoal;     // BFS steps to goal
    bool[,] activeNode;    // true = this street crossing is part of the city (the maze is not always a full square)
    bool[,] voidCell;      // true = nothing is built here: outside the irregular outline
    int gw, gd;
    System.Random rng;
    bool quiet; // suppresses warnings during the seed search
    int seedOverride = int.MinValue; // set by Generate(int): a seed that is not one of the study maps
    readonly List<Vector2Int> collectibleTiles = new List<Vector2Int>();
    readonly List<int[,]> collectibleDist = new List<int[,]>();
    readonly List<MazeCollectible> collectibles = new List<MazeCollectible>();
    Transform root;
    readonly List<Material> runtimeBuildingMats = new List<Material>();

    static readonly Vector2Int[] N4 = { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };

    [Header("Startup")]
    [Tooltip("Build the maze when Play starts. ConditionSession turns this off and builds the mazes itself.")]
    public bool generateOnAwake = true;

    [Header("Seed search (right-click the component > Find Matched Seeds)")]
    public int seedSearchStart = 1;
    public int seedSearchCount = 3000;

    void Awake()
    {
        if (Application.isPlaying && !TryGetComponent<TopDownView>(out _))
            gameObject.AddComponent<TopDownView>();
        if (generateOnAwake) Generate();
    }

    /// <summary>Builds the maze for the given seed (used by ConditionSession and SessionReplay). A seed of one of the
    /// study maps selects that map; any other seed is built with the study-map settings (size, shape, windiness).</summary>
    public void Generate(int newSeed)
    {
        int m = mapSeeds != null ? System.Array.IndexOf(mapSeeds, newSeed) : -1;
        if (m >= 0) { map = m + 1; seedOverride = int.MinValue; }
        else seedOverride = newSeed;
        seed = newSeed;
        Generate();
    }

    readonly System.Diagnostics.Stopwatch buildTimer = new System.Diagnostics.Stopwatch();
    readonly System.Diagnostics.Stopwatch tangentTimer = new System.Diagnostics.Stopwatch();
    readonly System.Diagnostics.Stopwatch placementTimer = new System.Diagnostics.Stopwatch();
    readonly StringBuilder buildStats = new StringBuilder();
    void BuildStage(string stage)
    {
        buildStats.Append(stage).Append(' ').Append(buildTimer.ElapsedMilliseconds).Append("ms  ");
        buildTimer.Restart();
    }

    [ContextMenu("Generate")]
    public void Generate()
    {
        buildStats.Clear();
        tangentTimer.Reset();
        placementTimer.Reset();
        buildTimer.Restart();
        ApplyStudyMap();
        rng = new System.Random(seed);
        gw = width * 2 + 1;
        gd = depth * 2 + 1;
        BuildShape();   // outline of the city and start tile
        BuildAxes();    // needs the start tile: the streets the player starts on are main streets

        CacheCityLimits();
        ClearScene();
        CarveMaze();
        AnalyseLayout();
        PickLandmarks();
        PickCollectibleTiles();
        ComputeOptimalRoute();
        BuildStage("layout");
        BuildCity();
        PlacePlayer();
        ApplyLook();   // tone mapping, colour grade, quality level (MazeCityLook.cs); only in Play mode
        BuildStage("camera");
        Debug.Log("[MazeCity] build stages: " + buildStats + " (includes tangent generation " +
            tangentTimer.ElapsedMilliseconds + "ms, models " + placementTimer.ElapsedMilliseconds + "ms)");
        Debug.Log($"[MazeCity] map {map}, seed {seed}, {width}x{depth}: shortest route {ShortestPathMetres:F0} m, " +
                  $"route via {collectibleTiles.Count} collectible(s) about {OptimalRouteMetres:F0} m" + (OptimalRouteExact ? "" : " (approximate order)"));
    }

    // Study maps 1-4 are fixed layouts: the settings that shape the maze are replaced by the values the maps were picked with.
    void ApplyStudyMap()
    {
        if (map < 1 || mapSeeds == null || map > mapSeeds.Length) return;
        seed = seedOverride != int.MinValue ? seedOverride : mapSeeds[map - 1];
        width = 12;
        depth = 12;
        irregularShape = false;   // a full square, no cut-off corners
        windiness = 0.9f;
        loopChance = 0.7f;
        maxStraight = 2;
    }

    // =====================================================================
    // Outline of the city
    // =====================================================================
    // The maze lives on a width x depth grid of street crossings ("nodes"). With Irregular Shape on, only some of those
    // nodes are used: the set starts in the middle and grows one neighbouring node at a time, preferring nodes that touch
    // several used ones, so the outline is ragged but compact. Everything that belongs to unused nodes is left empty.
    // This has its own random stream, so the maze itself is not affected by the shape settings.

    bool ActiveNode(int x, int z) => activeNode != null && x >= 0 && z >= 0 && x < gw && z < gd && activeNode[x, z];

    void BuildShape()
    {
        int w = width, d = depth;
        var inc = new bool[w, d];

        if (irregularShape && w * d >= 4)
        {
            var r = new System.Random(unchecked(seed * 15485863 + 29));
            int total = w * d;
            int target = Mathf.Clamp(Mathf.RoundToInt(total * shapeFill), Mathf.Min(4, total), total);
            inc[Mathf.Clamp(w / 2 + r.Next(-1, 2), 0, w - 1), Mathf.Clamp(d / 2 + r.Next(-1, 2), 0, d - 1)] = true;
            int count = 1;

            var cand = new List<Vector2Int>();
            var weight = new List<int>();
            while (count < target)
            {
                cand.Clear();
                weight.Clear();
                int sum = 0;
                for (int x = 0; x < w; x++)
                    for (int z = 0; z < d; z++)
                    {
                        if (inc[x, z]) continue;
                        int nb = 0;
                        foreach (var o in N4)
                        {
                            int ax = x + o.x, az = z + o.y;
                            if (ax >= 0 && ax < w && az >= 0 && az < d && inc[ax, az]) nb++;
                        }
                        if (nb == 0) continue;
                        cand.Add(new Vector2Int(x, z));
                        weight.Add(nb * nb);
                        sum += nb * nb;
                    }
                if (cand.Count == 0) break;

                int roll = r.Next(sum);
                int pick = cand.Count - 1;
                for (int i = 0; i < cand.Count; i++)
                {
                    roll -= weight[i];
                    if (roll < 0) { pick = i; break; }
                }
                inc[cand[pick].x, cand[pick].y] = true;
                count++;
            }
        }
        else
        {
            for (int x = 0; x < w; x++)
                for (int z = 0; z < d; z++)
                    inc[x, z] = true;
        }

        activeNode = new bool[gw, gd];
        ActiveCrossings = 0;
        for (int x = 0; x < w; x++)
            for (int z = 0; z < d; z++)
                if (inc[x, z]) { activeNode[2 * x + 1, 2 * z + 1] = true; ActiveCrossings++; }

        // Start in the corner nearest the origin
        int si = 0, sj = 0, bestSum = int.MaxValue;
        for (int z = 0; z < d; z++)
            for (int x = 0; x < w; x++)
                if (inc[x, z] && x + z < bestSum) { bestSum = x + z; si = x; sj = z; }

        // Exit: the outline node farthest from the start, leaving the city through a side that has no neighbour
        Vector2Int[] outs = { new Vector2Int(0, 1), new Vector2Int(1, 0), new Vector2Int(0, -1), new Vector2Int(-1, 0) };
        int far = -1, gi = si, gj = sj;
        Vector2Int go = outs[0];
        for (int x = 0; x < w; x++)
            for (int z = 0; z < d; z++)
            {
                if (!inc[x, z]) continue;
                int dd = (x - si) * (x - si) + (z - sj) * (z - sj);
                if (dd <= far) continue;
                foreach (var o in outs)
                {
                    int nx = x + o.x, nz = z + o.y;
                    if (nx >= 0 && nx < w && nz >= 0 && nz < d && inc[nx, nz]) continue;
                    far = dd; gi = x; gj = z; go = o;
                    break;
                }
            }

        StartTile = new Vector2Int(2 * si + 1, 2 * sj + 1);
        GoalTile = new Vector2Int(2 * gi + 1 + go.x, 2 * gj + 1 + go.y);
        GoalOut = go;

        // Cells that are not needed: unused nodes, the edges between two unused nodes, pillars with no used node around them
        voidCell = new bool[gw, gd];
        for (int x = 0; x < gw; x++)
            for (int z = 0; z < gd; z++)
            {
                bool xo = (x & 1) == 1, zo = (z & 1) == 1;
                bool used;
                if (xo && zo) used = ActiveNode(x, z);
                else if (xo) used = ActiveNode(x, z - 1) || ActiveNode(x, z + 1);
                else if (zo) used = ActiveNode(x - 1, z) || ActiveNode(x + 1, z);
                else used = ActiveNode(x - 1, z - 1) || ActiveNode(x + 1, z - 1) || ActiveNode(x - 1, z + 1) || ActiveNode(x + 1, z + 1);
                voidCell[x, z] = !used;
            }
    }

    // =====================================================================
    // Maze logic
    // =====================================================================

    void CarveMaze()
    {
        open = new bool[gw, gd];
        var cells = new List<Vector2Int>();
        open[StartTile.x, StartTile.y] = true;
        cells.Add(StartTile);

        Vector2Int[] dirs = { new Vector2Int(2, 0), new Vector2Int(-2, 0), new Vector2Int(0, 2), new Vector2Int(0, -2) };

        // Growing tree: most of the time the newest crossing is extended (long winding corridors), otherwise a random
        // one (a side street branches off). Windiness sets the balance.
        var options = new List<Vector2Int>();
        var keep = new List<float>();
        while (cells.Count > 0)
        {
            int idx = rng.NextDouble() < windiness ? cells.Count - 1 : rng.Next(cells.Count);
            Vector2Int cur = cells[idx];
            options.Clear();
            keep.Clear();
            foreach (var d in dirs)
            {
                Vector2Int n = cur + d;
                if (n.x > 0 && n.x < gw - 1 && n.y > 0 && n.y < gd - 1 && ActiveNode(n.x, n.y) && !open[n.x, n.y] && StraightRunAllowed(cur, d))
                {
                    options.Add(n);
                    keep.Add(KeepOpen(cur.x, cur.y, d));
                }
            }

            if (options.Count == 0) { cells.RemoveAt(idx); continue; }

            Vector2Int next = options[PickOption(keep)];
            Vector2Int between = new Vector2Int((cur.x + next.x) / 2, (cur.y + next.y) / 2);
            open[between.x, between.y] = true;
            open[next.x, next.y] = true;
            cells.Add(next);
        }

        JoinStrayCrossings(dirs);

        // Extra openings -> loops -> several possible routes
        for (int x = 1; x < gw - 1; x++)
            for (int z = 1; z < gd - 1; z++)
            {
                bool wallBetweenCells = (x % 2 == 1 && z % 2 == 0) || (x % 2 == 0 && z % 2 == 1);
                if (!wallBetweenCells || open[x, z]) continue;
                // only between two crossings that are part of the city
                bool bothUsed = x % 2 == 1 ? ActiveNode(x, z - 1) && ActiveNode(x, z + 1) : ActiveNode(x - 1, z) && ActiveNode(x + 1, z);
                if (bothUsed && rng.NextDouble() < loopChance * LoopFactor(x, z)
                    && StraightRunAllowed(x % 2 == 1 ? new Vector2Int(x, z - 1) : new Vector2Int(x - 1, z), x % 2 == 1 ? new Vector2Int(0, 2) : new Vector2Int(2, 0)))
                    open[x, z] = true;
            }

        PickExit();
        open[GoalTile.x, GoalTile.y] = true; // exit in the outer wall
    }

    // Length, in street sections, of the straight stretch of open street that opening the section from crossing "origin"
    // in direction d (a step of two cells) would make, counting the open sections that already continue it on both sides.
    int StraightRun(Vector2Int origin, Vector2Int d)
    {
        int ux = d.x / 2, uz = d.y / 2;
        int run = 1;
        int x = origin.x, z = origin.y;
        while (IsOpen(x - ux, z - uz)) { run++; x -= 2 * ux; z -= 2 * uz; }
        x = origin.x + d.x; z = origin.y + d.y;
        while (IsOpen(x + ux, z + uz)) { run++; x += 2 * ux; z += 2 * uz; }
        return run;
    }

    bool StraightRunAllowed(Vector2Int origin, Vector2Int d)
    {
        return maxStraight <= 0 || StraightRun(origin, d) <= maxStraight;
    }

    // The straight-run limit can leave a crossing with no allowed way in. Such crossings are joined anyway, by the
    // connection that makes the shortest straight stretch, so every crossing of the city stays reachable.
    void JoinStrayCrossings(Vector2Int[] dirs)
    {
        if (maxStraight <= 0) return;
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int x = 1; x < gw - 1; x += 2)
                for (int z = 1; z < gd - 1; z += 2)
                {
                    if (!ActiveNode(x, z) || open[x, z]) continue;
                    int bestRun = int.MaxValue;
                    Vector2Int bestFrom = Vector2Int.zero;
                    foreach (var d in dirs)
                    {
                        var origin = new Vector2Int(x + d.x, z + d.y);
                        if (!ActiveNode(origin.x, origin.y) || !open[origin.x, origin.y]) continue;
                        int run = StraightRun(origin, new Vector2Int(-d.x, -d.y));
                        if (run < bestRun) { bestRun = run; bestFrom = origin; }
                    }
                    if (bestRun == int.MaxValue) continue;
                    open[x, z] = true;
                    open[(x + bestFrom.x) / 2, (z + bestFrom.y) / 2] = true;
                    changed = true;
                }
        }
    }

    // The exit is the outline crossing that is farthest from the start by the route you have to walk (not as the crow
    // flies), so the solution is as long as this maze allows. It leaves the city through a side with no neighbouring crossing.
    void PickExit()
    {
        var dist = new int[gw, gd];
        for (int x = 0; x < gw; x++)
            for (int z = 0; z < gd; z++)
                dist[x, z] = -1;

        var queue = new Queue<Vector2Int>();
        dist[StartTile.x, StartTile.y] = 0;
        queue.Enqueue(StartTile);
        while (queue.Count > 0)
        {
            Vector2Int c = queue.Dequeue();
            foreach (Vector2Int o in N4)
            {
                int nx = c.x + o.x, nz = c.y + o.y;
                if (!InGrid(nx, nz) || !open[nx, nz] || dist[nx, nz] >= 0) continue;
                dist[nx, nz] = dist[c.x, c.y] + 1;
                queue.Enqueue(new Vector2Int(nx, nz));
            }
        }

        int best = -1;
        Vector2Int bestTile = GoalTile, bestOut = GoalOut;
        for (int x = 1; x < gw; x += 2)
            for (int z = 1; z < gd; z += 2)
            {
                if (!ActiveNode(x, z) || dist[x, z] <= best) continue;
                if (x == StartTile.x && z == StartTile.y) continue;
                foreach (Vector2Int o in N4)
                {
                    if (ActiveNode(x + 2 * o.x, z + 2 * o.y)) continue;   // that side faces another crossing, not the outside
                    best = dist[x, z];
                    bestTile = new Vector2Int(x + o.x, z + o.y);
                    bestOut = o;
                    break;
                }
            }
        GoalTile = bestTile;
        GoalOut = bestOut;
    }

    // How much the maze wants the street a step from crossing (x, z) in direction d to be open. A step along x follows a
    // row of crossings, a step along z a column. Main streets get a higher value than alleys.
    float KeepOpen(int x, int z, Vector2Int d)
    {
        if (!realisticScale || classes == null) return 1f;
        int c = d.x != 0 ? classZ[z] : classX[x];
        return c >= 0 ? Mathf.Max(0.01f, classes[c].keepOpen) : 1f;
    }

    // Which of the options the maze takes: the streets it prefers are chosen more often (all equal without Realistic Scale)
    int PickOption(List<float> keep)
    {
        if (!realisticScale) return rng.Next(keep.Count);
        float sum = 0f;
        foreach (float k in keep) sum += k;
        float roll = (float)rng.NextDouble() * sum;
        for (int i = 0; i < keep.Count; i++)
        {
            roll -= keep[i];
            if (roll <= 0f) return i;
        }
        return keep.Count - 1;
    }

    // The extra openings that create loops are more likely along main streets and less likely along alleys
    float LoopFactor(int x, int z)
    {
        if (!realisticScale || classes == null) return 1f;
        int c = (x & 1) == 1 ? classX[x] : classZ[z];
        return c >= 0 ? Mathf.Max(0f, classes[c].keepOpen) * 0.5f : 1f;
    }

    void AnalyseLayout()
    {
        distFromStart = Bfs(StartTile);
        distToGoal = Bfs(GoalTile);
        ShortestPathTiles = distFromStart[GoalTile.x, GoalTile.y];
        shortestMetres = ComputeShortestMetres();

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
                if (open[x, z] || voidCell[x, z]) continue;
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
        PrepareAlleys();   // which streets are alleys (needed before the buildings are made)

        // Ground / road
        float m = groundMarginTiles * tileSize;
        float gx0 = xs[0], gx1 = xs[gw], gz0 = zs[0], gz1 = zs[gd];
        var road = CreateBox("Road", root,
            new Vector3((gx0 + gx1) * 0.5f, -0.05f, (gz0 + gz1) * 0.5f),
            new Vector3(gx1 - gx0 + 2 * m, 0.1f, gz1 - gz0 + 2 * m),
            roadMaterial, roadTextureMetres);
        Tag(road, "Road", AOICategory.Road, new Vector2Int(-1, -1));

        var buildings = new GameObject("Buildings").transform;
        buildings.SetParent(root, false);
        var props = new GameObject("StreetProps").transform;
        props.SetParent(root, false);

        int landmarkIndex = 0, lightIndex = 0;
        for (int x = 0; x < gw; x++)
            for (int z = 0; z < gd; z++)
            {
                if (voidCell[x, z]) continue;   // outside the outline of the city
                if (!open[x, z])
                {
                    CreateBlock(x, z, buildings, ref landmarkIndex);
                }
                else if (streetLightPrefab != null && types[x, z] == TileType.Intersection)
                {
                    var p = Spawn(streetLightPrefab, TilePos(x, z) + new Vector3(MinCellSize * 0.4f, 0, MinCellSize * 0.4f), Quaternion.identity, props);
                    Tag(p, $"StreetLight_{++lightIndex}", AOICategory.StreetProp, new Vector2Int(x, z));
                }
            }

        BuildStage("street");
        System.Action finishSky = realisticScale ? BuildBuildings(buildings) : null;
        if (buildKerbs && kerbMaterial != null) BuildJunctionKerbs(buildings);

        CreateCollectibles();
        CreateGoal();
        CreateExitBarrier();
        CreateExitWall(buildings);
        CreateBoundaryWalls();
        BuildAlleyDetails();   // dark wet alleys: floor, lamps, clutter, steam

        BuildStage("junctions");
        if (Application.isPlaying) PrepareStreetLighting(buildings, road, finishSky);
        BuildStage("lighting");
        if (Application.isPlaying)
            StaticBatchingUtility.Combine(buildings.gameObject); // fewer draw calls, important on standalone VR
        BuildStage("batch");
    }

    void CreateBlock(int x, int z, Transform parent, ref int landmarkIndex)
    {
        Vector3 pos = TilePos(x, z);
        var tile = new Vector2Int(x, z);
        float cx0 = xs[x], cx1 = xs[x + 1], cz0 = zs[z], cz1 = zs[z + 1];

        // Sidewalk slab
        // Where it borders a road, the outer kerbWidth of the slab is left to the kerbstones.
        bool kerbs = buildKerbs && kerbMaterial != null;
        float kw = kerbs ? kerbWidth : 0f;
        float sx0 = cx0 + (IsOpen(x - 1, z) ? kw : 0f);
        float sx1 = cx1 - (IsOpen(x + 1, z) ? kw : 0f);
        float sz0 = cz0 + (IsOpen(x, z - 1) ? kw : 0f);
        float sz1 = cz1 - (IsOpen(x, z + 1) ? kw : 0f);

        // a corner with road on its other three sides is rounded (the radius depends on the roads that meet there)
        float rmm = kerbs && OpenAroundVertex(x, z) == 3 ? CornerRadiusAt(x, z) : 0f;
        float rpm = kerbs && OpenAroundVertex(x + 1, z) == 3 ? CornerRadiusAt(x + 1, z) : 0f;
        float rpp = kerbs && OpenAroundVertex(x + 1, z + 1) == 3 ? CornerRadiusAt(x + 1, z + 1) : 0f;
        float rmp = kerbs && OpenAroundVertex(x, z + 1) == 3 ? CornerRadiusAt(x, z + 1) : 0f;

        GameObject walk;
        if (rmm > 0f || rpm > 0f || rpp > 0f || rmp > 0f)
            walk = CreateRoundedSlab($"Sidewalk_{x}_{z}", parent, sx0, sx1, sz0, sz1, cx0, cx1, cz0, cz1, rmm, rpm, rpp, rmp);
        else
            walk = CreateBox($"Sidewalk_{x}_{z}", parent,
                new Vector3((sx0 + sx1) * 0.5f, sidewalkHeight * 0.5f, (sz0 + sz1) * 0.5f),
                new Vector3(sx1 - sx0, sidewalkHeight, sz1 - sz0),
                sidewalkMaterial, sidewalkTextureMetres,
                kerbMaterial, kerbTextureMetres);
        Tag(walk, walk.name, AOICategory.Sidewalk, tile);
        if (kerbs) BuildKerbs(x, z, parent, walk.name, tile);

        if (realisticScale) return; // the buildings are made afterwards, row by row (BuildBuildings)

        float baseY = sidewalkHeight;
        bool isLandmark = landmark[x, z];
        string id = isLandmark ? $"Landmark_{++landmarkIndex}" : $"Building_{x}_{z}";
        AOICategory cat = isLandmark ? AOICategory.Landmark : AOICategory.Building;

        // Prefab version
        GameObject[] pool = isLandmark ? landmarkPrefabs : buildingPrefabs;
        if (pool != null && pool.Length > 0)
        {
            var prefab = pool[rng.Next(pool.Length)];
            int randomQuarter = rng.Next(4);
            int roadPick = rng.Next(4); // always consumed so the sequence is stable
            float yaw = 90f * randomQuarter;
            Vector3 shift = Vector3.zero;
            if (faceNearestRoad)
            {
                var roads = new List<Vector2Int>(4);
                foreach (var d in N4) if (IsOpen(x + d.x, z + d.y)) roads.Add(d);
                if (roads.Count > 0)
                {
                    var f = roads[roadPick % roads.Count];
                    yaw = Mathf.Atan2(f.x, f.y) * Mathf.Rad2Deg + prefabFrontYawOffset;
                    // Prefab footprint is tileSize wide x (tileSize - sidewalkInset) deep:
                    // push it back so the front keeps the sidewalk gap and the back touches the next building.
                    if (mergeAdjacentBuildings)
                        shift = -new Vector3(f.x, 0f, f.y) * (sidewalkInset * 0.5f);
                }
            }
            var rot = Quaternion.Euler(0, yaw, 0);
            var go = Spawn(prefab, pos + shift + Vector3.up * baseY, rot, parent);
            go.name = id;

            if (!isLandmark)
            {
                float hs = Mathf.Lerp(prefabHeightScale.x, prefabHeightScale.y, (float)rng.NextDouble());
                if (!Mathf.Approximately(hs, 1f))
                {
                    var ls = go.transform.localScale;
                    go.transform.localScale = new Vector3(ls.x, ls.y * hs, ls.z);
                }
                int matPick = rng.Next(runtimeBuildingMats.Count);
                if (applyMaterialsToPrefabs && runtimeBuildingMats.Count > 0)
                {
                    foreach (var r in go.GetComponentsInChildren<Renderer>())
                    {
                        var mats = r.sharedMaterials;
                        for (int i = 0; i < mats.Length; i++) mats[i] = runtimeBuildingMats[matPick];
                        r.sharedMaterials = mats;
                    }
                }
            }
            EnsureColliders(go);
            Tag(go, id, cat, tile);
            return;
        }

        // Plain box version
        float h = Mathf.Lerp(buildingHeightRange.x, buildingHeightRange.y, (float)rng.NextDouble());

        if (isLandmark)
        {
            h = buildingHeightRange.y * 1.4f;
            float lw = (tileSize - sidewalkInset * 2f) * 0.8f;
            var lm = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            lm.name = id;
            lm.transform.SetParent(parent, false);
            lm.transform.localScale = new Vector3(lw, h * 0.5f, lw); // Unity's cylinder is 2 units tall
            lm.transform.localPosition = pos + Vector3.up * (baseY + h * 0.5f);
            lm.GetComponent<Renderer>().sharedMaterial = landmarkMaterial;
            Tag(lm, id, cat, tile);
            return;
        }

        var bmat = runtimeBuildingMats[rng.Next(runtimeBuildingMats.Count)];
        float inset = sidewalkInset;
        bool merge = mergeAdjacentBuildings;
        // Keep the sidewalk gap only on sides that face a road (all sides if merging is off)
        float insPX = (!merge || IsOpen(x + 1, z)) ? inset : 0f;
        float insNX = (!merge || IsOpen(x - 1, z)) ? inset : 0f;
        float insPZ = (!merge || IsOpen(x, z + 1)) ? inset : 0f;
        float insNZ = (!merge || IsOpen(x, z - 1)) ? inset : 0f;
        float x0 = cx0 + insNX, x1 = cx1 - insPX;
        float z0 = cz0 + insNZ, z1 = cz1 - insPZ;

        // A road tile touching only our corner: cut that corner out so the sidewalk corner exists
        bool nPP = merge && Notch(x, z, 1, 1);
        bool nPM = merge && Notch(x, z, 1, -1);
        bool nMP = merge && Notch(x, z, -1, 1);
        bool nMM = merge && Notch(x, z, -1, -1);
        bool anyNotch = nPP || nPM || nMP || nMM;

        // Footprint as boxes: x0, x1, z0, z1
        var parts = new List<Vector4>(3);
        if (!anyNotch || (x1 - x0) < 2f * inset + 0.01f)
        {
            parts.Add(new Vector4(x0, x1, z0, z1));
        }
        else
        {
            parts.Add(new Vector4(x0, x0 + inset, z0 + (nMM ? inset : 0f), z1 - (nMP ? inset : 0f)));   // left column
            parts.Add(new Vector4(x0 + inset, x1 - inset, z0, z1));                                     // middle
            parts.Add(new Vector4(x1 - inset, x1, z0 + (nPM ? inset : 0f), z1 - (nPP ? inset : 0f)));   // right column
        }

        for (int i = 0; i < parts.Count; i++)
        {
            Vector4 q = parts[i];
            var b = CreateBox(i == 0 ? id : id + "_part" + i, parent,
                new Vector3((q.x + q.y) * 0.5f, baseY + h * 0.5f, (q.z + q.w) * 0.5f),
                new Vector3(q.y - q.x, h, q.w - q.z),
                bmat, buildingTextureMetres);
            Tag(b, id, cat, tile);
        }
    }

    // =====================================================================
    // Kerbstones: granite stones along every road edge, rounded at junctions
    // =====================================================================

    // Grid vertex (vx, vz) is the corner shared by tiles (vx-1..vx, vz-1..vz); it sits at (xs[vx], zs[vz]).
    const int KerbArcSteps = 24;
    int OpenAroundVertex(int vx, int vz)
    {
        int c = 0;
        if (IsOpen(vx - 1, vz - 1)) c++;
        if (IsOpen(vx, vz - 1)) c++;
        if (IsOpen(vx - 1, vz)) c++;
        if (IsOpen(vx, vz)) c++;
        return c;
    }

    // Radius of the rounded kerb at grid vertex (vx, vz): never more than half of the narrowest cell around it, so a
    // corner of two main streets is wide and round and the corner of an alley is small.
    float CornerRadiusAt(int vx, int vz)
    {
        if (kerbCornerRadius <= 0f) return 0f;
        float m = float.MaxValue;
        for (int dx = -1; dx <= 0; dx++)
            for (int dz = -1; dz <= 0; dz++)
            {
                int cx = vx + dx, cz = vz + dz;
                if (cx < 0 || cz < 0 || cx >= gw || cz >= gd) continue;
                m = Mathf.Min(m, Mathf.Min(sizeX[cx], sizeZ[cz]));
            }
        if (m == float.MaxValue) return 0f;
        return Mathf.Max(0f, Mathf.Min(kerbCornerRadius, m * 0.5f - kerbWidth - 0.1f));
    }

    // One open tile (road bends) or three open tiles (junction corner) meet here: the kerb turns 90 degrees, so round it.
    bool IsFilletVertex(int vx, int vz)
    {
        if (CornerRadiusAt(vx, vz) <= 0f) return false;
        int c = OpenAroundVertex(vx, vz);
        return c == 1 || c == 3;
    }

    // Straight kerb stones along every edge where this sidewalk tile meets a road tile.
    void BuildKerbs(int x, int z, Transform parent, string tagId, Vector2Int tile)
    {
        float cx0 = xs[x], cx1 = xs[x + 1], cz0 = zs[z], cz1 = zs[z + 1];
        foreach (var d in N4)
        {
            if (!IsOpen(x + d.x, z + d.y)) continue; // only edges that face a road

            bool alongX = d.y != 0; // an edge facing +-z runs along x
            Vector2Int t = alongX ? new Vector2Int(1, 0) : new Vector2Int(0, 1);
            Vector3 along = new Vector3(t.x, 0f, t.y);
            Vector3 across = new Vector3(-d.x, 0f, -d.y);            // from the road face towards the sidewalk
            float half = (alongX ? cx1 - cx0 : cz1 - cz0) * 0.5f;
            Vector3 edge = new Vector3(
                alongX ? (cx0 + cx1) * 0.5f : (d.x > 0 ? cx1 : cx0), 0f,
                alongX ? (d.y > 0 ? cz1 : cz0) : (cz0 + cz1) * 0.5f); // middle of the tile edge

            float u0 = -half - KerbEndExtension(x, z, d, t, -1, alongX);
            float u1 = half + KerbEndExtension(x, z, d, t, +1, alongX);
            if (u1 - u0 < 0.1f) continue;

            var pts = new List<Vector3> { edge + along * u0, edge + along * u1 };
            var acr = new List<Vector3> { across, across };
            var srng = new System.Random(unchecked(x * 73856093 ^ z * 19349663 ^ (d.x * 3 + d.y + 5) * 83492791));
            var go = BuildKerbPath($"Kerb_{x}_{z}_{d.x}_{d.y}", parent, pts, acr, srng);
            if (go != null) Tag(go, tagId, AOICategory.Sidewalk, tile);
        }
    }

    // How far a straight strip runs past (+) or stops short of (-) the tile corner at one end (e = -1 or +1).
    float KerbEndExtension(int x, int z, Vector2Int d, Vector2Int t, int e, bool alongX)
    {
        Vector2Int c = new Vector2Int(d.x + e * t.x, d.y + e * t.y);   // which corner of the tile this end is at
        int vx = x + (c.x > 0 ? 1 : 0), vz = z + (c.y > 0 ? 1 : 0);
        if (IsFilletVertex(vx, vz)) return -CornerRadiusAt(vx, vz);    // a rounded corner takes over here

        // Sharp corners (rounding off): the strips along x stop short, so the strips along z own the corner square.
        if (!alongX) return 0f;
        bool sideOpen = IsOpen(x + e * t.x, z + e * t.y);
        bool roadOpen = IsOpen(x + d.x + e * t.x, z + d.y + e * t.y);
        if (sideOpen) return -kerbWidth;
        if (!roadOpen) return kerbWidth;
        return 0f;
    }

    // Rounded kerbs and the extra pavement they need, for every junction corner and every bend of the road.
    void BuildJunctionKerbs(Transform parent)
    {
        if (kerbCornerRadius <= 0f) return;
        for (int vx = 0; vx <= gw; vx++)
            for (int vz = 0; vz <= gd; vz++)
            {
                int c = OpenAroundVertex(vx, vz);
                if (c != 1 && c != 3) continue;
                float r = CornerRadiusAt(vx, vz);
                if (r <= 0f) continue;
                bool loneOpen = c == 1; // 1 open tile: the road bends around this corner. 3 open: pavement corner at a junction.

                // quadrant (from the vertex) holding the odd tile out
                int qx = 1, qz = 1;
                for (int sx = -1; sx <= 1; sx += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                        if (IsOpen(vx + (sx > 0 ? 0 : -1), vz + (sz > 0 ? 0 : -1)) == loneOpen) { qx = sx; qz = sz; }

                Vector3 V = new Vector3(xs[vx], 0f, zs[vz]);
                Vector3 C = V + new Vector3(qx * r, 0f, qz * r); // arc centre, inside the odd tile
                float a0 = Mathf.Atan2(-qz, 0f) * Mathf.Rad2Deg; // direction from C to the arc start
                float a1 = Mathf.Atan2(0f, -qx) * Mathf.Rad2Deg; // direction from C to the arc end
                float da = Mathf.DeltaAngle(a0, a1);

                var pts = new List<Vector3>();
                var acr = new List<Vector3>();
                const int N = KerbArcSteps;
                for (int i = 0; i <= N; i++)
                {
                    float a = (a0 + da * i / N) * Mathf.Deg2Rad;
                    Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    pts.Add(C + dir * r);
                    acr.Add(loneOpen ? dir : -dir); // bend: pavement is outside the arc. junction: pavement is inside it.
                }

                var tile = new Vector2Int(Mathf.Clamp(vx, 0, gw - 1), Mathf.Clamp(vz, 0, gd - 1));
                string tag = $"Kerb_{vx}_{vz}";
                var srng = new System.Random(unchecked(vx * 73856093 ^ vz * 19349663 ^ 7919));
                var go = BuildKerbPath($"Kerb_corner_{vx}_{vz}", parent, pts, acr, srng);
                if (go != null) Tag(go, tag, AOICategory.Sidewalk, tile);

                if (loneOpen) BuildBendPavement(parent, $"Pavement_corner_{vx}_{vz}", V, qx, qz, r, tag, tile);
            }
    }

    // Where the road bends, rounding its corner hands a small piece of road to the pavement. This is that piece.
    void BuildBendPavement(Transform parent, string name, Vector3 V, int qx, int qz, float r, string tag, Vector2Int tile)
    {
        float k = kerbWidth;
        var local = new List<Vector2>();
        local.Add(new Vector2(-k, -k));
        local.Add(new Vector2(r, -k));
        float ar = r + k;                     // the kerb covers radius r .. r + k; the pavement starts behind it
        Vector2 C = new Vector2(r, r);
        float da = Mathf.DeltaAngle(-90f, 180f);
        const int N = KerbArcSteps;
        for (int i = 1; i <= N; i++)
        {
            float a = (-90f + da * i / N) * Mathf.Deg2Rad;
            local.Add(C + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * ar);
        }
        var poly = new List<Vector2>(local.Count);
        foreach (var p in local) poly.Add(new Vector2(V.x + qx * p.x, V.z + qz * p.y));
        var fan = new Vector2(V.x + qx * -k, V.z + qz * -k);
        var go = CreatePrism(name, parent, poly, fan, 0f, sidewalkHeight + 0.0005f,
                             sidewalkMaterial, sidewalkTextureMetres, kerbMaterial, kerbTextureMetres);
        Tag(go, tag, AOICategory.Sidewalk, tile);
    }

    // Kerb along a path (a straight edge or an arc). pts are on the road face at ground level, acr points from the
    // road face towards the pavement. Stones are cut to random lengths with a small joint between them.
    GameObject BuildKerbPath(string name, Transform parent, List<Vector3> pts, List<Vector3> acr, System.Random srng,
                             bool trimChannelEnds = false)
    {
        float k = kerbWidth;
        float yb = -0.03f;                                  // buried a little below the asphalt
        float yt = sidewalkHeight + kerbRaise;
        float R = Mathf.Clamp(kerbRound, 0.002f, Mathf.Min(k * 0.5f, (yt - yb) * 0.5f));
        float metres = Mathf.Max(0.1f, kerbTextureMetres);

        int np = pts.Count;
        var cum = new float[np];
        for (int i = 1; i < np; i++) cum[i] = cum[i - 1] + Vector3.Distance(pts[i - 1], pts[i]);
        float total = cum[np - 1];
        if (total < 0.1f) return null;

        // Cross-section: w = sideways (0 = road face), y = up. Strip A runs up the road face, over the rounded edge and
        // along the top. Strip B is the back face. Normals are stored so the rounded edge shades smoothly.
        var pw = new List<float>(); var py = new List<float>();
        var pnx = new List<float>(); var pny = new List<float>(); var pv = new List<float>();
        void AddP(float pwv, float pyv, float nx, float ny, float vv) { pw.Add(pwv); py.Add(pyv); pnx.Add(nx); pny.Add(ny); pv.Add(vv); }
        AddP(0f, yb, -1f, 0f, 0f);
        AddP(0f, yt - R, -1f, 0f, yt - R - yb);
        float vAcc = yt - R - yb;
        float pwPrev = 0f, pyPrev = yt - R;
        const int roundSteps = 8;
        for (int j = 1; j <= roundSteps; j++)
        {
            float th = (180f - 90f * j / roundSteps) * Mathf.Deg2Rad;
            float w = R + R * Mathf.Cos(th), y = yt - R + R * Mathf.Sin(th);
            vAcc += Mathf.Sqrt((w - pwPrev) * (w - pwPrev) + (y - pyPrev) * (y - pyPrev));
            pwPrev = w; pyPrev = y;
            AddP(w, y, Mathf.Cos(th), Mathf.Sin(th), vAcc);
        }
        // A small eased arris against the paving leaves a fine bedding line.
        float heel = Mathf.Min(0.006f, k * 0.1f);
        vAcc += k - heel - pwPrev;
        AddP(k - heel, yt, 0f, 1f, vAcc);
        AddP(k - heel * 0.29f, yt - heel * 0.29f, 0.707f, 0.707f, vAcc + heel * 0.76f);
        AddP(k, yt - heel, 1f, 0f, vAcc + heel * 1.53f);
        int mA = pw.Count;                                  // points of strip A
        AddP(k, yt - heel, 1f, 0f, vAcc + heel * 1.53f);
        AddP(k, yb, 1f, 0f, vAcc + (yt - yb));
        int m = pw.Count;

        var verts = new List<Vector3>();
        var norms = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        void Sample(float dist, out Vector3 outPos, out Vector3 outAcross)
        {
            int seg = 0;
            while (seg < np - 2 && cum[seg + 1] < dist) seg++;
            float span = Mathf.Max(1e-5f, cum[seg + 1] - cum[seg]);
            float t = Mathf.Clamp01((dist - cum[seg]) / span);
            outPos = Vector3.Lerp(pts[seg], pts[seg + 1], t);
            outAcross = Vector3.Lerp(acr[seg], acr[seg + 1], t).normalized;
        }

        void Tri(int ia, int ib, int ic, Vector3 faceN)
        {
            bool ok = Vector3.Dot(Vector3.Cross(verts[ib] - verts[ia], verts[ic] - verts[ia]), faceN) > 0f;
            if (ok) { tris.Add(ia); tris.Add(ib); tris.Add(ic); }
            else { tris.Add(ia); tris.Add(ic); tris.Add(ib); }
        }

        float avg = Mathf.Max(0.3f, (kerbStoneLength.x + kerbStoneLength.y) * 0.5f);
        int stones = Mathf.Max(1, Mathf.RoundToInt(total / avg));
        var weights = new float[stones];
        float sum = 0f;
        for (int i = 0; i < stones; i++)
        {
            weights[i] = Mathf.Lerp(kerbStoneLength.x, kerbStoneLength.y, (float)srng.NextDouble());
            sum += weights[i];
        }

        float cursor = 0f;
        for (int si = 0; si < stones; si++)
        {
            float stoneLen = weights[si] * total / sum;
            float sa = cursor + kerbJoint * 0.5f;
            float sb = cursor + stoneLen - kerbJoint * 0.5f;
            cursor += stoneLen;
            if (sb - sa < 0.05f) continue;

            // Keep the scan continuous along a run. Recess each bed and
            // ease its arrises by a few millimetres, leaving the paving flush.
            float ease = Mathf.Min(0.13f * (sb - sa), 0.004f + 0.003f * (float)srng.NextDouble());
            float wear = 0.001f + 0.002f * (float)srng.NextDouble();
            var ss = new List<float> { sa, sa + ease };
            for (int i = 1; i < np - 1; i++) if (cum[i] > sa + 0.01f && cum[i] < sb - 0.01f) ss.Add(cum[i]);
            ss.Add(sb - ease);
            ss.Add(sb);

            int baseIdx = verts.Count;
            var ringTan = new List<Vector3>();
            var ringPos = new List<Vector3>();
            foreach (float s in ss)
            {
                Sample(s, out Vector3 p, out Vector3 a);
                ringPos.Add(p);
                float end = s == sa ? -1f : s == sb ? 1f : 0f;
                Vector3 tangent = (pts[np - 1] - pts[0]).normalized;
                tangent = (tangent - a * Vector3.Dot(a, tangent)).normalized;
                for (int j = 0; j < m; j++)
                {
                    float crown = j < mA ? 1f - pw[j] / k : 0f;
                    Vector3 n = a * pnx[j] + Vector3.up * pny[j];
                    float inset = Mathf.Abs(end) * ease * 0.72f * crown;
                    verts.Add(p + a * pw[j] + Vector3.up * (py[j] - wear * crown * pny[j]) - n * inset);
                    norms.Add((n + tangent * (end * 0.59f * crown)).normalized);
                    uvs.Add(new Vector2(s / metres, pv[j] / metres));
                }
            }
            for (int i = 0; i < ss.Count; i++)
            {
                Vector3 tan = (i < ss.Count - 1 ? ringPos[i + 1] - ringPos[i] : ringPos[i] - ringPos[i - 1]);
                tan.y = 0f;
                ringTan.Add(tan.normalized);
            }

            for (int i = 0; i < ss.Count - 1; i++)
            {
                for (int j = 0; j < m - 1; j++)
                {
                    if (j == mA - 1) continue; // strip A and strip B are not connected
                    int a0 = baseIdx + i * m + j, a1 = a0 + 1, b0 = a0 + m, b1 = b0 + 1;
                    Vector3 nrm = norms[a0] + norms[a1] + norms[b0] + norms[b1];
                    Tri(a0, b0, b1, nrm);
                    Tri(a0, b1, a1, nrm);
                }
            }

            // end caps: fan over the cross-section outline (strip A, then the bottom of the back face)
            for (int cap = 0; cap < 2; cap++)
            {
                int ri = cap == 0 ? 0 : ss.Count - 1;
                Vector3 capN = cap == 0 ? -ringTan[ri] : ringTan[ri];
                int cs = verts.Count;
                int outline = mA + 1;
                Vector3 centre = Vector3.zero;
                for (int j = 0; j < outline; j++)
                {
                    int pj = j < mA ? j : m - 1;
                    Vector3 p = verts[baseIdx + ri * m + pj];
                    verts.Add(p);
                    norms.Add(capN);
                    uvs.Add(new Vector2((ss[ri] + pw[pj]) / metres, (py[pj] - yb) / metres));
                    centre += p;
                }
                centre /= outline;
                verts.Add(centre); norms.Add(capN); uvs.Add(new Vector2((ss[ri] + 0.5f * k) / metres, 0.5f * (yt - yb) / metres));
                int ci = verts.Count - 1;
                for (int j = 0; j < outline; j++) Tri(ci, cs + j, cs + (j + 1) % outline, capN);
            }
        }
        if (verts.Count == 0) return null;

        // Granite channel stones. The centre drains slightly lower than the
        // street lip. Rolled edges bed into the asphalt on both straight and
        // curved runs. Keep the existing paving, granite and road materials.
        float gutter = np > 2 ? Mathf.Min(0.18f, total * 0.32f) : 0.18f;
        // Stop the transverse channel at the two existing street channels.
        float margin = trimChannelEnds ? gutter : 0f;
        float run = total - 2f * margin;
        int setts = Mathf.Max(1, Mathf.RoundToInt(run / 0.34f));
        var cuts = new List<float>(np + 4);
        for (int i = 0; i < setts; i++)
        {
            float start = margin + i * run / setts + 0.0025f;
            float stop = margin + (i + 1) * run / setts - 0.0025f;
            float high = 0.011f + 0.0015f * Mathf.Sin(i * 5.32f + pts[0].x + pts[0].z);
            cuts.Clear();
            cuts.Add(start); cuts.Add(start + 0.008f);
            for (int j = 1; j < np - 1; j++)
                if (cum[j] > start + 0.009f && cum[j] < stop - 0.009f) cuts.Add(cum[j]);
            cuts.Add(stop - 0.008f); cuts.Add(stop);
            foreach (float s in cuts)
            {
                Sample(s, out Vector3 p, out Vector3 across);
                float end = s == start ? -1f : s == stop ? 1f : 0f;
                Vector3 tangent = (pts[np-1] - pts[0]).normalized;
                tangent = (tangent - across * Vector3.Dot(across, tangent)).normalized;
                int first = verts.Count;
                void Bed(float w, float y, float slope)
                {
                    verts.Add(p - across * w + Vector3.up * (y - Mathf.Abs(end) * 0.013f));
                    norms.Add((Vector3.up + across * slope + tangent * end).normalized);
                    uvs.Add(new Vector2(s / metres, (w + 0.51f) / metres));
                }
                Bed(0f, -0.003f, 1f);
                Bed(0.009f, high - 0.002f, 0.16f);
                Bed(gutter * 0.38f, high - 0.005f, 0);
                Bed(gutter - 0.012f, high, -0.08f);
                Bed(gutter, -0.003f, -1f);
                if (s == start) continue;
                for (int j = first; j < first + 4; j++)
                {
                    Tri(j - 5, j, j + 1, Vector3.up);
                    Tri(j - 5, j + 1, j - 4, Vector3.up);
                }
            }
        }

        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var mesh = new Mesh { name = name };
        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = kerbMaterial;
        // A smooth continuous step for the player, with no catches in the beds.
        verts.Clear(); tris.Clear();
        for (int i = 0; i < np; i++)
        {
            int j = verts.Count;
            verts.Add(pts[i] + Vector3.up * yb);
            verts.Add(pts[i] + Vector3.up * yt);
            verts.Add(pts[i] + Vector3.up * yt + acr[i] * k);
            if (i == 0) continue;
            Tri(j - 3, j, j + 1, -acr[i]);
            Tri(j - 3, j + 1, j - 2, -acr[i]);
            Tri(j - 2, j + 1, j + 2, Vector3.up);
            Tri(j - 2, j + 2, j - 1, Vector3.up);
        }
        var step = new Mesh { name = name + "_Step" };
        step.SetVertices(verts);
        step.SetTriangles(tris, 0);
        go.AddComponent<MeshCollider>().sharedMesh = step;
        return go;
    }

    // A slab with some of its corners rounded (convex outline only). The outer kerbWidth along road edges and rounded
    // corners is left to the kerbstones. xmin..zmax is the slab, cx0..cz1 the whole cell (rounded corners start there).
    GameObject CreateRoundedSlab(string name, Transform parent, float xmin, float xmax, float zmin, float zmax,
                                 float cx0, float cx1, float cz0, float cz1, float rmm, float rpm, float rpp, float rmp)
    {
        var poly = new List<Vector2>();

        void AddCorner(int sx, int sz, float r, float cx, float cz)
        {
            if (r <= 0f) { poly.Add(new Vector2(cx, cz)); return; }
            float arcR = r - kerbWidth;
            Vector2 C = new Vector2(sx < 0 ? cx0 + r : cx1 - r, sz < 0 ? cz0 + r : cz1 - r);
            Vector2 tin, tout; // where the straight edges end, in counter-clockwise order
            if (sx < 0 && sz < 0) { tin = new Vector2(xmin, C.y); tout = new Vector2(C.x, zmin); }
            else if (sx > 0 && sz < 0) { tin = new Vector2(C.x, zmin); tout = new Vector2(xmax, C.y); }
            else if (sx > 0 && sz > 0) { tin = new Vector2(xmax, C.y); tout = new Vector2(C.x, zmax); }
            else { tin = new Vector2(C.x, zmax); tout = new Vector2(xmin, C.y); }
            float a0 = Mathf.Atan2(tin.y - C.y, tin.x - C.x) * Mathf.Rad2Deg;
            float a1 = Mathf.Atan2(tout.y - C.y, tout.x - C.x) * Mathf.Rad2Deg;
            float da = Mathf.DeltaAngle(a0, a1);
            const int N = KerbArcSteps;
            for (int i = 0; i <= N; i++)
            {
                float a = (a0 + da * i / N) * Mathf.Deg2Rad;
                poly.Add(C + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * arcR);
            }
        }

        AddCorner(-1, -1, rmm, xmin, zmin);
        AddCorner(1, -1, rpm, xmax, zmin);
        AddCorner(1, 1, rpp, xmax, zmax);
        AddCorner(-1, 1, rmp, xmin, zmax);

        Vector2 centroid = Vector2.zero;
        foreach (var p in poly) centroid += p;
        centroid /= poly.Count;
        return CreatePrism(name, parent, poly, centroid, 0f, sidewalkHeight,
                           sidewalkMaterial, sidewalkTextureMetres, kerbMaterial, kerbTextureMetres);
    }

    // Extruded outline with world-aligned UVs. The top fans out from fanOrigin, so the outline must be visible from it
    // (convex, or star-shaped around fanOrigin). Top face uses mat, the walls use sideMat (if given).
    GameObject CreatePrism(string name, Transform parent, List<Vector2> poly, Vector2 fanOrigin, float y0, float y1,
                           Material mat, float metres, Material sideMat, float sideMetres)
    {
        float area = 0f;
        for (int i = 0; i < poly.Count; i++)
        {
            Vector2 a = poly[i], b = poly[(i + 1) % poly.Count];
            area += a.x * b.y - b.x * a.y;
        }
        if (area < 0f) poly.Reverse(); // counter-clockwise seen from above

        bool two = sideMat != null;
        if (sideMetres <= 0f) sideMetres = metres;
        var verts = new List<Vector3>();
        var norms = new List<Vector3>();
        var uvs = new List<Vector2>();
        var trisTop = new List<int>();
        var trisSide = two ? new List<int>() : trisTop;

        void Tri(List<int> list, int ia, int ib, int ic, Vector3 faceN)
        {
            bool ok = Vector3.Dot(Vector3.Cross(verts[ib] - verts[ia], verts[ic] - verts[ia]), faceN) > 0f;
            if (ok) { list.Add(ia); list.Add(ib); list.Add(ic); }
            else { list.Add(ia); list.Add(ic); list.Add(ib); }
        }

        int cnt = poly.Count;
        int f = verts.Count;
        verts.Add(new Vector3(fanOrigin.x, y1, fanOrigin.y)); norms.Add(Vector3.up); uvs.Add(fanOrigin / metres);
        foreach (var p in poly) { verts.Add(new Vector3(p.x, y1, p.y)); norms.Add(Vector3.up); uvs.Add(p / metres); }
        for (int i = 0; i < cnt; i++) Tri(trisTop, f, f + 1 + i, f + 1 + (i + 1) % cnt, Vector3.up);

        for (int i = 0; i < cnt; i++)
        {
            Vector2 a = poly[i], b = poly[(i + 1) % cnt];
            Vector2 e = b - a;
            float el = e.magnitude;
            if (el < 1e-4f) continue;
            Vector2 ed = e / el;
            Vector3 n = new Vector3(ed.y, 0f, -ed.x); // outward for a counter-clockwise outline
            int s = verts.Count;
            verts.Add(new Vector3(a.x, y0, a.y)); verts.Add(new Vector3(b.x, y0, b.y));
            verts.Add(new Vector3(b.x, y1, b.y)); verts.Add(new Vector3(a.x, y1, a.y));
            for (int q = 0; q < 4; q++)
            {
                norms.Add(n);
                Vector3 v = verts[s + q];
                uvs.Add(new Vector2((v.x * ed.x + v.z * ed.y) / sideMetres, v.y / sideMetres));
            }
            Tri(trisSide, s, s + 1, s + 2, n);
            Tri(trisSide, s, s + 2, s + 3, n);
        }

        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var mesh = new Mesh { name = name };
        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetUVs(0, uvs);
        mesh.subMeshCount = two ? 2 : 1;
        mesh.SetTriangles(trisTop, 0);
        if (two) mesh.SetTriangles(trisSide, 1);
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        if (two) r.sharedMaterials = new[] { mat, sideMat };
        else r.sharedMaterial = mat;
        go.AddComponent<MeshCollider>().sharedMesh = mesh;
        return go;
    }

    // A box with a collider whose UVs are measured in metres, so a texture keeps its real-world size on
    // every face and lines up between neighbouring boxes. center is in this object's local space.
    // sideMat (optional): a second material for the four side faces, e.g. a plain concrete kerb under a paved top.
    GameObject CreateBox(string name, Transform parent, Vector3 center, Vector3 size, Material mat, float metresPerRepeat,
                         Material sideMat = null, float sideMetres = 0f)
    {
        if (!tileTextures || metresPerRepeat <= 0f)
        {
            var prim = GameObject.CreatePrimitive(PrimitiveType.Cube);
            prim.name = name;
            prim.transform.SetParent(parent, false);
            prim.transform.localScale = size;
            prim.transform.localPosition = center;
            if (mat != null) prim.GetComponent<Renderer>().sharedMaterial = mat;
            return prim;
        }

        bool twoMats = sideMat != null;
        if (sideMetres <= 0f) sideMetres = metresPerRepeat;

        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = center;

        var verts = new List<Vector3>(24);
        var normals = new List<Vector3>(24);
        var uvs = new List<Vector2>(24);
        var trisTopBottom = new List<int>(12);
        var trisSides = new List<int>(24);
        Vector3 hs = size * 0.5f;

        void Face(Vector3 n, Vector3 u, Vector3 v)
        {
            bool isSide = Mathf.Abs(n.y) < 0.5f;
            float metres = (isSide && twoMats) ? sideMetres : metresPerRepeat;
            Vector3 c = Vector3.Scale(n, hs);
            Vector3[] corners = { c - u - v, c - u + v, c + u + v, c + u - v };
            int start = verts.Count;
            foreach (var corner in corners)
            {
                verts.Add(corner);
                normals.Add(n);
                Vector3 pw = center + corner; // position relative to the generator, so tiles line up
                Vector2 uv;
                if (!isSide) uv = new Vector2(pw.x, pw.z);
                else if (Mathf.Abs(n.x) > 0.5f) uv = new Vector2(pw.z, pw.y);
                else uv = new Vector2(pw.x, pw.y);
                uvs.Add(uv / metres);
            }
            // Unity: front face = cross(b - a, c - a) points along the normal
            bool ok = Vector3.Dot(Vector3.Cross(corners[1] - corners[0], corners[2] - corners[0]), n) > 0f;
            var list = (isSide && twoMats) ? trisSides : trisTopBottom;
            if (ok) list.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
            else list.AddRange(new[] { start, start + 2, start + 1, start, start + 3, start + 2 });
        }

        Face(Vector3.up,      new Vector3(hs.x, 0, 0), new Vector3(0, 0, hs.z));
        Face(Vector3.down,    new Vector3(hs.x, 0, 0), new Vector3(0, 0, hs.z));
        Face(Vector3.right,   new Vector3(0, 0, hs.z), new Vector3(0, hs.y, 0));
        Face(Vector3.left,    new Vector3(0, 0, hs.z), new Vector3(0, hs.y, 0));
        Face(Vector3.forward, new Vector3(hs.x, 0, 0), new Vector3(0, hs.y, 0));
        Face(Vector3.back,    new Vector3(hs.x, 0, 0), new Vector3(0, hs.y, 0));

        var mesh = new Mesh { name = name };
        mesh.SetVertices(verts);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.subMeshCount = twoMats ? 2 : 1;
        mesh.SetTriangles(trisTopBottom, 0);
        if (twoMats) mesh.SetTriangles(trisSides, 1);
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();

        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        if (twoMats) r.sharedMaterials = new[] { mat, sideMat };
        else if (mat != null) r.sharedMaterial = mat;
        go.AddComponent<BoxCollider>(); // fits the mesh bounds
        return go;
    }

    void CreateGoal()
    {
        Vector3 pos = TilePos(GoalTile.x, GoalTile.y);
        var goal = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        goal.name = "Goal";
        goal.transform.SetParent(root, false);
        goal.transform.localPosition = pos + Vector3.up * 0.02f;
        float goalSize = GoalDiameter;
        goal.transform.localScale = new Vector3(goalSize, 0.02f, goalSize);
        goal.GetComponent<Renderer>().sharedMaterial = goalMaterial;

        // Trigger collider: can't be bumped into, but the gaze ray still hits it
        var col = goal.GetComponent<Collider>();
        col.isTrigger = true;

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
        barrier.layer = 2; // "Ignore Raycast" so gaze passes through it
        var box = barrier.AddComponent<BoxCollider>();

        // At the far end of the exit road, in the direction the road leaves the city
        float spanX = xs[GoalTile.x + 1] - xs[GoalTile.x];
        float spanZ = zs[GoalTile.y + 1] - zs[GoalTile.y];
        Vector3 centre = TilePos(GoalTile.x, GoalTile.y);
        if (GoalOut.y != 0)
        {
            barrier.transform.localPosition = centre + new Vector3(0f, 2.5f, spanZ * 0.5f * GoalOut.y);
            box.size = new Vector3(spanX, 5f, 0.5f);
        }
        else
        {
            barrier.transform.localPosition = centre + new Vector3(spanX * 0.5f * GoalOut.x, 2.5f, 0f);
            box.size = new Vector3(0.5f, 5f, spanZ);
        }
    }

    // The exit tile is a road, so CreateBlock never put a pavement or a
    // foundation under this house. Bridge the two footways at the doorstep.
    void CreateExitWall(Transform parent)
    {
        if (!realisticScale) return;
        Lot lot = ExitFootprint(out float face, out float landing);
        Vector3 centre = new Vector3((lot.xa + lot.xb) * 0.5f, 0f, (lot.za + lot.zb) * 0.5f);
        Vector3 footprint = new Vector3(lot.xb - lot.xa, 0f, lot.zb - lot.za);
        var foundation = CreateBox("ExitFoundation", parent,
            centre + Vector3.up * ((sidewalkHeight - 0.03f) * 0.5f),
            footprint + Vector3.up * (sidewalkHeight + 0.03f),
            kerbMaterial != null ? kerbMaterial : sidewalkMaterial, kerbTextureMetres);
        Tag(foundation, "ExitWall", AOICategory.Building, GoalTile);

        Vector3 across = new Vector3(GoalOut.x, 0f, GoalOut.y);
        Vector3 along = GoalOut.y != 0 ? Vector3.right : Vector3.forward;
        Vector3 edge = TilePos(GoalTile.x, GoalTile.y) + across * (face - landing);
        float kw = buildKerbs && kerbMaterial != null && kerbWidth < landing - 0.1f ? kerbWidth : 0f;
        Vector3 run = GoalOut.y != 0 ? Vector3.forward : Vector3.right;
        var walk = CreateBox("ExitLanding", parent,
            edge + across * ((landing + kw) * 0.5f) + Vector3.up * (sidewalkHeight * 0.5f),
            along * ExitRoadWidth + run * (landing - kw) + Vector3.up * sidewalkHeight,
            sidewalkMaterial, sidewalkTextureMetres, kerbMaterial, kerbTextureMetres);
        Tag(walk, walk.name, AOICategory.Sidewalk, GoalTile);
        if (kw > 0f)
        {
            Vector3 end = along * (ExitRoadWidth * 0.5f);
            var curb = BuildKerbPath("ExitKerb", parent, new List<Vector3> { edge - end, edge + end },
                new List<Vector3> { across, across }, new System.Random(seed), trimChannelEnds: true);
            if (curb != null) Tag(curb, walk.name, AOICategory.Sidewalk, GoalTile);
        }

        if (exitIsLot) return;
        float h = groundFloorHeight + 4f * floorHeight + roofAllowance;
        Material mat = runtimeBuildingMats[(GoalTile.x + GoalTile.y) % runtimeBuildingMats.Count];
        var wall = CreateBox("ExitWall", parent, centre + Vector3.up * (sidewalkHeight + h * 0.5f),
            footprint + Vector3.up * h, mat, buildingTextureMetres);
        Tag(wall, "ExitWall", AOICategory.Building, GoalTile);
    }

    // Invisible walls around the whole city: even if something were left open, nobody can leave the area.
    void CreateBoundaryWalls()
    {
        float x0, x1, z0, z1;
        CityExtents(out x0, out x1, out z0, out z1);
        const float gapOut = 1f, thick = 1f, high = 60f;

        var go = new GameObject("CityBoundary");
        go.transform.SetParent(root, false);
        go.layer = 2; // "Ignore Raycast" so gaze passes through it

        float cx = (x0 + x1) * 0.5f, cz = (z0 + z1) * 0.5f;
        float w = x1 - x0 + 2f * (gapOut + thick), d = z1 - z0 + 2f * (gapOut + thick);
        AddBoundary(go, new Vector3(cx, high * 0.5f, z1 + gapOut + thick * 0.5f), new Vector3(w, high, thick));
        AddBoundary(go, new Vector3(cx, high * 0.5f, z0 - gapOut - thick * 0.5f), new Vector3(w, high, thick));
        AddBoundary(go, new Vector3(x1 + gapOut + thick * 0.5f, high * 0.5f, cz), new Vector3(thick, high, d));
        AddBoundary(go, new Vector3(x0 - gapOut - thick * 0.5f, high * 0.5f, cz), new Vector3(thick, high, d));
    }

    static void AddBoundary(GameObject go, Vector3 centre, Vector3 size)
    {
        var box = go.AddComponent<BoxCollider>();
        box.center = centre;
        box.size = size;
    }

    void PlacePlayer()
    {
        if (xrOrigin == null) return;

        // Keeps the player inside the city (also in no-clip) and puts them back at the start if they ever fall out
        var containment = xrOrigin.GetComponent<CityContainment>();
        if (containment == null) containment = xrOrigin.gameObject.AddComponent<CityContainment>();
        containment.maze = this;

        // Face along the first open road
        Vector3 localDir = Vector3.forward;
        foreach (var d in N4)
            if (IsOpen(StartTile.x + d.x, StartTile.y + d.y)) { localDir = new Vector3(d.x, 0f, d.y); break; }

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
    internal Transform CityRoot => root;
    internal Bounds MapTileBounds(int x, int z)
    {
        var b = new Bounds(transform.TransformPoint(TilePos(x, z)), Vector3.zero);
        for (int i = 0; i < 4; i++)
            b.Encapsulate(transform.TransformPoint(xs[x + (i & 1)], 0f, zs[z + (i >> 1)]));
        return b;
    }
    /// <summary>True for cells outside the outline of the city (nothing is built there).</summary>
    public bool IsVoid(int x, int z) => InGrid(x, z) && voidCell != null && voidCell[x, z];

#if UNITY_EDITOR
    // Convenience: pick the default kerb material automatically if none is set
    void OnValidate()
    {
        if (kerbMaterial == null)
            kerbMaterial = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/TextureSets/KerbGranite.mat");
    }
#endif

    // True if a road tile touches this tile only at the corner (sx, sz = -1 or +1)
    bool Notch(int x, int z, int sx, int sz) => IsOpen(x + sx, z + sz) && !IsOpen(x + sx, z) && !IsOpen(x, z + sz);
    public TileType GetTileType(Vector2Int t) => InGrid(t.x, t.y) ? types[t.x, t.y] : TileType.Building;
    public int DistanceToGoal(Vector2Int t) => InGrid(t.x, t.y) ? distToGoal[t.x, t.y] : -1;

    /// <summary>True if the tile lies on at least one shortest route from start to goal.</summary>
    public bool IsOnShortestPath(Vector2Int t)
    {
        if (!IsOpen(t.x, t.y)) return false;
        int a = distFromStart[t.x, t.y], b = distToGoal[t.x, t.y];
        return a >= 0 && b >= 0 && a + b == ShortestPathTiles;
    }

    public Vector3 TilePos(int x, int z)
    {
        if (xs == null || zs == null || x < 0 || z < 0 || x >= gw || z >= gd) return new Vector3(x * tileSize, 0f, z * tileSize);
        return new Vector3(CentreX(x), 0f, CentreZ(z));
    }

    public Vector2Int WorldToTile(Vector3 world)
    {
        Vector3 local = transform.InverseTransformPoint(world);
        if (xs == null || zs == null) return new Vector2Int(Mathf.RoundToInt(local.x / tileSize), Mathf.RoundToInt(local.z / tileSize));
        return new Vector2Int(AxisIndex(xs, local.x), AxisIndex(zs, local.z));
    }

    /// <summary>Writes every tile with its type, position and distance info. Used for the analysis.</summary>
    public void WriteLayoutCsv(string path)
    {
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("tile_x,tile_z,centre_x,centre_z,type,is_landmark,on_shortest_path,steps_from_start,steps_to_goal,is_void,collectible");
        for (int z = 0; z < gd; z++)
            for (int x = 0; x < gw; x++)
            {
                var t = new Vector2Int(x, z);
                int ci = collectibleTiles.IndexOf(t);
                sb.Append(x).Append(',').Append(z).Append(',')
                  .Append(CentreX(x).ToString("0.###", c)).Append(',')
                  .Append(CentreZ(z).ToString("0.###", c)).Append(',')
                  .Append(types[x, z]).Append(',')
                  .Append(landmark[x, z] ? 1 : 0).Append(',')
                  .Append(IsOnShortestPath(t) ? 1 : 0).Append(',')
                  .Append(distFromStart[x, z]).Append(',')
                  .Append(distToGoal[x, z]).Append(',')
                  .Append(voidCell[x, z] ? 1 : 0).Append(',')
                  .Append(ci >= 0 ? $"Collectible_{ci + 1}" : "none").AppendLine();
            }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    // =====================================================================
    // Collectibles: placement and optimal route (from the functionality branch)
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

    // The seed the current layout settings build: the study map's seed, or the seed given to Generate(int)
    int LayoutSeed => seedOverride != int.MinValue ? seedOverride
                    : (map >= 1 && mapSeeds != null && map <= mapSeeds.Length) ? mapSeeds[map - 1] : seed;

    /// <summary>Computes difficulty measures for a seed with the current settings (the study-map settings if a map is
    /// selected), without building anything.</summary>
    public MazeStats ComputeStats(int s)
    {
        int keepSeed = seed, keepOverride = seedOverride;
        seedOverride = s;
        ApplyStudyMap();
        seed = s;
        rng = new System.Random(seed);
        gw = width * 2 + 1;
        gd = depth * 2 + 1;
        BuildShape();
        BuildAxes();
        CarveMaze();
        AnalyseLayout();
        PickLandmarks();
        PickCollectibleTiles();
        ComputeOptimalRoute();
        seed = keepSeed;
        seedOverride = keepOverride;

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
        Debug.Log(ComputeStats(LayoutSeed).ToString());
    }

    /// <summary>
    /// Searches for seeds whose mazes are as similar as possible to the current one
    /// (route length via all collectibles, direct route, dead ends, intersections)
    /// and prints the best 10. Uses the current size and collectible settings.
    /// </summary>
    [ContextMenu("Find Matched Seeds")]
    public void FindMatchedSeeds()
    {
        int current = LayoutSeed;
        MazeStats target = ComputeStats(current);
        quiet = true;
        var found = new List<(float score, MazeStats st)>();

        for (int s = seedSearchStart; s < seedSearchStart + seedSearchCount; s++)
        {
            if (s == current) continue;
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

        ComputeStats(current); // put the layout data back to the current seed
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

    static void RemoveComponent(Component c)
    {
        if (c == null) return;
        if (Application.isPlaying) Destroy(c); else DestroyImmediate(c);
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
        if (goalLockedMaterial == null) goalLockedMaterial = NewMat(new Color(0.5f, 0.15f, 0.15f));
        if (collectibleMaterial == null) collectibleMaterial = NewMat(new Color(1f, 0.8f, 0.1f));

        runtimeBuildingMats.Clear();
        if (buildingMaterials != null)
            foreach (var mat in buildingMaterials)
                if (mat != null) runtimeBuildingMats.Add(mat);

        if (runtimeBuildingMats.Count == 0)
        {
            // Muted Swedish facade tones (faded ochre, red, cream, sage, slate, greys). None is vivid, so no single
            // building pulls attention by colour alone, but neighbouring blocks no longer look alike.
            Color[] palette =
            {
                new Color(0.74f, 0.64f, 0.42f), new Color(0.60f, 0.36f, 0.31f),
                new Color(0.80f, 0.77f, 0.66f), new Color(0.56f, 0.62f, 0.54f),
                new Color(0.50f, 0.56f, 0.63f), new Color(0.62f, 0.59f, 0.54f),
                new Color(0.45f, 0.47f, 0.52f), new Color(0.68f, 0.47f, 0.38f),
                new Color(0.80f, 0.79f, 0.76f), new Color(0.45f, 0.40f, 0.38f)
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
