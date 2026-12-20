using System.Collections.Generic;
using UnityEngine;

public partial class MazeCityGenerator
{
    // One single-channel, camera-independent contact map for the city. Each
    // wall has its own strip. Stone facing and boards share the wall's chart.
    // Two spare texels on each side keep bilinear taps inside the chart.
    sealed class WallChart
    {
        public RectInt pixels;
        public float left, bottom, scale;
        public bool alongZ;

        public Vector4 Wear(Vector3 p, float shelter = 0f, float runoff = 0f)
        {
            float u = (alongZ ? p.z : p.x) - left;
            float x = Mathf.Clamp(u * scale + 2, 0.5f, pixels.width - 0.5f);
            float y = Mathf.Clamp((p.y - bottom) * scale + 2, 0.5f, pixels.height - 0.5f);
            // Negative W tags generated contacts. Imported models, plain
            // meshes and UV sets filled by the batcher must never cast them.
            return new Vector4(shelter, runoff, pixels.x + x, -1f - (pixels.y + y));
        }
    }

    static int WallSide(Vector3 n) => n.x > 0.5f ? 0 : n.x < -0.5f ? 1 : n.z > 0f ? 2 : 3;

    Texture2D streetRelief;
    byte[] reliefPixels;
    int reliefWidth, reliefHeight;
    readonly List<(DecorSeg face, float centre, float width, float height, float depth)> streetOverhangs =
        new List<(DecorSeg, float, float, float, float)>();

    void PlanWallCharts()
    {
        streetOverhangs.Clear();
        reliefPixels = null;
        if (!Application.isPlaying || !lookEnabled || !lookDaylight || !streetLighting || wallShells.Count == 0) return;
        var shells = new List<ShellInfo>(wallShells.Values);
        shells.Sort((a, b) => b.size.y.CompareTo(a.size.y));
        // Pack by height. Reduce the density for very large maps instead of
        // allocating an unbounded texture or silently losing the last walls.
        int limit = Mathf.Min(4096, SystemInfo.maxTextureSize);
        for (int density = 10; density >= 1; density--)
        {
            int x = 1, y = 1, row = 0;
            bool fits = true;
            foreach (var sh in shells)
            {
                int h = Mathf.CeilToInt(sh.size.y * density) + 4;
                for (int side = 0; side < 4; side++)
                {
                    bool z = side < 2;
                    float length = z ? sh.size.z : sh.size.x;
                    int w = Mathf.CeilToInt(length * density) + 4;
                    if (x + w > limit) { x = 0; y += row; row = 0; }
                    if (y + h > limit || w > limit) { fits = false; break; }
                    sh.charts[side] = new WallChart {
                        pixels = new RectInt(x, y, w, h), scale = density, alongZ = z,
                        left = (z ? sh.center.z : sh.center.x) - 0.5f * length,
                        bottom = sh.center.y - 0.5f * sh.size.y
                    };
                    x += w;
                    row = Mathf.Max(row, h);
                }
                if (!fits) break;
            }
            if (!fits) continue;
            reliefWidth = limit;
            reliefHeight = y + row;
            reliefPixels = new byte[reliefWidth * reliefHeight];
            return;
        }
        foreach (var sh in shells) System.Array.Clear(sh.charts, 0, 4);
    }

    // Approximate the fraction of the sky cut off by a rectangular projection.
    // A projecting sill shelters more wall below than above. Combine by maximum
    // so intersecting jambs, sills and heads don't create black corner blotches.
    void WallContact(int lot, Vector3 normal, float left, float right, float bottom, float top,
                     float spread, float below, float above, float strength, float rise = 0f, float jamb = 0f)
    {
        if (reliefPixels == null || !wallShells.TryGetValue(lot, out var shell)) return;
        WallChart chart = shell.charts[WallSide(normal)];
        RectInt rect = chart.pixels;
        float s = chart.scale;
        float u0 = chart.left - 1.5f / s, v0 = chart.bottom - 1.5f / s;
        int x0 = Mathf.Max(0, Mathf.FloorToInt((left - spread - u0) * s));
        int x1 = Mathf.Min(rect.width, Mathf.CeilToInt((right + spread - u0) * s));
        int y0 = Mathf.Max(0, Mathf.FloorToInt((bottom - below - v0) * s));
        int y1 = Mathf.Min(rect.height, Mathf.CeilToInt((top + above - v0) * s));
        // Use the spring line and radius of the actual reveal. For a shallow
        // arch the last few centimetres of the hood turn down onto the jamb.
        float centre = (left + right) * 0.5f;
        float half = (right - left) * 0.5f - jamb;
        float spring = top - 0.13f - rise;
        float radius = rise > 0f ? (half * half + rise * rise) / (2f * rise) : 0f;
        float cy = spring + rise - radius;
        for (int y = y0; y < y1; y++)
        {
            float v = v0 + y / s;
            float dv = v < bottom ? (bottom - v) / below : Mathf.Max(0f, v - top) / above;
            int row = rect.x + (rect.y + y) * reliefWidth;
            for (int x = x0; x < x1; x++)
            {
                float u = u0 + x / s;
                float du = Mathf.Max(0f, Mathf.Max(left - u, u - right)) / spread;
                float d;
                if (rise > 0f && v > spring)
                {
                    float xDist = Mathf.Abs(u - centre), yDist = v - cy;
                    float dist = Mathf.Sqrt(xDist * xDist + yDist * yDist);
                    float offset = Mathf.Max(0f, dist - radius - jamb);
                    d = Mathf.Max(du, offset / above);
                }
                else d = Mathf.Sqrt(du * du + dv * dv);
                if (d >= 1f) continue;
                float weight = (1f - d) * (1f - d) / (1f + 2f * d * d);
                int value = Mathf.RoundToInt(255f * strength * weight);
                if (value > reliefPixels[row + x]) reliefPixels[row + x] = (byte)value;
            }
        }
    }

    void RecordOverhang(FacadeCtx fc, DecorSeg s, float left, float right, float bottom, float depth)
    {
        WallContact(fc.index, s.normal, left, right, bottom, bottom + 0.12f,
            0.18f + depth * 0.55f, Mathf.Max(0.2f, depth * 2.8f), 0.19f, 0.55f);
        // The wall chart stops at the plinth. Keep the low projecting slabs
        // as well so their shelter can reach the pavement and adjacent trim.
        if (reliefPixels != null && depth > 0.4f && bottom > 1f && bottom < 5.5f && right > left)
            streetOverhangs.Add((s, (left + right) * 0.5f, right - left, bottom, depth));
    }

    void BakeStreetOverhangs(int w, int h, float x0, float z0, float sx, float sz, Color32[] indirect)
    {
        // Approximate the projected solid angle of the underside at the lowest
        // probe level. The upper slices are already above these projections.
        foreach (var slab in streetOverhangs)
        {
            DecorSeg face = slab.face;
            Vector3 c = DecorPoint(face, slab.centre, slab.height) + face.normal * (slab.depth * 0.5f);
            float dy = slab.height - 1f;
            float radius = Mathf.Min(5f, 2f * dy + 0.5f * slab.width);
            int left = Mathf.Max(0, Mathf.FloorToInt((c.x - radius - x0) * sx));
            int right = Mathf.Min(w, Mathf.CeilToInt((c.x + radius - x0) * sx));
            int bottom = Mathf.Max(0, Mathf.FloorToInt((c.z - radius - z0) * sz));
            int top = Mathf.Min(h, Mathf.CeilToInt((c.z + radius - z0) * sz));
            float area = slab.width * slab.depth;
            for (int z = bottom; z < top; z++)
                for (int x = left; x < right; x++)
                {
                    float dx = x0 + (x + 0.5f) / sx - c.x;
                    float dz = z0 + (z + 0.5f) / sz - c.z;
                    if (dx * face.normal.x + dz * face.normal.z < -0.5f * slab.depth) continue;
                    float r2 = dx * dx + dz * dz;
                    float d2 = r2 + dy * dy;
                    float cover = area * dy * dy / (Mathf.PI * d2 * d2 + area * dy * dy);
                    cover *= Mathf.Clamp01(2f - 2f * r2 / (radius * radius));
                    int k = z * w + x;
                    indirect[k].a += (byte)Mathf.RoundToInt((255 - indirect[k].a) * Mathf.Min(0.55f, 2f * cover));
                }
        }
        streetOverhangs.Clear();
    }

    void BakeWallContacts()
    {
        if (reliefPixels == null) return;
        streetRelief = new Texture2D(reliefWidth, reliefHeight, TextureFormat.R8, false, true) {
            name = "Masonry contacts", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
        };
        streetRelief.SetPixelData(reliefPixels, 0);
        streetRelief.Apply(false, true);
        reliefPixels = null;
        Shader.SetGlobalTexture("_CityRelief", streetRelief);
        Shader.SetGlobalVector("_CityReliefScale", new Vector4(1f / reliefWidth, 1f / reliefHeight, 0, 0));
    }
}
