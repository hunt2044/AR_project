Shader "ARGlobe/GlobeShadow"
{
    Properties
    {
        _Opacity ("Opacity", Range(0,1)) = 0.6
    }
    SubShader
    {
        // Include the marker in the camera depth texture for screen-space shadows.
        // The forward pass only darkens the camera feed where the shadow map is occluded.
        Tags { "Queue"="Geometry+10" "RenderType"="Opaque" "IgnoreProjector"="True" }
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            ZWrite Off
            ZTest LEqual
            Cull Back

            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fwdbase nolightmap nodirlightmap nodynlightmap novertexlight
            #include "UnityCG.cginc"
            #include "AutoLight.cginc"

            half _Opacity;
            struct v2f
            {
                float4 pos : SV_POSITION;
                SHADOW_COORDS(0)
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                TRANSFER_SHADOW(o)
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                half visibility = SHADOW_ATTENUATION(i);
                return half4(0, 0, 0, _Opacity * (1.0h - visibility));
            }
            ENDCG
        }
        // Unity reuses this pass for camera depth. The receiver's Cast Shadows is Off.
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
