Shader "Custom/TCP2_UVColor_Toon"
{
    Properties
    {
        _SkinColor("Skin Color", Color) = (1,0.8,0.6,1)
        _EyeColor("Eye Color", Color) = (0,0,0,1)
        _HairColor("Hair Color", Color) = (0,0,0,1)
        _UnderpantsColor("Underpants Color", Color) = (0,0,0,1)
        _OralCavityColor("Oral Cavity Color", Color) = (0,0,0,1)
        _TeethColor("Teeth Color", Color) = (1,1,1,1)
        _Glossiness("Smoothness", Range(0,1)) = 0.5
        _Saturation("Saturation", Range(0,2)) = 1.0

        // TCP2 ramp and outline
        _Ramp("Ramp Texture", 2D) = "white" {}
        _OutlineColor("Outline Color", Color) = (0,0,0,1)
        _OutlineWidth("Outline Width", Range(0,0.1)) = 0.02
    }

        SubShader
        {
            Tags { "RenderType" = "Opaque" }
            LOD 200
            Cull Back

            // Outline Pass
            Pass
            {
                Name "OUTLINE"
                Tags { "LightMode" = "Always" }
                Cull Front
                ZWrite On
                ZTest LEqual
                Blend SrcAlpha OneMinusSrcAlpha
                CGPROGRAM
                #pragma vertex vertOutline
                #pragma fragment fragOutline
                #include "UnityCG.cginc"

                float _OutlineWidth;
                float4 _OutlineColor;

                struct appdata
                {
                    float4 vertex : POSITION;
                    float3 normal : NORMAL;
                };

                struct v2f
                {
                    float4 pos : SV_POSITION;
                };

                v2f vertOutline(appdata v)
                {
                    v2f o;
                    float3 norm = UnityObjectToWorldNormal(v.normal);
                    o.pos = UnityObjectToClipPos(v.vertex + float4(norm * _OutlineWidth, 0));
                    return o;
                }

                fixed4 fragOutline(v2f i) : SV_Target
                {
                    return _OutlineColor;
                }
                ENDCG
            }

            // Main (Toon) Pass
            Pass
            {
                Name "FORWARD"
                Tags { "LightMode" = "ForwardBase" }
                CGPROGRAM
                #pragma vertex vert
                #pragma fragment frag
                #include "UnityCG.cginc"

                sampler2D _Ramp;
                float4 _SkinColor, _EyeColor, _HairColor, _UnderpantsColor, _OralCavityColor, _TeethColor;
                half _Glossiness;
                half _Saturation;

                struct appdata
                {
                    float4 vertex : POSITION;
                    float3 normal : NORMAL;
                    float2 uv     : TEXCOORD0;
                };

                struct v2f
                {
                    float4 pos        : SV_POSITION;
                    float3 worldPos   : TEXCOORD1;
                    float3 worldNorm  : NORMAL;
                    float2 uv         : TEXCOORD0;
                };

                v2f vert(appdata v)
                {
                    v2f o;
                    o.pos = UnityObjectToClipPos(v.vertex);
                    o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                    o.worldNorm = UnityObjectToWorldNormal(v.normal);
                    o.uv = v.uv;
                    return o;
                }

                // Your UV-based color logic
                float4 GetColor(float4 SkinColor, float4 EyeColor, float4 HairColor, float4 UnderPantsColor, float4 OralCavityColor, float4 TeethColor, float XOffset, float YOffset)
                {
                    if (XOffset > 0.75)
                    {
                        if (YOffset < 0.05) return OralCavityColor;
                        else if (YOffset < 0.1) return TeethColor;
                        else return SkinColor * YOffset;
                    }
                    else if (XOffset > 0.5) return EyeColor * YOffset;
                    else if (XOffset > 0.25) return HairColor * YOffset;
                    else return UnderPantsColor * YOffset;
                }

                void Unity_Saturation_float(float3 In, float Saturation, out float3 Out)
                {
                    float luma = dot(In, float3(0.2126729, 0.7151522, 0.0721750));
                    Out = luma.xxx + Saturation * (In - luma.xxx);
                }

                fixed4 frag(v2f i) : SV_Target
                {
                    // Compute base color from UV zones
                    float3 baseCol;
                    float4 col = GetColor(_SkinColor, _EyeColor, _HairColor, _UnderpantsColor, _OralCavityColor, _TeethColor, i.uv.x, i.uv.y);
                    Unity_Saturation_float(col.rgb, _Saturation, baseCol);

                    // Sample ramp for toon shading
                    float NdotL = saturate(dot(normalize(i.worldNorm), normalize(UnityWorldSpaceLightDir(i.worldPos))));
                    float4 rampCol = tex2D(_Ramp, float2(NdotL, 0.5));

                    // Apply ramp and base color
                    float3 lit = baseCol * rampCol.rgb;

                    return fixed4(lit, 1);
                }
                ENDCG
            }
        }
            Fallback "Diffuse"
}
