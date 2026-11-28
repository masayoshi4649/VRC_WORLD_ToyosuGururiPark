using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon.Common;

/// <summary>水辺案内図に現在地と人数を表示し、押された実測区画へ本人だけを移動します。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ToyosuParkGuide : UdonSharpBehaviour
{
    public Transform[] landings, tentEntrances;
    public ToyosuTentRooms tentRooms;
    public Vector2[] polygonPoints;
    public int[] polygonEnds;
    public Vector4[] bounds;
    public Vector4 mapAxes, mapView, mapRect;
    public RectTransform marker;
    public Canvas boardFace;
    public Text[] mapCounts;
    public ToyosuGuideMapArea[] mapAreas;
    public Transform boardRoot, hintRoot;
    public CanvasGroup hintFade;
    public Text hintText;
    public ToyosuGuideMapArea closeButton;

    private VRCPlayerApi[] players = new VRCPlayerApi[80];
    private int[] totals, previous;
    private float nextSample, nextMove;
    private bool leftGrip, rightGrip, gripUsed, hinted;
    private float gripSince, hintAt, hideHintAt;

    /// <summary>
    /// 全員の現在位置から人数を初期化します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    private void Start()
    {
        totals = new int[landings.Length];
        previous = new int[landings.Length];
        for (int area = 0; area < previous.Length; area++) previous[area] = -1;
        hintAt = Time.time + 1.4f;
        Sample();
    }

    /// <summary>
    /// 徒歩移動、転移、途中入退室を定期的に人数と地図へ反映します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    private void Update()
    {
        var player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        if (Input.GetKeyDown(KeyCode.E)) Summon();
        if (leftGrip && rightGrip && !gripUsed && Time.time-gripSince >= .7f && player.IsUserInVR())
        {
            gripUsed = true;
            if (!Utilities.IsValid(player.GetPickupInHand(VRC_Pickup.PickupHand.Left)) &&
                !Utilities.IsValid(player.GetPickupInHand(VRC_Pickup.PickupHand.Right))) Summon();
        }
        if (!hinted && Time.time >= hintAt)
        {
            hinted = true;
            hintText.text = player.IsUserInVR() ? "両手を空けて両グリップを長押し　地図" : "E　地図を呼び出す";
            PlaceInFront(hintRoot,true);
            hintRoot.gameObject.SetActive(true);
            hideHintAt = Time.time + 5.5f;
        }
        if (hintRoot.gameObject.activeSelf)
        {
            hintFade.alpha = Mathf.Clamp01((hideHintAt-Time.time)/.7f);
            if (Time.time >= hideHintAt) hintRoot.gameObject.SetActive(false);
        }
        if (Time.time >= nextSample) Sample();
    }

    /// <summary>
    /// VRの左右の握り込みを個別に記憶し、両方を離さず長押しした一回だけ地図を呼びます。
    /// 引数 value（bool）は押下状態、args（UdonInputEventArgs）は左右の手です。返り値はありません（void）。
    /// </summary>
    public override void InputGrab(bool value, UdonInputEventArgs args)
    {
        bool both = leftGrip && rightGrip;
        if (args.handType == HandType.LEFT) leftGrip = value; else rightGrip = value;
        if (!both && leftGrip && rightGrip) gripSince = Time.time;
        if (!leftGrip || !rightGrip) gripUsed = false;
    }

    // ----------------------------------------
    /// <summary>
    /// 自分の端末のパネルだけを、今向いている場所に一度だけ置きます。表示中の再呼出しも同じ動作です。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public void Summon()
    {
        if (!Utilities.IsValid(Networking.LocalPlayer)) return;
        hinted = true;
        hintRoot.gameObject.SetActive(false);
        CloseBoard();
        PlaceInFront(boardRoot,false);
        boardRoot.gameObject.SetActive(true);
        Sample();
    }

    /// <summary>
    /// 個人用の地図とすべての操作面を閉じます。引数はありません。返り値はありません（void）。
    /// </summary>
    public void CloseBoard() { boardRoot.gameObject.SetActive(false); }

    /// <summary>
    /// 呼出し時だけ頭の位置・視線を読みます。五本の視線で壁までの距離を測り、狭い場所では地図を近く・小さく置きます。
    /// 引数 item（Transform）は置く物、hint（bool）は小さな初回案内の場合に真。返り値はありません（void）。
    /// </summary>
    private void PlaceInFront(Transform item, bool hint)
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        var head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        Vector3 look = head.rotation * Vector3.forward;
        Vector3 flat = Vector3.ProjectOnPlane(look,Vector3.up);
        if (flat.sqrMagnitude < .001f) flat = player.GetRotation()*Vector3.forward;
        float elevation=Mathf.Asin(Mathf.Clamp(look.y,-1,1))*Mathf.Rad2Deg;
        float offset=(hint?14f:5f)*Mathf.Cos(elevation*Mathf.Deg2Rad);
        float pitch=Mathf.Clamp(elevation-offset,-89.5f,89.5f);
        Vector3 direction = flat.normalized*Mathf.Cos(pitch*Mathf.Deg2Rad) + Vector3.up*Mathf.Sin(pitch*Mathf.Deg2Rad);
        Quaternion orientation = Quaternion.LookRotation(direction,Vector3.up);
        float distance = Mathf.Clamp(player.GetAvatarEyeHeightAsMeters()*.66f,.55f,1.55f);
        float available = distance;
        for (int i=0; i<5; i++)
        {
            Vector3 corner = Vector3.zero;
            if (i>0)
                corner = new Vector3(i==1 || i==3 ? -.59f : .59f, i<3 ? .36f : -.32f, 0);
            Vector3 line = direction + orientation * corner;
            RaycastHit hit;
            if (Physics.Raycast(head.position,line.normalized,out hit,distance*line.magnitude,
                    Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                available = Mathf.Min(available,Mathf.Max(.12f,hit.distance/line.magnitude-.045f));
        }
        item.SetPositionAndRotation(head.position + direction*available,orientation);
        item.localScale = Vector3.one*available;
    }

    /// <summary>
    /// 本人のリスポーン時は以前の場所に残った地図を閉じます。
    /// 引数 player（VRCPlayerApi）はリスポーンした人。返り値はありません（void）。
    /// </summary>
    public override void OnPlayerRespawn(VRCPlayerApi player) { if (player.isLocal) CloseBoard(); }

    /// <summary>
    /// SDKでの参加者の位置確定後に再集計します。
    /// 引数 player（VRCPlayerApi）は参加者。返り値はありません（void）。
    /// </summary>
    public override void OnPlayerJoined(VRCPlayerApi player) { nextSample = 0f; }

    /// <summary>
    /// SDKで離脱者が一覧から消えた次のフレームに再集計します。
    /// 引数 player（VRCPlayerApi）は離脱者。返り値はありません（void）。
    /// </summary>
    public override void OnPlayerLeft(VRCPlayerApi player) { nextSample = 0f; }

    // ----------------------------------------

    /// <summary>
    /// 室内の回転した立体境界を先に調べ、残りの足元を実測した屋外区画へ振り分けます。
    /// 引数 feet（Vector3）は世界座標。返り値（int）は一意の区画番号、区域外は-1です。
    /// </summary>
    public int ZoneAt(Vector3 feet)
    {
        int room = tentRooms.RoomAt(feet);
        if (room > 0) return polygonEnds.Length + room - 1;
        if (feet.y < .65f || feet.y > 16f) return -1;
        Vector2 p = new Vector2(feet.x, feet.z);
        int first = 0;
        for (int area = 0; area < polygonEnds.Length; area++)
        {
            int end = polygonEnds[area];
            Vector4 box = bounds[area];
            if (p.x >= box.x - .005f && p.x <= box.z + .005f && p.y >= box.y - .005f && p.y <= box.w + .005f)
            {
                bool inside = false;
                Vector2 a = polygonPoints[end - 1];
                for (int i = first; i < end; i++)
                {
                    Vector2 b = polygonPoints[i];
                    Vector2 edge = b - a;
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, edge) / Mathf.Max(edge.sqrMagnitude, .000001f));
                    if ((p - (a + t * edge)).sqrMagnitude <= .000025f) return area;
                    if ((a.y > p.y) != (b.y > p.y) && p.x < a.x + (p.y-a.y)*(b.x-a.x)/(b.y-a.y)) inside = !inside;
                    a = b;
                }
                if (inside) return area;
            }
            first = end;
        }
        return -1;
    }

    /// <summary>
    /// 本人の世界位置を、公園全体を同一縮尺で示す地図へ写します。
    /// 引数 feet（Vector3）は世界座標。返り値（Vector2）は案内図の左上からの画素座標、図外は負の値です。
    /// </summary>
    public Vector2 MapPixel(Vector3 feet)
    {
        float x = mapRect.x + (feet.x * mapAxes.x + feet.z * mapAxes.y - mapView.x) * mapView.z;
        float y = mapRect.y + (mapView.y - feet.x * mapAxes.z - feet.z * mapAxes.w) * mapView.z;
        if (x < mapRect.x || y < mapRect.y || x > mapRect.x + mapRect.z || y > mapRect.y + mapRect.w)
            return new Vector2(-1, -1);
        return new Vector2(x, y);
    }

    // ----------------------------------------

    /// <summary>
    /// 全参加者の位置を取得し、各区画の人数と個人地図上の現在地点を更新します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public void Sample()
    {
        nextSample = Time.time + .45f;
        VRCPlayerApi local = Networking.LocalPlayer;
        if (totals == null || !Utilities.IsValid(local)) return;
        int count = VRCPlayerApi.GetPlayerCount();
        if (count > players.Length) players = new VRCPlayerApi[count + 8];
        VRCPlayerApi.GetPlayers(players);
        for (int area = 0; area < totals.Length; area++) totals[area] = 0;
        for (int i = 0; i < count; i++)
        {
            VRCPlayerApi person = players[i];
            if (!Utilities.IsValid(person)) continue;
            int area = ZoneAt(person.GetPosition());
            if (area >= 0) totals[area]++;
        }
        for (int area = 0; area < totals.Length; area++)
        {
            if (totals[area] == previous[area]) continue;
            previous[area] = totals[area];
            mapCounts[area].text = totals[area] + "人";
        }
        // ----------------------------------------
        Vector3 feet = local.GetPosition();
        Vector2 pixel = MapPixel(feet);
        bool shown = pixel.x >= 0 && pixel.y >= 0;
        if (marker.gameObject.activeSelf != shown) marker.gameObject.SetActive(shown);
        if (shown) marker.anchoredPosition = new Vector2(pixel.x, -pixel.y);
    }

    /// <summary>
    /// 押した区画へ本人を移動し、未同期または施錠されたテントではその入口の屋外へ案内します。
    /// 引数 area（int）は選んだ区画番号です。返り値はありません（void）。
    /// </summary>
    public void Travel(int area)
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (area < 0 || area >= landings.Length || !Utilities.IsValid(player) || Time.time < nextMove) return;
        Transform target = landings[area];
        int room = area - polygonEnds.Length + 1;
        if (room > 0 && !tentRooms.AllowsMapArrival(room)) target = tentEntrances[room - 1];
        CloseBoard();
        player.TeleportTo(target.position, target.rotation);
        player.SetVelocity(Vector3.zero);
        nextMove = Time.time + .6f;
        nextSample = 0f;
    }
}
