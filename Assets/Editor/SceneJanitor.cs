using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// One-shot cleanup for the curated Unity 6 restart: the ported Regatta scene
// carries dead MonoBehaviour references (dropped LeapMotion/Ultraleap cruft and
// two guids dead since before the port). Placeholders only log a warning at
// load, but they hide real migration errors in the Player.log — strip them.
// CLI: Unity -batchmode -quit -executeMethod SceneJanitor.StripMissingScripts
public static class SceneJanitor
{
    public static void StripMissingScripts()
    {
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/Regatta/Regatta.unity");
        int removed = 0;
        foreach (var root in scene.GetRootGameObjects())
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                removed += GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"[SceneJanitor] removed {removed} missing-script components");
        if (removed == 0)
            Debug.LogWarning("[SceneJanitor] nothing removed — expected 4, check scene path");
    }
}
