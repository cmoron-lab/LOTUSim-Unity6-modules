// Copyright (c) 2026 Cyril Moron — EPL-2.0
// Paired Kelvin cusp packet. The controller captures its emission frame and
// convects the deformation in world water; turbulent foam stays separate.
Shader "LOTUSim/WakePacket"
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
    float _WakeLateralOffset;
    float _WakeWavelength;
    float _WakeCrestHalfLength;

    float PacketCrest(float2 posOS, float side)
    {
        float2 centre = float2(side * _WakeLateralOffset, 0.0);
        float2 waveVector = float2(
            side * rsqrt(3.0), sqrt(2.0 / 3.0));
        float2 tangent = float2(waveVector.y, -waveVector.x);
        float2 delta = posOS - centre;
        float normalDistance = dot(delta, waveVector);
        float tangentDistance = dot(delta, tangent);
        float wavelength = max(_WakeWavelength, 1e-3);
        float phase = TWO_PI * normalDistance / wavelength;
        float phaseStep = fwidth(phase);
        float bandLimit =
            1.0 - smoothstep(0.5 * PI, PI, phaseStep);
        float normalWidth = max(0.35 * wavelength, 0.012);
        float normalWindow = exp(-Sq(normalDistance / normalWidth));
        float tangentWindow = 1.0 - smoothstep(
            0.70 * _WakeCrestHalfLength,
            _WakeCrestHalfLength,
            abs(tangentDistance));
        return cos(phase) * bandLimit * normalWindow * tangentWindow;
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
                float2 posOS =
                    (input.uv - 0.5) * _WakeRegionSize.xy;
                float sideBlend = smoothstep(-0.02, 0.02, posOS.x);
                float wave = lerp(
                    PacketCrest(posOS, -1.0),
                    PacketCrest(posOS, 1.0),
                    sideBlend);
                float2 toBorder = saturate(
                    (1.0 - abs(input.uv * 2.0 - 1.0)) / 0.12);
                float2 feather =
                    toBorder * toBorder * (3.0 - 2.0 * toBorder);
                return float4(
                    clamp(
                        wave * feather.x * feather.y, -1.0, 1.0),
                    0.0, 0.0, 0.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
