#include <metal_stdlib>
#include <simd/simd.h>

using namespace metal;

struct _29
{
    float4 _m0;
    float4 _m1;
    float4 _m2;
    float4 _m3;
};

struct main0_out
{
    float4 m_101 [[color(0)]];
};

struct main0_in
{
    float2 m_12 [[user(locn0)]];
    float4 m_141 [[user(locn1)]];
};

fragment main0_out main0(main0_in in [[stage_in]], constant _29& _31 [[buffer(0)]], texture2d<float> _105 [[texture(0)]], sampler _105Smplr [[sampler(0)]])
{
    main0_out out = {};
    float4 _50 = fast::clamp((float4(in.m_12.y, 1.0 - in.m_12.y, in.m_12.x, 1.0 - in.m_12.x) - _31._m2) / fast::max(_31._m3, float4(9.9999997473787516355514526367188e-05)), float4(0.0), float4(1.0));
    out.m_101 = _105.sample(_105Smplr, (in.m_12 + float2((sin(((_31._m0.w * _31._m0.x) * 3.1415927410125732421875) + ((565.4866943359375 * in.m_12.y) / _31._m0.y)) * _31._m0.z) * 0.00312500004656612873077392578125, (cos(((_31._m0.w * _31._m1.x) * 3.1415927410125732421875) + ((565.4866943359375 * in.m_12.x) / _31._m1.y)) * _31._m1.z) * 0.0055555556900799274444580078125)));
    bool _117 = _31._m1.w > 0.5;
    bool _124;
    if (_117)
    {
        _124 = out.m_101.w > 0.0;
    }
    else
    {
        _124 = _117;
    }
    if (_124)
    {
        float _128 = out.m_101.w;
        float4 _130 = out.m_101;
        float3 _133 = _130.xyz / float3(_128);
        out.m_101.x = _133.x;
        out.m_101.y = _133.y;
        out.m_101.z = _133.z;
    }
    out.m_101 *= in.m_141;
    out.m_101.w *= (((_50.x * _50.y) * _50.z) * _50.w);
    return out;
}

