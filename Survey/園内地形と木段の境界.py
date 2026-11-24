"""園内模型の全描画層を、Unity が作る三辺八段の水平投影で切り取ります。"""
from io import BytesIO
from pathlib import Path
import argparse
import json
import re
import struct

import numpy as np


def 段の外周(ルート):
    """
    機能：Unity の段床の基線と測量図から、三辺の木段の外周を同じ角度補正で求めます。
    引数：ルート（Path）は Unity プロジェクトのディレクトリです。
    返り値：各辺の凸四角形の配列（list[np.ndarray]）です。座標は X・Z、単位はメートルです。
    """
    資料 = json.loads((ルート / 'Survey/北西角.json').read_text(encoding='utf-8-sig'))
    実装 = (ルート / 'Assets/Toyosu/Editor/ToyosuTerrace.cs').read_text(encoding='utf-8-sig')
    定義 = re.search(r'Vector3\[\]\s+Lip\s*=\s*\{([^}]+)', 実装).group(1)
    端点 = re.findall(r'\bP\(\s*([-\d.]+)f?\s*,\s*([-\d.]+)f?\s*\)', 定義)
    if len(端点) != 2:
        raise ValueError('段床の端点が更新されています。木段の作成関数と座標を確認してください。')
    内部 = 資料['最下段の北南折点']
    線 = np.array([端点[0], *内部, 端点[1]], dtype=np.float64)
    断面 = 資料['列の断面']
    全幅 = len(断面['海からの順の座面・上端の概略標高']) * 断面['列の中心間隔']
    向き = np.diff(線, axis=0)
    向き /= np.linalg.norm(向き, axis=1)[:, None]
    法線 = np.stack([-向き[:, 1], 向き[:, 0]], axis=1)
    奥 = []
    for 番号, 点 in enumerate(線):
        前 = 法線[max(0, 番号 - 1)]
        後 = 法線[min(番号, len(法線) - 1)]
        合成 = (前 + 後) / np.linalg.norm(前 + 後)
        奥.append(点 + 全幅 * 合成 / np.dot(合成, 後))
    return [np.array([線[i], 線[i + 1], 奥[i + 1], 奥[i]]) for i in range(3)]


# ----------------------------------------


def 分割(面, 距離, 内側):
    """
    機能：三次元の面を水平半平面で分割し、材質座標と頂点色も切り口まで補間します。
    引数：面（ndarray）、各頂点の符号付き距離（ndarray）、内側を残す指定（bool）です。
    返り値：残す面の頂点属性配列（ndarray）です。
    """
    頂点 = []
    for i, 終点 in enumerate(面):
        始点 = 面[i - 1]
        前 = 距離[i - 1]
        後 = 距離[i]
        if (前 < 0) != (後 < 0):
            頂点.append(始点 + (終点 - 始点) * (前 / (前 - 後)))
        if (後 >= 0) == 内側:
            頂点.append(終点)
    return np.array(頂点)


def 四辺で切る(面, 辺):
    """
    機能：一枚の凸な三次元面から木段の垂直柱を引きます。垂直な壁も扱います。
    引数：面（ndarray）は位置・色・画像座標、辺（list）は段床の境界点と内向き法線です。
    返り値：木段の外に残る凸面の一覧（list[ndarray]）です。
    """
    if any(np.max((面[:, [0, 2]] - 基準) @ 法線) <= 0 for 基準, 法線 in 辺):
        return [面]
    外部 = []
    内部 = 面
    for 基準, 法線 in 辺:
        距離 = (内部[:, [0, 2]] - 基準) @ 法線
        if np.max(距離) <= 0:
            return 外部 + [内部]
        if np.min(距離) >= 0:
            continue
        外側 = 分割(内部, 距離, False)
        if len(外側) >= 3:
            外部.append(外側)
        内部 = 分割(内部, 距離, True)
        if len(内部) < 3:
            break
    return 外部


# ----------------------------------------


def 層を切る(位置, 色, 画像座標, 三角形, 外周, 余白):
    """
    機能：材質ごとに段床と交わる三角形だけを実寸で切り分けます。
    引数：位置・色・画像座標・三角形（ndarray）、三辺の外周（list）、切り口の余白（float、m）です。
    返り値：変換後のモデル属性（tuple）および元の面の変更数（int）です。
    """
    属性 = np.column_stack([位置, 色, 画像座標]).astype(np.float64)
    候補 = np.zeros(len(三角形), dtype=bool)
    各辺 = []
    for 領域 in 外周:
        if np.sum(領域[:, 0] * np.roll(領域[:, 1], -1) - 領域[:, 1] * np.roll(領域[:, 0], -1)) < 0:
            領域 = 領域[::-1]
        向き = np.roll(領域, -1, axis=0) - 領域
        内向き = np.column_stack([-向き[:, 1], 向き[:, 0]])
        内向き /= np.linalg.norm(内向き, axis=1)[:, None]
        辺 = list(zip(領域 - 余白 * 内向き, 内向き))
        各辺.append(辺)
        許容 = np.ones(len(三角形), dtype=bool)
        for 基準, 法線 in 辺:
            距離 = (属性[:, [0, 2]] - 基準) @ 法線
            許容 &= np.max(距離[三角形], axis=1) > 0
        候補 |= 許容

    面一覧 = 三角形[~候補].tolist()
    追加 = []
    変更数 = 0
    for 面番号 in np.flatnonzero(候補):
        元面 = 属性[三角形[面番号]]
        残存 = [元面]
        for 辺 in 各辺:
            残存 = [断片 for 面 in 残存 for 断片 in 四辺で切る(面, 辺)]
        if len(残存) == 1 and np.array_equal(残存[0], 元面):
            面一覧.append(三角形[面番号].tolist())
            continue
        変更数 += 1
        for 面 in 残存:
            開始 = len(属性) + len(追加)
            追加.extend(面)
            for 番号 in range(1, len(面) - 1):
                面積 = np.linalg.norm(np.cross(面[番号, :3] - 面[0, :3], 面[番号 + 1, :3] - 面[0, :3]))
                if 面積 > 1e-10:
                    面一覧.append([開始, 開始 + 番号, 開始 + 番号 + 1])
    if not 変更数:
        return (位置, 色, 画像座標, 三角形), 0
    if 追加:
        属性 = np.vstack([属性, 追加])
    使用, 索引 = np.unique(np.asarray(面一覧).ravel(), return_inverse=True)
    属性 = 属性[使用]
    return (属性[:, :3].astype('<f4'), np.rint(属性[:, 3:7]).astype('u1'),
            属性[:, 7:].astype('<f4'), 索引.astype('<i4').reshape(-1, 3)), 変更数


def 舗装の外周(ルート):
    """
    機能：木段の外で点群地形が遊歩道、上段広場、植栽際の園路に乗り上げるのを防ぎます。
    引数：ルート（Path）は Unity プロジェクトの場所です。
    返り値：舗装と陸側歩行範囲の凸領域（list[np.ndarray]）です。
    """
    資料 = json.loads((ルート / 'Survey/北西角.json').read_text(encoding='utf-8-sig'))
    実装 = (ルート / 'Assets/Toyosu/Editor/ToyosuTerrace.cs').read_text(encoding='utf-8-sig')
    定義 = re.search(r'Vector3\[\]\s+Quay\s*=\s*\{([^}]+)', 実装).group(1)
    端点 = re.findall(r'\bP\(\s*([-\d.]+)f?\s*,\s*([-\d.]+)f?\s*\)', 定義)
    岸 = np.array([端点[0], *資料['護岸角の北南折点'], 端点[1]], dtype=float)
    道幅 = float(re.search(r'Offset\(Quay,side\+1,([.\d]+)f\)', 実装).group(1))
    接線 = np.diff(岸, axis=0)
    接線 /= np.linalg.norm(接線, axis=1)[:, None]
    法線 = np.stack([-接線[:, 1], 接線[:, 0]], axis=1)
    奥 = []
    for 番号, 点 in enumerate(岸):
        二等分 = 法線[max(0, 番号-1)] + 法線[min(番号, 2)]
        奥.append(点 + 道幅 * 二等分 / np.dot(二等分, 法線[min(番号, 2)]))
    海岸道 = [np.array([岸[i], 岸[i+1], 奥[i+1], 奥[i]]) for i in range(3)]
    上段 = 資料['園内環境の復元']['上段舗装の取合い']['三角形']
    return 海岸道 + [np.array(資料['陸地に限定した歩行範囲'])] + list(np.array(上段))


# ----------------------------------------


def 実行(入力, 出力, 外周):
    """
    機能：園内の十二材質を切断または検証し、照明位置は引き継ぎます。
    引数：入力（Path）、出力（Path または None）、外周（list）です。
    返り値：全材質の変更面数（list[int]）です。
    """
    変更一覧 = []
    新規 = BytesIO()
    with 入力.open('rb') as 元:
        ヘッダ = 元.read(8)
        if ヘッダ[:4] != b'TYG3':
            raise ValueError('園内模型の形式が異なります。')
        新規.write(ヘッダ)
        for 番号 in range(struct.unpack('<i', ヘッダ[4:])[0]):
            頂点, 索引 = struct.unpack('<ii', 元.read(8))
            位置 = np.frombuffer(元.read(頂点 * 12), '<f4').reshape(-1, 3)
            色 = np.frombuffer(元.read(頂点 * 4), 'u1').reshape(-1, 4)
            座標 = np.frombuffer(元.read(頂点 * 8), '<f4').reshape(-1, 2)
            三角形 = np.frombuffer(元.read(索引 * 4), '<i4').reshape(-1, 3)
            余白 = .001 if 出力 else -.00003
            対象 = 外周 + 舗装の外周(Path.cwd()) if 番号 == 0 else 外周
            属性, 件数 = 層を切る(位置, 色, 座標, 三角形, 対象, 余白)
            変更一覧.append(件数)
            if 出力:
                新規.write(struct.pack('<ii', len(属性[0]), 属性[3].size))
                for 値 in 属性:
                    新規.write(値.tobytes(order='C'))
        新規.write(元.read())
    if 出力:
        出力.write_bytes(新規.getvalue())
    return 変更一覧


# ----------------------------------------


if __name__ == '__main__':
    設定 = argparse.ArgumentParser(description=__doc__)
    設定.add_argument('入力', type=Path)
    設定.add_argument('--出力', type=Path, help='省略した場合は元のデータを検証します。')
    変数 = 設定.parse_args()
    結果 = 実行(変数.入力, 変数.出力, 段の外周(Path.cwd()))
    print('材質別の対象面数', 結果)
    if not 変数.出力 and any(結果):
        raise SystemExit(1)
