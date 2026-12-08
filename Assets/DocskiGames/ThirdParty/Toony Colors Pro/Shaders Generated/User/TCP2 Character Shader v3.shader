// Toony Colors Pro+Mobile 2
// (c) 2014-2021 Jean Moreno

Shader "Toony Colors Pro 2/User/TCP2 Character Shader v3"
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
		_VisorColor("VisorColor", Color) = (1, 1, 1, 1)
		//================================

		[TCP2HeaderHelp(Base)]
		_Alpha ("Alpha", Float) = 1
		[TCP2Separator]

		[TCP2HeaderHelp(Reflections)]
		
		[NoScaleOffset] _Cube ("Reflection Cubemap", Cube) = "black" {}
		_ReflectionStrength ("Color", Float) = 1
		 [NoScaleOffset] _ReflectionCubemapColor ("Reflection Cubemap Color Texture", 2D) = "white" {}
		[TCP2Separator]
		
		[TCP2HeaderHelp(MatCap)]
		[NoScaleOffset] _MatCapTex ("MatCap (RGB)", 2D) = "black" {}
		[TCP2ColorNoAlpha] _MatCapColor ("MatCap Color", Color) = (1,1,1,1)
		[TCP2Separator]
		
		[TCP2HeaderHelp(Texture Blending)]
		[NoScaleOffset] _BlendingSource ("Blending Source", 2D) = "black" {}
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

		// Injection Point: 'Include Files'

		// Shader Properties
		TCP2_TEX2D_WITH_SAMPLER(_BlendingSource);
		TCP2_TEX2D_WITH_SAMPLER(_ReflectionCubemapColor);
		
		// Shader Properties
		float _Alpha;
		fixed4 _MatCapColor;
		float _ReflectionStrength;

		// Injection Point: 'Variables/Outside CBuffer'
		//================================
		// Injected Code for 'Variables/Inside CBuffer'
		fixed4 _BlendColor1;
		fixed4 _BlendColor2;
		fixed4 _VisorColor;
		//================================

		samplerCUBE _Cube;
		sampler2D _MatCapTex;

		// Injection Point: 'Functions'

		ENDCG

		// Main Surface Shader
		Blend [_SrcBlend] [_DstBlend]
		Cull [_Cull]
		ZWrite [_ZWrite]
		// Injection Point: 'Main Pass/Shader States'

		CGPROGRAM

		#pragma surface surf ToonyColorsCustom vertex:vertex_surface exclude_path:deferred exclude_path:prepass keepalpha noforwardadd interpolateview nolightmap nolppv keepalpha
		#pragma target 3.0
		// Injection Point: 'Main Pass/Pragma'

		//================================================================
		// SHADER KEYWORDS

		#pragma shader_feature_local _ _ALPHABLEND_ON _ALPHAPREMULTIPLY_ON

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
			fixed4 vertexColor : COLOR;
			// Injection Point: 'Main Pass/Attributes'
			UNITY_VERTEX_INPUT_INSTANCE_ID
		};

		struct Input
		{
			fixed4 vertexColor;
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

			Input input;

			// Shader Properties
			float3 __highlightColor;
			float3 __shadowColor;
			float __ambientIntensity;
			float3 __reflectionCubemapColor;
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

			output.vertexColor = v.vertexColor;

			//MatCap
			float3 worldNorm = normalize(unity_WorldToObject[0].xyz * v.normal.x + unity_WorldToObject[1].xyz * v.normal.y + unity_WorldToObject[2].xyz * v.normal.z);
			worldNorm = mul((float3x3)UNITY_MATRIX_V, worldNorm);
			output.matcap = worldNorm.xy * 0.5 + 0.5;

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
			float4 __visorColor3 = (_VisorColor.rgba);
			//================================

			// Shader Properties Sampling
			float4 __blendingSource = ( TCP2_TEX2D_SAMPLE(_BlendingSource, _BlendingSource, input.texcoord0.xy).rgba );
			float4 __blendTexture1 = ( 1.0 );
			float4 __blendTexture2 = ( 1.0 );
			float4 __albedo = ( fixed4(0,0,0,1) );
			float __alpha = ( _Alpha );
			float4 __mainColor = ( fixed4(0.7647059,0.7647059,0.7647059,1) * input.vertexColor.rgba );
			float3 __matcapColor = ( _MatCapColor.rgb );
			output.__highlightColor = ( 1.0 );
			output.__shadowColor = ( .0 );
			output.__ambientIntensity = ( .8 );
			output.__reflectionCubemapColor = ( _ReflectionStrength * TCP2_TEX2D_SAMPLE(_ReflectionCubemapColor, _ReflectionCubemapColor, input.texcoord0.xy).rgb * TCP2_TEX2D_SAMPLE(_ReflectionCubemapColor, _ReflectionCubemapColor, input.texcoord0.xy).a);
			output.__reflectionColor = ( .23 );
			output.__reflectionSmoothness = ( 1.0 );

			output.input = input;

			// Texture Blending: initialize
			fixed4 blendingSource = __blendingSource;
			fixed4 tex1 = __blendTexture1;
			fixed4 tex2 = __blendTexture2;
			half3 worldNormal = WorldNormalVector(input, output.Normal);
			output.worldNormal = worldNormal;

			output.Albedo = __albedo.rgb;
			output.Alpha = __alpha;

			half4 albedoAlpha = half4(output.Albedo, output.Alpha);
			
			// Texture Blending: sample
			albedoAlpha = lerp(albedoAlpha, tex1, blendingSource.r);
			albedoAlpha = lerp(albedoAlpha, tex2, blendingSource.g);
			output.Albedo = albedoAlpha.rgb;
			
			output.Albedo *= __mainColor.rgb;
			
			//MatCap
			fixed3 matcap = tex2D(_MatCapTex, input.matcap).rgb * __matcapColor;
			output.Emission += matcap * TCP2_TEX2D_SAMPLE(_ReflectionCubemapColor, _ReflectionCubemapColor, input.texcoord0.xy).a;

			//================================
			// Injected Code for 'Main Pass/Surface Function/End'
			fixed3 tint = fixed3(1.0, 1.0, 1.0);
			tint = lerp(tint, __blendColor2, blendingSource.g);
			tint = lerp(tint, __blendColor1, blendingSource.r);
			tint = lerp(tint, __visorColor3, blendingSource.b);
			output.Albedo *= tint;
			//================================

		}

		//================================================================
		// LIGHTING FUNCTION

		inline half4 LightingToonyColorsCustom(inout SurfaceOutputCustom surface, half3 viewDir, UnityGI gi)
		{
			// Injection Point: 'Main Pass/Lighting Function/Start'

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
			
			ndl = saturate(ndl);
			ramp = ndl.xxx;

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

			// Premultiply blending
			#if defined(_ALPHAPREMULTIPLY_ON)
				color.rgb *= color.a;
			#endif

			// ForwardBase pass only
			#if !defined(UNITY_PASS_FORWARDADD)

					// Reflection probes/skybox
					half3 reflections = gi.indirect.specular * occlusion;
					// Reflection cubemap
					half3 reflectVector = reflect(-viewDir, surface.worldNormal);
					reflections.rgb += texCUBE(_Cube, reflectVector).rgb;
					reflections.rgb *= surface.__reflectionCubemapColor;
					reflections *= surface.__reflectionColor;
					color.rgb += reflections;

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

			// GI with reflection probes support
			half smoothness = surface.__reflectionSmoothness;
			Unity_GlossyEnvironmentData g = UnityGlossyEnvironmentSetup(smoothness, data.worldViewDir, normal, half3(0,0,0));	// last parameter is actually unused
			gi = UnityGlobalIllumination(data, 1.0, normal, g); // occlusion is applied in the lighting function, if necessary

			surface.atten = data.atten; // transfer attenuation to lighting function
			gi.light.color = _LightColor0.rgb; // remove attenuation

			// Injection Point: 'Main Pass/GI Function/End'
		}

		ENDCG

	}

	Fallback "Diffuse"
	CustomEditor "ToonyColorsPro.ShaderGenerator.MaterialInspector_SG2"
}

/* TCP_DATA u config(unity:"2021.3.27f1";ver:"2.8.0";tmplt:"SG2_Template_Default";features:list["UNITY_5_4","UNITY_5_5","UNITY_5_6","UNITY_2017_1","UNITY_2018_1","UNITY_2018_2","UNITY_2018_3","UNITY_2019_1","UNITY_2019_2","UNITY_2019_3","UNITY_2019_4","UNITY_2020_1","UNITY_2021_1","GLOSSY_REFLECTIONS","TEXTURE_BLENDING","TEXBLEND_LINEAR","DISSOLVE_SHADER_FEATURE","DISSOLVE_CLIP","AUTO_TRANSPARENT_BLENDING","ENABLE_FOG","BLEND_TEX1","BLEND_TEX2","SKETCH_SHADER_FEATURE","SKETCH_AMBIENT","TT_SHADER_FEATURE","SPECULAR_SHADER_FEATURE","RIM_VERTEX","RIM_SHADER_FEATURE","REFLECTION_CUBEMAP","NO_RAMP","MATCAP_ADD","MATCAP"];flags:list["noforwardadd","interpolateview"];flags_extra:dict[];keywords:dict[RENDER_TYPE="Opaque",RampTextureDrawer="[TCP2Gradient]",RampTextureLabel="Ramp Texture",SHADER_TARGET="3.0",BLEND_TEX1_CHNL="r",BLEND_TEX2_CHNL="g",RIM_LABEL="Rim Outline"];shaderProperties:list[sp(name:"Albedo";imps:list[imp_constant(type:color_rgba;fprc:fixed;fv:1;f2v:(1, 1);f3v:(1, 1, 1);f4v:(1, 1, 1, 1);cv:RGBA(0, 0, 0, 1);guid:"fc67da8a-dd19-4778-9557-492ae47ba21a";op:Multiply;lbl:"Albedo";gpu_inst:False;locked:False;impl_index:-1)];layers:list[];unlocked:list[];clones:dict[];isClone:False),sp(name:"Main Color";imps:list[imp_constant(type:color_rgba;fprc:fixed;fv:1;f2v:(1, 1);f3v:(1, 1, 1);f4v:(1, 1, 1, 1);cv:RGBA(0.7647059, 0.7647059, 0.7647059, 1);guid:"e4d4188f-5496-4416-8f30-d70ea35a5242";op:Multiply;lbl:"Color";gpu_inst:False;locked:False;impl_index:-1),imp_vcolors(cc:4;chan:"RGBA";guid:"d342ae25-5be1-4550-aa4c-98132717da1f";op:Multiply;lbl:"Main Color";gpu_inst:False;locked:False;impl_index:-1)];layers:list[];unlocked:list[];clones:dict[];isClone:False),sp(name:"Alpha";imps:list[imp_mp_float(def:1;prop:"_Alpha";md:"";gbv:False;custom:False;refs:"";pnlock:False;guid:"12bf1e98-9d53-4730-a715-e833bebe8e84";op:Multiply;lbl:"Alpha";gpu_inst:False;locked:False;impl_index:-1)];layers:list[];unlocked:list[];clones:dict[];isClone:False),sp(name:"Ambient Intensity";imps:list[imp_constant_float(fprc:float;fv:0.8;guid:"fd52133c-6ab0-4271-ba92-0f8abfcb7a00";op:Multiply;lbl:"Ambient Intensity";gpu_inst:False;locked:False;impl_index:-1)];layers:list[];unlocked:list[];clones:dict[];isClone:False),sp(name:"Highlight Color";imps:list[imp_constant_float(fprc:half;fv:1;guid:"946d60ac-0f69-4641-9479-5a8bdb6d20dc";op:Multiply;lbl:"Highlight Color";gpu_inst:False;locked:False;impl_index:-1)];layers:list[];unlocked:list[];clones:dict[];isClone:False),sp(name:"Shadow Color";imps:list[imp_constant_float(fprc:half;fv:0;guid:"535abb8f-7bc5-437a-b263-936b917ffd69";op:Multiply;lbl:"Shadow Color";gpu_inst:False;locked:False;impl_index:-1)];layers:list[];unlocked:list[];clones:dict[];isClone:False),sp(name:"Reflection Color";imps:list[imp_constant_float(fprc:half;fv:0.23;guid:"0892e9ee-0f78-4a56-81cd-253b278582a4";op:Multiply;lbl:"Color";gpu_inst:False;locked:False;impl_index:-1)];layers:list[];unlocked:list[];clones:dict[];isClone:False),sp(name:"Reflection Smoothness";imps:list[imp_constant_float(fprc:float;fv:1;guid:"3375aa33-78e5-4fc2-a6b8-2d81b777ad79";op:Multiply;lbl:"Smoothness";gpu_inst:False;locked:False;impl_index:-1)];layers:list[];unlocked:list[];clones:dict[];isClone:False),sp(name:"Reflection Cubemap Color";imps:list[imp_mp_float(def:1;prop:"_ReflectionStrength";md:"";gbv:False;custom:False;refs:"";pnlock:False;guid:"e58e226e-efaf-461a-a14f-2c380b11a6ea";op:Multiply;lbl:"Color";gpu_inst:False;locked:False;impl_index:-1),imp_mp_texture(uto:False;tov:"";tov_lbl:"";gto:False;sbt:False;scr:False;scv:"";scv_lbl:"";gsc:False;roff:False;goff:False;sin_anm:False;sin_anmv:"";sin_anmv_lbl:"";gsin:False;notile:False;triplanar_local:False;def:"white";locked_uv:False;uv:0;cc:3;chan:"RGB";mip:-1;mipprop:False;ssuv_vert:False;ssuv_obj:False;uv_type:Texcoord;uv_chan:"XZ";tpln_scale:1;uv_shaderproperty:__NULL__;uv_cmp:__NULL__;sep_sampler:__NULL__;prop:"_ReflectionCubemapColor";md:"";gbv:False;custom:False;refs:"";pnlock:False;guid:"11e58694-6cc9-4bda-8365-1f3378b27477";op:Multiply;lbl:"Reflection Cubemap Color Texture";gpu_inst:False;locked:False;impl_index:-1)];layers:list[];unlocked:list[];clones:dict[];isClone:False),,,sp(name:"Blend Texture 1";imps:list[imp_constant_float(fprc:fixed;fv:1;guid:"26a7cd4b-1bfd-40cb-9598-6c8cc9c6431e";op:Multiply;lbl:"Texture 1";gpu_inst:False;locked:False;impl_index:-1)];layers:list[];unlocked:list[];clones:dict[];isClone:False),sp(name:"Blend Texture 2";imps:list[imp_constant_float(fprc:fixed;fv:1;guid:"f784e349-72e2-4310-90b7-1f53b42a1d54";op:Multiply;lbl:"Texture 2";gpu_inst:False;locked:False;impl_index:-1)];layers:list[];unlocked:list[];clones:dict[];isClone:False),,,,,,,,,,,,,sp(name:"Reflection Cubemap Roughness";imps:list[imp_constant_float(fprc:float;fv:1;guid:"612b97bc-500c-4087-947a-34c1a337c78e";op:Multiply;lbl:"Cubemap Roughness";gpu_inst:False;locked:False;impl_index:-1)];layers:list[];unlocked:list[];clones:dict[];isClone:False),sp(name:"Fresnel Min";imps:list[imp_mp_float(def:1;prop:"_FresnelMin";md:"";gbv:False;custom:False;refs:"";pnlock:False;guid:"4ca8fe05-e889-4ce4-96bc-d72782abbb9e";op:Multiply;lbl:"Fresnel Min";gpu_inst:False;locked:False;impl_index:-1)];layers:list[];unlocked:list[];clones:dict[];isClone:False),sp(name:"Fresnel Max";imps:list[imp_mp_float(def:1;prop:"_FresnelMax";md:"";gbv:False;custom:False;refs:"";pnlock:False;guid:"86a59ec1-7a1e-451d-933e-c697737df90e";op:Multiply;lbl:"Fresnel Max";gpu_inst:False;locked:False;impl_index:-1)];layers:list[];unlocked:list[];clones:dict[];isClone:False)];customTextures:list[];codeInjection:codeInjection(injectedFiles:list[injectedFile(guid:"87a109d3d36a7c44aba4b8f50db1ebea";filename:"RepulsCharacterColorMapInjection";injectedPoints:list[injectedPoint(name:"Properties/Start";enabled:True;replace:False;displayName:__NULL__;blockName:"Inject colormap properties";program:Undefined;shaderProperties:list[]),injectedPoint(name:"Variables/Inside CBuffer";enabled:True;replace:False;displayName:__NULL__;blockName:"Inject colormap variables";program:Undefined;shaderProperties:list[]),injectedPoint(name:"Main Pass/Surface Function/Start";enabled:True;replace:False;displayName:__NULL__;blockName:"Inject colormap main function start";program:Fragment;shaderProperties:list[]),injectedPoint(name:"Main Pass/Surface Function/End";enabled:True;replace:False;displayName:__NULL__;blockName:"Inject color blend to main function end";program:Fragment;shaderProperties:list[])])];mark:True);matLayers:list[]) */
/* TCP_HASH 1330a8d1f3b6c95c72729713f6b9fcbe */
