Shader "Toyosu/OdaibaFirework"
{
    Properties
    {
        _Age ("開花からの秒", Float) = -20
        _Shape ("半径・種類・回転・密度", Vector) = (65,0,0,1)
        _Tint ("星の色", Color) = (1,.46,.16,1)
        _LaunchOrigin ("台船の発射位置", Vector) = (-582,2,-1265,1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent+30" "RenderType"="Transparent" "DisableBatching"="True" }
        Blend One One
        Cull Off
        ZWrite Off
        CGINCLUDE
        #include "UnityCG.cginc"
        float4 _Shape, _Tint, _LaunchOrigin;
        float _Age;
        struct Star { float4 vertex:POSITION; float2 uv:TEXCOORD0; float2 data:TEXCOORD1; UNITY_VERTEX_INPUT_INSTANCE_ID };
        struct Fragment { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float4 light:TEXCOORD1; float3 world:TEXCOORD2; float seed:TEXCOORD3; UNITY_VERTEX_OUTPUT_STEREO };

        /*
         * 空気抵抗・重力・風で移動する星の位置を求めます。
         * 引数は方向（float3）、経過秒、粒ごとの乱数、内芯の係数（float）。返り値は中心からの変位（float3）です。
         */
        float3 travel(float3 direction, float t, float seed, float core)
        {
            t=max(0,t);
            float radius=_Shape.x*(1-exp(-1.15*t))*(.83+.21*seed)*core;
            float gravity=(_Shape.y>1.5 && _Shape.y<2.5)?3.18:1.72;
            return direction*radius+float3(t*t*.53,-t*t*(gravity+.63*seed),t*.83);
        }

        // ----------------------------------------
        /*
         * 昇り尾、芯、放射状の星とその尾を描き、水面では各眼からの鏡像に変換します。
         * 引数は頂点情報（Star）、水面描画指定（float）。返り値は補間情報（Fragment）です。
         */
        Fragment projectStar(Star v, float mirror)
        {
            UNITY_SETUP_INSTANCE_ID(v);
            Fragment o;
            UNITY_INITIALIZE_OUTPUT(Fragment,o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            float3 center=mul(unity_ObjectToWorld,float4(0,0,0,1)).xyz;
            float3 dir=v.vertex.xyz;
            float s=sin(_Shape.z), c=cos(_Shape.z);
            dir.xz=float2(c*dir.x-s*dir.z,s*dir.x+c*dir.z);
            float seed=v.data.x, part=v.data.y;
            float inner=step(.79,seed);
            float isWillow=step(1.5,_Shape.y)*step(_Shape.y,2.5);
            float isFan=step(2.5,_Shape.y);
            // 扇打ちは同じ台船から左右に振る昇り尾で表し、開花後の星は上下を含む全周へ進みます。
            float age=_Age;
            float life=lerp(1.65+seed*1.6,3.6+seed*1.9,isWillow);
            float width=lerp(.86,1.36,inner);
            float3 col=lerp(_Tint.rgb,float3(1,.52,.15),inner*.86);
            float intensity=0;
            float3 p=center;
            float verticalStretch=1;
            float3 tangent=float3(0,1,0);
            float trail=saturate(v.uv.y);
            float kind=part;
            if (part < 1.5)
            {
                float sampleAge=age-(part<.5 ? trail*lerp(.26,1.14,isWillow)*(.76+seed*.46) : 0);
                float core=lerp(1,.40,inner);
                p+=travel(dir,sampleAge,seed,core);
                tangent=travel(dir,sampleAge+.02,seed,core)-travel(dir,sampleAge,seed,core);
                float twinkle=lerp(.62,1.25,smoothstep(-.4,.7,sin(age*(14+seed*10)+seed*170)));
                intensity=step(0,sampleAge)*step(seed,_Shape.w)*(1-smoothstep(life*.57,life,age))*twinkle;
                if(part<.5) { intensity*=pow(1-trail,1.12)*.82; width*=1-.70*trail; }
                else { width*=1.6; intensity*=1.65; }
                col=lerp(col,float3(1,.37,.085),saturate((age-life*.48)/max(life,.1))*.7);
            }
            else if (part < 2.5)
            {
                float t=saturate((age+2.4)/2.4-trail*.14);
                p.y=2+(center.y-2)*(1-(1-t)*(1-t));
                if (isFan>.5) p.xz=lerp(_LaunchOrigin.xz,center.xz,t);
                p.x+=(1-t)*dir.x*9;
                intensity=step(-2.4,age)*(1-step(0,age))*(1-trail)*(.7+.3*cos(age*38));
                width=.85-trail*.46;
                col=float3(1,.44,.105);
            }
            else if(part<3.5)
            {
                width=lerp(3,16,saturate(age*5)); 
                intensity=step(0,age)*exp(-max(age,0)*13)*1.25;
                col=lerp(_Tint.rgb,float3(1,.9,.65),.72);
            }
            else
            {
                float t=max(age,0);
                p+=dir*_Shape.x*.22+float3(t*3,t*1.2,0);
                width=_Shape.x*(.22+.085*t);
                intensity=smoothstep(0,.4,t)*(1-smoothstep(2,6.5,t))*.062;
                col=lerp(float3(.23,.26,.30),_Tint.rgb,exp(-t*.88)*.67);
            }
            if (mirror>.5)
            {
                // 個々の星を映す波面の傾きにはばらつきがあり、水際から手前へ光の筋が広がります。
                float scatter=frac(seed*47.865+dir.z*.66);
                float3 side=normalize(float3(center.z,0,-center.x));
                p.y=-p.y*lerp(.33,1.55,scatter);
                tangent.y=-tangent.y;
                p+=side*(sin(seed*293+p.y*.08+_Time.y*2.2)*9+sin(p.y*.13-_Time.y*3.1)*5);
                width*=lerp(6.5,10.5,scatter);
                verticalStretch=3.1;
                intensity*=part<.5 || part>3.5 ? 0 : .14;
            }
            float3 toCamera=normalize(_WorldSpaceCameraPos-p);
            float3 right=UNITY_MATRIX_V[0].xyz, up=UNITY_MATRIX_V[1].xyz;
            if (part<.5 || (part>1.5 && part<2.5))
            {
                float3 axis=cross(toCamera,tangent);
                right=dot(axis,axis)>.0000001 ? normalize(axis) : right;
                p+=right*v.uv.x*width;
            }
            else p+=(right*v.uv.x+up*(v.uv.y*2-1)*verticalStretch)*width;
            o.pos=mul(UNITY_MATRIX_VP,float4(p,1));
            o.uv=v.uv;
            o.light=float4(col*intensity,kind);
            o.world=p;
            o.seed=seed;
            return o;
        }
        /*
         * 星の中心と尾に滑らかな輝度分布を与え、水面の波紋で反射光を細かく分断します。
         * 引数は補間情報（Fragment）、水面指定（float）。返り値は加算光（float4）です。
         */
        float4 shadeStar(Fragment i,float mirror)
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            float kind=i.light.a;
            float radial=i.uv.x*i.uv.x;
            if ((kind>.5 && kind<1.5) || kind>2.5) radial+=pow(abs(i.uv.y*2-1),2);
            float fall=pow(saturate(1-radial),1.8);
            if(kind>3.5)
            {
                float2 p=i.uv*3.7+i.seed*13;
                float cloud=sin(p.x*4.1+sin(p.y*5.5))+sin(p.y*3.4+.7*cos(p.x*4.3));
                fall*=smoothstep(-1.1,1.7,cloud)*.75;
            }
            if (mirror>.5)
            {
                float3 eye=_WorldSpaceCameraPos;
                float3 water=lerp(eye,i.world,saturate(eye.y/max(.01,eye.y-i.world.y)));
                float r=sin(water.z*3.15+water.x*.82+_Time.y*3.2+2.7*sin(water.x*1.04+_Time.y))*.5+.5;
                float cap=.6+.4*sin(water.z*1.9-water.x*.64-_Time.y*1.8);
                fall*=.018+pow(r,6)*cap*.93;
            }
            return float4(i.light.rgb*fall,0);
        }
        ENDCG
        Pass
        {
            ZTest LEqual
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            Fragment vert(Star v) { return projectStar(v,0); }
            float4 frag(Fragment i):SV_Target { return shadeStar(i,0); }
            ENDCG
        }
        Pass
        {
            Stencil { Ref 32 ReadMask 32 Comp Equal }
            ZTest Always
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            Fragment vert(Star v) { return projectStar(v,1); }
            float4 frag(Fragment i):SV_Target { return shadeStar(i,1); }
            ENDCG
        }
    }
}
