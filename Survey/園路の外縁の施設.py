"""富士見橋側、市場前と豊洲公園側で旧遠景が欠いていた施設の背面・側面を原典の写真付きで復元します。"""
import argparse
import json
from pathlib import Path

import numpy as np
from scipy.spatial import cKDTree

from 北東護岸の実測 import 測点を読む
from 豊洲大橋東の沿岸建物 import 写真を詰める, 接地, 接地補正
from 豊洲の建築景観 import 出力, 建物を読む, 旧街区面を置換, 模型


def 作る(作業先, 測点先):
    """
    機能：歩行域に触れる旧窓壁の地物を、各棟の撮影面と測量形状に置き換えます。
    引数は図郭キャッシュ（Path）と東京都の護岸測点の配列またはLASフォルダー（Path）。
    返り値は再現した地物数と取り除いた旧面数の組（tuple）です。
    """
    設定 = json.loads(Path(__file__).with_suffix('.json').read_text('utf-8'))
    一覧 = {識別: {'配信元': 図郭, '区分': '園路の外縁'} for 図郭, 地物群 in 設定['図郭'].items() for 識別 in 地物群}
    原画 = {}

    def 原寸(画像, 使用域, 名, 辺長):
        """
        機能：原典の画素数のまま必要な図郭写真を保持します。
        引数は図郭画像（Image）、使用域（list）、図郭の名前（str）、読込元の標準出力辺長（int）。
        返り値はありません。
        """
        原画[名] = 画像.convert('RGB')

    群 = 建物を読む(作業先, 一覧, True, 原寸)
    全形 = {名: np.concatenate([面 for 面, _, _ in 部品]) for 名, 部品 in 群.items()}
    写真名 = '園路の外縁に残る施設の実写'
    面群, _ = 写真を詰める(群, 原画, 写真名, 1024)
    原画.clear()

    # ----------------------------------------
    点 = np.load(測点先, mmap_mode='r') if 測点先.is_file() else 測点を読む(測点先)
    地表 = 点[点[:, 3] == 2]
    測量 = (点, cKDTree(点[:, :2]), 地表, cKDTree(地表[:, :2]))
    補正 = {名: 接地補正(面, 測量) for 名, 面 in 全形.items()}
    出力物 = 模型()
    for 名, 面, 写真座標 in 面群:
        出力物.登録('外縁の施設・' + 名[5:13], 接地(面, 補正[名]), 種=24, 写真=写真名, UV=写真座標)
    for 名, 部品 in 群.items():
        for 面, 写真, _ in 部品:
            if not 写真:
                出力物.登録('基礎・' + 名[5:13], 接地(面, 補正[名]), (75, 74, 71))
    出力物.保存(出力 / '園路の外縁にある施設.toyosuport')
    # 富士見橋側の地物 fd900b73 では旧表示模型だけが地表の約55cm上に底板を追加していました。
    旧底板 = np.array([[[226.72, 3.13, -192.10], [202.96, 3.13, -196.43], [205.56, 3.13, -209.67]],
                     [[202.96, 3.13, -196.43], [197.99, 3.13, -200.53], [205.56, 3.13, -209.67]]])
    除去 = 旧街区面を置換([面.mean(1) for 面 in 全形.values()] + [旧底板.mean(1)])
    return len(全形), 除去


if __name__ == '__main__':
    指定 = argparse.ArgumentParser(description=__doc__)
    指定.add_argument('--作業先', type=Path, required=True)
    指定.add_argument('--測点', type=Path, required=True)
    引数 = 指定.parse_args()
    件数, 除去数 = 作る(引数.作業先, 引数.測点)
    print(f'原典で復元した施設 {件数}、重複を除いた面 {除去数}')
