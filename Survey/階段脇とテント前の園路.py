"""二室の前庭を地盤高に合わせ、南翼では制限範囲内で上下を結ぶ折返し園路を組みます。"""
from pathlib import Path
import argparse
import json
import struct

import numpy as np
import shapely
from shapely.geometry import Polygon
from 南東護岸の実測 import 世界, 層を読む, 園内, 資料庫
from 園内地形と木段の境界 import 層を切る, 舗装の外周

翼起点 = np.array([7.5, -37.5])
翼沿岸 = np.array([.635, -.773])
翼陸向 = np.array([.773, .635])
前庭範囲 = (12.5, 49., 18.35, 38.8)
坂範囲 = (8.70, 27., -.63, 8.10)


def 翼位置(s, n, h):
    """
    機能：南翼の実測基線から三次元位置を作ります。
    引数は沿岸距離、陸向き距離、標高（float）です。返り値は世界の位置（ndarray）です。
    """
    x,z = 翼起点 + s * 翼沿岸 + n * 翼陸向
    return np.array([x,h,z])


def 四隅(範囲):
    """
    機能：矩形の隣り合う四隅を並べます。
    引数は距離と奥行の下限・上限（tuple）です。返り値は平面の四隅（list）です。
    """
    a,b,c,d=範囲
    return [(a,c),(b,c),(b,d),(a,d)]


def 外周で除く(属性, 外周):
    """
    機能：複数の凸領域を材質の三次元三角形から引きます。
    引数は模型の頂点属性（tuple）、除去範囲（list）です。返り値は新たな頂点属性（tuple）です。
    """
    return 層を切る(*属性, 外周, 0.)[0]


def 坂の高さ(s):
    """
    機能：両端を水平にした折返しの下り側・上り側の床高を計算します。
    引数は翼の長手座標（float）。返り値は二本の通路の標高（tuple）です。
    """
    length=7.95
    t=np.clip(s-10.95,0.,length)
    blend=.44
    d=t*t/(2*blend) if t<blend else length-blend-(length-t)**2/(2*blend) if t>length-blend else t-blend*.5
    rise=1.71*d/(length-blend)
    return 2.+rise,5.42-rise


def 模型を追加(属性, 面一覧):
    """
    機能：新設の石・手すりを、同じ材質の測量模型に結合します。
    引数は元の頂点属性（tuple）と材質付き四角形（list）。返り値は統合した属性（tuple）です。
    """
    p,c,uv,t=属性
    if not 面一覧:return 属性
    vertices=[]; colors=[]; coords=[]; faces=[]
    for pts,tint,normal,mapping in 面一覧:
        j=len(vertices)
        vertices.extend(pts);colors.extend([tint]*4);coords.extend(mapping)
        for i,k in ((1,2),(2,3)):
            cross=np.cross(pts[i]-pts[0],pts[k]-pts[0])
            if np.dot(cross,cross)<1e-13:continue
            faces.append([j,j+i,j+k] if np.dot(cross,normal)>0 else [j,j+k,j+i])
    return (np.vstack([p,vertices]).astype('<f4'),np.vstack([c,colors]).astype('u1'),
            np.vstack([uv,coords]).astype('<f4'),np.vstack([t,np.asarray(faces)+len(p)]).astype('<i4'))


def 坂を作る():
    """
    機能：南翼に歩行範囲内で上下を結ぶ折返し坂、踊り場と石壁、上下部が開く手すりを作ります。
    引数はありません。返り値は石面、鋼管面、手すりの軸と半径（tuple）です。
    """
    stone=[];steel=[];axes=[]
    up=np.array([0.,1.,0.]);inward=np.r_[翼陸向[0],0.,翼陸向[1]]
    srows=np.unique(np.r_[np.arange(8.7,27.,.45),8.7,10.95,11.39,18.46,18.9,21.45,27])
    depths=[-.63,.32,.32,3.37,3.37,3.55,7.73,7.73,8.10]
    normals=[up,-inward,up,-inward,up,up,-inward,up]
    # ----------------------------------------
    for sa,sb in zip(srows,srows[1:]):
        rows=[]
        for s in (sa,sb):
            low,high=坂の高さ(s);current=[2.,2.,low,low,high,high,high,5.42,5.42]
            # 通行端の先は測量で復元した旧長スロープの断面へつなぐ。
            t=np.clip((s-21.45)/5.55,0,1)
            f=max(0,s-13.7);a=-.20+.044*f;b=a+3.03;h=2.063+.047*f
            old=np.interp(depths,[-.63,-.28,a,b,7.7,7.701,8.10],[2.,2.08,h,h+.019,4.34,5.419,5.419])
            # 陸側の擁壁には実厚を持たせず上端と下端を同じ位置でつなぐ。
            old[6]=4.34;old[7]=5.419
            rows.append([翼位置(s,n,(1-t)*y+t*o) for n,y,o in zip(depths,current,old)])
        for j,normal in enumerate(normals):
            pts=[rows[0][j],rows[1][j],rows[1][j+1],rows[0][j+1]]
            wall=j in (1,3,6)
            tex=[(s/1.48,(p[1] if wall else n)/1.48) for s,n,p in zip((sa,sb,sb,sa),
                 (depths[j],depths[j],depths[j+1],depths[j+1]),pts)]
            stone.append((pts,[135,137,131,255] if wall else [169,170,163,255],normal,tex))
    # 既存芝との取り合い。入口の横から擁壁・高い路面の下に入れないよう小口を閉じる。
    for j in (2,4,5):
        n,m=depths[j:j+2]
        h=2. if j==2 else 5.42
        old=lambda d:2.095+3.12*(.76*np.clip((d+.28)/7.98,0,1)+.24*np.clip((d+.28)/7.98,0,1)**2)
        a,b=翼位置(8.70,n,h),翼位置(8.70,m,h)
        c,d=翼位置(8.70,m,old(m)),翼位置(8.70,n,old(n))
        for sign in (-1,1):
            stone.append(([a,b,c,d],[136,138,132,255],sign*np.r_[翼沿岸[0],0.,翼沿岸[1]],[(0,0),(m-n,0),(m-n,1),(0,1)]))
    # ----------------------------------------
    def 部材(p,q,r,draw=True):
        """
        機能：鋼管の描画と接触に同一の中心線を使います。
        引数は両端（ndarray）、半径（float）、新規描画の要否（bool）。返り値はありません（None）。
        """
        axes.append([*p,*q,r])
        if not draw:return
        direction=(q-p)/np.linalg.norm(q-p)
        orth=np.cross(direction,up if abs(direction[1])<.9 else [1.,0.,0.]);orth/=np.linalg.norm(orth)
        other=np.cross(direction,orth)
        ring=np.array([orth*np.cos(i*np.pi/4)+other*np.sin(i*np.pi/4) for i in range(8)])
        for j,u in enumerate(ring):
            v=ring[(j+1)%8]
            steel.append(([p+r*u,q+r*u,q+r*v,p+r*v],[111,118,115,255],u+v,[(0,0),(1,0),(1,1),(0,1)]))
    # 下端・上端は有効2.3m。中仕切りは折返し踊り場より前に終わる。
    for depth,start,end,lane in ((.38,11.25,21.35,0),(7.77,11.25,21.35,2),(3.34,8.73,18.74,0),(3.58,8.73,18.74,1)):
        ss=np.unique(np.r_[np.linspace(start,end,int(np.ceil((end-start)/1.62))+1),
                           [v for v in (10.95,11.39,18.46,18.9) if start<v<end]])
        base=[坂の高さ(s)[lane] if lane<2 else 5.42 for s in ss]
        for s,y in zip(ss,base):部材(翼位置(s,depth,y),翼位置(s,depth,y+.94),.030)
        for offset in (.56,.94):
            for i in range(len(ss)-1):
                部材(翼位置(ss[i],depth,base[i]+offset),翼位置(ss[i+1],depth,base[i+1]+offset),.028)
    for n0,n1 in ((.38,3.54),(3.54,7.70)):
        for offset in (.56,.94):部材(翼位置(21.35,n0,3.71+offset),翼位置(21.35,n1,3.71+offset),.028)
        部材(翼位置(21.35,n0,3.71),翼位置(21.35,n0,4.65),.030)
    # ----------------------------------------
    # 両翼既設階段の描画に使った踊り場・勾配・二段手すりの実寸。
    for origin,u,v,n0,n1,stairs in ((翼起点,翼沿岸,翼陸向,-.28,7.7,[(4.63,7.05,0.)]),
          (np.array([12.8,19.7]),np.array([.77,.638]),np.array([.638,-.77]),.63,8.14,[(5.10,8.20,.90),(34.75,37.14,0.)])):
        n0+=.04;n1-=.08;run=(n1-n0-.85)/20;mid=n0+11*run
        pos=[n0-.29,n0,mid,mid+.85,n1,n1+.29];height=[2.135,2.135,2.035+11*.169,2.035+11*.169,5.415,5.415]
        for left,right,shear in stairs:
            for side in (left+.105,right-.105):
                def 位置(n,y):
                    """
                    機能：一般階段の斜交を含む部材位置を解決します。
                    引数は奥行と標高（float）です。返り値は三次元世界位置（ndarray）です。
                    """
                    x,z=origin+(side+shear*(n-n0))*u+n*v
                    return np.array([x,y,z])
                for dy in (.66,.89):
                    for i in range(5):部材(位置(pos[i],height[i]+dy),位置(pos[i+1],height[i+1]+dy),.031,False)
                for n in np.linspace(n0,n1,6):
                    h=np.interp(n,pos,height)-.03
                    部材(位置(n,h),位置(n,h+.865),.026,False)
                    部材(位置(n,h+.81),位置(n,h+.89),.035,False)
    return stone,steel,np.round(axes,6).tolist()


def 前庭を作る(古い面,範囲,翼,地盤,面):
    """
    機能：広場の既存舗装を切り込み、出入口へ上がる一続きの石舗装へ置換します。
    引数は既存舗装（ndarray）、前庭（Polygon）、翼の四隅・地盤・索引（ndarray）。返り値は旧舗装の残りと前庭頂点・索引（tuple）です。
    """
    oldpolys=shapely.polygons(古い面)
    native=shapely.union_all(oldpolys)
    replacement=範囲.union(Polygon(翼))
    rest=[]
    for elem in oldpolys:
        difference=elem.difference(replacement)
        for p in shapely.get_parts(shapely.constrained_delaunay_triangles(difference)):
            rest.append(np.round(p.exterior.coords,6).tolist()[:3])
    a,b,c,d=前庭範囲
    s=np.unique(np.r_[np.arange(a,b,.65),b,16.40,28.60,29.40,41.60])
    n=np.unique(np.r_[np.arange(c,d,.45),d,28.10,36.30])
    S,N=np.meshgrid(s,n);xy=世界(S.ravel(),N.ravel());flat=np.column_stack([S.ravel(),N.ravel()])
    distance=np.minimum.reduce([flat[:,0]-a,b-flat[:,0],flat[:,1]-c,d-flat[:,1]])
    seam=np.clip(distance/1.4,0,1);seam=seam*seam*(3-2*seam)
    ground=np.full(len(xy),5.42)
    original=地盤[面];outline=shapely.polygons(original[:,:,[0,2]])
    tree=shapely.STRtree(outline)
    for j in np.flatnonzero(seam<1):
        q=xy[j]
        if native.covers(shapely.Point(q)):continue
        for k in tree.query(shapely.Point(q),predicate='intersects'):
            A,B,C=original[k];mat=(np.stack([B-A,C-A])[:,[0,2]]).T
            if abs(np.linalg.det(mat))<1e-9:continue
            i,l=np.linalg.solve(mat,q-A[[0,2]])
            ground[j]=A[1]+(B[1]-A[1])*i+(C[1]-A[1])*l
            break
    delta=np.min([np.linalg.norm(np.maximum(np.abs(flat-[v,32.2])-[6.10,4.10],0),axis=1) for v in (22.5,35.5)],axis=0)
    f=np.clip(delta/2.,0,1);top=5.42+.157*(1-f*f*(3-2*f))
    verts=np.column_stack([xy[:,0],top*seam+ground*(1-seam),xy[:,1]])
    grid=np.arange(len(xy)).reshape(S.shape)
    a,b,c,d=grid[:-1,:-1].ravel(),grid[:-1,1:].ravel(),grid[1:,1:].ravel(),grid[1:,:-1].ravel()
    faces=np.vstack([np.c_[a,c,b],np.c_[a,d,c]])
    data=(verts.astype('<f4'),np.zeros((len(verts),4),'u1'),np.zeros((len(verts),2),'<f4'),faces.astype('<i4'))
    verts,_,_,faces=外周で除く(data,[翼])
    return rest,np.round(verts.astype(float),6).tolist(),faces.tolist()


def 実行(庭模型,岸模型):
    """
    機能：既存の測量模型を部分置換し、広場と手すりを場面の生成に渡します。
    引数は変更前の庭・護岸データ（Path）。返り値はありません（None）。
    """
    wing=np.array([翼位置(s,n,0)[[0,2]] for s,n in 四隅(坂範囲)])
    court=np.array([世界(s,n) for s,n in 四隅(前庭範囲)])
    native=json.loads((資料庫/'北西角.json').read_text(encoding='utf-8-sig'))['園内環境の復元']['上段舗装の取合い']['三角形']
    with 岸模型.open('rb') as f:
        if f.read(4)!=b'TYS1':raise ValueError('護岸の形式が異なります。')
        nv,ni=struct.unpack('<ii',f.read(8));pos=np.frombuffer(f.read(nv*12),'<f4').reshape(-1,3)
        faces=np.frombuffer(f.read(ni*4),'<i4').reshape(-1,3);tail=f.read()
    old,verts,tris=前庭を作る(native,Polygon(court),wing,pos,faces)
    props=(pos,np.zeros((nv,4),'u1'),np.zeros((nv,2),'<f4'),faces)
    pos,_,_,faces=外周で除く(props,[court,wing])
    layers,lights=層を読む(庭模型)
    stone,steel,axes=坂を作る()
    data=bytearray(b'TYG3'+struct.pack('<i',len(layers)))
    for k,props in enumerate(layers):
        if k in (2,4,6):props=外周で除く(props,[wing])
        if k==2:props=模型を追加(props,steel)
        if k==6:
            # 低い入口で護岸のインターロッキングと同一平面を二重に描かないよう、既存の正確な折点を使う。
            empty=tuple(a[:0] for a in props)
            added=外周で除く(模型を追加(empty,stone),[舗装の外周(Path.cwd())[2]])
            props=tuple(np.concatenate([a,b+len(props[0]) if i==3 else b]) for i,(a,b) in enumerate(zip(props,added)))
        data+=struct.pack('<ii',len(props[0]),props[3].size)+b''.join(v.tobytes() for v in props)
    # ----------------------------------------
    info={'既存広場の舗装三角形':old,'テント前の頂点':verts,'テント前の面':tris,'手すりの部材':axes}
    (資料庫/'階段脇とテント前の園路.json').write_text(json.dumps(info,ensure_ascii=False,separators=(',',':')),encoding='utf-8')
    (園内/'園内の測量模型.toyosugarden').write_bytes(data+lights)
    (園内/'南東護岸の実測.toyosushore').write_bytes(b'TYS1'+struct.pack('<ii',len(pos),faces.size)+pos.tobytes()+faces.tobytes()+tail)
    print('広場の頂点',len(verts),'三角形',len(tris),'手すり軸',len(axes),'坂の石面',len(stone),flush=True)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('庭模型',type=Path);parser.add_argument('岸模型',type=Path)
    args=parser.parse_args();実行(args.庭模型,args.岸模型)
