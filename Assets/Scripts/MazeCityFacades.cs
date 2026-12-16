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
// Nothing here has a collider, and nothing needs a texture: plain colour materials are enough (Assets/Materials/FacadeDetails).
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
        float metres = 1f;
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

        int start = m.v.Count;
        for (int i = 0; i < poly.Length; i++)
        {
            m.v.Add(poly[i]);
            m.n.Add(nrm);
            m.uv.Add(new Vector2(Vector3.Dot(poly[i], ua), Vector3.Dot(poly[i], va)) / metres);
        }
        List<int> list = m.tris[slot];
        for (int i = 1; i < poly.Length - 1; i++)
        {
            list.Add(start);
            list.Add(start + i);
            list.Add(start + i + 1);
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

    // A box against a wall (d0 near, d1 far, no back face), faces left out on request
    void FBoxX(FMesh m, int slot, DecorSeg s, float u0, float u1, float y0, float y1, float d0, float d1,
               bool capL, bool capR, bool bottom, bool top)
    {
        Vector3 nn = s.normal, uu = FU(s);
        FPoly(m, slot, new[] { FP(s, u0, y0, d1), FP(s, u1, y0, d1), FP(s, u1, y1, d1), FP(s, u0, y1, d1) }, nn);
        if (top) FPoly(m, slot, new[] { FP(s, u0, y1, d0), FP(s, u1, y1, d0), FP(s, u1, y1, d1), FP(s, u0, y1, d1) }, Vector3.up);
        if (bottom) FPoly(m, slot, new[] { FP(s, u0, y0, d0), FP(s, u1, y0, d0), FP(s, u1, y0, d1), FP(s, u0, y0, d1) }, Vector3.down);
        if (capL) FPoly(m, slot, new[] { FP(s, u0, y0, d0), FP(s, u0, y0, d1), FP(s, u0, y1, d1), FP(s, u0, y1, d0) }, -uu);
        if (capR) FPoly(m, slot, new[] { FP(s, u1, y0, d0), FP(s, u1, y0, d1), FP(s, u1, y1, d1), FP(s, u1, y1, d0) }, uu);
    }

    void FBox(FMesh m, int slot, DecorSeg s, float u0, float u1, float y0, float y1, float d0, float d1)
    {
        FBoxX(m, slot, s, u0, u1, y0, y1, d0, d1, true, true, true, true);
    }

    // A profile along a wall. prof: x = how far out of the wall, y = height; the points go from the foot of the profile up to
    // its top, anticlockwise seen from the side with the wall on the left (the closing line along the wall is not drawn).
    void FExtrude(FMesh m, int slot, DecorSeg s, Vector2[] prof, float u0, float u1, bool capL, bool capR)
    {
        Vector3 nn = s.normal, uu = FU(s);
        int count = prof.Length;
        for (int i = 0; i + 1 < count; i++)
        {
            Vector2 pa = prof[i], pb = prof[i + 1];
            Vector3 hint = nn * (pb.y - pa.y) + Vector3.up * (pa.x - pb.x);
            FPoly(m, slot, new[] { FP(s, u0, pa.y, pa.x), FP(s, u1, pa.y, pa.x), FP(s, u1, pb.y, pb.x), FP(s, u0, pb.y, pb.x) }, hint);
        }
        for (int side = 0; side < 2; side++)
        {
            if (side == 0 ? !capL : !capR) continue;
            float uc = side == 0 ? u0 : u1;
            Vector3 capHint = side == 0 ? -uu : uu;
            // The cap is fanned from the last profile point (where the top of the profile meets the wall): that is the one point
            // from which every other point can be seen, also when the profile is not convex. So the order of the other points
            // is turned (not the whole list) when the cap would face the wrong way.
            var pts = new Vector3[count];
            pts[0] = FP(s, uc, prof[count - 1].y, prof[count - 1].x);
            for (int i = 1; i < count; i++) pts[i] = FP(s, uc, prof[i - 1].y, prof[i - 1].x);
            if (count >= 3 && Vector3.Dot(Vector3.Cross(pts[1] - pts[0], pts[2] - pts[0]), capHint) < 0f)
                System.Array.Reverse(pts, 1, count - 1);
            FPoly(m, slot, pts, capHint);
        }
    }

    // A box that stands free (railing bars and rails): c = the middle of its bottom, ax and az = horizontal axes
    void FOBox(FMesh m, int slot, Vector3 c, Vector3 ax, Vector3 az, float hx, float height, float hz)
    {
        Vector3 e0 = ax * hx, e1 = az * hz, top = Vector3.up * height;
        Vector3 a0 = c - e0 - e1, a1 = c + e0 - e1, a2 = c + e0 + e1, a3 = c - e0 + e1;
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

    // The rusticated stone base of the ground floor: courses of about 0.6 m with a joint between them. e0 / e1 = how far it runs
    // on past the corner at the two ends (a corner where the next wall has a base too).
    void FBase(FacadeCtx fc, DecorSeg s, float yTop, float e0, float e1)
    {
        int n = Mathf.Max(1, Mathf.RoundToInt((yTop - fc.y0) / 0.6f));
        float h = (yTop - fc.y0) / n;
        for (int k = 0; k < n; k++)
        {
            float ya = fc.y0 + k * h + (k > 0 ? 0.015f : 0f);
            float yb = fc.y0 + (k + 1) * h - (k < n - 1 ? 0.015f : 0f);
            FBoxX(fc.m, FStone, s, s.lo - e0, s.hi + e1, ya, yb, 0f, FBaseDepth, false, false, true, true);
        }
    }

    // The belt course (kordongband) between the stone base and the first floor
    void FBelt(FacadeCtx fc, DecorSeg s, float y, float u0, float u1, bool capL, bool capR)
    {
        Vector2[] prof =
        {
            new Vector2(0f, y - 0.14f), new Vector2(0.15f, y - 0.14f), new Vector2(0.15f, y + 0.042f),
            new Vector2(0.0825f, y + 0.14f), new Vector2(0f, y + 0.14f)
        };
        FExtrude(fc.m, FTrim, s, prof, u0, u1, capL, capR);
    }

    // How far the cornice stands out of the wall (the corners run on by this much)
    float FCorniceOut(FacadeCtx fc)
    {
        if (fc.plain || fc.style == FStyle.Brick || fc.style == FStyle.Modern) return 0.16f;
        return fc.style == FStyle.Stone ? 0.39f : 0.3f;
    }

    // How far the cornice reaches down from the top of the wall (downspouts and dormers keep below it)
    float FCorniceDrop(FacadeCtx fc)
    {
        if (fc.plain || fc.style == FStyle.Brick) return 0.44f;
        if (fc.style == FStyle.Stone) return 0.72f;
        return fc.style == FStyle.Jugend ? 0.5f : 0.1f;
    }

    // The cornice under the roof: yt = the top of the wall
    void FCornice(FacadeCtx fc, DecorSeg s, float yt, float u0, float u1, bool capL, bool capR)
    {
        Vector2[] prof;
        int slot = FTrim;
        if (fc.plain || fc.style == FStyle.Brick)
        {
            // corbelled courses of the wall material
            slot = FWall;
            prof = new[]
            {
                new Vector2(0f, yt - 0.44f), new Vector2(0.05f, yt - 0.44f), new Vector2(0.05f, yt - 0.30f), new Vector2(0.10f, yt - 0.30f),
                new Vector2(0.10f, yt - 0.16f), new Vector2(0.16f, yt - 0.16f), new Vector2(0.16f, yt), new Vector2(0f, yt)
            };
        }
        else if (fc.style == FStyle.Stone)
        {
            prof = new[]
            {
                new Vector2(0f, yt - 0.72f), new Vector2(0.08f, yt - 0.72f), new Vector2(0.08f, yt - 0.60f), new Vector2(0.17f, yt - 0.60f),
                new Vector2(0.17f, yt - 0.50f), new Vector2(0.30f, yt - 0.42f), new Vector2(0.36f, yt - 0.26f), new Vector2(0.36f, yt - 0.12f),
                new Vector2(0.39f, yt - 0.08f), new Vector2(0.34f, yt), new Vector2(0f, yt)
            };
        }
        else if (fc.style == FStyle.Jugend)
        {
            prof = new[]
            {
                new Vector2(0f, yt - 0.50f), new Vector2(0.10f, yt - 0.50f), new Vector2(0.10f, yt - 0.38f), new Vector2(0.24f, yt - 0.30f),
                new Vector2(0.28f, yt - 0.14f), new Vector2(0.30f, yt - 0.06f), new Vector2(0.26f, yt), new Vector2(0f, yt)
            };
        }
        else
        {
            // modern: a thin zinc flashing
            slot = FZinc;
            prof = new[] { new Vector2(0f, yt - 0.10f), new Vector2(0.16f, yt - 0.10f), new Vector2(0.16f, yt), new Vector2(0f, yt) };
        }
        FExtrude(fc.m, slot, s, prof, u0, u1, capL, capR);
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
                FP(s, uc + rout * c0, ySpring + rout * sn0, d0), FP(s, uc + rout * c1, ySpring + rout * sn1, d0),
                FP(s, uc + rout * c1, ySpring + rout * sn1, d1), FP(s, uc + rout * c0, ySpring + rout * sn0, d1)
            }, uu * Mathf.Cos(am) + Vector3.up * Mathf.Sin(am));
        }
        FBoxX(m, slot, s, uc - rout, uc - rin, ySpring - 0.12f, ySpring, d0, d1, true, true, true, false);
        FBoxX(m, slot, s, uc + rin, uc + rout, ySpring - 0.12f, ySpring, d0, d1, true, true, true, false);
    }

    // Sill and lintel (and a pediment on the first floor of the stone city) of one window. w = the width of the window or pair.
    // dg = how far the window stands out of the wall plane. floor 9 = a dormer window (no pediment).
    void FDress(FacadeCtx fc, DecorSeg s, float u, float yc, float w, float h, int floor, float dg, bool arched)
    {
        if (fc.style == FStyle.Modern) return;
        FMesh m = fc.m;
        float ylo = yc - h * 0.5f, yhi = yc + h * 0.5f;
        float sw = w + 0.24f;
        FBox(m, FTrim, s, u - sw * 0.5f, u + sw * 0.5f, ylo - 0.075f, ylo + 0.005f, dg, dg + 0.15f);
        if (fc.plain) return;
        if (arched)
        {
            FArch(m, FTrim, s, u, yhi - w * 0.5f, w * 0.5f + 0.015f, w * 0.5f + 0.17f, dg, dg + 0.08f, 10);
            return;
        }
        float lw = w + 0.2f;
        FBox(m, FTrim, s, u - lw * 0.5f, u + lw * 0.5f, yhi, yhi + 0.15f, dg, dg + 0.075f);
        if (fc.style == FStyle.Stone && !fc.plain)
        {
            if (floor == 1)
                FPediment(m, FTrim, s, u - lw * 0.5f - 0.06f, u + lw * 0.5f + 0.06f, yhi + 0.15f, 0.3f, dg, dg + 0.1f);
            else if (floor >= 2 && floor < 9)
                FBox(m, FTrim, s, u - lw * 0.5f - 0.03f, u + lw * 0.5f + 0.03f, yhi + 0.15f, yhi + 0.2f, dg, dg + 0.1f);
        }
    }

    // The frame around a door: pilasters and a hood, or an arch with a dark fan light; a step in front. The door itself is the model.
    void FPortal(FacadeCtx fc, DecorSeg s, float ud, float wd, float hd, float dg)
    {
        FMesh m = fc.m;
        float y0 = fc.y0;
        if (fc.style == FStyle.Modern)
        {
            FBox(m, FZinc, s, ud - wd * 0.5f - 0.5f, ud + wd * 0.5f + 0.5f, y0 + hd + 0.12f, y0 + hd + 0.2f, dg, dg + 1.1f);
            return;
        }
        bool arch = fc.style == FStyle.Jugend || (fc.style == FStyle.Stone && fc.r.NextDouble() < 0.4);
        float pw = 0.26f;
        if (arch)
        {
            float rin = wd * 0.5f + 0.03f, rout = rin + pw, ySp = y0 + hd + 0.02f;
            FArch(m, FTrim, s, ud, ySp, rin, rout, dg, dg + 0.12f, 12);
            for (int i = 0; i < 12; i++)
            {
                float a0 = Mathf.PI * i / 12f, a1 = Mathf.PI * (i + 1) / 12f;
                FPoly(m, FGlass, new[]
                {
                    FP(s, ud, ySp, dg + 0.03f),
                    FP(s, ud + rin * Mathf.Cos(a0), ySp + rin * Mathf.Sin(a0), dg + 0.03f),
                    FP(s, ud + rin * Mathf.Cos(a1), ySp + rin * Mathf.Sin(a1), dg + 0.03f)
                }, s.normal);
            }
        }
        else
        {
            FBoxX(m, FTrim, s, ud - wd * 0.5f - pw, ud - wd * 0.5f - 0.02f, y0, y0 + hd + 0.12f, dg, dg + 0.12f, true, true, false, true);
            FBoxX(m, FTrim, s, ud + wd * 0.5f + 0.02f, ud + wd * 0.5f + pw, y0, y0 + hd + 0.12f, dg, dg + 0.12f, true, true, false, true);
            FBox(m, FTrim, s, ud - wd * 0.5f - pw - 0.06f, ud + wd * 0.5f + pw + 0.06f, y0 + hd + 0.12f, y0 + hd + 0.34f, dg, dg + 0.2f);
            FBox(m, FTrim, s, ud - wd * 0.5f - pw - 0.12f, ud + wd * 0.5f + pw + 0.12f, y0 + hd + 0.34f, y0 + hd + 0.42f, dg, dg + 0.3f);
        }
        FBoxX(m, FStone, s, ud - wd * 0.5f - 0.25f, ud + wd * 0.5f + 0.25f, y0, y0 + 0.1f, dg, dg + 0.42f, true, true, false, true);
    }

    // A downspout (stupror in Swedish) from the ground to the gutter, with brackets and a rainwater head
    void FDownspout(FacadeCtx fc, DecorSeg s, float u, float yTop)
    {
        FMesh m = fc.m;
        float y0 = fc.y0;
        float dp = fc.hasBase ? 0.17f : 0.06f;   // clear of the belt course
        FBoxX(m, FMetal, s, u - 0.045f, u + 0.045f, y0, yTop, dp, dp + 0.09f, true, true, false, true);
        FBox(m, FMetal, s, u - 0.085f, u + 0.085f, yTop - 0.45f, yTop + 0.12f, dp - 0.02f, dp + 0.12f);
        for (float y = y0 + 1.3f; y < yTop - 0.6f; y += 2.2f)
            FBox(m, FMetal, s, u - 0.065f, u + 0.065f, y, y + 0.05f, 0f, dp + 0.11f);
    }

    // Vertical battens (the boards of a modern facade)
    void FBattens(FacadeCtx fc, DecorSeg s, float yTop)
    {
        float pitch = 0.24f, width = 0.15f;
        int n = Mathf.FloorToInt((s.hi - s.lo) / pitch);
        for (int i = 0; i < n; i++)
        {
            float a = s.lo + i * pitch + (pitch - width) * 0.5f;
            FBoxX(fc.m, FClad, s, a, a + width, fc.y0, yTop, 0f, FCladDepth, true, true, false, false);
        }
    }

    // =====================================================================
    // Balconies, bay windows, shopfronts
    // =====================================================================

    // A railing of vertical bars between two points (only x and z count), from yBase up
    void FRailing(FMesh m, Vector3 p0, Vector3 p1, float yBase, float height)
    {
        Vector3 d = p1 - p0;
        d.y = 0f;
        float len = d.magnitude;
        if (len < 0.2f) return;
        Vector3 du = d / len;
        Vector3 dz = new Vector3(-du.z, 0f, du.x);
        int n = Mathf.Max(2, Mathf.RoundToInt(len / 0.12f));
        for (int i = 0; i <= n; i++)
        {
            Vector3 c = p0 + du * (len * i / n);
            c.y = yBase;
            float hw = (i == 0 || i == n) ? 0.027f : 0.011f;
            FOBox(m, FMetal, c, du, dz, hw, height - 0.1f, hw);
        }
        Vector3 mid = (p0 + p1) * 0.5f;
        mid.y = yBase + height - 0.06f;
        FOBox(m, FMetal, mid, du, dz, len * 0.5f, 0.05f, 0.028f);
        mid.y = yBase + 0.07f;
        FOBox(m, FMetal, mid, du, dz, len * 0.5f, 0.04f, 0.02f);
    }

    // A balcony in front of the window at uc: a slab with a railing on three sides, or (full = false) only a railing in front
    // of the window (a french balcony)
    void FBalcony(FacadeCtx fc, DecorSeg s, float uc, float yFloor, float width, float depth, float dg, bool full)
    {
        FMesh m = fc.m;
        float u0 = uc - width * 0.5f, u1 = uc + width * 0.5f;
        if (full)
        {
            FBox(m, FTrim, s, u0, u1, yFloor - 0.15f, yFloor + 0.01f, dg, dg + depth);
            float dd = dg + depth - 0.045f;
            FRailing(m, FP(s, u0 + 0.04f, 0f, dd), FP(s, u1 - 0.04f, 0f, dd), yFloor + 0.01f, 1f);
            FRailing(m, FP(s, u0 + 0.04f, 0f, dg + 0.03f), FP(s, u0 + 0.04f, 0f, dd), yFloor + 0.01f, 1f);
            FRailing(m, FP(s, u1 - 0.04f, 0f, dg + 0.03f), FP(s, u1 - 0.04f, 0f, dd), yFloor + 0.01f, 1f);
        }
        else
        {
            float dd = dg + 0.22f;
            FRailing(m, FP(s, u0, 0f, dd), FP(s, u1, 0f, dd), yFloor + 0.02f, 0.98f);
            FBoxX(m, FMetal, s, u0 + 0.0f, u0 + 0.04f, yFloor + 0.1f, yFloor + 0.2f, dg, dd, true, true, true, true);
            FBoxX(m, FMetal, s, u1 - 0.04f, u1, yFloor + 0.1f, yFloor + 0.2f, dg, dd, true, true, true, true);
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
            float yt = plate == 0 ? yTop + 0.01f : yBot - 0.02f;
            FPoly(m, FTrim, new[] { FP(s, q[0].x, yt, q[0].y), FP(s, q[1].x, yt, q[1].y), FP(s, q[2].x, yt, q[2].y), FP(s, q[3].x, yt, q[3].y) }, Vector3.up);
            FPoly(m, FTrim, new[] { FP(s, q[0].x, yb, q[0].y), FP(s, q[1].x, yb, q[1].y), FP(s, q[2].x, yb, q[2].y), FP(s, q[3].x, yb, q[3].y) }, Vector3.down);
            for (int i = 0; i < 3; i++)
            {
                Vector2 pa = q[i], pb = q[i + 1];
                Vector3 hint = uu * (-(pb.y - pa.y)) + nn * (pb.x - pa.x);
                FPoly(m, FTrim, new[] { FP(s, pa.x, yb, pa.y), FP(s, pb.x, yb, pb.y), FP(s, pb.x, yt, pb.y), FP(s, pa.x, yt, pa.y) }, hint);
            }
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

    // A shopfront between u0 and u1 on the ground floor: stone plinth, dark glass with frames, a fascia and pilasters, and
    // sometimes an awning. The door (the model) stands at ud.
    void FShop(FacadeCtx fc, DecorSeg s, float u0, float u1, float ud, float wd, float dg, bool awning)
    {
        FMesh m = fc.m;
        float y0 = fc.y0;
        float gy0 = y0 + 0.55f, gy1 = y0 + 3.05f;
        Vector3 nn = s.normal, uu = FU(s);
        FBoxX(m, FStone, s, u0, u1, y0, gy0, dg, dg + 0.09f, true, true, false, true);
        float dgl = dg + 0.05f;
        for (int side = 0; side < 2; side++)
        {
            float ga = side == 0 ? u0 : ud + wd * 0.5f + 0.1f;
            float gb = side == 0 ? ud - wd * 0.5f - 0.1f : u1;
            if (gb - ga <= 0.3f) continue;
            FPoly(m, FGlass, new[] { FP(s, ga, gy0, dgl), FP(s, gb, gy0, dgl), FP(s, gb, gy1, dgl), FP(s, ga, gy1, dgl) }, nn);
            int k = Mathf.Max(1, Mathf.RoundToInt((gb - ga) / 1.5f));
            for (int i = 1; i < k; i++)
            {
                float um = ga + (gb - ga) * i / k;
                FBoxX(m, FMetal, s, um - 0.035f, um + 0.035f, gy0, gy1, dg, dg + 0.09f, true, true, false, false);
            }
        }
        FPoly(m, FGlass, new[]
        {
            FP(s, ud - wd * 0.5f, y0 + 2.36f, dgl), FP(s, ud + wd * 0.5f, y0 + 2.36f, dgl),
            FP(s, ud + wd * 0.5f, gy1, dgl), FP(s, ud - wd * 0.5f, gy1, dgl)
        }, nn);
        float[] posts = { u0, u1, ud - wd * 0.5f - 0.06f, ud + wd * 0.5f + 0.06f };
        foreach (float up in posts)
            FBoxX(m, FMetal, s, up - 0.045f, up + 0.045f, gy0, gy1, dg, dg + 0.1f, true, true, false, false);
        FBox(m, FMetal, s, ud - wd * 0.5f - 0.1f, ud + wd * 0.5f + 0.1f, y0 + 2.33f, y0 + 2.39f, dg, dg + 0.1f);
        FBoxX(m, FTrim, s, u0 - 0.28f, u0, y0, gy1 + 0.82f, dg, dg + 0.14f, true, true, false, true);
        FBoxX(m, FTrim, s, u1, u1 + 0.28f, y0, gy1 + 0.82f, dg, dg + 0.14f, true, true, false, true);
        FBoxX(m, FMetal, s, u0, u1, gy1, gy1 + 0.78f, dg, dg + 0.12f, false, false, true, true);
        FBox(m, FTrim, s, u0 - 0.28f, u1 + 0.28f, gy1 + 0.78f, gy1 + 0.86f, dg, dg + 0.2f);
        if (awning)
        {
            float ya = gy1 - 0.02f, yb = gy1 - 0.6f, da = dg + 0.12f, db = dg + 1.3f;
            FPoly(m, FAwning, new[] { FP(s, u0, ya, da), FP(s, u1, ya, da), FP(s, u1, yb, db), FP(s, u0, yb, db) }, nn * 0.5f + Vector3.up * 0.5f);
            FPoly(m, FAwning, new[] { FP(s, u0, yb, db), FP(s, u1, yb, db), FP(s, u1, yb - 0.28f, db), FP(s, u0, yb - 0.28f, db) }, nn);
            FPoly(m, FAwning, new[] { FP(s, u0, ya, da), FP(s, u0, yb, db), FP(s, u0, yb - 0.28f, db), FP(s, u0, yb - 0.28f, da) }, -uu);
            FPoly(m, FAwning, new[] { FP(s, u1, ya, da), FP(s, u1, yb, db), FP(s, u1, yb - 0.28f, db), FP(s, u1, yb - 0.28f, da) }, uu);
            FPoly(m, FAwning, new[] { FP(s, u0, yb, db), FP(s, u1, yb, db), FP(s, u1, ya, da), FP(s, u0, ya, da) }, Vector3.down);
        }
        facadeShops++;
    }
}
