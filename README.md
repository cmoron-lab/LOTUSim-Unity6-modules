# LOTUSim-Unity6-modules

Unity 6.3 LTS restart of [LOTUSim-Unity-modules](https://github.com/naval-group/LOTUSim-Unity-modules), curated.

This project renders a LOTUSim sailing regatta: gz co-sim publishes vessel poses over
ROS-TCP, Unity is a pure renderer (no physics). This repo is a clean port of that
renderer onto Unity 6000.3.21f1 / HDRP 17, ported from `LOTUSim-Unity-modules` at commit
`47b2b35` (branch `perf/render-options`).

## Why a restart instead of an in-place upgrade

The source project carries Photon/PUN, XR Interaction Toolkit, and several defense-demo
scenes/vehicles that the regatta renderer never uses. Upgrading that whole tree to
Unity 6 in place would mean migrating cruft nobody needs. This repo starts from the
regatta-only slice and lets Unity 6 do the one migration that matters.

## What was ported

- `ProjectSettings/` — all asset files except `ProjectVersion.txt` (rewritten for 6000.3.21f1)
  and `PackageManagerSettings.asset` (was locally dirty in the source working tree, skipped).
- `Assets/Scenes/Regatta/Regatta.unity` — the regatta scene.
- `Assets/Scripts/lotusim_interface/`, `Assets/Scripts/Regatta/`, `Assets/Scripts/camera/` — whole dirs.
- `Assets/Tests/` — EditMode tests for the render budget, wake assets/math,
  and sail visuals.
- `Assets/models/focus_v2/` and `Assets/models/regatta_buoy/` — the two vehicles the
  regatta scenario actually uses (FBX + materials + prefab).
- `Assets/Settings/` — HDRP quality assets (Balanced/Performant/High Fidelity) and the
  sky & fog volume profile.
- `Assets/AddressableAssetsData/` — Addressables config (no build cache present, so
  copied whole; it's 148K).
- `Assets/Editor/BuildRegatta.cs` — **working-tree version**, not HEAD: it has the
  Addressables content-build step (`AddressableAssetSettings.BuildPlayerContent`) that
  HEAD is missing.
- `Assets/RosMessages/Lotusim/` — **added beyond the original copy list.** The ported
  `lotusim_interface` scripts do `using RosMessageTypes.Lotusim;` — without this folder
  the project does not compile. The other message sets that live in
  `Assets/RosMessages/` upstream (`Geographic`, `UniqueIdentifier`, `ExampleRos2Interface`)
  are not referenced by any ported script and were left out.  `RosMessageTypes.Std`,
  `.Sensor`, `.Geometry`, `.BuiltinInterfaces` (also used by the ported scripts) ship
  inside the `com.unity.robotics.ros-tcp-connector` package itself
  (`Runtime/Messages/{Std,Sensor,Geometry}`) — nothing to copy for those.

## What was deliberately dropped

Photon/PUN (all `Photon*` assemblies and `Assets/Photon`), XR Interaction Toolkit and
`Assets/XR`/`Assets/XRI`, every defense-demo scene and vehicle model (`Launcher.unity`,
`Assets/Scenes/Defense/`, and everything under `Assets/models/` except `focus_v2` and
`regatta_buoy`: `Landscape`, `MINE`, `Seabed`, `Simple Warships`, `USV`, `auv`,
`bluerov2_heavy`, `boat`, `desistek`, `eca_a9`, `generic`, `lrauv`, `rexrov2`, `wamv`,
`wind_turbine`), `Submodules/` (see ROS-TCP-Connector note below), `Media/`,
`PythonScripts/`, `Assets/LowPolySoldiers_demo`, `Assets/CityPeople`,
`Assets/Realistic Drone`, `Assets/HandPoses`, `Assets/IslandTools`, `Assets/Minimap`,
`Assets/AdditionnalShips`, `Assets/sea_states`.

## Settings carry-over

`ProjectSettings/`, the HDRP quality/volume assets, and the Regatta scene were copied
byte-for-byte from the proven 2023.1/HDRP15 project rather than hand-rebuilt in a fresh
Unity 6 project. Rationale: these are battle-tested (linear color space, HDRP graphics
resources, quality tiers, macOS Retina support) — Unity 6 migrates the serialized format
on first open, which gives an identical result to a hand rebuild for a fraction of the
time and stays diffable against the source project if anything looks wrong.

One inert leftover: `Assets/Settings/UniversalRenderPipelineGlobalSettings.asset` came
along because it lives inside `Assets/Settings/` (copied whole per the port list). HDRP
is the only render pipeline in this project's package manifest, so this asset resolves
to nothing on load — harmless, safe to delete once confirmed unused, kept only because
splitting `Assets/Settings/` felt like more surgery than the risk warranted.

## ROS-TCP-Connector

The source manifest references `com.unity.robotics.ros-tcp-connector` (and
`.visualizations`) via a **git URL**, not a local path into `Submodules/`:

```
"com.unity.robotics.ros-tcp-connector": "https://github.com/Unity-Technologies/ROS-TCP-Connector.git?path=/com.unity.robotics.ros-tcp-connector"
```

`Submodules/` in the source repo holds `ROS-TCP-Endpoint` (the ROS-side counterpart, not
a Unity package) and `custom-hdrp` (unrelated, HDRP source fork) — neither is a local
package the manifest points at. This repo reuses the same git URL directly; no embedded
package and no `Submodules/` directory. `com.unity.robotics.visualizations` was dropped:
no ported script references `Unity.Robotics.Visualizations`/`MessageVisualizers`.

## Packages/manifest.json

Built from two things: what the source manifest listed for a dependency actually
`using`d by a ported script, and what `6000.3.21f1` ships or resolves on its own.

| Package | Version | Why |
|---|---|---|
| `com.unity.render-pipelines.high-definition` | 17.3.0 | confirmed bundled with 6000.3.21f1 (`BuiltInPackages/`) |
| `com.unity.test-framework` | 1.6.0 | confirmed bundled with 6000.3.21f1 |
| `com.unity.cinemachine` | 2.10.3 | `using Cinemachine;` in `RegattaCameraRig.cs`. **Pinned to 2.x deliberately** — Cinemachine 3.x renamed the namespace to `Unity.Cinemachine` and would break this script; migrate deliberately later, not as a side effect of `latest`. |
| `com.unity.nuget.newtonsoft-json` | 3.2.1 | `using Newtonsoft.Json` in `TCPIPInterfaceTypes.cs` etc. |
| `com.unity.inputsystem` | 1.14.0 | `using UnityEngine.InputSystem` in camera scripts |
| `com.unity.textmeshpro` | 3.0.6 | `using TMPro` in `RegattaHud.cs` |
| `com.unity.ext.nunit` | 2.0.3 | pairs with `test-framework` for `NUnit.Framework` in `Assets/Tests` |
| `com.unity.addressables` | 2.3.1 | used by `BuildRegatta.cs` and the boat's runtime spawn path; resolved locally by Unity 6000.3.21f1 |
| `com.unity.ai.assistant` | 2.17.0-pre.1 | editor-only package providing the `unityMCP` server used during development |
| `com.unity.robotics.ros-tcp-connector` | git URL | see above |

Everything else in the source manifest (Photon, XR, Ultraleap, terrain-tools, recorder,
visualscripting, timeline, `com.unity.render-pipelines.universal`,
`com.unity.render-pipelines.core`, `com.unity.shadergraph`, `com.unity.collab-proxy`,
IDE packages, `com.unity.modules.*`) was left **out**. Built-in `com.unity.modules.*`
entries don't need to be listed explicitly — Unity 6's default project template
manifest lists none either, and the engine resolves them on its own.
`render-pipelines.core`/`shadergraph` are transitive dependencies of HDRP and will be
pulled in automatically. Add anything back if the Unity 6 import complains.

## Known risks

- **HDRP 15 → 17 field migration.** `WaterSurface` and other HDRP component fields
  changed between 15.0.7 (source) and 17.3.0 (this repo). Unity migrates serialized
  data on first open, but the water rendering on the Regatta scene needs a visual
  check after that migration, not just "no console errors."
- **ros-tcp-connector on Unity 6.** The package is pinned by git commit
  (`c27f00c6cf` per the source lockfile) built against 2023.1; Unity 6 compatibility
  is unverified. Watch the Package Manager resolve step and the first domain reload
  for compile errors in `Unity.Robotics.ROSTCPConnector`.
- **Legacy `Input.*` calls.** The camera scripts (`CameraManager.cs`,
  `FreeFlyCamera.cs`, `CameraModeSwitcher.cs`, etc.) and `Regatta/ManualHelm.cs`,
  `Regatta/RegattaCameraRig.cs`, `Regatta/RenderBudget.cs` call `UnityEngine.Input`
  directly. The carried-over `ProjectSettings.asset` has `activeInputHandler: 2`
  ("Both"), which keeps the legacy Input Manager active alongside the new Input System
  package — confirmed by inspection, not just assumed, but verify Unity 6 still
  honors that setting the same way on first open.
- **Addressables version pin is a guess** (see manifest table above) — expect Package
  Manager to want a newer 2.x; let it resolve and repin.
- **`.gitattributes` bug fixed during the port.** The source repo's `.gitattributes`
  used curly quotes (`"*.dae"` instead of `*.dae`) around its LFS patterns, which
  gitattributes does not treat as quoting — those two rules never actually matched
  anything upstream. It also had no generic `*.fbx` rule, only a one-off path for a
  defense-demo FBX this repo doesn't carry. This repo's `.gitattributes` fixes the
  quoting and adds a generic `*.fbx` rule so `focus_v2.fbx` and `regatta_buoy.fbx`
  are actually tracked through LFS.

## First-open checklist

1. Open with Unity Hub → `6000.3.21f1`, this project folder.
2. Let the editor finish importing and migrating serialized assets (HDRP 15→17,
   scene format). This takes a while on first open — don't interrupt it.
3. Window → General → Test Runner → EditMode → Run All. Expect all tests green,
   including `WakeAssetTests`, `RenderBudgetTests`, and `WakeMathTests`.
4. Open `Assets/Scenes/Regatta/Regatta.unity`, enter Play mode, confirm the water
   surface renders (this is the HDRP 15→17 risk above — check visually, not just
   for console errors).
5. If the Console shows missing-package compile errors, check the manifest table
   above first — most likely candidates are `com.unity.addressables` needing a
   version bump, or a transitive HDRP dependency Unity 6 didn't pull in automatically.

## Wake development and verification

`NativeFoamWakeController` is the only wake implementation. One subtle bow
stamp and one stronger stern stamp inject foam into HDRP's persistent
world-space buffer, so the trail records manoeuvres and fades in the water. It
deliberately carries no analytical deformation: the physically centimetre-scale
waves at regatta speed became geometric when amplified for readability. The
global foam-texture scroll is disabled because it cannot retain the heading of
each emitted trail segment. The single foam shader is serialized on the prefab
so player builds cannot strip it. The controller owns the 14 m decal region
anchor; multiple boats would still need an explicit shared-region design.
The stern gain intentionally reaches full injection around `0.27 m/s`, keeping
the trail readable across the measured `0.28-0.52 m/s` scenario range.

The sail blend shapes keep the visually accepted `1.3` fill gain, now bounded
to a maximum weight of `130`. This preserves the current silhouette while
preventing accidental unbounded extrapolation. Ripple remains an animated
static spatial profile; a travelling luff wave is deliberately deferred.

Use `LOTUSim/Build Wake Test Scene` to regenerate `Assets/Scenes/WakeTest.unity`.
The scene is ROS-free and drives the boat through a straight run and S-turns. Keep
the Unity editor focused during Play: an unfocused editor throttles this project and
can stop the scene from advancing. `LOTUSim/Game View Scale 0.5x` reduces Retina HDRP
cost; `LOTUSim/Script Changes While Playing = Stop And Recompile` avoids zombie Play
sessions after script edits.

For live integration, start the sibling project with:

```sh
cd ../LOTUSim-regatta
UNITY=1 ./scripts/run_regatta.sh 3600 hold
```

For headless EditMode verification, do not combine `-runTests` with `-quit` on this
Unity version:

```sh
/Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode \
  -testResults /tmp/lotusim-unity6-editmode.xml \
  -logFile /tmp/lotusim-unity6-editmode.log
```
