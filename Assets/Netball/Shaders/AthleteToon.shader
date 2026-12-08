// Toon shading for the athletes, in URP. It follows the look of the Toony Colors Pro athlete shader used in Athletic Games:
// a toon ramp between shadow and highlight colours, a rim light, a matcap, reflections with a Fresnel falloff, and the skin,
// eye, hair, teeth and underpants colours picked from the body's UV layout. Kits use _Color with _UseUVColor off.
Shader "Netball/AthleteToon"
{
    Properties
    {
        _SkinColor ("Skin Color", Color) = (1, 0.8, 0.6, 1)
        _EyeColor ("Eye Color", Color) = (0, 0, 0, 1)
        _HairColor ("Hair Color", Color) = (0, 0, 0, 1)
        _UnderpantsColor ("Underpants Color", Color) = (0, 0, 0, 1)
        _OralCavityColor ("Oral Cavity Color", Color) = (0, 0, 0, 1)
        _TeethColor ("Teeth Color", Color) = (1, 1, 1, 1)
        _Saturation ("Saturation", Range(0, 2)) = 1
        [Toggle] _UseUVColor ("Use UV Colours (body)", Float) = 0
        _Color ("Colour (kit)", Color) = (1, 1, 1, 1)

        _HColor ("Highlight Color", Color) = (0.75, 0.75, 0.75, 1)
        _SColor ("Shadow Color", Color) = (0, 0, 0, 1)
        _RampThreshold ("Threshold", Range(0.01, 1)) = 0.5
        _RampSmoothing ("Smoothing", Range(0.001, 1)) = 0.5

        _RimColor ("Rim Color", Color) = (0.24, 0.24, 0.24, 1)
        _RimMin ("Rim Min", Range(0, 2)) = 0.84
        _RimMax ("Rim Max", Range(0, 2)) = 0.9

        [Toggle] _UseMatCap ("Enable MatCap", Float) = 0
        [NoScaleOffset] _MatCapTex ("MatCap (RGB)", 2D) = "black" {}
        _MatCapColor ("MatCap Color", Color) = (1, 1, 1, 1)

        [Toggle] _UseReflections ("Enable Reflections", Float) = 0
        _ReflectionColor ("Reflection Color", Color) = (1, 1, 1, 1)
        _ReflectionSmoothness ("Reflection Smoothness", Range(0, 1)) = 0.5
        [NoScaleOffset] _Cube ("Reflection Cubemap", Cube) = "black" {}
        _ReflectionCubemapColor ("Reflection Cubemap Color", Color) = (1, 1, 1, 1)
        _FresnelMin ("Fresnel Min", Range(0, 2)) = 0
        _FresnelMax ("Fresnel Max", Range(0, 2)) = 1.5
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        LOD 300

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _SHADOWS_SOFT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_MatCapTex);
            SAMPLER(sampler_MatCapTex);
            TEXTURECUBE(_Cube);
            SAMPLER(sampler_Cube);

            CBUFFER_START(UnityPerMaterial)
                half4 _SkinColor;
                half4 _EyeColor;
                half4 _HairColor;
                half4 _UnderpantsColor;
                half4 _OralCavityColor;
                half4 _TeethColor;
                half _Saturation;
                half _UseUVColor;
                half4 _Color;
                half4 _HColor;
                half4 _SColor;
                half _RampThreshold;
                half _RampSmoothing;
                half4 _RimColor;
                half _RimMin;
                half _RimMax;
                half _UseMatCap;
                half4 _MatCapColor;
                half _UseReflections;
                half4 _ReflectionColor;
                half _ReflectionSmoothness;
                half4 _ReflectionCubemapColor;
                half _FresnelMin;
                half _FresnelMax;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float4 shadowCoord : TEXCOORD3;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs positions = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normals = GetVertexNormalInputs(input.normalOS);
                output.positionCS = positions.positionCS;
                output.positionWS = positions.positionWS;
                output.normalWS = normals.normalWS;
                output.uv = input.uv;
                output.shadowCoord = GetShadowCoord(positions);
                return output;
            }

            // The body's UV layout picks the colour: x chooses the region, y scales it. Same as the Athletic Games shader.
            half3 UVColour(float2 uv)
            {
                half4 colour;
                if (uv.x > 0.75)
                {
                    if (uv.y < 0.05) colour = _OralCavityColor;
                    else if (uv.y < 0.1) colour = _TeethColor;
                    else colour = _SkinColor * uv.y;
                }
                else if (uv.x > 0.5) colour = _EyeColor * uv.y;
                else if (uv.x > 0.25) colour = _HairColor * uv.y;
                else colour = _UnderpantsColor * uv.y;
                return colour.rgb;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half3 albedo = lerp(_Color.rgb, UVColour(input.uv), _UseUVColor);
                half luminance = dot(albedo, half3(0.2126, 0.7152, 0.0722));
                albedo = luminance + _Saturation * (albedo - luminance);

                half3 normal = normalize(input.normalWS);
                half3 viewDir = normalize(GetWorldSpaceViewDir(input.positionWS));
                half ndv = abs(dot(viewDir, normal));

                Light mainLight = GetMainLight(input.shadowCoord);

                // Toon ramp: a soft step on the light angle, then shadow and highlight colours
                half ndl = saturate(dot(normal, mainLight.direction));
                half ramp = smoothstep(_RampThreshold - _RampSmoothing * 0.5, _RampThreshold + _RampSmoothing * 0.5, ndl);
                ramp *= mainLight.shadowAttenuation;
                half3 toon = lerp(_SColor.rgb, _HColor.rgb, ramp);

                half3 colour = albedo * mainLight.color * toon;
                colour += SampleSH(normal) * albedo;

                // Rim light on the edges, facing away from the camera
                half rim = smoothstep(_RimMin, _RimMax, 1 - ndv);
                colour += rim * _RimColor.rgb;

                // MatCap: the view-space normal looks up the matcap texture
                if (_UseMatCap > 0.5)
                {
                    float3 viewNormal = mul((float3x3)UNITY_MATRIX_V, normal);
                    float2 matcapUV = viewNormal.xy * 0.5 + 0.5;
                    colour += SAMPLE_TEXTURE2D(_MatCapTex, sampler_MatCapTex, matcapUV).rgb * _MatCapColor.rgb;
                }

                // Reflections: environment and cubemap, stronger at grazing angles (Fresnel)
                if (_UseReflections > 0.5)
                {
                    half3 reflectDir = reflect(-viewDir, normal);
                    half3 reflections = GlossyEnvironmentReflection(reflectDir, input.positionWS, 1 - _ReflectionSmoothness, 1);
                    reflections += SAMPLE_TEXTURECUBE(_Cube, sampler_Cube, reflectDir).rgb;
                    reflections *= _ReflectionCubemapColor.rgb;
                    half fresnel = smoothstep(_FresnelMin, _FresnelMax, 1 - ndv);
                    reflections *= fresnel;
                    reflections *= _ReflectionColor.rgb;
                    colour += reflections;
                }

                return half4(colour, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment

            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment

            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }
    }
}
