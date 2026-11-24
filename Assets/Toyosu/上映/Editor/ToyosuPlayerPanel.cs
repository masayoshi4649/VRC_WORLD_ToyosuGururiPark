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
    /// 引数 canvas・entryCanvas・list（RectTransform）は操作・入力・一覧の各盤、font（Font）は書体、worldRoot（Transform）は親、
    /// screen（MeshRenderer）は上映面、roomId（int）は屋外0・室1/2です。返り値（ToyosuVideoController）は同期装置です。
    /// </summary>
    internal static ToyosuVideoController Build(RectTransform canvas,RectTransform entryCanvas,RectTransform list,Font font,Transform worldRoot,MeshRenderer screen,int roomId)
    {
        var atlas=AssetDatabase.LoadAssetAtPath<Texture2D>(Icons);
        if (!atlas) throw new FileNotFoundException("プレイヤー用の操作記号が見つかりません。",Icons);
        var titleFont=AssetDatabase.LoadAssetAtPath<Font>("Assets/Toyosu/談話室/名簿用ゴシック.ttf");
        if (!titleFont) throw new FileNotFoundException("動画タイトルを表示する書体が見つかりません。");
        Paint(canvas,"動画操作面",14,12,1052,432,Base);
        Paint(canvas,"見出し区切り",48,87,984,2,Rail);
        Icon(canvas,atlas,0,48,27,46,46,Teal);
        var title=Label(canvas,font,roomId==0 ? "海上ビデオプレイヤー" : "テント "+roomId+"　ビデオプレイヤー",109,18,672,60,41,Light);
        title.fontStyle=FontStyle.Bold;
        Paint(canvas,"再生状態枠",800,28,232,44,ControlFace);
        Paint(canvas,"状態の目印",819,44,10,10,Teal);
        var state=Label(canvas,font,"待機中",846,28,166,44,24,Teal);
        state.name="上映の状態表示";

        // ----------------------------------------

        Paint(entryCanvas,"入力盤の地",14,12,1052,432,Base);
        var addTitle=Label(entryCanvas,font,"プレイリスト",48,18,420,62,42,Light);
        addTitle.fontStyle=FontStyle.Bold;
        var count=Label(entryCanvas,font,"0 曲",464,24,204,50,30,Teal);
        count.alignment=TextAnchor.MiddleRight;
        var open=ButtonFace(entryCanvas,"個人用プレイリストを開閉",710,20,322,62,Teal);
        var popupToggle=Caption(open.transform,font,"リストを開く",0,0,322,62,30,Well);
        Paint(entryCanvas,"見出し区切り",48,88,984,2,Rail);
        var entry=Surface(entryCanvas,"動画のURL",48,103,740,65,Rail);
        Paint(entry.transform,"入力欄の地",2,2,736,61,Well);
        Icon(entry.transform,atlas,1,16,13,40,40,Dim);
        var input=entry.gameObject.AddComponent<VRCUrlInputField>();
        input.targetGraphic=entry;
        var fieldText=Label(entry.transform,font,"",74,2,652,61,30,Light);
        var placeholder=Label(entry.transform,font,"YouTube・動画URLを入力",74,2,652,61,29,Dim);
        input.textComponent=fieldText; input.placeholder=placeholder;
        input.lineType=VRCUrlInputField.LineType.SingleLine; input.customCaretColor=true;
        input.caretColor=Teal; input.selectionColor=new Color32(67,130,150,185); input.navigation=NoKeys();
        var load=ButtonFace(entryCanvas,"再生リストに追加",801,103,231,65,ControlFace);
        Caption(load.transform,font,"追加",0,0,231,65,30,Light);
        var titleBox=Surface(entryCanvas,"曲名の入力欄",48,179,740,65,Rail);
        Paint(titleBox.transform,"曲名欄の地",2,2,736,61,Well);
        var titleInput=titleBox.gameObject.AddComponent<InputField>();
        titleInput.targetGraphic=titleBox;
        titleInput.textComponent=Label(titleBox.transform,titleFont,"",16,2,706,61,28,Light);
        titleInput.placeholder=Label(titleBox.transform,font,"曲名（任意）",16,2,706,61,28,Dim);
        titleInput.lineType=InputField.LineType.SingleLine;
        titleInput.customCaretColor=true; titleInput.caretColor=Teal;
        titleInput.characterLimit=96; titleInput.navigation=NoKeys();
        var rename=ButtonFace(entryCanvas,"選択した曲の名前を変更",801,179,231,65,ControlFace);
        Caption(rename.transform,font,"選択曲に適用",0,0,231,65,26,Light);
        var entryStatus=Label(entryCanvas,font,"",48,368,984,54,23,Dim);

        // ----------------------------------------
        Label(canvas,font,"再生位置",48,102,250,43,26,Dim);
        var time=Label(canvas,font,"0:00 / --:--",567,100,465,48,30,Light);
        time.name="再生時間";time.alignment=TextAnchor.MiddleRight;
        var seek=RailControl(canvas,"動画の再生位置",48,153,984,48,8,24);
        seek.interactable=false;

        // ----------------------------------------

        var toggle=ButtonFace(canvas,"再生と一時停止",48,214,235,80,Teal);
        var playIcon=Icon(toggle.transform,atlas,2,20,18,39,36,Well);
        var pauseIcon=Icon(toggle.transform,atlas,3,20,18,39,36,Well);
        pauseIcon.SetActive(false);
        var toggleText=Caption(toggle.transform,font,"再生",65,0,154,72,30,Well);
        var stop=ButtonFace(canvas,"動画を停止",295,214,146,80,ControlFace);
        Icon(stop.transform,atlas,4,13,22,29,29,Light);
        Caption(stop.transform,font,"停止",48,0,86,72,28,Light);
        Button sizeButton=null; Text sizeText=null;
        if (roomId==0)
        {
            sizeButton=ButtonFace(canvas,"上映サイズを切替",453,214,236,80,ControlFace);
            sizeText=Caption(sizeButton.transform,font,"遠方大画面へ",0,0,236,80,28,Light);
        }
        float x=roomId==0 ? 717 : 472;
        Icon(canvas,atlas,5,x,217,31,31,Dim);
        Label(canvas,font,"手元の音量",x+40,211,190,42,25,Dim);
        var volumeText=Label(canvas,font,"76%",927,210,105,46,27,Teal);
        volumeText.alignment=TextAnchor.MiddleRight;
        var volume=RailControl(canvas,"この端末の音量",x,261,1032-x,47,6,20);
        volume.value=.76f;

        // ----------------------------------------

        Paint(canvas,"下部の区切り",48,363,984,2,Rail);
        var status=Label(canvas,font,"動画URLを入力してリストに追加してください。",48,373,984,58,23,Dim);
        status.name="動画の状態";
        var deck=ToyosuVideoDeck.Build(worldRoot,screen,input,status,roomId);
        deck.speaker=deck.GetComponentInChildren<AudioSource>();
        deck.seek=seek; deck.volume=volume; deck.timeText=time; deck.volumeText=volumeText;
        deck.playSymbol=playIcon; deck.pauseSymbolObject=pauseIcon; deck.transportText=toggleText; deck.stateText=state;
        deck.sizeText=sizeText; deck.entryStatus=entryStatus; deck.pageText=count; deck.popupToggleText=popupToggle;
        deck.titleInput=titleInput;
        var nowPlaying=Area(canvas,"再生中の曲名",453,305,579,49);
        nowPlaying.gameObject.AddComponent<RectMask2D>();
        deck.nowTitle=Label(nowPlaying,titleFont,"",0,0,579,49,25,Light);
        deck.nowTitle.horizontalOverflow=HorizontalWrapMode.Overflow;
        UdonBehaviour udon=UdonSharpEditorUtility.GetBackingUdonBehaviour(deck);
        QueueButton(canvas,font,udon,"前",48,304,186,50,nameof(ToyosuVideoController.PreviousTrack));
        QueueButton(canvas,font,udon,"次",245,304,186,50,nameof(ToyosuVideoController.NextTrack));
        deck.repeatText=ModeButton(entryCanvas,font,udon,"リピート：オフ",48,nameof(ToyosuVideoController.CycleRepeat));
        deck.shuffleText=ModeButton(entryCanvas,font,udon,"ランダム：オフ",381,nameof(ToyosuVideoController.ToggleShuffle));
        deck.bgmText=ModeButton(entryCanvas,font,udon,"画面：オン",714,nameof(ToyosuVideoController.ToggleBgm));
        BuildQueue(list,titleFont,deck,udon);
        UdonSharpEditorUtility.CopyProxyToUdon(deck);EditorUtility.SetDirty(deck);
        Wire(load,udon,nameof(ToyosuVideoController.AddInput));
        Wire(rename,udon,nameof(ToyosuVideoController.RenameSelected));
        Wire(open,udon,nameof(ToyosuVideoController.TogglePopup));
        Wire(toggle,udon,nameof(ToyosuVideoController.TogglePlayback));
        Wire(stop,udon,nameof(ToyosuVideoController.StopPlayback));
        if (sizeButton) Wire(sizeButton,udon,nameof(ToyosuVideoController.ToggleScreenSize));
        UnityEventTools.AddStringPersistentListener(seek.onValueChanged,udon.SendCustomEvent,nameof(ToyosuVideoController.SeekChanged));
        UnityEventTools.AddStringPersistentListener(volume.onValueChanged,udon.SendCustomEvent,nameof(ToyosuVideoController.VolumeChanged));
        return deck;
    }

    // ----------------------------------------

    /// <summary>
    /// 本人だけが開く浮遊リストに縦スクロールと曲ごとの操作を配置します。
    /// 引数 canvas（RectTransform）は浮遊面、font（Font）は書体、deck（ToyosuVideoController）とudon（UdonBehaviour）は接続先です。返り値はvoidです。
    /// </summary>
    static void BuildQueue(RectTransform canvas,Font font,ToyosuVideoController deck,UdonBehaviour udon)
    {
        deck.popupRoot=canvas.gameObject;
        Paint(canvas,"浮遊表示の縁",0,0,1080,770,new Color32(47,135,151,235));
        Paint(canvas,"選曲面",3,3,1074,764,new Color32(8,24,39,247));
        Paint(canvas,"見出しの発光線",3,3,349,5,Teal);
        Paint(canvas,"下端の発光線",835,762,242,5,Teal);
        var title=Label(canvas,font,"プレイリスト",44,22,655,62,42,Light);
        title.fontStyle=FontStyle.Bold;
        QueueButton(canvas,font,udon,"閉じる",864,22,172,62,nameof(ToyosuVideoController.ClosePopup));
        Paint(canvas,"見出しの区切り",44,96,992,2,Rail);

        // ----------------------------------------
        var viewport=Surface(canvas,"縦にスクロールする曲一覧",44,113,927,448,Well);
        viewport.gameObject.AddComponent<RectMask2D>();
        var content=Area(viewport.transform,"登録した曲",0,0,927,0);
        var scroll=viewport.gameObject.AddComponent<ScrollRect>();
        scroll.viewport=viewport.rectTransform;
        scroll.content=content;
        scroll.horizontal=false; scroll.vertical=true;
        scroll.movementType=ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity=43f;
        var track=Surface(canvas,"一覧のスクロールバー",980,113,56,448,ControlFace);
        var travel=Area(track.transform,"つまみの可動域",7,6,42,436);
        var thumb=Surface(travel,"現在位置",0,0,42,0,Teal);
        thumb.rectTransform.anchorMin=Vector2.zero; thumb.rectTransform.anchorMax=Vector2.one;
        thumb.rectTransform.pivot=new Vector2(.5f,.5f);
        thumb.rectTransform.sizeDelta=Vector2.zero; thumb.rectTransform.anchoredPosition=Vector2.zero;
        var bar=track.gameObject.AddComponent<Scrollbar>();
        bar.navigation=NoKeys(); bar.handleRect=thumb.rectTransform; bar.targetGraphic=thumb;
        bar.direction=Scrollbar.Direction.BottomToTop;
        scroll.verticalScrollbar=bar; deck.popupScroll=scroll;

        // ----------------------------------------
        deck.popupRows=new Text[64];
        deck.popupMarks=new Text[deck.popupRows.Length];
        deck.popupButtons=new Button[deck.popupRows.Length];
        for (int r=0;r<deck.popupRows.Length;r++)
        {
            var row=ButtonFace(content,"選曲 "+(r+1),2,3+r*56,923,51,r%2==0 ? ControlFace : Base);
            var number=Label(row.transform,font,(r+1).ToString("00"),8,0,48,51,25,Light);
            number.name="曲順"; number.alignment=TextAnchor.MiddleCenter;
            var marks=Label(row.transform,font,"",59,0,59,51,23,Teal);
            marks.name="選択と再生"; marks.horizontalOverflow=HorizontalWrapMode.Overflow;
            var text=Label(row.transform,font,"",122,0,794,51,26,Light);
            text.name="曲名"; text.horizontalOverflow=HorizontalWrapMode.Overflow;
            text.verticalOverflow=VerticalWrapMode.Overflow;
            // 改行なしの長い曲名は一行で組み、一覧の既存マスクで表示欄の右端を切り取る。
            var relay=row.gameObject.AddUdonSharpComponent<ToyosuVideoRow>();
            relay.deck=deck; relay.index=r;
            UdonSharpEditorUtility.CopyProxyToUdon(relay);
            Wire(row,UdonSharpEditorUtility.GetBackingUdonBehaviour(relay),nameof(ToyosuVideoRow.Choose));
            deck.popupRows[r]=text; deck.popupMarks[r]=marks; deck.popupButtons[r]=row;
            row.gameObject.SetActive(false);
        }
        var detail=Area(canvas,"選択した曲名の表示枠",44,580,647,66);
        detail.gameObject.AddComponent<RectMask2D>();
        deck.selectedText=Label(detail,font,"動画URLを追加してください",0,0,647,66,23,Dim);
        deck.selectedText.alignment=TextAnchor.UpperLeft;
        deck.selectedText.verticalOverflow=VerticalWrapMode.Overflow;
        var display=QueueButton(canvas,font,udon,"画面：リスト設定",700,582,336,62,nameof(ToyosuVideoController.CycleSelectedPicture));
        deck.selectedPictureText=display.GetComponentInChildren<Text>();
        Paint(canvas,"操作の区切り",44,655,992,2,Rail);
        deck.chooseButton=QueueButton(canvas,font,udon,"選んだ曲を再生",44,672,322,66,nameof(ToyosuVideoController.PlaySelected),true);
        QueueButton(canvas,font,udon,"上へ移動",380,672,207,66,nameof(ToyosuVideoController.MoveEarlier));
        QueueButton(canvas,font,udon,"下へ移動",601,672,207,66,nameof(ToyosuVideoController.MoveLater));
        deck.removeButton=QueueButton(canvas,font,udon,"削除",822,672,214,66,nameof(ToyosuVideoController.RemoveSelected));
        canvas.gameObject.SetActive(false);
    }

    /// <summary>
    /// プレイリストの再生設定を切り替えるボタンを固定盤に生成します。
    /// 引数 canvas（Transform）は固定盤、font（Font）は書体、udon（UdonBehaviour）は接続先、caption・method（string）は初期表示と操作名、
    /// x（float）は左端です。返り値は状態表示（Text）です。
    /// </summary>
    static Text ModeButton(Transform canvas,Font font,UdonBehaviour udon,string caption,float x,string method)
    {
        var button=QueueButton(canvas,font,udon,caption,x,259,318,78,method);
        return button.GetComponentInChildren<Text>();
    }

    /// <summary>
    /// 選曲用のボタンとイベントを同時に生成します。
    /// 引数 canvas（Transform）、font（Font）、udon（UdonBehaviour）、caption・method（string）、x・y・w・h（float）、primary（bool）。返り値はButtonです。
    /// </summary>
    static Button QueueButton(Transform canvas,Font font,UdonBehaviour udon,string caption,float x,float y,float w,float h,string method,bool primary=false)
    {
        var face=ButtonFace(canvas,caption,x,y,w,h,primary ? Teal : ControlFace);
        Caption(face.transform,font,caption,0,0,w,h,25,primary ? Well : Light);
        Wire(face,udon,method); return face;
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
