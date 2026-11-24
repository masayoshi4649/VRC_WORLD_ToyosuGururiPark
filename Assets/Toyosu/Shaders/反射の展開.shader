Shader "Hidden/Toyosu/ReflectionPanorama"
{
    Properties
    {
        _SceneCube ("湾岸の色", Cube) = "" {}
        _RangeCube ("湾岸までの距離", Cube) = "" {}
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            samplerCUBE _SceneCube, _RangeCube;
            /*
             * 水平線側に解像度を割り当て、キューブの６面を継ぎ目のない全方位画像に展開する。
             * 引数は画像平面の座標（v2f_img）。返り値（float4）はｓＲＧＢ３色と線形の対数距離。
             */
            float4 frag(v2f_img i) : SV_Target
            {
                float angle = i.uv.x * 2.0 * UNITY_PI;
                float v = i.uv.y * 2 - 1;
                float y = sign(v) * (pow(5, abs(v)) - 1) * .25;
                float horizon = sqrt(saturate(1 - y * y));
                float3 dir = float3(sin(angle) * horizon, y, cos(angle) * horizon);
                float3 color = texCUBE(_SceneCube, dir).rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                color = LinearToGammaSpace(color);
                #endif
                return float4(color, texCUBE(_RangeCube, dir).r);
            }
            ENDCG
        }
    }
}
