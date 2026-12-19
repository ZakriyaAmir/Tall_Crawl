Shader "Hidden/TallCrawl/QuestViewFade"
{
    Properties
    {
        _FreezeAmount ("Freeze Amount", Range(0, 1)) = 0
        _HurtAmount ("Hurt Amount", Range(0, 1)) = 0
        _HealAmount ("Heal Amount", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Overlay" "RenderType"="Transparent" "IgnoreProjector"="True" }
        ZTest Always
        ZWrite Off
        Cull Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float _FreezeAmount;
            float _HurtAmount;
            float _HealAmount;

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

            fixed4 frag(v2f i) : SV_Target
            {
                float2 centered = i.uv * 2.0 - 1.0;
                float r = length(centered);
                float vignette = smoothstep(0.38, 1.15, r);

                float freezeA = saturate(vignette * _FreezeAmount * 0.65);
                float hurtA = saturate(vignette * _HurtAmount * 0.75);
                float healA = saturate(vignette * _HealAmount * 0.70);

                fixed3 freezeCol = fixed3(0.52, 0.84, 1.0);
                fixed3 hurtCol = fixed3(0.95, 0.10, 0.10);
                fixed3 healCol = fixed3(0.20, 0.92, 0.35);

                float outA = max(freezeA, max(hurtA, healA));
                if (outA < 0.002) discard;

                fixed3 outCol = (freezeCol * freezeA + hurtCol * hurtA + healCol * healA) / max(0.0001, freezeA + hurtA + healA);
                return fixed4(outCol, outA);
            }
            ENDCG
        }
    }
    Fallback Off
}
