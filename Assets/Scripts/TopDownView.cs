using UnityEngine;

/// <summary>
/// Straight-down, orthographic overview of the whole city on Display 2: no perspective, so every street, block and
/// courtyard shows at true proportions, like a map. Display 1 stays the player's view.
/// In the Editor: in the Game window, pick "Display 2" in the dropdown at the top left (open a second Game tab
/// with Add Tab > Game to see both at once). In a build, connect a second monitor.
/// It only exists in the Editor and in Development Builds, so participants never get it.
/// Nothing needs to be added to the scene: it creates itself next to the MazeCityGenerator.
/// </summary>
public class TopDownView : MonoBehaviour
{
    const int TargetDisplay = 1;     // 0 = Display 1, 1 = Display 2
    const float Padding = 1.04f;     // a little margin around the city
    const float CameraHeight = 200f; // above every roof, including towers
    const int MarkerLayer = 31;      // only the top camera draws the player marker
    const int HazeLayer = 30;        // alley mist and steam: only the player camera draws them

    MazeCityGenerator maze;
    Camera cam;
    Camera player;
    Transform marker, spawn;
    Material blue, gold, outline;
    Mesh arrowMesh, ringMesh;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (FindFirstObjectByType<MazeCityGenerator>() == null) return;
        new GameObject("TopDownView").AddComponent<TopDownView>();
    }
#endif

    void Awake()
    {
        maze = FindFirstObjectByType<MazeCityGenerator>();

        var camObject = new GameObject("TopDownCamera");
        camObject.transform.SetParent(transform, false);
        camObject.transform.rotation = Quaternion.Euler(90f, 0f, 0f); // looking straight down, north (+z) is up on screen
        cam = camObject.AddComponent<Camera>();
        cam.orthographic = true;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.10f, 0.10f, 0.11f);
        cam.nearClipPlane = 1f;
        cam.farClipPlane = CameraHeight + 50f;
        cam.targetDisplay = TargetDisplay;
        cam.cullingMask &= ~(1 << HazeLayer);   // keep the map clear of the alley mist

        // A second monitor has to be switched on in a build (the Editor shows it in the Game window)
        if (Display.displays.Length > TargetDisplay) Display.displays[TargetDisplay].Activate();

        BuildMarkers();
    }

    void Update()
    {
        if (maze == null) return;

        Bounds b = maze.CityBounds;
        float aspect = cam.aspect > 0.01f ? cam.aspect : 16f / 9f;
        cam.orthographicSize = Mathf.Max(b.extents.z, b.extents.x / aspect) * Padding;   // whole city in view, any window shape
        cam.transform.position = new Vector3(b.center.x, CameraHeight, b.center.z);

        // The player camera must not draw the marker (it hangs high in the sky)
        Camera main = Camera.main;
        if (main != null && main != player)
        {
            player = main;
            player.cullingMask &= ~(1 << MarkerLayer);
        }
        float pixel = 2f * cam.orthographicSize / Mathf.Max(1, cam.pixelHeight);
        if (spawn == null || marker == null) return;
        Vector3 start = maze.transform.TransformPoint(maze.TilePos(maze.StartTile.x, maze.StartTile.y));
        spawn.position = new Vector3(start.x, CameraHeight - 22f, start.z);
        spawn.localScale = new Vector3(pixel, 1, pixel);
        marker.gameObject.SetActive(player != null);
        if (player != null)
        {
            Vector3 p = player.transform.position;
            marker.position = new Vector3(p.x, CameraHeight - 20f, p.z);
            marker.rotation = Quaternion.Euler(0f, player.transform.eulerAngles.y, 0f);
            marker.localScale = spawn.localScale;
        }
    }

    // Flat map symbols in pixel units. No colliders, shadows or world-space UI.
    void BuildMarkers()
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        blue = new Material(sh) { color = new Color(0.19f, 0.75f, 1f) };
        gold = new Material(sh) { color = new Color(1f, 0.77f, 0.2f) };
        outline = new Material(sh) { color = new Color(0.04f, 0.07f, 0.1f) };

        Transform Symbol(Mesh mesh, Material fill)
        {
            var go = new GameObject(mesh.name) { layer = MarkerLayer };
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = new[] { outline, fill };
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go.transform;
        }

        arrowMesh = new Mesh { name = "PlayerMarker" };
        arrowMesh.vertices = new[] {
            new Vector3(0,0,8), new Vector3(6,0,-6), new Vector3(0,0,-3), new Vector3(-6,0,-6),
            new Vector3(0,0.1f,5.5f), new Vector3(4,0.1f,-4), new Vector3(0,0.1f,-2), new Vector3(-4,0.1f,-4)
        };
        arrowMesh.subMeshCount = 2;
        arrowMesh.SetTriangles(new[] { 0,1,2, 0,2,3 }, 0);
        arrowMesh.SetTriangles(new[] { 4,5,6, 4,6,7 }, 1);
        marker = Symbol(arrowMesh, blue);

        // A hollow centre leaves the arrow visible while standing at spawn.
        const int steps = 40;
        var vertices = new Vector3[steps * 4];
        var indices = new int[steps * 6];
        for (int i = 0; i < steps; i++)
        {
            float angle = 2f * Mathf.PI * i / steps;
            Vector3 dir = new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle));
            int a = 4 * i, b = 4 * ((i + 1) % steps);
            vertices[a] = dir * 8;
            vertices[a+1] = dir * 12;
            vertices[a+2] = dir * 9 + Vector3.up * 0.1f;
            vertices[a+3] = dir * 11 + Vector3.up * 0.1f;
            int k = i * 6;
            indices[k] = a; indices[k+1] = a+1; indices[k+2] = b+1;
            indices[k+3] = a; indices[k+4] = b+1; indices[k+5] = b;
        }
        ringMesh = new Mesh { name = "SpawnMarker", vertices = vertices, subMeshCount = 2 };
        ringMesh.SetTriangles(indices, 0);
        for (int i = 0; i < indices.Length; i++) indices[i] += 2;
        ringMesh.SetTriangles(indices, 1);
        spawn = Symbol(ringMesh, gold);
    }

    void OnDestroy()
    {
        Destroy(arrowMesh);
        Destroy(ringMesh);
        Destroy(blue);
        Destroy(gold);
        Destroy(outline);
    }
}
