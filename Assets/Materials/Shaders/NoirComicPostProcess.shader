Shader "Heist/NoirComicPostProcess"
{
    Properties
    {
        _MainTex ("Source Texture", 2D) = "white" {}

        [Header(Ink Outlines)]
        _EnableOutline ("Enable Outlines", Float) = 1
        _OutlineMode ("Outline Mode 0 Original 1 DepthNormals", Float) = 0
        _EdgeThreshold ("Outline Sensitivity", Range(0.01, 2.0)) = 0.24
        _NormalThreshold ("Normal Sensitivity Mode 1", Range(0.1, 2.0)) = 0.55
        _EdgeThickness ("Outline Thickness", Range(0.5, 3.0)) = 0.85
        _OutlineMaxDistance ("Outline Fade Distance Mode 1", Range(0.02, 1.0)) = 0.45
        _OutlineColor ("Outline Color", Color) = (0.12, 0.12, 0.14, 0.85)

        [Header(Brightness and Contrast)]
        _EnableACES ("Enable ACES Tonemapping", Float) = 0
        _Brightness ("Brightness Boost", Range(0.5, 2.5)) = 1.08
        _Contrast ("Contrast", Range(0.5, 1.8)) = 1.02
        _Saturation ("Saturation", Range(0.0, 1.5)) = 0.98
        _ShadowCrush ("Shadow Crush", Range(0.0, 0.5)) = 0.0

        [Header(Cel Shading Banding)]
        _EnableCelBanding ("Enable Cel Steps", Float) = 0
        _PosterizeSteps ("Cel Light Steps", Range(2, 16)) = 8

        [Header(Noir Split Toning)]
        _SplitToneStrength ("Split Tone Strength", Range(0.0, 1.0)) = 0.0
        _ShadowTint ("Shadow Tint", Color) = (0.14, 0.22, 0.36, 1.0)
        _HighlightTint ("Highlight Tint", Color) = (1.0, 0.91, 0.76, 1.0)

        [Header(Sin City Red Accent)]
        _EnableRedAccent ("Enable Red Accent", Float) = 0
        _RedAccentThreshold ("Red Accent Threshold", Range(0.05, 0.6)) = 0.18

        [Header(Atmosphere and Grain)]
        _GrainIntensity ("Film Grain Intensity", Range(0.0, 0.15)) = 0.0
        _VignetteIntensity ("Vignette Intensity", Range(0.0, 0.8)) = 0.12
        _VignetteSmoothness ("Vignette Smoothness", Range(0.1, 1.0)) = 0.65
    }

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            sampler2D _CameraDepthTexture;
            sampler2D _CameraDepthNormalsTexture;

            float _EnableOutline;
            float _OutlineMode;
            float _EdgeThreshold;
            float _NormalThreshold;
            float _EdgeThickness;
            float _OutlineMaxDistance;
            fixed4 _OutlineColor;

            float _EnableACES;
            float _Brightness;
            float _Contrast;
            float _Saturation;
            float _ShadowCrush;

            float _EnableCelBanding;
            float _PosterizeSteps;

            float _SplitToneStrength;
            fixed4 _ShadowTint;
            fixed4 _HighlightTint;

            float _EnableRedAccent;
            float _RedAccentThreshold;

            float _GrainIntensity;
            float _VignetteIntensity;
            float _VignetteSmoothness;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float GetLuminance(float3 col)
            {
                return dot(col, float3(0.299, 0.587, 0.114));
            }

            float SampleLinearDepth(float2 uv)
            {
                float rawDepth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv);
                return Linear01Depth(rawDepth);
            }

            void SampleDepthNormal(float2 uv, out float depth01, out float3 viewNormal)
            {
                float4 cdn = tex2D(_CameraDepthNormalsTexture, uv);
                DecodeDepthNormal(cdn, depth01, viewNormal);
            }

            float3 ACESFilm(float3 x)
            {
                float a = 2.51;
                float b = 0.03;
                float c = 2.43;
                float d = 0.59;
                float e = 0.14;
                return saturate((x * (a * x + b)) / (x * (c * x + d) + e));
            }

            float Hash12(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv;
                fixed4 sourceColor = tex2D(_MainTex, uv);
                float3 rawCol = sourceColor.rgb;
                float3 col = rawCol * _Brightness;

                // 1. INK OUTLINE DETECTION
                float isOutline = 0.0;
                if (_EnableOutline > 0.5)
                {
                    if (_OutlineMode < 0.5)
                    {
                        // РЕЖИМ 0: Оригинальный настроенный фильтр (100% как было)
                        float2 t = _MainTex_TexelSize.xy * _EdgeThickness;

                        float dCenter = SampleLinearDepth(uv);
                        float dUp     = SampleLinearDepth(uv + float2(0, t.y));
                        float dDown   = SampleLinearDepth(uv - float2(0, t.y));
                        float dLeft   = SampleLinearDepth(uv - float2(t.x, 0));
                        float dRight  = SampleLinearDepth(uv + float2(t.x, 0));

                        float depthScale = 1.0 / max(dCenter, 0.02);
                        float depthDelta = (abs(dCenter - dUp) + abs(dCenter - dDown) +
                                            abs(dCenter - dLeft) + abs(dCenter - dRight)) * depthScale * 25.0;

                        float lCenter = GetLuminance(col);
                        float lUp     = GetLuminance(tex2D(_MainTex, uv + float2(0, t.y)).rgb * _Brightness);
                        float lDown   = GetLuminance(tex2D(_MainTex, uv - float2(0, t.y)).rgb * _Brightness);
                        float lLeft   = GetLuminance(tex2D(_MainTex, uv - float2(t.x, 0)).rgb * _Brightness);
                        float lRight  = GetLuminance(tex2D(_MainTex, uv + float2(t.x, 0)).rgb * _Brightness);

                        float lumDelta = (abs(lCenter - lUp) + abs(lCenter - lDown) +
                                          abs(lCenter - lLeft) + abs(lCenter - lRight)) * 1.5;

                        float totalEdge = depthDelta + lumDelta;
                        isOutline = smoothstep(_EdgeThreshold, _EdgeThreshold + 0.12, totalEdge);
                    }
                    else
                    {
                        // РЕЖИМ 1: Чистая Depth + Normals обводка (не трогает текст и текстуры)
                        float halfFloor = floor(_EdgeThickness * 0.5);
                        float halfCeil = ceil(_EdgeThickness * 0.5);
                        float2 texel = _MainTex_TexelSize.xy;

                        float2 uvBL = uv - texel * halfFloor;
                        float2 uvTR = uv + texel * halfCeil;
                        float2 uvBR = uv + float2(texel.x * halfCeil, -texel.y * halfFloor);
                        float2 uvTL = uv + float2(-texel.x * halfFloor, texel.y * halfCeil);

                        float dBL, dTR, dBR, dTL;
                        float3 nBL, nTR, nBR, nTL;
                        SampleDepthNormal(uvBL, dBL, nBL);
                        SampleDepthNormal(uvTR, dTR, nTR);
                        SampleDepthNormal(uvBR, dBR, nBR);
                        SampleDepthNormal(uvTL, dTL, nTL);

                        float minDepth = min(min(dBL, dTR), min(dBR, dTL));
                        float distFade = 1.0 - smoothstep(_OutlineMaxDistance * 0.65, _OutlineMaxDistance, minDepth);

                        float dDiff1 = dTR - dBL;
                        float dDiff2 = dTL - dBR;
                        float depthEdge = sqrt(dDiff1 * dDiff1 + dDiff2 * dDiff2) / max(minDepth, 0.012);
                        float depthMask = smoothstep(_EdgeThreshold * 0.35, _EdgeThreshold * 0.35 + 0.12, depthEdge);

                        float3 nDiff1 = nTR - nBL;
                        float3 nDiff2 = nTL - nBR;
                        float normalEdge = sqrt(dot(nDiff1, nDiff1) + dot(nDiff2, nDiff2));
                        float normalMask = smoothstep(_NormalThreshold, _NormalThreshold + 0.18, normalEdge);

                        isOutline = saturate(max(depthMask, normalMask) * distFade) * _OutlineColor.a;
                    }
                }

                // 2. OPTIONAL ACES TONEMAPPING
                if (_EnableACES > 0.5)
                {
                    col = ACESFilm(col);
                }

                // 3. CEL POSTERIZATION
                if (_EnableCelBanding > 0.5 && _PosterizeSteps > 1.5)
                {
                    float lum = GetLuminance(col);
                    if (lum > 0.01)
                    {
                        float steppedLum = floor(lum * _PosterizeSteps + 0.5) / _PosterizeSteps;
                        steppedLum = max(steppedLum, lum * 0.4);
                        col = col * (steppedLum / lum);
                    }
                }

                // 4. SHADOW CRUSH
                if (_ShadowCrush > 0.005)
                {
                    col = max(float3(0, 0, 0), col - _ShadowCrush) / (1.0 - _ShadowCrush + 0.0001);
                }

                // 5. CONTRAST
                if (abs(_Contrast - 1.0) > 0.01)
                {
                    col = (col - 0.5) * _Contrast + 0.5;
                    col = saturate(col);
                }

                // 6. OPTIONAL NOIR SPLIT-TONING
                if (_SplitToneStrength > 0.005)
                {
                    float lum = GetLuminance(col);
                    float shadowMask = saturate(1.0 - smoothstep(0.05, 0.55, lum));
                    float highlightMask = smoothstep(0.45, 0.95, lum);
                    float3 toned = col;
                    toned = lerp(toned, toned * (_ShadowTint.rgb * 1.6 + 0.4), shadowMask * _SplitToneStrength);
                    toned = lerp(toned, toned * _HighlightTint.rgb, highlightMask * _SplitToneStrength);
                    col = saturate(toned);
                }

                // 7. SATURATION + OPTIONAL SIN CITY RED ACCENT
                if (abs(_Saturation - 1.0) > 0.01)
                {
                    float finalLum = GetLuminance(col);
                    float3 grayCol = float3(finalLum, finalLum, finalLum);
                    if (_EnableRedAccent > 0.5)
                    {
                        float redDom = rawCol.r - max(rawCol.g, rawCol.b);
                        float redMask = smoothstep(_RedAccentThreshold, _RedAccentThreshold + 0.16, redDom);
                        col = lerp(grayCol, col, lerp(_Saturation, 1.15, redMask));
                    }
                    else
                    {
                        col = lerp(grayCol, col, _Saturation);
                    }
                }

                // 8. OPTIONAL 1930s FILM GRAIN
                if (_GrainIntensity > 0.001)
                {
                    float lum = GetLuminance(col);
                    float2 grainUV = floor(uv * _ScreenParams.xy) + frac(_Time.y * 24.0) * 137.0;
                    float noise = (Hash12(grainUV) - 0.5) * 2.0;
                    col = saturate(col + noise * _GrainIntensity * lerp(1.2, 0.35, lum));
                }

                // 9. INK OUTLINE OVERLAY
                col = lerp(col, _OutlineColor.rgb, isOutline);

                // 10. CINEMATIC VIGNETTE (оригинальная формула)
                if (_VignetteIntensity > 0.005)
                {
                    float2 coord = (uv - 0.5) * 2.0;
                    float dist = dot(coord, coord);
                    float vignette = 1.0 - smoothstep(_VignetteSmoothness, 1.4, dist) * _VignetteIntensity;
                    col *= saturate(vignette);
                }

                return fixed4(col, sourceColor.a);
            }
            ENDCG
        }
    }
}
