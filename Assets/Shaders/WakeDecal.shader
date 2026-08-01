// Copyright (c) 2026 Cyril Moron — EPL-2.0
// Continuous Kelvin deformation. Turbulent foam is injected separately by
// NativeFoamWakeController so the wave field never paints a geometric foam V.
Shader "LOTUSim/WakeDecal"
{
    Properties
    {
        [HideInInspector] _AffectDeformation("Affect Deformation", Float) = 1
        [HideInInspector] _AffectFoam("Affect Foam", Float) = 0
    }

    HLSLINCLUDE
    #pragma target 4.5
    #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch switch2
    #pragma vertex Vert
    #pragma fragment Frag

    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

    float4 _WakeRegionSize;
    float _WakeBowMargin;
    float _WakeHullLength;
    float _WakeWavelength;
    float _WakeFroude;

    #define KELVIN_TAN          rsqrt(8.0)
    #define MIN_ASTERN          0.01
    #define MIN_ONE_MINUS_U     0.01
    #define PHASE_STEP_CLEAN    (0.5 * PI)
    #define PHASE_STEP_NYQUIST  PI
    #define TRANSVERSE_WEIGHT   0.75
    #define DIVERGENT_WEIGHT    0.45
    #define BOW_WEIGHT          0.65
    #define BOW_HALF_BEAM       0.14
    #define BOW_HALF_RUN        0.22
    #define EDGE_FEATHER        0.16

    float WakePhaseDistance(float u, float astern)
    {
        float cosTheta = sqrt(max(1.0 - u, MIN_ONE_MINUS_U));
        return astern * (1.0 + 2.0 * u) / (cosTheta * (1.0 + u));
    }

    float WakeBandLimitedWave(float phaseDistance, float wavelength)
    {
        float phase = TWO_PI * phaseDistance / max(wavelength, 1e-3);
        float step = fwidth(phase);
        return cos(phase) *
            (1.0 - smoothstep(PHASE_STEP_CLEAN, PHASE_STEP_NYQUIST, step));
    }

    struct WakeSample
    {
        float2 posOS;
        float astern;
        float wedge;
        float transverse;
        float divergent;
        float decay;
        float bow;
        float edge;
    };

    WakeSample SampleWake(float2 uv)
    {
        WakeSample w;
        w.posOS = (uv - 0.5) * _WakeRegionSize.xy;
        float stemY = _WakeRegionSize.y * 0.5 - _WakeBowMargin;
        w.astern = max(stemY - w.posOS.y, 0.0);

        float asternSafe = max(w.astern, MIN_ASTERN);
        float normalisedAngle = abs(w.posOS.x) /
            (asternSafe * KELVIN_TAN);
        w.wedge = 1.0 - smoothstep(0.92, 1.12, normalisedAngle);

        float m = min(abs(w.posOS.x) / asternSafe, KELVIN_TAN);
        float m2 = m * m;
        float root = sqrt(max(1.0 - 8.0 * m2, 0.0));
        float inv = 0.5 / (1.0 + m2);
        float uTransverse = (1.0 - 2.0 * m2 - root) * inv;
        float uDivergent = (1.0 - 2.0 * m2 + root) * inv;

        w.transverse = WakeBandLimitedWave(
            WakePhaseDistance(uTransverse, w.astern), _WakeWavelength);
        w.divergent = WakeBandLimitedWave(
            WakePhaseDistance(uDivergent, w.astern), _WakeWavelength);
        float hull = max(_WakeHullLength, 1e-3);
        float transverseNear = 1.0 - smoothstep(
            0.90 * hull, 1.35 * hull, w.astern);
        w.transverse *= transverseNear *
            (1.0 - smoothstep(0.55, 1.0, normalisedAngle));
        w.divergent *= smoothstep(0.10, 0.55, normalisedAngle);

        w.decay = rsqrt(1.0 + w.astern / hull);
        float2 bowVector = float2(
            w.posOS.x / (BOW_HALF_BEAM * hull),
            (w.posOS.y - stemY) / (BOW_HALF_RUN * hull));
        w.bow = exp(-dot(bowVector, bowVector));

        float2 toBorder = saturate(
            (1.0 - abs(uv * 2.0 - 1.0)) / EDGE_FEATHER);
        float2 feather = toBorder * toBorder * (3.0 - 2.0 * toBorder);
        w.edge = feather.x * feather.y;
        return w;
    }

    struct Attributes { uint vertexID : SV_VertexID; };
    struct Varyings
    {
        float4 positionCS : SV_POSITION;
        float2 uv : TEXCOORD0;
    };

    Varyings Vert(Attributes input)
    {
        Varyings output;
        output.positionCS = GetFullScreenTriangleVertexPosition(
            input.vertexID, UNITY_RAW_FAR_CLIP_VALUE);
        output.uv = output.positionCS.xy * 0.5 + 0.5;
    #if UNITY_UV_STARTS_AT_TOP
        output.uv.y = 1.0 - output.uv.y;
    #endif
        return output;
    }
    ENDHLSL

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "HDRenderPipeline"
            "ShaderGraphTargetId" = "WaterDecalSubTarget"
        }

        Pass
        {
            Name "Deformation"
            Cull Off
            ZTest Always
            ZWrite Off

            HLSLPROGRAM
            float4 Frag(Varyings input) : SV_Target
            {
                WakeSample w = SampleWake(input.uv);
                float froudeGain = smoothstep(0.10, 0.30, _WakeFroude);
                float divergentGain = lerp(0.35, 1.0, froudeGain);
                float waves = TRANSVERSE_WEIGHT * w.transverse +
                    DIVERGENT_WEIGHT * divergentGain * w.divergent;
                float elevation = w.edge *
                    (w.decay * w.wedge * waves + BOW_WEIGHT * w.bow);
                return float4(
                    clamp(elevation, -1.0, 1.0), 0.0, 0.0, 0.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
