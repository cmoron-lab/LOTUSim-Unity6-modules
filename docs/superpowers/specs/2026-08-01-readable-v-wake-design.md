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
0.25 m for deliberately exaggerated camera readability. The crest amplitude
follows the existing speed strength and lifetime fade, and returns to zero
whenever the crest stops or the effect is disabled.
Each elliptical stamp uses a 0.45 by 1 m footprint and is oriented along its
own branch of the V for stronger camera readability.

Use foam calibration multipliers `2.5`, `1.5`, and `1.2`, then clamp the value
sent to each HDRP decal to its native `[0,1]` dimmer range. Lower foam
persistence from `0.22` to `0.15`; HDRP defines lower persistence as a shorter
lifetime. The foam remains visible but cannot saturate into the previous solid
plume; no foam geometry, shader shape, or global water setup is changed.

## Files

- `Assets/Scripts/Regatta/NativeFoamWakeController.cs`: crest deformation,
  branch orientation, validation, and cleanup.
- `Assets/Scripts/Regatta/WakeMath/WakeMath.cs`: clamp the shared HDRP foam
  dimmer at its boundary.
- `Assets/models/focus_v2/focus_v2.prefab`: serialize the wave and foam
  calibration.
- `Assets/Tests/Editor/WakeAssetTests.cs`: protect the prefab calibration and
  the positive crest depth.
- `Assets/Tests/Editor/WakeMathTests.cs`: protect the HDRP dimmer cap.
- `README.md`: describe both bow and wake-crest deformation.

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
