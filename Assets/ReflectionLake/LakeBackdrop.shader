Shader "Hidden/Reflection Lake/Backdrop Composite"
{
    Properties
    {
        _Backdrop ("Composited backdrop", 2D) = "black" {}
        [HideInInspector] _Layer0 ("Layer 0", 2D) = "black" {}
        [HideInInspector] _Layer1 ("Layer 1", 2D) = "black" {}
        [HideInInspector] _Layer2 ("Layer 2", 2D) = "black" {}
        [HideInInspector] _Layer3 ("Layer 3", 2D) = "black" {}
        [HideInInspector] _Layer4 ("Layer 4", 2D) = "black" {}
        [HideInInspector] _Layer5 ("Layer 5", 2D) = "black" {}
        [HideInInspector] _Layer6 ("Layer 6", 2D) = "black" {}
        [HideInInspector] _Layer7 ("Layer 7", 2D) = "black" {}
        [HideInInspector] _Layer8 ("Layer 8", 2D) = "black" {}
        [HideInInspector] _Layer9 ("Layer 9", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }
        Pass
        {
            Tags { "LightMode" = "LakeBackdropBake" }
            ZTest Always
            ZWrite Off
            Cull Off
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment Bake
            #include "UnityCG.cginc"
            UNITY_DECLARE_TEX2D(_Layer0);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_Layer1);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_Layer2);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_Layer3);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_Layer4);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_Layer5);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_Layer6);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_Layer7);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_Layer8);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_Layer9);

            half4 Over(half4 bottom, half4 top)
            {
                return half4(top.rgb * top.a, top.a) + bottom * (1 - top.a);
            }

            half4 Bake(v2f_img input) : SV_Target
            {
                half4 color = Over(half4(0, 0, 0, 0), UNITY_SAMPLE_TEX2D(_Layer0, input.uv));
                #define ADD_LAYER(t) color = Over(color, UNITY_SAMPLE_TEX2D_SAMPLER(t, _Layer0, input.uv))
                ADD_LAYER(_Layer1);
                ADD_LAYER(_Layer2);
                ADD_LAYER(_Layer3);
                ADD_LAYER(_Layer4);
                ADD_LAYER(_Layer5);
                ADD_LAYER(_Layer6);
                ADD_LAYER(_Layer7);
                ADD_LAYER(_Layer8);
                ADD_LAYER(_Layer9);
                return color;
            }
            ENDCG
        }
        Pass
        {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Draw
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Backdrop);
            SAMPLER(sampler_Backdrop);
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }
            half4 Draw(Varyings input) : SV_Target
            {
                return SAMPLE_TEXTURE2D(_Backdrop, sampler_Backdrop, input.uv);
            }
            ENDHLSL
        }
    }
}
