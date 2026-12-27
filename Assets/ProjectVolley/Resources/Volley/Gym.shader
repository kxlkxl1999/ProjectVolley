Shader "ProjectVolley/Afternoon"
{
    Properties
    {
        _BaseColor("Paint",Color)=(1,1,1,1)
        _Finish("Surface",Float)=0
        _Light("Brightness",Float)=1
        _Cull("Culling",Float)=2
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float _Finish, _Light, _Cull;
            CBUFFER_END
            struct IN { float4 p:POSITION; float3 n:NORMAL; };
            struct OUT { float4 pos:SV_POSITION; float3 p:TEXCOORD0; float3 n:TEXCOORD1; float4 shadow:TEXCOORD2; };
            OUT Vert(IN i)
            {
                OUT o;
                VertexPositionInputs pos = GetVertexPositionInputs(i.p.xyz);
                o.p = pos.positionWS;
                o.pos = pos.positionCS;
                o.n = TransformObjectToWorldNormal(i.n);
                o.shadow = GetShadowCoord(pos);
                return o;
            }
            float hash(float2 v)
            {
                float3 p=frac(v.xyx*float3(.1031,.11369,.13787));
                p+=dot(p,p.yzx+19.19);
                return frac((p.x+p.y)*p.z);
            }
            float noise(float2 p)
            {
                float2 u=frac(p), q=floor(p);
                u=u*u*(3.-2.*u);
                return lerp(lerp(hash(q),hash(q+float2(1,0)),u.x),
                    lerp(hash(q+float2(0,1)),hash(q+1),u.x),u.y);
            }
            float band(float t,float width,float blur) {return 1-smoothstep(width-blur,width+blur,abs(t));}
            half4 Frag(OUT i) : SV_Target
            {
                float3 p=i.p, v=normalize(_WorldSpaceCameraPos.xyz-p);
                half3 base = _BaseColor.rgb;
                half3 n = normalize(i.n);
                float light = _Light;
                if (_Finish==2) // Painted sky behind the clerestory
                {
                    float2 sky = float2(p.z+.21*p.x,p.y)*.55 - v.zy*2;
                    float cloud = noise(sky)+noise(sky*2.7)*.33+noise(sky*7)*.085;
                    half3 c=lerp(half3(.88,1,.99),half3(.15,.59,.94),saturate((p.y-4.4)/4.5));
                    c=lerp(c,half3(1,.99,.91),smoothstep(.68,.78,cloud));
                    return half4(c,1);
                }
                if (_Finish==6) return half4(base*light,1);
                if (_Finish==1 || _Finish==3)
                {
                    float2 q=p.xz;
                    float wall = saturate(min(11.35-abs(p.x),15.96-abs(p.z))*.65);
                    if (_Finish==1)
                    {
                        float x = q.x*5.555556;
                        float2 plank=float2(x,q.y*.36+hash(float2(floor(x),1)));
                        float2 seam = abs(frac(plank)-.5);
                        float2 aa = min(.45,fwidth(plank));
                        float grain=noise(float2(q.x*84,q.y*2.5)+noise(q*2)*1.8);
                        base *= (.935+hash(floor(plank))*.115+grain*.066);
                        float2 cracks=smoothstep(.497-aa,.502+aa,seam)*saturate(.010/max(.001,aa));
                        base*=1.-.19*max(cracks.x,cracks.y);
                    }
                    // Two banks of sun on the boards, with a blurred mullion shadow.
                    float s = frac((q.y-q.x*.44)/4.)*4-2;
                    float gate=band(s,1.81,.16)*(1-.49*band(abs(s)-.61,.06,.07));
                    float sun=gate*(band(q.x-5.7+.12*q.y,3.45,.44)+.38*band(q.x+5.6,.74,.12));
                    float sheen = pow(saturate(1-v.y),3.2)*(.12+.09*noise(float2(q.x*12,q.y*.9)));
                    half3 shade = half3(.66,.77,.92);
                    base = base*(shade+sun*half3(.52,.37,.17)) + sun*half3(.13,.11,.068);
                    base += sheen*(.25+.65*gate)*half3(.91,.94,1);
                    base *= lerp(.55,1.,wall);
                    Light key = GetMainLight(TransformWorldToShadowCoord(p));
                    base *= lerp(half3(.47,.54,.69),half3(1,1,1),key.shadowAttenuation);
                    return half4(base*light,1);
                }
                float horiz = abs(n.x)>.6 ? p.z : p.x;
                if (_Finish==4)
                {
                    float t = horiz*5.5;
                    base *= .89+.14*hash(float2(floor(t),1))+.065*noise(float2(t*8,p.y*2));
                    base *= 1.-.29*band(abs(frac(t)-.5)-.5,.008,.009)*saturate(.08/fwidth(t));
                }
                float key=dot(n,half3(.57,.77,-.27));
                half3 tint=lerp(half3(.62,.69,.83),half3(1,.97,.94),smoothstep(-.84,.67,key));
                float sun = band(frac((p.x+p.z*.58+p.y*.87)*.13)-.5,.19,.024);
                base *= tint*(.85+.15*saturate(p.y/2.5));
                base += sun*half3(.078,.053,.025)*smoothstep(1.8,3.3,p.y)*saturate(n.z+.4);
                float haze=smoothstep(4,20,length(_WorldSpaceCameraPos.xyz-p));
                base=lerp(base,half3(.42,.57,.77),haze*.13);
                return half4(base*light,1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
