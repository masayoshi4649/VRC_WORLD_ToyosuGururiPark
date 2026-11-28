"""東京都の航空レーザー測量から北東約1.9 kmの水際、地形、樹冠、園内の小施設を切り出します。"""
from pathlib import Path
import argparse
import json
import struct

import laspy
import numpy as np
import shapely
from PIL import Image
from scipy.ndimage import binary_closing, label, find_objects, median_filter, gaussian_filter
from scipy.spatial import cKDTree
from shapely.geometry import LineString, Polygon

from 南東護岸の実測 import 層を読む, 陸地三角形
from 園内地形と木段の境界 import 段の外周, 舗装の外周


資料 = Path('Survey')
園内 = Path('Assets/Toyosu/Garden')
設定 = json.loads((資料 / '北東護岸.json').read_text(encoding='utf-8'))
立体園路 = json.loads((資料 / '護岸の立体園路.json').read_text(encoding='utf-8'))
護岸 = np.array(設定['護岸の折線'])
陸端 = np.array(設定['陸側の折線'])
基点 = 護岸[0]
沿岸 = 護岸[1] - 基点
沿岸 /= np.linalg.norm(沿岸)
陸向き = np.array([沿岸[1], -沿岸[0]])
断面 = np.array(設定['基線上の距離と護岸の陸向き変位'])
長さ = 断面[-1, 0]
被覆 = Polygon(np.vstack((護岸, 陸端[::-1])))
沿岸建築 = json.loads((資料 / '豊洲大橋東の沿岸建物.json').read_text(encoding='utf-8'))
建築平面 = shapely.union_all([Polygon(v) for v in 沿岸建築.get('建物と重なる点群を除く平面', [])]).buffer(.35)


def 平面(距離, 奥行):
    """
    機能：沿岸と陸向きのメートルを東・北の原点座標に直します。
    引数は距離と奥行（数値またはndarray）。返り値は東距と北距（ndarray）です。
    """
    return 基点 + np.asarray(距離)[..., None] * 沿岸 + np.asarray(奥行)[..., None] * 陸向き


def 測点を読む(格納先):
    """
    機能：LASを小分けに開き、赤枠の周りで必要な測点だけを残します。
    引数はLASのディレクトリ（Path）。返り値は距離・奥行・標高・分類・色の配列（ndarray）です。
    """
    点群 = []
    for 出典 in 設定['図郭と出典']:
        with laspy.open(格納先 / (Path(出典).stem + '.las')) as 元:
            for 点 in 元.chunk_iterator(500000):
                東 = np.asarray(点.x) + 5171.381 - 基点[0]
                北 = np.asarray(点.y) + 39684.567 - 基点[1]
                距離 = 東 * 沿岸[0] + 北 * 沿岸[1]
                奥行 = 東 * 陸向き[0] + 北 * 陸向き[1]
                内 = (距離 > -6) & (距離 < 長さ + 6) & (奥行 > -6) & (奥行 < 92)
                if 内.any():
                    色 = [np.asarray(値)[内] // 256 for 値 in (点.red, 点.green, 点.blue)]
                    点群.append(np.column_stack((距離[内], 奥行[内], np.asarray(点.z)[内],
                                                 np.asarray(点.classification)[内], *色)).astype('f4'))
    return np.concatenate(点群)


# ----------------------------------------


def 既存の足場():
    """
    機能：既存の段・舗装・南東地形と、屋根を除く上向きの園内地形の水平投影を合わせます。
    引数はありません。返り値は重複を除く領域（Geometry）です。
    """
    層, _ = 層を読む(園内 / '園内の測量模型.toyosugarden')
    位置, _, _, 索引 = 層[0]
    面 = 位置[索引]
    法線 = np.cross(面[:, 1] - 面[:, 0], 面[:, 2] - 面[:, 0])
    接地 = (面[:, :, 1].max(1) < 6.8) & (法線[:, 1] > .45 * np.linalg.norm(法線, axis=1))
    地盤 = shapely.union_all(shapely.polygons(面[接地][:, :, [0, 2]]), grid_size=.0001)
    南 = json.loads((資料 / '南東護岸.json').read_text(encoding='utf-8-sig'))
    形 = [地盤, 陸地三角形(層), Polygon(南['帯の平面外周'])]
    形 += [Polygon(k) for k in (*舗装の外周(Path.cwd()), *段の外周(Path.cwd()))]
    return shapely.union_all(形, grid_size=.0001)


def 園路と地山の取り合い(距離, 奥行, 標高):
    """
    機能：測量で平滑化される段鼻、壁際、通路の上下を分け、実形状の床や壁と地山を連続させます。
    引数は沿岸距離、奥行、補間済みの地盤高（ndarray）。返り値は補正した地盤高（ndarray）です。
    """
    def 接続(横距離, 縦距離, 高さ):
        """
        機能：対象の内側では床下の高さ、外周では周囲の地山に滑らかに合わせます。
        引数は範囲からの二方向の距離と床下高（ndarray または float）。返り値はありません（None）。
        """
        割合 = np.clip((.95 - np.maximum(横距離, 縦距離)) / .52, 0, 1)
        標高[:] += (高さ - 標高) * 割合

    # 橋北の下段は衝立と細い植栽に接します。壁の上下で反射した点を階段状の地面として結びません。
    _, _, 海縁, _, 下h, 上h = 立体園路['豊洲大橋北の衝立']
    坂進み = np.clip((距離-842)/74,0,1)
    中段 = np.where(距離 < 840, 下h + .035, 2.06+3.26*坂進み)
    法尻 = np.where(距離 < 840, 海縁, 10.375+.40*坂進み)
    護岸側 = 2.012 + np.clip((奥行-法尻-.01)/.17,0,1)*(中段-.115-2.012)
    背面 = np.clip((奥行-14.23)/.25,0,1)
    断面高 = 護岸側*(1-背面) + (5.34-.06)*背面
    融合 = np.clip(np.minimum.reduce([(距離-818.6)/1.0,(921.-距離)/1.5,
                                  (奥行-7.1)/1.1,(17.1-奥行)/1.5]),0,1)
    標高 += (断面高-標高)*融合

    for 下s, 下d, 上s, 上d, 幅, 下h, 上h, 下接, 上接 in 立体園路['坂']:
        長 = abs(上s - 下s)
        進み = (距離 - 下s) * np.sign(上s - 下s)
        t = np.clip(進み / 長, 0, 1)
        中心 = 下d + (上d - 下d) * t
        左, 右 = 中心 - 幅 / 2, 中心 + 幅 / 2
        左 = np.where(進み <= .05, np.minimum(左, 下接), 左)
        右 = np.where(進み >= 長 - .05, np.maximum(右, 上接), 右)
        接続(np.maximum(-3.6 - 進み, 進み - 長 - 3.6), np.maximum(左 - 奥行, 奥行 - 右),
           下h + (上h - 下h) * t - .075)

    # ----------------------------------------
    for 始, 終, 段鼻, 下h, 上h in 立体園路['橋下段席']:
        入 = 奥行 - 段鼻
        # 背後の上段道路は木段より一段高い。全面を上段へ向かう一枚の坂で補間すると座面を芝が突き抜けます。
        高 = np.interp(入, [0, 4.16, 4.50, 7.30], [下h - .06, 下h + 1.30, 下h + 1.43, 上h - .09])
        接続(np.maximum(始 - 距離, 距離 - 終), np.maximum(-.55 - 入, 入 - 7.3), 高)
    for 位置, 幅, 前, 後, 下h, 上h in 立体園路['横断階段']:
        高 = 下h + (上h - 下h) * np.clip((奥行 - 前) / (後 - 前), 0, 1)
        接続(abs(距離 - 位置) - 幅 / 2, np.maximum(前 - 奥行, 奥行 - 後), 高 - .105)

    # 荷揚げ車路の真下で、天板や橋台の点を通路の地盤に混入させません。
    内 = np.maximum(np.maximum(252.8 - 距離, 距離 - 274.4), 奥行 - 11.85)
    割合 = np.clip((1.25 - 内) / 1.15, 0, 1)
    return 標高 + (2.015 - 標高) * 割合


def 地盤高(照合点, 木, 高):
    """
    機能：地盤点を参照し、航空測量で見えない高架下は橋の両側の地形を横断位置ごとに補間します。
    引数は沿岸・奥行の照合点（ndarray）、地盤点の検索木（cKDTree）、標高（ndarray）。
    返り値は歩行面標高（ndarray）です。
    """
    _, 発見 = 木.query(照合点, k=7, workers=4)
    標高 = np.median(高[発見], axis=1)
    距離, 奥行 = 照合点.T
    海際 = np.interp(距離, *断面.T)
    for 開始, 終了 in 設定['水際の上を横断する箇所（基線メートル）'].values():
        内 = (距離 > 開始) & (距離 < 終了)
        if not 内.any():
            continue
        比 = (距離[内] - 開始) / (終了 - 開始)
        高さ = []
        for 端 in (開始 - 1, 終了 + 1):
            試料 = np.column_stack((np.full(内.sum(), 端), 奥行[内] - 海際[内] + np.interp(端, *断面.T)))
            _, 番号 = 木.query(試料, k=9, workers=4)
            高さ.append(np.median(高[番号], axis=1))
        標高[内] = 高さ[0] * (1 - 比) + 高さ[1] * 比
    # 下段の歩道と護岸壁が接する線では、水面や直立堤の測点を歩行面に混ぜません。
    平面点 = 平面(距離, 奥行)
    内側距離 = shapely.distance(shapely.points(平面点), LineString(護岸))
    混合 = np.clip((内側距離 - 3.8) / .9, 0, 1)
    標高 = 混合 * 標高 + (1 - 混合) * np.clip(標高, 1.78, 2.12)
    # 既存下段の端に最初の一列を正確に合わせます。
    継目 = np.maximum(距離 - 断面[1, 0], 奥行 - 10.5)
    度合 = np.clip(継目 / 2.2, 0, 1)
    接続 = (距離 < 断面[1, 0] + 2.25) & (奥行 <= 11.1)
    標高[接続] = 2 + (標高[接続] - 2) * 度合[接続]
    # 豊洲公園手前の擁壁は、奥行1mの平均化で斜面にせず、直立する両縁を別々に支えます。
    内 = (距離 >= 1558) & (距離 <= 1718) & (奥行 >= 47.25) & (奥行 <= 49.0)
    壁位置 = np.interp(距離[内], [1558, 1704, 1718], [48.14, 48.47, 48.5])
    壁面 = np.clip((奥行[内] - 壁位置 + .055) / .11, 0, 1)
    壁高 = np.interp(距離[内], [1558, 1560, 1704, 1718], [2.00, 5.40, 5.40, 1.96])
    標高[内] = 1.94 + 壁面 * (壁高 - 1.94)
    return 園路と地山の取り合い(距離, 奥行, 標高)


def 実測色(点, 地表点):
    """
    機能：地盤のレーザーに付随する写真色で舗装・芝・園路をテクスチャに記録します。
    引数は全測点（ndarray）と地盤点の真偽配列（ndarray）。返り値はありません。
    """
    地盤点 = 点[地表点]
    木 = cKDTree(地盤点[:, :2])
    画像 = np.empty((256, 4096, 3), dtype='u1')
    for 行 in range(0, 256, 16):
        距離, 奥行 = np.meshgrid(np.linspace(0, 長さ, 4096), np.linspace(86, 0, 256)[行:行 + 16])
        質問 = np.column_stack((距離.ravel(), 奥行.ravel()))
        差, 番号 = 木.query(質問, k=3, workers=4)
        重み = 1 / np.maximum(差, .06) ** 2
        色 = (地盤点[番号, 4:] * 重み[:, :, None]).sum(1) / 重み.sum(1)[:, None]
        for 開始, 終了 in 設定['水際の上を横断する箇所（基線メートル）'].values():
            内 = (質問[:, 0] > 開始) & (質問[:, 0] < 終了)
            比 = ((質問[内, 0] - 開始) / (終了 - 開始))[:, None]
            前後 = []
            for 端 in (開始 - 1, 終了 + 1):
                _, 候補 = 木.query(np.column_stack((np.full(内.sum(), 端), 質問[内, 1])), k=3, workers=4)
                前後.append(地盤点[候補, 4:].mean(1))
            色[内] = 前後[0] * (1 - 比) + 前後[1] * 比
        画像[行:行 + 16] = 色.reshape(16, 4096, 3).astype('u1')
    Image.fromarray(画像).save(園内 / '北東護岸の地表色.jpg', quality=92, subsampling=0)


# ----------------------------------------


def 床(始, 終, 領域, 木, 高):
    """
    機能：矩形格子を既存の足場と区画の輪郭で切り、同じ三角形を歩行と描画に使います。
    引数は起終点（float）、構築する範囲（Geometry）、検索木（cKDTree）、地盤高（ndarray）。
    返り値は頂点と面の組（tuple）です。
    """
    横 = np.unique(np.r_[始, np.arange(np.ceil(始), 終, 2), 断面[(断面[:, 0] > 始) & (断面[:, 0] < 終), 0], 終])
    # 幅4mの遊歩道と護岸の急な折れを潰さず、横断方向を1mずつ切ります。
    奥行線 = np.arange(-1, 87, 1.0)
    # 長い坂の両端と階段の縁では上下の道路を同じ粗い三角形で横断しないようにします。
    対象 = []
    for a, d, b, e, 幅, _, _, 下接, 上接 in 立体園路['坂']:
        if max(a, b) + 5 > 始 and min(a, b) - 5 < 終:
            対象.append((min(下接, d - 幅 / 2), max(上接, e + 幅 / 2)))
    for a, b, d, _, _ in 立体園路['橋下段席']:
        if b + 2 > 始 and a - 2 < 終:
            対象.append((d - 1, d + 8))
    for s, w, d, e, _, _ in 立体園路['横断階段']:
        if s + w / 2 + 2 > 始 and s - w / 2 - 2 < 終:
            対象.append((d - 1, e + 1))
    if 対象:
        横 = np.unique(np.r_[横, np.arange(np.ceil(始), 終, 1.0)])
        奥行線 = np.unique(np.concatenate([奥行線] + [np.arange(np.floor(a) - 1, np.ceil(b) + 1, .4) for a, b in 対象]))
    if 始 < 921 and 終 > 818:
        奥行線 = np.unique(np.r_[奥行線,9.64,9.83,10.38,10.55,10.78,10.94,14.22,14.49])
        横 = np.unique(np.r_[横,[s for s in (818.65,819.55,823.15,835.1,838.4,842,916,919.6,921) if 始 < s < 終]])
    if 始 < 1718 and 終 > 1558:
        奥行線 = np.unique(np.r_[奥行線, np.arange(47.95, 48.66, .055), 49.0])
        横 = np.unique(np.r_[横, [s for s in (1558, 1560, 1704, 1718) if 始 < s < 終]])
    距離, 奥行 = np.meshgrid(横, 奥行線)
    点列 = 平面(距離, 奥行)
    四隅 = np.stack((点列[:-1, :-1], 点列[:-1, 1:], 点列[1:, 1:], 点列[1:, :-1]), axis=2).reshape(-1, 4, 2)
    区画 = shapely.polygons(四隅)
    完全 = shapely.covers(領域, 区画)
    周縁 = ~完全 & shapely.intersects(領域, 区画)
    全面 = 四隅[完全]
    面群 = [全面[:, [0, 1, 2]], 全面[:, [0, 2, 3]]]
    境界片 = shapely.get_parts(shapely.intersection(区画[周縁], 領域, grid_size=.0001))
    境界片 = 境界片[shapely.get_type_id(境界片) == 3]
    断片 = shapely.get_parts(shapely.constrained_delaunay_triangles(境界片))
    if len(断片):
        面群.append(shapely.get_coordinates(断片).reshape(-1, 4, 2)[:, :3])
    三角 = np.concatenate(面群)
    片, 端 = 三角[:, 1] - 三角[:, 0], 三角[:, 2] - 三角[:, 0]
    面積 = 片[:, 0] * 端[:, 1] - 片[:, 1] * 端[:, 0]
    三角[面積 > 0] = 三角[面積 > 0][:, [0, 2, 1]]
    位置, 索引 = np.unique(np.round(三角[np.abs(面積) > .00002].reshape(-1, 2), 4), return_inverse=True, axis=0)
    相対 = 位置 - 基点
    水平 = np.column_stack((相対 @ 沿岸, 相対 @ 陸向き))
    標高 = 地盤高(水平, 木, 高)
    return np.column_stack((位置[:, 0], 標高, 位置[:, 1])), 索引.reshape(-1, 3)


def 樹冠と施設(始, 終, 点, 木, 高):
    """
    機能：測点から地上にまとまって立つ樹冠と小施設を選び、空隙や橋を跨ぐ面を除きます。
    引数は区間始終（float）、全点（ndarray）、地盤検索木（cKDTree）、地盤高（ndarray）。
    返り値は小施設の頂点・測量色・面と、測量に合わせた樹木の位置・縮尺（tuple）です。
    """
    縦 = np.arange(np.ceil(始 / .75) * .75, 終 + .001, .75)
    距離, 奥行 = np.meshgrid(縦, np.arange(4, 86, .75))
    質問 = np.column_stack((距離.ravel(), 奥行.ravel()))
    周辺 = 点[(点[:, 0] >= 始 - 1.5) & (点[:, 0] <= 終 + 1.5)]
    上木 = cKDTree(周辺[:, :2])
    遠さ, 番号 = 上木.query(質問, k=9, workers=4)
    上 = np.quantile(周辺[番号, 2], .80, axis=1).reshape(距離.shape)
    色 = np.median(周辺[番号, 4:], axis=1).reshape(*距離.shape, 3)
    _, 近傍 = 木.query(質問, k=5, workers=4)
    下 = np.median(高[近傍], axis=1).reshape(距離.shape)
    平滑面 = median_filter(上, size=3)
    滑らかな樹冠 = gaussian_filter(平滑面, sigma=.7)
    水平 = 平面(距離, 奥行)
    有効 = (上 - 下 > 1.05) & (上 - 下 < 13) & (遠さ[:, 0].reshape(距離.shape) < 1)
    有効 &= (奥行 > np.interp(距離, *断面.T) + 5.3) & shapely.contains_xy(被覆, 水平[:, :, 0], 水平[:, :, 1])
    # 既存モデルの庭木、都市模型の橋や市場棟を重ねません。
    有効 &= (距離 >= 154) & ((色[:, :, 1] > 色[:, :, 2] + 8) | (上 - 下 < 4.5))
    for 開始, 終了 in 設定['水際の上を横断する箇所（基線メートル）'].values():
        有効 &= (距離 < 開始) | (距離 > 終了)
    # 橋北の建物外装や衝立から返った点を樹冠や黒い多面体として二重に立てないよう、
    # 航空写真と都市模型で確認した建物際、衝立の範囲を取り除きます。
    既設建物 = Polygon(立体園路['橋北の建物外装に含む測量範囲'])
    有効 &= ~shapely.contains_xy(既設建物,距離,奥行)
    有効 &= ~((距離 > 818.6) & (距離 < 919.5) & (奥行 > 8.95) & (奥行 < 15.5))
    # 舗装、手すり、段席を低木として重ねないよう実形状が占める幅だけを取り除きます。
    for a, d, b, e, 幅, _, _, _, _ in 立体園路['坂']:
        t = np.clip((距離 - a) / (b - a), 0, 1)
        有効 &= ~((距離 >= min(a, b) - 4.5) & (距離 <= max(a, b) + 4.5) &
                (abs(奥行 - (d + t * (e - d))) <= 幅 / 2 + .9))
        # 桟橋から見た沿岸210〜215mでは、陸側の鋼製縦格子の反射点が赤茶色の膨らみになっていました。
        # 土手の上端の手すりなど、同じ庭園設備に付いた反射は本物の葉の色と分けて取り除きます。
        赤茶 = (色[:, :, 0] > 色[:, :, 1] + 19) & (色[:, :, 1] < 色[:, :, 2] + 20)
        有効 &= ~((距離 >= min(a,b)-2) & (距離 <= max(a,b)+2) &
                (abs(奥行-(d+t*(e-d))) < 幅/2+4.1) & 赤茶)
    for s, w, d, e, _, _ in 立体園路['横断階段']:
        有効 &= ~((abs(距離 - s) < w / 2 + .65) & (奥行 > d - .8) & (奥行 < e + .8))
    領域, _ = label(binary_closing(有効))
    頂点, 配色, 面列, 樹姿 = [], [], [], []
    開始番号 = 0
    for id, 範囲 in enumerate(find_objects(領域), 1):
        行, 列 = np.where(領域[範囲] == id)
        if len(行) < 8:
            continue
        行 += 範囲[0].start
        列 += 範囲[1].start
        色群 = 色[行, 列]
        葉 = np.median(色群[:, 1] - 色群[:, 2]) > 8
        比高 = 上[行, 列] - 下[行, 列]
        大きさ = max(np.ptp(行), np.ptp(列))
        ばらつき = np.quantile(比高, .88) - np.quantile(比高, .18)
        樹形 = 葉 or (大きさ < 20 and ばらつき > .65)
        if 樹形 and np.quantile(比高, .78) >= 1.90:
            # 樹冠を粗い傾斜三角形で塞がず、測点の局所的な高まりを一本ずつ園内の枝葉に置き換えます。
            採用 = []
            位置群 = 水平[行, 列]
            平滑頂部 = 滑らかな樹冠[行, 列]
            for i in np.argsort(平滑頂部 - 下[行, 列])[::-1]:
                樹高 = min(float(平滑頂部[i] - 下[行[i], 列[i]]), 10.)
                if 樹高 < 2.15:
                    break
                if any(np.linalg.norm(位置群[i] - 位置群[j]) < min(5.4, 1.9 + .48 * 樹高) for j in 採用):
                    continue
                採用.append(i)
                x, z = 位置群[i]
                樹幅 = np.clip(.65 * np.sqrt(len(行) / max(1., len(採用))) * .75, .8, min(3.0, 樹高 * .56))
                回転 = float((x * 25.2 + z * 16.4) % 360)
                樹姿.append([x, 下[行[i], 列[i]], z, 樹幅 / .85, 樹高 / 2.33, 回転])
            continue
        if not 葉 and (np.ptp(列) > 33 or np.ptp(行) > 33):
            continue
        格子 = np.full((np.ptp(行) + 1, np.ptp(列) + 1), -1, int)
        格子[行 - 行.min(), 列 - 列.min()] = np.arange(len(行))
        a,b,c,d = 格子[:-1, :-1], 格子[:-1, 1:], 格子[1:, 1:], 格子[1:, :-1]
        三角 = np.vstack((np.stack((a,b,c), -1).reshape(-1, 3), np.stack((a,c,d), -1).reshape(-1, 3)))
        三角 = 三角[(三角 >= 0).all(1)]
        if not len(三角):
            continue
        辺 = np.vstack((三角[:, [0, 1]], 三角[:, [1, 2]], 三角[:, [2, 0]]))
        _, 出現, 回数 = np.unique(np.sort(辺, axis=1), axis=0, return_index=True, return_counts=True)
        外辺 = 辺[出現[回数 == 1]]
        q = 水平[行, 列]
        先端 = 平滑面[行, 列]
        if 葉:
            色群 = 色群 * [.77, .96, .68]
        上面 = np.column_stack((q[:, 0], 先端, q[:, 1]))
        底面 = 上面.copy()
        底面[:, 1] = np.maximum(下[行, 列] + .3, 上面[:, 1] - 1.35) if 葉 else 下[行, 列]
        表 = np.vstack((上面, 底面))
        彩 = np.vstack((色群, 色群 * .56))
        数 = len(行)
        壁 = np.vstack((np.c_[外辺[:, 0], 外辺[:, 0] + 数, 外辺[:, 1]], np.c_[外辺[:, 1], 外辺[:, 0] + 数, 外辺[:, 1] + 数]))
        全面 = np.vstack((三角, 壁))
        if 葉:
            # 樹冠にまとめられた木立には、およそ四メートル間隔で細い幹を実際の葉の下に置きます。
            格番号 = np.floor(q / 4.5).astype(int)
            _, 代表 = np.unique(格番号, axis=0, return_index=True)
            for i in 代表:
                if 上面[i, 1] - 下[行[i], 列[i]] < 2.7:
                    continue
                角 = np.arange(5) * (2 * np.pi / 5)
                環 = np.c_[q[i, 0] + .085 * np.cos(角), np.full(5, 下[行[i], 列[i]]), q[i, 1] + .085 * np.sin(角)]
                冠 = 環.copy()
                冠[:, 1] = 底面[i, 1]
                番 = np.arange(5)
                隣 = (番 + 1) % 5
                幹 = np.vstack((np.c_[番, 番 + 5, 隣], np.c_[隣, 番 + 5, 隣 + 5])) + len(表)
                表 = np.vstack((表, 環, 冠))
                彩 = np.vstack((彩, np.tile([88, 73, 60], (10, 1))))
                全面 = np.vstack((全面, 幹))
        頂点.append(表)
        配色.append(彩)
        面列.append(全面 + 開始番号)
        開始番号 += len(表)
    if not 頂点:
        return np.empty((0, 3)), np.empty((0, 3)), np.empty((0, 3), int), 樹姿
    return np.concatenate(頂点), np.concatenate(配色), np.concatenate(面列), 樹姿


# ----------------------------------------


def 岸壁(始, 終, 木, 高):
    """
    機能：既存模型の端から豊洲公園まで、地表の護岸端から海面下に達する立面を閉じます。
    引数は区画始終（float）、検索木（cKDTree）、地盤高（ndarray）。
    返り値は岸壁の頂点・色・面（tuple）です。
    """
    始 = max(始, 断面[1, 0])
    if 始 >= 終:
        return np.empty((0, 3)), np.empty((0, 3)), np.empty((0, 3), int)
    距離 = np.unique(np.r_[始, np.arange(np.ceil(始), 終, 2), 断面[(断面[:, 0] > 始) & (断面[:, 0] < 終), 0], 終])
    奥行 = np.interp(距離, *断面.T)
    水平 = 平面(距離, 奥行)
    上 = 地盤高(np.c_[距離, 奥行], 木, 高)
    点 = np.concatenate([np.c_[水平[:, 0], 高さ, 水平[:, 1]] for 高さ in (上, 上 - .19, np.zeros(len(上)), np.full(len(上), -.75))])
    色 = np.repeat([[150, 140, 129], [104, 102, 98], [63, 71, 65], [47, 58, 52]], len(上), axis=0)
    番 = np.arange(len(上) - 1)
    面 = np.concatenate([np.vstack((np.c_[番, 番 + len(上), 番 + 1], np.c_[番 + 1, 番 + len(上), 番 + len(上) + 1])) + 段 * len(上) for 段 in range(3)])
    return 点, 色, 面


def 市場の桟橋(点):
    """
    機能：航空写真で読み取った鋼橋・スロープ・桟橋の輪郭を測点高で結び、歩道の上に桁下空間を残します。
    引数は北東沿岸の測量点（ndarray）。返り値は施設の頂点・色・面（tuple）です。
    """
    上部 = 点[(点[:, 0] > 250) & (点[:, 0] < 474) & (点[:, 1] < 21) & (点[:, 2] > 1.5) & (点[:, 2] < 5.8)]
    木 = cKDTree(上部[:, :2])
    頂点, 色, 面 = [], [], []

    def 板(断面列, 厚み, 基本色, 白線=False):
        """
        機能：端の断面の左右から天板と桁の底をつなぎ、法線方向に厚みを持たせます。
        引数は各断面の左・右の沿岸座標と標高（list）、厚み（float）、基調色（list）、白線の指定（bool）。
        返り値はありません。
        """
        四辺 = []
        for 左, 右, 高さ in 断面列:
            for 地点 in (左, 右):
                _, 近傍 = 木.query(地点, k=5)
                測量色 = np.median(上部[近傍, 4:], axis=0)
                基色 = np.array(基本色) * .65 + 測量色 * .35
                x, z = 平面(*地点)
                四辺.append([[x, 高さ, z], [x, 高さ - 厚み, z]])
                頂点.extend(四辺[-1])
                色.extend([基色, 基色 * .58])
        先頭 = len(頂点) - len(四辺) * 2
        for i in range(len(断面列) - 1):
            a = 先頭 + i * 4
            for 四隅 in ((0, 4, 6, 2), (1, 3, 7, 5), (0, 1, 5, 4), (2, 6, 7, 3)):
                p, q, r, s = (a + k for k in 四隅)
                面.extend([[p, q, r], [p, r, s]])
        for a in (先頭, len(頂点) - 4):
            面.extend([[a, a + 2, a + 3], [a, a + 3, a + 1]])
        if 白線:
            for i in range(len(断面列) - 1):
                線 = []
                for 左, 右, 高さ in 断面列[i:i + 2]:
                    横 = np.array(右) - 左
                    中心 = (np.array(右) + 左) / 2
                    for 符号 in (-1, 1):
                        x, z = 平面(*(中心 + 横 * 符号 * .085 / np.linalg.norm(横)))
                        線.append([x, 高さ + .012, z])
                a = len(頂点)
                頂点.extend(線)
                色.extend([[204, 199, 181]] * 4)
                面.extend([[a, a + 2, a + 1], [a + 1, a + 2, a + 3]])

    # ----------------------------------------
    # 二つの接続断面を共有し、車路が沖向きから護岸と平行へ曲がる形を残します。
    板([((253.7, 18.0), (273.5, 18.0), 5.41),
        ((253.7, 1.0), (273.5, 1.0), 5.32),
        ((253.8, -12.8), (275.5, -1.4), 5.29),
        ((276.0, -12.8), (276.0, -1.4), 5.1),
        ((290.0, -12.8), (290.0, -1.4), 4.18),
        ((307.0, -12.8), (307.0, -1.4), 2.6),
        ((319.0, -12.8), (319.0, -1.4), 1.83)], .43, [133, 131, 125], True)
    板([((319.0, -21.6), (319.0, -2.0), 1.83),
        ((469.8, -21.6), (469.8, -2.0), 1.83)], .72, [172, 169, 156])
    return np.array(頂点), np.array(色), np.array(面)


# ----------------------------------------


def 豊洲公園の前景(格納先):
    """
    豊洲公園に到着した目線で見える園路の続きと芝地を、護岸の終端から約130m先まで実測色で描きます。
    引数はLASの格納先（Path）です。返り値（tuple）は描画専用の頂点、色、三角形です。
    """
    終点 = 護岸[-1]
    例点 = []
    with laspy.open(格納先 / '09LD2980.las') as 元:
        for 点 in 元.chunk_iterator(500000):
            東 = np.asarray(点.x) + 5171.381 - 終点[0]
            北 = np.asarray(点.y) + 39684.567 - 終点[1]
            s, d = 東 * 沿岸[0] + 北 * 沿岸[1], 東 * 陸向き[0] + 北 * 陸向き[1]
            h = np.asarray(点.z)
            内 = (点.classification == 2) & (s > -3) & (s < 135) & (d > -98) & (d < 110) & (h > .85) & (h < 12)
            if 内.any():
                色 = [np.asarray(成分)[内] // 256 for 成分 in (点.red, 点.green, 点.blue)]
                例点.append(np.column_stack((s[内], d[内], h[内], *色)))
    例点 = np.concatenate(例点)
    距離, 奥 = np.meshgrid(np.arange(0, 132, 1.5), np.arange(-96, 109, 1.5))
    格子 = np.column_stack((距離.ravel(), 奥.ravel()))
    差, 番号 = cKDTree(例点[:, :2]).query(格子, k=5, workers=4)
    高さ = np.median(例点[番号, 2], axis=1)
    色 = np.median(例点[番号, 3:], axis=1)
    位置 = 終点 + 格子[:, :1] * 沿岸 + 格子[:, 1:] * 陸向き
    頂点 = np.column_stack((位置[:, 0], 高さ, 位置[:, 1]))
    順 = np.arange(len(格子)).reshape(距離.shape)
    a, b, c, d = 順[:-1, :-1], 順[:-1, 1:], 順[1:, 1:], 順[1:, :-1]
    三角 = np.vstack((np.stack((a,b,c), -1).reshape(-1,3), np.stack((a,c,d), -1).reshape(-1,3)))
    # 海面や建物の下で地盤点が途切れた場所に架空の足場を描かないようにします。
    三角 = 三角[(差[三角, 0] < 1.8).all(axis=1)]
    return 頂点, 色, 三角


# ----------------------------------------


def 沿岸建物内(位置):
    """
    機能：施設の全周模型と重なる補助点を、実測した外形で識別します。
    引数はワールド座標の測点列（ndarray）。返り値は建物の足元にある点のマスク（ndarray）です。
    """
    sn = (位置[:,[0,2]] - 基点) @ np.c_[沿岸,陸向き]
    return shapely.contains_xy(建築平面,sn[:,0],sn[:,1])


def 実行(格納先):
    """
    機能：全区間の描画地形・歩行面・樹木を、近傍だけ描画できる約120mずつの区画に書き出します。
    引数は東京都点群LASの格納先（Path）。返り値はありません。
    """
    点 = 測点を読む(格納先)
    地表点 = (点[:, 3] == 2) & (点[:, 2] > .85) & (点[:, 2] < 10.0)
    高 = 点[地表点, 2]
    木 = cKDTree(点[地表点, :2])
    実測色(点, 地表点)
    領域 = shapely.difference(被覆, 既存の足場(), grid_size=.0001)
    shapely.prepare(領域)
    区切 = np.r_[np.arange(0, 長さ, 120), 長さ]
    木立 = []
    保存先 = 園内 / '北東護岸の測量模型.toyosunorth'
    仮出力 = 保存先.with_suffix('.toyosunorth.tmp')
    with 仮出力.open('wb') as 書込:
        書込.write(b'TYN1' + struct.pack('<i', len(区切) - 1))
        for 始, 終 in zip(区切[:-1], 区切[1:]):
            頂点, 三角 = 床(始, 終, 領域, 木, 高)
            表, 色, 外装, 樹姿 = 樹冠と施設(始, 終, 点, 木, 高)
            # 旧ランニングスタジアムと全周復元した沿岸棟の屋根が作った、擬似樹冠と三角片を除きます。
            if len(外装):
                外装 = 外装[~沿岸建物内(表)[外装].any(axis=1)]
            if 樹姿:
                樹姿 = np.asarray(樹姿)[~沿岸建物内(np.asarray(樹姿))]
            木立.append(樹姿)
            立面, 岩色, 堤 = 岸壁(始, 終, 木, 高)
            外装 = np.vstack((外装, 堤 + len(表)))
            表 = np.vstack((表, 立面))
            色 = np.vstack((色, 岩色))
            if 終 == 長さ:
                前景, 地表色, 芝地 = 豊洲公園の前景(格納先)
                外装 = np.vstack((外装, 芝地 + len(表)))
                表 = np.vstack((表, 前景))
                色 = np.vstack((色, 地表色))
            for 座標, 彩, 面 in ((頂点, None, 三角), (表, 色, 外装)):
                書込.write(struct.pack('<ii', len(座標), 面.size))
                書込.write(座標.astype('<f4').tobytes())
                if 彩 is not None:
                    書込.write(np.clip(彩, 0, 255).astype('u1').tobytes())
                書込.write(面.astype('<i4').tobytes())
            print('沿岸', 始, 終, '地表と樹冠の面数', len(三角), len(外装), flush=True)
        点列, 配色, 面列 = 市場の桟橋(点)
        書込.write(struct.pack('<ii', len(点列), 面列.size))
        書込.write(点列.astype('<f4').tobytes())
        書込.write(np.clip(配色, 0, 255).astype('u1').tobytes())
        書込.write(面列.astype('<i4').tobytes())
        for 樹姿 in 木立:
            書込.write(struct.pack('<i', len(樹姿)))
            書込.write(np.asarray(樹姿, dtype='<f4').reshape(-1, 6).tobytes())
        print('測量の樹冠に合わせた木の本数', sum(len(樹姿) for 樹姿 in 木立), flush=True)
    仮出力.replace(保存先)


if __name__ == '__main__':
    引数 = argparse.ArgumentParser(description=__doc__)
    引数.add_argument('図郭の格納先', type=Path)
    実行(引数.parse_args().図郭の格納先)
