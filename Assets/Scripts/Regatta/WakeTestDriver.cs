// Copyright (c) 2026 Cyril Moron — EPL-2.0
// Scripted boat motion for the WakeTest scene: no ROS, no physics — a speed
// ramp, a straight run, then S-turns, so the wake can be judged (and its
// world-anchoring verified: emitted crests/foam must NOT swing with the hull).
using UnityEngine;

public class WakeTestDriver : MonoBehaviour
{
    // Phase timeline (seconds): ramp up, hold a straight line, then S-turns.
    const float RampDuration = 8f;
    const float StraightDuration = 20f;
    const float CruiseSpeed = 0.35f;     // m/s — the real focus_v2 race speed
    const float TurnPeriod = 12f;        // s per S half-cycle
    const float TurnRate = 12f;          // deg/s peak yaw rate

    float _t;
    float _heading;                      // deg, world yaw

    void Update()
    {
        _t += Time.deltaTime;
        float speed = CruiseSpeed * Mathf.Clamp01(_t / RampDuration);
        if (_t > RampDuration + StraightDuration)
        {
            float phase = (_t - RampDuration - StraightDuration) / TurnPeriod;
            _heading += TurnRate * Mathf.Sin(2f * Mathf.PI * phase) * Time.deltaTime;
        }
        Quaternion rot = Quaternion.Euler(0f, _heading, 0f);
        // The hull is authored bow = +X (the sim pose convention: gz X-forward
        // maps to Unity X). Driving along +Z made the boat sail beam-first.
        transform.SetPositionAndRotation(
            transform.position + rot * Vector3.right * speed * Time.deltaTime,
            rot);
    }
}
