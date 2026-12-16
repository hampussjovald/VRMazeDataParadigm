# PROJECT_HANDOFF.md - VRMazeDataParadigm

This handoff was written on 2026-12-16, between 17:35 and 18:15 CET, by the previous AI coding agent (Claude), at Marvin's request.
It is for a new agent who has no access to the earlier conversations. Writing this file was the only change made for the handoff; no project file was modified.

---

## Contents

0. [How to read this, and the six things to know first](#0-how-to-read-this)
1. [Game concept, vision and intended gameplay](#1-game-concept-vision-and-intended-gameplay)
2. [Current development status](#2-current-development-status)
3. [Unity version, packages and dependencies](#3-unity-version-packages-and-dependencies)
4. [Architecture and folder structure](#4-architecture-and-folder-structure)
5. [Important scripts and their responsibilities](#5-important-scripts-and-their-responsibilities)
6. [How the systems interact](#6-how-the-systems-interact)
7. [Scene hierarchy, prefabs and Inspector configuration](#7-scene-hierarchy-prefabs-and-inspector-configuration)
8. [Implemented features](#8-implemented-features)
9. [Partially implemented features](#9-partially-implemented-features)
10. [Known bugs and unresolved issues](#10-known-bugs-and-unresolved-issues)
11. [Previous failed solutions and why they failed](#11-previous-failed-solutions-and-why-they-failed)
12. [Important technical decisions and their reasoning](#12-important-technical-decisions-and-their-reasoning)
13. [Marvin's preferences and development requirements](#13-marvins-preferences-and-development-requirements)
14. [Features he explicitly rejected](#14-features-he-explicitly-rejected)
15. [Current task and exactly where we stopped](#15-current-task-and-exactly-where-we-stopped)
16. [Planned features and development roadmap](#16-planned-features-and-development-roadmap)
17. [Git branches and relevant commit history](#17-git-branches-and-relevant-commit-history)
18. [Hidden dependencies and fragile systems](#18-hidden-dependencies-and-fragile-systems)
19. [Instructions for testing the game](#19-instructions-for-testing-the-game)
20. [Things that must not be changed or broken](#20-things-that-must-not-be-changed-or-broken)
- [Appendix A - Console lines to expect](#appendix-a---console-lines-to-expect)
- [Appendix B - Script fingerprints at handoff](#appendix-b---script-fingerprints-at-handoff)
- [Appendix C - Terms used in the code](#appendix-c---terms-used-in-the-code)

---

## 0. How to read this

Every statement carries one of these tags:

| Tag | Meaning |
|---|---|
| **[V]** | **Verified** on 2026-12-16 by reading the files or the git history in this repo. |
| **[U]** | Stated by Marvin (the user) in the earlier conversations. |
| **[P]** | From the **previous agent's own work** in those conversations (what it did, measured or simulated). Not re-checked today. |
| **[A]** | **Assumption** or inference. Treat it as unconfirmed. |
| **[?]** | **Unknown**: never checked, or never recorded. |

**People and paths**
- **Marvin** is the user. He owns the branch `Marvin-city-edit`, and his git author name is "Mawwex" [V].
- **Hampus** is his teammate. He owns the GitHub repo, and his git author name is "hampussjovald" [V]. They do the thesis as a pair [U].
- The repo lives at `C:\Users\Marvin\Documents\GitHub\VRMazeDataParadigm` on Marvin's PC [V]. Paths below are relative to the repo root.
- Marvin also uses a shared school PC, which has its own Unity account signed in, and he has a Unity Student plan [U].

### The six things to know first

1. **Most of today's work is NOT committed.**
   - HEAD is `0c33bdd`, committed 2026-12-16 at 05:55 CET. Everything done after that exists only in the working tree. That is five rounds of changes (§15.2), including the last two, "r5" and "r6" [V: uncommitted state; P: rounds].
   - **`Assets/Scripts/MazeCityWalls.cs` and its `.meta` are untracked**, and `MazeCityBuildings.cs` calls into that file (`CreateBuildingShell`, `ApplyWallOpenings`). A commit that leaves it out will not compile on any other machine [V].
2. **Nobody has confirmed that the last two rounds (r5, r6) compile or work.**
   - The previous agent had no Unity and no C# compiler, so all its checks were static [P].
   - Marvin's last bug report (17:12) came before r6 was delivered [V/P].
3. **The study logic lives on a different, unmerged branch.**
   - `origin/functionality` (Hampus) has the conditions, timer, coins, replay and gaze debug marker.
   - It branched off `main` before any of the city work.
   - Both branches changed `MazeCityGenerator.cs`, `StudyLogger.cs`, `DesktopTestController.cs` and the MazeStudy scene, so merging them is real manual work [V].
4. **Eye tracking is switched off.** The OpenXR feature "Eye Gaze Interaction" has `m_enabled: 0` for both Android and Standalone, on every branch. StudyLogger therefore logs head direction instead (`gaze_source = head`) [V].
5. **A player build would not look like the Editor.**
   - Window and door models are found through `AssetDatabase`, which exists only in the Editor, and the Inspector lists are empty. A build therefore gets no windows, no doors and no facade details at all, because the decor code returns before the facade code runs [V].
   - Build Settings contain only the VR template's `Assets/Scenes/SampleScene.unity` [V].
6. **`Assets/Materials/Decor/DecorGlass.mat` lost its `_EMISSION` keyword again.** Unity re-saved it at 17:28 CET today (16:28 UTC). The "dark navy glass" currently gets no emission [V]. The cause is unknown [?].

---

## 1. Game concept, vision and intended gameplay

### Purpose
- It is a BSc thesis project (högskoleingenjör datateknik, Örebro University), done by Marvin and Hampus together [U].
- The preliminary thesis title (October 2026) was "Capturing Player Behaviors in Third-Person Games: Player Movement Paradigm" [U].
- The repo, however, is a **first-person VR** maze. It contains no written study protocol or research question, so how the title and the game fit together is not documented [?].

### Gameplay (from the code) [V]
- A participant walks through a **city that is a maze**, from a start tile to the exit (the "goal").
  - In VR this uses OpenXR and the XR Interaction Toolkit Starter Assets rig.
  - For testing, keyboard and mouse work through `DesktopTestController`.
- The whole city is **generated at runtime from a seed** (`Awake()` → `Generate()`). For a given seed and settings, every participant gets exactly the same city.
- `StudyLogger` writes CSV files. Every frame it records:
  - the head pose and the gaze ray;
  - what the gaze ray hits (an area-of-interest category);
  - the tile the participant is on.

  It also logs events: entering a tile, decisions at intersections, dead ends, and reaching the goal.

### The study design, as implemented by Hampus on `origin/functionality` [V, read from that branch's code]
- **Two conditions** per participant:
  - **untimed**: the clock counts up, no pressure;
  - **timed**: the clock counts down, and coins (collectibles) add time.
- Each condition runs on a **different maze (A/B)**. A context-menu command, "Find Matched Seeds", picks the two mazes so that they are about equally hard, using maze statistics (`MazeStats`: the optimal route via the coins, the direct route, ...).
- **Order modes**:
  - `FixedSameForAll`: everyone plays untimed on A, then timed on B;
  - `UntimedFirst`: untimed always first, mazes swapped between odd and even participants;
  - `Counterbalanced`: rotation in groups of four.
- **Personal time limit**, inspired by the Montreal Imaging Stress Task: the timed run gets this participant's own untimed time, scaled to the route length and multiplied by 0.9. The untimed time is read back from `summary.csv`.
- The watch on the left controller shows how many coins a scripted **"average player"** would have by now, and turns red when the participant is behind. The code comment says participants must be **debriefed** afterwards.
- **SessionReplay**: a 3D replay of a recorded session with gaze heatmaps, in a separate `Replay.unity` scene.
- **GazeDebugMarker**: a dot showing where the participant looks (green means eye data, orange means head only). G toggles it.

### Visual and layout vision (Marvin) [U]
- **A Stockholm-inspired city, not New York.** Residential stone, plaster and brick buildings, realistic spacing between them, wide asphalt roads and sidewalks, Swedish architectural details.
- **Realistic, not low poly.** "Make it not look like Roblox." On 16 Dec he named Half-Life: Alyx-level realism as the direction.
- **Layout**:
  - a dense grid maze where road cells and building cells are about equally wide, with a road-to-building width ratio between 3:2 and 1:1;
  - loops allowed, and no long dead-end arms that don't connect back into the maze;
  - no long straight streets;
  - "about 90 % maze-like", but still a believable city;
  - a **fully square** city (equal width and depth).
- **The study needs only 4 fixed maps.**

### How the 4 maps are fixed on `Marvin-city-edit` [V]
- `MazeCityGenerator.map` = 1..4 selects a seed from `mapSeeds = {4013, 3680, 2912, 221}`.
- It also forces 12 × 12 crossings, `irregularShape = false`, `windiness = 0.9`, `loopChance = 0.7` and `maxStraight = 2` (`ApplyStudyMap()`).
- Each study scene `Assets/MazeStudy_Map1..4.unity` differs only in `map: 1..4`.
- The previous agent picked the seeds with an offline Python re-implementation of the layout code [P]. The selection criteria are not recorded in the repo [?].
- With the default street class (6 m) and block sizes of 4-5 m, a 12 × 12 map is about 130 × 130 m with about 190-200 buildings [P, from that simulation]. Road and building widths are therefore close to the 3:2-1:1 ratio Marvin asked for [A].

> **Open design question [?]:** Hampus's design uses 2 matched mazes per participant (A/B), while Marvin's branch has 4 fixed maps. Which maps become A and B, and whether all 4 are used (for example, 2 for practice), has not been decided in anything I have seen. Ask both of them.

---

## 2. Current development status

| Area | State |
|---|---|
| City generator (`Marvin-city-edit`) | Feature-rich, iterated visually over 14-16 Dec. **The last two rounds are unverified** (§15). |
| Study flow (conditions, timer, coins, replay) | Exists **only on `origin/functionality`**, built on the *old* generator (6 × 6 grid, 6 m tiles). Not merged [V]. |
| Logging | `StudyLogger` exists on both branches. Eye gaze is not enabled in OpenXR (§10, item 1) [V]. |
| Player builds | No build from this branch is known [?]. Several Editor-only dependencies make a build incomplete (§10, §18) [V]. |
| Participant testing | None known [?]. |
| Compile state of the working tree | **Unknown.** Marvin reported visual results after the earlier rounds, which suggests they compiled. But Unity keeps running the last good assemblies when a compile fails, so that is not proof [A]. **First thing to do: open Unity and read the Console.** |

What the previous agent checked on its own code [P]:
- its own Python static checks: syntax and brace scope, unknown identifiers, call arity of new functions;
- every `.cs` file it delivered is ASCII-only, with CRLF line endings;
- an md5 comparison after copying each file to this PC.

It never compiled anything: it had no Unity, no Roslyn and no `csc`, and downloading a .NET compiler was blocked by its network allowlist. These scripts lived in the agent's own workspace and are **not in the repo**.

---

## 3. Unity version, packages and dependencies

**Editor:** Unity **6000.6.11f1**, revision 34837772f4f8 (`ProjectSettings/ProjectVersion.txt`) [V]. Use exactly this version; a different version re-serializes many assets.

**Packages** (`Packages/manifest.json`) [V]:

| Package | Version | Note |
|---|---|---|
| com.unity.render-pipelines.universal | 17.6.0 | URP, Forward rendering path |
| com.unity.xr.openxr | 1.18.0 | |
| com.unity.xr.meta-openxr | 2.6.1 | Meta Quest features |
| com.unity.xr.androidxr-openxr | 1.4.2 | |
| com.unity.xr.interaction.toolkit | 3.6.1 | The Starter Assets and Hands Interaction Demo samples are imported into `Assets/Samples` |
| com.unity.xr.hands | 1.9.0 | HandVisualizer sample imported |
| com.unity.xr.management | 4.7.0 | |
| com.unity.xr.core-utils | 2.6.0 | |
| com.unity.xr.arfoundation | 6.6.2 | Most likely from the VR template [A] |
| com.unity.xr.compositionlayers | 2.6.1 | |
| com.unity.inputsystem | 1.20.1 | Input System only (`activeInputHandler: 1`) |
| com.unity.ai.assistant | 2.23.0-pre.1 | **Pre-release.** No project code uses it [V] |
| com.unity.ai.inference | 2.6.1 | No project code uses it [V] |
| com.unity.learn.iet-framework | 6.0.7 | VR template tutorials [A] |
| com.unity.feature.development | 1.0.2 | |
| com.unity.ide.rider / com.unity.ide.visualstudio | 3.1.0 / 2.0.26 | |
| com.unity.modules.* | 1.0.0 | Built-in modules |

There are no Asset Store packages in the manifest [V]. Third-party content was copied straight into `Assets/` (see below).

**Player and XR settings** (`ProjectSettings/ProjectSettings.asset`, `Assets/XR/`) [V]:
- Product name `VRMazeDataParadigm`, company `DefaultCompany`.
- Bundle ids are still the VR template's: Android `com.DefaultCompany.VRTemplate`, Standalone `com.Default-Company.VR-Template`.
- Colour space **Linear**. Scripting backend **IL2CPP** for Android and Standalone. Android min and target SDK **34**.
- XR Plug-in Management uses the **OpenXR loader for Standalone and Android**, initialised on start.
- OpenXR features enabled:
  - **Standalone**: Oculus Touch, Meta Quest Touch Plus, hand tracking, Meta hand-tracking aim, display utilities, composition layers, life-cycle feature.
  - **Android**: the same, plus the Meta Quest feature, Quest Touch Pro and Android XR support.
  - **`EyeGazeInteraction` is disabled for both.**
- The target headset and platform (PC VR via Link or SteamVR, or Quest standalone) is not decided in anything I have seen [?]. The look code skips most of its work on Android (§6).

**Third-party content** in `Assets/Pruned Assets` (5.2 GB) [V sizes]:

| Folder | Size | Content |
|---|---|---|
| `Usable props` | 367 MB | Quixel Megascans FBX windows, doors, two manhole covers and a drain cover, each with a 2K texture set. **The city takes its windows and doors from here** [V]. The covers appear only in the Material Showcase, and `squarewindow_type2/3.fbx` and `tuere.fbx` are not used by the city [V]. |
| `Materials` | 3.2 GB | Texture sets. The source folder of `TextureShowcaseBuilder` (which makes `Assets/Materials/TextureSets`) and of `MaterialRepair` [V] |
| `Airport Props mm` | 1.1 GB | Airport asset pack. Contains **`Sky/Sky.mat`, the skybox of every study scene** [V] |
| `Props` | 623 MB | Other props [?] |

- Licences were looked at for a shortlist in an earlier session [P], but nothing is recorded in the repo [?]. Check them before publishing anything.

**Git LFS** [V]:
- `.gitattributes` (Unity template) sends `fbx`, `png`, `jpg/jpeg`, `tga`, `psd`, `tif`, `exr`, `wav`, `mp3` and other binaries to LFS, and the committed FBX files are LFS pointers. Cloning needs git-lfs.
- With about 5 GB of assets, the LFS storage and bandwidth quota of the owner's GitHub account is a risk [A].
- Unity YAML (`*.unity`, `*.prefab`, `*.asset`, `*.mat`, `*.meta`, ...) is marked `merge=unityyamlmerge eol=lf` [V]. That merge driver only works if UnityYAMLMerge (Smart Merge) is configured in git [A].

---

## 4. Architecture and folder structure

```
VRMazeDataParadigm/
+- Assets/
|  +- MazeStudy.unity              older study scene; no `map` serialized, so the code default (1) applies
|  +- MazeStudy_Map1..4.unity      the four study scenes, identical except `map: 1..4` [V]
|  +- Scripts/                     all runtime code (section 5)
|  +- Editor/                      5 editor tools (section 5)
|  +- Materials/
|  |  +- Decor/                    DecorGlass, DecorDark, DecorPlaster, one .mat per Megascans model, TuereDoor, TuereMetal
|  |  +- Facades/                  7 wall materials: Plaster Ochre/Cream/Rose/Sage, Brick Red/Yellow/Ochre
|  |  +- FacadeDetails/            Trim Cream/Sandstone/Concrete, Stone, Iron, Zinc, Cladding, Awning Green/Red/Navy
|  |  +- Roofs/                    TileRed, TileBrown, SheetDark, Slate, SheetRust, Flat
|  |  +- TextureSets/              mostly made by Tools > Build Texture Showcase Scene (road asphalt_a_e37ff925,
|  |                               sidewalk Airport_pavement_0001, many more); KerbGranite.mat was made by the previous agent [P]
|  +- Prefabs/
|  |  +- Blocks/                   Block_Long_126x56, Block_Square_70x70, Block_Standard_91x63
|  |  +- Buildings/                Piece_Long, Piece_Short, Piece_Standard   (no scene uses any of these six [V])
|  +- Pruned Assets/               5.2 GB third-party content (section 3)
|  +- Airport_scene/               52 MB, airport pack scene content [A]
|  +- Scenes/                      MaterialShowcase, TextureShowcase (built by the editor tools); BasicScene, SampleScene (VR template)
|  +- Samples/                     XRI 3.6.1 Starter Assets and Hands Interaction Demo; XR Hands 1.9.0 HandVisualizer (53 .cs files)
|  +- VRTemplateAssets/            VR template content (14 .cs files)
|  +- Settings/Project Configuration/   URP assets (section 7)
|  +- XR/                          XR management and OpenXR settings
|  +- XRI/, TextMesh Pro/, DefaultVolumeProfile.asset
+- Packages/manifest.json
+- ProjectSettings/
+- PropTextureMap.txt              report written by Tools > Build Texture Showcase Scene; committed [V]
+- zz_tmp_sheet.jpg                406 KB, committed in 0c33bdd, referenced by nothing [V]; origin not verified,
|                                  most likely a temporary review image from an earlier AI session [A]
+- *.csproj, VRMazeDataParadigm.slnx   generated by Unity; git-ignored [V]
```

**Runtime design** [V]:
- One MonoBehaviour, `MazeCityGenerator`, is split into **10 partial-class files** (`Assets/Scripts/MazeCity*.cs`, 7,797 lines), plus a few small helper components [V]. `MazeCityDecor.cs` also holds the helper classes `MazeDecorDefaults` and `MazeDecorMount`.
- A study scene contains only the generator object, a directional light and the XR rig. Everything else is built at runtime.
- In Edit mode, the city can be built with the component's **Generate** context menu.
- Outside `Assets/Samples` (which has 7) there are no assembly definitions (`.asmdef`), so the project code compiles into `Assembly-CSharp` / `Assembly-CSharp-Editor` [V].

---

## 5. Important scripts and their responsibilities

Line counts are as of today [V].

### Runtime scripts (`Assets/Scripts`)

| File | Lines | Responsibility |
|---|---|---|
| `MazeCityGenerator.cs` | 1538 | **Core of the partial class.** Inspector sections: maze layout, dimensions, kerbs, texture sizes, optional landmarks and prefabs, materials, player. Contains:<br>• `Generate()` (pipeline in §6) and `ApplyStudyMap()`<br>• outline (`BuildShape`), street axes and widths (`BuildAxes`)<br>• maze carving with windiness, loops and max straight run (`CarveMaze`)<br>• `AnalyseLayout`: tile types, distances, shortest route<br>• `PickLandmarks`<br>• `BuildCity`: road, blocks, kerbs, goal, exit barrier and fallback exit wall, invisible boundary, alleys, static batching<br>• `PlacePlayer`: moves the XR Origin and adds `CityContainment`<br>• public helpers for StudyLogger (`InGrid`, `IsOpen`, `IsVoid`, `StartTile`, `GoalTile`, summaries)<br>• fallback materials (`SetupMaterials`) and `Tag()`, which adds a `GazeTarget` |
| `MazeCityBuildings.cs` | 1299 | **Realistic-scale city.** Street classes and block sizes; blocks as solid building rows (or rings around courtyards for big blocks); lots (`RingRects`, `MakeLots`); **r5: `AlignLotCuts`** (a DP that moves the walls between houses so they meet the crossing rows) **and `JoinHiddenLots`**; storeys and heights; `LowerSmallBuildings`, `SeparateNeighbours`, `LinkSlivers`; the exit lot; per-building wall colour variants (`wallVariation`). `BuildBuildings()` runs footprint → courtyards → lots → shell + roof per lot → decor → wall openings → courtyard floors. |
| `MazeCityRoofs.cs` | 428 | Roofs: gable, hip, mono-pitch, mansard, flat with parapet; chimneys. Each building gets a child object "Roof". |
| `MazeCityDecor.cs` | 1453 | **Windows and doors.**<br>• `MazeDecorDefaults`: the list of Megascans models and their weights<br>• `MazeDecorMount`: measures each model, works out its front from the mesh, splits the glass in the Editor only<br>• placement per lot and storey; balcony doors<br>• **r5: scale-to-fit** (`FitScale`, `PickFitted`, `ScaledPiece`)<br>• **r6: distance culling** of the per-building `Decor_N` groups, 35 m, checked every 0.3 s against `Camera.main`<br>• calls the facade code (`BeginFacades` …) |
| `MazeCityFacades.cs` | 1179 | Facade-detail mesh builder: stone base, cornices, sills, lintels, surrounds, shopfronts, downspouts, cladding, and so on; fallback materials (`FFallback`). **r6: `FStandIn`**, an inset dark-glass panel used where a window model is not set into a wall. |
| `MazeCityFacadePlan.cs` | 461 | Layout plan per facade: bays, the door bay, bay windows ("erker"), balconies, shopfronts, awnings, battens. Builds the `Facade_N` / `FacadeRoof_N` meshes under the city's `Decor` root; **since r6 they are no longer inside the culled group**. |
| `MazeCityFacadeRoof.cs` | 166 | Dormers and attic windows (r6: stand-ins). |
| `MazeCityWalls.cs` | 464 | **UNTRACKED.** Building walls that are not perfect boxes:<br>• slightly rounded vertical corners<br>• a faint normal "waviness"<br>• **real holes** for windows and doors, with reveals and back panels (**r6:** the back panels have their own submeshes, glass for windows and dark wood for doors)<br>The collider stays a plain box. |
| `MazeCityAlleys.cs` | 480 | "Alley mood": a dark shade and colour grade in the narrowest street class. **Off by default (`alleyMood = false`) and it must stay off** (§14). |
| `MazeCityLook.cs` | 329 | Play mode only:<br>• daylight: ambient probe gradient and sun strength, kept in place by a keep-alive loop<br>• reflection probes<br>• a global Volume made in code: ACES, contrast, saturation, bloom<br>• on PC and in the Editor: switches to the "Ultra" quality level, and back when Play mode ends<br>• ticks Post Processing on the cameras<br>On Android, everything except the daylight is skipped. |
| `StudyLogger.cs` | 407 | CSV logging (§6). Enter starts a trial and Backspace stops it, unless `startOnPlay` is set. Eye gaze comes from Input System actions on `<EyeGaze>/pose`, falling back to the head. Output goes to `Application.persistentDataPath/MazeStudyData`: `P01_main_<stamp>_samples.csv`, `_events.csv`, `_layout.csv`, `_session.txt`, plus a row appended to `summary.csv`. |
| `DesktopTestController.cs` | 255 | Keyboard-and-mouse walking when no headset is running; it switches itself off if one is. WASD or arrow keys walk, the mouse looks (click captures the cursor, Esc frees it). Movement is direct, with no acceleration. With **Allow Debug Controls** on (the default): Shift slow walk, C or Left Ctrl crouch, right mouse or Z zoom (scroll changes the zoom), N no-clip (Space or E up, C, Q or Ctrl down, Shift fast). |
| `CityContainment.cs` | 47 | Added to the XR Origin by the generator. It keeps the rig inside the city outline, also in no-clip, and puts it back at the start if it falls below −3 m. |
| `TopDownView.cs` | 108 | An orthographic map of the whole city on **Display 2**, with a player marker on layer 31. It exists only in the Editor and in Development builds, and creates itself (no scene setup needed). |
| `GazeTarget.cs` | 17 | Area-of-interest label: `AOICategory {Building, Sidewalk, Road, Landmark, StreetProp, Goal, Other}`, plus an id and a tile. Added by `Tag()`. |
| `MazeGoal.cs` | 16 | Sits on the goal. `Reached()` fires the `onReached` UnityEvent, and StudyLogger calls it. |
| `ShowcaseFlyCam.cs` | 65 | Fly camera for the showcase scenes. |

### Editor scripts (`Assets/Editor`)

| File | Menu | What it does |
|---|---|---|
| `MazeDecorSetup.cs` | Tools > Set Up City Decor. **Also runs by itself** after every compile or project open (`[InitializeOnLoadMethod]` + `delayCall`). | For the models in `Usable props` it:<br>• creates the missing URP materials (BaseColor, Normal, AO)<br>• marks the normal maps as normal maps and sets the AO maps to linear<br>• turns on **Read/Write** for the models<br>• creates DecorGlass, DecorDark and DecorPlaster if they are missing<br>According to its header it never changes an existing material. It still contains dead code for the deleted "door-pack-free" pack (`PackParts`). |
| `MaterialShowcaseBuilder.cs` | Tools > Build Material Showcase Scene | Builds `Assets/Scenes/MaterialShowcase.unity`: one labelled cube per material, plus every Usable-props model at its real size. |
| `TextureShowcaseBuilder.cs` | Tools > Build Texture Showcase Scene | Creates a URP material for every texture set (`*_Albedo`) in `Assets/Materials/TextureSets`, builds `TextureShowcase.unity`, and writes `PropTextureMap.txt` in the project root. |
| `ApplyCityLook.cs` | Tools > Apply City Look | Sets road = `asphalt_a_e37ff925`, sidewalk = `Airport_pavement_0001`, `tileSize` 9 and `sidewalkInset` 2.5 on the generator in the open scene. |
| `MaterialRepair.cs` | Tools > Repair Converted Materials | After "Convert to URP", assigns missing albedo textures to the materials in `Assets/Pruned Assets/Materials` and switches non-URP shaders to URP/Lit. |

### Only on `origin/functionality` (not in this working tree) [V]

**New files**
- `ConditionSession.cs` (271 lines), `MazeTimer.cs` (357), `SessionReplay.cs` (727), `MazeCollectible.cs` (32), `GazeDebugMarker.cs` (178).
- `Assets/Scenes/Replay.unity`.

**Changed files**
- `MazeCityGenerator.cs` (877 lines, against 486 on `main`) adds:
  - collectibles, with `CollectiblePlacement {DeadEnds, SpreadOut, Manual}`;
  - optimal route through the collectibles;
  - `Generate(int newSeed)` and `generateOnAwake`;
  - `MazeStats`, plus the context menus "Find Matched Seeds", "Print Maze Stats" and "Print Tile Map";
  - a locked goal material.
- `StudyLogger.cs` (214 lines changed).
- `DesktopTestController.cs` gets a `Mode {Auto, AlwaysDesktop, NeverDesktop}` and detects the headset through `XRDisplaySubsystem.running`.

**Scenes**
- `MazeStudy.unity` was moved to `Assets/Scenes/` and gained ConditionSession, MazeTimer and GazeDebugMarker.
- `BasicScene` and `SampleScene` were deleted.

---

## 6. How the systems interact

### 6.1 Generation pipeline [V, `MazeCityGenerator.Generate()` and `MazeCityBuildings.BuildBuildings()`]

```
Awake() -> Generate()          (also: right-click the component > Generate; works in Edit mode)
  ApplyStudyMap()              map 1..4 -> seed from mapSeeds, width = depth = 12, irregularShape off,
                               windiness 0.9, loopChance 0.7, maxStraight 2   (OVERRIDES the Inspector values)
  rng = new System.Random(seed); gw = 2*width+1; gd = 2*depth+1      (cell grid: 12x12 crossings -> 25x25 cells)
  BuildShape()                 city outline and start tile
  BuildAxes()                  width of every street row/column (xs / zs axes)
  ClearScene()                 destroys the child "MazeCity" and makes a new one
  CarveMaze()                  the maze on the crossing grid
  AnalyseLayout()              tile types (intersection, corridor, dead end, goal ...), distances, shortest route
  PickLandmarks()              (landmarkCount = 0 in all scenes)
  BuildCity()
    SetupMaterials()           fallback colours for any empty material slot
    PrepareAlleys()            nothing happens while alleyMood is off
    Road (one big box), "Buildings", "StreetProps"
    CreateBlock() per closed cell
    BuildBuildings()           (realisticScale = true)
      BuildFootprint(); BuildCourtyards(); MakeLots()        <- r5 AlignLotCuts / JoinHiddenLots inside MakeLots
      per lot: wall colour variant -> CreateBuildingShell()  (MazeCityWalls.cs) -> Tag() -> BuildRoof()  (MazeCityRoofs.cs)
      BuildDecor()             windows/doors (MazeCityDecor.cs) + facade details (MazeCityFacades*.cs)
      ApplyWallOpenings()      walls rebuilt with holes for every window/door (MazeCityWalls.cs)
      BuildCourtyardFloors()
    BuildJunctionKerbs()       (buildKerbs and kerbMaterial set)
    CreateGoal(); CreateExitBarrier(); CreateExitWall() (fallback only); CreateBoundaryWalls(); BuildAlleyDetails()
    StaticBatchingUtility.Combine(Buildings)    Play mode only
  PlacePlayer()                XR Origin to the start tile, facing the first open road; adds CityContainment
  ApplyLook()                  Play mode only (MazeCityLook.cs)
  log "[MazeCity] map N, seed S, 12x12: shortest route X m"
```

**Random streams** [V]:
- Most subsystems use their own `System.Random`, seeded from `seed` with a different multiplier and offset. For example, decor uses `seed*15485863+4421`, the shape `seed*15485863+29`, and the wall variants `seed*15731+...`. So changing the decor or facade code does not move the maze.
- [A] Changing *how* a subsystem uses its stream (the order or number of draws) does change that subsystem's output on the 4 study maps. Re-check the maps after such changes.

### 6.2 Things that run every frame or on a timer (Play mode)

| What | Where | Behaviour |
|---|---|---|
| Decor culling | `MazeCityDecor.DecorCullLoop` | Every 0.3 s. Each `Decor_N` group is switched on or off by its horizontal distance from `Camera.main`, minus the group's radius: it turns on below 35 m and off above 43 m (8 m hysteresis). Does nothing when `Camera.main` is null or `decorCullDistance <= 0` [V]. |
| Daylight keep-alive | `MazeCityLook.LookDaylightLoop` | Re-applies the ambient probe for 90 frames, logs, renders the reflection probes, then checks every 30 frames and re-sets the probe if the floor light drifted by more than 0.01 + 2 %. It logs "daylight: the light from the sky had been changed" once [V/P]. |
| Camera post-processing tick | `MazeCityLook.LookCameraLoop` | Turns Post Processing on for cameras that appear later, such as the XR rig's [V]. |
| Containment | `CityContainment.LateUpdate` (execution order 100) | Keeps the rig inside the outline [V]. |
| Map view | `TopDownView` (Editor and Development builds only) | Follows `Camera.main` and hides layer 31 from that camera [V]. |
| Desktop movement | `DesktopTestController` (execution order −50) | Runs before StudyLogger records the frame [V]. |
| Logging | `StudyLogger.Update` | See 6.4 [V]. |

### 6.3 Look and rendering [V]

**Quality level**
- On PC and in the Editor, `SelectDesktopQuality()` switches to the quality level whose **name contains "Ultra"** (searched from the top; index 5 here). It skips this when graphics memory is below 2000 MB.
- The previous level is restored in `OnDestroy` (when Play mode ends).

**Render pipeline assets**

| Used by | Pipeline asset | Renderer | Settings |
|---|---|---|---|
| Ultra | `Quality URP Config` | `Standalone Preset`, the only renderer with the **SSAO** feature | HDR on, MSAA 4, shadows 260 m, 4 cascades (0.04/0.12/0.35), 4096 shadow map, soft shadow quality 3 |
| Every other level and Android | `Performance URP Config` (the Graphics default) | `Android Preset`, no renderer features | no HDR, MSAA 4, shadows 150 m, 4 cascades, 4096 shadow map |

**Android**: the look Volume and the quality switch are skipped. Daylight is still applied.

**Lighting**
- **Ambient light:** there is no baked lighting data. The ambient light is set at runtime as a spherical-harmonics probe: sky colour × `lookSkyLight` (0.9) above, warm ground colour × 0.9 × 0.33 below.
- **Sun:** `RenderSettings.sun` is empty in the scenes, so the code takes the first active directional light and sets its intensity to `lookSunIntensity` (2.2) with soft shadows.
- **Grading:** the code builds a global Volume, "CityLook", with ACES tone mapping, contrast +10, saturation −12 and bloom 0.15.

**SSAO** (on `Standalone Preset`, changed in r6)
- Downsample off, Intensity 0.7, Direct Lighting Strength 0.1, Radius 0.25.
- Samples High, Blur High (bilateral), Falloff 100.
- Source: depth-normals.

### 6.4 StudyLogger data flow [V]

**References**
- `maze` is empty in every scene, so the logger finds the generator with `FindObjectOfType` [V].
- `hmdCamera` is set to the XR camera.

**Trial control**
- Enter starts a trial, unless `startOnPlay` is on.
- Backspace ends it, with the reason `ended_by_experimenter`.
- A time limit ends it with `time_limit` (`timeLimitSeconds` is 0, meaning no limit, in the scenes).
- Entering the goal tile logs `goal_reached`, calls `MazeGoal.Reached()` and ends the trial.

**Samples (one row per frame)**
- Time, frame and dt.
- Head position, rotation and forward vector.
- Speed and distance.
- Tile and tile type.
- `gaze_source` and `eye_valid`.
- Gaze origin and direction.
- What the gaze hit: id, category, point, distance and tile.

**Gaze ray**
- With eye tracking: the eye pose read from `<EyeGaze>/pose/position|rotation|isTracked`, converted out of tracking space using the camera's parent.
- Without it: the head forward vector.
- The ray is cast up to 300 m against `gazeLayers` and also hits triggers. The goal is a trigger, so it can be looked at.
- The `GazeTarget` on the object that was hit supplies the id and category.
- Decor has no colliders, so a window or door counts as the **Building** it sits on (by design).

**Events**
- `time_s, event, tile_x, tile_z, tile_type, on_shortest_path, steps_to_goal, detail`.
- Event types: `tile_enter` (first visit or revisit), `decision` (direction, toward or away from the goal), `dead_end`, `goal_reached`.

**Session file**
- Settings and device info.
- City parameters added on Marvin's branch: `realistic_scale`, `street_types_m`, `street_lines`, `building_depth_m`, `block_sizes_m`, `irregular_shape`, `shape_fill`, `city_crossings`, `exit_tile`.

**On `origin/functionality`**
- `ConditionSession` calls `maze.Generate(seed)` for each run.
- `MazeTimer` starts and stops with the logger's trial.
- `SessionReplay` rebuilds the maze from the seed in `_session.txt`.

### 6.5 Layers [V]

| Layer | Used for |
|---|---|
| 2 (Ignore Raycast) | `ExitBarrier`, `CityBoundary`. The gaze ray passes through them. |
| 30 | The "haze" layer. `TopDownView` hides it from the map camera, and the reflection probes skip it. It was used by the alley mist and steam, which no longer exist, so it is probably unused now [A]. |
| 31 | The `TopDownView` player marker. Hidden from the player camera and from the reflection probes. **`origin/functionality`'s `GazeDebugMarker` also defaults to layer 31, so the two collide after a merge.** |

Layers 30 and 31 are not named in Tags & Layers.

---

## 7. Scene hierarchy, prefabs and Inspector configuration

### 7.1 Scenes [V]

| Scene | Purpose | In Build Settings |
|---|---|---|
| `Assets/MazeStudy_Map1..4.unity` | The four study maps | no |
| `Assets/MazeStudy.unity` | Older study scene. It behaves as Map 1 (no `map` serialized, so the default 1 applies). | no |
| `Assets/Scenes/MaterialShowcase.unity`, `TextureShowcase.unity` | Material and texture review, built by the editor tools | no |
| `Assets/Scenes/SampleScene.unity`, `BasicScene.unity` | VR template scenes | **only SampleScene** |
| `Assets/Samples/...` DemoScene, HandsDemoScene, HandVisualizer | Package samples | no |

### 7.2 Contents of a study scene (saved state of `MazeStudy_Map1`) [V]

| Root | Components and settings |
|---|---|
| **Maze** | `MazeCityGenerator` and `StudyLogger` |
| **Directional Light** | The sun (see 6.3) |
| **XR Origin (XR Rig)** | Prefab instance of `Assets/Samples/XR Interaction Toolkit/3.6.1/Starter Assets/Prefabs/XR Origin (XR Rig).prefab`. Its continuous move speed is 2.5 m/s and its Main Camera is tagged `MainCamera`. An added `DesktopTestController` has playerCamera empty, forceDesktop off, eyeHeight 1.7, **walkSpeed 5** (the code default is 1.5) and mouseSensitivity 0.1. All 5 study scenes have walkSpeed 5. |

- **Skybox:** `Pruned Assets/Airport Props mm/Sky/Sky.mat` in all 5 study scenes. RenderSettings has no sun assigned.
- **StudyLogger values:** participantId `P01`, condition `main`, startOnPlay off, timeLimitSeconds 0, useEyeTracking on, folderName `MazeStudyData`, maze empty (found at runtime), hmdCamera set.

### 7.3 MazeCityGenerator values that are serialized in the study scenes [V]

The scene files contain only an **older subset** of the fields. Every field missing from them runs on its **code default**.

- The previous agent edited the scene YAML by hand to add the newer material references [P].
- [A] Once someone saves a study scene in Unity, every current field gets written into it. After that, changing a default in the code no longer affects that scene.

| Field | Value in the scenes | Note |
|---|---|---|
| width, depth, seed, loopChance | 9, 7, 2026, 0.03 | **Ignored:** `ApplyStudyMap()` overrides them (12, 12, map seed, 0.7) |
| map | 1, 2, 3, 4 (missing in MazeStudy.unity, so 1) | |
| tileSize | 9 | With realisticScale on, only used for the road margin around the city (groundMarginTiles × tileSize = 36 m) and by the old uniform-tile paths [V] |
| buildingHeightRange | 10 to 30 | The realistic scale uses storeys instead [A] |
| sidewalkInset, sidewalkHeight | 2.5, 0.15 | sidewalkInset is only used by the old tile/prefab paths [V]; the sidewalk widths come from the street classes |
| groundMarginTiles | 4 | |
| landmarkCount, landmarkPrefabs, buildingPrefabs, streetLightPrefab | 0, [], [], none | No landmarks, no prefab buildings, **no street lights** |
| roadMaterial | `Materials/TextureSets/asphalt_a_e37ff925.mat` | |
| sidewalkMaterial | `Materials/TextureSets/Airport_pavement_0001.mat` | |
| kerbMaterial | `Materials/TextureSets/KerbGranite.mat` | |
| buildingMaterials | Facade_PlasterOchre, BrickRed, PlasterCream, BrickYellow, PlasterRose, BrickOchre, PlasterSage | |
| roofMaterials | Roof_TileRed, TileBrown, SheetDark, Slate, SheetRust, TileRed | TileRed appears twice, so it is picked twice as often [A: intended] |
| flatRoofMaterial | Roof_Flat | |
| facadeTrimMaterials | Detail_TrimCream, TrimSandstone, TrimConcrete | |
| facadeStone, Metal, Zinc, Glass, Cladding | Detail_Stone, Detail_Iron, Detail_Zinc, **Decor/DecorGlass**, Detail_Cladding | |
| facadeAwningMaterials | Detail_AwningGreen, AwningRed, AwningNavy | |
| landmarkMaterial, goalMaterial | none | The code makes fallbacks; the goal is green |
| xrOrigin | the XR Origin transform | |

### 7.4 Code defaults that matter (not in the scenes) [V]

| Area | Defaults |
|---|---|
| Maze | windiness 0.4 (the study maps use 0.9); maxStraight 2; mapSeeds {4013, 3680, 2912, 221}; default `map = 1` |
| Kerbs | buildKerbs on, width 0.16 m, rounding 0.035 m, stones 1.6 to 2.4 m long, joint 0.006 m, corner radius 3.5 m |
| Texture metres | road 3, sidewalk 2, building 2.2, roof 2, kerb 2 |
| City scale | realisticScale on; **streetClasses: a single class "Street (gata)", road 4 m + 2 × 1 m sidewalk = 6 m between facades, everywhere** (with two or more classes the narrowest would become the alley); buildingDepth 4; **blockSizes {4, 4.5, 5, 5} m**, so every block is one solid row of buildings (per the tooltip, courtyards only appear for blocks of about 40 m and more); minCourtyard 12, solidBlockChance 0.12, innerBuildingChance 0.4; irregularShape on (off on the study maps); shapeFill 0.9 |
| Buildings | groundFloorHeight 4.2, floorHeight 3.2, roofAllowance 3, minStoreys 3, storeyWeights {0.02, 0.22, 0.42, 0.26, 0.07, 0.01}, rowHeightSpread 1, lotTargetLength 9, lotLengthLimits 6 to 26, cornerLotBonus 1.25, landmarkStoreys 12, loneStoreysLess 3, smallStoreysLess 1, smallLotArea 30, **alignLots on** (r5) |
| Roofs | roofsEnabled, roofWallExtra 0.5, pitch 28 to 38°, weights {0.5, 0.15, 0.12, 0.23}, parapet 0.45, chimneyChance 0.6, mansardChance 0.55 |
| Decor | decorEnabled; decorWindows and decorDoors **empty** (the Editor loads them automatically); blankBayChance 0; **decorCullDistance 35** (r6); decorShadows on; decorFlipFronts off; **decorScaleToFit on, decorWindowHeight 1.8, decorDoorHeight 2.6** (r5) |
| Facades | facadeDetailsEnabled, dormersEnabled; bayWindowAmount, balconyAmount and shopfrontAmount all 1 |
| Walls | wallCornerRadius 0.04, wallWaviness 1, wallRecesses on, windowRevealDepth 0.18, doorRevealDepth 0.26 |
| Look | lookEnabled; ACES on; exposure 0; contrast 10; saturation −12; bloom 0.15; lookDesktopQuality on; wallVariation 1; daylight on; **lookSkyLight 0.9, lookSunIntensity 2.2** (r5); reflections on |
| Alleys | **alleyMood off**; darkness 0.75; fade 8; grade on |
| Prefab-building options | mergeAdjacentBuildings, faceNearestRoad, prefabFrontYawOffset 0, prefabHeightScale 1 to 1, applyMaterialsToPrefabs off. Unused while buildingPrefabs is empty [A]. |

### 7.5 Hierarchy built at runtime [V, names from the code]

```
Maze                              (MazeCityGenerator, StudyLogger)
+- MazeCity                       rebuilt by every Generate()
|  +- Road
|  +- Buildings                   Building_N / Outbuilding_N / Landmark_N / ExitWall shells, each with a child "Roof";
|  |                              Courtyard_N floors (only where a block has a courtyard); kerbs. Static-batched in Play mode.
|  +- StreetProps                 empty (no street-light prefab assigned)
|  +- Decor
|  |  +- DecorTemplates           inactive: the measured original window and door models
|  |  +- Decor_N                  per building: copies of window/door models (distance-culled since r6)
|  |  +- Facade_N, FacadeRoof_N   facade detail meshes (always on since r6)
|  +- Goal                        flat green cylinder, trigger collider, MazeGoal, GazeTarget(Goal)
|  +- ExitBarrier                 invisible box collider, layer 2
|  +- CityBoundary                invisible walls, layer 2
|  +- ReflectionProbes            Probe_N (Play mode, not Android)
|  +- Alleys                      only when alleyMood is on
+- CityLook                       global Volume (Play mode, not Android)
```

Two more objects are created at runtime: `TopDownView` creates its own camera object (Editor and Development builds only; name not checked [?]), and `CityContainment` is added to the XR Origin.

### 7.6 Prefabs [V]
- `Assets/Prefabs/Blocks/*` and `Assets/Prefabs/Buildings/Piece_*` exist, but **no scene references them**. `buildingPrefabs` is empty, so every building is a generated mesh. Who made them is not recorded [?].
- Marvin wants to build prefabs himself, or together with the agent [U].
- Two XRI sample prefabs were changed on this branch: the XR Origin got line-width overrides (`widthMultiplier` 0.01), and the Teleport Interactor was re-serialized. Re-importing the XRI samples would overwrite both.

### 7.7 Quality levels [V]

| Level | Pipeline asset | Notes |
|---|---|---|
| Very Low | Performance URP Config (explicit) | |
| Low | Performance URP Config (explicit) | LOD cross-fade off |
| Medium, High, Very High | none, so the Graphics default (Performance URP Config) applies | |
| Ultra | Quality URP Config | lodBias 2, MSAA 4, LOD cross-fade off |

### 7.8 Inspector or project settings that a build needs (none of this is done yet)
1. **MazeCityGenerator > Decor Windows / Decor Doors:** fill them with `DecorPiece` entries (model, material, weight), or provide another runtime source. Without them a build has no windows, no doors and **no facade details** [V].
2. **Build Settings:** add the study scene(s) [V].
3. **OpenXR:** enable Eye Gaze Interaction for the target platform, if the headset supports eye tracking [V/A].
4. **DesktopTestController:** untick **Allow Debug Controls** for participant runs [U].
5. **Bundle ids, product name and company:** still the template's values [V]. Changing them is optional.

---

## 8. Implemented features

"Implemented" here means it exists in the code on `Marvin-city-edit`, including the uncommitted work [V]. Whether Marvin has *accepted* each item visually is noted where known.

### Maze and layout
- A seeded maze on a crossing grid, controlled by windiness, loop chance and maximum straight run, with a square outline for the study.
- Start tile, exit tile, shortest-route analysis, tile types and a layout CSV.
- Four fixed study maps through `map`.
- Street classes: by default there is only one, "Street (gata)", with a 4 m road and 1 m sidewalks, so 6 m from facade to facade [V]. With two or more classes, the narrowest would become the alley ("gränd") with the (switched-off) alley mood [V tooltip].
- A realistic-scale city:
  - blocks 4-5 m deep, so each block is one solid row of buildings (ring blocks with courtyards are supported for big block sizes, but are not used by the current defaults) [V];
  - lots with frontages of 6 to 26 m;
  - storey counts drawn from `storeyWeights`, starting at 3;
  - corner lots;
  - lone and small buildings made lower;
  - some inner buildings and some solid blocks.
- **r5:** the walls between houses are moved to line up with the crossing rows, and pieces with no street wall are joined to a neighbour. In the previous agent's offline simulation of the 4 maps, short blank wall stretches went from 21-34 per map to 0, with 0 hidden lots [P]. **Not seen in Unity yet.**
- Granite kerbs along every road edge, with rounded junction corners.
- World-aligned UVs on roads, sidewalks and buildings.

### Buildings and architecture
- Roofs: gable, hip, mono-pitch, mansard and flat with parapet, plus chimneys.
- Facade details: stone base, cornices, sills, lintels and surrounds; bay windows ("erker"); balconies, but only together with balcony doors; shopfronts with awnings; downspouts; vertical boards (cladding) on modern buildings; dormers and attic windows.
- Windows and doors:
  - **Megascans windows (8 models) and doors (4 models)**, set into **real wall openings** with reveals and back panels;
  - a regular window grid per storey and one entrance door per house;
  - wide doors get a bay of their own;
  - **r5:** models are scaled to fit their bay and storey: windows about 1.8 m tall, entrance doors about 2.6 m, portals taller, with the scale clamped to 0.85-1.5.
- Walls with slightly rounded corners and faint waviness. Each building gets a slightly different wall shade.
- The exit: the exit road ends at a building lot with a full facade (with a fallback slab), plus an invisible barrier.

### Look
- ACES tone mapping, colour grade and bloom through a Volume built in code.
- On PC, the Ultra quality level with SSAO.
- Daylight balance (r5: shade-to-sun about 1:3, where the previous agent estimated 1:6 before) [P], with a keep-alive loop.
- Reflection probes.
- Dark navy glass through `DecorGlass.mat` (but see §10, item 5).
- **r6:** SSAO tuned to remove the blotchy noise [P]. **Not seen yet.**

### Performance
- Static batching of the buildings.
- Decor has no colliders.
- **r6:** window and door models are culled beyond 35 m. Stand-in panels (back panels in the wall holes, and inset panels for windows that are not set into a wall) keep the facades from looking empty [P]. **Not seen yet.**

### Test tools and logging
- `DesktopTestController`, the `TopDownView` map on Display 2, and `CityContainment`.
- The showcase scenes and the five editor tools.
- The `StudyLogger` CSV files and a session file that includes the city parameters.

---

## 9. Partially implemented features

| Feature | State |
|---|---|
| Study flow (conditions, timer, coins, replay, gaze debug) | Complete only on `origin/functionality`, against the old generator. Not merged [V]. |
| Decor in player builds | Loaded only through `AssetDatabase` in the Editor. The Inspector lists are empty, and the glass split (`MazeDecorMount.SplitGlass`) is Editor-only, so a build would show the models' original panes [V]. |
| Eye tracking | The logger code is ready, but the OpenXR feature is disabled [V]. |
| Street lights | Only a prefab slot exists, and it is empty [V]. "Check the street lamps" was an open item [P]. |
| Landmarks | Code exists (landmarkCount, landmarkStoreys 12, landmarkMaterial), but it is unused [V]. |
| Prefab buildings | The older `buildingPrefabs` path (faceNearestRoad, prefabHeightScale, …) is unused while realistic scale is on [V/A]. |
| Alley mood | Implemented, but off, and Marvin does not want it (§14) [V/U]. |
| "tuere" door | Taken out of `MazeDecorDefaults.Doors` until Marvin supplies a replacement model. The materials `TuereDoor.mat`/`TuereMetal.mat` and the code `TuereMaterials()` remain [V]. |
| Lane markings | Discussed but not implemented. It needs Marvin's go-ahead [P]. |
| Sidewalk paving texture | Open item; the right paver texture map was never settled [P]. |
| Overall maze size | To be agreed between Marvin and Hampus [P]. |
| Kerbs | Built and assigned [V]. The previous agent's task list still marks the kerb task "in progress"; whether all edge cases were finished is unknown [?]. |
| Android (Quest standalone) | Runs without the look Volume, SSAO and the Ultra level. Performance has never been measured [V/?]. |

---

## 10. Known bugs and unresolved issues

The list is ordered by how much each issue threatens the study. Every item says what is verified and what is not.

1. **Eye tracking is not enabled** [V]
   - `Assets/XR/Settings/OpenXRPackageSettings.asset` has `EyeGazeInteraction Android` and `EyeGazeInteraction Standalone` set to `m_enabled: 0`. This is true on `Marvin-city-edit` and on `origin/functionality`.
   - `StudyLogger` then never gets eye data and logs `gaze_source = head` [V code].
   - **Fix:** enable the Eye Gaze Interaction profile under Project Settings > XR Plug-in Management > OpenXR, per platform. The headset must actually support eye tracking [A]. Then verify it, either with `GazeDebugMarker` (functionality branch) or by checking that `eye_valid = 1` appears in `_samples.csv`.
2. **`MazeCityWalls.cs` and its `.meta` are untracked** [V]
   - The other partial files call `CreateBuildingShell`, `KeepShell` and `ApplyWallOpenings`, which live in it.
   - It must be committed together with the modified scripts.
3. **A player build is incomplete** [V]
   - The window and door models come from `AssetDatabase` (`#if UNITY_EDITOR`). The empty Inspector lists then give "no window or door models found", and `BuildDecor` returns early. That also skips **all facade details**, because `BeginFacades()` and the facade passes run inside `BuildDecor`.
   - `MazeDecorMount.SplitGlass` and the `DecorGlass`/`DecorDark` loading are Editor-only too.
   - Build Settings contain only `Assets/Scenes/SampleScene.unity`.
4. **The r5 and r6 changes have never been run by anyone** [V/P]
   - Possible compile errors (§2).
   - [A] SSAO now runs at full resolution with High samples. That costs more GPU time on PC VR than before.
   - Decor culling uses `Camera.main` [V]. If no enabled camera is tagged `MainCamera`, culling silently does nothing, so everything stays on.
   - [A] At the 35 m cull line, models pop to stand-ins; the 8 m hysteresis only stops flicker. Marvin had earlier asked for details not to vanish at distance (§11), so he may notice the pop.
5. **`DecorGlass.mat` has no `_EMISSION` keyword** [V]
   - The file was re-saved by Unity at **16:28:05 UTC (17:28 CET)**, in the same second as `QualitySettings.asset` and `UnityConnectSettings.asset` [V, file times]. Now `m_ValidKeywords` holds only `_ENVIRONMENTREFLECTIONS_OFF`, while `m_LightmapFlags` is 0 and `_EmissionColor` is (0.12, 0.165, 0.28).
   - In r5 the previous agent had set `[_EMISSION, _ENVIRONMENTREFLECTIONS_OFF]` with flags 0, believing flags 4 (EmissiveIsBlack) had caused the earlier strip [P]. Since flags are 0 now and the keyword is still gone, **that diagnosis was at least incomplete**. The real cause is unknown [?].
   - Effect [A]: the glass, the hole back panels and the stand-ins all use this material. They now show only the base colour (0.08, 0.11, 0.20), with smoothness 0.85 and no environment reflections, so they may look nearly black in shade.
   - Options (not tried): set the colour through `_BaseColor` only; or use a runtime copy with `EnableKeyword("_EMISSION")`; or use an Unlit material for the stand-ins.
6. **Merge hazard: `ApplyStudyMap()` overrides seeds** [V]
   - On `origin/functionality`, `ConditionSession` calls `maze.Generate(seedA/seedB)`. On this branch, `Generate()` begins with `ApplyStudyMap()`, which replaces the seed (and width, depth and so on) whenever `map >= 1`.
   - After a naive merge, the timed and untimed runs would therefore get the same map. `SessionReplay`, which rebuilds from the seed in `_session.txt`, has the same problem.
7. **ProjectSettings drift in the working tree** (not made by the previous agent, which followed a no-ProjectSettings rule [P]) [V]
   - `QualitySettings.asset`:
     - `m_CurrentQuality` changed from 1 to 5;
     - format upgrade: `serializedVersion` 4 → 5, plus `meshLodThreshold: 1`;
     - one level's `enableLODCrossFade` changed from 1 to 0;
     - **`m_PerPlatformDefaultQuality` was emptied**. It used to hold Android: 1 (Low) and Standalone: 5 (Ultra).
   - `UnityConnectSettings.asset`: `m_Enabled` changed from 0 to 1.
   - Likely causes [A]: the Editor saving after the runtime `SetQualityLevel`, the Unity 6.6 asset format upgrade, and a Unity Services sign-in.
   - Review these before committing. The emptied per-platform defaults may change the quality level Android/Quest starts on [A].
8. **The Quest/Android shadow settings are heavy** [V values, A impact]
   - `Performance URP Config` went from the VR template's 2.5 m shadow distance with 1 cascade to **150 m with 4 cascades** and a 4096 shadow map. This was changed on this branch to make shadows visible beyond arm's length.
   - That is probably too expensive for Quest standalone.
9. **The interpretation of "contrast is still off" is unconfirmed** [P]
   - At 14:33 Marvin said it was too bright, so the light was made darker and more contrasty. At 16:49 he said "the contrast is still off".
   - The previous agent measured a sun-to-shade ratio of about 6:1 and read his comment as "shade too dark". It raised the sky light from 0.5 to 0.9 and lowered the sun from 2.4 to 2.2, which gives about 3:1.
   - He has not confirmed that this was what he meant.
10. **A possible artefact on a cream wall** [P]: an arc or band seen in one screenshot. It was suspected to be `wallWaviness` or a shadow-cascade boundary, and was never diagnosed.
11. **Layer 31 conflict after the merge** (`TopDownView` marker vs `GazeDebugMarker`) [V].
12. **The walk speeds differ** [V]: desktop 5 m/s (serialized) vs the VR continuous move at 2.5 m/s. The desktop controller is meant for testing, but data recorded on desktop would not be comparable [A].
13. **Stale comments** (documentation debt) [V]:
    - `MazeCityDecor.cs` header: says "nothing casts a shadow", but `decorShadows` defaults to on. It also says the facade details "are part of the Decor group of the building and go off with it", which stopped being true in r6.
    - `MazeCityFacades.cs`, `MazeCityFacadePlan.cs`, `MazeCityFacadeRoof.cs`: say the facade mesh is "in the Decor group", which also stopped being true in r6.
    - `MazeCityBuildings.cs` header: mentions 13 m rings and 13-36 m frontage, which are outdated numbers.
    - `MazeCityGenerator.BuildCity`: the `BuildAlleyDetails()` comment still says "floor, lamps, clutter, steam". The alley file says nothing is placed there any more.
    - `TopDownView.cs`: the `HazeLayer` comment mentions "alley mist and steam", which are gone.
14. **`origin/functionality`'s Build Settings point to `Assets/Scenes/SampleScene.unity`**, which that same branch deletes [V].
15. **`FindObjectOfType`** in `StudyLogger` (line 109) is obsolete in Unity 6 and gives a compiler warning [A]. `TopDownView` already uses `FindFirstObjectByType` [V].
16. **`Assets/Scenes/MaterialShowcase.unity` has a huge uncommitted diff** (about 48k lines). It was last written at 17:31 CET [V], probably by re-running Tools > Build Material Showcase Scene [A].
17. **Uncommitted material edits** [V]: the 7 `Facades/*.mat` and 4 `FacadeDetails/*.mat` files gained detail maps, parallax and new colours in the previous agent's "materials and shaders" round [P].
18. **Repo clutter** [V]:
    - `zz_tmp_sheet.jpg`, committed but unused;
    - `PropTextureMap.txt`, a generated report, committed;
    - `refs/agents/c450baa5-…` checkpoint commits from an "Agent host session" on 14 Dec;
    - a GitHub Desktop stash on `marvin-airport-+-materials`.
19. **The bundle ids and product metadata are still the VR template's** [V].
20. **Dead code in `MazeDecorSetup.cs`** for the deleted door pack (`PackParts`, the `door-pack-free` branch) [V].
21. **The `"Ultra"` name dependency**: renaming that quality level silently disables HDR and SSAO on PC [V].

---

## 11. Previous failed solutions and why they failed

Items are [P] unless marked otherwise. They come from the previous agent's sessions on 14-16 Dec. Use them as a list of things not to repeat.

| What was tried | What happened | What replaced it |
|---|---|---|
| Procedurally generated flat facade textures | Rejected by Marvin: it looked cheap, "like Roblox" [U] | Texture-set materials, generated geometry, Megascans windows and doors |
| Low-poly or modular-looking doors, windows and roofs, including the asset packs "door-pack-free", "urban_gas_station_door_wood_medium" and "urban_japanese_school_door_wooden_old_01" | Rejected as unrealistic; those assets were deleted at his request [U/P] | Scanned (Megascans) doors and windows |
| Alley mood with props: lamps, clutter, steam, a wet floor | Rejected [U] | First soft shade fades only, then the whole feature switched off by default |
| A change in an earlier round removed **all prop placement** as a side effect | Strong complaint ("you removed the entire prop place" [U]); it was put back | **Never remove or disable an existing feature as a side effect** |
| Window models showing fake interiors behind the glass | "Remove interiors" [U] | Glass split into its own dark navy material. That works in the Editor only. |
| Random window placement; French balconies on windows | Rejected: "french balconies are for doors, not windows" [U] | A regular grid; balconies only with balcony doors |
| Door and window models standing on the wall surface | Doors "inside supports", invisible surfaces, details not connected (13:31, which he called a final warning) [U] | Real wall openings (`MazeCityWalls.cs`) and fitted sills and surrounds |
| A blank wall at the exit | Looked wrong | An exit lot with a facade, plus a fallback slab |
| Unity's default SSAO (Intensity 3, Radius 0.035, half resolution) added in the realism pass | Static black "noise map" bands under ledges and around blocks (17:12) [U] | Tuned in r6 (full resolution, 0.7, 0.25 m). **Untested.** |
| Culling details at distance, then turning culling off (`decorCullDistance` 0) so that details stopped vanishing | Thousands of 3k-46k-triangle window and door models drawn at all distances with shadows: "not usable at all" (17:12) [U] | r6 culls only the models, at 35 m; facade details stay, and stand-in panels fill the holes. **Untested.** |
| Fixing the navy glass emission with `m_LightmapFlags: 0` (r5) | Unity stripped `_EMISSION` again at 17:28 [V] | Open |
| The VR template's 2.5 m shadow distance | Shadows appeared only up close | 150 m (Performance config) and 260 m (Quality config) |
| Random lot cuts | Thin blank wall pieces showing at corners [U] | r5 alignment DP. **Untested.** |
| Daylight iterations | First "too bright" (14:33), then "contrast still off" (16:49) [U] | r5 balance (§10, item 9). **Untested.** |
| A ragged (irregular) city outline | He later wanted a full square [U] | `irregularShape` off for the study maps |
| The "tuere" door model | Recovered with its textures in an earlier session, then dropped on 16 Dec; reason not recorded [?] | Marvin will supply a replacement |
| "Convert to URP" | Some materials turned white (albedo lost) [V tool header] | Tools > Repair Converted Materials |
| The Editor's own ambient light (computed from the sky picture) | Overrode the runtime ambient in some situations | The keep-alive loop in `MazeCityLook` [V comment] |
| Installing a .NET compiler in the agent workspace for compile checks | Blocked by the network allowlist | Static Python checks only (not in the repo). **Don't retry unless Marvin asks.** |
| Many layout iterations (block sizes, road-to-building ratio, loops, city size, and re-picking the four seeds several times) | Converged on the constraints in §1 [U] | Current `ApplyStudyMap` values |

---

## 12. Important technical decisions and their reasoning

| Decision | Reasoning | Cost / risk |
|---|---|---|
| Generate the city at runtime from a seed [V] | The same map for every participant; replay can rebuild it; small scene files; 4 maps = 4 seeds | Any code change that touches generation can change the maps. Lock the code once data collection starts [A]. |
| One component split into 10 partial files [V] | Shared state and one Inspector; the files are separated by concern | A huge class with well over 100 Inspector fields, and hard merges |
| A separate random stream per subsystem [V] | Visual changes don't move the maze | See §6.1 |
| Real-world dimensions (Stockholm/Örebro research done in an earlier session) [P] | Realism in VR (scale matters a lot there) | — |
| Generated geometry for walls, roofs and facade details, plus scanned models for windows and doors [V] | Realism where the eye looks; generated details fit any lot size | Heavy triangle counts, which is why r6 added culling |
| Decor without colliders [V, U] | Marvin's requirement. The gaze ray hits the building box, and nothing snags the player. | Windows and doors are not separate areas of interest |
| Distance culling with stand-ins instead of LODs [V] | The scanned models come without an LOD chain [A]. This is simple and controllable. | Popping at 35 m [A] |
| Apply the look in code, in Play mode only [V] | No scene or project file is touched; one switch (`lookEnabled`) turns it off | The quality switch still ends up saved in `QualitySettings.asset` (§10, item 7) |
| HDR and SSAO only on the PC "Ultra" level; Android untouched [V] | Quest performance [A] | Quest looks different |
| Ambient light as a runtime SH probe, no baked lighting [V] | Generated city, fast iteration, deterministic | Needs the keep-alive loop |
| Editor auto-setup of the decor materials [V] | No manual steps after cloning | Runs on every compile, and imports can be slow [A] |
| Static batching of the buildings in Play mode [V] | Fewer draw calls for VR | Building meshes can't be changed after batching [A] |
| `ApplyStudyMap` overrides the Inspector [V] | The study maps can't be changed by accident | Conflicts with `ConditionSession` (§10, item 6) |
| ASCII-only C# with `\u00e4`-style escapes for non-ASCII characters in strings, and CRLF line endings [P] | Avoids encoding problems across Marvin's PC, the school PC and the tools | Keep it that way |
| Material references added by editing the scene YAML by hand [P] | Marvin didn't need to drag materials in | Relies on GUIDs; see §18 |

---

## 13. Marvin's preferences and development requirements

These are the rules Marvin set for the previous agent [U]. **Assume they still apply unless he says otherwise.**

### How to work
- Work only on **his branch `Marvin-city-edit`**.
- **Leave `git commit` and `git push` to him.**
- **Never delete files without asking.** On his PC, deleting needs his approval.
- Change only **scripts, scene files and materials under `Assets/`**, plus URP assets when really needed.
  - Do **not** change `Library/` or `ProjectSettings/`; reading them is fine.
  - Avoid reading `Library/` beyond single small files.
  - **Do not add new texture files.** New `.mat`/`.meta` files are OK.
- **Don't guess wrongly, and don't ask the same questions again.** Decide sensibly, state the assumption, and ask him for **screenshots and Console lines** when you need to see the result.
- **No flip-flopping** between approaches. **Everything must compile.**
- Give **short status messages** during long work, and **answer in English**.
- **Don't send him images or preview files unless he asks**; review images stay private.
- **He builds the prefabs** himself, or together with the agent. Do not do prefab work alone.
- He can get very frustrated by regressions and may swear. Stay calm and keep working.

### What the result must be
- **Realistic, not low poly; Swedish, Stockholm-style architecture.** Props must be realistic, not low poly, and Swedish.
- **Decor** (windows, doors, facade details) must be **collider-free** and **switchable** (have an off switch).
- Windows: **dark navy glass, no interiors, a regular layout**. **French balconies only for doors.** One entrance door per house.
- Layout: a **square, dense maze**; road-to-building width between 3:2 and 1:1; loops; **no long dead-end arms; no long straight streets**; **4 fixed maps**.
- It must be **usable performance-wise** (17:12 complaint).
- **No alley props**, and `alleyMood` stays off.
- **No Batman IP** (no assets, logos or names from it) [P: a standing rule; the context was not recorded].

---

## 14. Features he explicitly rejected

All [U] unless marked:
- Procedurally generated flat facade textures.
- A cartoonish or low-poly look ("not like Roblox"); modular-looking roofs, doors and windows.
- **Alley props** (lamps, clutter, steam, wet floors); alley mood stays off.
- Interiors behind the windows.
- French balconies on windows.
- Random window placement.
- A New-York-style city.
- An irregular, ragged city outline; he now wants it square.
- Long dead-end arms and long straight streets.
- The deleted door assets ("door-pack-free", "urban_gas_station_door_wood_medium", "urban_japanese_school_door_wooden_old_01") and, for now, "tuere" [U/P].
- Batman IP [P].

---

## 15. Current task and exactly where we stopped

### 15.1 Timeline of 2026-12-16 (CET)

| Time | Event |
|---|---|
| 05:43 | Marvin set the direction "Half-Life: Alyx-level realism", with a list of points [U] |
| 05:55 | **Last commit `0c33bdd` "city looking good"** [V] |
| 12:46 → 17:27 | Five rounds of changes by the previous agent, **all uncommitted** (15.2) [V/P] |
| 17:12 | Marvin's last bug report: SSAO "noise map" shadows; windows and doors drawn far away make it "not usable at all" [U] |
| ≈17:27 | r6 delivered. Device file times: 16:27:43-44 UTC [V] |
| 17:28 | Unity re-saved `DecorGlass.mat` (`_EMISSION` stripped), `QualitySettings.asset` and `UnityConnectSettings.asset` [V] |
| 17:31 | Unity wrote `Assets/Scenes/MaterialShowcase.unity` [V] |
| 17:33 | Marvin asked for this handoff document. **No file under `Assets/` changed after r6 except the three Unity re-saves above** [V: file times]. |

### 15.2 Rounds after the last commit [P, from the previous agent's task list]

| Round | Trigger | Tasks |
|---|---|---|
| 1 | 12:46 "start with the aforementioned list" | stop details vanishing at distance and add far shadows; use the wide doors and drop "tuere"; make the geometry less blocky (wall corners and waviness); upgrade materials and shaders (detail maps, parallax) |
| 2 | 13:31 doors "inside supports", invisible surfaces, details not connected | daylight (sky, sun, sky light, reflections); **set windows and doors into the walls** (new `MazeCityWalls.cs`); fit sills, surrounds, portals and the shopfront to the openings |
| 3 | 14:33 too bright; remove interiors; navy windows; "french balconies are for doors" | darker, more contrasty daylight; remove interiors and use navy glass (Editor glass split); regular windows and balcony doors |
| 4 = **r5** | 14:47 / 16:49 dark navy windows; small walls showing in corners; "the contrast is still off"; "you are allowed to scale windows and doors" | see 15.3 |
| 5 = **r6** | 17:12 SSAO noise; windows and doors should not draw far away | see 15.4 |

### 15.3 What r5 changed [P; the code is V]

| File | Change |
|---|---|
| `MazeCityBuildings.cs` | `alignLots` (default on), constants `LotWallMin` 3 and `LotSnap` 3.5. New: `RowCover`, `ShortOpenStretches`, `LotCutCost`, `AddLotEdge`, **`AlignLotCuts`** (a dynamic program over the original cuts plus every "attachment" edge within 3.5 m), `LotLength`, `LongestOpenWall`, **`JoinHiddenLots`** (merges a lot that has no street wall of at least 3 m into its shorter neighbour in the same ring). Adds the counters to the buildings log line. |
| `MazeCityDecor.cs` | `decorScaleToFit`, `decorWindowHeight` 1.8, `decorDoorHeight` 2.6; scale clamped to 0.85-1.5; `FitScale`, `PickFitted`, `ScaledPiece` (scales width and height, not depth); the balcony-door target is `min(2.45, floorHeight-0.75)`; doors only scale up (`upOnly`); an arched piece is scaled for the ground floor; fixes to the attach point (`attach.y = bounds.min.y * scale.y`) and to the frame-bounds fallback. |
| `MazeCityFacadePlan.cs` | Bay-window front: uses the main window if it fits, otherwise a scaled one; the sides are scaled. |
| `MazeCityLook.cs` | `lookSkyLight` 0.5 → 0.9, `lookSunIntensity` 2.4 → 2.2, ground factor 0.28 → 0.33; the old daylight coroutine is stopped when the city is regenerated; a keep-alive check every 30 frames. |
| `Materials/Decor/DecorGlass.mat` | Base colour (0.08, 0.11, 0.20), emission (0.12, 0.165, 0.28), smoothness 0.85, environment reflections off, keywords `[_EMISSION, _ENVIRONMENTREFLECTIONS_OFF]`, `m_LightmapFlags` 0. **Unity has since removed `_EMISSION`** (§10, item 5). |

### 15.4 What r6 changed [P; the code is V]

| File | Change |
|---|---|
| `MazeCityDecor.cs` | `decorCullDistance` default 0 → **35** with a new tooltip; windows that are not set into a wall get `FStandIn`. |
| `MazeCityFacadePlan.cs` | `Facade_N` / `FacadeRoof_N` meshes are built under the city's `Decor` root, **so they are no longer culled with the `Decor_N` group**; bay-window fronts get `FStandIn`. |
| `MazeCityFacadeRoof.cs` | Dormer and attic windows get `FStandIn`. |
| `MazeCityFacades.cs` | New `FStandIn(FacadeCtx fc, DecorSeg face, Bounds frame, float d)`: a thin glass box inset 0.04 m, at depth d+0.002 to d+0.006. |
| `MazeCityWalls.cs` | `BuildShellMesh(..., out int glassSub, out int darkSub)` puts the hole back panels in their own submeshes (glass for windows, dark for doors). `ApplyWallOpenings` sets `[wall, HoleGlassMaterial(), HoleDarkMaterial()]`: `HoleGlassMaterial` = fGlass → facadeGlassMaterial → fallback; `HoleDarkMaterial` = fallback (0.22, 0.15, 0.10). |
| `Settings/Project Configuration/Standalone Preset.asset` | SSAO: Downsample off, Intensity 0.7, Direct Lighting Strength 0.1, Radius 0.25, Samples High, Blur High, Falloff 100 (the other fields unchanged). |

Checks the previous agent ran on r5/r6 [P]: syntax/scope 0 errors on all changed files; identifier scan showed only the 46 known Unity/System names; arity of new calls 0 bad (64 call sites); all files CRLF and ASCII; device md5 = delivered files. **Nothing compiled.**

### 15.5 Exactly what to do next
1. **Ask Marvin to open Unity and report**: any red Console errors; the `[MazeCity]` lines (Appendix A) from Play mode on `MazeStudy_Map1`; screenshots of (a) a street corner, (b) a facade in shade, (c) a long view down a street.
2. **Fix compile errors first** if there are any. Note: `MazeCityWalls.cs` is untracked but present on disk, so it compiles locally.
3. **Verify r6** (SSAO noise gone? frame rate usable? stand-ins acceptable at 35 m?) and **r5** (no thin corner walls; navy glass; shade contrast; window/door sizes). Use the checklist in §19.
4. **Fix the DecorGlass emission problem** (§10, item 5) in a way that survives Unity re-saving the material.
5. **Ask Marvin to commit** — including `Assets/Scripts/MazeCityWalls.cs` and `.meta`. Before he does, point out the ProjectSettings changes (§10, item 7) and the MaterialShowcase scene diff so he can decide whether to include them.
6. Then the roadmap (§16), starting with the merge and eye tracking.

---

## 16. Planned features and development roadmap

Priorities are the previous agent's suggestion [A]. Items marked [U] or [P] came up in the conversations.

### P0 - stabilise what exists
- Compile check and visual check of r5 and r6 (§15.5) [P].
- DecorGlass emission (§10, item 5) [V].
- Commit, done by Marvin, including `MazeCityWalls.cs` [V].

### P1 - needed for the study
1. **Merge `origin/functionality` into the city branch.** Suggested plan [A] — agree it with Marvin and Hampus first, and leave the git commands to Marvin:
   - New files from functionality (ConditionSession, MazeTimer, SessionReplay, MazeCollectible, GazeDebugMarker, `Replay.unity`) can be taken as they are.
   - `MazeCityGenerator.cs`: keep this branch's version and **port** functionality's additions:
     - collectibles and their placement;
     - optimal route;
     - `Generate(int newSeed)` and `generateOnAwake`;
     - `MazeStats`, Find Matched Seeds and Print Tile Map;
     - the locked goal material.

     Collectible positions must use this branch's tile positions (`TilePos`, `xs`/`zs` axes), which are different from the old fixed tile size.
   - **Seeds and maps:** decide whether `ConditionSession` picks `map` numbers, or whether `Generate(int)` disables `ApplyStudyMap`. Otherwise `ApplyStudyMap` silently replaces the seeds (§10, item 6). `SessionReplay` must rebuild with the same map settings, so log `map` in `_session.txt`.
   - "Find Matched Seeds" generated mazes quickly with the old generator. With the full realistic city (decor, facades), a layout-only path may be needed [A].
   - `StudyLogger.cs`: take functionality's version, then re-add this branch's 13 session-info lines.
   - `DesktopTestController.cs`: combine functionality's `Mode`/headset detection with this branch's slow walk, crouch, zoom and no-clip.
   - Scenes: functionality moved `MazeStudy.unity` to `Assets/Scenes/` and added ConditionSession, MazeTimer and GazeDebugMarker. This branch has `MazeStudy_Map1..4.unity` in `Assets/`. Decide the final scene set and wire the components.
   - Layers: move `GazeDebugMarker.debugLayer` (or the TopDownView marker) off 31, and name the layers used.
   - Fix Build Settings on the merged result.
2. **Eye tracking:** confirm the headset model and enable Eye Gaze Interaction [V/?]. Test with GazeDebugMarker.
3. **Decide the maps:** A/B pairs out of the 4 fixed maps, or new seeds [?]. Then **freeze the generation code** for data collection and record the final seeds and settings in the repo [A].
4. **Build readiness:** a runtime source for the decor models (fill the Inspector lists, or move them into a ScriptableObject or Resources — mind "no new texture files"); a runtime glass solution instead of the Editor-only split; Build Settings; a test build on the target hardware; a frame-rate budget (72/90 Hz) [A].
5. **Participant settings:** untick Allow Debug Controls [U]; agree the walk speed (desktop 5 vs VR 2.5 m/s) [P].

### P2 - content and visuals (open items from the conversations)
- Street lamps: check whether they are wanted and source a realistic Swedish model; the prefab slot exists [P].
- "tuere" replacement door: Marvin supplies the model, then add it to `MazeDecorDefaults.Doors` [P].
- Lane markings: only with Marvin's go-ahead [P].
- Sidewalk paver texture map [P].
- Overall maze scale, agreed with Hampus [P].
- The cream-wall arc artefact (§10, item 10) [P].
- Quest/Android performance and look, if Quest standalone is the target [?].

### P3 - clean-up
- Stale comments (§10, item 13); dead door-pack code; `zz_tmp_sheet.jpg` and `PropTextureMap.txt` — **ask before deleting**; bundle ids; layer names; the `refs/agents` refs and the old stash [V].

---

## 17. Git branches and relevant commit history

Remote: `origin` = `https://github.com/hampussjovald/VRMazeDataParadigm.git` [V].

| Branch | Tip | Date (CET) | Author | Notes |
|---|---|---|---|---|
| **`Marvin-city-edit`** (checked out; same as `origin/Marvin-city-edit`) | `0c33bdd` "city looking good" | 2026-12-16 05:55 | Mawwex | Parent `e3af2da` "push" (2026-12-14 21:23), then `main` |
| `origin/functionality` (remote only) | `7d5ae36` "added everything for functionality (replay last added)" | 2026-12-16 | hampussjovald | Branches from `main` `314705b`. Study logic (§5). |
| `main` (= `origin/main`, `origin/HEAD`) | `314705b` "pruned assets added" | 2026-12-13 22:45 | Mawwex | Merge base of the two branches above |
| `marvin-airport-+-materials` (= origin) | `f2a30e4` "test" | 2026-12-08 | Mawwex | Parent `2873806` "materials and airport pushed". **Not merged anywhere**; probably superseded by `main`'s "pruned assets added" [A]. |
| (shared root) | `0a61348` "Second commit" ← `6e29932` "initial push" ← `e37780e` "Initial check-in" | 2026-12-06 | hampussjovald | |

Other refs [V]:
- A GitHub Desktop stash on `marvin-airport-+-materials` (`stash@{0}`, 2026-12-13).
- `refs/agents/c450baa5-…/checkpoints/turn/0` and `turn/1`: checkpoint commits on 2026-12-14 from an "Agent host session" (another AI tool). They can be ignored.

What `Marvin-city-edit` added over `main` [V]: all the `MazeCity*` partial files except the generator (which was heavily changed) and `MazeCityWalls.cs` (never committed), CityContainment, TopDownView, ShowcaseFlyCam, the 5 Editor tools, the Materials (Decor, Facades, FacadeDetails, Roofs, TextureSets), the Prefabs, the Map1-4 scenes, the showcase scenes, and changes to StudyLogger (+13), DesktopTestController, the URP assets and XRI sample prefabs. Size of `MazeCityGenerator.cs` on each branch: 486 lines on `main`, 877 on `functionality`, 1538 on `Marvin-city-edit` (unchanged since the last commit) [V].

**Files changed on both branches since `main`** [V]: `Assets/Scripts/DesktopTestController.cs`, `Assets/Scripts/MazeCityGenerator.cs`, `Assets/Scripts/StudyLogger.cs`, plus `Assets/MazeStudy.unity`, which `functionality` renamed to `Assets/Scenes/MazeStudy.unity` and changed while this branch changed it in place (a rename/modify conflict).

**Uncommitted working tree on `Marvin-city-edit`** (`git status`, 25 entries) [V]:
- Modified scripts: `MazeCityBuildings.cs`, `MazeCityDecor.cs`, `MazeCityFacadePlan.cs`, `MazeCityFacadeRoof.cs`, `MazeCityFacades.cs`, `MazeCityLook.cs`.
- **Untracked:** `Assets/Scripts/MazeCityWalls.cs`, `Assets/Scripts/MazeCityWalls.cs.meta`.
- Modified materials: `Decor/DecorGlass.mat`, `FacadeDetails/Detail_AwningGreen/Navy/Red.mat`, `Detail_TrimCream.mat`, all 7 `Facades/*.mat`.
- Modified URP assets: `Quality URP Config.asset` (shadow distance 150 → 260, cascade splits, soft shadow quality 2 → 3), `Standalone Preset.asset` (SSAO).
- Modified scene: `Assets/Scenes/MaterialShowcase.unity` (huge).
- Modified ProjectSettings: `QualitySettings.asset`, `UnityConnectSettings.asset` (§10, item 7).

Line endings: `*.cs` is marked `text` in `.gitattributes`, so git stores LF and shows "CRLF will be replaced by LF" warnings for the CRLF files; that is expected [V].

---

## 18. Hidden dependencies and fragile systems

1. **`MazeDecorDefaults` names ↔ files** [V]. Each entry is the FBX file name without `.fbx`, in `Assets/Pruned Assets/Usable props`, with a material of the same name in `Assets/Materials/Decor`. Renaming or moving a model makes it silently disappear from the city; when none is found, only a warning is logged.
2. **Read/Write on the models** [V]. `isReadable: 1` in the `.fbx.meta` files; measuring the models (front side, frame, leaf plane) reads `mesh.vertices`. `MazeDecorSetup` sets it; re-importing with other settings breaks measuring.
3. **`MazeDecorSetup` runs by itself** after every compile and project open [V], creating any missing decor materials. Deleting a decor material makes it reappear with default settings.
4. **Decor ↔ facades ↔ wall holes** [V]. The facade details and the wall openings are made inside `BuildDecor`; `decorEnabled = false` (or no models) also removes all facade details and leaves the walls without holes.
5. **The quality level name "Ultra"** [V] and the pairing Ultra → `Quality URP Config` → `Standalone Preset` (the only renderer with SSAO). Renaming the level or the assets silently changes the look on PC.
6. **`DecorGlass.mat` keywords** [V] — Unity strips `_EMISSION` (§10, item 5). Anything that relies on it is fragile.
7. **`Camera.main`** [V] is used by decor culling and TopDownView. The XR rig's camera is tagged `MainCamera` in the prefab; a second camera with that tag (or none) changes behaviour.
8. **Layers 2, 30, 31** [V] are used without names (§6.5).
9. **`ApplyStudyMap()` overrides the Inspector** for width, depth, seed, irregularShape, windiness, loopChance and maxStraight whenever `map >= 1` [V]. Setting `map = 0` gives the Inspector values back.
10. **Code defaults vs serialized values** [V/A]. The scenes contain only an old subset of fields (§7.3); once a scene is saved in Unity, the current values are frozen into it.
11. **Material references in the scene YAML** were edited by hand [P]. They depend on the `.meta` GUIDs (§7.3). Moving materials inside Unity keeps GUIDs; deleting and re-creating them breaks the links.
12. **The sky** comes from the airport pack (`Pruned Assets/Airport Props mm/Sky/Sky.mat`) [V]. Removing that pack removes the sky.
13. **`Materials/TextureSets`** were created by `TextureShowcaseBuilder` [V]. Whether re-running it overwrites existing materials was not checked [?].
14. **Tools > Apply City Look** overwrites road, sidewalk, `tileSize` and `sidewalkInset` on the open scene [V].
15. **XRI sample prefabs** in `Assets/Samples` were modified [V]; re-importing the samples overwrites them.
16. **Static batching** combines the buildings at Play start [V]; code that changes building meshes later will not work on batched objects [A].
17. **Random streams** define the 4 maps (§6.1) [V/A].
18. **Encoding** [P]: keep `.cs` files ASCII-only (write non-ASCII characters in strings as escapes, e.g. `\u00e4` for the Swedish a-umlaut) and keep each file's line endings. Most `.cs` files are CRLF; `ShowcaseFlyCam.cs`, `ApplyCityLook.cs`, `MaterialRepair.cs`, `MaterialShowcaseBuilder.cs` and `TextureShowcaseBuilder.cs` are LF [V]. Unity YAML is LF.
19. **Git LFS** is required for the binaries (§3) [V].
20. **Data files**: `ConditionSession` (functionality) reads `summary.csv` for the personal time limit [V]; renaming its columns breaks that.
21. **Desktop mode** disables the rig's locomotion components and the camera's TrackedPoseDriver when no headset is running [V]; with a headset it switches itself off.
22. **`TopDownView`** compiles only for the Editor and Development builds (`#if UNITY_EDITOR || DEVELOPMENT_BUILD`) [V].
23. **Gaze hits depend on the generated colliders** [V]: buildings keep plain box colliders (also with wall holes); the goal is a trigger; barrier and boundary are on Ignore Raycast.
24. **Saving after an Edit-mode "Generate"** writes the whole generated city into the scene file [A]; it is rebuilt in `Awake` anyway, so don't save a scene with a generated `MazeCity` child.

---

## 19. Instructions for testing the game

### 19.1 Setup
1. Unity Hub → open the project with **6000.6.11f1** [V]. The repo needs git-lfs content (the FBX and texture files) [V].
2. The first import of about 5 GB of assets takes a long time [A]. After compiling, `MazeDecorSetup` runs by itself [V].
3. The Console should show no red errors before going further.

### 19.2 Desktop smoke test (no headset)
1. Open `Assets/MazeStudy_Map1.unity` and press Play.
2. Console: `DesktopTestController: no headset found, using keyboard + mouse.` and the `[MazeCity]` lines in Appendix A [V strings].
3. Controls (§5): click the Game view to capture the mouse; WASD/arrows; Esc frees the cursor; Shift, C/Ctrl, right mouse/Z and N as test aids.
4. Map: in the Game window pick **Display 2** (or add a second Game tab) to see the top-down map with the player marker [V].
5. Repeat for Map2-Map4. Write down each "shortest route X m" — there is no recorded baseline yet [?], so these values become the baseline.

### 19.3 Visual checklist for the untested rounds
- **r5** corners and crossings: no thin, windowless wall slivers between houses.
- **r5** windows: dark navy, not black, no interiors (see §10, item 5); window and door sizes look right for the storeys (windows about 1.8 m, entrance doors about 2.6 m); nothing overlaps a cornice or the next storey.
- **r5** light: shade clearly darker than sun but not murky; ask Marvin whether the "contrast" now matches what he meant.
- **r6** ambient occlusion: no static black blotches or bands under ledges and stone blocks; only soft darkening in corners.
- **r6** performance: frame rate (Game view → Stats) noticeably better than before; window and door models switch off beyond about 35 m while the facade details stay; the holes show navy (windows) or dark wood (doors) panels from far away.
- Console line `[MazeCity] decor: ... (scaled to fit: windows about X m high, entrance doors about Y m, the portals taller)`.

### 19.4 Logging test
1. In Play mode, with the Game view focused, press **Enter** to start a trial; walk; press **Backspace** to stop (or reach the goal) [V].
2. Files: `Application.persistentDataPath/MazeStudyData/`. On Windows that is normally `%USERPROFILE%\AppData\LocalLow\DefaultCompany\VRMazeDataParadigm\MazeStudyData` [A: Unity's usual pattern].
3. Check `_samples.csv`: `gaze_source` is `head` until eye tracking is enabled; `hit_category` should vary between Building, Road, Sidewalk and so on.

### 19.5 VR test
- With an OpenXR runtime active and a headset connected (PC VR), `DesktopTestController` switches itself off [V]. Which runtime and headset are used was not recorded [?].
- After enabling Eye Gaze Interaction, use GazeDebugMarker (after the merge) or `eye_valid` in the samples to confirm eye data [V/A].

### 19.6 Edit mode
- Select **Maze** → component menu → **Generate** builds the city without the look and without culling [V]. **Don't save the scene afterwards** (§18, item 24).

### 19.7 Build test
- Not meaningful yet: decor lists, glass split and Build Settings first (§16, P1-4) [V].

### 19.8 No static tooling in the repo
- The previous agent's Python checks are not available. The Unity compiler and the Console are the reference [P].

---

## 20. Things that must not be changed or broken

1. **The 4 study maps**: `mapSeeds` and the `ApplyStudyMap` values — not without Marvin's (and Hampus's) agreement, and not at all once data collection has started [U/A]. The same goes for generation code that changes the layout.
2. **The maze character** [U]: square, dense, about 90 % maze, road-to-building 3:2-1:1, loops, no long dead-end arms, no long straight streets.
3. **Collider-free decor with off switches** [U]: `decorEnabled`, `facadeDetailsEnabled`, `dormersEnabled`, the `bayWindowAmount`/`balconyAmount`/`shopfrontAmount` sliders, `wallRecesses`, `lookEnabled`.
4. **`alleyMood` stays off, and no alley props** [U].
5. **Never remove or disable an existing feature as a side effect** [U/P] (§11).
6. **Marvin's process rules** (§13): his branch only; no commits or pushes; no deleting without asking; no `Library/`/`ProjectSettings/` changes; no new texture files; prefabs with him.
7. **The data formats** [V]: CSV column names and file names of `StudyLogger` (analysis and `ConditionSession` depend on them) and the `GazeTarget`/`AOICategory` tagging.
8. **Coding conventions** [P]: ASCII-only C#, existing line endings, `MazeDecorDefaults` in sync with the files.
9. **The "Ultra" quality level name and the SSAO renderer pairing** [V] (§18, item 5).
10. **The look stays Play-mode-only** [V]: nothing should write scene or project files at runtime.
11. **None of the rejected features may come back** (§14) [U].
12. **Hampus's branch**: no force-push or history rewriting on shared branches; coordinate the merge with both [A].
13. **No Batman IP; no low-poly or cartoonish assets** [P/U].

---

## Appendix A - Console lines to expect

Format strings from the code [V]; numbers vary by map.

```
[MazeCity] buildings: N (X walls between buildings moved to meet a crossing row, Y hidden pieces joined to their neighbour)
[MazeCity] roofs: ... gable, ... hip, ... mono-pitch, ...
[MazeCity] decor: W windows and D doors on B buildings (scaled to fit: windows about X m high, entrance doors about Y m, the portals taller)
[MazeCity] facades: B buildings, T triangles, ... bay windows, ...
[MazeCity] walls: N windows and doors set into the walls of B buildings
[MazeCity] map 1, seed 4013, 12x12: shortest route X m
[MazeCity] look: <daylight>, quality Ultra, ACES tone mapping, post processing switched on for N camera(s)
[MazeCity] daylight: <state>, N reflection probe(s)
```
Warnings and errors to look for:
```
[MazeCity] decor: no window or door models found. In the Editor they come from Assets/Pruned Assets/Usable props; for a build fill in Decor Windows and Decor Doors.
[MazeCity] decor of building N failed: <exception>
[MazeCity] decor failed on N buildings (the first errors are above)
[MazeCity] daylight: the light from the sky had been changed (floor ...)      (logged once; the keep-alive loop corrected it)
```

## Appendix B - Script fingerprints at handoff

md5 of the files as they are on Marvin's PC at the time of writing [V]. If a file differs, someone changed it after this handoff.

```
d226dcde12468d93fb1d57561d48c9b3  Assets/Scripts/CityContainment.cs
b9d2467a4c81515e6a91d1e358484835  Assets/Scripts/DesktopTestController.cs
4de8e71a0186778e95179dc907d8df3c  Assets/Scripts/GazeTarget.cs
fa8f8443eae2626cb525238b6cd27c30  Assets/Scripts/MazeCityAlleys.cs
415b68a6802aff521b371617dbc145ac  Assets/Scripts/MazeCityBuildings.cs
17e50ed08ce10197ae594265dedf82f9  Assets/Scripts/MazeCityDecor.cs
a2875d285a974bcc97b8b9c041a950d3  Assets/Scripts/MazeCityFacadePlan.cs
7098382d66d3b273238f8355097fbd8c  Assets/Scripts/MazeCityFacadeRoof.cs
eb1f89e00e91f0e8705464f8085372f8  Assets/Scripts/MazeCityFacades.cs
99b8ba90425215750e1322002b8a4e45  Assets/Scripts/MazeCityGenerator.cs
7160d8aa0082f40b6252b202cb294a7d  Assets/Scripts/MazeCityLook.cs
3729bacdaa0a101224a2a5dd1e6fb513  Assets/Scripts/MazeCityRoofs.cs
73a94b513dae44a25f3aa43a00c21581  Assets/Scripts/MazeCityWalls.cs
267f4c5db7f1fd781e371d7ce5c0a2a9  Assets/Scripts/MazeGoal.cs
75f3e6e4e66dcf5309fa001e56419c7f  Assets/Scripts/ShowcaseFlyCam.cs
994f3c2239d418781f0de3846004e17b  Assets/Scripts/StudyLogger.cs
d087212358b42bed9142586a6add3e31  Assets/Scripts/TopDownView.cs
d14f54d4ed64e8addd7a3cc4bc870ac4  Assets/Editor/ApplyCityLook.cs
5f39b3904d62e7cf026a492fbaf29063  Assets/Editor/MaterialRepair.cs
d3fd49f4fa443ffc9435ccc1a280d0b5  Assets/Editor/MaterialShowcaseBuilder.cs
81cf51cb20882eb15ca973933cdf4a27  Assets/Editor/MazeDecorSetup.cs
cf846ee876cca91365ef091e62cd7ce1  Assets/Editor/TextureShowcaseBuilder.cs
557cdf15c4edabca038aeca247e363a6  Assets/Materials/Decor/DecorGlass.mat
e818cb0f046daa8d18bb12f0e270e1b4  Assets/Settings/Project Configuration/Standalone Preset.asset
da5436b396e33fb6a7d161aa6145519a  Assets/Settings/Project Configuration/Quality URP Config.asset
f49a6d45de7fdc2f07ce19a1abc2dd27  Assets/Settings/Project Configuration/Performance URP Config.asset
df149249ffb5f0b7e9b64df74a153c4a  Assets/MazeStudy_Map1.unity
```

## Appendix C - Terms used in the code

| Term | Meaning |
|---|---|
| crossing / node | A street crossing on the `width × depth` grid (12 × 12 on the study maps) |
| cell / tile | One element of the `(2·width+1) × (2·depth+1)` grid: a crossing, a street piece or a block |
| ring | The building footprint outside the courtyards (all of it when there are no courtyards), split into rectangles by `RingRects` [V, code comments] |
| lot | One building along a row; its party walls with the neighbours are the "cuts" |
| gata / gränd | Street / alley (the narrowest street class) |
| erker | Bay window |
| kantsten | Kerbstone |
| portal | A large entrance door with a stone surround |
| shell | A building's wall mesh (with holes) from `MazeCityWalls.cs` |
| stand-in | The flat glass or dark panel shown where a window/door model is culled or absent |
| r5, r6 | The previous agent's last two delivery rounds on 16 Dec (§15) |
