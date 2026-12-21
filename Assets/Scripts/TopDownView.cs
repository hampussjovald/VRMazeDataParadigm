using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Debug-only navigation. Display 1 shares a cached street plan between its
/// overview and minimap. Display 2 keeps its live orthographic view in the
/// Editor and development builds. All symbols are overlays, outside the scene.
/// </summary>
[DefaultExecutionOrder(100)]
public class TopDownView : MonoBehaviour
{
    MazeCityGenerator maze;
    Transform city;
    GameObject views;
    Canvas hud, second;
    Camera overview;
    RawImage frame, plan, shade;
    Text caption;
    RawImage[] targets;
    RawImage exitTarget;
    bool showThroughWalls;
    Symbols mapSymbols, secondSymbols;
    Texture2D streets, arrow, ring, coin, exit, locked;
    Bounds mapBounds, streetArea;
    bool mini;
    internal static bool FullMapOpen { get; private set; }
    int previousCount = -1;
    static readonly Color Ink = new Color32(12, 21, 31, 255);

    void Awake() => maze = GetComponent<MazeCityGenerator>();

    void LateUpdate()
    {
        if (!DesktopTestController.DebugActive || maze == null || maze.CityRoot == null)
        {
            Hide();
            return;
        }
        if (city != maze.CityRoot || views == null) Build();
        if (!views.activeSelf) views.SetActive(true);

        var keys = Keyboard.current;
        if (keys != null && keys.nKey.wasPressedThisFrame) mini = !mini;
        if (keys != null && keys.mKey.wasPressedThisFrame) FullMapOpen = !FullMapOpen;
        if (keys != null && keys.vKey.wasPressedThisFrame) showThroughWalls = !showThroughWalls;
        bool full = FullMapOpen;

        Camera player = Camera.main;
        Bounds bounds = mapBounds;
        if (bounds.size.x <= 0f || bounds.size.z <= 0f) return;
        if (overview != null)
        {
            float aspect = Mathf.Max(0.01f, overview.aspect);
            overview.orthographicSize = Mathf.Max(bounds.extents.z, bounds.extents.x / aspect) * 1.1f;
            overview.transform.position = bounds.center + Vector3.up * 200f;
            float pixels = second.pixelRect.height;
            secondSymbols.Place(maze, player, bounds.center, pixels / (2f * overview.orthographicSize),
                Mathf.Max(1f, pixels / 900f));
        }

        Vector2 screen = hud.pixelRect.size;
        if (screen.x < 1f || screen.y < 1f) return;
        float unit = Mathf.Clamp(Mathf.Min(screen.y / 800f, screen.x / 1100f), 0.8f, 2f);
        // Only the first-person overlay uses V. Map icons remain independent.
        void Project(RawImage marker, Transform target, float size)
        {
            bool show = showThroughWalls && !full && player != null && target != null;
            if (show)
            {
                Vector3 p = player.WorldToViewportPoint(target.position);
                show = p.z > player.nearClipPlane && p.x >= 0 && p.x <= 1 && p.y >= 0 && p.y <= 1;
                if (show)
                {
                    Vector2 uv = player.rect.position + Vector2.Scale(player.rect.size, new Vector2(p.x, p.y));
                    marker.rectTransform.anchoredPosition = Vector2.Scale(uv - Vector2.one * 0.5f, screen);
                    marker.rectTransform.sizeDelta = Vector2.one * (size * unit);
                }
            }
            marker.enabled = show;
        }
        for (int i = 0; i < targets.Length; i++)
        {
            var c = maze.Collectibles[i];
            Project(targets[i], Available(c) ? c.transform : null, 24f);
        }
        var goalMarker = maze.Goal;
        exitTarget.texture = goalMarker != null && goalMarker.IsLocked ? locked : exit;
        Project(exitTarget, goalMarker != null && goalMarker.isActiveAndEnabled ? goalMarker.transform : null, 32f);

        frame.gameObject.SetActive(mini || full);
        shade.enabled = full;
        if (!mini && !full) return;
        float side = Mathf.Min(screen.x * 0.32f, screen.y * 0.32f, 310f * unit);
        Vector2 size = Vector2.one * side;
        Vector3 centre = player != null ? player.transform.position : bounds.center;
        float scale = side / 72f;
        if (full)
        {
            centre = bounds.center;
            // The exit sits in the outer wall. Reserve space for its entire
            // marker, even at small Game view resolutions.
            float margin = 42f * unit;
            scale = Mathf.Max(0.01f, Mathf.Min((screen.x * 0.91f - margin) / bounds.size.x,
                                              (screen.y * 0.78f - margin) / bounds.size.z));
            size = new Vector2(bounds.size.x, bounds.size.z) * scale + Vector2.one * margin;
        }
        else
        {
            // Pan to the city limits, keeping a narrow outer margin for the
            // exit and the player. At spawn most of the panel would be empty.
            float inset = side * 0.5f / scale - 7f;
            Vector3 travel = Vector3.Max(Vector3.zero, bounds.extents - Vector3.one * inset);
            centre.x = Mathf.Clamp(centre.x, bounds.center.x - travel.x, bounds.center.x + travel.x);
            centre.z = Mathf.Clamp(centre.z, bounds.center.z - travel.z, bounds.center.z + travel.z);
        }
        float border = 4f * unit;
        float footer = 26f * unit;
        Vector2 panel = size + new Vector2(2f * border, 2f * border + footer);
        frame.rectTransform.sizeDelta = panel;
        frame.rectTransform.anchoredPosition = full ? Vector2.zero :
            (screen - panel) * 0.5f - Vector2.one * (16f * unit);
        plan.rectTransform.sizeDelta = size;
        plan.rectTransform.anchoredPosition = Vector2.up * (footer * 0.5f);
        Vector2 span = size / scale;
        plan.uvRect = new Rect((centre.x - streetArea.min.x - span.x * 0.5f) / streetArea.size.x,
                               (centre.z - streetArea.min.z - span.y * 0.5f) / streetArea.size.z,
                               span.x / streetArea.size.x, span.y / streetArea.size.z);
        int count = maze.CollectedCount;
        int state = full ? count : -2;
        if (previousCount != state)
        {
            string goal = maze.Goal != null && maze.Goal.IsLocked
                ? "<color=#FF6855>EXIT LOCKED</color>" : "<color=#75F473>EXIT OPEN</color>";
            caption.text = full
                ? $"NORTH UP     <color=#73FFDA>SPAWN</color>     <color=#FFC42C>COINS  {count}/{targets.Length}</color>     {goal}     M  CLOSE"
                : "NORTH UP     M  MAP     N  HIDE";
            previousCount = state;
        }
        caption.rectTransform.anchoredPosition = Vector2.down * (size.y * 0.5f);
        caption.rectTransform.sizeDelta = new Vector2(size.x, footer);
        caption.resizeTextMaxSize = Mathf.RoundToInt(13f * unit);
        mapSymbols.Place(maze, player, centre, scale, unit);
    }

    static bool Available(MazeCollectible c) => c != null && !c.collected && c.gameObject.activeInHierarchy;

    sealed class Symbols
    {
        readonly RawImage spawn, player, goal;
        readonly RawImage[] coins;
        readonly TopDownView owner;
        public Symbols(TopDownView view, Transform parent)
        {
            owner = view;
            spawn = Picture(parent, "Spawn", view.ring);
            goal = Picture(parent, "Exit", view.exit);
            coins = new RawImage[view.targets.Length];
            for (int i = 0; i < coins.Length; i++) coins[i] = Picture(parent, "Coin", view.coin);
            player = Picture(parent, "Player", view.arrow);
        }

        public void Place(MazeCityGenerator maze, Camera eye, Vector3 centre, float scale, float unit)
        {
            void Pin(RawImage image, Vector3 world, float size)
            {
                image.rectTransform.anchoredPosition = new Vector2(world.x - centre.x, world.z - centre.z) * scale;
                image.rectTransform.sizeDelta = Vector2.one * (unit * size);
            }
            Vector3 Tile(Vector2Int tile) => maze.transform.TransformPoint(maze.TilePos(tile.x, tile.y));
            Pin(spawn, Tile(maze.StartTile), 40);
            Pin(goal, Tile(maze.GoalTile), 32);
            goal.texture = maze.Goal != null && maze.Goal.IsLocked ? owner.locked : owner.exit;
            for (int i = 0; i < coins.Length; i++)
            {
                var c = maze.Collectibles[i];
                coins[i].enabled = Available(c);
                if (coins[i].enabled) Pin(coins[i], c.transform.position, 23);
            }
            player.enabled = eye != null;
            if (eye == null) return;
            Pin(player, eye.transform.position, 29);
            // The camera's right vector retains the heading even looking straight down.
            Vector3 right = eye.transform.right;
            player.rectTransform.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(right.z, right.x) * Mathf.Rad2Deg);
        }
    }

    static RawImage Picture(Transform parent, string label, Texture tex)
    {
        var image = new GameObject(label, typeof(RectTransform)).AddComponent<RawImage>();
        image.transform.SetParent(parent, false);
        image.texture = tex;
        image.raycastTarget = false;
        return image;
    }

    Canvas Layer(int display)
    {
        var canvas = new GameObject("Map display " + (display + 1), typeof(RectTransform)).AddComponent<Canvas>();
        canvas.transform.SetParent(views.transform, false);
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.targetDisplay = display;
        canvas.sortingOrder = 100;
        return canvas;
    }

    void Build()
    {
        Release();
        city = maze.CityRoot;
        views = new GameObject("Debug navigation");
        hud = Layer(0);
        arrow = Icon("Player", new Color32(63, 206, 255, 255), (x,y) =>
            Mathf.Min(0.90f - y - 2.15f * x, y + 0.43f + 0.51f * x));
        ring = Icon("Spawn", new Color32(115, 255, 218, 255), (x,y) =>
            0.21f - Mathf.Abs(Mathf.Sqrt(x*x + y*y) - 0.75f));
        coin = Icon("Coin", new Color32(255, 196, 44, 255), (x,y) =>
            Mathf.Min(0.94f - Mathf.Sqrt(x*x + y*y), Mathf.Max(x, Mathf.Abs(y) - 0.20f) + 0.035f));
        exit = Icon("Exit", new Color32(117, 244, 115, 255), (x,y) => 0.98f - x - Mathf.Abs(y));
        locked = Icon("Locked exit", new Color32(255, 104, 85, 255), (x,y) => 0.98f - x - Mathf.Abs(y));
        targets = new RawImage[maze.CollectibleTotal];
        for (int i = 0; i < targets.Length; i++) targets[i] = Picture(hud.transform, "Coin through walls", coin);
        exitTarget = Picture(hud.transform, "Exit through walls", exit);

        shade = Picture(hud.transform, "Backdrop", Texture2D.whiteTexture);
        shade.color = new Color(0.015f, 0.025f, 0.04f, 0.80f);
        shade.rectTransform.anchorMin = Vector2.zero;
        shade.rectTransform.anchorMax = Vector2.one;
        shade.rectTransform.sizeDelta = Vector2.zero;
        frame = Picture(hud.transform, "Map", Texture2D.whiteTexture);
        frame.color = Ink;
        // Leave an empty border in the mip levels. Otherwise clamped UVs
        // stretch the last row of buildings past the city on the minimap.
        // The exit house extends past the playable grid. Include its rear
        // wall on both overviews without moving the containment boundary.
        mapBounds = maze.CityBounds;
        Transform end = city.Find("Buildings/ExitFoundation");
        if (end != null && end.TryGetComponent<BoxCollider>(out var baseBox))
            mapBounds.Encapsulate(baseBox.bounds);
        streetArea = mapBounds;
        streetArea.Expand(Mathf.Max(streetArea.size.x, streetArea.size.z) * 0.04f);
        streets = StreetPlan(maze, streetArea);
        plan = Picture(frame.transform, "Streets", streets);
        plan.gameObject.AddComponent<RectMask2D>();
        mapSymbols = new Symbols(this, plan.transform);
        caption = new GameObject("Keys", typeof(RectTransform)).AddComponent<Text>();
        caption.transform.SetParent(frame.transform, false);
        caption.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        caption.alignment = TextAnchor.MiddleCenter;
        caption.resizeTextForBestFit = true;
        caption.resizeTextMinSize = 8;
        caption.raycastTarget = false;
        previousCount = -1;

        if (!Debug.isDebugBuild) return;
        if (Display.displays.Length > 1 && !Display.displays[1].active) Display.displays[1].Activate();
        second = Layer(1);
        secondSymbols = new Symbols(this, second.transform);
        overview = new GameObject("TopDownCamera").AddComponent<Camera>();
        overview.transform.SetParent(views.transform, false);
        overview.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        overview.orthographic = true;
        overview.nearClipPlane = 1f;
        overview.farClipPlane = 250f;
        overview.clearFlags = CameraClearFlags.SolidColor;
        overview.backgroundColor = Ink;
        overview.targetDisplay = 1;
        overview.stereoTargetEye = StereoTargetEyeMask.None;
        overview.cullingMask &= ~((1 << 30) | (1 << 31));
    }

    static Texture2D Icon(string label, Color fill, System.Func<float,float,float> shape)
    {
        const int n = 64;
        var pixels = new Color32[n*n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = shape(Mathf.Abs((x + 0.5f) / 32f - 1f), (y + 0.5f) / 32f - 1f);
                Color color = d < 0.135f ? Ink : fill;
                color.a = Mathf.Clamp01(d * 32f);
                pixels[y*n+x] = color;
            }
        var image = new Texture2D(n,n,TextureFormat.RGBA32,true) { name = label, wrapMode = TextureWrapMode.Clamp };
        image.SetPixels32(pixels);
        image.Apply(true,true);
        return image;
    }

    // Paint the variable-width streets and actual building footprints once
    // per city. The minimap pans by moving UVs, without another scene camera.
    static Texture2D StreetPlan(MazeCityGenerator maze, Bounds area)
    {
        float density = 1024f / Mathf.Max(area.size.x, area.size.z);
        int width = Mathf.Max(8, Mathf.RoundToInt(area.size.x * density));
        int height = Mathf.Max(8, Mathf.RoundToInt(area.size.z * density));
        var pixels = new Color32[width * height];
        System.Array.Fill(pixels, (Color32)Ink);
        void Paint(Bounds b, Color32 color, int inset = 0)
        {
            int X(float x) => Mathf.RoundToInt((x - area.min.x) / area.size.x * width);
            int Y(float z) => Mathf.RoundToInt((z - area.min.z) / area.size.z * height);
            int l = Mathf.Max(1, X(b.min.x) + inset), r = Mathf.Min(width-1, X(b.max.x) - inset);
            int lo = Mathf.Max(1, Y(b.min.z) + inset), hi = Mathf.Min(height-1, Y(b.max.z) - inset);
            if (r <= l) return;
            for (int y = lo; y < hi; y++) System.Array.Fill(pixels, color, y*width + l, r-l);
        }
        var road = new Color32(223, 229, 222, 255);
        var pavement = new Color32(134, 153, 162, 255);
        var building = new Color32(53, 70, 85, 255);
        for (int x = 0; x < maze.GridWidth; x++)
            for (int z = 0; z < maze.GridDepth; z++)
                if (!maze.IsVoid(x, z))
                    Paint(maze.MapTileBounds(x, z), maze.IsOpen(x, z) ? road : pavement);
        Transform blocks = maze.CityRoot.Find("Buildings");
        if (blocks != null)
            foreach (Transform block in blocks)
            {
                if (!block.TryGetComponent<GazeTarget>(out var tag) ||
                    (tag.category != AOICategory.Building && tag.category != AOICategory.Landmark)) continue;
                Bounds footprint;
                if (block.TryGetComponent<BoxCollider>(out var box)) footprint = box.bounds;
                else if (block.TryGetComponent<Renderer>(out var renderer)) footprint = renderer.bounds;
                else continue;
                Paint(footprint, Ink);
                Paint(footprint, building, 1);
            }
        var result = new Texture2D(width,height,TextureFormat.RGBA32,true) {
            name = "Debug street plan", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear
        };
        result.SetPixels32(pixels);
        result.Apply(true,true);
        return result;
    }

    void Hide()
    {
        if (views != null && views.activeSelf) views.SetActive(false);
        mini = false;
        showThroughWalls = false;
        FullMapOpen = false;
    }

    void OnDisable() => Hide();
    void OnDestroy() => Release();

    void Release()
    {
        if (views != null)
        {
            views.SetActive(false);
            Destroy(views);
        }
        Destroy(streets);
        Destroy(arrow);
        Destroy(ring);
        Destroy(coin);
        Destroy(exit);
        Destroy(locked);
    }
}
