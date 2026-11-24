Shader "Toyosu/花火盤の彫刻"
{
    Properties
    {
        [PerRendererData] _MainTex ("表示用", 2D) = "white" {}
        _Switch ("銘板またはスイッチ状態", Float) = -1
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            float _Switch;
            struct Input { float4 vertex:POSITION; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Pixel { float4 vertex:SV_POSITION; float2 uv:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            /*
             * 両眼それぞれの画面へ盤面を投影します。
             * 引数 v（Input）は頂点です。返り値（Pixel）はクリップ座標と印刷面の座標です。
             */
            Pixel vert(Input v)
            {
                Pixel o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.vertex=UnityObjectToClipPos(v.vertex);
                o.uv=v.uv;
                return o;
            }

            // ----------------------------------------
            /*
             * 菊の花火の細い光跡と先端の星を極座標で描きます。
             * 引数 p（float2）は中心からの距離、count・shift・curl（float）は星数・回転・湾曲です。
             * 返り値（float2）は彫刻線と星の明るさです。
             */
            float2 chrysanthemum(float2 p, float count, float shift, float curl)
            {
                float radius=length(p);
                float phase=(atan2(p.y,p.x)+shift+curl*radius*radius)*count/6.2831853;
                float branch=floor(phase+.5);
                float index=fmod(branch+count*2,count);
                float rand=frac(sin(index*43.17+shift*61.0)*247.53);
                float tip=.65+.35*rand;
                float lateral=abs(frac(phase+.5)-.5)*6.2831853/count*max(.12,radius);
                float width=max(.003,fwidth(radius)*.8);
                float stroke=exp2(-lateral*lateral/(width*width*1.7));
                stroke*=smoothstep(.07,.29+rand*.16,radius)*(1-smoothstep(tip-.09,tip,radius));
                float2 star=float2(lateral,radius-tip);
                return float2(stroke,exp2(-dot(star,star)/(.00014+width*width)));
            }

            /*
             * 夜紺の鋼板に青磁色と淡い藤色の花火、下部に細波を重ねます。
             * 引数 uv（float2）は面内座標です。返り値（float3）は印刷面の色です。
             */
            float3 plate(float2 uv)
            {
                float2 xy=uv*float2(1080,456);
                float3 base=lerp(float3(.026,.051,.109),float3(.045,.123,.169),saturate(1-length((uv-float2(.24,.62))*float2(1.4,1.1))));
                float2 p=(xy-float2(169,230))/130;
                float2 outer=chrysanthemum(p,49,.3,.12);
                float2 core=chrysanthemum(p*1.62,29,1.7,-.15);
                float2 small=chrysanthemum((xy-float2(289,320))/43,23,.9,-.13);
                base+=outer.x*lerp(float3(.31,.69,.70),float3(.46,.49,.83),saturate(p.y*.5+.5));
                base+=core.x*float3(.50,.44,.71)+small.x*float3(.29,.31,.52);
                base+=(outer.y+.7*core.y+.45*small.y)*float3(.55,.61,.62);
                float2 center=(xy-float2(169,230))/19;
                base+=exp2(-dot(center,center))*float3(.12,.25,.26);
                float waves=0;
                [unroll] for(int i=0;i<5;i++)
                {
                    float ridge=48+i*8+sin(xy.x*.013+i*.35)*5+sin(xy.x*.027+i*.71)*2;
                    waves+=1-smoothstep(.35,1.6,abs(xy.y-ridge));
                }
                base+=waves*(1-smoothstep(200,550,xy.x))*float3(.07,.17,.21);
                float2 edge=min(xy,float2(1080,456)-xy);
                float rim=1-smoothstep(.55,1.8,abs(min(edge.x,edge.y)-12));
                return base+rim*float3(.18,.29,.34);
            }

            /*
             * 柵の銘板または左右に動くトグルを滑らかな縁で描きます。
             * 引数 i（Pixel）は面内の補間座標です。返り値（half4）は色と不透明度です。
             */
            half4 frag(Pixel i):SV_Target
            {
                float3 color;
                float alpha=1;
                if (_Switch<-.5) color=plate(i.uv);
                else
                {
                    float2 p=(i.uv-.5)*float2(2.2,1);
                    float d=length(float2(max(abs(p.x)-.60,0),p.y))-.435;
                    float aa=max(.007,fwidth(d));
                    alpha=1-smoothstep(-aa,aa,d);
                    float3 rim=lerp(float3(.39,.58,.68),float3(.52,.96,.89),_Switch);
                    color=lerp(lerp(float3(.105,.18,.25),float3(.08,.49,.48),_Switch),rim,smoothstep(-.033,-.019,d));
                    float knob=length(p-float2(lerp(-.59,.59,_Switch),0));
                    color=lerp(color,lerp(float3(.65,.77,.84),float3(.83,1,.96),_Switch),1-smoothstep(.316-aa,.316+aa,knob));
                }
                #ifndef UNITY_COLORSPACE_GAMMA
                    color=GammaToLinearSpace(color);
                #endif
                return half4(color,alpha);
            }
            ENDCG
        }
    }
}
