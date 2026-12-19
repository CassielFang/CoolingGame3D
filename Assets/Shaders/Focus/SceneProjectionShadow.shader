Shader "CoolingGame/SceneProjectionShadow"
{
    Properties
    {
        _MainTex ("Projection Mask", 2D) = "white" {}
        _Cutoff ("Opacity Cutoff", Range(0, 1)) = 0.5
        _UseAlpha ("Use Alpha Channel", Float) = 0
        _WhiteIsOpaque ("White Is Opaque", Float) = 1
        _Strength ("Shadow Strength", Range(0, 1)) = 0.82
        _Softness ("Softness (UV radius)", Range(0, 0.05)) = 0.009
        _LightResponse ("Light Response", Range(0, 2)) = 1

        [Header(Key Light)]
        _LightPositionWS ("Light Position WS", Vector) = (0, 1.6, 0, 0)
        _LightDirectionWS ("Light Direction WS", Vector) = (0, -1, 0, 0)
        _LightColor ("Light Color", Color) = (1, 1, 1, 1)
        _LightIntensity ("Light Intensity", Float) = 0
        _LightRange ("Light Range", Float) = 4
        _LightSpotOuterCos ("Spot Outer Cos", Float) = 0.5
        _LightSpotInnerCos ("Spot Inner Cos", Float) = 0.94
        _LightKind ("Light Kind (0 = Spot, 1 = Point, 2 = Directional)", Float) = 0
        _KeyLightReferenceIntensity ("Reference Intensity", Float) = 4
    }

    // 直接把「影子」作为一层纹理叠加在桌面上，用乘法压暗被主光照亮的区域。
    // 不创建额外光源，也不走实时阴影管线，所以不会改变场景原有的光照结构。
    // 影子深浅由当前 KeyLight 的强度、距离、锥角和颜色逐帧驱动。
    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-10"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
            "DisableBatching" = "True"
        }

        Pass
        {
            Name "ShadowOverlay"
            Tags { "LightMode" = "UniversalForward" }

            Blend DstColor Zero
            ColorMask RGB
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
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
                float _Strength;
                float _Softness;
                float _LightResponse;
                float4 _LightPositionWS;
                float4 _LightDirectionWS;
                float4 _LightColor;
                float _LightIntensity;
                float _LightRange;
                float _LightSpotOuterCos;
                float _LightSpotInnerCos;
                float _LightKind;
                float _KeyLightReferenceIntensity;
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
                float3 positionWS : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionWS = positionWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                return output;
            }

            half SampleMask(float2 uv)
            {
                half4 mask = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv);

                // 灰度 Gobo 用亮度；透明抠图用 alpha。
                // WhiteIsOpaque = 1 时白色区域挡光，0 时黑色剪影挡光。
                half luma = dot(mask.rgb, half3(0.2126, 0.7152, 0.0722));
                return _UseAlpha > 0.5 ? mask.a : (_WhiteIsOpaque > 0.5 ? luma : 1.0 - luma);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half raw = SampleMask(input.uv);

                // 九点采样模拟投影边缘的半影。半径在 UV 空间里定义，层越高越虚。
                if (_Softness > 0.0001)
                {
                    float2 d = float2(_Softness, _Softness);
                    half sum = raw * 0.25;
                    sum += SampleMask(input.uv + float2(d.x, 0.0)) * 0.125;
                    sum += SampleMask(input.uv - float2(d.x, 0.0)) * 0.125;
                    sum += SampleMask(input.uv + float2(0.0, d.y)) * 0.125;
                    sum += SampleMask(input.uv - float2(0.0, d.y)) * 0.125;
                    float2 q = d * 0.70710678;
                    sum += SampleMask(input.uv + q) * 0.0625;
                    sum += SampleMask(input.uv - q) * 0.0625;
                    sum += SampleMask(input.uv + float2(q.x, -q.y)) * 0.0625;
                    sum += SampleMask(input.uv + float2(-q.x, q.y)) * 0.0625;
                    raw = sum;
                }

                // 同时保留遮罩自身的软边与截止阈值，阈值附近做平滑过渡。
                half edge = max(0.004, _Softness * 0.3 + 0.004);
                half coverage = smoothstep(_Cutoff - edge, _Cutoff + edge, raw);
                coverage *= _Strength;

                // 主光的光线变化：聚光锥、距离衰减、强度与颜色。
                float3 toFragment = input.positionWS - _LightPositionWS.xyz;
                float distanceToLight = length(toFragment);
                float3 lightToFragment = toFragment / max(distanceToLight, 0.0001);
                half cosAngle = dot(normalize(_LightDirectionWS.xyz), lightToFragment);
                half spot = _LightKind < 0.5
                    ? smoothstep(_LightSpotOuterCos, _LightSpotInnerCos, cosAngle)
                    : 1.0;
                half normalizedDistance = saturate(distanceToLight / max(_LightRange, 0.001));
                half rangeAttenuation = _LightKind > 1.5
                    ? 1.0
                    : pow(saturate(1.0 - pow(normalizedDistance, 4.0)), 2.0);

                half3 lightColor = _LightColor.rgb;
                half lightPeak = max(max(lightColor.r, lightColor.g), lightColor.b);
                half lightLevel = saturate(
                    spot * rangeAttenuation
                    * _LightIntensity
                    * lightPeak
                    / max(_KeyLightReferenceIntensity, 0.001));
                half lightFactor = saturate(lightLevel * _LightResponse);

                half3 colorNormalized = lightColor / max(lightPeak, 0.001);
                half3 removal = coverage * lightFactor * colorNormalized;
                return half4(saturate(1.0 - removal), 1.0);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
