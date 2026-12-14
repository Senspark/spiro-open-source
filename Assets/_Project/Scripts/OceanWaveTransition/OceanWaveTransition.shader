// Soft ocean "current" transition overlay (Built-in RP, for a full-screen UI Image / RawImage).
// The wave front is the edge of a big circle pushing across the screen. The water is translucent:
// brightest at the head, fading to nothing at the tail (opacity comes from the alpha of _RampTex).
// REVEAL: a frozen snapshot of the OLD scene (_SnapTex) is drawn ahead of the wave head and erased behind it,
// uncovering the live NEW scene underneath.
// _Progress 0 -> 1 : wave sweeps across.  _Direction  1 = left->right (Next), -1 = right->left (Back).
Shader "UI/OceanWaveTransition"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite (unused)", 2D) = "white" {}
        _NoiseTex   ("Wave Noise (tileable)", 2D) = "gray" {}
        _CausticTex ("Soft Caustics (tileable)", 2D) = "black" {}
        _RampTex    ("Water Ramp RGBA (x: head->tail, alpha = opacity)", 2D) = "white" {}

        _SnapTex    ("Old scene snapshot (set by script)", 2D) = "black" {}
        _SnapOn     ("Snapshot on", Float) = 0
        _SnapOffset ("Snapshot x offset (uv, set by script)", Float) = 0
        _SnapFlipY  ("Snapshot flip V (set by script)", Float) = 0

        _Progress   ("Progress", Range(0,1)) = 0
        _Direction  ("Direction (1 = L->R, -1 = R->L)", Float) = 1

        _BodyWidth  ("Wave length, head to tail", Range(0.2, 1.6)) = 0.75
        _CenterX    ("Arc center X (more negative = flatter arc)", Range(-3, -0.2)) = -1.4
        _WaveHeight ("Edge wobble", Range(0, 0.15)) = 0.03
        _Softness   ("Head edge softness", Range(0.002, 0.1)) = 0.04
        _RimWidth   ("Rim highlight width", Range(0.005, 0.15)) = 0.07
        _RimGlow    ("Rim highlight strength", Range(0, 1.5)) = 0.5
        _Caustic    ("Caustic light strength", Range(0, 1)) = 0.3
        _Opacity    ("Overall opacity", Range(0, 1)) = 0.9
        _Speed      ("Ripple speed", Range(0, 4)) = 1.0
        _AspectY    ("Aspect (height/width)", Float) = 1.78
        _Tint       ("Tint", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "CanUseSpriteAtlas"="True" }
        Cull Off ZWrite Off ZTest Always Blend One OneMinusSrcAlpha   // premultiplied output

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _NoiseTex, _CausticTex, _RampTex, _SnapTex;
            float _Progress, _Direction, _BodyWidth, _CenterX, _WaveHeight, _Softness;
            float _RimWidth, _RimGlow, _Caustic, _Opacity, _Speed, _AspectY, _SnapOn, _SnapOffset, _SnapFlipY;
            fixed4 _Tint;

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                // Work in screen-width units: x in 0..1, yy centered and scaled by aspect.
                float x  = (_Direction >= 0) ? i.uv.x : 1.0 - i.uv.x;   // mirror for Back
                float yy = (i.uv.y - 0.5) * _AspectY;
                float t  = _Time.y * _Speed;

                // Gentle organic wobble on the circular edge.
                float n1 = tex2D(_NoiseTex, float2(x * 0.9, yy * 0.9) + float2(-t * 0.1, t * 0.03)).r;
                float wobble = ((n1 - 0.5) + sin(yy * 3.0 + t * 1.5) * 0.15) * _WaveHeight;

                // Head of the wave = circle of radius R centered at (_CenterX, 0). R grows with progress.
                float margin = _Softness + _RimWidth + _WaveHeight * 1.5 + 0.1;
                float rMax = length(float2(1.0 - _CenterX, 0.5 * _AspectY));   // farthest screen corner
                float R = lerp(abs(_CenterX) - margin, rMax + _BodyWidth + margin, _Progress);
                float r = length(float2(x - _CenterX, yy));
                float d = R - r + wobble;                                      // >0 inside the wave

                float depthN = saturate(d / max(_BodyWidth, 0.01));           // 0 = head, 1 = tail
                float edge = smoothstep(-_Softness, _Softness, d);            // soft head edge

                // Color + opacity from the ramp (alpha fades toward the tail).
                fixed4 ramp = tex2D(_RampTex, float2(depthN, 0.5));
                float3 col = ramp.rgb;
                float a = ramp.a * _Opacity * edge;

                // Soft caustic light that follows the arc and flows with the current.
                float ang = atan2(yy, x - _CenterX) * r;                       // arc length, so the pattern is not stretched
                float2 cuv = float2(d * 0.9 - t * 0.25, ang * 1.0);
                float c1 = tex2D(_CausticTex, cuv).r;
                float c2 = tex2D(_CausticTex, cuv * 1.7 + float2(t * 0.2, 0.37)).r;
                float lightK = (c1 * 0.65 + c2 * 0.35) * _Caustic * (1.0 - depthN * 0.6) * edge;
                col += lightK * 0.8;
                a += lightK * 0.35;

                // Thin bright rim right behind the head.
                float rim = smoothstep(_RimWidth, 0.0, d) * edge;
                col = lerp(col, float3(1, 1, 1), saturate(rim * _RimGlow));
                a = saturate(a + rim * _RimGlow * 0.55);

                // Faint glow just ahead of the head so it feels like it pushes the water in front of it.
                float ahead = max(-d, 0.0);
                float haloA = 0.16 * pow(1.0 - saturate(ahead / 0.07), 2.0) * (1.0 - edge);
                col = lerp(col, float3(0.85, 0.97, 1.0), haloA / (a + haloA + 1e-4));
                a = a + haloA * (1.0 - a);

                // Old-scene snapshot: visible ahead of the head, erased behind it (reveals the live new scene).
                // _SnapFlipY flips V for backbuffer grabs that come in upside-down (platform dependent).
                float snapA = (1.0 - edge) * _SnapOn;
                float2 snapUV = float2(i.uv.x + _SnapOffset, lerp(i.uv.y, 1.0 - i.uv.y, _SnapFlipY));
                float3 snap = tex2D(_SnapTex, snapUV).rgb;

                // Wave over snapshot, premultiplied.
                float aW = saturate(a * _Tint.a * i.color.a);
                float3 rgb = col * _Tint.rgb * aW + snap * snapA * (1.0 - aW);
                float alpha = aW + snapA * (1.0 - aW);
                return fixed4(rgb, alpha);
            }
            ENDCG
        }
    }
}
