// Copyright (c) 2026 Cyril Moron — EPL-2.0
//
// Analytic Kelvin wake, rendered as an HDRP water decal.
//
// CONTRACT (HDRP 17.3, com.unity.render-pipelines.high-definition):
//   * WaterDecal.IsValidMaterial() rejects any material whose active subshader
//     does not carry the tag ShaderGraphTargetId = WaterDecalSubTarget.
//   * WaterSystem culls decals on the material floats _AffectDeformation /
//     _AffectFoam (HDShaderIDs.kAffectsDeformation / kAffectsFoam); a material
//     without them is never atlased.
//   * The atlas compositor looks the passes up BY NAME with
//     nameof(WaterDecal.PassType.*) -> "Deformation" and "Foam". It then draws
//     them with DrawProcedural(MeshTopology.Triangles, 3): a full-screen
//     triangle, viewport clipped to this decal's slot of the shared atlas.
//   * Atlas format is R16G16B16A16_SNorm, so every channel must stay in [-1, 1].
//   * Channel layout of a slot, per WaterSystem's own comment:
//         R: deformation height   G: surface foam   B: deep foam
//     The Deformation composite pass reads .xyz as
//     (height, horizontalX, horizontalZ) and scales it by WaterDecal.amplitude.
//     The Foam composite pass reads .yz and scales it by
//     (surfaceFoamDimmer, deepFoamDimmer) * deltaTime -- foam is INJECTED into
//     a persistent, world-space, exponentially attenuated foam buffer, which is
//     what makes the trail survive behind a moving hull.
//   * ShuffleDisplacement() (WaterUtilities.hlsl) maps the deformation triplet
//     to a world displacement as (-y, x, -z): the horizontal channels are
//     negated, and they are NOT rotated into decal space, so they must be
//     authored in world XZ -- hence _WakeHullAxis.
//
// The wake shape is steady in the hull frame (that is what a Kelvin pattern
// is), so this shader takes no time input: it is a pure function of the decal
// UV and the speed-derived uniforms. Redrawing the slot every frame therefore
// produces identical texels, which is why per-frame atlas updates cannot
// flicker on their own.
// WAKE_VERSION 5 — wavelength floor for RC speeds
Shader "LOTUSim/WakeDecal"
{
    Properties
    {
        [HideInInspector] _AffectDeformation("Affect Deformation", Float) = 1
        [HideInInspector] _AffectFoam("Affect Foam", Float) = 1
    }

    HLSLINCLUDE
    #pragma target 4.5
    #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch switch2

    #pragma vertex Vert
    #pragma fragment Frag

    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

    // Set per frame from NativeFoamWakeController through a MaterialPropertyBlock.
    // Plain globals rather than a UnityPerMaterial cbuffer: the SRP batcher never
    // sees this shader (the compositor issues a bare DrawProcedural with an MPB).
    float4 _WakeRegionSize;   // xy = decal footprint in metres (x across, y along)
    float4 _WakeHullAxis;     // xy = hull forward in world XZ, zw = hull starboard
    float _WakeBowMargin;     // metres of footprint ahead of the stem
    float _WakeHullLength;    // metres, waterline length; sets every hull-scale feature
    float _WakeWavelength;    // metres, deep-water transverse wavelength 2*pi*V^2/g

    // ---- geometry constants ------------------------------------------------
    // Kelvin half-angle: sin(mu) = 1/3, hence tan(mu) = 1/(2*sqrt(2)). The same
    // number falls out of the stationary-phase discriminant below (1 - 8m^2 >= 0),
    // which is why it is written as rsqrt(8) in both places.
    #define KELVIN_TAN          rsqrt(8.0)
    // Stylised floor: at real RC race speed (0.35 m/s) the physical wavelength
    // is 2*pi*V^2/g = 8 cm and the band limiter erases it. Readability wins.
    #define MIN_WAVELENGTH      0.22
    #define MIN_ASTERN          0.01    // m; keeps the ray angle finite at the stem
    #define MIN_ONE_MINUS_U     0.01    // guards 1/sqrt(1-sin^2(theta)) on the track

    // ---- band limiting -----------------------------------------------------
    // The decal is resampled into the water's deformation/foam grid, so any crest
    // finer than a couple of destination texels turns into specular sparkle. The
    // wave amplitude is faded out as the per-pixel phase step approaches Nyquist
    // (pi rad/pixel). This is what makes a slow boat stop shimmering: its
    // wavelength collapses as V^2 and the pattern simply fades instead of aliasing.
    #define PHASE_STEP_CLEAN    (0.5 * PI)
    #define PHASE_STEP_NYQUIST  PI

    // ---- shape weights (fractions of the normalised [-1,1] output) ---------
    #define TRANSVERSE_WEIGHT   0.45
    #define DIVERGENT_WEIGHT    0.40
    #define BOW_WEIGHT          0.85
    #define HORIZONTAL_WEIGHT   0.35

    // ---- feature extents, as fractions of the hull length ------------------
    #define BOW_HALF_BEAM       0.14
    #define BOW_HALF_RUN        0.22
    #define TRAIL_HALF_BEAM     0.16
    #define DEEP_TRAIL_BEAM     0.34

    // ---- foam mix ----------------------------------------------------------
    #define ARM_BAND_WIDTH      0.13    // fraction of the half-angle the arm foam spans
    #define ARM_CREST_BASE      0.35    // foam left in the arm troughs
    #define ARM_FOAM            0.85
    #define TRAIL_FOAM          0.70
    #define BOW_FOAM            0.60
    #define DEEP_TRAIL_FOAM     0.80
    #define DEEP_BOW_FOAM       0.35
    #define NOISE_FLOOR         0.45    // 1 = no breakup at all
    #define NOISE_CELLS_PER_M   3.5
    #define EDGE_FEATHER        0.16    // fraction of the footprint faded at each border

    float WakeSq(float x) { return x * x; }

    float WakeHash21(float2 p)
    {
        p = frac(p * float2(127.1, 311.7));
        p += dot(p, p + 34.23);
        return frac(p.x * p.y);
    }

    float WakeValueNoise(float2 p)
    {
        float2 i = floor(p);
        float2 f = frac(p);
        f = f * f * (3.0 - 2.0 * f);
        float a = WakeHash21(i);
        float b = WakeHash21(i + float2(1.0, 0.0));
        float c = WakeHash21(i + float2(0.0, 1.0));
        float d = WakeHash21(i + float2(1.0, 1.0));
        return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
    }

    // A crest of the Kelvin pattern is the locus, at wave direction theta and
    // with u = sin^2(theta):
    //     X = a cos(theta)(1 + u) / (1 + 2u)     (astern of the source)
    //     Y = a sin(theta)cos^2(theta) / (1 + 2u)   (abeam)
    // so a = n * lambda indexes the crests and Y/X = sin(theta)cos(theta)/(1+u)
    // depends on the ray direction alone. Inverting that relation for
    // m = tan(alpha) = Y/X gives a quadratic in u whose discriminant is
    // 1 - 8m^2 -- real exactly inside the 19.47 deg wedge, with the transverse
    // root (small u) and the divergent root (large u) merging on the caustic.
    float WakePhaseDistance(float u, float astern)
    {
        float cosTheta = sqrt(max(1.0 - u, MIN_ONE_MINUS_U));
        return astern * (1.0 + 2.0 * u) / (cosTheta * (1.0 + u));
    }

    // cos(phase) of one wave system, faded out where it can no longer be resolved.
    float WakeBandLimitedWave(float phaseDistance, float wavelength)
    {
        float phase = TWO_PI * phaseDistance / max(wavelength, MIN_WAVELENGTH);
        float step = fwidth(phase);
        return cos(phase) * (1.0 - smoothstep(PHASE_STEP_CLEAN, PHASE_STEP_NYQUIST, step));
    }

    struct WakeSample
    {
        float2 posOS;     // metres in decal space: x starboard, y forward
        float astern;     // metres aft of the stem
        float wedge;      // 1 inside the Kelvin wedge, fading to 0 just outside
        float armBand;    // peaks on the caustic, where the arms break
        float transverse; // band-limited transverse crest signal in [-1,1]
        float divergent;  // band-limited divergent crest signal in [-1,1]
        float decay;      // amplitude falloff with distance aft
        float bow;        // bow-wave hump in [0,1]
        float edge;       // footprint feather in [0,1]
    };

    // Every term is branchless on purpose: fwidth() is undefined under divergent
    // control flow, and the whole point of the band limiter is that it stays valid.
    WakeSample SampleWake(float2 uv)
    {
        WakeSample w;

        // Empirical (WakeTest bench): the atlas maps u ALONG the region and v
        // across it — the giant sideways arcs before this swap were the pattern
        // stretched over the wrong axis.
        w.posOS = (float2(uv.y, uv.x) - 0.5) * _WakeRegionSize.xy;
        float stemY = _WakeRegionSize.y * 0.5 - _WakeBowMargin;
        w.astern = max(stemY - w.posOS.y, 0.0);

        float asternSafe = max(w.astern, MIN_ASTERN);
        float normalisedAngle = abs(w.posOS.x) / (asternSafe * KELVIN_TAN);
        w.wedge = 1.0 - smoothstep(0.92, 1.12, normalisedAngle);
        w.armBand = exp(-WakeSq((normalisedAngle - 1.0) / ARM_BAND_WIDTH));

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

        // Divergent waves vanish on the track and peak on the caustic; transverse
        // waves do the opposite. Blending them this way also keeps the divergent
        // phase (which diverges as 1/cos(theta)) away from the centreline.
        w.transverse *= 1.0 - smoothstep(0.55, 1.0, normalisedAngle);
        w.divergent *= smoothstep(0.10, 0.55, normalisedAngle);

        float hull = max(_WakeHullLength, 1e-3);
        w.decay = rsqrt(1.0 + w.astern / hull);

        float2 bowVec = float2(w.posOS.x / (BOW_HALF_BEAM * hull),
                               (w.posOS.y - stemY) / (BOW_HALF_RUN * hull));
        w.bow = exp(-dot(bowVec, bowVec));

        // No hard border anywhere: a hard-edged footprint sliding sub-texel over
        // the water grid is exactly what made the Phase 1 patch blink.
        float2 toBorder = saturate((1.0 - abs(uv * 2.0 - 1.0)) / EDGE_FEATHER);
        float2 feather = toBorder * toBorder * (3.0 - 2.0 * toBorder);
        w.edge = feather.x * feather.y;

        return w;
    }

    struct Attributes
    {
        uint vertexID : SV_VertexID;
    };

    struct Varyings
    {
        float4 positionCS : SV_POSITION;
        float2 uv : TEXCOORD0;
    };

    // Same construction as HDRP's WaterDecalShaderPass.template: a full-screen
    // triangle over the atlas slot, with the y flip the template applies whenever
    // its _FlipY uniform is 0 -- which it always is for water decals, nothing in
    // the water system ever writes it.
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
        // WaterDecal.IsValidMaterial() checks this tag in the editor; without it
        // the decal is silently skipped by the culling loop.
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
            // No blend: the compositor never clears the slot, it overwrites it.

            HLSLPROGRAM
            // Set globally by WaterSystem from
            // RenderPipelineSettings.supportWaterHorizontalDeformation; when it is
            // off the water's deformation buffer is single channel and the
            // horizontal pair would be dropped anyway.
            #pragma multi_compile _ HORIZONTAL_DEFORMATION

            float4 Frag(Varyings input) : SV_Target
            {
                WakeSample w = SampleWake(input.uv);

                float waves = TRANSVERSE_WEIGHT * w.transverse
                            + DIVERGENT_WEIGHT * w.divergent;
                // Physically the RC wake is centimetres tall; readable on
                // screen needs exaggeration. Tune by eye on the WakeTest bench.
                #define VISUAL_GAIN 3.5
                float elevation = VISUAL_GAIN * w.edge
                    * (w.decay * w.wedge * waves + BOW_WEIGHT * w.bow);

                float2 horizontal = 0.0;
            #ifdef HORIZONTAL_DEFORMATION
                // A modest outward push at the bow lobes, where the stem actually
                // shoulders water aside. Authored in world XZ (the compositor does
                // not rotate these channels) and negated to cancel the (-y, x, -z)
                // shuffle the deformation compute applies.
                float2 starboard = _WakeHullAxis.zw;
                float push = HORIZONTAL_WEIGHT * w.bow * sign(w.posOS.x);
                horizontal = -starboard * push;
            #endif

                return float4(clamp(elevation, -1.0, 1.0),
                              clamp(horizontal, -1.0, 1.0), 0.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Foam"

            Cull Off
            ZTest Always
            ZWrite Off

            HLSLPROGRAM
            float4 Frag(Varyings input) : SV_Target
            {
                WakeSample w = SampleWake(input.uv);

                float hull = max(_WakeHullLength, 1e-3);
                float trailLength = max(_WakeRegionSize.y - _WakeBowMargin, 1e-3);
                float sternFade = saturate(1.0 - w.astern / trailLength);

                float noise = WakeValueNoise(w.posOS * NOISE_CELLS_PER_M);
                float breakup = NOISE_FLOOR + (1.0 - NOISE_FLOOR) * noise;

                // Arms: foam rides the caustic, brightest on the divergent crests.
                float crest = saturate(w.divergent);
                float arms = w.armBand
                    * (ARM_CREST_BASE + (1.0 - ARM_CREST_BASE) * crest) * w.decay;

                // Centre trail: the turbulent water the hull leaves behind.
                float trail = exp(-WakeSq(w.posOS.x / (TRAIL_HALF_BEAM * hull)))
                    * sternFade;
                float deepTrail = exp(-WakeSq(w.posOS.x / (DEEP_TRAIL_BEAM * hull)))
                    * sternFade;

                float surface = w.edge * breakup
                    * (ARM_FOAM * arms + TRAIL_FOAM * trail + BOW_FOAM * w.bow);
                float deep = w.edge
                    * (DEEP_TRAIL_FOAM * deepTrail + DEEP_BOW_FOAM * w.bow);

                // The composite pass reads .yz of this slot, matching the atlas
                // layout comment (R deformation, G surface foam, B deep foam).
                // R is filled with the surface value too, so the shader still
                // behaves if a future HDRP reads .xy instead.
                return float4(saturate(surface), saturate(surface),
                              saturate(deep), 0.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
