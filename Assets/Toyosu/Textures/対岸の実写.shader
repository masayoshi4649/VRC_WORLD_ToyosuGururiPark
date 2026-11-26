Shader "Toyosu/PhotographicHorizon"
{
    Properties
    {
        _MainTex ("方位別の実写", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "Queue"="Transparent-50" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "../Shaders/園路から見る遠景.cginc"
            sampler2D _MainTex;
            struct Varying
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            /*
             * 実写帯の各頂点を画面に投影する。
             * 引数はモデル座標とテクスチャ座標（appdata_base）。
             * 返り値は投影座標とテクスチャ座標（Varying）。
             */
            Varying vert(appdata_base input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varying output;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.position = UnityObjectToClipPos(input.vertex);
                output.uv = input.texcoord;
                return output;
            }
            // ----------------------------------------
            /*
             * 対岸の光と建物を実写の色で描く。
             * 引数は補間済みのテクスチャ座標を持つ Varying。
             * 返り値は背景との合成に使う RGBA 色（fixed4）。
             */
            fixed4 frag(Varying input) : SV_Target
            {
                fixed4 color = tex2D(_MainTex, input.uv);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                color.a *= ToyosuHorizonWeight(_WorldSpaceCameraPos.xz);
                clip(color.a - 0.004);
                return color;
            }
            ENDCG
        }
    }
}


