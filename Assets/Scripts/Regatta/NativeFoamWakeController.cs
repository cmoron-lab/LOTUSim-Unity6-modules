// Copyright (c) 2026 Cyril Moron — EPL-2.0
// Drives one HDRP water decal per boat, carrying the analytic Kelvin wake of
// Assets/Shaders/WakeDecal.shader: V-arms, transverse train, bow hump and foam
// all come out of that single decal, so there is exactly one decal object per
// hull and nothing here has to choreograph individual crests.
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

public class NativeFoamWakeController : MonoBehaviour
{
    // ponytail: a single shared decal window per boat fits the current
    // single-boat scenario; a fleet needs one shared anchor (fleet centroid),
    // not one per boat -- WaterSurface only has one decalRegionAnchor.

    // Serialized rather than Shader.Find: the reference is what pulls the
    // shader into a player build, and "LOTUSim/WakeDecal" only exists in this
    // project so there is nothing to resolve at runtime anyway.
    public Shader wakeShader;

    public float refSpeed = 0.8f;      // m/s at which the wake is fully developed
    public float minSpeed = 0.04f;     // m/s below which nothing is drawn
    public float maxSpeed = 12.5f;     // m/s teleport cutoff (0.25 m per 20 ms frame)
    public float hullLength = 1.8f;    // m, waterline length; scales every hull feature

    public float speedSmoothing = 0.15f;  // s, time constant of the speed estimate
    public float poseSmoothing = 0.25f;   // s, time constant of the decal pose

    public float minTrailLength = 2f;  // m of wake astern at minSpeed
    public float maxTrailLength = 8f;  // m of wake astern at refSpeed

    public float maxDeformation = 0.06f;  // m of crest height at refSpeed
    public float maxSurfaceFoam = 0.75f;  // WaterDecal.surfaceFoamDimmer at refSpeed
    public float maxDeepFoam = 0.5f;      // WaterDecal.deepFoamDimmer at refSpeed

    const float BowMargin = 0.8f;          // m of footprint ahead of the stem
    const float TrailLengthStep = 0.5f;    // m, footprint quantum (see WakeMath.Quantize)
    const float WaterDecalWindowSize = 30f;  // m, the boat-anchored decal region
    const float PoseSnapDistance = 5f;     // m past which smoothing is abandoned
    static readonly Vector2Int DecalResolution = new Vector2Int(256, 512);

    // Shader property ids, matching Assets/Shaders/WakeDecal.shader.
    static readonly int RegionSizeId = Shader.PropertyToID("_WakeRegionSize");
    static readonly int HullAxisId = Shader.PropertyToID("_WakeHullAxis");
    static readonly int BowMarginId = Shader.PropertyToID("_WakeBowMargin");
    static readonly int HullLengthId = Shader.PropertyToID("_WakeHullLength");
    static readonly int WavelengthId = Shader.PropertyToID("_WakeWavelength");

    Transform _boat;
    Transform _bow;
    ActuatorAnimator _animator;
    WaterSurface _water;
    GameObject _decalObject;
    WaterDecal _decal;
    MaterialPropertyBlock _properties;
    Vector3 _lastPosition;
    Vector3 _smoothPosition;
    Vector3 _forward;
    float _smoothYaw;
    float _speed;
    float _trailLength;
    float _lastYaw;
    float _yawRate;       // deg/s, smoothed — true sim rate (timeScale-invariant)

    void Start()
    {
        if (wakeShader == null || refSpeed <= 0f || minSpeed < 0f ||
            maxSpeed <= 0f || hullLength <= 0f ||
            speedSmoothing < 0f || poseSmoothing < 0f ||
            minTrailLength <= 0f || maxTrailLength < minTrailLength ||
            maxDeformation < 0f ||
            maxSurfaceFoam < 0f || maxSurfaceFoam > 1f ||
            maxDeepFoam < 0f || maxDeepFoam > 1f)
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

        _lastPosition = _boat.position;
        _forward = CurrentForward(_boat.right);
        _smoothYaw = Mathf.Atan2(_forward.x, _forward.z) * Mathf.Rad2Deg;
        _trailLength = WakeMath.Quantize(
            WakeMath.WakeLength(0f, refSpeed, minTrailLength, maxTrailLength),
            TrailLengthStep);
        _smoothPosition = FootprintCentre(BowOnWater(), _forward);

        MakeWakeDecal();
        AnchorWaterDecalWindow();
        ApplyPose();
        ApplyWakeState(0f);

        // ponytail: disable after a full Start rather than skip building the
        // decal, so a later re-enable (RenderBudget toggling fx back on) needs
        // no re-init path -- the teleport rejection in Update() already absorbs
        // the stale _lastPosition from time spent disabled.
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
            _speed = Mathf.Lerp(_speed, instant,
                WakeMath.SmoothingBlend(Time.deltaTime, speedSmoothing));
        }

        _forward = CurrentForward(
            distance > 0f ? delta / distance : _forward);

        // Turn dimming: the analytic Kelvin wake is authored stationary in the
        // hull frame, so it is only meaningful on a straight run. In a turn it
        // would otherwise paint the full circle of transverse arcs instantly
        // (the "giant arcs" seen at mark roundings). Fade it with curvature —
        // the angle turned over one trail length: dim from ~14 deg, gone past
        // ~57 deg. Both rates derive from scaled dt, so the ratio is the true
        // sim curvature at any timeScale.
        float yawNow = Mathf.Atan2(_forward.x, _forward.z) * Mathf.Rad2Deg;
        float instantYawRate = Time.deltaTime > 0f
            ? Mathf.Abs(Mathf.DeltaAngle(_lastYaw, yawNow)) / Time.deltaTime
            : 0f;
        _lastYaw = yawNow;
        _yawRate = Mathf.Lerp(_yawRate, instantYawRate,
            WakeMath.SmoothingBlend(Time.deltaTime, poseSmoothing));

        float strength = _speed >= minSpeed
            ? WakeMath.WakeStrength(_speed, refSpeed)
            : 0f;
        if (strength > 0f && _speed > minSpeed)
        {
            float curvature = _trailLength * _yawRate * Mathf.Deg2Rad / _speed;
            strength *= 1f - Mathf.Clamp01((curvature - 0.25f) / 0.75f);
        }

        SmoothPose();
        ResizeFootprint();
        ApplyPose();
        ApplyWakeState(strength);
    }

    void MakeWakeDecal()
    {
        // Root level, not a child of the hull: the whole point of the smoothed
        // node is that it does NOT inherit the raw pose stream. Being at the
        // root also keeps DecalScaleMode.InheritFromHierarchy at scale 1.
        _decalObject = new GameObject("KelvinWake");
        _decal = _decalObject.AddComponent<WaterDecal>();
        _decal.resolution = DecalResolution;
        _decal.material = new Material(wakeShader) { name = "KelvinWake" };
        // Realtime rather than a throttled RequestUpdate: Texture2DAtlas.NeedsUpdate
        // returns false for a slot it has never seen, so after any atlas relayout
        // an on-demand decal would composite an uninitialised slot until the next
        // request. Realtime is self-healing, and since the shader is a pure
        // function of its uniforms the redraw is byte-identical between frames --
        // it cannot be a flicker source, only a (negligible, 256x512) cost.
        _decal.updateMode = CustomRenderTextureUpdateMode.Realtime;
        _properties = new MaterialPropertyBlock();
        _properties.SetFloat(BowMarginId, BowMargin);
        _properties.SetFloat(HullLengthId, hullLength);
        _decal.SetPropertyBlock(_properties);
    }

    void AnchorWaterDecalWindow()
    {
        // The window follows the SMOOTHED node, never the raw hull: HDRP snaps
        // the region centre to whole foam texels (WaterSurface.UpdateDecalRegion),
        // so a hull pose that jitters by more than half a texel flips the entire
        // world-space foam and deformation grid back and forth every frame.
        _water.decalRegionAnchor = _decalObject.transform;
        _water.decalRegionSize =
            new Vector2(WaterDecalWindowSize, WaterDecalWindowSize);
        if (_water.foamResolution < WaterSurface.WaterDecalRegionResolution.Resolution1024)
            _water.foamResolution = WaterSurface.WaterDecalRegionResolution.Resolution1024;
        if (_water.deformationRes < WaterSurface.WaterDecalRegionResolution.Resolution1024)
            _water.deformationRes = WaterSurface.WaterDecalRegionResolution.Resolution1024;
    }

    void SmoothPose()
    {
        Vector3 target = FootprintCentre(BowOnWater(), _forward);
        float targetYaw = Mathf.Atan2(_forward.x, _forward.z) * Mathf.Rad2Deg;

        if ((target - _smoothPosition).sqrMagnitude >
            PoseSnapDistance * PoseSnapDistance)
        {
            // A respawn or a rejected teleport: crawling there would drag the
            // wake across the whole course.
            _smoothPosition = target;
            _smoothYaw = targetYaw;
            return;
        }

        float blend = WakeMath.SmoothingBlend(Time.deltaTime, poseSmoothing);
        _smoothPosition = Vector3.Lerp(_smoothPosition, target, blend);
        _smoothYaw = Mathf.LerpAngle(_smoothYaw, targetYaw, blend);
    }

    void ResizeFootprint()
    {
        float wanted = WakeMath.Quantize(
            WakeMath.WakeLength(
                _speed, refSpeed, minTrailLength, maxTrailLength),
            TrailLengthStep);
        if (Mathf.Approximately(wanted, _trailLength))
            return;
        _trailLength = wanted;
    }

    void ApplyPose()
    {
        Vector2 footprint = WakeMath.KelvinFootprint(
            _trailLength, BowMargin, hullLength);
        _decal.regionSize = footprint;
        _decalObject.transform.SetPositionAndRotation(
            _smoothPosition, Quaternion.Euler(0f, _smoothYaw, 0f));

        Vector3 forward = _decalObject.transform.forward;
        Vector3 right = _decalObject.transform.right;
        _properties.SetVector(RegionSizeId,
            new Vector4(footprint.x, footprint.y, 0f, 0f));
        _properties.SetVector(HullAxisId,
            new Vector4(forward.x, forward.z, right.x, right.z));
        _properties.SetFloat(WavelengthId,
            WakeMath.TransverseWavelength(_speed));
        _decal.SetPropertyBlock(_properties);
    }

    void ApplyWakeState(float strength)
    {
        _decal.amplitude = maxDeformation * strength;
        _decal.surfaceFoamDimmer = maxSurfaceFoam * strength;
        _decal.deepFoamDimmer = maxDeepFoam * strength;
    }

    // Centre of the footprint: the stem sits BowMargin short of its fore edge.
    Vector3 FootprintCentre(Vector3 bow, Vector3 forward) =>
        bow - forward * (0.5f * (_trailLength + BowMargin) - BowMargin);

    Vector3 BowOnWater()
    {
        Vector3 bow = _bow.position;
        bow.y = _water.transform.position.y;
        return bow;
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

    // The decal lives outside this GameObject's hierarchy, so it has to be
    // switched by hand -- otherwise RenderBudget's fx-off would leave it
    // painting foam at the last pose forever.
    void OnEnable()
    {
        if (_decalObject != null) _decalObject.SetActive(true);
    }

    void OnDisable()
    {
        if (_decalObject != null) _decalObject.SetActive(false);
    }

    void OnDestroy()
    {
        if (_decal != null && _decal.material != null)
            Destroy(_decal.material);
        if (_decalObject != null) Destroy(_decalObject);
    }
}
