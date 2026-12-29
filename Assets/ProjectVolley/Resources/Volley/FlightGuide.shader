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
                float width=max(2.6,0.0041*_ScaledScreenParams.y);
                p.xy+=normal*(v.uv.x*width*2*p.w)/_ScaledScreenParams.xy;
                o.pos=p;
                o.uv=v.uv;
                o.depth=p.w;
                return o;
            }
            half4 Frag(OUT i):SV_Target
            {
                float r=abs(i.uv.x);
                float core=1-smoothstep(.39,.70,r);
                float fade=smoothstep(.26,.76,i.depth)*(1-smoothstep(.72,1,r));
                float3 ink=lerp(float3(.93,.98,1),float3(.035,1,.30),_Ready);
                float3 edge=lerp(float3(.035,.069,.106),float3(.004,.122,.048),_Ready);
                float pulse=1-smoothstep(.025,.09,abs(frac(i.uv.y*6+.5)-.5));
                return half4(lerp(edge,ink,core),fade*lerp(.47,.72+.13*pulse,core));
            }
            ENDHLSL
        }
    }
}
