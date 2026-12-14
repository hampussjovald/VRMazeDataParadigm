#if UNITY_EDITOR
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools > Repair Converted Materials
/// After "Convert to URP" some materials lost their colour (Albedo) texture and turn white.
/// For every material in MaterialFolder with an empty _BaseMap this finds the matching
/// *_Albedo / *_Diffuse texture next to its normal / AO / metallic / height map and assigns it.
/// Materials that still use a non-URP shader are switched to URP/Lit first.
/// </summary>
public static class MaterialRepair
{
    const string MaterialFolder = "Assets/Pruned Assets/Materials";
    static readonly string[] SourceProps = { "_BumpMap", "_OcclusionMap", "_MetallicGlossMap", "_ParallaxMap", "_BaseMap", "_MainTex" };
    static readonly string[] Suffixes = { "Albedo", "Diffuse", "BaseColor", "Color" };
    static readonly string[] Extensions = { ".png", ".jpg", ".tga", ".tif", ".psd" };

    [MenuItem("Tools/Repair Converted Materials")]
    public static void Repair()
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null)
        {
            EditorUtility.DisplayDialog("Repair Materials", "URP/Lit shader not found. Is this a URP project?", "OK");
            return;
        }

        string[] paths = AssetDatabase.FindAssets("t:Material", new[] { MaterialFolder })
            .Select(AssetDatabase.GUIDToAssetPath).Distinct().ToArray();

        int switched = 0, repaired = 0, alreadyOk = 0;
        var missing = new System.Collections.Generic.List<string>();

        foreach (var path in paths)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) continue;

            if (mat.shader != lit)
            {
                Texture oldMain = mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : null;
                Color oldCol = mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white;
                Texture oldBump = mat.HasProperty("_BumpMap") ? mat.GetTexture("_BumpMap") : null;
                mat.shader = lit;
                if (oldMain != null) mat.SetTexture("_BaseMap", oldMain);
                if (oldBump != null) mat.SetTexture("_BumpMap", oldBump);
                mat.SetColor("_BaseColor", oldCol);
                switched++;
            }

            if (mat.GetTexture("_BaseMap") != null) { alreadyOk++; continue; }

            Texture2D albedo = FindAlbedo(mat);
            if (albedo != null)
            {
                mat.SetTexture("_BaseMap", albedo);
                mat.SetColor("_BaseColor", Color.white);
                if (mat.GetTexture("_BumpMap") != null) mat.EnableKeyword("_NORMALMAP");
                EditorUtility.SetDirty(mat);
                repaired++;
            }
            else missing.Add(mat.name);
        }

        AssetDatabase.SaveAssets();
        Debug.Log($"Repair Materials: {paths.Length} materials. Shader switched: {switched}. Albedo restored: {repaired}. Already fine: {alreadyOk}. Still without a texture: {missing.Count}"
                  + (missing.Count > 0 ? "\n" + string.Join(", ", missing) : ""));
        EditorUtility.DisplayDialog("Repair Materials",
            $"Albedo restored: {repaired}\nShader switched: {switched}\nAlready fine: {alreadyOk}\nStill white: {missing.Count}\n(names are in the Console)", "OK");
    }

    static Texture2D FindAlbedo(Material mat)
    {
        foreach (var prop in SourceProps)
        {
            if (!mat.HasProperty(prop)) continue;
            var tex = mat.GetTexture(prop);
            if (tex == null) continue;

            string p = AssetDatabase.GetAssetPath(tex);
            if (string.IsNullOrEmpty(p)) continue;
            string dir = Path.GetDirectoryName(p).Replace('\\', '/');
            string name = Path.GetFileNameWithoutExtension(p);
            int us = name.LastIndexOf('_');
            if (us < 0) continue;
            string stem = name.Substring(0, us);

            foreach (var suffix in Suffixes)
                foreach (var ext in Extensions)
                {
                    var t = AssetDatabase.LoadAssetAtPath<Texture2D>($"{dir}/{stem}_{suffix}{ext}");
                    if (t != null) return t;
                }
        }
        return null;
    }
}
#endif
