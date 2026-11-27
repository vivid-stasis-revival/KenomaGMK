#include <metal_stdlib>
#include <simd/simd.h>

using namespace metal;

struct main0_out
{
    float2 m_35 [[user(locn0)]];
    float4 m_38 [[user(locn1)]];
    float4 gl_Position [[position]];
};

struct main0_in
{
    float2 m_18 [[attribute(0)]];
    float2 m_36 [[attribute(1)]];
    float4 m_40 [[attribute(2)]];
};

vertex main0_out main0(main0_in in [[stage_in]])
{
    main0_out out = {};
    out.gl_Position = float4((in.m_18 * float2(0.0062500000931322574615478515625, -0.011111111380159854888916015625)) + float2(-1.0, 1.0), 0.0, 1.0);
    out.m_35 = in.m_36;
    out.m_38 = in.m_40;
    return out;
}

