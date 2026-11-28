"""東京都の建築物モデルと色付き点群から豊洲公園の建築景観を生成します。"""
import argparse
import collections
import gzip
import hashlib
import io
import json
import math
from pathlib import Path
import struct
import urllib.request
import zipfile

import DracoPy
import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from scipy.ndimage import distance_transform_edt
from scipy.spatial import cKDTree
from shapely.geometry import Polygon
from shapely.ops import unary_union
from ドック広場の実測 import 広場を作る


根 = Path(__file__).resolve().parents[1]
遠景 = 根 / 'Assets/Toyosu/Skyline'
出力 = 遠景 / '豊洲の街並み'
地物 = json.loads((根 / 'Survey/豊洲の建築地物.json').read_text('utf-8'))
対象屋根 = {'03b3d33f', '9070b119', '7881a984'}
屋上面 = '市場の屋上測量色'
経度, 緯度 = np.radians([139.7762289, 35.6422893])
法線長 = 6378137 / math.sqrt(1 - .0066943799901413 * math.sin(緯度) ** 2)
地心 = np.array([(法線長 + 35.73) * math.cos(緯度) * math.cos(経度),
               (法線長 + 35.73) * math.cos(緯度) * math.sin(経度),
               (法線長 * (1 - .0066943799901413) + 35.73) * math.sin(緯度)])
東北 = np.array([[-math.sin(経度), math.cos(経度), 0],
                 [math.cos(緯度)*math.cos(経度), math.cos(緯度)*math.sin(経度), math.sin(緯度)],
                 [-math.sin(緯度)*math.cos(経度), -math.sin(緯度)*math.sin(経度), math.cos(緯度)]])


def 取得(url, 作業先):
    """
    機能：同じ配信元を再利用可能なキャッシュに保存して読みます。
    引数は配信元（str）と作業先（Path）。返り値はファイル（Path）です。
    """
    ファイル = 作業先 / hashlib.sha256(url.encode()).hexdigest()
    if not ファイル.exists():
        with urllib.request.urlopen(url, timeout=90) as 応答:
            仮 = ファイル.with_suffix('.part')
            with 仮.open('wb') as 保存:
                while 塊 := 応答.read(1 << 20):
                    保存.write(塊)
            仮.replace(ファイル)
    return ファイル


def 外装画像(元画像, UV群, 名称, 辺):
    """
    機能：使用する写真領域を残し、窓開口の局所的な陰影をアルファに保存します。
    引数は元画像（Image）、UV三角形群（list）、保存名（str）、最長辺（int）。返り値はありません。
    """
    画像 = 元画像.convert('RGB')
    画像.thumbnail((辺, 辺), Image.Resampling.LANCZOS)
    幅, 高さ = 画像.size
    有効 = Image.new('L', (512, 512))
    筆 = ImageDraw.Draw(有効)
    for UV in UV群:
        for 三角 in UV:
            筆.polygon([tuple(点) for 点 in 三角 * 512], fill=255)
    余白 = 有効.filter(ImageFilter.MaxFilter(5)).resize((幅, 高さ), Image.Resampling.NEAREST)
    台 = Image.new('RGB', (幅, 高さ), (67, 71, 75))
    台.paste(画像, mask=余白)
    輝度 = 台.convert('L')
    灰 = np.asarray(輝度, np.float32)
    暗部 = np.zeros_like(灰)
    for 半径, 重み in ((1.3, .54), (4., .46)):
        差 = np.asarray(輝度.filter(ImageFilter.GaussianBlur(半径)), np.float32) - 灰
        周囲 = Image.fromarray(np.uint8(np.minimum(abs(差) * 4, 255)))
        偏差 = np.asarray(周囲.filter(ImageFilter.GaussianBlur(半径 * 2)), np.float32) / 4
        暗部 += 重み * np.clip((差 / (偏差 + 2.) + .02) / 1.12, 0, 1) * np.clip((偏差 - .7) / 4, 0, 1)
    台.putalpha(Image.fromarray(np.uint8(暗部.clip(0, 1) * 255)))
    台.save(出力 / (名称 + '.png'), compress_level=6)


def 建物を読む(作業先, 対象表=None, 写真付き=True, 写真の処理=外装画像):
    """
    機能：対象地物の全方位の三角形と外装UVをPLATEAUの原典から展開します。
    引数は作業先（Path）、対象を変更する地物表（dictまたはNone）、写真出力の有無（bool）、外装写真の処理（callable）。
    返り値は地物ごとの三角形記録（dict）です。
    """
    建物 = collections.defaultdict(list)
    配信 = collections.defaultdict(set)
    一覧 = 地物 if 対象表 is None else 対象表
    for 番号, 資料 in 一覧.items():
        配信[資料['配信元']].add(番号)
    for 資料番号, (url, 対象) in enumerate(sorted(配信.items())):
        生 = 取得(url, 作業先).read_bytes()
        _, _, _, 表長, 表バイナリ, 属性長, 属性バイナリ = struct.unpack_from('<4s6I', 生)
        表頭 = 28 + 表長 + 表バイナリ
        属性 = json.loads(生[表頭:表頭 + 属性長])
        該当 = {属性['gml_id'].index(番号): 番号 for 番号 in 対象}
        起点 = 表頭 + 属性長 + 属性バイナリ
        JSON長 = struct.unpack_from('<I', 生, 起点 + 12)[0]
        内容 = json.loads(生[起点 + 20:起点 + 20 + JSON長])
        バイト列 = memoryview(生)[起点 + 28 + JSON長:]
        元位置 = 内容['extensions']['CESIUM_RTC']['center']
        写真領域 = collections.defaultdict(list)
        for 模型 in 内容['meshes']:
            for 部品 in 模型['primitives']:
                圧縮 = 部品['extensions']['KHR_draco_mesh_compression']
                区間 = 内容['bufferViews'][圧縮['bufferView']]
                始点 = 区間.get('byteOffset', 0)
                復号 = DracoPy.decode(bytes(バイト列[始点:始点 + 区間['byteLength']]))
                面 = 復号.faces[:, [0, 2, 1]]
                番号列 = 復号.get_attribute_by_unique_id(圧縮['attributes']['_BATCHID'])['data'].ravel()[面[:, 0]]
                点 = 復号.points.astype('float64')[:, [0, 2, 1]]
                点[:, 1] *= -1
                点 = ((点 + 元位置 - 地心) @ 東北.T).astype('float32')
                材質 = 内容.get('materials', [{}])[部品.get('material', 0)]
                写真 = 材質.get('pbrMetallicRoughness', {}).get('baseColorTexture')
                UV = None
                if 写真 is not None and 'TEXCOORD_0' in 圧縮['attributes']:
                    UV = 復号.get_attribute_by_unique_id(圧縮['attributes']['TEXCOORD_0'])['data']
                    参照 = 内容['textures'][写真['index']]
                    画像番号 = (参照 if 'source' in 参照 else 参照['extensions']['EXT_texture_webp'])['source']
                for 順, 番号 in 該当.items():
                    索引 = 面[番号列 == 順]
                    if not len(索引):
                        continue
                    使用 = 写真付き and UV is not None and not 一覧[番号]['区分'].startswith('既存')
                    名 = f'街区外装{資料番号:02d}_{画像番号}' if 使用 else ''
                    建物[番号].append((点[索引], 名, UV[索引] if 使用 else None))
                    if 使用:
                        写真領域[画像番号].append(UV[索引])
        for 画像番号, 使用域 in 写真領域.items():
            区間 = 内容['bufferViews'][内容['images'][画像番号]['bufferView']]
            頭 = 区間.get('byteOffset', 0)
            画像 = Image.open(io.BytesIO(バイト列[頭:頭 + 区間['byteLength']]))
            辺 = 2048 if any(番号.startswith('bldg_04f60cd9') for 番号 in 対象) else 1024
            写真の処理(画像, 使用域, f'街区外装{資料番号:02d}_{画像番号}', 辺)
    if set(建物) != set(一覧):
        raise ValueError('指定建物の一部が原典の三角形に含まれません。')
    return 建物


# ----------------------------------------


class 模型:
    """写真面と金物をそれぞれの棟、照明ごとにまとめます。"""

    def __init__(self):
        """
        機能：出力する素材・面の格納先を初期化します。
        引数はありません。返り値はありません。
        """
        self.群 = collections.defaultdict(list)

    def 登録(self, 名, 面, 色=(255, 255, 255), 種=0, 写真='', UV=None):
        """
        機能：図形を実寸座標、色、外装座標と共に格納します。
        引数は名称（str）、三角形（ndarray）、色（tuple）、種類（int）、写真名（str）、UV（ndarray）。返り値はありません。
        """
        三角 = np.asarray(面, dtype='f4').reshape(-1, 3, 3)
        if not len(三角):
            return
        self.群[名, 種, 写真].append((三角, 色, UV))

    def 桁(self, 名, a, b, 幅, 高, 色, 種=0):
        """
        機能：二端を結ぶ中実の角材を断面の幅と高さから作ります。
        引数は名（str）、両端（ndarray）、断面幅と高さ（float）、色（tuple）、種類（int）。返り値はありません。
        """
        a, b = np.asarray(a), np.asarray(b)
        軸 = b - a
        長 = np.linalg.norm(軸)
        if 長 < .025:
            return
        軸 = 軸 / 長
        横 = np.cross(軸, [1, 0, 0] if abs(軸[1]) > .98 else [0, 1, 0])
        横 *= 幅 * .5 / np.linalg.norm(横)
        縦 = np.cross(軸, 横)
        縦 *= 高 * .5 / np.linalg.norm(縦)
        点 = np.array([中 + 横 * s + 縦 * t for 中 in [a, b] for s, t in [(-1,-1),(1,-1),(1,1),(-1,1)]])
        順 = [[0,2,1],[0,3,2],[4,5,6],[4,6,7]]
        for i in range(4):
            j = (i + 1) % 4
            順 += [[i,j,j+4],[i,j+4,i+4]]
        self.登録(名, 点[順], 色, 種)

    def 保存(self, 本体=None):
        """
        機能：登録名・材質・UV・面を、Unityが再取込できる圧縮模型に格納します。
        引数は個別の出力先（PathまたはNone）。返り値はありません。
        """
        if 本体 is None:
            本体 = 出力 / '豊洲のドックと建築.toyosuport'
        仮 = 本体.with_name(本体.name + '.tmp')
        with 仮.open('wb') as 生:
            with gzip.GzipFile(filename='', fileobj=生, mode='wb', mtime=0) as f:
                f.write(struct.pack('<4sI', b'TYP1', len(self.群)))
                for (名, 種, 写真), 部品 in self.群.items():
                    for 文字 in (名, 写真):
                        値 = 文字.encode('utf-8')
                        f.write(struct.pack('<H',len(値)) + 値)
                    頂点 = np.concatenate([a for a, _, _ in 部品]).reshape(-1,3)
                    f.write(struct.pack('<BI',種,len(頂点)))
                    f.write(頂点.astype('<f4').tobytes())
                    if 写真:
                        uv = np.concatenate([q for _, _, q in 部品])
                        f.write(np.rint(np.clip(uv,0,1)*65535).astype('<u2').tobytes())
                    else:
                        色列 = np.concatenate([np.tile(c, (len(a), 1)) for a,c,_ in 部品])
                        f.write(色列.astype('u1').tobytes())
        仮.replace(本体)


def ドックを組む(物):
    """
    機能：点群の水平・鉛直断面に沿い、クレーンの台車、塔、水平トラス、跳ね橋と掘割を立体化します。
    引数は出力先（模型）。返り値はありません。
    """
    中心 = np.array([1348., 1423.])
    u, v = np.array([-.52495,.85114]), np.array([.85114,.52495])

    def 位置(a, c, h):
        """
        機能：点群断面を現地座標に直します。
        引数は長手・奥行・標高（float）。返り値は三次元点（ndarray）です。
        """
        x,z = 中心 + a*u + c*v
        return np.array([x,h,z])

    def 梁(名, p, q, 幅, 高さ, 色, 種=0):
        """
        機能：ドック座標で部材を置きます。
        引数は名（str）、両端（tuple）、幅・高さ（float）、色（tuple）、種類（int）。返り値はありません。
        """
        物.桁(名, 位置(*p), 位置(*q), 幅, 高さ, 色, 種)

    塗装, 縁 = (75,72,92), (208,196,222)
    塔, 腕, 架構 = '造船所のクレーン・台車と塔', '造船所のクレーン・水平トラス腕', 'ドック入口の跳ね橋'
    水平 = [(4.0,3.22,3.18),(7.2,2.74,2.73),(10.2,2.28,2.24),(13.95,2.15,2.04),
          (16.70,2.03,1.98),(19.05,1.64,1.52),(21.65,2.12,1.53),(24.62,2.57,1.57)]
    輪 = []
    for h, 幅, 奥 in 水平:
        軸心 = 1.38 if h < 17 else 1.38 - (h-17)*.128
        輪.append([(軸心+i*幅,-.15+j*奥,h) for i,j in [(-1,-1),(1,-1),(1,1),(-1,1)]])
    for k,列 in enumerate(輪):
        for i, A in enumerate(列):
            B = 列[(i+1)%4]
            梁(塔,A,B,.18,.18,塗装)
            if k+1 == len(輪):
                continue
            C, D = 輪[k+1][i], 輪[k+1][(i+1)%4]
            梁(塔,A,C,.27,.27,縁,1)
            梁(塔,A,D,.15,.16,縁,1)
            if k%2 == 0 or k == 5:
                梁(塔,B,C,.12,.13,縁,1)
    for c in (-2.85,2.55):
        梁(塔,(-2.5,c,3.25),(5.35,c,3.25),.91,1.40,(93,94,91))
        梁(塔,(-2.5,c,4.08),(5.35,c,4.08),.34,.35,(74,76,80))
    # 上弦高は計測断面の折れ点、下弦は約24.6m。南東に長い片持ちのアームがある。
    節 = [(-19.05,24.84),(-16.6,25.9),(-12.1,26.65),(-7.4,27.47),
         (-2.1,28.27),(1.39,28.69),(5.1,28.16),(8.6,27.17),(12.13,26.79)]
    for i,(a,h) in enumerate(節):
        for c in (-1.47,1.40):
            梁(腕,(a,c,24.57),(a,c,h),.10,.13,塗装)
            if i+1 == len(節):
                continue
            b,k = 節[i+1]
            梁(腕,(a,c,24.57),(b,c,24.57),.20,.23,縁,1)
            梁(腕,(a,c,h),(b,c,k),.15,.18,縁,1)
            梁(腕,(a,c,24.64),(b,c,k),.10,.12,塗装)
            梁(腕,(a,c,h),(b,c,24.64),.10,.12,塗装)
        梁(腕,(a,-1.47,h),(a,1.40,h),.12,.16,塗装)
        梁(腕,(a,-1.47,24.57),(a,1.40,24.57),.15,.15,塗装)
    # 測量時に約45度上がっていた床を、動画1分13秒で門越しに対岸の灯が見える通行姿勢に下ろす。
    for a, 方向 in [(-6.55,-1),(-40.8,1)]:
        for c in (-18.,-10.4):
            梁(架構,(a,c,3.89),(a,c,16.25),.39,.46,(186,185,165))
            梁(架構,(a,c,15.36),(a+方向*12.6,c,4.11),.075,.085,(90,92,91))
            梁(架構,(a-.22,c,15.58),(a+.22,c,15.58),.61,.61,(174,172,151))
        梁(架構,(a,-18.,15.8),(a,-10.4,15.8),.38,.52,(223,218,194))
        梁(架構,(a,-17.9,15.74),(a,-10.51,15.74),.44,.12,(231,203,145),2)
        端=a+方向*17.09
        梁(架構,(a,-14.2,3.98),(端,-14.2,4.09),6.85,.27,(84,80,74))
        for c in (-17.5,-10.9):
            梁(架構,(a,c,3.71),(端,c,3.82),.22,.44,(94,92,84))
            for h in (4.60,5.14):
                梁(架構,(a,c,h),(端,c,h+.11),.08,.08,(144,145,136))
            for step in np.linspace(0,1,12):
                p=a+方向*17.09*step
                梁(架構,(p,c,4.09+.11*step),(p,c,5.15+.11*step),.07,.07,(139,141,133))
        for step in np.arange(.28,17,.55):
            h=4.12+.11*step/17
            p=a+方向*step
            梁(架構,(p,-17.52,h),(p,-10.88,h),.028,.024,(132,119,102))
    岸 = '旧造船ドックの石積み・係船岸壁'
    for a,陸 in [(-9.9,1),(-37.7,-1)]:
        梁(岸,(a,-20.,1.28),(a,54.,1.28),.64,2.6,(66,70,72))
        梁(岸,(a,-20.,2.65),(a,54.,2.65),.70,.19,(136,132,120))
        梁(岸,(a+陸*2.45,-20.,2.45),(a+陸*2.45,54.,2.45),4.8,.4,(102,103,97))
        for c in np.arange(2.,55.,9.5):
            梁(岸,(a+陸*.8,c,2.62),(a+陸*.8,c,3.06),.34,.4,(67,65,59))
    for a,b,c,d in [(-9.9,-16.,54.,61.5),(-16.,-31.,61.5,61.5),(-31.,-37.7,61.5,54.)]:
        梁(岸,(a,c,1.28),(b,d,1.28),.7,2.6,(66,70,72))


# ----------------------------------------


def 外周(三角, 高さ, 簡略):
    """
    機能：指定標高より上にある屋根の投影を重ね、棟ごとに外壁の折れ・セットバックを復元します。
    引数は三角形（ndarray）、標高と簡略化幅（float）。返り値は閉じた外周線の列（list）です。
    """
    投影 = []
    for 面 in 三角[三角[:,:,1].min(axis=1) > 高さ]:
        形 = Polygon(面[:,[0,2]])
        if 形.area > .04:
            投影.append(形)
    if not 投影:
        return []
    # 原典の面ごとにDracoの丸め誤差があるため5cm以内の継ぎ目を閉じる。
    一体 = unary_union(投影).buffer(.055).buffer(-.055).simplify(簡略)
    群 = 一体.geoms if hasattr(一体,'geoms') else [一体]
    return [np.asarray(形.exterior.coords) for 形 in 群 if 形.area > 45 and 形.geom_type == 'Polygon']


def 実外周の縁(物, 名称, 平面, 高, 幅, 厚み, 色, 種=0):
    """
    機能：棟の外周を実座標の連続した見付け・軒・灯帯に変換します。
    引数は出力先（模型）、名称（str）、外周（ndarray）、高さ・幅・厚み（float）、色（tuple）、種類（int）。返り値はありません。
    """
    for a,b in zip(平面[:-1],平面[1:]):
        物.桁(名称,(a[0],高,a[1]),(b[0],高,b[1]),幅,厚み,色,種)


def 線を置く(物, 番号, 三角):
    """
    機能：動画の住宅のバルコニー層、色の異なる屋上縁と業務棟の庇を、各棟の実断面に合わせます。
    引数は出力先（模型）、地物ID（str）、実測三角形（ndarray）。返り値はありません。
    """
    短縮 = 番号[5:13]
    住宅 = 地物[番号]['用途']=='共同住宅'
    底, 頂 = np.min(三角[:,:,1]), np.max(三角[:,:,1])
    高さ = 頂-底
    if 高さ < 50:
        return
    # 晴海の3棟・豊洲の公園正面の住宅は屋根に切れ目のある発光帯が見える。
    天端灯 = 短縮 in {'0b70d0ee','b3a90d92','969853cb','dbb11d2a','bc077280','9d5e4522'}
    if 住宅:
        for 層 in np.arange(底+高さ*.12,底+高さ*.92,3.22):
            # 一地物に高さの違う二棟を含む場合も、低い棟の屋根を越えて手すりを描かない。
            断面 = 外周(三角, 層+.18, .82)
            for 輪郭 in sorted(断面,key=lambda x:-Polygon(x).area)[:2]:
                実外周の縁(物,'住宅のバルコニー外縁・'+短縮,輪郭,層,.46,.15,(43,48,57))
    if 天端灯:
        晴海 = 短縮 in {'0b70d0ee','b3a90d92','969853cb'}
        for 相対, 厚み, 色 in [(1.05,.80,(252,222,147)),(2.10,.36,(243,209,146)),(3.1,.43,(131,106,207))]:
            for 輪郭 in 外周(三角,頂-相対-1.2,.55):
                形 = Polygon(輪郭)
                # 上端を収める実壁の外側に持ち出し、傾斜屋根や厚いパラペットによる埋没を防ぐ。
                縁 = np.asarray(形.buffer(.41,join_style='mitre').exterior.coords)
                実外周の縁(物,'塔屋の屋根縁・'+短縮,縁,頂-相対,.56,厚み if 晴海 else 厚み*.72,色,2)
                if not 晴海 or 相対 != 1.05:
                    continue
                for a,b in zip(縁,縁[1:]):
                    長 = np.linalg.norm(b-a)
                    if 長 < 4.5:
                        continue
                    for f in np.linspace(0,1,round(長/3.3)+1)[:-1]:
                        x,z=a+(b-a)*f
                        物.桁('塔屋の屋根縁・'+短縮,(x,頂-3.20,z),(x,頂-.60,z),.24,.24,(194,174,128),2)


def 市場の屋根写真(作業先, 点群先):
    """
    機能：東京都の点群の最上面の色を平面に投影し、植栽、設備、平行な採光帯を屋根の原位置に記録します。
    引数はダウンロードキャッシュ（Path）、展開済みLASの格納先（Path）。返り値はありません。
    """
    寸法 = 2048
    標高 = np.full((寸法,寸法),-100.,dtype='f4')
    色 = np.zeros((寸法,寸法,3),dtype='u1')
    格納 = [f'09LD38{r}{c}' for r in (0,1,2,3) for c in (7,8,9)]
    格納 += [f'09LD39{r}0' for r in (0,1,2)]
    for 図郭 in 格納:
        las = 点群先 / (図郭+'.las')
        if not las.exists():
            zip先 = 取得('https://gic-tokyo.s3.ap-northeast-1.amazonaws.com/2024/dig/lp/'+図郭+'.zip',作業先)
            with zipfile.ZipFile(zip先) as z:
                名 = next(n for n in z.namelist() if n.lower().endswith('.las'))
                las.write_bytes(z.read(名))
        with las.open('rb') as f:
            見出し = f.read(375)
        地点数 = struct.unpack_from('<I',見出し,107)[0]
        先頭 = struct.unpack_from('<I',見出し,96)[0]
        行長 = struct.unpack_from('<H',見出し,105)[0]
        if 見出し[104] != 3:
            raise ValueError('点群のRGBの形式が異なります。'+図郭)
        原点 = np.array(struct.unpack_from('<3d',見出し,155)) + [5171.381,39684.567,0]
        目盛り = np.array(struct.unpack_from('<3d',見出し,131))
        元 = np.memmap(las,mode='r',dtype='u1')
        座標 = np.ndarray((地点数,3),dtype='<i4',buffer=元,offset=先頭,strides=(行長,4))
        色値 = np.ndarray((地点数,3),dtype='<u2',buffer=元,offset=先頭+28,strides=(行長,2))
        for 開始 in range(0,地点数,400000):
            点 = 座標[開始:開始+400000] * 目盛り + 原点
            横 = np.floor((点[:,0]-192)*寸法/1024).astype('i4')
            縦 = np.floor((704-点[:,1])*寸法/1024).astype('i4')
            有効 = (横>=0)&(横<寸法)&(縦>=0)&(縦<寸法)&(点[:,2]>12)
            x,y,z = 横[有効],縦[有効],点[有効,2].astype('f4')
            np.maximum.at(標高,(y,x),z)
            上 = z >= 標高[y,x]-.035
            色[y[上],x[上]] = (色値[開始:開始+400000][有効][上]//256).astype('u1')
    穴 = (標高<-50)
    近傍 = distance_transform_edt(穴,return_distances=False,return_indices=True)
    色[穴] = 色[近傍[0][穴],近傍[1][穴]]
    Image.fromarray(色).save(出力 / (屋上面+'.jpg'),quality=91,subsampling=0)


def 商業棟の公園側を組む(物):
    """
    機能：実外壁写真に写る公園側１階の連続した庇と、その下にある商業棟の開口を立体化します。
    引数は出力先（模型）。返り値はありません。
    """
    def 点(a,h,出幅):
        """
        機能：建物南西の外壁と庇の座標に変換します。
        引数は壁に沿う位置・高さ・外壁からの出幅（float）。返り値は三次元点（ndarray）です。
        """
        x,z=np.array([1443.,1330.])+a*np.array([.64018,-.76822])+(-.43+.0132*a+出幅)*np.array([-.76822,-.64018])
        return np.array([x,h,z])
    名='商業棟の公園側・列柱と店舗の庇'
    灯='商業棟の公園側・庇下の照明とガラス入口'
    for h,幅,厚,色 in [(8.32,2.65,.17,(125,133,130)),(8.13,.16,.18,(120,131,133))]:
        物.桁(名,点(-14.6,h,1.40),点(14.9,h,1.40),幅,厚,色)
    for k,a in enumerate(np.arange(-14.4,14.5,1.52)):
        b=a+1.44
        色=[(89,104,110),(128,139,137),(79,96,102),(151,146,126),(135,139,130),(107,124,126)][k%6]
        框=[点(a,5.13,.10),点(b,5.13,.10),点(b,7.69,.10),点(a,7.69,.10)]
        物.登録(灯,[框[:3],(框[0],框[2],框[3])],色,2)
        物.桁(名,点(a,5.10,.17),点(a,7.96,.17),.075,.08,(75,83,83))
        物.桁(名,点(a,7.22,.18),点(b,7.22,.18),.09,.10,(95,102,99))
        if k%3==0:
            物.桁(灯,点(a,8.13,1.96),点(b,8.13,1.96),.22,.10,(231,213,177),2)
        if k%5==0:
            物.桁(名,点(a,5.05,2.37),点(a,8.26,2.37),.16,.16,(125,131,125))


def タワーブリッジを組む(物):
    """
    機能：実測した高架歩廊の床勾配、塔から張り出す踊り場、手すり、見付の金色の灯を組み立てます。
    引数は出力先（模型）。返り値はありません。
    """
    def 点(a,w,h):
        """
        機能：歩廊の座標をワールドに変換します。
        引数は塔からの距離・幅方向・標高（float）。返り値は三次元点（ndarray）です。
        """
        x,z=np.array([353.,253.])+a*np.array([.64018,-.76822])+w*np.array([.76822,.64018])
        return np.array([x,h,z])

    def 床高(a):
        """
        機能：点群から求めた歩廊床の標高を取得します。
        引数は塔からの距離（float）。返り値は床高（float）です。
        """
        return 27.39+a*.0084

    名='市場のタワーブリッジ・床桁と手すり'
    灯='市場のタワーブリッジ・金色の縁照明'
    for 始,終 in ((-9.34,-4.4),(4.6,56.4)):
        物.桁(名,点(始,.12,床高(始)-.50),点(終,.12,床高(終)-.50),2.81,.88,(111,112,104))
        for w in (-1.31,1.55):
            for 高,厚,色,先,種 in [(-.65,.29,(132,131,114),名,0),(-.03,.14,(228,202,133),灯,2),
                                     (1.72,.13,(246,218,144),灯,2),(.88,.055,(147,141,120),名,0)]:
                物.桁(先,点(始,w,床高(始)+高),点(終,w,床高(終)+高),.16,厚,色,種)
            for a in np.arange(始+.16,終,.91):
                物.桁(名,点(a,w,床高(a)),点(a,w,床高(a)+1.71),.065,.07,(181,166,130))
            for a in np.arange(始,終,1.82):
                b=min(a+1.80,終)
                if b<=a:
                    continue
                板=[点(a,w,床高(a)+.12),点(b,w,床高(b)+.12),
                   点(b,w,床高(b)+1.68),点(a,w,床高(a)+1.68)]
                物.登録('市場のタワーブリッジ・透けるガラス手すり',[板[:3],(板[0],板[2],板[3])],(255,255,255),9)
        for a in np.arange(始+.28,終,2.75):
            物.桁(名,点(a,-1.28,床高(a)-.97),点(a,1.52,床高(a)-.97),.14,.18,(82,88,87))
    for h in (-.03,.88,1.72):
        物.桁(灯,点(-9.34,-1.31,床高(-9.34)+h),点(-9.34,1.55,床高(-9.34)+h),.14,.12,(239,210,138),2)
    for w in (-1.1,1.3):
        物.桁(名,点(53.9,w,19.65),点(53.9,w,床高(53.9)-.89),.42,.54,(127,126,116))
    物.桁(名,点(53.9,-1.41,床高(53.9)-1.1),点(53.9,1.60,床高(53.9)-1.1),.58,.35,(130,130,122))
    # 都の工事写真で見える独立支柱。通路下の２点が沿軸32.65・33.12ｍ、標高13.65・14.09ｍに残る。
    for w in (-.53,.28):
        胴=[点(32.89-.34,w,5.1),点(32.89+.34,w,5.1),
           点(32.89+.28,w,床高(33)-.86),点(32.89-.28,w,床高(33)-.86)]
        物.登録(名,[胴[:3],(胴[0],胴[2],胴[3])],(148,146,133))
    for s in (-1,1):
        胴=[点(32.89+s*.34,-.53,5.1),点(32.89+s*.34,.28,5.1),
           点(32.89+s*.28,.28,床高(33)-.86),点(32.89+s*.28,-.53,床高(33)-.86)]
        物.登録(名,[胴[:3],(胴[0],胴[2],胴[3])],(139,141,132))
    # 躯体の外に張り出す塔前面の隅を、動画に写る頂部と中間二段の短い縦灯で拾う。
    for h,k in [(29.7,34.16),(23.7,25.6),(18.6,20.7),(12.9,14.8),(7.35,9.14)]:
        物.桁(灯,点(-5.36,-4.4,h),点(-5.36,-4.4,k),.31,.34,(222,189,127),2)


def 市場の造作(物, 三角, 短縮):
    """
    機能：市場棟の屋根に実測色を合わせ、外壁の段差に縁・荷さばき庇・方立を加えます。
    引数は出力先（模型）、原典の三角形（ndarray）、棟IDの先頭（str）。返り値はありません。
    """
    法線 = np.cross(三角[:,1]-三角[:,0],三角[:,2]-三角[:,0])
    柄 = (abs(法線[:,1]) > np.linalg.norm(法線,axis=1)*.84) & (三角[:,:,1].min(axis=1)>17)
    屋根 = 三角[柄].copy()
    屋根[:,:,1] += .12
    UV = np.stack(((屋根[:,:,0]-192)/1024,(704-屋根[:,:,2])/1024),axis=2)
    物.登録('市場の緑化屋根・採光帯・設備面・'+短縮,屋根,種=5,写真=屋上面,UV=UV)
    # 水産仲卸棟の運河側は張出し部の間にも長い金属の水平帯と下階の奥まった窓が続く。
    # 既存８箇所のパネルの手前を第二の壁で覆わず、PLATEAUの各壁面を直接交差して取付位置を得る。
    if 短縮 != '03b3d33f':
        return
    タワーブリッジを組む(物)
    u = np.array([.76822,.64018])
    外 = np.array([-.64018,.76822])
    基 = np.array([250.,100.])
    座 = 三角[:,:,[0,2]] - 基
    局所 = np.stack([座@u,三角[:,:,1],座@外],axis=-1)
    原, s, t = 局所[:,0],局所[:,1]-局所[:,0],局所[:,2]-局所[:,0]
    det = s[:,0]*t[:,1]-s[:,1]*t[:,0]
    det[abs(det)<1e-7]=np.nan

    def 壁(a,h):
        """
        機能：壁までの横断距離を求めます。
        引数は沿岸位置・標高（float）。返り値は距離（float）またはNoneです。
        """
        x,y = a-原[:,0], h-原[:,1]
        i,j = (x*t[:,1]-y*t[:,0])/det,(s[:,0]*y-s[:,1]*x)/det
        採用 = (i>=-.0001)&(j>=-.0001)&(i+j<=1.0001)
        距離 = 原[採用,2]+i[採用]*s[採用,2]+j[採用]*t[採用,2]
        距離 = 距離[(距離>-7)&(距離<30)]
        return 距離.max() if len(距離) else None

    def 点(a,d,h):
        """
        機能：建物の断面座標をワールド位置に変換します。
        引数は局所距離・奥行・標高（float）。返り値は三次元点（ndarray）です。
        """
        x,z=基+a*u+d*外
        return np.array([x,h,z])

    名 = '水産仲卸売場棟の庇・横連窓・目地'
    for 高, 幅, 厚み, 色 in [(12.98,.55,.20,(103,119,128)),(14.74,.88,.22,(140,148,151)),
                              (17.75,.80,.24,(112,126,138)),(24.97,.39,.16,(139,149,157))]:
        for a in np.arange(6.,326.,2.7):
            b=a+2.7
            d,e=壁(a,高),壁(b,高)
            if d is not None and e is not None and abs(d-e)<1.4:
                物.桁(名,点(a,d+.18,高),点(b,e+.18,高),幅,厚み,色)
    for a in np.arange(7.4,327.,2.12):
        d=壁(a,14.)
        if d is not None:
            物.桁(名,点(a,d+.21,13.07),点(a,d+.21,14.71),.11,.12,(82,96,107))
    # 二つの張出しの間では上階が約10～17m後退する。実際の凹部ごとにガラスの奥の光と庇の下面を置く。
    奥窓 = '水産仲卸売場棟の後退した上階の窓と庇'
    for 番, a in enumerate(np.arange(6.2,326.,2.36)):
        b=a+2.22
        d,e=壁(a,21.4),壁(b,21.4)
        if d is None or e is None or max(d,e)>6 or abs(d-e)>.75:
            continue
        框=点(a,d+.12,19.10),点(b,e+.12,19.10),点(b,e+.12,22.10),点(a,d+.12,22.10)
        灯色=[(127,143,149),(125,135,141),(91,108,122),(72,87,99),(144,152,146),(95,109,120)]
        物.登録(奥窓,[框[:3],(框[0],框[2],框[3])],灯色[(番//3+番%7)%len(灯色)],2)
        物.桁(奥窓,点(a,d+.18,19.03),点(a,d+.18,22.15),.14,.14,(60,74,85))
        物.桁(奥窓,点(a,d+.24,22.26),点(b+.11,e+.24,22.26),.95,.18,(106,118,125))
        物.桁(奥窓,点(a,d+.28,19.03),点(b+.11,e+.28,19.03),.34,.15,(123,134,139))
    # 都の工事写真の水平ルーバーを、既存の詳細模型の８枚の外面の傾き・せり出しに直接沿わせる。
    # 大規模な建物は複数地物に分かれるため、単一の建物の断面では南西端の２枚を参照できない。
    原型=遠景/'地物の外装/建物と橋の実形状.toyosudetail'
    with gzip.open(原型,'rb') as f:
        _,_,数=struct.unpack('<4sII',f.read(12))
        パネル=[]
        for _ in range(数):
            写真,種,n=struct.unpack('<iBi',f.read(9))
            面=np.frombuffer(f.read(n*36),'<f4').reshape(-1,3,3)
            if 写真>=0:
                f.read(n*12)
            if 種==10:
                パネル.extend(面.reshape(-1,2,3,3))
    if len(パネル)!=8:
        raise ValueError('市場の既存の傾斜外装８面を取得できません。')
    奥行=np.array([外[0],0.,外[1]])
    for 組 in パネル:
        左下,右下,右上=組[0]
        左上=組[1,2]
        下端,上端=左下[1],左上[1]
        def 縁上(h):
            """
            機能：傾いた外装面の指定標高における左右の端を内法で取得します。
            引数は標高（float）。返り値は三次元点（ndarray）の組です。
            """
            t=(h-下端)/(上端-下端)
            l,r=左下*(1-t)+左上*t,右下*(1-t)+右上*t
            向き=(r-l)/np.linalg.norm(r-l)
            return l+向き*.22,r-向き*.22
        for h in np.arange(下端+.35,上端-.15,.57):
            for 低,高,出,引,色 in [(h-.13,h+.16,.27,.075,(159,163,163)),(h-.19,h-.13,.06,.27,(81,88,93))]:
                l,r=縁上(低)
                L,R=縁上(高)
                片=[l+奥行*出,r+奥行*出,R+奥行*引,L+奥行*引]
                物.登録('仲卸棟の銀色の水平ルーバー',[片[:3],(片[0],片[2],片[3])],色,10)
        for 下,上 in zip(縁上(下端+.09),縁上(上端-.08)):
            物.桁(名,下+奥行*.18,上+奥行*.18,.31,.29,(157,155,142))
            物.桁('仲卸棟の張り出しを照らす縦灯',下+奥行*.36,上+奥行*.36,.15,.11,(221,192,135),2)


def 旧街区面を置換(中心列):
    """
    機能：原典の建物面に位置が一致する旧街区の三角形だけを除き、二重描画を防ぎます。
    引数は追加した三角形の中心列（list）。返り値は除去した面数（int）です。
    """
    木 = cKDTree(np.concatenate(中心列))
    元 = 遠景 / '湾岸の都市模型.toyosubay'
    残す = []
    除去 = 0
    with gzip.open(元,'rb') as f:
        識別,区画数 = struct.unpack('<4sI',f.read(8))
        for _ in range(区画数):
            x,y,z,n = struct.unpack('<3fI',f.read(16))
            三角 = np.frombuffer(f.read(n*18),'<i2').reshape(n,3,3)
            種類 = np.frombuffer(f.read(n),dtype='u1')
            d,_ = 木.query(三角.mean(1)/30+[x,y,z],distance_upper_bound=.12)
            維持 = (d>.12)|(種類>=9)
            除去 += (~維持).sum()
            残す.append((x,y,z,三角[維持],種類[維持]))
    if 除去:
        仮 = 元.with_name(元.name + '.tmp')
        with 仮.open('wb') as raw, gzip.GzipFile(filename='',fileobj=raw,mode='wb',mtime=0) as f:
            f.write(struct.pack('<4sI',識別,区画数))
            for x,y,z,三角,種類 in 残す:
                f.write(struct.pack('<3fI',x,y,z,len(種類))+三角.tobytes()+種類.tobytes())
        仮.replace(元)
    return int(除去)


def 作成(作業先, 点群先):
    """
    機能：ドック・建築物・市場の外装を生成し、一致する旧表示面を更新します。
    引数は原典キャッシュと展開先（Path）。返り値はありません。
    """
    for 先 in (作業先,点群先,出力):
        先.mkdir(parents=True,exist_ok=True)
    建物 = 建物を読む(作業先)
    市場の屋根写真(作業先,点群先)
    物 = 模型()
    ドックを組む(物)
    広場を作る(物,作業先,点群先,出力,取得)
    商業棟の公園側を組む(物)
    中心列 = []
    for 番号,群 in sorted(建物.items()):
        短縮 = 番号[5:13]
        資料 = 地物[番号]
        全面 = np.concatenate([面 for 面,_,_ in 群])
        if not 資料['区分'].startswith('既存'):
            名 = (資料['名称'] or 資料['区分'])+'・'+短縮
            for 面,写真,UV in 群:
                写真種 = 23 if 短縮=='04f60cd9' else 3 if 資料['用途']=='共同住宅' else 4
                物.登録(名,面,(65,71,82),種=写真種 if 写真 else 0,写真=写真,UV=UV)
            中心列.append(全面.mean(1))
        if 短縮 in 対象屋根:
            市場の造作(物,全面,短縮)
        線を置く(物,番号,全面)
    物.保存()
    print('収録棟',len(建物),'置換した旧壁面',旧街区面を置換(中心列),'描画グループ',len(物.群))


if __name__ == '__main__':
    設定 = argparse.ArgumentParser()
    設定.add_argument('--作業先',type=Path,required=True)
    設定.add_argument('--点群先',type=Path,required=True)
    指定 = 設定.parse_args()
    作成(指定.作業先,指定.点群先)
