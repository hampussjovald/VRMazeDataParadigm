#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Tools > Build Material Showcase Scene
/// Creates Assets/Scenes/MaterialShowcase.unity with one labelled cube per material in a grid you can fly around in Play mode.
/// The materials come from MaterialFolder and from TextureSetFolder (the ones made by Build Texture Showcase Scene). A material
/// with no colour texture would only be a white cube, so it is left out and counted in the message at the end.
/// Behind the cubes (about 10 m past the last row) come all the models of Usable props, each with its material and a label
/// with its real size: windows and doors stand against a plain wall, manhole and drain covers lie on the ground.
/// </summary>
public static class MaterialShowcaseBuilder
{
    const string MaterialFolder = "Assets/Pruned Assets/Materials";
    const string TextureSetFolder = "Assets/Materials/TextureSets";
    const string ScenePath = "Assets/Scenes/MaterialShowcase.unity";
    const float Spacing = 4f;
    const float CubeSize = 2.5f;

    [MenuItem("Tools/Build Material Showcase Scene")]
    public static void Build()
    {
        var found = AssetDatabase.FindAssets("t:Material", new[] { MaterialFolder, TextureSetFolder })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Distinct()
            .OrderBy(p => p, System.StringComparer.OrdinalIgnoreCase)
            .ToArray();

        // the converted materials of MaterialFolder lost their texture links and would be plain white cubes: leave them out
        var keep = new List<string>();
        int skipped = 0;
        foreach (string p in found)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(p);
            if (m == null) continue;
            if (HasColourTexture(m)) keep.Add(p); else skipped++;
        }
        string[] paths = keep.ToArray();

        if (paths.Length == 0)
        {
            EditorUtility.DisplayDialog("Material Showcase", "No materials with a colour texture found in " + MaterialFolder + " or " + TextureSetFolder, "OK");
            return;
        }

        // Offer to save whatever scene is open first, since we replace it
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        var root = new GameObject("Materials");
        int cols = Mathf.CeilToInt(Mathf.Sqrt(paths.Length));
        int rows = Mathf.CeilToInt(paths.Length / (float)cols);
        float gridW = (cols - 1) * Spacing;
        float gridD = (rows - 1) * Spacing;
        var labels = new List<Transform>();

        for (int i = 0; i < paths.Length; i++)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(paths[i]);
            if (mat == null) continue;

            int col = i % cols;
            int row = i / cols;
            // row 0 is nearest the start, reading left to right
            Vector3 pos = new Vector3(col * Spacing, CubeSize * 0.5f, row * Spacing);

            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = mat.name;
            cube.transform.SetParent(root.transform, false);
            cube.transform.localPosition = pos;
            cube.transform.localScale = Vector3.one * CubeSize;
            cube.GetComponent<Renderer>().sharedMaterial = mat;

            var label = new GameObject("Label_" + mat.name);
            label.transform.SetParent(root.transform, false);
            label.transform.localPosition = new Vector3(pos.x, CubeSize + 0.6f, pos.z);
            var tmp = label.AddComponent<TextMeshPro>();
            tmp.text = mat.name;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 1f;
            tmp.fontSizeMax = 4f;
            tmp.color = Color.white;
            tmp.rectTransform.sizeDelta = new Vector2(Spacing - 0.2f, 1f);
            labels.Add(label.transform);
        }

        // Usable props (windows, doors, covers ...) behind the cubes; the ground below grows to cover them
        gridD = BuildProps(root.transform, gridD + 10f, Mathf.Max(gridW, 36f), labels);

        // Ground
        var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ground.name = "Ground";
        ground.transform.SetParent(root.transform, false);
        ground.transform.localPosition = new Vector3(gridW * 0.5f, -0.05f, gridD * 0.5f);
        ground.transform.localScale = new Vector3(gridW + 40f, 0.1f, gridD + 40f);

        // Walk-around camera
        var cam = Camera.main;
        if (cam != null)
        {
            cam.orthographic = false;
            cam.fieldOfView = 70f;
            cam.farClipPlane = 500f;
            cam.depth = 100f;
            cam.transform.position = new Vector3(gridW * 0.5f, 3f, -8f);
            cam.transform.rotation = Quaternion.Euler(10f, 0f, 0f);
            var fly = cam.gameObject.GetComponent<ShowcaseFlyCam>();
            if (fly == null) fly = cam.gameObject.AddComponent<ShowcaseFlyCam>();
            fly.labels = labels.ToArray();
        }

        EditorSceneManager.SaveScene(scene, ScenePath);
        Debug.Log($"Material showcase: {paths.Length} cubes saved to {ScenePath}; {skipped} materials without a colour texture left out");
        EditorUtility.DisplayDialog("Material Showcase",
            $"{paths.Length} cubes created" + (skipped > 0 ? $" ({skipped} materials without a colour texture left out)" : "") + ", and the Usable props behind them"
            + ".\nPress Play, then fly with WASD, Q/E and mouse (Shift = fast, Esc = free the cursor).", "OK");
    }

    static bool HasColourTexture(Material m)
    {
        return (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null)
            || (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null);
    }

    const string PropsFolder = "Assets/Pruned Assets/Usable props";

    // Every model of Usable props in rows: windows and doors against a plain wall, floor pieces on the ground. Returns the z
    // where the last row ends.
    static float BuildProps(Transform parent, float z0, float rowWidth, List<Transform> labels)
    {
        MazeDecorSetup.SetUpAll();   // makes the materials that are still missing

        string[] paths = AssetDatabase.FindAssets("t:Model", new[] { PropsFolder })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Distinct()
            .OrderBy(p => p, System.StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (paths.Length == 0) return z0;

        // doors, windows and the rest (covers on the ground) each stand on their own row
        paths = paths.OrderBy(p => PropGroup(p)).ThenBy(p => p, System.StringComparer.OrdinalIgnoreCase).ToArray();
        rowWidth = Mathf.Max(rowWidth, 60f);

        const float rowGap = 4f;
        float cursor = 0f, rowZ = z0, rowDepth = 0f;
        int lastGroup = -1;
        foreach (string path in paths)
        {
            int group = PropGroup(path);
            if (group != lastGroup)
            {
                if (cursor > 0f)
                {
                    cursor = 0f;
                    rowZ += rowDepth + rowGap;
                    rowDepth = 0f;
                }
                lastGroup = group;
            }
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (model == null) continue;
            var inst = PrefabUtility.InstantiatePrefab(model) as GameObject;
            if (inst == null) continue;
            string stem = System.IO.Path.GetFileNameWithoutExtension(path);
            inst.name = stem;
            inst.transform.SetParent(parent, false);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;

            // Old FBX files (tuere.fbx) carry cameras and lights that would render over the walk-around camera.
            foreach (var extraCam in inst.GetComponentsInChildren<Camera>(true)) extraCam.enabled = false;
            foreach (var extraLight in inst.GetComponentsInChildren<Light>(true)) extraLight.enabled = false;
            foreach (var extraListener in inst.GetComponentsInChildren<AudioListener>(true)) extraListener.enabled = false;

            bool hasMaterial = ApplyPropMaterials(inst, path, stem);

            // The same measuring as the city uses (MazeDecorMount in MazeCityDecor.cs): size, which side is the front and where
            // the leaf (door leaf or window glass) lies, so a model sits on the wall here exactly like on a building.
            MazeDecorMount.Result r;
            if (!MazeDecorMount.Measure(inst, false, out r)) { Object.DestroyImmediate(inst); continue; }
            Bounds b = r.bounds;
            Vector3 nSum = r.normalSum;
            bool unreadable = r.unreadable;
            Vector3 size = b.size;
            if (size.x > 30f || size.y > 30f || size.z > 30f || size.magnitude < 0.05f)
            {
                Debug.LogWarning("Material showcase: " + stem + " is " + size.x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " x "
                    + size.y.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " x " + size.z.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                    + " m, which looks like a wrong import scale. Left out.");
                Object.DestroyImmediate(inst);
                continue;
            }

            MazeDecorMount.SplitGlass(inst);   // window glass gets its own dark glass material (as in the city)
            MazeDecorMount.FillHoles(inst, r);   // dark backing behind open panes and broken wood (as in the city)

            // Which way it turns: flat pieces lie on the ground with their front up, the rest stand with their front to -z
            // (towards the camera at the start). The front is the side most of the surface faces.
            bool flat = size.y < Mathf.Min(size.x, size.z) * 0.8f;
            Quaternion rot;
            if (flat)
            {
                // The wider end of a frame or cover is its top (the flange that lies flush with the road). With ends that look
                // alike, the side most of the surface faces is up.
                int wide = WiderEnd(inst);
                if (wide != 0) rot = wide > 0 ? Quaternion.identity : Quaternion.Euler(180f, 0f, 0f);
                else rot = nSum.y >= 0f ? Quaternion.identity : Quaternion.Euler(180f, 0f, 0f);
            }
            else
            {
                rot = Quaternion.AngleAxis(Vector3.SignedAngle(r.frontAxis, Vector3.back, Vector3.up), Vector3.up);
            }
            Bounds nb = RotatedBounds(b, rot);

            float cell = Mathf.Max(nb.size.x + 1.4f, 3f);
            if (cursor > 0f && cursor + cell > rowWidth)
            {
                cursor = 0f;
                rowZ += rowDepth + rowGap;
                rowDepth = 0f;
            }
            float cx = cursor + cell * 0.5f;
            cursor += cell;

            float topY;
            if (flat)
            {
                // Frames and covers are set into the ground: only the top 1 cm stands above it.
                float sink = Mathf.Max(0f, nb.size.y - 0.01f);
                inst.transform.localRotation = rot;
                inst.transform.localPosition = new Vector3(cx - nb.center.x, -nb.min.y - sink, rowZ + nb.size.z * 0.5f - nb.center.z);
                topY = nb.size.y - sink;
                rowDepth = Mathf.Max(rowDepth, nb.size.z);
            }
            else
            {
                bool window = stem.IndexOf("window", System.StringComparison.OrdinalIgnoreCase) >= 0;
                float baseY = window ? 1f : 0f;               // a window sits 1 m above the floor, a door on it
                float wallW = Mathf.Max(r.width + 1f, 2f);
                float wallH = baseY + r.height + (window ? 0.9f : 0.5f);

                var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.name = "Wall_" + stem;
                wall.transform.SetParent(parent, false);
                wall.transform.localPosition = new Vector3(cx, wallH * 0.5f, rowZ + 0.2f);   // its front face is at rowZ
                wall.transform.localScale = new Vector3(wallW, wallH, 0.4f);

                // The leaf plane of the model (not the back of its box) stands 1.5 cm in front of the wall face (z = rowZ), the
                // rest of the model sinks into the wall, a frame that is deeper than 3.5 cm is squeezed in depth.
                inst.transform.localRotation = rot;
                inst.transform.localScale = r.scale;
                Vector3 held = Vector3.Scale(r.attach, r.scale);
                Vector3 pos = new Vector3(cx, 0f, rowZ) + Vector3.back * r.mountOut - rot * held;
                pos.y = baseY - b.min.y;
                inst.transform.localPosition = pos;
                topY = wallH;
                rowDepth = Mathf.Max(rowDepth, 0.4f);
            }

            Vector3 shown = flat ? nb.size : new Vector3(r.width, r.height, r.depth);
            float squeeze = Mathf.Min(r.scale.x, r.scale.z);
            string text = ShortName(stem) + "\n" + shown.x.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " x "
                + shown.y.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " x "
                + shown.z.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m"
                + (!flat && squeeze < 0.99f ? "\n(frame depth x" + squeeze.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ")" : "")
                + (hasMaterial ? "" : "\n(no textures)")
                + (unreadable ? "\n(front is a guess)" : "");
            MakeLabel(parent, labels, text, new Vector3(cx, topY + 0.8f, rowZ), cell - 0.2f, 4f);
        }
        return rowZ + rowDepth + rowGap;
    }

    // 0 = doors, 1 = windows, 2 = everything else (covers lying on the ground)
    static int PropGroup(string path)
    {
        string n = System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        if (n.Contains("door") || n.Contains("tuere")) return 0;
        if (n.Contains("window")) return 1;
        return 2;
    }

    // Puts the material that was made for the model on every renderer. A model without one keeps its own materials, except that a
    // material of the same name in "Usable props/materials" wins (the tuere), and the two flat colours of the square windows
    // (Window, Glass) become painted plaster and dark glass. Returns false if the model ended up with nothing textured or made.
    static bool ApplyPropMaterials(GameObject inst, string path, string stem)
    {
        Material single = MazeDecorSetup.LoadMaterial(stem);
        Material glass = MazeDecorSetup.LoadMaterial("DecorGlass");
        Material plaster = MazeDecorSetup.LoadMaterial("DecorPlaster");
        bool any = false;
        foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
        {
            Material[] cur = r.sharedMaterials;
            var mats = new Material[Mathf.Max(1, cur.Length)];
            for (int i = 0; i < mats.Length; i++)
            {
                Material own = i < cur.Length ? cur[i] : null;
                Material m = single;
                if (m == null && own != null)
                {
                    string n = own.name.ToLowerInvariant();
                    // The tuere's two FBX materials: "metal tuere innen" is the whole door leaf (the left door of the door_0001 sheet),
                    // "metal chromed" is the handle and lock.
                    if (stem.IndexOf("tuere", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        m = MazeDecorSetup.LoadMaterial(n.Contains("chromed") ? "TuereMetal" : "TuereDoor");
                    if (m == null) m = AssetDatabase.LoadAssetAtPath<Material>(PropsFolder + "/materials/" + own.name + ".mat");
                    if (m == null && n.StartsWith("glass")) m = glass;
                    else if (m == null && n.StartsWith("window")) m = plaster;
                }
                mats[i] = m != null ? m : own;
                if (mats[i] != null && (m != null || HasColourTexture(mats[i]))) any = true;
            }
            r.sharedMaterials = mats;
        }
        return any;
    }

    // +1 if the wider end of a flat piece is at its top, -1 if it is at the bottom, 0 if both ends look alike or the mesh cannot be read.
    static int WiderEnd(GameObject inst)
    {
        var pts = new List<Vector3>();
        foreach (MeshFilter mf in inst.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh m = mf.sharedMesh;
            if (m == null || !m.isReadable) continue;
            foreach (Vector3 v in m.vertices)
                pts.Add(inst.transform.InverseTransformPoint(mf.transform.TransformPoint(v)));
        }
        if (pts.Count == 0) return 0;
        float minY = float.MaxValue, maxY = float.MinValue, minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (Vector3 p in pts)
        {
            minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y);
            minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
            minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
        }
        float h = maxY - minY;
        if (h < 0.001f) return 0;
        float cx = (minX + maxX) * 0.5f, cz = (minZ + maxZ) * 0.5f;
        float topR = 0f, botR = 0f;
        foreach (Vector3 p in pts)
        {
            float rr = new Vector2(p.x - cx, p.z - cz).magnitude;
            if (p.y > maxY - h * 0.2f) topR = Mathf.Max(topR, rr);
            else if (p.y < minY + h * 0.2f) botR = Mathf.Max(botR, rr);
        }
        if (topR > botR * 1.05f) return 1;
        if (botR > topR * 1.05f) return -1;
        return 0;
    }

    static Bounds RotatedBounds(Bounds b, Quaternion q)
    {
        var r = new Bounds(q * b.center, Vector3.zero);
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = b.center + new Vector3(
                ((i & 1) == 0 ? -1f : 1f) * b.extents.x,
                ((i & 2) == 0 ? -1f : 1f) * b.extents.y,
                ((i & 4) == 0 ? -1f : 1f) * b.extents.z);
            r.Encapsulate(q * corner);
        }
        return r;
    }

    // "Old_Wooden_Door_wbdjciudw_High" -> "Old_Wooden_Door"
    static string ShortName(string stem)
    {
        return System.Text.RegularExpressions.Regex.Replace(stem, "_[a-z0-9]{7,10}_(Mid|High|Low)$", "");
    }

    static void MakeLabel(Transform parent, List<Transform> labels, string text, Vector3 pos, float width, float maxSize)
    {
        var label = new GameObject("Label_" + text.Split('\n')[0]);
        label.transform.SetParent(parent, false);
        label.transform.localPosition = pos;
        var tmp = label.AddComponent<TextMeshPro>();
        tmp.text = text;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.enableAutoSizing = true;
        tmp.fontSizeMin = 1f;
        tmp.fontSizeMax = maxSize;
        tmp.color = Color.white;
        tmp.rectTransform.sizeDelta = new Vector2(width, 1.6f);
        labels.Add(label.transform);
    }
}
#endif
