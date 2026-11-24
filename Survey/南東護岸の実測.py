"""東京都レーザー測量の地盤・表面色を、南東の折点まで連続する公園の模型に変換します。"""
from pathlib import Path
import argparse
import importlib.util
import json
import math
import struct

import laspy
import numpy as np
import shapely
from PIL import Image
from scipy.ndimage import binary_closing, distance_transform_edt, gaussian_filter, label, median_filter
from scipy.spatial import cKDTree
from shapely.geometry import Polygon, box
from shapely.geometry.polygon import orient

起点 = np.array([-13.21, -28.49])
沿岸 = np.array([.635, -.7725])
沿岸 /= np.linalg.norm(沿岸)
陸向 = np.array([-沿岸[1], 沿岸[0]])
区間長 = 375.35
通行端 = 42.0
旧天幕の撤去端 = 48.25
帯幅 = 59.45
図郭 = ('09LD3827', '09LD3837', '09LD3838')
園内 = Path('Assets/Toyosu/Garden')
資料庫 = Path('Survey')
形式 = '<f4'


def 世界(距離, 奥行):
    """
    機能：護岸に沿う距離と陸側への奥行きを測地原点から東・北の位置へ変換します。
    引数は距離・奥行（floatまたはndarray）です。返り値は平面座標（ndarray）です。
    """
    return 起点 + np.asarray(距離)[..., None] * 沿岸 + np.asarray(奥行)[..., None] * 陸向


def 層を読む(経路):
    """
    機能：既存の園内模型から、材質別の座標・色・画像座標・三角形を読みます。
    引数は模型の場所（Path）です。返り値は各層の配列と後続の灯位置（tuple）です。
    """
    with 経路.open('rb') as f:
        if f.read(4) != b'TYG3':
            raise ValueError('園内模型の識別子が異なります。')
        層 = []
        for _ in range(struct.unpack('<i', f.read(4))[0]):
            n, m = struct.unpack('<ii', f.read(8))
            層.append((np.frombuffer(f.read(n*12),形式).reshape(-1,3), np.frombuffer(f.read(n*4),'u1').reshape(-1,4),
                       np.frombuffer(f.read(n*8),形式).reshape(-1,2), np.frombuffer(f.read(m*4),'<i4').reshape(-1,3)))
        return 層, f.read()


def 地盤を読む(格納先):
    """
    機能：指定図郭から歩行帯付近の測点、点の種別、レーザーに付属する色を取り出します。
    引数は東京都のLASを置いた場所（Path）です。返り値は距離・奥行・標高・分類・色の配列（tuple）です。
    """
    収集 = []
    for 番号 in 図郭:
        with laspy.open(格納先/(番号+'.las')) as 流れ:
            for 点 in 流れ.chunk_iterator(500000):
                東北 = np.column_stack([np.asarray(点.x)+5171.381, np.asarray(点.y)+39684.567])-起点
                距離, 奥行 = 東北 @ 沿岸, 東北 @ 陸向
                内 = (距離 > -7) & (距離 < 区間長+6) & (奥行 > -2) & (奥行 < 帯幅+10)
                if not 内.any():
                    continue
                色 = np.column_stack([np.asarray(v)[内] for v in (点.red,点.green,点.blue)])
                収集.append((距離[内],奥行[内],np.asarray(点.z)[内],np.asarray(点.classification)[内],(色//256).astype('u1')))
    return tuple(np.concatenate(値) for 値 in zip(*収集))


def 外周資料(旧):
    """
    機能：画像の縦横比、実測護岸端、元の階段域を照合して連結した外周と凸区画を生成します。
    引数は旧測量記録（dict）。返り値は連結した境界、拡張四辺形、旧陸地（tuple）です。
    """
    角 = Polygon(旧['陸地に限定した歩行範囲'])
    帯 = Polygon([世界(0,.012),世界(区間長,.82),世界(区間長,帯幅+.82),世界(0,帯幅+.012)])
    # 既存護岸の南端で数cmだけ内側に継ぎ、元の六角形と連結します。
    全体 = shapely.union(角, 帯)
    海際 = .012+(.82-.012)*通行端/区間長
    通行帯 = Polygon([世界(0,.012),世界(通行端,海際),世界(通行端,帯幅+海際),世界(0,帯幅+.012)])
    外周 = orient(shapely.union(角,通行帯),sign=-1)
    区画 = [list(orient(t,sign=-1).exterior.coords)[:-1] for t in shapely.get_parts(shapely.constrained_delaunay_triangles(外周))]
    経路 = {'基準':'座標は旧資料と同じ平面直角座標系第九系からの東・北メートル。富士見橋手前で護岸の軸が東へ変わる点まで。',
        '図郭と出典':['https://gic-tokyo.s3.ap-northeast-1.amazonaws.com/2024/dig/lp/'+t+'.zip' for t in 図郭],
        '利用条件':'東京都デジタルツイン実現プロジェクト 区部点群データ（CC BY 4.0）を抽出・加工。',
        '園の公式地図':'https://toyosugururi.jp/about/gururi-park.html',
        '依頼画像の外周画素':[[174,214],[249,155],[625,626],[550,685]],
        '出典から決めた範囲':'南東護岸のレーザー地盤上端と、沿岸375.35mで実測された折点を長辺の基準とした。陸側の幅59.45mは元画像の短辺と長辺の比から復元。陸側の端は概ね1～2mの読み取り幅。',
        '帯の平面外周':list(帯.exterior.coords)[:-1],'全体の平面外周':list(外周.exterior.coords)[:-1],
        '南東方向の通行端':通行端,'通行限界':'談話室2の外壁から南東へ0.5mで終端。園路と法面の景観は測量した折点まで連続する。',
        '切り取り用の凸区画':区画,'全面積平方メートル':round(外周.area,2),'景観模型の面積平方メートル':round(全体.area,2),
        'テントの用途変更':'海沿いの天幕列のうち北西端から三基（沿岸24.2、30.9、37.5m）を二つの12m×8m談話室へ置換。形と内装はワールド用の創作。'}
    (資料庫/'南東護岸.json').write_text(json.dumps(経路,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    return 全体,帯,角


def 陸地三角形(層):
    """
    機能：既存法面と園路の表示面から上を向く三角形の水平投影を求めます。
    引数は園内模型の材質別層（list）です。返り値は法面・階段の平面形状（Geometry）です。
    """
    各面=[]
    for 番号 in (4,6):
        面=層[番号][0][層[番号][3]]
        法線=np.cross(面[:,1]-面[:,0],面[:,2]-面[:,0])
        面=面[法線[:,1]>.55*np.linalg.norm(法線,axis=1)]
        if 番号==6:
            座=面.mean(1)
            足場=np.zeros(len(面),bool)
            for o,along,inland in [([7.5,-37.5],[.635,-.773],[.773,.635]),([12.8,19.7],[.77,.638],[.638,-.77])]:
                rel=座[:,[0,2]]-o
                ss,nn=rel@along,rel@inland
                足場|=(ss>=-2.)&(ss<=84.)&(nn>=-1.)&(nn<=9.)
            面=面[足場&(座[:,1]<5.9)]
        各面.extend(shapely.polygons(面[:,:,[0,2]]))
    return shapely.union_all(各面,grid_size=.0001)


def 実測画像(点,近傍,高さ):
    """
    機能：地盤に届いた測点だけを使って、芝・園路・舗装の境目を含む平面の表面色を記録します。
    引数は全測点（tuple）、地表点木（cKDTree）、地表点高（ndarray）です。返り値はありません。
    """
    s,n,h,c,col=点
    ds=.195;w,hpx=1920,384
    u,v=np.meshgrid(np.linspace(-1,区間長+1,w),np.linspace(帯幅+2,-1,hpx))
    xy=np.column_stack([u.ravel(),v.ravel()])
    gdist,gidx=近傍.query(np.column_stack([s,n]),k=1,workers=4)
    地物下=(np.abs(h-高さ[gidx])<.20) & (gdist<3.0)
    tree=cKDTree(np.column_stack([s[地物下],n[地物下]]))
    d,idx=tree.query(xy,k=3,workers=4);weight=1/np.maximum(d,.035)**2
    rgb=(col[地物下][idx]*weight[:,:,None]).sum(1)/weight.sum(1)[:,None]
    rgb=rgb.reshape(hpx,w,3)
    # 航空写真色は屋根があった場所の地盤点にも旧天幕の白を含みます。改築範囲は隣接する実測舗装の色へ戻します。
    strip=(v[:,0]>21.0)&(v[:,0]<22.2)
    plain=np.median(rgb[strip],axis=0)[None,:,:]
    margin=np.minimum.reduce([u-16.05,旧天幕の撤去端-u,v-24.0,39.5-v])
    blend=np.clip(margin/.52,0,1)[:,:,None]
    rgb=rgb*(1-blend)+plain*blend
    Image.fromarray(np.clip(rgb,0,255).astype('u1')).save(園内/'南東護岸の地表色.jpg',quality=93,subsampling=0)
    return u,v


def 床を作る(領域,原点地形,点,地盤木,標高):
    """
    機能：等間隔の標高面を園路と既存施設の外形で厳密に切り、描画と衝突の共用メッシュにします。
    引数は床領域・旧上段（Geometry）、測点（tuple）、地盤木（cKDTree）、標高（ndarray）。返り値は頂点と索引（tuple）です。
    """
    step=1.05
    X,Z=np.meshgrid(np.arange(-1,区間長+2,step),np.arange(-1,帯幅+3,step))
    q=世界(X,Z)
    a,b,c,d=q[:-1,:-1],q[:-1,1:],q[1:,1:],q[1:,:-1]
    cells=np.stack([a,b,c,d],axis=2).reshape(-1,4,2)
    boxes=shapely.polygons(cells)
    完全=shapely.covered_by(boxes,領域);辺=~完全 & shapely.intersects(boxes,領域)
    full=cells[完全]
    all_tris=[full[:,[0,1,2]],full[:,[0,2,3]]]
    部分=shapely.intersection(boxes[辺],領域,grid_size=.0001)
    for poly in shapely.get_parts(部分):
        if poly.geom_type!='Polygon' or poly.area<1e-9:continue
        subset=shapely.get_parts(shapely.constrained_delaunay_triangles(poly))
        if len(subset):all_tris.append(shapely.get_coordinates(subset).reshape(-1,4,2)[:,:3])
    raw=np.concatenate(all_tris)
    flat=raw[:,1]-raw[:,0];other=raw[:,2]-raw[:,0];det=flat[:,0]*other[:,1]-flat[:,1]*other[:,0]
    raw[det>0]=raw[det>0][:,[0,2,1]]
    pos,index=np.unique(np.round(raw.reshape(-1,2),4),return_inverse=True,axis=0)
    sn=np.column_stack([(pos-起点)@沿岸,(pos-起点)@陸向])
    dd,idx=地盤木.query(sn,k=7,workers=4);level=np.median(標高[idx],axis=1)
    # 低い海側遊歩道と高い上段の別メッシュに、法面を段差なく合わせます。
    g=np.clip((sn[:,1]-(10.52+sn[:,0]*.00215))/1.25,0,1)
    level=2.+(level-2.)*(g*g*(3-2*g))
    g=np.clip(shapely.distance(shapely.points(pos),原点地形)/1.00,0,1)
    level=5.42+(level-5.42)*(g*g*(3-2*g))
    # シートの出入口の地盤を測量高から滑らかに接続し、幕内の床の突き抜けを防ぎます。
    for center in (22.5,35.5):
        outside=np.maximum(np.abs(sn-[center,32.2])-[6.10,4.10],0)
        f=np.clip(np.linalg.norm(outside,axis=1)/1.25,0,1)
        level=5.555+(level-5.555)*f*f*(3.-2.*f)
    return np.column_stack([pos[:,0],level,pos[:,1]]).astype(形式), index.astype('<i4').reshape(-1,3)


def 表層を作る(点):
    """
    機能：既存造作の外にある白い天幕・緑地の樹冠・園内施設を表面標高と実測色から再構成します。
    引数は全測点の配列（tuple）です。返り値は表面の頂点・色・面（tuple）です。
    """
    s,n,h,c,col=点; step=.52
    su=np.arange(0,区間長+1,step);nu=np.arange(.5,帯幅+2,step)
    S,N=np.meshgrid(su,nu);qp=np.c_[S.ravel(),N.ravel()]
    tree=cKDTree(np.column_stack([s,n]));g=c==2;gt=cKDTree(np.c_[s[g],n[g]])
    di,j=tree.query(qp,k=7,workers=4);dg,ij=gt.query(qp,k=5,workers=4)
    ground=np.median(h[g][ij],axis=1).reshape(S.shape);top=np.quantile(h[j],.80,axis=1).reshape(S.shape)
    rgb=np.median(col[j],axis=1).reshape(*S.shape,3)
    wpos=世界(S,N);insideold=(wpos[:,:,0]<134.)&(wpos[:,:,1]>-109.4)
    mask=(top-ground>.95)&(top<25)&((~insideold)|(N>49.8))&(N>12)&(di[:,0].reshape(S.shape)<.9)
    mask&=~((S>16.05)&(S<旧天幕の撤去端)&(N>24.0)&(N<39.5))
    mask=binary_closing(mask,iterations=1)
    mask&=(N<帯幅+.012+S*.00215-.2)&(S<区間長-.1)
    tags,count=label(mask)
    vertices=[];colors=[];indices=[];offset=0
    for k in range(1,count+1):
        yy,xx=np.where(tags==k)
        if len(xx)<6:continue
        ylo,yhi=yy.min(),yy.max()+1;xlo,xhi=xx.min(),xx.max()+1
        active=tags[ylo:yhi,xlo:xhi]==k
        # 切れ目を越えて葉・別の建物間に灰色の薄膜を張らないよう、同じ群だけを面にします。
        grid=np.full(active.shape,-1,int)
        points=np.column_stack([wpos[yy,xx,0],top[yy,xx],wpos[yy,xx,1]])
        cols=rgb[yy,xx]
        grid[yy-ylo,xx-xlo]=np.arange(len(yy))
        if active.shape[0]<2 or active.shape[1]<2:continue
        a,b,c1,d=grid[:-1,:-1].ravel(),grid[:-1,1:].ravel(),grid[1:,1:].ravel(),grid[1:,:-1].ravel()
        tri=np.concatenate([np.column_stack([a,c1,b]),np.column_stack([a,d,c1])]);tri=tri[(tri>=0).all(1)]
        if not len(tri):continue
        wall=np.column_stack([tri[:,[0,1]],tri[:,[1,2]],tri[:,[2,0]]]).reshape(-1,2)
        _,first,counts=np.unique(np.sort(wall,axis=1),return_index=True,return_counts=True,axis=0)
        edge=wall[first[counts==1]]
        minimum=ground[yy,xx]
        # 葉の塊の下部は葉先まで。屋根には壁、樹冠には別に下部の細い幹を付けます。
        treeLike=np.median(cols[:,1]-cols[:,2])>13 and np.median(cols.mean(1))<151
        canopy=(np.max(np.ptp(points[:,[0,2]],axis=0))<11 and (np.median(cols.mean(1))>160 or treeLike))
        bottom=points.copy()
        if canopy:
            bottom[:,1]=np.maximum(minimum+.30,points[:,1]-(.65 if treeLike else .13))
        else:bottom[:,1]=minimum
        vertex=np.vstack([points,bottom]);cc=np.vstack([cols,cols*(.62 if canopy else .57)])
        opposite=len(points)
        sides=np.vstack([np.c_[edge[:,0],edge[:,1],edge[:,1]+opposite],np.c_[edge[:,0],edge[:,1]+opposite,edge[:,0]+opposite]])
        faces=np.vstack([tri,sides])
        if canopy:
            lo=points[:,[0,2]].min(0);hi=points[:,[0,2]].max(0)
            positions=[np.mean([lo,hi],axis=0)] if treeLike else [lo,hi,[lo[0],hi[1]],[hi[0],lo[1]]]
            for xy in positions:
                if not treeLike:xy=np.mean([np.asarray(xy)*.78,(lo+hi)*.11],axis=0)*2
                bx,bz=xy;foot=float(np.median(minimum));ceiling=float(np.percentile(bottom[:,1],45))
                size=.072 if treeLike else .037
                ring=np.array([(bx+size*math.cos(t),by,bz+size*math.sin(t)) for by in (foot,ceiling) for t in np.arange(5)*2*math.pi/5])
                i0=len(vertex);r=np.arange(5);r2=(r+1)%5
                trunk=np.vstack([np.c_[r,r+5,r2],np.c_[r2,r+5,r2+5]])+i0
                vertex=np.vstack([vertex,ring]);cc=np.vstack([cc,np.tile([93,80,66] if treeLike else [172,160,145],(len(ring),1))]);faces=np.vstack([faces,trunk])
        vertices.append(vertex);colors.append(cc);indices.append(faces+offset);offset+=len(vertex)
    return np.concatenate(vertices).astype(形式),np.clip(np.concatenate(colors),0,255).astype('u1'),np.concatenate(indices).astype('<i4')


def 実行(格納先, 元模型=None):
    """
    機能：図郭の照合から地形、夜間用色、歩行外周、旧日よけの撤去まで行います。
    引数はLASの格納先（Path）、編集前の園内模型（PathまたはNone）です。返り値はありません。
    """
    旧=json.loads((資料庫/'北西角.json').read_text(encoding='utf-8-sig'))
    全体,帯,角=外周資料(旧)
    spec=importlib.util.spec_from_file_location('切り抜き',資料庫/'園内地形と木段の境界.py');以前=importlib.util.module_from_spec(spec);spec.loader.exec_module(以前)
    旧模型=園内/'園内の測量模型.toyosugarden';層,末尾=層を読む(元模型 or 旧模型)
    native=以前.舗装の外周(Path.cwd());deck=以前.段の外周(Path.cwd())
    apron=shapely.union_all(shapely.polygons(np.array(旧['園内環境の復元']['上段舗装の取合い']['三角形'])))
    既存の床=shapely.union_all([角,陸地三角形(層),*map(Polygon,native),*map(Polygon,deck)],grid_size=.0001)
    追加床=shapely.difference(全体,既存の床,grid_size=.0001)
    点=地盤を読む(格納先);s,n,h,c,_=点;g=c==2
    地盤木=cKDTree(np.column_stack([s[g],n[g]]))
    実測画像(点,地盤木,h[g]);floor,inds=床を作る(追加床,apron,点,地盤木,h[g]);v,col,tri=表層を作る(点)
    with (園内/'南東護岸の実測.toyosushore').open('wb') as f:
        f.write(b'TYS1');f.write(struct.pack('<ii',len(floor),inds.size));f.write(floor.tobytes());f.write(inds.tobytes())
        f.write(struct.pack('<ii',len(v),tri.size));f.write(v.tobytes());f.write(col.tobytes());f.write(tri.tobytes())
    # ----------------------------------------
    整地=Polygon([世界(16.1,24.2),世界(旧天幕の撤去端,24.2),世界(旧天幕の撤去端,39.3),世界(16.1,39.3)])
    木桝=shapely.union_all([Polygon(t['植えます境界']).buffer(.10) for t in 旧['広場の植栽']])
    開口=apron.difference(木桝)
    環境=bytearray(b'TYG3'+struct.pack('<i',len(層)))
    for k,props in enumerate(層):
        rings=[np.array(帯.exterior.coords)[:-1]] if k==0 else ([np.array(整地.exterior.coords)[:-1]] if k in (1,2,7,8,9,10) else [])
        if k in (4,5):rings.extend(np.asarray(t.exterior.coords)[:-1] for t in shapely.get_parts(shapely.constrained_delaunay_triangles(apron)))
        if rings:
            props,counts=以前.層を切る(*props,rings,.0001)
            print(k,'整理した三角形',counts,flush=True)
        # 低い枝葉だけを対象にし、舗装を覆うものを除き、樹冠と植樹ます内の草木を残します。
        if k in (7,8):
            pos,colour,uv,faces=props
            low=pos[faces][:,:,1].max(1)<6.17
            centers=pos[faces][low].mean(1)
            keep=np.ones(len(faces),bool)
            keep[np.flatnonzero(low)[shapely.contains_xy(開口,centers[:,0],centers[:,2])]]=False
            props=(pos,colour,uv,faces[keep])
        環境+=struct.pack('<ii',len(props[0]),props[3].size)+b''.join(v.tobytes() for v in props)
    旧模型.write_bytes(環境+末尾)
    from 階段脇とテント前の園路 import 実行 as 園路を仕上げる
    園路を仕上げる(旧模型,園内/'南東護岸の実測.toyosushore')
    print('拡張陸地の合計',round(全体.area,1),'追加地表',len(floor),len(inds),'樹木と施設',len(v),len(tri),flush=True)


if __name__=='__main__':
    設定=argparse.ArgumentParser(description=__doc__)
    設定.add_argument('図郭の格納先',type=Path)
    設定.add_argument('--既存模型',type=Path)
    引数=設定.parse_args()
    実行(引数.図郭の格納先, 引数.既存模型)
