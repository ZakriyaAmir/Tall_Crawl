Shader "TallCrawl/QuestHeightFog"
{
    Properties
    {
        _Color ("Fog", Color) = (0.62, 0.8, 0.95, 1)
        _FadeUp ("Fade Up", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="Transparent+50" "RenderType"="Transparent" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Color;
            float _FadeUp;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
            };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float alpha : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                float a = v.color.a;
                o.alpha = _FadeUp > 0.5 ? a : (1.0 - a);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                return fixed4(_Color.rgb, saturate(i.alpha));
            }
            ENDCG
        }
    }
    Fallback Off
}
