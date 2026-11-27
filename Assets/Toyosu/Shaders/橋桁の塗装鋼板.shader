Shader "Toyosu/PaintedBridgeSteel"
{
    Properties
    {
        _Color ("塗装色", Color) = (.52,.54,.56,1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            fixed4 _Color;
            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 normal : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            /*
             * 鋼板の面の向きと、園灯からの距離を求める座標を渡します。
             * 引数は頂点（appdata_base）、返り値は投影した頂点（Varyings）です。
             */
            Varyings vert(appdata_base vertex)
            {
                UNITY_SETUP_INSTANCE_ID(vertex);
                Varyings o;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.clip = UnityObjectToClipPos(vertex.vertex);
                o.world = mul(unity_ObjectToWorld, vertex.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(vertex.normal);
                return o;
            }

            // ----------------------------------------
            /*
             * 水際側の反射光と園灯の明暗で、下面、垂直板、下フランジの識別を保ちます。
             * 引数は補間した頂点（Varyings）、返り値は塗装の画素色（half4）です。
             */
            half4 frag(Varyings i) : SV_Target
            {
                float2 p = i.world.xz - float2(-9.35,13.55);
                float s = dot(p,float2(.76999,.638));
                float d = dot(p,float2(.638,-.76999));
                float bank = s < 1100 ? 0.55 : 22.1;
                float longitudinal = frac(s / 26 + .5) * 26 - 13;
                float3 toLamp = float3(-longitudinal*.76999 + (.638*(bank+9-d)),5-i.world.y,
                                        -longitudinal*.638 - (.76999*(bank+9-d)));
                half3 n = normalize(i.normal);
                half pool = saturate(.34 + dot(n,normalize(toLamp))*.66) / (1+dot(toLamp,toLamp)*.011);
                half sky = .405 + .13*n.y + .105*dot(n.xz,float2(-.7,.72));
                // 塗装継目の細い陰と照明の反射。目線の移動で側板の光沢だけがわずかに移ります。
                float3 view = normalize(_WorldSpaceCameraPos.xyz-i.world);
                half sheen = pow(saturate(dot(n,normalize(view+normalize(toLamp)))),18.0) * pool;
                half variation = .96+.028*sin(d*.85+s*.031)+.012*sin(d*4.1);
                return half4(_Color.rgb*variation*(sky*half3(.87,.94,1.04)+pool*half3(1.13,1.04,.90))
                    + sheen*half3(.12,.115,.10),1);
            }
            ENDCG
        }
    }
}
