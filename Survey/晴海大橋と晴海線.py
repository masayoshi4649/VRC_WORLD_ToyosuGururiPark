"""晴海大橋の上下線と首都高速晴海線を、両岸の取付部を含む原典の全周形状と照合します。"""
import argparse
from collections import defaultdict
import gzip
import io
import itertools
import json
from pathlib import Path
import struct

import numpy as np
from PIL import Image
from scipy.spatial import cKDTree
from 豊洲の建築景観 import 取得, 地心, 東北, 根, 遠景


写真を使う橋 = {'fd179cf7', '1c1caef0', '5220ad96', 'a6fdc5c5'}


def 図郭の橋(データ, 対象, 写真枠, 台紙):
    """
    機能：江東区の橋梁図郭から、指定した地物の地心座標を園内座標へ変換します。
    引数は図郭（bytes）、地物識別子（set）、写真枠（int または None）、写真の台紙（Image）。
    返り値は識別子、三角形、写真座標（str, ndarray, ndarray または None）の反復子です。
    """
    目録長 = struct.unpack_from('<I', データ, 12)[0]
    目録 = json.loads(データ[20:20 + 目録長])
    本体 = memoryview(データ)[28 + 目録長:]

    def 領域(番号):
        """
        機能：文字列・索引などのバッファ領域を読みます。
        引数は領域番号（int）。返り値はバッファの参照（memoryview）です。
        """
        表 = 目録['bufferViews'][番号]
        頭 = 表.get('byteOffset', 0)
        return 本体[頭:頭 + 表['byteLength']]

    def 配列(番号):
        """
        機能：座標・地物番号・三角形索引を、頂点間の間隔を反映して展開します。
        引数はアクセサ番号（int）。返り値は数値配列（ndarray）です。
        """
        表 = 目録['accessors'][番号]
        部 = 目録['bufferViews'][表['bufferView']]
        型 = np.dtype({5121:'u1', 5123:'<u2', 5125:'<u4', 5126:'<f4'}[表['componentType']])
        幅 = {'SCALAR':1, 'VEC2':2, 'VEC3':3}[表['type']]
        return np.ndarray((表['count'], 幅), 型, buffer=領域(表['bufferView']),
                          offset=表.get('byteOffset', 0), strides=(部.get('byteStride', 幅*型.itemsize), 型.itemsize))

    # ----------------------------------------
    for 節 in 目録['nodes']:
        if 'mesh' not in 節:
            continue
        for 部品 in 目録['meshes'][節['mesh']]['primitives']:
            情報 = 部品['extensions']['EXT_mesh_features']['featureIds'][0]
            表 = 目録['extensions']['EXT_structural_metadata']['propertyTables'][情報['propertyTable']]
            識別 = 表['properties']['gml_id']
            文字列 = 領域(識別['values'])
            型 = {'UINT8':'u1', 'UINT16':'<u2', 'UINT32':'<u4'}[識別.get('stringOffsetType', 'UINT32')]
            区切 = np.frombuffer(領域(識別['stringOffsets']), 型)
            名称 = [bytes(文字列[a:b]).decode('utf-8') for a,b in zip(区切, 区切[1:])]
            位置 = 配列(部品['attributes']['POSITION']).astype('f8') + 節['translation']
            位置 = 位置[:, [0,2,1]]
            位置[:, 1] *= -1
            位置 = (位置 - 地心) @ 東北.T
            索引 = 配列(部品['indices']).reshape(-1,3)[:, [0,2,1]]
            地物番号 = 配列(部品['attributes']['_FEATURE_ID_0']).ravel()[索引[:,0]]
            座標 = None
            if 写真枠 is not None and 'TEXCOORD_0' in 部品['attributes']:
                参照 = 目録['materials'][部品['material']]['pbrMetallicRoughness']['baseColorTexture']['index']
                素材 = 目録['textures'][参照]
                画像番号 = 素材.get('source', 素材.get('extensions', {}).get('EXT_texture_webp', {}).get('source'))
                画像 = Image.open(io.BytesIO(領域(目録['images'][画像番号]['bufferView']))).convert('RGB')
                画像.thumbnail((1024, 1024), Image.Resampling.LANCZOS)
                左上 = np.array([写真枠 % 2 * 1024, 写真枠 // 2 * 1024])
                台紙.paste(画像, tuple(左上))
                座標 = (配列(部品['attributes']['TEXCOORD_0']) * 画像.size + 左上) / 2048
            for i, 名 in enumerate(名称):
                if 名 in 対象:
                    面 = 索引[地物番号 == i]
                    if len(面):
                        yield 名, 位置[面], 座標[面] if 座標 is not None and 名[5:13] in 写真を使う橋 else None


def 街区の原点と面(元):
    """
    機能：描画用に格納済みの橋梁を、街区をまたいで検索できる座標に戻します。
    引数は都市模型（bytes）。返り値は区画原点と、元の格納順の橋梁三角形（tuple, ndarray）の反復子です。
    """
    印, 区画数 = struct.unpack_from('<4sI', 元)
    if 印 != b'TYB2':
        raise ValueError('都市模型の形式が合いません。')
    頭 = 8
    for _ in range(区画数):
        *中心, 数 = struct.unpack_from('<3fI', 元, 頭)
        頭 += 16
        面 = np.frombuffer(元, '<i2', 数*9, 頭).reshape(-1,3,3)
        頭 += 数*18
        種 = np.frombuffer(元, 'u1', 数, 頭)
        頭 += 数
        if (種 == 12).any():
            yield 中心, 面[種 == 12]


def 街区の橋(元):
    """
    機能：描画模型から橋梁三角形を復元し、全区画を一緒に照合できるようにします。
    引数は都市模型（bytes）。返り値は園内座標の三角形（ndarray）です。
    """
    return np.concatenate([面/30 + 中心 for 中心, 面 in 街区の原点と面(元)])


def 写真の対応(内容, 三角, 座標, 材種):
    """
    機能：橋の写真を元の桁・側板・橋脚に貼れるよう、実際に格納した各頂点と写真座標を対応付けます。
    引数は都市模型（bytes）、撮影面・写真座標・桁の塗装種別（ndarray）。返り値は対応表（bytes）です。
    """
    木 = cKDTree(三角.mean(1))
    置換 = np.array(list(itertools.permutations(range(3))))
    結果 = bytearray()
    登録済 = set()
    for 中心, 元 in 街区の原点と面(内容):
        実座標 = 元 / 30 + 中心
        近傍 = 木.query_ball_point(実座標.mean(1), .055)
        部分 = bytearray()
        for 面, 生, 番号 in zip(実座標, 元, 近傍):
            if not 番号:
                continue
            距離 = np.linalg.norm(三角[番号][:, 置換] - 面, axis=-1).max(2)
            最寄, 順 = np.unravel_index(距離.argmin(), 距離.shape)
            if 距離[最寄,順] >= .055:
                continue
            指定 = 番号[最寄]
            部分.extend(生.tobytes())
            部分.append(材種[指定])
            部分.extend(np.rint(座標[指定][置換[順]].clip(0,1)*65535).astype('<u2').tobytes())
            登録済.update(n for n, 誤差 in zip(番号, 距離.min(1)) if 誤差 < .055)
        if 部分:
            結果.extend(struct.pack('<3fI', *中心, len(部分)//31))
            結果.extend(部分)
    if len(登録済) != len(三角):
        raise ValueError('元写真を関連付けられない橋梁面があります。')
    return bytes(結果)


def 不足面(原形, 現況):
    """
    機能：量子化の誤差を許して三頂点を比較し、道路床版・橋脚・高欄の欠けを求めます。
    引数は原形と現況の三角形（ndarray）。返り値は不足する三角形（ndarray）です。
    """
    候補 = cKDTree(現況.mean(1)).query_ball_point(原形.mean(1), .055)
    不足 = []
    for 面, 番号 in zip(原形, 候補):
        # 公開図郭ごとに最初の頂点が異なるので、頂点の並びによらず相互に一致を確かめる。
        照合 = 現況[番号]
        差 = np.linalg.norm(面[None,:,None,:] - 照合[:,None,:,:], axis=-1)
        共通 = (差.min(2).max(1) < .055) & (差.min(1).max(1) < .055)
        if not 共通.any():
            不足.append(面)
    return np.asarray(不足).reshape(-1,3,3)


def 復元(作業先, 照合のみ):
    """
    機能：晴海側取付部から東雲分岐までを地物単位で照合し、不足面を既存模型へ追記します。
    引数は原典のキャッシュ（Path）と照合のみの指定（bool）。返り値はありません。
    """
    設定 = json.loads((根/'Survey/晴海大橋と晴海線.json').read_text('utf-8'))
    図郭 = defaultdict(set)
    for 名, 配信 in 設定['地物'].items():
        for 区 in 配信:
            図郭[区].add(名)
    地物 = defaultdict(list)
    撮影面, 写真座標, 塗装 = [], [], []
    台紙 = Image.new('RGB', (2048, 2048), (60,64,68))
    写真図郭 = sorted({区 for 名, 配信 in 設定['地物'].items() if 名[5:13] in 写真を使う橋 for 区 in 配信})
    if len(写真図郭) > 4:
        raise ValueError('橋梁写真の格納枠を超えています。')
    作業先.mkdir(parents=True, exist_ok=True)
    for 区, 対象 in sorted(図郭.items()):
        生 = 取得(設定['配信元'] + 区, 作業先).read_bytes()
        枠 = 写真図郭.index(区) if 区 in 写真図郭 else None
        for 名, 面, 座標 in 図郭の橋(生, 対象, 枠, 台紙):
            地物[名].append(面)
            if 座標 is not None:
                撮影面.append(面)
                写真座標.append(座標)
                塗装.append(np.full(len(面), 14 if 名[5:13] in {'1c1caef0','5220ad96'} else 13, dtype='u1'))
    if set(地物) != set(設定['地物']):
        raise ValueError('図郭で指定した橋梁が見つかりません。')
    原形 = np.concatenate([面 for 名 in sorted(地物) for 面 in 地物[名]])
    地図 = 遠景/'湾岸の都市模型.toyosubay'
    元 = gzip.decompress(地図.read_bytes())
    追加 = 不足面(原形, 街区の橋(元))
    print(f'対象 {len(地物)} 地物・原典 {len(原形)} 面・不足 {len(追加)} 面')
    if 照合のみ and len(追加):
        raise ValueError('橋梁の面が不足しています。')

    # ----------------------------------------
    区分 = np.floor(追加.mean(1)[:,[0,2]] / 350).astype(int)
    区画, 逆 = np.unique(区分, axis=0, return_inverse=True)
    数 = struct.unpack_from('<I', 元, 4)[0]
    新規 = []
    for i in range(len(区画)):
        面 = 追加[逆 == i]
        中心 = (面.min((0,1)) + 面.max((0,1))) * .5
        局所 = np.rint((面 - 中心)*30)
        if np.abs(局所).max() > 32767:
            raise ValueError('橋梁の座標が区画の範囲を超えました。')
        新規.append(struct.pack('<3fI', *中心, len(面)) + 局所.astype('<i2').tobytes() + bytes([12])*len(面))
    内容 = struct.pack('<4sI', b'TYB2', 数+len(新規)) + 元[8:] + b''.join(新規)
    if len(不足面(原形, 街区の橋(内容))):
        raise ValueError('格納後の橋梁に欠けが生じました。')
    対応 = 写真の対応(内容, np.concatenate(撮影面), np.concatenate(写真座標), np.concatenate(塗装))
    貼付 = 遠景/'晴海の橋梁写真の頂点対応.bytes'
    写真 = 遠景/'晴海の橋梁の外装.jpg'
    if 照合のみ:
        if 貼付.read_bytes() != 対応:
            raise ValueError('橋梁の撮影面が格納済みの模型と一致しません。')
    else:
        if len(追加):
            仮 = 地図.with_suffix('.tmp')
            with 仮.open('wb') as 生, gzip.GzipFile(filename='', mode='wb', fileobj=生, mtime=0, compresslevel=6) as 出:
                出.write(内容)
            仮.replace(地図)
        貼付.write_bytes(対応)
        台紙.save(写真, quality=93, subsampling=0)
    print(f'桁・側板・橋脚の航空写真 {sum(map(len, 撮影面))} 面を照合しました。')


if __name__ == '__main__':
    設定 = argparse.ArgumentParser()
    設定.add_argument('--作業先', type=Path, required=True)
    設定.add_argument('--照合のみ', action='store_true')
    引数 = 設定.parse_args()
    復元(引数.作業先, 引数.照合のみ)
