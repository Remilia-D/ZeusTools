# Zeus QOL 地图侧栏源码核对

2026-10-29。只读核对本地固定提交 `d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22`。本笔记不包含 Windows 当前安装字节核验、游戏运行或新的产品构建；实际安装身份与美术像素由本轮主调查补充。

## 直接结论

可以迁移上游成熟的**预扩展界面素材与配套绘制规则**。源码不支持“从原版人物画截32行重复即可还原上游效果”的解释。应先忠实复用用户确认良好的上游构图，而不是重新设计装饰位置。

1. README 明确顶栏、侧栏预先扩展，同时安装会替换 `Zeus_Interface.*`、`Poseidon_Loaded.*`、`Zeus_Unloaded.sg3`、`map_panels.555`。这部分不同于 `Data/Maps` 高清地图合成。[界面说明](third-party/zeus-qol-d67cb53/README.md:14)、[安装资源清单](third-party/zeus-qol-d67cb53/README.md:80)。
2. 顶栏精确规则：`Zeus_Interface` 记录1231，素材宽2560；绘制X=`地图视口宽−2560`。恢复原图像blitter，去掉旧宽屏补丁的读取越界式顶栏修正；由原绘制器裁剪超出画面的左部。1024档也改走该分支，防止覆盖先画的侧栏顶部30行。[源码](third-party/zeus-qol-d67cb53/build/build_exe.py:311)。
3. 14个固定预设最高2560×1600，无3840×2160。切档写入参数表、清除地图缓存并重建地图合成；不在这段切档代码中替换Data。[档位](third-party/zeus-qol-d67cb53/build/build_exe.py:32)、[切档](third-party/zeus-qol-d67cb53/build/stubs.s.tmpl:296)。
4. **美术与二进制差分不在源码中，也没有侧栏生成脚本。** 因此仅凭源码不能确认上游如何重绘、拼接空白纹理或安排底部人物；必须解码实际SG3/555画面。不能声称源码已证明“装饰下移到最底”“九宫格延伸”或“每档重排”。[构建说明](third-party/zeus-qol-d67cb53/BUILDING.md:8)。
5. 通用绘制入口0x5ACF50的上游hook只特殊处理指定logo ID，其他图片回原路径；并非用它动态重复侧栏装饰。[LogoHook](third-party/zeus-qol-d67cb53/build/stubs.s.tmpl:2028)。

## 已有正式包差分可用于和 Windows 匹配

以下来自历史正式包manifest/CRC/SHA核验记录，属于资源目录与尺寸证据，原记录明确未做像素解码；不是本轮对Windows游戏目录的结论。[记录](dist/Zeus-Reverse/zeus-qol-research-20261025/release-data-inspection.json)。ID为该记录使用的SG3物理记录编号，不直接当作运行时sprite ID。

| 文件/记录 | 原尺寸 | 上游尺寸 | 含义/线索 |
| --- | --- | --- | --- |
| Zeus_Interface 1231 | 838×30 | 2560×30 | 顶栏，源码明确绑定 |
| Zeus_Interface 1600 | 186×768 | 186×1600 | Zeus_WorldSide.BMP |
| Poseidon_Loaded 259 | 186×768 | 186×1600 | 波塞冬世界侧栏候选，与现有路径对应 |
| Zeus_Interface 1125 | 24×768 | 24×1600 | 侧边窄条，需实际调用核对 |
| Zeus_Interface 1234 | 16×600 | 16×1600 | 侧边窄条，需实际调用核对 |
| Zeus_Unloaded 201 | 162×768 | 162×1600 | 外部map_panels.555 |

此外 Zeus_Interface 1232/1233/1675/1752 与 Poseidon_Loaded 258/260/261 同样扩展到1600高，说明整包直接覆盖会同时改变城市/编辑器等其它界面，应按实际使用范围迁移。

匹配用 SHA-256：

- Zeus_Interface.sg3：`fb73a4a20f07067305309df53fed53887b17c83aa00c948ad773ed74027c961e`
- Zeus_Interface.555：`c6cd1ff5304a52b5603952d96818f71d28d9846456be155f9e9afe6d987a5304`
- Poseidon_Loaded.sg3：`9ce610585366dc17f2d177bd01ce995ec39572e0c547a20bb1480d92aff18faf`
- Poseidon_Loaded.555：`9ecc7e970afedfc6a7de1054f3c61db3a0de7d9475563f2d3e37e41395a4c617`
- Zeus_Unloaded.sg3：`f517d9757ac04793da8380bee68f5cbd1c367ac7c5d20862661394ed4aeb5750`
- map_panels.555：`9d2179f2d93eacc9eabe9cb5649a1a6336021399f8f9ec4009e3920866cfa900`

## 接入 ZeusTools 的必要条件

- 不能仅复制资源：当前 `MapUiRuntime.bar()` 明确只接受838×30；`decode()` 明确只接受186×768。上游资源会触发拒绝或后备路径，应同步更改严格形状识别、缓存尺寸与绘制规则。[当前代码](ZeusTools/src/ZeusTools.Native/MapUiRuntime.c:19)、[侧栏形状限制](ZeusTools/src/ZeusTools.Native/MapUiRuntime.c:38)。
- 原版侧栏及顶栏仍需保留为已登记的原生模式/恢复基线。替换现有704—735装饰循环，不沿用其“空白”假设。[当前错误取样](ZeusTools/src/ZeusTools.Native/MapUiRuntime.c:32)。
- 先迁移完整1600高的上游世界侧栏，用2K和1600高验证忠实性；与当前右锚点/网格余量拼接策略联动核验，不能只看素材尺寸。无需重新移植世界地图城邦、路线与保存坐标逻辑。
- 4K仍需额外处理：侧栏1600高不能覆盖2160，顶栏2560宽不能覆盖4K地图区。可从已经核验的上游无装饰延展区制作一套2160高/足够宽母版，或运行时仅延长该纯背景区域；不可重复带人物的部分。无论哪种，都保持一套共用素材，切档只更新内存。
- 若把提取素材放入共用Data容器，需要一次素材升级；若要求本次也完全不改Data，可将少量地图界面素材置入工具生成的EXE载荷并按需解码。两种都无需每档换Data，但身份登记、恢复与许可来源必须进入本工具契约。
- 代码GPL-3.0已有出处；素材不能仅因代码GPL就假定同一许可，保留资源来源与既有权属说明。[许可限定](third-party/zeus-qol-d67cb53/README.md:105)。

建议：优先迁移用户确认良好安装中的地图界面素材及其原始构图，按现有工具区域契约接入；不运行外部补丁器、不堆叠整份上游EXE。完整游戏运行、可见UI、点击与存读档验收仍由用户完成。


## 原游戏内部555地址重建：直接代码证据

本轮读取原GOG EXE并再次核验SHA-256为`382bcd286192a06eb8fdc45f5c37390a19999f5db9c940c3ce2dfcd775e90a57`。精确片段及片段SHA在[原码反汇编](ZeusTools/.scratch/qol-sidebar-source-20261029/005acd7c-loader.asm)、[来源记录](ZeusTools/.scratch/qol-sidebar-source-20261029/loader-source.json)。

- `005ACD7C—005ACD81`：读取已加载的555缓冲地址，跳过4字节头，设置全局游标`0xF13A54`。
- `005ACD96—005ACDA7`：ESI指向runtime记录的`+0x34`，检查external标志；外部记录跳过内部像素流。
- `005ACDC0—005ACDD3`：内部记录的原offset被游标值直接覆盖；游标增加record+4的像素长度。
- `005ACDD8—005ACDE9`：若runtime记录+0x44的alpha长度非零，再登记alpha指针并推进游标。
- `005ACE5A—005ACE66`：下一条记录步进72字节。

因此内部像素实际边界必须由加载顺序及长度推导，不能用上游SG3中保留的旧offset直接切555。该片段没有额外检查mirror标志：正确规则是非external的length累计（另加存在的alpha段），镜像若length=0自然不消耗，而非无条件按mirror标志跳过。v213磁盘64字节记录先由`005AC9E8—005ACA3F`扩为72字节，新增alpha字段置零。运行时记录数组还按加载参数跳过系统记录，不能把磁盘物理ID直接当数组下标。
