# Readable V Wake Design

## Goal

Make `focus_v2` generate a clearly readable pair of diverging hull waves while
making its foam trail look less like a powered-boat wake.

## Design

Keep `NativeFoamWakeController` as the only wake implementation. Its existing
port and starboard stamps already travel aft along a 19.5-degree Kelvin angle.
Those same `WaterDecal` instances will use the existing deformation-capable
material and receive a per-decal amplitude, producing one repeatedly emitted
pair of outward-moving wave crests without another shader or decal pool.

Add one serialized physical calibration value, `crestWaveDepth`, defaulting to
0.08 m. The crest amplitude follows the existing speed strength and lifetime
fade, and returns to zero whenever the crest stops or the effect is disabled.
Each elliptical stamp is oriented along its own branch of the V for stronger
camera readability.

Reduce the three foam injection levels by roughly one third and raise the foam
fade rate from 0.22 to 0.30. The foam remains visible but becomes narrower in
time and less bright; no foam geometry, shader shape, or global water setup is
changed.

## Files

- `Assets/Scripts/Regatta/NativeFoamWakeController.cs`: crest deformation,
  branch orientation, validation, and cleanup.
- `Assets/models/focus_v2/focus_v2.prefab`: serialize the wave and foam
  calibration.
- `Assets/Tests/Editor/WakeAssetTests.cs`: protect the prefab calibration and
  the positive crest depth.

## Verification

First add an EditMode asset test that fails against the current prefab. Then
implement the controller and prefab changes, run the complete EditMode suite,
and run `WakeTest` with Unity in the foreground. The visual acceptance criteria
are a visible animated V made of two diverging crests, a clearly present but
lighter and shorter-lived foam trail, and no new runtime errors.

## Deliberate Limit

This produces one moving crest pair per emission cycle, not a simultaneous
multi-row Kelvin wave train. Add a bounded decal pool only if the focused visual
test shows that a single pair cannot remain readable from the regatta camera.
