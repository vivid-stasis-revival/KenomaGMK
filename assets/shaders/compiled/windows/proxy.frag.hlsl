cbuffer _29_31 : register(b0, space3)
{
    float4 _31_m0 : packoffset(c0);
    float4 _31_m1 : packoffset(c1);
    float4 _31_m2 : packoffset(c2);
    float4 _31_m3 : packoffset(c3);
};

Texture2D<float4> _105 : register(t0, space2);
SamplerState __105_sampler : register(s0, space2);

static float2 _12;
static float4 _101;
static float4 _141;

struct SPIRV_Cross_Input
{
    float2 _12 : TEXCOORD0;
    float4 _141 : TEXCOORD1;
};

struct SPIRV_Cross_Output
{
    float4 _101 : SV_Target0;
};

void frag_main()
{
    float4 _50 = clamp((float4(_12.y, 1.0f - _12.y, _12.x, 1.0f - _12.x) - _31_m2) / max(_31_m3, 9.9999997473787516355514526367188e-05f.xxxx), 0.0f.xxxx, 1.0f.xxxx);
    _101 = _105.Sample(__105_sampler, _12 + float2((sin(((_31_m0.w * _31_m0.x) * 3.1415927410125732421875f) + ((565.4866943359375f * _12.y) / _31_m0.y)) * _31_m0.z) * 0.00312500004656612873077392578125f, (cos(((_31_m0.w * _31_m1.x) * 3.1415927410125732421875f) + ((565.4866943359375f * _12.x) / _31_m1.y)) * _31_m1.z) * 0.0055555556900799274444580078125f));
    bool _117 = _31_m1.w > 0.5f;
    bool _124;
    if (_117)
    {
        _124 = _101.w > 0.0f;
    }
    else
    {
        _124 = _117;
    }
    if (_124)
    {
        float _128 = _101.w;
        float4 _130 = _101;
        float3 _133 = _130.xyz / _128.xxx;
        _101.x = _133.x;
        _101.y = _133.y;
        _101.z = _133.z;
    }
    _101 *= _141;
    _101.w *= (((_50.x * _50.y) * _50.z) * _50.w);
}

SPIRV_Cross_Output main(SPIRV_Cross_Input stage_input)
{
    _12 = stage_input._12;
    _141 = stage_input._141;
    frag_main();
    SPIRV_Cross_Output stage_output;
    stage_output._101 = _101;
    return stage_output;
}
