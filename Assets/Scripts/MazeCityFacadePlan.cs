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
    sealed class FacadeCtx
    {
        public FMesh m;               // wall details
        public FMesh mr;              // roof details
        public FStyle style;
        public bool plain;            // outbuildings and slivers: a small cornice and sills only
        public bool noExtras;         // no bay windows, balconies, shops and dormers (landmarks, plain buildings)
        public bool hasBase;          // rusticated stone base on the street walls
        public System.Random r;
        public int index, floors, awning;
        public float y0, yTop;
        public Material wallMat;
        public RoofInfo roof;
        public List<DecorSeg> segs;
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
        fc.plain = a.inner || a.sliver;
        fc.noExtras = fc.plain || a.landmark;
        fc.r = new System.Random(unchecked(seed * 104729 + 977 + index * 7561));   // own random stream: the windows do not change
        fc.floors = Mathf.Max(1, a.storeys);
        fc.y0 = c.y0;
        fc.yTop = c.y0 + groundFloorHeight + (fc.floors - 1) * floorHeight + (roofsEnabled ? roofWallExtra : roofAllowance);
        double baseChance = fc.style == FStyle.Jugend ? 1.0 : (fc.style == FStyle.Stone ? 0.9 : 0.0);
        fc.hasBase = !fc.plain && fc.r.NextDouble() < baseChance;
        fc.awning = fc.r.Next(Mathf.Max(1, fAwning.Length));
        fc.m = new FMesh();
        fc.mr = new FMesh();
        RoofInfo ri;
        if (!roofInfos.TryGetValue(index, out ri)) ri = null;
        fc.roof = ri;
        return fc;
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

        bool openL = FCornerOpen(fc, s, false, false), openR = FCornerOpen(fc, s, true, false);
        float eo = FCorniceOut(fc);
        FCornice(fc, s, fc.yTop, s.lo - (openL ? eo : 0f), s.hi + (openR ? eo : 0f), !openL, !openR);
        if (fc.plain) return sp;

        if (fc.hasBase && sp.street)
        {
            // the base itself is made in FacadeSegEnd, when the holes of the windows and the door are known
            sp.baseOn = true;
            sp.baseL = FCornerOpen(fc, s, false, true);
            sp.baseR = FCornerOpen(fc, s, true, true);
            FBelt(fc, s, fc.y0 + groundFloorHeight, s.lo - (sp.baseL ? 0.15f : 0f), s.hi + (sp.baseR ? 0.15f : 0f), !sp.baseL, !sp.baseR);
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

    // Sill, surround and balcony of the window (or pair of windows, or balcony door) on floor f. frame = where the frame (or the
    // two frames) is (generator space), dg = the face of the wall there, reveal = how deep it sits in the wall (0 = on the wall),
    // door = a balcony door (it has a threshold instead of a stone sill).
    void FacadeWindow(FacadeCtx fc, FSegPlan sp, DecorSeg s, int bay, Bounds frame, DecorPiece wp, int f, float dg, float reveal, float floorBase, bool door)
    {
        float u0 = (s.xFace ? frame.min.z : frame.min.x) + OpeningInset, u1 = (s.xFace ? frame.max.z : frame.max.x) - OpeningInset;
        float y0 = frame.min.y + OpeningInset, y1 = frame.max.y - OpeningInset;
        bool onBase = f == 0 && sp.baseOn;
        FDress(fc, s, u0, u1, y0, y1, f, dg, reveal, wp.arched, wp.archRise, onBase, door);
        if (sp.balcony == null || !sp.balcony[bay] || f < sp.balconyFrom || f > sp.balconyTo) return;
        bool modern = fc.style == FStyle.Modern;
        float u = (u0 + u1) * 0.5f, span = u1 - u0;
        float w = sp.balconyFull ? Mathf.Min(sp.bw - 0.3f, modern ? 3f : 2.4f) : span + 0.5f;
        FBalcony(fc, s, u, floorBase, w, modern ? 1.45f : 0.85f, dg, sp.balconyFull);
    }

    // Is the portal of this door an arch (with a fan light over the door)? Big portal doors and modern houses: no.
    bool FPortalArch(FacadeCtx fc, DecorPiece door)
    {
        if (fc.plain || door == null || door.width > 1.9f) return false;
        if (fc.style == FStyle.Jugend) return true;
        return fc.style == FStyle.Stone && fc.r.NextDouble() < 0.4;
    }

    // The frame around a door (the shopfront has its own). frame = the door's frame, reveal = how deep it sits (0 = on the wall).
    void FacadeDoor(FacadeCtx fc, FSegPlan sp, DecorSeg s, DecorPiece door, Bounds frame, float reveal, bool arch)
    {
        if (sp.shopA >= 0) return;
        float u0 = (s.xFace ? frame.min.z : frame.min.x) + OpeningInset, u1 = (s.xFace ? frame.max.z : frame.max.x) - OpeningInset;
        float yTop = frame.max.y - OpeningInset;
        FPortal(fc, s, u0, u1, yTop, sp.dg0, reveal, arch, fc.plain || door.width > 1.9f, sp.baseOn);
    }

    // The bay window of one bay: body, railing on top, and its windows (on the front and on the two slanted sides)
    void FacadeErker(FacadeCtx fc, FSegPlan sp, DecorSeg s, float u, DecorCtx c, DecorPiece main, Transform group)
    {
        float fw = Mathf.Min(1.8f, sp.bw - 0.5f);
        float dep = 0.5f;
        float yBot = fc.y0 + groundFloorHeight + 0.15f;
        float yTop = fc.y0 + groundFloorHeight + sp.erkerFloors * floorHeight - 0.06f;
        Vector2[] outline = FErkerBody(fc, s, u, fw, dep, yBot, yTop);
        FErkerRailing(fc, s, outline, yTop);
        facadeErkers++;

        // the front gets the windows of the house where they fit, the slanted sides narrow ones at the same height
        DecorPiece front = (main != null && !main.arched && main.width <= fw - 0.3f) ? main : null;
        if (front == null)
        {
            front = FPickWindow(c, fc.r, 1.0f, 1.5f, 0.9f);
            float kf = FitScale(front, decorWindowHeight, fw - 0.3f, floorHeight - 0.7f, false);
            if (kf > 0f) front = ScaledPiece(front, kf);
        }
        DecorPiece side = FPickWindow(c, fc.r, 1.0f, 1.5f, 0.58f);
        float ks = FitScale(side, decorWindowHeight, 0.58f, floorHeight - 0.7f, false);
        if (ks > 0f) side = ScaledPiece(side, ks);
        Vector3 uu = FU(s);
        Vector3 nLeft = (s.normal - uu).normalized, nRight = (s.normal + uu).normalized;
        for (int f = 1; f <= sp.erkerFloors; f++)
        {
            float floorBase = fc.y0 + groundFloorHeight + (f - 1) * floorHeight;
            if (front != null)
            {
                float sill = Mathf.Clamp(floorHeight - 0.45f - front.height, 0.25f, 0.9f);
                float yc = floorBase + sill + front.height * 0.5f;
                if (2f * front.width + 0.12f <= fw - 0.1f)
                {
                    float off = front.width * 0.5f + 0.06f;
                    Vector3 pl = DecorPoint(s, u - off, yc) + s.normal * dep, pr = DecorPoint(s, u + off, yc) + s.normal * dep;
                    PlaceDecor(front, group, pl, s.normal, false);
                    PlaceDecor(front, group, pr, s.normal, false);
                    FStandIn(fc, s, DecorFrameBounds(front, pl, s.normal, false), dep);   // glass for far away (the models are switched off there)
                    FStandIn(fc, s, DecorFrameBounds(front, pr, s.normal, false), dep);
                    c.nWin += 2;
                }
                else
                {
                    Vector3 pm = DecorPoint(s, u, yc) + s.normal * dep;
                    PlaceDecor(front, group, pm, s.normal, false);
                    FStandIn(fc, s, DecorFrameBounds(front, pm, s.normal, false), dep);
                    c.nWin++;
                }
            }
            if (side != null)
            {
                float sill = Mathf.Clamp(floorHeight - 0.45f - side.height, 0.25f, 0.9f);
                float yc = floorBase + sill + side.height * 0.5f;
                float mid = fw * 0.5f + dep * 0.5f;
                PlaceDecor(side, group, DecorPoint(s, u - mid, yc) + s.normal * (dep * 0.5f), nLeft, false);
                PlaceDecor(side, group, DecorPoint(s, u + mid, yc) + s.normal * (dep * 0.5f), nRight, false);
                c.nWin += 2;
            }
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
        if (sp.baseOn) FBase(fc, s, fc.y0 + groundFloorHeight - 0.14f, sp.baseL ? FBaseDepth : 0f, sp.baseR ? FBaseDepth : 0f, holes);
        if (sp.battens) FBattens(fc, s, fc.yTop - 0.1f, holes);
        if (!bays || fc.plain || !sp.street) return;
        float top = fc.yTop - FCorniceDrop(fc) - 0.2f;
        if (fc.r.NextDouble() < 0.85) FDownspout(fc, s, s.hi - 0.28f, top);
        if (FCornerOpen(fc, s, false, false) && fc.r.NextDouble() < 0.5) FDownspout(fc, s, s.lo + 0.28f, top);
    }

    // Dormers and the top storey, then the meshes go into the scene
    void FacadeEnd(FacadeCtx fc, DecorCtx c, Transform group)
    {
        if (!fc.noExtras && dormersEnabled && fc.roof != null) FacadeRoofDetails(fc, c, group);
        // the details are not in the group of the window and door models: they stay when the models far away are switched off
        FacadeBuildMesh(fc, fc.m, c.decorRoot, "Facade_" + (fc.index + 1));
        FacadeBuildMesh(fc, fc.mr, c.decorRoot, "FacadeRoof_" + (fc.index + 1));
    }

    Material FSlotMaterial(FacadeCtx fc, int slot)
    {
        switch (slot)
        {
            case FTrim: return fTrim[fc.style == FStyle.Modern ? 2 : (fc.style == FStyle.Brick ? 1 : 0)];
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
        mesh.subMeshCount = used.Count;
        var mats = new Material[used.Count];
        for (int k = 0; k < used.Count; k++)
        {
            mesh.SetTriangles(m.tris[used[k]], k);
            mats[k] = FSlotMaterial(fc, used[k]);
        }
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();

        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var rend = go.AddComponent<MeshRenderer>();
        rend.sharedMaterials = mats;
        rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        facadeCount++;
        facadeTris += triCount;
    }
}
