# 排球动作资料 · 0.4.0

用浏览器打开本机 [index.html](index.html)。先选技术，再选右侧片段。黄色圆圈标出重点球员，点击「从头播放」「0.5× 慢放」「定位参考帧」对照动作。可以在页面上直接打开关节数据和原片来源。

18 组各 5 个切片，共 90 段。一个动作组里有技术变体、未救到的尝试和相邻动作对照。例如 high 包含两次上手接发和三次前臂挡高球。low 关注手掌、球和地板的相对位置，其中有未救到的球。普通侧扑、倒地卸力和完整侧翻分别标注。单机位画面无法确认所有手背救球是否有效。这些组覆盖当前主要实验，尚未给清单的每个细分练习各配五个成功范例。

## 文件和测量口径

- `Clips/<组>/<编号>.mp4` 为本机无声 H.264 切片，未进入游戏构建和 Git。只下载源代码时可以复查坐标、标签和测量结果。
- [selection.csv](selection.csv) 记录手选参考时刻、目标球员的近似画面中心百分比和动作说明。时点用于观察动作，可能在触球前后。K 后面的数字是中间片段在原比赛中的起始秒数，加 second 即为原片中的参考秒数。其余来源的 second 直接对应原视频。
- `Poses/<组>/<编号>.json` 保存逐帧姿态估计、原视频帧率、样本时刻、框和关节置信度。COCO 17 点按图像宽高归一化，原点在左上。图像坐标无法直接确定三维深度、球速、实际力量或球员意图。近处运动员遮挡会导致漏检或跟错球员，尤其是倒地、抬腿、网前多人重叠时。保留空帧，不插补缺失的关节。
- [measurements.csv](measurements.csv) 记录切片内参考时刻、有效候选帧数和左右膝肘角度。只用距离手选时间最近的一帧。目标置信度不足 0.45、偏离锚点或三点中任何一点置信度不足 0.45 时不写角度。检出只代表有候选，不保证身份正确。共采样 2392 帧，其中 1959 帧有候选。
- [extract.py](extract.py) 是独立离线工具，基于 Python、NumPy、OpenCV DNN 和 [YOLOv8n-pose 模型](https://huggingface.co/undeadrewrite/tessera-models)。权重的许可为 AGPL-3.0，单独使用，不随工程分发。对横卧姿态补充旋转画面检测，按锚点前后追踪。以同一源文件编号准备素材后运行 `python Video/extract.py 素材目录 模型路径`。脚本输出静音 mp4v 中间文件，浏览器发布版再用 FFmpeg 转为 H.264。
- [measure.py](measure.py) 可直接从已有 JSON 重新计算参考角度和生成网页数据，运行 `python Video/measure.py` 即可。训练反馈的真实 3D 轨迹与输入另外保存在本机反馈目录，见[逐球数据说明](../Docs/Feedback.md)。

## 这一版如何使用参考

| 参考片段 | 观察与调整 |
| --- | --- |
| move-1、receive-1、receive-2 | 跨步时外侧脚先落位，压低重心后伸膝送球。模型把脚步、手臂平台和随球抬升分开。 |
| high-1 至 high-5 | 区分额上双手和前臂挡球。改用预计手臂触球高度与身体侧向距离判断，给上手接球短暂缓冲。 |
| dive-1、dive-5、single-1、lunge-1 | 分辨前伸、腾空、胸腹着地和滑行。dive-5 中约 3059.20 秒单手靠近地面，约 3059.36 秒进入胸滑。鱼跃先伸臂，约 0.15 秒后转滑行，前扑保留更短的落地间隔。 |
| side-3、recover-1、roll-1 | 同侧单手先迎球，另一手支撑，肩背滚动、收腿后起身。头部跟随肩颈，镜头保持稳定。 |
| spike-3、spike-5、block-2、block-4 | 扣球引臂、转肩和随挥分段。block-2 参考帧双膝投影约 161° 和 171°，block-4 约 168° 和 174°。模型在拦网最高点将膝角向 170° 伸展，扣球则保留左右差异和屈膝。 |

角度和时延仅作姿态约束的初值，未直接把二维数据套成三维骨骼。起跳高度、按键节奏和回球速度按试打反馈调整。分解动作还参考 [加拿大排协侧滚](https://volleyball.ca/uploads/Development/Coach/Skills/One_page_desc./DEV/English/Defense_Roll_for_e_module_skill_description.pdf)、[手背救球](https://volleyball.ca/uploads/Development/Coach/Skills/One_page_desc./DEV/English/Diving_-_Pancake_for_e_module_skill_description_copy.pdf)、[攻击助跑研究](https://pubmed.ncbi.nlm.nih.gov/19585402/) 和 [上手传球研究](https://pubmed.ncbi.nlm.nih.gov/31066350/)。

## 来源及署名

原片均已截取、缩放、静音并转换编码，关节标记为本项目估计。部分比赛原片包含慢镜和剪辑，例如 save-5，仅作姿态参考。来源无背书关系。许可说明见 [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)、[CC0](https://creativecommons.org/publicdomain/zero/1.0/) 和 [DVIDS 使用说明](https://www.dvidshub.net/about/copyright)。

| 编号 | 原片 | 署名 | 标注 |
| --- | --- | --- | --- |
| B | [Phantom Warrior Week](https://www.dvidshub.net/video/360953/phantom-warrior-week-b-roll-volleyball) | Jacob Caldwell | DVIDS · Public Domain |
| C | [USS Carl Vinson 队际赛](https://www.dvidshub.net/video/929101/uss-carl-vinson-sailors-compete-volleyball-against-sailors-other-countries) | Rocio Zavala-Ramirez | DVIDS · Public Domain |
| D | [RIMPAC 2024](https://www.dvidshub.net/video/929278/rimpac-2024-volleyball-competition) | Preston Cash | DVIDS · Public Domain |
| E | [RIMPAC 2022 韩国队](https://www.dvidshub.net/video/849207/republic-korea-sailors-play-volleyball-rimpac-2022) | Dylan Lavin | DVIDS · Public Domain |
| F | [RIMPAC 2022 秘鲁队](https://www.dvidshub.net/video/849205/peruvian-sailors-play-volleyball-rimpac-2022) | Dylan Lavin | DVIDS · Public Domain |
| G | [RIMPAC 2022 决赛](https://www.dvidshub.net/video/849476/indonesian-and-peruvian-sailors-compete-volleyball-finals-match-rimpac-2022) | Leon Vonguyen | DVIDS · Public Domain |
| H | [Dover AFB CONUS Nationals](https://www.dvidshub.net/video/999059/dover-afb-volleyball-conus-nationals) | Macy Dismore-Mann | DVIDS · Public Domain |
| M6 | [Paris Volley 与 Chaumont 第 27 段](https://commons.wikimedia.org/wiki/File:Paris_Volley_-_Chaumont,_18_February_2014_-_27-_Bloc.webm) | Shev123 | CC0 |
| M9 | [Paris Volley 与 Chaumont 第 32 段](https://commons.wikimedia.org/wiki/File:Paris_Volley_-_Chaumont,_18_February_2014_-_32.webm) | Shev123 | CC0 |
| K | [2017 韩国大学排球联赛，庆南科大与仁荷大学](https://commons.wikimedia.org/wiki/File:(2017_대학배구리그)_170909_경남과기대vs인하대.webm) | KUSF SPORT | CC BY 3.0 |
| Z | [2016–17 OK Hoče 与 OK Triglav Kranj 季军赛](https://commons.wikimedia.org/wiki/File:Tekma_za_3._mesto_2016-17_OK_Ho%C4%8De_0-3_OK_Triglav_Kranj.webm) | Žan Beravs | CC BY 3.0 |
