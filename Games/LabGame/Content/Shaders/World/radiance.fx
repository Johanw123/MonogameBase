// Quarter-resolution highlight extraction and separable blur. Composite before the HUD.
#if OPENGL
#define VS_SHADERMODEL vs_3_0
#define PS_SHADERMODEL ps_3_0
#else
#define VS_SHADERMODEL vs_4_0
#define PS_SHADERMODEL ps_4_0
#endif
sampler Source : register(s0);
sampler Bloom : register(s1);
float2 pixel;
float2 stepUV;
struct Varying {
    float4 Position : SV_Position0;
    float2 UV : TEXCOORD0;
};
Varying Fullscreen(float4 position : POSITION0, float2 uv : TEXCOORD0) {
    Varying o;
    o.Position = float4(uv * float2(2,-2) + float2(-1,1), 0, 1);
    o.UV = uv;
    return o;
}
float3 bright(float2 uv) {
    float3 c = tex2D(Source, uv).rgb;
    float peak = max(c.r, max(c.g, c.b));
    return c * smoothstep(0.52, 1.0, peak) * (0.45 + 0.55 * c);
}
float4 ExtractPS(Varying i) : SV_TARGET {
    float2 offset = float2(pixel.x,-pixel.y);
    return float4((bright(i.UV + pixel) + bright(i.UV - pixel) +
        bright(i.UV + offset) + bright(i.UV - offset)) * 0.25, 1);
}
float4 BlurPS(Varying i) : SV_TARGET {
    // Linear filtering combines each adjacent pair of taps.
    float3 rgb = tex2D(Source,i.UV).rgb * 0.227027;
    rgb += (tex2D(Source,i.UV + stepUV*1.384615).rgb +
            tex2D(Source,i.UV - stepUV*1.384615).rgb) * 0.316216;
    rgb += (tex2D(Source,i.UV + stepUV*3.230769).rgb +
            tex2D(Source,i.UV - stepUV*3.230769).rgb) * 0.070270;
    return float4(rgb,1);
}
float4 CompositePS(Varying i) : SV_TARGET {
    float3 c = tex2D(Source,i.UV).rgb;
    float3 glow = tex2D(Bloom,i.UV).rgb;
    // Keep detail in the blue shadows, push saturated midtones, roll off the hottest cores.
    float luma = dot(c,float3(0.2126,0.7152,0.0722));
    c = lerp(luma.xxx,c,1.14);
    c = saturate(c + c*(1.0-c)*(c-0.32)*0.46);
    float2 edge = i.UV * 2.0 - 1.0;
    c *= 1.0 - 0.22 * smoothstep(0.32,1.9,dot(edge,edge));
    return float4(c + glow * (1.0-c) * 0.76, 1);
}
technique Extract {
    pass {
        VertexShader = compile VS_SHADERMODEL Fullscreen();
        PixelShader = compile PS_SHADERMODEL ExtractPS();
    }
}
technique Blur {
    pass {
        VertexShader = compile VS_SHADERMODEL Fullscreen();
        PixelShader = compile PS_SHADERMODEL BlurPS();
    }
}
technique Composite {
    pass {
        VertexShader = compile VS_SHADERMODEL Fullscreen();
        PixelShader = compile PS_SHADERMODEL CompositePS();
    }
}
