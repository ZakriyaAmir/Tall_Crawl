Shader "TallCrawl/QuestPreBakedFade"
{
    Properties
    {
        _Color ("Main Color", Color) = (0.75,0.75,0.75,1)
        _Brightness ("Overall Brightness", Range(0.2, 1.5)) = 0.75
        _MainTex ("Base (RGB)", 2D) = "white" {}
        _ShadowDull ("Shadow Dullness", Range(0, 1)) = 0.55
        _EmissionColor ("Emission Color", Color) = (0,0,0,0)
        _OutlineColor ("Outline / Stroke Color", Color) = (0.12, 0.08, 0.10, 1.0)
        _OutlineWidth ("Outline Width", Range(0.0, 5.0)) = 1.4
        _EdgeThreshold ("Edge Stroke / Inner Contour", Range(0.0, 0.5)) = 0.22
        _CelIntensity ("Cel Shading Intensity", Range(0.0, 1.0)) = 0.30
        _GlassySheen ("2D Glassy Highlight", Range(0.0, 1.0)) = 0.0
        _Glitter ("Glitter Grains", Range(0.0, 1.0)) = 0.0
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent-5" "IgnoreProjector"="True" }
        LOD 150

        // Pass 1: Inverted-hull outline (ZWrite Off + quadratic fade so outlines dissolve cleanly without bleeding through body)
        Pass
        {
            Name "OUTLINE"
            Tags { "LightMode"="Always" }
            Cull Front
            ZWrite Off
            ZTest LEqual
            Offset 1, 1
            ColorMask RGBA
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float worldY : TEXCOORD0;
            };

            float _OutlineWidth;
            fixed4 _OutlineColor;
            float _QuestFadeBotZeroY;
            float _QuestFadeBotFullY;
            float _QuestFadeTopFullY;
            float _QuestFadeTopZeroY;

            v2f vert (appdata v)
            {
                v2f o;
                if (_OutlineWidth <= 0.01)
                {
                    o.pos = float4(0, 0, 0, 0);
                    o.worldY = 0;
                    return o;
                }

                o.worldY = mul(unity_ObjectToWorld, v.vertex).y;
                o.pos = UnityObjectToClipPos(v.vertex);

                float3 viewNormal = COMPUTE_VIEW_NORMAL;
                float2 normProj = TransformViewToProjection(viewNormal.xy);

                float len = length(normProj);
                if (len > 0.0001)
                    normProj /= len;

                normProj.x *= (_ScreenParams.y / max(1.0, _ScreenParams.x));
                o.pos.xy += normProj * (_OutlineWidth * 0.0035 * o.pos.w);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float fadeBot = smoothstep(_QuestFadeBotZeroY, _QuestFadeBotFullY, i.worldY);
                float fadeTop = 1.0 - smoothstep(_QuestFadeTopFullY, _QuestFadeTopZeroY, i.worldY);
                float fade = saturate(fadeBot * fadeTop);
                if (fade < 0.01) discard;
                return fixed4(_OutlineColor.rgb, fade * fade);
            }
            ENDCG
        }

        // Pass 2: Exact AnimeCel shading with smooth per-pixel world-space Y cross-fade
        ZWrite On
        Blend SrcAlpha OneMinusSrcAlpha

        CGPROGRAM
        #pragma surface surf AnimeCel vertex:vertSurf keepalpha noforwardadd
        #pragma target 3.0

        sampler2D _MainTex;
        fixed4 _Color;
        half _Brightness;
        half _ShadowDull;
        fixed4 _EmissionColor;
        fixed4 _OutlineColor;
        half _EdgeThreshold;
        half _CelIntensity;
        half _GlassySheen;
        half _Glitter;
        float _QuestFadeBotZeroY;
        float _QuestFadeBotFullY;
        float _QuestFadeTopFullY;
        float _QuestFadeTopZeroY;

        struct Input
        {
            float2 uv_MainTex;
            float3 viewDir;
            float3 localPos;
            float3 worldPos;
        };

        void vertSurf (inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.localPos = v.vertex.xyz;
        }

        half hash31(half3 p)
        {
            p = frac(p * half3(443.897, 441.423, 437.195));
            p += dot(p, p.yzx + 19.19);
            return frac((p.x + p.y) * p.z);
        }

        half4 LightingAnimeCel (SurfaceOutput s, half3 lightDir, half3 viewDir, half atten)
        {
            half wrap = dot(s.Normal, lightDir) * 0.5 + 0.5;
            half celBand = (_CelIntensity > 0.001) ? (smoothstep(0.24, 0.46, wrap) * _CelIntensity + (1.0 - _CelIntensity)) : 1.0;
            half shadowFactor = (_ShadowDull < 0.999) ? lerp(_ShadowDull, 1.0, atten) : 1.0;

            half3 spec = 0;
            if (_GlassySheen > 0.01)
            {
                half3 h = normalize(lightDir + viewDir);
                half ndh = saturate(dot(s.Normal, h));
                half ndv = saturate(dot(s.Normal, viewDir));
                half glint = smoothstep(0.84, 0.88, ndh) * 0.85 + smoothstep(0.62, 0.68, ndh) * 0.22;
                half rim = smoothstep(0.55, 0.72, 1.0 - ndv) * 0.30;
                spec = (glint + rim) * _GlassySheen;
            }

            half4 c;
            c.rgb = s.Albedo * (celBand * shadowFactor) + s.Emission + spec;
            c.a = s.Alpha;
            return c;
        }

        void surf (Input IN, inout SurfaceOutput o)
        {
            float fadeBot = smoothstep(_QuestFadeBotZeroY, _QuestFadeBotFullY, IN.worldPos.y);
            float fadeTop = 1.0 - smoothstep(_QuestFadeTopFullY, _QuestFadeTopZeroY, IN.worldPos.y);
            float fade = saturate(fadeBot * fadeTop);
            clip(fade - 0.005);

            fixed4 tex = tex2D(_MainTex, IN.uv_MainTex);
            half3 baseCol = tex.rgb * _Color.rgb * _Brightness;

            if (_EdgeThreshold > 0.01)
            {
                half NdotV = saturate(dot(o.Normal, normalize(IN.viewDir)));
                half edgeFactor = smoothstep(_EdgeThreshold, _EdgeThreshold + 0.08, NdotV);
                o.Albedo = lerp(_OutlineColor.rgb, baseCol, edgeFactor);
            }
            else
            {
                o.Albedo = baseCol;
            }

            o.Emission = _EmissionColor.rgb;
            if (_Glitter > 0.01)
            {
                half3 cell = floor(IN.localPos * 46.0);
                half rnd = hash31(cell);
                half shimmer = saturate(dot(normalize(o.Normal), normalize(IN.viewDir)) * 0.5 + 0.5);
                half sparkle = step(0.915, rnd) * (0.45 + 0.55 * shimmer);
                o.Emission += half3(0.95, 0.98, 1.0) * (sparkle * _Glitter);
            }
            o.Alpha = tex.a * _Color.a * fade;
        }
        ENDCG
    }
    Fallback Off
}
