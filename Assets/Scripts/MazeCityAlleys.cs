using System.Collections.Generic;
using UnityEngine;

// Alley mood: the narrowest kind of street (the alley, "gr\u00e4nd") gets a dark look.
//   - the darkness is a soft shade laid over the normal road, sidewalks and house walls. It is darkest in the middle of
//     the alley and fades out towards the street at both ends and up the walls, so every surface keeps its own texture
//     and there is no hard edge anywhere;
//   - a post-processing volume darkens, cools and desaturates the picture while the player is in an alley (it only
//     shows if Post Processing is ticked on the player camera).
// Nothing is placed in the alleys: no props, no lamps, no particles. It is all controlled by the "Alley mood" settings.
public partial class MazeCityGenerator
{
    // =====================================================================
    // Settings
    // =====================================================================

    [Header("Alley mood (dark alleys)")]
    [Tooltip("Master switch for everything in this section (the dark shade over the alleys and the dark colour grade). Off by default: all streets are the same narrow size and none is darkened. Only the narrowest kind of street (the alley) is changed, and only if there are two or more kinds of street.")]
    public bool alleyMood = false;
    [Tooltip("How dark the middle of an alley gets. 0 = like any other street, 1 = almost black.")]
    [Range(0f, 1f)] public float alleyDarkness = 0.75f;
    [Tooltip("Metres from the mouth of an alley over which the darkness fades in. Longer = a softer transition.")]
    [Range(2f, 20f)] public float alleyFade = 8f;
    [Tooltip("A post-processing volume that darkens, cools and desaturates the picture while the player is in an alley. It only shows if Post Processing is ticked on the player camera.")]
    public bool alleyGrade = true;

    // =====================================================================
    // Bookkeeping
    // =====================================================================

    // The part of an alley that is fully dark (a rectangle in the plan). The shade fades out over "fade" metres around it.
    struct AlleyCore
    {
        public float x0, x1, z0, z1, fade;
    }

    // A house wall that looks onto an alley. plane = its x (alongZ) or z, dir = which way the alley is (+1 or -1).
    struct AlleyFace
    {
        public bool alongZ;
        public float plane, dir, lo, hi, top;
    }

    int alleyClass = -1;           // index of the narrowest street type, -1 if there is no alley
    bool alleyCameraChecked;
    float gradeAmount;
    UnityEngine.Rendering.Volume gradeVolume;
    UnityEngine.Rendering.VolumeProfile alleyProfile;
    readonly List<Vector4> alleyCorridors = new List<Vector4>();   // x0, x1, z0, z1 of every alley cell with its footways
    readonly List<AlleyCore> alleyCores = new List<AlleyCore>();
    readonly List<AlleyFace> alleyFaces = new List<AlleyFace>();
    readonly List<Vector2> alleySpans = new List<Vector2>();

    // =====================================================================
    // Which streets are alleys
    // =====================================================================

    // Called before the buildings are made: finds the alleys, so the walls next to them can be shaded as they are built.
    void PrepareAlleys()
    {
        alleyClass = -1;
        alleyCameraChecked = false;
        gradeAmount = 0f;
        gradeVolume = null;
        alleyProfile = null;
        alleyCorridors.Clear();
        alleyCores.Clear();
        alleyFaces.Clear();
        if (!alleyMood || !realisticScale || classes == null || classes.Length < 2 || classX == null || classZ == null) return;

        int narrow = 0, wide = 0;
        for (int k = 1; k < classes.Length; k++)
        {
            if (TotalWidth(k) < TotalWidth(narrow)) narrow = k;
            if (TotalWidth(k) > TotalWidth(wide)) wide = k;
        }
        if (TotalWidth(narrow) > TotalWidth(wide) - 0.5f) return;   // all kinds are equally wide: there is no alley
        alleyClass = narrow;

        for (int x = 0; x < gw; x++)
            for (int z = 0; z < gd; z++)
            {
                bool seg = IsAlleySegment(x, z);
                if (!seg && !IsAlleyNode(x, z)) continue;

                Vector4 q = CorridorRect(x, z);
                alleyCorridors.Add(q);

                var core = new AlleyCore();
                core.x0 = q.x; core.x1 = q.y; core.z0 = q.z; core.z1 = q.w;
                core.fade = 0f;
                if (seg)
                {
                    // Fully dark in the middle; at an end that opens onto a normal street the dark fades out over the
                    // last stretch, so it is gone by the time the street starts. Ends that lead on to another alley stay dark.
                    bool alongZ = (x & 1) == 1;
                    float len = alongZ ? q.w - q.z : q.y - q.x;
                    float f = Mathf.Min(alleyFade, 0.3f * len);
                    bool startAlley = alongZ ? IsAlleyNode(x, z - 1) : IsAlleyNode(x - 1, z);
                    bool endAlley = alongZ ? IsAlleyNode(x, z + 1) : IsAlleyNode(x + 1, z);
                    if (alongZ)
                    {
                        if (!startAlley) core.z0 += f;
                        if (!endAlley) core.z1 -= f;
                    }
                    else
                    {
                        if (!startAlley) core.x0 += f;
                        if (!endAlley) core.x1 -= f;
                    }
                    core.fade = f;
                }
                alleyCores.Add(core);
            }
    }

    // An open stretch of street between two crossings whose street is an alley
    bool IsAlleySegment(int x, int z)
    {
        if (alleyClass < 0 || !IsOpen(x, z) || IsVoid(x, z)) return false;
        bool xOdd = (x & 1) == 1, zOdd = (z & 1) == 1;
        if (xOdd && !zOdd) return classX[x] == alleyClass;
        if (!xOdd && zOdd) return classZ[z] == alleyClass;
        return false;
    }

    // A crossing that only alleys lead to: an alley bend, a crossing of two alleys or the dead end of an alley
    bool IsAlleyNode(int x, int z)
    {
        if (alleyClass < 0 || !IsOpen(x, z) || (x & 1) == 0 || (z & 1) == 0) return false;
        int n = 0;
        foreach (Vector2Int d in N4)
        {
            if (!IsOpen(x + d.x, z + d.y)) continue;
            if (!IsAlleySegment(x + d.x, z + d.y)) return false;
            n++;
        }
        return n > 0;
    }

    // The cell and the footways around it (the same band the building footprint keeps free)
    Vector4 CorridorRect(int x, int z)
    {
        float fx = (x & 1) == 1 ? swX[x] : 0f;
        float fz = (z & 1) == 1 ? swZ[z] : 0f;
        return new Vector4(xs[x] - fx, xs[x + 1] + fx, zs[z] - fz, zs[z + 1] + fz);
    }

    bool InAlleyCorridor(float x, float z)
    {
        for (int i = 0; i < alleyCorridors.Count; i++)
        {
            Vector4 q = alleyCorridors[i];
            if (x > q.x && x < q.y && z > q.z && z < q.w) return true;
        }
        return false;
    }

    // =====================================================================
    // The shade: 0 = normal, 1 = as dark as the alley gets
    // =====================================================================

    // How dark it is at a spot of the plan: full inside the dark core of an alley, fading smoothly to nothing around it
    float ShadeAt(float x, float z)
    {
        float best = 0f;
        for (int i = 0; i < alleyCores.Count; i++)
        {
            AlleyCore c = alleyCores[i];
            float dx = Mathf.Max(Mathf.Max(c.x0 - x, 0f), x - c.x1);
            float dz = Mathf.Max(Mathf.Max(c.z0 - z, 0f), z - c.z1);
            float d = Mathf.Sqrt(dx * dx + dz * dz);
            float t;
            if (d <= 0.001f) t = 1f;
            else if (c.fade <= 0.01f) t = 0f;
            else t = Mathf.Clamp01(1f - d / c.fade);
            t = t * t * (3f - 2f * t);
            if (t > best) best = t;
        }
        return best;
    }

    // Up a wall the shade fades out too: dark at the foot, the normal wall from about 14 m up (or from the roof)
    static float WallProfile(float hh, float height)
    {
        float t = Mathf.Clamp01((hh - 1f) / Mathf.Max(0.5f, height - 1f));
        t = t * t * (3f - 2f * t);
        return 1f - t;
    }

    static Color32 ShadeColor(float alpha)
    {
        return new Color32(3, 5, 9, (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255));
    }

    // Called for every house while it is built: remembers the walls that look onto an alley
    void CollectAlleyFaces(float xa, float xb, float za, float zb, float top)
    {
        if (alleyClass < 0 || alleyCorridors.Count == 0) return;
        FacesOnPlane(true, xb, 1f, za, zb, top);     // the east wall (plane x = xb) looks towards +x
        FacesOnPlane(true, xa, -1f, za, zb, top);    // the west wall looks towards -x
        FacesOnPlane(false, zb, 1f, xa, xb, top);    // the north wall (plane z = zb) looks towards +z
        FacesOnPlane(false, za, -1f, xa, xb, top);   // the south wall looks towards -z
    }

    // The stretches of one house wall (plane, from lo to hi) that have an alley in front of them
    void FacesOnPlane(bool alongZ, float plane, float dir, float lo, float hi, float top)
    {
        alleySpans.Clear();
        for (int i = 0; i < alleyCorridors.Count; i++)
        {
            Vector4 q = alleyCorridors[i];
            // the edge of the alley that lies on this wall: its low edge if the alley is on the + side of the wall
            float edge = alongZ ? (dir > 0f ? q.x : q.y) : (dir > 0f ? q.z : q.w);
            if (Mathf.Abs(edge - plane) > 0.06f) continue;
            float a = Mathf.Max(lo, alongZ ? q.z : q.x);
            float b = Mathf.Min(hi, alongZ ? q.w : q.y);
            if (b - a > 0.05f) alleySpans.Add(new Vector2(a, b));
        }
        if (alleySpans.Count == 0) return;

        alleySpans.Sort((m, n) => m.x.CompareTo(n.x));
        float s = alleySpans[0].x, e = alleySpans[0].y;
        for (int i = 1; i < alleySpans.Count; i++)
        {
            if (alleySpans[i].x <= e + 0.05f) e = Mathf.Max(e, alleySpans[i].y);   // two overlapping alley cells: one wall
            else
            {
                AddFace(alongZ, plane, dir, s, e, top);
                s = alleySpans[i].x;
                e = alleySpans[i].y;
            }
        }
        AddFace(alongZ, plane, dir, s, e, top);
    }

    void AddFace(bool alongZ, float plane, float dir, float lo, float hi, float top)
    {
        var f = new AlleyFace();
        f.alongZ = alongZ;
        f.plane = plane;
        f.dir = dir;
        f.lo = lo;
        f.hi = hi;
        f.top = top;
        alleyFaces.Add(f);
    }

    // =====================================================================
    // Building the alleys
    // =====================================================================

    // Called after the rest of the city is built
    void BuildAlleyDetails()
    {
        if (alleyClass < 0 || alleyCorridors.Count == 0) return;

        var parent = new GameObject("Alleys").transform;
        parent.SetParent(root, false);

        BuildShade(parent);

        if (alleyGrade)
        {
            var go = new GameObject("AlleyGrade");
            go.transform.SetParent(parent, false);
            gradeVolume = go.AddComponent<UnityEngine.Rendering.Volume>();
            gradeVolume.isGlobal = true;
            gradeVolume.priority = 20f;
            gradeVolume.weight = 0f;   // raised in Update while the player is in an alley
            gradeVolume.sharedProfile = AlleyProfile();
        }
    }

    // =====================================================================
    // The shade as one see-through mesh
    // =====================================================================

    // One mesh for all alleys: a film over the ground and a film up every wall. Its colour is near-black and only the
    // transparency varies from point to point, so what lies behind it (road, sidewalk, house) shows through as it is,
    // just darker. Where the transparency is full the surface looks completely normal.
    void BuildShade(Transform parent)
    {
        float darkness = Mathf.Clamp01(alleyDarkness);
        if (darkness < 0.02f) return;

        Material mat = ShadeMaterial();
        if (mat == null) return;

        var v = new List<Vector3>();
        var c = new List<Color32>();
        var t = new List<int>();
        AddShadeFloor(v, c, t, darkness * 0.85f);
        AddShadeWalls(v, c, t, darkness * 0.8f);
        if (v.Count == 0) return;

        var mesh = new Mesh();
        mesh.name = "AlleyShade";
        if (v.Count > 60000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(v);
        mesh.SetColors(c);
        mesh.SetUVs(0, new Vector2[v.Count]);
        mesh.SetTriangles(t, 0);
        mesh.RecalculateBounds();

        var go = new GameObject("AlleyShade");
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var rend = go.AddComponent<MeshRenderer>();
        rend.sharedMaterial = mat;
        rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        rend.receiveShadows = false;
        rend.sortingOrder = -10;   // drawn before other see-through things
    }

    static Material ShadeMaterial()
    {
        Shader s = Shader.Find("Sprites/Default");   // plain alpha blending, no lighting, takes the vertex colours
        if (s == null) return null;
        var m = new Material(s);
        m.name = "Alley shade";
        return m;
    }

    // The ground of all alleys, cut along every edge of every alley so each bit is covered exactly once
    void AddShadeFloor(List<Vector3> v, List<Color32> c, List<int> t, float amp)
    {
        var xe = new List<float>();
        var ze = new List<float>();
        for (int i = 0; i < alleyCorridors.Count; i++)
        {
            Vector4 q = alleyCorridors[i];
            xe.Add(q.x); xe.Add(q.y);
            ze.Add(q.z); ze.Add(q.w);
        }
        xe.Sort();
        ze.Sort();

        float y = sidewalkHeight + 0.015f;   // just over the sidewalk (the road is 15 cm lower, the film is see-through)
        for (int i = 0; i + 1 < xe.Count; i++)
        {
            if (xe[i + 1] - xe[i] < 0.02f) continue;
            for (int j = 0; j + 1 < ze.Count; j++)
            {
                if (ze[j + 1] - ze[j] < 0.02f) continue;
                float cx = (xe[i] + xe[i + 1]) * 0.5f, cz = (ze[j] + ze[j + 1]) * 0.5f;
                if (!InAlleyCorridor(cx, cz)) continue;
                AddShadeGrid(v, c, t, xe[i], xe[i + 1], ze[j], ze[j + 1], y, amp);
            }
        }
    }

    // A flat rectangle cut into small squares; every corner gets the shade of its own spot
    void AddShadeGrid(List<Vector3> v, List<Color32> c, List<int> t, float x0, float x1, float z0, float z1, float y, float amp)
    {
        int nx = Mathf.Clamp(Mathf.CeilToInt((x1 - x0) / 1.5f), 1, 48);
        int nz = Mathf.Clamp(Mathf.CeilToInt((z1 - z0) / 1.5f), 1, 48);
        int b = v.Count;
        for (int i = 0; i <= nx; i++)
            for (int j = 0; j <= nz; j++)
            {
                float x = Mathf.Lerp(x0, x1, (float)i / nx);
                float z = Mathf.Lerp(z0, z1, (float)j / nz);
                v.Add(new Vector3(x, y, z));
                c.Add(ShadeColor(amp * ShadeAt(x, z)));
            }
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                int a0 = b + i * (nz + 1) + j;
                int a1 = a0 + 1;
                int a2 = a0 + (nz + 1);
                int a3 = a2 + 1;
                t.Add(a0); t.Add(a1); t.Add(a3);
                t.Add(a0); t.Add(a3); t.Add(a2);
            }
    }

    // A film 5 cm in front of every house wall that looks onto an alley: dark at the foot, fading out up the wall
    void AddShadeWalls(List<Vector3> v, List<Color32> c, List<int> t, float amp)
    {
        float y0 = sidewalkHeight;
        float[] rows = { 0f, 0.04f, 0.12f, 0.25f, 0.42f, 0.65f, 1f };   // heights as a share of the shaded height
        int rs = rows.Length;
        for (int k = 0; k < alleyFaces.Count; k++)
        {
            AlleyFace f = alleyFaces[k];
            float height = Mathf.Min(14f, f.top - y0);
            if (height < 2f || f.hi - f.lo < 0.1f) continue;

            int nu = Mathf.Clamp(Mathf.CeilToInt((f.hi - f.lo) / 1.5f), 1, 48);
            float p = f.plane + f.dir * 0.05f;
            int b = v.Count;
            for (int i = 0; i <= nu; i++)
            {
                float u = Mathf.Lerp(f.lo, f.hi, (float)i / nu);
                float along = ShadeAt(f.alongZ ? f.plane : u, f.alongZ ? u : f.plane);
                for (int j = 0; j < rs; j++)
                {
                    float hh = rows[j] * height;
                    v.Add(f.alongZ ? new Vector3(p, y0 + hh, u) : new Vector3(u, y0 + hh, p));
                    c.Add(ShadeColor(amp * along * WallProfile(hh, height)));
                }
            }
            for (int i = 0; i < nu; i++)
                for (int j = 0; j + 1 < rs; j++)
                {
                    int a0 = b + i * rs + j;
                    int a1 = a0 + 1;
                    int a2 = a0 + rs;
                    int a3 = a2 + 1;
                    t.Add(a0); t.Add(a1); t.Add(a3);
                    t.Add(a0); t.Add(a3); t.Add(a2);
                }
        }
    }

    // =====================================================================
    // Colour grade while the player is in an alley
    // =====================================================================

    UnityEngine.Rendering.VolumeProfile AlleyProfile()
    {
        if (alleyProfile != null) return alleyProfile;
        var p = ScriptableObject.CreateInstance<UnityEngine.Rendering.VolumeProfile>();
        float k = Mathf.Clamp01(alleyDarkness);

        var grade = p.Add<UnityEngine.Rendering.Universal.ColorAdjustments>(true);
        grade.postExposure.Override(-2.2f * k);
        grade.contrast.Override(18f * k);
        grade.saturation.Override(-45f * k);
        grade.colorFilter.Override(new Color(0.80f, 0.92f, 0.95f));

        var vignette = p.Add<UnityEngine.Rendering.Universal.Vignette>(true);
        vignette.intensity.Override(0.15f + 0.3f * k);
        vignette.smoothness.Override(0.55f);

        alleyProfile = p;
        return p;
    }

    void CheckGradeCamera(Camera cam)
    {
        alleyCameraChecked = true;
        var data = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
        if (data == null || !data.renderPostProcessing)
            Debug.LogWarning("Alley Grade: Post Processing is switched off on the camera '" + cam.name + "', so the alley colour grade is not shown. Tick Post Processing in the camera's Rendering section, or untick Alley Grade.");
    }

    // =====================================================================
    // Every frame: the grade
    // =====================================================================

    void Update()
    {
        UpdateAlleyGrade();
    }

    // The grade fades in over the last 5 m before an alley and is full strength inside it
    void UpdateAlleyGrade()
    {
        if (gradeVolume == null) return;
        Camera cam = Camera.main;
        if (cam == null) return;
        if (!alleyCameraChecked) CheckGradeCamera(cam);

        Vector3 p = transform.InverseTransformPoint(cam.transform.position);
        float best = float.MaxValue;
        for (int i = 0; i < alleyCorridors.Count; i++)
        {
            Vector4 q = alleyCorridors[i];
            float dx = Mathf.Max(Mathf.Max(q.x - p.x, 0f), p.x - q.y);
            float dz = Mathf.Max(Mathf.Max(q.z - p.z, 0f), p.z - q.w);
            best = Mathf.Min(best, Mathf.Sqrt(dx * dx + dz * dz));
        }
        float target = p.y > 30f ? 0f : Mathf.Clamp01(1f - best / 5f);   // no grade up in the air (no-clip)
        gradeAmount = Mathf.MoveTowards(gradeAmount, target, Time.deltaTime * 1.2f);
        gradeVolume.weight = gradeAmount;
    }
}
