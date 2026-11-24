Shader "豊洲/湾上の映像"
{
    Properties
    {
        _MainTex ("動画入力", 2D) = "black" {}
        _Mode ("再生中", Float) = 0
        _VideoAspect ("映像の縦横比・自動取得は0", Float) = 0
        _FlipY ("動画を上下反転する", Float) = 1
        _VideoIsGamma ("動画入力がガンマ色", Float) = 1
        _DisplaySize ("拡大前に映像が収まる幅と高さ（メートル）", Vector) = (208,117,0,0)
        _Magnification ("映像の左上を固定した倍率", Float) = 1.5
        _Reflection ("波に映る映像の光量", Range(0,0.3)) = 0.115
    }
    SubShader
    {
        Tags { "Queue"="Transparent+2" "RenderType"="Transparent" "IgnoreProjector"="True" "DisableBatching"="True" }
        Cull Off
        ZWrite Off
        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        float4 _MainTex_TexelSize, _MainTex_ST, _DisplaySize;
        float _Mode, _VideoAspect, _FlipY, _VideoIsGamma, _Reflection, _Magnification;
        struct Vertex
        {
            float4 vertex : POSITION;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Pixel
        {
            float4 position : SV_POSITION;
            float2 uv : TEXCOORD0;
            float3 world : TEXCOORD1;
            UNITY_VERTEX_OUTPUT_STEREO
        };

        /*
         * 動画の縦横比に合わせ、余白を作らず表示面の大きさを決めます。
         * 引数はありません。返り値は表示面の幅と高さ（float2、単位はメートル）です。
         */
        float2 DisplaySize()
        {
            float aspect = _VideoAspect > 0.0 ? _VideoAspect : abs(_MainTex_TexelSize.z) / max(1.0, abs(_MainTex_TexelSize.w));
            float width = min(_DisplaySize.x, _DisplaySize.y * aspect);
            return float2(width, width / max(aspect, 0.001));
        }

        /*
         * 動画の待機中、停止中、最初の有効なテクスチャが来る前の描画を省きます。
         * 引数はありません。返り値は動画の有効画素が届いているかを示すboolです。
         */
        bool Playing()
        {
            return _Mode > 0.5 && abs(_MainTex_TexelSize.z) >= 8.0 && abs(_MainTex_TexelSize.w) >= 8.0;
        }

        /*
         * 空または鏡像の矩形を両眼から同じ湾上の位置へ投影します。
         * 引数は頂点（Vertex）と鏡像の指定（bool）。返り値は画素入力（Pixel）です。
         */
        Pixel ProjectVideo(Vertex v, bool mirror)
        {
            Pixel o;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_INITIALIZE_OUTPUT(Pixel, o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            if (!Playing())
            {
                o.position = float4(3, 3, 0, 1);
                return o;
            }
            float2 size = DisplaySize();
            // 縦動画や横長動画も、実際に画素があった左上を基準に右と下へ拡大する。
            float2 displacement = size * (_Magnification - 1.0) * float2(0.5, -0.5);
            float2 xy = v.vertex.xy * (size * _Magnification);
            if (mirror) xy *= float2(1.10, 1.22);
            xy += displacement;
            o.world = mul(unity_ObjectToWorld, float4(xy, 0, 1)).xyz;
            if (mirror) o.world.y = -o.world.y;
            o.position = UnityWorldToClipPos(o.world);
            o.uv = v.uv;
            return o;
        }

        // ----------------------------------------

        /*
         * ＳＤＫが指定したテクスチャ変換と動画デコーダーの上下を揃え、元の画素色を読みます。
         * 引数は正立した映像座標（float2）。返り値は描画色空間での動画の色（half3）です。
         */
        half3 Video(float2 uv)
        {
            if (_FlipY > 0.5 && _MainTex_ST.y >= 0.0) uv.y = 1.0 - uv.y;
            uv = uv * _MainTex_ST.xy + _MainTex_ST.zw;
            half3 rgb = tex2D(_MainTex, uv).rgb;
            #ifndef UNITY_COLORSPACE_GAMMA
            if (_VideoIsGamma > 0.5) rgb = GammaToLinearSpace(rgb);
            #endif
            return rgb;
        }
        ENDCG

        Pass
        {
            Name "映像"
            Blend Off
            ZTest LEqual
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            /*
             * 空の映像を投影します。引数は頂点（Vertex）、返り値は画素入力（Pixel）です。
             */
            Pixel vert(Vertex v) { return ProjectVideo(v, false); }
            /*
             * 元映像の黒を含む全画素を表示します。引数は画素入力（Pixel）、返り値は映像色（half4）です。
             */
            half4 frag(Pixel i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                return half4(Video(i.uv), 1);
            }
            ENDCG
        }
        Pass
        {
            Name "波の反射"
            Blend One One
            ZTest Always
            ColorMask RGB
            Stencil { Ref 32 ReadMask 32 Comp Equal Pass Keep }
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            /*
             * 水面の向こうにある虚像を投影します。引数は頂点（Vertex）、返り値は画素入力（Pixel）です。
             */
            Pixel vert(Vertex v) { return ProjectVideo(v, true); }
            /*
             * 実際の水面との交点で波により崩れた光だけを加えます。
             * 引数は画素入力（Pixel）。返り値は水面へ加算する色（half4）です。
             */
            half4 frag(Pixel i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 eye = _WorldSpaceCameraPos;
                float3 ray = i.world - eye;
                clip(eye.y - 0.02);
                float2 sea = eye.xz - ray.xz * (eye.y / min(-0.001, ray.y));
                float time = _Time.y;
                float wave = sin(dot(sea, float2(1.49, 2.19)) + time * 1.18);
                float swell = sin(dot(sea, float2(-0.31, 0.63)) - time * 0.68);
                float ripple = sin(dot(sea, float2(2.50, -1.40)) + time * 1.71 + swell);
                float2 uv = (i.uv - 0.5) * float2(1.10, 1.22) + 0.5;
                uv += 3.0 * float2(0.022 * ripple + 0.025 * swell, 0.078 * swell + 0.095 * wave);
                float2 edge = min(uv, 1.0 - uv);
                float fade = smoothstep(0.0, 0.10, min(edge.x, edge.y));
                float gleam = pow(saturate(0.43 + 0.31 * wave + 0.33 * ripple), 2.7);
                return half4(Video(saturate(uv)) * (fade * gleam * _Reflection), 0);
            }
            ENDCG
        }
    }
}
