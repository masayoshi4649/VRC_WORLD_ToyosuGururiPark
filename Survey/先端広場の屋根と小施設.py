"""園の先端に重なった旧街区の窓壁を取り除き、測量された日よけと常設小室を区別して復元します。"""
import argparse
import json
from pathlib import Path
import struct

import numpy as np
from scipy.spatial import cKDTree
from scipy.optimize import least_squares
from shapely.geometry import MultiPoint

from 南東護岸の実測 import 層を読む
from 北東護岸の実測 import 基点, 沿岸, 陸向き
from 豊洲の建築景観 import 出力, 根, 建物を読む, 模型, 旧街区面を置換
from 豊洲大橋東の沿岸建物 import 接地, 接地補正, 写真を詰める


名称='先端広場の屋根と小施設'
写真名='先端広場の実写外装'


def 屋根の中の誤樹木を除く():
    """
    機能：航空点群の屋根の影を樹木と誤認していた三本だけを取り除き、実際の木と卓、座面をすべて維持します。
    引数はありません。返り値は取り除いた枝葉・幹の三角形数（int）です。
    """
    経路=根/'Assets/Toyosu/Garden/園内の測量模型.toyosugarden'
    設定=json.loads((根/'Survey'/f'{名称}.json').read_text('utf8'))
    幹=cKDTree(設定['屋根の下に重なっていた誤樹木の根元XZ'])
    層,末尾=層を読む(経路)
    結果=bytearray(b'TYG3'+struct.pack('<i',len(層)))
    除去=0
    for k,(p,c,uv,ix) in enumerate(層):
        if k in (7,8):
            # 三本の枝葉は幹から1.60mまで、もっとも近い他の樹冠は3.31m以遠にあります。
            d,_=幹.query(p[ix].mean(1)[:,[0,2]])
            除去+=np.count_nonzero(d<2.15)
            ix=ix[d>=2.15]
        結果+=struct.pack('<ii',len(p),ix.size)+b''.join(a.tobytes() for a in (p,c,uv,ix))
    if 除去:
        if 除去!=2988:
            raise ValueError(f'三本の誤樹木の面数が一致しません。該当{除去}面。')
        仮=経路.with_suffix('.toyosugarden.tmp')
        仮.write_bytes(結果+末尾)
        仮.replace(経路)
    return int(除去)


def 日よけを組む(物,三角,補正):
    """
    機能：実測色で白布が確認できた方形の四枚屋根を使い、元の窓壁の代わりに開放された細い四脚を設けます。
    引数は出力模型（模型）、原典の全三角形（ndarray）、基礎・地表点・屋根の標高補正（tuple）。返り値はありません。
    """
    法線=np.cross(三角[:,1]-三角[:,0],三角[:,2]-三角[:,0])
    屋根=三角[法線[:,1]>.35*np.linalg.norm(法線,axis=1)].copy()
    屋根[:,:,1]+=補正[0]
    外形=MultiPoint(屋根[:,:,[0,2]].reshape(-1,2)).convex_hull
    角=np.array(外形.exterior.coords)[:-1]
    if len(角)!=4:
        raise ValueError('方形の日よけの原典に四隅がありません。')
    物.登録('先端広場の四脚の日よけ・開いた白い布屋根',屋根,(172,178,179))
    頂部=屋根.reshape(-1,3)
    棟=頂部[頂部[:,1].argmax()]
    地表,地木=補正[2:]
    軒=[]
    for xy in 角:
        a=頂部[np.linalg.norm(頂部[:,[0,2]]-xy,axis=1).argmin()]
        _,ix=地木.query((xy-基点)@np.c_[沿岸,陸向き],k=7)
        h=np.median(地表[ix,2])-.05
        物.桁('先端広場の天幕の四脚と軒桟',[xy[0],h,xy[1]],a,.044,.044,(119,126,124))
        物.桁('先端広場の天幕の四脚と軒桟',a-[0,.038,0],棟-[0,.038,0],.037,.041,(121,124,117))
        軒.append(a)
    for a,b in zip(軒,軒[1:]+軒[:1]):
        物.桁('先端広場の天幕の四脚と軒桟',a-[0,.033,0],b-[0,.033,0],.038,.064,(135,138,129))


def 八角の覆い(物,三角,標本,地表,地木):
    """
    機能：八角のひさしを、中央約8.2m・端約7.7mのレーザー断面と、その下で舗装へ届くレーザー反射で再構成します。
    引数は模型（模型）、原典外形・標高点・地表（ndarray）、地表検索木（cKDTree）。返り値はありません。支柱の太さは近似です。
    """
    外形=MultiPoint(三角[:,:,[0,2]].reshape(-1,2)).convex_hull.simplify(.025)
    中心=(np.array(外形.centroid.coords[0])-基点)@np.c_[沿岸,陸向き]
    点=標本[(np.linalg.norm(標本[:,:2]-中心,axis=1)<2.3)&(標本[:,2]>7.25)&(標本[:,2]<8.5)]
    if len(点)<80:
        raise ValueError('八角屋根の断面を測点から取得できません。')
    誤差=lambda v: v[2]-v[3]*np.linalg.norm(点[:,:2]-v[:2],axis=1)-点[:,2]
    s,n,h,傾き=least_squares(誤差,[*中心,8.21,.32],loss='soft_l1',f_scale=.025).x
    中心=np.array([s,n]);世界中心=基点+沿岸*s+陸向き*n
    頂点=np.r_[世界中心[0],h,世界中心[1]]
    半径=np.percentile(np.linalg.norm(点[:,:2]-中心,axis=1),97)
    角=np.array(外形.exterior.coords)[:-1]-np.array(外形.centroid.coords[0])
    if len(角)!=8:
        raise ValueError('円形広場の覆いの八角の外周が一致しません。')
    軒=[]
    for xy in 角:
        x,z=世界中心+半径*xy/np.linalg.norm(xy)
        軒.append(np.array([x,h-半径*傾き,z]))
    for a,b in zip(軒,軒[1:]+軒[:1]):
        物.登録('円形広場の実測された八角の日よけ',[[頂点,a,b]],(130,133,133))
        物.桁('円形広場の八角の日よけの支え',頂点-[0,.045,0],a-[0,.045,0],.025,.034,(110,118,116))
        物.桁('円形広場の八角の日よけの支え',a,b,.03,.045,(118,125,119))
    _,i=地木.query(中心,k=8)
    物.桁('円形広場の八角の日よけの支え',np.r_[世界中心[0],np.median(地表[i,2])-.04,世界中心[1]],頂点,.09,.09,(121,126,123))


# ----------------------------------------


def 作る(原典,測点,窓を除く=True):
    """
    機能：69地物を専用模型・点群・開放天幕・原典写真の施設に分類し、歩行域に出ていた旧街区の重複面を除きます。
    引数は原典図郭のキャッシュと東京都点群のLASフォルダー（Path）、都市模型から旧窓を除くか（bool）。返り値は除いた窓面数（int）です。
    """
    記録=json.loads((根/'Survey'/f'{名称}.json').read_text('utf8'))['都市模型と照合した原典']
    表={i:{'配信元':url,'区分':種} for url,内訳 in 記録.items() for 種,一覧 in 内訳.items() for i in 一覧}
    元=建物を読む(原典,表,False)
    全形={i:np.concatenate([m for m,_,_ in 部]) for i,部 in 元.items()}
    写真表={i:row for i,row in 表.items() if row['区分']=='実写全面'}
    画像={}

    def 原寸(絵,範囲,名,辺):
        """
        機能：小施設に使うテクスチャを縮小せずに集めます。
        引数は画像（Image）、使用範囲（list）、名（str）、既定辺長（int）。返り値はありません。
        """
        画像[名]=絵.convert('RGB')

    写真棟=建物を読む(原典,写真表,True,原寸)
    写真面,_=写真を詰める(写真棟,画像,写真名,512)
    # 幅59mの南東帯を越えた北側のキャビン前も、同じ原図郭の地表点で各支柱を接地させます。
    import laspy
    点列=[]
    with laspy.open(測点/'09LD3827.las') as f:
        for 点 in f.chunk_iterator(750000):
            x=np.asarray(点.x)+5171.381;z=np.asarray(点.y)+39684.567
            m=(x>15)&(x<167)&(z>-160)&(z<77)
            if m.any():
                xy=np.column_stack([x[m],z[m]])
                sn=(xy-基点)@np.c_[沿岸,陸向き]
                点列.append(np.column_stack([sn,np.asarray(点.z)[m],np.asarray(点.classification)[m]]))
    標本=np.concatenate(点列);地表=標本[標本[:,3]==2]
    参照=(標本,cKDTree(標本[:,:2]),地表,cKDTree(地表[:,:2]))
    校正={i:接地補正(v,参照) for i,v in 全形.items() if 表[i]['区分'] in ('四脚と屋根','実写全面')}
    物=模型()
    for i in sorted(校正):
        if 表[i]['区分']=='四脚と屋根':
            日よけを組む(物,全形[i],校正[i])
    for i in 表:
        if 表[i]['区分']=='実測八角屋根':
            八角の覆い(物,全形[i],標本,地表,参照[3])
    for i,三角,UV in 写真面:
        物.登録('広場の常設小施設・'+i[5:13],接地(三角,校正[i]),種=24,写真=写真名,UV=UV)
    for i,部品 in 写真棟.items():
        for 三角,画像名,_ in 部品:
            if not 画像名:
                物.登録('広場の常設小施設の基礎',接地(三角,校正[i]),(85,84,77))
    物.保存(出力/f'{名称}.toyosuport')
    屋根の中の誤樹木を除く()
    return 旧街区面を置換([v.mean(1) for v in 全形.values()]) if 窓を除く else 0


if __name__=='__main__':
    設定=argparse.ArgumentParser(description=__doc__)
    設定.add_argument('--作業先',type=Path,required=True)
    設定.add_argument('--測点',type=Path,required=True)
    指定=設定.parse_args()
    print('除去した園内地物の旧窓・屋根の面数',作る(指定.作業先,指定.測点))
