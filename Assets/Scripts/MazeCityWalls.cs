using System.Collections.Generic;
using UnityEngine;

// Building shells for MazeCityGenerator.
//   - exposed vertical corners are rounded, shared corners meet flush;
//   - shallow relief in the mesh fades to the reference plane at openings, footings, eaves and corners;
//   - windows and doors are set INTO the wall: MazeCityDecor.cs asks for a hole for each of them (AddWallOpening) and, when the
//     decor is done, every building that got holes gets its wall mesh made again with them (ApplyWallOpenings). A hole has a
//     straight or arched reveal and a back panel, so nothing can be seen through it: navy glass behind a
//     window, dark wood behind a door. Far away, where the window and door models are switched off (Decor Cull Distance), these
//     panels are what is seen of them.
// The collider is still the plain box.
public partial class MazeCityGenerator
{
    [Header("Walls (not perfect boxes)")]
    [Tooltip("Radius of exposed building corners in metres. Shared corners stay square. Set to 0 for sharp corners everywhere.")]
    [Range(0f, 0.12f)] public float wallCornerRadius = 0.04f;
    [Tooltip("How uneven the walls look in grazing light (millimetre-scale relief between openings). 0 = perfectly flat.")]
    [Range(0f, 2f)] public float wallWaviness = 1f;
    [Tooltip("Windows and doors sit in holes in the wall (with a reveal and a sill) instead of standing on it. Off = on the wall as before.")]
    public bool wallRecesses = true;
    [Tooltip("How deep a window sits behind the face of the wall (metres). Old stone and brick houses: 0.15 to 0.25.")]
    [Range(0.05f, 0.35f)] public float windowRevealDepth = 0.18f;
    [Tooltip("How deep a door sits behind the face of the wall (metres).")]
    [Range(0.05f, 0.45f)] public float doorRevealDepth = 0.26f;

    const float WallCell = 0.76f;         // size of the grid the wall shading is bent on (metres)
    const int WallCornerSegments = 6;    // segments of one rounded corner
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
        public float fanlight, archRise;
        public bool glazed;
        public bool floor;       // the hole reaches the ground (a door): no sill face at the bottom
    }

    // A building box made by CreateBuildingShell, kept so it can be made again with its holes
    sealed class ShellInfo
    {
        public GameObject go;
        public Material lining;
        public Vector3 center, size;
        public float metres;
        public WallWrap wrap;
        public readonly WallChart[] charts = new WallChart[4];
    }

    readonly Dictionary<int, List<WallOpening>> wallOpenings = new Dictionary<int, List<WallOpening>>();
    readonly Dictionary<int, ShellInfo> wallShells = new Dictionary<int, ShellInfo>();
    int wallOpeningCount;

    // Corners run counterclockwise from (+X,+Z). A party wall can end
    // partway along a neighbour, so test each corner independently.
    static int JoinedCorners(List<Lot> lots, int index)
    {
        Lot a = lots[index];
        int mask = 0;
        const float tolerance = 0.05f; // same contact tolerance as CollectDecorSegs
        for (int i = 0; i < lots.Count && mask != 15; i++)
        {
            if (i == index) continue;
            Lot b = lots[i];
            if (a.xa > b.xb + tolerance || a.xb < b.xa - tolerance ||
                a.za > b.zb + tolerance || a.zb < b.za - tolerance) continue;
            bool left = a.xa >= b.xa - tolerance, right = a.xb <= b.xb + tolerance;
            bool back = a.za >= b.za - tolerance, front = a.zb <= b.zb + tolerance;
            if (right && front) mask |= 1;
            if (left && front) mask |= 2;
            if (left && back) mask |= 4;
            if (right && back) mask |= 8;
        }
        return mask;
    }

    // Unroll from the rear tangent of the right wall. A square corner
    // consumes two straight extensions instead of a quarter circumference.
    readonly struct WallWrap
    {
        public readonly float radius;
        readonly int joined;
        readonly float hx, hz, scale, phase, metres;
        readonly float front, left, back;

        public bool Round(int corner) => radius > 0f && (joined & (1 << corner)) == 0;

        public WallWrap(float width, float depth, float radius, float repeat, Material material, Vector3 centre, int joined = 0)
        {
            this.joined = joined;
            this.radius = radius;
            hx = width * 0.5f - radius;
            hz = depth * 0.5f - radius;
            float Turn(int i) => radius * ((joined & (1 << i)) == 0 ? Mathf.PI * 0.5f : 2f);
            front = 2f * hz + Turn(0);
            left = front + 2f * hx + Turn(1);
            back = left + 2f * hz + Turn(2);
            float perimeter = back + 2f * hx + Turn(3);
            metres = Mathf.Max(0.01f, repeat);
            float tiles = material != null && material.HasProperty("_BaseMap")
                ? Mathf.Abs(material.GetTextureScale("_BaseMap").x) : 1f;
            float count = perimeter * tiles / metres;
            scale = count >= 4f ? Mathf.Round(count) / (perimeter * tiles) : 1f / metres;
            phase = Mathf.Repeat(centre.x * 0.317f + centre.z * 0.613f, 1f);
        }

        public Vector2 Face(float u, float y, Vector3 normal)
        {
            float path;
            if (normal.x > 0.5f) path = hz + u;
            else if (normal.z > 0.5f) path = front + hx - u;
            else if (normal.x < -0.5f) path = left + hz - u;
            else path = back + hx + u;
            return new Vector2(phase + path * scale, y / metres);
        }

        public Vector2 Corner(int side, float angle, float y)
        {
            float start = side == 0 ? 2f * hz : side == 1 ? front + 2f * hx :
                          side == 2 ? left + 2f * hz : back + 2f * hx;
            float path = start + (angle - side * (0.5f * Mathf.PI)) * radius;
            return new Vector2(phase + path * scale, y / metres);
        }
    }

    float ShellRadius(float width, float depth)
    {
        float radius = Mathf.Min(wallCornerRadius, 0.2f * Mathf.Min(width, depth));
        return radius < 0.002f ? 0f : radius;
    }

    static float WallBump(float a, float y, float k)
    {
        return 0.03f * (Mathf.PerlinNoise(a / 3.5f + k, y / 3.5f + 17.3f) - 0.5f)
             + 0.009f * (Mathf.PerlinNoise(a / 1.4f + 41.7f + k, y / 1.4f + 5.1f) - 0.5f);
    }

    // A building: like CreateBox (same size, same UVs, one material, a box collider), but with rounded vertical corners and
    // softly uneven shading on the walls. Falls back to CreateBox when the textures are not tiled (shell = false then).
    GameObject CreateBuildingShell(string name, Transform parent, Vector3 center, Vector3 size, Material mat, float metresPerRepeat, WallWrap wrap, out bool shell)
    {
        shell = false;
        if (!tileTextures || metresPerRepeat <= 0f || size.x <= 0.05f || size.y <= 0.05f || size.z <= 0.05f)
            return CreateBox(name, parent, center, size, mat, metresPerRepeat);
        int glassSub, darkSub;
        Mesh mesh = BuildShellMesh(name, center, size, metresPerRepeat, wrap, null, out glassSub, out darkSub);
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
    void KeepShell(int lot, GameObject go, Vector3 center, Vector3 size, float metres, WallWrap wrap)
    {
        var info = new ShellInfo { wrap = wrap };
        info.go = go;
        info.center = center;
        info.size = size;
        info.metres = metres;
        wallShells[lot] = info;
    }

    // A hole for a window or a door in a free wall of building lot (generator space). False when it does not fit (too close to
    // the end of the wall, too deep for the building, or too close to another hole): then the piece stands on the wall as before.
    bool AddWallOpening(int lot, DecorSeg s, float u0, float u1, float y0, float y1, float depth, bool floor, float fanlight = 0f, bool glazed = false, float archRise = 0f)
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
        w.fanlight = fanlight;
        w.glazed = glazed;
        w.archRise = Mathf.Min((u1 - u0) * 0.5f, fanlight > 0f ? fanlight - 0.02f : archRise);
        float jamb = floor ? 0.21f : 0.09f;
        WallContact(lot, s.normal, u0 - jamb, u1 + jamb, y0 - 0.065f, y1 + 0.13f,
            floor ? 0.33f : 0.23f, floor ? 0.18f : 0.48f, 0.22f, floor ? 0.42f : 0.36f,
            w.archRise, jamb);
        if (!floor)
            WallContact(lot, s.normal, u0 - 0.11f, u1 + 0.11f, y0 - 0.10f, y0,
                0.19f, 0.42f, 0.09f, 0.59f);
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
            Mesh mesh = BuildShellMesh(sh.go.name, sh.center, sh.size, sh.metres, sh.wrap, kv.Value, out glassSub, out darkSub, sh.lining != null, sh.charts);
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
                if (sh.lining != null) mats[mats.Length - 1] = sh.lining;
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
        if (holeDarkMat == null) holeDarkMat = FFallback(new Color(0.36f, 0.23f, 0.14f), 0.25f, 0f);
        return holeDarkMat;
    }

    // The mesh of a building box (local to its centre): four walls on a grid, exposed corner arcs, top and bottom, and the
    // holes with their reveals. ops = the holes (generator space), or null. The panels at the back of the holes are sub-meshes
    // of their own: glassSub (behind windows) and darkSub (behind doors), -1 when there are none.
    Mesh BuildShellMesh(string name, Vector3 center, Vector3 size, float metresPerRepeat, WallWrap wrap, List<WallOpening> ops, out int glassSub, out int darkSub, bool lined = false, WallChart[] charts = null)
    {
        glassSub = -1;
        darkSub = -1;
        float r = wrap.radius;
        Vector3 hs = size * 0.5f;

        var verts = new List<Vector3>(2048);
        var normals = new List<Vector3>(2048);
        var uvs = new List<Vector2>(2048);
        // UV4 ties rain runoff and contacts to the measured opening.
        var wear = new List<Vector4>(2048);
        void Wear(Vector4 data)
        {
            while (wear.Count < verts.Count - 1) wear.Add(Vector4.zero);
            wear.Add(data);
        }
        var tris = new List<int>(6144);
        var trisGlass = new List<int>(64);
        var trisDark = new List<int>(32);
        var returns = lined ? new List<int>() : tris;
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
            // Keep the soft contact bands narrow, independent of the distance
            // from the jamb or sill to the next regular grid line.
            void Support(float at)
            {
                if (at <= lo || at >= hi) return;
                for (int i = 0; i < l.Count; i++)
                    if (Mathf.Abs(at - l[i]) < 0.075f) return;
                l.Add(at);
            }
            foreach (WallOpening h in holes)
            {
                Support((alongU ? h.u0 : h.y0) - 0.29f);
                Support((alongU ? h.u1 : h.y1) + 0.32f);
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

            WallChart chart = charts?[WallSide(n)];
            List<float> us = Lines(ua, ub, holes, true);
            List<float> ys = Lines(-hs.y, hs.y, holes, false);
            int row = us.Count;
            int start = verts.Count;
            for (int j = 0; j < ys.Count; j++)
                for (int i = 0; i < us.Count; i++)
                {
                    Vector3 p = P(us[i], ys[j], 0f);
                    Vector3 pw = center + p;
                    // Keep the perimeter and each reveal watertight. Easing the
                    // relief also avoids sharp bends at closely spaced grid lines.
                    float gap = Mathf.Min(Mathf.Min(us[i] - ua, ub - us[i]), hs.y - Mathf.Abs(ys[j]));
                    float runoff = 0f;
                    foreach (WallOpening hole in holes)
                    {
                        float du = Mathf.Max(hole.u0 - us[i], us[i] - hole.u1);
                        float dy = Mathf.Max(hole.y0 - ys[j], ys[j] - hole.y1);
                        float edge = Mathf.Max(du, dy);
                        gap = Mathf.Min(gap, edge);
                        float below = hole.y0 - ys[j];
                        if (below >= 0f && below < 1.65f && !hole.floor)
                        {
                            float side = Mathf.Min(Mathf.Abs(us[i] - hole.u0), Mathf.Abs(us[i] - hole.u1));
                            runoff = Mathf.Max(runoff, Mathf.Clamp01(1f - side * 4f) * (1f - below / 1.65f));
                        }
                    }
                    float fade = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(gap / 0.42f));
                    float relief = WallBump(us[i] + off, pw.y, key) * wallWaviness;
                    verts.Add(p + n * (fade * Mathf.Clamp(relief, -0.009f, 0.006f)));
                    normals.Add(n);
                    uvs.Add(wrap.Face(us[i], pw.y, n));
                    if (chart != null) Wear(chart.Wear(pw, 0f, runoff));
                }

            // Central differences on the displaced grid, accounting for irregular
            // spacing next to jambs. Keep the outer corner normals pinned.
            for (int j = 1; j + 1 < ys.Count; j++)
                for (int i = 1; i + 1 < row; i++)
                {
                    int v = start + j * row + i;
                    float du = Vector3.Dot(verts[v + 1] - verts[v - 1], n) / (us[i + 1] - us[i - 1]);
                    float dy = Vector3.Dot(verts[v + row] - verts[v - row], n) / (ys[j + 1] - ys[j - 1]);
                    normals[v] = (n - du * t - dy * Vector3.up).normalized;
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

            // Line the openings and close them with a panel behind the model.
            foreach (WallOpening h in holes)
            {
                float d = h.depth, back = h.depth + 0.012f;
                // The bevel and the entire return are one surface, with no overlapping liner.
                quadTris = returns;
                // The curved soffit meets both jambs at the spring. A bevel
                // across the rectangular cut would poke through at the crown.
                float rise = Mathf.Max(0f, h.archRise);
                float spring = h.y1 - rise;
                float lip = rise > 0f ? 0f : Mathf.Min(0.008f, d * 0.18f);
                float bottom = h.floor ? 0f : lip;
                void Return(bool vertical, bool low)
                {
                    float sign = low ? 1f : -1f;
                    Vector3 inward = sign * (vertical ? t : Vector3.up);
                    float edge = vertical ? (low ? h.u0 : h.u1) : (low ? h.y0 : h.y1);

                    void Band(float from, float to, bool bevel)
                    {
                        Vector3 facing = bevel ? (n + inward).normalized : inward;
                        int first = verts.Count;
                        void Vertex(bool far, float depth)
                        {
                            float inset = Mathf.Min(depth, lip);
                            float u = vertical ? edge + sign * inset : (far ? h.u1 - inset : h.u0 + inset);
                            float y = vertical ? (far ? spring - inset : h.y0 + Mathf.Min(bottom, inset)) : edge + sign * inset;
                            verts.Add(P(u, y, depth));
                            normals.Add(facing);
                            Wear(new Vector4(1f + depth / back, 0f, 0f, -1f));
                            float unfolded = depth + 0.41421356f * inset;
                            uvs.Add(lined ? new Vector2(vertical ? edge + sign * unfolded : u,
                                center.y + (vertical ? y : edge + sign * unfolded)) : wrap.Face(vertical ? edge + sign * unfolded : u,
                                center.y + (vertical ? y : edge + sign * unfolded), n));
                        }
                        Vertex(false, from);
                        Vertex(true, from);
                        Vertex(true, to);
                        Vertex(false, to);
                        Quad(first, first + 1, first + 2, first + 3, facing);
                    }
                    if (lip > 0f) Band(0f, lip, true);
                    Band(lip, back, false);
                }
                Return(true, true);
                Return(true, false);
                if (rise <= 0f) Return(false, false);
                else
                {
                    // The shell owns the entire recess, including the masonry
                    // above the curve. It stays closed when detail is culled.
                    int steps = h.fanlight > 0f ? PortalArchSteps : WindowArchSteps;
                    Vector2[] arch = FArchPoints(h.u0, h.u1, spring, rise, steps, out var cen);
                    float length = 0f;
                    int first = verts.Count;
                    for (int i = 0; i <= steps; i++)
                    {
                        Vector2 p = arch[i], radial = (p - cen).normalized;
                        Vector3 inward = -t * radial.x - Vector3.up * radial.y;
                        if (i > 0) length += Vector2.Distance(p, arch[i - 1]);
                        for (int j = 0; j < 2; j++)
                        {
                            float depth = j * back;
                            verts.Add(P(p.x, p.y, depth));
                            normals.Add(inward);
                            uvs.Add(new Vector2(length, -depth) / (lined ? 1f : metresPerRepeat));
                            Wear(new Vector4(1f + j, 0f, 0f, -1f));
                        }
                        int k = first + i * 2;
                        if (i > 0) Quad(k - 2, k, k + 1, k - 1, inward);
                    }
                    // Share the edge positions with the soffit, with flat
                    // wall normals, continuous brick UVs and contact shading.
                    int WallPoint(float u, float y)
                    {
                        Vector3 p = P(u, y, 0f);
                        verts.Add(p);
                        normals.Add(n);
                        uvs.Add(wrap.Face(u, center.y + y, n));
                        if (chart != null) Wear(chart.Wear(center + p));
                        return verts.Count - 1;
                    }
                    int left = WallPoint(h.u0, h.y1), right = WallPoint(h.u1, h.y1);
                    int prev = WallPoint(arch[0].x, arch[0].y);
                    bool flip = Vector3.Dot(Vector3.Cross(t, Vector3.up), n) < 0f;
                    for (int i = 1; i <= steps; i++)
                    {
                        int next = WallPoint(arch[i].x, arch[i].y);
                        tris.Add(i <= steps / 2 ? left : right);
                        tris.Add(flip ? next : prev);
                        tris.Add(flip ? prev : next);
                        prev = next;
                    }
                }
                if (!h.floor) Return(false, true);
                quadTris = h.floor ? trisDark : trisGlass;
                // The distant door is part of the existing wall mesh. Keep
                // everything behind the scan and share the wood and glass slots.
                void Panel(float l, float r, float lower, float upper, float depth)
                {
                    Flat(P(l,lower,depth), P(r,lower,depth), P(r,upper,depth), P(l,upper,depth), n);
                }
                float head = h.y1 - h.fanlight;
                if (!h.floor || head - h.y0 < 1f || h.u1 - h.u0 < 0.55f)
                    Panel(h.u0 - 0.02f, h.u1 + 0.02f, h.y0, h.y1 + 0.02f, back);
                else
                {
                    if (h.fanlight > 0f) Panel(h.u0, h.u1, head, h.y1, back);
                    int leaves = h.u1 - h.u0 > 1.15f ? 2 : 1;
                    float width = (h.u1 - h.u0) / leaves;
                    float split = Mathf.Lerp(h.y0, head, 0.39f);
                    for (int leaf = 0; leaf < leaves; leaf++)
                    {
                        float l = h.u0 + leaf * width, r = l + width;
                        void Field(float bottomY, float topY, bool glass)
                        {
                            float a = l + 0.095f, b = r - 0.095f;
                            float low = bottomY + 0.085f, high = topY - 0.085f;
                            Panel(l,a,bottomY,topY,back);
                            Panel(b,r,bottomY,topY,back);
                            Panel(a,b,bottomY,low,back);
                            Panel(a,b,high,topY,back);
                            const float bevel = 0.032f;
                            float deep = back + 0.026f;
                            Vector3 A = P(a,low,back), B = P(b,low,back), C = P(b,high,back), D = P(a,high,back);
                            a += bevel; b -= bevel; low += bevel; high -= bevel;
                            Vector3 E = P(a,low,deep), F = P(b,low,deep), G = P(b,high,deep), H = P(a,high,deep);
                            Flat(A,B,F,E,(n + Vector3.up).normalized);
                            Flat(B,C,G,F,(n - t).normalized);
                            Flat(C,D,H,G,(n - Vector3.up).normalized);
                            Flat(D,A,E,H,(n + t).normalized);
                            if (glass) quadTris = trisGlass;
                            Panel(a,b,low,high,deep);
                            quadTris = trisDark;
                        }
                        Field(h.y0, split, false);
                        Field(split, head, h.glazed);
                    }
                }
                quadTris = tris;
            }
        }

        // Quarter circle about the local vertical axis through cc.
        void Corner(int side, Vector3 cc)
        {
            float a0 = side * (0.5f * Mathf.PI), a1 = (side + 1) * (0.5f * Mathf.PI);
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
                    uvs.Add(wrap.Corner(side, ang, center.y + y));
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
        // Extend just the two faces at each shared corner. Their normals
        // stay flat all the way across the join between adjacent houses.
        float X(int c) => wrap.Round(c) ? ix : hs.x;
        float Z(int c) => wrap.Round(c) ? iz : hs.z;
        Wall(true, hs.z, Vector3.forward, -X(1), X(0), 0.37f * (center.z + hs.z));
        Wall(true, -hs.z, Vector3.back, -X(2), X(3), 0.37f * (center.z - hs.z) + 3.1f);
        Wall(false, hs.x, Vector3.right, -Z(3), Z(0), 0.37f * (center.x + hs.x) + 7.7f);
        Wall(false, -hs.x, Vector3.left, -Z(2), Z(1), 0.37f * (center.x - hs.x) + 11.3f);

        // Use the same perimeter for the sides and both caps.
        var ring = new List<Vector3>(4 * (WallCornerSegments + 1));
        for (int c = 0; c < 4; c++)
        {
            float sx = c == 0 || c == 3 ? 1f : -1f, sz = c < 2 ? 1f : -1f;
            if (!wrap.Round(c))
            {
                ring.Add(new Vector3(sx * hs.x, 0f, sz * hs.z));
                continue;
            }
            Vector3 cc = new Vector3(sx * ix, 0f, sz * iz);
            Corner(c, cc);
            for (int i = 0; i <= WallCornerSegments; i++)
            {
                float ang = 0.5f * Mathf.PI * (c + i / (float)WallCornerSegments);
                ring.Add(cc + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * r);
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
        while (wear.Count < verts.Count) wear.Add(Vector4.zero);
        var mesh = new Mesh { name = name };
        if (verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(verts);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetUVs(3, wear);
        mesh.subMeshCount = 1 + (trisGlass.Count > 0 ? 1 : 0) + (trisDark.Count > 0 ? 1 : 0) + (lined ? 1 : 0);
        mesh.SetTriangles(tris, 0);
        int sub = 1;
        if (trisGlass.Count > 0) { glassSub = sub; mesh.SetTriangles(trisGlass, sub++); }
        if (trisDark.Count > 0) { darkSub = sub; mesh.SetTriangles(trisDark, sub++); }
        if (lined) mesh.SetTriangles(returns, sub);
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        return mesh;
    }
}
