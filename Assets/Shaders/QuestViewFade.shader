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
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 clipPos : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.clipPos = o.pos;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // Per-eye NDC coordinates [-1, +1] map directly to each Quest eye's viewport edges.
                // Outer ring starts at r=0.28 and peaks at r=0.88 so it sits clearly inside the visible VR lens.
                float2 ndc = i.clipPos.xy / max(0.0001, i.clipPos.w);
                float r = length(ndc);
                float vignette = smoothstep(0.28, 0.88, r);

                float freezeA = saturate(vignette * _FreezeAmount * 0.72);
                float hurtA = saturate((vignette * 0.85 + 0.14) * _HurtAmount);
                float healA = saturate((vignette * 0.80 + 0.10) * _HealAmount);

                fixed3 freezeCol = fixed3(0.48, 0.84, 1.0);
                fixed3 hurtCol = fixed3(0.95, 0.08, 0.08);
                fixed3 healCol = fixed3(0.15, 0.92, 0.32);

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
