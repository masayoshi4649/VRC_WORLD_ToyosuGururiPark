Shader "Hidden/Toyosu/ReflectionDistance"
{
    Properties
    {
        _MainTex ("実写の輪郭", 2D) = "white" {}
        _Cutoff ("切り抜きのしきい値", Float) = -1
        _City ("都市模型の識別", Float) = 0
        _PhotoCoverage ("写真の有効範囲", 2D) = "black" {}
        _ParkGround ("北東護岸の実測範囲", 2D) = "black" {}
    }
    SubShader
    {
        Cull Off
        ZWrite On
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "園路から見る遠景.cginc"
            sampler2D _MainTex, _PhotoCoverage, _ParkGround;
            float _Cutoff, _City;
            struct Source { float4 vertex : POSITION; float2 texcoord : TEXCOORD0; float4 color : COLOR; };
            struct Data { float4 pos : SV_POSITION; float4 worldKind : TEXCOORD0; float2 uv : TEXCOORD1; };
            /*
             * 頂点を撮影面に投影する。
             * 引数はメッシュの頂点（Source）。返り値は投影位置・世界位置・ＵＶ（Data）。
             */
            Data vert(Source v)
            {
                Data o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldKind = float4(mul(unity_ObjectToWorld, v.vertex).xyz, round(v.color.r * 255.0));
                o.uv = v.texcoord.xy;
                return o;
            }
            // ----------------------------------------
            /*
             * カメラから最初に見える不透明面までの距離を対数に変換する。
             * 引数は補間した位置とＵＶ（Data）。返り値は正規化した対数距離（float）。
             */
            float frag(Data i) : SV_Target
            {
                clip(tex2D(_MainTex, i.uv).a - _Cutoff);
                float3 p = i.worldKind.xyz;
                if (_City>.5 && abs(i.worldKind.w-16.)<.5)
                {
                    ToyosuClipNorthGround(p.xz,_ParkGround);
                    float2 shore=p.xz-float2(-13.21,-28.49);
                    float2 park=float2(dot(shore,float2(.635,-.7725)),dot(shore,float2(.7725,.635)));
                    if (all(park>=0.) && all(park<=float2(375.5,60.))) discard;
                }
                if (_City > .5 && i.worldKind.w < 15.5 && dot(p.xz,p.xz) > 250.0*250.0)
                {
                    float2 eye = _WorldSpaceCameraPos.xz;
                    float2 ray = normalize(p.xz - eye);
                    float along = dot(eye, ray);
                    float t = -along + sqrt(max(0, along*along + 600.0*600.0 - dot(eye,eye)));
                    float2 hit = eye + t * ray;
                    float bearing = frac(atan2(hit.x, hit.y) * .1591549431 + 1);
                    clip(.98 - tex2D(_PhotoCoverage, float2(bearing,.5)).r * ToyosuHorizonWeight(eye));
                }
                return saturate(log2(1.0 + distance(p, _WorldSpaceCameraPos)) / 14.0);
            }
            ENDCG
        }
    }
}

