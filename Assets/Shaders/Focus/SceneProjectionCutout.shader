Shader "CoolingGame/SceneProjectionCutout"
{
    Properties
    {
        _MainTex ("Cutout Mask", 2D) = "white" {}
        _Cutoff ("Opacity Cutoff", Range(0, 1)) = 0.5
        _UseAlpha ("Use Alpha Channel", Float) = 0
        _WhiteIsOpaque ("White Is Opaque", Float) = 1
        [HDR] _Color ("Debug Silhouette Color", Color) = (0.85, 0.92, 1, 1)
    }

    // 投影用剪影板：遮罩决定实体形状，实体部分挡光并写入真实 Shadow Map。
    // 前向通道只给调试镜头显示板子本身（游戏镜头外），游戏相机看不到它。
    SubShader
    {
        Tags
        {
            "RenderType" = "TransparentCutout"
            "Queue" = "AlphaTest"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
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
                float4 _Color;
            CBUFFER_END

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

            half SampleMask(float2 uv)
            {
                half4 mask = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv);
                half luma = dot(mask.rgb, half3(0.2126, 0.7152, 0.0722));
                return _UseAlpha > 0.5 ? mask.a : (_WhiteIsOpaque > 0.5 ? luma : 1.0 - luma);
            }

            Varyings ShadowVert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif

                output.positionCS = positionCS;
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                return output;
            }

            half4 ShadowFrag(Varyings input) : SV_Target
            {
                half mask = SampleMask(input.uv);
                clip(mask - _Cutoff);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ForwardUnlit"
            Tags { "LightMode" = "UniversalForward" }

            ZWrite On
            ZTest LEqual
            Cull Off
            Blend Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float _Cutoff;
                float _UseAlpha;
                float _WhiteIsOpaque;
                float4 _Color;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            half SampleMask(float2 uv)
            {
                half4 mask = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv);
                half luma = dot(mask.rgb, half3(0.2126, 0.7152, 0.0722));
                return _UseAlpha > 0.5 ? mask.a : (_WhiteIsOpaque > 0.5 ? luma : 1.0 - luma);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half mask = SampleMask(input.uv);
                clip(mask - _Cutoff);
                return _Color;
            }
            ENDHLSL
        }
    }

    FallBack Off
}
