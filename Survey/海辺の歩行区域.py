"""南東と北東の測量区間を北西角で接続し、表示済みの地表を歩ける外周を作ります。"""
import json
from pathlib import Path

import shapely
from PIL import Image, ImageDraw
from shapely.geometry import Polygon, box
from shapely.geometry.polygon import orient


def 座標列(多角形):
    """
    時計回りの座標をUnityの床クリッピングに渡せる精度で取り出します。
    引数は多角形（Polygon）です。返り値（list）は東距・北距の組の配列です。
    """
    return [[round(x, 5), round(z, 5)] for x, z in list(orient(多角形, sign=-1).exterior.coords)[:-1]]


def 作成(資料庫):
    """
    既存の座席周辺と二つの帯を結び、既存歩行床と重ならない先端部の床区画を抽出します。
    引数は測量資料のフォルダー（Path）です。返り値はありません（None）。
    """
    南東 = json.loads((資料庫 / '南東護岸.json').read_text(encoding='utf-8-sig'))
    北東 = json.loads((資料庫 / '北東護岸.json').read_text(encoding='utf-8-sig'))
    南の海始, 南の海終, 南の陸終, 南の陸始 = 南東['帯の平面外周']
    北岸, 北内 = 北東['護岸の折線'], 北東['陸側の折線']
    # 折り返す先端の内側で二つの帯は重なります。外周だけを一度結合して内壁を除きます。
    南帯 = Polygon([南の海始, 南の海終, 南の陸終, 南の陸始])
    北帯 = Polygon(北岸 + 北内[::-1])
    先端 = Polygon([南の海始, 北岸[0], 北内[0], 南の陸始]).convex_hull
    従来 = Polygon(南東['全体の平面外周'])
    輪郭 = shapely.union_all([北帯, 南帯, 先端, 従来], grid_size=.00001)
    # 先端の幅数cmの測量線のずれは笠石内。実際の海側には一続きの柵があります。
    全岸 = [南の海終, 南の海始] + 北岸
    # 手作りした従来の木段・広場・園路は全てこの範囲内です。北東の遠方には専用実測床が付きます。
    追加 = 輪郭.intersection(box(-40, -330, 285, 175)).difference(従来)
    区画 = [座標列(面) for 面 in shapely.get_parts(shapely.constrained_delaunay_triangles(追加))
          if 面.area > .0000005]
    記録 = {'基準': '先端の既存精密床、南東の実測帯、豊洲公園へ至る北東の実測帯を結合。東向きX、北向きZ、単位メートル。',
          '歩行外周': 座標列(輪郭), '北東の護岸': 北岸, '全区間の護岸': 全岸,
          '先端部の追加床区画': 区画, '平面面積平方メートル': round(輪郭.area)}
    (資料庫 / '海辺の歩行区域.json').write_text(json.dumps(記録, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')

    # ----------------------------------------
    # 近景の上に都市模型の粗い地盤がかぶるのを防ぐマスク。画像上端がUnityのV=1になります。
    画像 = Image.new('L', (2048, 256))
    頂点 = [(x * .77 + z * .638 + 32, 255 - 2 * (x * .638 - z * .77 + 16))
          for x, z in 北帯.buffer(.40, join_style='mitre').exterior.coords]
    ImageDraw.Draw(画像).polygon(頂点, fill=255)
    画像.save(資料庫.parent / 'Assets/Toyosu/Skyline/北東護岸の地盤範囲.png')


if __name__ == '__main__':
    作成(Path(__file__).resolve().parent)
