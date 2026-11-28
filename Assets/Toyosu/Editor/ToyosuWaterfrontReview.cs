using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>動画と地形を見比べるため、護岸の測線を基準に同じ目線から景観を撮影します。</summary>
public static class ToyosuWaterfrontReview
{
    /// <summary>
    /// 桟橋下、二つの橋下、土手と建物を、保存されたシーンから撮影します。
    /// 引数はありません。返り値はありません（void）。比較元を撮るときは起動引数に -toyosuBefore を指定します。
    /// </summary>
    [MenuItem("豊洲ぐるり公園/動画と照合する護岸を撮影")]
    public static void CaptureViews()
    {
        EditorSceneManager.OpenScene(ToyosuWorld.ScenePath);
        Physics.SyncTransforms();
        bool before = Array.IndexOf(Environment.GetCommandLineArgs(), "-toyosuBefore") >= 0;
        string directory = Path.Combine("Build", "現地照合", before ? "改修前" : "改修後");
        Directory.CreateDirectory(directory);
        var quay = ToyosuWalkArea.NorthQuay;
        Vector3 along = (quay[1] - quay[0]).normalized;
        Vector3 inland = Vector3.Cross(Vector3.up, along);
        var camera = new GameObject("護岸照合の目線").AddComponent<Camera>();
        var target = new RenderTexture(1440, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        try
        {
            target.Create();
            camera.targetTexture = target;
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.nearClipPlane = .04f;
            camera.farClipPlane = 14000f;
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-toyosuBridgeRevision") >= 0)
            {
                Take(1160, 22, along - inland * .12f, 63, "海沿いから晴海大橋の南詰", false, 9f);
                Take(1372, 34, -along + inland * .55f, 62, "豊洲側から見返す晴海大橋", false, 9f);
                Take(1000, 20, along + inland * .22f, 65, "豊洲大橋東の園路から新豊洲", false, 9f);
                Take(1150, 26, -along + inland * .2f, 65, "新豊洲から豊洲大橋へ戻る園路", false, 9f);
                Take(993, 16.4f, along * .72f + inland * .70f, 60, "沿岸施設の基壇と入口", false, 9f);
                Take(1365, 12, inland + Vector3.up * .18f, 63, "園路から見た豊洲ピットの正面", false, 9f);
                Take(1060, 18, -along * .75f + inland * .60f, 62, "沿岸施設を東から見た目線", false, 9f);
                Take(1040, 3, -along + inland * .09f, 62, "下段の園路から豊洲大橋を振り返る", false, 9f);
                Take(1080, 17, -along + inland * .37f, 60, "海辺の受取と注文の窓口", false, 9f);
                Take(843, 6, -along + inland * .42f, 63, "豊洲大橋の東詰と衝立");
                Take(810, 3, inland + along * .18f, 78, "豊洲大橋の桁下から段席");
                ToyosuWorld.Capture(camera,target,new Vector3(154.22f,3.36f,138.54f),
                    new Vector3(147.44f,2.65f,129.95f),65,"市場側の独立ベンチの列",directory);
                ToyosuWorld.Capture(camera,target,new Vector3(153.13f,3.60f,131.71f),
                    new Vector3(146.56f,2.55f,130.55f),60,"独立ベンチの背板と鋳物脚",directory);
                ToyosuWorld.Capture(camera,target,new Vector3(21.8f,7.2f,4.8f),
                    new Vector3(27.42f,5.98f,5.25f),64,"天幕前の木卓とベンチ",directory);
                ToyosuWorld.Capture(camera,target,new Vector3(79.11f,7.53f,-89.62f),
                    new Vector3(74.12f,5.95f,-89.19f),57,"天幕の下に並ぶ座板",directory);
                ToyosuWorld.Capture(camera,target,new Vector3(81.71f,7.04f,-91.05f),
                    new Vector3(74.11f,6.59f,-89.20f),67,"南東側の卓と白い天幕の骨組み",directory);
                ToyosuWorld.Capture(camera,target,new Vector3(39.80f,6.96f,6.35f),
                    new Vector3(35.24f,5.94f,5.03f),63,"先端の広場の背なしベンチ",directory);
                ToyosuWorld.Capture(camera,target,new Vector3(1402.52f,6.96f,1093.20f),
                    new Vector3(1408.17f,5.94f,1094.78f),59,"豊洲公園側の上段に並ぶ背なしベンチ",directory);
                return;
            }
            Take(291, 4, -along + inland * .09f, 62, "桟橋と園路の立体交差");
            Take(261, 3, -along, 65, "桟橋下を通る目線");
            Take(826, 3, -along + inland * .36f, 63, "豊洲大橋下の段床");
            Take(1317, 3, -along + inland * .43f, 63, "晴海大橋下の段床");
            Take(625, 3, -along + inland * .53f, 64, "芝生の土手と園路");
            Take(565, 6, -along*.61f + inland*.82f + Vector3.up*.15f, 64, "芝の斜面から市場へ上がる階段");
            Take(815, 4, -along + inland * .1f, 58, "市場側の園路とスロープ");
            Take(832, 5.5f, along*.81f + inland*.58f, 60, "市場側のスロープの下の入口");
            Take(450, 3, new Vector3(370,20,205), 60, "護岸からの市場棟", true);
            Take(385, 31.3f, new Vector3(368,22,242), 57, "上段園路から見た市場の塔と歩廊", true, 15f);
            if (!before)
            {
                var ground = GameObject.Find("北東護岸の地表・1").GetComponent<MeshRenderer>().sharedMaterial;
                var lightMap = ground.GetTexture("_UpperLampSites");
                try
                {
                    ground.SetTexture("_UpperLampSites",Texture2D.blackTexture);
                    Take(385,31.3f,new Vector3(368,22,242),57,"上段園路の落ち光を消した照合用画像",true,15f);
                }
                finally { ground.SetTexture("_UpperLampSites",lightMap); }
            }
            Take(1855, 3, new Vector3(1347.3f,18,1424.2f), 38, "豊洲公園から見たドックと街並み", true);
            if (!before)
            {
                int clock = Shader.PropertyToID("_ToyosuDockClock");
                float previous = Shader.GetGlobalFloat(clock);
                var water = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Toyosu/生成物/湾岸灯火の映り込み.mat");
                float previousWave = water.GetFloat("_WaveTime");
                var crane = new Vector3(1347.3f,16.5f,1424.2f);
                try
                {
                    water.SetFloat("_WaveTime",3f);
                    Shader.SetGlobalFloat(clock, 1);
                    DockViews("青紫");
                    Shader.SetGlobalFloat(clock, 10);
                    DockViews("赤");
                    Shader.SetGlobalFloat(clock, 19);
                    DockViews("橙");
                }
                finally
                {
                    Shader.SetGlobalFloat(clock, previous);
                    water.SetFloat("_WaveTime",previousWave);
                }

                // ----------------------------------------
                /// <summary>
                /// 同じ灯色を園路と、反射用の撮影点直上で照合します。
                /// 引数 phase（string）は灯色の名前。返り値はありません（void）。
                /// </summary>
                void DockViews(string phase)
                {
                    Take(1855, 3, crane, 17, "ドック照明・"+phase, true);
                    Take(1660, 1, new Vector3(1348,2,1423), 22, "園路からのドックの反射・"+phase, true);
                    ToyosuWorld.Capture(camera,target,new Vector3(1253.4387f,2.8f,1063.0869f),
                        new Vector3(1348,2,1423),22,"実測撮影点からの海面反射・"+phase,directory);
                }
            }
        }
        finally
        {
            camera.targetTexture = null;
            RenderTexture.active = null;
            UnityEngine.Object.DestroyImmediate(camera.gameObject);
            target.Release();
            UnityEngine.Object.DestroyImmediate(target);
        }

        // ----------------------------------------
        /// <summary>
        /// 測線距離から折れ線上の水際を求め、歩道の手前側から足元を測って撮ります。
        /// 引数は測線距離・水際からの距離（float）、視線または注視点（Vector3）、縦画角（float）、
        /// 画像名（string）、世界座標を注視するか（bool）、床を探す高さ（float）です。
        /// 返り値はありません（void）。
        /// </summary>
        void Take(float station, float inset, Vector3 direction, float fov, string name, bool worldTarget = false, float searchHeight = 3.4f)
        {
            for (int i = 1; i < quay.Length; i++)
            {
                float start = Vector3.Dot(quay[i - 1] - quay[0], along);
                float end = Vector3.Dot(quay[i] - quay[0], along);
                if (station < start || station > end) continue;
                var shore = Vector3.Lerp(quay[i - 1], quay[i], Mathf.InverseLerp(start, end, station));
                var lateral = Vector3.Cross(Vector3.up, (quay[i] - quay[i - 1]).normalized);
                var point = shore + lateral * inset;
                // 上空の車道・接続橋を拾わず、下段の遊歩道だけを撮影位置にします。
                if (!Physics.Raycast(point + Vector3.up * searchHeight, Vector3.down, out var floor, searchHeight,
                        Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    throw new InvalidDataException(name + "の園路の足元が見つかりません。");
                var eye = floor.point + Vector3.up * 1.62f;
                ToyosuWorld.Capture(camera, target, eye, worldTarget ? direction : eye + direction, fov, name, directory);
                return;
            }
            throw new InvalidDataException(name + "の測線距離が護岸外です。");
        }
    }
}
