# Readable V Wake Implementation Plan

> Superseded by the
> [foam-only wake design](../specs/2026-08-01-foam-only-wake-design.md).
> Retained as a historical record.

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a clearly readable pair of diverging hull-wave crests to `focus_v2` and reduce its saturated foam wake.

**Architecture:** Reuse the two existing moving Kelvin-arm `WaterDecal` stamps and the existing deformation-capable material. Add only one physical calibration value for crest depth; keep foam calibration serialized on the prefab.

**Tech Stack:** Unity 6000.3.21f1, C#, HDRP 17 `WaterDecal`, NUnit EditMode tests.

## Global Constraints

- `NativeFoamWakeController` remains the only wake implementation.
- Do not add a shader, material asset, dependency, decal pool, or new runtime component.
- Wave crest depth is 0.25 m at full strength.
- The shared wave/foam crest footprint is `0.45 × 1 m`.
- Foam calibration is `maxDimmer = 2.5`, `sternFoamDimmer = 1.5`, `bowFoamDimmer = 1.2`, and `foamPersistence = 0.15`; the applied HDRP dimmer is clamped to `[0,1]`.
- Unity must remain focused during visual PlayMode verification.

---

### Task 1: Diverging Crest Deformation and Foam Calibration

**Files:**
- Modify: `Assets/Tests/Editor/WakeAssetTests.cs`
- Modify: `Assets/Tests/Editor/WakeMathTests.cs`
- Modify: `Assets/Scripts/Regatta/WakeMath/WakeMath.cs`
- Modify: `Assets/Scripts/Regatta/NativeFoamWakeController.cs`
- Modify: `Assets/models/focus_v2/focus_v2.prefab`
- Modify: `README.md`

**Interfaces:**
- Consumes: the existing `foamStampShader`, `_deformMaterial`, port/starboard `WaterDecal` stamps, speed-based `_crestStrength`, and lifetime `fade`.
- Produces: serialized `public float crestWaveDepth = 0.25f`; port/starboard deformation amplitude driven by `crestWaveDepth * _crestStrength * fade`.

- [x] **Step 1: Write the failing prefab calibration test**

Add this test to `WakeAssetTests` and extract the existing component lookup into a private helper used by both prefab tests:

```csharp
[Test]
public void FocusV2UsesReadableSailboatWakeCalibration()
{
    var controller = ControllerOnFocusV2();
    var serialized = new SerializedObject(controller);

    Assert.AreEqual(new Vector2(0.45f, 1f),
        serialized.FindProperty("wakeBrushSize").vector2Value);
    Assert.AreEqual(0.25f,
        serialized.FindProperty("crestWaveDepth").floatValue, 1e-4f);
    Assert.AreEqual(2.5f,
        serialized.FindProperty("maxDimmer").floatValue, 1e-4f);
    Assert.AreEqual(1.5f,
        serialized.FindProperty("sternFoamDimmer").floatValue, 1e-4f);
    Assert.AreEqual(1.2f,
        serialized.FindProperty("bowFoamDimmer").floatValue, 1e-4f);
    Assert.AreEqual(0.15f,
        serialized.FindProperty("foamPersistence").floatValue, 1e-4f);
}
```

The helper returns the `NativeFoamWakeController` `MonoBehaviour` from
`Assets/models/focus_v2/focus_v2.prefab` and asserts that both prefab and
component exist.

- [x] **Step 2: Run the targeted test and verify RED**

Run:

```sh
/Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode \
  -testFilter WakeAssetTests.FocusV2UsesReadableSailboatWakeCalibration \
  -testResults /tmp/lotusim-wake-red.xml \
  -logFile /tmp/lotusim-wake-red.log
```

Expected: the test fails because `crestWaveDepth` is absent and the prefab
still contains the stronger foam values.

- [x] **Step 3: Implement the minimum crest deformation**

In `NativeFoamWakeController`:

1. Add `public float crestWaveDepth = 0.25f;` beside `wakeBrushSize` and reject negative values in `Start()` calibration.
2. Construct `FoamPort` and `FoamStarboard` with `_deformMaterial` instead of `_foamMaterial`.
3. In `UpdateCrest()`, reuse `tan(wakeAngle)` to orient each stamp along its own V branch:

```csharp
float tangent = Mathf.Tan(wakeAngle * Mathf.Deg2Rad);
Vector3 side = _crestRight * distance * tangent;
Quaternion portRotation = Quaternion.LookRotation(
    (_crestForward + _crestRight * tangent).normalized, Vector3.up);
Quaternion starboardRotation = Quaternion.LookRotation(
    (_crestForward - _crestRight * tangent).normalized, Vector3.up);
```

4. After computing `fade`, set both amplitudes:

```csharp
float amplitude = crestWaveDepth * _crestStrength * fade;
_portFoam.amplitude = amplitude;
_starboardFoam.amplitude = amplitude;
```

5. In `StopCrest()`, reset both amplitudes to zero alongside their foam dimmers.

Add the shared HDRP boundary to `WakeMath` and use it for crest, stern, and bow
foam assignments:

```csharp
public static float FoamDimmer(float calibration, float strength)
{
    return Mathf.Clamp01(calibration * strength);
}
```

In the prefab, serialize `crestWaveDepth: 0.25` and replace the four foam
calibration values with the exact values from Global Constraints.

Update the README wake summary to say that the controller stamps foam plus bow
and wake-crest deformation.

- [x] **Step 4: Run the targeted test and verify GREEN**

Repeat the Step 2 command with result and log paths ending in `-green`.
Expected: one test executed, zero failures.

- [x] **Step 5: Run the complete EditMode suite**

Run:

```sh
/Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode \
  -testResults /tmp/lotusim-unity6-editmode.xml \
  -logFile /tmp/lotusim-unity6-editmode.log
```

Expected: all EditMode tests pass with no C# compilation error.

- [x] **Step 6: Verify the focused scene visually**

Open `Assets/Scenes/WakeTest.unity`, keep Unity in the foreground, enter Play
mode for at least 45 seconds, and capture the Game view. Confirm:

- two visibly diverging animated crests form a readable V;
- the foam remains visible but is lighter and shorter-lived than before;
- the Console has no new exception or wake-related runtime error.

- [x] **Step 7: Commit the implementation**

```sh
git add Assets/Tests/Editor/WakeAssetTests.cs \
  Assets/Tests/Editor/WakeMathTests.cs \
  Assets/Scripts/Regatta/WakeMath/WakeMath.cs \
  Assets/Scripts/Regatta/NativeFoamWakeController.cs \
  Assets/models/focus_v2/focus_v2.prefab \
  README.md \
  docs/superpowers/plans/2026-08-01-readable-v-wake.md
git commit -m "feat(wake): reveal the hull wave without motorboat foam"
```
