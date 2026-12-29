Shader "ProjectVolley/Beach"
{
    Properties
    {
        _Surface("Surface", Float) = 0
        _Cull("Culling",Float) = 0
        [HideInInspector] _Ring("Entry",Vector) = (0,0,0,0)
        [HideInInspector] _FloatAt("Ball",Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull [_Cull]
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Surface, _Cull;
                float4 _Ring, _FloatAt;
            CBUFFER_END
            struct IN { float4 p:POSITION; half4 color:COLOR; float3 normal:NORMAL; };
            struct OUT { float4 pos:SV_POSITION; float3 p:TEXCOORD0; half3 pigment:COLOR; };
            OUT Vert(IN i)
            {
                OUT o;
                o.p=TransformObjectToWorld(i.p.xyz);
                o.pos=TransformWorldToHClip(o.p);
                // Faceted painted props. Their albedo is already in linear space.
                float k=dot(TransformObjectToWorldNormal(i.normal),float3(.57,.73,-.37));
                o.pigment=i.color.rgb*lerp(half3(.57,.62,.76),half3(1.12,1.06,.98),smoothstep(-.26,.56,k));
                return o;
            }
            float hashCell(float2 p)
            {
                float3 h=frac(p.xyx*float3(.1031,.1171,.1397));
                h+=dot(h,h.zxy+21.29);
                return frac((h.x+h.y)*h.z);
            }
            float field(float2 p)
            {
                float2 q=floor(p),u=frac(p);
                u=u*u*(3-2*u);
                return lerp(lerp(hashCell(q),hashCell(q+float2(1,0)),u.x),
                            lerp(hashCell(q+float2(0,1)),hashCell(q+1),u.x),u.y);
            }

            half3 heavens(float3 d)
            {
                float h=saturate(d.y);
                half3 sky=lerp(half3(.62,.94,1),half3(.039,.47,.96),smoothstep(-.04,.36,h));
                sky=lerp(sky,half3(.015,.20,.64),smoothstep(.24,.95,h));
                // Two orthogonal layers give the clouds volume around the whole horizon.
                float2 u=d.xz*5.2 + h*float2(2,7);
                float2 v=d.zx*6.5 + h*float2(-8,2);
                float drift=_Time.y*.002;
                float weather=.47*field(u+drift)+.28*field(v-drift)+.16*field(u*3)+.09*field(v*8);
                float billow=weather-.45-max(0.,h-.10)*.64;
                float mask=smoothstep(-.009,.008,billow)*smoothstep(.012,.074,h);
                half3 cloud=lerp(half3(.68,.85,.98),half3(1,.995,.91),smoothstep(.04,.16,h+.025-billow*.47));
                cloud+=.088*(1-smoothstep(.008,.021,billow));
                sky=lerp(sky,cloud,mask);
                float solar=saturate(dot(d,GetMainLight().direction));
                sky+=pow(solar,28)*half3(.33,.28,.09);
                return lerp(sky,half3(1,1,.94),smoothstep(.9992,.9994,solar));
            }

            half3 coast(float3 p)
            {
                float2 q=p.xz;
                float2 r=q/float2(13.5,18.5);
                float edge=(pow(dot(r*r,r*r),.25)-1)*15;
                float2 w=fwidth(q);
                float pixel=max(w.x,w.y);
                float t=_Time.y;
                // Match VolleyBall.Offshore even when seeking a stopped replay.
                float shore=edge+.48*sin(.62*q.x+.27*q.y)+.29*sin(.31*q.x-.94*q.y);
                half3 sand=half3(.96,.762,.483);
                if (shore<1)
                {
                    float patches=field(q*.79);
                    float ripple=field(float2(q.x*1.3,q.y*9+q.x*2.5+patches*3));
                    float grain=hashCell(floor(q*235));
                    float speck=hashCell(floor(q*52));
                    float fine=(grain-.5)*.22*saturate(1-pixel*110)+(speck-.5)*.115*saturate(1-pixel*31);
                    sand*=.94+.103*patches+.04*ripple+fine;
                    sand+=half3(.03,.042,.061)*smoothstep(.59,.77,ripple);
                    sand*=1-.21*smoothstep(-1.6,-.14,shore);
                    // 50 mm tapes inside the 8 x 16 m footprint. A single signed-distance
                    // outline includes all four corners, with no centre or attack line.
                    float2 side=abs(q)-float2(3.975,7.975);
                    float sideD=max(side.x,side.y);
                    // Keep the distant baseline legible even when narrower
                    // than a pixel. Never shift the centre of the line.
                    float aa=max(.0007,side.x>side.y?w.x:w.y);
                    float tape=saturate(.5+(.025-abs(sideD))/aa);
                    float seam=1-smoothstep(.001,.002+aa,abs(.019-abs(sideD)));
                    sand=lerp(sand,half3(.009,.115,.69)+seam*.041,tape);
                    Light sun=GetMainLight(TransformWorldToShadowCoord(p));
                    sand*=lerp(half3(.47,.55,.74),half3(1,1,1),sun.shadowAttenuation);
                }
                if (shore<-.32) return sand;
                float depth=smoothstep(-.2,6,shore);
                half3 water=lerp(half3(.22,.92,.78),half3(.009,.57,.74),depth);
                water=lerp(water,half3(.027,.25,.65),smoothstep(4,39,edge));
                float2 wave=float2(q.x*.82+q.y*.51,edge*4.1-q.x*.41);
                float reef=field(q*.37);
                water+=half3(.034,.115,.085)*smoothstep(.47,.61,reef)*saturate(1-edge/13);
                float cap=field(wave+float2(.34,-.67)*t)*.73+.27*field(q*.38+t*.09);
                float sparkle=smoothstep(.75,.80,cap)*saturate(1-pixel*.52);
                water+=half3(.51,.63,.64)*sparkle;
                float foam=1-smoothstep(.02,.5,shore-.25*cap);
                foam+=smoothstep(.91,.99,sin(shore*4.1+t*2+cap))*saturate(.44-shore*.13);
                if (_Ring.w>0)
                {
                    float dt=_Ring.z;
                    float radius=length(q-_Ring.xy);
                    float front=radius-.07-1.38*dt/(1+.47*dt);
                    float spray=(1-smoothstep(.018,.078+pixel,abs(front)))+
                        .55*(1-smoothstep(.012,.05+pixel,abs(front+.135)));
                    foam+=spray*_Ring.w*saturate(1-.94*dt);
                    float rim=sqrt(saturate(.105*.105-_FloatAt.z*_FloatAt.z));
                    float span=length(q-_FloatAt.xy);
                    foam+=.72*(1-smoothstep(.009,.042+pixel,abs(span-rim-.01)));
                    water*=1-.43*(1-smoothstep(.06,.2+pixel,span));
                }
                water=lerp(water,half3(.93,.99,.95),saturate(foam));
                water=lerp(water,half3(.29,.67,.9),smoothstep(41,134,length(q)));
                return lerp(sand,water,smoothstep(-.145,.145,shore+(cap-.5)*.045));
            }

            half4 Frag(OUT i):SV_Target
            {
                float3 eye=i.p-_WorldSpaceCameraPos.xyz;
                if (_Surface==1) return half4(heavens(normalize(eye)),1);
                if (_Surface==2) return half4(coast(i.p),1);
                float haze=.55*smoothstep(16,121,length(eye));
                return half4(lerp(i.pigment,half3(.53,.87,.97),haze),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
