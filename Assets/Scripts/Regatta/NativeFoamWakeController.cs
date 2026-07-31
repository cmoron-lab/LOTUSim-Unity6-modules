// Copyright (c) 2026 Cyril Moron — EPL-2.0
using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

public class NativeFoamWakeController : MonoBehaviour
{
    // ponytail: a single shared decal window per boat fits the current
    // single-boat scenario; a fleet needs one shared anchor (fleet centroid),
    // not one per boat -- WaterSurface only has one decalRegionAnchor.
    public float refSpeed = 0.8f;
    public float minSpeed = 0.04f;
    public float maxSpeed = 12.5f;   // teleport cutoff: 0.25 m per 20 ms frame
    public float smoothing = 0.15f;
    public float maxDimmer = 0.75f;

    // Wake foam decal: one rectangle trailing the hull, most of it astern,
    // a small overshoot ahead of the bow to merge into the bow wave.
    public Vector2 wakeRegionSize = new Vector2(8f, 16f);
    public float wakeAheadOfBow = 2f;
    public Vector2Int wakeResolution = new Vector2Int(256, 512);

    // Bow wave deformer decal: unchanged footprint from the legacy deformer.
    public Vector2 bowWaveSize = new Vector2(1f, 2f);
    public float bowWaveDepth = 0.12f;
    public float bowWaveElevation = 0.1f;

    const int BowWaveResolution = 64;    // matches the legacy migration's fixed atlas slot for small deformers
    const float BowWaveAftOffset = 0.35f; // fraction of bowWaveSize.y the wave sits aft of the bow tip
    const float WaterDecalWindowSize = 30f; // metres; the shared per-boat decal region on the WaterSurface

    // Migration shader property names, replicated from HDRP's own legacy
    // foam-generator and deformer migration steps (see HDRP package,
    // Runtime/Water/WaterDecal/Legacy/) -- see BuildFoamMaterial/
    // BuildBowWaveMaterial below.
    const string TypeProperty = "_TYPE";
    const string AffectDeformationProperty = "_AffectDeformation";
    const string AffectFoamProperty = "_AffectFoam";
    const string BlendDistanceProperty = "_Blend_Distance";
    const string ElevationProperty = "_Elevation";
    const float ShaderTypeRectangle = 1f; // migration shader's shape code: 0 round, 1 rectangular, 2 bow wave, 3 shore wave, 4 texture
    const float ShaderTypeBowWave = 2f;

    Transform _boat;
    Transform _bow;
    ActuatorAnimator _animator;
    WaterSurface _water;
    GameObject _wakeDecalObject;
    WaterDecal _wakeDecal;
    GameObject _bowWaveDecalObject;
    WaterDecal _bowWaveDecal;
    Vector3 _lastPosition;
    Vector3 _forward;
    float _speed;

    void Start()
    {
        if (refSpeed <= 0f || minSpeed < 0f || maxSpeed <= 0f ||
            smoothing < 0f || maxDimmer < 0f || maxDimmer > 1f ||
            wakeRegionSize.x <= 0f || wakeRegionSize.y <= 0f ||
            wakeAheadOfBow < 0f || wakeAheadOfBow > wakeRegionSize.y ||
            wakeResolution.x <= 0 || wakeResolution.y <= 0 ||
            bowWaveSize.x <= 0f || bowWaveSize.y <= 0f ||
            bowWaveDepth < 0f || bowWaveElevation < 0f)
        {
            Debug.LogError(
                "NativeFoamWakeController: invalid calibration — disabling.");
            enabled = false;
            return;
        }

        _boat = transform.parent ? transform.parent : transform;
        _bow = FindPart(_boat, "BowNose");
        _animator = _boat.GetComponent<ActuatorAnimator>();
        _water = FindFirstObjectByType<WaterSurface>();
        if (_bow == null || _water == null)
        {
            Debug.LogError(
                "NativeFoamWakeController: BowNose or WaterSurface " +
                "missing — disabling.");
            enabled = false;
            return;
        }

        Shader migrationShader = FindMigrationShader();
        if (migrationShader == null)
        {
            Debug.LogError(
                "NativeFoamWakeController: water decal migration shader " +
                "unreachable — disabling.");
            enabled = false;
            return;
        }

        AnchorWaterDecalWindow();
        MakeWakeDecal(migrationShader);
        MakeBowWaveDecal(migrationShader);

        _lastPosition = _boat.position;
        _forward = CurrentForward(_boat.right);
        UpdateWakeDecal(_forward, 0f);
        UpdateBowWaveDecal(_forward, 0f);

        // ponytail: disable after a full Start rather than skip building the
        // decal objects, so a later re-enable (RenderBudget toggling fx back on)
        // needs no re-init path -- the teleport rejection in Update() already
        // absorbs the stale _lastPosition from time spent disabled.
        if (!RenderBudget.EffectsEnabled)
            gameObject.SetActive(false);
    }

    void Update()
    {
        Vector3 delta = _boat.position - _lastPosition;
        _lastPosition = _boat.position;
        delta.y = 0f;

        float distance = delta.magnitude;
        float instant = WakeMath.MotionSpeed(
            distance, Time.deltaTime, maxSpeed);
        if (distance > 0f && instant <= 0f)   // rejected as a teleport
        {
            // Keep _speed: a rejected sample is a missing measurement, not a stop.
            // Zeroing it extinguished the foam whenever the renderer fell behind
            // the pose stream, and the boat then read as physically stopped.
            distance = 0f;
        }
        else
        {
            float blend = smoothing > 0f
                ? Mathf.Clamp01(Time.deltaTime / smoothing)
                : 1f;
            _speed = Mathf.Lerp(_speed, instant, blend);
        }

        _forward = CurrentForward(
            distance > 0f ? delta / distance : _forward);
        float strength = _speed >= minSpeed
            ? WakeMath.WakeStrength(_speed, refSpeed)
            : 0f;

        UpdateWakeDecal(_forward, strength);
        UpdateBowWaveDecal(_forward, strength);
    }

    // Resolves the migration shader HDRP's own legacy foam-generator and
    // deformer components use to rebuild themselves as a WaterDecal.
    // WaterSystemRuntimeResources DOES ship in Player builds -- HDRP's own
    // water system reads it every frame with no UNITY_EDITOR guard (see
    // HDRenderPipeline.WaterSystem.cs: `m_RuntimeResources =
    // GraphicsSettings.GetRenderPipelineSettings<WaterSystemRuntimeResources>();`
    // in the WaterSystem constructor). But the type is `internal` to
    // Unity.RenderPipelines.HighDefinition.Runtime with no InternalsVisibleTo
    // grant for Assembly-CSharp, so it cannot be named here -- reflection is
    // the only way to call the generic accessor with that type argument.
    // Shader.Find was ruled out: the shader's ShaderGraph "Path" is
    // "HDRP/Water", the exact same value shared by Water.shadergraph and
    // Water Decal.shadergraph -- Shader.Find("HDRP/Water") could silently
    // resolve to either of those instead.
    static Shader FindMigrationShader()
    {
        Type resourcesType = Type.GetType(
            "UnityEngine.Rendering.HighDefinition.WaterSystemRuntimeResources, " +
            "Unity.RenderPipelines.HighDefinition.Runtime");
        if (resourcesType == null) return null;

        MethodInfo accessor = typeof(GraphicsSettings).GetMethod(
            "GetRenderPipelineSettings", BindingFlags.Public | BindingFlags.Static);
        object resources = accessor
            ?.MakeGenericMethod(resourcesType)
            .Invoke(null, null);
        if (resources == null) return null;

        return resourcesType
            .GetProperty("waterDecalMigrationShader")
            ?.GetValue(resources) as Shader;
    }

    void AnchorWaterDecalWindow()
    {
        _water.decalRegionAnchor = transform;
        _water.decalRegionSize =
            new Vector2(WaterDecalWindowSize, WaterDecalWindowSize);
        if (_water.foamResolution < WaterSurface.WaterDecalRegionResolution.Resolution1024)
            _water.foamResolution = WaterSurface.WaterDecalRegionResolution.Resolution1024;
        if (_water.deformationRes < WaterSurface.WaterDecalRegionResolution.Resolution1024)
            _water.deformationRes = WaterSurface.WaterDecalRegionResolution.Resolution1024;
    }

    void MakeWakeDecal(Shader migrationShader)
    {
        _wakeDecalObject = new GameObject("WakeDecal");
        _wakeDecalObject.transform.SetParent(_boat, false);
        _wakeDecal = _wakeDecalObject.AddComponent<WaterDecal>();
        _wakeDecal.regionSize = wakeRegionSize;
        _wakeDecal.resolution = wakeResolution;
        // Realtime: parented to a moving boat, the atlas slot must be
        // re-rendered every frame, not once at load like a static decal.
        _wakeDecal.updateMode = CustomRenderTextureUpdateMode.Realtime;
        _wakeDecal.material = BuildFoamMaterial(migrationShader, _wakeDecalObject.name);
        _wakeDecal.surfaceFoamDimmer = 0f;
        _wakeDecal.deepFoamDimmer = 0f;
    }

    void MakeBowWaveDecal(Shader migrationShader)
    {
        _bowWaveDecalObject = new GameObject("BowWaveDecal");
        _bowWaveDecalObject.transform.SetParent(_boat, false);
        _bowWaveDecal = _bowWaveDecalObject.AddComponent<WaterDecal>();
        _bowWaveDecal.regionSize = bowWaveSize;
        _bowWaveDecal.resolution =
            new Vector2Int(BowWaveResolution, BowWaveResolution);
        _bowWaveDecal.updateMode = CustomRenderTextureUpdateMode.Realtime;
        _bowWaveDecal.material = BuildBowWaveMaterial(migrationShader, _bowWaveDecalObject.name);
        _bowWaveDecal.amplitude = 0f;
        _bowWaveDecal.surfaceFoamDimmer = 0f;
        _bowWaveDecal.deepFoamDimmer = 0f;
        _bowWaveDecal.enabled = false;
    }

    // Replicates the legacy foam-generator migration's ConvertToDecal step
    // for a Rectangle-type foam generator: disable deformation, hard-edged
    // rectangle (no blend falloff), shape code 1.
    Material BuildFoamMaterial(Shader migrationShader, string name)
    {
        var material = new Material(migrationShader) { name = name };
        material.SetFloat(AffectDeformationProperty, 0f);
        material.SetFloat(TypeProperty, ShaderTypeRectangle);
        material.SetVector(BlendDistanceProperty, Vector4.zero);
        return material;
    }

    // Replicates the legacy deformer migration's Awake step for a BowWave-type
    // deformer: disable foam, shape code 2, and bake the elevation-to-amplitude
    // ratio the legacy code computed from the deformer's own serialized
    // amplitude -- bowWaveDepth is that same reference amplitude here.
    Material BuildBowWaveMaterial(Shader migrationShader, string name)
    {
        var material = new Material(migrationShader) { name = name };
        material.SetFloat(AffectFoamProperty, 0f);
        material.SetFloat(TypeProperty, ShaderTypeBowWave);
        material.SetFloat(
            ElevationProperty, ElevationRatio(bowWaveElevation, bowWaveDepth));
        return material;
    }

    // Same divide-by-zero guard as the legacy deformer migration's
    // `bowWaveElevation / (amplitude != 0.0f ? amplitude : 1)`.
    static float ElevationRatio(float elevation, float depth) =>
        depth != 0f ? elevation / depth : elevation;

    void UpdateWakeDecal(Vector3 forward, float strength)
    {
        Vector3 bow = _bow.position;
        bow.y = _water.transform.position.y;
        Vector3 center = bow -
            forward * (wakeRegionSize.y * 0.5f - wakeAheadOfBow);
        _wakeDecalObject.transform.SetPositionAndRotation(
            center, Quaternion.LookRotation(forward, Vector3.up));
        _wakeDecal.surfaceFoamDimmer = maxDimmer * strength;
    }

    void UpdateBowWaveDecal(Vector3 forward, float strength)
    {
        if (strength <= 0f)
        {
            _bowWaveDecal.enabled = false;
            return;
        }

        Vector3 bow = _bow.position;
        bow.y = _water.transform.position.y;
        _bowWaveDecalObject.transform.SetPositionAndRotation(
            bow - forward * (BowWaveAftOffset * bowWaveSize.y),
            Quaternion.LookRotation(-forward, Vector3.up));
        _bowWaveDecal.amplitude = -bowWaveDepth * strength;
        _bowWaveDecal.enabled = true;
    }

    Vector3 CurrentForward(Vector3 fallback)
    {
        Vector3 forward =
            _animator != null ? _animator.BowAxis : Vector3.zero;
        forward.y = 0f;
        if (forward.sqrMagnitude <= 1e-6f)
        {
            forward = fallback;
            forward.y = 0f;
        }
        return forward.sqrMagnitude > 1e-6f
            ? forward.normalized
            : Vector3.right;
    }

    static Transform FindPart(Transform root, string name)
    {
        if (root.name == name) return root;
        foreach (Transform child in root)
        {
            Transform hit = FindPart(child, name);
            if (hit != null) return hit;
        }
        return null;
    }

    void OnDisable()
    {
        if (_wakeDecal != null) _wakeDecal.surfaceFoamDimmer = 0f;
        if (_bowWaveDecal != null) _bowWaveDecal.enabled = false;
    }

    void OnDestroy()
    {
        if (_wakeDecalObject != null) Destroy(_wakeDecalObject);
        if (_bowWaveDecalObject != null) Destroy(_bowWaveDecalObject);
    }
}
