Shader "TallCrawl/QuestSkyDome"
{
    Properties
    {
        _Top ("Top", Color) = (0.45, 0.72, 0.95, 1)
        _Horizon ("Horizon", Color) = (0.96, 0.86, 0.72, 1)
        _Ground ("Ground", Color) = (0.55, 0.72, 0.48, 1)
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Opaque" }
        Cull Off
        ZWrite Off
        ZTest LEqual

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Top;
            fixed4 _Horizon;
            fixed4 _Ground;

            struct appdata { float4 vertex : POSITION; };
            struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = normalize(mul(unity_ObjectToWorld, v.vertex).xyz - _WorldSpaceCameraPos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float h = saturate(i.dir.y * 0.5 + 0.5);
                fixed3 sky = lerp(_Ground.rgb, _Horizon.rgb, smoothstep(0.15, 0.48, h));
                sky = lerp(sky, _Top.rgb, smoothstep(0.45, 0.9, h));
                return fixed4(sky, 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
