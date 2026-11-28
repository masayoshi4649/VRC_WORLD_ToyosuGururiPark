"""豊洲側の園路に移ったときに必要になる、原点からは見えない建物の背面・側面と対岸の地盤を補います。"""
import argparse
import collections
import gzip
import json
import math
from pathlib import Path
import struct

import numpy as np
from scipy.spatial import cKDTree
from 豊洲の建築景観 import 根, 遠景, 地心, 東北, 建物を読む


def 現行面(元):
    """
    機能：すでに表示している建物・地盤の三角形の中心を現地座標に復元します。
    引数は圧縮解除した街区模型（bytes）。返り値は照合用の中心座標の検索木（cKDTree）です。
    """
    識別,数 = struct.unpack_from('<4sI',元)
    if 識別 != b'TYB2':
        raise ValueError('湾岸の都市模型の形式が異なります。')
    読取 = 8
    中心 = []
    for _ in range(数):
        x,y,z,n = struct.unpack_from('<3fI',元,読取)
        読取 += 16
        頂点 = np.frombuffer(元,'<i2',count=n*9,offset=読取).reshape(n,3,3)
        読取 += n*18
        種 = np.frombuffer(元,'u1',count=n,offset=読取)
        読取 += n
        対象 = (種<9)|(種==16)
        中心.append(頂点[対象].mean(1)/30 + [x,y,z])
    return cKDTree(np.concatenate(中心))


def 地盤を読む(格納先):
    """
    機能：既存の東京湾プロジェクトで地理院・PLATEAUから切り出した湾岸地形を、現在の測量原点に変換します。
    引数は旧CityDataのgroundフォルダー（Path）。返り値は園路と重ならない対岸地盤の三角形（ndarray）です。
    """
    経,緯 = np.radians([139.795,35.640])
    N = 6378137/math.sqrt(1-.0066943799901413*math.sin(緯)**2)
    原 = np.array([N*math.cos(緯)*math.cos(経),N*math.cos(緯)*math.sin(経),N*(1-.0066943799901413)*math.sin(緯)])
    基 = np.array([[-math.sin(経),math.cos(経),0],
                  [math.cos(緯)*math.cos(経),math.cos(緯)*math.sin(経),math.sin(緯)],
                  [-math.sin(緯)*math.cos(経),-math.sin(緯)*math.sin(経),math.cos(緯)]])
    対岸 = []
    for obj in sorted(格納先.glob('*.obj')):
        行 = obj.read_text('utf-8').splitlines()
        座 = np.array([l.split()[1:4] for l in 行 if l.startswith('v ')],dtype='f8')
        面 = np.array([[int(i.split('/')[0])-1 for i in l.split()[1:4]][::-1]
                    for l in 行 if l.startswith('f ')],dtype='i4')
        座[:,0] *= -1
        座 = ((座+[-1630.4325683105772,35.73,-776.5167032005622]) @ 基 + 原 - 地心) @ 東北.T
        座[:,1] = np.maximum(.18,座[:,1]-.9)
        三角 = 座[面]
        x,z = 三角.mean(1)[:,[0,2]].T
        # 公園の専用測量面と橋の下に同一平面を二重に入れない。
        離隔 = np.hypot(x-np.clip((x*.77+z*.64),0,1865)*.77,
                     z-np.clip((x*.77+z*.64),0,1865)*.64)
        採用 = (x>-1800)&(x<3300)&(z>800)&(z<5200)&(離隔>150)
        if 採用.any():
            対岸.append(三角[採用])
    if not 対岸:
        raise ValueError('既存の東京湾の地盤を読み取れません。')
    return np.concatenate(対岸).astype('f4')


def 補完(格納先, 地盤):
    """
    機能：街区ごとの原形を既存模型と照合し、採用されていなかった面だけを追加します。
    引数は公式配信のキャッシュ（Path）と旧地盤のフォルダー（Path）。返り値は追加面数（int）です。
    """
    資料 = json.loads((根/'Survey/園路から見る街区の地物.json').read_text('utf-8'))
    表 = {番号:{'配信元':url,'種':種} for url,群 in 資料.items() for 番号,種 in 群}
    # 新豊洲の地物は実写外装の全周模型で表示します。補完を後から実行しても旧外壁を再び重ねません。
    沿岸 = json.loads((根/'Survey/豊洲大橋東の沿岸建物.json').read_text('utf-8'))
    for 地物群 in 沿岸['建物の原典'].values():
        for 番号 in 地物群:
            表.pop(番号,None)
    外縁 = json.loads((根/'Survey/園路の外縁の施設.json').read_text('utf-8'))
    for 地物群 in 外縁['図郭'].values():
        for 番号 in 地物群:
            表.pop(番号,None)
    広場=json.loads((根/'Survey/先端広場の屋根と小施設.json').read_text('utf-8'))
    for 内訳 in 広場['都市模型と照合した原典'].values():
        for 地物群 in 内訳.values():
            for 番号 in 地物群:
                表.pop(番号,None)
    全形 = 建物を読む(格納先,表,False)
    街区 = 遠景/'湾岸の都市模型.toyosubay'
    元 = gzip.decompress(街区.read_bytes())
    前 = 現行面(元)
    蓄積,種列 = [],[]
    for 番号,群 in sorted(全形.items()):
        v = np.concatenate([三角 for 三角,_,_ in 群])
        蓄積.append(v)
        種列.append(np.full(len(v),表[番号]['種'],dtype='u1'))
    v = 地盤を読む(地盤)
    蓄積.append(v)
    種列.append(np.full(len(v),16,dtype='u1'))
    面,種 = np.concatenate(蓄積),np.concatenate(種列)
    距離,_ = 前.query(面.mean(1),distance_upper_bound=.12)
    面,種 = 面[距離>.12],種[距離>.12]
    if not len(面):
        return 0
    区画 = np.floor(面.mean(1)[:,[0,2]]/350).astype('i4')
    区分 = 区画[:,0]*1000+区画[:,1]
    部品 = []
    for 区 in np.unique(区分):
        該当 = 区分==区
        v,k = 面[該当],種[該当]
        原 = (v.max((0,1))+v.min((0,1)))*.5
        局所 = np.rint((v-原)*30)
        if np.abs(局所).max()>32767:
            raise ValueError('街区の範囲が圧縮形式を超えています。')
        部品.append(struct.pack('<3fI',*原,len(k))+局所.astype('<i2').tobytes()+k.tobytes())
    個数 = struct.unpack_from('<I',元,4)[0]
    仮 = 街区.with_name(街区.name+'.tmp')
    with 仮.open('wb') as raw, gzip.GzipFile(filename='',fileobj=raw,mode='wb',mtime=0,compresslevel=6) as 出:
        出.write(struct.pack('<4sI',b'TYB2',個数+len(部品)))
        出.write(元[8:])
        for 部 in 部品:
            出.write(部)
    仮.replace(街区)
    return len(面)


if __name__ == '__main__':
    設定 = argparse.ArgumentParser()
    設定.add_argument('--作業先',type=Path,required=True)
    設定.add_argument('--地盤の原典',type=Path,required=True)
    指定 = 設定.parse_args()
    print('追加した街区の閉じた外装と地盤の面数',補完(指定.作業先,指定.地盤の原典))
