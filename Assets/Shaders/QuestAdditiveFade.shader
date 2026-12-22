Shader "TallCrawl/QuestAdditiveFade"
{
    Properties
    {
        _TintColor ("Tint Color", Color) = (0.5,0.5,0.5,0.5)
        _MainTex ("Particle Texture", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" }
        Blend SrcAlpha One
        ColorMask RGB
        Cull Off Lighting Off ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _TintColor;

            float _QuestFadeBotZeroY;
            float _QuestFadeBotFullY;
            float _QuestFadeTopFullY;
            float _QuestFadeTopZeroY;

            struct appdata { float4 vertex : POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; fixed4 color : COLOR; float2 uv : TEXCOORD0; float worldY : TEXCOORD1; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldY = mul(unity_ObjectToWorld, v.vertex).y;
                o.color = v.color;
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float fadeBot = smoothstep(_QuestFadeBotZeroY, _QuestFadeBotFullY, i.worldY);
                float fadeTop = 1.0 - smoothstep(_QuestFadeTopFullY, _QuestFadeTopZeroY, i.worldY);
                float fade = saturate(fadeBot * fadeTop);
                if (fade < 0.005) discard;

                fixed4 col = 2.0f * i.color * _TintColor * tex2D(_MainTex, i.uv);
                col.a = saturate(col.a) * fade;
                return col;
            }
            ENDCG
        }
    }
    Fallback Off
}
