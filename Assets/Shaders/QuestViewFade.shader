Shader "Hidden/TallCrawl/QuestViewFade"
{
    SubShader
    {
        Tags { "Queue"="Overlay" }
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

            struct v2f { float4 pos : SV_POSITION; };

            v2f vert(uint id : SV_VertexID)
            {
                float2 uv = float2((id << 1) & 2, id & 2);
                v2f o;
                o.pos = float4(uv * 2.0 - 1.0, 0.0, 1.0);
                #if UNITY_UV_STARTS_AT_TOP
                o.pos.y = -o.pos.y;
                #endif
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float y = i.pos.y / _ScreenParams.y;
                float top = smoothstep(0.70, 0.96, y);
                float bottom = smoothstep(0.30, 0.04, y);
                float a = saturate(max(top, bottom));
                return fixed4(0.58, 0.78, 0.94, a * 0.94);
            }
            ENDCG
        }
    }
    Fallback Off
}
