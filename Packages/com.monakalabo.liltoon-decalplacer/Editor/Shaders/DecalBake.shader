// lilToonDecalPlacer - projection bake.
// Draws the mesh in UV space (vertex position = UV) and, for every texel, looks up where it sits on the real surface.
// The decal image is sampled from that surface position, so the result cancels the UV stretch.
Shader "Hidden/lilToonDecalPlacer/Bake"
{
    Properties
    {
        _DecalTex ("Decal", 2D) = "white" {}
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always Blend Off

        // Pass 0: the decal
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "UnityCG.cginc"

            Texture2D _DecalTex;
            SamplerState trilinear_clamp_sampler;

            float4x4 _LdpLocalToWorld;
            float4x4 _LdpNormalToWorld;
            float4   _LdpUVRect;     // xy: min, zw: size (in rotated UV space)
            float    _LdpAngle;      // lilToon decal angle (radians)
            float    _LdpUVChannel;
            float    _LdpFlipY;
            float4   _LdpCenter;
            float4   _LdpRight;
            float4   _LdpUp;
            float4   _LdpNormal;
            float4   _LdpSizeDepth;  // x: width, y: height, z: depth (half thickness), w: facing limit (cos)

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv0    : TEXCOORD0;
                float2 uv1    : TEXCOORD1;
                float2 uv2    : TEXCOORD2;
                float2 uv3    : TEXCOORD3;
            };

            struct v2f
            {
                float4 pos  : SV_POSITION;
                float3 wpos : TEXCOORD0;
                float3 wnrm : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                float2 uv = _LdpUVChannel < 0.5 ? v.uv0 : _LdpUVChannel < 1.5 ? v.uv1 : _LdpUVChannel < 2.5 ? v.uv2 : v.uv3;
                // Same rotation as lilToon's lilCalcDecalUV / lilRotateUV
                float si, co;
                sincos(_LdpAngle, si, co);
                float2 c = uv - 0.5;
                float2 q = float2(c.x * co - c.y * si, c.x * si + c.y * co) + 0.5;
                float2 p = (q - _LdpUVRect.xy) / _LdpUVRect.zw * 2.0 - 1.0;
                if(_LdpFlipY > 0.5) p.y = -p.y;
                o.pos  = float4(p, 0.5, 1.0);
                o.wpos = mul(_LdpLocalToWorld, float4(v.vertex.xyz, 1.0)).xyz;
                o.wnrm = mul((float3x3)_LdpNormalToWorld, v.normal);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 d  = i.wpos - _LdpCenter.xyz;
                float2 xy = float2(dot(d, _LdpRight.xyz) / _LdpSizeDepth.x, dot(d, _LdpUp.xyz) / _LdpSizeDepth.y) + 0.5;
                float  z  = dot(d, _LdpNormal.xyz);
                float  facing = dot(normalize(i.wnrm + 1e-8), _LdpNormal.xyz);
                if(any(xy < 0.0) || any(xy > 1.0) || abs(z) > _LdpSizeDepth.z || facing < _LdpSizeDepth.w) discard;
                return _DecalTex.Sample(trilinear_clamp_sampler, xy);
            }
            ENDCG
        }

        // Pass 1: coverage of the UV islands (where the mesh is), used to continue the decal past island edges
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragCoverage
            #pragma target 4.5
            #include "UnityCG.cginc"
            float4x4 _LdpLocalToWorld;
            float4x4 _LdpNormalToWorld;
            float4   _LdpUVRect;
            float    _LdpAngle;
            float    _LdpUVChannel;
            float    _LdpFlipY;
            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv0    : TEXCOORD0;
                float2 uv1    : TEXCOORD1;
                float2 uv2    : TEXCOORD2;
                float2 uv3    : TEXCOORD3;
            };
            float4 vert(appdata v) : SV_POSITION
            {
                float2 uv = _LdpUVChannel < 0.5 ? v.uv0 : _LdpUVChannel < 1.5 ? v.uv1 : _LdpUVChannel < 2.5 ? v.uv2 : v.uv3;
                float si, co;
                sincos(_LdpAngle, si, co);
                float2 c = uv - 0.5;
                float2 q = float2(c.x * co - c.y * si, c.x * si + c.y * co) + 0.5;
                float2 p = (q - _LdpUVRect.xy) / _LdpUVRect.zw * 2.0 - 1.0;
                if(_LdpFlipY > 0.5) p.y = -p.y;
                return float4(p, 0.5, 1.0);
            }
            float4 fragCoverage() : SV_Target { return 1.0; }
            ENDCG
        }
    }
}
