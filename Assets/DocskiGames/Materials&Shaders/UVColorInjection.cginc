// UVColorInjection.cginc (rev2) – uses built-in texcoord0, no custom uv channel

//# BLOCK: Custom Properties
//# Inject @ Properties/Start
[TCP2Separator]
_SkinColor("Skin Color", Color) = (1, 0.8, 0.6, 1)
_EyeColor("Eye Color", Color) = (0, 0, 0, 1)
_HairColor("Hair Color", Color) = (0, 0, 0, 1)
_UnderpantsColor("Underpants Color", Color) = (0, 0, 0, 1)
_OralCavityColor("Oral Cavity Color", Color) = (0, 0, 0, 1)
_TeethColor("Teeth Color", Color) = (1, 1, 1, 1)
_Saturation("Saturation", Range(0, 2)) = 1.0

//# BLOCK: CBuffer Declarations
//# Inject @ Variables/Inside CBuffer
half4 _SkinColor;
half4 _EyeColor;
half4 _HairColor;
half4 _UnderpantsColor;
half4 _OralCavityColor;
half4 _TeethColor;
float _Saturation;

//# BLOCK: Helper Functions
//# Inject @ Include Files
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

//# BLOCK: Add UV to Surface Input
//# Inject @ Main Pass/Surface Input
float2 uv_texcoord;


//# BLOCK: Override Albedo in surf()
//# Inject @ Main Pass/Surface Function/End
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
