// Textured, tinted quads for the crowd renderer (Client/Render/QuadBatch.cs): one quad per
// horde enemy, projectile, particle or death pop, sampled from the sprite atlas. Colours are
// premultiplied; the tint multiplies the texel.
#if OPENGL
#define VS_SHADERMODEL vs_3_0
#define PS_SHADERMODEL ps_3_0
#else
#define VS_SHADERMODEL vs_4_0
#define PS_SHADERMODEL ps_4_0
#endif

float4x4 view_projection;
sampler TextureSampler : register(s0);

struct VertexInput {
    float4 Position : POSITION0;
    float4 Color : COLOR0;
    float2 TexCoord : TEXCOORD0;
};
struct PixelInput {
    float4 Position : SV_Position0;
    float4 Color : COLOR0;
    float2 TexCoord : TEXCOORD0;
    float Param : TEXCOORD1;
};

PixelInput QuadVertexShader(VertexInput v) {
    PixelInput o;
    o.Param = v.Position.z;
    o.Position = mul(float4(v.Position.xy, 0, 1), view_projection);
    o.Color = v.Color;
    o.TexCoord = v.TexCoord;
    return o;
}

// The sprite atlas occupies [0,1]. Extra UV bands select analytical light
// shapes in the same depth-sorted draw. RGB with zero alpha adds light.
float seconds;
float flare(float distanceToLine, float sharpness) {
    return 1.0 / (1.0 + distanceToLine * distanceToLine * sharpness);
}
// Piecewise linear noise keeps the corners of cracks and lightning sharp.
float jag(float x) {
    float i = floor(x);
    float2 a = frac(float2(i,i+1.0)*0.1031);
    a *= a+33.33;
    a = frac(a*(a+a));
    return lerp(a.x,a.y,frac(x))*2.0-1.0;
}
float4 QuadPixelShader(PixelInput p) : SV_TARGET {
    if (p.TexCoord.x < 1.5) return tex2D(TextureSampler, p.TexCoord) * p.Color;
    float mode = floor(p.TexCoord.x * 0.5);
    float2 q = (p.TexCoord - float2(mode * 2.0, 0.0)) * 2.0 - 1.0;
    float t = seconds;
    float energy = 0.0;
    float core = 0.0;
    float x = q.x, y = q.y;
    float3 tint = p.Color.rgb;
    if (mode == 18.0) {
        float v = saturate(1.0-dot(q,q));
        return float4(tint*v*v*v, 0);
    }
    if (mode == 10.0) {
        // Four-point impact spark with a tight centre and a softer halo.
        float d = dot(q,q);
        float2 h = abs(q);
        float star = max(0.0, 1.0-h.x-h.y-19.0*h.x*h.y);
        float env = saturate(1.0-d);
        energy = env*env*(2.0*star + 1.45/(1.0+12.0*d));
        core = 2.0*star + saturate(1.0-50.0*d);
    } else if (mode == 8.0) {
        // Needle of light with vanes peeling away from the head, at x=.5.
        float trail = saturate((1.0+x)*0.7);
        float spread = (0.5-x)*0.35;
        float cut = trail*saturate((0.6-x)*12.0)*saturate((1.0-abs(y))*4.0);
        energy = cut*(flare(y,15.0) + 0.64*flare(abs(y)-spread,340.0));
        core = cut*(1.3*flare(y,380.0) + flare(abs(y)+abs(x-0.46)*3.0,10.0));
    } else if (mode == 1.0 || mode == 9.0) {
        float2 head = (q-float2(0.5,0.0))*float2(2.0,1.0);
        float d = dot(head,head);
        float trail = saturate(1.0+x)*saturate(4.0*(0.6-x));
        float bend = (0.5-x)*0.24;
        float env = saturate((1.0-abs(y))*5.0)*saturate((1.0-x)*5.0);
        float wobble = sin(x*7.0-t*16.0+p.Param)*bend;
        if (mode == 9.0) {
            // Two braided spirit tails wrap around a pearl.
            float strand = flare(y+wobble,170.0)+flare(y-wobble,170.0);
            energy = 1.3/(1.0+6.0*d) + trail*(strand+0.38*flare(y,8.0));
            core = saturate(1.0-d*8.0) + 0.36*trail*strand;
        } else {
            float tongues = sin(17.0*x-t*21.0+y*8.0+p.Param)*bend;
            float body = saturate(1.0-abs(y+wobble+0.4*tongues)*2.1/(0.22+trail));
            energy = 1.4/(1.0+7.0*d) + trail*(body + 0.55*flare(y-tongues,110.0));
            core = saturate(1.3-d*9.0) + trail*body*body;
        }
        energy *= env*saturate((1.0+x)*5.0);
        core *= env;
    } else if (mode == 2.0) {
        float wave = sin(16.0*y+t*5.0)+sin(37.0*y-t*9.0)+sin(63.0*y+t*13.0);
        float d = x + y*y*0.25 - wave*0.054;
        float env = saturate((1.0-abs(y))*13.0) * saturate(4.0*(1.0-abs(x)));
        float flame = sin(31.0*y+wave+4.0*x-t*7.0);
        energy = env * (flare(d,8.0)+flare(d+0.45+flame*0.28,56.0)*0.84);
        core = env * (flare(d,160.0)+saturate(flame)*flare(d+0.18,30.0));
    } else if (mode == 3.0) {
        float seed = floor(t*21.0)+p.Param;
        float bend = (0.37*jag(x*4.0+seed)+0.16*jag(x*12.0-seed)+0.08*jag(x*28.0+seed))*saturate(5.0*(1.0-abs(x)));
        float d = y-bend;
        float fork = d+0.24*sin(5.0*x)*(1.0-x*x)+0.12*jag(x*9.0+seed);
        energy = (flare(d,15.0)+flare(fork,410.0)*0.94)*saturate(5.0*(1.0-abs(y)));
        core = 1.35*flare(d,1100.0);
    } else if (mode == 15.0) {
        // A tapered slipstream. Also used for beams and support tethers.
        float env = saturate((1.0-abs(x))*7.0)*saturate((1.0-abs(y))*6.0);
        float bend = (1.0-x*x)*0.48*sin(x*5.0-t*9.0);
        float pulse = flare(frac(0.5*x-t*1.7)-0.5,55.0);
        energy = env*(0.52*flare(y,5.0)+flare(y-bend,175.0)+flare(y+bend,150.0)*0.8);
        core = env*flare(y,280.0)*(0.55+pulse);
    } else {
        float r = length(q);
        float a = atan2(y,x+0.00001);
        float rim = flare(r-0.83,2900.0);
        float env = saturate(7.0*(1.0-r));
        if (mode == 4.0) {
            // A verdant seal with paired filigree and a revolving crown of diamonds.
            float spoke = abs(cos(4.0*a-t*0.72));
            float petal = 0.43+0.25*spoke;
            float diamond = abs(frac(a*2.546479+t*0.24)-0.5)+abs(r-0.775)*5.0;
            energy = 0.16 + rim + flare(r-0.73,5100.0)*0.55
                + flare(r-petal,1250.0)*0.68 + 0.5*flare(r-0.58+0.24*spoke,1200.0);
            core = saturate(1.0-diamond*4.0);
        } else if (mode == 5.0) {
            float swell = sin(8.0*a+14.0*r-t*4.0)+sin(21.0*a-9.0*r+t*3.0)*0.55;
            float flow = sin(25.0*r-t*7.0+swell*2.7);
            energy = (0.21+0.74*rim+0.51*flow*flow)*(0.74+swell*0.28);
            core = saturate(flow*4.0-3.1)*saturate(swell-0.49)*0.69;
        } else if (mode == 6.0) {
            // Two lengths of bevelled crystal with a thin split down each face.
            float sector = frac(a*2.864789+0.5)-0.5;
            float tip = 0.74+0.15*cos(9.0*a);
            float shard = saturate((tip-r-abs(sector)*1.32)*21.0)*smoothstep(0.18,0.49,r);
            energy = rim*0.85 + shard*(0.52+0.68*step(0.0,sector)) + flare(r-0.53,680.0)*0.32;
            core = shard*flare(sector,690.0)+rim*saturate(1.0-abs(sector)*4.0);
        } else if (mode == 7.0) {
            float spiral = sin(a*3.0+r*12.0-t*4.8);
            energy = rim+0.76*pow(saturate(spiral),3.0)+0.6*flare(r,5.0);
            core = flare(r,94.0)+rim*saturate(sin(12.0*a+t*1.7));
        } else if (mode == 11.0) {
            // A tapered blade of light sweeping around the caster, with a second fine edge.
            float u = a/max(0.01,p.Param);
            float taper = saturate(1.0-u*u);
            float d = r-0.81+0.05*u;
            float edge = d+0.15*taper;
            energy = taper*(1.15*flare(d,130.0)+0.84*flare(edge,1200.0)+0.38*flare(d+0.19,24.0));
            core = saturate(5.0*taper)*flare(d,2100.0)*(0.9+0.5*u);
        } else if (mode == 12.0) {
            float split = jag(r*8.0)*0.19+jag(r*27.0)*0.06;
            float vein = abs(frac(a*1.432395+split)-0.5)*r;
            float fork = abs(frac(a*3.023944-r*0.6+split)-0.5)*r;
            float mask = smoothstep(0.05,0.34,r)*saturate((0.88-r)*5.0);
            energy = rim*0.77 + mask*(flare(vein,820.0)+flare(fork,13500.0)*0.72);
            core = mask*flare(vein,22500.0);
        } else if (mode == 13.0) {
            float vine = sin(6.0*a-1.6*t+r*6.0);
            float braid = abs(r-0.63)-0.12*abs(vine);
            float thorn = saturate(1.0-abs(frac(a*3.81972+t*0.08)-0.5)*4.0);
            energy = rim*0.5 + flare(braid,1600.0) + thorn*saturate(1.0-abs(r-0.72)*4.2);
            core = flare(braid,7500.0)*thorn;
        } else if (mode == 14.0) {
            // Grazing light leaves the protected unit visible through the shield.
            float gleam = pow(saturate(cos(3.0*a-t*2.8)),8.0);
            float sweep = flare(y+sin(t*3.0)*0.65,250.0);
            energy = rim*(0.6+gleam)+saturate(1.0-abs(r-0.78)*3.5)*(0.27+sweep*0.32);
            core = gleam*rim;
        } else if (mode == 16.0) {
            float bolt = r-0.66-0.16*jag(a*5.0+floor(t*8.0));
            float swirl = sin(3.0*a+11.0*r+t*6.0);
            energy = flare(bolt,540.0)+0.42*saturate(swirl)+0.33*rim;
            core = flare(bolt,7100.0)*saturate(swirl+0.26);
        } else if (mode == 17.0) {
            float notch = abs(frac(a*0.63662+t*0.13)-0.5);
            energy = (0.45+smoothstep(0.08,0.17,notch))*rim+flare(r-0.68,800.0)*0.5;
            core = saturate(1.0-notch*9.0)*saturate(1.0-abs(r-0.77)*5.0);
        } else {
            float front = r-0.81-0.017*sin(a*13.0+t*9.0);
            energy = 0.9*flare(front,280.0) + 0.45*flare(front+0.13,1800.0);
            core = flare(front,4600.0)*saturate(0.6+sin(a*7.0+t*4.0));
        }
        energy *= env;
        core *= env;
    }
    return float4(tint*energy + core*p.Color.a*float3(1.0,0.95,0.88),0.0);
}

technique Quads {
    pass {
        VertexShader = compile VS_SHADERMODEL QuadVertexShader();
        PixelShader = compile PS_SHADERMODEL QuadPixelShader();
    }
}
