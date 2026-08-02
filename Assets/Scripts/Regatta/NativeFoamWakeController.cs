// Copyright (c) 2026 Cyril Moron — EPL-2.0
// Two HDRP foam stamps leave a persistent world-space trail. The wake carries
// no analytical water deformation: at regatta speed it looked geometric.
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

public class NativeFoamWakeController : MonoBehaviour
{
    // ponytail: one WaterSurface anchor supports the current single-boat
    // scenario; a fleet needs an explicit shared-region design.
    [SerializeField] Shader foamStampShader;
    [SerializeField] float refSpeed = 0.8f;
    [SerializeField] float minSpeed = 0.04f;
    [SerializeField] float maxSpeed = 12.5f;
    [SerializeField] float speedSmoothing = 0.15f;
    [SerializeField] Vector2 sternFoamSize = new Vector2(0.40f, 0.75f);
    // Full injection from 0.27 m/s is deliberate: the regatta camera needs a
    // readable central trail throughout the measured 0.28-0.52 m/s range.
    [SerializeField] float sternFoamDimmer = 3f;
    [SerializeField] Vector2 bowFoamSize = new Vector2(0.28f, 0.50f);
    [SerializeField] float bowFoamDimmer = 1.2f;
    [SerializeField] float foamWindowSize = 14f;
    [SerializeField] float anchorSmoothing = 0.25f;
    [SerializeField, Range(0.05f, 1f)] float foamPersistence = 0.7f;

    static readonly Vector2Int FoamResolution = new Vector2Int(64, 64);

    Transform _boat;
    Transform _bow;
    ActuatorAnimator _animator;
    WaterSurface _water;
    Material _foamMaterial;
    WaterDecal _sternFoam;
    WaterDecal _bowFoam;
    GameObject _regionAnchorObject;
    Vector3 _lastPosition;
    Vector3 _forward;
    float _speed;

    void Start()
    {
        if (refSpeed <= 0f || minSpeed <= 0f || maxSpeed <= minSpeed ||
            speedSmoothing < 0f ||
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
        if (foamStampShader == null)
        {
            Debug.LogError(
                "NativeFoamWakeController: foam shader missing — disabling.");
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
        _sternFoam = MakeFoamStamp("NativeSternFoam", sternFoamSize);
        _bowFoam = MakeFoamStamp("NativeBowFoam", bowFoamSize);
        AnchorDecalWindow();

        _lastPosition = _boat.position;
        _forward = CurrentForward(_boat.right);
        UpdateFoam(_forward, 0f);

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

        _forward = CurrentForward(
            !teleported && distance > 0f ? delta / distance : _forward);
        UpdateRegionAnchor(dt, teleported);
        float foamStrength = !teleported && _speed >= minSpeed
            ? WakeMath.SpeedFactor(_speed, refSpeed)
            : 0f;
        UpdateFoam(_forward, foamStrength);
        _lastPosition = _boat.position;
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
        _water.foamCurrentInfluence = 0f;
        if (_water.foamResolution <
            WaterSurface.WaterDecalRegionResolution.Resolution1024)
        {
            _water.foamResolution =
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

    void OnDisable()
    {
        if (_sternFoam != null)
            _sternFoam.surfaceFoamDimmer = 0f;
        if (_bowFoam != null)
            _bowFoam.surfaceFoamDimmer = 0f;
    }

    void OnDestroy()
    {
        if (_regionAnchorObject != null) Destroy(_regionAnchorObject);
        if (_sternFoam != null) Destroy(_sternFoam.gameObject);
        if (_bowFoam != null) Destroy(_bowFoam.gameObject);
        if (_foamMaterial != null) Destroy(_foamMaterial);
    }
}
