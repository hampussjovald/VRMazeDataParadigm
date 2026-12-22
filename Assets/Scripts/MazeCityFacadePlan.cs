using System.Collections.Generic;
using UnityEngine;

// Facade details, part 2: which wall and which bay of a building gets what. The pieces themselves are in MazeCityFacades.cs.
// MazeCityDecor.cs calls these while it puts the windows and doors on a building:
//   FacadeBegin     once per building: style, mesh, random stream
//   FacadeSegBegin  per free wall: cornice and belt course; tells how far the face of the wall stands out (stone base, battens)
//   FacadePlan      per free wall: where the bay windows, the balconies and the shopfront go
//   FacadeBayTaken  true where a bay window or a shopfront takes the place of a window
//   FacadeWindow    sill, surround and balcony of one window, fitted to its frame (and to its hole when it is set into the wall)
//   FacadeDoor      the frame around the door: pilasters and a hood, or an arch with a fan light, and the step
//   FacadeSegEnd    shopfront, stone base and battens (both cut around the holes of the windows and doors), downspouts
//   FacadeEnd       dormers and the zinc top storey (MazeCityFacadeRoof.cs), then the meshes
// The wall details of a building are one mesh in its Decor group; the roof details (dormers, top storey) are another mesh.
public partial class MazeCityGenerator
{
    enum CornerFinish { Plain, Dressed, Matching, Pilaster }

    // Choose once per house, independently of the door and window sequence.
    static CornerFinish ChooseCorner(int seed, int index, FStyle style)
    {
        // Adjacent lot indices otherwise give correlated first draws.
        // MurmurHash3's finalizer distributes the choices along each row.
        uint hash = unchecked((uint)seed + (uint)index * 0x9e3779b9u);
        hash = unchecked((hash ^ (hash >> 16)) * 0x85ebca6bu);
        hash = unchecked((hash ^ (hash >> 13)) * 0xc2b2ae35u);
        uint roll = (hash ^ (hash >> 16)) % 100u;
        // A boarded house takes a folded metal corner post or a plain edge.
        if (style == FStyle.Modern) return roll < 65 ? CornerFinish.Pilaster : CornerFinish.Plain;
        if (roll < 35) return CornerFinish.Dressed;
        if (roll < 65) return CornerFinish.Matching;
        return roll < 80 ? CornerFinish.Pilaster : CornerFinish.Plain;
    }

    sealed class FacadeCtx
    {
        public FMesh m;               // wall details
        public FMesh mr;              // roof details
        public FMesh mg;              // roof safety gear: thin, so it has its own distance switch-off and no shadow
        public FMesh collision;
        public readonly List<System.Action> details = new List<System.Action>();
        public FStyle style;
        public CornerFinish corner;
        public bool plain;            // outbuildings and slivers: a small cornice and sills only
        public bool noExtras;         // no bay windows, balconies, shops and dormers (landmarks, plain buildings)
        public bool hasBase;          // rusticated stone base on the street walls
        public System.Random r;
        public int index, floors, awning;
        public float y0, yTop;
        public Material wallMat;
        public RoofInfo roof;
        public List<DecorSeg> segs;
        public readonly List<DecorSeg> streetGutters = new List<DecorSeg>();
        public readonly List<(DecorSeg wall, bool right)> quoins = new List<(DecorSeg wall, bool right)>();   // made in FacadeEnd, both sides of a corner together
        public readonly List<(DecorSeg wall, float lo, float hi, float top)> footings = new List<(DecorSeg, float, float, float)>();
        public FSegPlan[] plans;
        public Lot lot;
    }

    sealed class FSegPlan
    {
        public bool street;
        public float dg0, dgUp;       // how far the windows of the ground floor / of the upper floors stand out of the wall
        public bool hasBays;
        public int count;
        public float start, bw;
        public int doorBay = -1;
        public bool[] erker;          // per bay
        public int erkerFloors;       // bay windows cover the floors 1 to this one
        public bool[] balcony;        // per bay
        public int balconyFrom, balconyTo;
        public bool balconyFull;
        public int shopA = -1, shopB = -1;
        public bool shopAwning;
        public bool baseOn, baseL, baseR;   // a rusticated stone base (made at the end of the wall, around the holes)
        public bool battens;                // vertical boards (made at the end of the wall, around the holes)
        public bool doorPlaced;             // the door of this wall: where its frame is and how deep it sits (0 = on the wall)
        public Bounds doorFrame;
        public float doorReveal;
    }

    Material FWallMaterial(Lot a)
    {
        if (a.landmark) return landmarkMaterial;
        if (a.wall != null) return a.wall;   // the varied copy that the box and the roof use
        if (runtimeBuildingMats.Count == 0) return null;
        return runtimeBuildingMats[Mathf.Clamp(a.mat, 0, runtimeBuildingMats.Count - 1)];
    }

    // The look of a building follows the name of its wall material
    FStyle StyleOf(Lot a, Material wall)
    {
        if (a.landmark) return FStyle.Stone;
        string n = wall != null ? wall.name : "";
        if (n.IndexOf("Brick", System.StringComparison.OrdinalIgnoreCase) >= 0) return FStyle.Brick;
        if (n.IndexOf("Sage", System.StringComparison.OrdinalIgnoreCase) >= 0) return FStyle.Modern;
        if (n.IndexOf("Rose", System.StringComparison.OrdinalIgnoreCase) >= 0) return FStyle.Jugend;
        if (n.IndexOf("Plaster", System.StringComparison.OrdinalIgnoreCase) >= 0) return FStyle.Stone;
        return (FStyle)(Mathf.Abs(a.mat) % 4);
    }

    static int[] FShuffled(int n, System.Random r)
    {
        var order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        for (int i = n - 1; i > 0; i--)
        {
            int j = r.Next(i + 1);
            int swap = order[i];
            order[i] = order[j];
            order[j] = swap;
        }
        return order;
    }

    // A window model between two heights and not wider than maxW (no arched ones), by weight
    DecorPiece FPickWindow(DecorCtx c, System.Random r, float minH, float maxH, float maxW)
    {
        float total = 0f;
        for (int i = 0; i < c.windows.Count; i++)
        {
            DecorPiece p = c.windows[i];
            if (!p.arched && p.height >= minH && p.height <= maxH && p.width <= maxW) total += p.weight;
        }
        if (total <= 0f) return null;
        float roll = (float)r.NextDouble() * total;
        DecorPiece last = null;
        for (int i = 0; i < c.windows.Count; i++)
        {
            DecorPiece p = c.windows[i];
            if (p.arched || p.height < minH || p.height > maxH || p.width > maxW) continue;
            last = p;
            roll -= p.weight;
            if (roll <= 0f) return p;
        }
        return last;
    }

    // =====================================================================
    // Hooks called by DecorLot
    // =====================================================================

    FacadeCtx FacadeBegin(List<Lot> lots, int index, DecorCtx c, List<DecorSeg> segs)
    {
        Lot a = lots[index];
        var fc = new FacadeCtx();
        fc.lot = a;
        fc.index = index;
        fc.segs = segs;
        fc.plans = new FSegPlan[segs.Count];
        fc.wallMat = FWallMaterial(a);
        fc.style = StyleOf(a, fc.wallMat);
        fc.corner = ChooseCorner(seed, index, fc.style);
        if (wallShells.TryGetValue(index, out ShellInfo shell)) shell.lining = FSlotMaterial(fc, FTrim);
        fc.plain = a.inner || a.sliver;
        fc.noExtras = fc.plain || a.landmark;
        fc.r = new System.Random(unchecked(seed * 104729 + 977 + index * 7561));   // own random stream: the windows do not change
        fc.floors = Mathf.Max(1, a.storeys);
        fc.y0 = c.y0;
        fc.yTop = c.y0 + groundFloorHeight + (fc.floors - 1) * floorHeight + (roofsEnabled ? roofWallExtra : roofAllowance);
        double baseChance = fc.style == FStyle.Jugend ? 1.0 : (fc.style == FStyle.Stone ? 0.9 : 0.0);
        fc.hasBase = !fc.plain && fc.r.NextDouble() < baseChance;
        fc.awning = fc.r.Next(Mathf.Max(1, fAwning.Length));
        fc.m = c.Rent();
        fc.mr = c.Rent();
        fc.collision = c.Rent();
        fc.mg = c.Rent();
        fc.m.charts = shell?.charts;
        float width = a.xb - a.xa, depth = a.zb - a.za;
        fc.m.centre = fc.mr.centre = new Vector3((a.xb + a.xa) * 0.5f, 0f, (a.zb + a.za) * 0.5f);
        fc.m.wrap = fc.mr.wrap = shell?.wrap ?? new WallWrap(width, depth, ShellRadius(width, depth),
            buildingTextureMetres > 0f ? buildingTextureMetres : 2.2f, fc.wallMat, fc.m.centre);
        fc.m.style = fc.mr.style = fc.style;
        RoofInfo ri;
        if (!roofInfos.TryGetValue(index, out ri)) ri = null;
        fc.roof = ri;
        return fc;
    }

    // Height at the junction, including the depth occupied by a projecting sill.
    // The highest point over an opening is at an end or at the ridge.
    float RoofLimit(RoofInfo roof, DecorSeg wall, float u, float depth)
    {
        return RoofHeightAt(roof, DecorPoint(wall, u, 0) + wall.normal * depth);
    }

    float RoofHeightAt(RoofInfo roof, Vector3 p)
    {
        if (roof.kind == RoofKind.Flat) return roof.yb + Mathf.Max(0.02f, parapetHeight) + 0.075f;
        float t = roof.alongX ? p.z - roof.cz : p.x - roof.cx;
        if (roof.kind == RoofKind.Mono)
            return roof.yb + Mathf.Abs(roof.monoRise) * Mathf.Clamp01(0.5f + 0.5f * Mathf.Sign(roof.monoRise) * t / roof.hw);
        float run = Mathf.Max(0f, roof.hw - Mathf.Abs(t));
        if (roof.kind == RoofKind.Hip)
        {
            float s = roof.alongX ? p.x - roof.cx : p.z - roof.cz;
            float end = Mathf.Clamp01((roof.hl - Mathf.Abs(s)) / (roof.hl - roof.ridgeHalf));
            return roof.yb + roof.rise * Mathf.Min(run / roof.hw, end);
        }
        if (run <= roof.lowRun) return roof.yb + roof.lowRise * run / roof.lowRun;
        return roof.yb + Mathf.Lerp(roof.lowRise, roof.rise,
            Mathf.InverseLerp(roof.lowRun, roof.hw, run));
    }

    // A party wall reaches the street at a perpendicular covered span.
    // Both houses must end on the same facade plane. A setback or an
    // inside corner also has a neighbour, but needs no division strip.
    static bool SharedFrontage(DecorSeg s, bool high, List<Lot> lots,
                               List<(DecorSeg wall, int neighbour)> spans)
    {
        const float tolerance = 0.002f;
        float edge = high ? s.hi : s.lo;
        bool positive = s.xFace ? s.normal.x > 0f : s.normal.z > 0f;
        foreach (var span in spans)
        {
            DecorSeg side = span.wall;
            if (span.neighbour < 0 || side.xFace == s.xFace ||
                Mathf.Abs(side.plane - edge) > tolerance ||
                Mathf.Abs((positive ? side.hi : side.lo) - s.plane) > tolerance) continue;
            Lot b = lots[span.neighbour];
            float front = s.xFace ? (positive ? b.xb : b.xa) : (positive ? b.zb : b.za);
            float end = s.xFace ? (high ? b.za : b.zb) : (high ? b.xa : b.xb);
            if (Mathf.Abs(front - s.plane) > tolerance || Mathf.Abs(end - edge) > tolerance) continue;

            // A third lot can cover the other half of an otherwise flush
            // party line. Check both halves together, including the projecting
            // base and capital, so neither house gets a stranded half-pier.
            const float halfWidth = 0.16f;
            float depth = FBaseDepth + 0.103f;
            foreach (Lot block in lots)
            {
                float lo = s.xFace ? block.za : block.xa, hi = s.xFace ? block.zb : block.xb;
                if (hi <= edge - halfWidth || lo >= edge + halfWidth) continue;
                float near = s.xFace ? block.xa : block.za, far = s.xFace ? block.xb : block.zb;
                if (positive ? far > s.plane + tolerance && near < s.plane + depth
                             : near < s.plane - tolerance && far > s.plane - depth)
                    return false;
            }
            return true;
        }
        return false;
    }

    // Keep the regular street plan and its random stream untouched. The extra
    // windows use the permanent facade mesh, without instantiating more scans.
    void FinishExposedWalls(FacadeCtx fc, List<Lot> lots, List<(DecorSeg wall, int neighbour)> spans,
                            float pitch, DecorPiece model, DecorCtx c)
    {
        var cornices = new List<DecorSeg>(6);
        var gutters = new List<DecorSeg>(6);
        var cladSpans = new List<(DecorSeg wall, System.Func<float, float> bottom)>(4);
        float underside = fc.yTop - FCorniceDrop(fc);
        foreach (var span in spans)
        {
            DecorSeg s = span.wall;
            int adjacent = span.neighbour;
            if (adjacent == -3) continue;   // a wall facing out of the city: no windows, boards or gutters (never seen, only drawn)
            if (adjacent < 0 && s.hi - s.lo >= 0.5f)
            {
                bool left = SharedFrontage(s, false, lots, spans);
                bool right = SharedFrontage(s, true, lots, spans);
                if (left || right)
                {
                    bool street = adjacent == -1 && !s.court && !fc.plain;
                    bool stone = street && fc.hasBase;
                    bool brick = street && wallRecesses && fc.style == FStyle.Brick;
                    float bottom = fc.y0;
                    foreach (var run in fc.footings)
                        if (run.wall.normal == s.normal && run.wall.lo == s.lo)
                            bottom = run.top;
                    if (left) FSeparator(fc, s, false, bottom, underside, stone, brick);
                    if (right) FSeparator(fc, s, true, bottom, underside, stone, brick);
                }
            }
            float floor = fc.y0;
            RoofInfo roof = null;
            if (adjacent >= 0)
            {
                floor += groundFloorHeight + (Mathf.Max(1, lots[adjacent].storeys) - 1) * floorHeight
                    + (roofsEnabled ? roofWallExtra : roofAllowance);
                if (floor >= fc.yTop - 0.05f) continue;
                roofInfos.TryGetValue(adjacent, out roof);
            }

            float Limit(float u, float depth) => roof == null ? floor :
                Mathf.Max(RoofLimit(roof, s, u, 0f), RoofLimit(roof, s, u, depth));
            float centre = roof == null ? s.lo : (s.xFace ? roof.cz : roof.cx);
            float Peak(float a, float b, float depth) => Mathf.Max(Mathf.Max(Limit(a, depth), Limit(b, depth)),
                Limit(Mathf.Clamp(centre, a, b), depth));

            // Combine consecutive runs before cutting the end profiles. A gable
            // can interrupt the moulding only near its peak.
            void Run(List<DecorSeg> runs, float a, float b)
            {
                if (b - a < 0.01f) return;
                int last = runs.Count - 1;
                DecorSeg part = s;
                part.lo = a;
                part.hi = b;
                if (last >= 0 && runs[last].normal == s.normal && Mathf.Abs(runs[last].hi - a) < 0.015f)
                {
                    part.lo = runs[last].lo;
                    runs[last] = part;
                }
                else runs.Add(part);
            }
            void Trim(List<DecorSeg> runs, float a, float b, float ceiling)
            {
                bool left = Limit(a, 0.4f) < ceiling;
                bool right = Limit(b, 0.4f) < ceiling;
                if (left == right) { if (left) Run(runs, a, b); return; }
                float lo = a, hi = b;
                for (int i = 0; i < 12; i++)
                {
                    float mid = (lo + hi) * 0.5f;
                    if ((Limit(mid, 0.4f) < ceiling) == left) lo = mid;
                    else hi = mid;
                }
                if (left) Run(runs, a, lo);
                else Run(runs, hi, b);
            }
            float split = Mathf.Clamp(centre, s.lo, s.hi);
            Trim(cornices, s.lo, split, underside - 0.12f);
            Trim(cornices, split, s.hi, underside - 0.12f);

            // Return the trough around an exposed corner to the next pipe.
            // A short frontage can share its neighbour's outlet.
            bool DrainsTo(DecorSeg g)
            {
                if (g.xFace == s.xFace) return g.normal == s.normal && g.lo == s.lo;
                return !s.court && (Mathf.Abs(g.plane - s.lo) < 0.002f || Mathf.Abs(g.plane - s.hi) < 0.002f)
                    && (Mathf.Abs(g.lo - s.plane) < 0.002f || Mathf.Abs(g.hi - s.plane) < 0.002f);
            }
            if (adjacent == -1 && fc.streetGutters.Exists(DrainsTo))
                Run(gutters, s.lo, s.hi);
            if (adjacent >= 0)
            {
                // Upper windows leave at least 295 mm clear at either end.
                // Only some of these walls get a downspout, one at most, at the lower end of the neighbour's roof;
                // the gutter only runs where it drains into that pipe.
                float top = underside - 0.2f;
                float Stop(float u) => Peak(u - 0.11f, u + 0.11f, 0.48f) + 0.33f;
                if (s.hi - s.lo >= 0.55f && fc.r.NextDouble() < 0.35 &&
                    fc.roof?.kind != RoofKind.Flat && roof?.kind != RoofKind.Flat)
                {
                    float left = s.lo + 0.18f, right = s.hi - 0.18f;
                    float a = Stop(left), b = Stop(right);
                    bool divided = Peak(left, right, 0.4f) >= underside - 0.40f;
                    bool atLeft = a < b;
                    float pu = atLeft ? left : right, stop = atLeft ? a : b;
                    if (top - stop >= 0.65f && ClaimDownspout(s, pu))
                    {
                        if (!divided || atLeft) Trim(gutters, s.lo, split, underside - 0.40f);
                        if (!divided || !atLeft) Trim(gutters, split, s.hi, underside - 0.40f);
                        FDownspout(fc, s, pu, top, stop);
                    }
                }
            }
            if (adjacent == -1 || s.hi - s.lo < 0.4f) continue;

            // Modern buildings: the boards also cover the walls above the neighbours' roofs (made after the windows)
            if (fc.style == FStyle.Modern && !fc.plain)
                cladSpans.Add((s, adjacent >= 0 ? (System.Func<float, float>)(bu => Limit(bu, FCladDepth) + 0.02f) : null));

            // Folded zinc counterflashing tracks both halves of a gable and
            // the change in pitch on a mansard, without entering the roof.
            if (adjacent >= 0)
            {
                float start = s.lo;
                void Apron(float next)
                {
                    float end = Mathf.Clamp(next, s.lo, s.hi);
                    if (end <= start + 0.005f) return;
                    float a = Limit(start, 0.055f), b = Limit(end, 0.055f);
                    if (Mathf.Max(a,b) + 0.24f < underside)
                    {
                        Vector3 A(float h, float d) => FP(s, start, a + h, d);
                        Vector3 B(float h, float d) => FP(s, end, b + h, d);
                        FPoly(fc.m, FZinc, new[] { A(0,0.023f), B(0,0.023f), B(0.16f,0.023f), A(0.16f,0.023f) }, s.normal);
                        FPoly(fc.m, FZinc, new[] { A(0.16f,0.023f), B(0.16f,0.023f), B(0.19f,0), A(0.19f,0) }, Vector3.up);
                    }
                    start = end;
                }
                float knee = roof != null && roof.kind == RoofKind.Mansard && s.xFace == roof.alongX
                    ? roof.hw - roof.lowRun : 0f;
                Apron(centre - knee);
                Apron(centre);
                Apron(centre + knee);
                Apron(s.hi);
            }

            float length = s.hi - s.lo;
            if (length < 1.45f) continue;
            int bays = Mathf.Max(1, Mathf.FloorToInt((length - 0.55f) / pitch + 0.5001f));
            float stride = (length - 0.55f) / bays;
            float width = Mathf.Min(stride - 0.32f, Mathf.Clamp(model?.width ?? 1.06f, 0.82f, 1.32f));
            float reveal = WindowReveal(fc);
            for (int bay = 0; bay < bays; bay++)
            {
                float u = s.lo + 0.275f + stride * (bay + 0.5f);
                float left = u - width * 0.5f, right = u + width * 0.5f;
                float clear = Peak(left - 0.14f, right + 0.14f, 0.16f) + 0.38f;
                for (int f = adjacent < 0 ? 0 : Mathf.Max(1, lots[adjacent].storeys); f < fc.floors; f++)
                {
                    float baseY = f == 0 ? fc.y0 : fc.y0 + groundFloorHeight + (f - 1) * floorHeight;
                    float storey = f == 0 ? groundFloorHeight : floorHeight;
                    float h = Mathf.Min(model?.height ?? decorWindowHeight, storey - 0.7f);
                    float sill = baseY + Mathf.Clamp(storey - 0.45f - h, 0.25f, f == 0 ? 1.1f : 0.9f);
                    float head = Mathf.Min(sill + h, underside - 0.24f);
                    sill = Mathf.Max(sill, clear);
                    if (head - sill < 0.69f) continue;
                    bool cut = AddWallOpening(fc.index, s, left, right, sill, head, reveal, false);
                    if (!cut && wallRecesses) continue;
                    float inset = cut ? OpeningInset : 0.04f;
                    var frame = new Bounds(DecorPoint(s, u, (sill + head) * 0.5f),
                        new Vector3(width + 2 * inset, head - sill + 2 * inset, width + 2 * inset));
                    FStandIn(fc, s, frame, cut ? -reveal : 0f, cut, cut);
                    FUpperCasing(fc, s, left, right, sill, head);
                    c.nWin++;
                }
            }
        }
        var cladHoles = new List<WallOpening>();
        foreach (var cs in cladSpans)
        {
            WallOpeningsOn(fc.index, cs.wall, cladHoles);
            FBattens(fc, cs.wall, fc.yTop - 0.1f, cladHoles, cs.bottom);
        }

        // Both runs must agree on the same outside corner. Short or
        // interrupted runs keep their stop ends.
        gutters.RemoveAll(g => g.hi - g.lo < 0.45f);
        foreach (DecorSeg gutter in gutters)
        {
            bool Meets(float u) => gutters.Exists(t => t.xFace != gutter.xFace &&
                Mathf.Abs(t.plane - u) < 0.002f &&
                (Mathf.Abs(t.lo - gutter.plane) < 0.002f || Mathf.Abs(t.hi - gutter.plane) < 0.002f));
            FGutter(fc, gutter, underside - 0.2f, Meets(gutter.lo), Meets(gutter.hi));
        }
        foreach (DecorSeg run in cornices)
        {
            bool Meets(float u) => cornices.Exists(t => t.xFace != run.xFace &&
                Mathf.Abs(t.plane - u) < 0.002f &&
                (Mathf.Abs(t.lo - run.plane) < 0.002f || Mathf.Abs(t.hi - run.plane) < 0.002f));
            FCornice(fc, run, fc.yTop, run.lo, run.hi, !Meets(run.lo), !Meets(run.hi));
        }
    }

    // Shallow masonry returns and a projecting sill. Only the exposed faces
    // go into the shared mesh, so these still read from across the courtyard.
    void FUpperCasing(FacadeCtx fc, DecorSeg s, float l, float r, float sill, float head)
    {
        int trim = fc.style == FStyle.Modern ? FZinc : FTrim;
        float jamb = fc.style == FStyle.Brick ? 0.056f : 0.09f;
        void Block(float a, float b, float y, float top, float depth)
        {
            Vector3 P(float u, float h, float d) => FP(s, u, h, d);
            Vector3 A = P(a,y,depth), B = P(b,y,depth), C = P(b,top,depth), D = P(a,top,depth);
            FPoly(fc.m, trim, new[] { A,B,C,D }, s.normal);
            FPoly(fc.m, trim, new[] { A,D,P(a,top,0),P(a,y,0) }, -FU(s));
            FPoly(fc.m, trim, new[] { B,C,P(b,top,0),P(b,y,0) }, FU(s));
            FPoly(fc.m, trim, new[] { D,C,P(b,top,0),P(a,top,0) }, Vector3.up);
            FPoly(fc.m, trim, new[] { A,B,P(b,y,0),P(a,y,0) }, Vector3.down);
        }
        Block(l-jamb,l,sill,head,0.034f);
        Block(r,r+jamb,sill,head,0.034f);
        Block(l-jamb-0.045f,r+jamb+0.045f,head,head+0.14f,0.078f);
        Block(l-0.14f,r+0.14f,sill-0.085f,sill,0.14f);
    }

    // Does another free wall of this building meet this wall at its lo or hi end (a corner of the building)?
    bool FCornerOpen(FacadeCtx fc, DecorSeg s, bool atHi, bool streetOnly)
    {
        float along = atHi ? s.hi : s.lo;
        for (int i = 0; i < fc.segs.Count; i++)
        {
            DecorSeg t = fc.segs[i];
            if (t.xFace == s.xFace) continue;
            if (streetOnly && t.court) continue;
            if (Mathf.Abs(t.plane - along) > 0.02f) continue;
            if (Mathf.Abs(t.lo - s.plane) < 0.02f || Mathf.Abs(t.hi - s.plane) < 0.02f) return true;
        }
        return false;
    }

    // Cornice and belt course of one free wall; the stone base and the battens are only planned here (FacadeSegEnd makes them)
    FSegPlan FacadeSegBegin(FacadeCtx fc, int si)
    {
        DecorSeg s = fc.segs[si];
        var sp = new FSegPlan();
        sp.street = !s.court;
        fc.plans[si] = sp;

        // The cornice is continuous across free walls and any lower neighbours.
        if (fc.plain) return sp;

        if (fc.hasBase && sp.street)
        {
            // the base itself is made in FacadeSegEnd, when the holes of the windows and the door are known
            sp.baseOn = true;
            sp.baseL = FCornerOpen(fc, s, false, true);
            sp.baseR = FCornerOpen(fc, s, true, true);
            FBelt(fc, s, fc.y0 + groundFloorHeight, s.lo, s.hi, !sp.baseL, !sp.baseR);
            sp.dg0 = FBaseDepth;
        }
        if (fc.style == FStyle.Modern && sp.street)
        {
            sp.battens = true;   // made in FacadeSegEnd, around the holes
            sp.dg0 = FModernOut;
            sp.dgUp = FModernOut;
        }
        return sp;
    }

    // Where the bay windows, balconies and the shopfront of this wall go (own random stream)
    void FacadePlan(FacadeCtx fc, FSegPlan sp, int count, float start, float bw, int doorBay, bool doorWall)
    {
        sp.hasBays = true;
        sp.count = count;
        sp.start = start;
        sp.bw = bw;
        sp.doorBay = doorBay;
        if (fc.noExtras) return;

        System.Random r = fc.r;
        int floors = fc.floors;
        float pErker, pBalcony, pShop;
        switch (fc.style)
        {
            case FStyle.Stone: pErker = 0.5f; pBalcony = 0.55f; pShop = 0.45f; break;
            case FStyle.Jugend: pErker = 0.65f; pBalcony = 0.45f; pShop = 0.1f; break;
            case FStyle.Brick: pErker = 0.15f; pBalcony = 0.35f; pShop = 0.25f; break;
            default: pErker = 0f; pBalcony = 0.9f; pShop = 0f; break;
        }
        pErker *= bayWindowAmount;
        pBalcony *= balconyAmount;
        pShop *= shopfrontAmount;

        // bay windows (erkers): one or two on a street wall, never next to each other
        if (sp.street && floors >= 3 && bw >= 2.4f && r.NextDouble() < pErker)
        {
            int want = (count >= 6 && r.NextDouble() < 0.5) ? 2 : 1;
            var erker = new bool[count];
            int placed = 0;
            int[] order = FShuffled(count, r);
            for (int k = 0; k < order.Length && placed < want; k++)
            {
                int b = order[k];
                bool free = true;
                for (int o = 0; o < count; o++)
                    if (erker[o] && Mathf.Abs(b - o) < 2) free = false;
                if (!free) continue;
                erker[b] = true;
                placed++;
            }
            if (placed > 0)
            {
                sp.erker = erker;
                sp.erkerFloors = Mathf.Min(floors - 2, 1 + (r.NextDouble() < 0.6 ? 1 : 0) + (r.NextDouble() < 0.3 ? 1 : 0));
            }
        }

        // balconies
        if (sp.street && floors >= 3 && r.NextDouble() < pBalcony)
        {
            int want = count >= 5 ? 2 : 1;
            var balcony = new bool[count];
            int placed = 0;
            int[] order = FShuffled(count, r);
            for (int k = 0; k < order.Length && placed < want; k++)
            {
                int b = order[k];
                if (b == doorBay || (sp.erker != null && sp.erker[b])) continue;
                balcony[b] = true;
                placed++;
            }
            bool stack = r.NextDouble() < 0.45;
            bool full = r.NextDouble() < 0.45;
            if (placed > 0)
            {
                sp.balcony = balcony;
                sp.balconyFull = full || fc.style == FStyle.Modern;
                switch (fc.style)
                {
                    case FStyle.Modern: sp.balconyFrom = 1; sp.balconyTo = floors - 1; break;
                    case FStyle.Stone: sp.balconyFrom = 1; sp.balconyTo = stack ? floors - 2 : 1; break;
                    case FStyle.Jugend:
                        sp.balconyFrom = stack ? 1 : (floors > 3 ? 2 : 1);
                        sp.balconyTo = stack ? floors - 2 : sp.balconyFrom;
                        break;
                    default: sp.balconyFrom = 2; sp.balconyTo = floors - 1; break;
                }
            }
        }

        // a shopfront around the door of the street wall
        if (sp.street && doorWall && doorBay >= 0 && count >= 3 && floors >= 2 && r.NextDouble() < pShop)
        {
            sp.shopA = Mathf.Max(0, doorBay - 1);
            sp.shopB = Mathf.Min(count - 1, doorBay + 1);
            sp.shopAwning = r.NextDouble() < 0.7;
        }
    }

    // A bay window or a shopfront stands where the window would be
    bool FacadeBayTaken(FSegPlan sp, int bay, int f)
    {
        if (sp.erker != null && sp.erker[bay] && f >= 1 && f <= sp.erkerFloors) return true;
        if (f == 0 && sp.shopA >= 0 && bay >= sp.shopA && bay <= sp.shopB) return true;
        return false;
    }

    readonly struct BalconyFit
    {
        public readonly float centre, width, depth;
        public readonly bool full;
        public BalconyFit(float centre, float width, float depth, bool full)
        {
            this.centre = centre;
            this.width = width;
            this.depth = depth;
            this.full = full;
        }
    }

    // Walls are axis aligned. Test the deck, posts, handrail and brackets
    // together, allowing a small gap for the projecting metalwork. Use the
    // measured door centre, since scanned frames can be off their model pivot.
    BalconyFit ReserveBalcony(DecorCtx c, FacadeCtx fc, FSegPlan sp, DecorSeg s, Bounds frame)
    {
        float u = s.xFace ? frame.center.z : frame.center.x;
        float span = (s.xFace ? frame.size.z : frame.size.x) - 2f * OpeningInset;
        float bottom = fc.y0 + groundFloorHeight + (sp.balconyFrom - 1) * floorHeight - 0.46f;
        float top = fc.y0 + groundFloorHeight + (sp.balconyTo - 1) * floorHeight + JulietHeight + 0.1f;
        if (sp.balconyFrom > sp.balconyTo) return default;

        BalconyFit TryFit(float width, float depth, bool full)
        {
            if (width < span + 0.1f) return default;
            float half = width * 0.5f + 0.08f;
            var box = new Bounds(FP(s, u - half, bottom, sp.dgUp), Vector3.zero);
            box.Encapsulate(FP(s, u + half, top, sp.dgUp + depth + 0.08f));
            foreach (var other in c.balconyStacks)
                if (box.Intersects(other)) return default;
            c.balconyStacks.Add(box);
            return new BalconyFit(u, width, depth, full);
        }

        if (sp.balconyFull)
        {
            bool modern = fc.style == FStyle.Modern;
            float width = Mathf.Min(sp.bw - 0.3f, modern ? 3f : 2.4f);
            BalconyFit deck = TryFit(width, modern ? 1.45f : 0.85f, true);
            if (deck.width > 0f) return deck;
        }
        // Clear the jamb moulding with the back of the handrail. The bracket
        // plates sit on the masonry beyond each 110 mm jamb.
        float offset = fc.style == FStyle.Modern ? 0.088f : 0.114f;
        return TryFit(span + 0.38f, offset, false);
    }

    // The same fit drives the threshold, contact shading, geometry and physics.
    void FacadeWindow(FacadeCtx fc, FSegPlan sp, DecorSeg s, Bounds frame, DecorPiece wp, int f, float dg, float reveal, float floorBase, BalconyFit balcony = default)
    {
        float u0 = (s.xFace ? frame.min.z : frame.min.x) + OpeningInset, u1 = (s.xFace ? frame.max.z : frame.max.x) - OpeningInset;
        float y0 = frame.min.y + OpeningInset, y1 = frame.max.y - OpeningInset;
        bool onBase = f == 0 && sp.baseOn;
        bool arched = wp.arched;
        float rise = wp.archRise;
        bool door = balcony.width > 0f;
        fc.details.Add(() => FDress(fc, s, u0, u1, y0, y1, f, dg, reveal, arched, rise, onBase, door));
        if (!door) return;
        if (balcony.full) RecordOverhang(fc, s, balcony.centre - balcony.width * 0.5f,
            balcony.centre + balcony.width * 0.5f, floorBase - 0.15f, balcony.depth);
        facadeBalconies++;
        if (balcony.full)
            fc.details.Add(() => FBalcony(fc, s, balcony.centre, floorBase, balcony.width, balcony.depth, dg));
        else
            fc.details.Add(() => FJulietGuard(fc, s, balcony, y0, dg));
    }

    // Roll once per entrance, independently of other facade decisions.
    bool FPortalArch(FacadeCtx fc, int segment, int bay)
    {
        if (fc.plain || fc.style == FStyle.Modern) return false;
        int key = unchecked(seed * 104729 ^ fc.index * 73856093 ^ segment * 19349663 ^ bay * 83492791);
        return new System.Random(key).Next(3) == 0;
    }

    // The frame around a door (the shopfront has its own). frame = the door's frame, reveal = how deep it sits (0 = on the wall).
    void FacadeDoor(FacadeCtx fc, FSegPlan sp, DecorSeg s, DecorPiece door, Bounds frame, float reveal, bool arch)
    {
        if (sp.shopA >= 0) return;
        float u0 = (s.xFace ? frame.min.z : frame.min.x) + OpeningInset, u1 = (s.xFace ? frame.max.z : frame.max.x) - OpeningInset;
        float yTop = frame.max.y - OpeningInset;
        FPortal(fc, s, u0, u1, yTop, sp.dg0, reveal, arch, fc.plain || fc.style == FStyle.Modern, sp.baseOn);
    }

    // The projecting bay has its own hipped roof and lights on all three faces.
    void FacadeErker(FacadeCtx fc, FSegPlan sp, DecorSeg s, float u, DecorCtx c, DecorPiece main, Transform group)
    {
        // Reserve both splays and the corner trim at the end of a run.
        float fw = Mathf.Min(1.8f, sp.bw - 1.10f);
        float dep = 0.5f;
        float yBot = fc.y0 + groundFloorHeight + 0.36f;
        float yTop = fc.y0 + groundFloorHeight + sp.erkerFloors * floorHeight - 0.06f;
        FErkerBody(fc, s, u, fw, dep, yBot, yTop);
        facadeErkers++;

        // the front gets the windows of the house where they fit, the slanted sides narrow ones at the same height
        DecorPiece front = (main != null && !main.arched && main.width <= fw - 0.3f) ? main : null;
        if (front == null)
        {
            front = FPickWindow(c, fc.r, 1.0f, 1.5f, 0.9f);
            float kf = FitScale(front, decorWindowHeight, fw - 0.3f, floorHeight - 0.7f, false);
            front = kf > 0f ? ScaledPiece(front, kf) : null;
        }
        DecorPiece side = FPickWindow(c, fc.r, 1.0f, 1.5f, 0.58f);
        float ks = FitScale(side, decorWindowHeight, 0.58f, floorHeight - 0.7f, false);
        side = ks > 0f ? ScaledPiece(side, ks) : null;
        Vector3 uu = FU(s);
        Vector3 nLeft = (s.normal - uu).normalized, nRight = (s.normal + uu).normalized;
        for (int f = 1; f <= sp.erkerFloors; f++)
        {
            float floorBase = fc.y0 + groundFloorHeight + (f - 1) * floorHeight;
            float height = Mathf.Min(front?.height ?? decorWindowHeight, floorHeight - 0.94f);
            float sill = Mathf.Clamp(floorHeight - 0.45f - height, 0.49f, 0.9f);
            float yc = floorBase + sill + height * 0.5f;
            void Light(DecorPiece model, float along, float depth, Vector3 normal, float clear, bool angled)
            {
                Vector3 p = FP(s, along, yc, depth);
                if (model == null)
                    FBayCasing(fc.m, p, normal, clear, height, true);
                else
                {
                    if (model.height > height + 0.005f) model = ScaledPiece(model, height / model.height);
                    PlaceDecor(model, group, p, normal, false);
                    Bounds frame = DecorFrameBounds(model, p, normal, false);
                    float width = Vector3.Dot(frame.size, new Vector3(Mathf.Abs(normal.z), 0f, Mathf.Abs(normal.x)));
                    Vector3 centre = frame.center - normal * Vector3.Dot(frame.center - p, normal);
                    FBayCasing(fc.m, centre, normal, Mathf.Min(clear, width), frame.size.y, angled, backingOnly: angled);
                    if (!angled) FStandIn(fc, s, frame, dep);
                }
                c.nWin++;
            }
            if (front != null && 2f * front.width + 0.12f <= fw - 0.15f)
            {
                float off = front.width * 0.5f + 0.06f;
                Light(front, u - off, dep, s.normal, front.width, false);
                Light(front, u + off, dep, s.normal, front.width, false);
            }
            else Light(front, u, dep, s.normal, fw - 0.22f, false);
            float mid = fw * 0.5f + dep * 0.5f;
            Light(side, u - mid, dep * 0.5f, nLeft, 0.56f, true);
            Light(side, u + mid, dep * 0.5f, nRight, 0.56f, true);
        }
    }

    // The end of one wall: shopfront, stone base and battens (around the holes of the windows and doors), downspouts.
    // door = the door model of this wall (or null), bays = the wall had room for windows.
    void FacadeSegEnd(FacadeCtx fc, FSegPlan sp, DecorSeg s, DecorPiece door, bool bays)
    {
        if (sp == null) return;
        if (bays && sp.shopA >= 0 && door != null && sp.doorPlaced)
        {
            float u0 = sp.start + sp.shopA * sp.bw + 0.15f;
            float u1 = sp.start + (sp.shopB + 1) * sp.bw - 0.15f;
            FShop(fc, sp, s, u0, u1, sp.dg0, sp.shopAwning);
        }
        var holes = new List<WallOpening>();
        WallOpeningsOn(fc.index, s, holes);
        if (sp.baseOn) FBase(fc, s, fc.y0 + groundFloorHeight - 0.14f, sp.baseL, sp.baseR, holes);
        if (sp.street && !fc.plain && wallRecesses && (sp.battens || fc.style == FStyle.Brick))
        {
            float jambWidth = sp.shopA >= 0 ? 0.10f : sp.battens ? 0.14f : 0.26f;
            FFooting(fc, s, holes, jambWidth);
            if (fc.style == FStyle.Brick && fc.floors > 1)
            {
                float line = fc.y0 + groundFloorHeight;
                // The whole profile turns the corner, including the underside
                // of the coping. Butt-ended boxes left a square notch here.
                var band = new List<FPt> {
                    new FPt(new Vector2(0f, line - 0.115f), false),
                    new FPt(new Vector2(0.082f, line - 0.115f), false),
                    new FPt(new Vector2(0.082f, line + 0.04f), false),
                    new FPt(new Vector2(0.122f, line + 0.04f), false),
                    new FPt(new Vector2(0.122f, line + 0.092f), false),
                    new FPt(new Vector2(0f, line + 0.092f), false)
                };
                FExtrudeEx(fc.m, FTrim, s, band, s.lo, s.hi, !FCornerOpen(fc,s,false,true),
                    !FCornerOpen(fc,s,true,true), false, false, mitre: true);
                RecordOverhang(fc, s, s.lo, s.hi, line - 0.115f, 0.122f);
            }
        }
        if (sp.battens) FBattens(fc, s, fc.yTop - 0.1f, holes);
        if (sp.street && !fc.plain && fc.corner != CornerFinish.Plain)
        {
            // the corner stones are made in FacadeEnd, when the holes of both walls of the corner are known
            if (FCornerOpen(fc, s, false, false)) fc.quoins.Add((s, false));
            if (FCornerOpen(fc, s, true, false)) fc.quoins.Add((s, true));
        }
        if (!bays || fc.plain || !sp.street) return;
        // Not every wall gets a downspout: about every second street wall, one pipe, at the end that meets the
        // neighbouring house (an outside corner only when there is no neighbour).
        if (fc.r.NextDouble() >= 0.45) return;
        float top = fc.yTop - FCorniceDrop(fc) - 0.2f;
        bool hiCorner = FCornerOpen(fc, s, true, false), loCorner = FCornerOpen(fc, s, false, false);
        bool atHi = hiCorner == loCorner ? fc.r.NextDouble() < 0.5 : !hiCorner;
        // Consume the same seeded choices even on a flat roof.
        if (fc.roof?.kind == RoofKind.Flat) return;
        // When both ends turn, keep the pipe inside the clear bay margin
        // and leave space for the hopper beside the longest return.
        float setback = hiCorner && loCorner && fc.corner != CornerFinish.Plain ? 0.61f : 0.28f;
        float pu = atHi ? s.hi - setback : s.lo + setback;
        if (!ClaimDownspout(s, pu, street: true)) return;
        fc.streetGutters.Add(s);
        FDownspout(fc, s, pu, top);
    }

    // Dormers and the top storey, then the meshes go into the scene
    void FacadeEnd(FacadeCtx fc, DecorCtx c, Transform group)
    {
        FFootingCorners(fc);
        FQuoinCorners(fc);
        if (!fc.noExtras && dormersEnabled && fc.roof != null) FacadeRoofDetails(fc, c, group);
        if (roofGearEnabled && !fc.plain && fc.roof != null) fc.details.Add(() => FRoofGear(fc));   // MazeCityFacadeRoof.cs
    }

    void UploadFacade(FacadeCtx fc, DecorCtx c)
    {
        // the details are not in the group of the window and door models: they stay when the models far away are switched off
        FacadeBuildMesh(fc, fc.m, c.decorRoot, "Facade_" + (fc.index + 1));
        FacadeBuildMesh(fc, fc.mr, c.decorRoot, "FacadeRoof_" + (fc.index + 1));
        FacadeBuildMesh(fc, fc.mg, c.decorRoot, "RoofGear_" + (fc.index + 1));
        // Keep the coarse, closed collision hulls active independently of visual LOD.
        // One static mesh per lot, never a collider per spindle or decorative bead.
        FMesh hull = fc.collision;
        if (hull.v.Count == 0) return;
        GameObject owner;
        if (wallShells.TryGetValue(fc.index, out ShellInfo shell))
        {
            owner = shell.go;
            for (int i = 0; i < hull.v.Count; i++) hull.v[i] -= shell.center;
        }
        else
        {
            owner = new GameObject("Projections_" + (fc.index + 1));
            owner.transform.SetParent(c.decorRoot, false);
        }
        var collision = new Mesh { name = "Projections_" + (fc.index + 1) };
        collision.SetVertices(hull.v);
        collision.SetTriangles(hull.tris[FTrim], 0);
        owner.AddComponent<MeshCollider>().sharedMesh = collision;
    }

    Material FSlotMaterial(FacadeCtx fc, int slot)
    {
        switch (slot)
        {
            case FTrim: return fTrim[fc.style == FStyle.Modern ? 2 : (fc.style == FStyle.Brick && (fc.index & 1) != 0 ? 1 : 0)];
            case FStone: return fStone;
            case FMetal: return fMetal;
            case FGlass: return fGlass;
            case FAwning: return fAwning[fc.awning % fAwning.Length];
            case FWall: return fc.wallMat != null ? fc.wallMat : fTrim[0];
            case FRoof: return (fc.roof != null && fc.roof.roofMat != null) ? fc.roof.roofMat : fMetal;
            case FZinc: return fZinc;
            default: return fClad;
        }
    }

    void FacadeBuildMesh(FacadeCtx fc, FMesh m, Transform parent, string name)
    {
        if (m.v.Count == 0) return;
        var used = new List<int>();
        int triCount = 0;
        for (int i = 0; i < FSlots; i++)
            if (m.tris[i].Count > 0) { used.Add(i); triCount += m.tris[i].Count; }

        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var mesh = new Mesh { name = name + "_" + (fc.index + 1) };
        if (m.v.Count > 60000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(m.v);
        mesh.SetNormals(m.n);
        mesh.SetUVs(0, m.uv);
        if (m.wear != null && m.wear.Count > 0)
        {
            while (m.wear.Count < m.v.Count) m.wear.Add(Vector4.zero);
            mesh.SetUVs(3, m.wear);
        }
        mesh.subMeshCount = used.Count;
        var mats = new Material[used.Count];
        for (int k = 0; k < used.Count; k++)
        {
            mesh.SetTriangles(m.tris[used[k]], k, false);
            mats[k] = FSlotMaterial(fc, used[k]);
        }
        mesh.RecalculateBounds();
        tangentTimer.Start();
        // The tangents are made with the geometry on the worker thread (FTangents); this was 1.2 s on the main thread.
        if (m.tangents != null && m.tangents.Count == m.v.Count) mesh.SetTangents(m.tangents);
        else mesh.RecalculateTangents();
        tangentTimer.Stop();

        bool gear = name.StartsWith("RoofGear_");
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var rend = go.AddComponent<MeshRenderer>();
        rend.sharedMaterials = mats;
        // A 3 cm bar cannot be drawn into a shadow map without flickering, so the roof gear casts none.
        rend.shadowCastingMode = gear ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On;
        // registered for the distance switch-off (LateUpdate in MazeCityDecor.cs)
        Bounds mb = mesh.bounds;
        var part = new DecorGroup { t = go.transform, centre = go.transform.TransformPoint(mb.center),
            radius = Mathf.Sqrt(mb.extents.x * mb.extents.x + mb.extents.z * mb.extents.z) };
        if (gear)
        {
            roofGearParts.Add(part);
            roofGearTris += triCount;
            return;
        }
        if (name.StartsWith("FacadeRoof_")) facadeRoofParts.Add(part);
        else facadeParts.Add(part);
        facadeCount++;
        facadeTris += triCount;
    }
}
