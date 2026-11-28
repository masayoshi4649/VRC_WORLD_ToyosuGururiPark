"""PLATEAUの沿岸施設を全周写真付きで復元し、旧遠景の片壁と解体済みスタジアムを除きます。"""
import argparse
import collections
import json
from pathlib import Path

import numpy as np
from PIL import Image
from scipy.spatial import cKDTree
from shapely import union_all
from shapely.geometry import Polygon

from 北東護岸の実測 import 基点, 沿岸, 陸向き, 測点を読む, 被覆
from 豊洲の建築景観 import 根, 出力, 建物を読む, 模型, 旧街区面を置換
from 新豊洲の施設外装 import 設備区画, 興行施設, 飲食広場


資料先 = 根 / 'Survey/豊洲大橋東の沿岸建物.json'
名称 = '豊洲大橋から新豊洲へ続く沿岸の建物'
余白 = 4


def 写真島(UV):
    """
    機能：元の写真上で辺を共有する三角形を集め、同じ壁・屋根の写真を一緒に扱います。
    引数 UV（ndarray）は各面の三角形の原典座標。返り値は連結した面番号の配列（list）です。
    """
    帰属 = list(range(len(UV)))
    境界 = {}

    def 根番号(i):
        """
        機能：連結部分の代表面にたどり、途中の記録を短縮します。
        引数 i（int）は面番号。返り値（int）は代表番号です。
        """
        while 帰属[i] != i:
            帰属[i] = 帰属[帰属[i]]
            i = 帰属[i]
        return i

    for i, 三角 in enumerate(np.rint(UV * 10000000).astype('i4')):
        点 = [tuple(p) for p in 三角]
        for a, b in ((0, 1), (1, 2), (2, 0)):
            線 = tuple(sorted((点[a], 点[b])))
            if 線 in 境界:
                帰属[根番号(i)] = 根番号(境界[線])
            else:
                境界[線] = i
    集合 = collections.defaultdict(list)
    for i in range(len(UV)):
        集合[根番号(i)].append(i)
    return [np.array(v) for v in 集合.values()]


def 写真を詰める(群, 原画, 写真名='新豊洲の沿岸施設の実写外装', 辺=2048):
    """
    機能：8192角の図郭から使う壁面と屋根だけを切り出し、原寸の縦横比と周囲の余白を保って再配置します。
    引数は建物別の三角形記録（dict）、図郭別の原画（dict）、拡張子を除く写真名（str）、一辺の画素数（int）。
    返り値は模型に登録する写真面の配列（list）と採用した縮尺（float）の組です。
    """
    切片 = []
    for 建物, 部品 in sorted(群.items()):
        for 面, 資料, UV in 部品:
            if not 資料:
                continue
            絵 = 原画[資料]
            画素 = np.clip(UV, 0, 1) * 絵.size
            for 番号 in 写真島(UV):
                点 = 画素[番号]
                低 = np.maximum(np.floor(点.min((0, 1))).astype(int) - 3, 0)
                高 = np.minimum(np.ceil(点.max((0, 1))).astype(int) + 4, 絵.size)
                切片.append((建物, 面[番号], 資料, 点 - 低, tuple(低), tuple(高)))
    # 原図の1画素が0.18〜0.45m程度のため、実際に園路から識別できる扉や波板を優先して残します。
    切片.sort(key=lambda v: (v[5][1]-v[4][1], v[5][0]-v[4][0]), reverse=True)
    配置 = []
    for 縮尺 in (1., .86, .72, .60, .50, .42, .34, .28):
        配置 = []
        x, y, 床高 = 0, 0, 0
        for _, _, _, _, 低, 高 in 切片:
            幅, 高さ = np.maximum(1, np.ceil((np.array(高)-低)*縮尺).astype(int))
            if x + 幅 + 2*余白 > 辺:
                x, y, 床高 = 0, y+床高, 0
            if 幅+2*余白 > 辺 or y+高さ+2*余白 > 辺:
                break
            配置.append((x+余白, y+余白, 幅, 高さ))
            x += 幅+2*余白
            床高 = max(床高, 高さ+2*余白)
        if len(配置) == len(切片):
            break
    if len(配置) != len(切片):
        raise ValueError('沿岸地物別の写真を一枚の地図に配置できません。')
    画布 = Image.new('RGB', (辺,辺), (65,67,69))
    面群 = []
    for 片, (x,y,幅,高さ) in zip(切片, 配置):
        建物, 面, 資料, 点, 低, 高 = 片
        絵 = 原画[資料].crop((*低,*高)).resize((幅,高さ),Image.Resampling.LANCZOS)
        # 外周を引き伸ばし、ミップマップの縮小で無関係な隣の建物の色が流入するのを抑えます。
        枠 = np.pad(np.asarray(絵), ((余白,余白),(余白,余白),(0,0)), mode='edge')
        画布.paste(Image.fromarray(枠),(x-余白,y-余白))
        面群.append((建物, 面, (点 * [幅,高さ] / (np.array(高)-低) + [x,y]) / 辺))
    画布.save(出力/(写真名+'.jpg'), quality=94, subsampling=0, optimize=True)
    return 面群, 縮尺


# ----------------------------------------


def 接地補正(全形, 点):
    """
    機能：屋根内側の測量高度と地盤反射を照合し、原典模型の標高差と基礎下の隙間を棟単位で直します。
    引数は建物の三角形（ndarray）と、測量点・地盤点・それぞれの検索木（tuple）。返り値は屋根の補正量と地盤検索（tuple）です。
    """
    全点, 木, 地表, 地木 = 点
    平面 = (全形[:,:,[0,2]] - 基点) @ np.c_[沿岸,陸向き]
    法線 = np.cross(全形[:,1]-全形[:,0],全形[:,2]-全形[:,0])
    屋根 = 法線[:,1] > .65*np.maximum(.001,np.linalg.norm(法線,axis=1))
    距離, 索引 = 木.query(平面[屋根].mean(1),k=9)
    差 = np.median(全点[索引,2],axis=1)-全形[屋根,:,1].mean(1)
    有効 = (距離[:,-1]<1.4) & (abs(差)<1.15)
    修正 = float(np.median(差[有効])) if 有効.sum()>=2 else 0.
    return 修正, 全形[:,:,1].min(), 地表, 地木


def 接地(面, 補正):
    """
    機能：原典の屋根・壁の輪郭は共通に動かし、最低段の頂点だけを周辺の実測地表まで伸ばします。
    引数は三角形（ndarray）、一棟の標高校正・地盤情報（tuple）。返り値は接地した三角形（ndarray）です。
    """
    修正, 基礎, 地表, 地木 = 補正
    実面 = 面.copy()
    足元 = 面[:,:,1] < 基礎+.5
    実面[:,:,1] += 修正
    if 足元.any():
        平面 = (面[足元][:,[0,2]]-基点) @ np.c_[沿岸,陸向き]
        距離, 索引 = 地木.query(平面,k=9)
        下端 = 実面[:,:,1][足元]
        測量 = np.median(地表[索引,2],axis=1)-.09
        実面[:,:,1][足元] = np.where(距離[:,-1]<12.,np.minimum(下端,np.maximum(下端-1.15,測量)),下端)
    return 実面


def カウンターの開口(面, UV):
    """
    機能：運営写真で開いている工房の東側の妻面に、切妻と軒先を残した開口を作ります。
    引数は接地した三角形と各頂点の元写真座標（ndarray）。返り値は切断後の面と対応する写真座標（tuple）です。
    """
    sn=(面[:,:,[0,2]]-基点)@np.c_[沿岸,陸向き]-[1029.70,32.32]
    u=sn@np.array([.7071,.7071])
    開放=np.min(u,1)>18.15
    if not 開放.any():
        return 面, UV
    有効 = []
    座標 = []
    for 三角,写真,切る in zip(面,UV,開放):
        if not 切る or 三角[:,1].min()>=10.16:
            有効.append(三角)
            座標.append(写真)
            continue
        多角=[]
        頂点=np.column_stack([三角,写真])
        for a,b in zip(頂点,np.roll(頂点,-1,axis=0)):
            if a[1]>=10.16:
                多角.append(a)
            if (a[1]>=10.16)!=(b[1]>=10.16):
                多角.append(a+(b-a)*((10.16-a[1])/(b[1]-a[1])))
        for k in range(1,len(多角)-1):
            新面=np.array([多角[0],多角[k],多角[k+1]])
            有効.append(新面[:,:3])
            座標.append(新面[:,3:])
    return np.asarray(有効).reshape(-1,3,3),np.asarray(座標).reshape(-1,3,2)


def 作る(作業先, 測点先):
    """
    機能：現存する沿岸施設の全外装と屋根を登録し、撤去区画を含む旧遠景の同じ面を取り除きます。
    引数は原典のキャッシュと東京都点群のLASフォルダーまたは読込済み測点の.npy（Path）。返り値はありません。
    """
    記録 = json.loads(資料先.read_text('utf-8'))
    撤去 = set(記録['移設済みで除く'])
    一覧 = {id:{'配信元':url,'区分':'沿岸施設'} for url,群 in 記録['建物の原典'].items() for id in 群}
    原画 = {}

    def 原寸(画像,使用域,名,辺長):
        """
        機能：必要な図郭だけ実写の原寸画像を保持します。
        引数は画像（Image）、使用域（list）、資料名（str）、従来の縮小辺（int）。返り値はありません。
        """
        原画[名] = 画像.convert('RGB')

    群 = 建物を読む(作業先,一覧,True,原寸)
    全形 = {id:np.concatenate([面 for 面,_,_ in 部品]) for id,部品 in 群.items()}
    保存 = {id:部品 for id,部品 in 群.items() if id not in 撤去}
    面群, 縮尺 = 写真を詰める(保存,原画)
    原画.clear()
    点 = np.load(測点先,mmap_mode='r') if 測点先.is_file() else 測点を読む(測点先)
    点 = 点[(点[:,0]>900)&(点[:,0]<1590)&(点[:,1]>8)]
    地表 = 点[点[:,3]==2]
    測量 = (点,cKDTree(点[:,:2]),地表,cKDTree(地表[:,:2]))
    補正 = {id:接地補正(全形[id],測量) for id in 保存}
    物 = 模型()
    影の地物 = []
    名称表 = {}
    for id, 三角 in sorted(全形.items()):
        水平 = 三角[:,:,[0,2]]
        面積 = np.abs(np.cross(三角[:,1]-三角[:,0],三角[:,2]-三角[:,0])[:,1])
        外形 = union_all([Polygon(v) for v in 水平[面積>.003]])
        if 外形.intersects(被覆):
            for 片 in getattr(外形,'geoms',[外形]):
                if 片.geom_type=='Polygon':
                    座標 = (np.array(片.exterior.coords)[:-1] - 基点) @ np.c_[沿岸,陸向き]
                    影の地物.append(np.round(座標,3).tolist())
        位置 = (水平.mean((0,1))-基点) @ 沿岸
        名称表[id] = {'7b221ffd':'展示施設・クレヴィアベース東京','e08d4ed1':'劇場・豊洲ピット',
                    '2500053b':'さくら広場の切妻屋根の棟'}.get(id[5:13],f'沿岸{int(位置)//40*40}mの施設')
    for id, 面, UV in 面群:
        id短=id[5:13]
        実面=接地(面,補正[id])
        種=24
        if id短 in ('4c0400b7','bdd9f1a5','5a513b1d','aec09b26','33f4af80'):
            種=25
        elif id短=='e08d4ed1':
            種=26
        elif id短=='2500053b':
            実面,UV=カウンターの開口(実面,UV)
        elif id短 in ('1f641a3d','ef0390e2','77c45a66'):
            # 運営元の配置図にある二つの受取窓と中央注文口。外壁写真に写り込んだ閉鎖面を木の腰壁と開口に換えます。
            sn=(実面[:,:,[0,2]]-基点)@np.c_[沿岸,陸向き]-[1029.70,32.32]
            v=sn@np.array([.7071,-.7071])
            窓=(v.min(1)>18.95)&(np.ptp(v,axis=1)<.47)&(np.ptp(実面[:,:,1],axis=1)>1.2)
            実面,UV=実面[~窓],UV[~窓]
            種=25
        elif id短=='7b221ffd':
            種=28
        物.登録(名称表[id],実面,種=種,写真='新豊洲の沿岸施設の実写外装',UV=UV)
    for id, 部品 in 保存.items():
        for 面, 写真, _ in 部品:
            if not 写真:
                物.登録(名称表[id]+'・基礎',接地(面,補正[id]),(74,71,65))
    設備区画(物)
    興行施設(物)
    飲食広場(物)
    物.保存(出力/(名称+'.toyosuport'))
    記録['建物と重なる点群を除く平面'] = 影の地物
    資料先.write_text(json.dumps(記録,ensure_ascii=False,indent=2)+'\n','utf-8')
    旧数 = 旧街区面を置換([三角.mean(1) for 三角 in 全形.values()])
    print('現存する建物',len(保存),'全周の面',sum(len(全形[id]) for id in 保存),'移設済み',len(撤去),
          '旧街区から除いた面',旧数,'写真の原寸比',縮尺,'測量上の除外平面',len(影の地物))


if __name__ == '__main__':
    引数 = argparse.ArgumentParser(description=__doc__)
    引数.add_argument('--作業先',type=Path,required=True)
    引数.add_argument('--測点',type=Path,required=True)
    指示 = 引数.parse_args()
    作る(指示.作業先,指示.測点)
