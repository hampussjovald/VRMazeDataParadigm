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
        public float rise;          // height of the ridge above the eave
        public float lowRise;       // height of the steep part (mansard) or of the whole slope
        public float lowRun;        // how far in the steep part goes (mansard) or half the width
        public float ridgeHalf;     // half the length of the ridge line
        public Material roofMat, wallMat;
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
    bool RoofEndCovered(List<Lot> lots, int index, bool alongX, int end)
    {
        Lot a = lots[index];
        float plane = alongX ? (end > 0 ? a.xb : a.xa) : (end > 0 ? a.zb : a.za);
        float lo = alongX ? a.za : a.xa;
        float hi = alongX ? a.zb : a.xb;
        for (int j = 0; j < lots.Count; j++)
        {
            if (j == index) continue;
            Lot b = lots[j];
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
        if (nrm.sqrMagnitude < 1e-8f) return;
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
                bool parapet = ph > 0.05f && W > 2f * pt + 0.4f && L > 2f * pt + 0.4f;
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
                RBox(s - 0.35f, s + 0.35f, yb + rise - 0.5f, yb + rise + 1f, -0.35f, 0.35f);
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
        info.lowRise = kind == RoofKind.Mansard ? mHLow : rise;
        info.lowRun = kind == RoofKind.Mansard ? mRun : hw;
        info.ridgeHalf = ridgeHalf;
        info.roofMat = roofMat;
        info.wallMat = wallMat;
        roofInfos[index] = info;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterials = hasWall ? new[] { roofMat, wallMat } : new[] { roofMat };
        go.AddComponent<MeshCollider>().sharedMesh = mesh;
        go.isStatic = true;
    }
}
