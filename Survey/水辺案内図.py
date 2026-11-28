"""実測歩行域を地図上で直接押す水辺案内図を製版する。地理院の基図と全ての押下面は同じ座標変換を使う。

再製版には Pillow、NumPy、Shapely 2.1 以降、mapbox-vector-tile を使う。Unity は保存済みの画像と区画を読む。
"""

import json
import math
from pathlib import Path
import struct
import tempfile
import urllib.request

import mapbox_vector_tile
import numpy as np
import shapely
from PIL import Image, ImageDraw, ImageFilter
from shapely.geometry import Point, Polygon, box
from shapely.ops import unary_union


ROOT = Path(__file__).resolve().parents[1]
SURVEY = ROOT / "Survey"
GUIDE = ROOT / "Assets/Toyosu/園内案内"
TILES = "https://cyberjapandata.gsi.go.jp/xyz/experimental_bvmap"
WIDTH, HEIGHT, DENSITY = 1024, 562, 2
AXIS = np.array([103.05, 85.4])
AXIS /= np.linalg.norm(AXIS)
SOUTH = np.array([.635, -.7725])
SOUTH /= np.linalg.norm(SOUTH)
INLAND = np.array([-SOUTH[1], SOUTH[0]])
SECTIONS = [
    ("豊洲公園", 1826., 2.95), ("がすてなーに前", 1603., 2.30), ("晴海大橋", 1381., 2.25),
    ("晴海大橋西", 1150., 3.8), ("豊洲大橋東", 860., 5.35), ("豊洲大橋と市場", 725., 4.1),
    ("市場上段沿い", 505., 4.1), ("荷揚げ桟橋", 341., 5.35), ("市場南の園路", 116., 4.0),
    ("先端広場", -17., 5.95), ("南東の階段席", -163., 4.0), ("富士見橋", -336., 6.35),
]
LAND, WATER = "#E9ECE1", "#BCD8DA"


def shore_at(survey: dict, station: float) -> tuple[np.ndarray, np.ndarray]:
    """測線上の位置と、園路の陸側方向を求める。

    引数 survey（dict）は歩行資料、station（float）は北東側を正とする沿岸距離。
    返り値（tuple[ndarray, ndarray]）は東・北の座標と陸側方向。
    """
    coast = np.array(survey["北東の護岸"] if station >= 0 else survey["全区間の護岸"][1::-1])
    distance = abs(station)
    for a, b in zip(coast, coast[1:]):
        length = np.linalg.norm(b - a)
        direction = (b - a) / length
        if distance <= length:
            return a + distance * direction, np.array([direction[1], -direction[0]]) * (1 if station >= 0 else -1)
        distance -= length
    raise ValueError("沿岸距離が護岸の外です。")


def half_plane(point: np.ndarray, normal: np.ndarray) -> Polygon:
    """測線の横断線で実測外周を切る片側の面を作る。

    引数 point・normal（ndarray）は通過点と単位法線。返り値（Polygon）は充分な広さの片側の面。
    """
    tangent = np.array([-normal[1], normal[0]])
    origin = point - tangent * 5000
    return Polygon([origin, origin + tangent*10000, origin + tangent*10000 + normal*5000, origin + normal*5000])


def region_data(survey: dict) -> tuple[list, list, list]:
    """沿岸を１２区画に分割し、実際の室内判定箱と同じ２室の平面形状を作る。

    引数 survey（dict）は歩行域。返り値（tuple[list,list,list]）は区画データ、外周、室内をくり抜いた実面。
    """
    remaining = Polygon(survey["歩行外周"])
    shapes = []
    for station in (1700, 1515, 1280, 1055, 840, 615, 405, 205, 60, -84, -225):
        coast, _ = shore_at(survey, station)
        side = half_plane(coast, AXIS if station >= 0 else -SOUTH)
        shapes.append(remaining.intersection(side))
        remaining = remaining.difference(side)
    shapes.append(remaining)
    zones = []
    for name, station, offset in SECTIONS:
        coast, inland = shore_at(survey, station)
        zones.append({"名称":name, "到着点":(coast+inland*offset).round(5).tolist(), "陸側":inland.round(8).tolist()})
    rooms = []
    for index, station in enumerate((22.5, 35.5)):
        center = np.array([-13.21,-28.49]) + SOUTH*station + INLAND*32.2
        # 室内判定箱は12×8mのテント床に対して各辺を6cm内側に置く。
        rooms.append(Polygon([center + SOUTH*x + INLAND*z for x,z in
                              ((-5.94,-3.94),(5.94,-3.94),(5.94,3.94),(-5.94,3.94))]))
        zones.append({"名称":f"テント{index+1}", "到着点":center.round(5).tolist(), "陸側":INLAND.round(8).tolist()})
    holes = unary_union(rooms)
    clipped = [section.difference(holes) for section in shapes] + rooms
    return zones, shapes + rooms, clipped


def make_panel(rect: list, pieces: list, axis: np.ndarray, margin: tuple = (15,9)) -> dict:
    """図の横軸・縦軸を揃え、実測片が余白を残して収まる等方縮尺を求める。

    引数 rect（list）は画像内の矩形、pieces（list）は地物、axis（ndarray）は横軸、margin（tuple）は余白。
    返り値（dict）は画像左上基準の順変換と逆変換に使う値。
    """
    up = np.array([-axis[1],axis[0]])
    points = np.concatenate([np.asarray(p.exterior.coords) for p in pieces])
    x, y = points@axis, points@up
    scale = min((rect[2]-2*margin[0])/np.ptp(x), (rect[3]-2*margin[1])/np.ptp(y))
    return {"矩形":rect, "横軸":axis.tolist(), "縦軸":up.tolist(), "縮尺":float(scale),
            "左端":float((x.max()+x.min()-rect[2]/scale)/2), "上端":float((y.max()+y.min()+rect[3]/scale)/2)}


def project(points, panel: dict) -> np.ndarray:
    """東・北の座標を地図の左上が原点の論理画素に写す。

    引数 points（array_like）は東・北距、panel（dict）は図の変換。返り値（ndarray）は画像内の座標。
    """
    points = np.asarray(points)
    local = np.stack((points@panel["横軸"]-panel["左端"], panel["上端"]-points@panel["縦軸"]), axis=-1)
    return np.asarray(panel["矩形"][:2]) + local*panel["縮尺"]


def panel_geography(panel: dict) -> list:
    """必要な地理院タイルだけを取得し、水域・建物・道路を東北メートル座標に変換する。

    引数 panel（dict）は地図の投影。返り値（list）は種別・輪郭種別・東北座標・道幅区分の組。
    """
    n = 2**15
    lon0, lat0 = 139.7762289, 35.6422893
    lon_m, lat_m = 111319.49*math.cos(math.radians(lat0)), 110956.
    _,_,w,h = panel["矩形"]
    a,b = np.asarray(panel["横軸"]),np.asarray(panel["縦軸"])
    corners = np.array([a*x+b*y for x in (panel["左端"],panel["左端"]+w/panel["縮尺"])
                        for y in (panel["上端"],panel["上端"]-h/panel["縮尺"])])
    xx = (lon0+corners[:,0]/lon_m+180)/360*n
    yy = (1-np.arcsinh(np.tan(np.deg2rad(lat0+corners[:,1]/lat_m)))/np.pi)/2*n
    tiles = [(x,y) for x in range(math.floor(xx.min()),math.floor(xx.max())+1)
                     for y in range(math.floor(yy.min()),math.floor(yy.max())+1)]
    cache = Path(tempfile.gettempdir())/"豊洲の案内図用地理院タイル"
    cache.mkdir(exist_ok=True)
    geography = []
    for tx,ty in sorted(tiles):
        source = cache/f"15-{tx}-{ty}.pbf"
        if not source.is_file():
            with urllib.request.urlopen(f"{TILES}/15/{tx}/{ty}.pbf",timeout=15) as response:
                source.write_bytes(response.read())
        layers = mapbox_vector_tile.decode(source.read_bytes(),default_options={"y_coord_down":True})
        for name in ("waterarea","building","road"):
            if name not in layers:
                continue
            layer = layers[name]
            for feature in layer["features"]:
                geometry = feature["geometry"]
                kind, coords = geometry["type"], geometry["coordinates"]
                if kind in ("Polygon","MultiPolygon"):
                    paths = [(i==0,ring) for poly in (coords if kind=="MultiPolygon" else [coords])
                             for i,ring in enumerate(poly)]
                elif kind in ("LineString","MultiLineString"):
                    paths = [(None,line) for line in (coords if kind=="MultiLineString" else [coords])]
                else:
                    continue
                for shell, points in paths:
                    grid = np.asarray(points)/layer["extent"]
                    lon = (tx+grid[:,0])/n*360-180
                    lat = np.rad2deg(np.arctan(np.sinh(np.pi*(1-2*(ty+grid[:,1])/n))))
                    world = np.stack(((lon-lon0)*lon_m,(lat-lat0)*lat_m),axis=-1)
                    geography.append((name, shell, world, feature["properties"].get("rnkWidth",0)))
    return geography


def measured_objects() -> tuple[list,list]:
    """測量模型の末尾から、実際に園内へ配置した一本ずつの立木の位置と樹冠半径を読む。

    引数はない。返り値（tuple[list,list]）は中心座標と樹冠半径の列、桟橋の平面輪郭。
    """
    result = []
    with (GUIDE.parent/"Garden/北東護岸の測量模型.toyosunorth").open("rb") as data:
        magic, count = struct.unpack("<4sI",data.read(8))
        if magic != b"TYN1":
            raise ValueError("北東護岸の実測模型形式が違います。")
        for index in range(count*2):
            vertices,indices = struct.unpack("<II",data.read(8))
            stride = 12 if index<count*2 and index%2==0 else 15
            data.seek(vertices*stride+indices*4,1)
        vertices,indices=struct.unpack("<II",data.read(8))
        xyz=np.frombuffer(data.read(vertices*12),dtype="<f4").reshape(-1,3)
        data.seek(vertices*3,1)
        faces=np.frombuffer(data.read(indices*4),dtype="<i4").reshape(-1,3)
        deck=unary_union([triangle for face in faces if (triangle:=Polygon(xyz[face][:,[0,2]])).area>.1])
        piers=[np.asarray(k.exterior.coords) for k in shapely.get_parts(deck)]
        for _ in range(count):
            number, = struct.unpack("<I",data.read(4))
            for _ in range(number):
                east,_,north,radius,_,_ = struct.unpack("<6f",data.read(24))
                result.append(([east,north],radius))
    return result,piers


def surface_tint(panel: dict, north: np.ndarray, south: np.ndarray, base: str) -> Image.Image:
    """地盤点の実測色を、航空写真の時刻によらない芝地・舗装の色分けに変換する。

    引数 panel（dict）は図の変換、north・south（ndarray）は地盤色、base（str）は区画の基調色。
    返り値（Image.Image）は地図と同じ大きさの植物・舗装色。
    """
    _,_,w,h=panel["矩形"]
    x=panel["左端"]+(np.arange(w)+.5)/panel["縮尺"]
    y=panel["上端"]-(np.arange(h)+.5)/panel["縮尺"]
    a,b=panel["横軸"],panel["縦軸"]
    east=x[None,:]*a[0]+y[:,None]*b[0]
    lat=x[None,:]*a[1]+y[:,None]*b[1]
    s=(east+9.35)*AXIS[0]+(lat-13.55)*AXIS[1]
    n=(east+9.35)*AXIS[1]-(lat-13.55)*AXIS[0]
    ss=(east+13.21)*SOUTH[0]+(lat+28.49)*SOUTH[1]
    sn=(east+13.21)*INLAND[0]+(lat+28.49)*INLAND[1]
    rgb=north[np.clip(((1-n/86)*(north.shape[0]-1)).round().astype(int),0,north.shape[0]-1),
              np.clip((s/1864*(north.shape[1]-1)).round().astype(int),0,north.shape[1]-1)]
    southern=(s<0)&(ss>=-1)&(ss<377)&(sn>=-1)&(sn<62)
    rgb[southern]=south[np.clip(((1-(sn[southern]+1)/62.45)*(south.shape[0]-1)).round().astype(int),0,south.shape[0]-1),
                         np.clip(((ss[southern]+1)/377.35*(south.shape[1]-1)).round().astype(int),0,south.shape[1]-1)]
    red,green,blue=rgb.astype(float).transpose(2,0,1)
    vegetation=np.clip((green-blue-6)/15,0,1)*np.clip((green-red+8)/13,0,1)
    vegetation=np.asarray(Image.fromarray((vegetation*255).astype("uint8")).filter(ImageFilter.MedianFilter(3))).astype(float)/255

    tint=np.array(list(bytes.fromhex(base[1:])))
    paving=.40*tint+.60*np.array([244,235,211])
    turf=.34*tint+.66*np.array([130,176,138])
    tone=np.clip((red*.25+green*.6+blue*.15-130)*.055,-4,5)
    color=paving+(turf-paving)*vegetation[:,:,None]+tone[:,:,None]
    return Image.fromarray(color.clip(0,255).astype("uint8")).resize((w*DENSITY,h*DENSITY),Image.Resampling.BILINEAR)


def draw_map(panel: dict, shapes: list, coast: list, labels: list) -> None:
    """海岸、桟橋、橋、建物、園路と二棟のテントを一枚の実測地図に描く。

    引数 panel（dict）は等方投影、shapes・coast・labels（list）は園域、護岸、人数位置。
    返り値はない。区画境界は集計・操作だけに使い、画像には描かない。
    """
    chart = Image.new("RGB", (WIDTH*DENSITY, HEIGHT*DENSITY), LAND)
    draw = ImageDraw.Draw(chart)

    def screen(points) -> list:
        """実測東北座標を出力画像の画素に変換する。

        引数 points（array_like）は東北座標の列。返り値（list）は整数画像座標の列。
        """
        return [tuple(p) for p in (project(points,panel)*DENSITY).round().astype(int)]

    geography = panel_geography(panel)
    for layer, color in (("waterarea",WATER), ("building","#C9D2C7"), ("road","#FAFAEF")):
        for name, shell, world, rank in geography:
            if name != layer:
                continue
            points = screen(world)
            if shell is None and len(points)>1:
                draw.line(points, fill=color, width=DENSITY*(3 if rank>=2 else 1), joint="curve")
            elif shell is not None:
                draw.polygon(points, fill=color if shell else LAND)

    # ----------------------------------------
    north = np.asarray(Image.open(GUIDE.parent/"Garden/北東護岸の地表色.jpg").convert("RGB"))
    south = np.asarray(Image.open(GUIDE.parent/"Garden/南東護岸の地表色.jpg").convert("RGB"))
    mask = Image.new("L",chart.size)
    mask_draw = ImageDraw.Draw(mask)
    for part in shapely.get_parts(unary_union(shapes[:12])):
        mask_draw.polygon(screen(part.exterior.coords), fill=255)
    chart.paste(surface_tint(panel,north,south,"#DAE4C9"), mask=mask)
    local = np.array([-9.35,13.55])
    inland = np.array([AXIS[1],-AXIS[0]])
    structure = json.loads((SURVEY/"護岸の立体園路.json").read_text(encoding="utf-8-sig"))
    for s1,n1,s2,n2,width,*_ in structure["坂"]:
        path = screen([local+AXIS*s1+inland*n1,local+AXIS*s2+inland*n2])
        draw.line(path, fill="#F9F0D6", width=max(2,round(width*panel["縮尺"]*DENSITY)))
    trees, piers = measured_objects()
    for world, radius in trees:
        cx,cy = screen([world])[0]
        r = max(1,radius*panel["縮尺"]*DENSITY)
        draw.ellipse((cx-r,cy-r,cx+r,cy+r), fill="#86A88F")
    draw.line(screen(coast), fill="#4A8078", width=2*DENSITY, joint="curve")
    for pier in piers:
        edge = screen(pier)
        draw.polygon(edge, fill="#D8CFB9")
        draw.line(edge, fill="#6C827C", width=DENSITY, joint="curve")
    for a,b,c,d,n0,n1 in ((793,824.8,788.4,820.2,-45,23),
                            (1276.2,1292.2,1283.2,1302.3,-45,47),
                            (1315.8,1333.2,1307.8,1326.8,-45,47)):
        outline = screen([local+AXIS*s+inland*n for s,n in ((a,n0),(b,n0),(d,n1),(c,n1),(a,n0))])
        draw.polygon(outline, fill="#DBD9C9")
        draw.line(outline, fill="#85948E", width=DENSITY, joint="curve")

    # ----------------------------------------
    for index, room in enumerate(shapes[-2:]):
        center = np.asarray(room.centroid.coords[0])
        origin = project(center,panel)
        edge = labels[12+index] - [28,0]
        # 引出線は接近した二棟の屋根と、それぞれの数字の左端だけを結ぶ。
        segment = [tuple(np.round(pt*DENSITY).astype(int)) for pt in (origin,edge)]
        draw.line(segment, fill="#F8F6E9", width=3*DENSITY)
        draw.line(segment, fill="#54716B", width=DENSITY)
        roof = screen(room.exterior.coords)
        draw.polygon(roof, fill="#F8E1A0")
        draw.line(roof, fill="#5C6C5F", width=DENSITY)
    chart.save(GUIDE/"護岸と集計区画.png",optimize=True)


def write_marker() -> None:
    """先端が現在地点に接する、白縁と中抜きのある赤い地図ピンを描く。

    引数はない。返り値はない。
    """
    factor=4
    image=Image.new("RGBA",(64*factor,80*factor),(0,0,0,0))
    d=ImageDraw.Draw(image)
    shape=[(32,79),(23,65),(13,48),(6,36),(4,27),(5,20),(8,13),(13,7),(21,3),
           (32,1),(43,3),(51,7),(56,13),(59,20),(60,27),(58,36),(51,48),(41,65)]
    outer=[(x*factor,y*factor) for x,y in shape]
    d.polygon(outer,fill="#172B31")
    inset=[((32+(x-32)*.91)*factor,(29+(y-29)*.94)*factor) for x,y in shape]
    inner=[((32+(x-32)*.75)*factor,(29+(y-29)*.80)*factor) for x,y in shape]
    d.polygon(inset,fill="#FFFFFF")
    d.polygon(inner,fill="#DA4134")
    d.ellipse((24*factor,18*factor,40*factor,34*factor),fill="#FFF9EB")
    image.resize((64,80),Image.Resampling.LANCZOS).save(GUIDE/"現在地.png")


def main() -> None:
    """隙間・重なり・押下面の復元面積を検証し、地図と実行時の図形を出力する。

    引数はない。返り値はない。
    """
    survey=json.loads((SURVEY/"海辺の歩行区域.json").read_text(encoding="utf-8-sig"))
    zones,shapes,clipped=region_data(survey)
    angle = math.radians(20)
    panel = make_panel([0,0,WIDTH,HEIGHT],shapes,np.array([math.cos(angle),math.sin(angle)]),(35,43))
    total = Polygon(survey["歩行外周"])
    if unary_union(clipped).symmetric_difference(total).area>.001:
        raise ValueError("集計面と実測歩行域の間に隙間があります。")
    physical = []
    labels = []
    for index,(zone,shape,area) in enumerate(zip(zones,shapes,clipped)):
        if any(area.intersection(other).area>.001 for other in clipped[index+1:]):
            raise ValueError("集計する区画の内側が重なっています。")
        if not area.covers(Point(zone["到着点"])):
            raise ValueError(f"区画{index}の目的地が対応する面の外です。")
        zone["枠"] = np.asarray(shape.exterior.coords[:-1]).round(6).tolist()
        physical.append(Polygon(project(area.exterior.coords,panel),
                                [project(hole.coords,panel) for hole in area.interiors]))
        center = project(zone["到着点"],panel)
        if index==8:
            center += [3,-2]
        elif index==9:
            center += [-25,-4]
        elif index==12:
            center += [48,-9]
        elif index==13:
            center += [48,20]
        else:
            center += [3,7]
        labels.append(center)
        zone["人数位置"] = center.round(4).tolist()

    # ----------------------------------------
    rectangles = [box(x-30,y-14,x+30,y+14) for x,y in labels]
    numbers = unary_union(rectangles)
    for index,(zone,shape,badge) in enumerate(zip(zones,physical,rectangles)):
        if any(badge.intersection(other).area>.001 for other in rectangles[index+1:]):
            raise ValueError(f"区画{index+1}の人数表示が別の数字に重なります。")
        # 数字の端を含む表示領域はその人数の行き先、それ以外は真下の園路・屋根を選ぶ。
        surface = shapely.union(shape.difference(numbers),badge,grid_size=.00001)
        if badge.difference(surface).area>.001 or not surface.covers(Point(project(zone["到着点"],panel))):
            raise ValueError(f"区画{index+1}の人数文字または実地点が同じ区画を選べません。")
        triangles = list(shapely.constrained_delaunay_triangles(surface).geoms)
        if abs(sum(t.area for t in triangles)-surface.area)>.001:
            raise ValueError("押下面の三角形と実面の面積が異なります。")
        zone["押下面"] = [{"点":np.asarray(t.exterior.coords[:-1]).round(4).tolist()} for t in triangles]
    draw_map(panel,shapes,survey["全区間の護岸"],labels)
    write_marker()
    settings={"座標":"世界の東・北距（m）。図は左上基準の論理画素。集計では実際のテント室内判定を屋外より先に適用する。",
              "地形と植栽の出典":"東京都デジタルツイン実現プロジェクト・区部点群（CC BY 4.0）を加工。北東・南東の地表色と既存の測量模型を使用。",
              "基図出典":"https://github.com/gsi-cyberjapan/gsimaps-vector-experiment",
              "幅":WIDTH,"高さ":HEIGHT,"図":[panel],"区画":zones}
    (SURVEY/"水辺案内図.json").write_text(json.dumps(settings,ensure_ascii=False,indent=2)+"\n",encoding="utf-8")


if __name__=="__main__":
    main()
