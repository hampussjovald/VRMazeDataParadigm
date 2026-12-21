using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

// Realistic city scale and blank buildings (Stockholm / Orebro proportions).
// This is a second part of MazeCityGenerator (partial class). The maze itself works the same: same kind of grid, same walls.
// What changes is the size of things:
//   - every street of the city (every row and column of crossings) is one of the Street Classes: a main street
//     (by default only one kind: 4 m road + 1 m footway each side = 6 m between the facades, a narrow street everywhere).
//     The street the player starts on is always a main street;
//   - block cells (even rows/columns) are a whole city block between two streets. Every block column and row picks
//     one of the Block Sizes (4 to 5 m by default). The outermost blocks are a single row of buildings;
//   - every block is one perimeter block (kvarter): a single ring of buildings about 13 m deep along its streets,
//     around its own courtyard (grass, gravel or paving). Where the maze closes a street, the street is built over: a
//     strip of buildings as wide as the street joins the two blocks next to it, and each keeps its own courtyard.
//     Some blocks are one big building instead, some courtyards have a small building in them. There are never two
//     rows of buildings back to back, so every building has a street in front of it;
//   - the ring is cut into separate plain boxes (lots). Every block has its own typical frontage (about 13 to 36 m), its
//     own height and two wall colours, so the blocks do not look alike;
//   - the maze does not have to fill the whole grid (Irregular Shape), see BuildShape in MazeCityGenerator.cs.
//   - windows and doors on the walls are put there by MazeCityDecor.cs (Decor Enabled).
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
    [Tooltip("The kinds of street. Every street of the city (every row and column of crossings) gets one of them. The facades stand road + 2 x sidewalk apart: By default there is one kind only: 4 + 2 x 1 = 6 m between the facades, everywhere. With two or more kinds the narrowest one is an alley (gr\u00e4nd) with the dark alley mood.")]
    public StreetClass[] streetClasses =
    {
        new StreetClass { name = "Street (gata)", road = 4f, sidewalk = 1f, weight = 1f, keepOpen = 1f },
    };
    [Tooltip("Depth of one building row, and the smallest a block can be. Small on purpose: with a street (road plus footways) of 6 m, buildings of 4-5 m make the street about as wide as the building is deep, and keep the stretches between two crossings short.")]
    public float buildingDepth = 4f;
    [Tooltip("The sizes a city block can have, in metres from facade to facade (the building rows included). Anything under about 38 is one solid row of buildings, 40 and more is a ring of buildings around a courtyard. Every block column and block row picks one. The outermost blocks of the city are always a single row of buildings.")]
    public float[] blockSizes = { 4f, 4.5f, 5f, 5f };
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
    [Tooltip("Attic / roof on top of the top storey in metres. Roofs Enabled off: the plain box is this much taller. On: the highest a pitched roof may rise.")]
    public float roofAllowance = 3f;
    [Tooltip("Number of storeys of the first weight entry below.")]
    public int minStoreys = 3;
    [Tooltip("Relative chance of 3, 4, 5, 6, 7, 8 storeys for a whole building row. Stockholm's stone city is 5-6 storeys, so 4-6 dominates.")]
    public float[] storeyWeights = { 0.02f, 0.22f, 0.42f, 0.26f, 0.07f, 0.01f };
    [Tooltip("Buildings in the same row differ from the row's height by at most this many storeys (real cornice lines stay close).")]
    public int rowHeightSpread = 1;
    [Tooltip("Typical building frontage along the street in metres. Every block draws its own typical frontage from about 0.6 to 1.7 times this.")]
    public float lotTargetLength = 9f;
    [Tooltip("Hard limits for the frontage of one building in metres.")]
    public Vector2 lotLengthLimits = new Vector2(6f, 26f);
    [Tooltip("Buildings at the end of a row or on a corner are this much longer than the ones in the middle.")]
    public float cornerLotBonus = 1.25f;
    [Tooltip("Storeys of a landmark tower (only used if Landmark Count is above 0).")]
    public int landmarkStoreys = 12;
    [Tooltip("A building that stands on its own (no other building touches its walls) is this many storeys lower, so it does not stand like a needle. Never below 2 storeys. 0 = off.")]
    public int loneStoreysLess = 3;
    [Tooltip("Buildings with a footprint smaller than Small Lot Area are this many storeys lower. Never below Min Storeys. 0 = off.")]
    public int smallStoreysLess = 1;
    [Tooltip("Footprint in square metres below which a building counts as small (a lot of 6 x 5 m is 30).")]
    public float smallLotArea = 30f;
    [Tooltip("The walls between two buildings of a row are put where a crossing row of buildings meets it, so no narrow piece of wall without windows is left in a corner, and a piece of building hidden between others is joined to its neighbour. Off = the buildings are cut where the random widths say.")]
    public bool alignLots = true;

    // =====================================================================
    // Layout helpers: cells are not all the same size any more
    // =====================================================================

    float[] xs, zs;        // start coordinate of every column / row of cells (gw + 1 and gd + 1 entries)
    float[] sizeX, sizeZ;  // width of every column / depth of every row
    float shortestMetres;  // length of the shortest route in metres

    // The kinds of street and which one every street line got
    static readonly StreetClass[] DefaultStreetClasses =
    {
        new StreetClass { name = "Street", road = 4f, sidewalk = 1f, weight = 1f, keepOpen = 1f },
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

    // Unity can restore the scene after a script reload without restoring
    // multidimensional arrays. Keep the actual local limits independently.
    Vector4 cityLimits;

    void CacheCityLimits()
    {
        CityExtents(out float x0, out float x1, out float z0, out float z1);
        cityLimits = new Vector4(x0, x1, z0, z1);
    }

    /// <summary>World-space box around everything that is built (the outline of the city). Used by overview cameras.</summary>
    public Bounds CityBounds
    {
        get
        {
            if (cityLimits.y <= cityLimits.x || cityLimits.w <= cityLimits.z)
            {
                if (voidCell != null && xs != null && zs != null) CacheCityLimits();
                else if (xs != null && zs != null && xs.Length > 1 && zs.Length > 1)
                    cityLimits = new Vector4(xs[0], xs[xs.Length - 1], zs[0], zs[zs.Length - 1]);
                else return new Bounds(transform.position, Vector3.zero);
            }
            float x0 = cityLimits.x, x1 = cityLimits.y, z0 = cityLimits.z, z1 = cityLimits.w;
            var b = new Bounds(transform.TransformPoint(new Vector3(x0, 0f, z0)), Vector3.zero);
            b.Encapsulate(transform.TransformPoint(new Vector3(x1, 0f, z1)));
            b.Encapsulate(transform.TransformPoint(new Vector3(x0, 0f, z1)));
            b.Encapsulate(transform.TransformPoint(new Vector3(x1, 0f, z0)));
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
    const float SliverThickness = 3f;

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
        public bool exit;       // the building that closes the exit road
        public Material wall;   // wall material of this building: a slightly varied copy of the row's one (null = the plain one)
    }

    bool exitIsLot;             // the exit building was made as a lot (then CreateExitWall has nothing to do)
    readonly Dictionary<Material, Material[]> wallVariants = new Dictionary<Material, Material[]>();
    const int WallVariantCount = 6;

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

    // Buildings that stand on their own (no other building shares a wall with them) and the smallest buildings are lower,
    // so a small footprint does not carry a tall tower. Runs before SeparateNeighbours so a lowered building still
    // differs in height from the buildings next to it. Uses no random numbers, so nothing else in the city changes.
    void LowerSmallBuildings(List<Lot> lots)
    {
        if (loneStoreysLess <= 0 && smallStoreysLess <= 0) return;
        for (int i = 0; i < lots.Count; i++)
        {
            Lot a = lots[i];
            if (a.sliver || a.inner) continue;

            bool lone = true;
            for (int j = 0; j < lots.Count && lone; j++)
                if (j != i && SharesEdge(a, lots[j])) lone = false;

            if (lone)
            {
                if (loneStoreysLess > 0)
                    a.storeys = Mathf.Max(Mathf.Min(a.storeys, 2), a.storeys - loneStoreysLess);
            }
            else if (smallStoreysLess > 0 && (a.xb - a.xa) * (a.zb - a.za) < smallLotArea)
            {
                a.storeys = Mathf.Max(Mathf.Min(a.storeys, minStoreys), a.storeys - smallStoreysLess);
            }
        }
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

    // =====================================================================
    // Lining up the buildings of a row with the rows that cross it
    // =====================================================================
    // A row of buildings is cut into buildings at random places. Where another row meets it from the side (a T or a cross of
    // building rows), a cut a metre or two away from the wall of that row leaves a narrow strip of wall between it and the
    // corner: too short for a window, so it shows as a bare slice of another house in the corner. The cuts are moved onto
    // the walls of the crossing rows when that leaves no such strip (AlignLotCuts), and a piece that ends up with no open
    // wall at all is joined to its neighbour (JoinHiddenLots).

    const float LotWallMin = 3f;   // a stretch of open wall shorter than this has no room for a window
    const float LotSnap = 3.5f;    // how far a cut between two buildings may move to meet the wall of a crossing row
    int lotCutsMoved, lotsJoined;

    // Where the rows of other rects stand against the back (t0) and the front (t1) of the row t0..t1 of rect qi: intervals
    // along its length, from its start. A wall between two rows of one rect is covered all along.
    static void RowCover(List<Vector4> rects, int qi, bool alongX, float t0, float t1, float thick, float length, List<Vector2> back, List<Vector2> front)
    {
        const float e = 0.05f;
        Vector4 q = rects[qi];
        float p0 = (alongX ? q.z : q.x) + t0, p1 = (alongX ? q.z : q.x) + t1;
        for (int j = 0; j < rects.Count; j++)
        {
            if (j == qi) continue;
            Vector4 o = rects[j];
            float a = alongX ? Mathf.Max(q.x, o.x) - q.x : Mathf.Max(q.z, o.z) - q.z;
            float b = alongX ? Mathf.Min(q.y, o.y) - q.x : Mathf.Min(q.w, o.w) - q.z;
            if (b - a <= e) continue;
            float oLo = alongX ? o.z : o.x, oHi = alongX ? o.w : o.y;
            if (Mathf.Abs(oHi - p0) < e) back.Add(new Vector2(a, b));
            if (Mathf.Abs(oLo - p1) < e) front.Add(new Vector2(a, b));
        }
        if (t0 > 0.01f) { back.Clear(); back.Add(new Vector2(0f, length)); }
        if (t1 < thick - 0.01f) { front.Clear(); front.Add(new Vector2(0f, length)); }
        back.Sort((u, v) => u.x.CompareTo(v.x));
        front.Sort((u, v) => u.x.CompareTo(v.x));
    }

    // How many stretches of the wall from a to c (along the row) are open but too short for a window. cover is sorted.
    static int ShortOpenStretches(float a, float c, List<Vector2> cover)
    {
        int count = 0;
        float cursor = a;
        for (int i = 0; i < cover.Count; i++)
        {
            float o0 = Mathf.Max(a, cover[i].x), o1 = Mathf.Min(c, cover[i].y);
            if (o1 - o0 <= 0.05f) continue;
            float gap = o0 - cursor;
            if (gap > 0.05f && gap < LotWallMin) count++;
            cursor = Mathf.Max(cursor, o1);
        }
        float last = c - cursor;
        if (last > 0.05f && last < LotWallMin) count++;
        return count;
    }

    static float LotCutCost(float a, float c, List<Vector2> back, List<Vector2> front)
    {
        float cost = ShortOpenStretches(a, c, back) + ShortOpenStretches(a, c, front);
        if (c - a < LotWallMin) cost += 0.5f;   // a very short building
        return cost;
    }

    static void AddLotEdge(List<float> edges, float v, float length)
    {
        if (v > 0.05f && v < length - 0.05f) edges.Add(v);
    }

    // Moves the cuts between the buildings of one row (cut[1] .. cut[n - 1]; cut[0] = 0 and cut[n] = the length of the row stay)
    // onto the walls of the crossing rows, so that no building gets a stretch of open wall too short for a window. A cut moves
    // at most LotSnap metres. Every combination of the possible places is weighed at once (shortest path along the row): the
    // fewest short stretches, then the smallest moves.
    void AlignLotCuts(List<Vector4> rects, int qi, bool alongX, float t0, float t1, float thick, float length, float[] cut)
    {
        int n = cut.Length - 1;
        var back = new List<Vector2>();
        var front = new List<Vector2>();
        RowCover(rects, qi, alongX, t0, t1, thick, length, back, front);
        var edges = new List<float>();
        foreach (Vector2 v in back) { AddLotEdge(edges, v.x, length); AddLotEdge(edges, v.y, length); }
        foreach (Vector2 v in front) { AddLotEdge(edges, v.x, length); AddLotEdge(edges, v.y, length); }
        if (edges.Count == 0) return;

        var cand = new List<float>[n + 1];
        for (int k = 0; k <= n; k++)
        {
            cand[k] = new List<float> { cut[k] };
            if (k == 0 || k == n) continue;
            foreach (float e in edges)
            {
                float d = Mathf.Abs(e - cut[k]);
                if (d <= LotSnap && d > 0.001f) cand[k].Add(e);
            }
        }

        const float Big = 1e9f;
        var cost = new float[n + 1][];
        var link = new int[n + 1][];
        cost[0] = new[] { 0f };
        link[0] = new[] { -1 };
        for (int k = 1; k <= n; k++)
        {
            cost[k] = new float[cand[k].Count];
            link[k] = new int[cand[k].Count];
            for (int ci = 0; ci < cand[k].Count; ci++)
            {
                float c = cand[k][ci];
                float best = Big;
                int bi = -1;
                for (int pi = 0; pi < cand[k - 1].Count; pi++)
                {
                    if (cost[k - 1][pi] >= Big) continue;
                    float a = cand[k - 1][pi];
                    if (c - a < 1f) continue;   // never a building shorter than a metre
                    float v = cost[k - 1][pi] + LotCutCost(a, c, back, front) + 0.01f * Mathf.Abs(c - cut[k]);
                    if (v < best) { best = v; bi = pi; }
                }
                cost[k][ci] = best;
                link[k][ci] = bi;
            }
        }
        if (link[n][0] < 0) return;   // (the cuts as they were are always a way through, so this does not happen)

        int idx = 0;
        for (int k = n; k > 1; k--)
        {
            idx = link[k][idx];
            float moved = cand[k - 1][idx];
            if (Mathf.Abs(moved - cut[k - 1]) > 0.001f) lotCutsMoved++;
            cut[k - 1] = moved;
        }
    }

    static float LotLength(Lot a) => Mathf.Max(a.xb - a.xa, a.zb - a.za);

    // The longest stretch of the walls of this building that looks onto a street or a courtyard (not against another building)
    float LongestOpenWall(List<Lot> lots, int index)
    {
        Lot a = lots[index];
        float best = 0f;
        var cover = new List<Vector2>();
        for (int side = 0; side < 4; side++)
        {
            bool xFace = side < 2;
            float plane = side == 0 ? a.xa : (side == 1 ? a.xb : (side == 2 ? a.za : a.zb));
            float lo = xFace ? a.za : a.xa, hi = xFace ? a.zb : a.xb;
            float nx = side == 0 ? -1f : (side == 1 ? 1f : 0f);
            float nz = side == 2 ? -1f : (side == 3 ? 1f : 0f);
            cover.Clear();
            for (int j = 0; j < lots.Count; j++)
            {
                if (j == index) continue;
                Lot b = lots[j];
                float bFace = side == 0 ? b.xb : (side == 1 ? b.xa : (side == 2 ? b.zb : b.za));
                if (Mathf.Abs(bFace - plane) > 0.05f) continue;
                float o0 = Mathf.Max(lo, xFace ? b.za : b.xa), o1 = Mathf.Min(hi, xFace ? b.zb : b.xb);
                if (o1 - o0 > 0.05f) cover.Add(new Vector2(o0, o1));
            }
            cover.Sort((u, v) => u.x.CompareTo(v.x));
            float cursor = lo;
            for (int k = 0; k <= cover.Count; k++)
            {
                float gapEnd = k < cover.Count ? cover[k].x : hi;
                float gap = gapEnd - cursor;
                if (gap > best)
                {
                    float mid = (cursor + gapEnd) * 0.5f;
                    float px = xFace ? plane + nx * 0.7f : mid;
                    float pz = xFace ? mid : plane + nz * 0.7f;
                    if (ClassifyDecorPoint(px, pz) >= 0) best = gap;
                }
                if (k < cover.Count) cursor = Mathf.Max(cursor, cover[k].y);
            }
        }
        return best;
    }

    // A building of a row with no stretch of wall onto a street or a courtyard long enough for a window (a piece where two
    // rows cross, or a piece at the edge of the city) is joined to the shorter of its neighbours in the same row. On its own it
    // would only show as a bare wall above the roofs around it.
    void JoinHiddenLots(List<Lot> lots)
    {
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int i = 0; i < lots.Count; i++)
            {
                Lot a = lots[i];
                if (a.sliver || a.inner || a.exit || a.rect < 0) continue;
                if (LongestOpenWall(lots, i) >= LotWallMin) continue;
                int prev = (i > 0 && lots[i - 1].rect == a.rect) ? i - 1 : -1;
                int next = (i + 1 < lots.Count && lots[i + 1].rect == a.rect) ? i + 1 : -1;
                if (prev < 0 && next < 0) continue;
                int into = prev < 0 ? next : (next < 0 ? prev : (LotLength(lots[prev]) <= LotLength(lots[next]) ? prev : next));
                Lot b = lots[into];
                b.xa = Mathf.Min(b.xa, a.xa);
                b.xb = Mathf.Max(b.xb, a.xb);
                b.za = Mathf.Min(b.za, a.za);
                b.zb = Mathf.Max(b.zb, a.zb);
                lots.RemoveAt(i);
                lotsJoined++;
                changed = true;
                break;
            }
        }
    }

    // The goal stays centred in the road. Only the front of the house
    // occupies the street tile, with the rest of the row extending behind it.
    float ExitRoadWidth => GoalOut.y != 0 ? sizeX[GoalTile.x] : sizeZ[GoalTile.y];
    float GoalDiameter => Mathf.Clamp(ExitRoadWidth * 0.6f, 2.5f, 6f);

    Lot ExitFootprint(out float frontage, out float landing)
    {
        bool alongZ = GoalOut.y != 0;
        float halfLength = (alongZ ? sizeZ[GoalTile.y] : sizeX[GoalTile.x]) * 0.5f;
        float gap = alongZ ? swX[GoalTile.x] : swZ[GoalTile.y];
        float clear = GoalDiameter * 0.5f + 0.24f; // gutter stones and a little asphalt
        frontage = Mathf.Max(halfLength - 0.30f, clear + 0.62f);
        landing = Mathf.Min(Mathf.Max(gap, 0.72f), frontage - clear);
        float depth = Mathf.Max(buildingDepth, 4f);
        float width = ExitRoadWidth + 2f * gap;
        Vector3 axis = new Vector3(GoalOut.x, 0f, GoalOut.y);
        Vector3 centre = TilePos(GoalTile.x, GoalTile.y) + axis * (frontage + depth * 0.5f);
        float hx = (alongZ ? width : depth) * 0.5f, hz = (alongZ ? depth : width) * 0.5f;
        return new Lot {
            xa = centre.x - hx, xb = centre.x + hx, za = centre.z - hz, zb = centre.z + hz,
            rect = -2, exit = true
        };
    }

    Lot MakeExitLot(List<Lot> lots)
    {
        if (runtimeBuildingMats.Count == 0) return null;
        Lot e = ExitFootprint(out _, out _);

        // as tall as the tallest building beside it (at least five storeys), in a wall colour none of them has
        int storeys = 5;
        var taken = new HashSet<int>();
        int bestBlock = 0;
        float bestLength = 0f;
        foreach (Lot b in lots)
        {
            float length = ContactLength(e, b);
            if (length <= 0f) continue;
            storeys = Mathf.Max(storeys, b.storeys);
            taken.Add(b.mat);
            if (length > bestLength) { bestLength = length; bestBlock = b.block; }
        }
        e.storeys = storeys;
        e.block = bestBlock;

        // a stone-city plaster (not the green modern one) if one is free, otherwise any colour that is free
        int count = runtimeBuildingMats.Count;
        int pick = -1;
        for (int pass = 0; pass < 2 && pick < 0; pass++)
        {
            for (int k = 0; k < count; k++)
            {
                int m = (GoalTile.x + GoalTile.y + k) % count;
                if (taken.Contains(m)) continue;
                string n = runtimeBuildingMats[m] != null ? runtimeBuildingMats[m].name : "";
                bool stone = n.IndexOf("Plaster", System.StringComparison.OrdinalIgnoreCase) >= 0 && n.IndexOf("Sage", System.StringComparison.OrdinalIgnoreCase) < 0;
                if (pass == 0 && !stone) continue;
                pick = m;
                break;
            }
        }
        e.mat = pick >= 0 ? pick : (GoalTile.x + GoalTile.y) % count;
        return e;
    }

    // The wall colour is varied a little from building to building (brightness and warmth), so a row painted in one colour does not
    // look like one plastic block. The copies are shared: six per wall material, with the same name (the style follows the name).
    Material WallVariant(Material src, int pick)
    {
        if (src == null || wallVariation <= 0.001f) return src;
        Material[] list;
        if (!wallVariants.TryGetValue(src, out list))
        {
            list = new Material[WallVariantCount];
            var rv = new System.Random(unchecked(seed * 15731 + src.name.Length * 977 + 11));   // own random stream
            for (int k = 0; k < WallVariantCount; k++)
            {
                var m = new Material(src);
                m.name = src.name;
                float bright = 1f + ((float)rv.NextDouble() * 2f - 1f) * 0.12f * wallVariation;   // up to 12 % lighter or darker
                float warm = ((float)rv.NextDouble() * 2f - 1f) * 0.05f * wallVariation;           // a little warmer or cooler
                if (m.HasProperty("_BaseColor"))
                {
                    Color c = m.GetColor("_BaseColor");
                    m.SetColor("_BaseColor", new Color(c.r * bright * (1f + warm), c.g * bright, c.b * bright * (1f - warm), c.a));
                }
                list[k] = m;
            }
            wallVariants[src] = list;
        }
        return list[Mathf.Abs(pick) % WallVariantCount];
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

        List<Vector4> rects = RingRects();
        lotCutsMoved = 0;
        lotsJoined = 0;
        for (int qi = 0; qi < rects.Count; qi++)
        {
            Vector4 q = rects[qi];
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

                // Where the buildings of this row end: from the random widths, then moved to where crossing rows meet the row
                var cut = new float[n + 1];
                float pos = 0f;
                for (int i = 0; i < n; i++)
                {
                    cut[i] = pos;
                    pos += length * w[i] / sum;
                }
                cut[n] = length;
                if (alignLots && n > 1) AlignLotCuts(rects, qi, alongX, t0, t1, thick, length, cut);

                int rowStoreys = blockStoreys[block];
                int prevStoreys = -1;
                for (int i = 0; i < n; i++)
                {
                    float a = cut[i], c = cut[i + 1];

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

        if (alignLots) JoinHiddenLots(lots);
        LowerSmallBuildings(lots);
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

        exitIsLot = false;
        Lot exitLot = MakeExitLot(lots);   // last, so no other building changes because of it
        if (exitLot != null)
        {
            lots.Add(exitLot);
            exitIsLot = true;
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

    System.Action BuildBuildings(Transform parent)
    {
        BuildFootprint();
        BuildCourtyards();
        List<Lot> lots = MakeLots();
        Debug.Log("[MazeCity] buildings: " + lots.Count + (alignLots ? " (" + lotCutsMoved + " walls between buildings moved to meet a crossing row, "
                  + lotsJoined + " hidden pieces joined to their neighbour)" : ""));
        float y0 = sidewalkHeight;
        wallVariants.Clear();
        wallOpenings.Clear();
        wallShells.Clear();
        wallOpeningCount = 0;
        if (roofsEnabled) BeginRoofs();

        for (int i = 0; i < lots.Count; i++)
        {
            Lot lot = lots[i];
            int n = Mathf.Max(1, lot.storeys);
            float h = groundFloorHeight + (n - 1) * floorHeight + (roofsEnabled ? roofWallExtra : roofAllowance);   // with a roof the box stops at the eave
            string id = lot.exit ? "ExitWall" : ((lot.landmark ? "Landmark_" : (lot.inner ? "Outbuilding_" : "Building_")) + (i + 1));
            Material mat = lot.landmark ? landmarkMaterial : runtimeBuildingMats[Mathf.Clamp(lot.mat, 0, runtimeBuildingMats.Count - 1)];
            if (!lot.landmark)
            {
                mat = WallVariant(mat, unchecked(lot.rect * 31 + i * 17));
                lot.wall = mat;
            }
            if (!lot.inner && !lot.exit) CollectAlleyFaces(lot.xa, lot.xb, lot.za, lot.zb, y0 + h);   // walls that look onto an alley get a soft shade

            float cx = (lot.xa + lot.xb) * 0.5f, cz = (lot.za + lot.zb) * 0.5f;
            var shellCenter = new Vector3(cx, y0 + h * 0.5f, cz);
            var shellSize = new Vector3(lot.xb - lot.xa, h, lot.zb - lot.za);
            float radius = ShellRadius(shellSize.x, shellSize.z);
            var wrap = new WallWrap(shellSize.x, shellSize.z, radius, buildingTextureMetres, mat,
                shellCenter, radius > 0f ? JoinedCorners(lots, i) : 0);
            bool shell;
            var go = CreateBuildingShell(id, parent, shellCenter, shellSize, mat, buildingTextureMetres, wrap, out shell);   // MazeCityWalls.cs
            if (shell) KeepShell(i, go, shellCenter, shellSize, buildingTextureMetres, wrap);   // it gets its window and door holes later

            var tile = lot.exit ? GoalTile : new Vector2Int(
                Mathf.Clamp(AxisIndex(xs, cx), 0, gw - 1),
                Mathf.Clamp(AxisIndex(zs, cz), 0, gd - 1));
            AOICategory cat = lot.landmark ? AOICategory.Landmark : AOICategory.Building;
            Tag(go, id, cat, tile);
            if (roofsEnabled) BuildRoof(lots, i, go, id, mat, y0 + h, cat, tile);   // MazeCityRoofs.cs
        }
        if (roofsEnabled) LogRoofs();

        PlanWallCharts();
        System.Action finishSky = null;
        if (Application.isPlaying && lookEnabled && lookDaylight && streetLighting && wallShells.Count > 0)
        {
            var shader = Resources.Load<Shader>("StreetDaylight");
            if (shader != null && shader.isSupported) finishSky = BeginStreetSky();
        }
        BuildStage("shells");
        BuildDecor(lots, y0);   // windows and doors (MazeCityDecor.cs)
        BuildStage("facades");
        ApplyWallOpenings();    // the walls get the holes the windows and doors are set into (MazeCityWalls.cs)
        BuildStage("openings");
        BuildCourtyardFloors(parent);
        return finishSky;
    }
}
