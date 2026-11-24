using System.IO;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.Udon;
using static ToyosuShowPanel;

/// <summary>柵に取り付けた動画盤に、上映を操作する世界空間のプレイヤーを組み立てます。</summary>
internal static class ToyosuPlayerPanel
{
    const string Icons="Assets/Toyosu/上映/プレイヤー操作記号.png";
    static readonly Color32 Base=new Color32(15,27,42,255), Rail=new Color32(54,75,93,255);
    static readonly Color32 ControlFace=new Color32(35,56,76,255), Well=new Color32(9,20,33,255);
    static readonly Color32 Light=new Color32(237,245,250,255), Dim=new Color32(167,189,205,255), Teal=new Color32(110,225,215,255);

    /// <summary>
    /// 再生・停止・位置・手元音量・URL入力を並べ、ワールド全体の同期装置へ接続します。
    /// 引数 canvas（RectTransform）は1080×456の動画盤、font（Font）は書体、worldRoot（Transform）はワールド親、
    /// screen（MeshRenderer）は空の上映面です。返り値はvoidです。
    /// </summary>
    internal static void Build(RectTransform canvas,Font font,Transform worldRoot,MeshRenderer screen)
    {
        var atlas=AssetDatabase.LoadAssetAtPath<Texture2D>(Icons);
        if (!atlas) throw new FileNotFoundException("プレイヤー用の操作記号が見つかりません。",Icons);
        Paint(canvas,"動画操作面",14,12,1052,432,Base);
        Paint(canvas,"見出し区切り",48,87,984,2,Rail);
        Icon(canvas,atlas,0,48,27,46,46,Teal);
        var title=Label(canvas,font,"海上ビデオプレイヤー",109,18,640,60,43,Light);
        title.fontStyle=FontStyle.Bold;
        Paint(canvas,"再生状態枠",800,28,232,44,ControlFace);
        Paint(canvas,"状態の目印",819,44,10,10,Teal);
        var state=Label(canvas,font,"待機中",846,28,166,44,24,Teal);
        state.name="上映の状態表示";

        // ----------------------------------------

        var entry=Surface(canvas,"動画のURL",48,105,770,70,Rail);
        Paint(entry.transform,"入力欄の地",2,2,766,66,Well);
        Icon(entry.transform,atlas,1,14,16,38,38,Dim);
        var input=entry.gameObject.AddComponent<VRCUrlInputField>();
        input.targetGraphic=entry;
        var fieldText=Label(entry.transform,font,"",69,2,684,66,30,Light);
        var placeholder=Label(entry.transform,font,"YouTube・動画URLを入力",69,2,684,66,29,Dim);
        input.textComponent=fieldText; input.placeholder=placeholder;
        input.lineType=VRCUrlInputField.LineType.SingleLine; input.customCaretColor=true;
        input.caretColor=Teal; input.selectionColor=new Color32(67,130,150,185); input.navigation=NoKeys();
        var load=ButtonFace(canvas,"URLを読み込む",830,105,202,70,new Color32(44,91,105,255));
        Caption(load.transform,font,"読み込む",0,0,202,70,30,Light);
        Label(canvas,font,"再生位置",48,181,250,36,21,Dim);
        var time=Label(canvas,font,"0:00 / --:--",567,177,465,42,27,Light);
        time.name="再生時間";time.alignment=TextAnchor.MiddleRight;
        var seek=RailControl(canvas,"動画の再生位置",48,214,984,43,6,20);
        seek.interactable=false;

        // ----------------------------------------

        var toggle=ButtonFace(canvas,"再生と一時停止",48,269,235,72,Teal);
        var playIcon=Icon(toggle.transform,atlas,2,20,18,39,36,Well);
        var pauseIcon=Icon(toggle.transform,atlas,3,20,18,39,36,Well);
        pauseIcon.SetActive(false);
        var toggleText=Caption(toggle.transform,font,"再生",65,0,154,72,30,Well);
        var stop=ButtonFace(canvas,"動画を停止",295,269,146,72,ControlFace);
        Icon(stop.transform,atlas,4,13,22,29,29,Light);
        Caption(stop.transform,font,"停止",48,0,86,72,28,Light);
        var back=ButtonFace(canvas,"10秒前へ",453,269,100,72,ControlFace);
        Caption(back.transform,font,"-10秒",0,0,100,72,25,Light);
        var ahead=ButtonFace(canvas,"10秒先へ",563,269,100,72,ControlFace);
        Caption(ahead.transform,font,"＋10秒",0,0,100,72,25,Light);
        back.interactable=false; ahead.interactable=false;
        Paint(canvas,"音量区切り",684,274,2,62,Rail);
        Icon(canvas,atlas,5,704,270,30,30,Dim);
        Label(canvas,font,"手元の音量",744,265,168,38,22,Dim);
        var volumeText=Label(canvas,font,"76%",927,263,100,40,24,Teal);
        volumeText.alignment=TextAnchor.MiddleRight;
        var volume=RailControl(canvas,"この端末の音量",705,301,327,41,6,16);
        volume.value=.76f;

        // ----------------------------------------

        Paint(canvas,"下部の区切り",48,363,984,2,Rail);
        var status=Label(canvas,font,"上映する動画のURLを入力してください。",48,373,984,58,23,Dim);
        status.name="動画の状態";
        var deck=ToyosuVideoDeck.Build(worldRoot,screen,input,status);
        deck.speaker=deck.GetComponentInChildren<AudioSource>();
        deck.seek=seek; deck.volume=volume; deck.timeText=time; deck.volumeText=volumeText;
        deck.playSymbol=playIcon; deck.pauseSymbolObject=pauseIcon; deck.transportText=toggleText; deck.stateText=state;
        deck.backButton=back; deck.forwardButton=ahead;
        UdonSharpEditorUtility.CopyProxyToUdon(deck);EditorUtility.SetDirty(deck);
        UdonBehaviour udon=UdonSharpEditorUtility.GetBackingUdonBehaviour(deck);
        Wire(load,udon,nameof(ToyosuVideoController.PlayInput));
        Wire(toggle,udon,nameof(ToyosuVideoController.TogglePlayback));
        Wire(stop,udon,nameof(ToyosuVideoController.StopPlayback));
        Wire(back,udon,nameof(ToyosuVideoController.BackTen));
        Wire(ahead,udon,nameof(ToyosuVideoController.ForwardTen));
        UnityEventTools.AddStringPersistentListener(seek.onValueChanged,udon.SendCustomEvent,nameof(ToyosuVideoController.SeekChanged));
        UnityEventTools.AddStringPersistentListener(volume.onValueChanged,udon.SendCustomEvent,nameof(ToyosuVideoController.VolumeChanged));
    }

    /// <summary>
    /// タッチ対象を覆わない静的な面を配置します。
    /// 引数 parent（Transform）、name（string）、位置と寸法x・y・w・h（float）、color（Color）は面の設定です。返り値はImageです。
    /// </summary>
    static Image Paint(Transform parent,string name,float x,float y,float w,float h,Color color)
    {
        var image=Surface(parent,name,x,y,w,h,color);image.raycastTarget=false;return image;
    }

    /// <summary>
    /// 白抜き記号のアトラスを使用する位置へ着色して表示します。
    /// 引数 parent（Transform）、atlas（Texture2D）、cell（int）、位置と寸法x・y・w・h（float）、color（Color）。返り値は記号のGameObjectです。
    /// </summary>
    static GameObject Icon(Transform parent,Texture2D atlas,int cell,float x,float y,float w,float h,Color color)
    {
        var image=Area(parent,"操作記号 "+cell,x,y,w,h).gameObject.AddComponent<RawImage>();
        image.texture=atlas;image.uvRect=new Rect(cell/6f,0,1/6f,1);image.color=color;image.raycastTarget=false;
        return image.gameObject;
    }

    /// <summary>
    /// ボタンの中心に操作名を置きます。
    /// 引数 parent（Transform）、font（Font）、name（string）、位置寸法x・y・w・h（float）、size（int）、color（Color）。返り値はTextです。
    /// </summary>
    static Text Caption(Transform parent,Font font,string name,float x,float y,float w,float h,int size,Color color)
    {
        var text=Label(parent,font,name,x,y,w,h,size,color);text.alignment=TextAnchor.MiddleCenter;return text;
    }

    /// <summary>
    /// キーボードによる意図しないフォーカス移動を抑えます。引数はありません。返り値はNavigationです。
    /// </summary>
    static Navigation NoKeys() { return new Navigation{mode=Navigation.Mode.None}; }

    /// <summary>
    /// 視線や指が重なったときに明るさが変わる操作ボタンを作ります。
    /// 引数 parent（Transform）、name（string）、位置寸法x・y・w・h（float）、color（Color）。返り値はButtonです。
    /// </summary>
    static Button ButtonFace(Transform parent,string name,float x,float y,float w,float h,Color color)
    {
        var image=Surface(parent,name,x,y,w,h,color);
        var button=image.gameObject.AddComponent<Button>();
        button.targetGraphic=image;button.navigation=NoKeys();var c=button.colors;
        c.highlightedColor=new Color(1.16f,1.16f,1.13f);c.pressedColor=new Color(.71f,.82f,.85f);
        c.disabledColor=new Color(.68f,.68f,.68f,1);button.colors=c;
        return button;
    }

    /// <summary>
    /// 太い透明の当たり範囲と細い再生位置の線、可動つまみを持つスライダーを作ります。
    /// 引数 parent（Transform）、name（string）、位置寸法x・y・w・h（float）、thickness・knob（float）は線とつまみの寸法です。返り値はSliderです。
    /// </summary>
    static Slider RailControl(Transform parent,string name,float x,float y,float w,float h,float thickness,float knob)
    {
        var area=Surface(parent,name,x,y,w,h,Color.clear);
        var line=Paint(area.transform,"トラック",knob/2,(h-thickness)/2,w-knob,thickness,Rail);
        var fill=Paint(line.transform,"進み具合",0,0,0,thickness,Teal).rectTransform;
        fill.pivot=new Vector2(0,.5f);fill.sizeDelta=Vector2.zero;fill.anchoredPosition=Vector2.zero;
        var move=Area(area.transform,"つまみの範囲",knob/2,0,w-knob,h);
        var handle=Paint(move,"つまみ",0,0,knob,knob,Light);
        var rt=handle.rectTransform;
        rt.anchorMin=rt.anchorMax=new Vector2(0,.5f);rt.pivot=new Vector2(.5f,.5f);rt.anchoredPosition=Vector2.zero;
        // Sliderは割り当てた矩形の両軸を更新するため、つまみの縦寸法を全高からの差で指定する。
        rt.sizeDelta=new Vector2(knob,knob-h);
        var slider=area.gameObject.AddComponent<Slider>();
        slider.navigation=NoKeys();slider.targetGraphic=handle;slider.fillRect=fill;slider.handleRect=rt;
        slider.minValue=0;slider.maxValue=1;slider.direction=Slider.Direction.LeftToRight;
        return slider;
    }
}
