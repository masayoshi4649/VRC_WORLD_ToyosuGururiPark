"""東京都区部点群の高さと測量色から、園路の縁で続く低い植え込みの位置・幅・高さを取り出します。"""
from pathlib import Path
import argparse
import json

import numpy as np
from scipy.ndimage import binary_closing, label, find_objects
from scipy.spatial import cKDTree

from 北東護岸の実測 import 測点を読む, 断面, 立体園路


def 植込み(点):
    """
    地盤との差と葉の色を併用し、密に観測された低木群を刈り込みの長軸に沿って分けます。
    引数は沿岸距離、奥行、標高、分類、赤緑青を持つ測点（ndarray）。返り値は両端、半幅、高さの列（list）です。
    """
    距離, 奥 = 点[:, 0], 点[:, 1]
    岸から = 奥 - np.interp(距離, *断面.T)
    点 = 点[(距離 > 143) & (距離 < 1860) & (岸から > 8.8) & (岸から < 35.8)]
    地面 = 点[(点[:, 3] == 2) & (点[:, 2] > .85) & (点[:, 2] < 8)]
    葉 = 点[(点[:, 3] != 2) & (点[:, 5] > 点[:, 4] - 5) & (点[:, 5] > 点[:, 6] + 11) &
          (点[:, 5] < 134) & (点[:, 2] < 8)]
    _, 番 = cKDTree(地面[:, :2]).query(葉[:, :2], k=5, workers=4)
    高 = 葉[:, 2] - np.median(地面[番, 2], axis=1)
    距離, 奥 = 葉[:, 0], 葉[:, 1]
    採用 = (高 > .28) & (高 < 1.08)
    for a, d, b, e, 幅, _, _, 下口, 上口 in 立体園路['坂']:
        t = np.clip((距離-a)/(b-a), 0, 1)
        採用 &= ~((距離 > min(a,b)-5) & (距離 < max(a,b)+5) & (abs(奥-(d+t*(e-d))) < 幅/2+.85))
        for 端, 左, 右 in [(a, 下口, d+幅/2), (b, e-幅/2, 上口)]:
            採用 &= ~((abs(距離-端) < 5.1) & (奥 > 左-.65) & (奥 < 右+.65))
    for s, w, d, e, _, _ in 立体園路['横断階段']:
        採用 &= ~((abs(距離-s) < w/2+1.25) & (奥 > d-1.1) & (奥 < e+.9))
    for a,b,d,_,_ in 立体園路['橋下段席']:
        採用 &= ~((距離 > a-1) & (距離 < b+1) & (奥 < d+8.3))
    採用 &= (距離 < 249) | (距離 > 279)
    距離, 奥, 高 = 距離[採用], 奥[採用], 高[採用]

    # ----------------------------------------
    # 遠く離れた点を多年草の株に見立てないよう、実測のあるセルのみで輪郭を決めます。
    刻み = .64
    格子 = np.stack((距離, 奥),axis=1) / 刻み
    行,列 = np.floor(格子).astype(int).T
    形 = (行.max()+2,列.max()+2)
    数 = np.zeros(形,np.int32)
    np.add.at(数,(行,列),1)
    密 = 数 >= 3
    領域, _ = label(binary_closing(密,structure=np.ones((3,2),bool)))
    番号 = 領域[行,列]
    結果 = []
    for id,区画 in enumerate(find_objects(領域),1):
        x,y = np.where((領域[区画] == id) & 密[区画])
        if len(x)<4:
            continue
        平面 = (np.stack((x+区画[0].start,y+区画[1].start),axis=1)+.5)*刻み
        軸 = np.linalg.eigh(np.cov(平面.T))[1][:,-1]
        if 軸[0]<0:
            軸 = -軸
        横 = np.array([-軸[1],軸[0]])
        s,d = 平面@軸,平面@横
        束 = np.linspace(s.min()-.2,s.max()+.2,max(2,int(np.ceil(np.ptp(s)/4.8))+1))
        実点 = 番号==id
        投影 = 距離[実点]*軸[0]+奥[実点]*軸[1]
        for a,b in zip(束[:-1],束[1:]):
            内 = (s>=a)&(s<=b)
            if not 内.any():
                continue
            横芯 = np.median(d[内])
            幅 = min(1.65,max(.30,(np.quantile(d[内],.90)-np.quantile(d[内],.10))*.57+.25))
            葉高 = 高[実点][(投影>=a-.33)&(投影<=b+.33)]
            if not len(葉高):
                continue
            両端 = np.r_[軸*a+横*横芯,軸*b+横*横芯,幅,np.quantile(葉高,.73)]
            結果.append(np.around(両端,2).tolist())
    return 結果


if __name__ == '__main__':
    引数 = argparse.ArgumentParser(description=__doc__)
    引数.add_argument('図郭の格納先', type=Path)
    根 = 引数.parse_args().図郭の格納先
    結果 = 植込み(測点を読む(根))
    説明 = '東京都区部点群に基づく植え込み。沿岸・陸向き座標の始終、半幅、高さ（メートル）。'
    Path('Survey/護岸の低木.json').write_text('{"説明":"'+説明+'","低木":[\n'+
        ',\n'.join(json.dumps(列,separators=(',',':')) for 列 in 結果)+'\n]}\n',encoding='utf-8')
