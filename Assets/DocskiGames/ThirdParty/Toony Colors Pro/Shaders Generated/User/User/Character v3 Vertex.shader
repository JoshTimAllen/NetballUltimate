// Toony Colors Pro+Mobile 2
// (c) 2014-2021 Jean Moreno

Shader "Toony Colors Pro 2/User/Character v3 Vertex"
{
	Properties
	{
		[Enum(Front, 2, Back, 1, Both, 0)] _Cull ("Render Face", Float) = 2.0
		[TCP2ToggleNoKeyword] _ZWrite ("Depth Write", Float) = 1.0
		[HideInInspector] _RenderingMode ("rendering mode", Float) = 0.0
		[HideInInspector] _SrcBlend ("blending source", Float) = 1.0
		[HideInInspector] _DstBlend ("blending destination", Float) = 0.0
		[TCP2Separator]

		//================================
		// Injected Code for 'Properties/Start'
		_BlendColor1("ColorA", Color) = (1, 1, 1, 1)
		_BlendColor2("ColorB", Color) = (1, 1, 1, 1)
		//================================

		[TCP2HeaderHelp(Base)]
		[TCP2ColorNoAlpha] _HColor ("Highlight Color", Color) = (0.75,0.75,0.75,1)
		[TCP2ColorNoAlpha] _SColor ("Shadow Color", Color) = (0.2,0.2,0.2,1)
		[NoScaleOffset] _Albedo ("Albedo", 2D) = "white" {}
		_Cutoff ("Alpha Cutoff", Range(0,1)) = 0.5
		[TCP2Separator]

		[TCP2Header(Ramp Shading)]
		_RampThreshold ("Threshold", Range(0.01,1)) = 0.5
		_RampSmoothing ("Smoothing", Range(0.001,1)) = 0.5
		[TCP2Separator]
		
		[TCP2HeaderHelp(Specular)]
		[Toggle(TCP2_SPECULAR)] _UseSpecular ("Enable Specular", Float) = 0
		[TCP2ColorNoAlpha] _SpecularColor ("Specular Color", Color) = (0.5,0.5,0.5,1)
		_SpecularSmoothness ("Smoothness", Float) = 0.2
		[TCP2Separator]

		[TCP2HeaderHelp(Emission)]
		[TCP2ColorNoAlpha] [HDR] _Emission ("Emission Color", Color) = (0,0,0,1)
		[TCP2Separator]
		
		[TCP2HeaderHelp(Rim Outline)]
		[Toggle(TCP2_RIM_OUTLINE)] _UseRim ("Enable Rim Outline", Float) = 0
		[TCP2ColorNoAlpha] _RimColor ("Rim Color", Color) = (0.8,0.8,0.8,0.5)
		_RimMinVert ("Rim Min", Range(0,2)) = 0.5
		_RimMaxVert ("Rim Max", Range(0,2)) = 1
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
		[TCP2HeaderHelp(Ambient Lighting)]
		[Toggle(TCP2_AMBIENT)] _UseAmbient ("Enable Ambient/Indirect Diffuse", Float) = 0
		[TCP2Separator]
		
		[TCP2HeaderHelp(Texture Blending)]
		[NoScaleOffset] _BlendingSource ("Blending Source", 2D) = "black" {}
		_BlendTex1 ("Texture 1", 2D) = "white" {}
		_BlendTex2 ("Texture 2", 2D) = "white" {}
		[TCP2Separator]
		
		[TCP2HeaderHelp(Dissolve)]
		[Toggle(TCP2_DISSOLVE)] _UseDissolve ("Enable Dissolve", Float) = 0
		[NoScaleOffset] _DissolveMap ("Map", 2D) = "gray" {}
		_DissolveValue ("Value", Range(0,1)) = 0.5
		[TCP2Separator]
		
		// Injection Point: 'Properties/End'

		// Avoid compile error if the properties are ending with a drawer
		[HideInInspector] __dummy__ ("unused", Float) = 0
	}

	SubShader
	{
		Tags
		{
			"RenderType"="TransparentCutout"
			"Queue"="AlphaTest"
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

		// Injection Point: 'Include Files'

		// Shader Properties
		TCP2_TEX2D_WITH_SAMPLER(_BlendingSource);
		TCP2_TEX2D_WITH_SAMPLER(_BlendTex1);
		TCP2_TEX2D_WITH_SAMPLER(_BlendTex2);
		TCP2_TEX2D_WITH_SAMPLER(_Albedo);
		TCP2_TEX2D_WITH_SAMPLER(_DissolveMap);
		
		// Shader Properties
		float _RimMinVert;
		float _RimMaxVert;
		float4 _BlendTex1_ST;
		float4 _BlendTex2_ST;
		float _DissolveValue;
		float _Cutoff;
		half4 _Emission;
		float _RampThreshold;
		float _RampSmoothing;
		fixed4 _HColor;
		fixed4 _SColor;
		float _SpecularSmoothness;
		fixed4 _SpecularColor;
		fixed4 _RimColor;
		fixed4 _ReflectionCubemapColor;
		float _FresnelMin;
		float _FresnelMax;
		fixed4 _ReflectionColor;
		float _ReflectionSmoothness;

		// Injection Point: 'Variables/Outside CBuffer'
		//================================
		// Injected Code for 'Variables/Inside CBuffer'
		fixed4 _BlendColor1;
		fixed4 _BlendColor2;
		//================================

		samplerCUBE _Cube;

		// Injection Point: 'Functions'

		ENDCG

		// Main Surface Shader
		Blend [_SrcBlend] [_DstBlend]
		Cull [_Cull]
		ZWrite [_ZWrite]
		// Injection Point: 'Main Pass/Shader States'

		CGPROGRAM

		#pragma surface surf ToonyColorsCustom vertex:vertex_surface exclude_path:deferred exclude_path:prepass keepalpha noforwardadd interpolateview nolightmap nolppv keepalpha
		#pragma target 2.5
		// Injection Point: 'Main Pass/Pragma'

		//================================================================
		// SHADER KEYWORDS

		#pragma shader_feature_local_fragment TCP2_SPECULAR
		#pragma shader_feature_local TCP2_RIM_OUTLINE
		#pragma shader_feature_local_fragment TCP2_REFLECTIONS
		#pragma shader_feature_local_fragment TCP2_AMBIENT
		#pragma shader_feature_local _ _ALPHABLEND_ON _ALPHAPREMULTIPLY_ON
		#pragma shader_feature_local_fragment TCP2_DISSOLVE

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
			half rim;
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
			float __specularSmoothness;
			float3 __specularColor;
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
			output.texcoord0 = v.texcoord0.xy;
			// Shader Properties Sampling
			float __rimMinVert = ( _RimMinVert );
			float __rimMaxVert = ( _RimMaxVert );

			float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
			half3 viewDir = normalize(UnityWorldSpaceViewDir(worldPos));
			half3 worldNormal = UnityObjectToWorldNormal(v.normal);
			half ndv = abs(dot(viewDir, worldNormal));
			half ndvRaw = ndv;

			#if defined(TCP2_RIM_OUTLINE)
			half rim = 1 - ndvRaw;
			rim = smoothstep(__rimMinVert, __rimMaxVert, rim);
			output.rim = rim;
			#endif

			// Injection Point: 'Main Pass/Vertex Shader/End'
		}

		//================================================================
		// SURFACE FUNCTION

		void surf(Input input, inout SurfaceOutputCustom output)
		{
			//================================
			// Injected Code for 'Main Pass/Surface Function/Start'
			float4 __blendColor1 = (_BlendColor1.rgba);
			float4 __blendColor2 = (_BlendColor2.rgba);
			//================================

			// Shader Properties Sampling
			float4 __blendingSource = ( TCP2_TEX2D_SAMPLE(_BlendingSource, _BlendingSource, input.texcoord0.xy).rgba );
			float4 __blendTexture1 = ( TCP2_TEX2D_SAMPLE(_BlendTex1, _BlendTex1, input.texcoord0.xy * _BlendTex1_ST.xy + _BlendTex1_ST.zw).rgba );
			float4 __blendTexture2 = ( TCP2_TEX2D_SAMPLE(_BlendTex2, _BlendTex2, input.texcoord0.xy * _BlendTex2_ST.xy + _BlendTex2_ST.zw).rgba );
			float4 __albedo = ( TCP2_TEX2D_SAMPLE(_Albedo, _Albedo, input.texcoord0.xy).rgba );
			float4 __mainColor = ( 1.0 );
			float __alpha = ( __albedo.a * __mainColor.a );
			float __dissolveMap = ( TCP2_TEX2D_SAMPLE(_DissolveMap, _DissolveMap, input.texcoord0.xy).r );
			float __dissolveValue = ( _DissolveValue );
			float __cutoff = ( _Cutoff );
			float3 __emission = ( _Emission.rgb );
			output.__rampThreshold = ( _RampThreshold );
			output.__rampSmoothing = ( _RampSmoothing );
			output.__highlightColor = ( _HColor.rgb );
			output.__shadowColor = ( _SColor.rgb );
			output.__ambientIntensity = ( 1.0 );
			output.__specularSmoothness = ( _SpecularSmoothness );
			output.__specularColor = ( _SpecularColor.rgb );
			output.__rimColor = ( _RimColor.rgb );
			output.__rimStrength = ( 1.0 );
			output.__reflectionCubemapColor = ( _ReflectionCubemapColor.rgb );
			output.__fresnelMin = ( _FresnelMin );
			output.__fresnelMax = ( _FresnelMax );
			output.__reflectionColor = ( _ReflectionColor.rgb );
			output.__reflectionSmoothness = ( _ReflectionSmoothness );

			output.input = input;

			// Texture Blending: initialize
			fixed4 blendingSource = __blendingSource;
			fixed4 tex1 = __blendTexture1;
			fixed4 tex2 = __blendTexture2;
			half3 worldNormal = WorldNormalVector(input, output.Normal);
			output.worldNormal = worldNormal;

			half ndv = abs(dot(input.viewDir, normalize(output.Normal.xyz)));
			half ndvRaw = ndv;
			output.ndv = ndv;
			output.ndvRaw = ndvRaw;

			output.Albedo = __albedo.rgb;
			output.Alpha = __alpha;

			//Dissolve
			#if defined(TCP2_DISSOLVE)
			half dissolveMap = __dissolveMap;
			half dissolveValue = __dissolveValue;
			float dissValue = dissolveValue;
			clip(dissolveMap - dissValue * 1.001);
			#endif
			// Alpha Testing
			half cutoffValue = __cutoff;
			clip(output.Alpha - cutoffValue);
			half4 albedoAlpha = half4(output.Albedo, output.Alpha);
			
			// Texture Blending: sample
			albedoAlpha = lerp(albedoAlpha, tex1, blendingSource.r);
			albedoAlpha = lerp(albedoAlpha, tex2, blendingSource.g);
			output.Albedo = albedoAlpha.rgb;
			
			output.Albedo *= __mainColor.rgb;
			output.Emission += __emission;

			//================================
			// Injected Code for 'Main Pass/Surface Function/End'
			fixed3 tint = fixed3(1.0, 1.0, 1.0);
			tint = lerp(tint, __blendColor2, blendingSource.g);
			tint = lerp(tint, __blendColor1, blendingSource.r);
			output.Albedo *= tint;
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
			#if defined(TCP2_AMBIENT)
				half3 ambient = gi.indirect.diffuse;
				ambient *= surface.Albedo * occlusion * surface.__ambientIntensity;

				color.rgb += ambient;
			#endif
			#endif

			// Premultiply blending
			#if defined(_ALPHAPREMULTIPLY_ON)
				color.rgb *= color.a;
			#endif

			#if defined(TCP2_SPECULAR)
			//Blinn-Phong Specular
			half3 h = normalize(lightDir + viewDir);
			float ndh = max(0, dot (normal, h));
			float spec = pow(ndh, surface.__specularSmoothness * 128.0);
			spec *= ndl;
			spec *= atten;
			
			//Apply specular
			color.rgb += spec * lightColor.rgb * surface.__specularColor;
			#endif
			// Rim Outline
			#if defined(TCP2_RIM_OUTLINE)
			#if !defined(UNITY_PASS_FORWARDADD)
			half rim = surface.input.rim;
			rim = ( rim );
			half3 rimColor = surface.__rimColor;
			half rimStrength = surface.__rimStrength;
			color.rgb = lerp(color.rgb, rimColor, rim * rimStrength);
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

			// Apply alpha to Forward Add passes
			#if defined(_ALPHABLEND_ON) && defined(UNITY_PASS_FORWARDADD)
				color.rgb *= color.a;
			#endif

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

/* TCP_DATA u config(unity:"2021.1.22f1";ver:"2.8.0";tmplt:"SG2_Template_Default";features:list["UNITY_5_4","UNITY_5_5","UNITY_5_6","UNITY_2017_1","UNITY_2018_1","UNITY_2018_2","UNITY_2018_3","UNITY_2019_1","UNITY_2019_2","UNITY_2019_3","UNITY_2019_4","UNITY_2020_1","UNITY_2021_1","EMISSION","GLOSSY_REFLECTIONS","REFLECTION_CUBEMAP","REFLECTION_SHADER_FEATURE","REFLECTION_FRESNEL","TEXTURE_BLENDING","TEXBLEND_LINEAR","DISSOLVE","DISSOLVE_SHADER_FEATURE","DISSOLVE_CLIP","AUTO_TRANSPARENT_BLENDING","ALPHA_TESTING","ENABLE_FOG","BLEND_TEX1","BLEND_TEX2","SKETCH_SHADER_FEATURE","SKETCH_AMBIENT","TT_SHADER_FEATURE","SPECULAR_SHADER_FEATURE","RIM_VERTEX","RIM_SHADER_FEATURE","RIM_OUTLINE","SPEC_LEGACY","SPECULAR","AMBIENT_SHADER_FEATURE"];flags:list["noforwardadd","interpolateview"];flags_extra:dict[];keywords:dict[RENDER_TYPE="TransparentCutout",RampTextureDrawer="[TCP2Gradient]",RampTextureLabel="Ramp Texture",SHADER_TARGET="2.5",BLEND_TEX1_CHNL="r",BLEND_TEX2_CHNL="g",RIM_LABEL="Rim Outline"];shaderProperties:list[sp(name:"Albedo";imps:list[imp_mp_texture(uto:False;tov:"";tov_lbl:"";gto:False;sbt:False;scr:False;scv:"";scv_lbl:"";gsc:False;roff:False;goff:False;sin_anm:False;sin_anmv:"";sin_anmv_lbl:"";gsin:False;notile:False;triplanar_local:False;def:"white";locked_uv:False;uv:0;cc:4;chan:"RGBA";mip:-1;mipprop:False;ssuv_vert:False;ssuv_obj:False;uv_type:Texcoord;uv_chan:"XZ";tpln_scale:1;uv_shaderproperty:__NULL__;uv_cmp:__NULL__;sep_sampler:__NULL__;prop:"_Albedo";md:"";gbv:False;custom:False;refs:"";pnlock:False;guid:"645899d1-67d6-42b2-83b9-bd923413c81a";op:Multiply;lbl:"Albedo";gpu_inst:False;locked:False;impl_index:-1)];layers:list[];unlocked:list[];clones:dict[];isClone:False),sp(name:"Main Color";imps:list[imp_constant_float(fprc:float;fv:1;guid:"0e9fb89e-aa11-4439-bd92-1b552d67006d";op:Multiply;lbl:"Main Color Texture";gpu_inst:False;locked:False;impl_index:-1)];layers:list[];unlocked:list[];clones:dict[];isClone:False)];customTextures:list[];codeInjection:codeInjection(injectedFiles:list[injectedFile(guid:"87a109d3d36a7c44aba4b8f50db1ebea";filename:"RepulsCharacterColorMapInjection";injectedPoints:list[injectedPoint(name:"Properties/Start";enabled:True;replace:False;displayName:__NULL__;blockName:"Inject colormap properties";program:Undefined;shaderProperties:list[]),injectedPoint(name:"Variables/Inside CBuffer";enabled:True;replace:False;displayName:__NULL__;blockName:"Inject colormap variables";program:Undefined;shaderProperties:list[]),injectedPoint(name:"Main Pass/Surface Function/Start";enabled:True;replace:False;displayName:__NULL__;blockName:"Inject colormap main function start";program:Fragment;shaderProperties:list[]),injectedPoint(name:"Main Pass/Surface Function/End";enabled:True;replace:False;displayName:__NULL__;blockName:"Inject color blend to main function end";program:Fragment;shaderProperties:list[])])];mark:True);matLayers:list[]) */
/* TCP_HASH 0a9f7602a87373337afbb4a35a1c4044 */
