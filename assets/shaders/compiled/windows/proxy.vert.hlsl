static float4 gl_Position;
static float2 _18;
static float2 _35;
static float2 _36;
static float4 _38;
static float4 _40;

struct SPIRV_Cross_Input
{
    float2 _18 : TEXCOORD0;
    float2 _36 : TEXCOORD1;
    float4 _40 : TEXCOORD2;
};

struct SPIRV_Cross_Output
{
    float2 _35 : TEXCOORD0;
    float4 _38 : TEXCOORD1;
    float4 gl_Position : SV_Position;
};

void vert_main()
{
    gl_Position = float4((_18 * float2(0.0062500000931322574615478515625f, -0.011111111380159854888916015625f)) + float2(-1.0f, 1.0f), 0.0f, 1.0f);
    _35 = _36;
    _38 = _40;
}

SPIRV_Cross_Output main(SPIRV_Cross_Input stage_input)
{
    _18 = stage_input._18;
    _36 = stage_input._36;
    _40 = stage_input._40;
    vert_main();
    SPIRV_Cross_Output stage_output;
    stage_output.gl_Position = gl_Position;
    stage_output._35 = _35;
    stage_output._38 = _38;
    return stage_output;
}
