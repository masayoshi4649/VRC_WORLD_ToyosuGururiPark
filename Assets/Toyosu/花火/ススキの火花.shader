Shader "豊洲/ススキの火花"
{
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Cull Off ZWrite Off Blend SrcAlpha One
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            struct particle { float4 position:POSITION; fixed4 color:COLOR; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct interpolant { float4 position:SV_POSITION; fixed4 color:COLOR; float2 uv:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            /*
             * 筋と尾に共通する実粒子の強さと色を、両眼の各投影へ渡します。
             * 引数は粒子頂点（particle）。返り値は投影位置と補間属性（interpolant）です。
             */
            interpolant vert(particle p)
            {
                interpolant o;UNITY_SETUP_INSTANCE_ID(p);UNITY_INITIALIZE_OUTPUT(interpolant,o);UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.position=UnityObjectToClipPos(p.position);o.color=p.color;o.uv=p.uv;return o;
            }
            // ----------------------------------------
            /*
             * 金色の縁と淡い白金色の芯を加算し、長い筋と細い落下粒子を夜空へ写します。
             * 引数は描画地点（interpolant）。返り値は光の色と強さ（half4）です。
             */
            half4 frag(interpolant i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half width=saturate(1.-abs(i.uv.y*2.-1.));
                half envelope=saturate(1.-pow(abs(i.uv.x*2.-1.),5.));
                half core=width*width;
                half3 gold=i.color.rgb*half3(2.05,2.10,1.95)+half3(.55,.42,.18)*core;
                return half4(gold,i.color.a*sqrt(width)*envelope);
            }
            ENDCG
        }
    }
}
