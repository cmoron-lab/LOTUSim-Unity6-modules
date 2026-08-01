// Copyright (c) 2026 Cyril Moron — EPL-2.0
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using NUnit.Framework;

public class WakeAssetTests
{
    const string BoatPrefab = "Assets/models/focus_v2/focus_v2.prefab";
    const string WakeTestScene = "Assets/Scenes/WakeTest.unity";

    [Test]
    public void FocusV2SerializesThePlayerWakeShader()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BoatPrefab);
        Assert.IsNotNull(prefab);

        MonoBehaviour controller = null;
        foreach (var component in prefab.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (component.GetType().Name == "NativeFoamWakeController")
            {
                controller = component;
                break;
            }
        }

        Assert.IsNotNull(controller);
        var shader = new SerializedObject(controller)
            .FindProperty("foamStampShader");
        Assert.IsNotNull(shader);
        Assert.IsNotNull(shader.objectReferenceValue);
        Assert.AreEqual(
            "LOTUSim/WakeFoamStamp",
            ((Shader)shader.objectReferenceValue).name);
    }

    [Test]
    public void WakeTestContainsNoRosControls()
    {
        Scene scene = EditorSceneManager.OpenScene(
            WakeTestScene, OpenSceneMode.Additive);
        try
        {
            foreach (string name in new[] {
                "LotusimInterface", "World Script", "RegattaHud",
                "WindSliderController" })
            {
                Assert.IsNull(Find(scene, name), name);
            }
            MonoBehaviour cameraRig = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var component in
                    root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (component == null) continue;
                    Assert.AreNotEqual(
                        "ActuatorAnimator", component.GetType().Name);
                    if (component.GetType().Name == "RegattaCameraRig")
                        cameraRig = component;
                }
            }
            Assert.IsNotNull(cameraRig);
            Assert.AreEqual(
                "focus_v2",
                new SerializedObject(cameraRig)
                    .FindProperty("targetName").stringValue);
        }
        finally
        {
            EditorSceneManager.CloseScene(scene, true);
        }
    }

    static GameObject Find(Scene scene, string name)
    {
        foreach (var root in scene.GetRootGameObjects())
        {
            foreach (var transform in root.GetComponentsInChildren<Transform>(true))
            {
                if (transform.name == name) return transform.gameObject;
            }
        }
        return null;
    }
}
