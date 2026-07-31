// Copyright (c) 2026 Cyril Moron — EPL-2.0
// Deterministic reimport for wake-shader iteration: out-of-band file writes
// (external tooling) do not reliably trigger the auto-refresh, which makes
// visual A/B testing lie. One menu click = forced import + a log line quoting
// the shader's own version marker, so the active version is never in doubt.
using System.IO;
using UnityEditor;
using UnityEngine;

public static class WakeShaderReimporter
{
    const string ShaderPath = "Assets/Shaders/WakeDecal.shader";

    [MenuItem("LOTUSim/Reimport Wake Shader")]
    public static void Reimport()
    {
        AssetDatabase.ImportAsset(ShaderPath, ImportAssetOptions.ForceUpdate);
        string marker = "(no marker)";
        foreach (var line in File.ReadLines(ShaderPath))
            if (line.Contains("WAKE_VERSION"))
            {
                marker = line.Trim();
                break;
            }
        Debug.Log($"[WakeReimport] forced import — {marker}");
    }
}
