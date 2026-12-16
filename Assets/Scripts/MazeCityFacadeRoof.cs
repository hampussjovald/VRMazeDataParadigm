using System.Collections.Generic;
using UnityEngine;

// Facade details, part 3: what stands on the roofs (see MazeCityFacades.cs and MazeCityFacadePlan.cs).
//   - dormers (takkupor) on gable, hip and mansard roofs: a small gable roof with a window model in its front wall, standing
//     over a window bay of the wall below;
//   - the zinc top storey (indragen vaning) of a modern building with a flat roof.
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
}
