#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// AssetDatabase is unavailable in a player. Resolve the same default models
// on the temporary build scene without writing overrides to the source scene.
sealed class MazeDecorBuildDefaults : UnityEditor.Build.IProcessSceneWithReport
{
    public int callbackOrder => 0;

    public void OnProcessScene(UnityEngine.SceneManagement.Scene scene, UnityEditor.Build.Reporting.BuildReport report)
    {
        if (report == null) return;
        foreach (GameObject root in scene.GetRootGameObjects())
        foreach (MazeCityGenerator city in root.GetComponentsInChildren<MazeCityGenerator>(true))
        {
            if (!city.decorEnabled) continue;
            if (city.decorWindows == null || city.decorWindows.Length == 0)
                city.decorWindows = MazeDecorDefaults.Load(MazeDecorDefaults.Windows);
            if (city.decorDoors == null || city.decorDoors.Length == 0)
                city.decorDoors = MazeDecorDefaults.Load(MazeDecorDefaults.Doors);
            if (city.facadeDetailsEnabled && (city.squareWindows == null || city.squareWindows.Length == 0))
                city.squareWindows = MazeDecorDefaults.Load(MazeDecorDefaults.SquareWindows);
        }
    }
}

/// <summary>
/// Tools > Set Up City Decor
/// Makes the materials for the models in "Assets/Pruned Assets/Usable props" (URP Lit, from the textures that sit next to
/// every model: BaseColor, Normal, AO), marks their normal maps as normal maps (and the AO maps as linear) and turns on
/// Read/Write for the models, so the city can tell which side of a window is the front.
/// The materials go to Assets/Materials/Decor. A material that already exists is never changed.
/// It also runs by itself when the project is opened or the scripts are compiled, so normally there is nothing to click.
/// The models that the city uses are listed in MazeDecorDefaults (MazeCityDecor.cs); every other model of the folder gets
/// a material as well (for the Material Showcase scene). The door pack has one material per door and per frame.
/// </summary>
public static class MazeDecorSetup
{
    static readonly string[] Resolutions = { "4K", "2K", "8K", "1K" };
    static readonly string[] Extensions = { ".jpg", ".png" };
    static readonly string[] PackParts = { "Door-01", "DoorFrame-01", "Door-02", "DoorFrame-02" };

    static int madeMaterials;
    static int fixedAssets;

    [InitializeOnLoadMethod]
    static void AutoSetup()
    {
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            Run(false);
        };
    }

    [MenuItem("Tools/Set Up City Decor")]
    static void RunFromMenu()
    {
        Run(true);
    }

    /// <summary>Makes every material that is still missing (used by the Material Showcase builder).</summary>
    public static void SetUpAll()
    {
        Run(false);
    }

    /// <summary>The material made for a model (file name without .fbx), or for a part of the door pack ("DoorPack_Door-01").</summary>
    public static Material LoadMaterial(string name)
    {
        return AssetDatabase.LoadAssetAtPath<Material>(MazeDecorDefaults.MaterialFolder + "/" + name + ".mat");
    }

    static void Run(bool verbose)
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null)
        {
            if (verbose) Debug.LogWarning("City decor: the URP/Lit shader was not found. Is this a URP project?");
            return;
        }

        madeMaterials = 0;
        fixedAssets = 0;
        MakeGlass(lit);
        MakeDark(lit);
        MakePlaster(lit);
        var done = new HashSet<string>();
        foreach (MazeDecorDefaults.Entry e in MazeDecorDefaults.Windows) { SetUp(e.file, e.smoothness, lit); done.Add(e.file); }
        foreach (MazeDecorDefaults.Entry e in MazeDecorDefaults.Doors) { SetUp(e.file, e.smoothness, lit); done.Add(e.file); }

        foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { MazeDecorDefaults.Folder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (path.IndexOf("door-pack-free", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                SetUpPack(path, lit);
                continue;
            }
            string stem = System.IO.Path.GetFileNameWithoutExtension(path);
            if (done.Add(stem)) SetUp(stem, 0.3f, lit);
        }

        if (madeMaterials > 0 || fixedAssets > 0)
        {
            AssetDatabase.SaveAssets();
            Debug.Log("City decor: " + madeMaterials + " materials made in " + MazeDecorDefaults.MaterialFolder + ", " + fixedAssets + " import settings corrected (normal maps, Read/Write).");
        }
        else if (verbose)
        {
            Debug.Log("City decor: nothing to do, the materials and textures are already set up.");
        }
    }

    static void MakeReadable(string modelPath)
    {
        var mi = AssetImporter.GetAtPath(modelPath) as ModelImporter;
        // Old FBX files (tuere.fbx is FBX 6.1) carry cameras and lights. Those would render over the walk-around camera, so never import them.
        if (mi != null && (!mi.isReadable || mi.importCameras || mi.importLights))
        {
            mi.isReadable = true;
            mi.importCameras = false;
            mi.importLights = false;
            mi.SaveAndReimport();
            fixedAssets++;
        }
    }

    static void SetUp(string file, float smoothness, Shader lit)
    {
        string model = MazeDecorDefaults.Folder + "/" + file + ".fbx";
        if (AssetDatabase.LoadMainAssetAtPath(model) == null) return;
        MakeReadable(model);

        string basePath = FindTexture(file, "BaseColor");
        string normalPath = FindTexture(file, "Normal");
        string aoPath = FindTexture(file, "AO");
        MakeMaterial(file, basePath, normalPath, aoPath, smoothness, lit);
    }

    // The door pack: models in .../source, textures in .../textures, named <part>_BaseColor.jpg and <part>_Normal.jpg
    static void SetUpPack(string modelPath, Shader lit)
    {
        MakeReadable(modelPath);
        string packRoot = System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(modelPath)).Replace('\\', '/');
        foreach (string part in PackParts)
        {
            string basePath = packRoot + "/textures/" + part + "_BaseColor.jpg";
            string normalPath = packRoot + "/textures/" + part + "_Normal.jpg";
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(basePath) == null) continue;
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath) == null) normalPath = null;
            MakeMaterial("DoorPack_" + part, basePath, normalPath, null, 0.3f, lit);
        }
    }

    // The glass of the windows (see MazeDecorMount.SplitGlass): dark and smooth, so it reflects the sky a little and does not look
    // like the wall behind it. Opaque, so it costs nothing extra.
    static void MakeGlass(Shader lit)
    {
        string matPath = MazeDecorDefaults.MaterialFolder + "/DecorGlass.mat";
        if (AssetDatabase.LoadAssetAtPath<Material>(matPath) != null) return;
        if (!AssetDatabase.IsValidFolder(MazeDecorDefaults.MaterialFolder))
            AssetDatabase.CreateFolder("Assets/Materials", "Decor");
        var m = new Material(lit);
        m.name = "DecorGlass";
        m.SetColor("_BaseColor", new Color(0.045f, 0.065f, 0.09f, 1f));
        m.SetFloat("_Metallic", 0f);
        m.SetFloat("_Smoothness", 0.95f);
        m.SetFloat("_Cull", 0f);
        AssetDatabase.CreateAsset(m, matPath);
        madeMaterials++;
    }

    // What shows through the holes of a door (broken wood): dark and matte.
    static void MakeDark(Shader lit)
    {
        string matPath = MazeDecorDefaults.MaterialFolder + "/DecorDark.mat";
        if (AssetDatabase.LoadAssetAtPath<Material>(matPath) != null) return;
        if (!AssetDatabase.IsValidFolder(MazeDecorDefaults.MaterialFolder))
            AssetDatabase.CreateFolder("Assets/Materials", "Decor");
        var m = new Material(lit);
        m.name = "DecorDark";
        m.SetColor("_BaseColor", new Color(0.02f, 0.02f, 0.025f, 1f));
        m.SetFloat("_Metallic", 0f);
        m.SetFloat("_Smoothness", 0.15f);
        m.SetFloat("_Cull", 0f);
        AssetDatabase.CreateAsset(m, matPath);
        madeMaterials++;
    }

    // The frame of the square windows (their model has only two flat colours, Window and Glass): painted plaster. A warm off-white
    // paint colour, with the fine grain of a plaster texture of the project as a normal map. The colour is not a texture because
    // the UVs of these models are not laid out for a tiling texture. Made only if that texture exists.
    static void MakePlaster(Shader lit)
    {
        string matPath = MazeDecorDefaults.MaterialFolder + "/DecorPlaster.mat";
        if (AssetDatabase.LoadAssetAtPath<Material>(matPath) != null) return;
        const string normalPath = "Assets/Pruned Assets/Materials/ancientmudbrick2_1ea0d332_Normal.png";
        if (AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath) == null) return;
        FixImporter(normalPath, true);
        if (!AssetDatabase.IsValidFolder(MazeDecorDefaults.MaterialFolder))
            AssetDatabase.CreateFolder("Assets/Materials", "Decor");
        var m = new Material(lit);
        m.name = "DecorPlaster";
        m.SetColor("_BaseColor", new Color(0.80f, 0.77f, 0.70f, 1f));
        m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath));
        m.SetFloat("_BumpScale", 0.7f);
        m.EnableKeyword("_NORMALMAP");
        m.SetTextureScale("_BaseMap", new Vector2(2f, 2f));
        m.SetFloat("_Metallic", 0f);
        m.SetFloat("_Smoothness", 0.12f);
        AssetDatabase.CreateAsset(m, matPath);
        madeMaterials++;
    }

    static void MakeMaterial(string matName, string basePath, string normalPath, string aoPath, float smoothness, Shader lit)
    {
        if (normalPath != null) FixImporter(normalPath, true);
        if (aoPath != null) FixImporter(aoPath, false);

        string matPath = MazeDecorDefaults.MaterialFolder + "/" + matName + ".mat";
        if (AssetDatabase.LoadAssetAtPath<Material>(matPath) != null) return;
        if (basePath == null) return;

        if (!AssetDatabase.IsValidFolder(MazeDecorDefaults.MaterialFolder))
            AssetDatabase.CreateFolder("Assets/Materials", "Decor");

        var m = new Material(lit);
        m.name = matName;
        m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(basePath));
        m.SetColor("_BaseColor", Color.white);
        if (normalPath != null)
        {
            m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath));
            m.SetFloat("_BumpScale", 1f);
            m.EnableKeyword("_NORMALMAP");
        }
        if (aoPath != null)
        {
            m.SetTexture("_OcclusionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(aoPath));
            m.SetFloat("_OcclusionStrength", 1f);
            m.EnableKeyword("_OCCLUSIONMAP");
        }
        m.SetFloat("_Metallic", 0f);
        m.SetFloat("_Smoothness", smoothness);
        m.SetFloat("_Cull", 0f);   // both sides are drawn, so a model that faces the wrong way is still seen
        AssetDatabase.CreateAsset(m, matPath);
        madeMaterials++;
    }

    // Megascans names: <model>_<4K|2K|...>_<BaseColor|Normal|AO>.<jpg|png>
    static string FindTexture(string file, string map)
    {
        foreach (string res in Resolutions)
            foreach (string ext in Extensions)
            {
                string path = MazeDecorDefaults.Folder + "/" + file + "_" + res + "_" + map + ext;
                if (AssetDatabase.LoadAssetAtPath<Texture2D>(path) != null) return path;
            }
        return null;
    }

    static void FixImporter(string path, bool normalMap)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) return;
        bool dirty = false;
        if (normalMap)
        {
            if (ti.textureType != TextureImporterType.NormalMap)
            {
                ti.textureType = TextureImporterType.NormalMap;
                dirty = true;
            }
        }
        else if (ti.sRGBTexture)
        {
            ti.sRGBTexture = false;
            dirty = true;
        }
        if (dirty)
        {
            ti.SaveAndReimport();
            fixedAssets++;
        }
    }
}
#endif
