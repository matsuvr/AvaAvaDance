Shader "AvaAvaDance/CameraFinish"
{
    Properties { _MainTex ("Scene", 2D) = "white" {} }
    SubShader { Pass {
        Cull Off ZWrite Off ZTest Always
        CGPROGRAM
        #pragma vertex vert_img
        #pragma fragment frag
        #pragma target 3.0
        #include "UnityCG.cginc"
        sampler2D _MainTex, _Reference;
        UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
        float4 _MainTex_TexelSize, _Look, _Trace, _ReferencePlacement;
        float _Saturation;

        float2 fit(float2 uv, float box, float aspect) {
            return (uv - .5) * float2(max(1, box/aspect), max(1, aspect/box)) + .5;
        }
        float2 referenceUV(float2 uv, float aspect) {
            uv = (uv - .5 - _ReferencePlacement.xy) / max(.01, _ReferencePlacement.z) + .5;
            return fit(uv, aspect, _Trace.w);
        }
        float4 frag(v2f_img i) : SV_Target {
            float2 sceneUV = i.uv;
            float2 videoUV = referenceUV(i.uv, _Trace.z);
            if (_Trace.x > 1.5) {
                if (i.uv.x < .5) {
                    videoUV = referenceUV(float2(i.uv.x*2, i.uv.y), _Trace.z*.5);
                    return any(videoUV < 0) || any(videoUV > 1) ? float4(0,0,0,1) : tex2D(_Reference, videoUV);
                }
                sceneUV = fit(float2(i.uv.x*2-1, i.uv.y), _Trace.z*.5, _Trace.z);
                if (any(sceneUV < 0) || any(sceneUV > 1)) return float4(0,0,0,1);
            }
            float4 source = tex2D(_MainTex, sceneUV);
            float2 depthUV = sceneUV;
            #if UNITY_UV_STARTS_AT_TOP
            if (_MainTex_TexelSize.y < 0) depthUV.y = 1-depthUV.y;
            #endif
            float raw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, depthUV);
            float orthoDepth = raw;
            #if defined(UNITY_REVERSED_Z)
            orthoDepth = 1-orthoDepth;
            #endif
            float depth = lerp(LinearEyeDepth(raw), lerp(_ProjectionParams.y, _ProjectionParams.z, orthoDepth), unity_OrthoParams.w);
            float radius = _Look.y > 0 ? _Look.y*saturate(abs(depth-_Look.x)/max(.05,depth)) : 0;
            float3 color = source.rgb;
            float3 glow = 0;
            if (radius > .01 || _Look.z > 0) {
                const float2 directions[8] = {float2(1,0),float2(-1,0),float2(0,1),float2(0,-1),float2(.707,.707),float2(-.707,.707),float2(.707,-.707),float2(-.707,-.707)};
                for (int n=0; n<8; n++) {
                    float2 offset = directions[n]*abs(_MainTex_TexelSize.xy);
                    color += tex2D(_MainTex, saturate(sceneUV + offset*radius)).rgb;
                    glow += max(0,tex2D(_MainTex,saturate(sceneUV + offset*5)).rgb-.65);
                }
                color = color / 9 + glow * (_Look.z/8);
            }
            color = lerp(dot(color,float3(.2126,.7152,.0722)).xxx, color, _Saturation)*exp2(_Look.w);
            if (_Trace.x > .5 && _Trace.x < 1.5 && all(videoUV >= 0) && all(videoUV <= 1))
                color = lerp(color,tex2D(_Reference,videoUV).rgb,_Trace.y);
            return float4(color,source.a);
        }
        ENDCG
    }}
}
