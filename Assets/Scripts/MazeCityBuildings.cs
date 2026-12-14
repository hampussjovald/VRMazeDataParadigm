using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

// Realistic city scale and blank buildings (Stockholm / Orebro proportions).
// This is a second part of MazeCityGenerator (partial class). The maze itself works the same: same kind of grid, same walls.
// What changes is the size of things:
//   - every street of the city (every row and column of crossings) is one of the Street Classes: a main street
//     (10 m road + 4 m footway each side = 18 m between the facades), a side street (13 m) or a narrow alley (6 m).
//     The street the player starts on is always a main street;
//   - block cells (even rows/columns) are a whole city block between two streets. Every block column and row picks
//     one of the Block Sizes (40 to 74 m by default). The outermost blocks are a single row of buildings;
//   - every block is one perimeter block (kvarter): a single ring of buildings about 13 m deep along its streets,
//     around its own courtyard (grass, gravel or paving). Where the maze closes a street, the street is built over: a
//     strip of buildings as wide as the street joins the two blocks next to it, and each keeps its own courtyard.
//     Some blocks are one big building instead, some courtyards have a small building in them. There are never two
//     rows of buildings back to back, so every building has a street in front of it;
//   - the ring is cut into separate plain boxes (lots). Every block has its own typical frontage (about 13 to 36 m), its
//     own height and two wall colours, so the blocks do not look alike;
//   - the maze does not have to fill the whole grid (Irregular Shape), see BuildShape in MazeCityGenerator.cs.
// Turn "Realistic Scale" off in the Inspector to get the old uniform tiles back.

public partial class MazeCityGenerator
{
    // =====================================================================
    // Settings
    // =====================================================================

    /// <summary>One kind of street: a main street, a side street or an alley.</summary>
    [System.Serializable]
    public struct StreetClass
    {
        [Tooltip("Only a label.")]
        public string name;
        [Tooltip("Width of the road surface in metres.")]
        public float road;
        [Tooltip("Footway on each side of the road (kerb to facade) in metres.")]
        public float sidewalk;
        [Tooltip("Relative chance that a street of the city gets this type.")]
        public float weight;
        [Tooltip("How much the maze prefers to keep this type open. High: the street runs through the city. Low: shortcuts and dead ends.")]
        public float keepOpen;
    }

    [Header("City scale (real-world metres)")]
    [Tooltip("On: street and block sizes follow a Stockholm / Orebro style city. Off: the old uniform tiles (Tile Size).")]
    public bool realisticScale = true;
    [Tooltip("The kinds of street. Every street of the city (every row and column of crossings) gets one of them. The facades stand road + 2 x sidewalk apart: 10 + 2 x 4 = 18 m for a main street, 7 + 2 x 3 = 13 m for a side street and 4 + 2 x 1 = 6 m for an alley (gr\u00e4nd).")]
    public StreetClass[] streetClasses =
    {
        new StreetClass { name = "Street (gata)", road = 10f, sidewalk = 4f, weight = 1f, keepOpen = 1f },
        new StreetClass { name = "Side street", road = 7f, sidewalk = 3f, weight = 1f, keepOpen = 1f },
        new StreetClass { name = "Alley (gr\u00e4nd)", road = 4f, sidewalk = 1f, weight = 1.8f, keepOpen = 1f },
    };
    [Tooltip("Depth of one building row. Courtyard-block apartment buildings are about 12-14 m deep.")]
    public float buildingDepth = 13f;
    [Tooltip("The sizes a city block can have, in metres from facade to facade (the building rows included). Anything under about 38 is one solid row of buildings, 40 and more is a ring of buildings around a courtyard. Every block column and block row picks one. The outermost blocks of the city are always a single row of buildings.")]
    public float[] blockSizes = { 36f, 44f, 52f, 62f };
    [Tooltip("A courtyard narrower than this is not made (that part of the block stays solid).")]
    public float minCourtyard = 12f;
    [Tooltip("Floor of every courtyard. Empty = grass, gravel or brick paving, picked per courtyard.")]
    public Material courtyardMaterial;
    [Tooltip("Share of the blocks that are one big building (a department store, an office block) instead of a ring around a courtyard.")]
    [Range(0f, 0.5f)] public float solidBlockChance = 0.12f;
    [Tooltip("Share of the larger courtyards that get a small building (g\u00e5rdshus) in them.")]
    [Range(0f, 1f)] public float innerBuildingChance = 0.4f;

    [Header("City outline")]
    [Tooltip("On: the maze fills only part of the width x depth grid, in a ragged but compact shape (a city is not a square). Off: the whole grid is used.")]
    public bool irregularShape = true;
    [Tooltip("Share of the width x depth crossings that belong to the city when the shape is irregular.")]
    [Range(0.4f, 1f)] public float shapeFill = 0.9f;

    [Header("Buildings (only with Realistic Scale)")]
    [Tooltip("Ground floor height in metres (shops and entrances are taller).")]
    public float groundFloorHeight = 4.2f;
    [Tooltip("Height of every upper storey in metres.")]
    public float floorHeight = 3.2f;
    [Tooltip("Attic / roof on top of the top storey in metres. 5 storeys then come to about 20 m, like Stockholm's stone city.")]
    public float roofAllowance = 3f;
    [Tooltip("Number of storeys of the first weight entry below.")]
    public int minStoreys = 3;
    [Tooltip("Relative chance of 3, 4, 5, 6, 7, 8 storeys for a whole building row. Stockholm's stone city is 5-6 storeys, so 4-6 dominates.")]
    public float[] storeyWeights = { 0.02f, 0.22f, 0.42f, 0.26f, 0.07f, 0.01f };
    [Tooltip("Buildings in the same row differ from the row's height by at most this many storeys (real cornice lines stay close).")]
    public int rowHeightSpread = 1;
    [Tooltip("Typical building frontage along the street in metres. Every block draws its own typical frontage from about 0.6 to 1.7 times this.")]
    public float lotTargetLength = 21f;
    [Tooltip("Hard limits for the frontage of one building in metres.")]
    public Vector2 lotLengthLimits = new Vector2(10f, 60f);
    [Tooltip("Buildings at the end of a row or on a corner are this much longer than the ones in the middle.")]
    public float cornerLotBonus = 1.25f;
    [Tooltip("Storeys of a landmark tower (only used if Landmark Count is above 0).")]
    public int landmarkStoreys = 12;

    // =====================================================================
    // Layout helpers: cells are not all the same size any more
    // =====================================================================

    float[] xs, zs;        // start coordinate of every column / row of cells (gw + 1 and gd + 1 entries)
    float[] sizeX, sizeZ;  // width of every column / depth of every row
    float shortestMetres;  // length of the shortest route in metres

    // The kinds of street and which one every street line got
    static readonly StreetClass[] DefaultStreetClasses =
    {
        new StreetClass { name = "Street", road = 10f, sidewalk = 4f, weight = 1f, keepOpen = 1f },
        new StreetClass { name = "Side street", road = 7f, sidewalk = 3f, weight = 1f, keepOpen = 1f },
        new StreetClass { name = "Alley", road = 4f, sidewalk = 1f, weight = 1.8f, keepOpen = 1f },
    };
    StreetClass[] classes;   // streetClasses, or the defaults if that list is empty
    int[] classX, classZ;    // kind of every street line (odd index of the grid); -1 for block lines
    float[] swX, swZ;        // footway width of every street line (0 for block lines)
    float minRoad;           // narrowest road of the city

    float MinCellSize => realisticScale ? minRoad : tileSize;

    float RoadOf(int c) => Mathf.Max(0.5f, classes[c].road);
    float FootwayOf(int c) => Mathf.Max(0f, classes[c].sidewalk);
    float TotalWidth(int c) => RoadOf(c) + 2f * FootwayOf(c);

    // Footway of street line i (0 for a block line or outside the grid)
    float FootwayOfLine(int[] cls, int i) => (cls != null && i >= 0 && i < cls.Length && cls[i] >= 0) ? FootwayOf(cls[i]) : 0f;

    // Draws a kind of street for every street line of one axis. Two alleys never follow each other, and there is always
    // at least one main street, so the city has a few wide streets with the alleys between them.
    int[] PickStreetClasses(int n, System.Random r)
    {
        var cls = new int[n];
        for (int i = 0; i < n; i++) cls[i] = -1;

        int widest = 0, narrowest = 0;
        float weightSum = 0f;
        for (int k = 0; k < classes.Length; k++)
        {
            if (TotalWidth(k) > TotalWidth(widest)) widest = k;
            if (TotalWidth(k) < TotalWidth(narrowest)) narrowest = k;
            weightSum += Mathf.Max(0f, classes[k].weight);
        }

        int lines = (n - 1) / 2;
        int prev = -1;
        for (int k = 0; k < lines; k++)
        {
            int pick = classes.Length - 1;
            if (weightSum > 0f)
            {
                float roll = (float)r.NextDouble() * weightSum;
                for (int q = 0; q < classes.Length; q++)
                {
                    roll -= Mathf.Max(0f, classes[q].weight);
                    if (roll <= 0f) { pick = q; break; }
                }
            }
            else pick = r.Next(classes.Length);

            if (pick == narrowest && prev == narrowest && narrowest != widest) pick = widest;
            cls[2 * k + 1] = pick;
            prev = pick;
        }

        bool hasWidest = false;
        for (int i = 0; i < n; i++) if (cls[i] == widest) hasWidest = true;
        if (!hasWidest && lines > 0) cls[2 * r.Next(lines) + 1] = widest;
        return cls;
    }

    // Street cells are one road wide (the kind of street decides). Block cells are a city block plus the footway of the
    // street on each side; the size of the block comes from Block Sizes, drawn from its own random stream so the maze
    // is not affected. There is no footway on the outer side of the outermost blocks.
    float PickCellSize(int i, int[] cls, System.Random r)
    {
        if (!realisticScale) return tileSize;
        if ((i & 1) == 1) return RoadOf(cls[i]);
        float side = (blockSizes != null && blockSizes.Length > 0) ? blockSizes[r.Next(blockSizes.Length)] : buildingDepth * 3f;
        if (i == 0 || i == cls.Length - 1) side = buildingDepth;   // the outer edge of the city is one row of buildings
        return Mathf.Max(side, buildingDepth) + FootwayOfLine(cls, i - 1) + FootwayOfLine(cls, i + 1);
    }

    void BuildAxes()
    {
        classes = (streetClasses != null && streetClasses.Length > 0) ? streetClasses : DefaultStreetClasses;
        minRoad = float.MaxValue;
        for (int k = 0; k < classes.Length; k++) minRoad = Mathf.Min(minRoad, RoadOf(k));

        var r = new System.Random(unchecked(seed * 104729 + 17));      // block sizes
        var rc = new System.Random(unchecked(seed * 7368787 + 101));   // kinds of street
        classX = realisticScale ? PickStreetClasses(gw, rc) : null;
        classZ = realisticScale ? PickStreetClasses(gd, rc) : null;

        // The two streets the player starts on are main streets, so the start is never in a narrow alley
        if (realisticScale)
        {
            int main = 0;
            for (int k = 1; k < classes.Length; k++)
                if (TotalWidth(k) > TotalWidth(main)) main = k;
            if (StartTile.x > 0 && StartTile.x < gw) classX[StartTile.x] = main;
            if (StartTile.y > 0 && StartTile.y < gd) classZ[StartTile.y] = main;
        }

        sizeX = new float[gw];
        sizeZ = new float[gd];
        swX = new float[gw];
        swZ = new float[gd];
        for (int i = 0; i < gw; i++) { sizeX[i] = PickCellSize(i, classX, r); swX[i] = FootwayOfLine(classX, i); }
        for (int i = 0; i < gd; i++) { sizeZ[i] = PickCellSize(i, classZ, r); swZ[i] = FootwayOfLine(classZ, i); }

        xs = new float[gw + 1];
        zs = new float[gd + 1];
        xs[0] = -sizeX[0] * 0.5f;
        zs[0] = -sizeZ[0] * 0.5f;
        for (int i = 0; i < gw; i++) xs[i + 1] = xs[i] + sizeX[i];
        for (int i = 0; i < gd; i++) zs[i + 1] = zs[i] + sizeZ[i];
    }

    /// <summary>The kinds of street, for the log: "9+2x3.5 / 6+2x2.5 / 4+2x1" (road + 2 x footway, in metres).</summary>
    public string StreetClassSummary
    {
        get
        {
            var cl = classes != null ? classes : DefaultStreetClasses;
            var sb = new System.Text.StringBuilder();
            for (int k = 0; k < cl.Length; k++)
            {
                if (k > 0) sb.Append(" / ");
                sb.Append(cl[k].road.ToString(CultureInfo.InvariantCulture)).Append("+2x").Append(cl[k].sidewalk.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
    }

    /// <summary>Which kind of street every street line got (index into the list), x lines then z lines, for the log.</summary>
    public string StreetLinesSummary
    {
        get
        {
            var sb = new System.Text.StringBuilder("x=");
            if (classX != null) for (int i = 1; i < classX.Length; i += 2) sb.Append(i > 1 ? "," : "").Append(classX[i]);
            sb.Append(" z=");
            if (classZ != null) for (int i = 1; i < classZ.Length; i += 2) sb.Append(i > 1 ? "," : "").Append(classZ[i]);
            return sb.ToString();
        }
    }

    // Local-space extent of everything that is built (cells outside the outline are left out)
    void CityExtents(out float x0, out float x1, out float z0, out float z1)
    {
        x0 = float.MaxValue; x1 = float.MinValue; z0 = float.MaxValue; z1 = float.MinValue;
        for (int x = 0; x < gw; x++)
            for (int z = 0; z < gd; z++)
            {
                if (voidCell[x, z]) continue;
                x0 = Mathf.Min(x0, xs[x]); x1 = Mathf.Max(x1, xs[x + 1]);
                z0 = Mathf.Min(z0, zs[z]); z1 = Mathf.Max(z1, zs[z + 1]);
            }
    }

    /// <summary>World-space box around everything that is built (the outline of the city). Used by overview cameras.</summary>
    public Bounds CityBounds
    {
        get
        {
            if (xs == null || zs == null || voidCell == null) return new Bounds(transform.position, Vector3.one * 100f);
            float x0, x1, z0, z1;
            CityExtents(out x0, out x1, out z0, out z1);
            var b = new Bounds(transform.TransformPoint(new Vector3(x0, 0f, z0)), Vector3.zero);
            b.Encapsulate(transform.TransformPoint(new Vector3(x1, 0f, z1)));
            return b;
        }
    }

    float CentreX(int x) => (xs[x] + xs[x + 1]) * 0.5f;
    float CentreZ(int z) => (zs[z] + zs[z + 1]) * 0.5f;

    // Index of the cell that contains v: -1 before the first cell, st.Length - 1 after the last one.
    static int AxisIndex(float[] st, float v)
    {
        if (v < st[0]) return -1;
        for (int i = 0; i < st.Length - 1; i++)
            if (v < st[i + 1]) return i;
        return st.Length - 1;
    }

    // Shortest route from start to goal in metres (Dijkstra over the open cells).
    float ComputeShortestMetres()
    {
        var dist = new float[gw, gd];
        var done = new bool[gw, gd];
        for (int x = 0; x < gw; x++)
            for (int z = 0; z < gd; z++)
                dist[x, z] = float.MaxValue;
        dist[StartTile.x, StartTile.y] = 0f;

        while (true)
        {
            int bx = -1, bz = -1;
            float best = float.MaxValue;
            for (int x = 0; x < gw; x++)
                for (int z = 0; z < gd; z++)
                    if (!done[x, z] && dist[x, z] < best) { best = dist[x, z]; bx = x; bz = z; }
            if (bx < 0) break;
            done[bx, bz] = true;

            foreach (var d in N4)
            {
                int nx = bx + d.x, nz = bz + d.y;
                if (!IsOpen(nx, nz)) continue;
                float step = d.x != 0 ? (sizeX[bx] + sizeX[nx]) * 0.5f : (sizeZ[bz] + sizeZ[nz]) * 0.5f;
                if (best + step < dist[nx, nz]) dist[nx, nz] = best + step;
            }
        }
        return dist[GoalTile.x, GoalTile.y];
    }

    // =====================================================================
    // Building footprint
    // =====================================================================
    // Footprint = every closed cell (outside the void) minus a footway-wide band around every road cell. The band is as
    // wide as the footway of the street the road cell belongs to (across the street: the cell of a column is dilated
    // along x, the cell of a row along z, a crossing both ways).
    // Inside it, every block gets a courtyard (see below), and the rest is the ring of buildings. Both are stored on compressed grids.

    float[] fpX, fpZ;
    bool[,] fpGrid;

    static float[] CleanBreaks(List<float> v, float lo, float hi)
    {
        v.Sort();
        var r = new List<float>();
        foreach (float f in v)
        {
            if (f < lo - 1e-4f || f > hi + 1e-4f) continue;
            if (r.Count > 0 && f - r[r.Count - 1] < 1e-3f) continue;
            r.Add(f);
        }
        return r.ToArray();
    }

    void BuildFootprint()
    {
        var bx = new List<float>(xs);
        var bz = new List<float>(zs);
        for (int i = 1; i < gw; i += 2) { bx.Add(xs[i] - swX[i]); bx.Add(xs[i + 1] + swX[i]); }
        for (int i = 1; i < gd; i += 2) { bz.Add(zs[i] - swZ[i]); bz.Add(zs[i + 1] + swZ[i]); }
        fpX = CleanBreaks(bx, xs[0], xs[gw]);
        fpZ = CleanBreaks(bz, zs[0], zs[gd]);

        int nx = fpX.Length - 1, nz = fpZ.Length - 1;
        fpGrid = new bool[nx, nz];
        for (int i = 0; i < nx; i++)
        {
            float cx = (fpX[i] + fpX[i + 1]) * 0.5f;
            int ix = AxisIndex(xs, cx);
            for (int j = 0; j < nz; j++)
            {
                float cz = (fpZ[j] + fpZ[j + 1]) * 0.5f;
                int iz = AxisIndex(zs, cz);
                if (ix < 0 || iz < 0 || ix >= gw || iz >= gd || open[ix, iz] || voidCell[ix, iz]) continue;

                bool ok = true;
                for (int dx = -1; dx <= 1 && ok; dx++)
                    for (int dz = -1; dz <= 1 && ok; dz++)
                    {
                        int ox = ix + dx, oz = iz + dz;
                        if (!IsOpen(ox, oz)) continue;
                        float sx = (ox & 1) == 1 ? swX[ox] : 0f;
                        float sz = (oz & 1) == 1 ? swZ[oz] : 0f;
                        if (cx > xs[ox] - sx && cx < xs[ox + 1] + sx && cz > zs[oz] - sz && cz < zs[oz + 1] + sz) ok = false;
                    }
                fpGrid[i, j] = ok;
            }
        }
    }

    // Cover the cells that are true in g with rectangles that do not overlap. Each is (xa, xb, za, zb).
    static List<Vector4> DecomposeGrid(float[] gx, float[] gz, bool[,] g)
    {
        int nx = gx.Length - 1, nz = gz.Length - 1;
        var used = new bool[nx, nz];
        var rects = new List<Vector4>();
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                if (!g[i, j] || used[i, j]) continue;
                int j2 = j;
                while (j2 + 1 < nz && g[i, j2 + 1] && !used[i, j2 + 1]) j2++;
                int i2 = i;
                while (i2 + 1 < nx)
                {
                    bool all = true;
                    for (int k = j; k <= j2; k++)
                        if (!g[i2 + 1, k] || used[i2 + 1, k]) { all = false; break; }
                    if (!all) break;
                    i2++;
                }
                for (int a = i; a <= i2; a++)
                    for (int b = j; b <= j2; b++)
                        used[a, b] = true;
                rects.Add(new Vector4(gx[i], gx[i2 + 1], gz[j], gz[j2 + 1]));
            }
        return rects;
    }

    // Index of the cell of a break list that contains v (clamped to the first / last cell)
    static int CellIndex(float[] st, float v)
    {
        int n = st.Length - 1;
        if (v <= st[0]) return 0;
        if (v >= st[n]) return n - 1;
        int lo = 0, hi = n - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (st[mid] <= v) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    // =====================================================================
    // Blocks and courtyards
    // =====================================================================
    // Every block cell of the maze grid is one city block (kvarter): a ring of buildings, one building depth thick,
    // along its streets around its own courtyard. Where the maze closed a street, that street is built over: a strip of
    // buildings as wide as the street (facade to facade) joins the two blocks next to it, and each block keeps its own
    // courtyard. A block too small for a courtyard (and the single row along the edge of the city) is solid, and some
    // blocks are one big building on purpose.

    int blockCount;                       // one block per block cell (even column, even row) of the grid
    int[] blockMatA, blockMatB;           // the two wall materials of every block
    bool[] blockSolid;                    // blocks that are one big building instead of a ring
    float[] ringX, ringZ;                 // break lists of the grid below (footprint breaks plus the courtyard edges)
    bool[,] ringGrid;                     // true = a building stands here
    float[] cyX, cyZ;                     // break lists of the courtyard grid
    bool[,] cyGrid;                       // true = open courtyard
    readonly List<Vector4> courtyardRects = new List<Vector4>();   // (xa, xb, za, zb) of every courtyard
    readonly List<int> courtyardBlocks = new List<int>();          // the block of every courtyard

    int BlockOfCell(int x, int z) => (x / 2) * ((gd + 1) / 2) + z / 2;

    // The block a point of the plan belongs to: the block cell it is in, or for a built-over street the block cell before it
    int BlockAt(float x, float z)
    {
        int ix = Mathf.Clamp(AxisIndex(xs, x), 0, gw - 1) & ~1;
        int iz = Mathf.Clamp(AxisIndex(zs, z), 0, gd - 1) & ~1;
        return BlockOfCell(ix, iz);
    }

    // How far the courtyard of block cell (x, z) stays away from the edge of the cell on the side (dx, dz). Next to a street
    // that is open: the footway, then the building row. Next to a street the maze closed: the footway plus a little more if
    // the built-over street is narrower than a building is deep. At the edge of the city there is no footway.
    float CourtyardInset(int x, int z, int dx, int dz)
    {
        int nx = x + dx, nz = z + dz;
        if (!InGrid(nx, nz) || voidCell[nx, nz]) return buildingDepth;
        float sw = dx != 0 ? swX[nx] : swZ[nz];
        if (IsOpen(nx, nz)) return sw + buildingDepth;
        float road = dx != 0 ? xs[nx + 1] - xs[nx] : zs[nz + 1] - zs[nz];
        return sw + Mathf.Max(0f, buildingDepth - (road + 2f * sw)) * 0.5f;
    }

    // One courtyard for every block that is big enough, except the blocks that are one big building
    void BuildCourtyards()
    {
        courtyardRects.Clear();
        courtyardBlocks.Clear();
        blockCount = ((gw + 1) / 2) * ((gd + 1) / 2);
        blockSolid = new bool[blockCount];
        var r = new System.Random(unchecked(seed * 2750159 + 91));

        for (int x = 0; x < gw; x += 2)
            for (int z = 0; z < gd; z += 2)
            {
                if (voidCell[x, z]) continue;
                float xa = xs[x] + CourtyardInset(x, z, -1, 0), xb = xs[x + 1] - CourtyardInset(x, z, 1, 0);
                float za = zs[z] + CourtyardInset(x, z, 0, -1), zb = zs[z + 1] - CourtyardInset(x, z, 0, 1);
                if (xb - xa < minCourtyard - 0.01f || zb - za < minCourtyard - 0.01f) continue;
                int block = BlockOfCell(x, z);
                if (r.NextDouble() < solidBlockChance) { blockSolid[block] = true; continue; }
                courtyardRects.Add(new Vector4(xa, xb, za, zb));
                courtyardBlocks.Add(block);
            }

        // The courtyards on a compressed grid, like the footprint
        float x0 = fpX[0], x1 = fpX[fpX.Length - 1], z0 = fpZ[0], z1 = fpZ[fpZ.Length - 1];
        var bx = new List<float> { x0, x1 };
        var bz = new List<float> { z0, z1 };
        foreach (Vector4 q in courtyardRects) { bx.Add(q.x); bx.Add(q.y); bz.Add(q.z); bz.Add(q.w); }
        cyX = CleanBreaks(bx, x0, x1);
        cyZ = CleanBreaks(bz, z0, z1);
        cyGrid = new bool[cyX.Length - 1, cyZ.Length - 1];
        for (int i = 0; i < cyX.Length - 1; i++)
        {
            float cx = (cyX[i] + cyX[i + 1]) * 0.5f;
            for (int j = 0; j < cyZ.Length - 1; j++)
            {
                float cz = (cyZ[j] + cyZ[j + 1]) * 0.5f;
                foreach (Vector4 q in courtyardRects)
                    if (cx > q.x && cx < q.y && cz > q.z && cz < q.w) { cyGrid[i, j] = true; break; }
            }
        }
        SplitRing();
    }

    // Strips thinner than this are not houses: they are joined to the house next to them.
    const float SliverThickness = 6f;

    static float Thickness(Vector4 q) => Mathf.Min(q.y - q.x, q.w - q.z);

    // The rectangles of the building ring. The decomposition sometimes leaves a strip a few metres wide beside a building
    // (where the footways of two different streets cut into the ring). Such a strip is joined to the building next to it: that
    // building is cut at the ends of the strip and the middle piece grows to take the strip in.
    // (Strips must never become open ground instead: on the outline that would be a hole in the wall.)
    List<Vector4> RingRects()
    {
        var rects = DecomposeGrid(ringX, ringZ, ringGrid);
        float thinnest = SliverThickness;
        const float e = 0.01f;

        for (int pass = 0; pass < 100; pass++)
        {
            bool changed = false;
            for (int si = 0; si < rects.Count && !changed; si++)
            {
                Vector4 s = rects[si];
                if (Thickness(s) >= thinnest) continue;
                bool alongZ = (s.w - s.z) >= (s.y - s.x);   // a strip that runs along z

                for (int ni = 0; ni < rects.Count; ni++)
                {
                    if (ni == si) continue;
                    Vector4 n = rects[ni];
                    if (Thickness(n) < thinnest) continue;

                    var pieces = new List<Vector4>(3);
                    if (alongZ)
                    {
                        if (n.z > s.z + e || n.w < s.w - e) continue;                          // n covers the whole strip
                        if (Mathf.Abs(n.y - s.x) > e && Mathf.Abs(s.y - n.x) > e) continue;   // and touches it along its side
                        if (n.z < s.z - e) pieces.Add(new Vector4(n.x, n.y, n.z, s.z));
                        if (n.w > s.w + e) pieces.Add(new Vector4(n.x, n.y, s.w, n.w));
                        pieces.Add(new Vector4(Mathf.Min(n.x, s.x), Mathf.Max(n.y, s.y), s.z, s.w));
                    }
                    else
                    {
                        if (n.x > s.x + e || n.y < s.y - e) continue;
                        if (Mathf.Abs(n.w - s.z) > e && Mathf.Abs(s.w - n.z) > e) continue;
                        if (n.x < s.x - e) pieces.Add(new Vector4(n.x, s.x, n.z, n.w));
                        if (n.y > s.y + e) pieces.Add(new Vector4(s.y, n.y, n.z, n.w));
                        pieces.Add(new Vector4(s.x, s.y, Mathf.Min(n.z, s.z), Mathf.Max(n.w, s.w)));
                    }

                    rects.RemoveAt(Mathf.Max(si, ni));
                    rects.RemoveAt(Mathf.Min(si, ni));
                    rects.AddRange(pieces);
                    changed = true;
                    break;
                }
            }
            if (!changed) break;
        }
        return rects;
    }

    // Split the footprint along the courtyard edges; the pieces outside every courtyard are the ring of buildings
    void SplitRing()
    {
        var bx = new List<float>(fpX);
        var bz = new List<float>(fpZ);
        bx.AddRange(cyX);
        bz.AddRange(cyZ);
        ringX = CleanBreaks(bx, fpX[0], fpX[fpX.Length - 1]);
        ringZ = CleanBreaks(bz, fpZ[0], fpZ[fpZ.Length - 1]);

        int mx = ringX.Length - 1, mz = ringZ.Length - 1;
        ringGrid = new bool[mx, mz];
        for (int i = 0; i < mx; i++)
        {
            float cx = (ringX[i] + ringX[i + 1]) * 0.5f;
            int fi = CellIndex(fpX, cx), ci = CellIndex(cyX, cx);
            for (int j = 0; j < mz; j++)
            {
                float cz = (ringZ[j] + ringZ[j + 1]) * 0.5f;
                if (!fpGrid[fi, CellIndex(fpZ, cz)]) continue;
                ringGrid[i, j] = !cyGrid[ci, CellIndex(cyZ, cz)];
            }
        }
    }

    // =====================================================================
    // Lots (individual buildings)
    // =====================================================================

    sealed class Lot
    {
        public float xa, xb, za, zb;
        public int rect;        // which footprint rectangle (building row) this lot was cut from
        public int block;       // which block it belongs to
        public int storeys, mat;
        public bool landmark;
        public bool sliver;     // a strip too thin to be a house: it copies the house it leans against
        public bool inner;      // a small building inside a courtyard
    }

    void StoreyRange(out int lo, out int hi)
    {
        int count = storeyWeights != null ? storeyWeights.Length : 0;
        lo = minStoreys;
        hi = count > 0 ? minStoreys + count - 1 : minStoreys + 3;
    }

    // Height of a whole building row, drawn from the storey odds
    int PickRowStoreys(System.Random r)
    {
        int count = storeyWeights != null ? storeyWeights.Length : 0;
        if (count == 0) return 5;
        int lo, hi;
        StoreyRange(out lo, out hi);

        float total = 0f;
        for (int i = 0; i < count; i++) total += Mathf.Max(0f, storeyWeights[i]);
        if (total <= 0f) return 5;
        float roll = (float)r.NextDouble() * total;
        for (int i = 0; i < count; i++)
        {
            roll -= Mathf.Max(0f, storeyWeights[i]);
            if (roll <= 0f) return minStoreys + i;
        }
        return hi;
    }

    // Height of one building: close to its row's height, often the same as its neighbour along the street
    int PickLotStoreys(System.Random r, int rowStoreys, int previous)
    {
        int lo, hi;
        StoreyRange(out lo, out hi);
        int spread = Mathf.Max(0, rowHeightSpread);
        int s = (previous > 0 && r.NextDouble() < 0.5) ? previous : rowStoreys + r.Next(-spread, spread + 1);
        return Mathf.Clamp(s, lo, hi);
    }

    // True if the two lots touch along a stretch of wall (not just at a corner point)
    static bool SharesEdge(Lot a, Lot b)
    {
        const float e = 0.01f;
        float ox = Mathf.Min(a.xb, b.xb) - Mathf.Max(a.xa, b.xa);
        float oz = Mathf.Min(a.zb, b.zb) - Mathf.Max(a.za, b.za);
        bool touchX = Mathf.Abs(a.xb - b.xa) < e || Mathf.Abs(b.xb - a.xa) < e;
        bool touchZ = Mathf.Abs(a.zb - b.za) < e || Mathf.Abs(b.zb - a.za) < e;
        return (touchX && oz > 0.5f) || (touchZ && ox > 0.5f);
    }

    // Where two building rows meet at a corner, the corner would read as one L-shaped building if both parts had the
    // same height and colour. Give every lot a different colour and a different height (one storey, two at most, the
    // way neighbouring houses of different age differ) than the lots of the other rows that touch it.
    void SeparateNeighbours(List<Lot> lots, int matCount, System.Random r)
    {
        int lo, hi;
        StoreyRange(out lo, out hi);
        int[] steps = { 1, 2 };

        for (int i = 0; i < lots.Count; i++)
        {
            Lot a = lots[i];
            if (a.sliver) continue;
            var storeysTaken = new HashSet<int>();
            var matsTaken = new HashSet<int>();
            for (int j = 0; j < lots.Count; j++)
            {
                if (j == i) continue;
                Lot b = lots[j];
                if (b.sliver || b.rect == a.rect || !SharesEdge(a, b)) continue;
                storeysTaken.Add(b.storeys);
                matsTaken.Add(b.mat);
            }

            if (storeysTaken.Contains(a.storeys))
            {
                int dir = r.NextDouble() < 0.5 ? 1 : -1;
                bool done = false;
                foreach (int step in steps)
                {
                    for (int side = 0; side < 2 && !done; side++)
                    {
                        int s = a.storeys + (side == 0 ? dir : -dir) * step;
                        if (s < lo || s > hi || storeysTaken.Contains(s)) continue;
                        a.storeys = s;
                        done = true;
                    }
                    if (done) break;
                }
            }

            if (matsTaken.Contains(a.mat) && blockMatA != null && a.block >= 0 && a.block < blockMatA.Length)
            {
                // a neighbouring row in another colour: the block's other wall material
                int other = a.mat == blockMatA[a.block] ? blockMatB[a.block] : blockMatA[a.block];
                if (!matsTaken.Contains(other)) a.mat = other;
            }
        }
    }

    // Length of the wall two lots share (0 if they only touch at a corner)
    static float ContactLength(Lot a, Lot b)
    {
        const float e = 0.01f;
        float ox = Mathf.Min(a.xb, b.xb) - Mathf.Max(a.xa, b.xa);
        float oz = Mathf.Min(a.zb, b.zb) - Mathf.Max(a.za, b.za);
        bool touchX = Mathf.Abs(a.xb - b.xa) < e || Mathf.Abs(b.xb - a.xa) < e;
        bool touchZ = Mathf.Abs(a.zb - b.za) < e || Mathf.Abs(b.zb - a.za) < e;
        if (touchX && oz > 0.5f) return oz;
        if (touchZ && ox > 0.5f) return ox;
        return 0f;
    }

    // A sliver takes the height and colour of the house it shares the longest wall with, so it reads as part of that house.
    void LinkSlivers(List<Lot> lots)
    {
        foreach (Lot a in lots)
        {
            if (!a.sliver) continue;
            Lot best = null;
            float bestLength = 0f;
            foreach (Lot b in lots)
            {
                if (b == a || b.sliver) continue;
                float len = ContactLength(a, b);
                if (len > bestLength) { bestLength = len; best = b; }
            }
            if (best == null) continue;
            a.storeys = best.storeys;
            a.mat = best.mat;
            a.rect = best.rect;
        }
    }

    List<Lot> MakeLots()
    {
        var r = new System.Random(unchecked(seed * 7919 + 12345));   // own random stream: the maze itself is not affected
        var lots = new List<Lot>();
        int matCount = Mathf.Max(1, runtimeBuildingMats.Count);
        int rectIndex = 0;

        // Every block gets its own look: two wall colours, one typical height and its own typical frontage (from narrow
        // town houses to wide ones), so a block reads as one block and no two blocks look alike
        int blocks = Mathf.Max(1, blockCount);
        blockMatA = new int[blocks];
        blockMatB = new int[blocks];
        var blockStoreys = new int[blocks];
        var blockFrontage = new float[blocks];
        float[] frontageScale = { 0.6f, 0.8f, 1f, 1.3f, 1.7f };
        for (int b = 0; b < blocks; b++)
        {
            blockStoreys[b] = PickRowStoreys(r);
            blockMatA[b] = r.Next(matCount);
            blockMatB[b] = matCount > 1 ? (blockMatA[b] + 1 + r.Next(matCount - 1)) % matCount : blockMatA[b];
            blockFrontage[b] = lotTargetLength * frontageScale[r.Next(frontageScale.Length)];
        }

        foreach (Vector4 q in RingRects())
        {
            float lx = q.y - q.x, lz = q.w - q.z;
            bool alongX = lx >= lz;
            float length = alongX ? lx : lz;
            float thick = alongX ? lz : lx;
            bool sliver = thick < SliverThickness;
            int block = Mathf.Clamp(BlockAt((q.x + q.y) * 0.5f, (q.z + q.w) * 0.5f), 0, blocks - 1);
            bool solid = blockSolid != null && block < blockSolid.Length && blockSolid[block];

            // Never two rows of buildings back to back (the back row would have no street in front of it): a block
            // too thin for a courtyard is one solid row of buildings that reaches from street to street. Only a piece
            // much deeper than that is split.
            int rows = 1;
            if (!sliver && !solid && thick > 3f * buildingDepth)
                rows = Mathf.Max(2, Mathf.RoundToInt(thick / (2f * buildingDepth)));

            for (int row = 0; row < rows; row++)
            {
                float t0 = thick * row / rows, t1 = thick * (row + 1) / rows;

                int n = 1;
                if (!sliver)
                {
                    float target = solid ? Mathf.Max(40f, lotTargetLength * 2f) : blockFrontage[block];
                    float lo = Mathf.Clamp(0.7f * target, lotLengthLimits.x, lotLengthLimits.y);
                    float hi = Mathf.Clamp(1.45f * target, lotLengthLimits.x, lotLengthLimits.y);
                    n = Mathf.Max(1, Mathf.RoundToInt(length / target));
                    while (n > 1 && length / n < lo) n--;
                    while (length / n > hi) n++;
                }

                // End and corner buildings are longer than the ones in the middle of a row
                var w = new float[n];
                float sum = 0f;
                for (int i = 0; i < n; i++)
                {
                    w[i] = 0.8f + 0.45f * (float)r.NextDouble();
                    if (n > 1 && (i == 0 || i == n - 1)) w[i] *= Mathf.Max(1f, cornerLotBonus);
                    sum += w[i];
                }

                int rowStoreys = blockStoreys[block];
                float pos = 0f;
                int prevStoreys = -1;
                for (int i = 0; i < n; i++)
                {
                    float a = pos, c = pos + length * w[i] / sum;
                    pos = c;

                    var lot = new Lot();
                    if (alongX) { lot.xa = q.x + a; lot.xb = q.x + c; lot.za = q.z + t0; lot.zb = q.z + t1; }
                    else { lot.xa = q.x + t0; lot.xb = q.x + t1; lot.za = q.z + a; lot.zb = q.z + c; }
                    lot.rect = rectIndex;
                    lot.block = block;
                    lot.sliver = sliver;
                    lot.storeys = PickLotStoreys(r, rowStoreys, prevStoreys);
                    prevStoreys = lot.storeys;
                    lot.mat = r.NextDouble() < 0.7 ? blockMatA[lot.block] : blockMatB[lot.block];
                    lots.Add(lot);
                }
                rectIndex++;
            }
        }

        SeparateNeighbours(lots, matCount, r);
        LinkSlivers(lots);

        // Landmark cells become towers
        if (landmarkCount > 0)
            for (int x = 0; x < gw; x++)
                for (int z = 0; z < gd; z++)
                {
                    if (!landmark[x, z]) continue;
                    float cx = CentreX(x), cz = CentreZ(z);
                    foreach (var lot in lots)
                        if (cx >= lot.xa && cx <= lot.xb && cz >= lot.za && cz <= lot.zb)
                        {
                            lot.landmark = true;
                            lot.storeys = Mathf.Max(lot.storeys, landmarkStoreys);
                            break;
                        }
                }

        // A small building (g\u00e5rdshus) in some of the bigger courtyards, well away from the ring
        for (int c = 0; c < courtyardRects.Count; c++)
        {
            Vector4 q = courtyardRects[c];
            float w = q.y - q.x, d = q.w - q.z;
            if (w < 26f || d < 22f || r.NextDouble() >= innerBuildingChance) continue;
            float iw = Mathf.Min(w - 12f, Mathf.Lerp(9f, 20f, (float)r.NextDouble()));
            float id = Mathf.Min(d - 12f, Mathf.Lerp(7f, 12f, (float)r.NextDouble()));
            if (iw < 6f || id < 6f) continue;
            var lot = new Lot();
            lot.xa = q.x + 6f + (float)r.NextDouble() * (w - 12f - iw);
            lot.xb = lot.xa + iw;
            lot.za = q.z + 6f + (float)r.NextDouble() * (d - 12f - id);
            lot.zb = lot.za + id;
            lot.rect = -1;
            lot.block = Mathf.Clamp(courtyardBlocks[c], 0, blocks - 1);
            lot.storeys = r.Next(2, 4);
            lot.mat = blockMatA[lot.block];
            lot.inner = true;
            lots.Add(lot);
        }
        return lots;
    }

    // The floor of every courtyard: a thin slab on top of the sidewalk slab (grass, gravel or brick paving), so a
    // courtyard is not mistaken for a street
    void BuildCourtyardFloors(Transform parent)
    {
        if (courtyardRects.Count == 0) return;
        Material[] kinds = null;
        if (courtyardMaterial == null)
            kinds = new[] { NewMat(new Color(0.34f, 0.44f, 0.27f)), NewMat(new Color(0.66f, 0.60f, 0.47f)), NewMat(new Color(0.55f, 0.37f, 0.31f)) };
        var r = new System.Random(unchecked(seed * 6700417 + 31));
        for (int i = 0; i < courtyardRects.Count; i++)
        {
            Vector4 q = courtyardRects[i];
            Material floor = courtyardMaterial;
            if (floor == null)
            {
                double roll = r.NextDouble();
                floor = roll < 0.55 ? kinds[0] : (roll < 0.8 ? kinds[1] : kinds[2]);
            }
            CreateBox("Courtyard_" + (i + 1), parent,
                new Vector3((q.x + q.y) * 0.5f, sidewalkHeight + 0.015f, (q.z + q.w) * 0.5f),
                new Vector3(q.y - q.x, 0.03f, q.w - q.z),
                floor, 0f);
        }
    }

    // Every lot is one plain box with a flat roof, in the same muted colours as the old buildings.
    void BuildBuildings(Transform parent)
    {
        BuildFootprint();
        BuildCourtyards();
        List<Lot> lots = MakeLots();
        float y0 = sidewalkHeight;

        for (int i = 0; i < lots.Count; i++)
        {
            Lot lot = lots[i];
            int n = Mathf.Max(1, lot.storeys);
            float h = groundFloorHeight + (n - 1) * floorHeight + roofAllowance;
            string id = (lot.landmark ? "Landmark_" : (lot.inner ? "Outbuilding_" : "Building_")) + (i + 1);
            Material mat = lot.landmark ? landmarkMaterial : runtimeBuildingMats[Mathf.Clamp(lot.mat, 0, runtimeBuildingMats.Count - 1)];
            if (!lot.inner) CollectAlleyFaces(lot.xa, lot.xb, lot.za, lot.zb, y0 + h);   // walls that look onto an alley get a soft shade

            float cx = (lot.xa + lot.xb) * 0.5f, cz = (lot.za + lot.zb) * 0.5f;
            var go = CreateBox(id, parent,
                new Vector3(cx, y0 + h * 0.5f, cz),
                new Vector3(lot.xb - lot.xa, h, lot.zb - lot.za),
                mat, buildingTextureMetres);

            var tile = new Vector2Int(
                Mathf.Clamp(AxisIndex(xs, cx), 0, gw - 1),
                Mathf.Clamp(AxisIndex(zs, cz), 0, gd - 1));
            Tag(go, id, lot.landmark ? AOICategory.Landmark : AOICategory.Building, tile);
        }

        BuildCourtyardFloors(parent);
    }
}
