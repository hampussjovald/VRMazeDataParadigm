using System.Collections.Generic;
using UnityEngine;

// The walls of the buildings: not a perfect box. Another part of MazeCityGenerator (partial class).
//   - the vertical corners are rounded a little (a plastered or brick corner is never a razor edge, and where two houses meet
//     the joint shows as a soft groove instead of one endless wall);
//   - the walls are flat, but their shading waves very slightly, like real plaster or old brickwork in grazing sunlight. Only
//     the normals are bent, by about a degree;
//   - windows and doors are set INTO the wall: MazeCityDecor.cs asks for a hole for each of them (AddWallOpening) and, when the
//     decor is done, every building that got holes gets its wall mesh made again with them (ApplyWallOpenings). A hole has a
//     reveal (the four sides going into the wall) and a back panel, so nothing can be seen through it: navy glass behind a
//     window, dark wood behind a door. Far away, where the window and door models are switched off (Decor Cull Distance), these
//     panels are what is seen of them.
// The collider is still the plain box.
public partial class MazeCityGenerator
{
    [Header("Walls (not perfect boxes)")]
    [Tooltip("Radius of the rounded vertical corners of the buildings (metres). 0 = sharp box corners.")]
    [Range(0f, 0.12f)] public float wallCornerRadius = 0.04f;
    [Tooltip("How uneven the walls look in grazing light (the walls stay flat, only the shading waves a little). 0 = perfectly flat.")]
    [Range(0f, 2f)] public float wallWaviness = 1f;
    [Tooltip("Windows and doors sit in holes in the wall (with a reveal and a sill) instead of standing on it. Off = on the wall as before.")]
    public bool wallRecesses = true;
    [Tooltip("How deep a window sits behind the face of the wall (metres). Old stone and brick houses: 0.15 to 0.25.")]
    [Range(0.05f, 0.35f)] public float windowRevealDepth = 0.18f;
    [Tooltip("How deep a door sits behind the face of the wall (metres).")]
    [Range(0.05f, 0.45f)] public float doorRevealDepth = 0.26f;

    const float WallCell = 1.0f;         // size of the grid the wall shading is bent on (metres)
    const int WallCornerSegments = 4;    // segments of one rounded corner
    const float OpeningInset = 0.012f;   // a hole is this much smaller than the frame on each side: the frame ends inside the wall

    // A hole in the wall of one building (generator space, like DecorSeg)
    struct WallOpening
    {
        public bool xFace;       // the wall lies in the plane x = plane (otherwise z = plane)
        public float plane;
        public Vector3 normal;   // which way the wall faces
        public float u0, u1;     // along the wall (x or z)
        public float y0, y1;     // height
        public float depth;      // how deep the reveal is
        public bool floor;       // the hole reaches the ground (a door): no sill face at the bottom
    }

    // A building box made by CreateBuildingShell, kept so it can be made again with its holes
    sealed class ShellInfo
    {
        public GameObject go;
        public Vector3 center, size;
        public float metres;
    }

    readonly Dictionary<int, List<WallOpening>> wallOpenings = new Dictionary<int, List<WallOpening>>();
    readonly Dictionary<int, ShellInfo> wallShells = new Dictionary<int, ShellInfo>();
    int wallOpeningCount;

    // The slope of the imagined unevenness of a wall at a point (a = along the wall, y = height, k = which wall): two sizes
    // of soft bumps, about 3.5 m and 1.4 m across, together about a degree.
    Vector2 WallSlope(float a, float y, float k)
    {
        const float e = 0.05f;
        float h0 = WallBump(a, y, k);
        float ha = WallBump(a + e, y, k);
        float hy = WallBump(a, y + e, k);
        return new Vector2((ha - h0) / e, (hy - h0) / e) * wallWaviness;
    }

    static float WallBump(float a, float y, float k)
    {
        return 0.03f * (Mathf.PerlinNoise(a / 3.5f + k, y / 3.5f + 17.3f) - 0.5f)
             + 0.009f * (Mathf.PerlinNoise(a / 1.4f + 41.7f + k, y / 1.4f + 5.1f) - 0.5f);
    }

    // A building: like CreateBox (same size, same UVs, one material, a box collider), but with rounded vertical corners and
    // softly uneven shading on the walls. Falls back to CreateBox when the textures are not tiled (shell = false then).
    GameObject CreateBuildingShell(string name, Transform parent, Vector3 center, Vector3 size, Material mat, float metresPerRepeat, out bool shell)
    {
        shell = false;
        if (!tileTextures || metresPerRepeat <= 0f || size.x <= 0.05f || size.y <= 0.05f || size.z <= 0.05f)
            return CreateBox(name, parent, center, size, mat, metresPerRepeat);
        int glassSub, darkSub;
        Mesh mesh = BuildShellMesh(name, center, size, metresPerRepeat, null, out glassSub, out darkSub);
        if (mesh == null) return CreateBox(name, parent, center, size, mat, metresPerRepeat);

        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = center;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var rend = go.AddComponent<MeshRenderer>();
        if (mat != null) rend.sharedMaterial = mat;
        var box = go.AddComponent<BoxCollider>();
        box.center = Vector3.zero;
        box.size = size;
        shell = true;
        return go;
    }

    // Remembers a building box so it can get holes later (BuildBuildings)
    void KeepShell(int lot, GameObject go, Vector3 center, Vector3 size, float metres)
    {
        var info = new ShellInfo();
        info.go = go;
        info.center = center;
        info.size = size;
        info.metres = metres;
        wallShells[lot] = info;
    }

    // A hole for a window or a door in a free wall of building lot (generator space). False when it does not fit (too close to
    // the end of the wall, too deep for the building, or too close to another hole): then the piece stands on the wall as before.
    bool AddWallOpening(int lot, DecorSeg s, float u0, float u1, float y0, float y1, float depth, bool floor)
    {
        if (!wallRecesses || depth <= 0f) return false;
        ShellInfo shell;
        if (!wallShells.TryGetValue(lot, out shell) || shell.go == null) return false;
        if (u1 - u0 < 0.2f || y1 - y0 < 0.2f) return false;
        if (u0 < s.lo + 0.12f || u1 > s.hi - 0.12f) return false;
        float thick = s.xFace ? shell.size.x : shell.size.z;   // the building, measured through this wall
        if (depth + 0.05f > thick * 0.45f) return false;
        float bottom = shell.center.y - shell.size.y * 0.5f, top = shell.center.y + shell.size.y * 0.5f;
        if (floor) y0 = bottom;
        if (y0 < bottom - 0.001f || y1 > top - 0.25f) return false;

        List<WallOpening> list;
        if (!wallOpenings.TryGetValue(lot, out list))
        {
            list = new List<WallOpening>();
            wallOpenings[lot] = list;
        }
        for (int i = 0; i < list.Count; i++)
        {
            WallOpening o = list[i];
            if (o.xFace != s.xFace || Mathf.Abs(o.plane - s.plane) > 0.02f || Vector3.Dot(o.normal, s.normal) < 0.5f) continue;
            if (u0 < o.u1 + 0.05f && u1 > o.u0 - 0.05f && y0 < o.y1 + 0.05f && y1 > o.y0 - 0.05f) return false;
        }
        var w = new WallOpening();
        w.xFace = s.xFace;
        w.plane = s.plane;
        w.normal = s.normal;
        w.u0 = u0;
        w.u1 = u1;
        w.y0 = y0;
        w.y1 = y1;
        w.depth = depth;
        w.floor = floor;
        list.Add(w);
        wallOpeningCount++;
        return true;
    }

    // The holes of one free wall of a building, sorted along the wall
    void WallOpeningsOn(int lot, DecorSeg s, List<WallOpening> dst)
    {
        dst.Clear();
        List<WallOpening> list;
        if (!wallOpenings.TryGetValue(lot, out list)) return;
        for (int i = 0; i < list.Count; i++)
        {
            WallOpening o = list[i];
            if (o.xFace == s.xFace && Mathf.Abs(o.plane - s.plane) < 0.02f && Vector3.Dot(o.normal, s.normal) > 0.5f) dst.Add(o);
        }
        dst.Sort((a, b) => a.u0.CompareTo(b.u0));
    }

    // Every building that got holes gets its wall mesh made again with them (called when the decor is done)
    void ApplyWallOpenings()
    {
        int buildings = 0;
        foreach (KeyValuePair<int, List<WallOpening>> kv in wallOpenings)
        {
            ShellInfo sh;
            if (kv.Value.Count == 0 || !wallShells.TryGetValue(kv.Key, out sh) || sh.go == null) continue;
            MeshFilter mf = sh.go.GetComponent<MeshFilter>();
            if (mf == null) continue;
            int glassSub, darkSub;
            Mesh mesh = BuildShellMesh(sh.go.name, sh.center, sh.size, sh.metres, kv.Value, out glassSub, out darkSub);
            if (mesh == null) continue;
            Mesh old = mf.sharedMesh;
            mf.sharedMesh = mesh;
            // the panels at the back of the holes: navy glass behind the windows, dark wood behind the doors. Close by the
            // models stand in front of them; far away, where the models are switched off, they are the windows and doors.
            MeshRenderer mr = sh.go.GetComponent<MeshRenderer>();
            if (mr != null && mesh.subMeshCount > 1)
            {
                var mats = new Material[mesh.subMeshCount];
                mats[0] = mr.sharedMaterial;
                if (glassSub > 0) mats[glassSub] = HoleGlassMaterial();
                if (darkSub > 0) mats[darkSub] = HoleDarkMaterial();
                for (int i = 1; i < mats.Length; i++) if (mats[i] == null) mats[i] = mats[0];
                mr.sharedMaterials = mats;
            }
            if (old != null)
            {
                if (Application.isPlaying) Destroy(old);
                else DestroyImmediate(old);
            }
            buildings++;
        }
        if (wallOpeningCount > 0)
            Debug.Log("[MazeCity] walls: " + wallOpeningCount + " windows and doors set into the walls of " + buildings + " buildings");
    }

    Material holeDarkMat;

    // The glass at the back of a window hole: the glass of the windows (Facade Glass Material)
    Material HoleGlassMaterial()
    {
        if (fGlass != null) return fGlass;
        if (facadeGlassMaterial != null) return facadeGlassMaterial;
        if (holeGlassFallback == null) holeGlassFallback = FFallback(new Color(0.08f, 0.11f, 0.2f), 0.85f, 0f);
        return holeGlassFallback;
    }
    Material holeGlassFallback;

    // The back of a door hole: dark wood
    Material HoleDarkMaterial()
    {
        if (holeDarkMat == null) holeDarkMat = FFallback(new Color(0.22f, 0.15f, 0.1f), 0.25f, 0f);
        return holeDarkMat;
    }

    // The mesh of a building box (local to its centre): four walls on a grid, four rounded corners, top and bottom, and the
    // holes with their reveals. ops = the holes (generator space), or null. The panels at the back of the holes are sub-meshes
    // of their own: glassSub (behind windows) and darkSub (behind doors), -1 when there are none.
    Mesh BuildShellMesh(string name, Vector3 center, Vector3 size, float metresPerRepeat, List<WallOpening> ops, out int glassSub, out int darkSub)
    {
        glassSub = -1;
        darkSub = -1;
        float r = Mathf.Min(wallCornerRadius, 0.2f * Mathf.Min(size.x, size.z));
        if (r < 0.002f) r = 0f;
        Vector3 hs = size * 0.5f;

        var verts = new List<Vector3>(2048);
        var normals = new List<Vector3>(2048);
        var uvs = new List<Vector2>(2048);
        var tris = new List<int>(6144);
        var trisGlass = new List<int>(64);
        var trisDark = new List<int>(32);
        List<int> quadTris = tris;   // where Quad puts its triangles

        int ny = Mathf.Max(1, Mathf.CeilToInt(size.y / WallCell));

        Vector2 Uv(Vector3 local, Vector3 n)
        {
            Vector3 pw = center + local;   // relative to the generator, so the tiles line up with the other buildings
            if (Mathf.Abs(n.y) > 0.5f) return new Vector2(pw.x, pw.z) / metresPerRepeat;
            if (Mathf.Abs(n.x) > Mathf.Abs(n.z)) return new Vector2(pw.z, pw.y) / metresPerRepeat;
            return new Vector2(pw.x, pw.y) / metresPerRepeat;
        }

        void Quad(int q0, int q1, int q2, int q3, Vector3 facing)
        {
            bool ok = Vector3.Dot(Vector3.Cross(verts[q1] - verts[q0], verts[q2] - verts[q0]), facing) > 0f;
            if (ok) { quadTris.Add(q0); quadTris.Add(q1); quadTris.Add(q2); quadTris.Add(q0); quadTris.Add(q2); quadTris.Add(q3); }
            else { quadTris.Add(q0); quadTris.Add(q2); quadTris.Add(q1); quadTris.Add(q0); quadTris.Add(q3); quadTris.Add(q2); }
        }

        // A flat quad with one normal (reveals and back panels)
        void Flat(Vector3 fa, Vector3 fb, Vector3 fc, Vector3 fd, Vector3 fn)
        {
            int st = verts.Count;
            verts.Add(fa); verts.Add(fb); verts.Add(fc); verts.Add(fd);
            normals.Add(fn); normals.Add(fn); normals.Add(fn); normals.Add(fn);
            uvs.Add(Uv(fa, fn)); uvs.Add(Uv(fb, fn)); uvs.Add(Uv(fc, fn)); uvs.Add(Uv(fd, fn));
            Quad(st, st + 1, st + 2, st + 3, fn);
        }

        // The grid lines of a wall from lo to hi: the edges of the holes exactly, plus regular lines about WallCell apart (not
        // closer than 5 cm to an edge, so no sliver of wall is left between a grid line and the reveal)
        List<float> Lines(float lo, float hi, List<WallOpening> holes, bool alongU)
        {
            var l = new List<float>(16);
            l.Add(lo);
            l.Add(hi);
            foreach (WallOpening h in holes)
            {
                float ea = alongU ? h.u0 : h.y0, eb = alongU ? h.u1 : h.y1;
                if (ea > lo && ea < hi) l.Add(ea);
                if (eb > lo && eb < hi) l.Add(eb);
            }
            int edges = l.Count;
            int steps = Mathf.Max(1, Mathf.CeilToInt((hi - lo) / WallCell));
            for (int i = 1; i < steps; i++)
            {
                float v = Mathf.Lerp(lo, hi, i / (float)steps);
                bool near = false;
                for (int k = 0; k < edges; k++)
                    if (Mathf.Abs(l[k] - v) < 0.05f) { near = true; break; }
                if (!near) l.Add(v);
            }
            l.Sort();
            var o = new List<float>(l.Count);
            foreach (float v in l)
                if (o.Count == 0 || v - o[o.Count - 1] > 0.00001f) o.Add(v);
            return o;
        }

        // One flat wall: alongX = it runs along x (a wall in a plane z = fixedCoord), else along z. ua..ub = its straight part
        // (local), n = its normal. The holes in it are cut out and get their reveals.
        void Wall(bool alongX, float fixedCoord, Vector3 n, float ua, float ub, float key)
        {
            if (ub - ua < 1e-4f) return;
            Vector3 t = alongX ? Vector3.right : Vector3.forward;   // u grows this way
            float off = alongX ? center.x : center.z;

            var holes = new List<WallOpening>();
            if (ops != null)
                foreach (WallOpening o in ops)
                {
                    if (o.xFace == alongX || Vector3.Dot(o.normal, n) < 0.5f) continue;   // a wall in a plane x = c runs along z
                    float plane = o.xFace ? o.plane - center.x : o.plane - center.z;
                    if (Mathf.Abs(plane - fixedCoord) > 0.02f) continue;
                    WallOpening q = o;
                    q.u0 = Mathf.Max(o.u0 - off, ua + 0.02f);
                    q.u1 = Mathf.Min(o.u1 - off, ub - 0.02f);
                    q.y0 = Mathf.Max(o.y0 - center.y, -hs.y);
                    q.y1 = Mathf.Min(o.y1 - center.y, hs.y - 0.05f);
                    if (q.u1 - q.u0 < 0.05f || q.y1 - q.y0 < 0.05f) continue;
                    holes.Add(q);
                }

            Vector3 P(float u, float y, float d)
            {
                Vector3 p = alongX ? new Vector3(u, y, fixedCoord) : new Vector3(fixedCoord, y, u);
                return p - n * d;
            }

            List<float> us = Lines(ua, ub, holes, true);
            List<float> ys = Lines(-hs.y, hs.y, holes, false);
            int row = us.Count;
            int start = verts.Count;
            for (int j = 0; j < ys.Count; j++)
                for (int i = 0; i < us.Count; i++)
                {
                    Vector3 p = P(us[i], ys[j], 0f);
                    Vector3 pw = center + p;
                    Vector2 sl = WallSlope(alongX ? pw.x : pw.z, pw.y, key);
                    Vector3 bent = (n - t * sl.x - Vector3.up * sl.y).normalized;
                    verts.Add(p);
                    normals.Add(bent);
                    uvs.Add(Uv(p, n));
                }
            for (int j = 0; j + 1 < ys.Count; j++)
                for (int i = 0; i + 1 < us.Count; i++)
                {
                    float uc = (us[i] + us[i + 1]) * 0.5f, yc = (ys[j] + ys[j + 1]) * 0.5f;
                    bool cut = false;
                    foreach (WallOpening h in holes)
                        if (uc > h.u0 && uc < h.u1 && yc > h.y0 && yc < h.y1) { cut = true; break; }
                    if (cut) continue;
                    int a = start + j * row + i;
                    Quad(a, a + row, a + row + 1, a + 1, n);
                }

            // the reveals: the four sides of every hole going into the wall, and a back panel behind the window
            foreach (WallOpening h in holes)
            {
                float d = h.depth, back = h.depth + 0.012f;
                Flat(P(h.u0, h.y0, 0f), P(h.u0, h.y1, 0f), P(h.u0, h.y1, d), P(h.u0, h.y0, d), t);
                Flat(P(h.u1, h.y0, 0f), P(h.u1, h.y1, 0f), P(h.u1, h.y1, d), P(h.u1, h.y0, d), -t);
                Flat(P(h.u0, h.y1, 0f), P(h.u1, h.y1, 0f), P(h.u1, h.y1, d), P(h.u0, h.y1, d), Vector3.down);
                if (!h.floor) Flat(P(h.u0, h.y0, 0f), P(h.u1, h.y0, 0f), P(h.u1, h.y0, d), P(h.u0, h.y0, d), Vector3.up);
                quadTris = h.floor ? trisDark : trisGlass;
                Flat(P(h.u0 - 0.02f, h.y0, back), P(h.u1 + 0.02f, h.y0, back), P(h.u1 + 0.02f, h.y1 + 0.02f, back), P(h.u0 - 0.02f, h.y1 + 0.02f, back), n);
                quadTris = tris;
            }
        }

        // One rounded corner: centre cc (local, at the bottom), from angle a0 to a1 (radians, around the y axis)
        void Corner(Vector3 cc, float a0, float a1)
        {
            if (r <= 0f) return;
            int start = verts.Count;
            int cols = WallCornerSegments + 1;
            for (int j = 0; j <= ny; j++)
            {
                float y = -hs.y + size.y * j / ny;
                for (int i = 0; i < cols; i++)
                {
                    float ang = Mathf.Lerp(a0, a1, i / (float)WallCornerSegments);
                    var d = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                    Vector3 p = cc + d * r;
                    p.y = y;
                    verts.Add(p);
                    normals.Add(d);
                    uvs.Add(Uv(p, d));
                }
            }
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < WallCornerSegments; i++)
                {
                    int a = start + j * cols + i;
                    float am = Mathf.Lerp(a0, a1, (i + 0.5f) / WallCornerSegments);
                    Quad(a, a + cols, a + cols + 1, a + 1, new Vector3(Mathf.Cos(am), 0f, Mathf.Sin(am)));
                }
        }

        float ix = hs.x - r, iz = hs.z - r;   // the corner centres
        float yb = -hs.y;
        // the four walls (key: which wall, so the bumps of neighbouring walls differ)
        Wall(true, hs.z, Vector3.forward, -ix, ix, 0.37f * (center.z + hs.z));
        Wall(true, -hs.z, Vector3.back, -ix, ix, 0.37f * (center.z - hs.z) + 3.1f);
        Wall(false, hs.x, Vector3.right, -iz, iz, 0.37f * (center.x + hs.x) + 7.7f);
        Wall(false, -hs.x, Vector3.left, -iz, iz, 0.37f * (center.x - hs.x) + 11.3f);
        // the four corners
        Corner(new Vector3(ix, yb, iz), 0f, 0.5f * Mathf.PI);
        Corner(new Vector3(-ix, yb, iz), 0.5f * Mathf.PI, Mathf.PI);
        Corner(new Vector3(-ix, yb, -iz), Mathf.PI, 1.5f * Mathf.PI);
        Corner(new Vector3(ix, yb, -iz), 1.5f * Mathf.PI, 2f * Mathf.PI);

        // top and bottom: the outline with its rounded corners, fanned from the middle
        var ring = new List<Vector3>(4 * (WallCornerSegments + 1));
        Vector3[] centres = { new Vector3(ix, 0f, iz), new Vector3(-ix, 0f, iz), new Vector3(-ix, 0f, -iz), new Vector3(ix, 0f, -iz) };
        for (int c = 0; c < 4; c++)
        {
            int segs = r > 0f ? WallCornerSegments : 0;
            for (int i = 0; i <= segs; i++)
            {
                float ang = 0.5f * Mathf.PI * (c + (segs > 0 ? i / (float)segs : 0.5f));
                Vector3 d = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 p = centres[c] + (r > 0f ? d * r : Vector3.zero);
                if (r <= 0f) p = new Vector3(Mathf.Sign(d.x) * hs.x, 0f, Mathf.Sign(d.z) * hs.z);
                ring.Add(p);
            }
        }
        for (int side = 0; side < 2; side++)
        {
            float y = side == 0 ? hs.y : -hs.y;
            Vector3 n = side == 0 ? Vector3.up : Vector3.down;
            int mid = verts.Count;
            Vector3 cp = new Vector3(0f, y, 0f);
            verts.Add(cp); normals.Add(n); uvs.Add(Uv(cp, n));
            int first = verts.Count;
            foreach (Vector3 q in ring)
            {
                Vector3 p = new Vector3(q.x, y, q.z);
                verts.Add(p); normals.Add(n); uvs.Add(Uv(p, n));
            }
            int cnt = ring.Count;
            for (int i = 0; i < cnt; i++)
            {
                int a = first + i, c2 = first + (i + 1) % cnt;
                bool ok = Vector3.Dot(Vector3.Cross(verts[a] - verts[mid], verts[c2] - verts[mid]), n) > 0f;
                if (ok) { tris.Add(mid); tris.Add(a); tris.Add(c2); }
                else { tris.Add(mid); tris.Add(c2); tris.Add(a); }
            }
        }

        if (verts.Count == 0) return null;
        var mesh = new Mesh { name = name };
        if (verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(verts);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.subMeshCount = 1 + (trisGlass.Count > 0 ? 1 : 0) + (trisDark.Count > 0 ? 1 : 0);
        mesh.SetTriangles(tris, 0);
        int sub = 1;
        if (trisGlass.Count > 0) { glassSub = sub; mesh.SetTriangles(trisGlass, sub++); }
        if (trisDark.Count > 0) { darkSub = sub; mesh.SetTriangles(trisDark, sub++); }
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        return mesh;
    }
}
