// Copyright (c) 2026 Cyril Moron — EPL-2.0
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using NUnit.Framework;

public class WakeAssetTests
{
    const float Eps = 1e-4f;
    const string BoatPrefab = "Assets/models/focus_v2/focus_v2.prefab";
    const string KelvinShader = "Assets/Shaders/WakeDecal.shader";
    const string PacketShader = "Assets/Shaders/WakePacket.shader";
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
    public void PacketShaderAffectsOnlyWaterDeformation()
    {
        Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(PacketShader);
        Assert.IsNotNull(shader);
        Assert.AreEqual("LOTUSim/WakePacket", shader.name);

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
    public void FocusV2UsesPhysicalKelvinAndReadableCentralFoam()
    {
        var serialized = new SerializedObject(ControllerOnFocusV2());
        SerializedProperty kelvin = serialized.FindProperty("kelvinWakeShader");

        Assert.IsNotNull(kelvin);
        Assert.IsNotNull(kelvin.objectReferenceValue);
        Assert.AreEqual(
            "LOTUSim/WakeDecal",
            ((Shader)kelvin.objectReferenceValue).name);
        Assert.AreEqual(0.995f,
            serialized.FindProperty("hullLength").floatValue, Eps);
        Assert.AreEqual(2.5f,
            serialized.FindProperty("waveReadabilityGain").floatValue, Eps);
        Assert.AreEqual(0.04f,
            serialized.FindProperty("maxWaveAmplitude").floatValue, Eps);
        Assert.AreEqual(2f,
            serialized.FindProperty("wakeExtentInHulls").floatValue, Eps);
        Assert.AreEqual(new Vector2(0.4f, 0.75f),
            serialized.FindProperty("sternFoamSize").vector2Value);
        Assert.AreEqual(2f,
            serialized.FindProperty("sternFoamDimmer").floatValue, Eps);
        Assert.AreEqual(14f,
            serialized.FindProperty("foamWindowSize").floatValue, Eps);
        Assert.AreEqual(0.45f,
            serialized.FindProperty("foamPersistence").floatValue, Eps);

        Assert.IsNull(serialized.FindProperty("crestWaveDepth"));
        Assert.IsNull(serialized.FindProperty("wakeBrushSize"));
        Assert.IsNull(serialized.FindProperty("bowWaveDepth"));
    }

    [Test]
    public void FocusV2SerializesBoundedConvectedWaveHistory()
    {
        var serialized = new SerializedObject(ControllerOnFocusV2());
        SerializedProperty packetShader =
            serialized.FindProperty("wavePacketShader");

        Assert.IsNotNull(packetShader);
        Assert.IsNotNull(packetShader.objectReferenceValue);
        Assert.AreEqual(
            "LOTUSim/WakePacket",
            ((Shader)packetShader.objectReferenceValue).name);
        Assert.AreEqual(9f,
            serialized.FindProperty("packetLifetime").floatValue, Eps);
        Assert.AreEqual(7f,
            serialized.FindProperty("packetFadeStart").floatValue, Eps);
        Assert.AreEqual(0.10f,
            serialized.FindProperty("packetMinSpacing").floatValue, Eps);
        Assert.AreEqual(0.20f,
            serialized.FindProperty("packetMaxSpacing").floatValue, Eps);
        Assert.AreEqual(0.4f,
            serialized.FindProperty("packetAmplitudeScale").floatValue, Eps);
        Assert.AreEqual(0.016f,
            serialized.FindProperty("maxPacketAmplitude").floatValue, Eps);
        Assert.AreEqual(
            35, ControllerConstant("RuntimeWaterDecalCount"));
    }

    [TestCase("Assets/Settings/HDRP Balanced.asset")]
    [TestCase("Assets/Settings/HDRP High Fidelity.asset")]
    [TestCase("Assets/Settings/HDRP Performant.asset")]
    public void WakeHistoryFitsConfiguredWaterDecalBudget(string path)
    {
        Object asset = AssetDatabase.LoadMainAssetAtPath(path);
        Assert.IsNotNull(asset);
        SerializedProperty limit = new SerializedObject(asset)
            .FindProperty(
                "m_RenderPipelineSettings.maximumWaterDecalCount");
        Assert.IsNotNull(limit, path);
        Assert.GreaterOrEqual(
            limit.intValue,
            ControllerConstant("RuntimeWaterDecalCount"),
            path);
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

    static int ControllerConstant(string name)
    {
        System.Type controller =
            System.Type.GetType(
                "NativeFoamWakeController, Assembly-CSharp");
        Assert.IsNotNull(controller);
        var field = controller.GetField(
            name,
            System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Static);
        Assert.IsNotNull(field);
        return (int)field.GetRawConstantValue();
    }
}
