// Toony Colors Pro+Mobile 2
// (c) 2014-2021 Jean Moreno

Shader "Docski/AthleteShaderV2"
{
	Properties
	{
		//================================
		// Injected Code for 'Properties/Start'
		[TCP2Separator]
		_SkinColor("Skin Color", Color) = (1, 0.8, 0.6, 1)
		_EyeColor("Eye Color", Color) = (0, 0, 0, 1)
		_HairColor("Hair Color", Color) = (0, 0, 0, 1)
		_UnderpantsColor("Underpants Color", Color) = (0, 0, 0, 1)
		_OralCavityColor("Oral Cavity Color", Color) = (0, 0, 0, 1)
		_TeethColor("Teeth Color", Color) = (1, 1, 1, 1)
		_Saturation("Saturation", Range(0, 2)) = 1.0
		//================================

		[TCP2HeaderHelp(Base)]
		_Color ("Color", Color) = (1,1,1,1)
		[TCP2ColorNoAlpha] _HColor ("Highlight Color", Color) = (0.75,0.75,0.75,1)
		[TCP2ColorNoAlpha] _SColor ("Shadow Color", Color) = (0.2,0.2,0.2,1)
		_MainTex ("Albedo", 2D) = "white" {}
		[TCP2Separator]

		[TCP2Header(Ramp Shading)]
		_RampThreshold ("Threshold", Range(0.01,1)) = 0.5
		_RampSmoothing ("Smoothing", Range(0.001,1)) = 0.5
		[TCP2Separator]
		
		[TCP2HeaderHelp(Rim Lighting)]
		[Toggle(TCP2_RIM_LIGHTING)] _UseRim ("Enable Rim Lighting", Float) = 0
		[TCP2ColorNoAlpha] _RimColor ("Rim Color", Color) = (0.8,0.8,0.8,0.5)
		_RimMin ("Rim Min", Range(0,2)) = 0.5
		_RimMax ("Rim Max", Range(0,2)) = 1
		[TCP2Separator]

		[TCP2HeaderHelp(Reflections)]
		[Toggle(TCP2_REFLECTIONS)] _UseReflections ("Enable Reflections", Float) = 0
		[TCP2ColorNoAlpha] _ReflectionColor ("Color", Color) = (1,1,1,1)
		_ReflectionSmoothness ("Smoothness", Range(0,1)) = 0.5
		
		[NoScaleOffset] _Cube ("Reflection Cubemap", Cube) = "black" {}
		[TCP2ColorNoAlpha] _ReflectionCubemapColor ("Color", Color) = (1,1,1,1)
		_FresnelMin ("Fresnel Min", Range(0,2)) = 0
		_FresnelMax ("Fresnel Max", Range(0,2)) = 1.5
		[TCP2Separator]
		
		[TCP2HeaderHelp(MatCap)]
		[Toggle(TCP2_MATCAP)] _UseMatCap ("Enable MatCap", Float) = 0
		[NoScaleOffset] _MatCapTex ("MatCap (RGB)", 2D) = "black" {}
		[TCP2ColorNoAlpha] _MatCapColor ("MatCap Color", Color) = (1,1,1,1)
		[TCP2Separator]
		
		// Injection Point: 'Properties/End'

		// Avoid compile error if the properties are ending with a drawer
		[HideInInspector] __dummy__ ("unused", Float) = 0
	}

	SubShader
	{
		Tags
		{
			"RenderType"="Opaque"
			// Injection Point: 'SubShader/Tags'
		}

		// Injection Point: 'SubShader/Shader States'

		CGINCLUDE

		#include "UnityCG.cginc"
		#include "UnityLightingCommon.cginc"	// needed for LightColor

		// Texture/Sampler abstraction
		#define TCP2_TEX2D_WITH_SAMPLER(tex)						UNITY_DECLARE_TEX2D(tex)
		#define TCP2_TEX2D_NO_SAMPLER(tex)							UNITY_DECLARE_TEX2D_NOSAMPLER(tex)
		#define TCP2_TEX2D_SAMPLE(tex, samplertex, coord)			UNITY_SAMPLE_TEX2D_SAMPLER(tex, samplertex, coord)
		#define TCP2_TEX2D_SAMPLE_LOD(tex, samplertex, coord, lod)	UNITY_SAMPLE_TEX2D_SAMPLER_LOD(tex, samplertex, coord, lod)

		//================================
		// Injected Code for 'Include Files'
		float4 GetUVColor(float4 Skin, float4 Eye, float4 Hair, float4 Underp, float4 Oral, float4 Teeth, float x, float y)
		{
		    if (x > 0.75)
		    {
		        if (y < 0.05)   return Oral;
		        else if (y < 0.1) return Teeth;
		        else             return Skin * y;
		    }
		    else if (x > 0.5)  return Eye * y;
		    else if (x > 0.25) return Hair * y;
		    else               return Underp * y;
		}
		
		void Unity_Sat(float3 inCol, float sat, out float3 outCol)
		{
		    float l = dot(inCol, float3(0.2126, 0.7152, 0.0722));
		    outCol = l.xxx + sat * (inCol - l.xxx);
		}
		
		// Add uv_texcoord to the Surface Input struct
		//================================

		// Shader Properties
		TCP2_TEX2D_WITH_SAMPLER(_MainTex);
		
		// Shader Properties
		float4 _MainTex_ST;
		fixed4 _Color;
		fixed4 _MatCapColor;
		float _RampThreshold;
		float _RampSmoothing;
		fixed4 _HColor;
		fixed4 _SColor;
		float _RimMin;
		float _RimMax;
		fixed4 _RimColor;
		fixed4 _ReflectionCubemapColor;
		float _FresnelMin;
		float _FresnelMax;
		fixed4 _ReflectionColor;
		float _ReflectionSmoothness;

		// Injection Point: 'Variables/Outside CBuffer'
		//================================
		// Injected Code for 'Variables/Inside CBuffer'
		half4 _SkinColor;
		half4 _EyeColor;
		half4 _HairColor;
		half4 _UnderpantsColor;
		half4 _OralCavityColor;
		half4 _TeethColor;
		float _Saturation;
		//================================

		samplerCUBE _Cube;
		sampler2D _MatCapTex;

		// Injection Point: 'Functions'

		ENDCG

		// Main Surface Shader
		// Injection Point: 'Main Pass/Shader States'

		CGPROGRAM

		#pragma surface surf ToonyColorsCustom vertex:vertex_surface exclude_path:deferred exclude_path:prepass keepalpha nolightmap nofog nolppv
		#pragma target 3.0
		// Injection Point: 'Main Pass/Pragma'

		//================================================================
		// SHADER KEYWORDS

		#pragma shader_feature_local_fragment TCP2_RIM_LIGHTING
		#pragma shader_feature_local_fragment TCP2_REFLECTIONS
		#pragma shader_feature_local TCP2_MATCAP

		//================================================================
		// STRUCTS

		// Vertex input
		struct appdata_tcp2
		{
			float4 vertex : POSITION;
			float3 normal : NORMAL;
			float4 texcoord0 : TEXCOORD0;
			float4 texcoord1 : TEXCOORD1;
			float4 texcoord2 : TEXCOORD2;
		#if defined(LIGHTMAP_ON) && defined(DIRLIGHTMAP_COMBINED)
			half4 tangent : TANGENT;
		#endif
			// Injection Point: 'Main Pass/Attributes'
			UNITY_VERTEX_INPUT_INSTANCE_ID
		};

		struct Input
		{
			half3 viewDir;
			half3 worldNormal; INTERNAL_DATA
			half2 matcap;
			float2 texcoord0;
			// Injection Point: 'Main Pass/Surface Input'
		};

		//================================================================

		// Custom SurfaceOutput
		struct SurfaceOutputCustom
		{
			half atten;
			half3 Albedo;
			half3 Normal;
			half3 worldNormal;
			half3 Emission;
			half Specular;
			half Gloss;
			half Alpha;
			half ndv;
			half ndvRaw;

			Input input;

			// Shader Properties
			float __rampThreshold;
			float __rampSmoothing;
			float3 __highlightColor;
			float3 __shadowColor;
			float __ambientIntensity;
			float __rimMin;
			float __rimMax;
			float3 __rimColor;
			float __rimStrength;
			float3 __reflectionCubemapColor;
			float __fresnelMin;
			float __fresnelMax;
			float3 __reflectionColor;
			float __reflectionSmoothness;
		};

		//================================================================
		// VERTEX FUNCTION

		void vertex_surface(inout appdata_tcp2 v, out Input output)
		{
			UNITY_INITIALIZE_OUTPUT(Input, output);

			// Injection Point: 'Main Pass/Vertex Shader/Start'

			// Texture Coordinates
			output.texcoord0.xy = v.texcoord0.xy * _MainTex_ST.xy + _MainTex_ST.zw;

			#if defined(TCP2_MATCAP)
			//MatCap
			float3 worldNorm = normalize(unity_WorldToObject[0].xyz * v.normal.x + unity_WorldToObject[1].xyz * v.normal.y + unity_WorldToObject[2].xyz * v.normal.z);
			worldNorm = mul((float3x3)UNITY_MATRIX_V, worldNorm);
			output.matcap = worldNorm.xy * 0.5 + 0.5;
			#endif

			// Injection Point: 'Main Pass/Vertex Shader/End'
		}

		//================================================================
		// SURFACE FUNCTION

		void surf(Input input, inout SurfaceOutputCustom output)
		{
			// Injection Point: 'Main Pass/Surface Function/Start'
			// Shader Properties Sampling
			float4 __albedo = ( TCP2_TEX2D_SAMPLE(_MainTex, _MainTex, input.texcoord0.xy).rgba );
			float4 __mainColor = ( _Color.rgba );
			float __alpha = ( __albedo.a * __mainColor.a );
			float3 __matcapColor = ( _MatCapColor.rgb );
			output.__rampThreshold = ( _RampThreshold );
			output.__rampSmoothing = ( _RampSmoothing );
			output.__highlightColor = ( _HColor.rgb );
			output.__shadowColor = ( _SColor.rgb );
			output.__ambientIntensity = ( 1.0 );
			output.__rimMin = ( _RimMin );
			output.__rimMax = ( _RimMax );
			output.__rimColor = ( _RimColor.rgb );
			output.__rimStrength = ( 1.0 );
			output.__reflectionCubemapColor = ( _ReflectionCubemapColor.rgb );
			output.__fresnelMin = ( _FresnelMin );
			output.__fresnelMax = ( _FresnelMax );
			output.__reflectionColor = ( _ReflectionColor.rgb );
			output.__reflectionSmoothness = ( _ReflectionSmoothness );

			output.input = input;

			half3 worldNormal = WorldNormalVector(input, output.Normal);
			output.worldNormal = worldNormal;

			half ndv = abs(dot(input.viewDir, normalize(output.Normal.xyz)));
			half ndvRaw = ndv;
			output.ndv = ndv;
			output.ndvRaw = ndvRaw;

			output.Albedo = __albedo.rgb;
			output.Alpha = __alpha;

			output.Albedo *= __mainColor.rgb;
			
			//MatCap
			#if defined(TCP2_MATCAP)
			fixed3 matcap = tex2D(_MatCapTex, input.matcap).rgb * __matcapColor;
			output.Emission += matcap;
			#endif

			//================================
			// Injected Code for 'Main Pass/Surface Function/End'
			{
			    float4 uvc = GetUVColor(
			        _SkinColor, _EyeColor, _HairColor,
			        _UnderpantsColor, _OralCavityColor, _TeethColor,
			        input.texcoord0.x, input.texcoord0.y
			    );
			    float3 satCol;
			    Unity_Sat(uvc.rgb, _Saturation, satCol);
			    output.Albedo = satCol;
			}
			//================================

		}

		//================================================================
		// LIGHTING FUNCTION

		inline half4 LightingToonyColorsCustom(inout SurfaceOutputCustom surface, half3 viewDir, UnityGI gi)
		{
			// Injection Point: 'Main Pass/Lighting Function/Start'

			half ndv = surface.ndv;
			half3 lightDir = gi.light.dir;
			#if defined(UNITY_PASS_FORWARDBASE)
				half3 lightColor = _LightColor0.rgb;
				half atten = surface.atten;
			#else
				// extract attenuation from point/spot lights
				half3 lightColor = _LightColor0.rgb;
				half atten = max(gi.light.color.r, max(gi.light.color.g, gi.light.color.b)) / max(_LightColor0.r, max(_LightColor0.g, _LightColor0.b));
			#endif

			half3 normal = normalize(surface.Normal);
			half ndl = dot(normal, lightDir);
			half3 ramp;
			
			#define		RAMP_THRESHOLD	surface.__rampThreshold
			#define		RAMP_SMOOTH		surface.__rampSmoothing
			ndl = saturate(ndl);
			ramp = smoothstep(RAMP_THRESHOLD - RAMP_SMOOTH*0.5, RAMP_THRESHOLD + RAMP_SMOOTH*0.5, ndl);

			// Apply attenuation (shadowmaps & point/spot lights attenuation)
			ramp *= atten;

			// Highlight/Shadow Colors
			#if !defined(UNITY_PASS_FORWARDBASE)
				ramp = lerp(half3(0,0,0), surface.__highlightColor, ramp);
			#else
				ramp = lerp(surface.__shadowColor, surface.__highlightColor, ramp);
			#endif

			// Output color
			half4 color;
			color.rgb = surface.Albedo * lightColor.rgb * ramp;
			color.a = surface.Alpha;

			// Apply indirect lighting (ambient)
			half occlusion = 1;
			#ifdef UNITY_LIGHT_FUNCTION_APPLY_INDIRECT
				half3 ambient = gi.indirect.diffuse;
				ambient *= surface.Albedo * occlusion * surface.__ambientIntensity;

				color.rgb += ambient;
			#endif

			// Rim Lighting
			#if defined(TCP2_RIM_LIGHTING)
			#if !defined(UNITY_PASS_FORWARDADD)
			half rim = 1 - surface.ndvRaw;
			rim = ( rim );
			half rimMin = surface.__rimMin;
			half rimMax = surface.__rimMax;
			rim = smoothstep(rimMin, rimMax, rim);
			half3 rimColor = surface.__rimColor;
			half rimStrength = surface.__rimStrength;
			color.rgb += rim * rimColor * rimStrength;
			#endif
			#endif
			// ForwardBase pass only
			#if !defined(UNITY_PASS_FORWARDADD)

				#if defined(TCP2_REFLECTIONS)
					// Reflection probes/skybox
					half3 reflections = gi.indirect.specular * occlusion;
					#if defined(TCP2_REFLECTIONS)
					// Reflection cubemap
					half3 reflectVector = reflect(-viewDir, surface.worldNormal);
					reflections.rgb += texCUBE(_Cube, reflectVector).rgb;
					reflections.rgb *= surface.__reflectionCubemapColor;
					#endif
					half fresnelMin = surface.__fresnelMin;
					half fresnelMax = surface.__fresnelMax;
					half fresnelTerm = smoothstep(fresnelMin, fresnelMax, 1 - surface.ndvRaw);
					reflections *= fresnelTerm;
					reflections *= surface.__reflectionColor;
					color.rgb += reflections;
				#endif

			#endif
			// Injection Point: 'Main Pass/Lighting Function/End'

			return color;
		}

		void LightingToonyColorsCustom_GI(inout SurfaceOutputCustom surface, UnityGIInput data, inout UnityGI gi)
		{
			// Injection Point: 'Main Pass/GI Function/Start'
			half3 normal = surface.Normal;

			#if defined(TCP2_REFLECTIONS)
			// GI with reflection probes support
			half smoothness = surface.__reflectionSmoothness;
			Unity_GlossyEnvironmentData g = UnityGlossyEnvironmentSetup(smoothness, data.worldViewDir, normal, half3(0,0,0));	// last parameter is actually unused
			gi = UnityGlobalIllumination(data, 1.0, normal, g); // occlusion is applied in the lighting function, if necessary
			#else
			gi = UnityGlobalIllumination(data, 1.0, normal); // occlusion is applied in the lighting function, if necessary
			#endif

			surface.atten = data.atten; // transfer attenuation to lighting function
			gi.light.color = _LightColor0.rgb; // remove attenuation

			// Injection Point: 'Main Pass/GI Function/End'
		}

		ENDCG

	}

	Fallback "Diffuse"
	CustomEditor "ToonyColorsPro.ShaderGenerator.MaterialInspector_SG2"
}

/* TCP_DATA u config(unity:"2022.3.60f1";ver:"2.8.0";tmplt:"SG2_Template_Default";features:list["UNITY_5_4","UNITY_5_5","UNITY_5_6","UNITY_2017_1","UNITY_2018_1","UNITY_2018_2","UNITY_2018_3","UNITY_2019_1","UNITY_2019_2","UNITY_2019_3","UNITY_2019_4","UNITY_2020_1","UNITY_2021_1","RIM","RIM_SHADER_FEATURE","REFLECTION_FRESNEL","REFLECTION_SHADER_FEATURE","REFLECTION_CUBEMAP","GLOSSY_REFLECTIONS","MATCAP","MATCAP_SHADER_FEATURE","MATCAP_ADD"];flags:list[];flags_extra:dict[];keywords:dict[RENDER_TYPE="Opaque",RampTextureDrawer="[TCP2Gradient]",RampTextureLabel="Ramp Texture",SHADER_TARGET="3.0",RIM_LABEL="Rim Lighting"];shaderProperties:list[];customTextures:list[];codeInjection:codeInjection(injectedFiles:list[injectedFile(guid:"a4ebbc20e90bca846b1a1e86516d919e";filename:"UVColorInjection";injectedPoints:list[injectedPoint(name:"Properties/Start";enabled:True;replace:False;displayName:__NULL__;blockName:"Custom Properties";program:Undefined;shaderProperties:list[]),injectedPoint(name:"Variables/Inside CBuffer";enabled:True;replace:False;displayName:__NULL__;blockName:"CBuffer Declarations";program:Undefined;shaderProperties:list[]),injectedPoint(name:"Include Files";enabled:True;replace:False;displayName:__NULL__;blockName:"Helper Functions";program:Undefined;shaderProperties:list[]),injectedPoint(name:"Main Pass/Surface Function/End";enabled:True;replace:False;displayName:__NULL__;blockName:"Override Albedo in surf()";program:Fragment;shaderProperties:list[])])];mark:True);matLayers:list[]) */
/* TCP_HASH 9daf82e1dffd449d9fad6a0dec74a54c */
