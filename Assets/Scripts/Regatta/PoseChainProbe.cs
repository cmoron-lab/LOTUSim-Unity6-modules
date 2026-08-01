// Copyright (c) 2026 Cyril Moron — EPL-2.0
// TEMPORARY DIAGNOSTIC PROBE for the ~90 deg boat-orientation bug.
// Auto-spawns in any scene at play mode and logs, every 2 s:
//  - ROSConnection state: incoming queue size, registered topics, last receive time
//  - RosInterface state: poses/commands received
//  - after spawn: the full pose chain (raw gz quaternion yaw via reflection,
//    root world yaw, geometric BowAxis yaw, measured velocity yaw).
// Delete once diagnosed.
using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

public sealed class PoseChainProbe : MonoBehaviour
{
    const float LogPeriod = 2f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Spawn()
    {
        var go = new GameObject("__PoseChainProbe");
        DontDestroyOnLoad(go);
        go.AddComponent<PoseChainProbe>();
    }

    ActuatorAnimator _anim;
    Vector3 _lastPos;
    Vector3 _velocity;
    float _nextLog;
    object _rosInstance;
    Type _rosType;
    object _rosConnection;
    bool _topicsDumped;

    static float CompassYaw(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;

    // gz ENU: yaw about world Z. Unity compass = 90 - gzYaw.
    static float GzYawDeg(float x, float y, float z, float w) =>
        Mathf.Atan2(2f * (w * z + x * y), 1f - 2f * (y * y + z * z)) * Mathf.Rad2Deg;

    static FieldInfo FindField(Type t, string name)
    {
        for (var c = t; c != null; c = c.BaseType)
        {
            var f = c.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
            if (f != null) return f;
        }
        return null;
    }

    object RosField(string name)
    {
        if (_rosType == null)
        {
            _rosType = Type.GetType("Lotusim.RosInterface, Assembly-CSharp");
            if (_rosType == null) return null;
            _rosInstance = _rosType.GetProperty("Instance",
                BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        }
        if (_rosInstance == null) return null;
        return FindField(_rosType, name)?.GetValue(_rosInstance);
    }

    static string CountOf(object v) =>
        v == null ? "null" : v is ICollection c ? $"count={c.Count}" : v.GetType().Name;

    string RosConnectionState()
    {
        try
        {
            if (_rosConnection == null)
            {
                var t = Type.GetType(
                    "Unity.Robotics.ROSTCPConnector.ROSConnection, Unity.Robotics.ROSTCPConnector");
                if (t == null) return "ROSC type not found";
                _rosConnection = t.GetProperty("instance",
                    BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                if (_rosConnection == null) return "ROSC instance null";
            }
            var t2 = _rosConnection.GetType();
            var queue = FindField(t2, "m_IncomingMessages")?.GetValue(_rosConnection);
            var topics = FindField(t2, "m_Topics")?.GetValue(_rosConnection) as IDictionary;
            var lastRx = FindField(t2, "m_LastMessageReceivedRealtime")?.GetValue(_rosConnection);
            string keys = "";
            if (topics != null && !_topicsDumped)
            {
                foreach (var k in topics.Keys) keys += "[" + k + "] ";
                _topicsDumped = true;
            }
            return $"inQueue={CountOf(queue)} topics={(topics == null ? "null" : topics.Count.ToString())} " +
                   $"lastRx={(lastRx == null ? "?" : $"{(float)lastRx:F1}")} now={Time.realtimeSinceStartup:F1} " +
                   (keys == "" ? "" : "KEYS=" + keys);
        }
        catch (Exception e)
        {
            return $"ROSC probe failed: {e.Message}";
        }
    }

    (bool, float, int) RawGzYaw(string vesselName)
    {
        var msg = RosField("m_vessel_array_msg");
        if (msg == null) return (false, float.NaN, -1);
        var vessels = (Array)msg.GetType().GetField("vessels").GetValue(msg);
        foreach (var vessel in vessels)
        {
            var name = (string)vessel.GetType().GetField("vessel_name").GetValue(vessel);
            if (name != vesselName) continue;
            var pose = vessel.GetType().GetField("pose").GetValue(vessel);
            var o = pose.GetType().GetField("orientation").GetValue(pose);
            var t = o.GetType();
            float yaw = GzYawDeg(
                (float)(double)t.GetField("x").GetValue(o),
                (float)(double)t.GetField("y").GetValue(o),
                (float)(double)t.GetField("z").GetValue(o),
                (float)(double)t.GetField("w").GetValue(o));
            return (true, yaw, vessels.Length);
        }
        return (false, float.NaN, vessels.Length);
    }

    static string DriverT()
    {
        var driver = UnityEngine.Object.FindFirstObjectByType<WakeTestDriver>();
        if (driver == null) return "no-driver";
        var f = typeof(WakeTestDriver).GetField("_t",
            BindingFlags.NonPublic | BindingFlags.Instance);
        if (f == null) return "no-field";
        return $"{(float)f.GetValue(driver):F1} enabled={driver.enabled}";
    }

void Update()
    {
        if (_anim == null)
        {
            _anim = UnityEngine.Object.FindFirstObjectByType<ActuatorAnimator>();
            if (_anim != null)
            {
                _lastPos = _anim.transform.position;
                Debug.Log($"[PoseChainProbe] locked on '{_anim.transform.root.name}'");
            }
        }

        if (_anim != null)
        {
            Vector3 pos = _anim.transform.position;
            Vector3 delta = pos - _lastPos;
            _lastPos = pos;
            delta.y = 0f;
            if (Time.deltaTime > 0f)
                _velocity = Vector3.Lerp(_velocity, delta / Time.deltaTime, 0.2f);
        }

        if (Time.unscaledTime < _nextLog) return;
        _nextLog = Time.unscaledTime + LogPeriod;

        try
        {
            if (_anim == null)
            {
                var (found, gzYaw, poseCount) = RawGzYaw("focus_v2");
                Debug.Log(
                    $"[PoseChainProbe] NO BOAT. timeScale={Time.timeScale:F2} " +
                    $"t={Time.time:F1} ut={Time.unscaledTime:F1} " +
                    $"poses={CountOf(RosField("m_vesselPoses"))} " +
                    $"renderCmds={CountOf(RosField("m_render_commands"))} " +
                    $"vesselMsgCount={poseCount} | {RosConnectionState()}");
                return;
            }

            var (f2, gzYaw2, _) = RawGzYaw(_anim.vesselName);
            Vector3 bow = _anim.BowAxis;
            float bowYaw = bow == Vector3.zero ? float.NaN : CompassYaw(bow);
            float velYaw = _velocity.sqrMagnitude < 1e-4f ? float.NaN : CompassYaw(_velocity);
            float expectedUnityYaw = 90f - gzYaw2;
            float bowVsVel = (float.IsNaN(bowYaw) || float.IsNaN(velYaw))
                ? float.NaN : Mathf.DeltaAngle(velYaw, bowYaw);
            float bowVsGz = !f2 ? float.NaN : Mathf.DeltaAngle(expectedUnityYaw, bowYaw);

            Debug.Log(
                $"[PoseChainProbe] gzYaw={gzYaw2:F1} expectedUnityYaw={expectedUnityYaw:F1} " +
                $"bowYaw={bowYaw:F1} rootEulerY={_anim.transform.eulerAngles.y:F1} " +
                $"velYaw={velYaw:F1} speed={_velocity.magnitude:F2}m/s " +
                $"bow-vs-vel={bowVsVel:F1}deg bow-vs-gz={bowVsGz:F1}deg " +
                $"timeScale={Time.timeScale:F2} dt={Time.deltaTime:F4} t={Time.time:F1} driverT={DriverT()}");
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[PoseChainProbe] sample failed: {e.GetType().Name}: {e.Message}");
        }
    }
}
