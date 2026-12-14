#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Tools > Build Material Showcase Scene
/// Creates Assets/Scenes/MaterialShowcase.unity with one labelled cube per material
/// found under MaterialFolder, in a grid you can fly around in Play mode.
/// </summary>
public static class MaterialShowcaseBuilder
{
    const string MaterialFolder = "Assets/Pruned Assets/Materials";
    const string ScenePath = "Assets/Scenes/MaterialShowcase.unity";
    const float Spacing = 4f;
    const float CubeSize = 2.5f;

    [MenuItem("Tools/Build Material Showcase Scene")]
    public static void Build()
    {
        string[] paths = AssetDatabase.FindAssets("t:Material", new[] { MaterialFolder })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Distinct()
            .OrderBy(p => p, System.StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (paths.Length == 0)
        {
            EditorUtility.DisplayDialog("Material Showcase", "No materials found in " + MaterialFolder, "OK");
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
            cam.transform.position = new Vector3(gridW * 0.5f, 3f, -8f);
            cam.transform.rotation = Quaternion.Euler(10f, 0f, 0f);
            var fly = cam.gameObject.GetComponent<ShowcaseFlyCam>();
            if (fly == null) fly = cam.gameObject.AddComponent<ShowcaseFlyCam>();
            fly.labels = labels.ToArray();
        }

        EditorSceneManager.SaveScene(scene, ScenePath);
        Debug.Log($"Material showcase: {paths.Length} cubes saved to {ScenePath}");
        EditorUtility.DisplayDialog("Material Showcase",
            $"{paths.Length} cubes created.\nPress Play, then fly with WASD, Q/E and mouse (Shift = fast, Esc = free the cursor).", "OK");
    }
}
#endif
