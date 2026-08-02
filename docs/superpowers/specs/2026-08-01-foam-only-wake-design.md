# Focus V2 Foam-Only Wake Design

**Decision:** replace the analytical Kelvin field and convected wave packets
with a persistent foam-only wake.

## Why

At the scenario's usual `0.3 m/s`, the deep-water wavelength is about six
centimetres. Making that deformation readable at game scale required minimum
spacing and amplitude exaggeration; during low-speed manoeuvres those repeated
analytical shapes appeared as concentric arcs and a rigid triangle. This is a
limit of the decal model, not a remaining calibration problem.

The foam trail already writes into HDRP's persistent world-space foam buffer.
It therefore records the travelled path through turns without following the
boat as a fixed shape.

## Runtime design

- Keep one subtle bow foam stamp and one stronger stern foam stamp.
- Remove all water deformation, the hull-following Kelvin decal, and the pool
  of 32 wave-packet decals.
- Increase stern injection enough to remain readable at regatta speed.
- Increase HDRP foam persistence so the central trail fades progressively over
  several hull lengths.
- Disable HDRP's global foam-texture scrolling: it follows one ocean
  orientation and cannot retain each emitted segment's heading.
- Keep the existing speed measurement, teleport rejection, decal-region
  anchor, and render-budget control.

The controller owns exactly two runtime water decals. A multi-boat scenario
still requires an explicit shared decal-region design.

## Visual acceptance

- At about `0.3 m/s`, the central trail is clearly visible and continuous.
- During a turn, the previous trail remains in world water and bends naturally;
  no triangle or concentric wave arcs rotate with the hull.
- Foam detail erodes in place instead of streaming along one fixed world axis.
- Stopping the boat lets the trail fade progressively.
- The bow contribution remains lighter than the stern contribution.

This supersedes the wave-field portions of the earlier physical and convected
wake designs; those files remain as historical records.

## Implementation outcome

Accepted in the live Regatta visual run on 2026-08-02. At the scenario's usual
low speed, the stronger stern contribution leaves a continuous central trail,
the bow contribution stays lighter, and earlier foam remains anchored through
turns. The `3.0` stern gain intentionally reaches full HDRP injection around
`0.27 m/s`; speed still controls whether foam is emitted, while persistence
records the travelled path.
