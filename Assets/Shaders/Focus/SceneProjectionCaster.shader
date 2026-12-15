Shader "CoolingGame/SceneProjectionCaster"
{
    Properties
    {
        _MainTex ("Projection Mask", 2D) = "white" {}
        _Cutoff ("Opacity Cutoff", Range(0, 1)) = 0.5
        _UseAlpha ("Use Alpha Channel", Float) = 0
        _WhiteIsOpaque ("White Is Opaque", Float) = 1
    }

    // 只进入阴影贴图，不进入相机颜色缓冲。
    // 遮挡物挂在 ShadowsOnly 的 Quad 上，画面里看不到它，但它会挡住主光。
    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "AlphaTest"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
            "DisableBatching" = "True"
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ColorMask 0
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float _Cutoff;
                float _UseAlpha;
                float _WhiteIsOpaque;
            CBUFFER_END

            // 由 URP 阴影渲染路径在渲染遮挡物时写入。
            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);

            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif

                float4 positionCS = TransformWorldToHClip(
                    ApplyShadowBias(positionWS, normalWS, lightDirectionWS));

            #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif

                output.positionCS = positionCS;
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 mask = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);

                // 灰度 Gobo 用亮度；透明抠图用 alpha。
                // WhiteIsOpaque = 1 时白色区域挡光，0 时黑色剪影挡光。
                half luma = dot(mask.rgb, half3(0.2126, 0.7152, 0.0722));
                half opacity = _UseAlpha > 0.5 ? mask.a : (_WhiteIsOpaque > 0.5 ? luma : 1.0 - luma);

                clip(opacity - _Cutoff);
                return 0;
            }
            ENDHLSL
        }
    }

    FallBack Off
}
