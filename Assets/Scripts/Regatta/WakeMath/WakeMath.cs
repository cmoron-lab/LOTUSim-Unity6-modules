// Copyright (c) 2026 Cyril Moron — EPL-2.0
// Pure motion arithmetic for the Unity water wake.
using UnityEngine;

public static class WakeMath
{
    public const float Gravity = 9.81f;              // m/s^2
    public static readonly float KelvinTan = 1f / (2f * Mathf.Sqrt(2f));
    const float ArmClearance = 1.25f;

    public static float SpeedFactor(float speed, float refSpeed)
    {
        if (refSpeed <= 0f) return 0f;
        return Mathf.Clamp01(speed / refSpeed);
    }

    public static float FroudeNumber(float speed, float hullLength)
    {
        if (speed <= 0f || hullLength <= 0f) return 0f;
        return speed / Mathf.Sqrt(Gravity * hullLength);
    }

    public static float TransverseWavelength(float speed)
    {
        if (speed <= 0f) return 0f;
        return 2f * Mathf.PI * speed * speed / Gravity;
    }

    public static float CuspWavelength(float speed)
    {
        return 2f * TransverseWavelength(speed) / 3f;
    }

    public static float WaveAmplitude(
        float speed, float readabilityGain, float maxAmplitude)
    {
        if (speed <= 0f || readabilityGain < 0f || maxAmplitude < 0f)
            return 0f;
        return Mathf.Min(
            maxAmplitude,
            readabilityGain * speed * speed / Gravity);
    }

    public static Vector2 KelvinFootprint(
        float hullLength, float wakeExtentInHulls, float bowMarginInHulls)
    {
        if (hullLength <= 0f || wakeExtentInHulls <= 0f ||
            bowMarginInHulls < 0f)
            return Vector2.zero;

        float aft = hullLength * wakeExtentInHulls;
        float bow = hullLength * bowMarginInHulls;
        float width = Mathf.Max(
            hullLength,
            2f * KelvinTan * aft * ArmClearance);
        return new Vector2(width, aft + bow);
    }

    public static float CurvatureFade(
        float wakeExtent, float yawRateDegrees, float speed, float minSpeed)
    {
        if (wakeExtent <= 0f || speed <= 0f || minSpeed <= 0f)
            return 0f;

        float curvature = wakeExtent * Mathf.Abs(yawRateDegrees) *
            Mathf.Deg2Rad / Mathf.Max(speed, minSpeed);
        float turn = Mathf.InverseLerp(0.25f, 1f, curvature);
        return 1f - Mathf.SmoothStep(0f, 1f, turn);
    }

    public static float SmoothingBlend(float deltaTime, float timeConstant)
    {
        if (deltaTime <= 0f) return 0f;
        if (timeConstant <= 0f) return 1f;
        return 1f - Mathf.Exp(-deltaTime / timeConstant);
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

    public static float Fade(float age, float lifetime)
    {
        if (lifetime <= 0f) return 0f;
        return 1f - Mathf.Clamp01(age / lifetime);
    }

    public static float FoamDimmer(float calibration, float strength)
    {
        return Mathf.Clamp01(calibration * strength);
    }

}
