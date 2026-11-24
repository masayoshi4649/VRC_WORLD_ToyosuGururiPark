using System;
using UdonSharp;
using UnityEngine;
using VRC.SDK3.StringLoading;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

/// <summary>受け取ったYouTubeの動画ページを直接読み、登録番号に対応する正式名を知らせます。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ToyosuVideoTitles : UdonSharpBehaviour
{
    public ToyosuVideoController deck;
    private int[] slots=new int[64], preferred=new int[64], tried=new int[64], cached=new int[64];
    private string[] codes=new string[64], labels=new string[64];
    private int active, cursor;
    private VRCUrl source=VRCUrl.Empty;
    private string expected="";
    private float nextCheck, deadline;
    private bool pending;
    public int lastDownloadCode;
    public string lastReadState="待機";

    /// <summary>
    /// 投稿者か一覧を開いた人の端末も、まだ正式名のない曲を取得候補にします。引数 id（int）は登録番号です。返り値はvoidです。
    /// </summary>
    public void Prefer(int id) { if(id>0) { int slot=Slot(id); if(slot>=0) preferred[slot]=id; nextCheck=0; } }

    /// <summary>
    /// 生存する登録に一つずつ記憶場所を割り当て、削除された登録の領域だけを再利用します。
    /// 引数 id（int）は登録番号です。返り値（int）は場所または−1です。
    /// </summary>
    private int Slot(int id)
    {
        int found=Array.IndexOf((Array)slots,id);
        if(found>=0) return found;
        int free=Array.IndexOf((Array)slots,0);
        if(free<0 && deck)
        {
            for(int i=0;i<slots.Length;i++)
                if(Array.IndexOf((Array)deck.entryIds,slots[i])<0) { free=i; break; }
        }
        if(free>=0) { slots[free]=id; preferred[free]=0; tried[free]=0; cached[free]=0; }
        return free;
    }

    /// <summary>
    /// 所有者またはその曲を操作した人だけが元サイトを調べ、三エリアで読込間隔を共有します。引数はありません。返り値はvoidです。
    /// </summary>
    private void Update()
    {
        float now=Time.realtimeSinceStartup;
        if(now<nextCheck || !deck || !Utilities.IsValid(Networking.LocalPlayer)) return;
        nextCheck=now+1.25f;
        if(pending)
        {
            if(now<deadline) return;
            pending=false; lastDownloadCode=0; lastReadState="応答の時間切れ";
            Debug.Log("[豊洲動画題名] "+lastReadState+" 登録 "+active);
        }
        if(deck.loadGate && now<deck.loadGate.nextTitleRead) return;
        bool owner=Networking.IsOwner(deck.gameObject);
        int count=deck.entryIds.Length;
        for(int n=0;n<count;n++)
        {
            int index=(cursor+n)%count, id=deck.entryIds[index], slot=Slot(id);
            if(slot<0) continue;
            if((!owner && preferred[slot]!=id) || tried[slot]==id || deck.OfficialTitleAt(index)!="") continue;
            Prepare(id,deck.entries[index].Get()); string code=codes[slot];
            if(code=="") { tried[slot]=id; continue; }
            active=id; source=deck.entries[index]; expected=code; tried[slot]=id; pending=true;
            deadline=now+42f; lastReadState="取得中";
            cursor=(index+1)%count;
            if(deck.loadGate) deck.loadGate.nextTitleRead=now+5.3f;
            // 入力された動画ページのVRCUrlをそのまま渡します。
            VRCStringDownloader.LoadUrl(source,(IUdonEventReceiver)this);
            return;
        }
    }

    /// <summary>
    /// 元ページの動画IDと登録番号を照らし合わせて正式なタイトルを配信します。引数 result（IVRCStringDownload）はSDKの応答です。返り値はvoidです。
    /// </summary>
    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
        if(!pending || (result.Url.Get()!=source.Get() && VideoCode(result.Url.Get())!=expected)) return;
        pending=false;
        string title=Extract(result.Result,expected);
        lastDownloadCode=200; lastReadState=title!="" ? "正式名を取得" : "ページに正式名がありません";
        Debug.Log("[豊洲動画題名] "+lastReadState+" 登録 "+active);
        if(title!="") deck.OfferTitle(active,expected,title);
    }

    /// <summary>
    /// 取得できなかった場合も識別できる表示を残し、次の曲へ移ります。引数 result（IVRCStringDownload）はSDKの応答です。返り値はvoidです。
    /// </summary>
    public override void OnStringLoadError(IVRCStringDownload result)
    {
        if(!pending || (result.Url.Get()!=source.Get() && VideoCode(result.Url.Get())!=expected)) return;
        pending=false; lastDownloadCode=result.ErrorCode; lastReadState="SDKの読込失敗";
        Debug.Log("[豊洲動画題名] "+lastReadState+" 応答 "+lastDownloadCode+" 登録 "+active);
    }

    // ----------------------------------------

    /// <summary>
    /// 一つの登録についてIDと代替表示を初回だけ用意します。引数 id（int）は登録番号、link（string）は元URLです。返り値はvoidです。
    /// </summary>
    private void Prepare(int id,string link)
    {
        int slot=Slot(id);
        if(slot<0 || cached[slot]==id) return;
        cached[slot]=id; codes[slot]=VideoCode(link); labels[slot]=codes[slot]!="" ? "YouTube ・ "+codes[slot] : FileLabel(link);
    }

    /// <summary>
    /// タイトルが得られるまでの人が判別できる名前を取り出します。引数 id（int）は登録番号、link（string）は元URLです。返り値は代替名（string）です。
    /// </summary>
    public string Fallback(int id,string link) { Prepare(id,link); int slot=Slot(id); return slot<0 ? FileLabel(link) : labels[slot]; }

    /// <summary>
    /// 厳密な公式ホストのwatch・shorts・live・embed・短縮リンクから11文字のIDだけを取ります。引数 link（string）はURLです。返り値（string）はID、対象外なら空です。
    /// </summary>
    public string VideoCode(string link)
    {
        if(string.IsNullOrEmpty(link) || !link.StartsWith("https://",StringComparison.OrdinalIgnoreCase)) return "";
        int slash=link.IndexOf('/',8);
        if(slash<0) return "";
        string host=link.Substring(8,slash-8).ToLowerInvariant();
        string path=link.Substring(slash);
        int start=-1;
        if(host=="youtu.be" || host=="www.youtu.be") start=1;
        else if(host=="www.youtube.com" || host=="youtube.com" || host=="m.youtube.com" || host=="music.youtube.com" || host=="www.youtube-nocookie.com")
        {
            if(path.StartsWith("/shorts/")) start=8;
            else if(path.StartsWith("/live/")) start=6;
            else if(path.StartsWith("/embed/")) start=7;
            else if(path.StartsWith("/watch?"))
            {
                int fragment=path.IndexOf('#'); if(fragment>=0) path=path.Substring(0,fragment);
                if(path.StartsWith("/watch?v=")) start=9;
                else { int key=path.IndexOf("&v=",StringComparison.Ordinal); if(key>=0) start=key+3; }
            }
        }
        if(start<0 || start+11>path.Length) return "";
        if(path.Length>start+11 && "?&#/".IndexOf(path[start+11])<0) return "";
        string id=path.Substring(start,11);
        for(int i=0;i<11;i++)
        {
            char c=id[i];
            if(!(c>='A' && c<='Z') && !(c>='a' && c<='z') && !(c>='0' && c<='9') && c!='_' && c!='-') return "";
        }
        return id;
    }

    /// <summary>
    /// 直接動画にはファイル名と配信元を示し、クエリだけ異なる登録も識別します。引数 link（string）はURLです。返り値は代替名（string）です。
    /// </summary>
    private string FileLabel(string link)
    {
        int scheme=link.IndexOf("://",StringComparison.Ordinal);
        int begin=scheme<0 ? 0 : scheme+3, end=link.Length;
        int query=link.IndexOf('?'), fragment=link.IndexOf('#');
        if(query>=0) end=Mathf.Min(end,query); if(fragment>=0) end=Mathf.Min(end,fragment);
        string bare=link.Substring(0,end); int slash=bare.IndexOf('/',Mathf.Min(begin,bare.Length));
        string host=slash<0 ? bare.Substring(Mathf.Min(begin,end)) : bare.Substring(begin,slash-begin);
        int user=host.LastIndexOf('@'); if(user>=0) host=host.Substring(user+1);
        string file=slash>=0 ? bare.Substring(bare.LastIndexOf('/')+1) : "";
        file=Safe(DecodePath(file),90); host=Safe(host,48);
        int dot=file.LastIndexOf('.');
        if(dot>0)
        {
            string extension=file.Substring(dot).ToLowerInvariant();
            if(extension==".mp4" || extension==".webm" || extension==".mov" || extension==".mp3" || extension==".mkv" || extension==".ogg" || extension==".m3u8")
                file=file.Substring(0,dot);
        }
        string label=file!="" ? file : (host!="" ? host : "動画ファイル");
        if(query>=0 || fragment>=0 || file=="")
        {
            int hash=5381; for(int i=0;i<link.Length;i++) hash=((hash*33)^link[i])&0xffffff;
            label+=" ・ "+hash.ToString("X6");
        }
        return label;
    }

    /// <summary>
    /// URLのパスに含まれるUTF-8の％表記をファイル名へ戻します。引数 value（string）はファイル名です。返り値（string）は表示文字列です。
    /// </summary>
    private string DecodePath(string value)
    {
        if(value.IndexOf('%')<0) return value;
        string result="";
        for(int i=0;i<value.Length && result.Length<120;i++)
        {
            if(value[i]!='%' || i+2>=value.Length) { result+=value[i]; continue; }
            int first=HexPair(value,i+1);
            int count=first>=0 && first<128 ? 1 : (first>=194 && first<224 ? 2 : (first>=224 && first<240 ? 3 : (first>=240 && first<=244 ? 4 : 0)));
            int code=count==1 ? first : (first & (count==2 ? 31 : (count==3 ? 15 : 7)));
            bool valid=count>0 && i+3*count<=value.Length;
            for(int k=1;k<count && valid;k++)
            {
                int pos=i+k*3;
                int part=value[pos]=='%' ? HexPair(value,pos+1) : -1;
                if(part<128 || part>191) valid=false; else code=code*64+part-128;
            }
            valid=valid && (count<2 || code>=128) && (count<3 || code>=2048) && (count<4 || code>=65536) &&
                (code<55296 || code>57343) && code<=1114111;
            if(!valid) { result+="%"; continue; }
            result+=Scalar(code); i+=count*3-1;
        }
        return result;
    }

    /// <summary>
    /// 二文字の16進数を読みます。引数 value（string）は原文、i（int）は位置です。返り値（int）は値または−1です。
    /// </summary>
    private int HexPair(string value,int i)
    {
        int a=Hex(value[i]), b=Hex(value[i+1]); return a<0 || b<0 ? -1 : a*16+b;
    }

    /// <summary>
    /// 16進の一桁を読みます。引数 c（char）は文字です。返り値（int）は数または−1です。
    /// </summary>
    private int Hex(char c)
    {
        if(c>='0' && c<='9') return c-'0';
        if(c>='a' && c<='f') return c-'a'+10;
        if(c>='A' && c<='F') return c-'A'+10;
        return -1;
    }

    /// <summary>
    /// Unicodeの文字をUTF-16で表します。引数 code（int）はスカラー値です。返り値（string）は文字です。
    /// </summary>
    private string Scalar(int code)
    {
        if(code<0 || code>1114111 || (code>=55296 && code<=57343)) return "";
        if(code<=65535) return ((char)code).ToString();
        int v=code-65536; return ((char)(55296+(v>>10))).ToString()+((char)(56320+(v&1023))).ToString();
    }

    /// <summary>
    /// 書式文字を除いて改行・タブを単一空白にし、サロゲートの途中で切らず文字数を制限します。
    /// 引数 value（string）は候補、limit（int）はUTF-16の最大長です。返り値（string）は一行の名前です。
    /// </summary>
    public string Safe(string value,int limit)
    {
        if(string.IsNullOrEmpty(value)) return "";
        string output=""; bool space=false;
        for(int i=0;i<value.Length && i<1024 && output.Length<limit;i++)
        {
            char c=value[i];
            if(char.IsWhiteSpace(c) || c<32 || (c>=127 && c<=159)) { space=output.Length>0; continue; }
            if(c==8203 || (c>=8234 && c<=8238) || (c>=8294 && c<=8297)) continue;
            if(space) { if(output.Length+1>=limit) break; output+=" "; space=false; }
            if(c>=55296 && c<=56319)
            {
                if(i+1>=value.Length || value[i+1]<56320 || value[i+1]>57343 || output.Length+2>limit) continue;
                output+=c.ToString()+value[++i].ToString();
            }
            else if(c<56320 || c>57343) output+=c;
        }
        return output.Trim();
    }

    // ----------------------------------------

    /// <summary>
    /// 公式ページのOpen Graphまたは該当動画のvideoDetails、ページ見出しから実タイトルを取ります。
    /// 引数 html・code（string）は応答本文と要求した動画IDです。返り値（string）は正式名、取得できなければ空です。
    /// </summary>
    public string Extract(string html,string code)
    {
        if(string.IsNullOrEmpty(html) || string.IsNullOrEmpty(code)) return "";
        string original=MetaContent(html,"og:url");
        if(original!="" && VideoCode(Entities(original))!=code) return "";
        int details=html.IndexOf("\"videoDetails\"",StringComparison.Ordinal);
        string data="";
        if(details>=0)
        {
            data=html.Substring(details,Mathf.Min(8192,html.Length-details));
            string actual=JsonField(data,"videoId");
            if(actual!="" && actual!=code) return "";
        }
        string fromMeta=GoodTitle(Entities(MetaContent(html,"og:title")));
        if(fromMeta!="") return fromMeta;
        if(data!="")
        {
            if(JsonField(data,"videoId")==code)
            {
                string fromJson=GoodTitle(JsonField(data,"title"));
                if(fromJson!="") return fromJson;
            }
        }
        int top=html.IndexOf("<title>",StringComparison.OrdinalIgnoreCase);
        if(top<0) return "";
        int end=html.IndexOf("</title>",top+7,StringComparison.OrdinalIgnoreCase);
        if(end<0 || end-top>600) return "";
        string simple=Entities(html.Substring(top+7,end-top-7)).Trim();
        if(simple.EndsWith(" - YouTube",StringComparison.OrdinalIgnoreCase)) simple=simple.Substring(0,simple.Length-10);
        return GoodTitle(simple);
    }

    /// <summary>
    /// ページ見出しのメタタグから指定属性の値を取得します。引数 html・field（string）は原文と属性名です。
    /// 返り値（string）はメタ情報です。
    /// </summary>
    private string MetaContent(string html,string field)
    {
        int marker=html.IndexOf(field,StringComparison.OrdinalIgnoreCase);
        if(marker<0) return "";
        int a=html.LastIndexOf('<',marker), b=html.IndexOf('>',marker);
        if(a<0 || b<=a || b-a>3000) return "";
        string tag=html.Substring(a,b-a+1);
        if(!tag.StartsWith("<meta",StringComparison.OrdinalIgnoreCase) ||
            (AttributeValue(tag,"property")!=field && AttributeValue(tag,"name")!=field)) return "";
        return AttributeValue(tag,"content");
    }

    /// <summary>
    /// 検索結果や確認画面にある汎用の名前を除外します。引数 value（string）は取得名です。返り値（string）は使用可能な名前または空です。
    /// </summary>
    private string GoodTitle(string value)
    {
        string title=Safe(value,160); string low=title.ToLowerInvariant();
        if(low=="" || low=="youtube" || low=="- youtube" || low=="youtube music" || low=="google" || low=="video unavailable" ||
            low=="404 not found" || low=="consent" || low=="error" || low.StartsWith("error 4") || low.StartsWith("error 5") ||
            low.Contains("before you continue") ||
            low.Contains("sign in to confirm") || low.Contains("この動画は再生できません") || low.Contains("この動画は利用できません") ||
            low.Contains("に進む前に") || low.Contains("ログインして続行")) return "";
        return title;
    }

    /// <summary>
    /// 属性の順・空白・引用符を判別してメタタグの値を読みます。引数 tag・name（string）はタグと属性名です。返り値（string）は属性値です。
    /// </summary>
    private string AttributeValue(string tag,string name)
    {
        int cursor=5, end=tag.Length;
        while(cursor<end)
        {
            while(cursor<end && (char.IsWhiteSpace(tag[cursor]) || tag[cursor]=='/')) cursor++;
            int start=cursor;
            while(cursor<end && !char.IsWhiteSpace(tag[cursor]) && tag[cursor]!='=' && tag[cursor]!='>') cursor++;
            if(cursor==start) break;
            string key=tag.Substring(start,cursor-start);
            while(cursor<end && char.IsWhiteSpace(tag[cursor])) cursor++;
            if(cursor>=end || tag[cursor]!='=') continue;
            cursor++; while(cursor<end && char.IsWhiteSpace(tag[cursor])) cursor++;
            if(cursor>=end) break;
            char quote=tag[cursor];
            bool quoted=quote=='\'' || quote=='"';
            if(quoted) cursor++;
            int val=cursor;
            while(cursor<end && (quoted ? tag[cursor]!=quote : !char.IsWhiteSpace(tag[cursor]) && tag[cursor]!='>')) cursor++;
            if(key.Equals(name,StringComparison.OrdinalIgnoreCase)) return tag.Substring(val,cursor-val);
            if(quoted && cursor<end) cursor++;
        }
        return "";
    }

    /// <summary>
    /// 文字列値のみをJSON構文に従って復号します。引数 data・field（string）は動画情報と項目名です。返り値（string）は復号値です。
    /// </summary>
    private string JsonField(string data,string field)
    {
        int key=data.IndexOf("\""+field+"\"",StringComparison.Ordinal);
        if(key<0) return "";
        int colon=data.IndexOf(':',key+field.Length+2);
        if(colon<0) return "";
        int start=colon+1; while(start<data.Length && char.IsWhiteSpace(data[start])) start++;
        if(start>=data.Length || data[start]!='"') return "";
        for(int i=start+1;i<data.Length && i-start<1800;i++)
        {
            if(data[i]=='\\') { i++; continue; }
            if(data[i]!='"') continue;
            VRC.SDK3.Data.DataToken result;
            string one="["+data.Substring(start,i-start+1)+"]";
            VRC.SDK3.Data.DataToken value;
            if(VRC.SDK3.Data.VRCJson.TryDeserializeFromJson(one,out result) &&
                result.DataList.TryGetValue(0,VRC.SDK3.Data.TokenType.String,out value)) return value.String;
            return "";
        }
        return "";
    }

    /// <summary>
    /// 受け取ったHTMLの引用符・記号・数値文字参照を表示用に一度だけ復号します。
    /// 引数 input（string）は属性または見出しです。返り値（string）は復号した名前です。
    /// </summary>
    private string Entities(string input)
    {
        if(input.IndexOf('&')<0) return input;
        string output="";
        for(int i=0;i<input.Length && output.Length<260;i++)
        {
            if(input[i]!='&') { output+=input[i]; continue; }
            int end=input.IndexOf(';',i+1);
            if(end<0 || end-i>12) { output+="&"; continue; }
            string key=input.Substring(i+1,end-i-1);
            string value="";
            if(key=="amp") value="&"; else if(key=="quot") value="\""; else if(key=="apos") value="'";
            else if(key=="lt") value="<"; else if(key=="gt") value=">"; else if(key=="nbsp") value=" ";
            else if(key.StartsWith("#"))
            {
                bool hex=key.StartsWith("#x",StringComparison.OrdinalIgnoreCase);
                int start=hex ? 2 : 1, number=0; bool ok=start<key.Length;
                for(int j=start;j<key.Length && ok;j++)
                {
                    int digit=Hex(key[j]);
                    if(digit<0 || (!hex && digit>9) || number>1114111) ok=false;
                    else number=number*(hex ? 16 : 10)+digit;
                }
                if(ok) value=Scalar(number);
            }
            if(value=="") { output+="&"; continue; }
            output+=value; i=end;
        }
        return output;
    }
}
