"""東京デジタルツインの地表・樹冠の実測点を使い、旧造船所から豊洲公園の前景を生成します。"""
import struct
import zipfile

import numpy as np
from PIL import Image, ImageDraw
from scipy.ndimage import distance_transform_edt, gaussian_filter, maximum_filter, median_filter
from scipy.spatial import ConvexHull, cKDTree


西, 北, 辺 = 1140., 1670., 512
画像名 = 'ドック広場の地表測量色'


def 地表と樹冠を読む(作業先,点群先,取得):
    """
    機能：２分の１メートルごとに接地面の色と地物の上端を集めます。
    引数は取得先・展開先（Path）、取得処理（callable）。返り値は実測標高・地表色・樹木候補標高（ndarray の組）です。
    """
    長=辺*2
    接地=np.full((長,長),-100.,'f4')
    色=np.zeros((長,長,3),'u1')
    樹冠=np.zeros_like(接地)
    for 図郭 in [f'09LD29{r}{c}' for r in (6,7,8) for c in (0,1)]:
        las=点群先/(図郭+'.las')
        if not las.exists():
            配布物=取得('https://gic-tokyo.s3.ap-northeast-1.amazonaws.com/2024/dig/lp/'+図郭+'.zip',作業先)
            with zipfile.ZipFile(配布物) as z:
                las.write_bytes(z.read(next(n for n in z.namelist() if n.lower().endswith('.las'))))
        with las.open('rb') as f:
            見出し=f.read(375)
        先頭=struct.unpack_from('<I',見出し,96)[0]
        幅=struct.unpack_from('<H',見出し,105)[0]
        数=struct.unpack_from('<I',見出し,107)[0]
        原点=np.array(struct.unpack_from('<3d',見出し,155))+[5171.381,39684.567,0]
        目盛=np.array(struct.unpack_from('<3d',見出し,131))
        if 見出し[104]!=3:
            raise ValueError('園内の色つき測量の形式が異なります。'+図郭)
        生=np.memmap(las,mode='r',dtype='u1')
        xyz=np.ndarray((数,3),'<i4',生,先頭,(幅,4))
        rgb=np.ndarray((数,3),'<u2',生,先頭+28,(幅,2))
        分類=np.ndarray((数,), 'u1',生,先頭+15,(幅,))
        for a in range(0,数,300000):
            列=slice(a,a+300000)
            点=xyz[列]*目盛+原点
            x=np.floor(2*(点[:,0]-西)).astype(int)
            y=np.floor(2*(北-点[:,1])).astype(int)
            枠=(x>=0)&(x<長)&(y>=0)&(y<長)&(点[:,2]>.9)&(点[:,2]<24)
            x,y,h=x[枠],y[枠],点[枠,2].astype('f4')
            色値=(rgb[列][枠]//256).astype('u1')
            類=分類[列][枠]&31
            地=(類==2)&(h>1.6)&(h<9.5)
            xx,yy,hh=x[地],y[地],h[地]
            np.maximum.at(接地,(yy,xx),hh)
            上=hh>=接地[yy,xx]-.12
            色[yy[上],xx[上]]=色値[地][上]
            r,g,b=色値.T.astype('f4')
            葉=(類!=2)&(g>=r*.92)&(g>b*1.15)&(g>30)&(h>2.5)
            np.maximum.at(樹冠,(y[葉],x[葉]),h[葉])
    return 接地,色,樹冠


def 樹木を組む(物,高,実測,距離,対象):
    """
    機能：葉色の測量点の局所ピークを樹頂とし、実測樹高・半径・向きの広葉樹をまとめます。
    引数は出力模型と地面・樹冠の標高、地面までの距離、対象範囲（ndarray）。返り値は樹頂の位置（ndarray）です。
    """
    植物=(実測-高>3.)&(実測-高<15.2)&(距離<22)&対象
    密集=gaussian_filter(植物.astype('f4'),2.4)
    樹高=gaussian_filter(np.where(植物,実測-高,0),2.4)/np.maximum(.01,密集)
    山=np.where(密集>.37,樹高,0)
    極大=(山==maximum_filter(山,17))&(山>3.6)
    yy,xx=np.where(極大)
    順=np.argsort(-山[yy,xx],kind='stable')
    株=[]
    for i in 順:
        y,x=yy[i],xx[i]
        if any((y-j)**2+(x-k)**2 < (min(13,6+山[y,x]*.42))**2 for j,k in 株):
            continue
        株.append((y,x))
    for y,x in 株:
        rng=np.random.default_rng(y*辺*2+x)
        H=山[y,x]+.35
        X,Z,Y=西+(x+.5)/2,北-(y+.5)/2,高[y,x]
        半径=min(H*.48,5.)
        幹='公園の実測樹木・幹と枝'
        物.桁(幹,(X,Y,Z),(X+.11,Y+H*.70,Z-.08),H*.038,H*.042,(67,65,55))
        距=np.arange(1,14)
        幹高=min(3.0,H*.35)
        角度=rng.uniform(0,2*np.pi)
        色基=rng.uniform(.78,1.21)
        for 番 in range(6):
            角=角度+番*2*np.pi/5
            if 番==5:
                dx,dz,th=0.,0.,1.
                半=半径*.70
            else:
                iy=np.clip(np.rint(y-距*np.sin(角)).astype(int),0,山.shape[0]-1)
                ix=np.clip(np.rint(x+距*np.cos(角)).astype(int),0,山.shape[1]-1)
                葉量=np.flatnonzero((密集[iy,ix]>.21)&(樹高[iy,ix]>H*.49))
                半=min(半径,max(.8,(葉量[-1]+1)*.5 if len(葉量) else 1.))*.62
                dx,dz,th=np.cos(角)*半*.83,np.sin(角)*半*.83,rng.uniform(.76,.91)
                物.桁(幹,(X,Y+幹高-.38,Z),(X+dx,Y+H*.64,Z+dz),H*.019,H*.017,(67,66,56))
            中=np.array([X+dx,Y+(幹高+H*th)*.5,Z+dz])
            縦=(H*th-幹高)*.52
            点=[中+[0,縦,0],中+[0,-縦,0]]
            for 段,広 in ((-.55,.81),(.12,1.),(.70,.64)):
                for t in np.arange(7)*2*np.pi/7+角+rng.uniform(-.27,.27):
                    q=広*rng.uniform(.88,1.09)
                    点.append(中+[半*q*np.cos(t),縦*段,半*q*np.sin(t)])
            点=np.array(点)
            形=ConvexHull(点)
            # 葉表の向き・梢の高さごとに夜の照り返しを変える。
            for 濃さ in range(4):
                光=形.equations[:,:3]@np.array([-.31,.64,-.34])
                群=形.simplices[np.clip(((光+.6)*3).astype(int),0,3)==濃さ]
                色=np.array([31,45,31])*色基+(濃さ*np.array([3.3,4.1,2.6]))
                物.登録('東京湾岸の広葉樹・実測樹冠',点[群],tuple(色.astype(int)),8)
    return np.asarray(株)


def 低木を組む(物,高,実測,距離,対象):
    """
    機能：地面から0.4～2.3メートルの葉色の反射を束ねて、実際の植込みの外周に合わせます。
    引数は出力模型・地盤標高・測量された葉の高さ・地盤までの距離・対象範囲です。各測量値はndarray型です。
    返り値はありません。
    """
    差=実測-高
    台=(差>.4)&(差<2.35)&(距離<9)&対象
    密度=gaussian_filter(台.astype('f4'),1.8)
    茂み=gaussian_filter(np.where(台,差,0),1.8)/np.maximum(.01,密度)
    格=(密度[1::3,1::3]>.30)
    yy,xx=np.where(格)
    if not len(xx):
        return
    色=(41,56,38)
    格頂=maximum_filter(密度,3)> .22
    def 点列(dy,dx):
        """
        機能：隣接する植込みが共用する角の測量標高を得ます。
        引数は行列方向のずれ（int）。返り値は上面と地面の頂点（ndarrayの組）です。
        """
        y=np.minimum(yy*3+dy,高.shape[0]-1)
        x=np.minimum(xx*3+dx,高.shape[1]-1)
        接地=np.column_stack((西+(x+.5)/2,高[y,x],北-(y+.5)/2))
        上=接地.copy()
        上[:,1]+=np.where(格頂[y,x],np.maximum(.26,茂み[y,x]),.22)
        return 上,接地
    端=[点列(dy,dx) for dy,dx in [(0,0),(0,3),(3,3),(3,0)]]
    A,B,C,D=[k[0] for k in 端]
    名='豊洲公園の実測植込み・道路沿いの低木'
    物.登録(名,np.concatenate((np.stack((A,B,C),1),np.stack((A,C,D),1))),色,8)
    余=np.pad(格,1)
    for i,(dy,dx) in enumerate([(-1,0),(0,1),(1,0),(0,-1)]):
        外=~余[yy+dy+1,xx+dx+1]
        P,R=端[i]
        Q,S=端[(i+1)%4]
        物.登録(名,np.concatenate((np.stack((P[外],Q[外],S[外]),1),
                              np.stack((P[外],S[外],R[外]),1))),(34,52,35),8)


def 広場を作る(物,作業先,点群先,出力,取得):
    """
    機能：水域・建物を埋めずに実測地盤を張り、岸壁の立面・並木・岸沿いの灯具を配置します。
    引数は模型・原典キャッシュ・LAS展開先・資産出力先（Path）・取得関数（callable）。返り値はありません。
    """
    接地,色,葉=地表と樹冠を読む(作業先,点群先,取得)
    距離,隣=distance_transform_edt(接地<0,return_indices=True)
    高=median_filter(接地[tuple(隣)],3)
    色=色[tuple(隣)]
    行,列=np.indices(高.shape,dtype='f4')
    X,Z=西+(列+.5)/2,北-(行+.5)/2
    # 既設の公園地形とは北端の横断線で突き合わせる。
    基=(X-1453.364)*.769+(Z-1169.76)*.638
    対象=(基>-.18)&(X<1590)&(Z<1652)
    株=樹木を組む(物,高,葉,距離,対象)
    低木を組む(物,高,葉,距離,対象)
    # 岸沿いの遊歩道と広場内の実測園路に沿う灯。器具の間隔は映像に合わせる。
    線=[[(1468,1181),(1424,1237),(1383,1287),(1343,1334),(1335,1367)],
        [(1331,1407),(1337,1433)],[(1326,1467),(1321,1507),(1314,1572),(1306,1638)],
        [(1363,1324),(1385,1301),(1417,1267),(1450,1232)],
        [(1360,1406),(1390,1423),(1414,1437)],[(1350,1425),(1378,1444),(1394,1455)]]
    灯座=[]
    for 折 in 線:
        線形=np.array(折,dtype=float)
        道程=np.r_[0,np.cumsum(np.linalg.norm(np.diff(線形,axis=0),axis=1))]
        for a in np.arange(2,道程[-1],16.8):
            x,z=[np.interp(a,道程,線形[:,k]) for k in (0,1)]
            j,k=int((北-z)*2),int((x-西)*2)
            if 距離[j,k]>5 or not 対象[j,k]:
                continue
            h=高[j,k]
            灯座.append((x,z))
            名='ドック広場の園灯・笠と支柱'
            物.桁(名,(x,h,z),(x,h+3.05,z),.10,.11,(75,76,68))
            角=np.arange(8)*np.pi/4
            for 底,頂,r,s,肌,種 in [(2.86,3.07,.10,.34,(227,201,147),2),(3.07,3.12,.38,.38,(75,77,66),0),(3.12,3.22,.38,.07,(73,76,66),0)]:
                下=np.stack((x+r*np.cos(角),np.repeat(h+底,8),z+r*np.sin(角)),axis=-1)
                上=np.stack((x+s*np.cos(角),np.repeat(h+頂,8),z+s*np.sin(角)),axis=-1)
                for i in range(8):
                    n=(i+1)%8
                    物.登録(名,[下[[i,n]].tolist()+[上[n].tolist()],[下[i],上[n],上[i]]],肌,種)
    色=色.astype('f4')
    夜=8.+色*np.array([.36,.36,.365])
    if 灯座:
        灯距,_=cKDTree(灯座).query(np.stack((X,Z),axis=-1))
        光=np.exp(-(灯距/5.8)**2)
        夜+=光[:,:,None]*(15.+色*.28)*np.array([1.,.89,.64])
    Image.fromarray(np.clip(夜,0,255).astype('u1')).save(出力/(画像名+'.jpg'),quality=91,subsampling=0)
    # ２ｍ格子の中心ごとに面の有無を決め、同じ格子で既存地形の表示範囲を切る。
    地=(距離[2::4,2::4]<3.3)&対象[2::4,2::4]
    岸線=[
        [(1453.36,1169.76),(1466.5,1180.5),(1333.3,1342.),(1330.65,1370.2)],
        [(1327.4,1403.2),(1325.6,1420.1)],
        [(1319.6,1479.5),(1301.95,1650.5)]]
    格子X,格子Z=X[2::4,2::4],Z[2::4,2::4]
    for 折 in 岸線:
        軸=np.asarray(折)
        端=np.interp(格子Z,軸[:,1],軸[:,0])
        地&=~((格子Z>=軸[0,1])&(格子Z<=軸[-1,1])&(格子X<端+1.10))
    y,x=np.where(地)
    寸=辺//2
    j,k=np.indices((寸+1,寸+1))
    頂高=高[np.minimum(j*4,辺*2-1),np.minimum(k*4,辺*2-1)]
    頂点=np.stack((西+k*2,頂高+.036,北-j*2),axis=-1)
    A,B,C,D=頂点[y,x],頂点[y,x+1],頂点[y+1,x+1],頂点[y+1,x]
    三角=np.concatenate((np.stack((A,B,C),1),np.stack((A,C,D),1)))
    uv=np.stack(((三角[:,:,0]-西)/辺,(北-三角[:,:,2])/辺),axis=-1)
    物.登録('ドックと豊洲公園の実測された園路と植栽地',三角,種=6,写真=画像名,UV=uv)
    マスク=Image.fromarray(地.astype('uint8')*255).resize((辺,辺),Image.Resampling.NEAREST)
    # 海側が実際の水際だけを選び、岸壁の上端から海面下までつなぐ。
    余白=np.pad(地,1)
    for 隣地,P,Q,dy,dx in [(余白[:-2,1:-1],A,B,-1,0),(余白[1:-1,2:],B,C,0,1),
                              (余白[2:,1:-1],C,D,1,0),(余白[1:-1,:-2],D,A,0,-1)]:
        空=(~隣地[y,x])&(距離[np.clip((y+dy)*4+2,0,辺*2-1),np.clip((x+dx)*4+2,0,辺*2-1)]>=3.3)
        海側=((X[y*4+2,x*4+2]<1353)|(Z[y*4+2,x*4+2]<1330))&(高[y*4+2,x*4+2]<4.3)
        採=空&海側
        p,q=P[採],Q[採]
        r,s=p.copy(),q.copy()
        r[:,1]=-.55
        s[:,1]=-.55
        for i in range(3):
            選=(x[採]+2*y[採])%3==i
            色壁=tuple(np.array([72,74,71])+i*3)
            物.登録('旧造船所と豊洲公園の護岸立面',np.concatenate((np.stack((p[選],q[選],s[選]),1),np.stack((p[選],s[選],r[選]),1))),色壁)
    # 東京湾側から透けないよう、外周そのものを実測の折れ線と海面下までの垂直面で閉じる。
    for A岸,B岸 in [(a,b) for 折 in 岸線 for a,b in zip(折,折[1:])]:
        l=np.asarray(A岸)
        d=np.asarray(B岸)-l
        向き=d/np.linalg.norm(d)
        内=np.array([向き[1],-向き[0]])
        節=np.linspace(0,np.linalg.norm(d),1+int(np.ceil(np.linalg.norm(d)/3.75)))
        for a,b in zip(節,節[1:]):
            p=l+向き*a
            q=l+向き*b
            # 同じ標高配列で隣接した区間の端を評価し、斜めから見ても目地が貫通しないようにする。
            二点=np.array([p,q])
            j,k=np.rint(2*(北-二点[:,1])).astype(int),np.rint(2*(二点[:,0]-西)).astype(int)
            骨=高[j,k].astype(float)
            外頂=np.column_stack((二点[:,0],骨+.049,二点[:,1]))
            陸座=二点+5.2*内
            j,k=np.rint(2*(北-陸座[:,1])).astype(int),np.rint(2*(陸座[:,0]-西)).astype(int)
            陸頂=np.column_stack((陸座[:,0],高[j,k]+.055,陸座[:,1]))
            # 下の格子と交互に表示されないようわずかに持ち上げ、同じ地表測量画像を使う。
            継=np.array([[外頂[0],外頂[1],陸頂[1]],[外頂[0],陸頂[1],陸頂[0]]])
            uv継=np.stack(((継[:,:,0]-西)/辺,(北-継[:,:,2])/辺),axis=-1)
            物.登録('ドックと豊洲公園の実測された園路と植栽地',継,種=6,写真=画像名,UV=uv継)
            ImageDraw.Draw(マスク).polygon([(float(x-西),float(北-z)) for x,z in [p,q,陸座[1],陸座[0]]],fill=255)
            底=外頂.copy()
            底[:,1]=-1.4
            物.登録('直線護岸・水下まで連続する石張り',[[外頂[0],外頂[1],底[1]],[外頂[0],底[1],底[0]]],(107,111,107),7)
            px,pz=(p+q)*.5+内*2.2
            h=高[int(2*(北-pz)),int(2*(px-西))]
            物.桁('豊洲公園の笠石・護岸の継目',(p[0],骨[0]+.049,p[1]),(q[0],骨[1]+.049,q[1]),.60,.13,(136,138,129))
            # 旧ドックに面する縦格子の柵。格子には通行に必要な地表幅を残す。
            for t in (.04,.5):
                x,z=p+(q-p)*t+内*.34
                物.桁('豊洲公園の水際の手すり',(x,h+.10,z),(x,h+1.10,z),.066,.066,(109,117,113))
            for t in (.45,.77,1.10):
                x,z=p+内*.34
                xx,zz=q+内*.34
                物.桁('豊洲公園の水際の手すり',(x,h+t,z),(xx,h+t,zz),.056,.064,(121,130,125))
    # 原典の広域地形には海側へ数十センチ出た垂直面がある。水面上で実測壁と重ならない余幅を取る。
    for 折 in 岸線:
        ImageDraw.Draw(マスク).line([(x-西,北-z) for x,z in 折],fill=255,width=7)
    マスク.save(出力.parent/'ドック広場の地盤範囲.png')
    print('ドック広場の実測地盤面',len(三角),'樹冠',len(株),'園灯',len(灯座))
