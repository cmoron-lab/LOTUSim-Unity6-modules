// Copyright (c) 2026 Cyril Moron — EPL-2.0
// Objective probe for the boat's mesh axes: instantiate the prefab at identity
// and log where its named parts actually sit. Settles "which way does the hull
// face" questions with numbers instead of screenshot archaeology.
using UnityEditor;
using UnityEngine;

public static class BoatAxesProbe
{
    [MenuItem("LOTUSim/Dump Boat Axes")]
    public static void Dump()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/models/focus_v2/focus_v2.prefab");
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
            if (t.name.Contains("Bow") || t.name.Contains("Hull")
                || t.name.ToLower().Contains("rudder") || t.name.ToLower().Contains("safran")
                || t.name.Contains("Stern") || t.name.ToLower().Contains("boom"))
                Debug.Log($"[BoatAxes] {t.name} world={t.position:F3}");
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            if (r.name.ToLower().Contains("hull") || r.name.ToLower().Contains("coque"))
                Debug.Log($"[BoatAxes] renderer {r.name} bounds centre={r.bounds.center:F3} size={r.bounds.size:F3}");
        Object.DestroyImmediate(go);
        Debug.Log("[BoatAxes] done");
    }
}
