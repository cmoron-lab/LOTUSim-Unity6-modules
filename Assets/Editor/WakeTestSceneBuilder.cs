// Copyright (c) 2026 Cyril Moron — EPL-2.0
// Builds Assets/Scenes/WakeTest.unity from the Regatta scene: same water and
// lighting, ROS plumbing removed, the boat prefab instantiated directly with a
// WakeTestDriver. A visual test bench for wake iteration — seconds per cycle
// instead of a full co-sim stack.
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class WakeTestSceneBuilder
{
    const string SourceScene = "Assets/Scenes/Regatta/Regatta.unity";
    const string TargetScene = "Assets/Scenes/WakeTest.unity";
    const string BoatPrefab = "Assets/models/focus_v2/focus_v2.prefab";
    static readonly string[] RosObjects = {
        "LotusimInterface", "World Script", "RegattaHud",
        "WindSliderController"
    };

    [MenuItem("LOTUSim/Build Wake Test Scene")]
    public static void Build()
    {
        var scene = EditorSceneManager.OpenScene(SourceScene);
        foreach (var name in RosObjects)
        {
            var go = GameObject.Find(name);
            if (go != null) Object.DestroyImmediate(go);
        }
        // ManualHelm needs the ROS connection; strip it from the camera.
        var helm = Object.FindFirstObjectByType<ManualHelm>();
        if (helm != null) Object.DestroyImmediate(helm);

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BoatPrefab);
        var boat = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        boat.name = "focus_v2";
        boat.transform.position = new Vector3(5f, 0f, 5f); // clear of the start buoy
        var animator = boat.GetComponent<ActuatorAnimator>();
        if (animator != null) Object.DestroyImmediate(animator);
        boat.AddComponent<WakeTestDriver>();
        var cameraRig = Object.FindFirstObjectByType<RegattaCameraRig>();
        if (cameraRig != null) cameraRig.targetName = boat.name;

        EditorSceneManager.SaveScene(scene, TargetScene);
        Debug.Log($"[WakeTestSceneBuilder] saved {TargetScene}");
    }
}
