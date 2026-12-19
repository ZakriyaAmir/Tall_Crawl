Shader "TallCrawl/QuestStandardFade"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo (RGB)", 2D) = "white" {}
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Float) = 1.0
        _Glossiness ("Smoothness", Range(0,1)) = 0.0
        _Metallic ("Metallic", Range(0,1)) = 0.0
        _EmissionColor ("Emission Color", Color) = (0,0,0,1)
        _EmissionMap ("Emission Map", 2D) = "white" {}
        _UseEmission ("Use Emission", Float) = 0.0
        _Cutoff ("Alpha Cutoff", Range(0,1)) = 0.5
        _UseCutoff ("Use Cutoff", Float) = 0.0
    }
    SubShader
    {
        Tags { "Queue"="Transparent-10" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 200
        Cull Back
        ZWrite On
        Blend SrcAlpha OneMinusSrcAlpha

        CGPROGRAM
        #pragma surface surf Standard keepalpha noforwardadd
        #pragma target 3.0

        sampler2D _MainTex;
        sampler2D _BumpMap;
        sampler2D _EmissionMap;
        half _BumpScale;
        half _Glossiness;
        half _Metallic;
        fixed4 _Color;
        fixed4 _EmissionColor;
        half _UseEmission;
        half _Cutoff;
        half _UseCutoff;

        // Global world-space Y fade bounds updated by QuestTreeFade
        float _QuestFadeBotZeroY;
        float _QuestFadeBotFullY;
        float _QuestFadeTopFullY;
        float _QuestFadeTopZeroY;

        struct Input
        {
            float2 uv_MainTex;
            float2 uv_BumpMap;
            float3 worldPos;
        };

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            float fadeBot = smoothstep(_QuestFadeBotZeroY, _QuestFadeBotFullY, IN.worldPos.y);
            float fadeTop = 1.0 - smoothstep(_QuestFadeTopFullY, _QuestFadeTopZeroY, IN.worldPos.y);
            float fade = saturate(fadeBot * fadeTop);
            clip(fade - 0.005);

            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            if (_UseCutoff > 0.5)
                clip(c.a - _Cutoff);

            o.Albedo = c.rgb;
            o.Normal = UnpackScaleNormal(tex2D(_BumpMap, IN.uv_BumpMap), _BumpScale);
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            o.Emission = (_UseEmission > 0.5) ? (tex2D(_EmissionMap, IN.uv_MainTex).rgb * _EmissionColor.rgb) : 0;
            o.Alpha = (_UseCutoff > 0.5) ? fade : (c.a * fade);
        }
        ENDCG
    }
    Fallback Off
}
