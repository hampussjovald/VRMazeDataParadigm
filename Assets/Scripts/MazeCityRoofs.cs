using System.Collections.Generic;
using UnityEngine;

// Roofs on the plain building boxes.
// This is another part of MazeCityGenerator (partial class). BuildBuildings (MazeCityBuildings.cs) calls BuildRoof for every
// building, right after its box. Every roof is one small mesh made in code (no models, no textures made in code):
//   - gable roof (sadeltak): the ridge runs along the longer side, the short sides get a gable wall;
//   - hip roof (valmat tak): only on a building whose two short sides are free (no neighbour), otherwise it becomes a gable roof;
//   - mono-pitch roof (pulpettak): a low slope, the high side gets a wall;
//   - flat roof (platt tak): dark roofing and a parapet of wall material around it. Landmarks and slivers always have this one;
//   - mansard roof (brutet tak): a steep lower slope and a shallow upper one, on stone-city buildings (ochre and cream plaster).
//     Its dormers, like those of the other pitched roofs, are made by MazeCityFacadeRoof.cs.
// The wall colour decides the style of a building (StyleOf in MazeCityFacadePlan.cs): modern (sage) buildings mostly get flat
// roofs, brick and art nouveau (rose) buildings mostly tile roofs. Those decisions have their own random stream.
// A building row (the buildings cut from the same footprint rectangle) mostly shares one kind and one roofing, so the rows read
// as rows from above (the top-down map), and with some variation. Pitched roofs sometimes get a chimney of wall material.
// With Roofs Enabled off the buildings are plain boxes again, Roof Allowance metres taller.
// The roof is a child of its building, so a gaze ray that hits it is logged as that building (GazeTarget in the parent).
public partial class MazeCityGenerator
{
    enum RoofKind { Gable = 0, Hip = 1, Mono = 2, Flat = 3, Mansard = 4 }

    [Header("Roofs")]
    [Tooltip("Roofs on the buildings (gable, hip, mono-pitch and flat). Off = plain boxes, Roof Allowance metres taller.")]
    public bool roofsEnabled = true;
    [Tooltip("The roofing of pitched roofs (clay tile, sheet metal, slate). A building row picks one for most of its buildings. Empty = plain colours.")]
    public Material[] roofMaterials;
    [Tooltip("Roofing of flat roofs. Empty = dark roofing felt.")]
    public Material flatRoofMaterial;
    [Tooltip("Plain wall above the top windows before the roof starts, in metres (the cornice zone).")]
    public float roofWallExtra = 0.5f;
    [Tooltip("Pitch of gable and hip roofs in degrees, a value between these two per building. The rise never goes above Roof Allowance.")]
    public Vector2 roofPitch = new Vector2(28f, 38f);
    [Tooltip("Relative chance of a gable, a hip, a mono-pitch and a flat roof.")]
    public float[] roofWeights = { 0.5f, 0.15f, 0.12f, 0.23f };
    [Tooltip("Height of the parapet around a flat roof in metres.")]
    public float parapetHeight = 0.45f;
    [Tooltip("Metres per texture repeat on a roof.")]
    public float roofTextureMetres = 2f;
    [Tooltip("Chance that a gable or hip roof has a chimney (long buildings get two).")]
    [Range(0f, 1f)] public float chimneyChance = 0.6f;
    [Tooltip("Share of the stone-city building rows (ochre and cream plaster) that get mansard roofs with dormers. 0 = none.")]
    [Range(0f, 1f)] public float mansardChance = 0.55f;

    sealed class RoofMesh
    {
        public readonly List<Vector3> v = new List<Vector3>(128);
        public readonly List<Vector3> n = new List<Vector3>(128);
        public readonly List<Vector2> uv = new List<Vector2>(128);
        public readonly List<int> roofTris = new List<int>(128);
        public readonly List<int> wallTris = new List<int>(64);
    }

    // What the facade code needs to know about a roof (dormers and the top storey are built on it)
    sealed class RoofInfo
    {
        public RoofKind kind;
        public bool alongX;
        public float cx, cz, hl, hw, yb;
        public float monoRise;      // signed towards the high side
        public float rise;          // height of the ridge above the eave
        public float lowRise;       // height of the steep part (mansard) or of the whole slope
        public float lowRun;        // how far in the steep part goes (mansard) or half the width
        public float ridgeHalf;     // half the length of the ridge line
        public Material roofMat, wallMat;
        public List<float> chimneys;   // where the chimneys stand along the ridge (s); the roof ladder goes up beside one
    }

    System.Random roofRng;
    readonly Dictionary<int, int> roofRowKind = new Dictionary<int, int>();
    readonly Dictionary<int, int> roofRowMat = new Dictionary<int, int>();
    readonly List<Material> runtimeRoofMats = new List<Material>();
    Material runtimeFlatRoof;
    readonly int[] roofKindCount = new int[5];
    System.Random roofStyleRng;
    readonly Dictionary<int, bool> roofRowMansard = new Dictionary<int, bool>();
    readonly Dictionary<int, RoofInfo> roofInfos = new Dictionary<int, RoofInfo>();
    readonly List<int> roofTileIdx = new List<int>();
    readonly List<int> roofDarkIdx = new List<int>();
    int roofChimneys;

    // Called once before the buildings are made
    void BeginRoofs()
    {
        roofRng = new System.Random(unchecked(seed * 7919 + 1301));   // own random stream: the maze and the buildings do not change
        roofRowKind.Clear();
        roofRowMat.Clear();
        roofRowMansard.Clear();
        roofInfos.Clear();
        roofStyleRng = new System.Random(unchecked(seed * 6007 + 3517));   // own random stream: the plain roofs do not change
        for (int i = 0; i < roofKindCount.Length; i++) roofKindCount[i] = 0;
        roofChimneys = 0;

        runtimeRoofMats.Clear();
        if (roofMaterials != null)
            foreach (Material rm in roofMaterials)
                if (rm != null) runtimeRoofMats.Add(rm);
        if (runtimeRoofMats.Count == 0)
        {
            Color[] palette =
            {
                new Color(0.42f, 0.19f, 0.14f), new Color(0.33f, 0.22f, 0.18f), new Color(0.22f, 0.23f, 0.26f),
                new Color(0.30f, 0.31f, 0.34f), new Color(0.46f, 0.26f, 0.18f)
            };
            foreach (Color col in palette) runtimeRoofMats.Add(NewMat(col));
        }
        runtimeFlatRoof = flatRoofMaterial != null ? flatRoofMaterial : NewMat(new Color(0.15f, 0.15f, 0.16f));

        // which roofings are tile and which are dark sheet or slate (by name; the style of a building picks from them)
        roofTileIdx.Clear();
        roofDarkIdx.Clear();
        for (int i = 0; i < runtimeRoofMats.Count; i++)
        {
            string rn = runtimeRoofMats[i].name;
            if (rn.IndexOf("Tile", System.StringComparison.OrdinalIgnoreCase) >= 0) roofTileIdx.Add(i);
            else if (rn.IndexOf("Slate", System.StringComparison.OrdinalIgnoreCase) >= 0 || rn.IndexOf("SheetDark", System.StringComparison.OrdinalIgnoreCase) >= 0) roofDarkIdx.Add(i);
        }
    }

    void LogRoofs()
    {
        Debug.Log("[MazeCity] roofs: " + roofKindCount[0] + " gable, " + roofKindCount[1] + " hip, " + roofKindCount[2] + " mono-pitch, "
                  + roofKindCount[3] + " flat, " + roofKindCount[4] + " mansard, " + roofChimneys + " chimneys");
    }

    RoofKind PickRoofKind()
    {
        float total = 0f;
        for (int i = 0; i < 4; i++) total += (roofWeights != null && i < roofWeights.Length) ? Mathf.Max(0f, roofWeights[i]) : 0f;
        if (total <= 0f) return RoofKind.Gable;
        float roll = (float)roofRng.NextDouble() * total;
        for (int i = 0; i < 4; i++)
        {
            float w = (roofWeights != null && i < roofWeights.Length) ? Mathf.Max(0f, roofWeights[i]) : 0f;
            if (w <= 0f) continue;
            roll -= w;
            if (roll <= 0f) return (RoofKind)i;
        }
        return RoofKind.Gable;
    }

    // Is another building leaning against this end of the building (end = -1 or +1 along the ridge)?
    bool RoofEndCovered(List<Lot> lots, int index, bool alongX, int end, int minStoreys = 0)
    {
        Lot a = lots[index];
        float plane = alongX ? (end > 0 ? a.xb : a.xa) : (end > 0 ? a.zb : a.za);
        float lo = alongX ? a.za : a.xa;
        float hi = alongX ? a.zb : a.xb;
        for (int j = 0; j < lots.Count; j++)
        {
            if (j == index) continue;
            Lot b = lots[j];
            if (b.storeys < minStoreys) continue;
            float face = alongX ? (end > 0 ? b.xa : b.xb) : (end > 0 ? b.za : b.zb);
            if (Mathf.Abs(face - plane) > 0.05f) continue;
            float o0 = Mathf.Max(lo, alongX ? b.za : b.xa);
            float o1 = Mathf.Min(hi, alongX ? b.zb : b.xb);
            if (o1 - o0 > 0.05f) return true;
        }
        return false;
    }

    // One polygon (convex, 3 or 4 points) with flat shading. The winding is turned to match outHint, so the order the points
    // are given in does not matter. wall = true uses the wall material and UVs like the box walls (so the bricks line up).
    static void AddRoofPoly(RoofMesh m, Vector3[] poly, Vector3 outHint, bool wall, float metres)
    {
        if (poly.Length < 3) return;
        Vector3 nrm = Vector3.Cross(poly[1] - poly[0], poly[2] - poly[0]);
        if (nrm.sqrMagnitude < 1e-10f) return;
        nrm.Normalize();
        if (Vector3.Dot(nrm, outHint) < 0f)
        {
            System.Array.Reverse(poly);
            nrm = -nrm;
        }

        Vector3 u, v;
        if (wall && Mathf.Abs(nrm.y) > 0.7f) { u = Vector3.right; v = Vector3.forward; }
        else if (wall) { u = Mathf.Abs(nrm.x) > Mathf.Abs(nrm.z) ? Vector3.forward : Vector3.right; v = Vector3.up; }
        else
        {
            Vector3 h = Vector3.Cross(Vector3.up, nrm);
            if (h.sqrMagnitude < 1e-4f) { u = Vector3.right; v = Vector3.forward; }
            else { u = h.normalized; v = Vector3.Cross(nrm, u); }
        }
        if (metres <= 0f) metres = 2f;

        int start = m.v.Count;
        for (int i = 0; i < poly.Length; i++)
        {
            m.v.Add(poly[i]);
            m.n.Add(nrm);
            m.uv.Add(new Vector2(Vector3.Dot(poly[i], u), Vector3.Dot(poly[i], v)) / metres);
        }
        List<int> list = wall ? m.wallTris : m.roofTris;
        for (int i = 1; i < poly.Length - 1; i++)
        {
            list.Add(start);
            list.Add(start + i);
            list.Add(start + i + 1);
        }
    }

    // The roof of one building. yb = height of the top of its box (the eave line). building = the box made by CreateBox.
    // Moulded bargeboard. The rolled edge, shadow line, cove and bottom bead
    // are a single section shared by both slopes and their exposed end grain.
    static readonly Vector2[] VergeSection = {
        new Vector2(0,0), new Vector2(0.137f,0.025f), new Vector2(0.147f,0.023f),
        new Vector2(0.155f,0.017f), new Vector2(0.158f,0.009f), new Vector2(0.158f,0),
        new Vector2(0.158f,-0.024f), new Vector2(0.155f,-0.031f), new Vector2(0.147f,-0.035f),
        new Vector2(0.137f,-0.035f), new Vector2(0.137f,-0.044f), new Vector2(0.13f,-0.045f),
        new Vector2(0.12f,-0.049f), new Vector2(0.112f,-0.057f), new Vector2(0.108f,-0.069f),
        new Vector2(0.108f,-0.121f), new Vector2(0.114f,-0.13f), new Vector2(0.123f,-0.134f),
        new Vector2(0.128f,-0.142f), new Vector2(0.128f,-0.153f), new Vector2(0.124f,-0.161f),
        new Vector2(0.115f,-0.165f), new Vector2(0f,-0.165f)
    };

    // At a party wall the metal folds back onto the slope. Leave a small
    // seam between the two houses even when their pitches match exactly.
    static readonly Vector2[] PartyVergeSection = {
        new Vector2(-0.082f, 0f), new Vector2(-0.068f, 0.016f),
        new Vector2(-0.024f, 0.030f), new Vector2(-0.014f, 0.032f),
        new Vector2(-0.003f, 0.032f), new Vector2(-0.003f, 0f)
    };

    void BuildRoof(List<Lot> lots, int index, GameObject building, string id, Material wallMat, float yb, AOICategory cat, Vector2Int tile)
    {
        Lot a = lots[index];
        float dx = a.xb - a.xa, dz = a.zb - a.za;
        if (dx < 0.5f || dz < 0.5f || runtimeRoofMats.Count == 0) return;
        bool alongX = dx >= dz;
        float L = alongX ? dx : dz;      // along the ridge
        float W = alongX ? dz : dx;      // across it
        float cx = (a.xa + a.xb) * 0.5f, cz = (a.za + a.zb) * 0.5f;
        float hl = L * 0.5f, hw = W * 0.5f;

        // kind and roofing: mostly the one of the building row, sometimes another
        int baseKind;
        if (!roofRowKind.TryGetValue(a.rect, out baseKind)) { baseKind = (int)PickRoofKind(); roofRowKind[a.rect] = baseKind; }
        int baseMat;
        if (!roofRowMat.TryGetValue(a.rect, out baseMat)) { baseMat = roofRng.Next(runtimeRoofMats.Count); roofRowMat[a.rect] = baseMat; }

        RoofKind kind;
        if (a.landmark) kind = RoofKind.Flat;
        else if (a.inner)
        {
            double q = roofRng.NextDouble();
            kind = q < 0.45 ? RoofKind.Mono : (q < 0.7 ? RoofKind.Flat : RoofKind.Gable);
        }
        else kind = roofRng.NextDouble() < 0.6 ? (RoofKind)baseKind : PickRoofKind();
        int matIndex = roofRng.NextDouble() < 0.7 ? baseMat : roofRng.Next(runtimeRoofMats.Count);

        if (W < 2.5f || L < 2.5f || W > 14f) kind = RoofKind.Flat;   // slivers and very deep buildings
        else if (kind == RoofKind.Hip && (RoofEndCovered(lots, index, alongX, -1) || RoofEndCovered(lots, index, alongX, 1))) kind = RoofKind.Gable;

        // the style of the building (from its wall colour) shapes its roof: stone-city rows get mansards, modern buildings flat roofs
        FStyle fst = StyleOf(a, wallMat);
        bool ordinary = !a.landmark && !a.inner && !a.sliver && W >= 2.5f && L >= 2.5f && W <= 14f;
        bool rowMansard;
        if (!roofRowMansard.TryGetValue(a.rect, out rowMansard)) { rowMansard = roofStyleRng.NextDouble() < mansardChance; roofRowMansard[a.rect] = rowMansard; }
        if (ordinary && fst == FStyle.Stone && W >= 6.5f && L >= 4f)
        {
            if (roofStyleRng.NextDouble() < (rowMansard ? 0.85 : 0.1)) kind = RoofKind.Mansard;
        }
        else if (ordinary && fst == FStyle.Modern)
            kind = roofStyleRng.NextDouble() < 0.7 ? RoofKind.Flat : RoofKind.Mono;
        if (kind == RoofKind.Mansard && roofDarkIdx.Count > 0) matIndex = roofDarkIdx[roofStyleRng.Next(roofDarkIdx.Count)];
        else if (ordinary && (fst == FStyle.Jugend || fst == FStyle.Brick) && (kind == RoofKind.Gable || kind == RoofKind.Hip)
                 && roofTileIdx.Count > 0 && roofStyleRng.NextDouble() < 0.85)
            matIndex = roofTileIdx[roofStyleRng.Next(roofTileIdx.Count)];

        float pitch = Mathf.Lerp(roofPitch.x, roofPitch.y, (float)roofRng.NextDouble());
        float rise = Mathf.Clamp(hw * Mathf.Tan(pitch * Mathf.Deg2Rad), 0.8f, Mathf.Max(0.8f, roofAllowance));
        float riseMono = Mathf.Clamp(W * Mathf.Tan(Mathf.Lerp(8f, 14f, (float)roofRng.NextDouble()) * Mathf.Deg2Rad), 0.5f, 2f);
        bool highPlus = roofRng.NextDouble() < 0.5;
        float mHLow = 0f, mRun = 0f;     // mansard: height and depth of the steep lower part (the roof rises 2.75 m for each metre in)
        if (kind == RoofKind.Mansard)
        {
            mHLow = Mathf.Lerp(2.3f, 2.7f, (float)roofStyleRng.NextDouble());
            mRun = mHLow / 2.75f;
            float mUpper = Mathf.Max(0.5f, hw - mRun);
            float mHUp = Mathf.Min(mUpper * Mathf.Tan(Mathf.Lerp(12f, 18f, (float)roofStyleRng.NextDouble()) * Mathf.Deg2Rad), Mathf.Max(0.6f, 4.2f - mHLow));
            rise = mHLow + mHUp;
        }

        // s runs along the ridge, t across it, y up; the same names turned into x and z whichever way the ridge runs
        var m = new RoofMesh();
        float roofMetres = roofTextureMetres;
        float wallMetres = buildingTextureMetres;
        Vector3 RP(float s, float y, float t) { return alongX ? new Vector3(cx + s, y, cz + t) : new Vector3(cx + t, y, cz + s); }
        Vector3 RD(float s, float y, float t) { return alongX ? new Vector3(s, y, t) : new Vector3(t, y, s); }
        void RoofTri(Vector3 hint, Vector3 p0, Vector3 p1, Vector3 p2) { AddRoofPoly(m, new[] { p0, p1, p2 }, hint, false, roofMetres); }
        void RoofQuad(Vector3 hint, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3) { AddRoofPoly(m, new[] { p0, p1, p2, p3 }, hint, false, roofMetres); }
        void WallTri(Vector3 hint, Vector3 p0, Vector3 p1, Vector3 p2) { AddRoofPoly(m, new[] { p0, p1, p2 }, hint, true, wallMetres); }
        void WallQuad(Vector3 hint, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3) { AddRoofPoly(m, new[] { p0, p1, p2, p3 }, hint, true, wallMetres); }
        void WallPoly(Vector3 hint, Vector3[] pts) { AddRoofPoly(m, pts, hint, true, wallMetres); }
        void RBox(float s0, float s1, float y0, float y1, float t0, float t1)
        {
            WallQuad(RD(0, 1, 0), RP(s0, y1, t0), RP(s1, y1, t0), RP(s1, y1, t1), RP(s0, y1, t1));
            WallQuad(RD(0, 0, -1), RP(s0, y0, t0), RP(s1, y0, t0), RP(s1, y1, t0), RP(s0, y1, t0));
            WallQuad(RD(0, 0, 1), RP(s0, y0, t1), RP(s1, y0, t1), RP(s1, y1, t1), RP(s0, y1, t1));
            WallQuad(RD(-1, 0, 0), RP(s0, y0, t0), RP(s0, y0, t1), RP(s0, y1, t1), RP(s0, y1, t0));
            WallQuad(RD(1, 0, 0), RP(s1, y0, t0), RP(s1, y0, t1), RP(s1, y1, t1), RP(s1, y1, t0));
        }

        float ridgeHalf = 0f;   // half the length of the ridge line (chimneys stand on it)
        bool parapet = false;
        switch (kind)
        {
            case RoofKind.Gable:
            {
                RoofQuad(RD(0, 1, 1), RP(-hl, yb, hw), RP(hl, yb, hw), RP(hl, yb + rise, 0f), RP(-hl, yb + rise, 0f));
                RoofQuad(RD(0, 1, -1), RP(-hl, yb, -hw), RP(hl, yb, -hw), RP(hl, yb + rise, 0f), RP(-hl, yb + rise, 0f));
                WallTri(RD(1, 0, 0), RP(hl, yb, -hw), RP(hl, yb, hw), RP(hl, yb + rise, 0f));
                WallTri(RD(-1, 0, 0), RP(-hl, yb, -hw), RP(-hl, yb, hw), RP(-hl, yb + rise, 0f));
                ridgeHalf = hl;
                break;
            }
            case RoofKind.Hip:
            {
                float rl = Mathf.Max(0f, hl - hw);
                if (rl < 0.3f) rl = 0f;
                if (rl > 0f)
                {
                    RoofQuad(RD(0, 1, 1), RP(-hl, yb, hw), RP(hl, yb, hw), RP(rl, yb + rise, 0f), RP(-rl, yb + rise, 0f));
                    RoofQuad(RD(0, 1, -1), RP(-hl, yb, -hw), RP(hl, yb, -hw), RP(rl, yb + rise, 0f), RP(-rl, yb + rise, 0f));
                }
                else
                {
                    RoofTri(RD(0, 1, 1), RP(-hl, yb, hw), RP(hl, yb, hw), RP(0f, yb + rise, 0f));
                    RoofTri(RD(0, 1, -1), RP(-hl, yb, -hw), RP(hl, yb, -hw), RP(0f, yb + rise, 0f));
                }
                RoofTri(RD(1, 1, 0), RP(hl, yb, -hw), RP(hl, yb, hw), RP(rl, yb + rise, 0f));
                RoofTri(RD(-1, 1, 0), RP(-hl, yb, -hw), RP(-hl, yb, hw), RP(-rl, yb + rise, 0f));
                ridgeHalf = rl;
                break;
            }
            case RoofKind.Mono:
            {
                float sgn = highPlus ? 1f : -1f;
                float tHigh = sgn * hw, tLow = -sgn * hw;
                RoofQuad(RD(0, 1, -sgn * 0.3f), RP(-hl, yb, tLow), RP(hl, yb, tLow), RP(hl, yb + riseMono, tHigh), RP(-hl, yb + riseMono, tHigh));
                WallQuad(RD(0, 0, sgn), RP(-hl, yb, tHigh), RP(hl, yb, tHigh), RP(hl, yb + riseMono, tHigh), RP(-hl, yb + riseMono, tHigh));
                WallTri(RD(1, 0, 0), RP(hl, yb, tLow), RP(hl, yb, tHigh), RP(hl, yb + riseMono, tHigh));
                WallTri(RD(-1, 0, 0), RP(-hl, yb, tLow), RP(-hl, yb, tHigh), RP(-hl, yb + riseMono, tHigh));
                break;
            }
            case RoofKind.Mansard:
            {
                for (int sg = -1; sg <= 1; sg += 2)
                {
                    float sgf = sg;
                    RoofQuad(RD(0, 0.3f, sgf), RP(-hl, yb, sgf * hw), RP(hl, yb, sgf * hw), RP(hl, yb + mHLow, sgf * (hw - mRun)), RP(-hl, yb + mHLow, sgf * (hw - mRun)));
                    RoofQuad(RD(0, 1, sgf * 0.3f), RP(-hl, yb + mHLow, sgf * (hw - mRun)), RP(hl, yb + mHLow, sgf * (hw - mRun)), RP(hl, yb + rise, 0f), RP(-hl, yb + rise, 0f));
                }
                for (int e = -1; e <= 1; e += 2)
                {
                    float ef = e;
                    WallPoly(RD(ef, 0, 0), new[]
                    {
                        RP(ef * hl, yb, -hw), RP(ef * hl, yb, hw), RP(ef * hl, yb + mHLow, hw - mRun),
                        RP(ef * hl, yb + rise, 0f), RP(ef * hl, yb + mHLow, -(hw - mRun))
                    });
                }
                ridgeHalf = hl;
                break;
            }
            default:
            {
                float pt = 0.25f, ph = parapetHeight;
                parapet = ph > 0.05f && W > 2f * pt + 0.4f && L > 2f * pt + 0.4f;
                float inset = parapet ? pt : 0f;
                float yd = yb + 0.02f;
                RoofQuad(RD(0, 1, 0), RP(-hl + inset, yd, -hw + inset), RP(hl - inset, yd, -hw + inset), RP(hl - inset, yd, hw - inset), RP(-hl + inset, yd, hw - inset));
                if (parapet)
                {
                    RBox(-hl, hl, yb, yb + ph, -hw, -hw + pt);
                    RBox(-hl, hl, yb, yb + ph, hw - pt, hw);
                    RBox(-hl, -hl + pt, yb, yb + ph, -hw + pt, hw - pt);
                    RBox(hl - pt, hl, yb, yb + ph, -hw + pt, hw - pt);
                }
                break;
            }
        }
        roofKindCount[(int)kind]++;

        // Carry the masonry courses straight up into gables and parapets.
        // Chimneys have their own footprint and are mapped separately below.
        if (tileTextures && wallMetres > 0f)
        {
            var wrap = wallShells.TryGetValue(index, out ShellInfo shell) ? shell.wrap :
                new WallWrap(dx, dz, ShellRadius(dx, dz), wallMetres, wallMat, new Vector3(cx, yb, cz));
            foreach (int vertex in m.wallTris)
            {
                Vector3 n = m.n[vertex], p = m.v[vertex];
                if (Mathf.Abs(n.y) > 0.5f) continue;
                float u = Mathf.Abs(n.x) > 0.5f ? p.z - cz : p.x - cx;
                m.uv[vertex] = wrap.Face(u, p.y, n);
            }
        }

        // A shorter neighbour leaves the roof edge exposed. A party wall
        // or a diagonal contact at eave height stops the projecting returns.
        bool detailed = decorEnabled && facadeDetailsEnabled;
        bool gableEnds = detailed && kind != RoofKind.Flat && kind != RoofKind.Hip;
        bool leftParty = gableEnds && RoofEndCovered(lots, index, alongX, -1, a.storeys);
        bool rightParty = gableEnds && RoofEndCovered(lots, index, alongX, 1, a.storeys);
        bool PartyEnd(int end) => end < 0 ? leftParty : rightParty;

        // Keep the edge continuous even above a blind wall with no facade
        // details. Flat roofs use the same folded edge over the parapet.
        if (detailed)
        {
            int joined = JoinedCorners(lots, index, a.storeys);
            bool flat = kind == RoofKind.Flat;
            bool coping = parapet;
            bool wrapEnds = flat || kind == RoofKind.Hip;
            float height = yb + (coping ? parapetHeight : flat ? 0.02f : 0f);
            float inside = coping ? -0.275f : 0f;
            float outside = flat ? 0.046f : !ordinary ? 0.19f :
                fst == FStyle.Stone ? 0.41f : fst == FStyle.Jugend ? 0.32f : 0.19f;
            for (int axis = 0; axis < (wrapEnds ? 2 : 1); axis++)
            for (int side = -1; side <= 1; side += 2)
            {
                bool high = kind == RoofKind.Mono && side == (highPlus ? 1 : -1);
                bool Stop(int end)
                {
                    // Same corner order as the wall shell, regardless of ridge direction.
                    bool runsX = (axis == 0) == alongX;
                    int x = runsX ? end : side, z = runsX ? side : end;
                    int bit = z > 0 ? (x > 0 ? 1 : 2) : (x > 0 ? 8 : 4);
                    return (joined & bit) != 0 || (!wrapEnds && PartyEnd(end));
                }
                bool stopLeft = Stop(-1), stopRight = Stop(1);
                Vector3 Edge(int end, float depth, float lift)
                {
                    float y = height + (high ? riseMono : 0f) + lift;
                    float extension = wrapEnds ? depth : 0.158f;
                    if (end < 0 ? stopLeft : stopRight) extension = Mathf.Min(extension, 0f);
                    return axis == 0 ? RP(end * (hl + extension), y, side * (hw + depth))
                                     : RP(side * (hl + depth), y, end * (hw + extension));
                }
                Vector3 normal = axis == 0 ? RD(0,0,side) : RD(side,0,0);
                void Strip(float a, float h, float b, float k, Vector3 hint)
                {
                    RoofQuad(hint, Edge(-1,a,h), Edge(1,a,h), Edge(1,b,k), Edge(-1,b,k));
                }
                // The eave apron covers the full width of the verge. Fold
                // the projecting edge back under itself to make a drip hem.
                float nose = outside - 0.022f;
                // Preserve the inner mitre on parapet coping, then square
                // off only the portion outside the footprint at a stop.
                float cut = stopLeft || stopRight ? 0f : inside;
                float cutTop = Mathf.Lerp(0.072f, 0.054f, (cut - inside) / (nose - inside));
                float cutBottom = Mathf.Lerp(0f, 0.012f, (cut - inside) / (nose - inside));
                if (inside < cut)
                {
                    Strip(inside,0.072f,cut,cutTop,Vector3.up);
                    Strip(cut,cutBottom,inside,0f,Vector3.down);
                }
                Strip(cut,cutTop,nose,0.054f,Vector3.up);
                // Roll the projecting edge back onto the underside. Cap the
                // rounded end from this same profile so no daylight shows through.
                Vector2[] hem = {
                    new Vector2(nose,0.054f), new Vector2(outside - 0.01f,0.052f),
                    new Vector2(outside - 0.003f,0.047f), new Vector2(outside,0.039f),
                    new Vector2(outside,0.021f), new Vector2(outside - 0.003f,0.015f),
                    new Vector2(outside - 0.01f,0.012f), new Vector2(nose,0.012f)
                };
                for (int j = 1; j < hem.Length; j++)
                {
                    Vector2 from = hem[j - 1], to = hem[j];
                    Strip(from.x, from.y, to.x, to.y, Vector3.up * (to.x - from.x) + normal * (from.y - to.y));
                }
                Strip(nose,0.012f,cut,cutBottom,Vector3.down);
                Strip(inside,0f,inside,0.072f,-normal);
                for (int end = -1; end <= 1; end += 2)
                {
                    if (wrapEnds && !Stop(end)) continue;
                    Vector3 face = axis == 0 ? RD(end,0,0) : RD(0,0,end);
                    RoofQuad(face, Edge(end,cut,cutBottom), Edge(end,nose,0.012f),
                             Edge(end,nose,0.054f), Edge(end,cut,cutTop));
                    for (int j = 1; j < hem.Length; j++)
                    {
                        Vector2 from = hem[j - 1], to = hem[j];
                        RoofTri(face, Edge(end,nose,0.032f), Edge(end,from.x,from.y), Edge(end,to.x,to.y));
                    }
                }
            }
        }

        // Keep the walkable planes and eave returns in physics. Tiny laps,
        // standing seams and ridge beads would snag a moving capsule.
        int structureEnd = m.roofTris.Count;
        // Use the existing roof submesh for folded sheet seams and the exposed
        // lower lips of overlapping tile courses. No extra renderers or colliders.
        if (detailed && kind != RoofKind.Flat)
        {
            string finish = runtimeRoofMats[matIndex].name;
            bool sheet = finish.IndexOf("Sheet", System.StringComparison.OrdinalIgnoreCase) >= 0;
            bool courses = roofTileIdx.Contains(matIndex) || finish.IndexOf("Slate", System.StringComparison.OrdinalIgnoreCase) >= 0;

            // A folded verge with a drip, recessed fascia and soffit. Adjacent
            // lengths share the same cross-section at the ridge and pitch break.
            void Verge(float lowT, float lowY, float highT, float highY, bool foot, bool crest)
            {
                for (int end = -1; end <= 1; end += 2)
                {
                    Vector2[] section = PartyEnd(end) ? PartyVergeSection : VergeSection;
                    Vector3 P(float outwards, float lift, bool high) =>
                        RP(end * (hl + outwards), (high ? highY : lowY) + lift, high ? highT : lowT);
                    Vector3 outward = RD(end, 0, 0);
                    Vector3 run = RD(0, 0, Mathf.Sign(highT - lowT));
                    for (int j = 1; j < section.Length; j++)
                    {
                        Vector2 a = section[j-1], b = section[j];
                        Vector3 facing = Vector3.up * (b.x - a.x) + outward * (a.y - b.y);
                        RoofQuad(facing, P(a.x,a.y,false), P(b.x,b.y,false), P(b.x,b.y,true), P(a.x,a.y,true));
                        void Close(bool high)
                        {
                            Vector3 face = high ? run : -run;
                            if (b.y >= 0f)
                            {
                                if (j > 1) RoofTri(face, P(section[0].x,0,high), P(a.x,a.y,high), P(b.x,b.y,high));
                                return;
                            }
                            if (a.y == b.y) return;
                            RoofQuad(face, P(0,a.y,high), P(a.x,a.y,high), P(b.x,b.y,high), P(0,b.y,high));
                        }
                        if (foot) Close(false);
                        if (crest) Close(true);
                    }
                }
            }

            void DressSlope(float lowT, float lowY, float highT, float highY, float topHalf, bool hipEnd = false)
            {
                if (kind != RoofKind.Hip)
                    Verge(lowT, lowY, highT, highY, lowY == yb, kind == RoofKind.Mono);
                float baseHalf = hipEnd ? hw : hl;
                Vector3 Across(float s, float y, float t) => hipEnd ? RD(t, y, s) : RD(s, y, t);
                Vector3 slope = Across(0f, highY - lowY, highT - lowT);
                Vector3 normal = Across(0f, Mathf.Abs(highT - lowT), Mathf.Sign(lowT - highT) * (highY - lowY)).normalized;
                Vector3 Point(float s, float t) => RP(0f, 0f, 0f) + Across(s, Mathf.Lerp(lowY, highY, t), Mathf.Lerp(lowT, highT, t));
                if (sheet)
                {
                    int bays = Mathf.Max(2, Mathf.RoundToInt(2f * baseHalf / 0.58f));
                    for (int j = 1; j < bays; j++)
                    {
                        float pos = baseHalf * (2f * j / bays - 1f);
                        float end = Mathf.Abs(pos) <= topHalf ? 1f : (baseHalf - Mathf.Abs(pos) - 0.02f) / (baseHalf - topHalf);
                        Vector3 foot = Point(pos, 0f), head = Point(pos, end);
                        Vector3 lip = normal * 0.037f;
                        for (int sign = -1; sign <= 1; sign += 2)
                        {
                            Vector3 edge = Across(sign * 0.014f, 0f, 0f);
                            RoofQuad(edge, foot + edge, head + edge, head + lip, foot + lip);
                        }
                    }
                }
                else if (courses)
                {
                    int rows = Mathf.Max(2, Mathf.RoundToInt(slope.magnitude / 0.33f));
                    for (int j = 1; j < rows; j++)
                    {
                        float t = (float)j / rows;
                        float half = Mathf.Lerp(baseHalf, topHalf, t + 0.075f / slope.magnitude) - 0.02f;
                        if (half <= 0f) continue;
                        Vector3 a0 = Point(-half, t), b0 = Point(half, t);
                        // A few millimetres of variation between laid courses.
                        // Pin both ends of each row and close the exposed edges.
                        float lift = (roofTileIdx.Contains(matIndex) ? 0.022f : 0.013f)
                                   + 0.003f * Mathf.Sin(j * 2.371f + cx + cz);
                        Vector3 lip = normal * lift, lap = slope.normalized * 0.075f;
                        RoofQuad(-slope, a0, b0, b0 + lip, a0 + lip);
                        RoofQuad(normal, a0 + lip, b0 + lip, b0 + lap, a0 + lap);
                        RoofTri(a0 - b0, a0, a0 + lip, a0 + lap);
                        RoofTri(b0 - a0, b0, b0 + lip, b0 + lap);
                    }
                }
            }

            if (kind == RoofKind.Mono)
                DressSlope(highPlus ? -hw : hw, yb, highPlus ? hw : -hw, yb + riseMono, hl);
            else for (int side = -1; side <= 1; side += 2)
            {
                if (kind == RoofKind.Hip)
                    DressSlope(side * hl, yb, side * ridgeHalf, yb + rise, 0f, true);
                if (kind == RoofKind.Mansard)
                    DressSlope(side * hw, yb, side * (hw - mRun), yb + mHLow, hl);
                DressSlope(side * (hw - mRun), yb + mHLow, 0f, yb + rise, ridgeHalf);
                if (ridgeHalf > 0.1f)
                {
                    float crown = yb + rise;
                    // Close the ridge into both pitches. Clay has a rolled
                    // crown, sheet and slate a narrower folded standing cap.
                    bool clay = roofTileIdx.Contains(matIndex);
                    float radius = clay ? 0.128f : 0.085f;
                    float drop = radius * (rise - mHLow) / (hw - mRun);
                    // Carry the cap past the bargeboards and turn its end
                    // down over the joint between the two sloping fascias.
                    bool gable = kind != RoofKind.Hip;
                    float start = -ridgeHalf - (gable && !leftParty ? 0.18f : 0f);
                    float finishAt = ridgeHalf + (gable && !rightParty ? 0.18f : 0f);
                    int segments = clay ? 14 : 6;
                    Vector3 Cap(float s, int k)
                    {
                        float t = (float)k / segments;
                        float u = clay ? Mathf.Sin(t * Mathf.PI * 0.5f) : t;
                        float lift = clay ? 0.105f * Mathf.Cos(t * Mathf.PI * 0.5f) : 0.067f * (1f - t * t);
                        return RP(s, crown + lift - drop * u, side * radius * u);
                    }
                    for (int k = 0; k < segments; k++)
                    {
                        Vector3 upSlope = RD(0, 1, side);
                        RoofQuad(upSlope, Cap(start, k), Cap(finishAt, k), Cap(finishAt, k + 1), Cap(start, k + 1));
                        // Overlapping ceramic sleeves wrap both halves of the ridge.
                        int pieces = clay ? Mathf.Max(1, Mathf.RoundToInt((finishAt - start) / 0.52f)) : 1;
                        for (int joint = 1; joint < pieces; joint++)
                        {
                            float s = Mathf.Lerp(start, finishAt, joint / (float)pieces);
                            Vector3 lip = Vector3.up * 0.013f;
                            Vector3 first = Cap(s,k) + lip, second = Cap(s,k+1) + lip;
                            RoofQuad(upSlope, Cap(s - 0.046f,k), first, second, Cap(s - 0.046f,k+1));
                            RoofQuad(RD(1,0,0), first, Cap(s + 0.007f,k), Cap(s + 0.007f,k+1), second);
                        }
                        for (int end = -1; end <= 1; end += 2)
                        {
                            float e = end < 0 ? start : finishAt;
                            Vector3 face = RD(end, 0, 0);
                            Vector3 hub = RP(e, crown - (gable ? 0.083f : 0f), 0);
                            RoofTri(face, hub, Cap(e, k), Cap(e, k + 1));
                            if (!gable) continue;
                            // Raised folded collar follows the whole crown.
                            Vector3 Rim(float x, int j) => Cap(e - end * x, j) + Vector3.up * 0.014f;
                            RoofQuad(face, Cap(e,k), Rim(0,k), Rim(0,k+1), Cap(e,k+1));
                            RoofQuad(upSlope, Rim(0,k), Rim(0.044f,k), Rim(0.044f,k+1), Rim(0,k+1));
                            RoofQuad(-face, Rim(0.044f,k), Cap(e-end*0.044f,k), Cap(e-end*0.044f,k+1), Rim(0.044f,k+1));
                            if (k + 1 == segments)
                            {
                                Vector3 edge = Cap(e,segments);
                                Vector3 lower = edge - Vector3.up * 0.083f;
                                RoofTri(face, hub, edge, lower);
                                Vector3 back = -face * 0.08f;
                                RoofQuad(Vector3.down, hub, lower, lower + back, hub + back);
                                RoofQuad(RD(0,0,side), lower, Rim(0,segments), Rim(0.044f,segments), lower + back);
                            }
                        }
                    }
                }
            }
        }

        int chimneyStart = m.roofTris.Count;
        var chimneyAt = new List<float>(2);
        // chimneys stand on the ridge, their foot is buried in the roof
        if ((kind == RoofKind.Gable || kind == RoofKind.Hip || kind == RoofKind.Mansard) && roofRng.NextDouble() < chimneyChance)
        {
            float span = Mathf.Max(0f, kind == RoofKind.Hip ? ridgeHalf - 0.6f : ridgeHalf - 1.2f);
            int count = (L >= 12f && span >= 1.5f) ? 2 : 1;
            for (int k = 0; k < count; k++)
            {
                float s;
                if (count == 1) s = Mathf.Lerp(-span, span, (float)roofRng.NextDouble());
                else s = (k == 0 ? -1f : 1f) * span * Mathf.Lerp(0.4f, 1f, (float)roofRng.NextDouble());
                float top = yb + rise + 1f;
                float bottom = yb + rise - Mathf.Max(0.5f, 0.40f * (rise - mHLow) / (hw - mRun));
                if (facadeDetailsEnabled && decorEnabled)
                {
                    // One continuous shell instead of a shaft passing through
                    // two boxes and a second roof surface just 5 mm above them.
                    float radius = 0.35f, level = bottom;
                    void Course(float next, float height, bool metal = false)
                    {
                        for (int side = -1; side <= 1; side += 2)
                        for (int axis = 0; axis < 2; axis++)
                        {
                            Vector3 Point(float r, float y, int sign) => axis == 0
                                ? RP(s + side * r, y, sign * r) : RP(s + sign * r, y, side * r);
                            Vector3 normal = axis == 0 ? RD(side,0,0) : RD(0,0,side);
                            if (height == level) normal = next > radius ? Vector3.down : Vector3.up;
                            AddRoofPoly(m, new[] { Point(radius, level, -1), Point(radius, level, 1),
                                Point(next, height, 1), Point(next, height, -1) },
                                normal, !metal, metal ? roofMetres : wallMetres);
                        }
                        radius = next;
                        level = height;
                    }
                    Course(0.35f, top - 0.20f);
                    Course(0.39f, level);
                    Course(0.39f, top - 0.12f);
                    Course(0.37f, top - 0.10f);
                    Course(0.37f, top - 0.065f);
                    Course(0.435f, level, true);
                    Course(0.435f, top + 0.018f, true);
                    Course(0.395f, top + 0.045f, true);
                    RoofQuad(Vector3.up, RP(s-radius,level,-radius), RP(s+radius,level,-radius),
                             RP(s+radius,level,radius), RP(s-radius,level,radius));
                }
                else RBox(s - 0.35f, s + 0.35f, bottom, top, -0.35f, 0.35f);
                chimneyAt.Add(s);
                roofChimneys++;
            }
        }

        // the object: a child of the building (a gaze ray on the roof counts as that building), its vertices in the space of the
        // building's parent, so the wall UVs line up with the box walls
        var go = new GameObject("Roof");
        Transform bt = building.transform;
        if (bt.localScale == Vector3.one)
        {
            go.transform.SetParent(bt, false);
            go.transform.localPosition = -bt.localPosition;
        }
        else
        {
            go.transform.SetParent(bt.parent, false);   // the building is a scaled primitive: stand next to it and carry the tag itself
            go.transform.localPosition = Vector3.zero;
            Tag(go, id, cat, tile);
        }

        var mesh = new Mesh { name = "Roof_" + id };
        mesh.SetVertices(m.v);
        mesh.SetNormals(m.n);
        mesh.SetUVs(0, m.uv);
        // The weathering of the roofing (StreetDaylight, CITY_ROOF and CITY_TILE) needs the height on the
        // slope: 0 at the eave, 1 at the ridge (w = 2 marks it). The gable walls ignore it.
        float slopeRise = kind == RoofKind.Mono ? riseMono : (kind == RoofKind.Flat ? 0f : rise);
        var onSlope = new List<Vector4>(m.v.Count);
        for (int i = 0; i < m.v.Count; i++)
            onSlope.Add(new Vector4(slopeRise > 0.1f ? Mathf.Clamp01((m.v[i].y - yb) / slopeRise) : 0.5f, 0f, 0f, 2f));
        mesh.SetUVs(3, onSlope);
        bool hasWall = m.wallTris.Count > 0;
        mesh.subMeshCount = hasWall ? 2 : 1;
        mesh.SetTriangles(m.roofTris, 0);
        if (hasWall) mesh.SetTriangles(m.wallTris, 1);
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();

        Material roofMat = kind == RoofKind.Flat ? runtimeFlatRoof : runtimeRoofMats[Mathf.Clamp(matIndex, 0, runtimeRoofMats.Count - 1)];

        // the facade code builds dormers and the top storey on this
        var info = new RoofInfo();
        info.kind = kind;
        info.alongX = alongX;
        info.cx = cx;
        info.cz = cz;
        info.hl = hl;
        info.hw = hw;
        info.yb = yb;
        info.rise = rise;
        info.monoRise = highPlus ? riseMono : -riseMono;
        info.lowRise = kind == RoofKind.Mansard ? mHLow : rise;
        info.lowRun = kind == RoofKind.Mansard ? mRun : hw;
        info.ridgeHalf = ridgeHalf;
        info.roofMat = roofMat;
        info.wallMat = wallMat;
        info.chimneys = chimneyAt;
        roofInfos[index] = info;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterials = hasWall ? new[] { roofMat, wallMat } : new[] { roofMat };
        Mesh collision = mesh;
        if (chimneyStart > structureEnd)
        {
            m.roofTris.RemoveRange(structureEnd, chimneyStart - structureEnd);
            m.roofTris.AddRange(m.wallTris);
            // Compact the referenced corners as well as the index buffer.
            var structural = new List<Vector3>(m.roofTris.Count);
            for (int i = 0; i < m.roofTris.Count; i++)
            {
                structural.Add(m.v[m.roofTris[i]]);
                m.roofTris[i] = i;
            }
            collision = new Mesh { name = "RoofHull_" + id };
            collision.SetVertices(structural);
            collision.SetTriangles(m.roofTris, 0);
        }
        go.AddComponent<MeshCollider>().sharedMesh = collision;
        go.isStatic = true;
    }
}
