using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Simplified copies of a scanned mesh, for the distance levels of the window and door models (MazeCityDecorLod.cs).
/// Every step is a half-edge collapse: a point moves onto one of its neighbours, nothing new is made, so a copy keeps the
/// vertex data of the scan (positions, normals, UVs, tangents) and only loses triangles. The cheapest collapses (quadric
/// error) go first, many at once per pass (none of them touches another), and each one is checked three ways before it is
/// made: the removed point, the points removed earlier around it and the new triangles must all stay within the error of the
/// level. Open edges, UV seams and the edges between two materials only move along themselves, so no cracks open and the
/// glass keeps its outline. The levels are made one after the other from the same run. Pure C# without Unity calls, so it
/// runs on a worker thread. (Checked against a Python copy on the real scans: the levels stay within their error.)
/// </summary>
public static class MazeMeshSimplifier
{
    const int Manifold = 0, Boundary = 1, Locked = 2;
    const double BoundaryWeight = 2.0;   // open edges and seams hold their line this much more firmly than the surface
    const double FlipDot = 0.2;          // a triangle may turn by at most about 78 degrees
    const int MaxPasses = 64;            // per level
    const int MemoryCap = 32;            // removed points remembered per point

    struct Quadric
    {
        public double a00, a11, a22, a10, a20, a21, b0, b1, b2, c, w;

        public void AddPlane(double nx, double ny, double nz, double d, double weight)
        {
            a00 += weight * nx * nx; a11 += weight * ny * ny; a22 += weight * nz * nz;
            a10 += weight * ny * nx; a20 += weight * nz * nx; a21 += weight * nz * ny;
            b0 += weight * nx * d; b1 += weight * ny * d; b2 += weight * nz * d;
            c += weight * d * d;
            w += weight;
        }

        public void Add(Quadric o)
        {
            a00 += o.a00; a11 += o.a11; a22 += o.a22;
            a10 += o.a10; a20 += o.a20; a21 += o.a21;
            b0 += o.b0; b1 += o.b1; b2 += o.b2;
            c += o.c; w += o.w;
        }

        // Mean squared distance of (x, y, z) from the planes gathered in this quadric
        public double Error(double x, double y, double z)
        {
            if (w <= 0.0) return 0.0;
            double r = a00 * x * x + a11 * y * y + a22 * z * z
                     + 2.0 * (a10 * x * y + a20 * x * z + a21 * y * z)
                     + 2.0 * (b0 * x + b1 * y + b2 * z) + c;
            return System.Math.Abs(r) / w;
        }
    }

    /// <summary>
    /// pos: the positions in metres, as the model is seen. subs: the triangles of every submesh. errors: the levels, in metres,
    /// increasing. Returns for every level the triangles of every submesh, with the vertex indices of the input.
    /// </summary>
    public static int[][][] Simplify(Vector3[] pos, int[][] subs, float[] errors)
    {
        // 1. Points: vertices at exactly the same position are one point (the seams of the UV layout split vertices)
        int nv = pos.Length;
        var remap = new int[nv];
        var first = new Dictionary<Vector3, int>(nv);
        var px = new double[nv * 3];
        int np = 0;
        for (int i = 0; i < nv; i++)
        {
            int j;
            if (!first.TryGetValue(pos[i], out j))
            {
                j = np++;
                first.Add(pos[i], j);
                px[3 * j] = pos[i].x;
                px[3 * j + 1] = pos[i].y;
                px[3 * j + 2] = pos[i].z;
            }
            remap[i] = j;
        }

        int total = 0;
        for (int s = 0; s < subs.Length; s++) total += subs[s].Length / 3;
        var triV = new int[total * 3];
        var triS = new int[total];
        int nt = 0;
        for (int s = 0; s < subs.Length; s++)
        {
            int[] idx = subs[s];
            for (int k = 0; k + 2 < idx.Length; k += 3)
            {
                int a = idx[k], b = idx[k + 1], cc = idx[k + 2];
                if (remap[a] == remap[b] || remap[b] == remap[cc] || remap[cc] == remap[a]) continue;   // no area
                triV[3 * nt] = a;
                triV[3 * nt + 1] = b;
                triV[3 * nt + 2] = cc;
                triS[nt] = s;
                nt++;
            }
        }
        var alive = new bool[nt];
        for (int t = 0; t < nt; t++) alive[t] = true;

        // 2. The planes of the triangles around every point, weighted by area
        var Q = new Quadric[np];
        for (int t = 0; t < nt; t++)
        {
            int p0 = 3 * remap[triV[3 * t]], p1 = 3 * remap[triV[3 * t + 1]], p2 = 3 * remap[triV[3 * t + 2]];
            double nx, ny, nz;
            Cross(px[p1] - px[p0], px[p1 + 1] - px[p0 + 1], px[p1 + 2] - px[p0 + 2],
                  px[p2] - px[p0], px[p2 + 1] - px[p0 + 1], px[p2 + 2] - px[p0 + 2], out nx, out ny, out nz);
            double ln = System.Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (ln < 1e-12) continue;
            nx /= ln; ny /= ln; nz /= ln;
            double d = -(nx * px[p0] + ny * px[p0 + 1] + nz * px[p0 + 2]);
            Q[p0 / 3].AddPlane(nx, ny, nz, d, 0.5 * ln);
            Q[p1 / 3].AddPlane(nx, ny, nz, d, 0.5 * ln);
            Q[p2 / 3].AddPlane(nx, ny, nz, d, 0.5 * ln);
        }

        var memo = new List<int>[np];
        var offs = new int[np + 1];
        var fill = new int[np];
        var adj = new int[nt * 3 + 3];
        var kind = new int[np];
        var spA = new int[np];
        var spB = new int[np];
        var ringStart = new int[np + 1];
        var ring = new int[nt * 6 + 16];
        var locked = new bool[np];
        var mark = new int[np];
        int stamp = 0;
        var candCost = new double[nt * 6 + 16];
        var candP = new int[nt * 6 + 16];
        var candX = new int[nt * 6 + 16];
        var order = new int[nt * 6 + 16];
        var nbX = new List<int>(16);
        var nbOut = new List<int>(16);
        var nbIn = new List<int>(16);
        var nbA = new List<int>(16);
        var nbB = new List<int>(16);
        var uf = new List<int>(32);
        var wf = new List<int>(4);
        var wt = new List<int>(4);
        bool boundaryDone = false;
        var results = new int[errors.Length][][];

        for (int level = 0; level < errors.Length; level++)
        {
            double maxError = errors[level];
            double limit = maxError * maxError;
            for (int pass = 0; pass < MaxPasses; pass++)
            {
                // 3. The triangles around every point
                for (int p = 0; p < np; p++) fill[p] = 0;
                for (int t = 0; t < nt; t++)
                {
                    if (!alive[t]) continue;
                    fill[remap[triV[3 * t]]]++;
                    fill[remap[triV[3 * t + 1]]]++;
                    fill[remap[triV[3 * t + 2]]]++;
                }
                int acc = 0;
                for (int p = 0; p < np; p++)
                {
                    offs[p] = acc;
                    acc += fill[p];
                    fill[p] = offs[p];
                }
                offs[np] = acc;
                for (int t = 0; t < nt; t++)
                {
                    if (!alive[t]) continue;
                    for (int k = 0; k < 3; k++)
                    {
                        int p = remap[triV[3 * t + k]];
                        adj[fill[p]++] = t;
                    }
                }

                // 4. What every point may do: move anywhere (inside the surface), move along its edge (on an open edge or a
                //    seam) or stay (a corner of an edge, where seams meet, or where the surface is not a simple sheet)
                int ringCount = 0;
                for (int p = 0; p < np; p++)
                {
                    ringStart[p] = ringCount;
                    kind[p] = Locked;
                    spA[p] = -1;
                    spB[p] = -1;
                    int t0 = offs[p], t1 = offs[p + 1];
                    if (t0 == t1) continue;
                    nbX.Clear(); nbOut.Clear(); nbIn.Clear(); nbA.Clear(); nbB.Clear();
                    for (int ai = t0; ai < t1; ai++)
                    {
                        int b3 = 3 * adj[ai];
                        int k = remap[triV[b3]] == p ? 0 : (remap[triV[b3 + 1]] == p ? 1 : 2);
                        int na = remap[triV[b3 + (k + 1) % 3]];
                        int nb = remap[triV[b3 + (k + 2) % 3]];
                        for (int side = 0; side < 2; side++)
                        {
                            int x = side == 0 ? na : nb;
                            int j = nbX.IndexOf(x);
                            if (j < 0)
                            {
                                j = nbX.Count;
                                nbX.Add(x); nbOut.Add(0); nbIn.Add(0); nbA.Add(ai - t0); nbB.Add(-1);
                            }
                            else if (nbB[j] < 0) nbB[j] = ai - t0;
                            if (side == 0) nbOut[j]++;
                            else nbIn[j]++;
                        }
                    }
                    for (int j = 0; j < nbX.Count; j++) ring[ringCount++] = nbX[j];

                    int fan = t1 - t0;
                    uf.Clear();
                    for (int i = 0; i < fan; i++) uf.Add(i);
                    int nSpecial = 0, nComplex = 0, sp0 = -1, sp1 = -1, sk0 = -1, sk1 = -1;
                    for (int j = 0; j < nbX.Count; j++)
                    {
                        int count = nbOut[j] + nbIn[j];
                        int edgeKind = -1;   // 0 open edge, 1 seam
                        if (count == 1) edgeKind = 0;
                        else if (count == 2 && nbOut[j] == 1 && nbIn[j] == 1)
                        {
                            int ra = Find(uf, nbA[j]), rb = Find(uf, nbB[j]);
                            if (ra != rb) uf[ra] = rb;
                            int ta = adj[t0 + nbA[j]], tb = adj[t0 + nbB[j]];
                            bool seam = triS[ta] != triS[tb];
                            if (!seam)
                            {
                                int wpa, wxa, wpb, wxb;
                                Wedges(triV, remap, ta, p, nbX[j], out wpa, out wxa);
                                Wedges(triV, remap, tb, p, nbX[j], out wpb, out wxb);
                                seam = wpa != wpb || wxa != wxb;
                            }
                            if (seam) edgeKind = 1;
                        }
                        else nComplex++;
                        if (edgeKind >= 0)
                        {
                            if (nSpecial == 0) { sp0 = nbX[j]; sk0 = edgeKind; }
                            else if (nSpecial == 1) { sp1 = nbX[j]; sk1 = edgeKind; }
                            nSpecial++;
                        }
                    }
                    if (nComplex > 0) continue;
                    int roots = 0;
                    for (int i = 0; i < fan; i++)
                        if (Find(uf, i) == i) roots++;
                    if (roots != 1) continue;
                    if (nSpecial == 0)
                    {
                        int w0 = -1;
                        bool one = true;
                        for (int ai = t0; ai < t1 && one; ai++)
                        {
                            int b3 = 3 * adj[ai];
                            for (int k = 0; k < 3; k++)
                            {
                                int v = triV[b3 + k];
                                if (remap[v] != p) continue;
                                if (w0 < 0) w0 = v;
                                else if (v != w0) one = false;
                            }
                        }
                        if (one) kind[p] = Manifold;
                    }
                    else if (nSpecial == 2 && sk0 == sk1)
                    {
                        kind[p] = Boundary;
                        spA[p] = sp0;
                        spB[p] = sp1;
                    }
                }
                ringStart[np] = ringCount;

                // 5. Open edges and seams hold their line: a plane through the edge, upright on its triangle (once)
                if (!boundaryDone)
                {
                    boundaryDone = true;
                    for (int t = 0; t < nt; t++)
                    {
                        if (!alive[t]) continue;
                        for (int k = 0; k < 3; k++)
                        {
                            int pa = remap[triV[3 * t + k]];
                            int pb = remap[triV[3 * t + (k + 1) % 3]];
                            int pc = remap[triV[3 * t + (k + 2) % 3]];
                            if (!EdgeSpecial(pa, pb, offs, adj, triV, triS, remap)) continue;
                            double ex = px[3 * pb] - px[3 * pa], ey = px[3 * pb + 1] - px[3 * pa + 1], ez = px[3 * pb + 2] - px[3 * pa + 2];
                            double el = System.Math.Sqrt(ex * ex + ey * ey + ez * ez);
                            if (el < 1e-9) continue;
                            double nx, ny, nz, mx, my, mz;
                            Cross(ex, ey, ez, px[3 * pc] - px[3 * pa], px[3 * pc + 1] - px[3 * pa + 1], px[3 * pc + 2] - px[3 * pa + 2],
                                  out nx, out ny, out nz);
                            Cross(ex, ey, ez, nx, ny, nz, out mx, out my, out mz);
                            double ml = System.Math.Sqrt(mx * mx + my * my + mz * mz);
                            if (ml < 1e-12) continue;
                            mx /= ml; my /= ml; mz /= ml;
                            double d = -(mx * px[3 * pa] + my * px[3 * pa + 1] + mz * px[3 * pa + 2]);
                            double weight = el * el * BoundaryWeight;
                            Q[pa].AddPlane(mx, my, mz, d, weight);
                            Q[pb].AddPlane(mx, my, mz, d, weight);
                        }
                    }
                }

                // 6. The collapses this level allows, cheapest first
                int nc = 0;
                for (int p = 0; p < np; p++)
                {
                    if (kind[p] == Locked) continue;
                    for (int ri = ringStart[p]; ri < ringStart[p + 1]; ri++)
                    {
                        int x = ring[ri];
                        if (kind[p] == Boundary && x != spA[p] && x != spB[p]) continue;
                        double X0 = px[3 * x], X1 = px[3 * x + 1], X2 = px[3 * x + 2];
                        double e = System.Math.Max(Q[p].Error(X0, X1, X2), Q[x].Error(X0, X1, X2));
                        if (e > limit) continue;
                        candCost[nc] = e;
                        candP[nc] = p;
                        candX[nc] = x;
                        order[nc] = nc;
                        nc++;
                    }
                }
                if (nc == 0) break;
                System.Array.Sort(candCost, order, 0, nc);

                // 7. Collapse: every collapse locks the points around it for the rest of the pass, so each one is checked
                //    against the mesh as it was at the start of the pass
                for (int p = 0; p < np; p++) locked[p] = false;
                int done = 0;
                for (int ci = 0; ci < nc; ci++)
                {
                    int cand = order[ci];
                    int p = candP[cand], x = candX[cand];
                    if (locked[p] || locked[x]) continue;

                    // the two points share exactly the neighbours of the triangles on their edge (no folds)
                    stamp++;
                    for (int ri = ringStart[p]; ri < ringStart[p + 1]; ri++) mark[ring[ri]] = stamp;
                    int common = 0;
                    for (int ri = ringStart[x]; ri < ringStart[x + 1]; ri++)
                        if (mark[ring[ri]] == stamp) common++;
                    int edgeTris = 0;
                    for (int ai = offs[p]; ai < offs[p + 1]; ai++)
                        if (Has(triV, remap, adj[ai], x)) edgeTris++;
                    if (edgeTris == 0 || common != edgeTris) continue;

                    // which vertex of x takes the place of each vertex of p (one per side of a seam)
                    wf.Clear();
                    wt.Clear();
                    bool bad = false;
                    for (int ai = offs[p]; ai < offs[p + 1]; ai++)
                    {
                        int wp, wx;
                        Wedges(triV, remap, adj[ai], p, x, out wp, out wx);
                        if (wx < 0) continue;
                        int j = wf.IndexOf(wp);
                        if (j >= 0)
                        {
                            if (wt[j] != wx) { bad = true; break; }
                        }
                        else
                        {
                            wf.Add(wp);
                            wt.Add(wx);
                        }
                    }
                    if (bad) continue;

                    // no triangle turns over, and the removed point stays close to the new triangles
                    double P0 = px[3 * p], P1 = px[3 * p + 1], P2 = px[3 * p + 2];
                    double X0c = px[3 * x], X1c = px[3 * x + 1], X2c = px[3 * x + 2];
                    double dmin = 1e30;
                    for (int ai = offs[p]; ai < offs[p + 1]; ai++)
                    {
                        int b3 = 3 * adj[ai];
                        int k = -1;
                        bool hasX = false;
                        for (int kk = 0; kk < 3; kk++)
                        {
                            int r = remap[triV[b3 + kk]];
                            if (r == x) hasX = true;
                            if (r == p) k = kk;
                        }
                        if (k < 0 || wf.IndexOf(triV[b3 + k]) < 0) { bad = true; break; }
                        if (hasX) continue;
                        int ia = 3 * remap[triV[b3 + (k + 1) % 3]], ib = 3 * remap[triV[b3 + (k + 2) % 3]];
                        double ax = px[ia], ay = px[ia + 1], az = px[ia + 2];
                        double bx = px[ib], by = px[ib + 1], bz = px[ib + 2];
                        double n0x, n0y, n0z, n1x, n1y, n1z;
                        Cross(ax - P0, ay - P1, az - P2, bx - P0, by - P1, bz - P2, out n0x, out n0y, out n0z);
                        Cross(ax - X0c, ay - X1c, az - X2c, bx - X0c, by - X1c, bz - X2c, out n1x, out n1y, out n1z);
                        double l0 = System.Math.Sqrt(n0x * n0x + n0y * n0y + n0z * n0z);
                        double l1 = System.Math.Sqrt(n1x * n1x + n1y * n1y + n1z * n1z);
                        if (l1 < 1e-14 || n0x * n1x + n0y * n1y + n0z * n1z < FlipDot * l0 * l1) { bad = true; break; }
                        double dd = PointTriangle(P0, P1, P2, X0c, X1c, X2c, ax, ay, az, bx, by, bz);
                        if (dd < dmin) dmin = dd;
                    }
                    if (bad || dmin > maxError) continue;

                    // the points removed earlier around p and x stay close to the new surface
                    double worst = 0.0;
                    for (int o = 0; o < 2 && worst <= maxError; o++)
                    {
                        List<int> list = memo[o == 0 ? p : x];
                        if (list == null) continue;
                        for (int qi = 0; qi < list.Count && worst <= maxError; qi++)
                        {
                            int q3 = 3 * list[qi];
                            double best = NearestAfter(px[q3], px[q3 + 1], px[q3 + 2], p, x, px, triV, remap, adj, offs);
                            if (best > worst) worst = best;
                        }
                    }
                    if (worst > maxError) continue;

                    // and the new triangles stay close to the surface they replace
                    double far = 0.0;
                    for (int ai = offs[p]; ai < offs[p + 1] && far <= maxError; ai++)
                    {
                        int b3 = 3 * adj[ai];
                        int k = -1;
                        bool hasX = false;
                        for (int kk = 0; kk < 3; kk++)
                        {
                            int r = remap[triV[b3 + kk]];
                            if (r == x) hasX = true;
                            if (r == p) k = kk;
                        }
                        if (hasX) continue;
                        int ia = 3 * remap[triV[b3 + (k + 1) % 3]], ib = 3 * remap[triV[b3 + (k + 2) % 3]];
                        for (int sample = 0; sample < 3; sample++)
                        {
                            double sx, sy, sz;
                            if (sample == 0)
                            {
                                sx = (X0c + px[ia] + px[ib]) / 3.0;
                                sy = (X1c + px[ia + 1] + px[ib + 1]) / 3.0;
                                sz = (X2c + px[ia + 2] + px[ib + 2]) / 3.0;
                            }
                            else if (sample == 1)
                            {
                                sx = (X0c + px[ia]) * 0.5;
                                sy = (X1c + px[ia + 1]) * 0.5;
                                sz = (X2c + px[ia + 2]) * 0.5;
                            }
                            else
                            {
                                sx = (X0c + px[ib]) * 0.5;
                                sy = (X1c + px[ib + 1]) * 0.5;
                                sz = (X2c + px[ib + 2]) * 0.5;
                            }
                            double best = NearestBefore(sx, sy, sz, p, x, px, triV, remap, adj, offs);
                            if (best > far) far = best;
                        }
                    }
                    if (far > maxError) continue;

                    // collapse p onto x
                    for (int ai = offs[p]; ai < offs[p + 1]; ai++)
                    {
                        int t = adj[ai], b3 = 3 * t;
                        if (Has(triV, remap, t, x))
                        {
                            alive[t] = false;
                            continue;
                        }
                        for (int kk = 0; kk < 3; kk++)
                        {
                            int v = triV[b3 + kk];
                            if (remap[v] == p) triV[b3 + kk] = wt[wf.IndexOf(v)];
                        }
                    }
                    Q[x].Add(Q[p]);
                    List<int> merged = memo[x] ?? new List<int>(8);
                    if (memo[p] != null) merged.AddRange(memo[p]);
                    merged.Add(p);
                    if (merged.Count > MemoryCap) merged.RemoveRange(0, merged.Count - MemoryCap);
                    memo[x] = merged;
                    memo[p] = null;
                    locked[p] = true;
                    locked[x] = true;
                    for (int ri = ringStart[p]; ri < ringStart[p + 1]; ri++) locked[ring[ri]] = true;
                    done++;
                }
                if (done == 0) break;
            }

            // 8. The triangles of this level (an exact duplicate is dropped)
            var outLists = new List<int>[subs.Length];
            for (int s = 0; s < subs.Length; s++) outLists[s] = new List<int>();
            var seen = new HashSet<(int, int, int, int)>();
            for (int t = 0; t < nt; t++)
            {
                if (!alive[t]) continue;
                int a = triV[3 * t], b = triV[3 * t + 1], cc = triV[3 * t + 2];
                if (b < a && b < cc) { int swap = a; a = b; b = cc; cc = swap; }
                else if (cc < a && cc < b) { int swap = a; a = cc; cc = b; b = swap; }
                if (!seen.Add((triS[t], a, b, cc))) continue;
                List<int> dst = outLists[triS[t]];
                dst.Add(a);
                dst.Add(b);
                dst.Add(cc);
            }
            results[level] = new int[subs.Length][];
            for (int s = 0; s < subs.Length; s++) results[level][s] = outLists[s].ToArray();
        }
        return results;
    }

    static int Find(List<int> uf, int i)
    {
        while (uf[i] != i)
        {
            uf[i] = uf[uf[i]];
            i = uf[i];
        }
        return i;
    }

    // The vertices of point p and point x in triangle t (-1 if the point is not in it)
    static void Wedges(int[] triV, int[] remap, int t, int p, int x, out int wp, out int wx)
    {
        wp = -1;
        wx = -1;
        for (int k = 0; k < 3; k++)
        {
            int v = triV[3 * t + k];
            int r = remap[v];
            if (r == p) wp = v;
            else if (r == x) wx = v;
        }
    }

    static bool Has(int[] triV, int[] remap, int t, int x)
    {
        return remap[triV[3 * t]] == x || remap[triV[3 * t + 1]] == x || remap[triV[3 * t + 2]] == x;
    }

    // An open edge, a seam of the UV layout or an edge between two materials
    static bool EdgeSpecial(int pa, int pb, int[] offs, int[] adj, int[] triV, int[] triS, int[] remap)
    {
        int ta = -1, tb = -1, n = 0;
        for (int ai = offs[pa]; ai < offs[pa + 1]; ai++)
        {
            int t = adj[ai];
            if (!Has(triV, remap, t, pb)) continue;
            if (n == 0) ta = t;
            else if (n == 1) tb = t;
            n++;
        }
        if (n == 1) return true;
        if (n != 2) return false;
        if (triS[ta] != triS[tb]) return true;
        int wpa, wxa, wpb, wxb;
        Wedges(triV, remap, ta, pa, pb, out wpa, out wxa);
        Wedges(triV, remap, tb, pa, pb, out wpb, out wxb);
        return wpa != wpb || wxa != wxb;
    }

    // Distance from (qx, qy, qz) to the surface around p and x as it would be after p moved onto x
    static double NearestAfter(double qx, double qy, double qz, int p, int x, double[] px, int[] triV, int[] remap, int[] adj, int[] offs)
    {
        double best = 1e30;
        int x3 = 3 * x;
        for (int ai = offs[p]; ai < offs[p + 1]; ai++)
        {
            int b3 = 3 * adj[ai];
            int k = -1;
            bool hasX = false;
            for (int kk = 0; kk < 3; kk++)
            {
                int r = remap[triV[b3 + kk]];
                if (r == x) hasX = true;
                if (r == p) k = kk;
            }
            if (hasX || k < 0) continue;
            int ia = 3 * remap[triV[b3 + (k + 1) % 3]], ib = 3 * remap[triV[b3 + (k + 2) % 3]];
            double d = PointTriangle(qx, qy, qz, px[x3], px[x3 + 1], px[x3 + 2],
                px[ia], px[ia + 1], px[ia + 2], px[ib], px[ib + 1], px[ib + 2]);
            if (d < best) best = d;
        }
        for (int ai = offs[x]; ai < offs[x + 1]; ai++)
        {
            int t = adj[ai];
            if (Has(triV, remap, t, p)) continue;
            int i0 = 3 * remap[triV[3 * t]], i1 = 3 * remap[triV[3 * t + 1]], i2 = 3 * remap[triV[3 * t + 2]];
            double d = PointTriangle(qx, qy, qz, px[i0], px[i0 + 1], px[i0 + 2],
                px[i1], px[i1 + 1], px[i1 + 2], px[i2], px[i2 + 1], px[i2 + 2]);
            if (d < best) best = d;
        }
        return best;
    }

    // Distance from (qx, qy, qz) to the surface around p and x as it is now
    static double NearestBefore(double qx, double qy, double qz, int p, int x, double[] px, int[] triV, int[] remap, int[] adj, int[] offs)
    {
        double best = 1e30;
        for (int o = 0; o < 2; o++)
        {
            int owner = o == 0 ? p : x;
            for (int ai = offs[owner]; ai < offs[owner + 1]; ai++)
            {
                int t = adj[ai];
                int i0 = 3 * remap[triV[3 * t]], i1 = 3 * remap[triV[3 * t + 1]], i2 = 3 * remap[triV[3 * t + 2]];
                double d = PointTriangle(qx, qy, qz, px[i0], px[i0 + 1], px[i0 + 2],
                    px[i1], px[i1 + 1], px[i1 + 2], px[i2], px[i2 + 1], px[i2 + 2]);
                if (d < best) best = d;
            }
        }
        return best;
    }

    static void Cross(double ax, double ay, double az, double bx, double by, double bz, out double cx, out double cy, out double cz)
    {
        cx = ay * bz - az * by;
        cy = az * bx - ax * bz;
        cz = ax * by - ay * bx;
    }

    // Distance from point p to triangle abc (Ericson, Real-Time Collision Detection, 5.1.5)
    static double PointTriangle(double px, double py, double pz, double ax, double ay, double az,
                                double bx, double by, double bz, double cx, double cy, double cz)
    {
        double abx = bx - ax, aby = by - ay, abz = bz - az;
        double acx = cx - ax, acy = cy - ay, acz = cz - az;
        double apx = px - ax, apy = py - ay, apz = pz - az;
        double d1 = abx * apx + aby * apy + abz * apz;
        double d2 = acx * apx + acy * apy + acz * apz;
        if (d1 <= 0.0 && d2 <= 0.0) return Distance(px, py, pz, ax, ay, az);
        double bpx = px - bx, bpy = py - by, bpz = pz - bz;
        double d3 = abx * bpx + aby * bpy + abz * bpz;
        double d4 = acx * bpx + acy * bpy + acz * bpz;
        if (d3 >= 0.0 && d4 <= d3) return Distance(px, py, pz, bx, by, bz);
        double vc = d1 * d4 - d3 * d2;
        if (vc <= 0.0 && d1 >= 0.0 && d3 <= 0.0)
        {
            double v = d1 / (d1 - d3);
            return Distance(px, py, pz, ax + v * abx, ay + v * aby, az + v * abz);
        }
        double cpx = px - cx, cpy = py - cy, cpz = pz - cz;
        double d5 = abx * cpx + aby * cpy + abz * cpz;
        double d6 = acx * cpx + acy * cpy + acz * cpz;
        if (d6 >= 0.0 && d5 <= d6) return Distance(px, py, pz, cx, cy, cz);
        double vb = d5 * d2 - d1 * d6;
        if (vb <= 0.0 && d2 >= 0.0 && d6 <= 0.0)
        {
            double w = d2 / (d2 - d6);
            return Distance(px, py, pz, ax + w * acx, ay + w * acy, az + w * acz);
        }
        double va = d3 * d6 - d5 * d4;
        if (va <= 0.0 && (d4 - d3) >= 0.0 && (d5 - d6) >= 0.0)
        {
            double w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
            return Distance(px, py, pz, bx + w * (cx - bx), by + w * (cy - by), bz + w * (cz - bz));
        }
        double den = 1.0 / (va + vb + vc);
        double v2 = vb * den, w2 = vc * den;
        return Distance(px, py, pz, ax + abx * v2 + acx * w2, ay + aby * v2 + acy * w2, az + abz * v2 + acz * w2);
    }

    static double Distance(double ax, double ay, double az, double bx, double by, double bz)
    {
        double dx = ax - bx, dy = ay - by, dz = az - bz;
        return System.Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }
}
