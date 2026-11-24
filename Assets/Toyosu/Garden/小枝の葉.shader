Shader "豊洲/小枝の葉"
{
    Properties
    {
        _MainTex ("葉と枝の輪郭", 2D) = "white" {}
        _Cutoff ("葉の輪郭のしきい値", Range(0,1)) = 0.32
    }
    SubShader
    {
        Tags { "RenderType"="TransparentCutout" "Queue"="AlphaTest" }
        Cull Off
        CGPROGRAM
        #pragma surface surf Lambert alphatest:_Cutoff addshadow
        #pragma target 3.0
        sampler2D _MainTex;
        struct Input
        {
            float2 uv_MainTex;
            float4 color : COLOR;
            float facing : VFACE;
        };

        /*
         * 写真に合わせた葉の色と透過輪郭を描き、葉裏にも園灯の光を回します。
         * 引数は画素入力（Input）、拡散照明出力（SurfaceOutput）です。
         * 返り値はありません。
         */
        void surf(Input data, inout SurfaceOutput result)
        {
            fixed4 texel = tex2D(_MainTex, data.uv_MainTex);
            result.Albedo = texel.rgb * data.color.rgb;
            result.Normal = float3(0, 0, data.facing >= 0 ? 1 : -1);
            result.Emission = result.Albedo * 0.11;
            result.Alpha = texel.a;
        }
        ENDCG
    }
    FallBack "Transparent/Cutout/VertexLit"
}
