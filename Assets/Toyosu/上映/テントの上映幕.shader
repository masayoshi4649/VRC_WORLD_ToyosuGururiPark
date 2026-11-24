Shader "豊洲/テントの上映幕"
{
    Properties
    {
        _MainTex ("動画入力", 2D) = "black" {}
        _Mode ("再生中", Float) = 0
        _VideoAspect ("動画の縦横比・自動は0", Float) = 0
        _ScreenAspect ("幕の縦横比", Float) = 1.77778
        _FlipY ("上下反転", Float) = 1
        _VideoIsGamma ("ガンマ入力", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+1" }
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _MainTex_ST, _MainTex_TexelSize;
            float _Mode, _ScreenAspect, _VideoAspect, _FlipY, _VideoIsGamma;
            struct Input { float4 p : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Pixel { float4 p : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            /*
             * 部屋の実際の幕を両眼へ投影します。引数 v（Input）は頂点です。返り値（Pixel）は投影位置と画面座標です。
             */
            Pixel vert(Input v)
            {
                Pixel o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(Pixel,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.p=UnityObjectToClipPos(v.p); o.uv=v.uv; return o;
            }

            // ----------------------------------------

            /*
             * 実画面内に縦横比を保って動画を写します。引数 i（Pixel）は画面座標です。返り値（half4）は発光色です。
             */
            half4 frag(Pixel i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                if (_Mode<0.5 || abs(_MainTex_TexelSize.z)<8.0 || abs(_MainTex_TexelSize.w)<8.0) discard;
                float aspect=_VideoAspect>0 ? _VideoAspect : abs(_MainTex_TexelSize.z)/max(1.0,abs(_MainTex_TexelSize.w));
                float2 uv=(i.uv-.5)*max(1.0,float2(_ScreenAspect/aspect,aspect/_ScreenAspect))+.5;
                if (any(uv<0) || any(uv>1)) return half4(.003,.003,.004,1);
                if (_FlipY>.5 && _MainTex_ST.y>=0) uv.y=1-uv.y;
                half3 rgb=tex2D(_MainTex,uv*_MainTex_ST.xy+_MainTex_ST.zw).rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                if (_VideoIsGamma>.5) rgb=GammaToLinearSpace(rgb);
                #endif
                return half4(rgb,1);
            }
            ENDCG
        }
    }
}
