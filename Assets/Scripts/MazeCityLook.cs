using UnityEngine;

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
//     Quality URP Config, with HDR, the long sharp shadows and the ambient occlusion that darkens corners, window reveals and
//     the places under cornices and balconies. The level that was set before is put back when Play mode ends.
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
    public float lookContrast = 10f;

    [Tooltip("Colour saturation of the grade. Negative = more muted, closer to a photo of a grey Swedish day.")]
    [Range(-40f, 20f)]
    public float lookSaturation = -12f;

    [Tooltip("Strength of the soft glow on the brightest spots (sun on a wall, glass). 0 = no bloom.")]
    [Range(0f, 1f)]
    public float lookBloom = 0.15f;

    [Tooltip("On a PC (and in the Editor) switch to the quality level Ultra while the game runs: only it has HDR and the ambient occlusion. Not used on Android.")]
    public bool lookDesktopQuality = true;

    [Tooltip("How much the wall colour differs from house to house (0 = every house of a row has exactly the same colour, 1 = about 12 percent lighter or darker).")]
    [Range(0f, 1f)]
    public float wallVariation = 1f;

    [Header("Daylight")]
    [Tooltip("The light from the sky and the sun set up to match, with a clear contrast between sun and shade. Off = the scene's own lighting. Only in Play mode.")]
    public bool lookDaylight = true;

    [Tooltip("How strong the light from the sky is on a floor under the open sky (it also stands in for the light thrown back by the sunny walls). Walls get two thirds of it, the undersides of balconies and cornices a third. Lower = darker shadows, more contrast; 0.5 was murky, 0.9 is a sunny day.")]
    [Range(0.1f, 1.5f)]
    public float lookSkyLight = 0.9f;

    [Tooltip("Strength of the sun. With Look Sky Light 0.9 a wall in the sun is about three times as bright as one in the shade.")]
    [Range(0.5f, 6f)]
    public float lookSunIntensity = 2.2f;

    [Tooltip("Reflection probes over the city, rendered once when it is built and the light is set: glass, metal and the sills reflect the streets and the sky. Not on Android.")]
    public bool lookReflections = true;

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
        var up = new Color(0.92f, 0.98f, 1.1f) * lookSkyLight;            // the sky: a little blue
        var down = new Color(1.05f, 0.98f, 0.88f) * (lookSkyLight * 0.33f);   // light thrown back by the street: a little warm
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
                go.transform.localPosition = new Vector3(x0 + (i + 0.5f) * cx, sidewalkHeight + 2.5f, z0 + (j + 0.5f) * cz);
                var probe = go.AddComponent<ReflectionProbe>();
                probe.mode = UnityEngine.Rendering.ReflectionProbeMode.Realtime;
                probe.refreshMode = UnityEngine.Rendering.ReflectionProbeRefreshMode.ViaScripting;
                probe.timeSlicingMode = UnityEngine.Rendering.ReflectionProbeTimeSlicingMode.NoTimeSlicing;
                probe.size = new Vector3(cx + 10f, 120f, cz + 10f);
                probe.center = new Vector3(0f, 45f, 0f);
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

    // The Ultra level is the one with the Quality URP Config (HDR, ambient occlusion). Returns the name of the level in use.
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
            bloom.threshold.Override(1f);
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
            if (data == null || data.renderPostProcessing) continue;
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
