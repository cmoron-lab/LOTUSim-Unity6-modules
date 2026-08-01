// Copyright (c) 2026 Cyril Moron — EPL-2.0
// Editor hygiene helpers:
//  * Game view scale presets (a Retina Game view at 2x quadruples the HDRP
//    raster cost; no public API exists, hence the reflection).
//  * "Stop playing and recompile" on script changes: the default
//    "recompile and continue playing" leaves the player loop in a zombie
//    state (Time frozen, Updates never called) after a mid-play edit.
using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

public static class GameViewScale
{
    [MenuItem("LOTUSim/Game View Scale 1x")]
    static void Scale1x() => SetScale(1f);

    [MenuItem("LOTUSim/Game View Scale 0.5x")]
    static void ScaleHalf() => SetScale(0.5f);

    [MenuItem("LOTUSim/Script Changes While Playing = Stop And Recompile")]
    static void StopAndRecompile()
    {
        // EditorPrefs key for Preferences > General > Script Changes While Playing:
        // 0 = Recompile And Continue Playing, 1 = Recompile After Finished Playing,
        // 2 = Stop Playing And Recompile.
        EditorPrefs.SetInt("ScriptCompilationDuringPlay", 2);
        Debug.Log("[GameViewScale] ScriptCompilationDuringPlay := 2 (stop and recompile)");
    }

    static void SetScale(float scale)
    {
        var gameViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
        if (gameViewType == null) { Debug.LogError("[GameViewScale] GameView type not found"); return; }
        var window = EditorWindow.GetWindow(gameViewType);
        var zoomField = gameViewType.GetField("m_ZoomArea",
            BindingFlags.NonPublic | BindingFlags.Instance);
        var zoomArea = zoomField?.GetValue(window);
        if (zoomArea == null)
        {
            Debug.LogError("[GameViewScale] m_ZoomArea is null (Game view not shown?)");
            return;
        }
        var scaleProp = zoomArea.GetType().GetProperty("scale",
            BindingFlags.Public | BindingFlags.Instance);
        if (scaleProp == null || !scaleProp.CanWrite)
        {
            Debug.LogError("[GameViewScale] m_ZoomArea.scale not writable");
            return;
        }
        scaleProp.SetValue(zoomArea, new Vector2(scale, scale));
        window.Repaint();
        Debug.Log($"[GameViewScale] Game view scale set to {scale}x");
    }
}
