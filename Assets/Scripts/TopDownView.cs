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
    Transform marker;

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

        marker = BuildMarker();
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
        if (player != null)
        {
            Vector3 p = player.transform.position;
            marker.position = new Vector3(p.x, CameraHeight - 20f, p.z);
            marker.rotation = Quaternion.Euler(0f, player.transform.eulerAngles.y, 0f);
        }
    }

    // Blue dot with a nose that shows where the player is and which way they look
    Transform BuildMarker()
    {
        var root = new GameObject("PlayerMarker");
        root.transform.SetParent(transform, false);

        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        var mat = new Material(sh) { color = new Color(0.2f, 0.6f, 1f) };

        var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        disc.name = "Dot";
        Destroy(disc.GetComponent<Collider>());
        disc.transform.SetParent(root.transform, false);
        disc.transform.localScale = new Vector3(9f, 0.1f, 9f);
        disc.GetComponent<Renderer>().sharedMaterial = mat;

        var nose = GameObject.CreatePrimitive(PrimitiveType.Cube);
        nose.name = "Nose";
        Destroy(nose.GetComponent<Collider>());
        nose.transform.SetParent(root.transform, false);
        nose.transform.localPosition = new Vector3(0f, 0f, 7f);
        nose.transform.localScale = new Vector3(3f, 0.1f, 8f);
        nose.GetComponent<Renderer>().sharedMaterial = mat;

        disc.layer = MarkerLayer;
        nose.layer = MarkerLayer;
        return root.transform;
    }
}
