Shader "Custom/ColorTone"
{
    Properties
    {
        // NOTE: Do NOT add _BlitTexture here — AddBlitPass manages it internally.
        // Adding it would cause RenderGraph untracked-texture warnings.
        _ToneColor        ("Tone Color",       Color)         = (1,1,1,1)
        _Intensity        ("Intensity",        Range(0,1))    = 0
        _Saturation       ("Saturation",       Range(0,2))    = 1
        _Brightness       ("Brightness",       Range(0,2))    = 1
        _Contrast         ("Contrast",         Range(0,2))    = 1
        _VignetteStrength ("Vignette",         Range(0,1))    = 0
        _GrainIntensity   ("Grain",            Range(0,1))    = 0
        _ScanlineStrength ("Scanlines",        Range(0,1))    = 0
        _ChromaOffset     ("Chroma Offset",    Range(0,0.05)) = 0
        _PosterizeLevels  ("Posterize Levels", Range(0,16))   = 0
        _EdgeStrength     ("Edge Strength",    Range(0,1))    = 0
        _PixelSize        ("Pixel Size",       Range(0,0.05)) = 0
        _ThermalStrength  ("Thermal",          Range(0,1))    = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }

        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            Name "ColorTone"

            HLSLPROGRAM
            #pragma vertex   Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            // Provides: TEXTURE2D_X(_BlitTexture), Varyings, Vert, sampler_LinearClamp
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            half4 _ToneColor;
            half  _Intensity, _Saturation, _Brightness, _Contrast;
            half  _VignetteStrength, _GrainIntensity, _ScanlineStrength;
            half  _ChromaOffset, _PosterizeLevels, _EdgeStrength, _PixelSize, _ThermalStrength;

            // Blue (cold) → green → orange (hot)
            half3 ThermalGradient(half t)
            {
                t = saturate(t);
                half3 cold = half3(0.0h, 0.0h, 1.0h);
                half3 mid  = half3(0.0h, 1.0h, 0.0h);
                half3 hot  = half3(1.0h, 0.5h, 0.0h);
                half3 a = lerp(cold, mid, saturate(t * 2.0h));
                half3 b = lerp(mid,  hot, saturate(t * 2.0h - 1.0h));
                return lerp(a, b, step(0.5h, t));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 uv = input.texcoord;

                // Pixelation — snap UV to block grid before sampling
                if (_PixelSize > 0.0005h)
                    uv = floor(uv / _PixelSize) * _PixelSize + _PixelSize * 0.5h;

                // Main sample + optional chromatic aberration (RGB channel split)
                half4 col;
                if (_ChromaOffset > 0.0001h)
                {
                    col.r = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(_ChromaOffset, 0)).r;
                    col.g = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).g;
                    col.b = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - float2(_ChromaOffset, 0)).b;
                    col.a = 1.0h;
                }
                else
                    col = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);

                // Edge detection — 4-sample finite-difference outline (always on original UV)
                if (_EdgeStrength > 0.001h)
                {
                    float2 ts     = 1.0 / _ScreenParams.xy;
                    float2 origUV = input.texcoord;
                    half3 nS = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, origUV + float2(0,    ts.y)).rgb;
                    half3 sS = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, origUV - float2(0,    ts.y)).rgb;
                    half3 eS = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, origUV + float2(ts.x, 0   )).rgb;
                    half3 wS = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, origUV - float2(ts.x, 0   )).rgb;
                    half edgeVal = saturate(length(abs(nS - sS) + abs(eS - wS)) * 2.0h * _EdgeStrength);
                    col.rgb = lerp(col.rgb, half3(0, 0, 0), edgeVal);
                }

                // 1. Saturation (rec.709 luminance)
                half lum = dot(col.rgb, half3(0.2126h, 0.7152h, 0.0722h));
                col.rgb  = lerp(half3(lum, lum, lum), col.rgb, _Saturation);

                // 2. Brightness — multiplicative scale
                col.rgb *= _Brightness;

                // 3. Contrast — pivot around 0.5
                col.rgb = (col.rgb - 0.5h) * _Contrast + 0.5h;

                // 4. Gel tint — multiply toward tone color by intensity
                col.rgb = lerp(col.rgb, col.rgb * _ToneColor.rgb, _Intensity);

                // Thermal vision — remap luminance to heat-map gradient
                if (_ThermalStrength > 0.001h)
                {
                    half heat = dot(col.rgb, half3(0.2126h, 0.7152h, 0.0722h));
                    col.rgb   = lerp(col.rgb, ThermalGradient(heat), _ThermalStrength);
                }

                // Posterize — quantize to N color levels (comic / retro palette)
                if (_PosterizeLevels > 1.0h)
                    col.rgb = floor(col.rgb * _PosterizeLevels + 0.5h) / _PosterizeLevels;

                // CRT scanlines — horizontal sin-wave darkening at pixel frequency
                if (_ScanlineStrength > 0.001h)
                {
                    half scan = (half)(sin(input.texcoord.y * _ScreenParams.y * 3.14159265) * 0.5 + 0.5);
                    col.rgb  *= lerp(1.0h, scan, _ScanlineStrength);
                }

                // Film grain / paper texture noise (animated)
                if (_GrainIntensity > 0.001h)
                {
                    float2 grainUV = input.texcoord * _ScreenParams.xy + _Time.y * 17.0;
                    float  noise   = frac(sin(dot(grainUV, float2(12.9898, 78.233))) * 43758.5453);
                    col.rgb += (half)(noise - 0.5) * _GrainIntensity * 0.3h;
                }

                // Vignette — darken corners toward center
                if (_VignetteStrength > 0.001h)
                {
                    float2 vUV    = input.texcoord * 2.0 - 1.0;
                    half vignette = saturate(1.0h - (half)dot(vUV, vUV) * _VignetteStrength);
                    col.rgb *= vignette;
                }

                return saturate(col);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
