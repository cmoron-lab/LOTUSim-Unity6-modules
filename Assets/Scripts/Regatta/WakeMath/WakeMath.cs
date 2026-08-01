// Copyright (c) 2026 Cyril Moron — EPL-2.0
// Pure motion arithmetic for the Unity water wake.
using UnityEngine;

public static class WakeMath
{
    public const float Gravity = 9.81f;              // m/s^2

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
