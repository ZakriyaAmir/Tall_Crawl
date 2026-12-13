// Glossy transparent iridescent soap bubble shader (view-relative catchlights + Fresnel rainbow rim).
Shader "TallCrawl/SoapBubble"
{
    Properties
    {
        _Color ("Bubble Tint", Color) = (0.68, 0.94, 1.0, 1.0)
        _RimAlpha ("Rim Opacity", Range(0, 1)) = 0.92
        _CoreAlpha ("Center Opacity", Range(0, 0.5)) = 0.08
        _Iridescence ("Iridescence", Range(0, 1.5)) = 0.92
        _Specular ("Glossy Shine", Range(0, 3)) = 1.85
        _HueShift ("Hue Shift", Float) = 0.0
        _Fade ("Fade", Range(0, 1)) = 1.0
    }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "IgnoreProjector"="True" "RenderType"="Transparent" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Back
        Lighting Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0
            #include "UnityCG.cginc"

            fixed4 _Color;
            half _RimAlpha, _CoreAlpha, _Iridescence, _Specular, _HueShift, _Fade;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 wnorm : TEXCOORD0;
                float3 wpos : TEXCOORD1;
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.wnorm = UnityObjectToWorldNormal(v.normal);
                o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float3 n = normalize(i.wnorm);
                float3 vd = normalize(_WorldSpaceCameraPos.xyz - i.wpos);

                half ndv = saturate(dot(n, vd));
                half rim = pow(max(1.0h - ndv, 0.0001h), 1.55h);

                // Thin-film rainbow soap shimmer
                half filmPhase = ndv * 5.6h + i.wpos.y * 2.2h + _Time.y * 1.45h + _HueShift;
                half3 rainbow = 0.52h + 0.48h * cos(filmPhase + half3(0.0h, 2.094h, 4.188h));
                half3 soapCol = lerp(_Color.rgb, rainbow, saturate(_Iridescence * (0.38h + 0.62h * rim)));

                // View-aligned glossy specular catchlights (always upper-left key gloss + lower-right rim glint)
                float3 worldUp = float3(0.0f, 1.0f, 0.0f);
                float3 camRight = cross(worldUp, vd);
                float crLen = dot(camRight, camRight);
                camRight = crLen > 0.0001f ? camRight * rsqrt(crLen) : float3(1.0f, 0.0f, 0.0f);
                float3 camUp = normalize(cross(vd, camRight));

                float3 h1 = normalize(vd - camRight * 0.42f + camUp * 0.56f);
                float3 h2 = normalize(vd + camRight * 0.44f - camUp * 0.48f);
                half ndh1 = saturate(dot(n, h1));
                half ndh2 = saturate(dot(n, h2));

                half specMain = pow(max(ndh1, 0.0001h), 42.0h) * 1.10h + smoothstep(0.945h, 0.972h, ndh1) * 1.15h;
                half specSub = smoothstep(0.955h, 0.982h, ndh2) * 0.55h;
                half shine = (specMain + specSub) * _Specular;

                half3 finalCol = soapCol * (0.95h + 0.52h * rim) + shine;
                half alpha = saturate(lerp(_CoreAlpha, _RimAlpha, rim) + shine * 0.72h) * _Fade;
                return fixed4(finalCol, alpha);
            }
            ENDCG
        }
    }
    Fallback Off
}
