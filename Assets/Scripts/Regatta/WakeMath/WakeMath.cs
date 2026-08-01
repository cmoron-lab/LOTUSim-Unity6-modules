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

    public static float WakePacketSpacing(
        float speed, float minSpacing, float maxSpacing)
    {
        if (speed <= 0f || minSpacing <= 0f || maxSpacing < minSpacing)
            return 0f;
        return Mathf.Clamp(
            0.75f * TransverseWavelength(speed), minSpacing, maxSpacing);
    }

    public static int WakePacketEmissionCount(
        float carriedDistance, float distance, float spacing,
        out float remainder)
    {
        remainder = 0f;
        if (distance < 0f || spacing <= 0f) return 0;
        float carried = Mathf.Repeat(
            Mathf.Max(carriedDistance, 0f), spacing);
        float total = carried + distance;
        int count = Mathf.FloorToInt(total / spacing);
        remainder = total - count * spacing;
        return count;
    }

    public static bool ShouldEmitWakePacket(
        bool teleported, float speed, float minSpeed, float distance)
    {
        return !teleported && minSpeed > 0f &&
            speed >= minSpeed && distance > 0f;
    }

    // x = lateral magnitude, y = forward displacement in world water.
    public static Vector2 CuspGroupDisplacement(float speed, float age)
    {
        if (speed <= 0f || age <= 0f) return Vector2.zero;
        return new Vector2(
            Mathf.Sqrt(2f) * speed * age / 6f,
            speed * age / 3f);
    }

    public static Vector2 WakePacketFootprint(
        float speed, float lifetime, float wavelength, float hullLength)
    {
        if (speed <= 0f || lifetime <= 0f || wavelength <= 0f ||
            hullLength <= 0f)
            return Vector2.zero;
        Vector2 travel = CuspGroupDisplacement(speed, lifetime);
        float crestHalfLength = Mathf.Max(0.25f * hullLength, wavelength);
        return new Vector2(
            2f * (travel.x + crestHalfLength),
            2f * crestHalfLength);
    }

    public static float WakePacketAmplitude(
        float waveAmplitude, float scale, float cap)
    {
        if (waveAmplitude <= 0f || scale < 0f || cap < 0f) return 0f;
        return Mathf.Min(cap, scale * waveAmplitude);
    }

    public static float WakePacketFade(
        float groupDistance, float hullLength, float age,
        float fadeStart, float lifetime)
    {
        if (groupDistance < 0f || hullLength <= 0f || age < 0f ||
            fadeStart < 0f || lifetime <= fadeStart)
            return 0f;
        float spatial = 1f / Mathf.Sqrt(
            1f + groupDistance / hullLength);
        float terminal = 1f - Mathf.SmoothStep(
            0f, 1f, Mathf.InverseLerp(fadeStart, lifetime, age));
        return spatial * terminal;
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

    public static float FoamDimmer(float calibration, float strength)
    {
        return Mathf.Clamp01(calibration * strength);
    }

}
