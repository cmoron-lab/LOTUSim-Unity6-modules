// Copyright (c) 2026 Cyril Moron — EPL-2.0
// Pure motion arithmetic shared by the Unity water-wake implementations.
using UnityEngine;

public static class WakeMath
{
    public const float Gravity = 9.81f;              // m/s^2

    // Kelvin's half-angle: sin(mu) = 1/3, so tan(mu) = 1/(2*sqrt(2)). The wake
    // arms sit on that ray whatever the speed -- only the wavelength scales.
    public static readonly float KelvinTan = 1f / (2f * Mathf.Sqrt(2f));

    // Extra width past the ideal V, so the arms fade out inside the decal
    // instead of being cut by its border.
    const float ArmClearance = 1.25f;

    public static float SpeedFactor(float speed, float refSpeed)
    {
        if (refSpeed <= 0f) return 0f;
        return Mathf.Clamp01(speed / refSpeed);
    }

    public static float WakeStrength(float speed, float refSpeed)
    {
        float factor = SpeedFactor(speed, refSpeed);
        return factor * factor;
    }

    public static float WakeLength(
        float speed, float refSpeed, float minLength, float maxLength)
    {
        if (minLength < 0f || maxLength < minLength) return 0f;
        return Mathf.Lerp(
            minLength, maxLength, SpeedFactor(speed, refSpeed));
    }

    public static float WakePeriod(
        float speed, float minPeriod, float maxPeriod)
    {
        if (speed <= 0f || minPeriod <= 0f || maxPeriod < minPeriod)
            return 0f;
        return Mathf.Clamp(
            2f * Mathf.PI * speed / Gravity, minPeriod, maxPeriod);
    }

    // Deep-water wavelength of the transverse system of a Kelvin wake, i.e. the
    // wave that is stationary in the hull frame: lambda = 2*pi*V^2/g. It is the
    // one length the wake shader needs to place every crest.
    public static float TransverseWavelength(float speed)
    {
        if (speed <= 0f) return 0f;
        return 2f * Mathf.PI * speed * speed / Gravity;
    }

    // Footprint of the decal that has to contain the wake: long enough for the
    // trail plus a margin ahead of the stem for the bow wave, wide enough for
    // the 19.47 deg arms to reach the aft corners.
    public static Vector2 KelvinFootprint(
        float trailLength, float bowMargin, float minWidth)
    {
        if (trailLength <= 0f || bowMargin < 0f || minWidth < 0f)
            return Vector2.zero;
        return new Vector2(
            Mathf.Max(2f * KelvinTan * trailLength * ArmClearance, minWidth),
            trailLength + bowMargin);
    }

    // Snaps a length to a coarse step. The decal footprint is quantised with
    // this so it changes a few times per manoeuvre instead of every frame: a
    // footprint that breathes continuously re-maps the atlas onto the water
    // grid every frame, which reads as shimmer.
    public static float Quantize(float value, float step)
    {
        if (step <= 0f) return value;
        return Mathf.Round(value / step) * step;
    }

    // Blend factor of an exponential smoother reaching 1 - 1/e after one time
    // constant, whatever the frame rate. A fixed per-frame factor would smooth
    // twice as hard at 60 fps as at 30.
    public static float SmoothingBlend(float deltaTime, float timeConstant)
    {
        if (deltaTime <= 0f) return 0f;
        if (timeConstant <= 0f) return 1f;
        return 1f - Mathf.Exp(-deltaTime / timeConstant);
    }

    // Rejects a teleport, and returns 0 to say "no usable measurement".
    // The threshold is a SPEED on purpose. It used to be a distance per frame,
    // which is the same test only while the frame time is what it was calibrated
    // on: 0.25 m means 12.5 m/s at 50 fps but 0.5 m/s at 2 fps, and a 0.44 m/s
    // boat then trips it on every frame the renderer falls behind the pose
    // stream. Teleport detection must not depend on how fast the machine draws.
    public static float MotionSpeed(
        float distance, float deltaTime, float maxSpeed)
    {
        if (distance <= 0f || deltaTime <= 0f || maxSpeed <= 0f)
            return 0f;
        float speed = distance / deltaTime;
        return speed > maxSpeed ? 0f : speed;
    }

    public static bool ShouldEmit(
        float distance, float spacing, float speed, float minSpeed)
    {
        return spacing > 0f && distance >= spacing && speed >= minSpeed;
    }

    public static float LateralOffset(
        float age, float speed, float angleDegrees)
    {
        if (age <= 0f || speed <= 0f ||
            angleDegrees < 0f || angleDegrees >= 90f)
            return 0f;
        return age * speed * Mathf.Tan(angleDegrees * Mathf.Deg2Rad);
    }

    public static Vector3 StampPosition(
        Vector3 origin, Vector3 right, int side, float age,
        float speed, float angleDegrees)
    {
        return origin + Mathf.Sign(side) * right.normalized *
            LateralOffset(age, speed, angleDegrees);
    }

    public static float Fade(float age, float lifetime)
    {
        if (lifetime <= 0f) return 0f;
        return 1f - Mathf.Clamp01(age / lifetime);
    }

    public static int NextPairIndex(int current, int capacity)
    {
        if (capacity <= 0) return 0;
        return (current + 1) % capacity;
    }
}
