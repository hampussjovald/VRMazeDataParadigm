#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Tools > Build Texture Showcase Scene
/// Finds every texture set (files ending in _Albedo) under TextureFolder, creates a URP/Lit material
/// for each one (Albedo + Normal + AO) in Assets/Materials/TextureSets, and builds
/// Assets/Scenes/TextureShowcase.unity with one labelled cube per set. Press Play to fly around.
/// </summary>
public static class TextureShowcaseBuilder
{
    const string TextureFolder = "Assets/Pruned Assets/Materials";
    const string AirportRoot = "Assets/Pruned Assets/Airport Props mm";
    const string AirportTextureFolder = "Assets/Pruned Assets/Airport Props mm/Textures";
    const string OutFolder = "Assets/Materials/TextureSets";
    const string ScenePath = "Assets/Scenes/TextureShowcase.unity";
    const float Spacing = 4f;
    const float CubeSize = 2.5f;
    static readonly string[] Exts = { ".png", ".jpg", ".tga", ".tif", ".bmp" };

    class Entry { public string albedo, normal, ao, matName, label; }

    [MenuItem("Tools/Build Texture Showcase Scene")]
    public static void Build()
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null)
        {
            EditorUtility.DisplayDialog("Texture Showcase", "URP/Lit shader not found. Is this a URP project?", "OK");
            return;
        }

        var entries = new List<Entry>();

        // Texture sets: <name>_Albedo + _Normal + _AO
        foreach (var apath in AssetDatabase.FindAssets("t:Texture2D", new[] { TextureFolder })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => Path.GetFileNameWithoutExtension(p).EndsWith("_Albedo"))
            .Distinct().OrderBy(p => p, System.StringComparer.OrdinalIgnoreCase))
        {
            string dir = Path.GetDirectoryName(apath).Replace('\\', '/');
            string aname = Path.GetFileNameWithoutExtension(apath);
            string stem = aname.Substring(0, aname.Length - "_Albedo".Length);
            entries.Add(new Entry
            {
                albedo = apath,
                normal = FindSibling(dir, stem, "Normal"),
                ao = FindSibling(dir, stem, "AO", "AmbientOcclusion"),
                matName = stem,
                label = Regex.Replace(stem, "_[0-9a-fA-F]{8}$", "")
            });
        }
        int setCount = entries.Count;

        // Airport Props textures: base colour maps only (skip _normal, _maskmap, _emission, ...)
        int propTexturesRemoved = 0;
        if (AssetDatabase.IsValidFolder(AirportTextureFolder))
        {
            // Textures that any prop model / prop material actually uses are NOT surface textures
            var report = new List<string>();
            HashSet<string> propTextures = CollectPropTextures(report);
            string reportPath = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "PropTextureMap.txt");
            File.WriteAllLines(reportPath, report);

            foreach (var apath in AssetDatabase.FindAssets("t:Texture2D", new[] { AirportTextureFolder })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p =>
                {
                    bool isProp = propTextures.Contains(p);
                    if (isProp && !Regex.IsMatch(Path.GetFileNameWithoutExtension(p), "_(normal|maskmap|emission|trans|bump)$", RegexOptions.IgnoreCase))
                        propTexturesRemoved++;
                    return !isProp;
                })
                .Where(p => !Regex.IsMatch(Path.GetFileNameWithoutExtension(p), "_(normal|maskmap|emission|trans|bump)$", RegexOptions.IgnoreCase))
                .Distinct().OrderBy(p => p, System.StringComparer.OrdinalIgnoreCase))
            {
                string dir = Path.GetDirectoryName(apath).Replace('\\', '/');
                string stem = Path.GetFileNameWithoutExtension(apath);
                entries.Add(new Entry
                {
                    albedo = apath,
                    normal = FindSibling(dir, stem, "normal"),
                    matName = "Airport_" + stem,
                    label = "AP " + stem
                });
            }
        }

        if (entries.Count == 0)
        {
            EditorUtility.DisplayDialog("Texture Showcase", "No textures found.", "OK");
            return;
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        EnsureFolder(OutFolder);
        var mats = new List<Material>();
        var labelNames = new List<string>();

        try
        {
            for (int i = 0; i < entries.Count; i++)
            {
                var en = entries[i];
                EditorUtility.DisplayProgressBar("Texture Showcase", en.label, i / (float)entries.Count);

                var albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(en.albedo);
                if (en.normal != null) MakeNormalMap(en.normal);
                var normal = en.normal != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(en.normal) : null;
                var ao = en.ao != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(en.ao) : null;

                string matPath = $"{OutFolder}/{en.matName}.mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null)
                {
                    mat = new Material(lit);
                    AssetDatabase.CreateAsset(mat, matPath);
                }
                else mat.shader = lit;

                mat.SetTexture("_BaseMap", albedo);
                mat.SetColor("_BaseColor", Color.white);
                if (normal != null) { mat.SetTexture("_BumpMap", normal); mat.EnableKeyword("_NORMALMAP"); }
                if (ao != null) { mat.SetTexture("_OcclusionMap", ao); mat.EnableKeyword("_OCCLUSIONMAP"); }
                mat.SetFloat("_Metallic", 0f);
                mat.SetFloat("_Smoothness", 0.25f);
                EditorUtility.SetDirty(mat);

                mats.Add(mat);
                labelNames.Add(en.label);
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        AssetDatabase.SaveAssets();

        // ---- scene ----
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        var root = new GameObject("Textures");
        int cols = Mathf.CeilToInt(Mathf.Sqrt(mats.Count));
        int rows = Mathf.CeilToInt(mats.Count / (float)cols);
        float gridW = (cols - 1) * Spacing;
        float gridD = (rows - 1) * Spacing;
        var labels = new List<Transform>();

        for (int i = 0; i < mats.Count; i++)
        {
            Vector3 pos = new Vector3((i % cols) * Spacing, CubeSize * 0.5f, (i / cols) * Spacing);

            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = labelNames[i];
            cube.transform.SetParent(root.transform, false);
            cube.transform.localPosition = pos;
            cube.transform.localScale = Vector3.one * CubeSize;
            cube.GetComponent<Renderer>().sharedMaterial = mats[i];

            var label = new GameObject("Label_" + labelNames[i]);
            label.transform.SetParent(root.transform, false);
            label.transform.localPosition = new Vector3(pos.x, CubeSize + 0.6f, pos.z);
            var tmp = label.AddComponent<TextMeshPro>();
            tmp.text = labelNames[i];
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 1f;
            tmp.fontSizeMax = 4f;
            tmp.color = Color.white;
            tmp.rectTransform.sizeDelta = new Vector2(Spacing - 0.2f, 1f);
            labels.Add(label.transform);
        }

        var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ground.name = "Ground";
        ground.transform.SetParent(root.transform, false);
        ground.transform.localPosition = new Vector3(gridW * 0.5f, -0.05f, gridD * 0.5f);
        ground.transform.localScale = new Vector3(gridW + 40f, 0.1f, gridD + 40f);

        var cam = Camera.main;
        if (cam != null)
        {
            cam.orthographic = false;
            cam.fieldOfView = 70f;
            cam.farClipPlane = 500f;
            cam.transform.position = new Vector3(gridW * 0.5f, 3f, -8f);
            cam.transform.rotation = Quaternion.Euler(10f, 0f, 0f);
            var fly = cam.gameObject.GetComponent<ShowcaseFlyCam>();
            if (fly == null) fly = cam.gameObject.AddComponent<ShowcaseFlyCam>();
            fly.labels = labels.ToArray();
        }

        EditorSceneManager.SaveScene(scene, ScenePath);
        Debug.Log($"Texture showcase: {mats.Count} cubes saved to {ScenePath}, materials in {OutFolder}");
        EditorUtility.DisplayDialog("Texture Showcase",
            $"{mats.Count} cubes created ({setCount} texture sets + {mats.Count - setCount} airport surface textures).\n{propTexturesRemoved} prop textures were left out (list: PropTextureMap.txt in the project folder).\nMaterials are in {OutFolder}.\nPress Play, then fly with WASD, Q/E and mouse (Shift = fast, Esc = free the cursor).", "OK");
    }

    // Which textures belong to props? Ask Unity: every texture a prop model, prefab or prop material depends on.
    static HashSet<string> CollectPropTextures(List<string> report)
    {
        var set = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        var assets = new List<string>();
        foreach (var type in new[] { "t:Model", "t:Prefab", "t:Material" })
            assets.AddRange(AssetDatabase.FindAssets(type, new[] { AirportRoot }).Select(AssetDatabase.GUIDToAssetPath));

        report.Add("Prop -> materials -> textures (from Unity's dependency data)");
        report.Add("");
        foreach (var path in assets.Distinct().OrderBy(a => a, System.StringComparer.OrdinalIgnoreCase))
        {
            string[] deps = AssetDatabase.GetDependencies(path, true);
            var texs = deps.Where(d => AssetDatabase.GetMainAssetTypeAtPath(d) == typeof(Texture2D)).ToList();
            foreach (var t in texs) set.Add(t);

            if (path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase))
            {
                var mats = deps.Where(d => d.EndsWith(".mat", System.StringComparison.OrdinalIgnoreCase))
                               .Select(x => Path.GetFileNameWithoutExtension(x));
                report.Add($"{Path.GetFileNameWithoutExtension(path)}  ->  materials: {string.Join(", ", mats)}  |  textures: {string.Join(", ", texs.Select(x => Path.GetFileName(x)))}");
            }
        }
        return set;
    }

    static string FindSibling(string dir, string stem, params string[] suffixes)
    {
        foreach (var s in suffixes)
            foreach (var e in Exts)
            {
                string p = $"{dir}/{stem}_{s}{e}";
                if (AssetDatabase.LoadAssetAtPath<Texture2D>(p) != null) return p;
            }
        return null;
    }

    static void MakeNormalMap(string path)
    {
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp != null && imp.textureType != TextureImporterType.NormalMap)
        {
            imp.textureType = TextureImporterType.NormalMap;
            imp.SaveAndReimport();
        }
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
#endif
