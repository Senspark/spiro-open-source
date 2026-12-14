Shader "UI/CircleVisionMask_InnerOuter"
{
    Properties
    {
        // UI Image always queries _MainTex (via Image.mainTexture); declare it even
        // though this shader doesn't sample it, to avoid a "doesn't have a texture
        // property '_MainTex'" error on every canvas rebuild.
        [HideInInspector] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Color", Color) = (0,0,0,1)
        _SizeX ("Size X (pixels)", Float) = 200
        _SizeY ("Size Y (pixels)", Float) = 200
        _Center ("Center", Vector) = (0.5, 0.5, 0, 0)
        _RectSize ("Rect Size", Vector) = (1,1,0,0)
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }

        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata_t
            {
                float4 vertex : POSITION;
                float2 uv     : TEXCOORD0;
                fixed4 color  : COLOR;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv     : TEXCOORD0;
                fixed4 color  : COLOR;
            };

            float _SizeX;
            float _SizeY;
            float4 _Center;
            fixed4 _Color;
            float4 _RectSize;

            v2f vert (appdata_t v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float2 pixelPos = i.uv * _RectSize.xy;
                float2 centerPos = _Center.xy * _RectSize.xy;
                float2 d = pixelPos - centerPos;

                // _SizeX/_SizeY are full sizes in canvas pixels; use half for radius
                float halfW = _SizeX * 0.5;
                float halfH = _SizeY * 0.5;
                float ellipseDist = length(float2(d.x / halfW, d.y / halfH));

                // Outer edge is always +0.1 beyond the inner boundary in ellipse space
                float t = saturate((ellipseDist - 1.0) / 0.1);
                float alpha = smoothstep(0.0, 1.0, t);

                fixed4 col = i.color * _Color;
                return fixed4(col.rgb, alpha * col.a);
            }
            ENDCG
        }
    }
}