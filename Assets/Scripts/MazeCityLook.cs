using UnityEngine;

// The "not plastic" pass over the whole city. This is another part of MazeCityGenerator (partial class): Generate() calls ApplyLook()
// when the city is built, in Play mode only. Nothing is changed outside Play mode, so no scene or project file is touched by it.
//   - Tone mapping (ACES), a little more contrast, a little less saturation and a faint bloom on the brightest spots, as a global
//     Volume made in code. Without tone mapping the sun-lit walls clip to flat colours, which is a big part of the toy look.
//   - On a PC (and in the Editor) the quality level "Ultra" is used when the current one is another. Only that level has the
//     Quality URP Config, with HDR and the ambient occlusion that darkens corners, window reveals and the places under cornices
//     and balconies. The level that was set before is put back when Play mode ends. Not on Android: a headset build keeps the
//     light settings.
//   - The Post Processing tick on the cameras is switched on (it is off on some).
//   - Wall Variation: each building gets a slightly different shade of its row's wall colour (MazeCityBuildings.cs).
// Look Enabled = false makes the city render as before (the facade details and the new materials stay).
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

    GameObject lookObject;
    int lookQualityBefore = -1;

    void ApplyLook()
    {
        if (!Application.isPlaying || !lookEnabled) return;

        string quality = "unchanged";
#if !UNITY_ANDROID || UNITY_EDITOR
        if (lookDesktopQuality) quality = SelectDesktopQuality();
        BuildLookVolume();
        int cams = LookCameras();
        StartCoroutine(LookCameraLoop());   // a camera that appears a little later (the headset rig) gets the tick too
        Debug.Log("[MazeCity] look: quality " + quality + ", " + (lookToneMapping ? "ACES tone mapping" : "no tone mapping") + ", post processing switched on for " + cams + " camera(s)");
#else
        Debug.Log("[MazeCity] look: Android build, post processing and the quality level are left as they are");
#endif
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
