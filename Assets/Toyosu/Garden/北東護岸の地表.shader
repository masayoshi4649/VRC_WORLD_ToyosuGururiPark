Shader "豊洲/北東の実測護岸"
{
    Properties
    {
        _MainTex ("地盤の測量色", 2D) = "white" {}
        _Paving ("路面の骨材", 2D) = "gray" {}
        _WalkPhoto ("現地で撮影した遊歩道の舗装", 2D) = "gray" {}
        _Grass ("園路の芝", 2D) = "white" {}
        _Ground ("地盤", Float) = 1
        [HideInInspector] _UpperLampSites ("市場上段の園灯位置",2D) = "black" {}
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
            sampler2D _MainTex, _Grass, _Paving, _WalkPhoto;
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

            sampler2D _UpperLampSites;
            /*
             * 機能：高さ約4.8mの園灯からの距離減衰と、路面で視点側へ淡く返る白い光を求めます。
             * 引数 delta（float2）は沿岸・陸向きの灯具までの距離、eye・normal（float3）は視点方向と法線、
             * paving（half3）は路面色、gloss（half）は舗装の光沢。返り値（half3）は一基から地面に加わる輝度です。
             */
            half3 UpperPavingLight(float2 delta, float3 eye, float3 normal, half3 paving, half gloss)
            {
                float squared = dot(delta,delta);
                float pool = pow(rcp(1 + squared / 24), 1.5) * (1-smoothstep(325,625,squared));
                float2 along = normalize(float2(103.05,85.4));
                float2 across = along.yx * float2(1,-1);
                float2 horizontal = delta.x*along + delta.y*across;
                float3 direction = normalize(float3(horizontal.x,4.8,horizontal.y));
                half highlight = pow(saturate(dot(normal, normalize(direction+eye))),20);
                return half3(.99,.97,.91)*(paving*((.46+1.02*gloss)*pool) + .15*gloss*highlight*sqrt(pool));
            }

            /*
             * 機能は実測の芝・舗装に園灯の照度と路面のきめを重ねることです。
             * 引数は補間した地表点（Varyings）、返り値は夜間の画素色（half4）です。
             */
            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float s = i.uv.x * 1864;
                float n = i.uv.y * 86;
                float coast = .9 * saturate((s - 133.84) / 1097.16) + 21.1 * saturate((s - 1231) / 18);
                coast += .4 * saturate((s - 1249) / 289) + 20.1 * saturate((s - 1538) / 20) + .6 * saturate((s - 1558) / 306);
                half3 color = i.tint.rgb;
                half stoneSheen = 0;
                half upperStone = 0;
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
                    float2 metres = float2(s, n - coast);
                    float2 uv = metres / float2(.41,.21);
                    float2 footprint = fwidth(uv);
                    uv.x += .5 * fmod(floor(uv.y), 2);
                    float2 joints = abs(frac(uv) - .5);
                    float grout = smoothstep(.466, .498, max(joints.x, joints.y))
                        * (1 - smoothstep(.13,.5,max(footprint.x,footprint.y)));
                    half localStone = dot(tex2D(_WalkPhoto, metres / 1.6).rgb, half3(.22,.65,.13));
                    #ifndef UNITY_COLORSPACE_GAMMA
                    localStone = LinearToGammaSpaceExact(localStone);
                    #endif
                    half stone = saturate(.37 + .72 * localStone + .20 * grain);
                    half passage = (1 - smoothstep(walkWidth-.6,walkWidth+.6,metres.y))
                        * smoothstep(.78,.96,up);
                    half3 muted = lerp(color, dot(color,half3(.23,.61,.16))*half3(1.025,1,.955), passage*.74);
                    half3 paving = muted * lerp(.79 + .45*grain,.63 + .66*stone,passage) * (1-.17*grout);
                    stoneSheen = passage * (1-grass) * (1-.86*grout) * (.55+.45*stone);

                    // 市場の上段には、実測画像で判別できる二本の園路と、並木の間で開く舗装広場があります。
                    // 17分12秒で見える細長い石を長手方向に敷き、地表写真に焼き付いた昼の木陰を弱めます。
                    float upperLength = smoothstep(284,294,s)*(1-smoothstep(611,620,s));
                    float lane = max(1-smoothstep(1.20,1.57,abs(n-20.50)),
                                     1-smoothstep(1.08,1.48,abs(n-31.10)));
                    float plaza = max(smoothstep(333,335,s)*(1-smoothstep(361,363,s)),
                                  max(smoothstep(403,405,s)*(1-smoothstep(425,427,s)),
                                      smoothstep(473,475,s)*(1-smoothstep(503,505,s))));
                    plaza *= smoothstep(19.2,20.7,n)*(1-smoothstep(41.8,43.4,n))*(1-vegetation);
                    upperStone = upperLength*max(lane,plaza)*smoothstep(.968,.995,up);
                    float2 block = float2(s/.58,n/.16);
                    float2 pixels = fwidth(block);
                    block.x += .5*fmod(floor(block.y),2);
                    float2 boundary = abs(frac(block)-.5);
                    float edge = max(smoothstep(.484,.499,boundary.x),smoothstep(.472,.496,boundary.y));
                    edge *= 1-smoothstep(.10,.55,max(pixels.x,pixels.y));
                    half blockTint = frac(sin(dot(fmod(floor(block),191),float2(17.83,7.17)))*183.54)-.5;
                    half3 promenade = lerp(half3(.277,.234,.202),muted,.24)*(.83+.32*stone+.08*blockTint)*(1-.30*edge);
                    paving = lerp(paving,promenade,upperStone);
                    grass *= 1-upperStone;
                    half lumen = dot(survey, half3(.23, .61, .16));
                    half3 turf = lerp(color * half3(.67, 1.02, .51), blade * (1.6 + lumen), .56);
                    // 法面の近くで見える葉先と、少し離れて見える草の色むらを別の縮尺で残します。
                    half3 tufts = tex2D(_Grass,float2(s*.065+n*.103,n*.076-s*.097)).rgb;
                    half density = dot(tufts,half3(.23,.61,.16));
                    #ifndef UNITY_COLORSPACE_GAMMA
                    density = LinearToGammaSpaceExact(density);
                    #endif
                    turf *= lerp(half3(.79,.79,.70),half3(1.16,1.14,1.04),saturate(density*1.75));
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
                half3 light = half3(.17, .20, .25) + half3(.62, .57, .47) * lamp;
                // 08分24秒の桟橋下は壁の両側から白く照らされ、中央は少し暗く見えます。
                float tunnel = smoothstep(250.7,255.2,s) * (1-smoothstep(272,276.5,s));
                float span = smoothstep(-1.2,-.5,n) * (1-smoothstep(11.7,12.3,n));
                float left = n+.7, right = n-11.85;
                float stripLight = rcp(1+.095*left*left) + rcp(1+.095*right*right);
                light = lerp(light,half3(.24,.242,.247)+half3(.54,.55,.56)*stripLight,span*tunnel);
                half3 lit = color * light * (.79 + .21 * abs(normalize(i.normal).y));
                // 各園灯の向きにだけ、石の表面に幅のある淡い照りが出ます。
                if (stoneSheen > .001)
                {
                    float2 along = normalize(float2(103.05,85.4));
                    float2 across = along.yx * float2(1,-1);
                    float2 pos = float2(-9.35,13.55) + along*s + across*n;
                    float3 eye = normalize(_WorldSpaceCameraPos.xyz - float3(pos.x,i.height,pos.y));
                    float2 delta = -ds*along-dn*across;
                    float3 lampDirection = normalize(float3(delta.x,3.7,delta.y));
                    float3 halfDirection = normalize(eye+lampDirection);
                    half shine = pow(saturate(dot(normalize(i.normal),halfDirection)),19);
                    lit += half3(.072,.066,.055)*shine*stoneSheen*sqrt(lamp)*(1-span*tunnel);
                }
                // 17分前後の市場上段。実際の灯具２列にだけ丸い落ち光が広がり、石の目地の色は残ります。
                if (_Ground > .5 && i.height > 4.4 && s > 260 && s < 781 && n > 12 && n < 59)
                {
                    float4 sites = tex2D(_UpperLampSites,float2(s/1024,.5));
                    float2 metres = float2(s,n);
                    float2 along = normalize(float2(103.05,85.4));
                    float2 across = along.yx*float2(1,-1);
                    float2 pos = float2(-9.35,13.55) + along*s + across*n;
                    float3 eye = normalize(_WorldSpaceCameraPos.xyz - float3(pos.x,i.height,pos.y));
                    float3 normal = normalize(i.normal);
                    float lampLane = max(1-smoothstep(1.1,1.8,abs(n-sites.y+1.7)),
                                         1-smoothstep(1.1,1.8,abs(n-sites.w+2.4)));
                    half gloss = max(upperStone, lampLane*smoothstep(612,625,s)*smoothstep(.95,.992,normal.y));
                    half3 upperLight = UpperPavingLight(sites.xy-metres, eye, normal, color, gloss);
                    upperLight += UpperPavingLight(sites.zw-metres, eye, normal, color, gloss);
                    lit += upperLight*smoothstep(.70,.97,normal.y)*smoothstep(4.4,5.1,i.height);
                }
                return half4(lit, 1);
            }
            ENDCG
        }
    }
}
