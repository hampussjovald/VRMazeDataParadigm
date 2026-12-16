using System.Collections.Generic;
using UnityEngine;

// Facade details on the buildings: what plain boxes and a few window models cannot give a city.
// This is another part of MazeCityGenerator (partial class). MazeCityDecor.cs calls it while it puts the windows and doors on a
// building. Everything is made in code (no models, no textures) and goes into ONE small mesh per building, a child of that
// building's Decor group, so it is switched off together with the windows when the building is far away:
//   - stone city (ochre and cream plaster): rusticated stone base, belt course, big cornice, window surrounds (pediments on the
//     first floor), bay windows (erkers) with a balcony on top, iron balconies, shopfronts with awnings, arched doors, mansard
//     roofs with dormers;
//   - art nouveau (rose plaster): stone base, arched doors, bay windows, balconies, tile roofs with dormers;
//   - brick (the three brick walls): brick corbel cornice, stone sills and lintels, a few balconies, dormers;
//   - modern (sage plaster): vertical battens, cantilevered balconies, a zinc top storey on a flat roof.
// The style comes from the name of the wall material (Plaster, Brick, Sage, Rose); plain colours use the material number.
// Nothing here has a collider. The materials are the textured ones in Assets/Materials/FacadeDetails (plain colours if empty).
// Every edge is slightly rounded and long runs are not ruler straight (FExtrudeEx), so nothing looks like a stack of boxes.
// This file holds the settings and the building blocks. MazeCityFacadePlan.cs decides which bay gets what, and
// MazeCityFacadeRoof.cs makes the dormers and the zinc top storey (they sit on the roofs made by MazeCityRoofs.cs).
public partial class MazeCityGenerator
{
    enum FStyle { Stone = 0, Jugend = 1, Modern = 2, Brick = 3 }

    // material slots of a facade mesh
    const int FTrim = 0, FStone = 1, FMetal = 2, FGlass = 3, FAwning = 4, FWall = 5, FRoof = 6, FZinc = 7, FClad = 8, FSlots = 9;
    const float FBaseDepth = 0.04f;     // the stone base stands this far out of the wall
    const float FCladDepth = 0.022f;    // depth of the vertical battens
    const float FModernOut = 0.03f;     // windows of modern buildings stand this far out of the wall, in front of the battens

    [Header("Facade details (part of the decor)")]
    [Tooltip("Stone base, belt course, cornice, window surrounds, door portals, downspouts, balconies, bay windows, shopfronts and dormers. Needs Decor Enabled. Off = plain walls with windows and doors.")]
    public bool facadeDetailsEnabled = true;
    [Tooltip("Dormer windows on pitched roofs and the zinc top storey of modern buildings.")]
    public bool dormersEnabled = true;
    [Tooltip("Cornices, window surrounds and balcony slabs: [0] cream stone (stone city, art nouveau), [1] sandstone (brick), [2] concrete (modern). Empty = plain colours.")]
    public Material[] facadeTrimMaterials;
    [Tooltip("The rusticated base of the ground floor, door steps and shop plinths. Empty = a plain stone colour.")]
    public Material facadeStoneMaterial;
    [Tooltip("Railings, downspouts and shop frames. Empty = dark iron.")]
    public Material facadeMetalMaterial;
    [Tooltip("Zinc of the modern top storey, door canopies and modern cornices. Empty = a grey colour.")]
    public Material facadeZincMaterial;
    [Tooltip("Shopfront glass and fan lights. Empty = dark glass.")]
    public Material facadeGlassMaterial;
    [Tooltip("The vertical boards of modern buildings. Empty = a dark green colour.")]
    public Material facadeCladdingMaterial;
    [Tooltip("Shop awnings, one is picked per building. Empty = dark green, dark red and navy.")]
    public Material[] facadeAwningMaterials;
    [Tooltip("Share of the possible bay windows that are made. 0 = none, 1 = the normal amount.")]
    [Range(0f, 1f)] public float bayWindowAmount = 1f;
    [Tooltip("Share of the possible balconies that are made. 0 = none, 1 = the normal amount.")]
    [Range(0f, 1f)] public float balconyAmount = 1f;
    [Tooltip("Share of the possible shopfronts that are made. 0 = none, 1 = the normal amount.")]
    [Range(0f, 1f)] public float shopfrontAmount = 1f;

    Material[] fTrim;
    Material[] fAwning;
    Material fStone, fMetal, fZinc, fGlass, fClad;
    int facadeCount, facadeTris, facadeErkers, facadeBalconies, facadeShops, facadeDormers;

    static Material FFallback(Color col, float smoothness, float metallic)
    {
        Material mat = NewMat(col);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
        return mat;
    }

    // Called once before the buildings get their details
    void BeginFacades()
    {
        facadeCount = 0;
        downspoutSpots.Clear();
        facadeTris = 0;
        facadeErkers = 0;
        facadeBalconies = 0;
        facadeShops = 0;
        facadeDormers = 0;

        Color[] trimColours = { new Color(0.86f, 0.83f, 0.74f), new Color(0.74f, 0.68f, 0.57f), new Color(0.66f, 0.67f, 0.66f) };
        fTrim = new Material[3];
        for (int i = 0; i < 3; i++)
        {
            bool given = facadeTrimMaterials != null && i < facadeTrimMaterials.Length && facadeTrimMaterials[i] != null;
            fTrim[i] = given ? facadeTrimMaterials[i] : FFallback(trimColours[i], 0.12f, 0f);
        }
        fStone = facadeStoneMaterial != null ? facadeStoneMaterial : FFallback(new Color(0.66f, 0.62f, 0.55f), 0.2f, 0f);
        fMetal = facadeMetalMaterial != null ? facadeMetalMaterial : FFallback(new Color(0.07f, 0.07f, 0.08f), 0.45f, 0.6f);
        fZinc = facadeZincMaterial != null ? facadeZincMaterial : FFallback(new Color(0.42f, 0.45f, 0.48f), 0.5f, 0.7f);
        fGlass = facadeGlassMaterial != null ? facadeGlassMaterial : FFallback(new Color(0.06f, 0.09f, 0.12f), 0.85f, 0f);
        fClad = facadeCladdingMaterial != null ? facadeCladdingMaterial : FFallback(new Color(0.27f, 0.38f, 0.28f), 0.15f, 0f);

        var awnings = new List<Material>();
        if (facadeAwningMaterials != null)
            foreach (Material am in facadeAwningMaterials)
                if (am != null) awnings.Add(am);
        if (awnings.Count == 0)
        {
            awnings.Add(FFallback(new Color(0.13f, 0.30f, 0.22f), 0.1f, 0f));
            awnings.Add(FFallback(new Color(0.42f, 0.12f, 0.12f), 0.1f, 0f));
            awnings.Add(FFallback(new Color(0.12f, 0.17f, 0.32f), 0.1f, 0f));
        }
        fAwning = awnings.ToArray();

    }

    void LogFacades()
    {
        Debug.Log("[MazeCity] facades: " + facadeCount + " buildings, " + (facadeTris / 3) + " triangles, " + facadeErkers + " bay windows, "
                  + facadeBalconies + " balconies, " + facadeShops + " shopfronts, " + facadeDormers + " dormers");
    }

    // =====================================================================
    // The mesh and its building blocks
    // =====================================================================

    sealed class FMesh
    {
        public readonly List<Vector3> v = new List<Vector3>(512);
        public readonly List<Vector3> n = new List<Vector3>(512);
        public readonly List<Vector2> uv = new List<Vector2>(512);
        public readonly List<int>[] tris = new List<int>[FSlots];

        // UV4 is only needed on meshes with projecting bays.
        public List<Vector3> skyOffsets;
        public Vector3 centre;
        public WallWrap wrap;
        public FStyle style;

        public Vector2 WallUV(Vector3 p, Vector3 normal)
        {
            float u = Mathf.Abs(normal.x) > Mathf.Abs(normal.z) ? p.z - centre.z : p.x - centre.x;
            return wrap.Face(u, p.y, normal);
        }

        public FMesh()
        {
            for (int i = 0; i < FSlots; i++) tris[i] = new List<int>(128);
        }
    }

    // One polygon (convex, 3 or more points) with flat shading. The winding is turned to match outHint, so the order the points
    // are given in does not matter. Roofing gets UVs that follow the slope; everything else gets UVs like the box walls.
    void FPoly(FMesh m, int slot, Vector3[] poly, Vector3 outHint)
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

        Vector3 ua, va;
        float metres;
        FUVAxes(slot, nrm, out ua, out va, out metres);

        int start = m.v.Count;
        for (int i = 0; i < poly.Length; i++)
        {
            m.v.Add(poly[i]);
            m.n.Add(nrm);
            m.uv.Add(slot == FWall && Mathf.Abs(nrm.y) < 0.01f
                ? m.WallUV(poly[i], nrm)
                : new Vector2(Vector3.Dot(poly[i], ua), Vector3.Dot(poly[i], va)) / metres);
        }
        List<int> list = m.tris[slot];
        for (int i = 1; i < poly.Length - 1; i++)
        {
            list.Add(start);
            list.Add(start + i);
            list.Add(start + i + 1);
        }
    }

    // The UV directions of a surface: roofing follows the slope, everything else is projected like the box walls (1 UV unit =
    // 1 metre, the wall material uses the wall texture size)
    void FUVAxes(int slot, Vector3 nrm, out Vector3 ua, out Vector3 va, out float metres)
    {
        metres = 1f;
        if (slot == FRoof)
        {
            Vector3 h = Vector3.Cross(Vector3.up, nrm);
            if (h.sqrMagnitude < 1e-4f) { ua = Vector3.right; va = Vector3.forward; }
            else { ua = h.normalized; va = Vector3.Cross(nrm, ua); }
            metres = roofTextureMetres > 0f ? roofTextureMetres : 2f;
        }
        else
        {
            if (Mathf.Abs(nrm.y) > 0.7f) { ua = Vector3.right; va = Vector3.forward; }
            else { ua = Mathf.Abs(nrm.x) > Mathf.Abs(nrm.z) ? Vector3.forward : Vector3.right; va = Vector3.up; }
            if (slot == FWall) metres = buildingTextureMetres > 0f ? buildingTextureMetres : 2.2f;
        }
    }

    // A point on a wall: u along the wall, y height, d out of the wall
    static Vector3 FP(DecorSeg s, float u, float y, float d)
    {
        return DecorPoint(s, u, y) + s.normal * d;
    }

    // The direction along the wall
    static Vector3 FU(DecorSeg s)
    {
        return s.xFace ? Vector3.forward : Vector3.right;
    }

    // =====================================================================
    // Rounded, slightly imperfect runs: no razor edges, nothing ruler straight
    // =====================================================================

    const float FRound = 0.012f;      // radius of the rounded edges of mouldings, sills, stones and frames (metres)
    const float FBevel = 0.01f;       // the ends of a run are chamfered this much (metres)
    const float FWaveStep = 1.25f;    // a long run of stone or plaster is bent a little every this many metres
    const float FWaveSag = 0.0035f;   // how far such a run strays from the straight line (metres)
    const int FRoundSegments = 3;     // segments of one rounded edge

    // A point of a profile: x = how far out of the wall, y = height
    struct FPt
    {
        public Vector2 p;
        public bool smooth;    // part of a curve: the shading runs on smoothly over this point (no edge)
        public FPt(Vector2 p, bool smooth)
        {
            this.p = p;
            this.smooth = smooth;
        }
    }

    // A box against a wall (d0 near, d1 far, no back face), faces left out on request. Its edges are rounded and its ends
    // chamfered (FExtrudeEx), only the edges against a face that is left out stay sharp.
    void FBoxX(FMesh m, int slot, DecorSeg s, float u0, float u1, float y0, float y1, float d0, float d1,
               bool capL, bool capR, bool bottom, bool top)
    {
        if (u1 - u0 < 1e-4f || y1 - y0 < 1e-4f || d1 - d0 < 1e-5f) return;
        var prof = new List<FPt>(4);
        prof.Add(new FPt(new Vector2(d0, y0), false));
        prof.Add(new FPt(new Vector2(d1, y0), false));
        prof.Add(new FPt(new Vector2(d1, y1), false));
        prof.Add(new FPt(new Vector2(d0, y1), false));
        FExtrudeEx(m, slot, s, prof, u0, u1, capL, capR, !bottom, !top);
    }

    void FBox(FMesh m, int slot, DecorSeg s, float u0, float u1, float y0, float y1, float d0, float d1)
    {
        FBoxX(m, slot, s, u0, u1, y0, y1, d0, d1, true, true, true, true);
    }

    // A profile along a wall. prof: x = how far out of the wall, y = height; the points go from the foot of the profile up to
    // its top, anticlockwise seen from the side with the wall on the left (the closing line along the wall is not drawn).
    void FExtrude(FMesh m, int slot, DecorSeg s, Vector2[] prof, float u0, float u1, bool capL, bool capR)
    {
        if (prof == null) return;
        var list = new List<FPt>(prof.Length);
        foreach (Vector2 p in prof) list.Add(new FPt(p, false));
        FExtrudeEx(m, slot, s, list, u0, u1, capL, capR, false, false);
    }

    // The sharp corners of a profile become small rounded edges (a real stone or a painted board never has a razor edge).
    // A corner next to a face that is left out stays sharp, so nothing opens up where the piece lies against something.
    static List<FPt> FRoundProfile(List<FPt> raw, bool skipFirst, bool skipLast)
    {
        int n = raw.Count;
        var o = new List<FPt>(n * (FRoundSegments + 1));
        o.Add(raw[0]);
        for (int i = 1; i < n - 1; i++)
        {
            FPt q = raw[i];
            bool hidden = (i == 1 && skipFirst) || (i == n - 2 && skipLast);
            if (q.smooth || hidden)
            {
                o.Add(q);
                continue;
            }
            Vector2 a = raw[i - 1].p, b = q.p, c = raw[i + 1].p;
            Vector2 d1 = a - b, d2 = c - b;
            float l1 = d1.magnitude, l2 = d2.magnitude;
            if (l1 < 1e-5f || l2 < 1e-5f)
            {
                o.Add(q);
                continue;
            }
            d1 /= l1;
            d2 /= l2;
            if (Vector2.Dot(-d1, d2) > 0.985f)   // hardly a corner: only the shading is made smooth
            {
                o.Add(new FPt(b, true));
                continue;
            }
            float r = Mathf.Min(FRound, 0.3f * l1, 0.3f * l2);
            Vector2 p1 = b + d1 * r, p2 = b + d2 * r;
            for (int j = 0; j <= FRoundSegments; j++)
            {
                float t = j / (float)FRoundSegments, w = 1f - t;
                o.Add(new FPt(w * w * p1 + 2f * w * t * b + t * t * p2, true));
            }
        }
        o.Add(raw[n - 1]);
        return o;
    }

    // The normal of a profile point (2D: x out of the wall, y up) on segment seg (the segment from point seg to seg + 1)
    static Vector2 FProfileNormal(List<FPt> prof, int j, int seg)
    {
        Vector2 t;
        if (prof[j].smooth && j > 0 && j < prof.Count - 1)
        {
            // At a small round against a long flat, favour the flat tangent.
            // Inside the round use the bisector, independent of sample spacing.
            Vector2 a = prof[j].p - prof[j - 1].p, b = prof[j + 1].p - prof[j].p;
            t = a.sqrMagnitude > 16f * b.sqrMagnitude ? a :
                b.sqrMagnitude > 16f * a.sqrMagnitude ? b : a.normalized + b.normalized;
        }
        else t = prof[seg + 1].p - prof[seg].p;
        if (t.sqrMagnitude < 1e-12f) return Vector2.up;
        t.Normalize();
        return new Vector2(t.y, -t.x);
    }

    // A profile run along a wall from u0 to u1, with rounded edges, smooth shading over the curves, chamfered ends where there
    // is a cap, and (for stone, plaster and the wall material) a long run is not perfectly straight: it sags and rises by a
    // few millimetres, never at its ends, so the pieces still meet at the corners. skipFirst / skipLast leave out the first /
    // last face of the profile (it lies against something).
    void FExtrudeEx(FMesh m, int slot, DecorSeg s, List<FPt> raw, float u0, float u1, bool capL, bool capR, bool skipFirst, bool skipLast, int course = -1, bool wornStep = false, bool mitre = false)
    {
        if (raw == null || raw.Count < 2 || u1 - u0 < 1e-5f) return;
        List<FPt> prof = FRoundProfile(raw, skipFirst, skipLast);
        int count = prof.Count;
        Vector3 nn = s.normal, uu = FU(s);

        float xmin = float.MaxValue, xmax = float.MinValue, ymin = float.MaxValue, ymax = float.MinValue;
        for (int i = 0; i < count; i++)
        {
            Vector2 p = prof[i].p;
            xmin = Mathf.Min(xmin, p.x);
            xmax = Mathf.Max(xmax, p.x);
            ymin = Mathf.Min(ymin, p.y);
            ymax = Mathf.Max(ymax, p.y);
        }
        float bevel = Mathf.Min(FBevel, 0.25f * (u1 - u0), 0.3f * (xmax - xmin), 0.3f * (ymax - ymin));
        bool bevelL = capL && bevel > 1e-4f, bevelR = capR && bevel > 1e-4f;

        // the profile at a chamfered end: pulled in by the chamfer
        var inset = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            Vector2 p = prof[i].p;
            // Scale the complete profile into the chamfer. Clamping individual
            // points collapses the rounded edges of thin flashings and pipe clips.
            float x = p.x - bevel * Mathf.InverseLerp(xmin, xmax, p.x);
            float y = p.y + bevel * (1f - 2f * Mathf.InverseLerp(ymin, ymax, p.y));
            inset[i] = new Vector2(x, y);
        }

        // Unroll the profile over the front, lips and returns. Anchor its
        // longest forward-facing run at the original wall height.
        float[] profileV = new float[count];
        int anchor = 0;
        float longest = 0f;
        for (int i = 1; i < count; i++)
        {
            Vector2 delta = prof[i].p - prof[i - 1].p;
            profileV[i] = profileV[i - 1] + delta.magnitude;
            if (delta.y > longest) { longest = delta.y; anchor = i - 1; }
        }
        float originV = prof[anchor].p.y - profileV[anchor];
        for (int i = 0; i < count; i++) profileV[i] += originV;
        Vector2 RunUV(int point, float along)
        {
            if (slot == FClad)
            {
                // The scan contains 21 horizontal boards. Give each batten
                // one plank and keep its grain continuous across window cuts.
                float centre = (u0 + u1) * 0.5f;
                int plank = Mathf.RoundToInt(centre * 5.4f);
                float cross = Mathf.InverseLerp(u0, u1, along);
                return new Vector2(profileV[point] + Mathf.Repeat(plank * 1.073f, 2.5f),
                    (plank + 0.105f + cross * 0.79f) * (2.5f / 21f));
            }
            if (slot != FWall) return new Vector2(along, profileV[point]);
            return m.WallUV(FP(s, along, profileV[point], 0f), nn);
        }

        // the rings along the wall
        var ru = new List<float>(8);
        var rIn = new List<bool>(8);
        float ua = bevelL ? u0 + bevel : u0, ub = bevelR ? u1 - bevel : u1;
        if (bevelL) { ru.Add(u0); rIn.Add(true); }
        ru.Add(ua); rIn.Add(false);
        bool wave = (slot == FTrim || slot == FStone || slot == FWall) && ub - ua > 2.5f;
        if (course >= 0)
        {
            // Stagger the vertical joints by half a block. Anchor the bond to the
            // entire facade so the courses continue across window and door openings.
            const float length = 1.24f;
            float origin = s.lo + (course % 2) * length * 0.5f;
            float first = origin + Mathf.Ceil((ua + 0.26f - origin) / length) * length;
            int joints = Mathf.FloorToInt((ub - 0.26f - first) / length) + 1;
            for (int j = 0; j < joints; j++)
            {
                // The mason works to a bond, with slight variation in stone
                // length and wear. Do not shift the edges at openings.
                float nominal = first + j * length;
                float wear = Mathf.PerlinNoise(nominal * 1.71f + 32f, s.plane * 0.7f + course * 2.13f);
                float joint = nominal + (wear - 0.5f) * 0.18f;
                float cut = bevel * (0.8f + 0.65f * wear);
                ru.Add(joint - cut); rIn.Add(false);
                ru.Add(joint); rIn.Add(true);
                ru.Add(joint + cut); rIn.Add(false);
            }
        }
        else if (wornStep)
        {
            for (int j = 1; j < 12; j++) { ru.Add(Mathf.Lerp(ua, ub, j / 12f)); rIn.Add(false); }
        }
        else if (wave)
        {
            int steps = Mathf.CeilToInt((ub - ua) / FWaveStep);
            for (int k = 1; k < steps; k++) { ru.Add(Mathf.Lerp(ua, ub, k / (float)steps)); rIn.Add(false); }
        }
        ru.Add(ub); rIn.Add(false);
        if (bevelR) { ru.Add(u1); rIn.Add(true); }
        int rings = ru.Count;

        var dy = new float[rings];
        var dd = new float[rings];
        if (wornStep)
        {
            // Foot traffic rounds the nosing most just off centre. The ends
            // stay pinned under the jambs and the base remains buried.
            float bias = 0.1f * Mathf.Sin(s.plane + u0);
            for (int k = 1; k < rings - 1; k++)
            {
                float t = Mathf.Clamp01((ru[k] - ua) / (ub - ua));
                float hollow = Mathf.Sin(t * Mathf.PI);
                float wear = hollow * hollow * (0.65f + 0.35f * Mathf.Cos((t - 0.5f - bias) * 8f));
                dy[k] = -0.011f * wear;
                dd[k] = -0.006f * wear;
            }
        }
        else if (wave)
        {
            for (int k = 0; k < rings; k++)
            {
                if (rIn[k]) continue;
                float t = Mathf.Clamp01((ru[k] - ua) / (ub - ua));
                float taper = Mathf.Sin(t * Mathf.PI);
                Vector3 w = FP(s, ru[k], 0f, 0f);
                float key = (s.xFace ? w.z : w.x) * 0.55f;
                float row = ymin * 0.37f + s.plane * 0.11f;
                dy[k] = (Mathf.PerlinNoise(key + 13.7f, row) - 0.5f) * 2f * FWaveSag * taper;
                dd[k] = -Mathf.Abs(Mathf.PerlinNoise(key + 71.3f, row + 5.9f) - 0.5f) * 1.2f * FWaveSag * taper;   // only into the wall
            }
        }

        // Cut each open end on the 45 degree bisector. Matching profiles
        // meet at every depth, including the underside of each projecting lip.
        Vector3 RingPoint(int ring, Vector2 q)
        {
            float u = ru[ring];
            if (mitre && ring == 0 && !capL) u -= q.x;
            if (mitre && ring == rings - 1 && !capR) u += q.x;
            return FP(s, u, q.y + dy[ring], q.x + dd[ring]);
        }
        List<int> list = m.tris[slot];
        for (int k = 0; k + 1 < rings; k++)
        {
            bool bevelBand = rIn[k] || rIn[k + 1];
            int previous = -1, lastPoint = -1;
            for (int i = 0; i + 1 < count; i++)
            {
                if (i == 0 && skipFirst) continue;
                if (i == count - 2 && skipLast) continue;
                Vector2 qa0 = rIn[k] ? inset[i] : prof[i].p, qb0 = rIn[k] ? inset[i + 1] : prof[i + 1].p;
                Vector2 qa1 = rIn[k + 1] ? inset[i] : prof[i].p, qb1 = rIn[k + 1] ? inset[i + 1] : prof[i + 1].p;
                Vector3 A = RingPoint(k, qa0);
                Vector3 D = RingPoint(k, qb0);
                Vector3 B = RingPoint(k + 1, qa1);
                Vector3 C = RingPoint(k + 1, qb1);

                Vector2 t2 = prof[i + 1].p - prof[i].p;
                if (t2.sqrMagnitude < 1e-12f) continue;
                t2.Normalize();
                Vector3 segN = (nn * t2.y - Vector3.up * t2.x).normalized;
                Vector3 fn = Vector3.Cross(B - A, D - A);
                if (fn.sqrMagnitude < 1e-12f) fn = segN;
                fn.Normalize();
                bool flip = Vector3.Dot(fn, segN) < 0f;
                if (flip) fn = -fn;

                Vector3 nA, nD;
                if (bevelBand)
                {
                    nA = fn;
                    nD = fn;
                }
                else
                {
                    Vector2 a2 = FProfileNormal(prof, i, i), b2 = FProfileNormal(prof, i + 1, i);
                    nA = (nn * a2.x + Vector3.up * a2.y).normalized;
                    nD = (nn * b2.x + Vector3.up * b2.y).normalized;
                }

                // Share vertices along smooth curves so tangent-space normals
                // also interpolate across the round. Keep hard bevels split.
                int ab = previous;
                if (lastPoint != i || !prof[i].smooth || bevelBand)
                {
                    ab = m.v.Count;
                    m.v.Add(A); m.v.Add(B);
                    m.n.Add(nA); m.n.Add(nA);
                    m.uv.Add(RunUV(i, ru[k]));
                    m.uv.Add(RunUV(i, ru[k + 1]));
                }
                int dc = m.v.Count;
                m.v.Add(D); m.v.Add(C);
                m.n.Add(nD); m.n.Add(nD);
                m.uv.Add(RunUV(i + 1, ru[k]));
                m.uv.Add(RunUV(i + 1, ru[k + 1]));
                previous = dc;
                lastPoint = i + 1;
                if (!flip)
                {
                    list.Add(ab); list.Add(ab + 1); list.Add(dc + 1);
                    list.Add(ab); list.Add(dc + 1); list.Add(dc);
                }
                else
                {
                    list.Add(ab); list.Add(dc + 1); list.Add(ab + 1);
                    list.Add(ab); list.Add(dc); list.Add(dc + 1);
                }
            }
        }

        for (int side = 0; side < 2; side++)
        {
            if (side == 0 ? !capL : !capR) continue;
            int k = side == 0 ? 0 : rings - 1;
            float uc = ru[k];
            Vector3 capHint = side == 0 ? -uu : uu;
            // Fold the material around the end of the run. Use the actual
            // profile for triangulation, including undercuts in the moulding.
            var pts = new Vector3[count];
            Vector2 last = rIn[k] ? inset[count - 1] : prof[count - 1].p;
            pts[0] = FP(s, uc, last.y + dy[k], last.x + dd[k]);
            for (int i = 1; i < count; i++)
            {
                Vector2 q = rIn[k] ? inset[i - 1] : prof[i - 1].p;
                pts[i] = FP(s, uc, q.y + dy[k], q.x + dd[k]);
            }
            FProfileCap(m, slot, s, pts, capHint, uc, xmax - bevel, side == 0 ? -1f : 1f);
        }
    }

    // Curved parts of a moulding, added to a profile list (the points between the two ends are smooth)
    // An S-shaped cyma from a to b. recta: slow, fast, slow (the classic ogee); otherwise the reverse ogee.
    static void FCyma(List<FPt> l, Vector2 a, Vector2 b, bool recta, int n)
    {
        for (int i = 0; i <= n; i++)
        {
            float t = i / (float)n;
            float s3 = t * t * (3f - 2f * t);
            float g = recta ? s3 : 2f * t - s3;
            l.Add(new FPt(new Vector2(Mathf.Lerp(a.x, b.x, g), Mathf.Lerp(a.y, b.y, t)), i > 0 && i < n));
        }
    }

    // A cove (hollow quarter round) from a, going up, to b, going out
    static void FCove(List<FPt> l, Vector2 a, Vector2 b, int n)
    {
        for (int i = 0; i <= n; i++)
        {
            float ang = 0.5f * Mathf.PI * i / n;
            l.Add(new FPt(new Vector2(a.x + (b.x - a.x) * (1f - Mathf.Cos(ang)), a.y + (b.y - a.y) * Mathf.Sin(ang)), i > 0 && i < n));
        }
    }

    // A torus (half round bead) from a up to b, bulging out by bulge
    static void FTorus(List<FPt> l, Vector2 a, Vector2 b, float bulge, int n)
    {
        for (int i = 0; i <= n; i++)
        {
            float t = i / (float)n;
            l.Add(new FPt(new Vector2(Mathf.Lerp(a.x, b.x, t) + bulge * Mathf.Sin(t * Mathf.PI), Mathf.Lerp(a.y, b.y, t)), i > 0 && i < n));
        }
    }

    // Ear clipping keeps the triangles inside concave ogees and drip lips.
    // Work in local depth/height to avoid cancellation at distant coordinates.
    static void FProfileCap(FMesh m, int slot, DecorSeg s, Vector3[] pts, Vector3 normal,
                            float u, float front, float direction)
    {
        float Turn(Vector2 a, Vector2 b, Vector2 c) =>
            (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);

        int start = m.v.Count;
        var local = new Vector2[pts.Length];
        var ring = new List<int>(pts.Length);
        float area = 0f;
        Vector3 origin = FP(s, u, 0f, 0f);
        for (int i = 0; i < pts.Length; i++)
        {
            Vector3 p = pts[i];
            float depth = Vector3.Dot(p - origin, s.normal);
            float along = u + direction * (front - depth);
            local[i] = new Vector2(depth, p.y);
            if (i > 1) area += Turn(local[0], local[i - 1], local[i]);
            m.v.Add(p);
            m.n.Add(normal);
            m.uv.Add(slot == FWall ? m.WallUV(FP(s, along, p.y, 0f), s.normal) : new Vector2(along, p.y));
            ring.Add(i);
        }
        if (area < 0f) ring.Reverse();
        bool reverse = Vector3.Dot(Vector3.Cross(s.normal, Vector3.up), normal) < 0f;
        var tris = m.tris[slot];
        while (ring.Count >= 3)
        {
            int remove = -1;
            for (int i = 0; i < ring.Count; i++)
            {
                int a = ring[(i + ring.Count - 1) % ring.Count], b = ring[i], c = ring[(i + 1) % ring.Count];
                float cross = Turn(local[a], local[b], local[c]);
                if (Mathf.Abs(cross) < 1e-10f) { remove = i; break; }
                if (cross < 0f) continue;
                bool blocked = false;
                foreach (int j in ring)
                {
                    if (j == a || j == b || j == c) continue;
                    if (Turn(local[a], local[b], local[j]) >= 0f && Turn(local[b], local[c], local[j]) >= 0f &&
                        Turn(local[c], local[a], local[j]) >= 0f) { blocked = true; break; }
                }
                if (blocked) continue;
                tris.Add(start + a);
                tris.Add(start + (reverse ? c : b));
                tris.Add(start + (reverse ? b : c));
                remove = i;
                break;
            }
            if (remove < 0) break;
            ring.RemoveAt(remove);
        }
    }

    // A round upright pipe (a downspout): bottom = the middle of its foot
    void FTube(FMesh m, int slot, Vector3 bottom, float height, float radius, int segments)
    {
        if (height <= 0f || radius <= 0f || segments < 3) return;
        List<int> list = m.tris[slot];
        Vector3 up = Vector3.up * height;
        float step = 2f * Mathf.PI / segments;
        for (int i = 0; i < segments; i++)
        {
            float a0 = i * step, a1 = (i + 1) * step;
            Vector3 d0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)), d1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
            Vector3 p0 = bottom + d0 * radius, p1 = bottom + d1 * radius;
            int st = m.v.Count;
            m.v.Add(p0); m.v.Add(p0 + up); m.v.Add(p1 + up); m.v.Add(p1);
            m.n.Add(d0); m.n.Add(d0); m.n.Add(d1); m.n.Add(d1);
            float arc0 = a0 * radius, arc1 = a1 * radius;
            m.uv.Add(new Vector2(arc0, bottom.y)); m.uv.Add(new Vector2(arc0, bottom.y + height));
            m.uv.Add(new Vector2(arc1, bottom.y + height)); m.uv.Add(new Vector2(arc1, bottom.y));
            bool ok = Vector3.Dot(Vector3.Cross(m.v[st + 1] - m.v[st], m.v[st + 2] - m.v[st]), d0 + d1) > 0f;
            if (ok)
            {
                list.Add(st); list.Add(st + 1); list.Add(st + 2);
                list.Add(st); list.Add(st + 2); list.Add(st + 3);
            }
            else
            {
                list.Add(st); list.Add(st + 2); list.Add(st + 1);
                list.Add(st); list.Add(st + 3); list.Add(st + 2);
            }
        }
    }

    // A box that stands free (railing bars and rails): c = the middle of its bottom, ax and az = horizontal axes
    void FOBox(FMesh m, int slot, Vector3 c, Vector3 ax, Vector3 az, float hx, float height, float hz)
    {
        Vector3 e0 = ax * hx, e1 = az * hz, top = Vector3.up * height;
        Vector3 a0 = c - e0 - e1, a1 = c + e0 - e1, a2 = c + e0 + e1, a3 = c - e0 + e1;
        FPoly(m, slot, new[] { a0, a1, a2, a3 }, Vector3.down);
        FPoly(m, slot, new[] { a0 + top, a1 + top, a2 + top, a3 + top }, Vector3.up);
        FPoly(m, slot, new[] { a0, a1, a1 + top, a0 + top }, -az);
        FPoly(m, slot, new[] { a3, a2, a2 + top, a3 + top }, az);
        FPoly(m, slot, new[] { a0, a3, a3 + top, a0 + top }, -ax);
        FPoly(m, slot, new[] { a1, a2, a2 + top, a1 + top }, ax);
    }

    // A box along the world axes
    void FAABox(FMesh m, int slot, float x0, float x1, float y0, float y1, float z0, float z1, bool bottom)
    {
        FPoly(m, slot, new[] { new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1) }, Vector3.up);
        FPoly(m, slot, new[] { new Vector3(x0, y0, z0), new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x0, y1, z0) }, Vector3.back);
        FPoly(m, slot, new[] { new Vector3(x0, y0, z1), new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1) }, Vector3.forward);
        FPoly(m, slot, new[] { new Vector3(x0, y0, z0), new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x0, y1, z0) }, Vector3.left);
        FPoly(m, slot, new[] { new Vector3(x1, y0, z0), new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x1, y1, z0) }, Vector3.right);
        if (bottom) FPoly(m, slot, new[] { new Vector3(x0, y0, z0), new Vector3(x1, y0, z0), new Vector3(x1, y0, z1), new Vector3(x0, y0, z1) }, Vector3.down);
    }

    // =====================================================================
    // Wall features
    // =====================================================================

    // The rusticated stone base of the ground floor: courses of about 0.6 m with a V-shaped joint between them (both courses are
    // chamfered there), cut around the holes of the windows and the door, with a flat stone over and under each hole inside its
    // course and a keystone over every window. e0 / e1 = how far it runs on past the corner at the two ends (a corner where the
    // next wall has a base too). holes = the holes of this wall, sorted along it.
    void FBase(FacadeCtx fc, DecorSeg s, float yTop, float e0, float e1, List<WallOpening> holes)
    {
        int n = Mathf.Max(1, Mathf.RoundToInt((yTop - fc.y0) / 0.6f));
        float h = (yTop - fc.y0) / n;
        float lo = s.lo - e0, hi = s.hi + e1;
        for (int k = 0; k < n; k++)
        {
            float ya = fc.y0 + k * h, yb = fc.y0 + (k + 1) * h;
            float a = lo;
            bool capA = false;
            foreach (WallOpening o in holes)
            {
                if (o.y1 <= ya + 0.001f || o.y0 >= yb - 0.001f) continue;   // the hole does not reach into this course
                if (o.u0 > a + 0.01f) FCourse(fc, s, a, o.u0, ya, yb, k, capA, true);
                a = Mathf.Max(a, o.u1);
                capA = true;
                if (o.y1 < yb - 0.02f) FBoxX(fc.m, FStone, s, o.u0, o.u1, o.y1, yb, 0f, FBaseDepth, false, false, true, false);
                if (o.y0 > ya + 0.02f) FBoxX(fc.m, FStone, s, o.u0, o.u1, ya, o.y0, 0f, FBaseDepth, false, false, false, true);
            }
            if (hi > a + 0.01f) FCourse(fc, s, a, hi, ya, yb, k, capA, false);
        }
        // FDress owns the head and jambs, including arched openings.
    }

    // One course of the base from u0 to u1 and from ya to yb, chamfered at its top and (except the lowest one) at its bottom
    void FCourse(FacadeCtx fc, DecorSeg s, float u0, float u1, float ya, float yb, int course, bool capL, bool capR)
    {
        bool lowest = course == 0;
        const float v = 0.016f;
        var prof = new List<FPt>(6);
        prof.Add(new FPt(new Vector2(0f, ya), false));
        if (lowest) prof.Add(new FPt(new Vector2(FBaseDepth, ya), false));
        else
        {
            prof.Add(new FPt(new Vector2(FBaseDepth - v, ya), false));
            prof.Add(new FPt(new Vector2(FBaseDepth, ya + v), false));
        }
        prof.Add(new FPt(new Vector2(FBaseDepth, yb - v), false));
        prof.Add(new FPt(new Vector2(FBaseDepth - v, yb), false));
        prof.Add(new FPt(new Vector2(0f, yb), false));
        FExtrudeEx(fc.m, FStone, s, prof, u0, u1, capL, capR, lowest, false, course);
    }

    // The belt course (kordongband) between the stone base and the first floor: a band with a bead under a weathered top
    void FBelt(FacadeCtx fc, DecorSeg s, float y, float u0, float u1, bool capL, bool capR)
    {
        var prof = new List<FPt>(24);
        prof.Add(new FPt(new Vector2(0f, y - 0.14f), false));
        prof.Add(new FPt(new Vector2(0.11f, y - 0.14f), false));
        FTorus(prof, new Vector2(0.11f, y - 0.125f), new Vector2(0.11f, y - 0.065f), 0.03f, 6);
        prof.Add(new FPt(new Vector2(0.15f, y - 0.05f), false));
        prof.Add(new FPt(new Vector2(0.15f, y + 0.042f), false));
        prof.Add(new FPt(new Vector2(0.0825f, y + 0.14f), false));
        prof.Add(new FPt(new Vector2(0f, y + 0.14f), false));
        FExtrudeEx(fc.m, FTrim, s, prof, u0, u1, capL, capR, false, false, mitre: true);
    }

    // How far the cornice reaches down from the top of the wall (downspouts and dormers keep below it)
    float FCorniceDrop(FacadeCtx fc)
    {
        if (fc.plain || fc.style == FStyle.Brick) return 0.44f;
        if (fc.style == FStyle.Stone) return 0.72f;
        return fc.style == FStyle.Jugend ? 0.5f : 0.1f;
    }

    // The cornice under the roof: yt = the top of the wall. The stone and art nouveau cornices are real mouldings (ogees, a
    // cove and a bead, a drip under the corona), not stacked steps.
    void FCornice(FacadeCtx fc, DecorSeg s, float yt, float u0, float u1, bool capL, bool capR)
    {
        var prof = new List<FPt>(48);
        int slot = FTrim;
        if (fc.plain || fc.style == FStyle.Brick)
        {
            // corbelled courses of the wall material
            slot = FWall;
            Vector2[] steps =
            {
                new Vector2(0f, yt - 0.44f), new Vector2(0.05f, yt - 0.44f), new Vector2(0.05f, yt - 0.30f), new Vector2(0.10f, yt - 0.30f),
                new Vector2(0.10f, yt - 0.16f), new Vector2(0.16f, yt - 0.16f), new Vector2(0.16f, yt), new Vector2(0f, yt)
            };
            foreach (Vector2 p in steps) prof.Add(new FPt(p, false));
        }
        else if (fc.style == FStyle.Stone)
        {
            prof.Add(new FPt(new Vector2(0f, yt - 0.72f), false));
            prof.Add(new FPt(new Vector2(0.07f, yt - 0.72f), false));
            prof.Add(new FPt(new Vector2(0.07f, yt - 0.66f), false));
            FCyma(prof, new Vector2(0.075f, yt - 0.645f), new Vector2(0.17f, yt - 0.54f), false, 8);   // bed moulding
            prof.Add(new FPt(new Vector2(0.175f, yt - 0.515f), false));
            prof.Add(new FPt(new Vector2(0.33f, yt - 0.475f), false));                                  // soffit, falling to the drip
            prof.Add(new FPt(new Vector2(0.345f, yt - 0.455f), false));
            prof.Add(new FPt(new Vector2(0.345f, yt - 0.27f), false));                                  // corona
            prof.Add(new FPt(new Vector2(0.355f, yt - 0.255f), false));
            FCyma(prof, new Vector2(0.355f, yt - 0.24f), new Vector2(0.39f, yt - 0.09f), true, 10);    // cymatium
            prof.Add(new FPt(new Vector2(0.39f, yt - 0.06f), false));
            prof.Add(new FPt(new Vector2(0.345f, yt), false));                                           // weathered top
            prof.Add(new FPt(new Vector2(0f, yt), false));
        }
        else if (fc.style == FStyle.Jugend)
        {
            prof.Add(new FPt(new Vector2(0f, yt - 0.50f), false));
            prof.Add(new FPt(new Vector2(0.10f, yt - 0.50f), false));
            prof.Add(new FPt(new Vector2(0.10f, yt - 0.41f), false));
            FCove(prof, new Vector2(0.105f, yt - 0.395f), new Vector2(0.255f, yt - 0.25f), 10);        // the big hollow
            prof.Add(new FPt(new Vector2(0.27f, yt - 0.235f), false));
            FTorus(prof, new Vector2(0.27f, yt - 0.215f), new Vector2(0.27f, yt - 0.075f), 0.035f, 10);
            prof.Add(new FPt(new Vector2(0.285f, yt - 0.055f), false));
            prof.Add(new FPt(new Vector2(0.255f, yt), false));
            prof.Add(new FPt(new Vector2(0f, yt), false));
        }
        else
        {
            // modern: a thin zinc flashing
            slot = FZinc;
            prof.Add(new FPt(new Vector2(0f, yt - 0.10f), false));
            prof.Add(new FPt(new Vector2(0.16f, yt - 0.10f), false));
            prof.Add(new FPt(new Vector2(0.16f, yt), false));
            prof.Add(new FPt(new Vector2(0f, yt), false));
        }
        FExtrudeEx(fc.m, slot, s, prof, u0, u1, capL, capR, false, false, mitre: true);
    }

    // A triangular pediment over a window
    void FPediment(FMesh m, int slot, DecorSeg s, float u0, float u1, float yBase, float hgt, float d0, float d1)
    {
        float um = (u0 + u1) * 0.5f;
        Vector3 uu = FU(s);
        FPoly(m, slot, new[] { FP(s, u0, yBase, d1), FP(s, u1, yBase, d1), FP(s, um, yBase + hgt, d1) }, s.normal);
        FPoly(m, slot, new[] { FP(s, u0, yBase, d0), FP(s, um, yBase + hgt, d0), FP(s, um, yBase + hgt, d1), FP(s, u0, yBase, d1) },
              uu * (-hgt) + Vector3.up * (um - u0));
        FPoly(m, slot, new[] { FP(s, u1, yBase, d0), FP(s, um, yBase + hgt, d0), FP(s, um, yBase + hgt, d1), FP(s, u1, yBase, d1) },
              uu * hgt + Vector3.up * (u1 - um));
    }

    // A half ring (arch) around an arched window or door, springing at ySpring, with a plain foot on each side
    void FArch(FMesh m, int slot, DecorSeg s, float uc, float ySpring, float rin, float rout, float d0, float d1, int segments)
    {
        Vector3 uu = FU(s);
        for (int i = 0; i < segments; i++)
        {
            float a0 = Mathf.PI * i / segments, a1 = Mathf.PI * (i + 1) / segments;
            float c0 = Mathf.Cos(a0), sn0 = Mathf.Sin(a0), c1 = Mathf.Cos(a1), sn1 = Mathf.Sin(a1);
            FPoly(m, slot, new[]
            {
                FP(s, uc + rin * c0, ySpring + rin * sn0, d1), FP(s, uc + rout * c0, ySpring + rout * sn0, d1),
                FP(s, uc + rout * c1, ySpring + rout * sn1, d1), FP(s, uc + rin * c1, ySpring + rin * sn1, d1)
            }, s.normal);
            float am = (a0 + a1) * 0.5f;
            FPoly(m, slot, new[]
            {
                FP(s, uc + rin * c0, ySpring + rin * sn0, d0), FP(s, uc + rin * c1, ySpring + rin * sn1, d0),
                FP(s, uc + rin * c1, ySpring + rin * sn1, d1), FP(s, uc + rin * c0, ySpring + rin * sn0, d1)
            }, -uu * Mathf.Cos(am) - Vector3.up * Mathf.Sin(am));
            FPoly(m, slot, new[]
            {
                FP(s, uc + rout * c0, ySpring + rout * sn0, d0), FP(s, uc + rout * c1, ySpring + rout * sn1, d0),
                FP(s, uc + rout * c1, ySpring + rout * sn1, d1), FP(s, uc + rout * c0, ySpring + rout * sn0, d1)
            }, uu * Mathf.Cos(am) + Vector3.up * Mathf.Sin(am));
        }
        FBoxX(m, slot, s, uc - rout, uc - rin, ySpring - 0.12f, ySpring, d0, d1, true, true, true, false);
        FBoxX(m, slot, s, uc + rin, uc + rout, ySpring - 0.12f, ySpring, d0, d1, true, true, true, false);
    }

    // Scanned single lights get a painted outer sash. Arches and divided models keep their own bars.
    // Recesses already have glass 12 mm behind the leaf. Surface windows need their own pane.
    void FStandIn(FacadeCtx fc, DecorSeg face, Bounds frame, float d, bool recessed = false, bool outerSash = false)
    {
        float inset = recessed ? OpeningInset : 0.04f;
        float u0 = (face.xFace ? frame.min.z : frame.min.x) + inset, u1 = (face.xFace ? frame.max.z : frame.max.x) - inset;
        float y0 = frame.min.y + inset, y1 = frame.max.y - inset;
        float width = u1 - u0, height = y1 - y0;
        if (width < 0.05f || height < 0.05f) return;
        if (!recessed) FBox(fc.m, FGlass, face, u0, u1, y0, y1, d + 0.002f, d + 0.006f);

        // The scanned frame is compressed to 35 mm in front of the leaf.
        // Set the secondary sash just outside it, still inside the reveal.
        float plane = outerSash ? d + 0.074f : (recessed ? d - 0.003f : d + 0.012f);
        void Strip(float a, float b, float bottom, float top)
        {
            if (outerSash)
            {
                // Capture side light on the deep inner edges without extruding
                // the concealed back and every joint as a separate solid.
                float back = d + 0.018f;
                Vector3 axis = FU(face);
                if (b - a > top - bottom)
                {
                    if (bottom > y0) FPoly(fc.m, FTrim, new[] { FP(face,a,bottom,back), FP(face,b,bottom,back),
                        FP(face,b,bottom,plane), FP(face,a,bottom,plane) }, Vector3.down);
                    if (top < y1) FPoly(fc.m, FTrim, new[] { FP(face,a,top,back), FP(face,b,top,back),
                        FP(face,b,top,plane), FP(face,a,top,plane) }, Vector3.up);
                }
                else
                {
                    if (a > u0) FPoly(fc.m, FTrim, new[] { FP(face,a,bottom,back), FP(face,a,top,back),
                        FP(face,a,top,plane), FP(face,a,bottom,plane) }, -axis);
                    if (b < u1) FPoly(fc.m, FTrim, new[] { FP(face,b,bottom,back), FP(face,b,top,back),
                        FP(face,b,top,plane), FP(face,b,bottom,plane) }, axis);
                }
            }
            FPoly(fc.m, FTrim, new[] {
                FP(face, a, bottom, plane), FP(face, b, bottom, plane),
                FP(face, b, top, plane), FP(face, a, top, plane)
            }, face.normal);
        }

        float rail = Mathf.Min(0.065f, Mathf.Min(width, height) * 0.09f);
        Strip(u0, u1, y0, y0 + rail);
        Strip(u0, u1, y1 - rail, y1);
        Strip(u0, u0 + rail, y0 + rail, y1 - rail);
        Strip(u1 - rail, u1, y0 + rail, y1 - rail);

        // Stockholm cross-post windows have smaller upper lights above paired casements.
        float mid = (u0 + u1) * 0.5f;
        float split = y0 + height * (fc.style == FStyle.Modern ? 0.76f : 0.66f);
        bool transom = height >= 1.35f;
        if (transom) Strip(u0 + rail, u1 - rail, split - rail * 0.5f, split + rail * 0.5f);
        if (width < 0.8f) return;
        float left = mid - rail * 0.5f, right = mid + rail * 0.5f;
        Strip(left, right, y0 + rail, transom ? split - rail * 0.5f : y1 - rail);
        if (transom) Strip(left, right, split + rail * 0.5f, y1 - rail);
    }

    // Sill and surround of a window (or of a pair): u0..u1, y0..y1 = the hole (the frame), dg = the face of the wall there,
    // reveal = how deep the window sits in the wall (0 = on the wall), arched + archRise = an arched window (its top rises by
    // archRise), onBase = on the stone base (that has its keystone instead of a surround), door = a balcony door (a threshold, no
    // stone sill). floor 9 = a dormer window. Every piece starts right at the frame, so nothing floats.
    void FDress(FacadeCtx fc, DecorSeg s, float u0, float u1, float y0, float y1, int floor, float dg, float reveal, bool arched, float archRise, bool onBase, bool door)
    {
        FMesh m = fc.m;
        float u = (u0 + u1) * 0.5f, w = u1 - u0;
        if (reveal > 0f)
        {
            FSill(m, s, u0 - 0.02f, u1 + 0.02f, y0, -reveal + 0.035f, dg + 0.05f);   // sheet metal, under the frame and out over the wall
            if (arched && archRise > 0.03f) FArchHead(fc, s, u0, u1, y1, archRise, dg, reveal, onBase);
        }
        if (fc.style == FStyle.Modern)
        {
            if (reveal > 0f) FFlashing(m, s, u0, u1, y0, y1);
            return;
        }
        float sw = w + 0.24f;
        float sTop = reveal > 0f ? y0 - 0.03f : y0 + 0.005f;   // under the metal sill, or right under the frame
        if (!door)
        {
            // A sloped stone stool with a projecting nose and recessed drip.
            FExtrude(m, FTrim, s, new[] {
                new Vector2(dg, sTop - 0.092f), new Vector2(dg + 0.085f, sTop - 0.092f),
                new Vector2(dg + 0.111f, sTop - 0.064f), new Vector2(dg + 0.148f, sTop - 0.064f),
                new Vector2(dg + 0.148f, sTop - 0.012f), new Vector2(dg, sTop)
            }, u - sw * 0.5f, u + sw * 0.5f, true, true);
        }
        // Close the jambs against the stool and the actual spring line.
        const float band = 0.11f;
        float jambTop = y1;
        if (arched && reveal <= 0f) jambTop -= w * 0.5f;
        else if (arched && archRise > 0.03f) jambTop -= archRise;
        float foot = door ? y0 : sTop;
        FBox(m, FTrim, s, u0 - band, u0, foot, jambTop, dg - 0.006f, dg + 0.046f);
        FBox(m, FTrim, s, u1, u1 + band, foot, jambTop, dg - 0.006f, dg + 0.046f);
        if (arched && (reveal <= 0f || archRise > 0.03f))
        {
            if (reveal <= 0f) FArch(m, FTrim, s, u, y1 - w * 0.5f, w * 0.5f + 0.015f, w * 0.5f + 0.17f, dg, dg + 0.08f, 10);
            return;
        }
        float lw = w + 2f * band;
        if (onBase || fc.plain)
        {
            FBox(m, FTrim, s, u0 - band, u1 + band, y1, y1 + 0.144f, dg - 0.006f, dg + 0.075f);
            return;
        }
        if (fc.style == FStyle.Brick && floor < 2)
        {
            // A shallow jack arch. The joints fan out towards the top.
            int stones = 2 * Mathf.Clamp(Mathf.RoundToInt(lw / 0.38f), 2, 6) + 1;
            for (int j = 0; j < stones; j++)
            {
                float a = (float)j / stones - 0.5f, b = (float)(j + 1) / stones - 0.5f;
                bool key = j == stones / 2;
                float top = y1 + (key ? 0.295f : 0.238f);
                float bottom = y1 - (key ? 0.025f : 0f);
                float inset = 0.003f;
                FStoneWedge(m, s,
                    new Vector2(u + a * lw + inset, bottom), new Vector2(u + b * lw - inset, bottom),
                    new Vector2(u + b * (lw + 0.18f) - inset, top), new Vector2(u + a * (lw + 0.18f) + inset, top),
                    dg, dg + (key ? 0.106f : 0.063f + 0.003f * Mathf.Cos(j * 2.1f)));
            }
            return;
        }
        FBox(m, FTrim, s, u - lw * 0.5f, u + lw * 0.5f, y1, y1 + 0.15f, dg, dg + 0.075f);
        if (fc.style == FStyle.Stone)
        {
            if (floor == 1)
                FPediment(m, FTrim, s, u - lw * 0.5f - 0.06f, u + lw * 0.5f + 0.06f, y1 + 0.15f, 0.3f, dg, dg + 0.1f);
            else if (floor >= 2 && floor < 9)
                FBox(m, FTrim, s, u - lw * 0.5f - 0.03f, u + lw * 0.5f + 0.03f, y1 + 0.15f, y1 + 0.2f, dg, dg + 0.1f);
        }
    }

    // A sheet metal window sill from dIn (in the reveal, under the frame) out to dOut, falling outwards, with a drip edge
    void FSill(FMesh m, DecorSeg s, float ua, float ub, float y0, float dIn, float dOut)
    {
        var prof = new List<FPt>(4);
        prof.Add(new FPt(new Vector2(dIn, y0 - 0.006f), false));
        prof.Add(new FPt(new Vector2(dOut, y0 - 0.03f), false));
        prof.Add(new FPt(new Vector2(dOut, y0 - 0.012f), false));
        prof.Add(new FPt(new Vector2(dIn, y0 + 0.012f), false));
        FExtrudeEx(m, FZinc, s, prof, ua, ub, true, true, false, false);
    }

    // The zinc frame round a window of a modern house: it covers the cut ends of the boards
    void FFlashing(FMesh m, DecorSeg s, float u0, float u1, float y0, float y1)
    {
        float d = FCladDepth + 0.008f;
        FBoxX(m, FZinc, s, u0 - 0.05f, u0, y0, y1 + 0.05f, 0f, d, true, true, false, true);
        FBoxX(m, FZinc, s, u1, u1 + 0.05f, y0, y1 + 0.05f, 0f, d, true, true, false, true);
        FBoxX(m, FZinc, s, u0, u1, y1, y1 + 0.05f, 0f, d, false, false, true, true);
    }

    // The head of an arched window that is set into the wall: the hole is a rectangle, so its two upper corners are filled with
    // wall (flush with the face) down to the arch of the frame, the arch gets its soffit, and arch stones go round it.
    void FArchHead(FacadeCtx fc, DecorSeg s, float u0, float u1, float y1, float rise, float dg, float reveal, bool onBase)
    {
        FMesh m = fc.m;
        float ySpring = y1 - rise;
        Vector2 cen;
        Vector2[] pts = FArchPoints(u0, u1, ySpring, rise, 16, out cen);
        int slot = onBase ? FStone : FWall;
        FSpandrels(m, slot, s, pts, y1, dg);
        FIntrados(m, FTrim, s, pts, cen, dg, -reveal - 0.01f);
        if (fc.style == FStyle.Modern) return;
        FArchBand(m, FTrim, s, pts, cen, 0.15f, dg, dg + 0.07f);
        float uc = (u0 + u1) * 0.5f;
        FBoxX(m, FTrim, s, uc - 0.08f, uc + 0.08f, y1 - 0.02f, y1 + 0.22f, dg, dg + 0.1f, true, true, true, true);   // keystone
    }

    // Points along an arch over u0..u1 that springs at ySpring and rises by rise: a half circle when rise is half the span, a
    // flatter part of a circle when it is less. From the left spring over the top to the right one; centre = the circle's centre.
    static Vector2[] FArchPoints(float u0, float u1, float ySpring, float rise, int n, out Vector2 centre)
    {
        float hw = (u1 - u0) * 0.5f, uc = (u0 + u1) * 0.5f;
        rise = Mathf.Clamp(rise, 0.02f, hw);
        float rad = (hw * hw + rise * rise) / (2f * rise);
        float cy = ySpring + rise - rad;
        centre = new Vector2(uc, cy);
        float a0 = Mathf.Atan2(ySpring - cy, -hw), a1 = Mathf.Atan2(ySpring - cy, hw);
        var pts = new Vector2[n + 1];
        for (int i = 0; i <= n; i++)
        {
            float a = Mathf.Lerp(a0, a1, i / (float)n);
            pts[i] = new Vector2(uc + rad * Mathf.Cos(a), cy + rad * Mathf.Sin(a));
        }
        pts[0] = new Vector2(u0, ySpring);
        pts[n] = new Vector2(u1, ySpring);
        return pts;
    }

    // The wall in the two upper corners of a hole with an arched top (pts from FArchPoints, n even), flush with the face at d.
    // yTop = the top of the hole (the top of the arch).
    void FSpandrels(FMesh m, int slot, DecorSeg s, Vector2[] pts, float yTop, float d)
    {
        int n = pts.Length - 1, mid = n / 2;
        float uL = pts[0].x, uR = pts[n].x;
        for (int i = 0; i < mid; i++)
            FPoly(m, slot, new[] { FP(s, uL, yTop, d), FP(s, pts[i].x, pts[i].y, d), FP(s, pts[i + 1].x, pts[i + 1].y, d) }, s.normal);
        for (int i = mid; i < n; i++)
            FPoly(m, slot, new[] { FP(s, uR, yTop, d), FP(s, pts[i].x, pts[i].y, d), FP(s, pts[i + 1].x, pts[i + 1].y, d) }, s.normal);
    }

    // Four points counterclockwise in elevation. Return all exposed sides
    // into the wall, so the mortar joints read correctly at oblique angles.
    void FStoneWedge(FMesh m, DecorSeg s, Vector2 a, Vector2 b, Vector2 c, Vector2 d, float back, float front)
    {
        Vector3 Point(Vector2 p, float depth) => FP(s, p.x, p.y, depth);
        void Edge(Vector2 from, Vector2 to)
        {
            Vector2 v = to - from;
            FPoly(m, FTrim, new[] { Point(from, back), Point(to, back), Point(to, front), Point(from, front) },
                FU(s) * v.y - Vector3.up * v.x);
        }
        FPoly(m, FTrim, new[] { Point(a, front), Point(b, front), Point(c, front), Point(d, front) }, s.normal);
        Edge(a, b); Edge(b, c); Edge(c, d); Edge(d, a);
    }

    // The soffit of an arch (pts from FArchPoints, centre = its centre) from the face dFront back to dBack
    void FIntrados(FMesh m, int slot, DecorSeg s, Vector2[] pts, Vector2 centre, float dFront, float dBack)
    {
        FArchReturn(m, slot, s, pts, centre, 0f, dFront, dBack, -1f);
    }

    // Unroll a curved soffit by arc length. The two vertices at each station
    // are shared and point along the radius, avoiding facets near the crown.
    void FArchReturn(FMesh m, int slot, DecorSeg s, Vector2[] pts, Vector2 centre,
                     float offset, float front, float back, float facing)
    {
        if (Mathf.Abs(front - back) < 0.0001f) return;
        float metres = slot == FWall && buildingTextureMetres > 0f ? buildingTextureMetres : 1f;
        Vector3 along = FU(s);
        Vector2 previous = default;
        float length = 0f;
        var tris = m.tris[slot];
        for (int i = 0; i < pts.Length; i++)
        {
            Vector2 radius = (pts[i] - centre).normalized;
            Vector2 q = pts[i] + radius * offset;
            if (i > 0) length += Vector2.Distance(q, previous);
            previous = q;
            Vector3 normal = (along * radius.x + Vector3.up * radius.y) * facing;
            int k = m.v.Count;
            m.v.Add(FP(s, q.x, q.y, front));
            m.v.Add(FP(s, q.x, q.y, back));
            m.n.Add(normal); m.n.Add(normal);
            m.uv.Add(new Vector2(length, front) / metres);
            m.uv.Add(new Vector2(length, back) / metres);
            if (i == 0) continue;
            bool flip = Vector3.Dot(Vector3.Cross(m.v[k] - m.v[k - 2], m.v[k - 1] - m.v[k - 2]), normal) < 0f;
            int a = flip ? k - 1 : k, b = flip ? k : k - 1;
            tris.Add(k - 2); tris.Add(a); tris.Add(b);
            tris.Add(a); tris.Add(k + 1); tris.Add(b);
        }
    }

    // A band along an arch (pts from FArchPoints): outwards by width (the arch stones), or inwards when width is negative (a
    // frame inside the arch), standing out from d0 to d1
    void FArchBand(FMesh m, int slot, DecorSeg s, Vector2[] pts, Vector2 centre, float width, float d0, float d1)
    {
        float sg = width >= 0f ? 1f : -1f;
        // The radial ends are visible from below on shallow segmental arches.
        for (int end = 0; end < 2; end++)
        {
            Vector2 inner = pts[end == 0 ? 0 : pts.Length - 1];
            Vector2 ray = (inner - centre).normalized;
            Vector2 outer = inner + ray * width;
            Vector3 tangent = FU(s) * ray.y - Vector3.up * ray.x;
            FPoly(m, slot, new[] {
                FP(s, inner.x, inner.y, d0), FP(s, outer.x, outer.y, d0),
                FP(s, outer.x, outer.y, d1), FP(s, inner.x, inner.y, d1)
            }, end == 0 ? -tangent : tangent);
        }
        FArchReturn(m, slot, s, pts, centre, width, d1, d0, sg);
        FArchReturn(m, slot, s, pts, centre, 0f, d1, d0, -sg);
        for (int i = 0; i + 1 < pts.Length; i++)
        {
            Vector2 a = pts[i], b = pts[i + 1];
            Vector2 ra = (a - centre).normalized, rb = (b - centre).normalized;
            Vector2 a2 = a + ra * width, b2 = b + rb * width;
            FPoly(m, slot, new[] { FP(s, a.x, a.y, d1), FP(s, a2.x, a2.y, d1), FP(s, b2.x, b2.y, d1), FP(s, b.x, b.y, d1) }, s.normal);

        }
    }

    // The glass of a fan light: the area under an arch (pts from FArchPoints) down to its centre, at d
    void FArchGlass(FMesh m, DecorSeg s, Vector2[] pts, Vector2 centre, float d)
    {
        for (int i = 0; i + 1 < pts.Length; i++)
            FPoly(m, FGlass, new[] { FP(s, centre.x, centre.y, d), FP(s, pts[i].x, pts[i].y, d), FP(s, pts[i + 1].x, pts[i + 1].y, d) }, s.normal);
    }

    // A thin straight bar in the plane of the wall from a to b (u, height), t thick, standing from d0 to d1 (a glazing bar)
    void FBar(FMesh m, int slot, DecorSeg s, Vector2 a, Vector2 b, float t, float d0, float d1)
    {
        Vector2 dir = b - a;
        float len = dir.magnitude;
        if (len < 1e-4f) return;
        dir /= len;
        Vector2 side = new Vector2(-dir.y, dir.x) * (t * 0.5f);
        Vector2 a0 = a - side, a1 = a + side, b0 = b - side, b1 = b + side;
        Vector3 sh = FU(s) * side.x + Vector3.up * side.y;
        FPoly(m, slot, new[] { FP(s, a0.x, a0.y, d1), FP(s, b0.x, b0.y, d1), FP(s, b1.x, b1.y, d1), FP(s, a1.x, a1.y, d1) }, s.normal);
        FPoly(m, slot, new[] { FP(s, a1.x, a1.y, d0), FP(s, b1.x, b1.y, d0), FP(s, b1.x, b1.y, d1), FP(s, a1.x, a1.y, d1) }, sh);
        FPoly(m, slot, new[] { FP(s, a0.x, a0.y, d0), FP(s, b0.x, b0.y, d0), FP(s, b0.x, b0.y, d1), FP(s, a0.x, a0.y, d1) }, -sh);
    }

    // The frame of a door. u0..u1 = the hole (the door's frame), yTop = the top of the door's frame, dg = the face of the wall,
    // reveal = how deep the door sits (0 = on the wall), arch = an arched portal with a fan light (the hole then reaches up to
    // the top of the arch), simple = a flush casing, onBase = on the stone base.
    void FPortal(FacadeCtx fc, DecorSeg s, float u0, float u1, float yTop, float dg, float reveal, bool arch, bool simple, bool onBase)
    {
        FMesh m = fc.m;
        float y0 = fc.y0;
        float ud = (u0 + u1) * 0.5f, wd = u1 - u0;
        // the step in front of the door, and the threshold under it in the reveal
        var tread = new List<FPt> {
            new FPt(new Vector2(dg, y0), false),
            new FPt(new Vector2(dg + 0.395f, y0), false),
            new FPt(new Vector2(dg + 0.395f, y0 + 0.052f), false),
            new FPt(new Vector2(dg + 0.42f, y0 + 0.064f), false),
            new FPt(new Vector2(dg + 0.42f, y0 + 0.095f), false),
            new FPt(new Vector2(dg, y0 + 0.105f), false)
        };
        FExtrudeEx(m, FStone, s, tread, u0 - 0.25f, u1 + 0.25f, true, true, true, false,
                   wornStep: fc.style != FStyle.Modern);
        if (reveal > 0f) FBoxX(m, FStone, s, u0 - 0.02f, u1 + 0.02f, y0, y0 + 0.014f, -reveal - 0.01f, dg, false, false, false, true);
        if (simple)
        {
            FBox(m, FTrim, s, u0 - 0.14f, u0, y0, yTop, dg, dg + 0.072f);
            FBox(m, FTrim, s, u1, u1 + 0.14f, y0, yTop, dg, dg + 0.072f);
            FBox(m, FTrim, s, u0 - 0.14f, u1 + 0.14f, yTop, yTop + 0.15f, dg, dg + 0.09f);
            if (fc.style == FStyle.Modern && !fc.plain)
                FBox(m, FZinc, s, u0 - 0.5f, u1 + 0.5f, yTop + 0.15f, yTop + 0.23f, dg, dg + 1.1f);   // a canopy
            return;
        }
        const float pw = 0.26f;
        // The spring stones need a bearing on both sides. Each jamb has a
        // granite foot, recessed shaft and a moulded capital below the lintel.
        void Pier(float left, float right, float bearing)
        {
            FBoxX(m, FStone, s, left - 0.018f, right + 0.018f, y0, y0 + 0.39f, dg, dg + 0.155f, true, true, false, true);
            FBoxX(m, FTrim, s, left, right, y0 + 0.39f, bearing - 0.11f, dg, dg + 0.104f, true, true, false, false);
            FBox(m, FTrim, s, left + 0.038f, right - 0.038f, y0 + 0.455f, bearing - 0.18f, dg + 0.099f, dg + 0.121f);
            FExtrude(m, FTrim, s, new[] {
                new Vector2(dg, bearing - 0.11f), new Vector2(dg + 0.13f, bearing - 0.11f),
                new Vector2(dg + 0.13f, bearing - 0.087f), new Vector2(dg + 0.114f, bearing - 0.082f),
                new Vector2(dg + 0.153f, bearing - 0.039f), new Vector2(dg + 0.17f, bearing - 0.035f),
                new Vector2(dg + 0.17f, bearing), new Vector2(dg, bearing)
            }, left - 0.022f, right + 0.022f, true, true);
        }
        float spring = arch ? yTop + 0.02f : yTop;
        Pier(u0 - pw, u0, spring);
        Pier(u1, u1 + pw, spring);
        if (arch && reveal > 0f)
        {
            // the hole goes up to the top of the arch: the corners beside the arch are wall again, the arch has its soffit, and
            // the fan light (glass with spokes like a wheel, over a transom) sits in the plane of the door
            float ySp = yTop + 0.02f, rin = wd * 0.5f;
            Vector2 cen;
            Vector2[] pts = FArchPoints(u0, u1, ySp, rin, 16, out cen);
            int wallSlot = onBase ? FStone : FWall;
            float dDoor = -reveal + 0.03f;
            FSpandrels(m, wallSlot, s, pts, ySp + rin, dg);
            FIntrados(m, FTrim, s, pts, cen, dg, dDoor - 0.01f);
            FArchGlass(m, s, pts, cen, dDoor);
            FBoxX(m, FMetal, s, u0 - 0.01f, u1 + 0.01f, yTop - 0.01f, ySp + 0.05f, dDoor - 0.02f, dDoor + 0.05f, false, false, true, true);
            FArchBand(m, FMetal, s, pts, cen, -0.05f, dDoor - 0.02f, dDoor + 0.04f);
            for (int i = 1; i < 4; i++)
            {
                Vector2 tip = pts[i * 4];
                FBar(m, FMetal, s, cen + (tip - cen).normalized * 0.12f, tip, 0.035f, dDoor - 0.01f, dDoor + 0.035f);
            }
            Vector2 hubCen;
            Vector2[] hub = FArchPoints(ud - 0.13f, ud + 0.13f, ySp, 0.13f, 8, out hubCen);
            FArchBand(m, FMetal, s, hub, hubCen, -0.11f, dDoor - 0.01f, dDoor + 0.035f);
            // the arch stones on the face, the keystone and the imposts the arch springs from
            // The ring is backed by a continuous recessed mortar bed.
            FArchBand(m, FTrim, s, pts, cen, pw, dg, dg + 0.055f);
            const int blocks = 15;
            for (int i = 0; i < blocks; i++)
            {
                bool key = i == blocks / 2;
                float joint = 0.004f / rin;
                float a = i * Mathf.PI / blocks + joint, b = (i + 1) * Mathf.PI / blocks - joint;
                Vector2 right = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                Vector2 left = new Vector2(Mathf.Cos(b), Mathf.Sin(b));
                float inner = rin + 0.039f, outer = rin + pw + (key ? 0.065f : 0f);
                FStoneWedge(m, s, cen + right * inner, cen + right * outer,
                    cen + left * outer, cen + left * inner, dg + 0.052f,
                    dg + (key ? 0.166f : 0.116f + 0.005f * Mathf.Cos(i * 3.8f)));
            }
            FArchBand(m, FTrim, s, pts, cen, 0.043f, dg + 0.055f, dg + 0.132f);
            return;
        }
        if (arch)
        {
            // the door stands on the wall (no hole): an arch with a fan light on the face, as before
            float rinF = wd * 0.5f + 0.03f, rout = rinF + pw, ySpF = yTop + 0.02f;
            FArch(m, FTrim, s, ud, ySpF, rinF, rout, dg, dg + 0.12f, 12);
            for (int i = 0; i < 12; i++)
            {
                float a0 = Mathf.PI * i / 12f, a1 = Mathf.PI * (i + 1) / 12f;
                FPoly(m, FGlass, new[]
                {
                    FP(s, ud, ySpF, dg + 0.03f),
                    FP(s, ud + rinF * Mathf.Cos(a0), ySpF + rinF * Mathf.Sin(a0), dg + 0.03f),
                    FP(s, ud + rinF * Mathf.Cos(a1), ySpF + rinF * Mathf.Sin(a1), dg + 0.03f)
                }, s.normal);
            }
            return;
        }
        // A lintel and projecting weather cap over the pilasters.
        FBox(m, FTrim, s, u0 - pw - 0.06f, u1 + pw + 0.06f, spring, spring + 0.22f, dg, dg + 0.2f);
        FExtrude(m, FTrim, s, new[] {
            new Vector2(dg, spring + 0.22f), new Vector2(dg + 0.214f, spring + 0.22f),
            new Vector2(dg + 0.251f, spring + 0.255f), new Vector2(dg + 0.30f, spring + 0.255f),
            new Vector2(dg + 0.30f, spring + 0.29f), new Vector2(dg, spring + 0.315f)
        }, u0 - pw - 0.12f, u1 + pw + 0.12f, true, true);
    }

    // A rolled metal gutter with a continuous curved underside. The downpipes
    // meet the trough; the brackets run back to the wall below the cornice.
    void FGutter(FacadeCtx fc, DecorSeg s, float y, bool joinL = false, bool joinR = false)
    {
        float centre = fc.hasBase ? 0.22f : 0.13f;
        const float radius = 0.085f;
        float start = joinL ? s.lo : s.lo + 0.075f, end = joinR ? s.hi : s.hi - 0.075f;
        if (end - start < 0.3f) return;
        var lip = new List<FPt>(14);
        for (int i = 0; i <= 8; i++)
        {
            float t = Mathf.PI * i / 8;
            lip.Add(new FPt(new Vector2(centre - radius * Mathf.Cos(t), y + 0.155f - radius * Mathf.Sin(t)), true));
        }
        lip.Add(new FPt(new Vector2(centre + radius + 0.012f, y + 0.174f), false));
        lip.Add(new FPt(new Vector2(centre + radius - 0.012f, y + 0.18f), false));
        lip.Add(new FPt(new Vector2(centre - radius, y + 0.18f), false));
        // Each profile point reaches the bisector at its own projection.
        // This joins the rolled edge and the entire curved underside.
        FExtrudeEx(fc.m, FMetal, s, lip, start, end, !joinL, !joinR, false, false, mitre: true);
        float back = centre - radius;
        float a = joinL ? start - back : start, b = joinR ? end + back : end;
        FPoly(fc.m, FMetal, new[] {
            FP(s,a,y+0.155f,back), FP(s,b,y+0.155f,back),
            FP(s,b,y+0.18f,back), FP(s,a,y+0.18f,back)
        }, -s.normal);
        int supports = Mathf.Max(1, Mathf.RoundToInt((end - start) / 1.15f));
        for (int i = 0; i < supports; i++)
        {
            float u = Mathf.Lerp(start, end, (i + 0.5f) / supports);
            FOBox(fc.m, FMetal, FP(s, u, y + 0.068f, centre * 0.5f), FU(s), s.normal,
                 0.021f, 0.029f, centre * 0.5f + 0.032f);
        }
    }

    // The angled shoe at the foot of a downspout (over a lower roof, or at the pavement), ending in a rolled lip.
    // It is made twice, outside and (slightly smaller, facing in) inside, so you see metal when you look into it.
    void FRoofOutlet(FMesh m, DecorSeg s, Vector3 start, float radius = 0.05f)
    {
        const int sides = 12;
        const float bend = 0.13f, wall = 0.004f;
        Vector3 axis = Vector3.Cross(Vector3.up, s.normal);
        var tris = m.tris[FMetal];
        float turn = Mathf.PI / 3f;
        int outerBase = 0, innerBase = 0;
        Vector3 endDir = Vector3.down;
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 0) outerBase = m.v.Count; else innerBase = m.v.Count;
            for (int ring = 0; ring <= 7; ring++)
            {
                float angle = turn * Mathf.Min(ring, 5) / 5f;
                float extension = ring == 6 ? 0.085f : ring == 7 ? 0.105f : 0f;
                float r = (ring >= 6 ? radius + 0.007f : radius) - (pass == 1 ? wall : 0f);
                Vector3 radial = s.normal * Mathf.Cos(angle) + Vector3.up * Mathf.Sin(angle);
                Vector3 direction = s.normal * Mathf.Sin(angle) - Vector3.up * Mathf.Cos(angle);
                endDir = direction;
                Vector3 centre = start + (s.normal - radial) * bend + direction * extension;
                for (int i = 0; i <= sides; i++)
                {
                    float a = 2f * Mathf.PI * i / sides;
                    Vector3 n = radial * Mathf.Cos(a) + axis * Mathf.Sin(a);
                    int k = m.v.Count;
                    m.v.Add(centre + n * r);
                    m.n.Add(pass == 0 ? n : -n);
                    m.uv.Add(new Vector2(a * radius, bend * angle + extension));
                    if (ring == 0 || i == 0) continue;
                    int prev = k - sides - 1;
                    if (pass == 0)
                    {
                        tris.Add(prev - 1); tris.Add(k - 1); tris.Add(k);
                        tris.Add(prev - 1); tris.Add(k); tris.Add(prev);
                    }
                    else
                    {
                        tris.Add(prev - 1); tris.Add(k); tris.Add(k - 1);
                        tris.Add(prev - 1); tris.Add(prev); tris.Add(k);
                    }
                }
            }
        }
        // the lip: the mouth of the outside joined to the mouth of the inside
        int o7 = outerBase + 7 * (sides + 1), i7 = innerBase + 7 * (sides + 1);
        int st = m.v.Count;
        for (int i = 0; i <= sides; i++)
        {
            m.v.Add(m.v[o7 + i]); m.n.Add(endDir); m.uv.Add(m.uv[o7 + i]);
            m.v.Add(m.v[i7 + i]); m.n.Add(endDir); m.uv.Add(m.uv[i7 + i] + new Vector2(0f, wall));
        }
        for (int i = 0; i < sides; i++)
        {
            int a = st + 2 * i, b = a + 2, c = a + 3, d = a + 1;
            bool front = Vector3.Dot(Vector3.Cross(m.v[b] - m.v[a], m.v[c] - m.v[a]), endDir) > 0f;
            if (front) { tris.Add(a); tris.Add(b); tris.Add(c); tris.Add(a); tris.Add(c); tris.Add(d); }
            else { tris.Add(a); tris.Add(c); tris.Add(b); tris.Add(a); tris.Add(d); tris.Add(c); }
        }
    }

    // A flat ring (the top or bottom of a collar or a pipe band): from radius rIn to rOut around centre
    void FRing(FMesh m, int slot, Vector3 centre, float rIn, float rOut, bool up, int segments = 12)
    {
        var list = m.tris[slot];
        Vector3 nrm = up ? Vector3.up : Vector3.down;
        float step = 2f * Mathf.PI / segments;
        int st = m.v.Count;
        for (int i = 0; i <= segments; i++)
        {
            Vector3 d = new Vector3(Mathf.Cos(i * step), 0f, Mathf.Sin(i * step));
            m.v.Add(centre + d * rIn); m.v.Add(centre + d * rOut);
            m.n.Add(nrm); m.n.Add(nrm);
            m.uv.Add(new Vector2(i * step * rIn, 0f)); m.uv.Add(new Vector2(i * step * rOut, rOut - rIn));
        }
        for (int i = 0; i < segments; i++)
        {
            int a = st + 2 * i, b = a + 1, c = a + 3, d = a + 2;
            bool front = Vector3.Dot(Vector3.Cross(m.v[b] - m.v[a], m.v[c] - m.v[a]), nrm) > 0f;
            if (front) { list.Add(a); list.Add(b); list.Add(c); list.Add(a); list.Add(c); list.Add(d); }
            else { list.Add(a); list.Add(c); list.Add(b); list.Add(a); list.Add(d); list.Add(c); }
        }
    }

    // Downspouts placed so far in this city (x, z, normal x, normal z): two pipes never stand side by side
    readonly List<Vector4> downspoutSpots = new List<Vector4>();
    const float FShoeRise = 0.235f;   // the street pipe ends this high; its shoe turns out and its mouth is just above the pavement

    bool ClaimDownspout(DecorSeg s, float u)
    {
        Vector3 p = DecorPoint(s, u, 0f);
        foreach (Vector4 d in downspoutSpots)
            if (Mathf.Abs(d.z - s.normal.x) < 0.1f && Mathf.Abs(d.w - s.normal.z) < 0.1f &&
                new Vector2(d.x - p.x, d.y - p.z).sqrMagnitude < 1.5f * 1.5f) return false;
        downspoutSpots.Add(new Vector4(p.x, p.z, s.normal.x, s.normal.z));
        return true;
    }

    // A roof-level downspout terminates above the flashing instead of
    // continuing through the neighbouring building to pavement level.
    void FDownspout(FacadeCtx fc, DecorSeg s, float u, float yTop, float? outlet = null)
    {
        FMesh m = fc.m;
        float dp = fc.hasBase ? 0.17f : 0.08f;   // clear of the belt course
        float yPipe;
        if (outlet.HasValue)
        {
            yPipe = outlet.Value;
            FTube(m, FMetal, FP(s, u, yPipe, dp + 0.05f), yTop - yPipe, 0.05f, 12);   // a round pipe, about 10 cm across
            FRoofOutlet(m, s, FP(s, u, yPipe, dp + 0.05f));
        }
        else
        {
            // A heavier cast foot whose shoe turns out towards the street, its mouth just above the pavement
            yPipe = fc.y0 + FShoeRise;
            FTube(m, FMetal, FP(s, u, yPipe, dp + 0.05f), yTop - yPipe, 0.05f, 12);
            FTube(m, FMetal, FP(s, u, yPipe, dp + 0.05f), 0.88f, 0.061f, 12);
            FRing(m, FMetal, FP(s, u, yPipe + 0.88f, dp + 0.05f), 0.05f, 0.061f, true);
            FTube(m, FMetal, FP(s, u, yPipe + 0.86f, dp + 0.05f), 0.065f, 0.071f, 12);
            FRing(m, FMetal, FP(s, u, yPipe + 0.86f, dp + 0.05f), 0.061f, 0.071f, false);
            FRing(m, FMetal, FP(s, u, yPipe + 0.925f, dp + 0.05f), 0.05f, 0.071f, true);
            FRoofOutlet(m, s, FP(s, u, yPipe, dp + 0.05f), 0.061f);
        }
        FBox(m, FMetal, s, u - 0.085f, u + 0.085f, yTop - 0.32f, yTop + 0.06f, dp - 0.02f, dp + 0.12f);
        FBox(m, FMetal, s, u - 0.105f, u + 0.105f, yTop + 0.04f, yTop + 0.1f, dp - 0.035f, dp + 0.14f);
        for (float y = (outlet.HasValue ? yPipe + 0.18f : fc.y0 + 1.3f); y < yTop - 0.42f; y += 2.2f)
        {
            FBox(m, FMetal, s, u - 0.026f, u + 0.026f, y, y + 0.04f, 0f, dp + 0.022f);
            FTube(m, FMetal, FP(s, u, y, dp + 0.05f), 0.04f, 0.058f, 12);
            FRing(m, FMetal, FP(s, u, y, dp + 0.05f), 0.05f, 0.058f, false);
            FRing(m, FMetal, FP(s, u, y + 0.04f, dp + 0.05f), 0.05f, 0.058f, true);
        }
    }

    // Alternating dressed corner stones, made for both walls of a corner together (FacadeEnd): a course is laid on
    // both walls or on neither, so the stones always meet. The X face owns the return at the corner.
    const float FQuoinRelief = 0.058f;

    static float QuoinLength(DecorSeg s, int j) => (((j & 1) == 0) == s.xFace) ? 0.56f : 0.335f;

    static bool QuoinClear(DecorSeg s, bool right, float length, float y, float pitch, List<WallOpening> holes)
    {
        float turn = s.xFace ? FQuoinRelief : 0f;
        float left = right ? s.hi - length : s.lo - turn, end = right ? s.hi + turn : s.lo + length;
        foreach (var hole in holes)
            if (hole.u0 < end + 0.2f && hole.u1 > left - 0.2f &&
                hole.y0 < y + pitch + 0.14f && hole.y1 > y - 0.22f) return false;
        return true;
    }

    void FQuoinCorners(FacadeCtx fc)
    {
        if (fc.quoins.Count == 0) return;
        float first = fc.y0 + groundFloorHeight + 0.15f;
        float last = fc.yTop - FCorniceDrop(fc);
        if (last - first < 1f) return;
        int count = Mathf.RoundToInt((last - first) / 0.49f);
        float pitch = (last - first) / count;
        var done = new List<Vector2>();
        var holesA = new List<WallOpening>();
        var holesB = new List<WallOpening>();
        foreach (var q in fc.quoins)
        {
            DecorSeg s = q.wall;
            bool right = q.right;
            float along = right ? s.hi : s.lo;
            // the other wall of this corner
            int wi = -1;
            bool wHi = false;
            for (int i = 0; i < fc.segs.Count && wi < 0; i++)
            {
                DecorSeg t = fc.segs[i];
                if (t.xFace == s.xFace || Mathf.Abs(t.plane - along) > 0.02f) continue;
                if (Mathf.Abs(t.lo - s.plane) < 0.02f) { wi = i; wHi = false; }
                else if (Mathf.Abs(t.hi - s.plane) < 0.02f) { wi = i; wHi = true; }
            }
            if (wi < 0) continue;
            DecorSeg w = fc.segs[wi];
            Vector3 cp = DecorPoint(s, along, 0f);
            var key = new Vector2(cp.x, cp.z);
            if (done.Exists(k => (k - key).sqrMagnitude < 0.01f)) continue;
            done.Add(key);
            if (s.hi - s.lo < 1.2f || w.hi - w.lo < 1.2f) continue;
            WallOpeningsOn(fc.index, s, holesA);
            WallOpeningsOn(fc.index, w, holesB);
            for (int j = 0; j < count; j++)
            {
                float y = first + j * pitch;
                float ls = QuoinLength(s, j), lw = QuoinLength(w, j);
                if (!QuoinClear(s, right, ls, y, pitch, holesA) || !QuoinClear(w, wHi, lw, y, pitch, holesB)) continue;
                FQuoinStone(fc, s, right, y, pitch, ls);
                FQuoinStone(fc, w, wHi, y, pitch, lw);
            }
        }
    }

    // One corner stone on one wall, at its lo or hi end
    void FQuoinStone(FacadeCtx fc, DecorSeg s, bool right, float y, float pitch, float length)
    {
        const float relief = FQuoinRelief;
        float turn = s.xFace ? relief : 0f;
        float edge = right ? s.hi + turn : s.lo - turn;
        float left = right ? s.hi - length : edge, end = right ? edge : s.lo + length;
        // Keep the arris in plane, with a small chamfer either side of the bed joint.
        float lo = y + 0.003f, hi = y + pitch - 0.003f;
        Vector3 a = FP(s, left, lo + 0.014f, relief), b = FP(s, end, lo + 0.014f, relief);
        Vector3 c = FP(s, end, hi - 0.014f, relief), d = FP(s, left, hi - 0.014f, relief);
        Vector3 bottomL = FP(s, left, lo, relief - 0.014f), bottomR = FP(s, end, lo, relief - 0.014f);
        Vector3 topL = FP(s, left, hi, relief - 0.014f), topR = FP(s, end, hi, relief - 0.014f);
        FPoly(fc.m, FTrim, new[] { a, b, c, d }, s.normal);
        FPoly(fc.m, FTrim, new[] { bottomL, bottomR, b, a }, s.normal - Vector3.up);
        FPoly(fc.m, FTrim, new[] { d, c, topR, topL }, s.normal + Vector3.up);
        FPoly(fc.m, FTrim, new[] { bottomL, bottomR, FP(s,end,lo,0f), FP(s,left,lo,0f) }, Vector3.down);
        FPoly(fc.m, FTrim, new[] { topL, topR, FP(s,end,hi,0f), FP(s,left,hi,0f) }, Vector3.up);
        if (right || s.xFace)
            FPoly(fc.m, FTrim, new[] { FP(s,left,lo,0f), bottomL, a, d, topL, FP(s,left,hi,0f) }, -FU(s));
        if (!right || s.xFace)
            FPoly(fc.m, FTrim, new[] { FP(s,end,lo,0f), bottomR, b, c, topR, FP(s,end,hi,0f) }, FU(s));
    }

    // A continuous granite footing stops at door reveals and steps down
    // under low sills. Keep all of the geometry against the wall.
    void FFooting(FacadeCtx fc, DecorSeg s, List<WallOpening> holes, float jambWidth = 0.26f)
    {
        float height = fc.style == FStyle.Modern ? 0.39f : 0.61f;
        foreach (var h in holes)
            if (!h.floor && h.y0 > fc.y0) height = Mathf.Min(height, h.y0 - fc.y0 - 0.13f);
        if (height < 0.15f) return;
        float top = fc.y0 + height;
        void Span(float a, float b)
        {
            if (b - a < 0.08f) return;
            FCourse(fc, s, a, b, fc.y0, top - 0.066f, 0, true, true);
            FBox(fc.m, FStone, s, a, b, top - 0.066f, top, 0f, 0.078f);
        }
        float start = s.lo;
        foreach (var h in holes)
        {
            if (!h.floor && h.y0 >= top) continue;
            // Terminate inside the outer edge of the jamb. Running the cap
            // all the way to the opening put its end directly on the reveal.
            float cut = h.floor ? Mathf.Max(0f, jambWidth - 0.012f) : 0f;
            Span(start, h.u0 - cut);
            start = Mathf.Max(start, h.u1 + cut);
        }
        Span(start, s.hi);
    }

    // Vertical battens (the boards of a modern facade), cut around the holes of the windows and the doors
    void FBattens(FacadeCtx fc, DecorSeg s, float yTop, List<WallOpening> holes, System.Func<float, float> bottomAt = null)
    {
        // Closely fitted boards over the backing, with a five millimetre joint.
        int n = Mathf.Max(1, Mathf.RoundToInt((s.hi - s.lo) / 0.185f));
        float pitch = (s.hi - s.lo) / n, width = pitch - 0.005f;
        var cuts = new List<WallOpening>();
        for (int i = 0; i < n; i++)
        {
            float a = s.lo + i * pitch + (pitch - width) * 0.5f, b = a + width;
            cuts.Clear();
            foreach (WallOpening o in holes)
                if (o.u0 < b + 0.04f && o.u1 > a - 0.04f) cuts.Add(o);
            cuts.Sort((oa, ob) => oa.y0.CompareTo(ob.y0));
            float y = bottomAt != null ? bottomAt((a + b) * 0.5f) : fc.y0;   // above a neighbour's roof: from its roof up
            if (yTop - y < 0.05f) continue;
            bool capBottom = bottomAt != null;
            foreach (WallOpening o in cuts)
            {
                float yUnder = o.y0 - 0.05f, yOver = o.y1 + 0.05f;   // clear of the zinc frame round the hole
                if (yUnder > y + 0.02f) FBoxX(fc.m, FClad, s, a, b, y, yUnder, 0f, FCladDepth, true, true, capBottom, true);
                y = Mathf.Max(y, yOver);
                capBottom = true;
            }
            if (yTop > y + 0.02f) FBoxX(fc.m, FClad, s, a, b, y, yTop, 0f, FCladDepth, true, true, capBottom, false);
        }
    }

    // Oval steel stock, swept between two ends. Reuse vertices along each
    // ring so the specular highlight rolls across the handrail without facets.
    void FRailStock(FMesh m, Vector3 start, Vector3 end, float width, float height)
    {
        const int steps = 10;
        Vector3 axis = end - start;
        float len = axis.magnitude;
        if (len < 0.001f) return;
        axis /= len;
        Vector3 side = Vector3.Cross(Vector3.up, axis);
        int root = m.v.Count;
        var tris = m.tris[FMetal];
        for (int j = 0; j <= steps; j++)
        {
            float angle = j * Mathf.PI * 2f / steps;
            Vector3 x = side * Mathf.Cos(angle), y = Vector3.up * Mathf.Sin(angle);
            Vector3 offset = x * width + y * height;
            Vector3 normal = (x * height + y * width).normalized;
            int k = m.v.Count;
            m.v.Add(start + offset);
            m.v.Add(end + offset);
            m.n.Add(normal); m.n.Add(normal);
            m.uv.Add(new Vector2(0f, angle * width));
            m.uv.Add(new Vector2(len, angle * width));
            if (j == 0) continue;
            tris.Add(k - 2); tris.Add(k); tris.Add(k + 1);
            tris.Add(k - 2); tris.Add(k + 1); tris.Add(k - 1);
        }
        for (int i = 0; i < 2; i++)
        {
            var endCap = new Vector3[steps];
            for (int j = 0; j < steps; j++) endCap[j] = m.v[root + 2 * j + i];
            FPoly(m, FMetal, endCap, i == 0 ? -axis : axis);
        }
    }

    // Cast end posts, painted iron pickets and a continuous rolled handrail.
    // The Jugend balconies carry a repeating lozenge between paired uprights.
    void FRailing(FMesh m, Vector3 p0, Vector3 p1, float yBase, float height, bool sharedEnd = false)
    {
        p0.y = p1.y = yBase;
        float len = Vector3.Distance(p0, p1);
        if (len < 0.2f) return;
        Vector3 du = (p1 - p0) / len;
        Vector3 dz = Vector3.Cross(du, Vector3.up);
        bool ornate = m.style == FStyle.Jugend && len > 0.75f;
        bool modern = m.style == FStyle.Modern;
        int n = Mathf.Max(2, Mathf.RoundToInt(len / (ornate ? 0.155f : 0.12f)));
        float spacing = len / n;
        for (int i = 0; i <= n; i++)
        {
            if (sharedEnd && i == n) continue;
            Vector3 c = p0 + du * (spacing * i);
            if (i == 0 || i == n)
            {
                FOBox(m, FMetal, c, du, dz, 0.025f, height - 0.026f, 0.025f);
                FOBox(m, FMetal, c, du, dz, 0.044f, 0.054f, 0.044f);
                if (!modern)
                    FOBox(m, FMetal, c + Vector3.up * (height - 0.093f), du, dz, 0.034f, 0.035f, 0.034f);
            }
            else
            {
                // Forged squares turned through 45 degrees catch the light on two faces.
                Vector3 ax = modern ? du : (du + dz).normalized;
                Vector3 az = modern ? dz : (dz - du).normalized;
                FOBox(m, FMetal, c + Vector3.up * 0.088f, ax, az, 0.009f, height - 0.117f, 0.009f);
                if (!modern && !ornate && i % 3 == 0)
                    FOBox(m, FMetal, c + Vector3.up * (height * 0.56f), ax, az, 0.021f, 0.064f, 0.021f);
            }
            if (ornate && i < n && Mathf.Abs(2 * i + 1 - n) % 4 <= 1)
            {
                Vector3 mid = c + du * (spacing * 0.5f) + Vector3.up * (height * 0.54f);
                // Folded iron strap in the plane of the guard.
                for (int a = -1; a <= 1; a += 2)
                    for (int b = -1; b <= 1; b += 2)
                    {
                        Vector3 x = mid + du * (a * spacing * 0.5f), y = mid + Vector3.up * (0.18f * b);
                        Vector3 across = du * 0.007f, outwards = dz * 0.007f;
                        FPoly(m, FMetal, new[] { x - across + outwards, x + across + outwards, y + across + outwards, y - across + outwards }, dz);
                        FPoly(m, FMetal, new[] { x - across - outwards, x + across - outwards, y + across - outwards, y - across - outwards }, -dz);
                        for (int edge = -1; edge <= 1; edge += 2)
                        {
                            Vector3 v = x + across * edge, w = y + across * edge;
                            FPoly(m, FMetal, new[] { v - outwards, w - outwards, w + outwards, v + outwards }, du * edge);
                        }
                    }
            }
        }
        Vector3 up = Vector3.up * (height - 0.025f);
        FRailStock(m, p0 + up, p1 + up, 0.037f, 0.025f);
        FOBox(m, FMetal, (p0 + p1) * 0.5f + Vector3.up * 0.071f, du, dz, len * 0.5f, 0.034f, 0.018f);
    }

    // A balcony in front of the window at uc: a slab with a railing on three sides, or (full = false) only a railing in front
    // of the window (a french balcony)
    void FBalcony(FacadeCtx fc, DecorSeg s, float uc, float yFloor, float width, float depth, float dg, bool full)
    {
        FMesh m = fc.m;
        float u0 = uc - width * 0.5f, u1 = uc + width * 0.5f;
        if (full)
        {
            if (fc.style == FStyle.Stone || fc.style == FStyle.Jugend)
            {
                // A stepped apron and two carved consoles, all below the slab.
                // Keep the brackets short above the openings of the storey below.
                float face = dg + depth;
                FExtrude(m, FTrim, s, new[] {
                    new Vector2(dg, yFloor - 0.16f), new Vector2(face - 0.086f, yFloor - 0.16f),
                    new Vector2(face - 0.045f, yFloor - 0.112f), new Vector2(face - 0.045f, yFloor - 0.078f),
                    new Vector2(face, yFloor - 0.058f), new Vector2(face, yFloor + 0.01f),
                    new Vector2(dg, yFloor + 0.01f)
                }, u0, u1, true, true);
                for (int end = -1; end <= 1; end += 2)
                {
                    float axis = uc + end * width * 0.365f;
                    float seat = yFloor - 0.16f;
                    var bracket = new List<FPt>(12) {
                        new FPt(new Vector2(dg, seat - 0.29f), false),
                        new FPt(new Vector2(dg + 0.105f, seat - 0.29f), false)
                    };
                    FCyma(bracket, new Vector2(dg + 0.13f, seat - 0.245f),
                          new Vector2(dg + depth * 0.64f, seat - 0.065f), true, 6);
                    bracket.Add(new FPt(new Vector2(dg + depth * 0.69f, seat - 0.045f), false));
                    bracket.Add(new FPt(new Vector2(dg + depth * 0.69f, seat), false));
                    bracket.Add(new FPt(new Vector2(dg, seat), false));
                    FExtrudeEx(m, FTrim, s, bracket, axis - 0.085f, axis + 0.085f, true, true, false, true);
                }
            }
            else FBox(m, FTrim, s, u0, u1, yFloor - 0.15f, yFloor + 0.01f, dg, dg + depth);
            float dd = dg + depth - 0.045f;
            FRailing(m, FP(s, u0 + 0.04f, 0f, dd), FP(s, u1 - 0.04f, 0f, dd), yFloor + 0.01f, 1f);
            FRailing(m, FP(s, u0 + 0.04f, 0f, dg + 0.03f), FP(s, u0 + 0.04f, 0f, dd), yFloor + 0.01f, 1f, true);
            FRailing(m, FP(s, u1 - 0.04f, 0f, dg + 0.03f), FP(s, u1 - 0.04f, 0f, dd), yFloor + 0.01f, 1f, true);
        }
        else
        {
            float dd = dg + 0.22f;
            FRailing(m, FP(s, u0, 0f, dd), FP(s, u1, 0f, dd), yFloor + 0.02f, 0.98f);
            for (int end = 0; end < 2; end++)
            {
                float post = end == 0 ? u0 : u1;
                for (int level = 0; level < 2; level++)
                {
                    float y = yFloor + (level == 0 ? 0.13f : 0.935f);
                    FOBox(m, FMetal, FP(s, post, y - 0.055f, dg + 0.012f), FU(s), s.normal, 0.043f, 0.11f, 0.012f);
                    FOBox(m, FMetal, FP(s, post, y - 0.018f, (dg + dd) * 0.5f), FU(s), s.normal, 0.016f, 0.036f, (dd - dg) * 0.5f);
                }
            }
        }
        facadeBalconies++;
    }

    // The body of a bay window (erker): a front face and two splayed faces, a top slab that is also the balcony above, and an
    // underside plate. Returns the outline of the top slab (x = u, y = d) for the railing.
    Vector2[] FErkerBody(FacadeCtx fc, DecorSeg s, float uc, float fw, float dep, float yBot, float yTop)
    {
        FMesh m = fc.m;
        Vector3 uu = FU(s), nn = s.normal;
        var pts = new Vector2[4];
        pts[0] = new Vector2(uc - fw * 0.5f - dep, 0f);
        pts[1] = new Vector2(uc - fw * 0.5f, dep);
        pts[2] = new Vector2(uc + fw * 0.5f, dep);
        pts[3] = new Vector2(uc + fw * 0.5f + dep, 0f);
        int bayStart = m.v.Count;
        for (int i = 0; i < 3; i++)
        {
            Vector2 pa = pts[i], pb = pts[i + 1];
            Vector3 hint = uu * (-(pb.y - pa.y)) + nn * (pb.x - pa.x);
            FPoly(m, FWall, new[] { FP(s, pa.x, yBot, pa.y), FP(s, pb.x, yBot, pb.y), FP(s, pb.x, yTop, pb.y), FP(s, pa.x, yTop, pa.y) }, hint);
        }

        float ov = 0.11f;
        var q = new Vector2[4];
        q[0] = new Vector2(pts[0].x - ov, 0f);
        q[1] = new Vector2(pts[1].x - ov * 0.5f, pts[1].y + ov);
        q[2] = new Vector2(pts[2].x + ov * 0.5f, pts[2].y + ov);
        q[3] = new Vector2(pts[3].x + ov, 0f);
        for (int plate = 0; plate < 2; plate++)
        {
            float yb = plate == 0 ? yTop - 0.16f : yBot - 0.18f;
            float yt = plate == 0 ? yTop + 0.01f : yBot;
            FPoly(m, FWall, new[] { FP(s, q[0].x, yt, q[0].y), FP(s, q[1].x, yt, q[1].y), FP(s, q[2].x, yt, q[2].y), FP(s, q[3].x, yt, q[3].y) }, Vector3.up);
            FPoly(m, FWall, new[] { FP(s, q[0].x, yb, q[0].y), FP(s, q[1].x, yb, q[1].y), FP(s, q[2].x, yb, q[2].y), FP(s, q[3].x, yb, q[3].y) }, Vector3.down);
            for (int i = 0; i < 3; i++)
            {
                Vector2 pa = q[i], pb = q[i + 1];
                Vector3 hint = uu * (-(pb.y - pa.y)) + nn * (pb.x - pa.x);
                FPoly(m, FWall, new[] { FP(s, pa.x, yb, pa.y), FP(s, pb.x, yb, pb.y), FP(s, pb.x, yt, pb.y), FP(s, pa.x, yt, pa.y) }, hint);
            }
        }
        // Keep both seams, the fascia and the faces on the parent's UV grid.
        // Sample indirect light where the parent wall would, while retaining
        // the actual plane normals for sun, reflections and cast shadows.
        if (m.skyOffsets == null) m.skyOffsets = new List<Vector3>(m.v.Count);
        while (m.skyOffsets.Count < bayStart) m.skyOffsets.Add(Vector3.zero);
        Vector3 anchor = FP(s, uc, yBot, 0f);
        for (int i = bayStart; i < m.v.Count; i++)
        {
            Vector3 p = m.v[i];
            float depth = Vector3.Dot(p - anchor, nn);
            if (Mathf.Abs(m.n[i].y) < 0.5f) m.uv[i] = m.WallUV(p, nn);
            Vector3 shift = nn * (0.91f - depth) - m.n[i] * 0.91f;
            m.skyOffsets.Add(new Vector3(-1f, shift.x, shift.z));
        }
        return q;
    }

    // The railing on the slab on top of a bay window
    void FErkerRailing(FacadeCtx fc, DecorSeg s, Vector2[] q, float yTop)
    {
        for (int i = 0; i < 3; i++)
        {
            Vector2 pa = q[i], pb = q[i + 1];
            float da = pa.y > 0f ? pa.y - 0.04f : 0.02f;
            float db = pb.y > 0f ? pb.y - 0.04f : 0.02f;
            float ua = pa.x + (i == 0 ? 0.04f : 0f);
            float ub = pb.x - (i == 2 ? 0.04f : 0f);
            FRailing(fc.m, FP(s, ua, 0f, da), FP(s, ub, 0f, db), yTop + 0.01f, 1f);
        }
    }

    // A shopfront from u0 to u1 around the door of the wall (its frame and depth are in sp): the stone plinth stops at the door,
    // the shop windows and the fan light over the door sit in holes behind the frame (with a sill), posts beside the door,
    // pilasters at the ends, the fascia and its cornice over it all, and maybe an awning.
    void FShop(FacadeCtx fc, FSegPlan sp, DecorSeg s, float u0, float u1, float dg, bool awning)
    {
        FMesh m = fc.m;
        float y0 = fc.y0;
        Bounds df = sp.doorFrame;
        float du0 = (s.xFace ? df.min.z : df.min.x) + OpeningInset, du1 = (s.xFace ? df.max.z : df.max.x) - OpeningInset;
        float dTop = df.max.y - OpeningInset;
        float gy0 = y0 + 0.55f, gy1 = Mathf.Max(y0 + 3.05f, dTop + 0.35f);
        const float post = 0.1f;
        Vector3 nn = s.normal;
        bool doorIn = sp.doorReveal > 0f;

        // the stone plinth under the windows: it stops at the door posts
        if (du0 - post - u0 > 0.05f) FBoxX(m, FStone, s, u0, du0 - post, y0, gy0, dg, dg + 0.09f, true, true, false, true);
        if (u1 - du1 - post > 0.05f) FBoxX(m, FStone, s, du1 + post, u1, y0, gy0, dg, dg + 0.09f, true, true, false, true);

        // the two shop windows
        for (int side = 0; side < 2; side++)
        {
            float ga = side == 0 ? u0 : du1 + post;
            float gb = side == 0 ? du0 - post : u1;
            if (gb - ga <= 0.3f) continue;
            bool inWall = AddWallOpening(fc.index, s, ga, gb, gy0, gy1, ShopReveal, false);
            float dm = inWall ? -ShopReveal : dg;   // where the glazing stands
            float dgl = inWall ? dm + 0.02f : dg + 0.05f;
            FPoly(m, FGlass, new[] { FP(s, ga, gy0, dgl), FP(s, gb, gy0, dgl), FP(s, gb, gy1, dgl), FP(s, ga, gy1, dgl) }, nn);
            int k = Mathf.Max(1, Mathf.RoundToInt((gb - ga) / 1.5f));
            for (int i = 1; i < k; i++)
            {
                float um = ga + (gb - ga) * i / k;
                FBoxX(m, FMetal, s, um - 0.035f, um + 0.035f, gy0, gy1, dm, dm + 0.08f, true, true, false, false);
            }
            if (inWall)
            {
                // the frame of the glass at the back of the hole, and the sill in front of it
                FBoxX(m, FMetal, s, ga, gb, gy1 - 0.05f, gy1, dm, dm + 0.07f, false, false, true, false);
                FBoxX(m, FMetal, s, ga, ga + 0.05f, gy0, gy1, dm, dm + 0.07f, false, true, false, false);
                FBoxX(m, FMetal, s, gb - 0.05f, gb, gy0, gy1, dm, dm + 0.07f, true, false, false, false);
                FSill(m, s, ga - 0.02f, gb + 0.02f, gy0, dm + 0.06f, dg + 0.11f);
            }
        }

        // over the door: a transom bar on the face and a fan light (glass) up to the fascia
        float tb = dTop + 0.07f;
        if (gy1 - tb > 0.12f)
        {
            bool tin = doorIn && AddWallOpening(fc.index, s, du0, du1, tb, gy1, ShopReveal, false);
            float dgl = tin ? -ShopReveal + 0.02f : dg + 0.05f;
            FPoly(m, FGlass, new[] { FP(s, du0, tb, dgl), FP(s, du1, tb, dgl), FP(s, du1, gy1, dgl), FP(s, du0, gy1, dgl) }, nn);
        }
        FBoxX(m, FMetal, s, du0 - post, du1 + post, dTop, tb, dg, dg + 0.1f, false, false, true, true);

        // posts beside the door, pilasters at the ends, the fascia (sign board) and its cornice
        FBoxX(m, FMetal, s, du0 - post, du0, y0, gy1, dg, dg + 0.1f, true, true, false, false);
        FBoxX(m, FMetal, s, du1, du1 + post, y0, gy1, dg, dg + 0.1f, true, true, false, false);
        FBoxX(m, FTrim, s, u0 - 0.28f, u0, y0, gy1 + 0.82f, dg, dg + 0.14f, true, true, false, true);
        FBoxX(m, FTrim, s, u1, u1 + 0.28f, y0, gy1 + 0.82f, dg, dg + 0.14f, true, true, false, true);
        FBoxX(m, FMetal, s, u0, u1, gy1, gy1 + 0.78f, dg, dg + 0.12f, false, false, true, true);
        FBox(m, FTrim, s, u0 - 0.28f, u1 + 0.28f, gy1 + 0.78f, gy1 + 0.86f, dg, dg + 0.2f);
        if (awning)
        {
            float ya = gy1 - 0.02f, yb = gy1 - 0.6f, da = dg + 0.12f, db = dg + 1.3f;
            // A stretched canvas with a shallow sag, a steel front rail and a scalloped hem.
            // Both sides are visible from the street, including directly under the canopy.
            void Canvas(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
            {
                FPoly(m, FAwning, new[] { a, b, c, d }, normal);
                FPoly(m, FAwning, new[] { d, c, b, a }, -normal);
            }
            Vector3 Cloth(float u, float t) =>
                FP(s, u, Mathf.Lerp(ya, yb, t) - 0.14f * t * (1f - t), Mathf.Lerp(da, db, t));

            for (int i = 0; i < 4; i++)
            {
                float a = i * 0.25f, b = a + 0.25f;
                Canvas(Cloth(u0, a), Cloth(u1, a), Cloth(u1, b), Cloth(u0, b), Vector3.up);
            }
            int scallops = Mathf.Clamp(Mathf.RoundToInt((u1 - u0) / 0.38f), 3, 32);
            int steps = scallops * 4;
            Vector3 Hem(int i, float u) => FP(s, u, yb - 0.17f - 0.067f * Mathf.Sin((i % 4) * Mathf.PI / 4f), db);
            for (int i = 0; i < steps; i++)
            {
                float a = Mathf.Lerp(u0, u1, (float)i / steps), b = Mathf.Lerp(u0, u1, (float)(i + 1) / steps);
                Canvas(Cloth(a, 1f), Cloth(b, 1f), Hem(i + 1, b), Hem(i, a), nn);
            }
            FBox(m, FMetal, s, u0, u1, yb - 0.065f, yb - 0.015f, db - 0.065f, db - 0.01f);
            FBox(m, FMetal, s, u0, u1, ya - 0.04f, ya + 0.04f, dg, da + 0.04f);
            for (int end = 0; end < 2; end++)
            {
                float arm = end == 0 ? u0 + 0.065f : u1 - 0.065f;
                FBox(m, FMetal, s, arm - 0.018f, arm + 0.018f, yb - 0.06f, yb - 0.02f, dg, db - 0.045f);
            }
        }
        facadeShops++;
    }
}
