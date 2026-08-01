// Copyright (c) 2026 Cyril Moron — EPL-2.0
// World-anchored wake: small foam stamps (WaterDecal + LOTUSim/WakeFoamStamp)
// inject into the WaterSurface's persistent, exponentially attenuated foam
// buffer, so the trail stays in the water behind the boat and fades there —
// the boat generates the wake, then the wake lives on its own.
// Crest arms and brush choreography ported from the production-validated
// 2023.1 controller; stamps are plain HDRP 17 WaterDecals (the legacy
// WaterFoamGenerator/WaterDeformer wrappers are deprecated shims whose
// migration material does not render in this project).
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

public class NativeFoamWakeController : MonoBehaviour
{
    // ponytail: four foam stamps per boat fit the current single-boat
    // scenario; revisit before exceeding HDRP's global water decal budget.
    public Shader foamStampShader;

    public float refSpeed = 0.8f;
    public float minSpeed = 0.04f;
    public float maxSpeed = 12.5f;   // teleport cutoff: 0.25 m per 20 ms frame
    public float minWakePeriod = 0.35f;
    public float maxWakePeriod = 0.8f;
    public float minWakeLength = 0.25f;
    public float maxWakeLength = 1.3f;
    public float wakeAngle = 19.5f;
    public Vector2 wakeBrushSize = new Vector2(0.45f, 1f);
    public float crestWaveDepth = 0.25f;
    public float maxDimmer = 2.5f;
    public float smoothing = 0.15f;
    public Vector2 sternFoamSize = new Vector2(0.30f, 0.60f);
    public float sternFoamDimmer = 1.5f;
    public Vector2 bowFoamSize = new Vector2(0.28f, 0.5f);
    public float bowFoamDimmer = 1.2f;
    public Vector2 bowWaveSize = new Vector2(1f, 2f);
    public float bowWaveDepth = 0.12f;
    public float foamWindowSize = 30f;      // m, boat-anchored foam/decal region
    public float anchorSmoothing = 0.25f;   // s, foam window follow lag
    [Range(0.05f, 1f)]
    public float foamPersistence = 0.15f;  // HDRP foam lifetime (lower = shorter trail)

    static readonly Vector2Int StampResolution = new Vector2Int(64, 64);

    Transform _boat;
    Transform _bow;
    ActuatorAnimator _animator;
    WaterSurface _water;
    Material _foamMaterial;    // _AffectDeformation = 0
    Material _deformMaterial;  // both affects, _DeformHeight = 1
    WaterDecal _portFoam;
    WaterDecal _starboardFoam;
    WaterDecal _sternFoam;
    WaterDecal _bowFoam;
    WaterDecal _bowWave;
    GameObject _anchorObject;
    Vector3 _lastPosition;
    Vector3 _forward;
    Vector3 _crestOrigin;
    Vector3 _crestForward;
    Vector3 _crestRight;
    float _speed;
    float _crestAge;
    float _crestPeriod;
    float _crestLength;
    float _crestStrength;
    bool _crestActive;

    void Start()
    {
        if (refSpeed <= 0f || minSpeed < 0f || maxSpeed <= 0f ||
            minWakePeriod <= 0f || maxWakePeriod < minWakePeriod ||
            minWakeLength < 0f || maxWakeLength < minWakeLength ||
            wakeAngle < 0f || wakeAngle >= 90f ||
            wakeBrushSize.x <= 0f || wakeBrushSize.y <= 0f ||
            crestWaveDepth < 0f ||
            maxDimmer < 0f || smoothing < 0f ||
            sternFoamSize.x <= 0f || sternFoamSize.y <= 0f ||
            sternFoamDimmer < 0f ||
            bowFoamSize.x <= 0f || bowFoamSize.y <= 0f ||
            bowFoamDimmer < 0f ||
            bowWaveSize.x <= 0f || bowWaveSize.y <= 0f ||
            bowWaveDepth < 0f ||
            foamWindowSize <= 0f || anchorSmoothing < 0f)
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
        if (_bow == null || _water == null || foamStampShader == null)
        {
            Debug.LogError(
                "NativeFoamWakeController: BowNose, WaterSurface or stamp " +
                "shader missing — disabling.");
            enabled = false;
            return;
        }

        _foamMaterial = new Material(foamStampShader) { name = "WakeFoamStamp" };
        _foamMaterial.SetFloat("_AffectDeformation", 0f);
        _deformMaterial = new Material(foamStampShader) { name = "WakeDeformStamp" };
        _deformMaterial.SetFloat("_DeformHeight", 1f);

        _portFoam = MakeStamp("FoamPort", wakeBrushSize, _deformMaterial);
        _starboardFoam = MakeStamp("FoamStarboard", wakeBrushSize, _deformMaterial);
        _sternFoam = MakeStamp("NativeSternFoam", sternFoamSize, _foamMaterial);
        _bowFoam = MakeStamp("NativeBowFoam", bowFoamSize, _foamMaterial);
        _bowWave = MakeStamp("NativeBowWave", bowWaveSize, _deformMaterial);
        AnchorFoamWindow();

        _lastPosition = _boat.position;
        _forward = CurrentForward(_boat.right);
        UpdateBowEffects(_forward, 0f);

        // ponytail: disable after a full Start rather than skip building the
        // stamps, so a later re-enable (RenderBudget toggling fx back on)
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
            StopCrest();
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
        FollowBoat();
        // Sqrt softens WakeMath's quadratic strength: foam injection per metre
        // already grows at low speed (dt-scaled), and a boat making 0.3 m/s
        // still leaves a clearly visible trail on the water.
        float strength = _speed >= minSpeed
            ? Mathf.Sqrt(WakeMath.WakeStrength(_speed, refSpeed))
            : 0f;

        if (strength > 0f)
        {
            if (!_crestActive || _crestAge >= _crestPeriod)
                BeginCrest(strength);
            UpdateCrest();
            _crestAge += Time.deltaTime;
        }
        else
            StopCrest();

        UpdateBowEffects(_forward, strength);
        UpdateSternFoam(_forward, strength);
    }

    WaterDecal MakeStamp(string name, Vector2 size, Material material)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var decal = go.AddComponent<WaterDecal>();
        decal.resolution = StampResolution;
        // Realtime rather than OnLoad: an on-demand slot that has never been
        // seen by the atlas composites uninitialised data (see the analytic
        // controller's notes); the stamp content is constant so the redraw is
        // byte-identical and cannot flicker.
        decal.updateMode = CustomRenderTextureUpdateMode.Realtime;
        decal.regionSize = size;
        decal.material = material;
        decal.amplitude = 0f;
        decal.surfaceFoamDimmer = 0f;
        decal.deepFoamDimmer = 0f;
        return decal;
    }

    // HDRP 17 computes decal/generator foam only inside the WaterSurface's
    // decal region (default: 200 m around the origin — a 0.12 m brush is a
    // fifth of a texel there). The window must follow the boat, smoothed;
    // HDRP snaps the region to whole foam texels so the persistent foam grid
    // stays world-stable.
    void AnchorFoamWindow()
    {
        _anchorObject = new GameObject("WakeFoamAnchor");
        _anchorObject.transform.position = _boat.position;
        _water.decalRegionAnchor = _anchorObject.transform;
        _water.decalRegionSize =
            new Vector2(foamWindowSize, foamWindowSize);
        // Owned here rather than in the scene: the trail length is part of
        // the wake behaviour, not of the ocean setup.
        _water.foamPersistenceMultiplier = foamPersistence;
        if (_water.foamResolution < WaterSurface.WaterDecalRegionResolution.Resolution1024)
            _water.foamResolution = WaterSurface.WaterDecalRegionResolution.Resolution1024;
        if (_water.deformationRes < WaterSurface.WaterDecalRegionResolution.Resolution1024)
            _water.deformationRes = WaterSurface.WaterDecalRegionResolution.Resolution1024;
    }

    void FollowBoat()
    {
        Vector3 target = _boat.position;
        target.y = _water.transform.position.y;
        float blend = anchorSmoothing > 0f
            ? Mathf.Clamp01(Time.deltaTime / anchorSmoothing)
            : 1f;
        _anchorObject.transform.position =
            Vector3.Lerp(_anchorObject.transform.position, target, blend);
    }

    void BeginCrest(float strength)
    {
        _crestOrigin = transform.position;
        _crestOrigin.y = _water.transform.position.y;
        _crestForward = _forward;
        _crestRight =
            Vector3.Cross(Vector3.up, _crestForward).normalized;
        _crestPeriod = WakeMath.WakePeriod(
            _speed, minWakePeriod, maxWakePeriod);
        _crestLength = WakeMath.WakeLength(
            _speed, refSpeed, minWakeLength, maxWakeLength);
        _crestStrength = strength;
        _crestAge = 0f;
        _crestActive = _crestPeriod > 0f;
    }

    void UpdateCrest()
    {
        float progress = Mathf.Clamp01(_crestAge / _crestPeriod);
        float distance = _crestLength * progress;
        Vector3 center = _crestOrigin - _crestForward * distance;
        float tangent = Mathf.Tan(wakeAngle * Mathf.Deg2Rad);
        Vector3 side = _crestRight * distance * tangent;
        Quaternion portRotation = Quaternion.LookRotation(
            (_crestForward + _crestRight * tangent).normalized,
            Vector3.up);
        Quaternion starboardRotation = Quaternion.LookRotation(
            (_crestForward - _crestRight * tangent).normalized,
            Vector3.up);

        _portFoam.transform.SetPositionAndRotation(
            center - side, portRotation);
        _starboardFoam.transform.SetPositionAndRotation(
            center + side, starboardRotation);

        float fade = Mathf.Lerp(
            0.25f, 1f, WakeMath.Fade(_crestAge, _crestPeriod));
        float dimmer = WakeMath.FoamDimmer(
            maxDimmer, _crestStrength * fade);
        _portFoam.surfaceFoamDimmer = dimmer;
        _starboardFoam.surfaceFoamDimmer = dimmer;
        float amplitude = crestWaveDepth * _crestStrength * fade;
        _portFoam.amplitude = amplitude;
        _starboardFoam.amplitude = amplitude;
    }

    void StopCrest()
    {
        _crestActive = false;
        if (_portFoam != null)
        {
            _portFoam.surfaceFoamDimmer = 0f;
            _portFoam.amplitude = 0f;
        }
        if (_starboardFoam != null)
        {
            _starboardFoam.surfaceFoamDimmer = 0f;
            _starboardFoam.amplitude = 0f;
        }
    }

    void UpdateBowEffects(Vector3 forward, float strength)
    {
        Vector3 bow = _bow.position;
        bow.y = _water.transform.position.y;
        Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);
        _bowFoam.transform.SetPositionAndRotation(bow, rotation);
        _bowFoam.surfaceFoamDimmer =
            WakeMath.FoamDimmer(bowFoamDimmer, strength);

        _bowWave.transform.SetPositionAndRotation(
            bow - forward * (0.35f * bowWaveSize.y), rotation);
        _bowWave.amplitude = bowWaveDepth * strength;
    }

    void UpdateSternFoam(Vector3 forward, float strength)
    {
        Vector3 stern = transform.position;
        stern.y = _water.transform.position.y;
        _sternFoam.transform.SetPositionAndRotation(
            stern, Quaternion.LookRotation(forward, Vector3.up));
        _sternFoam.surfaceFoamDimmer =
            WakeMath.FoamDimmer(sternFoamDimmer, strength);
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
        StopCrest();
        if (_sternFoam != null) _sternFoam.surfaceFoamDimmer = 0f;
        if (_bowFoam != null) _bowFoam.surfaceFoamDimmer = 0f;
        if (_bowWave != null) _bowWave.amplitude = 0f;
    }

    void OnDestroy()
    {
        if (_anchorObject != null) Destroy(_anchorObject);
        if (_foamMaterial != null) Destroy(_foamMaterial);
        if (_deformMaterial != null) Destroy(_deformMaterial);
    }
}
