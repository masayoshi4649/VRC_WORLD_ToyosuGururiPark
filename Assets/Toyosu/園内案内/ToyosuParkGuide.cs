using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

/// <summary>同じ測量区画を使って現在地と人数を更新し、選んだ人を各案内所へ案内します。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ToyosuParkGuide : UdonSharpBehaviour
{
    public Transform[] landings;
    public Vector2[] polygonPoints;
    public int[] polygonEnds;
    public Vector4[] bounds;
    public Vector2 mapRight, mapUp;
    public float mapLeft, mapTop, mapScale;
    public RectTransform[] markers;
    public Canvas[] boardFaces;
    public Text[] boardCounts, mapCounts, floatingCounts;
    public Transform[] floatingSigns;

    private VRCPlayerApi[] players = new VRCPlayerApi[80];
    private int[] totals, previous;
    private float nextSample, nextMove;
    private Transform nearbySign;

    /// <summary>
    /// 初めて参加した時点の全員を集計し、六枚の図を初期化します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    private void Start()
    {
        totals = new int[landings.Length];
        previous = new int[landings.Length];
        for (int area = 0; area < previous.Length; area++) previous[area] = -1;
        Sample();
    }

    /// <summary>
    /// 移動・転移・途中入退室後の現在位置を定期的に照合します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    private void Update()
    {
        if (Time.time >= nextSample) Sample();
        if (!Utilities.IsValid(nearbySign) || !Utilities.IsValid(Networking.LocalPlayer)) return;
        Vector3 head = Networking.LocalPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        Vector3 away = nearbySign.position - head;
        away.y = 0;
        if (away.sqrMagnitude > .01f) nearbySign.rotation = Quaternion.LookRotation(away);
    }

    /// <summary>
    /// 参加直後のSDKの位置確定後に全員を取り直します。
    /// 引数 player（VRCPlayerApi）は参加者です。返り値はありません（void）。
    /// </summary>
    public override void OnPlayerJoined(VRCPlayerApi player)
    {
        nextSample = 0f;
    }

    /// <summary>
    /// 退出者をSDKの参加者一覧から除いた時点で再集計します。
    /// 引数 player（VRCPlayerApi）は退出者です。返り値はありません（void）。
    /// </summary>
    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        nextSample = 0f;
    }

    // ----------------------------------------

    /// <summary>
    /// 実測した地面上の多角形に足元が入る区画を求めます。共有境界は先に並ぶ区画に一度だけ計上します。
    /// 引数 feet（Vector3）は世界座標です。返り値（int）は区画番号で、外側は-1です。
    /// </summary>
    public int ZoneAt(Vector3 feet)
    {
        if (feet.y < .65f || feet.y > 16f) return -1;
        Vector2 p = new Vector2(feet.x, feet.z);
        int first = 0;
        for (int area = 0; area < polygonEnds.Length; area++)
        {
            int end = polygonEnds[area];
            Vector4 box = bounds[area];
            if (p.x >= box.x - .005f && p.x <= box.z + .005f &&
                p.y >= box.y - .005f && p.y <= box.w + .005f)
            {
                bool inside = false;
                Vector2 a = polygonPoints[end - 1];
                for (int i = first; i < end; i++)
                {
                    Vector2 b = polygonPoints[i];
                    Vector2 edge = b - a;
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, edge) / Mathf.Max(edge.sqrMagnitude, .000001f));
                    if ((p - (a + t * edge)).sqrMagnitude <= .000025f) return area;
                    if ((a.y > p.y) != (b.y > p.y) &&
                        p.x < a.x + (p.y - a.y) * (b.x - a.x) / (b.y - a.y)) inside = !inside;
                    a = b;
                }
                if (inside) return area;
            }
            first = end;
        }
        return -1;
    }

    /// <summary>
    /// その端末にいる全参加者の位置から集計し、人数が変化した掲示だけを描き直します。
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

        // ----------------------------------------
        Vector3 feet = local.GetPosition();
        Vector2 flat = new Vector2(feet.x, feet.z);
        Vector2 pixel = new Vector2((Vector2.Dot(flat, mapRight) - mapLeft) * mapScale,
            (Vector2.Dot(flat, mapUp) - mapTop) * mapScale);
        nearbySign = null;
        for (int area = 0; area < totals.Length; area++)
        {
            RectTransform marker = markers[area];
            Rect map = ((RectTransform)marker.parent).rect;
            bool onMap = pixel.x >= 0 && pixel.x <= map.width && pixel.y <= 0 && pixel.y >= -map.height;
            if (marker.gameObject.activeSelf != onMap) marker.gameObject.SetActive(onMap);
            if (onMap) marker.anchoredPosition = pixel;
            Transform sign = floatingSigns[area];
            Vector3 away = sign.position - feet;
            away.y = 0;
            float distanceSquared = away.sqrMagnitude;
            bool readable = distanceSquared <= 125f * 125f;
            if (boardFaces[area].enabled != readable) boardFaces[area].enabled = readable;
            bool near = distanceSquared <= 65f * 65f;
            if (sign.gameObject.activeSelf != near) sign.gameObject.SetActive(near);
            if (near) nearbySign = sign;
            if (totals[area] == previous[area]) continue;
            previous[area] = totals[area];
            string number = totals[area] + "人";
            floatingCounts[area].text = "このエリアに " + totals[area] + " 人";
            for (int board = 0; board < totals.Length; board++)
            {
                int index = board * totals.Length + area;
                boardCounts[index].text = number;
                mapCounts[index].text = number;
            }
        }
    }

    // ----------------------------------------

    /// <summary>
    /// ボタンを選んだ本人が、図の番号に対応する平坦な園路へ移動します。
    /// 引数 area（int）は行き先の区画番号です。返り値はありません（void）。
    /// </summary>
    private void Travel(int area)
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player) || Time.time < nextMove) return;
        Transform target = landings[area];
        player.TeleportTo(target.position, target.rotation);
        player.SetVelocity(Vector3.zero);
        nextMove = Time.time + .6f;
        nextSample = 0f;
    }

    /// <summary>
    /// 豊洲公園の案内所に移動します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public void GoToyosuPark() { Travel(0); }

    /// <summary>
    /// 晴海大橋の案内所に移動します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public void GoHarumiBridge() { Travel(1); }

    /// <summary>
    /// 豊洲大橋の案内所に移動します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public void GoToyosuBridge() { Travel(2); }

    /// <summary>
    /// 市場前の護岸へ移動します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public void GoMarket() { Travel(3); }

    /// <summary>
    /// 先端広場の遊歩道へ移動します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public void GoTerrace() { Travel(4); }

    /// <summary>
    /// 富士見橋側の案内所に移動します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public void GoFujimi() { Travel(5); }
}
