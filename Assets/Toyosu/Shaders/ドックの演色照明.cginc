#ifndef TOYOSU_DOCK_LIGHT_INCLUDED
#define TOYOSU_DOCK_LIGHT_INCLUDED

float _ToyosuDockClock;

/*
 * 機能：走行動画の青紫・赤・橙への連続変化を、クレーンと水面で同じ時刻から求めます。
 * 引数はありません。返り値（half3）は画面表示用のガンマ色です。
 * 撮影用の時計は秒数に１を足して指定し、既定の０では通常の経過秒を使用します。
 */
half3 ToyosuDockColor()
{
    float t = fmod(_ToyosuDockClock > 0 ? _ToyosuDockClock - 1 : _Time.y, 32.0);
    half3 blue = half3(.35, .38, 1.0);
    half3 red = half3(.99, .23, .18);
    half3 amber = half3(1.0, .52, .16);
    half3 color = lerp(blue, red, smoothstep(4., 8., t));
    color = lerp(color, amber, smoothstep(11., 16., t));
    return lerp(color, blue, smoothstep(22., 30., t));
}

#endif
