Shader "ProjectVolley/FlightGuide"
{
    Properties { _Ready ("Player in reach", Float) = 0 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+10" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Ready;
                float4 _GuideBall;
            CBUFFER_END
            struct IN { float3 pos:POSITION; float3 tangent:NORMAL; float2 uv:TEXCOORD0; };
            struct OUT { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float depth:TEXCOORD1; };
            OUT Vert(IN v)
            {
                OUT o;
                float4 p=TransformWorldToHClip(v.pos);
                float4 d=mul(UNITY_MATRIX_VP,float4(v.tangent,0));
                // Differentiate the perspective divide. No unstable divide by
                // distance or metre-wide ribbon when the ball passes the eyes.
                float2 s=(d.xy*p.w-p.xy*d.w)*_ScaledScreenParams.xy;
                float2 normal=float2(-s.y,s.x)*rsqrt(max(dot(s,s),1e-8));
                float width=max(9.5,0.018*_ScaledScreenParams.y);
                if(v.uv.y>=0)p.xy+=normal*(v.uv.x*width*2*p.w)/_ScaledScreenParams.xy;
                o.pos=p;
                o.uv=v.uv;
                o.depth=p.w;
                return o;
            }
            half4 Frag(OUT i):SV_Target
            {
                float r=abs(i.uv.x);
                // A wider feathered halo preserves the court and silhouettes
                // behind the line. A saturated centre separates the takeoff
                // signal from the pale mint positioning cue in bright sand.
                float halo=exp2(-5.5*r*r)*(1-smoothstep(.73,1,r));
                float spine=exp2(-21*r*r);
                float depth=smoothstep(.28,.87,i.depth);
                float dark=step(1.5,_Ready);
                float3 tint=lerp(float3(.91,.97,1),float3(.19,1,.48),step(.5,_Ready));
                tint=lerp(tint,float3(.002,.34,.084),dark);
                float3 rim=lerp(float3(.16,.40,.59),float3(.01,.62,.28),step(.5,_Ready));
                float3 ink=lerp(rim,tint,smoothstep(.04,.58,halo));
                float band=1-smoothstep(.015,.085,abs(frac(i.uv.y*4+.5)-.5));
                float alpha=.29*halo+(.30+.16*dark+.07*band)*spine;
                // Keep the moving ball legible even when the ribbon
                // projects back across its silhouette.
                float4 centre=TransformWorldToHClip(_GuideBall.xyz);
                if(centre.w>.08)
                {
                    float2 uv=centre.xy/centre.w;
                    uv.y*=_ProjectionParams.x;
                    float2 delta=i.pos.xy-(uv*.5+.5)*_ScaledScreenParams.xy;
                    float radius=.5*_ScaledScreenParams.y*abs(UNITY_MATRIX_P._m11)*_GuideBall.w/centre.w;
                    depth*=smoothstep(radius*.98,radius+3,length(delta));
                }
                if(i.uv.y<0)
                {
                    float dist=length(float2(i.uv.x,i.uv.y+3));
                    float fill=1-smoothstep(.78,.86,dist);
                    float glow=1-smoothstep(.75,1,dist);
                    return half4(lerp(rim,tint,fill),depth*(.50*fill+.21*glow));
                }
                return half4(ink,depth*alpha);
            }
            ENDHLSL
        }
    }
}
