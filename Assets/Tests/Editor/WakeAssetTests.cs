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
    const string FoamShader = "Assets/Shaders/WakeFoamStamp.shader";
    const string WakeTestScene = "Assets/Scenes/WakeTest.unity";

    [Test]
    public void FoamShaderCannotDeformWater()
    {
        Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(FoamShader);
        Assert.IsNotNull(shader);
        Assert.AreEqual("LOTUSim/WakeFoamStamp", shader.name);

        var material = new Material(shader);
        try
        {
            Assert.AreEqual(0f, material.GetFloat("_AffectDeformation"));
            Assert.AreEqual(1f, material.GetFloat("_AffectFoam"));
            Assert.AreEqual(-1, material.FindPass("Deformation"));
            Assert.GreaterOrEqual(material.FindPass("Foam"), 0);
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
    public void FocusV2UsesLongReadableFoamOnlyWake()
    {
        var serialized = new SerializedObject(ControllerOnFocusV2());

        Assert.IsNull(serialized.FindProperty("kelvinWakeShader"));
        Assert.IsNull(serialized.FindProperty("wavePacketShader"));
        Assert.AreEqual(new Vector2(0.4f, 0.75f),
            serialized.FindProperty("sternFoamSize").vector2Value);
        Assert.AreEqual(3f,
            serialized.FindProperty("sternFoamDimmer").floatValue, Eps);
        Assert.AreEqual(new Vector2(0.28f, 0.5f),
            serialized.FindProperty("bowFoamSize").vector2Value);
        Assert.AreEqual(1.2f,
            serialized.FindProperty("bowFoamDimmer").floatValue, Eps);
        Assert.AreEqual(14f,
            serialized.FindProperty("foamWindowSize").floatValue, Eps);
        Assert.AreEqual(0.7f,
            serialized.FindProperty("foamPersistence").floatValue, Eps);
        Assert.AreEqual(2, ControllerConstant("RuntimeWaterDecalCount"));
    }

    [Test]
    public void WakeDisablesGlobalFoamScrolling()
    {
        var boat = new GameObject("foam-test-boat");
        var waterObject = new GameObject("foam-test-water");
        var controller = boat.AddComponent(ControllerType());
        System.Type waterType = System.Type.GetType(
            "UnityEngine.Rendering.HighDefinition.WaterSurface, " +
            "Unity.RenderPipelines.HighDefinition.Runtime");
        Assert.IsNotNull(waterType);
        var water = waterObject.AddComponent(waterType);
        var currentInfluence = waterType.GetField("foamCurrentInfluence");
        Assert.IsNotNull(currentInfluence);
        currentInfluence.SetValue(water, 0.6f);
        SetControllerField(controller, "_boat", boat.transform);
        SetControllerField(controller, "_water", water);

        try
        {
            ControllerMethod("AnchorDecalWindow").Invoke(controller, null);

            Assert.AreEqual(
                0f, (float)currentInfluence.GetValue(water), Eps);
        }
        finally
        {
            var anchor = (GameObject)ControllerField("_regionAnchorObject")
                .GetValue(controller);
            if (anchor != null) Object.DestroyImmediate(anchor);
            SetControllerField(controller, "_regionAnchorObject", null);
            Object.DestroyImmediate(boat);
            Object.DestroyImmediate(waterObject);
        }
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
        var field = ControllerType().GetField(
            name,
            System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Static);
        Assert.IsNotNull(field);
        return (int)field.GetRawConstantValue();
    }

    static System.Reflection.FieldInfo ControllerField(string name)
    {
        var field = ControllerType().GetField(
            name,
            System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance);
        Assert.IsNotNull(field, name);
        return field;
    }

    static System.Reflection.MethodInfo ControllerMethod(string name)
    {
        var method = ControllerType().GetMethod(
            name,
            System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance);
        Assert.IsNotNull(method, name);
        return method;
    }

    static void SetControllerField(
        Component controller, string name, object value)
    {
        ControllerField(name).SetValue(controller, value);
    }

    static System.Type ControllerType()
    {
        System.Type controller = System.Type.GetType(
            "NativeFoamWakeController, Assembly-CSharp");
        Assert.IsNotNull(controller);
        return controller;
    }
}
