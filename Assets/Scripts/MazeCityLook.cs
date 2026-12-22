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
    [Tooltip("Aerial perspective with Street Lighting: how much of the colour of the sky low above the horizon a building 100 m away takes on. It starts 15 m from the eye, so the streets around you do not change. Adjustable during play. 0 = none.")]
    [Range(0f, 0.25f)] public float lookHaze = 0.06f;
    [Tooltip("Weathering with Street Lighting: dirt on the lowest storey, faint rain runs down the walls, broad patches in the paint and stone, dust on sills, faint patches on the roofs. Only ever darker or lighter by a few per cent. Adjustable during play. 0 = clean as before.")]
    [Range(0f, 2f)] public float lookWeathering = 1f;

    [Tooltip("Estimate sky visibility from the generated buildings. Off uses standard URP Lit shading.")]
    public bool streetLighting = true;
    [Tooltip("Compare the original shade (0) with the full baked sky and wall light (1). Adjustable during play.")]
    [Range(0f, 1f)] public float indirectLighting = 1f;
    [Tooltip("Light returned by coloured masonry and the ground. Adjust live without regenerating the city.")]
    [Range(0f, 2f)] public float bounceStrength = 1f;
    [Tooltip("Extra edge smoothing for desktop previews. Headsets use the pipeline's multisampling.")]
    public bool desktopSmaa = true;

    public enum GlassStyle { Current = 0, SoftDaylight = 1, StreetProbe = 2, Roofline = 3, OldGlass = 4 }

    [Header("Window glass")]
    [Tooltip("Change live with Street Lighting enabled. Soft Daylight and Roofline need no reflection probes. Street Probe and Old Glass use the existing environment reflection.")]
    public GlassStyle windowReflection = GlassStyle.StreetProbe;
    [Tooltip("Strength of the four alternate reflections. Current always shows the original glass.")]
    [Range(0f, 1.5f)] public float reflectionStrength = 1.5f;
    [Tooltip("Use 256 px HDR faces when at least 4 GB of graphics memory is reported. Disable for 128 px faces. Takes effect on the next city build.")]
    public bool highDetailReflections = true;

    static readonly Quaternion CitySun = Quaternion.Euler(43f, -34f, 0f);
    Texture2D streetSky, streetBounce, streetDirection;
    Texture3D streetHorizon, streetIndirect;
    Vector4 appliedGlass, appliedIndirect, appliedHaze, appliedWeather;
    const float HazeStart = 15f;   // metres from the eye before the haze begins (StreetDaylight CityHaze)
    const int StreetDirections = 24;
    const int HorizonSlices = StreetDirections / 2;

    void UpdateStreetSettings()
    {
        if (streetSky == null) return;
        var settings = new Vector4((int)windowReflection, reflectionStrength, 0f, 0f);
        var indirect = new Vector4(indirectLighting, bounceStrength, 0f, 0f);
        float hazeAt100 = Mathf.Clamp(lookHaze, 0f, 0.9f);
        var haze = hazeAt100 > 0f ? new Vector4(-Mathf.Log(1f - hazeAt100) / (100f - HazeStart), HazeStart, 1f, 0f) : Vector4.zero;
        var weather = new Vector4(Mathf.Max(0f, lookWeathering), 0f, 0f, 0f);
        if ((settings == appliedGlass && indirect == appliedIndirect && haze == appliedHaze && weather == appliedWeather) ||
            Shader.GetGlobalTexture("_CitySky") != streetSky) return;
        Shader.SetGlobalVector("_CityGlassSettings", settings);
        Shader.SetGlobalVector("_CityIndirectSettings", indirect);
        Shader.SetGlobalVector("_CityHaze", haze);
        Shader.SetGlobalVector("_CityWeather", weather);
        appliedGlass = settings;
        appliedIndirect = indirect;
        appliedHaze = haze;
        appliedWeather = weather;
    }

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
            if (Shader.GetGlobalTexture("_CitySky") == streetSky)
            {
                Shader.SetGlobalTexture("_CitySky", null);
                Shader.SetGlobalVector("_CityGlassSettings", Vector4.zero);
                Shader.SetGlobalVector("_CityIndirectSettings", Vector4.zero);
                Shader.SetGlobalVector("_CityHaze", Vector4.zero);
                Shader.SetGlobalVector("_CityWeather", Vector4.zero);
            }
            appliedGlass = appliedIndirect = appliedHaze = appliedWeather = Vector4.zero;
            if (Shader.GetGlobalTexture("_CityIndirect") == streetIndirect) Shader.SetGlobalTexture("_CityIndirect", null);
            Destroy(streetIndirect);
            streetIndirect = null;
            if (Shader.GetGlobalTexture("_CityHorizon") == streetHorizon) Shader.SetGlobalTexture("_CityHorizon", null);
            Destroy(streetHorizon);
            streetHorizon = null;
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

    // Linear mean albedos sampled from the facade scans, before the lot's paint
    // tint. Avoid making the full-resolution textures CPU-readable at runtime.
    static Color WallReflectance(Material mat)
    {
        Color scan = new Color(0.35f, 0.33f, 0.30f);
        if (mat == null) return scan;
        string name = mat.name;
        if (name.StartsWith("Facade_BrickRed")) scan = new Color(0.329f, 0.099f, 0.047f);
        else if (name.StartsWith("Facade_BrickYellow")) scan = new Color(0.510f, 0.446f, 0.304f);
        else if (name.StartsWith("Facade_BrickOchre")) scan = new Color(0.294f, 0.194f, 0.093f);
        else if (name.StartsWith("Facade_PlasterCream") || name.StartsWith("Facade_PlasterOchre"))
            scan = new Color(0.224f, 0.199f, 0.165f);
        else if (name.StartsWith("Facade_Plaster")) scan = new Color(0.212f, 0.198f, 0.177f);
        if (mat.HasProperty("_BaseColor")) scan *= mat.GetColor("_BaseColor").linear;
        return new Color(Mathf.Min(0.82f, scan.r), Mathf.Min(0.82f, scan.g), Mathf.Min(0.82f, scan.b));
    }

    // Trace the generated skyline once in metres. The three levels represent
    // eye height, middle floors and upper floors. Both eyes see the same field.
    System.Action BeginStreetSky()
    {
        float x0 = xs[0] - 3f, z0 = zs[0] - 3f;
        float spanX = xs[gw] - x0 + 3f, spanZ = zs[gd] - z0 + 3f;
        int w = Mathf.Clamp(Mathf.CeilToInt(spanX * 2.5f), 32, 512);
        int h = Mathf.Clamp(Mathf.CeilToInt(spanZ * 2.5f), 32, 512);
        float sx = w / spanX, sz = h / spanZ;
        var heights = new float[w * h];
        var reflectance = new Color[w * h];
        var contact = new float[w * h];
        foreach (var entry in wallShells)
        {
            var shell = entry.Value;
            Color albedo = WallReflectance(shell.go.GetComponent<MeshRenderer>().sharedMaterial);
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
                    if (dx != 0f || dz != 0f) continue;
                    float height = roof == null ? hi.y : RoofHeightAt(roof, p);
                    if (height <= heights[k]) continue;
                    heights[k] = height;
                    reflectance[k] = albedo;
                }
        }

        var sky = new Color[w * h];
        var bounce = new Color[w * h];
        var direction = new Color[w * h];
        int hw = (w + 1) / 2, hh = (h + 1) / 2;
        var horizonData = new Color32[hw * hh * HorizonSlices];
        var indirect = new Color32[3 * w * h];
        // Once the roof heights and albedos are known, trace the skyline
        // concurrently with the facades. Overhangs are applied only after
        // planning all the balconies. Texture upload remains on the main thread.
        Vector3 sun = transform.InverseTransformDirection(CitySun * Vector3.back);
        float ratio = lookSunIntensity / Mathf.Max(0.1f, lookSkyLight);
        void Trace() => TraceStreetLight(w, h, sx, sz, heights, sun,
            sky, bounce, direction, horizonData, reflectance, ratio, indirect);
#if UNITY_WEBGL && !UNITY_EDITOR
        Trace();
#else
        var trace = System.Threading.Tasks.Task.Run(Trace);
#endif
        return () =>
        {
#if !UNITY_WEBGL || UNITY_EDITOR
            trace.GetAwaiter().GetResult();
#endif
            BakeStreetOverhangs(w, h, x0, z0, sx, sz, indirect);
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
            // Interpolate across street position and azimuth. Only azimuth wraps.
            streetHorizon = new Texture3D(hw, hh, HorizonSlices,
                UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm,
                UnityEngine.Experimental.Rendering.TextureCreationFlags.None) {
                name = "_CityHorizon", wrapModeU = TextureWrapMode.Clamp, wrapModeV = TextureWrapMode.Clamp,
                wrapModeW = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear
            };
            streetHorizon.SetPixelData(horizonData, 0);
            streetHorizon.Apply(false, true);
            Shader.SetGlobalTexture("_CityHorizon", streetHorizon);
            Shader.SetGlobalVector("_CityHorizonScale", new Vector4(w / (2f * hw), h / (2f * hh), 0f, 0f));
            streetIndirect = new Texture3D(w, h, 3, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm,
                UnityEngine.Experimental.Rendering.TextureCreationFlags.None) {
                name = "_CityIndirect", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            streetIndirect.SetPixelData(indirect, 0);
            streetIndirect.Apply(false, true);
            Shader.SetGlobalTexture("_CityIndirect", streetIndirect);
            UpdateStreetSettings();
            Shader.SetGlobalVector("_CityBounds", new Vector4(x0, z0, 1f / spanX, 1f / spanZ));
            Shader.SetGlobalMatrix("_CityWorldToLocal", transform.worldToLocalMatrix);
        };
    }

    static void TraceStreetLight(int w, int h, float sx, float sz, float[] heights, Vector3 sun,
        Color[] sky, Color[] bounce, Color[] direction, Color32[] horizonData,
        Color[] reflectance, float sunToSky, Color32[] indirect)
    {
        // Lowest sunlit height in each street column. A tall obstruction
        // can shade the bottom of the opposite facade while its crown is lit.
        var shade = new float[heights.Length];
        float step = 1f / Mathf.Max(0.01f, Mathf.Max(Mathf.Abs(sun.x * sx), Mathf.Abs(sun.z * sz)));
        var workers = new System.Threading.Tasks.ParallelOptions {
            MaxDegreeOfParallelism = Mathf.Clamp(System.Environment.ProcessorCount - 1, 1, 8)
        };
        System.Threading.Tasks.Parallel.For(0, h, workers, z =>
        {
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
        });

        const int directions = StreetDirections;
        // Retain every third ray's first visible facade. The low two bits
        // describe the outward face and the other bits hold its cell + 1.
        const int linkCount = directions / 3;
        int cells = w * h;
        var links = new int[cells * linkCount];
        var firstBounce = new Color[cells * 3];
        Color sunlight = new Color(1f, 0.944f, 0.858f) * (sunToSky / directions);
        int hw = (w + 1) / 2, sliceSize = hw * ((h + 1) / 2);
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
        // One worker owns both rows of each horizon texel. Keep the sum order
        // identical within each 2x2 cell and wait for all rows before blurring.
        System.Threading.Tasks.Parallel.For(0, (h + 1) / 2, workers, pair =>
        {
          for (int z = 2 * pair; z < h && z < 2 * pair + 2; z++)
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
                            if (i % 3 == 1 && heights[front] <= 0f)
                            {
                                int face = faceX ? (ix > 0 ? 0 : 1) : (iz > 0 ? 2 : 3);
                                links[k * linkCount + i / 3] = ((wall + 1) << 2) | face;
                            }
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
                                float reflectedHigh = gain * (Elevation(top - 14f, d) - Elevation(sill - 14f, d));
                                high += reflectedHigh;
                                Color radiance = reflectance[wall] * sunlight;
                                firstBounce[k] += radiance * reflected;
                                firstBounce[k + cells] += radiance * reflectedMid;
                                firstBounce[k + 2 * cells] += radiance * reflectedHigh;
                            }
                        }
                        first = Mathf.Max(first, (roof - 1f) / d);
                        second = Mathf.Max(second, (roof - 7f) / d);
                        third = Mathf.Max(third, (roof - 14f) / d);
                        if (third > 4f) break;
                    }
                    float streetSky = SkyFraction(first), middleSky = SkyFraction(second), upperSky = SkyFraction(third);
                    a += streetSky;
                    b += middleSky;
                    c += upperSky;
                    // Reuse the skyline already traced at three heights. Each texel
                    // averages two directions over 2x2 cells. Eight contributions
                    // of up to 31 fit in a byte. Alpha counts only outdoor samples.
                    int bin = (i / 2) * sliceSize + (z / 2) * hw + x / 2;
                    Color32 sum = horizonData[bin];
                    sum.r += (byte)(31f * streetSky + 0.5f);
                    sum.g += (byte)(31f * middleSky + 0.5f);
                    sum.b += (byte)(31f * upperSky + 0.5f);
                    sum.a += 31;
                    horizonData[bin] = sum;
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
        });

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
        // Read only the completed first pass. A shaded wall can now return
        // light from a sunlit neighbour without energy depending on scan order.
        // The visible vertical extent sets each wall's share of the hemisphere.
        var returned = new Color[cells];
        int[] frontOffset = { -1, 1, -w, w };
        for (int level = 0; level < 3; level++)
        {
            float y = level == 0 ? 1f : level == 1 ? 7f : 14f;
            int offset = level * cells;
            for (int k = 0; k < cells; k++)
            {
                if (heights[k] > 0f) continue;
                Color value = firstBounce[offset + k];
                float enclosure = 0f;
                for (int j = 0; j < linkCount; j++)
                {
                    int link = links[k * linkCount + j];
                    if (link == 0) continue;
                    int wall = (link >> 2) - 1;
                    int front = wall + frontOffset[link & 3];
                    float xDist = (wall % w - k % w) / sx, zDist = (wall / w - k / w) / sz;
                    float d = Mathf.Sqrt(xDist * xDist + zDist * zDist);
                    float extent = 0.5f * (Elevation(heights[wall] - y, d) + Elevation(y, d));
                    float fraction = extent / linkCount;
                    enclosure += fraction * Mathf.Clamp01(1f - d / 3.5f);
                    Color incident = firstBounce[offset + front];
                    float skyLight = sky[front][level];
                    incident += new Color(0.85f, 0.96f, 1.16f) * skyLight;
                    value += reflectance[wall] * incident * fraction;
                }
                // RGB is diffuse return relative to ambient, A is short-range
                // enclosure. Filter against the same outdoor coverage as the sky.
                value.a = enclosure;
                returned[k] = value;
            }
            Soften(returned);
            System.Array.Copy(returned, 0, firstBounce, offset, cells);
            System.Array.Clear(returned, 0, cells);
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
                for (int level = 0; level < 3; level++)
                {
                    int index = k + level * cells;
                    indirect[index] = firstBounce[index] / weight;
                }
            }
            else sky[k] = Color.white; // exposed rooftop beyond the facade border
            direction[k] += new Color(0.5f, 0.5f, 0.5f, 0.5f);
        }
    }

    void PrepareStreetLighting(Transform buildings, GameObject road, System.Action finishSky)
    {
        ReleaseStreetLighting();
        if (!lookEnabled || !realisticScale || wallShells.Count == 0) return;
        Shader shader = streetLighting && lookDaylight ? Resources.Load<Shader>("StreetDaylight") : null;
        if (shader != null && shader.isSupported)
        {
            UnityEngine.Profiling.Profiler.BeginSample("MazeCity.BakeStreetLighting");
            try
            {
                finishSky?.Invoke();
                BakeWallContacts();
            }
            finally { UnityEngine.Profiling.Profiler.EndSample(); }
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
                    // The glass keeps its shadow: the buildings are hollow, and without it the sun
                    // shines in through one window and out of another onto the street.
                    if (source == facadeGlassMaterial || source == fGlass || source.name == "DecorGlass") copy.EnableKeyword("CITY_GLASS");
                    else if (source == roadMaterial) copy.EnableKeyword("CITY_ROAD");
                    else if (source == sidewalkMaterial) copy.EnableKeyword("CITY_PAVING");
                    else if (source.name.StartsWith("Facade_Brick")) copy.EnableKeyword("CITY_BRICK");
                    else if (source.name.StartsWith("Facade_Plaster")) copy.EnableKeyword("CITY_PLASTER");
                    else if (source == runtimeFlatRoof || runtimeRoofMats.Contains(source))
                    {
                        // Roofing: faint patches against the repeat of the texture, rain streaks to the eave
                        int roofing = runtimeRoofMats.IndexOf(source);
                        copy.EnableKeyword(roofing >= 0 && roofTileIdx.Contains(roofing) ? "CITY_TILE" : "CITY_ROOF");
                    }
                    else if ((fTrim != null && System.Array.IndexOf(fTrim, source) >= 0) || (fStone != null && source == fStone))
                        copy.EnableKeyword("CITY_STONE");   // stone and cast trims: broad tone, dust on the upper faces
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
        if (lookDaylightRoutine != null)
        {
            StopCoroutine(lookDaylightRoutine);
            EndProbeCapture();
        }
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
            foreach (Light l in FindObjectsByType<Light>())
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

    // Let the previous city finish unloading before capturing the new streets.
    // The Editor can recalculate ambient light during startup, so keep restoring it after capture.
    System.Collections.IEnumerator LookDaylightLoop()
    {
        yield return null;
        if (lookDaylight) RenderSettings.ambientProbe = lookSkyProbe;
        int probes = 0;
#if !UNITY_ANDROID || UNITY_EDITOR
        var pending = new List<ReflectionProbe>();
        probes = BuildReflectionProbes(pending);
        Vector3 viewer = xrOrigin != null ? xrOrigin.position : transform.TransformPoint(TilePos(StartTile.x, StartTile.y));
        pending.Sort((a, b) => (a.transform.position - viewer).sqrMagnitude.CompareTo((b.transform.position - viewer).sqrMagnitude));
        // Prioritise spawn and submit only one six-face capture per frame.
        if (probes > 0)
        {
            ReflectionProbe.UpdateCachedState();
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += ShowProbeStreet;
            try
            {
                foreach (var probe in pending)
                {
                    if (probe == null) continue;
                    probe.RenderProbe();
                    yield return null;
                    RestoreProbeStreet();
                    if (lookDaylight) RenderSettings.ambientProbe = lookSkyProbe;
                }
            }
            finally { EndProbeCapture(); }
        }
#endif
        string state = "the scene's own sky light";
        if (lookDaylight)
        {
            for (int frame = 1; frame < 90; frame++)
            {
                yield return null;
                RenderSettings.ambientProbe = lookSkyProbe;
            }
            state = "light from the sky: floor " + SkyLight(Vector3.up).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    + ", wall " + SkyLight(Vector3.right).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    + ", ceiling " + SkyLight(Vector3.down).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        }
        Debug.Log($"[MazeCity] daylight: {state}, {probes} reflection probe(s) at {StreetProbeResolution}px, glass {windowReflection} at {reflectionStrength}");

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

    // Distant streets may have had their trim and stand-in panes culled by
    // the player camera. Restore only batched geometry for the six faces of
    // a probe and hide it before any game, headset or overview camera draws.
    readonly List<GameObject> probeStreet = new List<GameObject>();

    void ShowProbeStreet(UnityEngine.Rendering.ScriptableRenderContext context, Camera camera)
    {
        if (camera.cameraType != CameraType.Reflection)
        {
            RestoreProbeStreet();
            return;
        }
        if (probeStreet.Count != 0) return;
        Vector3 centre = camera.transform.position;
        void Include(List<DecorGroup> parts, float radius)
        {
            foreach (var part in parts)
            {
                if (part.t == null || part.t.gameObject.activeSelf) continue;
                float dx = centre.x - part.centre.x, dz = centre.z - part.centre.z;
                float reach = radius + part.radius;
                if (dx * dx + dz * dz > reach * reach) continue;
                probeStreet.Add(part.t.gameObject);
                part.t.gameObject.SetActive(true);
            }
        }
        Include(facadeParts, 28f);
        Include(facadeRoofParts, 36f);
    }

    void RestoreProbeStreet()
    {
        foreach (var go in probeStreet)
            if (go != null) go.SetActive(false);
        probeStreet.Clear();
    }

    void EndProbeCapture()
    {
        UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= ShowProbeStreet;
        RestoreProbeStreet();
    }

    void OnDisable() => EndProbeCapture();

    // Prefer a nearby junction over a dead end, without pulling the capture
    // far from the centre of its projection box. All distances are in metres.
    Vector3 StreetCapture(Vector3 centre)
    {
        Vector3 capture = centre;
        float best = float.PositiveInfinity;
        for (int x = 1; x < gw - 1; x++)
            for (int z = 1; z < gd - 1; z++)
            {
                if (!open[x, z]) continue;
                Vector3 street = new Vector3((xs[x] + xs[x + 1]) * 0.5f, centre.y, (zs[z] + zs[z + 1]) * 0.5f);
                float score = (street - centre).sqrMagnitude;
                if (score >= best) continue;
                int exits = (open[x-1,z] ? 1 : 0) + (open[x+1,z] ? 1 : 0)
                          + (open[x,z-1] ? 1 : 0) + (open[x,z+1] ? 1 : 0);
                score += exits < 2 ? 64f : exits == 2 ? 16f : 0f;
                if (score >= best) continue;
                best = score;
                capture = street;
            }
        return capture;
    }

    int StreetProbeResolution => highDetailReflections && SystemInfo.graphicsMemorySize >= 4096 ? 256 : 128;

    // One static capture per district, regardless of the resolution.
    int BuildReflectionProbes(List<ReflectionProbe> pending)
    {
        if (lookProbes != null) Destroy(lookProbes);
        if (!lookReflections || root == null || xs == null || zs == null || gw < 1 || gd < 1) return 0;
        lookProbes = new GameObject("ReflectionProbes");
        lookProbes.transform.SetParent(root, false);
        float x0 = xs[0], x1 = xs[gw], z0 = zs[0], z1 = zs[gd];
        int nx = Mathf.Clamp(Mathf.RoundToInt((x1 - x0) / 45f), 1, 5);
        int nz = Mathf.Clamp(Mathf.RoundToInt((z1 - z0) / 45f), 1, 5);
        float cx = (x1 - x0) / nx, cz = (z1 - z0) / nz;
        int resolution = StreetProbeResolution;
        float overlap = Mathf.Min(10f, 0.32f * Mathf.Min(cx, cz));
        int mask = ~((1 << 30) | (1 << 31));   // not the alley mist and not the player marker of the map (TopDownView)
        int made = 0;
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                var go = new GameObject("Probe_" + i + "_" + j);
                go.transform.SetParent(lookProbes.transform, false);
                Vector3 centre = new Vector3(x0 + (i + 0.5f) * cx, sidewalkHeight + 3.25f, z0 + (j + 0.5f) * cz);
                Vector3 capture = StreetCapture(centre);
                go.transform.localPosition = capture;
                var probe = go.AddComponent<ReflectionProbe>();
                probe.mode = UnityEngine.Rendering.ReflectionProbeMode.Realtime;
                probe.refreshMode = UnityEngine.Rendering.ReflectionProbeRefreshMode.ViaScripting;
                probe.timeSlicingMode = UnityEngine.Rendering.ReflectionProbeTimeSlicingMode.NoTimeSlicing;
                // Neighbouring weights ramp over the same interval. Keep the
                // floor and upper storeys clear of the vertical blend zones.
                probe.size = new Vector3(cx + overlap, 60f, cz + overlap);
                probe.center = centre - capture + Vector3.up * 14f;
                probe.blendDistance = overlap;
                probe.boxProjection = true;
                probe.resolution = resolution;
                probe.hdr = true;
                probe.importance = 1;
                probe.nearClipPlane = 0.3f;
                probe.farClipPlane = 1000f;
                probe.clearFlags = UnityEngine.Rendering.ReflectionProbeClearFlags.Skybox;
                probe.cullingMask = mask;
                pending.Add(probe);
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
        foreach (var mesh in trimmedDoors.Values)
            if (Application.isPlaying) Destroy(mesh);
            else DestroyImmediate(mesh);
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
