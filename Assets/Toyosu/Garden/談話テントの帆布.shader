Shader "Toyosu/TentCloth"
{
    Properties
    {
        _MainTex ("織布の色",2D)="white" {}
        _Color ("反射色",Color)=(.76,.77,.77,1)
        _Cull ("面の選択",Float)=0
        _Kind ("材質の種類",Float)=0
        _OpenInside ("室内側の屋根と側幕を透過",Float)=0
        _EquipmentWall ("設備壁（右1・左2）",Float)=0
        _ViewRole ("室内側の役割（外皮0・骨組1・床2）",Float)=0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "DisableBatching"="True" }
        Cull [_Cull]
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _Color;float _Kind,_OpenInside,_EquipmentWall,_ViewRole,_VRChatMirrorMode;
            struct D { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float3 local:TEXCOORD1; float3 n:TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };
            /*
             * 布地上の実寸位置と、室内の軒灯までの距離に使う位置を取得します。
             * 引数はモデル頂点（appdata_base）。返り値は画面への頂点（出力）です。
             */
            D vert(appdata_base v) {
                UNITY_SETUP_INSTANCE_ID(v); D o; UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos=UnityObjectToClipPos(v.vertex);o.uv=v.texcoord;o.local=v.vertex;o.n=v.normal;return o;
            }
            // ----------------------------------------
            /*
             * 布地の編目、裾の暗さ、左右の軒灯の暖色を描きます。
             * 引数 i（D）は補間頂点、facing（fixed）は表裏の向きです。返り値は描画色（float4）です。
             */
            float4 frag(D i, fixed facing:VFACE):SV_Target {
                float doorway=0;
                if(_OpenInside>.5) {
                    float side=_EquipmentWall<1.5 ? 1 : -1;
                    bool boardWall=i.local.x*side>5.91 && i.n.x*side>.90;
                    float3 eye=mul(unity_WorldToObject,float4(_WorldSpaceCameraPos,1)).xyz;
                    bool inside=abs(eye.x)<=6.04 && abs(eye.z)<=4.04 && eye.y>=-.13 && eye.y<=4.42-.19*abs(eye.x);
                    if(inside || _VRChatMirrorMode>.5) {
                        if(_ViewRole<1.5 && (_ViewRole>.5 || !boardWall)) discard;
                        // 柱間の通行幅2.74mに収まる床の帯だけを、夜目にやさしい暗青色で灯します。
                        if(_ViewRole>1.5 && i.n.y>.95) doorway=(1-smoothstep(1.22,1.355,abs(i.local.x)))*
                            (1-smoothstep(.064,.215,abs(i.local.z+3.88)));
                    }
                }
                float4 f=tex2D(_MainTex,i.uv*.92);
                float3 l1=i.local-float3(-3.6,2.85,-1.7);
                float3 l2=i.local-float3(3.5,2.85,1.8);
                float lamp=.85/(1+dot(l1,l1)*.105)+.85/(1+dot(l2,l2)*.105);
                float3 light=float3(.16,.19,.24)+float3(.59,.55,.48)*lamp;
                // 暗く染めた屋根と側幕は、夜空の散乱光と軒灯の照り返しを弱く受けます。
                if(_Kind<-.5) light=float3(.105,.12,.125)+float3(.41,.405,.37)*lamp;
                if(_Kind>2.5)return float4(_Color.rgb*1.25,1);
                if(_Kind>1.5)return float4(_Color.rgb*light*(.72+.28*abs(i.n.y)),1);
                float2 pitch=_Kind>.5?float2(.0052,.0020):float2(.0022,.00135);
                float2 density=fwidth(i.uv)/pitch;
                float2 thread=cos(i.uv/pitch*6.283185)*saturate(1-density);
                float weave=1.+.067*thread.x+.048*thread.y;
                float3 base=_Color.rgb*(.63+f.rgb*.59);
                if(_Kind>.5) {
                    // 防水シートの熱圧着継ぎ・二重の補強縁と約5 mmの織り目をモデルの実寸で描きます。
                    float2 edge=float2(6.10,4.10)-abs(i.local.xz);
                    float rim=min(edge.x,edge.y);
                    float hem=1.-smoothstep(.051,.058,rim);
                    float stitch=1.-smoothstep(.0015,.003,abs(rim-.044));
                    float middle=abs(frac((i.local.x+.2)/2.+.5)-.5)*2.;
                    float weld=1.-smoothstep(.015,.022,middle);
                    base*=1.-.35*hem-.19*weld+.14*stitch;
                    base*=.95+.05*sin(i.local.x*1.45+i.local.z*1.36);
                } else {
                    float sew=abs(frac(i.uv.x/.86+.5)-.5)*.86;
                    float seam=1.-smoothstep(.0021,.005+min(fwidth(i.uv.x),.03),sew);
                    base*=1.-.14*seam;
                }
                float3 color=base*light*weave*(.89+.11*abs(i.n.y));
                return float4(lerp(color,float3(.004,.027,.091)*weave,doorway*.95),1);
            }
            ENDCG
        }
    }
}
