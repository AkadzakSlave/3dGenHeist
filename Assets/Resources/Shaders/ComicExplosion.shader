Shader "WildBunch/ComicExplosion"
{
    Properties
    {
        _Progress ("Explosion Progress", Range(0, 1)) = 0.0
        _CoreColor ("Core Color", Color) = (1.0, 0.96, 0.72, 1)
        _MidColor ("Fire Color", Color) = (1.0, 0.42, 0.05, 1)
        _SmokeColor ("Smoke Color", Color) = (0.14, 0.12, 0.12, 1)
        _OutlineColor ("Ink Outline", Color) = (0.04, 0.03, 0.03, 1)
        _NoiseScale ("Noise Scale", Float) = 3.2
        _Displacement ("Displacement", Float) = 0.35
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "TransparentCutout"
            "Queue" = "AlphaTest"
            "RenderPipeline" = "UniversalPipeline"
        }

        Cull Back
        ZWrite On

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 posOS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 viewDirWS : TEXCOORD2;
                float noiseVal : TEXCOORD3;
            };

            CBUFFER_START(UnityPerMaterial)
                float _Progress;
                float4 _CoreColor;
                float4 _MidColor;
                float4 _SmokeColor;
                float4 _OutlineColor;
                float _NoiseScale;
                float _Displacement;
            CBUFFER_END

            float hash31(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float noise3D(float3 p)
            {
                float3 i = floor(p);
                float3 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);

                float n000 = hash31(i + float3(0, 0, 0));
                float n100 = hash31(i + float3(1, 0, 0));
                float n010 = hash31(i + float3(0, 1, 0));
                float n110 = hash31(i + float3(1, 1, 0));
                float n001 = hash31(i + float3(0, 0, 1));
                float n101 = hash31(i + float3(1, 0, 1));
                float n011 = hash31(i + float3(0, 1, 1));
                float n111 = hash31(i + float3(1, 1, 1));

                float nx00 = lerp(n000, n100, f.x);
                float nx10 = lerp(n010, n110, f.x);
                float nx01 = lerp(n001, n101, f.x);
                float nx11 = lerp(n011, n111, f.x);

                float nxy0 = lerp(nx00, nx10, f.y);
                float nxy1 = lerp(nx01, nx11, f.y);

                return lerp(nxy0, nxy1, f.z);
            }

            float fbm(float3 p)
            {
                float v = 0.0;
                float amp = 0.55;
                v += amp * noise3D(p); p *= 2.05; amp *= 0.5;
                v += amp * noise3D(p); p *= 2.05; amp *= 0.5;
                v += amp * noise3D(p);
                return v;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float t = _Time.y * 2.5;
                float3 samplePos = IN.positionOS.xyz * _NoiseScale + float3(0.0, -t * 0.6, t * 0.3);
                float n = fbm(samplePos);

                float dispAmount = _Displacement * (0.4 + _Progress * 1.1);
                float3 displacedOS = IN.positionOS.xyz + IN.normalOS * ((n - 0.35) * dispAmount);

                VertexPositionInputs posInputs = GetVertexPositionInputs(displacedOS);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);

                OUT.positionHCS = posInputs.positionCS;
                OUT.posOS = IN.positionOS.xyz;
                OUT.normalWS = normInputs.normalWS;
                OUT.viewDirWS = GetWorldSpaceNormalizeViewDir(posInputs.positionWS);
                OUT.noiseVal = n;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 p = IN.posOS * (_NoiseScale * 1.35) + float3(0.0, -_Time.y * 1.4, _Progress * 2.5);
                float n = fbm(p);

                // Dissolve cutout as _Progress approaches 1.0
                float dissolveMask = n - (_Progress * 1.15 - 0.12);
                clip(dissolveMask);

                // Comic Fresnel ink rim
                float ndotv = saturate(dot(normalize(IN.normalWS), normalize(IN.viewDirWS)));
                float fresnel = 1.0 - ndotv;

                // Heat cools down over _Progress
                float heat = saturate((n * 0.7 + ndotv * 0.5) - _Progress * 0.85);

                // Stepped comic-noir color bands
                half3 col = _SmokeColor.rgb;
                if (heat > 0.52)
                {
                    col = _CoreColor.rgb * 1.45;
                }
                else if (heat > 0.24)
                {
                    col = _MidColor.rgb * 1.25;
                }

                // Bold comic dark outline at silhouette edges
                if (fresnel > 0.68)
                {
                    col = _OutlineColor.rgb;
                }

                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
