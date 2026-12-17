using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

// Windows and doors on the plain building boxes (a test of the realistic props).
// This is another part of MazeCityGenerator (partial class). It runs at the end of BuildBuildings and puts models on the
// walls of every building:
//   - only on walls that are free: a wall that touches the next building (a party wall) stays blank, and so does the
//     outside of the city;
//   - windows sit in rows, one above the other on every storey, in bays of 2.3-3.2 m (every building has its own bay width and
//     its own main window). Narrow windows are often put in pairs. A few bays stay blank on purpose;
//   - every building gets exactly ONE door: on its longest street wall, or on its longest courtyard wall if it has no street
//     wall. Some buildings have arched windows on the ground floor;
//   - nothing has a collider, nothing casts a shadow (the wall behind it already does), and buildings further away than
//     Decor Cull Distance are switched off, so the city stays light.
// Around the windows and doors the facade details are made (stone base, cornices, sills and lintels, balconies, bay windows,
// shopfronts, downspouts, dormers): MazeCityFacades.cs, MazeCityFacadePlan.cs and MazeCityFacadeRoof.cs, called from DecorLot.
// They are part of the Decor group of the building and go off with it (Facade Details Enabled switches them off).
// The models are the ones in Assets/Pruned Assets/Usable props. In the Editor they are found automatically, and
// Assets/Editor/MazeDecorSetup.cs makes their materials (Tools > Set Up City Decor, it also runs by itself).
// For a build, fill in Decor Windows and Decor Doors on the generator.
// Which way a model faces is worked out from its mesh. If windows look inside out, tick Decor Flip Fronts.
// How a model is held against the wall (the leaf plane just in front of it, deep frames squeezed) is in MazeDecorMount below.

/// <summary>The default decor models, shared by the generator and the editor setup (no editor code in here).</summary>
public static class MazeDecorDefaults
{
    public const string Folder = "Assets/Pruned Assets/Usable props";
    public const string MaterialFolder = "Assets/Materials/Decor";

    public struct Entry
    {
        public string file;         // file name without .fbx; the textures are named after it
        public float weight;        // relative chance
        public float smoothness;    // surface smoothness of the material (0-1)

        public Entry(string file, float weight, float smoothness)
        {
            this.file = file;
            this.weight = weight;
            this.smoothness = smoothness;
        }
    }

    const string W = "Urban_Miscellaneous_Window_";

    public static readonly Entry[] Windows =
    {
        new Entry(W + "Interior_Mixed_Weathered_03_xivpbgidw_Mid", 1.0f, 0.35f),
        new Entry(W + "Interior_Mixed_Weathered_06_xivpdj2dw_Mid", 1.0f, 0.35f),
        new Entry(W + "Interior_Mixed_Weathered_07_xivpeiadw_Mid", 0.8f, 0.35f),
        new Entry(W + "Interior_Mixed_Weathered_04_xivpcetdw_Mid", 0.8f, 0.35f),
        new Entry(W + "Interior_Mixed_Weathered_02_xivofbhdw_Mid", 0.6f, 0.35f),
        new Entry(W + "Interior_Mixed_Weathered_05_xivpdbqdw_Mid", 0.5f, 0.35f),
        new Entry(W + "Arched_Mixed_Weathered_xivofg0dw_Mid", 0.5f, 0.35f),
        new Entry(W + "Double_Mixed_Modern_xivocjrdw_Mid", 0.3f, 0.45f),
    };

    // The four scanned door models. Three of them are wide (2.0, 2.55 and 2.7 m with their frames): they get a bay of their own
    // in the middle of a wall (see DecorLot). "tuere" is left out until it is replaced (add the new model here).
    public static readonly Entry[] Doors =
    {
        new Entry("Old_Wooden_Door_wbdjciudw_High", 1.0f, 0.2f),
        new Entry("Old_Wooden_Door_wbdjcihdw_High", 1.0f, 0.2f),
        new Entry("Modular_Wooden_Door_wcusci3dw_High", 1.0f, 0.2f),
        new Entry("Modular_Wooden_Door_ugywdfqdw_High", 1.0f, 0.2f),
    };
}

/// <summary>
/// Works out how a window or door model has to be held against a wall. Shared by the city (MazeCityDecor) and by the Material
/// Showcase scene, so both show the same thing.
/// The models are not made for a solid wall: the leaf (the door leaf or the window glass) often sits several centimetres, in
/// one door 28 cm, behind the frame, and the box around the model is much deeper than what you see. So the model is not held by
/// the back of its box. The leaf plane is found instead (the deepest big front-facing surface). The wall is put just behind the
/// deepest surface of the model that counts, at most 3 cm behind the leaf, so the leaf stands 0.4 to 3 cm in front of the wall and
/// nothing of the model is eaten by the wall. A frame that stands out more than 3.5 cm in front of the leaf is squeezed (only in
/// depth, so width and height stay as they are) to 3.5 cm. Holes in the model (open panes, broken wood) get a dark backing.
/// </summary>
public static class MazeDecorMount
{
    public const float Embed = 0.03f;       // mesh not readable: how far the back of the model sinks into the wall (metres)
    public const float MaxRecess = 0.035f;  // the frame may stand this far in front of the leaf, deeper frames are squeezed
    public const float MinProud = 0.004f;   // the leaf is never closer to the wall than this (no flickering)
    public const float MaxBack = 0.03f;     // the wall is put behind the deepest surface of the model, but at most this far behind the leaf
    const float LeafShare = 0.35f;          // the leaf is the deepest surface that has at least this share of the biggest one
    const float DeepShare = 0.004f;         // a surface counts as part of the model (not to be buried) from this share of all front-facing area
    const float FacingMin = 0.8f;           // a surface counts as facing the front when its normal is within about 37 degrees
    const float FrontShare = 0.04f;         // the front of the frame is where the first 4% of the front-facing surface is (not a handle)
    const float BinSize = 0.01f;

    public struct Result
    {
        public Bounds bounds;           // box around the whole model, in the space of the probe
        public Vector3 normalSum;       // sum of the triangle normals (their length is twice the area)
        public bool unreadable;         // a mesh could not be read: the front and the leaf are guesses
        public bool depthIsX;           // the depth of the model runs along x (otherwise along z)
        public float width, height, depth;
        public float sign;              // +1 / -1: the front is the + / - end of the depth axis
        public float certainty;         // 0..1, how sure the front is (closed models are 0)
        public Vector3 frontAxis;       // the direction the front faces
        public Vector3 attach;          // the middle of the leaf plane: this point of the model is put on the wall
        public Vector3 scale;           // scale of every copy (only the depth axis differs from 1)
        public float mountOut;          // how far the attach point stands in front of the wall (negative: sunk into it)
        public float leafFromBack;      // for the log
        public float recess;            // for the log: frame in front of the leaf before it was squeezed
        public bool leafFound;
    }

    /// <summary>Measures a model that stands at the origin, unrotated. flip = turn the front around.</summary>
    public static bool Measure(GameObject probe, bool flip, out Result r)
    {
        r = new Result();
        bool any = false, unreadable = false;
        var b = new Bounds();
        Vector3 nSum = Vector3.zero;
        float area = 0f;
        var cen = new List<Vector3>();
        var nor = new List<Vector3>();
        foreach (MeshFilter mf in probe.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = mf.sharedMesh;
            if (mesh == null) continue;
            Matrix4x4 m = mf.transform.localToWorldMatrix;
            Bounds mb = mesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = mb.center + new Vector3(
                    ((i & 1) == 0 ? -1f : 1f) * mb.extents.x,
                    ((i & 2) == 0 ? -1f : 1f) * mb.extents.y,
                    ((i & 4) == 0 ? -1f : 1f) * mb.extents.z);
                Vector3 w = m.MultiplyPoint3x4(corner);
                if (!any) { b = new Bounds(w, Vector3.zero); any = true; }
                else b.Encapsulate(w);
            }

            if (!mesh.isReadable) { unreadable = true; continue; }
            Vector3[] v = mesh.vertices;
            float mirror = m.determinant < 0f ? -1f : 1f;
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                int[] t = mesh.GetTriangles(sm);
                for (int k = 0; k + 2 < t.Length; k += 3)
                {
                    Vector3 q0 = m.MultiplyPoint3x4(v[t[k]]);
                    Vector3 q1 = m.MultiplyPoint3x4(v[t[k + 1]]);
                    Vector3 q2 = m.MultiplyPoint3x4(v[t[k + 2]]);
                    Vector3 n = Vector3.Cross(q1 - q0, q2 - q0) * mirror;   // Unity: the front of a triangle is where this points
                    nSum += n;
                    area += n.magnitude;
                    cen.Add((q0 + q1 + q2) / 3f);
                    nor.Add(n);
                }
            }
        }
        if (!any) return false;

        Vector3 size = b.size;
        bool depthIsX = size.x < size.z;                 // the thin horizontal direction is the depth
        // The front is the side most of the surface faces. For a closed model that is a coin toss: then use Flip Fronts.
        float along = depthIsX ? nSum.x : nSum.z;
        float sign = along >= 0f ? 1f : -1f;
        float certainty = area > 0f ? Mathf.Abs(along) / area : 0f;
        if (flip) sign = -sign;

        // u = depth measured towards the front
        float aMin = depthIsX ? b.min.x : b.min.z;
        float aMax = depthIsX ? b.max.x : b.max.z;
        float uMin = sign > 0f ? aMin : -aMax;
        float uMax = sign > 0f ? aMax : -aMin;

        float leafU = uMin;                  // without a surface to look at the leaf is taken to be the back of the model
        float recess = 0f, scaleDepth = 1f, mountOut = -Embed;
        bool found = false;
        if (!unreadable && cen.Count > 0)
        {
            int bins = Mathf.CeilToInt((uMax - uMin) / BinSize) + 2;
            var binArea = new float[bins];
            var binMoment = new float[bins];
            float total = 0f;
            for (int i = 0; i < cen.Count; i++)
            {
                Vector3 n = nor[i];
                float mag = n.magnitude;
                if (mag < 1e-9f) continue;
                float nu = sign * (depthIsX ? n.x : n.z) / mag;
                if (nu < FacingMin) continue;
                float u = sign * (depthIsX ? cen[i].x : cen[i].z);
                int k = Mathf.Clamp(Mathf.FloorToInt((u - uMin) / BinSize), 0, bins - 1);
                binArea[k] += mag;
                binMoment[k] += mag * u;
                total += mag;
            }
            if (total > 0.1f)
            {
                // the leaf: the deepest big front-facing surface (a deeper one is glass or a panel; the frame lies in front of it).
                // Taking the biggest surface instead would bury the leaf whenever the frame has the bigger face.
                float biggest = 0f;
                for (int k = 0; k < bins; k++)
                    if (binArea[k] > biggest) biggest = binArea[k];
                int best = 0;
                for (int k = 0; k < bins; k++)
                    if (binArea[k] >= LeafShare * biggest) { best = k; break; }
                float a3 = 0f, m3 = 0f;
                for (int k = Mathf.Max(0, best - 1); k <= Mathf.Min(bins - 1, best + 1); k++) { a3 += binArea[k]; m3 += binMoment[k]; }
                leafU = m3 / a3;

                // the front of the frame: where the first 4% of the front-facing surface is (a handle is too small to count)
                float cum = 0f, frontU = leafU;
                for (int k = bins - 1; k >= 0; k--)
                {
                    cum += binArea[k];
                    if (binArea[k] > 0f && cum >= FrontShare * total) { frontU = binMoment[k] / binArea[k]; break; }
                }
                recess = Mathf.Max(0f, frontU - leafU);
                if (recess > MaxRecess) scaleDepth = Mathf.Max(0.08f, MaxRecess / recess);
                // The wall goes just behind the deepest surface that counts (damage in a panel lies deeper than the leaf, and the
                // wall must not eat it), at most 3 cm behind the leaf; so the leaf stands that far in front of the wall, and
                // never closer than 4 mm. A model that reaches less far behind the leaf than that stands on the wall with its back.
                int deep = 0;
                for (int k = 0; k < bins; k++)
                    if (binArea[k] >= DeepShare * total) { deep = k; break; }
                float wallU = uMin + deep * BinSize - 0.002f;
                mountOut = Mathf.Clamp(Mathf.Max(0f, leafU - wallU) * scaleDepth, MinProud, MaxBack);
                found = true;
            }
        }

        Vector3 attach = b.center;
        if (depthIsX) attach.x = sign * leafU; else attach.z = sign * leafU;

        r.bounds = b;
        r.normalSum = nSum;
        r.unreadable = unreadable;
        r.depthIsX = depthIsX;
        r.width = depthIsX ? size.z : size.x;
        r.height = size.y;
        r.depth = depthIsX ? size.x : size.z;
        r.sign = sign;
        r.certainty = certainty;
        r.frontAxis = depthIsX ? new Vector3(sign, 0f, 0f) : new Vector3(0f, 0f, sign);
        r.attach = attach;
        r.scale = depthIsX ? new Vector3(scaleDepth, 1f, 1f) : new Vector3(1f, 1f, scaleDepth);
        r.mountOut = mountOut;
        r.leafFromBack = leafU - uMin;
        r.recess = recess;
        r.leafFound = found;
        return true;
    }

    sealed class OpacityMask
    {
        public Color32[] px;
        public int w, h;
    }

    /// <summary>
    /// The glass of a window is part of its mesh: a pane that the Opacity map of the model marks as see-through (black). With an
    /// opaque material that pane is a flat light sheet that looks like the wall. This moves the pane triangles into a submesh of
    /// their own and gives it the dark, smooth glass material (Assets/Materials/Decor/DecorGlass.mat, made by MazeDecorSetup).
    /// Editor only (the Opacity map is read from its file); a build keeps the plain pane. The mesh is copied, the model asset is
    /// not changed. The model must already have its material (the Opacity map is found through the base colour map).
    /// </summary>
    public static bool SplitGlass(GameObject model)
    {
#if UNITY_EDITOR
        Material glass = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(MazeDecorDefaults.MaterialFolder + "/DecorGlass.mat");
        if (glass == null) return false;
        var masks = new Dictionary<string, OpacityMask>();
        bool any = false;
        foreach (MeshFilter mf in model.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = mf.sharedMesh;
            MeshRenderer mr = mf.GetComponent<MeshRenderer>();
            if (mesh == null || mr == null || !mesh.isReadable) continue;
            Material[] mats = mr.sharedMaterials;
            if (mats.Length == 0 || mats[0] == null || !mats[0].HasProperty("_BaseMap")) continue;
            Texture baseTex = mats[0].GetTexture("_BaseMap");
            if (baseTex == null) continue;
            string basePath = UnityEditor.AssetDatabase.GetAssetPath(baseTex);
            if (string.IsNullOrEmpty(basePath) || basePath.IndexOf("_BaseColor", System.StringComparison.Ordinal) < 0) continue;
            string opacityPath = basePath.Replace("_BaseColor", "_Opacity");

            OpacityMask mask;
            if (!masks.TryGetValue(opacityPath, out mask))
            {
                mask = null;
                string full = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", opacityPath));
                if (System.IO.File.Exists(full))
                {
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                    if (tex.LoadImage(System.IO.File.ReadAllBytes(full)))
                    {
                        mask = new OpacityMask();
                        mask.px = tex.GetPixels32();
                        mask.w = tex.width;
                        mask.h = tex.height;
                    }
                    UnityEngine.Object.DestroyImmediate(tex);
                }
                masks[opacityPath] = mask;
            }
            if (mask == null) continue;

            Vector2[] uv = mesh.uv;
            if (uv == null || uv.Length != mesh.vertexCount) continue;
            int subs = mesh.subMeshCount;
            var body = new List<int>[subs];
            var glassTris = new List<int>();
            for (int sm = 0; sm < subs; sm++)
            {
                body[sm] = new List<int>();
                int[] t = mesh.GetTriangles(sm);
                for (int k = 0; k + 2 < t.Length; k += 3)
                {
                    Vector2 c = (uv[t[k]] + uv[t[k + 1]] + uv[t[k + 2]]) / 3f;
                    float fu = c.x - Mathf.Floor(c.x);
                    float fv = c.y - Mathf.Floor(c.y);
                    int ix = Mathf.Clamp((int)(fu * mask.w), 0, mask.w - 1);
                    int iy = Mathf.Clamp((int)(fv * mask.h), 0, mask.h - 1);
                    List<int> dst = mask.px[iy * mask.w + ix].r < 128 ? glassTris : body[sm];
                    dst.Add(t[k]);
                    dst.Add(t[k + 1]);
                    dst.Add(t[k + 2]);
                }
            }
            if (glassTris.Count == 0) continue;

            Mesh copy = UnityEngine.Object.Instantiate(mesh);
            copy.name = mesh.name + "_glass";
            copy.subMeshCount = subs + 1;
            for (int sm = 0; sm < subs; sm++) copy.SetTriangles(body[sm], sm);
            copy.SetTriangles(glassTris, subs);
            mf.sharedMesh = copy;

            var newMats = new Material[subs + 1];
            for (int i = 0; i < subs; i++) newMats[i] = i < mats.Length ? mats[i] : mats[0];
            newMats[subs] = glass;
            mr.sharedMaterials = newMats;
            any = true;
        }
        return any;
#else
        return false;
#endif
    }

    const float HoleCell = 0.01f;
    const int HoleMinCells = 3;             // small gaps along the edge of a pane count as holes too
    const int HoleMaxCells = 10000;
    const int HoleGrow = 3;                 // the backing runs this many cells (cm) under the wood around a hole

    /// <summary>
    /// The models are scans, and a scan has holes: the panes of a glazed door are open, a broken board has a gap. On a solid wall
    /// they show the grey wall. This looks at the model from the front, finds every closed hole (not the outline of the model)
    /// and puts a dark backing just behind the leaf: glass for the rectangular ones (panes), a matte dark for the ragged ones
    /// (broken wood). The backing is a child of the model, so it is scaled and placed with it. Editor only. Returns the number
    /// of quads made. The model must stand unrotated at the origin, as it did for Measure.
    /// </summary>
    public static int FillHoles(GameObject model, Result r)
    {
#if UNITY_EDITOR
        Material glass = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(MazeDecorDefaults.MaterialFolder + "/DecorGlass.mat");
        Material dark = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(MazeDecorDefaults.MaterialFolder + "/DecorDark.mat");
        if (glass == null || dark == null || r.unreadable) return 0;

        bool depthIsX = r.depthIsX;
        float wMin = depthIsX ? r.bounds.min.z : r.bounds.min.x;
        float yMin = r.bounds.min.y;
        int gw = Mathf.Clamp(Mathf.CeilToInt(r.width / HoleCell) + 1, 1, 600);
        int gh = Mathf.Clamp(Mathf.CeilToInt(r.height / HoleCell) + 1, 1, 800);

        // 1. which cells of the front view have some surface in them
        var covered = new bool[gw * gh];
        foreach (MeshFilter mf in model.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = mf.sharedMesh;
            if (mesh == null || !mesh.isReadable || mf.name == "DecorHoles") continue;
            Matrix4x4 m = mf.transform.localToWorldMatrix;
            Vector3[] v = mesh.vertices;
            var q = new Vector2[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                Vector3 w = m.MultiplyPoint3x4(v[i]);
                q[i] = new Vector2(((depthIsX ? w.z : w.x) - wMin) / HoleCell, (w.y - yMin) / HoleCell);
            }
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                int[] t = mesh.GetTriangles(sm);
                for (int k = 0; k + 2 < t.Length; k += 3)
                    MarkTriangle(covered, gw, gh, q[t[k]], q[t[k + 1]], q[t[k + 2]]);
            }
        }

        // 2. the empty cells that connect to the edge are the outside; the other empty cells are holes
        var outside = new bool[gw * gh];
        var stack = new Stack<int>();
        for (int x = 0; x < gw; x++)
        {
            PushEmpty(covered, outside, stack, x);
            PushEmpty(covered, outside, stack, (gh - 1) * gw + x);
        }
        for (int y = 0; y < gh; y++)
        {
            PushEmpty(covered, outside, stack, y * gw);
            PushEmpty(covered, outside, stack, y * gw + gw - 1);
        }
        while (stack.Count > 0)
        {
            int c = stack.Pop();
            int cx = c % gw, cy = c / gw;
            if (cx > 0) PushEmpty(covered, outside, stack, c - 1);
            if (cx < gw - 1) PushEmpty(covered, outside, stack, c + 1);
            if (cy > 0) PushEmpty(covered, outside, stack, c - gw);
            if (cy < gh - 1) PushEmpty(covered, outside, stack, c + gw);
        }

        // 3. group the holes, keep the ones of a sensible size
        var comp = new int[gw * gh];
        var count = new List<int>();
        var minX = new List<int>();
        var maxX = new List<int>();
        var minY = new List<int>();
        var maxY = new List<int>();
        count.Add(0); minX.Add(0); maxX.Add(0); minY.Add(0); maxY.Add(0);
        for (int start = 0; start < comp.Length; start++)
        {
            if (covered[start] || outside[start] || comp[start] != 0) continue;
            int id = count.Count;
            count.Add(0); minX.Add(gw); maxX.Add(0); minY.Add(gh); maxY.Add(0);
            comp[start] = id;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int c = stack.Pop();
                int cx = c % gw, cy = c / gw;
                count[id]++;
                if (cx < minX[id]) minX[id] = cx;
                if (cx > maxX[id]) maxX[id] = cx;
                if (cy < minY[id]) minY[id] = cy;
                if (cy > maxY[id]) maxY[id] = cy;
                if (cx > 0 && !covered[c - 1] && !outside[c - 1] && comp[c - 1] == 0) { comp[c - 1] = id; stack.Push(c - 1); }
                if (cx < gw - 1 && !covered[c + 1] && !outside[c + 1] && comp[c + 1] == 0) { comp[c + 1] = id; stack.Push(c + 1); }
                if (cy > 0 && !covered[c - gw] && !outside[c - gw] && comp[c - gw] == 0) { comp[c - gw] = id; stack.Push(c - gw); }
                if (cy < gh - 1 && !covered[c + gw] && !outside[c + gw] && comp[c + gw] == 0) { comp[c + gw] = id; stack.Push(c + gw); }
            }
        }
        int holes = count.Count;
        var accepted = new int[holes];   // 0 = ignore, 1 = ragged hole (dark), 2 = pane (glass)
        bool anyHole = false;
        for (int id = 1; id < holes; id++)
        {
            if (count[id] < HoleMinCells || count[id] > HoleMaxCells) continue;
            int bw = maxX[id] - minX[id] + 1, bh = maxY[id] - minY[id] + 1;
            bool pane = bw >= 8 && bh >= 8 && count[id] >= 0.8f * bw * bh;
            accepted[id] = pane ? 2 : 1;
            anyHole = true;
        }
        if (!anyHole) return 0;

        // 3b. the grid is coarse: a cell on the rim of a hole is half wood and half hole, and counts as wood, so the grey wall showed
        // through as a staircase. Grow every kept hole by HoleGrow cells under the wood around it (the backing lies behind the wood,
        // so it is not seen there), but never into a cell that touches the outside of the model, so the outline stays clean.
        var rim = new bool[gw * gh];
        for (int y = 0; y < gh; y++)
            for (int x = 0; x < gw; x++)
            {
                if (!covered[y * gw + x]) continue;
                for (int dy = -1; dy <= 1 && !rim[y * gw + x]; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= gw || ny >= gh || outside[ny * gw + nx]) { rim[y * gw + x] = true; break; }
                    }
            }
        var fill = (int[])comp.Clone();
        for (int pass = 0; pass < HoleGrow; pass++)
        {
            var next = (int[])fill.Clone();
            for (int y = 0; y < gh; y++)
                for (int x = 0; x < gw; x++)
                {
                    int c = y * gw + x;
                    if (!covered[c] || rim[c] || fill[c] != 0) continue;
                    int near = 0;
                    if (x > 0 && fill[c - 1] != 0) near = fill[c - 1];
                    else if (x < gw - 1 && fill[c + 1] != 0) near = fill[c + 1];
                    else if (y > 0 && fill[c - gw] != 0) near = fill[c - gw];
                    else if (y < gh - 1 && fill[c + gw] != 0) near = fill[c + gw];
                    if (near != 0 && accepted[near] != 0) next[c] = near;
                }
            fill = next;
        }

        // 4. one quad per row of every hole, just behind the leaf plane
        float depthScale = depthIsX ? r.scale.x : r.scale.z;
        // The backing lies just in front of the wall, so it is behind all the wood around the hole: where it runs under the wood it
        // cannot be seen, and the edge of the grid cannot show as steps.
        float behind = Mathf.Max(0f, r.mountOut - 0.0015f) / Mathf.Max(0.08f, depthScale);
        float paneAxis = (depthIsX ? r.attach.x : r.attach.z) - r.sign * behind;
        var verts = new List<Vector3>();
        var normals = new List<Vector3>();
        var glassTris = new List<int>();
        var darkTris = new List<int>();
        const float Grow = 0.002f;
        for (int y = 0; y < gh; y++)
        {
            int x = 0;
            while (x < gw)
            {
                int id = fill[y * gw + x];
                if (id == 0 || accepted[id] == 0) { x++; continue; }
                int x0 = x;
                while (x < gw && fill[y * gw + x] == id) x++;
                float wl = wMin + x0 * HoleCell - Grow;
                float wr = wMin + x * HoleCell + Grow;
                float yb = yMin + y * HoleCell - Grow;
                float yt = yMin + (y + 1) * HoleCell + Grow;
                int first = verts.Count;
                if (depthIsX)
                {
                    verts.Add(new Vector3(paneAxis, yb, wl));
                    verts.Add(new Vector3(paneAxis, yb, wr));
                    verts.Add(new Vector3(paneAxis, yt, wr));
                    verts.Add(new Vector3(paneAxis, yt, wl));
                }
                else
                {
                    verts.Add(new Vector3(wl, yb, paneAxis));
                    verts.Add(new Vector3(wr, yb, paneAxis));
                    verts.Add(new Vector3(wr, yt, paneAxis));
                    verts.Add(new Vector3(wl, yt, paneAxis));
                }
                for (int i = 0; i < 4; i++) normals.Add(r.frontAxis);
                List<int> dst = accepted[id] == 2 ? glassTris : darkTris;
                dst.Add(first); dst.Add(first + 1); dst.Add(first + 2);
                dst.Add(first); dst.Add(first + 2); dst.Add(first + 3);
            }
        }
        if (verts.Count == 0 || verts.Count > 60000) return 0;

        var holeMesh = new Mesh();
        holeMesh.name = "DecorHoles";
        holeMesh.SetVertices(verts);
        holeMesh.SetNormals(normals);
        holeMesh.subMeshCount = 2;
        holeMesh.SetTriangles(glassTris, 0);
        holeMesh.SetTriangles(darkTris, 1);
        holeMesh.RecalculateBounds();

        var go = new GameObject("DecorHoles");
        go.transform.SetParent(model.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = holeMesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterials = new Material[] { glass, dark };
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return verts.Count / 4;
#else
        return 0;
#endif
    }

    static void PushEmpty(bool[] covered, bool[] outside, Stack<int> stack, int i)
    {
        if (covered[i] || outside[i]) return;
        outside[i] = true;
        stack.Push(i);
    }

    static void MarkCell(bool[] covered, int gw, int gh, Vector2 p)
    {
        int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y);
        if (x >= 0 && x < gw && y >= 0 && y < gh) covered[y * gw + x] = true;
    }

    // Marks the cells whose middle lies inside the triangle (and the cells of its corners, so tiny triangles count too)
    const float FrameShare = 0.35f;   // a column (row) of the front view is part of the frame when this share of it is surface

    /// <summary>
    /// The frame of a model seen from the front (x = the width axis of the probe, y = height): a sill that sticks out at the
    /// sides, the brackets under it, a lintel beam that is wider than the door and a cornice on top are not part of it. A column
    /// belongs to the frame when much of it is surface or when it has surface at both its top and its bottom (the rails of an
    /// open sash); a row likewise with the left and right edge. archRise = how much higher the middle of the top is than its
    /// sides (an arched window). Without readable meshes it is the whole box.
    /// </summary>
    public static Rect FrameRect(GameObject probe, Result r, out float archRise)
    {
        archRise = 0f;
        bool depthIsX = r.depthIsX;
        float wMin = depthIsX ? r.bounds.min.z : r.bounds.min.x;
        float yMin = r.bounds.min.y;
        var full = new Rect(wMin, yMin, r.width, r.height);
        if (r.unreadable) return full;
        int gw = Mathf.Clamp(Mathf.CeilToInt(r.width / HoleCell) + 1, 1, 600);
        int gh = Mathf.Clamp(Mathf.CeilToInt(r.height / HoleCell) + 1, 1, 800);
        var covered = new bool[gw * gh];
        bool any = false;
        foreach (MeshFilter mf in probe.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = mf.sharedMesh;
            if (mesh == null || !mesh.isReadable || mf.name == "DecorHoles") continue;
            Matrix4x4 m = mf.transform.localToWorldMatrix;
            Vector3[] v = mesh.vertices;
            var q = new Vector2[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                Vector3 w = m.MultiplyPoint3x4(v[i]);
                q[i] = new Vector2(((depthIsX ? w.z : w.x) - wMin) / HoleCell, (w.y - yMin) / HoleCell);
            }
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                int[] t = mesh.GetTriangles(sm);
                for (int k = 0; k + 2 < t.Length; k += 3)
                    MarkTriangle(covered, gw, gh, q[t[k]], q[t[k + 1]], q[t[k + 2]]);
            }
            any = true;
        }
        if (!any) return full;

        int band = Mathf.Max(2, Mathf.RoundToInt(gh * 0.03f));
        int x0 = -1, x1 = -1;
        for (int x = 0; x < gw; x++)
        {
            int n = 0;
            bool low = false, high = false;
            for (int y = 0; y < gh; y++)
            {
                if (!covered[y * gw + x]) continue;
                n++;
                if (y < band) low = true;
                if (y >= gh - band) high = true;
            }
            if (n >= FrameShare * gh || (low && high)) { if (x0 < 0) x0 = x; x1 = x; }
        }
        if (x0 < 0) return full;

        int bandX = Mathf.Max(2, Mathf.RoundToInt((x1 - x0 + 1) * 0.03f));
        int cols = x1 - x0 + 1;
        int y0 = -1, y1 = -1;
        for (int y = 0; y < gh; y++)
        {
            int n = 0;
            bool left = false, right = false;
            for (int x = x0; x <= x1; x++)
            {
                if (!covered[y * gw + x]) continue;
                n++;
                if (x < x0 + bandX) left = true;
                if (x > x1 - bandX) right = true;
            }
            if (n >= FrameShare * cols || (left && right)) { if (y0 < 0) y0 = y; y1 = y; }
        }
        if (y0 < 0) return full;

        // how much higher the top is in the middle than at the sides (an arch)
        int top(int x)
        {
            for (int y = gh - 1; y >= 0; y--)
                if (covered[y * gw + x]) return y;
            return 0;
        }
        int xe = Mathf.Min(x1, x0 + bandX + 1), xm = (x0 + x1) / 2;
        archRise = Mathf.Max(0, top(xm) - top(xe)) * HoleCell;

        float fx0 = wMin + x0 * HoleCell, fx1 = Mathf.Min(wMin + (x1 + 1) * HoleCell, wMin + r.width);
        float fy0 = yMin + y0 * HoleCell, fy1 = Mathf.Min(yMin + (y1 + 1) * HoleCell, yMin + r.height);
        if (fx1 - fx0 < 0.3f * r.width || fy1 - fy0 < 0.3f * r.height) return full;   // something went wrong: the whole box
        return Rect.MinMaxRect(fx0, fy0, fx1, fy1);
    }

    static void MarkTriangle(bool[] covered, int gw, int gh, Vector2 a, Vector2 b, Vector2 c)
    {
        MarkCell(covered, gw, gh, a);
        MarkCell(covered, gw, gh, b);
        MarkCell(covered, gw, gh, c);
        float den = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y);
        if (Mathf.Abs(den) < 1e-9f) return;
        int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))));
        int x1 = Mathf.Min(gw - 1, Mathf.FloorToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
        int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))));
        int y1 = Mathf.Min(gh - 1, Mathf.FloorToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                float l1 = ((b.y - c.y) * (px - c.x) + (c.x - b.x) * (py - c.y)) / den;
                float l2 = ((c.y - a.y) * (px - c.x) + (a.x - c.x) * (py - c.y)) / den;
                float l3 = 1f - l1 - l2;
                if (l1 >= -0.001f && l2 >= -0.001f && l3 >= -0.001f) covered[y * gw + x] = true;
            }
    }
}

public partial class MazeCityGenerator
{
    // =====================================================================
    // Settings
    // =====================================================================

    /// <summary>One window or door model and how often it is used.</summary>
    [System.Serializable]
    public class DecorPiece
    {
        [Tooltip("Only a label (the file name by default).")]
        public string label;
        [Tooltip("The model (an FBX or a prefab). Its pivot does not matter, the size is measured.")]
        public GameObject model;
        [Tooltip("Replaces every material of the model. Empty = the materials the model comes with.")]
        public Material material;
        [Tooltip("Relative chance that this model is picked.")]
        public float weight = 1f;
        [Tooltip("Tick if this model turns out inside out (the side that should face the street faces the wall).")]
        public bool flipFront;

        // measured when the city is built
        [System.NonSerialized] public GameObject template;
        [System.NonSerialized] public Bounds bounds;
        [System.NonSerialized] public Vector3 attach;       // point of the model that is put on the wall (middle of the leaf plane)
        [System.NonSerialized] public Vector3 frontAxis;    // the side of the model that faces out
        [System.NonSerialized] public Vector3 scale;        // scale of the copies (only the depth is squeezed)
        [System.NonSerialized] public float mountOut;       // how far the attach point stands in front of the wall (metres)
        [System.NonSerialized] public float width, height, depth;
        [System.NonSerialized] public bool arched;
        [System.NonSerialized] public Rect frame;          // the frame seen from the front (width axis and height of the model)
        [System.NonSerialized] public float archRise;      // an arched frame: how much higher its middle is than its sides
        [System.NonSerialized] public bool depthIsX;       // the depth of the model runs along its x axis
    }

    [Header("Decor: windows and doors (only with Realistic Scale)")]
    [Tooltip("Windows and doors on the buildings. Off = plain boxes.")]
    public bool decorEnabled = true;
    [Tooltip("The window models. Empty = in the Editor the models of Assets/Pruned Assets/Usable props are used. Fill this in for a build.")]
    public DecorPiece[] decorWindows;
    [Tooltip("The door models. Empty = in the Editor the models of Assets/Pruned Assets/Usable props are used. Fill this in for a build.")]
    public DecorPiece[] decorDoors;
    [Tooltip("Share of the window places that are left blank. 0 = none: a Stockholm facade is a regular grid of windows (blank spots looked like missing windows).")]
    [Range(0f, 0.3f)] public float blankBayChance = 0f;
    [Tooltip("The window and door models of buildings further away from the player than this (metres) are switched off: they are the heavy part of the city (3,000 to 46,000 triangles each, and their shadows). The facade details stay, and the holes in the walls show navy glass and panelled doors in their place, so far houses keep their windows. Lower = faster. 0 = never switched off (slow).")]
    public float decorCullDistance = 25f;
    [Tooltip("The facade details (sills, surrounds, cornices, gutters, pipes, balconies; dormers at 1.5 times this) of buildings further away than this (metres) are switched off. In the maze you can hardly see that far, but Unity still draws them when they are hidden behind other houses. The windows in the walls stay. 0 = never switched off.")]
    public float facadeCullDistance = 60f;
    [Tooltip("The window and door models cast shadows (frames and reveals). Untick if the frame rate drops.")]
    public bool decorShadows = true;
    [Tooltip("Turns the front of every model around. Tick this if the windows and doors look inside out.")]
    public bool decorFlipFronts = false;
    [Tooltip("Windows and doors are scaled to the size they have on a Stockholm stone-city house (the models are a little small): windows to about Decor Window Height, entrance doors to about Decor Door Height, glazed balcony doors to the storey. On a narrow wall they are made a little smaller instead of being left out. Off = every model at its own size.")]
    public bool decorScaleToFit = true;
    [Tooltip("Height of an ordinary window in metres (Stockholm stone city: about 1.8 to 2.0 on a storey of 3.2 m). The arched ground floor windows and the glazed balcony doors are sized to their storey.")]
    [Range(1.2f, 2.4f)] public float decorWindowHeight = 1.8f;
    [Tooltip("Height of an ordinary entrance door in metres. Tall portal doors are scaled proportionally to the same target.")]
    [Range(2.0f, 3.2f)] public float decorDoorHeight = 2.6f;

    // =====================================================================
    // Implementation
    // =====================================================================

    const float DecorMargin = 0.7f;     // free wall at both ends of a stretch of wall (metres)
    const float DecorScaleMin = 0.85f;  // a window or door is made at most this much smaller to fit a wall
    const float DecorScaleMax = 1.5f;   // and at most this much bigger
    const float DecorMinWall = 2.5f;    // shorter stretches of wall get nothing

    struct DecorSeg
    {
        public Vector3 normal;   // which way the wall faces
        public bool xFace;       // true: the wall lies in the plane x = plane and runs along z; false: z = plane, along x
        public float plane, lo, hi;
        public bool court;       // looks onto a courtyard (otherwise onto a street)
    }

    [System.Serializable]
    struct DecorGroup
    {
        public Transform t;
        public Vector3 centre;
        public float radius;
    }

    sealed class DecorCtx
    {
        public List<DecorPiece> windows, doors;
        public DecorPiece arched;
        public System.Random r;
        public float y0;
        public Transform decorRoot;
        public int nWin, nDoor;
    }

    // Non-readonly so Unity restores the live group references on script reload.
    List<DecorGroup> decorGroups = new List<DecorGroup>();
    List<DecorGroup> facadeParts = new List<DecorGroup>();       // Facade_N meshes
    List<DecorGroup> facadeRoofParts = new List<DecorGroup>();   // FacadeRoof_N meshes (dormers), seen from further away
    readonly System.Text.StringBuilder decorLog = new System.Text.StringBuilder();
    float nextDecorCheck;
    bool decorChecked;

    void BuildDecor(List<Lot> lots, float y0)
    {
        decorChecked = false;
        decorGroups.Clear();
        facadeParts.Clear();
        facadeRoofParts.Clear();
        decorLog.Length = 0;
        if (!roofsEnabled) roofInfos.Clear();   // roofs of an earlier build are gone
        if (!decorEnabled || root == null) return;

        var decorRoot = new GameObject("Decor").transform;
        decorRoot.SetParent(root, false);
        var templates = new GameObject("DecorTemplates").transform;
        templates.SetParent(decorRoot, false);
        templates.gameObject.SetActive(false);   // the originals stay hidden, only the copies are seen

        var c = new DecorCtx();
        c.windows = PrepareDecorPieces(decorWindows, MazeDecorDefaults.Windows, templates);
        c.doors = PrepareDecorPieces(decorDoors, MazeDecorDefaults.Doors, templates);
        if (c.windows.Count == 0 && c.doors.Count == 0)
        {
            Debug.LogWarning("[MazeCity] decor: no window or door models found. In the Editor they come from " + MazeDecorDefaults.Folder +
                             "; for a build fill in Decor Windows and Decor Doors.");
            return;
        }
        foreach (DecorPiece p in c.windows)
            if (p.arched) { c.arched = p; break; }
        c.r = new System.Random(unchecked(seed * 15485863 + 4421));   // own random stream: the maze and the buildings do not change
        c.y0 = y0;
        c.decorRoot = decorRoot;
        if (facadeDetailsEnabled) BeginFacades();

        int decorErrors = 0;
        for (int i = 0; i < lots.Count; i++)
        {
            try { DecorLot(lots, i, c); }
            catch (System.Exception ex)
            {
                // one building that goes wrong must not stop the city: log it and go on with the next one
                decorErrors++;
                if (decorErrors <= 3) Debug.LogError("[MazeCity] decor of building " + (i + 1) + " failed: " + ex);
            }
        }
        if (decorErrors > 0) Debug.LogWarning("[MazeCity] decor failed on " + decorErrors + " buildings (the first errors are above)");

        if (facadeDetailsEnabled) LogFacades();
        string scaled = decorScaleToFit ? " (scaled to fit: windows about " + decorWindowHeight.ToString("0.0#", CultureInfo.InvariantCulture)
                        + " m high, entrance doors about " + decorDoorHeight.ToString("0.0#", CultureInfo.InvariantCulture) + " m, including portals)" : "";
        Debug.Log("[MazeCity] decor: " + c.nWin + " windows and " + c.nDoor + " doors on " + decorGroups.Count + " buildings" + scaled + "\n" + decorLog);

        // Initial cull runs after PlacePlayer, once the camera is at its spawn.
    }

    // The models, measured and ready to be copied. The list in the Inspector wins; if it is empty the Editor finds the defaults.
    List<DecorPiece> PrepareDecorPieces(DecorPiece[] given, MazeDecorDefaults.Entry[] defaults, Transform templates)
    {
        var list = new List<DecorPiece>();
        if (given != null && given.Length > 0)
        {
            foreach (DecorPiece g in given)
                if (g != null && g.model != null && g.weight > 0f) list.Add(g);
        }
#if UNITY_EDITOR
        else
        {
            foreach (MazeDecorDefaults.Entry e in defaults)
            {
                var model = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(MazeDecorDefaults.Folder + "/" + e.file + ".fbx");
                if (model == null) continue;
                var piece = new DecorPiece();
                piece.label = e.file;
                piece.model = model;
                piece.weight = e.weight;
                piece.material = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(MazeDecorDefaults.MaterialFolder + "/" + e.file + ".mat");
                list.Add(piece);
            }
        }
#endif
        var ok = new List<DecorPiece>();
        foreach (DecorPiece p in list)
            if (MeasureDecorPiece(p, templates)) ok.Add(p);
        return ok;
    }

#if UNITY_EDITOR
    // The tuere has no texture set of its own, only two FBX materials. As in the Material Showcase, "chromed" (handle and lock) gets
    // TuereMetal and everything else (the whole door leaf) gets TuereDoor, both in Assets/Materials/Decor.
    static void TuereMaterials(Renderer rend, string label)
    {
        if (rend == null || label == null || label.IndexOf("tuere", System.StringComparison.OrdinalIgnoreCase) < 0) return;
        Material door = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(MazeDecorDefaults.MaterialFolder + "/TuereDoor.mat");
        Material metal = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(MazeDecorDefaults.MaterialFolder + "/TuereMetal.mat");
        if (door == null && metal == null) return;
        Material[] cur = rend.sharedMaterials;
        var mats = new Material[Mathf.Max(1, cur.Length)];
        for (int i = 0; i < mats.Length; i++)
        {
            Material own = i < cur.Length ? cur[i] : null;
            bool chromed = own != null && own.name.ToLowerInvariant().Contains("chromed");
            Material m = chromed ? metal : door;
            mats[i] = m != null ? m : own;
        }
        rend.sharedMaterials = mats;
    }
#endif

    // Measures a model: its size, which side is the front and where to hold it (see MazeDecorMount). The model that was used
    // for measuring becomes the hidden original that all copies are made from (without colliders, with shadows, with the right
    // material).
    bool MeasureDecorPiece(DecorPiece p, Transform templates)
    {
        if (p == null || p.model == null) return false;
        if (string.IsNullOrEmpty(p.label)) p.label = p.model.name;

        GameObject probe = Instantiate(p.model);
        probe.name = "T_" + p.label;
        probe.transform.position = Vector3.zero;
        probe.transform.rotation = Quaternion.identity;

        MazeDecorMount.Result m;
        if (!MazeDecorMount.Measure(probe, p.flipFront != decorFlipFronts, out m))
        {
            DestroyImmediate(probe);
            decorLog.Append("  ").Append(p.label).Append(": no mesh, skipped\n");
            return false;
        }

        if (m.width < 0.2f || m.width > 6f || m.height < 0.2f || m.height > 8f)
        {
            DestroyImmediate(probe);
            decorLog.Append("  ").Append(p.label).Append(": size ").Append(m.width.ToString("0.00", CultureInfo.InvariantCulture)).Append(" x ")
                .Append(m.height.ToString("0.00", CultureInfo.InvariantCulture)).Append(" m looks wrong, skipped (check the import scale)\n");
            return false;
        }

        p.bounds = m.bounds;
        p.attach = m.attach;
        p.frontAxis = m.frontAxis;
        p.scale = m.scale;
        p.mountOut = m.mountOut;
        p.width = m.width;
        p.height = m.height;
        p.depth = m.depth;
        p.arched = p.label.IndexOf("Arched", System.StringComparison.OrdinalIgnoreCase) >= 0;

        foreach (Collider col in probe.GetComponentsInChildren<Collider>(true))
            DestroyImmediate(col);
        foreach (Renderer rend in probe.GetComponentsInChildren<Renderer>(true))
        {
            rend.shadowCastingMode = decorShadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            if (p.material == null)
            {
#if UNITY_EDITOR
                TuereMaterials(rend, p.label);   // a model without a material of its own: the tuere keeps two FBX materials
#endif
                continue;
            }
            var mats = new Material[Mathf.Max(1, rend.sharedMaterials.Length)];
            for (int i = 0; i < mats.Length; i++) mats[i] = p.material;
            rend.sharedMaterials = mats;
        }
        MazeDecorMount.SplitGlass(probe);   // window glass: its own dark glass material (Editor only)
        float rise;
        Rect frame = MazeDecorMount.FrameRect(probe, m, out rise);
        p.depthIsX = m.depthIsX;
        p.archRise = rise;
        // an arched model keeps its whole box (its top is the arch); the others only the frame (no sills, brackets, beams)
        p.frame = p.arched ? new Rect(m.depthIsX ? m.bounds.min.z : m.bounds.min.x, m.bounds.min.y, m.width, m.height) : frame;
        int fills = MazeDecorMount.FillHoles(probe, m);   // dark backing behind open panes and broken wood (Editor only)
        probe.transform.SetParent(templates, false);
        p.template = probe;

        decorLog.Append("  ").Append(p.label).Append(": ")
            .Append(m.width.ToString("0.00", CultureInfo.InvariantCulture)).Append(" x ")
            .Append(m.height.ToString("0.00", CultureInfo.InvariantCulture)).Append(" x ")
            .Append(m.depth.ToString("0.00", CultureInfo.InvariantCulture)).Append(" m, front ")
            .Append(m.sign > 0f ? "+" : "-").Append(m.depthIsX ? "X" : "Z");
        if (m.unreadable) decorLog.Append(" (mesh not readable: front is a guess, enable Read/Write on the model or use Flip Fronts)");
        else decorLog.Append(", sure ").Append(Mathf.RoundToInt(m.certainty * 100f)).Append("%");
        if (m.leafFound)
        {
            decorLog.Append(", leaf ").Append((m.leafFromBack * 100f).ToString("0", CultureInfo.InvariantCulture)).Append(" cm from the back, frame ")
                .Append((m.recess * 100f).ToString("0", CultureInfo.InvariantCulture)).Append(" cm in front of it");
            if (m.scale.x < 0.99f || m.scale.z < 0.99f)
                decorLog.Append(" (squeezed to ").Append((MazeDecorMount.MaxRecess * 100f).ToString("0.#", CultureInfo.InvariantCulture)).Append(" cm)");
        }
        if (fills > 0) decorLog.Append(", ").Append(fills).Append(" backing quads behind holes");
        decorLog.Append(", frame ").Append(p.frame.width.ToString("0.00", CultureInfo.InvariantCulture)).Append(" x ")
            .Append(p.frame.height.ToString("0.00", CultureInfo.InvariantCulture)).Append(" m");
        if (p.material == null) decorLog.Append(", no material");
        decorLog.Append("\n");
        return true;
    }

    static DecorPiece PickPiece(List<DecorPiece> list, float maxWidth, System.Random r)
    {
        float total = 0f;
        for (int i = 0; i < list.Count; i++)
            if (list[i].width <= maxWidth) total += list[i].weight;
        if (total <= 0f) return null;
        float roll = (float)r.NextDouble() * total;
        DecorPiece last = null;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].width > maxWidth) continue;
            last = list[i];
            roll -= list[i].weight;
            if (roll <= 0f) return list[i];
        }
        return last;
    }

    // 0 = street, 1 = courtyard, -1 = outside the city (or a hole in its outline)
    int ClassifyDecorPoint(float px, float pz)
    {
        foreach (Vector4 q in courtyardRects)
            if (px > q.x && px < q.y && pz > q.z && pz < q.w) return 1;
        int ix = AxisIndex(xs, px), iz = AxisIndex(zs, pz);
        if (ix < 0 || iz < 0 || ix >= gw || iz >= gd || voidCell[ix, iz]) return -1;
        return 0;
    }

    // Preserve the ground-level plan separately from the wall spans visible above roofs.
    void CollectDecorSegs(List<Lot> lots, int index, List<DecorSeg> segs, List<(DecorSeg wall, int neighbour)> spans)
    {
        Lot a = lots[index];
        var cover = new List<(float x, float y, int lot)>();
        for (int side = 0; side < 4; side++)
        {
            bool xFace = side < 2;
            float plane = side == 0 ? a.xa : (side == 1 ? a.xb : (side == 2 ? a.za : a.zb));
            float lo = xFace ? a.za : a.xa;
            float hi = xFace ? a.zb : a.xb;
            Vector3 n = side == 0 ? Vector3.left : (side == 1 ? Vector3.right : (side == 2 ? Vector3.back : Vector3.forward));

            cover.Clear();
            for (int j = 0; j < lots.Count; j++)
            {
                if (j == index) continue;
                Lot b = lots[j];
                float bFace = side == 0 ? b.xb : (side == 1 ? b.xa : (side == 2 ? b.zb : b.za));
                if (Mathf.Abs(bFace - plane) > 0.05f) continue;
                float o0 = Mathf.Max(lo, xFace ? b.za : b.xa);
                float o1 = Mathf.Min(hi, xFace ? b.zb : b.xb);
                if (o1 - o0 > 0.05f) cover.Add((o0, o1, j));
            }
            cover.Sort((u, v) => u.x.CompareTo(v.x));

            float cursor = lo;
            for (int k = 0; k <= cover.Count; k++)
            {
                float gapEnd = k < cover.Count ? cover[k].x : hi;
                if (gapEnd - cursor > 0.01f)
                {
                    float mid = (cursor + gapEnd) * 0.5f;
                    float px = xFace ? plane + n.x * 0.7f : mid;
                    float pz = xFace ? mid : plane + n.z * 0.7f;
                    int kind = ClassifyDecorPoint(px, pz);
                    var s = new DecorSeg { normal = n, xFace = xFace, plane = plane,
                        lo = cursor, hi = gapEnd, court = kind == 1 };
                    bool regular = kind >= 0 && gapEnd - cursor >= DecorMinWall;
                    if (regular) segs.Add(s);
                    spans.Add((s, regular ? -1 : (kind < 0 ? -3 : -2)));   // -3 = faces out of the city: nobody sees it
                }
                if (k < cover.Count)
                {
                    var b = cover[k];
                    float start = Mathf.Max(cursor, b.x);
                    if (b.y > start + 0.01f)
                        spans.Add((new DecorSeg { normal = n, xFace = xFace, plane = plane,
                            lo = start, hi = b.y, court = true }, b.lot));
                    cursor = Mathf.Max(cursor, b.y);
                }
            }
        }
    }

    static Vector3 DecorPoint(DecorSeg s, float u, float y)
    {
        return s.xFace ? new Vector3(s.plane, y, u) : new Vector3(u, y, s.plane);
    }

    // Splits a stretch of wall into bays of about pitch metres; the bay centres are start + (i + 0.5) * width
    static bool DecorBays(DecorSeg s, float pitch, out int count, out float start, out float width)
    {
        count = 0;
        start = 0f;
        width = 0f;
        float usable = (s.hi - s.lo) - 2f * DecorMargin;
        if (usable < 1.1f) return false;
        count = Mathf.Max(1, Mathf.RoundToInt(usable / pitch));
        width = usable / count;
        start = s.lo + DecorMargin;
        return true;
    }

    void PlaceDecor(DecorPiece p, Transform group, Vector3 point, Vector3 normal, bool onFloor)
    {
        float yaw = Vector3.SignedAngle(p.frontAxis, normal, Vector3.up);
        Quaternion rot = Quaternion.AngleAxis(yaw, Vector3.up);
        Vector3 attach = Vector3.Scale(p.attach, p.scale);
        if (onFloor) attach.y = p.bounds.min.y * p.scale.y;
        GameObject go = Instantiate(p.template, group);
        go.transform.localPosition = point + normal * p.mountOut - rot * attach;   // the leaf plane stands a little in front of the wall
        go.transform.localRotation = rot;
        go.transform.localScale = p.scale;
    }

    // Where the frame of a piece ends up when it is placed like PlaceDecor does (generator space)
    Bounds DecorFrameBounds(DecorPiece p, Vector3 point, Vector3 normal, bool onFloor)
    {
        float yaw = Vector3.SignedAngle(p.frontAxis, normal, Vector3.up);
        Quaternion rot = Quaternion.AngleAxis(yaw, Vector3.up);
        Vector3 attach = Vector3.Scale(p.attach, p.scale);
        if (onFloor) attach.y = p.bounds.min.y * p.scale.y;
        Vector3 pos = point + normal * p.mountOut - rot * attach;
        Rect f = p.frame;   // (in the model's own size: scaled below with the model)
        if (f.width <= 0f || f.height <= 0f)
            f = new Rect(p.depthIsX ? p.bounds.min.z : p.bounds.min.x, p.bounds.min.y, p.depthIsX ? p.bounds.size.z : p.bounds.size.x, p.bounds.size.y);
        var b = new Bounds(pos, Vector3.zero);
        for (int i = 0; i < 4; i++)
        {
            float w = (i & 1) == 0 ? f.xMin : f.xMax;
            float y = (i & 2) == 0 ? f.yMin : f.yMax;
            Vector3 corner = p.depthIsX ? new Vector3(p.attach.x, y, w) : new Vector3(w, y, p.attach.z);
            Vector3 q = pos + rot * Vector3.Scale(corner, p.scale);
            if (i == 0) b = new Bounds(q, Vector3.zero);
            else b.Encapsulate(q);
        }
        return b;
    }

    // Puts a window or a door: set into the wall (a hole with a reveal, MazeCityWalls.cs) when it fits, otherwise on the wall as
    // before (moved out by dgOut: the stone base or the battens). frame = DecorFrameBounds at point. onFloor = it stands on its
    // bottom (a door), toGround = its hole goes down to the ground (a street door). extraTop = how much higher the hole goes than
    // the frame (the fan light of an arched portal). Returns true when it is set into the wall.
    bool PlaceInWall(int lot, DecorSeg s, DecorPiece p, Vector3 point, Bounds frame, float reveal, float dgOut, bool onFloor, bool toGround, float extraTop, Transform group)
    {
        float u0 = (s.xFace ? frame.min.z : frame.min.x) + OpeningInset;
        float u1 = (s.xFace ? frame.max.z : frame.max.x) - OpeningInset;
        float y0 = frame.min.y + OpeningInset;
        float y1 = frame.max.y - OpeningInset + extraTop;
        bool inWall = reveal > 0f && AddWallOpening(lot, s, u0, u1, y0, y1, reveal, toGround,
            extraTop, toGround && p.label != null && p.label.Contains("Old_Wooden_Door"),
            p.arched && p.archRise > 0.03f ? p.archRise : 0f);
        PlaceDecor(p, group, inWall ? point - s.normal * reveal : point + s.normal * dgOut, s.normal, onFloor);
        return inWall;
    }

    // The door onto a balcony: a glazed wooden door (a balcony is always reached through a door, never through a window), the
    // narrowest one that fits the bay and the storey, sized to the storey (about 2.45 m on a storey of 3.2 m). Null when none
    // fits (then the building gets no balconies).
    DecorPiece PickBalconyDoor(DecorCtx c, float maxW, float maxH)
    {
        DecorPiece best = null;
        float bestK = 1f;
        float target = Mathf.Min(2.45f, floorHeight - 0.75f);
        foreach (DecorPiece d in c.doors)
        {
            if (d == null || d.label == null || d.label.IndexOf("Old_Wooden_Door", System.StringComparison.OrdinalIgnoreCase) < 0) continue;   // the glazed ones
            float k = FitScale(d, target, maxW, maxH, false);
            if (k <= 0f) continue;
            if (best == null || d.width * k < best.width * bestK) { best = d; bestK = k; }
        }
        return best == null ? null : ScaledPiece(best, bestK);
    }

    // How much a window or door model is scaled: to the height it should have (target, 0 = its own size), but never wider than
    // maxWidth or higher than maxHeight. 0 = it does not fit even at the smallest scale. Entrances allow a larger reduction than windows.
    float FitScale(DecorPiece p, float target, float maxWidth, float maxHeight, bool entrance)
    {
        if (p == null || p.width <= 0f || p.height <= 0f) return 0f;
        float k = 1f;
        // Portal scans include very tall surrounds. Fit the entire scan, keeping its aspect ratio.
        float minimum = entrance ? 0.48f : DecorScaleMin;
        if (decorScaleToFit && target > 0f)
        {
            k = Mathf.Clamp(target / p.height, minimum, DecorScaleMax);
        }
        if (p.width * k > maxWidth) k = maxWidth / p.width;
        if (p.height * k > maxHeight) k = maxHeight / p.height;
        float lowest = decorScaleToFit ? minimum : 1f;
        return k >= lowest - 0.001f ? k : 0f;
    }

    // Like PickPiece, but every model is scaled first (FitScale): it comes out at the right size, and one that is a little too
    // wide for the wall is made a little narrower instead of being left out
    DecorPiece PickFitted(List<DecorPiece> list, float target, float maxWidth, float maxHeight, bool entrance, System.Random r)
    {
        float total = 0f;
        for (int i = 0; i < list.Count; i++)
            if (FitScale(list[i], target, maxWidth, maxHeight, entrance) > 0f) total += list[i].weight;
        if (total <= 0f) return null;
        float roll = (float)r.NextDouble() * total;
        DecorPiece last = null;
        float lastK = 1f;
        for (int i = 0; i < list.Count; i++)
        {
            float k = FitScale(list[i], target, maxWidth, maxHeight, entrance);
            if (k <= 0f) continue;
            last = list[i];
            lastK = k;
            roll -= list[i].weight;
            if (roll <= 0f) break;
        }
        return last == null ? null : ScaledPiece(last, lastK);
    }

    // A copy of a window or door model that is k times as wide and as high (its depth stays). Everything measured on it (size,
    // frame, arch) is scaled with it, so the hole in the wall, the sill and the surround fit the bigger or smaller piece.
    static DecorPiece ScaledPiece(DecorPiece p, float k)
    {
        if (p == null || k <= 0f || Mathf.Abs(k - 1f) < 0.005f) return p;
        var s = new DecorPiece();
        s.label = p.label;
        s.model = p.model;
        s.material = p.material;
        s.weight = p.weight;
        s.flipFront = p.flipFront;
        s.template = p.template;
        s.bounds = p.bounds;
        s.attach = p.attach;
        s.frontAxis = p.frontAxis;
        s.scale = p.depthIsX ? new Vector3(p.scale.x, p.scale.y * k, p.scale.z * k) : new Vector3(p.scale.x * k, p.scale.y * k, p.scale.z);
        s.mountOut = p.mountOut;
        s.width = p.width * k;
        s.height = p.height * k;
        s.depth = p.depth;
        s.arched = p.arched;
        s.frame = p.frame;
        s.archRise = p.archRise * k;
        s.depthIsX = p.depthIsX;
        return s;
    }

    // How deep windows and doors sit in the walls of a building (modern houses have thinner walls)
    float WindowReveal(FacadeCtx fc)
    {
        if (fc != null && fc.style == FStyle.Modern) return windowRevealDepth * 0.7f;
        return windowRevealDepth;
    }

    const float ShopReveal = 0.12f;   // the glass and the door of a shopfront sit this far behind its frame

    float DoorReveal(FacadeCtx fc)
    {
        if (fc != null && fc.style == FStyle.Modern) return doorRevealDepth * 0.6f;
        return doorRevealDepth;
    }

    // Windows and doors of one building, and the facade details around them (MazeCityFacades.cs)
    void DecorLot(List<Lot> lots, int index, DecorCtx c)
    {
        Lot a = lots[index];
        System.Random r = c.r;

        // The style of this building. One window model for the whole house: one that fits the narrowest bay of all its walls, so
        // every wall and every storey has the same windows (as on a real house), and one glazed door for its balconies.
        float pitch = Mathf.Lerp(2.3f, 3.2f, (float)r.NextDouble());
        var segs = new List<DecorSeg>(6);
        var spans = new List<(DecorSeg wall, int neighbour)>(10);
        CollectDecorSegs(lots, index, segs, spans);
        float minBay = 99f;
        foreach (DecorSeg sg in segs)
        {
            int bays;
            float bayStart, bayW;
            if (DecorBays(sg, pitch, out bays, out bayStart, out bayW)) minBay = Mathf.Min(minBay, bayW);
        }
        float winMaxH = floorHeight - 0.7f;   // room for the lowest sill (0.25) and 0.45 m above the window
        DecorPiece lotWindow = PickFitted(c.windows, decorWindowHeight, minBay - 0.6f, winMaxH, false, r);
        bool archGround = c.arched != null && r.NextDouble() < 0.25;
        bool pairs = r.NextDouble() < 0.5;
        DecorPiece balconyDoor = PickBalconyDoor(c, minBay - 0.5f, floorHeight - 0.55f);
        if (segs.Count == 0 && !facadeDetailsEnabled) return;

        // the door walls: the longest wall onto a street, and for some buildings the longest one onto a courtyard
        int streetSeg = -1, courtSeg = -1;
        float bestStreet = 0f, bestCourt = 0f;
        for (int i = 0; i < segs.Count; i++)
        {
            float len = segs[i].hi - segs[i].lo;
            if (segs[i].court) { if (len > bestCourt) { bestCourt = len; courtSeg = i; } }
            else if (len > bestStreet) { bestStreet = len; streetSeg = i; }
        }
        if (streetSeg >= 0) courtSeg = -1;   // one door per house: the courtyard wall only if there is no street wall

        Transform group = null;
        Transform Group()
        {
            if (group == null)
            {
                group = new GameObject("Decor_" + (index + 1)).transform;
                group.SetParent(c.decorRoot, false);
                float dx = a.xb - a.xa, dz = a.zb - a.za;
                var g = new DecorGroup();
                g.t = group;
                g.centre = transform.TransformPoint(new Vector3((a.xa + a.xb) * 0.5f, c.y0, (a.za + a.zb) * 0.5f));
                g.radius = 0.5f * Mathf.Sqrt(dx * dx + dz * dz);
                decorGroups.Add(g);
            }
            return group;
        }

        // facade details of this building (null = plain walls with windows and doors)
        FacadeCtx fc = facadeDetailsEnabled ? FacadeBegin(lots, index, c, segs) : null;

        int floors = Mathf.Max(1, a.storeys);
        for (int si = 0; si < segs.Count; si++)
        {
            DecorSeg s = segs[si];
            FSegPlan sp = fc != null ? FacadeSegBegin(fc, si) : null;   // cornice, stone base, belt course, battens
            int count;
            float start, bw;
            if (!DecorBays(s, pitch, out count, out start, out bw))
            {
                if (fc != null) FacadeSegEnd(fc, sp, s, null, false);   // a short wall: only its stone base or battens
                continue;
            }

            DecorPiece main = (lotWindow != null && lotWindow.width <= bw - 0.6f) ? lotWindow : PickFitted(c.windows, decorWindowHeight, bw - 0.6f, winMaxH, false, r);
            DecorPiece archedHere = null;   // the arched ground floor windows, sized to the ground floor
            if (archGround)
            {
                float ka = FitScale(c.arched, Mathf.Min(2.4f, groundFloorHeight - 1.7f), bw - 0.6f, groundFloorHeight - 0.7f, false);
                if (ka > 0f) archedHere = ScaledPiece(c.arched, ka);
            }

            // doors: one per house. A door wider than its bay (the big portal doors) is only put in a bay that has a bay on both
            // sides, and only as wide as leaves room for the ground floor windows next to it.
            DecorPiece door1 = null, door2 = null;
            int bay1 = -1, bay2 = -1;
            bool doorWall = si == streetSeg || si == courtSeg;
            if (doorWall)
            {
                float narrow = Mathf.Min(bw - 0.68f, 1.9f);
                float side = main == null ? 0.3f : (pairs && main.width < 1.05f ? main.width + 0.06f : main.width * 0.5f);
                float wide = count >= 3 ? Mathf.Min(1.95f, 2f * (bw - side - 0.55f)) : 0f;
                float doorMaxH = Mathf.Min(groundFloorHeight - 0.55f, decorDoorHeight + 0.08f);
                door1 = PickFitted(c.doors, decorDoorHeight, Mathf.Max(narrow, wide), doorMaxH, true, r);
                if (door1 == null) door1 = PickFitted(c.doors, decorDoorHeight, 1.9f, doorMaxH, true, r);
                if (door1 != null)
                {
                    bool bigDoor = door1.width > bw - 0.68f && count >= 3;
                    bay1 = bigDoor ? 1 + r.Next(count - 2) : r.Next(count);
                }
            }
            if (fc != null)
            {
                FacadePlan(fc, sp, count, start, bw, bay1, doorWall);
                if (sp.shopA >= 0 && (door1 == null || door1.height > 2.75f)) { sp.shopA = -1; sp.shopB = -1; }   // a tall portal door: no shop
                if (balconyDoor == null) sp.balcony = null;   // no door that fits: no balconies (a balcony needs a door)
            }

            for (int bay = 0; bay < count; bay++)
            {
                float u = start + (bay + 0.5f) * bw;
                DecorPiece door = bay == bay1 ? door1 : (bay == bay2 ? door2 : null);
                if (door != null)
                {
                    // the door is set into the wall; an arched portal gets a hole up to the top of its arch (the fan light)
                    Vector3 doorPoint = DecorPoint(s, u, c.y0);
                    bool shopDoor = sp != null && sp.shopA >= 0;
                    bool arch = fc != null && !shopDoor && FPortalArch(fc, door);
                    float reveal = shopDoor ? ShopReveal : DoorReveal(fc);
                    Bounds df = DecorFrameBounds(door, doorPoint, s.normal, true);
                    float holeW = (s.xFace ? df.size.z : df.size.x) - 2f * OpeningInset;
                    float extra = arch ? 0.02f + holeW * 0.5f : 0f;
                    bool doorIn = PlaceInWall(index, s, door, doorPoint, df, reveal, sp != null ? sp.dg0 : 0f, true, true, extra, Group());
                    c.nDoor++;
                    if (fc != null)
                    {
                        sp.doorFrame = df;
                        sp.doorReveal = doorIn ? reveal : 0f;
                        sp.doorPlaced = true;
                        FacadeDoor(fc, sp, s, door, df, doorIn ? reveal : 0f, arch && doorIn);
                    }
                }

                if (main != null)
                {
                    for (int f = 0; f < floors; f++)
                    {
                        if (f == 0 && door != null) continue;
                        bool balconyHere = sp != null && sp.balcony != null && sp.balcony[bay] && f >= sp.balconyFrom && f <= sp.balconyTo;
                        if (!balconyHere && r.NextDouble() < blankBayChance) continue;
                        if (sp != null && FacadeBayTaken(sp, bay, f)) continue;   // a bay window or a shopfront is here

                        float floorBase = f == 0 ? c.y0 : c.y0 + groundFloorHeight + (f - 1) * floorHeight;
                        float floorH = f == 0 ? groundFloorHeight : floorHeight;
                        if (balconyHere && balconyDoor != null)
                        {
                            // a balcony (also a French one) is reached through a door: a glazed door standing on the floor of this storey
                            float dgd = f == 0 ? sp.dg0 : sp.dgUp;
                            float rd = WindowReveal(fc);
                            Vector3 pd = DecorPoint(s, u, floorBase + 0.02f);
                            Bounds bf = DecorFrameBounds(balconyDoor, pd, s.normal, true);
                            bool inD = PlaceInWall(index, s, balconyDoor, pd, bf, rd, dgd, true, false, 0f, Group());
                            c.nDoor++;
                            if (fc != null) FacadeWindow(fc, sp, s, bay, bf, balconyDoor, f, dgd, inD ? rd : 0f, floorBase, true);
                            continue;
                        }
                        DecorPiece wp = (f == 0 && archedHere != null) ? archedHere : main;
                        float sill = Mathf.Clamp(floorH - 0.45f - wp.height, 0.25f, f == 0 ? 1.1f : 0.9f);
                        float yc = floorBase + sill + wp.height * 0.5f;

                        bool pair = pairs && !wp.arched && wp.width < 1.05f && bw - 0.5f >= 2f * wp.width + 0.12f;
                        float off = pair ? wp.width * 0.5f + 0.06f : 0f;
                        float dgw = sp == null ? 0f : (f == 0 ? sp.dg0 : sp.dgUp);   // the face of the wall here (stone base, battens)
                        float reveal = WindowReveal(fc);
                        // set into the wall (a hole with a reveal); where it does not fit it stands on the wall as before
                        Vector3 pa = DecorPoint(s, u - off, yc);
                        Bounds span = DecorFrameBounds(wp, pa, s.normal, false);
                        bool allIn = PlaceInWall(index, s, wp, pa, span, reveal, dgw, false, false, 0f, Group());
                        bool sash = !wp.arched && wp.label != null && wp.label.Contains("Interior_Mixed") && reveal >= 0.09f;
                        if (fc != null) FStandIn(fc, s, span, allIn ? -reveal : dgw, allIn, allIn && sash);
                        c.nWin++;
                        if (pair)
                        {
                            Vector3 pb = DecorPoint(s, u + off, yc);
                            Bounds fb = DecorFrameBounds(wp, pb, s.normal, false);
                            bool inB = PlaceInWall(index, s, wp, pb, fb, reveal, dgw, false, false, 0f, Group());
                            if (fc != null) FStandIn(fc, s, fb, inB ? -reveal : dgw, inB, inB && sash);
                            c.nWin++;
                            span.Encapsulate(fb);
                            allIn = allIn && inB;
                        }
                        if (fc != null) FacadeWindow(fc, sp, s, bay, span, wp, f, dgw, allIn ? reveal : 0f, floorBase, false);
                    }
                }

                if (fc != null && sp.erker != null && sp.erker[bay]) FacadeErker(fc, sp, s, u, c, main, Group());
            }

            if (fc != null) FacadeSegEnd(fc, sp, s, door1, true);   // shopfront, stone base, battens, downspouts
        }

        if (fc != null)
        {
            FinishExposedWalls(fc, lots, spans, pitch, lotWindow, c);
            if (segs.Count > 0) FacadeEnd(fc, c, Group());
            else FacadeBuildMesh(fc, fc.m, c.decorRoot, "Facade_" + (index + 1));
        }
    }

    // A coroutine dies when the editor reloads scripts. LateUpdate resumes
    // automatically and evaluates the new camera position after locomotion.
    void OnEnable()
    {
        nextDecorCheck = 0f;
        decorChecked = false;
    }

    void LateUpdate()
    {
        if (!decorEnabled || !realisticScale || Time.unscaledTime < nextDecorCheck) return;
        nextDecorCheck = Time.unscaledTime + 0.15f;
        if (!decorChecked && decorGroups.Count == 0) RecoverDecorGroups();
        if (decorChecked && decorCullDistance <= 0f && facadeCullDistance <= 0f && !decorWasCulled) return;
        Camera cam = Camera.main;
        if (cam == null && xrOrigin == null) return;
        Vector3 cp = cam != null ? cam.transform.position : xrOrigin.position;
        decorChecked = true;
        decorWasCulled = decorCullDistance > 0f;
        for (int i = 0; i < decorGroups.Count; i++)
        {
            DecorGroup g = decorGroups[i];
            if (g.t == null) continue;
            float dx = g.centre.x - cp.x, dz = g.centre.z - cp.z;
            float d = Mathf.Sqrt(dx * dx + dz * dz) - g.radius;
            bool on = g.t.gameObject.activeSelf;
            bool want = !decorWasCulled || d < decorCullDistance + (on ? 8f : 0f);
            if (want != on) g.t.gameObject.SetActive(want);
        }
        CullParts(facadeParts, facadeCullDistance, cp);
        CullParts(facadeRoofParts, facadeCullDistance * 1.5f, cp);
    }

    // Switch facade detail meshes off beyond dist (8 m hysteresis so they do not flicker at the edge)
    static void CullParts(List<DecorGroup> parts, float dist, Vector3 cp)
    {
        for (int i = 0; i < parts.Count; i++)
        {
            DecorGroup g = parts[i];
            if (g.t == null) continue;
            float dx = g.centre.x - cp.x, dz = g.centre.z - cp.z;
            float d = Mathf.Sqrt(dx * dx + dz * dz) - g.radius;
            bool on = g.t.gameObject.activeSelf;
            bool want = dist <= 0f || d < dist + (on ? 8f : 0f);
            if (want != on) g.t.gameObject.SetActive(want);
        }
    }

    bool decorWasCulled;

    // Existing play sessions may predate the serializable group cache.
    // Inactive children still have valid transforms, unlike renderer bounds.
    void RecoverDecorGroups()
    {
        Transform parent = transform.Find("MazeCity/Decor");
        if (parent == null) return;
        foreach (Transform group in parent)
        {
            if (!group.name.StartsWith("Decor_") || group.childCount == 0) continue;
            Bounds box = new Bounds(group.GetChild(0).position, Vector3.zero);
            foreach (Transform item in group) box.Encapsulate(item.position);
            Vector3 e = box.extents;
            decorGroups.Add(new DecorGroup { t = group, centre = box.center,
                radius = Mathf.Sqrt(e.x * e.x + e.z * e.z) + 1f });
        }
    }
}
