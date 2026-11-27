"""国土地理院の水域・建物・道路と実測歩行外周から、園内の案内板と人数集計区画を作る。

再製版には Pillow、NumPy、mapbox-vector-tile を使う。Unity は保存済みの画像と区画を読む。
"""

import json
import math
from pathlib import Path
import tempfile
import urllib.request

import mapbox_vector_tile

import numpy as np
from PIL import Image, ImageDraw, ImageFont


ROOT = Path(__file__).resolve().parents[1]
SURVEY = ROOT / "Survey"
GUIDE = ROOT / "Assets/Toyosu/園内案内"
TILES = "https://cyberjapandata.gsi.go.jp/xyz/experimental_bvmap"
FONT = ROOT / "Assets/Toyosu/操作盤/操作盤用ゴシック.ttf"
WIDTH, HEIGHT, DENSITY = 640, 384, 3
AXIS = np.array([.768, .640])
AXIS /= np.linalg.norm(AXIS)
OCEAN = np.array([-AXIS[1], AXIS[0]])
LEFT, TOP, SPAN = -190., 678., 2240.
SITES = (
    ("豊洲公園", 1826., 4.8, "#B7D6B5"),
    ("晴海大橋", 1381., 3.90, "#E9CE8F"),
    ("豊洲大橋", 860., 7.2, "#B7D6B5"),
    ("市場前の護岸", 341., 7.2, "#E9CE8F"),
    ("先端広場", -17., 7.8, "#B7D6B5"),
    ("富士見橋側", -336., 8.2, "#E9CE8F"),
)


def project(points: np.ndarray) -> np.ndarray:
    """世界の東・北距を案内図の左上基準に写す。

    引数 points（ndarray）はメートル座標。返り値（ndarray）は論理画素座標。
    """
    return np.stack((points @ AXIS - LEFT, TOP - points @ OCEAN), axis=-1) * WIDTH / SPAN


def shore_at(survey: dict, station: float) -> tuple[np.ndarray, np.ndarray]:
    """二つの護岸で指定距離の位置と、そこから陸に向かう単位ベクトルを求める。

    引数 survey（dict）は歩行の実測資料、station（float）は北東向きが正の護岸距離。
    返り値（tuple[ndarray, ndarray]）は位置と陸側方向。
    """
    coast = np.array(survey["北東の護岸"] if station >= 0 else survey["全区間の護岸"][1::-1])
    for a, b in zip(coast, coast[1:]):
        size = np.linalg.norm(b - a)
        unit = (b - a) / size
        if abs(station) <= size:
            inland = np.array([unit[1], -unit[0]]) * (1 if station >= 0 else -1)
            return a + abs(station) * unit, inland
        station -= math.copysign(size, station)
    raise ValueError("案内板が護岸の外にあります")


def cut(polygon: np.ndarray, origin: np.ndarray, normal: np.ndarray) -> np.ndarray:
    """実測外周を横断線の正側で切り、両側の区画に同じ境界を使う。

    引数 polygon（ndarray）は外周、origin・normal（ndarray）は線上の点と正側の向き。
    返り値（ndarray）は切り出した多角形。
    """
    output = []
    for a, b in zip(np.roll(polygon, 1, axis=0), polygon):
        da, db = (a - origin) @ normal, (b - origin) @ normal
        if (da >= 0) != (db >= 0):
            output.append(a + (b - a) * da / (da - db))
        if db >= 0:
            output.append(b)
    return np.array(output)


def districts(survey: dict) -> list[dict]:
    """一続きの歩行域を各案内所の六区画に分け、着地点を同じ原点で記録する。

    引数 survey（dict）は歩行外周と折れ点。返り値（list[dict]）は豊洲側から並べた案内所。
    """
    outline = np.array(survey["歩行外周"])
    remaining = outline
    sections = []
    for station in (1570., 1075., 555., 150., -125.):
        # 北東側の切断線は橋や護岸の急な折れ角を避け、道をほぼ直角に横切る。
        point, _ = shore_at(survey, station)
        normal = AXIS if station >= 0 else -np.array([.635, -.7725])
        sections.append(cut(remaining, point, normal))
        remaining = cut(remaining, point, -normal)
    sections.append(remaining)
    output = []
    for (name, station, offset, color), section in zip(SITES, sections):
        coast, inward = shore_at(survey, station)
        output.append({"名称": name, "案内板": (coast + inward * offset).round(4).tolist(),
                       "陸側": inward.round(7).tolist(), "枠": section.round(5).tolist(), "色": color})
    return output


def draw_geography(pen: ImageDraw.ImageDraw) -> None:
    """国土地理院のベクトルタイルを実測原点に合わせ、水面・道路・建物を製図する。

    引数 pen（ImageDraw）は案内図の描画先。返り値はない。元タイルは一時フォルダーに保存する。
    """
    zoom = 15
    origin_lon, origin_lat = 139.7762289, 35.6422893
    metres_lon = 111319.49 * math.cos(math.radians(origin_lat))
    metres_lat = 110956.
    n = 2 ** zoom
    corners = [u * AXIS + v * OCEAN for u in (LEFT, LEFT + SPAN)
               for v in (TOP, TOP - HEIGHT / WIDTH * SPAN)]
    tile_x = [(p[0] / metres_lon + origin_lon + 180.) / 360. * n for p in corners]
    tile_y = [(1.-math.asinh(math.tan(math.radians(p[1] / metres_lat + origin_lat)))/math.pi)/2*n for p in corners]
    cache = Path(tempfile.gettempdir()) / "豊洲の案内図用地理院タイル"
    cache.mkdir(exist_ok=True)
    tiles = []
    for tx in range(math.floor(min(tile_x)), math.floor(max(tile_x)) + 1):
        for ty in range(math.floor(min(tile_y)), math.floor(max(tile_y)) + 1):
            path = cache / f"{zoom}-{tx}-{ty}.pbf"
            if not path.exists():
                with urllib.request.urlopen(f"{TILES}/{zoom}/{tx}/{ty}.pbf", timeout=15) as source:
                    path.write_bytes(source.read())
            tiles.append((tx, ty, mapbox_vector_tile.decode(path.read_bytes(), default_options={"y_coord_down": True})))

    # ----------------------------------------
    def coordinates(points: list, tx: int, ty: int, extent: int) -> list:
        """格子の折線を基図画像の描画点に投影する。

        引数 points（list）、tx・ty・extent（int）は点列とタイル格子。返り値（list）は高解像度画素の点列。
        """
        xy = np.array(points, dtype=float) / extent
        lon = (tx + xy[:, 0]) / n * 360. - 180.
        lat = np.rad2deg(np.arctan(np.sinh(np.pi * (1.-2.*(ty+xy[:, 1])/n))))
        local = np.stack(((lon-origin_lon)*metres_lon, (lat-origin_lat)*metres_lat), axis=-1)
        return [tuple(p) for p in (project(local) * DENSITY).round().astype(int)]

    for name, color in (("waterarea", "#A7CED1"), ("building", "#C9D0C2"), ("road", "#F7F5EA")):
        for tx, ty, layers in tiles:
            if name not in layers:
                continue
            layer = layers[name]
            for feat in layer["features"]:
                geometry = feat["geometry"]
                raw = geometry["coordinates"]
                if geometry["type"] in ("Polygon", "MultiPolygon"):
                    for poly in (raw if geometry["type"] == "MultiPolygon" else [raw]):
                        for ring_index, ring in enumerate(poly):
                            pen.polygon(coordinates(ring, tx, ty, layer["extent"]),
                                        fill=color if ring_index == 0 else "#E5E8D9")
                elif name == "road" and geometry["type"] in ("LineString", "MultiLineString"):
                    for line in (raw if geometry["type"] == "MultiLineString" else [raw]):
                        points = coordinates(line, tx, ty, layer["extent"])
                        if len(points) < 2:
                            continue
                        width = 3 if feat["properties"].get("rnkWidth", 0) >= 2 else 1
                        pen.line(points, fill=color, width=width*DENSITY, joint="curve")


def draw_map(sites: list[dict], shore: list[list[float]]) -> None:
    """地形・橋・実測歩行域・案内地点・方位・縮尺を印刷する。

    引数 sites（list[dict]）は現地六区画、shore（list[list[float]]）は護岸線。返り値はない。
    """
    scale = DENSITY
    size = (WIDTH * scale, HEIGHT * scale)
    water, land = "#A7CED1", "#E5E8D9"
    paper, ink, sea_ink = "#FAF8EC", "#203E42", "#426E73"
    chart = Image.new("RGB", size, land)
    pen = ImageDraw.Draw(chart)
    draw_geography(pen)
    for site in sites:
        poly = [tuple(p) for p in (project(np.array(site["枠"])) * scale).round().astype(int)]
        pen.polygon(poly, fill=site["色"])
        pen.line(poly + [poly[0]], fill=ink, width=2 * scale, joint="curve")
    coast = [tuple(p) for p in (project(np.array(shore)) * scale).round().astype(int)]
    pen.line(coast, fill="#2B655C", width=3 * scale, joint="curve")

    # ----------------------------------------
    fonts = {n: ImageFont.truetype(str(FONT), n * scale) for n in (12, 14, 16, 17, 19)}
    def label(x: float, y: float, caption: str, size: int, color: str, backing: str) -> None:
        """指定の論理画素に背景色の細い縁を持つ地名を置く。

        引数 x・y（float）、caption・color・backing（str）、size（int）は位置・内容・配色・文字寸法。返り値はない。
        """
        pen.text((round(x * scale), round(y * scale)), caption, font=fonts[size], anchor="mm",
                 fill=color, stroke_width=scale, stroke_fill=backing)

    label(185, 126, "東京湾", 19, sea_ink, water)
    label(350, 127, "晴海運河", 16, sea_ink, water)
    label(230, 278, "豊洲市場", 17, "#647565", land)
    label(453, 307, "新豊洲", 16, "#647565", land)
    label(335, 32, "晴海", 16, "#647565", land)
    for i, site in enumerate(sites):
        x, y = project(np.array(site["案内板"]))
        tx, ty = x, y - (21 if i % 2 == 0 else 27)
        if i == len(sites) - 1:
            tx, ty = x + 31, y
        site["地図番号"] = [round(float(tx), 4), round(float(ty), 4)]
        pen.line([(round(x * scale), round(y * scale)), (round(tx * scale), round(ty * scale))],
                 fill=ink, width=2 * scale)
        r = 10 * scale
        cx, cy = round(tx * scale), round(ty * scale)
        pen.ellipse((cx-r, cy-r, cx+r, cy+r), fill=ink, outline=paper, width=scale)
        label(tx, ty - .3, str(i + 1), 14, paper, ink)

    # ----------------------------------------
    x, y = 603, 39
    angle = np.array([AXIS[1], -OCEAN[1]])
    side = np.array([-angle[1], angle[0]])
    points = [np.array([x,y]) + a * angle + b * side for a,b in ((-10,-4), (13,0), (-10,4), (-5,0))]
    pen.polygon([tuple((p * scale).astype(int)) for p in points], fill=ink)
    label(x+13, y-16, "北", 12, ink, paper)
    left, upper = 22, HEIGHT - 18
    length = 250 * WIDTH / SPAN
    pen.line([(int(left*scale),int(upper*scale)),(int((left+length)*scale),int(upper*scale))], fill=ink, width=2*scale)
    for dx in (0, length):
        pen.line([(int((left+dx)*scale),int((upper-4)*scale)),(int((left+dx)*scale),int((upper+1)*scale))], fill=ink, width=2*scale)
    label(left+length/2, upper-12, "250 m", 12, ink, paper)
    chart.save(GUIDE / "護岸と集計区画.png", optimize=True)


def main() -> None:
    """案内図と実行時の境界・座標変換・マーカー素材を同じ測量から出力する。

    引数はない。返り値はない。
    """
    GUIDE.mkdir(parents=True, exist_ok=True)
    survey = json.loads((SURVEY / "海辺の歩行区域.json").read_text(encoding="utf-8"))
    sites = districts(survey)
    draw_map(sites, survey["全区間の護岸"])
    settings = {"座標": "東距・北距、メートル。区画は実測歩行外周から作成。地物は国土地理院ベクトルタイル提供実験の水域・道路・建築物を加工。",
                "基図出典": "https://github.com/gsi-cyberjapan/gsimaps-vector-experiment",
                "水域名の照合": "https://www.city.koto.lg.jp/470208/machizukuri/dorohashi/hashiichiran/todokyo/17265.html",
                "縮尺": WIDTH / SPAN, "横軸": AXIS.tolist(), "縦軸": OCEAN.tolist(),
                "左端": LEFT, "上端": TOP, "幅": WIDTH, "高さ": HEIGHT, "案内所": sites}
    (SURVEY / "水辺案内図.json").write_text(json.dumps(settings, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    marker = Image.new("RGBA", (120, 120))
    draw = ImageDraw.Draw(marker)
    for inset, fill in ((2, "#523628"), (7, "#FFFFFF"), (18, "#BC422D")):
        draw.ellipse((inset, inset,119-inset,119-inset), fill=fill)
    marker.resize((60,60), Image.Resampling.LANCZOS).save(GUIDE / "現在地.png")


if __name__ == "__main__":
    main()
