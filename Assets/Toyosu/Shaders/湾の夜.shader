Shader "Toyosu/HarbourSky"
{
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            struct Output { float4 pos:SV_POSITION; float3 dir:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            /*
             * 夜空を最遠面へ描きます。引数は箱の頂点（appdata_base）。
             * 返り値は投影位置と空の方向（Output）です。
             */
            Output vert(appdata_base v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Output o; UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos=UnityObjectToClipPos(v.vertex);
                // 空は東京スカイツリーを含む最遠方の地物の後ろにだけ描画します。
                #if defined(UNITY_REVERSED_Z)
                o.pos.z=0;
                #else
                o.pos.z=o.pos.w;
                #endif
                o.dir=v.vertex.xyz;
                return o;
            }
            // ----------------------------------------
            /*
             * 雲の滑らかな明暗を作ります。引数は二次元の格子座標（float2）。
             * 返り値は隣接する格子から補間した密度（float）です。
             */
            float noise(float2 p)
            {
                float2 i=floor(p), f=frac(p); f=f*f*(3-2*f);
                float4 h=frac(sin(dot(i,float2(12.9898,78.233))+float4(0,12.9898,78.233,91.2228))*4375.53);
                return lerp(lerp(h.x,h.y,f.x),lerp(h.z,h.w,f.x),f.y);
            }
            // ----------------------------------------
            /*
             * 藍の天頂、薄雲、湾岸の灯りが返る菫色の水平線と疎らな星を描きます。
             * 引数は空の方向（Output）。返り値は夜空の色（float4）です。
             */
            float4 frag(Output i):SV_Target
            {
                float3 d=normalize(i.dir);
                float elevation=max(d.y,0);
                float city=saturate(.39-.38*d.x+.17*d.z);
                float3 glow=lerp(float3(.078,.085,.133),float3(.169,.132,.181),city);
                float3 c=lerp(float3(.018,.022,.050),glow,exp(-elevation*4.6));
                float2 p=d.xz/(elevation+.21)*float2(2.4,5.1);
                float n=noise(p)*.52+noise(p*2.03)*.29+noise(p*4.17)*.14+noise(p*8.41)*.05;
                float wisps=smoothstep(.38,.78,n)*exp(-abs(elevation-.16)*4.);
                c+=float3(.026,.016,.034)*wisps;
                // 薄明の強い水平線を避け、空が透ける範囲にだけ小さな星を残します。
                float2 grid=d.xz/(elevation+.52)*128.;
                float2 cell=floor(grid);
                float2 rand=frac(sin(float2(dot(cell,float2(51.73,27.19)),dot(cell,float2(19.53,71.71))))*4375.64);
                float dist=length(frac(grid)-(.2+rand*.6));
                float aa=clamp(max(fwidth(grid.x),fwidth(grid.y))*.46,.018,.21);
                float star=(1-smoothstep(.047-aa,.047+aa,dist))*step(.986,rand.x);
                c+=star*float3(.33,.35,.39)*smoothstep(.13,.50,elevation)*(1-.76*wisps);
                #ifndef UNITY_COLORSPACE_GAMMA
                c=GammaToLinearSpace(c);
                #endif
                return float4(c,1);
            }
            ENDCG
        }
    }
}
