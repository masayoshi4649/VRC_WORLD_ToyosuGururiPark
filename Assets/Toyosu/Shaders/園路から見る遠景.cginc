#ifndef TOYOSU_PARK_VIEW_INCLUDED
#define TOYOSU_PARK_VIEW_INCLUDED

/*
 * 先端で撮影した対岸写真の使用量を、観察者の撮影地からの距離で求めます。
 * 引数 eye（float2）は観察位置の東距・北距です。返り値（float）は写真の不透明度係数です。
 */
float ToyosuHorizonWeight(float2 eye)
{
    return 1.0 - smoothstep(75.0, 290.0, length(eye));
}

// ----------------------------------------
/*
 * 実測園路の位置で重複する遠景地盤を取り除きます。
 * 引数 plan（float2）は地物の東距・北距、mask（sampler2D）は測量帯のマスクです。返り値はありません。
 */
void ToyosuClipNorthGround(float2 plan, sampler2D mask)
{
    float2 uv = (float2(dot(plan,float2(.77,.638)),dot(plan,float2(.638,-.77))) + float2(32,16)) / float2(2048,128);
    if (all(uv >= 0) && all(uv <= 1)) clip(.5 - tex2D(mask,uv).r);
}
#endif
