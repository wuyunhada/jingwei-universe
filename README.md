# 经纬宇宙 · 1980年代上美影赛璐珞逐帧动画项目

欢迎来到 **经纬宇宙** 动画制作工程根目录！当前已内置首个完整开跑单元：`梦1_5/`（后续《梦 2/5》～《梦 5/5》直接按同结构新增文件夹即可）。

## 目录结构一览

```text
经纬宇宙/
├── README.md                                    # 本说明文档
└── 梦1_5/
    ├── 文档与分镜/
    │   ├── 01_意象重构剧本与22镜分镜.md          # 基于小米笔记原文重构的 22 镜意象分镜
    │   ├── 02_完整制作工作流手册.md              # 工业级工作流、额度预算、纯中文防跑偏母版与 6 关推进表
    │   └── 03_开源赛璐珞技术调研报告.md          # GitHub/ComfyUI 2025-2026 补帧与拆层开源方案汇总
    ├── 01_画风母图/                              # 5 张裁净黑边与字幕的 4:3 上美影风格锚图
    ├── 02_角色定妆/                              # 放主角与核心配角的正式定妆图
    ├── 03_关键原画/                              # 已完成的镜 21（递钱 3 帧 + 落泪特写 4 帧）与镜 22（蹲地 2 帧）
    ├── 04_Colab补帧片段/                         # 放 Colab A100 跑完的补帧视频
    ├── 05_透明赛璐珞层/                          # 2×3 蝴蝶原图 + 已切好的 6 张透明 PNG 蝴蝶
    ├── 06_音频旁白/                              # 样片古寺钟声与古琴配乐（.wav）
    ├── 07_成品输出/                              # 已跑通的 13 秒 4:3 成品样片（dream_1_5_cel_demo.mp4）与 6 幕抽帧总览
    ├── dream_1_5_colab_inbetween.ipynb           # Google Colab A100 一键补帧 + 强制抽帧 8fps 笔记本
    ├── studio_render.py                          # 本地跨平台（Windows/macOS/Linux）35mm 老胶片摄影台总装脚本
    ├── build_demo_reference.py                   # 13 秒成品样片完整合成源码参考
    └── project_manifest.example.json             # 摄影台总装配置示例
```

## 快速上手（两步走）

### 1. 在 Google Colab A100 上白嫖补帧（拉高帧率到真 8fps）
1. 把 `梦1_5/` 上传到你的 Google 云端硬盘（路径设为 `MyDrive/dream_1_5_studio/`，或按需改笔记本里的 `STUDIO_DIR` 路径）。
2. 在 Google Colab 打开 `dream_1_5_colab_inbetween.ipynb`，右上角选 **A100 GPU**，按顺序运行即可把 `03_关键原画/` 里的镜 21 原画自动补出流畅中间帧，并强制抽成 **8 帧/秒（一拍三）+ 35mm 老胶片直出预览**。
3. 跑完记得点右上角 **“断开连接并删除运行时”** 省下计算单元。

### 2. 在自己本地电脑一键总装 35mm 老胶片成片
本地电脑需安装 Python 3、FFmpeg，以及两个依赖：
```bash
pip install pillow numpy
```
运行多格动作表自动抠图切格：
```bash
python3 梦1_5/studio_render.py --extract-sheet 梦1_5/05_透明赛璐珞层/蝴蝶_2x3序列原图.jpg --rows 2 --cols 3 --out-dir 梦1_5/05_透明赛璐珞层/切格测试
```
运行摄影台总装（套用 35mm 老胶片调色、颗粒、字幕与音频）：
```bash
python3 梦1_5/studio_render.py --manifest 梦1_5/project_manifest.example.json
```
