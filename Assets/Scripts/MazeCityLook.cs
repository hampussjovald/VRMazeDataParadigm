using UnityEngine;
using System.Collections.Generic;

// The look of the whole city. This is another part of MazeCityGenerator (partial class): Generate() calls ApplyLook() when the
// city is built, in Play mode only. Nothing is changed outside Play mode, so no scene or project file is touched by it.
//   - Daylight: the light from the sky (what lights the shadows and the walls that face away from the sun) is set directly, as
//     a soft gradient from the sky above to the ground below, and the sun gets the strength that goes with it: a sunny day, with
//     shadows that are clearly darker but not murky. It is kept that way while the game runs (set again if the Editor works it
//     out from the sky picture). The sky material itself is left as it is. Then reflection probes over the city are rendered
//     once, so glass and metal reflect the streets and the sky (not on Android).
//   - Tone mapping (ACES), a little more contrast, a little less saturation and a faint bloom on the brightest spots, as a global
//     Volume made in code. Without tone mapping the sun-lit walls clip to flat colours.
//   - On a PC (and in the Editor) the quality level "Ultra" is used when the current one is another. Only that level has the
//     Quality URP Config, with HDR and four shadow cascades. Street lighting uses the actual building
//     footprints, independent of the camera and without screen-space noise.
//   - The Post Processing tick on the cameras is switched on (it is off on some).
//   - Wall Variation: each building gets a slightly different shade of its row's wall colour (MazeCityBuildings.cs).
// Look Enabled = false makes the city render with the scene's own settings.
public partial class MazeCityGenerator
{
    [Header("Look (not plastic)")]
    [Tooltip("Tone mapping, colour grade, bloom, the Ultra quality level on a PC and post processing on the cameras. Off = as before. Only in Play mode.")]
    public bool lookEnabled = true;

    [Tooltip("ACES tone mapping. Keeps bright walls from clipping to flat colour and gives the picture a filmic curve.")]
    public bool lookToneMapping = true;

    [Tooltip("Brightness of the whole picture in stops (EV). 0 = unchanged.")]
    [Range(-1f, 1f)]
    public float lookExposure = 0f;

    [Tooltip("Contrast of the colour grade.")]
    [Range(-30f, 30f)]
    public float lookContrast = 2f;

    [Tooltip("Colour saturation of the grade. Negative = more muted, closer to a photo of a grey Swedish day.")]
    [Range(-40f, 20f)]
    public float lookSaturation = -6f;

    [Tooltip("Strength of the soft glow on the brightest spots (sun on a wall, glass). 0 = no bloom.")]
    [Range(0f, 1f)]
    public float lookBloom = 0f;

    [Tooltip("On a PC (and in the Editor) switch to the quality level Ultra while the game runs: only it has HDR and the high resolution shadow atlas. Not used on Android.")]
    public bool lookDesktopQuality = true;

    [Tooltip("How much the wall colour differs from house to house (0 = every house of a row has exactly the same colour, 1 = about 12 percent lighter or darker).")]
    [Range(0f, 1f)]
    public float wallVariation = 1f;

    [Header("Daylight")]
    [Tooltip("The light from the sky and the sun set up to match, with a clear contrast between sun and shade. Off = the scene's own lighting. Only in Play mode.")]
    public bool lookDaylight = true;

    [Tooltip("How strong the light from the sky is on a floor under the open sky (it also stands in for the light thrown back by the sunny walls). Walls get two thirds of it, the undersides of balconies and cornices a third. Lower = darker shadows, more contrast; 0.5 was murky, 0.9 is a sunny day.")]
    [Range(0.1f, 1.5f)]
    public float lookSkyLight = 0.94f;

    [Tooltip("Strength of the sun. With Look Sky Light 0.9 a wall in the sun is about three times as bright as one in the shade.")]
    [Range(0.5f, 6f)]
    public float lookSunIntensity = 2.45f;

    [Tooltip("Reflection probes over the city, rendered once when it is built and the light is set: glass, metal and the sills reflect the streets and the sky. Not on Android.")]
    public bool lookReflections = true;

    [Tooltip("Estimate sky visibility from the generated buildings. Off uses standard URP Lit shading.")]
    public bool streetLighting = true;
    [Tooltip("Extra edge smoothing for desktop previews. Headsets use the pipeline's multisampling.")]
    public bool desktopSmaa = true;

    static readonly Quaternion CitySun = Quaternion.Euler(43f, -34f, 0f);
    Texture2D streetSky, streetBounce, streetDirection;
    readonly Dictionary<Material, Material> streetMaterials = new Dictionary<Material, Material>();
    readonly Dictionary<Texture, (FilterMode filter, int aniso)> cityFiltering = new Dictionary<Texture, (FilterMode, int)>();

    void ReleaseStreetLighting()
    {
        foreach (var pair in cityFiltering)
        {
            if (pair.Key == null) continue;
            pair.Key.filterMode = pair.Value.filter;
            pair.Key.anisoLevel = pair.Value.aniso;
        }
        cityFiltering.Clear();
        foreach (var copy in streetMaterials.Values) Destroy(copy);
        streetMaterials.Clear();
        if (streetRelief != null)
        {
            if (Shader.GetGlobalTexture("_CityRelief") == streetRelief) Shader.SetGlobalTexture("_CityRelief", null);
            Destroy(streetRelief);
            streetRelief = null;
        }
        if (streetSky != null)
        {
            if (Shader.GetGlobalTexture("_CitySky") == streetSky) Shader.SetGlobalTexture("_CitySky", null);
            if (Shader.GetGlobalTexture("_CityBounce") == streetBounce) Shader.SetGlobalTexture("_CityBounce", null);
            if (Shader.GetGlobalTexture("_CityDirection") == streetDirection) Shader.SetGlobalTexture("_CityDirection", null);
            Destroy(streetDirection);
            streetDirection = null;
            Destroy(streetBounce);
            streetBounce = null;
            Destroy(streetSky);
            streetSky = null;
        }
    }

    // Trace the generated skyline once in metres. The three levels represent
    // eye height, middle floors and upper floors. Both eyes see the same field.
    void BakeStreetSky()
    {
        float x0 = xs[0] - 3f, z0 = zs[0] - 3f;
        float spanX = xs[gw] - x0 + 3f, spanZ = zs[gd] - z0 + 3f;
        int w = Mathf.Clamp(Mathf.CeilToInt(spanX * 2.5f), 32, 512);
        int h = Mathf.Clamp(Mathf.CeilToInt(spanZ * 2.5f), 32, 512);
        float sx = w / spanX, sz = h / spanZ;
        var heights = new float[w * h];
        var contact = new float[w * h];
        foreach (var entry in wallShells)
        {
            var shell = entry.Value;
            roofInfos.TryGetValue(entry.Key, out RoofInfo roof);
            Vector3 lo = shell.center - shell.size * 0.5f, hi = lo + shell.size;
            int left = Mathf.Max(0, Mathf.FloorToInt((lo.x - x0 - 1f) * sx));
            int right = Mathf.Min(w, Mathf.CeilToInt((hi.x - x0 + 1f) * sx));
            int bottom = Mathf.Max(0, Mathf.FloorToInt((lo.z - z0 - 1f) * sz));
            int top = Mathf.Min(h, Mathf.CeilToInt((hi.z - z0 + 1f) * sz));
            for (int z = bottom; z < top; z++)
                for (int x = left; x < right; x++)
                {
                    int k = z * w + x;
                    Vector3 p = new Vector3(x0 + (x + 0.5f) / sx, 0f, z0 + (z + 0.5f) / sz);
                    float dx = Mathf.Max(0f, Mathf.Max(lo.x - p.x, p.x - hi.x));
                    float dz = Mathf.Max(0f, Mathf.Max(lo.z - p.z, p.z - hi.z));
                    float falloff = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dz * dz));
                    contact[k] = Mathf.Max(contact[k], falloff * falloff);
                    if (dx == 0f && dz == 0f)
                        heights[k] = Mathf.Max(heights[k], roof == null ? hi.y : RoofHeightAt(roof, p));
                }
        }

        var sky = new Color[w * h];
        var bounce = new Color[w * h];
        var direction = new Color[w * h];
        TraceStreetLight(w, h, sx, sz, heights, transform.InverseTransformDirection(CitySun * Vector3.back), sky, bounce, direction);
        for (int k = 0; k < sky.Length; k++) sky[k].a = contact[k];

        Texture2D Upload(string key, Color[] data)
        {
            var map = new Texture2D(w, h, TextureFormat.RGBA32, false, true) {
                name = key, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            map.SetPixels(data);
            map.Apply(false, true);
            Shader.SetGlobalTexture(key, map);
            return map;
        }
        streetSky = Upload("_CitySky", sky);
        streetBounce = Upload("_CityBounce", bounce);
        streetDirection = Upload("_CityDirection", direction);
        Shader.SetGlobalVector("_CityBounds", new Vector4(x0, z0, 1f / spanX, 1f / spanZ));
        Shader.SetGlobalMatrix("_CityWorldToLocal", transform.worldToLocalMatrix);
    }

    static void TraceStreetLight(int w, int h, float sx, float sz, float[] heights, Vector3 sun, Color[] sky, Color[] bounce, Color[] direction)
    {
        // Lowest sunlit height in each street column. A tall obstruction
        // can shade the bottom of the opposite facade while its crown is lit.
        var shade = new float[heights.Length];
        float step = 1f / Mathf.Max(0.01f, Mathf.Max(Mathf.Abs(sun.x * sx), Mathf.Abs(sun.z * sz)));
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                int k = z * w + x;
                if (heights[k] > 0f) continue;
                float horizon = -1f;
                for (float d = step; d * sun.y < 38f && d < 60f; d += step)
                {
                    int px = x + Mathf.RoundToInt(d * sx * sun.x);
                    int pz = z + Mathf.RoundToInt(d * sz * sun.z);
                    if ((uint)px >= (uint)w || (uint)pz >= (uint)h) break;
                    horizon = Mathf.Max(horizon, heights[pz * w + px] - d * sun.y);
                }
                shade[k] = horizon;
            }

        const int directions = 24;
        float[] distances = { 0.45f, 0.9f, 1.4f, 2f, 2.7f, 3.5f, 4.4f, 5.5f, 6.8f, 8.3f, 10f, 12f, 15f, 19f, 24f, 30f, 38f };
        int steps = distances.Length;
        var dx = new int[directions * steps];
        var dz = new int[dx.Length];
        var axes = new Vector2[directions];
        for (int i = 0; i < directions; i++)
        {
            float angle = (i + 0.5f) * (2f * Mathf.PI / directions);
            float a = Mathf.Cos(angle), b = Mathf.Sin(angle);
            axes[i] = new Vector2(a, b);
            for (int j = 0; j < steps; j++)
            {
                dx[i * steps + j] = Mathf.RoundToInt(a * distances[j] * sx);
                dz[i * steps + j] = Mathf.RoundToInt(b * distances[j] * sz);
            }
        }

        // Sine of elevation. Its difference across the sunlit part of a
        // wall gives the solid angle that can return warm diffuse light.
        float Elevation(float y, float d) => y / Mathf.Sqrt(d * d + y * y);
        float SkyFraction(float slope) => 1f / (1f + slope * slope);
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                int k = z * w + x;
                if (heights[k] > 0f) continue;
                float a = 0f, b = 0f, c = 0f, low = 0f, mid = 0f, high = 0f;
                Vector2 lowerLight = Vector2.zero, upperLight = Vector2.zero;
                for (int i = 0; i < directions; i++)
                {
                    float first = 0f, second = 0f, third = 0f;
                    bool seenWall = false;
                    float reflected = 0f, reflectedMid = 0f;
                    for (int j = 0; j < steps; j++)
                    {
                        int ray = i * steps + j;
                        int px = x + dx[ray], pz = z + dz[ray];
                        if ((uint)px >= (uint)w || (uint)pz >= (uint)h) break;
                        int hit = pz * w + px;
                        float roof = heights[hit];
                        if (roof <= 0f) continue;
                        float d = distances[j];
                        if (!seenWall)
                        {
                            seenWall = true;
                            // Resolve the actual face of the first hit. A diagonal ray
                            // cannot turn the unlit side of a building towards the sun.
                            int from = j == 0 ? k : (z + dz[ray - 1]) * w + x + dx[ray - 1];
                            int wall = hit;
                            // Bisect the last (possibly long) ray step down to the
                            // two adjacent cells straddling a wall. Stay on the grid.
                            while (Mathf.Abs(wall % w - from % w) > 1 || Mathf.Abs(wall / w - from / w) > 1)
                            {
                                int half = ((wall / w + from / w) / 2) * w + (wall % w + from % w) / 2;
                                if (heights[half] > 0f) wall = half;
                                else from = half;
                            }
                            int ix = wall % w - from % w, iz = wall / w - from / w;
                            bool faceX = ix != 0 && (iz == 0 || Mathf.Abs(axes[i].x) > Mathf.Abs(axes[i].y));
                            if (ix != 0 && iz != 0 && heights[wall - (faceX ? ix : iz * w)] > 0f)
                                faceX = !faceX;
                            int front = wall - (faceX ? ix : iz * w);
                            float incidence = faceX ? -ix * sun.x : -iz * sun.z;
                            float sill = Mathf.Max(0f, shade[front]);
                            float top = heights[wall];
                            if (heights[front] <= 0f && incidence > 0f && sill < top)
                            {
                                float gain = incidence / (1f + 0.045f * d);
                                reflected = gain * (Elevation(top - 1f, d) - Elevation(sill - 1f, d));
                                reflectedMid = gain * (Elevation(top - 7f, d) - Elevation(sill - 7f, d));
                                low += reflected;
                                mid += reflectedMid;
                                high += gain * (Elevation(top - 14f, d) - Elevation(sill - 14f, d));
                            }
                        }
                        first = Mathf.Max(first, (roof - 1f) / d);
                        second = Mathf.Max(second, (roof - 7f) / d);
                        third = Mathf.Max(third, (roof - 14f) / d);
                        if (third > 4f) break;
                    }
                    float streetSky = SkyFraction(first), middleSky = SkyFraction(second);
                    a += streetSky;
                    b += middleSky;
                    c += SkyFraction(third);
                    // First angular moment of incident light. A jamb facing a
                    // junction gets more side light than the one facing a pier.
                    lowerLight += axes[i] * (streetSky + 1.35f * reflected);
                    upperLight += axes[i] * (middleSky + 1.35f * reflectedMid);
                }
                sky[k] = new Color(a / directions, b / directions, c / directions, 1f);
                direction[k] = new Color(lowerLight.x, lowerLight.y, upperLight.x, upperLight.y) / directions;
                const float scale = 2.45f / directions;
                bounce[k] = new Color(low * scale, mid * scale, high * scale, shade[k] < 0.1f ? 1f : 0f);
            }

        // Blur only indirect light. Normalise by coverage so that sampling
        // just inside a reveal doesn't pull black texels from inside the house.
        var tmp = new Color[sky.Length];
        void Soften(Color[] field)
        {
            for (int pass = 0; pass < 3; pass++)
            {
                for (int k = 0; k < field.Length; k++)
                    tmp[k] = k % w == 0 || k % w == w - 1 ? field[k] :
                        (field[k - 1] + field[k] * 2f + field[k + 1]) * 0.25f;
                for (int k = 0; k < field.Length; k++)
                    field[k] = k < w || k >= field.Length - w ? tmp[k] :
                        (tmp[k - w] + tmp[k] * 2f + tmp[k + w]) * 0.25f;
            }
        }
        Soften(sky);
        Soften(bounce);
        Soften(direction);
        for (int k = 0; k < sky.Length; k++)
        {
            float weight = sky[k].a;
            if (weight > 0f)
            {
                sky[k] /= weight;
                bounce[k] /= weight;
                direction[k] /= weight;
            }
            else sky[k] = Color.white; // exposed rooftop beyond the facade border
            direction[k] += new Color(0.5f, 0.5f, 0.5f, 0.5f);
        }
    }

    void PrepareStreetLighting(Transform buildings, GameObject road)
    {
        ReleaseStreetLighting();
        if (!lookEnabled || !realisticScale || wallShells.Count == 0) return;
        Shader shader = streetLighting && lookDaylight ? Resources.Load<Shader>("StreetDaylight") : null;
        if (shader != null && shader.isSupported)
        {
            BakeStreetSky();
            BakeWallContacts();
        }
        else if (streetLighting && lookDaylight) Debug.LogWarning("[MazeCity] Street daylight unavailable, using URP Lit.");

        reliefPixels = null;

        void Assign(Renderer renderer)
        {
            var slots = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < slots.Length; i++)
            {
                Material source = slots[i];
                if (source == null || source.shader.name != "Universal Render Pipeline/Lit" ||
                    source.GetFloat("_Surface") > 0f || source.IsKeywordEnabled("_ALPHATEST_ON")) continue;
                if (!streetMaterials.TryGetValue(source, out Material copy))
                {
                    foreach (string key in source.GetTexturePropertyNames())
                    {
                        Texture tex = source.GetTexture(key);
                        if (tex == null || tex.mipmapCount < 2 || cityFiltering.ContainsKey(tex)) continue;
                        cityFiltering.Add(tex, (tex.filterMode, tex.anisoLevel));
                        tex.filterMode = FilterMode.Trilinear;
                        tex.anisoLevel = Mathf.Max(tex.anisoLevel, 8);
                    }
                    if (streetSky == null) continue;
                    copy = new Material(source) { shader = shader, name = source.name + " (street)" };
                    copy.shaderKeywords = System.Array.Empty<string>();
                    if (source == facadeGlassMaterial || source.name == "DecorGlass") copy.EnableKeyword("CITY_GLASS");
                    else if (source == roadMaterial) copy.EnableKeyword("CITY_ROAD");
                    else if (source == sidewalkMaterial) copy.EnableKeyword("CITY_PAVING");
                    else if (source.name.StartsWith("Facade_Brick")) copy.EnableKeyword("CITY_BRICK");
                    else if (source.name.StartsWith("Facade_Plaster")) copy.EnableKeyword("CITY_PLASTER");
                    streetMaterials.Add(source, copy);
                }
                slots[i] = copy;
                changed = true;
            }
            if (changed) renderer.sharedMaterials = slots;
        }
        Assign(road.GetComponent<Renderer>());
        foreach (var rend in buildings.GetComponentsInChildren<MeshRenderer>(true)) Assign(rend);
        Transform decor = root.Find("Decor");
        if (decor != null)
            foreach (var rend in decor.GetComponentsInChildren<MeshRenderer>(true)) Assign(rend);
        if (streetSky != null)
            Debug.Log($"[MazeCity] street daylight: {streetSky.width}x{streetSky.height}, {streetMaterials.Count} materials");
    }

    GameObject lookObject;
    GameObject lookProbes;
    UnityEngine.Rendering.SphericalHarmonicsL2 lookSkyProbe;
    Coroutine lookDaylightRoutine;
    int lookQualityBefore = -1;

    void ApplyLook()
    {
        if (!Application.isPlaying || !lookEnabled) return;

        string daylight = ApplyDaylight();
        string quality = "unchanged";
#if !UNITY_ANDROID || UNITY_EDITOR
        if (lookDesktopQuality) quality = SelectDesktopQuality();
        BuildLookVolume();
        int cams = LookCameras();
        StartCoroutine(LookCameraLoop());   // a camera that appears a little later (the headset rig) gets the tick too
        Debug.Log("[MazeCity] look: " + daylight + ", quality " + quality + ", " + (lookToneMapping ? "ACES tone mapping" : "no tone mapping")
                  + ", post processing switched on for " + cams + " camera(s)");
#else
        Debug.Log("[MazeCity] look: " + daylight + " (Android build: post processing and the quality level are left as they are)");
#endif
        if (lookDaylightRoutine != null) StopCoroutine(lookDaylightRoutine);   // (a city built again: the old loop goes)
        lookDaylightRoutine = StartCoroutine(LookDaylightLoop());   // keeps the light from the sky as set, renders the reflection probes
    }

    // The light from the sky, set directly (a gradient from the sky above to the ground below), and the sun to match
    string ApplyDaylight()
    {
        if (!lookDaylight) return "the scene's own lighting";
        var up = new Color(0.85f, 0.96f, 1.16f) * lookSkyLight;            // the sky: a little blue
        var down = new Color(1.12f, 0.96f, 0.81f) * (lookSkyLight * 0.33f);   // light thrown back by the street: a little warm
        lookSkyProbe = SkyProbe(up, down);
        RenderSettings.ambientProbe = lookSkyProbe;

        Light sun = RenderSettings.sun;
        if (sun == null || sun.type != LightType.Directional)
        {
            sun = null;
            foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l != null && l.type == LightType.Directional && l.isActiveAndEnabled) { sun = l; break; }
        }
        string sunText = "no sun found";
        if (sun != null)
        {
            // Raking afternoon light picks out the reveals and the relief of the stonework.
            sun.transform.rotation = CitySun;
            sun.color = new Color(1f, 0.944f, 0.858f);
            sun.intensity = lookSunIntensity;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 1f;
            sunText = "sun " + lookSunIntensity.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        }
        return "sky light " + lookSkyLight.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ", " + sunText;
    }

    // An ambient probe (the light from the sky) that gives about 'up' on a floor and 'down' on a ceiling, and the mean of the two on
    // a wall. Which coefficient belongs to up and down is found by evaluating them, so no convention has to be assumed.
    static UnityEngine.Rendering.SphericalHarmonicsL2 SkyProbe(Color up, Color down)
    {
        var dirs = new Vector3[] { Vector3.up, Vector3.down, Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
        var res = new Color[dirs.Length];
        var t = new UnityEngine.Rendering.SphericalHarmonicsL2();
        t.Clear();
        t[0, 0] = 1f;
        t.Evaluate(dirs, res);
        float dc = Mathf.Abs(res[0].r) > 1e-5f ? res[0].r : 1f;   // what the constant coefficient gives
        int yIndex = -1;
        float yGain = 0f;
        for (int k = 1; k <= 3 && yIndex < 0; k++)
        {
            t.Clear();
            t[0, k] = 1f;
            t.Evaluate(dirs, res);
            float g = (res[0].r - res[1].r) * 0.5f;   // half the difference between up and down
            bool onlyUpDown = Mathf.Abs(res[2].r - res[3].r) < 1e-4f && Mathf.Abs(res[4].r - res[5].r) < 1e-4f;
            if (Mathf.Abs(g) > 1e-4f && onlyUpDown)
            {
                yIndex = k;
                yGain = g;
            }
        }
        var sh = new UnityEngine.Rendering.SphericalHarmonicsL2();
        sh.Clear();
        for (int c = 0; c < 3; c++)
        {
            sh[c, 0] = 0.5f * (up[c] + down[c]) / dc;
            if (yIndex > 0) sh[c, yIndex] = 0.5f * (up[c] - down[c]) / yGain;
        }
        return sh;
    }

    // What the light from the sky is now in one direction (to check it)
    static float SkyLight(Vector3 dir)
    {
        var dirs = new Vector3[] { dir };
        var cols = new Color[1];
        RenderSettings.ambientProbe.Evaluate(dirs, cols);
        return (cols[0].r + cols[0].g + cols[0].b) / 3f;
    }

    // Keeps the light from the sky as it was set (the Editor may work it out again from the sky picture: then it is set again),
    // renders the reflection probes once the light is final and writes the light that is really used to the Console.
    System.Collections.IEnumerator LookDaylightLoop()
    {
        string state = "the scene's own sky light";
        if (lookDaylight)
        {
            for (int frame = 0; frame < 90; frame++)
            {
                RenderSettings.ambientProbe = lookSkyProbe;
                yield return null;
            }
            RenderSettings.ambientProbe = lookSkyProbe;
            state = "light from the sky: floor " + SkyLight(Vector3.up).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    + ", wall " + SkyLight(Vector3.right).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    + ", ceiling " + SkyLight(Vector3.down).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        }
        yield return null;
        int probes = 0;
#if !UNITY_ANDROID || UNITY_EDITOR
        probes = BuildReflectionProbes();
#endif
        Debug.Log("[MazeCity] daylight: " + state + ", " + probes + " reflection probe(s)");

        // from now on: look twice a second whether the light from the sky is still the one that was set
        float want = SkyLight(Vector3.up);
        bool told = false;
        while (lookDaylight)
        {
            for (int frame = 0; frame < 30; frame++) yield return null;
            if (!lookDaylight) break;
            float now = SkyLight(Vector3.up);
            if (Mathf.Abs(now - want) <= 0.01f + 0.02f * want) continue;
            RenderSettings.ambientProbe = lookSkyProbe;
            if (!told)
            {
                told = true;
                Debug.Log("[MazeCity] daylight: the light from the sky had been changed (floor " + now.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                          + " instead of " + want.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "), it is set again whenever that happens");
            }
        }
    }

    // Reflection probes in a grid over the city at eye height, each rendered once now that the city stands. Returns how many.
    int BuildReflectionProbes()
    {
        if (lookProbes != null) Destroy(lookProbes);
        if (!lookReflections || root == null || xs == null || zs == null || gw < 1 || gd < 1) return 0;
        lookProbes = new GameObject("ReflectionProbes");
        lookProbes.transform.SetParent(root, false);
        float x0 = xs[0], x1 = xs[gw], z0 = zs[0], z1 = zs[gd];
        int nx = Mathf.Clamp(Mathf.RoundToInt((x1 - x0) / 45f), 1, 5);
        int nz = Mathf.Clamp(Mathf.RoundToInt((z1 - z0) / 45f), 1, 5);
        float cx = (x1 - x0) / nx, cz = (z1 - z0) / nz;
        int mask = ~((1 << 30) | (1 << 31));   // not the alley mist and not the player marker of the map (TopDownView)
        int made = 0;
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                var go = new GameObject("Probe_" + i + "_" + j);
                go.transform.SetParent(lookProbes.transform, false);
                // Capture from a street, keeping the influence boxes on the original grid.
                Vector3 centre = new Vector3(x0 + (i + 0.5f) * cx, sidewalkHeight + 2.5f, z0 + (j + 0.5f) * cz);
                Vector3 capture = centre;
                float best = float.PositiveInfinity;
                for (int x = 1; x < gw - 1; x++)
                    for (int z = 1; z < gd - 1; z++)
                    {
                        if (!open[x, z]) continue;
                        Vector3 street = new Vector3((xs[x] + xs[x + 1]) * 0.5f, centre.y, (zs[z] + zs[z + 1]) * 0.5f);
                        float distance = (street - centre).sqrMagnitude;
                        if (distance >= best) continue;
                        best = distance;
                        capture = street;
                    }
                go.transform.localPosition = capture;
                var probe = go.AddComponent<ReflectionProbe>();
                probe.mode = UnityEngine.Rendering.ReflectionProbeMode.Realtime;
                probe.refreshMode = UnityEngine.Rendering.ReflectionProbeRefreshMode.ViaScripting;
                probe.timeSlicingMode = UnityEngine.Rendering.ReflectionProbeTimeSlicingMode.NoTimeSlicing;
                probe.size = new Vector3(cx + 10f, 120f, cz + 10f);
                probe.center = centre - capture + Vector3.up * 45f;
                probe.blendDistance = 5f;
                probe.boxProjection = false;
                probe.resolution = 128;
                probe.hdr = true;
                probe.importance = 1;
                probe.nearClipPlane = 0.3f;
                probe.farClipPlane = 1000f;
                probe.clearFlags = UnityEngine.Rendering.ReflectionProbeClearFlags.Skybox;
                probe.cullingMask = mask;
                probe.RenderProbe();
                made++;
            }
        return made;
    }

    // The Ultra level is the one with the Quality URP Config (HDR, 4x MSAA). Returns the name of the level in use.
    string SelectDesktopQuality()
    {
        string[] names = QualitySettings.names;
        int current = QualitySettings.GetQualityLevel();
        if (SystemInfo.graphicsMemorySize < 2000) return names[Mathf.Clamp(current, 0, names.Length - 1)] + " (graphics memory too small for Ultra)";
        for (int i = names.Length - 1; i >= 0; i--)
        {
            if (names[i].IndexOf("Ultra", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (i != current)
            {
                if (lookQualityBefore < 0) lookQualityBefore = current;
                QualitySettings.SetQualityLevel(i, true);
            }
            return names[i];
        }
        return names[Mathf.Clamp(current, 0, names.Length - 1)] + " (no level called Ultra)";
    }

    // The quality level that was set before goes back when the city is destroyed (Play mode ends), so the project settings stay as they were.
    void OnDestroy()
    {
        ReleaseStreetLighting();
        if (lookQualityBefore < 0) return;
        QualitySettings.SetQualityLevel(lookQualityBefore, true);
        lookQualityBefore = -1;
    }

    void BuildLookVolume()
    {
        if (lookObject != null) Destroy(lookObject);

        var profile = ScriptableObject.CreateInstance<UnityEngine.Rendering.VolumeProfile>();
        if (lookToneMapping)
        {
            var tone = profile.Add<UnityEngine.Rendering.Universal.Tonemapping>(true);
            tone.mode.Override(UnityEngine.Rendering.Universal.TonemappingMode.ACES);
        }
        var grade = profile.Add<UnityEngine.Rendering.Universal.ColorAdjustments>(true);
        grade.postExposure.Override(lookExposure);
        grade.contrast.Override(lookContrast);
        grade.saturation.Override(lookSaturation);
        if (lookBloom > 0.001f)
        {
            var bloom = profile.Add<UnityEngine.Rendering.Universal.Bloom>(true);
            bloom.intensity.Override(lookBloom);
            bloom.threshold.Override(1.35f);
            bloom.scatter.Override(0.6f);
        }

        lookObject = new GameObject("CityLook");
        lookObject.transform.SetParent(transform, false);
        var volume = lookObject.AddComponent<UnityEngine.Rendering.Volume>();
        volume.isGlobal = true;
        volume.priority = 1f;   // below the alley grade (20), so that one still wins inside an alley
        volume.weight = 1f;
        volume.sharedProfile = profile;
    }

    // Switches Post Processing on on every game camera that has it off. Returns how many were changed.
    int LookCameras()
    {
        int changed = 0;
        Camera[] cams = Camera.allCameras;
        for (int i = 0; i < cams.Length; i++)
        {
            Camera cam = cams[i];
            if (cam == null || cam.cameraType != CameraType.Game) continue;
            var data = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            if (data == null) continue;
            if (cam == Camera.main)
            {
                cam.allowMSAA = true;
                if (desktopSmaa && !cam.stereoEnabled && !UnityEngine.XR.XRSettings.enabled)
                {
                    data.antialiasing = UnityEngine.Rendering.Universal.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                    data.antialiasingQuality = UnityEngine.Rendering.Universal.AntialiasingQuality.High;
                }
            }
            if (data.renderPostProcessing) continue;
            data.renderPostProcessing = true;
            changed++;
        }
        return changed;
    }

    System.Collections.IEnumerator LookCameraLoop()
    {
        for (int i = 0; i < 20; i++)
        {
            yield return new WaitForSeconds(0.5f);
            LookCameras();
        }
    }
}
