Shader "Custom/UIWaveEffect"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        _WaveAmplitude ("Wave Amplitude", Range(0, 0.2)) = 0.02
        _WaveFrequency ("Wave Frequency", Range(0, 50)) = 6
        _WaveSpeed     ("Wave Speed", Range(-10, 10)) = 1

        _WaveAmplitude2 ("Small Wave Amplitude", Range(0, 0.2)) = 0
        _WaveFrequency2 ("Small Wave Frequency", Range(0, 100)) = 20
        _WaveSpeed2     ("Small Wave Speed", Range(-10, 10)) = 1.5

        _WaveEdgeFade ("Edge Fade", Range(0, 0.5)) = 0.1

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255

        _ColorMask ("Color Mask", Float) = 15

        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "Default"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex   : SV_POSITION;
                fixed4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
                float4 worldPosition : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            float4 _ClipRect;

            float _WaveAmplitude;
            float _WaveFrequency;
            float _WaveSpeed;

            float _WaveAmplitude2;
            float _WaveFrequency2;
            float _WaveSpeed2;

            float _WaveEdgeFade;

            v2f vert(appdata_t v)
            {
                v2f OUT;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                OUT.worldPosition = v.vertex;
                OUT.vertex = UnityObjectToClipPos(OUT.worldPosition);

                OUT.texcoord = TRANSFORM_TEX(v.texcoord, _MainTex);
                OUT.color = v.color * _Color;
                return OUT;
            }

            fixed4 frag(v2f IN) : SV_Target
            {
                float2 uv = IN.texcoord;

                float offset = sin(uv.y * _WaveFrequency * UNITY_TWO_PI + _Time.y * _WaveSpeed) * _WaveAmplitude;
                offset += sin(uv.y * _WaveFrequency2 * UNITY_TWO_PI + _Time.y * _WaveSpeed2) * _WaveAmplitude2;

                // Fade the wave out near the left/right edges so the displaced UV never
                // samples outside the sprite, which would reveal whatever is behind it.
                float edgeFade = smoothstep(0.0, _WaveEdgeFade, uv.x) * smoothstep(0.0, _WaveEdgeFade, 1.0 - uv.x);
                offset *= edgeFade;

                uv.x += offset;

                half4 color = tex2D(_MainTex, uv) * IN.color;

                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(IN.worldPosition.xy, _ClipRect);
                #endif

                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a - 0.001);
                #endif

                return color;
            }
            ENDCG
        }
    }
}
