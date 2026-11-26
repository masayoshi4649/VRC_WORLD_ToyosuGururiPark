Shader "豊洲/北東の実測護岸"
{
    Properties
    {
        _MainTex ("地盤の測量色", 2D) = "white" {}
        _Paving ("路面の骨材", 2D) = "gray" {}
        _Grass ("園路の芝", 2D) = "white" {}
        _Ground ("地盤", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex, _Grass, _Paving;
            float _Ground;
            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float4 tint : COLOR;
                float height : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            /*
             * 機能は地盤の実測座標と樹冠の色を画素へ渡すことです。
             * 引数はメッシュの頂点（appdata_full）、返り値は描画用の頂点（Varyings）です。
             */
            Varyings vert(appdata_full v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.tint = v.color;
                o.height = mul(unity_ObjectToWorld, v.vertex).y;
                #ifndef UNITY_COLORSPACE_GAMMA
                o.tint.rgb = GammaToLinearSpace(o.tint.rgb);
                #endif
                return o;
            }

            // ----------------------------------------

            /*
             * 機能は実測の芝・舗装に園灯の照度と路面のきめを重ねることです。
             * 引数は補間した地表点（Varyings）、返り値は夜間の画素色（half4）です。
             */
            half4 frag(Varyings i) : SV_Target
            {
                float s = i.uv.x * 1864;
                float n = i.uv.y * 86;
                float coast = .9 * saturate((s - 133.84) / 1097.16) + 21.1 * saturate((s - 1231) / 18);
                coast += .4 * saturate((s - 1249) / 289) + 20.1 * saturate((s - 1538) / 20) + .6 * saturate((s - 1558) / 306);
                half3 color = i.tint.rgb;
                if (_Ground > .5)
                {
                    color = tex2D(_MainTex, i.uv).rgb;
                    half3 survey = color;
                    #ifndef UNITY_COLORSPACE_GAMMA
                    survey = LinearToGammaSpace(survey);
                    #endif
                    float up = abs(normalize(i.normal).y);
                    half vegetation = smoothstep(.018, .073, survey.g - survey.b) * smoothstep(-.061, -.009, survey.g - survey.r);
                    float walkWidth = lerp(10, 4.5, saturate((s - 1231) / 18));
                    float grass = vegetation * smoothstep(walkWidth, walkWidth + 2, n - coast);
                    float slope = smoothstep(.012, .075, 1 - up) * smoothstep(.32, .73, up);
                    grass = max(grass, .88 * slope * smoothstep(walkWidth, walkWidth + 1.4, n - coast));
                    half3 blade = tex2D(_Grass, float2(s, n) / float2(1.97, 1.49)).rgb;
                    half grain = dot(tex2D(_Paving, float2(s, n) * 1.72).rgb, half3(.25, .58, .17));
                    #ifndef UNITY_COLORSPACE_GAMMA
                    grain = LinearToGammaSpaceExact(grain);
                    #endif
                    float2 tile = abs(frac(float2(s / .41 + .5 * fmod(floor(n / .21), 2), n / .21)) - .5);
                    float grout = smoothstep(.46, .497, max(tile.x, tile.y));
                    half3 paving = color * (.79 + .45 * grain) * (1 - .18 * grout);
                    half lumen = dot(survey, half3(.23, .61, .16));
                    half3 turf = lerp(color * half3(.67, 1.02, .51), blade * (1.6 + lumen), .56);
                    color = lerp(paving, turf, grass);

                    // 豊洲公園手前では、高低差3.5mの直立擁壁の表面を垂直方向に投影します。
                    float wall = (1 - smoothstep(.18, .52, up)) * step(1558, s) * step(s, 1718);
                    float2 panels = abs(frac(float2(s / 2.55, i.height / .87)) - .5);
                    half joint = smoothstep(.47, .493, max(panels.x, panels.y));
                    half pores = dot(tex2D(_Paving, float2(s, i.height) * .86).rgb, half3(.24, .59, .17));
                    half3 concrete = half3(.15, .155, .15) * (.79 + pores * .38) * (1 - .35 * joint);
                    color = lerp(color, concrete, wall);
                }
                float ds = (frac(s / 26 + .5) - .5) * 26;
                float dn = n - coast - lerp(9, 3.6, saturate((s - 1538) / 20));
                float lamp = rcp(1 + .041 * (ds * ds + dn * dn));
                half3 light = half3(.17, .20, .25) + half3(.54, .44, .33) * lamp;
                return half4(color * light * (.79 + .21 * abs(normalize(i.normal).y)), 1);
            }
            ENDCG
        }
    }
}
