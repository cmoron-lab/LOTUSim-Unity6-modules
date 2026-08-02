# Convected Focus V2 Wake History Design

> Superseded by the [foam-only wake design](2026-08-01-foam-only-wake-design.md).
> Retained as a historical record.

**Status:** approved on 2026-08-01 after visual review of the single-field
Kelvin wake.

## Goal

Keep the accepted central foam unchanged while correcting two defects in the
hull-wave rendering:

- the complete wave field is attached to the boat and disappears as soon as a
  turn triggers its curvature guard;
- at the scenario's usual low speed, the almost exclusive transverse component
  reads as concentric semicircles instead of a legible sailing wake.

The result must retain the physical speed scaling established in
`2026-08-01-readable-v-wake-design.md`, with controlled amplification for the
regatta camera rather than another eye-tuned animation.

## Evidence and root cause

The two user captures match the current implementation exactly.
`NativeFoamWakeController` owns one `6 L` analytic `WaterDecal`, positions and
rotates it from the current hull pose, and multiplies its amplitude by
`WakeMath.CurvatureFade`. A tight turn therefore removes the whole field in one
frame. Its fixed rectangle also makes the visible wake end at a constant
distance.

At the nominal `0.35 m/s`, the Focus V2 has `Fr ~= 0.11`. The shader multiplies
the divergent system by `smoothstep(0.10, 0.30, Fr)`, leaving almost only the
transverse fronts. Transverse dominance at low Froude number is physical, but
the current near-total suppression exaggerates it into the observed circular
pattern. Both divergent and transverse waves remain part of the low-Froude
Kelvin wake.

References:

- Pethiyagoda et al., *Kelvin wake pattern at small Froude numbers*:
  <https://arxiv.org/abs/2009.04073>
- Keen et al., *GPU based synthetic scene generation for maritime
  environments*, especially the convectively recomputed time history used for
  manoeuvres:
  <https://ori.ox.ac.uk/media/5790/keen2010gpu.pdf>

## Decision

Use a hybrid deformation model: a short hull-local near field followed by a
bounded history of world-space cusp-wave packets. Do not change the foam path,
materials, dimensions, intensity, persistence, or ownership.

### Near field

Keep the existing analytic Kelvin decal, but limit its aft extent to `2 L`.
It supplies a continuous bow disturbance and the first transverse fronts close
to the hull, where following the current pose is appropriate. Remove the
curvature-driven extinction: the smaller field can follow the boat without
rotating a six-metre triangle through the water.

The divergent multiplier becomes:

```text
divergent_gain = lerp(0.35, 1, smoothstep(0.10, 0.30, Fr))
```

The transverse system remains dominant at race speed; the `0.35` floor only
gives the divergent system enough contrast to stop the near field reading as
perfect concentric arcs. No outer arm emits foam.

### Convected wave packets

`NativeFoamWakeController` owns a fixed ring buffer of 32 deformation-only
`WaterDecal` packets. A packet captures the interpolated world position,
heading, speed, wavelength, and emission time. Later boat motion cannot change
those captured values.

Emission is driven by travelled distance, not a timer:

```text
spacing = clamp(0.75 lambda_t, 0.10 m, 0.20 m)
```

If a frame crosses more than one spacing interval, emission points are
interpolated along the measured movement. This prevents frame-rate-dependent
gaps and the periodic pulses of the rejected moving-crest implementation.

Each packet draws the port and starboard cusp crests together and convects them
in the water using the deep-water group velocity at the Kelvin cusp. For the
captured boat speed `U`, packet age `t`, captured forward `f`, and captured
right `r`, the two crest centres are:

```text
centre_port      = origin + (U/3)t f - (sqrt(2)U/6)t r
centre_starboard = origin + (U/3)t f + (sqrt(2)U/6)t r
```

Relative to a straight-running boat, this produces the classical Kelvin cusp
arms while allowing already-emitted waves to keep moving independently through
a turn. The shader windows each crest to a short, softly feathered wavefront;
it does not draw a complete circle or a hard wedge boundary.

Packets live for `9 s`, the midpoint of the approved `8-10 s` interval. For the
existing gravity-scaled amplitude `A`, each packet uses:

```text
packet_amplitude = min(0.016 m, 0.4 A)
packet_fade      = rsqrt(1 + group_distance / L)
                   * (1 - smoothstep(7 s, 9 s, age))
```

This keeps distant waves readable without returning to the former
decimetre-scale crests.

Each packet uses a `128 x 128` decal tile and a footprint sized once from its
captured speed and nine-second maximum propagation. The pool contains 32 packet
decals plus one near-field decal and the two existing foam decals: 35 active
water decals, below the configured HDRP limit of 48. The pool is fixed; no
runtime allocation occurs after startup.

## Components and data flow

`NativeFoamWakeController` remains the only runtime owner. It measures motion,
updates the short near field and foam stamps, advances the packet ring buffer,
and emits interpolated packets. There is no new manager or public abstraction.

`WakeMath` gains only pure calculations for emission spacing, cusp group
displacement, packet amplitude, and age fade. These calculations are testable
without rendering.

A dedicated deformation-only packet shader renders the paired cusp crests.
The existing Kelvin shader remains responsible only for the short analytic
near field. Both use shared physical inputs from the controller.

```text
boat pose delta
  -> smoothed speed and heading
  -> short analytic near field
  -> distance accumulator
       -> interpolated packet emission
       -> captured pose, speed, wavelength, birth time
       -> world-space group propagation and age fade
  -> unchanged bow and stern foam stamps
```

## Lifecycle and errors

- **Turn:** existing packets retain their captured frame and continue to
  propagate; the near field follows the current bow.
- **Stop:** packet emission stops, the near field releases over the existing
  two-second interval, and active packets finish their normal lifetime.
- **Teleport:** no packets are emitted across the rejected displacement; the
  distance accumulator resets, while valid older packets dissipate normally.
- **Disable/destroy:** all packet decals are disabled or destroyed together
  with the existing runtime-created materials and objects.
- **Invalid setup:** a missing packet shader or invalid lifetime, spacing, or
  amplitude calibration disables the controller with an explicit error. There
  is no fallback to the hull-attached `6 L` field.

## Rejected alternatives

Passing an entire historic polyline to one shader would reduce the decal count,
but requires a per-pixel search over track segments and creates harder-to-test
segment transitions. A persistent render-texture wave solver would model
dispersion more generally, but adds numerical stability, scrolling, and GPU
resource lifecycle concerns that this single-boat scenario does not need.

The fixed packet pool reuses HDRP's existing `WaterDecal` path and stops at the
first architecture that preserves history within the current rendering budget.

## Verification

Implementation begins with failing EditMode tests for:

- distance-based spacing at the representative `0.35`, `0.52`, and `0.76 m/s`
  speeds;
- cusp group displacement on both sides of a captured heading;
- packet amplitude cap and nine-second fade;
- teleport and stop behaviour without bridge emissions;
- prefab serialization of the new shader and calibrations;
- the fixed pool remaining within the configured 48-decal budget.

Then run the complete EditMode suite and the existing macOS player build gate.
The focused `WakeTest` scene must cover the ramp, a straight leg, the first
turn, and at least six seconds after that turn. The Unity Game view must remain
focused so scenario time advances.

Accept only if:

- the central foam remains visually unchanged;
- the nominal low-speed wake contains readable divergent structure rather than
  a sequence of concentric semicircles;
- waves emitted before a turn remain in world space and dissipate gradually;
- wake length follows the approved lifetime and speed instead of a fixed
  triangular footprint;
- emission is continuous, with no periodic appearance of isolated crests;
- no crest returns to the former hull-scale height;
- active water decals never exceed 35 and the Console reports no new error.

## Implementation outcome

Implemented and verified on 2026-08-01. The first focused visual run proved
that the packet history was correctly world-anchored, but also isolated the
remaining concentric fronts to the analytic near field. The transverse branch
is now retained around the hull and faded from `0.90 L` to `1.35 L` astern of
the bow; the divergent near field and convected cusp packets carry the visible
wake beyond it.

Final evidence:

- EditMode: `83/83` passing in
  `/tmp/lotusim-wake-delivery-editmode.xml`, with no C# or shader error;
- macOS player: `148 MB`, `0` errors, `348` existing warnings, successful in
  `/tmp/lotusim-wake-delivery-build.log`;
- focused straight run at `t=25.00 s`: `32/32` active packets, plus the near
  field and two foam stamps for the maximum of 35 active water decals;
- focused turn at `t=36.02 s`: `31/32` active packets spanning captured yaw
  values from `90.0` to `135.8` degrees, rather than following the current
  hull as one field;
- visual captures:
  `/tmp/lotusim-wake-final2-straight.png` and
  `/tmp/lotusim-wake-final2-turn.png`;
- clean shutdown after the visual run, with no lifecycle exception.

The serialized foam configuration remains unchanged:
`sternFoamSize = (0.40, 0.75)`, `sternFoamDimmer = 2`,
`bowFoamSize = (0.28, 0.50)`, `bowFoamDimmer = 1.2`,
`foamWindowSize = 14`, and `foamPersistence = 0.45`.
