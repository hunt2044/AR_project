// Built-in Render Pipeline. (URP/HDRP can viet lai theo HLSL cua pipeline do.)
// R = ID quốc gia, G = ID châu lục (regions.json), B = đảo nhỏ cần viền mảnh.
// Ranh giới Âu–Á trong kênh G dựa trên Alexandr Trubetskoy: https://sashamaps.net/resources/europe-asia-boundary/
Shader "ARGlobe/Choropleth"
{
    Properties
    {
        _BaseTex ("Base (gray + region borders)", 2D) = "white" {}
        _IdTex ("ID map (R = country, G = continent, B = small island)", 2D) = "black" {}
        _Palette ("Palette 256x1", 2D) = "black" {}
        _BorderColor ("Country border color", Color) = (1,1,1,1)
        _BorderWidth ("Country border width (texels)", Float) = 1.5
        _Highlight ("Highlight country id (-1 = none)", Float) = -1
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
            float4 _IdTex_TexelSize;   // Unity tu dien (x = 1/width, y = 1/height)
            fixed4 _BorderColor;
            float _BorderWidth;
            float _Highlight;
            float _ContinentsOn;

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

            float IdAt (float2 uv)
            {
                return floor(tex2D(_IdTex, uv).r * 255.0 + 0.5);
            }

            // Use luminance to preserve the hues of the map and its legend.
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
                fixed3 col = tex2D(_BaseTex, i.uv).rgb;
                float3 ids = tex2D(_IdTex, i.uv).rgb;
                bool continents = _ContinentsOn > 0.5;
                float id = floor((continents ? ids.g : ids.r) * 255.0 + 0.5);
                fixed4 pal = tex2D(_Palette, float2((id + 0.5) / 256.0, 0.5));

                if (id > 0.5 && pal.a > 0.5)
                {
                    col = pal.rgb;
                    if (continents) return fixed4(shadeGlobe(col, i.worldNormal), 1);

                    // vien quoc gia: pixel ben canh co ID khac -> la bien
                    float borderWidth = ids.b > 0.5 ? min(_BorderWidth, 0.5) : _BorderWidth;
                    float2 d = _IdTex_TexelSize.xy * borderWidth;
                    float edge = 0.0;
                    edge = max(edge, abs(IdAt(i.uv + float2( d.x, 0.0)) - id) > 0.5 ? 1.0 : 0.0);
                    edge = max(edge, abs(IdAt(i.uv + float2(-d.x, 0.0)) - id) > 0.5 ? 1.0 : 0.0);
                    edge = max(edge, abs(IdAt(i.uv + float2(0.0,  d.y)) - id) > 0.5 ? 1.0 : 0.0);
                    edge = max(edge, abs(IdAt(i.uv + float2(0.0, -d.y)) - id) > 0.5 ? 1.0 : 0.0);
                    col = lerp(col, _BorderColor.rgb, edge * 0.85);

                    // nuoc dang duoc chon sang len
                    float hl = 1.0 - saturate(abs(id - _Highlight));
                    col = lerp(col, fixed3(1, 1, 1), hl * 0.45);
                }

                return fixed4(shadeGlobe(col, i.worldNormal), 1);
            }
            ENDCG
        }
        // Cast the opaque globe mesh into Unity's directional shadow map.
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
