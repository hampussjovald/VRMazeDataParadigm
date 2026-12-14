#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Tools > Apply City Look
/// Sets the road / sidewalk materials and the street dimensions on the MazeCityGenerator in the open scene.
/// Needs the materials made by Tools > Build Texture Showcase Scene.
/// Change the constants below to try other textures or sizes, then run it again.
/// </summary>
public static class ApplyCityLook
{
    const string RoadMaterialPath = "Assets/Materials/TextureSets/asphalt_a_e37ff925.mat";
    const string SidewalkMaterialPath = "Assets/Materials/TextureSets/Airport_pavement_0001.mat";
    const float TileSize = 9f;        // asphalt width in metres
    const float SidewalkInset = 2.5f; // sidewalk width in metres

    [MenuItem("Tools/Apply City Look")]
    public static void Apply()
    {
        var gen = Object.FindFirstObjectByType<MazeCityGenerator>();
        if (gen == null)
        {
            EditorUtility.DisplayDialog("Apply City Look", "No MazeCityGenerator in the open scene. Open MazeStudy.unity first.", "OK");
            return;
        }

        var road = AssetDatabase.LoadAssetAtPath<Material>(RoadMaterialPath);
        var walk = AssetDatabase.LoadAssetAtPath<Material>(SidewalkMaterialPath);
        if (road == null || walk == null)
        {
            EditorUtility.DisplayDialog("Apply City Look",
                "Material not found:\n" + (road == null ? RoadMaterialPath + "\n" : "") + (walk == null ? SidewalkMaterialPath : "") +
                "\nRun Tools > Build Texture Showcase Scene first.", "OK");
            return;
        }

        var so = new SerializedObject(gen);
        so.FindProperty("roadMaterial").objectReferenceValue = road;
        so.FindProperty("sidewalkMaterial").objectReferenceValue = walk;
        so.FindProperty("tileSize").floatValue = TileSize;
        so.FindProperty("sidewalkInset").floatValue = SidewalkInset;
        so.ApplyModifiedProperties();

        EditorSceneManager.MarkSceneDirty(gen.gameObject.scene);
        Debug.Log($"City look applied: road = {road.name}, sidewalk = {walk.name}, tile {TileSize} m, sidewalk {SidewalkInset} m. Save the scene (Ctrl+S).");
    }
}
#endif
