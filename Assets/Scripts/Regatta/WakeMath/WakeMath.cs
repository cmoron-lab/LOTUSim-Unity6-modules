// Copyright (c) 2026 Cyril Moron — EPL-2.0
// Pure motion arithmetic for the Unity foam wake.
using UnityEngine;

public static class WakeMath
{
    public static float SpeedFactor(float speed, float refSpeed)
    {
        if (refSpeed <= 0f) return 0f;
        return Mathf.Clamp01(speed / refSpeed);
    }

    public static float SmoothingBlend(float deltaTime, float timeConstant)
    {
        if (deltaTime <= 0f) return 0f;
        if (timeConstant <= 0f) return 1f;
        return 1f - Mathf.Exp(-deltaTime / timeConstant);
    }

    // Rejects a teleport, and returns 0 to say "no usable measurement".
    // The threshold is a speed so renderer stalls cannot extinguish the wake.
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
