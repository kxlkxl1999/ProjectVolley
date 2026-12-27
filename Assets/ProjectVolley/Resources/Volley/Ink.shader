Shader "ProjectVolley/Ink"
{
    Properties
    {
        _BaseColor("Pigment",Color)=(1,1,1,1)
        _BaseMap("Pattern",2D)="white"{}
        _Ink("Ink width",Float)=0
        _Flat("Printed detail",Float)=0
        _Cull("Side",Float)=2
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float _Ink, _Flat, _Cull;
            CBUFFER_END
            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            struct IN { float4 pos : POSITION; float3 normal : NORMAL; float2 uv:TEXCOORD0; };
            struct OUT { float4 clip : SV_POSITION; float3 normal : TEXCOORD0; float3 view:TEXCOORD1; float2 uv:TEXCOORD2; };
            OUT Vert(IN i)
            {
                OUT o;
                float3 world = TransformObjectToWorld(i.pos.xyz);
                o.normal = TransformObjectToWorldNormal(i.normal);
                o.view = _WorldSpaceCameraPos.xyz-world;
                o.clip = TransformWorldToHClip(world);
                if (_Ink>0)
                {
                    // Use a world-space cap at close range, including in the hand camera.
                    float2 n = TransformWorldToViewDir(o.normal).xy;
                    float px = min(_Ink, .0023 * _ScreenParams.y * UNITY_MATRIX_P[1][1] / max(o.clip.w,.02));
                    o.clip.xy += n * px * o.clip.w / _ScreenParams.xy;
                    #if UNITY_REVERSED_Z
                        o.clip.z -= .000012*o.clip.w;
                    #else
                        o.clip.z += .000012*o.clip.w;
                    #endif
                }
                o.uv = i.uv;
                return o;
            }
            half4 Frag(OUT i) : SV_Target
            {
                if (_Ink>0) return half4(.010,.008,.031,1);
                half3 base = _BaseColor.rgb*SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv).rgb;
                half3 n = normalize(i.normal), v = normalize(i.view);
                half diffuse = dot(n,half3(.571,.734,-.369)) + .19*dot(n,v);
                half lit = smoothstep(.01,.065,diffuse);
                half core = smoothstep(-.59,-.50,diffuse);
                half3 shadow = base*half3(.68,.52,.68)+half3(.021,.012,.031);
                half3 mid = lerp(shadow*.66,shadow,core);
                half3 sun = base*half3(1.11,1.085,1.05)+.006;
                half3 c = lerp(mid,sun,lit);
                c += (.10*base+.018)*smoothstep(.795,.837,diffuse);
                half rim = smoothstep(.68,.84,1-saturate(dot(n,v))) * smoothstep(.01,.62,n.y+n.x*.52);
                c += rim*(base*.18+half3(.11,.086,.071));
                return half4(lerp(c,base,_Flat),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
