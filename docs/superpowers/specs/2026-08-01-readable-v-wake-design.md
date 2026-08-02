# Physically Grounded Focus V2 Wake Design

> Superseded by the [foam-only wake design](2026-08-01-foam-only-wake-design.md).
> Retained as a historical record.

**Status:** approved on 2026-08-01 after the visual rejection of the moving
crest-pair implementation.

## Goal

Give the one-metre `focus_v2` a readable wake whose structure follows ship-wave
physics: a continuous, low Kelvin wave field plus a separate, persistent central
foam trail. Slight amplification is allowed for the regatta camera, but every
calibration must retain a physical meaning and a hard bound.

## Why the current model is rejected

The current controller moves one port/starboard decal pair away from the stern,
then restarts it every `0.35-0.8 s`. The pair writes both deformation and foam at
up to `0.25 m` deformation amplitude. In the focused visual test this produced:

- isolated waves appearing in pulses and collapsing quickly;
- crests two or three times higher than the visible hull;
- a geometric foam V with an empty centre;
- a shorter and weaker central trail than the previously accepted wake.

This is a model defect, not a calibration defect. HDRP deformation is evaluated
from the decals visible in the current frame and is not persistent like its foam
buffer, so moving a single deformation pair cannot become a continuous wave
train through parameter tuning.

## Physical regime

The source-of-truth model describes a `0.995 m` watercraft. The scenario's
measured speed is normally `0.28-0.52 m/s`, with `0.35 m/s` as the WakeTest
cruise speed. For hull length `L`, speed `U`, and gravity `g = 9.81 m/s^2`:

```text
Fr       = U / sqrt(g L)
lambda_t = 2 pi U^2 / g
lambda_c = 2 lambda_t / 3
```

This gives `Fr = 0.09-0.17`, transverse wavelengths of `0.05-0.17 m`, and cusp
wavelengths of `0.03-0.12 m`. This is a low-Froude displacement regime: the
transverse system dominates, while divergent waves are secondary. The classical
Kelvin half-angle `asin(1/3) = 19.47 degrees` remains the outer bound, not a
bright ridge that must always be visible.

The references behind the model are:

- Rabaud and Moisy, *Ship wakes: Kelvin or Mach angle?*:
  <https://arxiv.org/abs/1304.2653>
- Pethiyagoda et al., *Kelvin wake pattern at small Froude numbers*:
  <https://arxiv.org/abs/2009.04073>
- Keen et al., *GPU based synthetic scene generation for maritime
  environments*, which separates the Kelvin height field from the turbulent
  wake and preserves time history for higher-fidelity manoeuvres:
  <https://ori.ox.ac.uk/media/5790/keen2010gpu.pdf>

## Decision

Keep `NativeFoamWakeController` as the only runtime wake owner, but separate its
outputs into two mechanisms.

### Continuous Kelvin deformation

Restore the existing analytic Kelvin shader mathematics from Git history, not
the rejected combined implementation. One smoothed `WaterDecal` evaluates the
complete wave field every frame:

- deformation only; its shader has `_AffectFoam = 0`;
- actual hull length `L = 0.995 m`;
- a `6 L` footprint aft plus a small bow margin;
- real `lambda_t`, without the former fixed `0.22 m` wavelength floor;
- transverse and divergent phases from the analytic Kelvin solution;
- direct HDRP decal UV mapping (`x` across, `y` along); the historical extra
  axis swap rotated the whole field 90 degrees off the stern;
- divergent weight multiplied by `smoothstep(0.10, 0.30, Fr)` so the Focus V2
  is transverse-dominant at race speed;
- spatial decay proportional to `1 / sqrt(1 + x/L)` and a soft footprint edge;
- no foam output and no highlighted V boundary.

The WaterSurface decal region becomes `14 m` square at resolution `1024`. This
is about `1.37 cm` per destination texel: enough to retain the `7.8 cm`
transverse wavelength at the nominal `0.35 m/s` while leaving room for the
six-metre wake footprint. The shader keeps derivative-based band limiting and
fades wavelengths the destination grid cannot resolve rather than aliasing
them.

The deformation amplitude uses the gravity length rather than a reference-speed
percentage:

```text
amplitude = min(0.04 m, 2.5 U^2 / g)
```

`2.5` is the single readability coefficient. It does not claim hull-specific
CFD accuracy; it slightly amplifies the correct speed scaling. The `0.04 m` cap
prevents a fast or discontinuous pose from producing a wave taller than the
visible hull. At `0.35 m/s`, the decal amplitude is about `3.1 cm`.

The bow hump is part of this same continuous height field. The separate moving
bow deformation stamp is removed, preventing two wave systems from adding at
the stem.

### Persistent turbulent foam

Foam remains in HDRP's world-space persistent buffer and never comes from the
Kelvin deformation decal:

- one stern stamp leaves the main trajectory trail;
- one smaller bow stamp adds local disturbance at the waterline;
- the port/starboard moving crest stamps are removed;
- the stern footprint is widened modestly relative to the current `0.30 m`
  brush, and its injection remains linear with `U / refSpeed` because the
  persistent buffer already integrates injection over travelled distance;
- `foamPersistence = 0.45` preserves the previously accepted scene-level trail
  length; the initial `0.22` implementation was visibly too short;
- foam intensity is deliberately stronger than strict scale realism so the
  course remains readable, but stays clamped to HDRP's native `[0, 1]` dimmer.

The result is not a white triangle. The central turbulent trail carries the
trajectory, while the continuous transverse wave field gives the area inside
the Kelvin wedge its structure. At this Froude number, foam on both outer arms
would be a visual convention for a much faster vessel.

## Motion and lifecycle

The controller continues to derive horizontal speed from pose deltas, smooth it,
and reject samples above the teleport threshold.

On straight motion, the analytic field is steady in the smoothed hull frame,
which is the correct constant-speed Kelvin solution. During a turn, define the
angle swept over one wake length as:

```text
curvature = wakeExtent * yawRate / max(U, minSpeed)
```

Keep full deformation below `0.25 rad` and fade it to zero by `1 rad`. This
prevents the whole analytic pattern from rotating into an instant giant arc.
The world-anchored foam remains visible through the turn and records the actual
route.

When the boat stops, deformation releases smoothly over approximately `2 s`
instead of disappearing in one frame; persistent foam continues to attenuate
normally. On a rejected teleport, the analytic decal snaps to the new pose and
the foam stamps do not bridge the discontinuity.

This design does not preserve a fully convected wave history through tight
turns. That would require multiple historical height fields or a dispersive GPU
solver. Add it only if the straight-run field and curvature fade pass the visual
gate but the manoeuvre transition remains conspicuously wrong.

## Components and data flow

```text
boat pose
  -> smoothed horizontal speed, heading, and yaw rate
  -> Fr, wavelengths, amplitude, curvature fade
  -> analytic WaterDecal             -> current-frame water deformation
  -> stern and bow foam WaterDecals  -> persistent world-space foam buffer
```

Runtime ownership stays bounded to one controller, one material per effect, one
Kelvin decal, two foam decals, and one WaterSurface region anchor. No decal pool,
particle system, new package, CFD asset pipeline, or fluid solver is introduced.

## Errors

Invalid hull length, speed thresholds, amplitude cap, region size, foam sizes,
or persistence disables the controller with an explicit error. Missing
`BowNose`, `WaterSurface`, Kelvin shader, or foam shader does the same. There is
no silent fallback to the rejected moving-crest implementation.

## Verification

Implementation starts with failing EditMode tests for:

- Froude number and transverse/cusp wavelength at representative speeds;
- gravity-scaled amplitude and its `0.04 m` cap;
- Kelvin footprint dimensions and curvature fade;
- prefab serialization of `0.995 m`, both shader references, and restored foam
  persistence;
- absence of the rejected `crestWaveDepth` calibration.

Then run the complete EditMode suite and the existing player build gate. The
focused `WakeTest` scene remains the behavioural acceptance test and must run for
at least the ramp, straight leg, and first turn.

Accept only if:

- waves are continuous rather than emitted in pulses;
- nominal crests stay around centimetre scale and never exceed the `4 cm` cap;
- transverse waves fill the visual wake field without a hard geometric V;
- the central foam trail is clearly readable and at least as long as before the
  rejected change;
- tight turns do not rotate the complete field into giant arcs;
- stopping and pose discontinuities produce no abrupt wall or connecting line;
- the Console contains no new error and the focused editor keeps advancing.
