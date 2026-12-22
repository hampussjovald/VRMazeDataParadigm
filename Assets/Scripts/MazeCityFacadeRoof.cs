using System.Collections.Generic;
using UnityEngine;

// Facade details, part 3: what stands on the roofs (see MazeCityFacades.cs and MazeCityFacadePlan.cs).
//   - dormers (takkupor) on gable, hip and mansard roofs: a small gable roof with a window model in its front wall, standing
//     over a window bay of the wall below;
//   - the zinc top storey (indragen vaning) of a modern building with a flat roof;
//   - the roof safety gear (takskydd) over the streets: snow guards along the eave and a roof ladder up to the ridge.
// The roof shapes come from MazeCityRoofs.cs (RoofInfo). The shells are in the roof mesh of the building, which stays on; the
// windows and their sills and lintels are part of the Decor group and go off with the other windows.
public partial class MazeCityGenerator
{
    // A point on the roof of a building: s along the ridge, y up, t across the ridge (the same names as in BuildRoof)
    static Vector3 FRP(RoofInfo ri, float s, float y, float t)
    {
        return ri.alongX ? new Vector3(ri.cx + s, y, ri.cz + t) : new Vector3(ri.cx + t, y, ri.cz + s);
    }

    // A direction on the roof
    static Vector3 FRD(RoofInfo ri, float s, float y, float t)
    {
        return ri.alongX ? new Vector3(s, y, t) : new Vector3(t, y, s);
    }

    // A wall piece standing at tPlane across the ridge, facing side (-1 or +1): the front of a dormer or of the top storey
    static DecorSeg FRoofFace(RoofInfo ri, int side, float tPlane)
    {
        var face = new DecorSeg();
        float sd = side;
        float centre = ri.alongX ? ri.cx : ri.cz;
        face.normal = ri.alongX ? new Vector3(0f, 0f, sd) : new Vector3(sd, 0f, 0f);
        face.xFace = !ri.alongX;
        face.plane = (ri.alongX ? ri.cz : ri.cx) + tPlane;
        face.lo = centre - ri.hl;
        face.hi = centre + ri.hl;
        face.court = false;
        return face;
    }

    // Is the wall under the eave on this side of the ridge one of the free walls of the building?
    bool FEaveFree(FacadeCtx fc, RoofInfo ri, int side)
    {
        for (int i = 0; i < fc.segs.Count; i++)
        {
            DecorSeg s = fc.segs[i];
            if (s.xFace == ri.alongX) continue;
            float facing = ri.alongX ? s.normal.z : s.normal.x;
            if (facing * side > 0f) return true;
        }
        return false;
    }

    void FacadeRoofDetails(FacadeCtx fc, DecorCtx c, Transform group)
    {
        RoofInfo ri = fc.roof;
        if (ri.kind == RoofKind.Flat)
        {
            if (fc.style == FStyle.Modern) FAttic(fc, c, group);
            return;
        }
        if (ri.kind == RoofKind.Mono) return;
        FDormers(fc, c, group);
    }

    // One dormer on the slope of one side. a = how far the front stands back from the eave line, hd = height of the front wall,
    // wd = its width, tanphi = steepness of the slope under it, gh = height of its little gable. yf = height of its foot.
    // Returns the front wall (for the window).
    DecorSeg FDormer(FacadeCtx fc, RoofInfo ri, int side, float sc, float a, float hd, float wd, float tanphi, float gh, out float yf)
    {
        FMesh m = fc.mr;
        float sd = side;
        float tf = sd * (ri.hw - a);                                // the front
        yf = ri.yb + a * tanphi;
        float tb = sd * (ri.hw - a - hd / tanphi);                  // where the top of the cheeks meets the slope
        float tg = sd * (ri.hw - a - (hd + gh) / tanphi);           // where the ridge of the dormer meets the slope
        float xl = sc - wd * 0.5f, xr = sc + wd * 0.5f;
        float yt = yf + hd;
        Vector3 outward = FRD(ri, 0f, 0f, sd);
        FPoly(m, FWall, new[] { FRP(ri, xl, yf, tf), FRP(ri, xr, yf, tf), FRP(ri, xr, yt, tf), FRP(ri, xl, yt, tf) }, outward);
        FPoly(m, FWall, new[] { FRP(ri, xl, yt, tf), FRP(ri, xr, yt, tf), FRP(ri, sc, yt + gh, tf) }, outward);
        FPoly(m, FWall, new[] { FRP(ri, xl, yf, tf), FRP(ri, xl, yt, tf), FRP(ri, xl, yt, tb) }, FRD(ri, -1f, 0f, 0f));
        FPoly(m, FWall, new[] { FRP(ri, xr, yf, tf), FRP(ri, xr, yt, tf), FRP(ri, xr, yt, tb) }, FRD(ri, 1f, 0f, 0f));
        FPoly(m, FRoof, new[] { FRP(ri, xl, yt, tf), FRP(ri, sc, yt + gh, tf), FRP(ri, sc, yt + gh, tg), FRP(ri, xl, yt, tb) }, FRD(ri, -gh, 1f, 0f));
        FPoly(m, FRoof, new[] { FRP(ri, xr, yt, tf), FRP(ri, sc, yt + gh, tf), FRP(ri, sc, yt + gh, tg), FRP(ri, xr, yt, tb) }, FRD(ri, gh, 1f, 0f));
        return FRoofFace(ri, side, tf);
    }

    // Dormers over the window bays of the walls under the eaves
    void FDormers(FacadeCtx fc, DecorCtx c, Transform group)
    {
        RoofInfo ri = fc.roof;
        bool mansard = ri.kind == RoofKind.Mansard;
        float tanphi = mansard ? ri.lowRise / ri.lowRun : ri.rise / ri.hw;
        if (tanphi < 0.3f) return;
        float a = mansard ? 0f : 0.6f;                    // a mansard dormer stands in the plane of the wall
        float limit = mansard ? ri.lowRun - 0.02f : ri.hw - 0.35f;
        float room = (limit - a) * tanphi;                // height of face and gable together that the slope has room for
        DecorPiece wp = FPickWindow(c, fc.r, 0.9f, room - 0.66f, 0.9f);
        if (wp == null) return;
        float hd = wp.height + 0.46f, wd = wp.width + 0.52f;
        float gh = Mathf.Min(0.42f, room - hd);
        if (gh < 0.2f) return;
        float xBack = a + (hd + gh) / tanphi;             // how far back from the eave line the dormer reaches
        int step = mansard ? (fc.r.NextDouble() < 0.5 ? 1 : 2) : (fc.r.NextDouble() < 0.5 ? 2 : 3);
        float centre = ri.alongX ? ri.cx : ri.cz;

        for (int si = 0; si < fc.segs.Count; si++)
        {
            DecorSeg s = fc.segs[si];
            FSegPlan sp = fc.plans[si];
            if (sp == null || !sp.hasBays || s.xFace == ri.alongX) continue;
            int side = (ri.alongX ? s.normal.z : s.normal.x) > 0f ? 1 : -1;
            float eave = (ri.alongX ? ri.cz : ri.cx) + side * ri.hw;
            if (Mathf.Abs(s.plane - eave) > 0.05f) continue;      // not the wall the eave stands on
            int first = step == 1 ? 0 : fc.r.Next(step);
            for (int bay = first; bay < sp.count; bay += step)
            {
                float u = sp.start + (bay + 0.5f) * sp.bw;
                float sc = u - centre;
                float reach = ri.kind == RoofKind.Hip ? ri.hl - xBack - 0.2f : ri.hl - 0.3f;
                if (Mathf.Abs(sc) + wd * 0.5f > reach) continue;
                float yf;
                DecorSeg face = FDormer(fc, ri, side, sc, a, hd, wd, tanphi, gh, out yf);
                float yc = yf + 0.2f + wp.height * 0.5f;
                Vector3 dp = DecorPoint(face, u, yc);
                Bounds fr = DecorFrameBounds(wp, dp, face.normal, false);   // the sill and lintel go right round the frame
                PlaceDecor(wp, group, dp, face.normal, false);
                c.nWin++;
                FDress(fc, face, face.xFace ? fr.min.z : fr.min.x, face.xFace ? fr.max.z : fr.max.x, fr.min.y, fr.max.y, 9, 0f, 0f, false, 0f, false, false);
                FStandIn(fc, face, fr, 0f);   // glass for far away, where the window model is switched off
                facadeDormers++;
            }
        }
    }

    // The zinc top storey of a modern building: a box set back from the edge of the flat roof, with windows on the long sides
    void FAttic(FacadeCtx fc, DecorCtx c, Transform group)
    {
        RoofInfo ri = fc.roof;
        float inset = 1.2f, height = 2.9f, lip = 0.22f;
        float hl = ri.hl - inset, hw = ri.hw - inset;
        if (hl < 1.5f || hw < 1.5f) return;
        float ya = ri.yb + 0.02f;
        float ax = ri.alongX ? hl : hw, az = ri.alongX ? hw : hl;
        FAABox(fc.mr, FZinc, ri.cx - ax, ri.cx + ax, ya, ya + height, ri.cz - az, ri.cz + az, false);
        FAABox(fc.mr, FZinc, ri.cx - ax - lip, ri.cx + ax + lip, ya + height, ya + height + 0.2f, ri.cz - az - lip, ri.cz + az + lip, true);

        DecorPiece wp = FPickWindow(c, fc.r, 1.0f, 1.6f, 1.0f);
        int n = Mathf.FloorToInt((2f * hl - 1.6f) / 2.6f);
        if (wp == null || n < 1) return;
        float span = (2f * hl - 1.6f) / n;
        float centre = ri.alongX ? ri.cx : ri.cz;
        for (int side = -1; side <= 1; side += 2)
        {
            if (!FEaveFree(fc, ri, side)) continue;
            DecorSeg face = FRoofFace(ri, side, side * hw);
            for (int i = 0; i < n; i++)
            {
                float u = centre - hl + 0.8f + (i + 0.5f) * span;
                Vector3 ap = DecorPoint(face, u, ya + 1.5f);
                PlaceDecor(wp, group, ap, face.normal, false);
                FStandIn(fc, face, DecorFrameBounds(wp, ap, face.normal, false), 0f);
                c.nWin++;
            }
        }
    }

    // =====================================================================
    // Roof safety gear (takskydd), as Swedish roofs over a street have it
    // =====================================================================

    const float GearGuardUp = 0.18f;    // the snow guard stands this far up the slope from the eave line, over the wall
    const float GearLadderHalf = 0.2f;  // half the width of a roof ladder (rail centres)
    const float GearRail = 0.095f;      // height of the ladder above the roofing (clear of the standing seams)
    const float GearRungStep = 0.29f;

    // Snow guards (rorsnorasskydd: two round bars on flat brackets) along the eave of every pitched slope over a street,
    // and a roof ladder (takstege) from the guard to the ridge on that slope, beside the chimney when there is one. Black
    // steel like the railings. Thin parts, so they are a mesh of their own that is switched off beyond Roof Gear Cull
    // Distance and casts no shadow. Runs on the worker thread with the other details; no colliders.
    void FRoofGear(FacadeCtx fc)
    {
        RoofInfo ri = fc.roof;
        FMesh m = fc.mg;
        if (ri == null || m == null) return;
        if (ri.kind != RoofKind.Gable && ri.kind != RoofKind.Hip && ri.kind != RoofKind.Mono) return;
        for (int side = -1; side <= 1; side += 2)
        {
            float tanphi, run;
            if (ri.kind == RoofKind.Mono)
            {
                if (side != (ri.monoRise >= 0f ? -1 : 1)) continue;   // the eave is on the low side
                run = 2f * ri.hw;
                tanphi = Mathf.Abs(ri.monoRise) / Mathf.Max(0.5f, run);
            }
            else
            {
                run = ri.hw;
                tanphi = ri.rise / Mathf.Max(0.5f, run);
            }
            if (tanphi < 0.25f || tanphi > 1.6f) continue;   // snow does not slide off, or too steep to stand on
            if (!FEaveStreet(fc, ri, side)) continue;

            float sd = side;
            Vector3 along = FRD(ri, 1f, 0f, 0f);
            Vector3 upSlope = FRD(ri, 0f, tanphi, -sd).normalized;
            Vector3 normal = FRD(ri, 0f, 1f, sd * tanphi).normalized;
            float slopeLength = run * Mathf.Sqrt(1f + tanphi * tanphi);
            Vector3 eave = FRP(ri, 0f, ri.yb, sd * ri.hw);
            Vector3 Surface(float s, float a) => eave + along * s + upSlope * a;   // a = metres up the slope from the eave line

            // Snow guard: brackets every 0.9 m, the two bars on their upper side
            float inset = GearGuardUp / Mathf.Sqrt(1f + tanphi * tanphi);
            float half = ri.kind == RoofKind.Hip ? ri.hl - inset - 0.2f : ri.hl - 0.22f;
            if (half > 0.6f)
            {
                int brackets = Mathf.Max(2, Mathf.RoundToInt(2f * half / 0.9f) + 1);
                for (int b = 0; b < brackets; b++)
                {
                    float s = Mathf.Lerp(-half, half, b / (float)(brackets - 1));
                    FGearBox(m, Surface(s, GearGuardUp) + normal * 0.08f, along, normal, upSlope, 0.004f, 0.09f, 0.016f);
                }
                for (int bar = 0; bar < 2; bar++)
                {
                    float h = bar == 0 ? 0.07f : 0.14f;
                    Vector3 a0 = Surface(-half - 0.08f, GearGuardUp + 0.032f) + normal * h;
                    Vector3 a1 = Surface(half + 0.08f, GearGuardUp + 0.032f) + normal * h;
                    FGearTube(m, a0, a1, 0.016f, 6, true);
                }
            }

            // Roof ladder: two flat rails on feet, round rungs every 29 cm
            if (slopeLength < 2.5f) continue;
            float sl = FLadderAt(fc, ri);
            float lo = GearGuardUp + 0.16f;
            float hi = slopeLength - (ri.kind == RoofKind.Mono ? 0.35f : 0.3f);
            if (hi - lo < 1f) continue;
            for (int r = -1; r <= 1; r += 2)
            {
                float sr = sl + r * GearLadderHalf;
                FGearBox(m, Surface(sr, (lo + hi) * 0.5f) + normal * GearRail, along, normal, upSlope, 0.0125f, 0.0225f, (hi - lo) * 0.5f);
                int feet = Mathf.Max(2, Mathf.CeilToInt((hi - lo) / 1.6f) + 1);
                float footTop = GearRail - 0.0225f;
                for (int f = 0; f < feet; f++)
                {
                    float a = Mathf.Lerp(lo + 0.12f, hi - 0.12f, f / (float)(feet - 1));
                    FGearBox(m, Surface(sr, a) + normal * (footTop * 0.5f - 0.005f), along, normal, upSlope,
                        0.01f, footTop * 0.5f + 0.01f, 0.02f);
                }
            }
            int rungs = Mathf.FloorToInt((hi - lo - 0.1f) / GearRungStep);
            for (int k = 0; k <= rungs; k++)
            {
                Vector3 c = Surface(sl, lo + 0.08f + k * GearRungStep) + normal * GearRail;
                float reach = GearLadderHalf - 0.0125f;
                FGearTube(m, c - along * reach, c + along * reach, 0.0125f, 6, false);
            }
        }
    }

    // Is the wall under the eave on this side of the ridge a street wall of the building (not a courtyard, not a party wall)?
    bool FEaveStreet(FacadeCtx fc, RoofInfo ri, int side)
    {
        float eave = (ri.alongX ? ri.cz : ri.cx) + side * ri.hw;
        for (int i = 0; i < fc.segs.Count; i++)
        {
            DecorSeg s = fc.segs[i];
            if (s.xFace == ri.alongX || s.court) continue;
            float facing = ri.alongX ? s.normal.z : s.normal.x;
            if (facing * side > 0f && Mathf.Abs(s.plane - eave) < 0.05f) return true;
        }
        return false;
    }

    // Where the roof ladder stands along the ridge: beside the chimney nearest the middle (on its inner side, where the
    // sweep climbs up), otherwise a little off the middle, a different side per house
    static float FLadderAt(FacadeCtx fc, RoofInfo ri)
    {
        float reach = (ri.kind == RoofKind.Hip ? ri.ridgeHalf : ri.hl) - 0.55f;
        if (reach <= 0f) return 0f;
        if (ri.chimneys != null && ri.chimneys.Count > 0)
        {
            float c = ri.chimneys[0];
            for (int i = 1; i < ri.chimneys.Count; i++)
                if (Mathf.Abs(ri.chimneys[i]) < Mathf.Abs(c)) c = ri.chimneys[i];
            return Mathf.Clamp(c + (c > 0f ? -0.8f : 0.8f), -reach, reach);
        }
        float offset = ((fc.index * 7) % 5 - 2) * 0.35f;
        return Mathf.Clamp(offset, -reach, reach);
    }

    // A box with its own axes (unit vectors, square to each other) and half sizes, in the gear's metal
    void FGearBox(FMesh m, Vector3 c, Vector3 ax, Vector3 ay, Vector3 az, float hx, float hy, float hz)
    {
        Vector3 x = ax * hx, y = ay * hy, z = az * hz;
        Vector3 p000 = c - x - y - z, p100 = c + x - y - z, p110 = c + x + y - z, p010 = c - x + y - z;
        Vector3 p001 = c - x - y + z, p101 = c + x - y + z, p111 = c + x + y + z, p011 = c - x + y + z;
        FPoly(m, FMetal, new[] { p000, p100, p110, p010 }, -az);
        FPoly(m, FMetal, new[] { p001, p101, p111, p011 }, az);
        FPoly(m, FMetal, new[] { p000, p001, p011, p010 }, -ax);
        FPoly(m, FMetal, new[] { p100, p101, p111, p110 }, ax);
        FPoly(m, FMetal, new[] { p010, p110, p111, p011 }, ay);
        FPoly(m, FMetal, new[] { p000, p100, p101, p001 }, -ay);
    }

    // A round bar from a to b with smooth sides, the ends capped when they are seen
    void FGearTube(FMesh m, Vector3 a, Vector3 b, float radius, int segments, bool caps)
    {
        Vector3 axis = b - a;
        float len = axis.magnitude;
        if (len < 1e-4f || radius <= 0f || segments < 3) return;
        axis /= len;
        Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        Vector3 v = Vector3.Cross(u, axis);
        List<int> list = m.tris[FMetal];
        int start = m.v.Count;
        var ringA = caps ? new Vector3[segments] : null;
        var ringB = caps ? new Vector3[segments] : null;
        for (int i = 0; i <= segments; i++)
        {
            float angle = 2f * Mathf.PI * i / segments;
            Vector3 n = u * Mathf.Cos(angle) + v * Mathf.Sin(angle);
            m.v.Add(a + n * radius);
            m.v.Add(b + n * radius);
            m.n.Add(n);
            m.n.Add(n);
            m.uv.Add(new Vector2(angle * radius, 0f));
            m.uv.Add(new Vector2(angle * radius, len));
            if (caps && i < segments)
            {
                ringA[i] = a + n * radius;
                ringB[i] = b + n * radius;
            }
            if (i == 0) continue;
            int k = start + 2 * i;
            list.Add(k - 2); list.Add(k - 1); list.Add(k + 1);
            list.Add(k - 2); list.Add(k + 1); list.Add(k);
        }
        if (!caps) return;
        FPoly(m, FMetal, ringA, -axis);
        FPoly(m, FMetal, ringB, axis);
    }
}
