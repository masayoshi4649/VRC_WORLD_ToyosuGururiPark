Shader "豊洲/園灯の光芒"
{
    Properties { _Promenade ("護岸の園灯", Range(0,1)) = 0 }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            ZWrite Off
            Cull Off
            Blend One One

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            half _Promenade;

            struct Geometry
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Pixel
            {
                float4 position : SV_POSITION;
                float2 delta : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            /*
             * 左右の目から同一位置に見えるよう、灯の中心を各視点に投影します。
             * 引数は各灯の短冊の頂点（Geometry）、返り値は画素入力（Pixel）です。
             */
            Pixel vert(Geometry vertex)
            {
                Pixel result;
                UNITY_SETUP_INSTANCE_ID(vertex);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(result);
                result.delta = vertex.uv * 2 - 1;
                float3 center = vertex.vertex.xyz - float3(result.delta * 0.88, 0);
                float3 view = UnityObjectToViewPos(center);
                // 遠方でも発光面の縁がサブピクセルになってちらつかないよう、歩道灯の光芒だけを広げます。
                float radius = .88 + _Promenade * min(1.15, max(0,-view.z) * .006);
                view.xy += result.delta * radius;
                result.position = mul(UNITY_MATRIX_P, float4(view, 1));
                return result;
            }

            // ----------------------------------------

            /*
             * 夜景写真の白色灯の縁から、弱い黄白色の光芒を減衰させます。
             * 引数は画素入力（Pixel）、返り値は加算色（half4）です。
             */
            half4 frag(Pixel pixel) : SV_Target
            {
                float squaredRadius = dot(pixel.delta, pixel.delta);
                float haze = exp2(-8 * squaredRadius) * saturate(1 - squaredRadius);
                float3 tint = lerp(float3(1.0,.88,.63),float3(1.0,.96,.85),_Promenade);
                return half4(tint * haze * (.095 + _Promenade * .052), 0);
            }
            ENDCG
        }
    }
}
