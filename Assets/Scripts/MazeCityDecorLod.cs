using System.Collections.Generic;
using UnityEngine;

// Distance levels for the window and door models. This is another part of MazeCityGenerator (partial class, see
// MazeCityDecor.cs). The scans are the heavy part of the city: 3,700 to 46,000 triangles per model (the decorative square
// windows 45,000 to 61,000 for half a metre of glass), and every one is drawn again for the shadow of the sun. When the city
// is built every model gets three simplified copies (MazeMeshSimplifier.cs) that are at most 0.75, 2 and 5 mm off the scan.
// They take over from 3, 7 and 14 m (times Decor Lod Distance and the size of the copy), so the difference stays below half
// a pixel in the headset. A copy keeps the vertex data of the scan: shading, UVs, the glass and the frame colours stay
// exactly the same, and the shadows use the copy too. The copies are made on worker threads while the facades are built,
// and swapped in the same 0.15 s check that switches far buildings off (LateUpdate in MazeCityDecor.cs).
public partial class MazeCityGenerator
{
    static readonly float[] DecorLodErrors = { 0.00075f, 0.002f, 0.005f };   // metres off the scan, per copy
    static readonly float[] DecorLodFrom = { 3f, 7f, 14f };                  // metres at which each copy takes over
    const float DecorLodHysteresis = 0.6f;                                   // so a copy does not flip at its distance
    const int DecorLodMinTriangles = 800;                                    // smaller meshes keep only the scan

    [System.Serializable]
    struct DecorLod
    {
        public MeshFilter filter;
        public Mesh lod0, lod1, lod2, lod3;
        public Vector3 centre;   // world position of the middle of the mesh
        public float scale;      // this copy of the model is this many times the size of the measured model
        public int level;
        public int group;        // its building in decorGroups
    }

    sealed class DecorLodJob
    {
        public Mesh source;
        public float refScale;
        public System.Threading.Tasks.Task<int[][][]> work;
    }

    // Non-readonly so Unity restores it on script reload (as decorGroups)
    List<DecorLod> decorLods = new List<DecorLod>();
    readonly Dictionary<Mesh, DecorLodJob> decorLodJobs = new Dictionary<Mesh, DecorLodJob>();
    readonly List<Mesh> decorLodMeshes = new List<Mesh>();
    readonly List<MeshFilter> decorLodScratch = new List<MeshFilter>(8);

    static float MaxComponent(Vector3 v)
    {
        return Mathf.Max(Mathf.Abs(v.x), Mathf.Max(Mathf.Abs(v.y), Mathf.Abs(v.z)));
    }

    // The copies of the previous build go (called at the start of BuildDecor)
    void ReleaseDecorLods()
    {
        foreach (DecorLodJob job in decorLodJobs.Values)
        {
            if (job.work == null) continue;
            try { job.work.Wait(); }
            catch (System.Exception) { }   // a failed job has nothing to release
        }
        decorLodJobs.Clear();
        foreach (Mesh mesh in decorLodMeshes)
        {
            if (mesh == null) continue;
            if (Application.isPlaying) Destroy(mesh);
            else DestroyImmediate(mesh);
        }
        decorLodMeshes.Clear();
        decorLods.Clear();
    }

    // Starts the copies of every heavy mesh of a measured model (MeasureDecorPiece, before the model becomes a template).
    // The model stands unrotated at the origin, so its world space is the space the errors are measured in (metres).
    void QueueDecorLods(GameObject probe)
    {
        if (decorLodDistance <= 0f) return;
        foreach (MeshFilter mf in probe.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = mf.sharedMesh;
            if (mesh == null || decorLodJobs.ContainsKey(mesh) || !mesh.isReadable || mf.name == "DecorHoles") continue;
            int subs = mesh.subMeshCount, triangles = 0;
            bool ok = subs > 0;
            for (int s = 0; s < subs && ok; s++)
            {
                if (mesh.GetTopology(s) != MeshTopology.Triangles) ok = false;
                else triangles += (int)mesh.GetIndexCount(s) / 3;
            }
            if (!ok || triangles < DecorLodMinTriangles) continue;

            Matrix4x4 toModel = mf.transform.localToWorldMatrix;
            Vector3[] vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; i++) vertices[i] = toModel.MultiplyPoint3x4(vertices[i]);
            var tris = new int[subs][];
            for (int s = 0; s < subs; s++) tris[s] = mesh.GetTriangles(s);
            var job = new DecorLodJob { source = mesh, refScale = MaxComponent(mf.transform.lossyScale) };
            float[] errors = DecorLodErrors;
#if UNITY_WEBGL && !UNITY_EDITOR
            job.work = System.Threading.Tasks.Task.FromResult(MazeMeshSimplifier.Simplify(vertices, tris, errors));
#else
            job.work = System.Threading.Tasks.Task.Run(() => MazeMeshSimplifier.Simplify(vertices, tris, errors));
#endif
            decorLodJobs.Add(mesh, job);
        }
    }

    // Every copy of a template remembers its meshes (PlaceDecor, right after the copy is made)
    void RegisterDecorLods(GameObject go, Transform group)
    {
        if (decorLodJobs.Count == 0 || go == null) return;
        int gi = decorGroups.Count - 1;
        if (gi < 0 || decorGroups[gi].t != group)
        {
            gi = -1;
            for (int i = 0; i < decorGroups.Count; i++)
                if (decorGroups[i].t == group) { gi = i; break; }
            if (gi < 0) return;
        }
        decorLodScratch.Clear();
        go.GetComponentsInChildren(true, decorLodScratch);
        for (int i = 0; i < decorLodScratch.Count; i++)
        {
            MeshFilter mf = decorLodScratch[i];
            Mesh mesh = mf.sharedMesh;
            DecorLodJob job;
            if (mesh == null || !decorLodJobs.TryGetValue(mesh, out job)) continue;
            var lod = new DecorLod();
            lod.filter = mf;
            lod.lod0 = mesh;
            lod.group = gi;
            lod.centre = mf.transform.TransformPoint(mesh.bounds.center);
            lod.scale = Mathf.Max(0.05f, MaxComponent(mf.transform.lossyScale) / Mathf.Max(1e-6f, job.refScale));
            decorLods.Add(lod);
        }
        decorLodScratch.Clear();
    }

    // Waits for the copies, makes their meshes and hands them to the placed models (end of BuildDecor)
    void FinishDecorLods()
    {
        if (decorLodJobs.Count == 0) return;
        int levels = DecorLodErrors.Length;
        var chains = new Dictionary<Mesh, Mesh[]>(decorLodJobs.Count);
        long scanTris = 0;
        var levelTris = new long[levels];
        int failed = 0;
        foreach (DecorLodJob job in decorLodJobs.Values)
        {
            int[][][] result = null;
            try { result = job.work.GetAwaiter().GetResult(); }
            catch (System.Exception ex)
            {
                if (++failed <= 2) Debug.LogWarning("[MazeCity] decor LOD of " + job.source.name + " failed, the scan is kept: " + ex.Message);
            }
            var chain = new Mesh[levels + 1];
            chain[0] = job.source;
            int previous = 0;
            for (int s = 0; s < job.source.subMeshCount; s++) previous += (int)job.source.GetIndexCount(s) / 3;
            scanTris += previous;
            for (int l = 0; l < levels; l++)
            {
                chain[l + 1] = chain[l];
                if (result == null || result[l] == null || result[l].Length != job.source.subMeshCount)
                {
                    levelTris[l] += previous;
                    continue;
                }
                int count = 0;
                for (int s = 0; s < result[l].Length; s++) count += result[l][s].Length / 3;
                if (count > previous * 0.9f)
                {
                    levelTris[l] += previous;   // hardly fewer triangles: keep the finer one
                    continue;
                }
                Mesh copy = Instantiate(job.source);
                copy.name = job.source.name + "_LOD" + (l + 1);
                for (int s = 0; s < result[l].Length; s++) copy.SetTriangles(result[l][s], s, false);
                copy.UploadMeshData(true);   // only the GPU needs it
                decorLodMeshes.Add(copy);
                chain[l + 1] = copy;
                previous = count;
                levelTris[l] += count;
            }
            chains[job.source] = chain;
        }

        for (int i = 0; i < decorLods.Count; i++)
        {
            DecorLod d = decorLods[i];
            Mesh[] chain;
            if (d.lod0 == null || !chains.TryGetValue(d.lod0, out chain)) continue;
            d.lod1 = chain[1];
            d.lod2 = chain[2];
            d.lod3 = chain[3];
            decorLods[i] = d;
        }

        // The copies of a building are listed together, so the check only walks the buildings that are switched on
        decorLods.Sort((a, b) => a.group.CompareTo(b.group));
        for (int i = 0; i < decorGroups.Count; i++)
        {
            DecorGroup g = decorGroups[i];
            g.lodStart = 0;
            g.lodCount = 0;
            decorGroups[i] = g;
        }
        for (int i = 0; i < decorLods.Count; )
        {
            int gi = decorLods[i].group, j = i;
            while (j < decorLods.Count && decorLods[j].group == gi) j++;
            if (gi >= 0 && gi < decorGroups.Count)
            {
                DecorGroup g = decorGroups[gi];
                g.lodStart = i;
                g.lodCount = j - i;
                decorGroups[gi] = g;
            }
            i = j;
        }

        decorLog.Append("  distance copies of ").Append(decorLodJobs.Count).Append(" meshes for ").Append(decorLods.Count)
            .Append(" placed models: ").Append(scanTris).Append(" triangles in the scans, ");
        for (int l = 0; l < levels; l++)
        {
            decorLog.Append(scanTris > 0 ? Mathf.RoundToInt(100f * levelTris[l] / scanTris) : 100).Append("% from ")
                .Append(DecorLodFrom[l].ToString("0", System.Globalization.CultureInfo.InvariantCulture)).Append(" m");
            decorLog.Append(l + 1 < levels ? ", " : "");
        }
        if (failed > 0) decorLog.Append(" (").Append(failed).Append(" failed, they keep the scan)");
        decorLog.Append("\n");
    }

    // Swaps the copies of one building that is switched on (LateUpdate in MazeCityDecor.cs)
    void UpdateDecorLods(DecorGroup g, Vector3 cp)
    {
        int end = Mathf.Min(decorLods.Count, g.lodStart + g.lodCount);
        float k = decorLodDistance;
        for (int i = g.lodStart; i < end; i++)
        {
            DecorLod d = decorLods[i];
            if (d.filter == null) continue;
            int lv = 0;
            if (k > 0f)
            {
                float dx = d.centre.x - cp.x, dy = d.centre.y - cp.y, dz = d.centre.z - cp.z;
                float dist = Mathf.Sqrt(dx * dx + dy * dy + dz * dz) / (k * d.scale);
                lv = Mathf.Clamp(d.level, 0, 3);
                while (lv < 3 && dist > DecorLodFrom[lv] + DecorLodHysteresis) lv++;
                while (lv > 0 && dist < DecorLodFrom[lv - 1] - DecorLodHysteresis) lv--;
            }
            if (lv == d.level) continue;
            Mesh mesh = lv == 1 ? d.lod1 : (lv == 2 ? d.lod2 : (lv == 3 ? d.lod3 : d.lod0));
            if (mesh == null) mesh = d.lod0;
            if (mesh == null) continue;
            d.filter.sharedMesh = mesh;
            d.level = lv;
            decorLods[i] = d;
        }
    }
}
