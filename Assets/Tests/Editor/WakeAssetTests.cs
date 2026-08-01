// Copyright (c) 2026 Cyril Moron — EPL-2.0
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using NUnit.Framework;

public class WakeAssetTests
{
    const string BoatPrefab = "Assets/models/focus_v2/focus_v2.prefab";
    const string KelvinShader = "Assets/Shaders/WakeDecal.shader";
    const string WakeTestScene = "Assets/Scenes/WakeTest.unity";

    [Test]
    public void KelvinShaderAffectsOnlyWaterDeformation()
    {
        Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(KelvinShader);
        Assert.IsNotNull(shader);
        Assert.AreEqual("LOTUSim/WakeDecal", shader.name);

        var material = new Material(shader);
        try
        {
            Assert.AreEqual(1f, material.GetFloat("_AffectDeformation"));
            Assert.AreEqual(0f, material.GetFloat("_AffectFoam"));
            Assert.GreaterOrEqual(material.FindPass("Deformation"), 0);
            Assert.AreEqual(-1, material.FindPass("Foam"));
        }
        finally
        {
            Object.DestroyImmediate(material);
        }
    }

    [Test]
    public void FocusV2SerializesThePlayerWakeShader()
    {
        MonoBehaviour controller = ControllerOnFocusV2();
        var shader = new SerializedObject(controller)
            .FindProperty("foamStampShader");
        Assert.IsNotNull(shader);
        Assert.IsNotNull(shader.objectReferenceValue);
        Assert.AreEqual(
            "LOTUSim/WakeFoamStamp",
            ((Shader)shader.objectReferenceValue).name);
    }

    [Test]
    public void FocusV2UsesReadableSailboatWakeCalibration()
    {
        var serialized = new SerializedObject(ControllerOnFocusV2());
        SerializedProperty crestWaveDepth =
            serialized.FindProperty("crestWaveDepth");

        Assert.IsNotNull(crestWaveDepth);
        Assert.AreEqual(new Vector2(0.45f, 1f),
            serialized.FindProperty("wakeBrushSize").vector2Value);
        Assert.AreEqual(0.25f, crestWaveDepth.floatValue, 1e-4f);
        Assert.AreEqual(2.5f,
            serialized.FindProperty("maxDimmer").floatValue, 1e-4f);
        Assert.AreEqual(1.5f,
            serialized.FindProperty("sternFoamDimmer").floatValue, 1e-4f);
        Assert.AreEqual(1.2f,
            serialized.FindProperty("bowFoamDimmer").floatValue, 1e-4f);
        Assert.AreEqual(0.15f,
            serialized.FindProperty("foamPersistence").floatValue, 1e-4f);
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

    static MonoBehaviour ControllerOnFocusV2()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BoatPrefab);
        Assert.IsNotNull(prefab);

        foreach (var component in prefab.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (component.GetType().Name == "NativeFoamWakeController")
                return component;
        }

        Assert.Fail("NativeFoamWakeController missing from focus_v2 prefab");
        return null;
    }
}
