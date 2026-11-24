Shader "豊洲/園内の測量色"
{
    Properties
    {
        _MainTex ("園路の測量色", 2D) = "white" {}
        _GrassMask ("測量した芝地の境界", 2D) = "black" {}
        _GrassDetail ("現地の芝の写真", 2D) = "white" {}
        _Glow ("自発光の強さ", Float) = 0.035
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Cull Off

        CGPROGRAM
        #pragma surface surf Standard vertex:vert
        #pragma target 3.0

        sampler2D _MainTex, _GrassMask, _GrassDetail;
        half _Glow;

        struct Input
        {
            float2 uv_MainTex;
            float3 worldPos;
            float4 tint : COLOR;
        };

        /*
         * 測量面の色または葉・石材の色を画素側へ渡します。
         * 引数は描画頂点（appdata_full）と画素入力（Input）です。
         * 返り値はありません。
         */
        void vert(inout appdata_full vertex, out Input result)
        {
            UNITY_INITIALIZE_OUTPUT(Input, result);
            result.tint = vertex.color;
            #ifndef UNITY_COLORSPACE_GAMMA
            result.tint.rgb = GammaToLinearSpace(result.tint.rgb);
            #endif
        }

        // ----------------------------------------

        /*
         * 点群の色情報を園路へ投影し、灯具の乳白カバーに発光を加えます。
         * 引数は画素入力（Input）と標準照明への出力（SurfaceOutputStandard）です。
         * 返り値はありません。
         */
        void surf(Input source, inout SurfaceOutputStandard result)
        {
            fixed3 surfaceColor = tex2D(_MainTex, source.uv_MainTex).rgb * source.tint.rgb;
            half mask = tex2D(_GrassMask, source.uv_MainTex).r;
            fixed3 grass = tex2D(_GrassDetail, source.worldPos.xz / float2(1.97, 1.49)).rgb;
            half shade = clamp(dot(surfaceColor, half3(.28, .59, .13)) * 5.0 + .35, .38, 1.16);
            surfaceColor = lerp(surfaceColor, grass * shade, mask * .85);
            result.Albedo = surfaceColor;
            result.Emission = surfaceColor * _Glow;
            result.Smoothness = 0.18;
            result.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}

