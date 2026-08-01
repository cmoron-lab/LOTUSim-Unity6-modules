// Copyright (c) 2026 Cyril Moron — EPL-2.0
// A continuous Kelvin height field carries the hull waves; two small HDRP
// stamps inject the separate, persistent bow and stern foam trail.
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

public class NativeFoamWakeController : MonoBehaviour
{
    // ponytail: one WaterSurface anchor supports the current single-boat
    // scenario; a fleet needs an explicit shared-region design.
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
    [SerializeField] Vector2 sternFoamSize = new Vector2(0.40f, 0.75f);
    [SerializeField] float sternFoamDimmer = 2f;
    [SerializeField] Vector2 bowFoamSize = new Vector2(0.28f, 0.50f);
    [SerializeField] float bowFoamDimmer = 1.2f;
    [SerializeField] float foamWindowSize = 14f;
    [SerializeField] float anchorSmoothing = 0.25f;
    [SerializeField, Range(0.05f, 1f)] float foamPersistence = 0.22f;

    static readonly Vector2Int FoamResolution = new Vector2Int(64, 64);
    static readonly Vector2Int KelvinResolution = new Vector2Int(512, 512);
    static readonly int RegionSizeId = Shader.PropertyToID("_WakeRegionSize");
    static readonly int BowMarginId = Shader.PropertyToID("_WakeBowMargin");
    static readonly int HullLengthId = Shader.PropertyToID("_WakeHullLength");
    static readonly int WavelengthId = Shader.PropertyToID("_WakeWavelength");
    static readonly int FroudeId = Shader.PropertyToID("_WakeFroude");

    Transform _boat;
    Transform _bow;
    ActuatorAnimator _animator;
    WaterSurface _water;
    Material _foamMaterial;
    Material _kelvinMaterial;
    WaterDecal _kelvinWake;
    WaterDecal _sternFoam;
    WaterDecal _bowFoam;
    GameObject _kelvinWakeObject;
    GameObject _regionAnchorObject;
    MaterialPropertyBlock _kelvinProperties;
    Vector3 _lastPosition;
    Vector3 _smoothedPosition;
    Vector3 _smoothedForward;
    float _lastYaw;
    float _smoothedYaw;
    float _yawRate;
    float _speed;
    float _waveAmplitude;

    void Start()
    {
        if (hullLength <= 0f || refSpeed <= 0f || minSpeed <= 0f ||
            maxSpeed <= minSpeed || speedSmoothing < 0f || poseSmoothing < 0f ||
            waveRelease <= 0f || waveReadabilityGain <= 0f ||
            maxWaveAmplitude <= 0f || wakeExtentInHulls <= 0f ||
            bowMarginInHulls < 0f ||
            sternFoamSize.x <= 0f || sternFoamSize.y <= 0f ||
            sternFoamDimmer <= 0f ||
            bowFoamSize.x <= 0f || bowFoamSize.y <= 0f ||
            bowFoamDimmer <= 0f || foamWindowSize <= 0f ||
            anchorSmoothing < 0f ||
            foamPersistence <= 0f || foamPersistence > 1f)
        {
            Debug.LogError(
                "NativeFoamWakeController: invalid calibration — disabling.");
            enabled = false;
            return;
        }
        if (foamStampShader == null || kelvinWakeShader == null)
        {
            Debug.LogError(
                "NativeFoamWakeController: foam or Kelvin shader " +
                "missing — disabling.");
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

        _foamMaterial = new Material(foamStampShader) { name = "WakeFoamStamp" };
        _foamMaterial.SetFloat("_AffectDeformation", 0f);
        _kelvinMaterial = new Material(kelvinWakeShader) { name = "KelvinWake" };

        MakeKelvinWake();
        _sternFoam = MakeFoamStamp("NativeSternFoam", sternFoamSize);
        _bowFoam = MakeFoamStamp("NativeBowFoam", bowFoamSize);
        AnchorDecalWindow();

        _lastPosition = _boat.position;
        _smoothedForward = CurrentForward(_boat.right);
        _lastYaw = Mathf.Atan2(
            _smoothedForward.x, _smoothedForward.z) * Mathf.Rad2Deg;
        _smoothedYaw = _lastYaw;
        _smoothedPosition = KelvinTarget(_smoothedForward);
        ApplyKelvinPose();
        ApplyKelvinState(0f);
        UpdateFoam(_smoothedForward, 0f);

        if (!RenderBudget.EffectsEnabled)
            gameObject.SetActive(false);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        Vector3 delta = _boat.position - _lastPosition;
        delta.y = 0f;
        float distance = delta.magnitude;
        float measuredSpeed = WakeMath.MotionSpeed(distance, dt, maxSpeed);
        bool teleported = distance > 0f && measuredSpeed <= 0f;
        if (!teleported)
        {
            _speed = Mathf.Lerp(
                _speed,
                measuredSpeed,
                WakeMath.SmoothingBlend(dt, speedSmoothing));
        }

        Vector3 forward = CurrentForward(
            !teleported && distance > 0f
                ? delta / distance
                : _smoothedForward);
        float yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        _yawRate = teleported || dt <= 0f
            ? 0f
            : Mathf.DeltaAngle(_lastYaw, yaw) / dt;

        UpdateRegionAnchor(dt, teleported);
        UpdateKelvinWake(forward, yaw, dt, teleported);
        float foamStrength = !teleported && _speed >= minSpeed
            ? WakeMath.SpeedFactor(_speed, refSpeed)
            : 0f;
        UpdateFoam(forward, foamStrength);

        _lastPosition = _boat.position;
        _lastYaw = yaw;
    }

    void MakeKelvinWake()
    {
        _kelvinWakeObject = new GameObject("KelvinWake");
        _kelvinWake = _kelvinWakeObject.AddComponent<WaterDecal>();
        _kelvinWake.resolution = KelvinResolution;
        _kelvinWake.updateMode = CustomRenderTextureUpdateMode.Realtime;
        _kelvinWake.regionSize = WakeMath.KelvinFootprint(
            hullLength, wakeExtentInHulls, bowMarginInHulls);
        _kelvinWake.material = _kelvinMaterial;
        _kelvinWake.amplitude = 0f;
        _kelvinWake.surfaceFoamDimmer = 0f;
        _kelvinWake.deepFoamDimmer = 0f;
        _kelvinProperties = new MaterialPropertyBlock();
        _kelvinWake.SetPropertyBlock(_kelvinProperties);
    }

    WaterDecal MakeFoamStamp(string name, Vector2 size)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var decal = go.AddComponent<WaterDecal>();
        decal.resolution = FoamResolution;
        decal.updateMode = CustomRenderTextureUpdateMode.Realtime;
        decal.regionSize = size;
        decal.material = _foamMaterial;
        decal.amplitude = 0f;
        decal.surfaceFoamDimmer = 0f;
        decal.deepFoamDimmer = 0f;
        return decal;
    }

    void AnchorDecalWindow()
    {
        _regionAnchorObject = new GameObject("WakeDecalAnchor");
        _regionAnchorObject.transform.position = BoatOnWater();
        _water.decalRegionAnchor = _regionAnchorObject.transform;
        _water.decalRegionSize = new Vector2(foamWindowSize, foamWindowSize);
        _water.foamPersistenceMultiplier = foamPersistence;
        if (_water.foamResolution <
            WaterSurface.WaterDecalRegionResolution.Resolution1024)
        {
            _water.foamResolution =
                WaterSurface.WaterDecalRegionResolution.Resolution1024;
        }
        if (_water.deformationRes <
            WaterSurface.WaterDecalRegionResolution.Resolution1024)
        {
            _water.deformationRes =
                WaterSurface.WaterDecalRegionResolution.Resolution1024;
        }
    }

    void UpdateRegionAnchor(float dt, bool teleported)
    {
        Vector3 target = BoatOnWater();
        _regionAnchorObject.transform.position = teleported
            ? target
            : Vector3.Lerp(
                _regionAnchorObject.transform.position,
                target,
                WakeMath.SmoothingBlend(dt, anchorSmoothing));
    }

    void UpdateKelvinWake(
        Vector3 forward, float yaw, float dt, bool teleported)
    {
        Vector3 target = KelvinTarget(forward);
        float poseBlend = WakeMath.SmoothingBlend(dt, poseSmoothing);
        if (teleported)
        {
            _smoothedPosition = target;
            _smoothedYaw = yaw;
        }
        else
        {
            _smoothedPosition = Vector3.Lerp(
                _smoothedPosition, target, poseBlend);
            _smoothedYaw = Mathf.LerpAngle(_smoothedYaw, yaw, poseBlend);
        }
        _smoothedForward = forward;
        ApplyKelvinPose();

        Vector2 footprint = _kelvinWake.regionSize;
        float bowMargin = hullLength * bowMarginInHulls;
        float targetAmplitude = WakeMath.WaveAmplitude(
            _speed, waveReadabilityGain, maxWaveAmplitude);
        _waveAmplitude = targetAmplitude >= _waveAmplitude
            ? targetAmplitude
            : Mathf.Lerp(
                _waveAmplitude,
                targetAmplitude,
                WakeMath.SmoothingBlend(dt, waveRelease));
        float curvatureFade = WakeMath.CurvatureFade(
            footprint.y - bowMargin, _yawRate, _speed, minSpeed);
        ApplyKelvinState(_waveAmplitude * curvatureFade);
    }

    void ApplyKelvinPose()
    {
        _kelvinWakeObject.transform.SetPositionAndRotation(
            _smoothedPosition,
            Quaternion.Euler(0f, _smoothedYaw, 0f));
    }

    void ApplyKelvinState(float amplitude)
    {
        Vector2 footprint = _kelvinWake.regionSize;
        float bowMargin = hullLength * bowMarginInHulls;
        _kelvinWake.amplitude = amplitude;
        _kelvinProperties.Clear();
        _kelvinProperties.SetVector(
            RegionSizeId,
            new Vector4(footprint.x, footprint.y, 0f, 0f));
        _kelvinProperties.SetFloat(BowMarginId, bowMargin);
        _kelvinProperties.SetFloat(HullLengthId, hullLength);
        _kelvinProperties.SetFloat(
            WavelengthId,
            Mathf.Max(WakeMath.TransverseWavelength(_speed), 0.001f));
        _kelvinProperties.SetFloat(
            FroudeId,
            WakeMath.FroudeNumber(_speed, hullLength));
        _kelvinWake.SetPropertyBlock(_kelvinProperties);
    }

    Vector3 KelvinTarget(Vector3 forward)
    {
        Vector2 footprint = _kelvinWake.regionSize;
        float bowMargin = hullLength * bowMarginInHulls;
        return BowOnWater() -
            forward * (0.5f * footprint.y - bowMargin);
    }

    void UpdateFoam(Vector3 forward, float strength)
    {
        Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);
        _bowFoam.transform.SetPositionAndRotation(BowOnWater(), rotation);
        _bowFoam.surfaceFoamDimmer =
            WakeMath.FoamDimmer(bowFoamDimmer, strength);

        Vector3 stern = transform.position;
        stern.y = _water.transform.position.y;
        _sternFoam.transform.SetPositionAndRotation(stern, rotation);
        _sternFoam.surfaceFoamDimmer =
            WakeMath.FoamDimmer(sternFoamDimmer, strength);
    }

    Vector3 BoatOnWater()
    {
        Vector3 boat = _boat.position;
        boat.y = _water.transform.position.y;
        return boat;
    }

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

    void OnEnable()
    {
        if (_kelvinWakeObject != null)
            _kelvinWakeObject.SetActive(true);
    }

    void OnDisable()
    {
        if (_kelvinWakeObject != null)
            _kelvinWakeObject.SetActive(false);
        if (_sternFoam != null)
            _sternFoam.surfaceFoamDimmer = 0f;
        if (_bowFoam != null)
            _bowFoam.surfaceFoamDimmer = 0f;
    }

    void OnDestroy()
    {
        if (_kelvinWakeObject != null) Destroy(_kelvinWakeObject);
        if (_regionAnchorObject != null) Destroy(_regionAnchorObject);
        if (_sternFoam != null) Destroy(_sternFoam.gameObject);
        if (_bowFoam != null) Destroy(_bowFoam.gameObject);
        if (_foamMaterial != null) Destroy(_foamMaterial);
        if (_kelvinMaterial != null) Destroy(_kelvinMaterial);
    }
}
