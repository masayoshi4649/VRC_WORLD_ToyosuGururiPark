Shader "豊洲/護岸の立体園路"
{
    Properties
    {
        _MainTex ("仕上げの写真", 2D) = "white" {}
        _Color ("部材色", Color) = (1,1,1,1)
        _Gloss ("鋼材の反射", Range(0,1)) = 0
        _Emit ("器具の発光", Range(0,4)) = 0
        _Finish ("仕上げの種類", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _MainTex_ST, _Color;
            half _Gloss, _Emit, _Finish;
            struct Input { float4 vertex:POSITION; float3 normal:NORMAL; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Output { float4 pos:SV_POSITION; float3 world:TEXCOORD0; float3 normal:TEXCOORD1; float2 uv:TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };

            /*
             * 機能は頂点を投影し、現地座標、面の向きと表面のメートル単位の模様を転送することです。
             * 引数は仕上げ面の頂点（Input）、返り値は投影結果（Output）です。
             */
            Output vert(Input v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Output o;
                UNITY_INITIALIZE_OUTPUT(Output,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos=UnityObjectToClipPos(v.vertex);
                o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
                o.normal=UnityObjectToWorldNormal(v.normal);
                o.uv=TRANSFORM_TEX(v.uv,_MainTex);
                return o;
            }

            // ----------------------------------------

            /*
             * 機能は夜の園灯と市場桟橋下の連続灯を高低差・見る角度に応じて合成することです。
             * 引数は投影された表面（Output）、返り値は面の色（half4）です。
             */
            half4 frag(Output i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 d=i.world.xz-float2(-9.35,13.55);
                float2 u=normalize(float2(103.05,85.4));
                float s=dot(d,u), n=dot(d,u.yx*float2(1,-1));
                float coast=.9*saturate((s-133.837)/1097.16)+21.1*saturate((s-1231)/18)+.4*saturate((s-1249)/289)
                          +20.1*saturate((s-1538)/20)+.6*saturate((s-1558)/306);
                float offset=(frac(s/26+.5)-.5)*26;
                float bank=n-coast-9;
                half path=rcp(1+.021*(offset*offset+bank*bank));
                half underpass=smoothstep(251,255,s)*(1-smoothstep(273,277,s))*(1-smoothstep(13,18,n));
                float cross=min(abs(n+.65),abs(n-11.6));
                half strips=underpass*(.65+.75*rcp(1+.28*cross*cross));
                half3 normal=normalize(i.normal);
                half diffuse=.68+.32*saturate(normal.y+.23*normal.x);
                half3 ambient=half3(.20,.235,.285)+path*half3(.53,.53,.46)+strips*half3(.77,.80,.83);
                half3 photo=tex2D(_MainTex,i.uv).rgb;
                if (_Finish>.5 && _Finish<1.5)
                {
                    // 橋下で風化した木材は、木目を保ったまま赤みが弱くなります。
                    half grey=dot(photo,half3(.25,.62,.13));
                    photo=lerp(photo,grey.xxx,.74)*1.28;
                }
                if (_Finish>2.5 && _Finish<3.5)
                {
                    // 樹冠の写真に既に含まれる影の濃さを整え、葉の表裏が園灯に照らされたときの反射を残します。
                    photo=pow(saturate(photo),.56)*.78;
                    float crown=sin(s*1.74+n*.92)*sin(i.world.y*3.7-s*.67);
                    photo*=1+.13*crown;
                    diffuse=.77+.25*saturate(normal.y+.38*normal.x);
                }
                if (_Finish>3.5 && abs(normal.y)<.60)
                {
                    float2 panel=float2(s+n*.04,i.world.y)/float2(2.45,.86);
                    float2 lines=abs(frac(panel)-.5);
                    half cut=smoothstep(.486,.499,max(lines.x,lines.y));
                    photo*=1-.24*cut*(1-saturate(max(fwidth(panel.x),fwidth(panel.y))*4));
                }
                half3 base=photo*_Color.rgb;
                half rim=pow(1-saturate(dot(normal,normalize(_WorldSpaceCameraPos-i.world))),3);
                if (_Finish>1.5 && _Finish<2.5 && i.world.y<4.87)
                {
                    // 壁上端の線状灯の重なり。桁下は両側が明るく、奥行の中央にかけて反射光が弱くなります。
                    float pitch=19.71/9;
                    float ds=abs(frac((s-253.75)/pitch)-.5)*pitch;
                    float spread=max(.09,4.65-i.world.y);
                    float band=max(0,ds-.69);
                    float spill=exp2(-.94*band*band/(.04+spread*.32)-.91*spread);
                    float endLight=saturate(1-min(abs(s-253.75),abs(273.46-s))/3.6);
                    float lining=frac(n*11.0+s*.006);
                    half facing=saturate(-normal.y*3);
                    half brush=sin(i.world.y*35+s*7)*.006;
                    float seam=abs(frac(s/1.48)-.5)*2;
                    float seamAA=max(.006,fwidth(s)*.5);
                    half edged=1-.11*smoothstep(1-seamAA*2,1,seam);
                    half roof=.15+.37*exp2(-.72*cross)+.10*endLight;
                    roof+=.12*pow(1-abs(saturate(ds/pitch)*2-1),3)*exp2(-.59*cross);
                    float3 bounce=reflect(normalize(i.world-_WorldSpaceCameraPos),normal);
                    float2 specHit=i.world.xz+bounce.xz*(.22/max(.055,-bounce.y))-float2(-9.35,13.55);
                    float specS=dot(specHit,u),specD=dot(specHit,u.yx*float2(1,-1));
                    float alongLight=abs(frac((specS-253.75)/pitch)-.5)*pitch;
                    float underLight=min(abs(specD+.64),abs(specD-11.72));
                    roof+=.75*exp2(-underLight*underLight*1.7)*(1-smoothstep(.55,.94,alongLight));
                    half wall=.20+.41*spill+.13*endLight+.058*exp2(-.9*spread);
                    half rib=(1-saturate(fwidth(s)*9))*(.5+.5*cos(s*45))*.030;
                    return half4(base*(lerp(wall-rib,roof*edged+(.5-lining)*.010,facing)+brush)
                        + half3(.012,.016,.023)*rim,1);
                }
                return half4(base*(ambient*diffuse+_Emit)+_Gloss*(.014+.13*rim)*(.5+path+strips),1);
            }
            ENDCG
        }
    }
}
