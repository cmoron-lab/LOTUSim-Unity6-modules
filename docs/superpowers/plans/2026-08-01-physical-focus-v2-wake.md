# Physically Grounded Focus V2 Wake Implementation Plan

> Superseded by the
> [foam-only wake design](../specs/2026-08-01-foam-only-wake-design.md).
> Retained as a historical record.

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the pulsed V-shaped wake with a continuous, speed-derived Kelvin deformation field and a separate, amplified central foam trail.

**Architecture:** `NativeFoamWakeController` remains the sole owner. One root-level HDRP `WaterDecal` renders deformation-only Kelvin waves from physical hull/speed inputs, while two small foam-only decals inject bow and stern foam into HDRP's persistent world-space buffer.

**Tech Stack:** Unity `6000.3.21f1`, C#, HDRP 17 `WaterDecal`, HLSL, NUnit EditMode tests.

**Supersedes:** `docs/superpowers/plans/2026-08-01-readable-v-wake.md`, whose single moving crest pair failed the focused visual test.

**Execution outcome:** The final focused gate kept this architecture but used
the explicitly allowed calibration adjustments `waveReadabilityGain = 2.5`
and `foamPersistence = 0.45`. It also removed the historical shader UV-axis
swap after a top-down diagnostic proved that it rotated the field 90 degrees.
The design spec records the validated values.

## Global Constraints

- Keep `NativeFoamWakeController` as the only runtime wake implementation.
- Use the actual hull length `0.995 m`, gravity `9.81 m/s^2`, and measured speed range `0.28-0.52 m/s`.
- Derive `Fr = U / sqrt(g L)`, `lambda_t = 2 pi U^2 / g`, and `lambda_c = 2 lambda_t / 3`.
- Derive decal amplitude as `min(0.04 m, 1.25 U^2 / g)`; never exceed `0.04 m`.
- Use a `6 L` aft Kelvin footprint, `0.25 L` bow margin, `14 m` WaterSurface decal region, and `1024` foam/deformation buffers.
- The Kelvin shader affects deformation only; it must not inject foam.
- Keep one stern and one bow foam stamp; remove the port/starboard moving crest stamps and the separate bow deformation stamp.
- Serialize `foamPersistence = 0.22`, `sternFoamSize = (0.40, 0.75)`, and `sternFoamDimmer = 2.0` for a readable central trail.
- Add no package, particle system, decal pool, RenderTexture solver, CFD pipeline, or second controller.
- Keep Unity focused during visual PlayMode verification; an unfocused editor can stop this scene from advancing.
- Do not combine Unity's `-runTests` and `-quit` flags on this editor version.

---

### Task 1: Physical wake arithmetic

**Files:**
- Modify: `Assets/Scripts/Regatta/WakeMath/WakeMath.cs`
- Modify: `Assets/Tests/Editor/WakeMathTests.cs`

**Interfaces:**
- Consumes: speed `U` in metres per second, hull length `L` in metres, yaw rate in degrees per second.
- Produces:
  - `WakeMath.FroudeNumber(float speed, float hullLength) -> float`
  - `WakeMath.TransverseWavelength(float speed) -> float`
  - `WakeMath.CuspWavelength(float speed) -> float`
  - `WakeMath.WaveAmplitude(float speed, float readabilityGain, float maxAmplitude) -> float`
  - `WakeMath.KelvinFootprint(float hullLength, float wakeExtentInHulls, float bowMarginInHulls) -> Vector2`
  - `WakeMath.CurvatureFade(float wakeExtent, float yawRateDegrees, float speed, float minSpeed) -> float`
  - `WakeMath.SmoothingBlend(float deltaTime, float timeConstant) -> float`

- [ ] **Step 1: Add failing physical arithmetic tests**

Add these tests to `WakeMathTests` without deleting the old crest tests yet:

```csharp
[TestCase(0.35f, 0.995f, 0.11202682f)]
[TestCase(0.52f, 0.995f, 0.16643984f)]
public void FroudeNumberUsesMeasuredHullLength(
    float speed, float hullLength, float expected)
{
    Assert.AreEqual(
        expected, WakeMath.FroudeNumber(speed, hullLength), Eps);
}

[TestCase(0.35f, 0.07845976f, 0.05230650f)]
[TestCase(0.52f, 0.17318790f, 0.11545860f)]
public void KelvinWavelengthsFollowDeepWaterDispersion(
    float speed, float transverse, float cusp)
{
    Assert.AreEqual(
        transverse, WakeMath.TransverseWavelength(speed), Eps);
    Assert.AreEqual(cusp, WakeMath.CuspWavelength(speed), Eps);
}

[TestCase(0.35f, 0.01560907f)]
[TestCase(0.52f, 0.03445464f)]
[TestCase(0.80f, 0.04f)]
public void WaveAmplitudeUsesGravityScaleAndHardCap(
    float speed, float expected)
{
    Assert.AreEqual(
        expected, WakeMath.WaveAmplitude(speed, 1.25f, 0.04f), Eps);
}

[Test]
public void KelvinFootprintContainsSixHullLengthsAndOuterArms()
{
    Vector2 footprint = WakeMath.KelvinFootprint(0.995f, 6f, 0.25f);

    Assert.AreEqual(5.27678435f, footprint.x, Eps);
    Assert.AreEqual(6.21875f, footprint.y, Eps);
}

[TestCase(0f, 1f)]
[TestCase(0.83556345f, 1f)]
[TestCase(2.08890863f, 0.5f)]
[TestCase(3.34225380f, 0f)]
public void CurvatureFadesAFieldThatCannotFollowTheTurn(
    float yawRate, float expected)
{
    Assert.AreEqual(
        expected,
        WakeMath.CurvatureFade(6f, yawRate, 0.35f, 0.04f),
        Eps);
}

[TestCase(0f, 0.25f, 0f)]
[TestCase(0.02f, 0f, 1f)]
[TestCase(0.25f, 0.25f, 0.6321206f)]
public void SmoothingBlendIsFrameRateIndependent(
    float deltaTime, float timeConstant, float expected)
{
    Assert.AreEqual(
        expected,
        WakeMath.SmoothingBlend(deltaTime, timeConstant),
        Eps);
}
```

- [ ] **Step 2: Run the targeted tests and verify RED**

Quit the interactive Unity editor cleanly first so the project lock is released.

Run:

```sh
/Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode \
  -testFilter WakeMathTests \
  -testResults /tmp/lotusim-physical-math-red.xml \
  -logFile /tmp/lotusim-physical-math-red.log
```

Expected: compilation fails because the seven new `WakeMath` methods do not exist.

- [ ] **Step 3: Implement the physical arithmetic**

Add `KelvinTan`, `ArmClearance`, and the seven methods below. Keep
`SpeedFactor`, `MotionSpeed`, `FoamDimmer`, and the current crest helpers until
Task 3 so the current controller continues to compile after this commit.

```csharp
public static readonly float KelvinTan = 1f / (2f * Mathf.Sqrt(2f));
const float ArmClearance = 1.25f;

public static float FroudeNumber(float speed, float hullLength)
{
    if (speed <= 0f || hullLength <= 0f) return 0f;
    return speed / Mathf.Sqrt(Gravity * hullLength);
}

public static float TransverseWavelength(float speed)
{
    if (speed <= 0f) return 0f;
    return 2f * Mathf.PI * speed * speed / Gravity;
}

public static float CuspWavelength(float speed)
{
    return 2f * TransverseWavelength(speed) / 3f;
}

public static float WaveAmplitude(
    float speed, float readabilityGain, float maxAmplitude)
{
    if (speed <= 0f || readabilityGain < 0f || maxAmplitude < 0f)
        return 0f;
    return Mathf.Min(
        maxAmplitude,
        readabilityGain * speed * speed / Gravity);
}

public static Vector2 KelvinFootprint(
    float hullLength, float wakeExtentInHulls, float bowMarginInHulls)
{
    if (hullLength <= 0f || wakeExtentInHulls <= 0f ||
        bowMarginInHulls < 0f)
        return Vector2.zero;

    float aft = hullLength * wakeExtentInHulls;
    float bow = hullLength * bowMarginInHulls;
    float width = Mathf.Max(
        hullLength,
        2f * KelvinTan * aft * ArmClearance);
    return new Vector2(width, aft + bow);
}

public static float CurvatureFade(
    float wakeExtent, float yawRateDegrees, float speed, float minSpeed)
{
    if (wakeExtent <= 0f || speed <= 0f || minSpeed <= 0f)
        return 0f;

    float curvature = wakeExtent * Mathf.Abs(yawRateDegrees) *
        Mathf.Deg2Rad / Mathf.Max(speed, minSpeed);
    float turn = Mathf.InverseLerp(0.25f, 1f, curvature);
    return 1f - Mathf.SmoothStep(0f, 1f, turn);
}

public static float SmoothingBlend(float deltaTime, float timeConstant)
{
    if (deltaTime <= 0f) return 0f;
    if (timeConstant <= 0f) return 1f;
    return 1f - Mathf.Exp(-deltaTime / timeConstant);
}
```

- [ ] **Step 4: Run the targeted tests and verify GREEN**

Repeat Step 2 with paths ending in `-green`.

Expected: every `WakeMathTests` test passes and Unity reports no C# compilation
error.

- [ ] **Step 5: Commit the arithmetic**

```sh
git add Assets/Scripts/Regatta/WakeMath/WakeMath.cs \
  Assets/Tests/Editor/WakeMathTests.cs
git commit -S -m "feat(wake): derive hull waves from vessel speed"
```

---

### Task 2: Deformation-only Kelvin shader

**Files:**
- Create: `Assets/Shaders/WakeDecal.shader`
- Create: `Assets/Shaders/WakeDecal.shader.meta`
- Modify: `Assets/Tests/Editor/WakeAssetTests.cs`

**Interfaces:**
- Consumes shader properties `_WakeRegionSize`, `_WakeBowMargin`, `_WakeHullLength`, `_WakeWavelength`, and `_WakeFroude` through a `MaterialPropertyBlock`.
- Produces shader `LOTUSim/WakeDecal`, one `Deformation` pass, `_AffectDeformation = 1`, and `_AffectFoam = 0`.

- [ ] **Step 1: Add the failing shader contract test**

Add this constant and test to `WakeAssetTests`:

```csharp
const string KelvinShader = "Assets/Shaders/WakeDecal.shader";

[Test]
public void KelvinShaderAffectsOnlyWaterDeformation()
{
    Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(KelvinShader);
    Assert.IsNotNull(shader);
    Assert.AreEqual("LOTUSim/WakeDecal", shader.name);

    var material = new Material(shader);
    try
    {
        Assert.AreEqual(1f, material.GetFloat("_AffectDeformation"));
        Assert.AreEqual(0f, material.GetFloat("_AffectFoam"));
        Assert.GreaterOrEqual(material.FindPass("Deformation"), 0);
        Assert.AreEqual(-1, material.FindPass("Foam"));
    }
    finally
    {
        Object.DestroyImmediate(material);
    }
}
```

- [ ] **Step 2: Run the shader test and verify RED**

Run:

```sh
/Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode \
  -testFilter WakeAssetTests.KelvinShaderAffectsOnlyWaterDeformation \
  -testResults /tmp/lotusim-kelvin-shader-red.xml \
  -logFile /tmp/lotusim-kelvin-shader-red.log
```

Expected: the test fails because `Assets/Shaders/WakeDecal.shader` is absent.

- [ ] **Step 3: Create the analytic shader**

Use commit `587fd49` as the reviewed source for `WakePhaseDistance`, UV-axis
mapping, branchless band limiting, and the two Kelvin roots:

```sh
git show 587fd49:Assets/Shaders/WakeDecal.shader
```

Create `WakeDecal.shader` with the same HDRP water-decal contract, but apply
these exact changes while copying the analytic functions:

```hlsl
Shader "LOTUSim/WakeDecal"
{
    Properties
    {
        [HideInInspector] _AffectDeformation("Affect Deformation", Float) = 1
        [HideInInspector] _AffectFoam("Affect Foam", Float) = 0
    }

    HLSLINCLUDE
    #pragma target 4.5
    #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch switch2
    #pragma vertex Vert
    #pragma fragment Frag

    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

    float4 _WakeRegionSize;
    float _WakeBowMargin;
    float _WakeHullLength;
    float _WakeWavelength;
    float _WakeFroude;

    #define KELVIN_TAN          rsqrt(8.0)
    #define MIN_ASTERN          0.01
    #define MIN_ONE_MINUS_U     0.01
    #define PHASE_STEP_CLEAN    (0.5 * PI)
    #define PHASE_STEP_NYQUIST  PI
    #define TRANSVERSE_WEIGHT   0.75
    #define DIVERGENT_WEIGHT    0.45
    #define BOW_WEIGHT          0.65
    #define BOW_HALF_BEAM       0.14
    #define BOW_HALF_RUN        0.22
    #define EDGE_FEATHER        0.16

    float WakePhaseDistance(float u, float astern)
    {
        float cosTheta = sqrt(max(1.0 - u, MIN_ONE_MINUS_U));
        return astern * (1.0 + 2.0 * u) / (cosTheta * (1.0 + u));
    }

    float WakeBandLimitedWave(float phaseDistance, float wavelength)
    {
        float phase = TWO_PI * phaseDistance / max(wavelength, 1e-3);
        float step = fwidth(phase);
        return cos(phase) *
            (1.0 - smoothstep(PHASE_STEP_CLEAN, PHASE_STEP_NYQUIST, step));
    }

    struct WakeSample
    {
        float2 posOS;
        float astern;
        float wedge;
        float transverse;
        float divergent;
        float decay;
        float bow;
        float edge;
    };

    WakeSample SampleWake(float2 uv)
    {
        WakeSample w;
        w.posOS = (float2(uv.y, uv.x) - 0.5) * _WakeRegionSize.xy;
        float stemY = _WakeRegionSize.y * 0.5 - _WakeBowMargin;
        w.astern = max(stemY - w.posOS.y, 0.0);

        float asternSafe = max(w.astern, MIN_ASTERN);
        float normalisedAngle = abs(w.posOS.x) /
            (asternSafe * KELVIN_TAN);
        w.wedge = 1.0 - smoothstep(0.92, 1.12, normalisedAngle);

        float m = min(abs(w.posOS.x) / asternSafe, KELVIN_TAN);
        float m2 = m * m;
        float root = sqrt(max(1.0 - 8.0 * m2, 0.0));
        float inv = 0.5 / (1.0 + m2);
        float uTransverse = (1.0 - 2.0 * m2 - root) * inv;
        float uDivergent = (1.0 - 2.0 * m2 + root) * inv;

        w.transverse = WakeBandLimitedWave(
            WakePhaseDistance(uTransverse, w.astern), _WakeWavelength);
        w.divergent = WakeBandLimitedWave(
            WakePhaseDistance(uDivergent, w.astern), _WakeWavelength);
        w.transverse *= 1.0 - smoothstep(0.55, 1.0, normalisedAngle);
        w.divergent *= smoothstep(0.10, 0.55, normalisedAngle);

        float hull = max(_WakeHullLength, 1e-3);
        w.decay = rsqrt(1.0 + w.astern / hull);
        float2 bowVector = float2(
            w.posOS.x / (BOW_HALF_BEAM * hull),
            (w.posOS.y - stemY) / (BOW_HALF_RUN * hull));
        w.bow = exp(-dot(bowVector, bowVector));

        float2 toBorder = saturate(
            (1.0 - abs(uv * 2.0 - 1.0)) / EDGE_FEATHER);
        float2 feather = toBorder * toBorder * (3.0 - 2.0 * toBorder);
        w.edge = feather.x * feather.y;
        return w;
    }

    struct Attributes { uint vertexID : SV_VertexID; };
    struct Varyings
    {
        float4 positionCS : SV_POSITION;
        float2 uv : TEXCOORD0;
    };

    Varyings Vert(Attributes input)
    {
        Varyings output;
        output.positionCS = GetFullScreenTriangleVertexPosition(
            input.vertexID, UNITY_RAW_FAR_CLIP_VALUE);
        output.uv = output.positionCS.xy * 0.5 + 0.5;
    #if UNITY_UV_STARTS_AT_TOP
        output.uv.y = 1.0 - output.uv.y;
    #endif
        return output;
    }
    ENDHLSL

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "HDRenderPipeline"
            "ShaderGraphTargetId" = "WaterDecalSubTarget"
        }

        Pass
        {
            Name "Deformation"
            Cull Off
            ZTest Always
            ZWrite Off

            HLSLPROGRAM
            float4 Frag(Varyings input) : SV_Target
            {
                WakeSample w = SampleWake(input.uv);
                float divergentGain = smoothstep(0.10, 0.30, _WakeFroude);
                float waves = TRANSVERSE_WEIGHT * w.transverse +
                    DIVERGENT_WEIGHT * divergentGain * w.divergent;
                float elevation = w.edge *
                    (w.decay * w.wedge * waves + BOW_WEIGHT * w.bow);
                return float4(clamp(elevation, -1.0, 1.0), 0.0, 0.0, 0.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
```

Restore the historical meta GUID so the prefab can serialize a stable shader
reference without an editor-generated GUID:

```yaml
fileFormatVersion: 2
guid: 032020f012de4cbdaf9498710f84d321
ShaderImporter:
  externalObjects: {}
  defaultTextures: []
  nonModifiableTextures: []
  userData:
  assetBundleName:
  assetBundleVariant:
```

- [ ] **Step 4: Run the shader test and verify GREEN**

Repeat Step 2 with paths ending in `-green`.

Expected: one test passes; the log contains no shader import error and no
`Shader error in 'LOTUSim/WakeDecal'` line.

- [ ] **Step 5: Commit the shader**

```sh
git add Assets/Shaders/WakeDecal.shader \
  Assets/Shaders/WakeDecal.shader.meta \
  Assets/Tests/Editor/WakeAssetTests.cs
git commit -S -m "feat(wake): restore continuous Kelvin deformation"
```

---

### Task 3: Hybrid controller, prefab calibration, and documentation

**Files:**
- Modify: `Assets/Scripts/Regatta/NativeFoamWakeController.cs`
- Modify: `Assets/Scripts/Regatta/WakeMath/WakeMath.cs`
- Modify: `Assets/Tests/Editor/WakeMathTests.cs`
- Modify: `Assets/Tests/Editor/WakeAssetTests.cs`
- Modify: `Assets/models/focus_v2/focus_v2.prefab`
- Modify: `README.md`

**Interfaces:**
- Consumes: both serialized shaders, `BowNose`, `Animator`, the enclosing
  `WaterSurface`, and the boat transform.
- Produces: one root `KelvinWake` deformation decal, child
  `NativeSternFoam` and `NativeBowFoam` stamps, and one smoothed 14 m decal
  region anchor.

- [ ] **Step 1: Replace the failed calibration test**

Add `const float Eps = 1e-4f;` beside the existing asset paths, then replace
`FocusV2UsesReadableSailboatWakeCalibration` with this prefab contract:

```csharp
[Test]
public void FocusV2UsesPhysicalKelvinAndReadableCentralFoam()
{
    var serialized = new SerializedObject(ControllerOnFocusV2());
    SerializedProperty kelvin = serialized.FindProperty("kelvinWakeShader");

    Assert.IsNotNull(kelvin);
    Assert.IsNotNull(kelvin.objectReferenceValue);
    Assert.AreEqual(
        "LOTUSim/WakeDecal",
        ((Shader)kelvin.objectReferenceValue).name);
    Assert.AreEqual(0.995f,
        serialized.FindProperty("hullLength").floatValue, Eps);
    Assert.AreEqual(1.25f,
        serialized.FindProperty("waveReadabilityGain").floatValue, Eps);
    Assert.AreEqual(0.04f,
        serialized.FindProperty("maxWaveAmplitude").floatValue, Eps);
    Assert.AreEqual(6f,
        serialized.FindProperty("wakeExtentInHulls").floatValue, Eps);
    Assert.AreEqual(new Vector2(0.4f, 0.75f),
        serialized.FindProperty("sternFoamSize").vector2Value);
    Assert.AreEqual(2f,
        serialized.FindProperty("sternFoamDimmer").floatValue, Eps);
    Assert.AreEqual(14f,
        serialized.FindProperty("foamWindowSize").floatValue, Eps);
    Assert.AreEqual(0.22f,
        serialized.FindProperty("foamPersistence").floatValue, Eps);

    Assert.IsNull(serialized.FindProperty("crestWaveDepth"));
    Assert.IsNull(serialized.FindProperty("wakeBrushSize"));
    Assert.IsNull(serialized.FindProperty("bowWaveDepth"));
}
```

- [ ] **Step 2: Run the prefab contract and verify RED**

```sh
/Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode \
  -testFilter WakeAssetTests.FocusV2UsesPhysicalKelvinAndReadableCentralFoam \
  -testResults /tmp/lotusim-hybrid-prefab-red.xml \
  -logFile /tmp/lotusim-hybrid-prefab-red.log
```

Expected: the test fails because the prefab still serializes the moving crest
model and has no `kelvinWakeShader`.

- [ ] **Step 3: Replace the moving crest model in the controller**

Keep the existing class and lifecycle; do not add an interface, factory, pool,
or second component. Reuse `MakeWakeDecal`, `SmoothPose`, `ApplyPose`, and the
root-object lifecycle from the previously validated analytic controller instead
of recreating that plumbing:

```sh
git show 587fd49:Assets/Scripts/Regatta/NativeFoamWakeController.cs
```

Merge only that bounded analytic path into the current foam-stamp controller,
then replace its serialized tuning fields with exactly:

```csharp
[SerializeField] Shader foamStampShader;
[SerializeField] Shader kelvinWakeShader;
[SerializeField] float hullLength = 0.995f;
[SerializeField] float refSpeed = 0.8f;
[SerializeField] float minSpeed = 0.04f;
[SerializeField] float maxSpeed = 12.5f;
[SerializeField] float speedSmoothing = 0.15f;
[SerializeField] float poseSmoothing = 0.25f;
[SerializeField] float waveRelease = 2f;
[SerializeField] float waveReadabilityGain = 1.25f;
[SerializeField] float maxWaveAmplitude = 0.04f;
[SerializeField] float wakeExtentInHulls = 6f;
[SerializeField] float bowMarginInHulls = 0.25f;
[SerializeField] Vector2 sternFoamSize = new(0.40f, 0.75f);
[SerializeField] float sternFoamDimmer = 2f;
[SerializeField] Vector2 bowFoamSize = new(0.28f, 0.50f);
[SerializeField] float bowFoamDimmer = 1.2f;
[SerializeField] float foamWindowSize = 14f;
[SerializeField] float anchorSmoothing = 0.25f;
[SerializeField, Range(0.05f, 1f)] float foamPersistence = 0.22f;
```

Use these constants and shader property IDs in the existing class:

```csharp
static readonly Vector2Int FoamResolution = new(64, 64);
static readonly Vector2Int KelvinResolution = new(512, 512);
static readonly int RegionSizeId = Shader.PropertyToID("_WakeRegionSize");
static readonly int BowMarginId = Shader.PropertyToID("_WakeBowMargin");
static readonly int HullLengthId = Shader.PropertyToID("_WakeHullLength");
static readonly int WavelengthId = Shader.PropertyToID("_WakeWavelength");
static readonly int FroudeId = Shader.PropertyToID("_WakeFroude");
```

Retain the current boat, `BowNose`, `Animator`, and `WaterSurface` lookups.
Replace the port/starboard/bow-wave state with:

```csharp
Material foamMaterial;
Material kelvinMaterial;
WaterDecal kelvinWake;
WaterDecal sternFoam;
WaterDecal bowFoam;
GameObject kelvinWakeObject;
GameObject regionAnchorObject;
MaterialPropertyBlock kelvinProperties;
Vector3 lastPosition;
Vector3 smoothedPosition;
Vector3 smoothedForward;
float lastYaw;
float smoothedYaw;
float yawRate;
float speed;
float waveAmplitude;
```

In `Start`, keep the controller's existing fail-fast validation and extend it
to reject missing shaders and non-positive physical/calibration values before
creating any runtime object.

In initialization:

1. Create one shared foam material from `foamStampShader` and set
   `_AffectDeformation = 0`.
2. Create `KelvinWake` as a root object, not a child of the moving boat. Give it
   a `WaterDecal` with `KelvinResolution`, `updateMode = Realtime`,
   `kelvinMaterial`, zero foam dimmers, and size from
   `WakeMath.KelvinFootprint(...)`.
3. Create only `NativeSternFoam` and `NativeBowFoam` with the existing foam
   decal helper and `FoamResolution`.
4. Create/reuse one region anchor at water height; assign a 14 m region,
   `foamPersistence`, and at least 1024 deformation/foam buffers to the
   `WaterSurface`.

The update path must remain one straight flow:

```csharp
float dt = Time.deltaTime;
Vector3 delta = boat.position - lastPosition;
delta.y = 0f;
float distance = delta.magnitude;
float measuredSpeed = WakeMath.MotionSpeed(distance, dt, maxSpeed);
bool teleported = distance > 0f && measuredSpeed <= 0f;
if (!teleported)
{
    speed = Mathf.Lerp(
        speed,
        measuredSpeed,
        WakeMath.SmoothingBlend(dt, speedSmoothing));
}

Vector3 forward = CurrentForward(
    !teleported && distance > 0f ? delta / distance : smoothedForward);
float yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
yawRate = teleported
    ? 0f
    : Mathf.DeltaAngle(lastYaw, yaw) / Mathf.Max(dt, 1e-5f);

UpdateRegionAnchor(dt, teleported);
UpdateKelvinWake(forward, yaw, dt, teleported);
UpdateFoam(forward, teleported ? 0f : WakeMath.SpeedFactor(speed, refSpeed));

lastPosition = boat.position;
lastYaw = yaw;
```

Place the analytic field from the bow so its aft extent is continuous and its
small forward margin contains the bow term:

```csharp
Vector2 footprint = WakeMath.KelvinFootprint(
    hullLength, wakeExtentInHulls, bowMarginInHulls);
float bowMargin = hullLength * bowMarginInHulls;
Vector3 bow = _bow.position;
bow.y = _water.transform.position.y;
Vector3 target = bow - forward * (0.5f * footprint.y - bowMargin);
```

Initialize `smoothedForward`, `smoothedPosition`, `smoothedYaw`, `lastPosition`,
and `lastYaw` in `Start`. Smooth the root decal pose with the same exponential
blend, but snap it after a teleport:

```csharp
float poseBlend = WakeMath.SmoothingBlend(dt, poseSmoothing);
if (teleported)
{
    smoothedPosition = target;
    smoothedYaw = yaw;
}
else
{
    smoothedPosition = Vector3.Lerp(smoothedPosition, target, poseBlend);
    smoothedYaw = Mathf.LerpAngle(smoothedYaw, yaw, poseBlend);
}
smoothedForward = forward;
kelvinWake.transform.SetPositionAndRotation(
    smoothedPosition,
    Quaternion.Euler(0f, smoothedYaw, 0f));
```

The target amplitude is:

```csharp
float targetAmplitude = WakeMath.WaveAmplitude(
    speed, waveReadabilityGain, maxWaveAmplitude);
targetAmplitude *= WakeMath.CurvatureFade(
    footprint.y - bowMargin, yawRate, speed, minSpeed);

waveAmplitude = targetAmplitude >= waveAmplitude
    ? targetAmplitude
    : Mathf.Lerp(
        waveAmplitude,
        targetAmplitude,
        WakeMath.SmoothingBlend(dt, waveRelease));
```

Set the decal amplitude, then apply the physical shader inputs every frame:

```csharp
kelvinProperties.Clear();
kelvinProperties.SetVector(
    RegionSizeId, new Vector4(footprint.x, footprint.y, 0f, 0f));
kelvinProperties.SetFloat(BowMarginId, bowMargin);
kelvinProperties.SetFloat(HullLengthId, hullLength);
kelvinProperties.SetFloat(
    WavelengthId, Mathf.Max(WakeMath.TransverseWavelength(speed), 0.001f));
kelvinProperties.SetFloat(
    FroudeId, WakeMath.FroudeNumber(speed, hullLength));
kelvinWake.SetPropertyBlock(kelvinProperties);
```

Drive the two foam dimmers from `WakeMath.SpeedFactor(...)` and clamp them
through the existing `WakeMath.FoamDimmer`. Keep each foam decal on the water
plane. The stern stamp uses `sternFoamSize`/`sternFoamDimmer`; the bow stamp
uses `bowFoamSize`/`bowFoamDimmer`.

Preserve the current teleport threshold. On teleport, retain the measured
speed but snap the smoothed Kelvin pose and the region anchor so neither draws
a bridge across the scene. On disable, hide the Kelvin root and zero both foam
dimmers. On enable, restore the root. On destroy, destroy only the objects and
materials owned by this controller.

Delete all port/starboard crest spawning, timers, phase swaps, and bow-wave
deformation code. This is the root-cause removal for the pulsing and high wave
walls.

- [ ] **Step 4: Remove arithmetic that no longer has a caller**

After the controller compiles, confirm the old model is unused:

```sh
rg -n 'WakeStrength|WakeLength|WakePeriod|crestWaveDepth|wakeBrushSize|bowWaveDepth' \
  Assets/Scripts Assets/Tests Assets/models/focus_v2/focus_v2.prefab
```

Remove `WakeStrength`, `WakeLength`, `WakePeriod`, `Fade`, and their tests.
Keep `SpeedFactor`, `MotionSpeed`, `FoamDimmer`, and the new physical helpers.
Expected after cleanup: no C# or test hit for the removed names.

- [ ] **Step 5: Serialize only the approved prefab calibration**

Keep the existing `foamStampShader` reference and replace the remaining wake
block with:

```yaml
  kelvinWakeShader: {fileID: 4800000, guid: 032020f012de4cbdaf9498710f84d321, type: 3}
  hullLength: 0.995
  refSpeed: 0.8
  minSpeed: 0.04
  maxSpeed: 12.5
  speedSmoothing: 0.15
  poseSmoothing: 0.25
  waveRelease: 2
  waveReadabilityGain: 1.25
  maxWaveAmplitude: 0.04
  wakeExtentInHulls: 6
  bowMarginInHulls: 0.25
  sternFoamSize: {x: 0.4, y: 0.75}
  sternFoamDimmer: 2
  bowFoamSize: {x: 0.28, y: 0.5}
  bowFoamDimmer: 1.2
  foamWindowSize: 14
  anchorSmoothing: 0.25
  foamPersistence: 0.22
```

- [ ] **Step 6: Update the bounded README description**

Replace the current wake paragraph with:

```markdown
`NativeFoamWakeController` is the only wake implementation. It separates a
continuous, deformation-only Kelvin field from HDRP's persistent local foam:
the one-metre hull and measured speed determine Froude number, wavelength, and
a hard-capped centimetre-scale amplitude, while stern and bow stamps leave a
readable world-anchored central trail. Both shaders are serialized on the
prefab so player builds cannot strip them. The controller owns the 14 m decal
region anchor; multiple boats would still need an explicit shared-region
design.
```

- [ ] **Step 7: Run the asset contract and verify GREEN**

Repeat Step 2 with paths ending in `-green`.

Expected: the new prefab contract and all other `WakeAssetTests` pass; there is
no C# compilation error or shader import error.

- [ ] **Step 8: Commit the hybrid runtime**

```sh
git add Assets/Scripts/Regatta/NativeFoamWakeController.cs \
  Assets/Scripts/Regatta/WakeMath/WakeMath.cs \
  Assets/Tests/Editor/WakeMathTests.cs \
  Assets/Tests/Editor/WakeAssetTests.cs \
  Assets/models/focus_v2/focus_v2.prefab README.md
git commit -S -m "refactor(wake): separate hull waves from turbulent foam"
```

---

### Task 4: Automated and focused visual verification

**Files:**
- Verify: all files changed in Tasks 1-3
- Verify scene: `Assets/Scenes/WakeTest.unity`
- Verify build: `Builds/Regatta.app` (generated and ignored)

- [ ] **Step 1: Run the complete EditMode suite**

```sh
/Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode \
  -testResults /tmp/lotusim-physical-wake-editmode.xml \
  -logFile /tmp/lotusim-physical-wake-editmode.log
```

Read the XML and log, not only the process exit code:

```sh
rg -n 'test-run|result=|failed=|passed=' \
  /tmp/lotusim-physical-wake-editmode.xml
rg -n 'error CS|Shader error|FAIL|Exception' \
  /tmp/lotusim-physical-wake-editmode.log
```

Expected: `failed="0"`, every test passes, and the error search has no hit
caused by the project.

- [ ] **Step 2: Build the macOS player**

```sh
/Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -quit -projectPath "$PWD" \
  -executeMethod BuildRegatta.Build \
  -logFile /tmp/lotusim-physical-wake-build.log
rg -n 'Succeeded|Build completed|error CS|Shader error|BuildFailedException' \
  /tmp/lotusim-physical-wake-build.log
test -d Builds/Regatta.app
```

Expected: the build succeeds and `Builds/Regatta.app` exists without becoming
a tracked file.

- [ ] **Step 3: Run the focused WakeTest scene**

Launch the editor and keep it focused throughout PlayMode:

```sh
open -na /Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app --args \
  -projectPath "$PWD"
osascript -e 'tell application "Unity" to activate'
```

Open `Assets/Scenes/WakeTest.unity`, enter PlayMode, and observe at least 40
seconds: the 8-second ramp, the straight segment, and the beginning of the
turn. Accept only if all are true:

- waves appear continuously, without periodic creation or sudden collapse;
- elevation remains centimetre-scale and never reaches above the hull;
- transverse crests fill the Kelvin wedge, with no empty geometric V;
- the central stern trail is denser and at least as long as the pre-change
  trail;
- during the turn, the straight analytic field fades instead of drawing a
  giant rigid arc;
- persistent foam remains on the water and records the curved trajectory;
- the scene clock advances while Unity is focused and the Console stays clean.

- [ ] **Step 4: Check repository hygiene and signed history**

```sh
git diff --check
git status --short --branch
git log -4 --show-signature --oneline
```

Expected: no unexpected generated asset, three signed implementation commits
after the signed plan commit, and a clean worktree. If visual acceptance fails,
adjust only `waveReadabilityGain`, `sternFoamSize`, `sternFoamDimmer`, or
`foamPersistence`. Do not reintroduce moving crest topology without revising
the approved design first.
