Shader "ARGlobe/Choropleth"
{
    Properties
    {
        _BaseTex ("Base (gray + region borders)", 2D) = "white" {}
        _IdTex ("ID map (R = country, G = continent, B = small island)", 2D) = "black" {}
        _Palette ("Palette 256x1", 2D) = "black" {}
        _OceanColor ("Ocean color", Color) = (0.50,0.80,0.94,1)
        _BorderColor ("Border color", Color) = (1,1,1,1)
        _BorderWidth ("Border width (screen pixels)", Range(0,3)) = 1.5
        _Highlight ("Highlight map id (-1 = none)", Float) = -1
        _ContinentsOn ("Draw continents (0/1)", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "UnityLightingCommon.cginc"

            sampler2D _BaseTex;
            sampler2D _IdTex;
            sampler2D _Palette;
            fixed4 _OceanColor;
            fixed4 _BorderColor;
            float _BorderWidth;
            float _Highlight;
            float _ContinentsOn;
            float4 _ContinentClip; // two country IDs, allowed continent ID (negative disables clipping)

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 worldNormal : TEXCOORD1;
            };

            v2f vert (appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            float mapId(float2 ids)
            {
                return floor(lerp(ids.r, ids.g, _ContinentsOn) * 255.0 + 0.5);
            }

            half differentId(float2 uv, float id)
            {
                float2 ids = tex2D(_IdTex, float2(frac(uv.x), uv.y)).rg;
                return step(0.5, abs(mapId(ids) - id));
            }

            half borderCoverage(float2 uv, float id)
            {
                float2 dx = ddx(uv) * _BorderWidth;
                float2 dy = ddy(uv) * _BorderWidth;
                const float2 offsets[4] = {
                    float2(0.125, 0.5), float2(-0.5, 0.125),
                    float2(0.375, -0.625), float2(0.625, 0.375)
                };
                half edges = 0;
                [unroll]
                for (int n = 0; n < 4; n++)
                {
                    float2 d = dx * offsets[n].x + dy * offsets[n].y;
                    edges += differentId(uv + d, id) + differentId(uv - d, id);
                }
                return saturate(edges * 0.25h);
            }

            half3 shadeGlobe(half3 color, half3 normal)
            {
                half facing = dot(normalize(normal), _WorldSpaceLightPos0.xyz);
                half diffuse = saturate(0.35h + 0.65h * facing);
                half power = saturate(dot(_LightColor0.rgb, half3(0.2126, 0.7152, 0.0722)));
                half brightness = lerp(0.64h, 1.09h, diffuse);
                #ifdef UNITY_COLORSPACE_GAMMA
                    brightness = sqrt(brightness);
                #endif
                return saturate(color * lerp(1.0h, brightness, power));
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float3 ids = tex2D(_IdTex, i.uv).rgb;
                float id = mapId(ids.rg);
                fixed4 pal = tex2D(_Palette, float2((id + 0.5) / 256.0, 0.5));
                // Keep the country ID for borders and the base texture outside Asia.
                if (_ContinentClip.z > 0 && (id == _ContinentClip.x || id == _ContinentClip.y)
                    && floor(ids.g * 255.0 + 0.5) != _ContinentClip.z)
                    pal.a = 0;
                fixed3 land = pal.a > 0.5 ? pal.rgb : tex2D(_BaseTex, i.uv).rgb;
                fixed3 col = id == 0 ? _OceanColor.rgb : land;

                half edge = borderCoverage(i.uv, id);
                half strength = ids.b > 0.5 ? 0.22h : 0.85h;
                col = lerp(col, _BorderColor.rgb, edge * strength);

                if (pal.a > 0.5 && id == _Highlight)
                    col = lerp(col, fixed3(1, 1, 1), 0.45h);

                return fixed4(shadeGlobe(col, i.worldNormal), 1);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
