Shader "Reflection Lake/Lake Water"
{
    Properties
    {
        _RippleX ("Ripple center", Float) = -1
        _RippleAge ("Ripple age", Float) = 2
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+20" "RenderType" = "Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _RippleX, _RippleAge;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.uv;
                float depth = saturate((1 - uv.y) / .98);
                float time = _Time.y;
                float wave = sin(uv.x * 37 + time * 1.45) * .0018
                           + sin(uv.x * 91 - time * 1.08) * .0007;
                float edge = uv.y - .985 - wave;
                float crest = exp(-abs(edge) * 610);
                float halo = exp(-max(0, -edge) * 53) * step(edge, 0);
                float threads = sin(uv.y * 440 + sin(uv.x * 105 - time) * .7 + time * .75);
                threads = pow(saturate(threads), 14) * pow(saturate(sin(uv.x * 63 - uv.y * 79 + time * .43)), 4);
                float distanceToDive = length(float2((uv.x - _RippleX) * 4.5, edge * 8));
                float ring = exp(-abs(distanceToDive - _RippleAge * .24) * 95);
                ring *= saturate(1 - _RippleAge / 1.1) * exp(-abs(edge) * 67);
                float3 tint = lerp(float3(.07,.36,.41), float3(.025,.12,.24), depth);
                float glint = saturate(crest + halo * .16 + threads * .27 + ring);
                float3 color = lerp(tint, float3(.65,.88,.84), glint);
                float alpha = saturate((.34 + depth * .39 + threads * .12) * step(edge, 0) + crest * .73 + ring * .73);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
