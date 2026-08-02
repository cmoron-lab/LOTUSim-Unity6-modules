# Convected Focus V2 Wake History Implementation Plan

> Superseded by the
> [foam-only wake design](../specs/2026-08-01-foam-only-wake-design.md).
> Retained as a historical record.

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Preserve the Focus V2 hull waves through turns for nine seconds and
keep a readable divergent structure at low speed without changing the accepted
central foam.

**Architecture:** Retain one short hull-local analytic Kelvin decal for the near
field, then emit a fixed pool of 32 deformation-only cusp-wave packets according
to travelled distance. Each packet captures its emission frame and convects in
world space using the deep-water Kelvin cusp group velocity, so later boat turns
cannot rotate or erase it.

**Tech Stack:** Unity 6.3 LTS (`6000.3.21f1`), C#, HDRP 17 WaterSurface and
WaterDecal, HLSL, NUnit EditMode tests.

## Global Constraints

- Work directly on the current `main` checkout; do not create a worktree.
- Keep `foamStampShader`, `sternFoamSize = (0.40, 0.75)`,
  `sternFoamDimmer = 2`, `bowFoamSize = (0.28, 0.50)`,
  `bowFoamDimmer = 1.2`, and `foamPersistence = 0.45` unchanged.
- Keep `hullLength = 0.995 m`, `waveReadabilityGain = 2.5`, and
  `maxWaveAmplitude = 0.04 m`.
- Use a `2 L` analytic near field, 32 packet decals at `128 x 128`, and a
  nine-second packet lifetime with fade from seven to nine seconds.
- Use `spacing = clamp(0.75 lambda_t, 0.10 m, 0.20 m)`.
- Use `packet_amplitude = min(0.016 m, 0.4 A)`.
- Use `divergent_gain = lerp(0.35, 1,
  smoothstep(0.10, 0.30, Fr))`.
- Keep the total at 35 active water decals, below every configured HDRP limit
  of 48 and within the existing `1024 x 1024` water-decal atlas.
- Allocate the packet array, objects, property blocks, and shared material only
  during startup; do not allocate per frame.
- Do not add a package, particle system, render-texture solver, manager,
  interface, or public abstraction.
- Keep Unity focused during the visual run. Do not start a batch Unity process
  while the GUI editor owns this project.
- Use signed Conventional Commits and never push unless Cyril asks.

## File Map

- Modify `Assets/Scripts/Regatta/WakeMath/WakeMath.cs`: pure spacing,
  propagation, footprint, amplitude, fade, and accumulator arithmetic.
- Modify `Assets/Tests/Editor/WakeMathTests.cs`: focused numerical coverage for
  those pure functions.
- Create `Assets/Shaders/WakePacket.shader`: deformation-only paired cusp
  packet rendering.
- Create `Assets/Shaders/WakePacket.shader.meta`: stable shader GUID used by the
  prefab.
- Modify `Assets/Shaders/WakeDecal.shader`: retain a visible divergent floor in
  the short near field.
- Modify `Assets/Scripts/Regatta/NativeFoamWakeController.cs`: fixed packet pool,
  distance emission, world-space propagation, and lifecycle.
- Modify `Assets/models/focus_v2/focus_v2.prefab`: serialize the packet shader
  and approved calibration.
- Modify `Assets/Tests/Editor/WakeAssetTests.cs`: shader, prefab, and HDRP budget
  gates.
- Modify `README.md`: describe the hybrid near-field/history implementation.
- Modify `docs/superpowers/specs/2026-08-01-convected-wake-history-design.md`:
  record final automated and visual evidence after acceptance.

---

### Task 1: Pure convected-wave arithmetic

**Files:**
- Modify: `Assets/Tests/Editor/WakeMathTests.cs`
- Modify: `Assets/Scripts/Regatta/WakeMath/WakeMath.cs`

**Interfaces:**
- Consumes: existing `WakeMath.TransverseWavelength(float)` and
  `WakeMath.WaveAmplitude(float, float, float)`.
- Produces:
  `WakePacketSpacing(float, float, float) -> float`,
  `WakePacketEmissionCount(float, float, float, out float) -> int`,
  `CuspGroupDisplacement(float, float) -> Vector2`,
  `WakePacketFootprint(float, float, float, float) -> Vector2`,
  `WakePacketAmplitude(float, float, float) -> float`,
  `WakePacketFade(float, float, float, float, float) -> float`, and
  `ShouldEmitWakePacket(bool, float, float, float) -> bool`.

- [ ] **Step 1: Write the failing numerical tests**

Append these tests to `WakeMathTests`:

```csharp
[TestCase(0.35f, 0.10f)]
[TestCase(0.52f, 0.12989093f)]
[TestCase(0.76f, 0.20f)]
public void PacketSpacingTracksWavelengthWithinVisualBounds(
    float speed, float expected)
{
    Assert.AreEqual(
        expected, WakeMath.WakePacketSpacing(speed, 0.10f, 0.20f), Eps);
}

[TestCase(0f, 0.09f, 0, 0.09f)]
[TestCase(0.09f, 0.03f, 1, 0.02f)]
[TestCase(0.02f, 0.31f, 3, 0.03f)]
[TestCase(0.18f, 0.03f, 1, 0.01f)]
public void PacketEmissionCarriesDistanceAcrossFrames(
    float carried, float distance, int expectedCount, float expectedRemainder)
{
    int count = WakeMath.WakePacketEmissionCount(
        carried, distance, 0.10f, out float remainder);

    Assert.AreEqual(expectedCount, count);
    Assert.AreEqual(expectedRemainder, remainder, Eps);
}

[TestCase(false, 0.35f, 0.01f, true)]
[TestCase(true, 0.35f, 0.01f, false)]
[TestCase(false, 0.03f, 0.01f, false)]
[TestCase(false, 0.35f, 0f, false)]
public void PacketEmissionRejectsStopsTeleportsAndEmptyMotion(
    bool teleported, float speed, float distance, bool expected)
{
    Assert.AreEqual(
        expected,
        WakeMath.ShouldEmitWakePacket(teleported, speed, 0.04f, distance));
}

[Test]
public void CuspPacketsUseDeepWaterGroupVelocity()
{
    Vector2 displacement = WakeMath.CuspGroupDisplacement(0.35f, 9f);

    Assert.AreEqual(0.74246212f, displacement.x, Eps);
    Assert.AreEqual(1.05f, displacement.y, Eps);
}

[TestCase(0.35f, 1.98242424f, 0.4975f)]
[TestCase(0.76f, 3.96429843f, 0.73989151f)]
public void PacketFootprintContainsBothNineSecondCuspArms(
    float speed, float expectedWidth, float expectedLength)
{
    float wavelength = WakeMath.TransverseWavelength(speed);
    Vector2 footprint = WakeMath.WakePacketFootprint(
        speed, 9f, wavelength, 0.995f);

    Assert.AreEqual(expectedWidth, footprint.x, Eps);
    Assert.AreEqual(expectedLength, footprint.y, Eps);
}

[TestCase(0.35f, 0.01248726f)]
[TestCase(0.52f, 0.016f)]
public void PacketAmplitudeIsScaledAndCapped(
    float speed, float expected)
{
    float waveAmplitude = WakeMath.WaveAmplitude(speed, 2.5f, 0.04f);
    Assert.AreEqual(
        expected,
        WakeMath.WakePacketAmplitude(waveAmplitude, 0.4f, 0.016f),
        Eps);
}

[TestCase(0f, 0f, 1f)]
[TestCase(1.28598212f, 7f, 0.66046621f)]
[TestCase(1.28598212f, 8f, 0.33023310f)]
[TestCase(1.28598212f, 9f, 0f)]
public void PacketFadeCombinesSpatialDecayAndTerminalRelease(
    float groupDistance, float age, float expected)
{
    Assert.AreEqual(
        expected,
        WakeMath.WakePacketFade(groupDistance, 0.995f, age, 7f, 9f),
        Eps);
}
```

- [ ] **Step 2: Run the focused tests and verify RED**

With the GUI editor closed, run:

```sh
/Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode \
  -testFilter WakeMathTests \
  -testResults /tmp/lotusim-convected-math-red.xml \
  -logFile /tmp/lotusim-convected-math-red.log
rg -n 'error CS0117|WakePacketSpacing|CuspGroupDisplacement' \
  /tmp/lotusim-convected-math-red.log
```

Expected: compilation fails because the seven new `WakeMath` members do not
exist. Do not continue if an unrelated compile error appears.

- [ ] **Step 3: Implement the minimum pure math**

Add the following methods to `WakeMath` without changing existing foam or
motion functions:

```csharp
public static float WakePacketSpacing(
    float speed, float minSpacing, float maxSpacing)
{
    if (speed <= 0f || minSpacing <= 0f || maxSpacing < minSpacing)
        return 0f;
    return Mathf.Clamp(
        0.75f * TransverseWavelength(speed), minSpacing, maxSpacing);
}

public static int WakePacketEmissionCount(
    float carriedDistance, float distance, float spacing,
    out float remainder)
{
    remainder = 0f;
    if (distance < 0f || spacing <= 0f) return 0;
    float carried = Mathf.Repeat(Mathf.Max(carriedDistance, 0f), spacing);
    float total = carried + distance;
    int count = Mathf.FloorToInt(total / spacing);
    remainder = total - count * spacing;
    return count;
}

public static bool ShouldEmitWakePacket(
    bool teleported, float speed, float minSpeed, float distance)
{
    return !teleported && minSpeed > 0f && speed >= minSpeed && distance > 0f;
}

// x = lateral magnitude, y = forward displacement in world water.
public static Vector2 CuspGroupDisplacement(float speed, float age)
{
    if (speed <= 0f || age <= 0f) return Vector2.zero;
    return new Vector2(
        Mathf.Sqrt(2f) * speed * age / 6f,
        speed * age / 3f);
}

public static Vector2 WakePacketFootprint(
    float speed, float lifetime, float wavelength, float hullLength)
{
    if (speed <= 0f || lifetime <= 0f || wavelength <= 0f ||
        hullLength <= 0f)
        return Vector2.zero;
    Vector2 travel = CuspGroupDisplacement(speed, lifetime);
    float crestHalfLength = Mathf.Max(0.25f * hullLength, wavelength);
    return new Vector2(
        2f * (travel.x + crestHalfLength),
        2f * crestHalfLength);
}

public static float WakePacketAmplitude(
    float waveAmplitude, float scale, float cap)
{
    if (waveAmplitude <= 0f || scale < 0f || cap < 0f) return 0f;
    return Mathf.Min(cap, scale * waveAmplitude);
}

public static float WakePacketFade(
    float groupDistance, float hullLength, float age,
    float fadeStart, float lifetime)
{
    if (groupDistance < 0f || hullLength <= 0f || age < 0f ||
        fadeStart < 0f || lifetime <= fadeStart)
        return 0f;
    float spatial = 1f / Mathf.Sqrt(1f + groupDistance / hullLength);
    float terminal = 1f - Mathf.SmoothStep(
        0f, 1f, Mathf.InverseLerp(fadeStart, lifetime, age));
    return spatial * terminal;
}
```

- [ ] **Step 4: Run the focused tests and verify GREEN**

```sh
/Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode \
  -testFilter WakeMathTests \
  -testResults /tmp/lotusim-convected-math-green.xml \
  -logFile /tmp/lotusim-convected-math-green.log
rg -n 'test-run|result=|failed=|passed=' \
  /tmp/lotusim-convected-math-green.xml
```

Expected: every `WakeMathTests` test passes and `failed="0"`.

- [ ] **Step 5: Commit the arithmetic**

```sh
git add Assets/Scripts/Regatta/WakeMath/WakeMath.cs \
  Assets/Tests/Editor/WakeMathTests.cs
git diff --cached --check
git commit -S -m "feat(wake): preserve the physics of emitted waves"
```

---

### Task 2: Paired cusp-packet shader

**Files:**
- Modify: `Assets/Tests/Editor/WakeAssetTests.cs`
- Create: `Assets/Shaders/WakePacket.shader`
- Create: `Assets/Shaders/WakePacket.shader.meta`
- Modify: `Assets/Shaders/WakeDecal.shader`

**Interfaces:**
- Consumes per-packet `_WakeRegionSize`, `_WakeLateralOffset`,
  `_WakeWavelength`, and `_WakeCrestHalfLength` properties.
- Produces shader `LOTUSim/WakePacket`, with a `Deformation` pass,
  `_AffectDeformation = 1`, `_AffectFoam = 0`, and no `Foam` pass.

- [ ] **Step 1: Write the failing shader asset test**

Add `PacketShader` beside the current asset paths and this test:

```csharp
const string PacketShader = "Assets/Shaders/WakePacket.shader";

[Test]
public void PacketShaderAffectsOnlyWaterDeformation()
{
    Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(PacketShader);
    Assert.IsNotNull(shader);
    Assert.AreEqual("LOTUSim/WakePacket", shader.name);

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

- [ ] **Step 2: Run the asset test and verify RED**

```sh
/Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode \
  -testFilter WakeAssetTests.PacketShaderAffectsOnlyWaterDeformation \
  -testResults /tmp/lotusim-packet-shader-red.xml \
  -logFile /tmp/lotusim-packet-shader-red.log
```

Expected: the assertion fails because `WakePacket.shader` is absent.

- [ ] **Step 3: Create the deformation-only packet shader**

Create `WakePacket.shader` with this complete deformation-only implementation:

```hlsl
Shader "LOTUSim/WakePacket"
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
    float _WakeLateralOffset;
    float _WakeWavelength;
    float _WakeCrestHalfLength;

    float PacketCrest(float2 posOS, float side)
    {
        float2 centre = float2(side * _WakeLateralOffset, 0.0);
        float2 waveVector = float2(
            side * rsqrt(3.0), sqrt(2.0 / 3.0));
        float2 tangent = float2(waveVector.y, -waveVector.x);
        float2 delta = posOS - centre;
        float normalDistance = dot(delta, waveVector);
        float tangentDistance = dot(delta, tangent);
        float wavelength = max(_WakeWavelength, 1e-3);
        float phase = TWO_PI * normalDistance / wavelength;
        float phaseStep = fwidth(phase);
        float bandLimit = 1.0 - smoothstep(0.5 * PI, PI, phaseStep);
        float normalWidth = max(0.35 * wavelength, 0.012);
        float normalWindow = exp(-Sq(normalDistance / normalWidth));
        float tangentWindow = 1.0 - smoothstep(
            0.70 * _WakeCrestHalfLength,
            _WakeCrestHalfLength,
            abs(tangentDistance));
        return cos(phase) * bandLimit * normalWindow * tangentWindow;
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
                float2 posOS = (input.uv - 0.5) * _WakeRegionSize.xy;
                float sideBlend = smoothstep(-0.02, 0.02, posOS.x);
                float wave = lerp(
                    PacketCrest(posOS, -1.0),
                    PacketCrest(posOS, 1.0),
                    sideBlend);
                float2 toBorder = saturate(
                    (1.0 - abs(input.uv * 2.0 - 1.0)) / 0.12);
                float2 feather =
                    toBorder * toBorder * (3.0 - 2.0 * toBorder);
                return float4(
                    clamp(wave * feather.x * feather.y, -1.0, 1.0),
                    0.0, 0.0, 0.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
```

Create `WakePacket.shader.meta` with the stable GUID used in Task 3:

```yaml
fileFormatVersion: 2
guid: d942a30b8e39466d9df10fa4c623bed1
ShaderImporter:
  externalObjects: {}
  defaultTextures: []
  nonModifiableTextures: []
  userData:
  assetBundleName:
  assetBundleVariant:
```

- [ ] **Step 4: Give the near field its approved divergent floor**

Replace the current divergent gain in `WakeDecal.shader`:

```hlsl
float froudeGain = smoothstep(0.10, 0.30, _WakeFroude);
float divergentGain = lerp(0.35, 1.0, froudeGain);
```

Keep the transverse weight, divergent weight, bow hump, direct UV mapping,
edge feather, deformation-only pass, and all foam behavior unchanged.

- [ ] **Step 5: Run the focused asset tests and check shader compilation**

```sh
/Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode \
  -testFilter WakeAssetTests \
  -testResults /tmp/lotusim-packet-shader-green.xml \
  -logFile /tmp/lotusim-packet-shader-green.log
rg -n 'test-run|result=|failed=|passed=' \
  /tmp/lotusim-packet-shader-green.xml
if rg -n 'Shader error|failed to compile' \
  /tmp/lotusim-packet-shader-green.log; then exit 1; fi
```

Expected: all current asset tests plus the packet shader test pass, with no
shader compilation error.

- [ ] **Step 6: Commit the shaders**

```sh
git add Assets/Shaders/WakePacket.shader \
  Assets/Shaders/WakePacket.shader.meta \
  Assets/Shaders/WakeDecal.shader \
  Assets/Tests/Editor/WakeAssetTests.cs
git diff --cached --check
git commit -S -m "feat(wake): keep divergent crests visible at race speed"
```

---

### Task 3: Fixed world-space packet history

**Files:**
- Modify: `Assets/Tests/Editor/WakeAssetTests.cs`
- Modify: `Assets/Scripts/Regatta/NativeFoamWakeController.cs`
- Modify: `Assets/Scripts/Regatta/WakeMath/WakeMath.cs`
- Modify: `Assets/Tests/Editor/WakeMathTests.cs`
- Modify: `Assets/models/focus_v2/focus_v2.prefab`
- Modify: `README.md`

**Interfaces:**
- Consumes all seven Task 1 `WakeMath` functions and shader properties from
  Task 2.
- Produces a private 32-entry packet pool owned by
  `NativeFoamWakeController`, `PacketPoolSize = 32`, and
  `RuntimeWaterDecalCount = 35`.

- [ ] **Step 1: Write the failing prefab and render-budget tests**

Extend `FocusV2UsesPhysicalKelvinAndReadableCentralFoam` to require
`wakeExtentInHulls = 2`. Add this test and helper:

```csharp
[Test]
public void FocusV2SerializesBoundedConvectedWaveHistory()
{
    var serialized = new SerializedObject(ControllerOnFocusV2());
    SerializedProperty packetShader =
        serialized.FindProperty("wavePacketShader");

    Assert.IsNotNull(packetShader);
    Assert.IsNotNull(packetShader.objectReferenceValue);
    Assert.AreEqual(
        "LOTUSim/WakePacket",
        ((Shader)packetShader.objectReferenceValue).name);
    Assert.AreEqual(9f,
        serialized.FindProperty("packetLifetime").floatValue, Eps);
    Assert.AreEqual(7f,
        serialized.FindProperty("packetFadeStart").floatValue, Eps);
    Assert.AreEqual(0.10f,
        serialized.FindProperty("packetMinSpacing").floatValue, Eps);
    Assert.AreEqual(0.20f,
        serialized.FindProperty("packetMaxSpacing").floatValue, Eps);
    Assert.AreEqual(0.4f,
        serialized.FindProperty("packetAmplitudeScale").floatValue, Eps);
    Assert.AreEqual(0.016f,
        serialized.FindProperty("maxPacketAmplitude").floatValue, Eps);
    Assert.AreEqual(35, ControllerConstant("RuntimeWaterDecalCount"));
}

static int ControllerConstant(string name)
{
    System.Type controller =
        System.Type.GetType("NativeFoamWakeController, Assembly-CSharp");
    Assert.IsNotNull(controller);
    var field = controller.GetField(
        name,
        System.Reflection.BindingFlags.NonPublic |
        System.Reflection.BindingFlags.Static);
    Assert.IsNotNull(field);
    return (int)field.GetRawConstantValue();
}
```

Add an HDRP budget test using these three paths:

```csharp
[TestCase("Assets/Settings/HDRP Balanced.asset")]
[TestCase("Assets/Settings/HDRP High Fidelity.asset")]
[TestCase("Assets/Settings/HDRP Performant.asset")]
public void WakeHistoryFitsConfiguredWaterDecalBudget(string path)
{
    Object asset = AssetDatabase.LoadMainAssetAtPath(path);
    Assert.IsNotNull(asset);
    SerializedProperty limit = new SerializedObject(asset)
        .FindProperty("m_RenderPipelineSettings.maximumWaterDecalCount");
    Assert.IsNotNull(limit, path);
    Assert.GreaterOrEqual(
        limit.intValue, ControllerConstant("RuntimeWaterDecalCount"), path);
}
```

- [ ] **Step 2: Run the asset tests and verify RED**

```sh
/Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode \
  -testFilter WakeAssetTests \
  -testResults /tmp/lotusim-packet-controller-red.xml \
  -logFile /tmp/lotusim-packet-controller-red.log
```

Expected: the packet shader field/calibrations and decal-count constant are
absent, and the current prefab still contains `wakeExtentInHulls: 6`.

- [ ] **Step 3: Add the fixed packet state and calibration**

In `NativeFoamWakeController`, add only these serialized values and constants:

```csharp
[SerializeField] Shader wavePacketShader;
[SerializeField] float packetLifetime = 9f;
[SerializeField] float packetFadeStart = 7f;
[SerializeField] float packetMinSpacing = 0.10f;
[SerializeField] float packetMaxSpacing = 0.20f;
[SerializeField] float packetAmplitudeScale = 0.4f;
[SerializeField] float maxPacketAmplitude = 0.016f;

const int PacketPoolSize = 32;
const int RuntimeWaterDecalCount = PacketPoolSize + 3;
static readonly Vector2Int PacketResolution = new Vector2Int(128, 128);
static readonly int LateralOffsetId =
    Shader.PropertyToID("_WakeLateralOffset");
static readonly int CrestHalfLengthId =
    Shader.PropertyToID("_WakeCrestHalfLength");

sealed class WavePacket
{
    public GameObject Object;
    public WaterDecal Decal;
    public MaterialPropertyBlock Properties;
    public Vector3 Origin;
    public Vector3 Forward;
    public float Speed;
    public float Wavelength;
    public float BirthTime;
    public bool Active;
}
```

Add `_wavePacketMaterial`, `_wavePackets`, `_nextWavePacket`, and
`_packetDistance` fields. Allocate the shared material, the 32 classes,
property blocks, GameObjects, and WaterDecals in `Start`/`MakeWavePacketPool`.
Each packet decal starts inactive, uses `PacketResolution`, realtime updates,
the shared packet material, zero foam dimmers, and zero amplitude.

Extend the existing validation so invalid lifetime/fade/spacing/amplitude or a
missing `wavePacketShader` disables the controller through the existing
explicit error path. Require:

```csharp
packetLifetime > 0f &&
packetFadeStart >= 0f && packetFadeStart < packetLifetime &&
packetMinSpacing > 0f && packetMaxSpacing >= packetMinSpacing &&
packetAmplitudeScale > 0f && maxPacketAmplitude > 0f
```

- [ ] **Step 4: Emit packets by distance with frame interpolation**

Call packet advancement once per `Update`, and skip emission on a teleport or
below `minSpeed`. Use the previous and current boat positions and directions:

```csharp
void EmitWavePackets(
    Vector3 previousPosition, Vector3 currentPosition,
    Vector3 previousForward, Vector3 currentForward,
    float distance, float deltaTime, float now, bool teleported)
{
    if (teleported)
    {
        _packetDistance = 0f;
        return;
    }
    if (!WakeMath.ShouldEmitWakePacket(
        false, _speed, minSpeed, distance)) return;

    float spacing = WakeMath.WakePacketSpacing(
        _speed, packetMinSpacing, packetMaxSpacing);
    float carried = Mathf.Repeat(_packetDistance, spacing);
    int count = WakeMath.WakePacketEmissionCount(
        carried, distance, spacing, out float remainder);
    float first = spacing - carried;
    for (int i = 0; i < count; ++i)
    {
        float fraction = Mathf.Clamp01((first + i * spacing) / distance);
        Vector3 origin = Vector3.Lerp(
            previousPosition, currentPosition, fraction);
        origin.y = _water.transform.position.y;
        Vector3 heading = Vector3.Slerp(
            previousForward, currentForward, fraction).normalized;
        float birthTime = now - (1f - fraction) * deltaTime;
        EmitWavePacket(origin, heading, _speed, birthTime);
    }
    _packetDistance = remainder;
}
```

In `Update`, save `previousPosition = _lastPosition` and
`previousForward = _smoothedForward` before `UpdateKelvinWake` replaces the
smoothed direction. After the near-field update, call
`UpdateWavePackets(Time.time)` and then `EmitWavePackets(previousPosition,
_boat.position, previousForward, forward, distance, dt, Time.time,
teleported)`. Keep the existing final assignments to `_lastPosition` and the
foam update order.

`EmitWavePacket` reuses `_wavePackets[_nextWavePacket]`, captures the four
values, derives wavelength and footprint through `WakeMath`, sets
`regionSize`, activates the object, then advances the circular index modulo
32. It performs no allocation.

- [ ] **Step 5: Advance packets independently in world space**

Implement the update loop with captured data only:

```csharp
void UpdateWavePackets(float now)
{
    foreach (WavePacket packet in _wavePackets)
    {
        if (!packet.Active) continue;
        float age = now - packet.BirthTime;
        if (age >= packetLifetime)
        {
            packet.Active = false;
            packet.Decal.amplitude = 0f;
            packet.Object.SetActive(false);
            continue;
        }

        Vector2 travel = WakeMath.CuspGroupDisplacement(packet.Speed, age);
        Vector3 centre = packet.Origin + packet.Forward * travel.y;
        float yaw = Mathf.Atan2(
            packet.Forward.x, packet.Forward.z) * Mathf.Rad2Deg;
        packet.Object.transform.SetPositionAndRotation(
            centre, Quaternion.Euler(0f, yaw, 0f));

        float baseAmplitude = WakeMath.WaveAmplitude(
            packet.Speed, waveReadabilityGain, maxWaveAmplitude);
        packet.Decal.amplitude = WakeMath.WakePacketAmplitude(
            baseAmplitude, packetAmplitudeScale, maxPacketAmplitude) *
            WakeMath.WakePacketFade(
                travel.magnitude, hullLength, age,
                packetFadeStart, packetLifetime);
        packet.Properties.Clear();
        packet.Properties.SetVector(
            RegionSizeId,
            new Vector4(
                packet.Decal.regionSize.x,
                packet.Decal.regionSize.y, 0f, 0f));
        packet.Properties.SetFloat(LateralOffsetId, travel.x);
        packet.Properties.SetFloat(WavelengthId, packet.Wavelength);
        packet.Properties.SetFloat(
            CrestHalfLengthId, 0.5f * packet.Decal.regionSize.y);
        packet.Decal.SetPropertyBlock(packet.Properties);
    }
}
```

At emission, the footprint is sized once with
`WakeMath.WakePacketFootprint(speed, packetLifetime, wavelength, hullLength)`.
Do not resize it while the packet ages.

- [ ] **Step 6: Shorten the near field and remove turn extinction**

Change the prefab/default `wakeExtentInHulls` to `2f`. Remove `_yawRate`,
`_lastYaw`, their update calculations, the `CurvatureFade` multiplication, the
`WakeMath.CurvatureFade` method, and its test. Keep the existing two-second
amplitude release and pose smoothing; call `ApplyKelvinState(_waveAmplitude)`.

Extend `OnEnable`, `OnDisable`, and `OnDestroy` across the packet pool and its
shared material. On enable, advance the pool immediately so packets that aged
out while effects were disabled cannot flash for one frame.

- [ ] **Step 7: Serialize the approved prefab values without touching foam**

Add this shader reference beside the existing two:

```yaml
wavePacketShader: {fileID: 4800000, guid: d942a30b8e39466d9df10fa4c623bed1, type: 3}
```

Set:

```yaml
wakeExtentInHulls: 2
packetLifetime: 9
packetFadeStart: 7
packetMinSpacing: 0.1
packetMaxSpacing: 0.2
packetAmplitudeScale: 0.4
maxPacketAmplitude: 0.016
```

Confirm the foam block is byte-for-byte unchanged from `HEAD^` before
committing.

- [ ] **Step 8: Update the runtime description**

Replace only the wake paragraph in `README.md`: describe the `2 L` analytic
near field, 32 distance-emitted world-space cusp packets, nine-second history,
and unchanged persistent central foam. Retain the existing `WakeTest` and
focused-editor instructions.

- [ ] **Step 9: Run math and asset tests GREEN**

```sh
/Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode \
  -testResults /tmp/lotusim-packet-controller-green.xml \
  -logFile /tmp/lotusim-packet-controller-green.log
rg -n 'test-run|result=|failed=|passed=' \
  /tmp/lotusim-packet-controller-green.xml
if rg -n 'error CS|Shader error|Exception' \
  /tmp/lotusim-packet-controller-green.log; then exit 1; fi
```

Expected: all selected tests pass, the prefab reports 35 decals and the three
HDRP assets report limits of at least 35.

- [ ] **Step 10: Commit the bounded history**

```sh
git add Assets/Scripts/Regatta/NativeFoamWakeController.cs \
  Assets/Scripts/Regatta/WakeMath/WakeMath.cs \
  Assets/Tests/Editor/WakeMathTests.cs \
  Assets/Tests/Editor/WakeAssetTests.cs \
  Assets/models/focus_v2/focus_v2.prefab README.md
git diff --cached --check
git commit -S -m "feat(wake): retain emitted waves through manoeuvres"
```

---

### Task 4: Full build and behavioural acceptance

**Files:**
- Verify: every file changed in Tasks 1-3
- Verify scene: `Assets/Scenes/WakeTest.unity`
- Verify build: `Builds/Regatta.app` (generated and ignored)
- Modify after successful verification:
  `docs/superpowers/specs/2026-08-01-convected-wake-history-design.md`

**Interfaces:**
- Consumes the complete hybrid wake.
- Produces recorded automated and visual evidence; no runtime interface.

- [ ] **Step 1: Run the complete EditMode suite**

```sh
/Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode \
  -testResults /tmp/lotusim-convected-wake-editmode.xml \
  -logFile /tmp/lotusim-convected-wake-editmode.log
rg -n 'test-run|result=|failed=|passed=' \
  /tmp/lotusim-convected-wake-editmode.xml
if rg -n 'error CS|Shader error|FAIL|Exception' \
  /tmp/lotusim-convected-wake-editmode.log; then exit 1; fi
```

Expected: `failed="0"` and no project-caused error in the log. Read the XML;
the Unity process exit code alone is insufficient.

- [ ] **Step 2: Build the macOS player**

```sh
/Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app/Contents/MacOS/Unity \
  -batchmode -quit -projectPath "$PWD" \
  -executeMethod BuildRegatta.Build \
  -logFile /tmp/lotusim-convected-wake-build.log
rg -n 'Succeeded|Build completed|error CS|Shader error|BuildFailedException' \
  /tmp/lotusim-convected-wake-build.log
test -d Builds/Regatta.app
```

Expected: the player build succeeds, the shader is retained through its prefab
reference, and `Builds/Regatta.app` remains ignored.

- [ ] **Step 3: Run the focused visual scenario**

Launch and focus the editor:

```sh
open -na /Applications/Unity/Hub/Editor/6000.3.21f1/Unity.app --args \
  -projectPath "$PWD"
osascript -e 'tell application "Unity" to activate'
```

Open `Assets/Scenes/WakeTest.unity`, enter PlayMode, and observe at least 44
seconds: ramp `0-8 s`, straight run `8-28 s`, turn start at `28 s`, and more
than six seconds of manoeuvre history. Capture one straight-run frame around
`25 s` and one frame after `36 s`.

Accept only if every item holds:

- the accepted central foam density, width, and length are unchanged;
- at `0.35 m/s`, transverse detail remains but the field no longer reads as
  concentric semicircles;
- divergent packets form readable, softly windowed arms rather than a hard V;
- pre-turn waves remain in world space for several seconds while the hull turns;
- no fixed `2 L` or historical-packet rectangle is visible;
- packets appear continuously rather than in periodic bursts;
- crests remain centimetre-scale and below the visible hull height;
- Game view time advances while Unity is focused and the Console stays clean.

If one criterion fails, return to the smallest responsible task. Change one
physical/readability coefficient at a time and rerun the focused tests before
another visual attempt; do not change foam values or introduce a new topology.

- [ ] **Step 4: Record evidence and clean generated state**

Append an `Implementation outcome` section to the design spec containing the
test count, build size/result, observed decal count, the two capture paths, and
the final unchanged foam values. Remove any temporary visual harness and its
`.meta`, and restore Unity-generated settings not intentionally part of the
change.

Then verify:

```sh
git diff --check
git status --short --branch
git diff -- Assets/models/focus_v2/focus_v2.prefab
```

Expected: only the intended implementation and the evidence section remain;
no `Library`, `Logs`, `Builds`, temporary harness, generated `link.xml`, or
unrelated ProjectSettings file is staged.

- [ ] **Step 5: Commit the verification record**

```sh
git add docs/superpowers/specs/2026-08-01-convected-wake-history-design.md
git diff --cached --check
git commit -S -m "docs: record convected wake verification"
git log -5 --show-signature --oneline
git status --short --branch
```

Expected: four signed commits after the signed design/plan boundary and a clean
worktree. Do not push.
