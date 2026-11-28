Shader "豊洲/南東の実測護岸"
{
    Properties
    {
        _MainTex ("測量地盤の色", 2D)="white" {}
        _Grass ("園路の芝", 2D)="white" {}
        _Paving ("路面の骨材", 2D)="gray" {}
        _Ground ("地盤", Float)=1
    }
    SubShader
    {
        Tags {"RenderType"="Opaque"}
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "../Shaders/富士見橋側の園灯.cginc"
            sampler2D _MainTex,_Grass,_Paving; float _Ground;
            struct I {float4 pos:SV_POSITION;float2 uv:TEXCOORD0;float3 world:TEXCOORD1;float4 tint:COLOR;float3 n:TEXCOORD2;UNITY_VERTEX_OUTPUT_STEREO};
            /*
             * 測点の平面位置と、建物・樹木ごとの色を補間します。
             * 引数は地物の頂点（appdata_full）。返り値は頂点出力（I）です。
             */
            I vert(appdata_full v) {
                UNITY_SETUP_INSTANCE_ID(v);I o;UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos=UnityObjectToClipPos(v.vertex);o.uv=v.texcoord;o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
                o.n=UnityObjectToWorldNormal(v.normal);o.tint=v.color;
                #ifndef UNITY_COLORSPACE_GAMMA
                o.tint.rgb=GammaToLinearSpace(o.tint.rgb);
                #endif
                return o;
            }
            // ----------------------------------------
            /*
             * 実際の園路と芝の色を保ちながら、護岸沿いの夜間照度と路面の細部を合成します。
             * 引数は地物表面（I）。返り値は表面の色（half4）です。
             */
            half4 frag(I i):SV_Target {
                float2 rel=i.world.xz-float2(-13.21,-28.49);
                float s=dot(rel,float2(.635,-.7725));float n=dot(rel,float2(.7725,.635));
                half3 color=i.tint.rgb;
                if(_Ground>.5) {
                    color=tex2D(_MainTex,i.uv).rgb;
                    half grass=saturate((color.g-color.b)*9-.03)*saturate((.65-color.r)*4);
                    half3 detail=tex2D(_Grass,i.world.xz/float2(1.97,1.49)).rgb;
                    float2 tile=abs(frac(float2(s/.41,n/.21)+float2(.5*fmod(floor(n/.21),2),0))-.5);
                    float mortar=smoothstep(.466,.497,max(tile.x,tile.y));
                    half grain=dot(tex2D(_Paving,float2(s,n)*1.72).rgb,half3(.25,.58,.17));
                    #ifndef UNITY_COLORSPACE_GAMMA
                    grain=LinearToGammaSpaceExact(grain);
                    #endif
                    color=lerp(color*(.79+.45*grain)*(1-.18*mortar),color*(.66+.74*detail),grass);
                    // 13分39秒の木卓列は芝帯です。航空写真で白い屋根を拾った場所では、隣接する舗装の白目地を芝に焼き込みません。
                    float bank=n-.00215*s;
                    float lawn=smoothstep(47.9,49.2,s)*(1-smoothstep(124.2,126.0,s))
                        *smoothstep(26.55,26.85,bank)*(1-smoothstep(35.28,35.58,bank));
                    half3 blades=tex2D(_Grass,i.world.xz/float2(3.17,2.61)+float2(.37,.22)).rgb;
                    color=lerp(color,lerp(detail,blades,.20)*1.17,lawn);
                }
                float ds=(frac((s-20)/19.2+.5)-.5)*19.2;
                float dn=n-14.1;float lamp=1/(1+(ds*ds+dn*dn)*.043);
                float other=(frac((s+3)/24.+.5)-.5)*24.;
                lamp+=.56/(1+(other*other+(n-40.)*(n-40.))*.041);
                lamp=lerp(lamp,ToyosuSouthLamp(s,n),smoothstep(46,58,s));
                float3 light=float3(.17,.20,.25)+float3(.54,.44,.33)*lamp;
                return half4(color*light*(.79+.21*abs(normalize(i.n).y)),1);
            }
            ENDCG
        }
    }
}
