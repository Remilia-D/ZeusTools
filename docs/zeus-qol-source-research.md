# Zeus QOL 源码调研与移植边界

后续范围更新：用户已选定“快捷键重映射、整座城市导出 PNG”优先评估，结论与新增发现见 [两项功能可行性评估](zeus-qol-keyboard-export-feasibility.md)。下文保留首轮全项目调研时的范围与证据边界。

日期：2026-10-21。研究对象：[`andrehamon/zeus-qol`](https://github.com/andrehamon/zeus-qol)，固定提交 [`d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22`](https://github.com/andrehamon/zeus-qol/tree/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22)。本轮只读源码、规则和原版身份，未运行上游脚本、未构建补丁、未启动游戏、未部署 Windows，也未改动万能工具产品代码。本文是研究结果，不是移植完成或实机通过证明。

本地只读参考快照位于 `third-party/zeus-qol-d67cb53/`，19 个源码及文档文件的路径、长度、Git blob SHA-1、SHA-256 见 [`source-manifest.json`](../.scratch/zeus-qol-research/source-manifest.json)。未下载发行 ZIP、截图、图片、视频或完整 Git 历史。上游链接均固定到上述提交，避免后续主分支变化影响引用。

本轮原版身份、41 个钩子原字节及已有汉化区间的静态对照见 [`static-identity-hooks.json`](../.scratch/zeus-qol-research/static-identity-hooks.json)。41 个钩子在本地原版全部匹配；这只是原始地址证据，不是移植后运行或组合兼容证明。

## 结论

城市缩放、键位设置、城市全景导出都有真实的游戏内实现，具备选择性移植的研究价值。它们依赖原版 EXE 内部函数、全局变量与机器码钩子，不能作为普通 Model 参数直接加入万能工具。上游把全部功能打入一个 `.wpat` 节，没有现成的按功能安装、独立关闭或组合恢复接口。[构建及钩子表][hooks]、[打包布局][layout]

本地 GOG 原版 EXE 与上游公开基准一致，使其地址分析有直接参考价值；但上游附加节与万能工具现有节地址相撞，且上游运行时分辨率切换会重写原 `.text` 的分辨率范围。因此不能直接把上游完整补丁叠加到万能工具管理的 EXE 上。应在用户选定功能后，为选定功能设计本工具的区域归属、状态识别、汉化衔接和恢复行为。[运行时修改][applymode]、[本地容器](../src/ZeusTools/PeSectionService.cs#L156)、[本地汉化节](../src/ZeusTools/ExecutableRegionRegistry.cs#L99)

## 功能与真实实现

| 功能 | 源码实现与实际边界 | 初步拆分判断 |
| --- | --- | --- |
| 游戏内切换分辨率 | 构建时从 13 份宽屏 EXE 提取差异，加原版形成 14 档，其中两个 `1360×768` 是不同布局，实际为 13 种尺寸。显示菜单、F7、Shift+F7、模式确认/回退共用一组表；`Zeus.res` 保存档位。`ApplyMode` 把目标档位字节写回 `.text`，并重建世界地图缓存。桌面尺寸过滤当前为关闭状态，显示失败另有回退路径。 | 与现有分辨率管理、界面资源和 PE 状态交互最广；先明确是否需要游戏内切档，再设计。不能把旧配方和上游运行时写表同时当成独立控制源。 |
| 宽屏界面扩展 | 上游要求替换 `Zeus_Interface.*`、`Poseidon_Loaded.*`、`Zeus_Unloaded.sg3`、`map_panels.555`。顶部条假定宽 2560，构建会剥离原宽屏补丁的 blitter/code-cave 修正，再以扩展精灵右对齐。 | 依赖实际资源；只复制 EXE 钩子不足。属于用户未选定前应保持独立的显示方案。 |
| 世界地图适配 | 3 张地图 PNG 加海面纹理组合出 5 个地图槽；`mapfit.py` 生成分辨率适配表。绘制与点击期间临时缩放 200 个城市、232 条路线的坐标，结束恢复；`_write` 入口额外恢复，避免把临时坐标写入存档。地图 1–3 共用大图窗口，原图比例受检查。 | 与图片、分辨率表、地图点击、路线数据及存档写入共同构成一个模块，不是单纯替换背景图。 |
| 菜单与加载画面 | JPG 加载完成后尝试读取 `Data/Images/*.png`，按覆盖屏幕比例缩放并居中裁切，部分界面采用背景加独立框图层；找不到或解码失败则保留原 JPG。 | 原理可拆出，但需要图片和中文界面位置验收；不属于键位/缩放/导出的必需资源。 |
| 高清开场视频 | 查找 `Binks/Zeus_Intro_HD.bik`，检查 Bink 头部与尺寸，再调用游戏既有视频播放；钩住 `BinkCopyToBuffer`，先解码私有缓冲区，再按窗口比例缩放居中，剩余区域填黑。缺文件则走原视频路径。 | 可独立于键位和城市导出；视频本体不在本轮快照，不能据源码称其内容或授权已核验。 |
| 城市缩放 | 修改城市 view 的列行数，游戏仍调用原城市绘制函数 `0x44A830`，但先绘入私有画布，再以双线性插值缩放到真实后缓冲。六处地图取鼠标坐标的操作数改为缩放坐标副本，菜单等 UI 保留真实坐标；另处理建造花费文字、暂停提示及对话框背景。 | 不依赖高清图片/视频；可作为独立功能提取，但必须保留完整绘制、输入与界面状态路径。主要成本在游戏引擎交互。 |
| 自定义键位 | 有 17 行设置：地图滚动模式一行，以及建筑旋转、地图双向旋转、暂停、覆盖层、概览、十个面板共 16 个可绑定动作。拦截 `WM_KEYDOWN`、`WM_CHAR`，并替换八处 `GetAsyncKeyState(R)`。`Zeus.keys` 用 260 字节 `KZS2` 记录映射，兼读 `KZS1`。 | 与高清资源无关，技术范围较集中；不过完整游戏内设置 UI 复用了显示对话框、文本和菜单钩子，必须解耦。 |
| 城市全景 PNG 导出 | 菜单确认后，下一次城市绘制时执行；临时回到 100% 视图，调用原绘制函数逐屏拼接，按条带流式编码 PNG，导出整个可滚动城市范围。临时去掉覆盖层、悬停及建造幽灵，完成后恢复；无需 AI 图、截图工具或保存解析器。 | 图像核心与缩放算法可拆，但现有触发挂在 `ZoomDraw`，文件名页共用键位/显示 UI 与 `WM_CHAR`；拆分时要提供自己的调度入口。 |
| 神祇、海胆采集者动画修复 | 从第三方动画补丁提取 70 条单字节记录，要求目标原字节为 `0x64`、新字节为 `0`，且不与分辨率差异范围重叠。 | 原理独立，须先与万能工具现有动画修复去重，不能照功能名再加一次。 |

以上分别由 [分辨率定义与菜单][resdefs]、[运行时切档][applymode]、[顶部条处理][topbar]、[地图图片合成][mapc]、[地图坐标包装][mapasm]、[全屏图与视频][images]、[缩放核心][zoomc]、[缩放游戏接入][zoom]、[键位映射][keys]、[输入和导出菜单][input]、[导出核心][exportc]、[导出调度][exportasm]、[动画提取][anim] 支持。此表的“可拆”是基于依赖分析的工程判断，未生成单功能补丁验证。

## 构建结构、身份与钩子

### 构建链

`build_exe.py` 读取原版、各档宽屏 EXE、旧动画修补器；`mapfit.py` 生成世界地图适配表；`asm.py` 汇编 `stubs.s.tmpl`；`clink.py` 用 clang 生成无 libc 的 i386 ELF，再处理绝对/相对重定位，把 `mapcomp.c` 装入机器码块。汇编与 C 入口互相引用，采用两遍汇编固定布局。C 模块包含图片、地图、视频、缩放、PNG 导出，并通过 `fittab`、`cur_r` 依赖汇编数据。[构建主流程][buildcore]、[两遍布局][layout]、[C 编译链接器][clink]

公开构建说明称产物可逐字节复现，给出了补丁 EXE 与安装器 SHA；本轮未重建，不能把这项声明写成我方已经复现。完整发行包还需要外部资源、二进制 delta 和 manifest，当前源码快照不能独自重建全套资源。[构建说明][building]

### 版本身份严格程度

- 上游登记原版 SHA-256 为 `382bcd286192a06eb8fdc45f5c37390a19999f5db9c940c3ce2dfcd775e90a57`。本轮已实读本地 `Zeus and Poseidon GOG/Zeus.exe`，长度 `2,527,232`，SHA-256 相同。地址结论仅针对这份 GOG 资料片原版；没有官中本体、Steam、光盘版或未知改版适配证据。[输入身份][building]
- 构建脚本本身对原版执行的是 `CRC32 == 0x90B9CF84`；各宽屏输入检查同长、尺寸命名、范围与结构，并未在入口逐个执行 BUILDING 列出的 SHA-256。钩子会断言完整预期指令字节；动画检查 70 个目标值。若采用其构建思想，本工具仍须以自己的 SHA-256 身份登记保护输入，不能把文档哈希表误写成构建脚本已经强制执行的检查。[构建入口][buildcore]、[钩子应用][layout]
- 安装器另有严格的一层：从 `payload/manifest.txt` 读取输入/输出 SHA-256，原版 EXE 和所有 delta 输入必须匹配；准备到 `.zpt` 后核对结果、备份、EXE 最后替换、全部文件再核对，失败尝试恢复。已安装识别首先只看 EXE 输出 SHA，并非每次识别都验证全部资源。发行 payload 未下载，当前只确认安装器逻辑，未核对实际 manifest 内容。[安装器识别][patchercheck]、[安装过程][patcherinstall]

### PE 与导入

上游在原版最后一节后按 `0x1000` 对齐新增 `.wpat`，属性 `0xE0000060`（可读、可写、可执行），更新节数、`SizeOfImage`、清空 CheckSum，并令原 `.text` 可写以支持运行时换档。除了机器码与表，虚拟尾部还预留路线影子缓冲 `0x80000 × 4` 字节及 C BSS 的 `0x100000` 字节空间。[布局][layout]

本轮读取原版得到：`SizeOfImage=0x01211000`；末节 `.rsrc` 的 RVA `0x0120E000`、虚大小 `0x28D0`、raw size `0x3000`。据上游公式推导，`.wpat` 从 RVA `0x01211000` 起，文件偏移 `0x269000`。这与万能工具英文容器 `.ztw01` 的固定起点完全相同，也与汉化附加字库节 `.krfnt` 的起点相同。该项已足以排除“原封不动追加上游整节”的做法，不能仅靠改节名解决。[上游公式][buildcore]、[本地容器常量](../src/ZeusTools/PeSectionService.cs#L156)、[汉化区域登记](../src/ZeusTools/ExecutableRegionRegistry.cs#L101)

构建脚本没有增加 PE 导入表的步骤；C/汇编通过原版固定 IAT 槽调用 Win32/Bink，桌面路径额外经已有 `LoadLibraryA`/`GetProcAddress` 动态获得 `shell32!SHGetFolderPathA`。因此“静态导入表不变”不能理解为“没有动态加载 DLL”。BUILDING 列出了 16 个使用到的 IAT 项，且声明无网络和进程创建；本轮源码检视未见对应网络/进程创建实现，但未生成二进制复核该导入清单。[构建说明][building]、[桌面路径实现][desktop]、[视频调用][vblit]

### 钩子与交互重点

仅对 Python AST 做静态解析，`HOOKS` 为 33 个字面项加 8 个建筑旋转轮询项，共 **41 项**。此外还修改 3 处显示对话框点击表引用、4 个 Options 菜单描述符、1 个 File 菜单描述符、6 处菜单文字索引写入地址、6 处鼠标坐标操作数、70 个动画字节及 PE 头；运行时还有分辨率差异表写入。41 不能当作全部修改点数量。[钩子表][hooks]、[额外写入][extrawrites]

| 区域 | 上游 VA/入口 | 移植时要核对的共用关系 |
| --- | --- | --- |
| 显示初始化与切档 | `0x5C3932`、`0x50BD29`、`0x50C05D`、`0x50C0D3`、`0x5C542D`、`0x434029` | 上游在显示生命周期初始化键位，又修改分辨率、缓存、标题、持久化。 |
| 共用游戏内 UI | `0x507BF0` 文本获取、`0x59AF60` 显示对话框绘制、`0x401DB0` 对话框打开、`0x512870` 组文字宽度 | 分辨率、键位、导出共同扩展一个原版对话框及文本服务；还须核对本工具汉化文本实现。 |
| 输入 | `0x5C4E2C` `WM_KEYDOWN`、`0x5C560F` `WM_CHAR`、八处 R 键轮询 | 导出文件名录入与键位重映射共用输入钩子；不宜各自直接覆盖入口。 |
| 城市绘制 | `0x51CC44` view setter、`0x51CAC4` draw call、`0x5140C3` 建造花费、`0x58F5A8` 暂停提示宽度 | 缩放和导出共用 view 真实尺寸及绘制入口；导出临时关闭缩放。 |
| 鼠标 | `0x50B5DE` 原坐标更新、`0x5C593F` 滚轮、`0x405D40/0x405D61/0x44A274/0x44A2B0/0x456DA9/0x456DB1` 取坐标操作数 | UI 保持原坐标，地图拾取使用映射副本；必须一起验证建造、拖选、边缘与弹窗。 |
| 世界地图 | `0x5ACD06` 图片加载，`0x599DA0/0x5C1D90` 绘制与点击，六处命中测试，`0x5CFDE3` CRT `_write` | 图像尺寸、城市/路线临时坐标、点击与写盘恢复不可分开判断。 |
| 图像与视频 | `0x505127` 图片替换、`0x5051F8..0x505228` 图像定位、`0x5ACF50` logo、`0x5C3B66` intro、`0x417AD6` blit | 与分辨率即时值及现有汉化界面资源存在潜在交互，尚未形成完整本地冲突矩阵。 |

上述地址来自 [HOOKS][hooks] 与 [额外写入定义][resdefs]，不是运行时扫描发现。除已证实的 PE 起点相撞外，不能仅凭地址表宣称所有本地钩子均冲突或均兼容。

本轮还把这 41 个 HOOKS 与 `ExecutableRegionRegistry.ZhTextDiff` 的 304 个区间进行了比较：`imgpin` 的文件范围从 `0x1051F8` 起、长 48 字节，重叠现有汉化范围中的 `0x1051FA` 与 `0x105212` 两个宽高值。该对照未涵盖上游全部额外重写区间，不能以其余 40 项未在这张表中命中推定无冲突；详见上述静态 JSON。

## 明显限制与待移植修正点

1. **城市缩放是 11 档，不是连续任意比例。** 档位为 50、60、70、80、90、100、115、130、150、175、200%；城市主界面 ID 为 `1/0x20/0x48`，部分弹窗另走背景处理。滚轮每 120 单位前进一步，至少间隔 80 ms；最小档受视图行列容量约束。只处理 16 位 RGB555/RGB565；内存分配失败会退回 100%。缩放值是进程内状态，未见写入 `Zeus.res`/`Zeus.keys`。[档位数据][zdata]、[游戏接入][zoom]、[滚轮及步进][wheel]、[C 容量][zoomc]
2. **键位映射有固定允许集合。** 字母、数字、空格、减号、方向与部分导航键可绑定，不是任意组合键系统；滚动行为是 WASD/方向键切换。`WM_CHAR` 路径主要处理 ASCII 字母、数字、减号和空格，不能据此推定任意键盘布局、中文输入法或组合快捷键均适配。重绑会解除另一动作原来的冲突绑定。[键位判断及保存][keys]、[字符处理][input]
3. **新增界面文本是上游英文常量。** 键位标题、动作标签、导出文件名提示、成功/失败通知都直接生成在新增数据段，移植须纳入本工具汉化方案，不能假定现有游戏文本资源会自动覆盖。[字符串定义][resdefs]
4. **导出文件名输入限 ASCII 可打印字符，最多 40 字符。** 禁止路径非法字符、去尾部空格和点、空名回退 `City`；Windows 输出用 ANSI API，桌面首先尝试 Wine 的 `Z:<HOME>/Desktop`，然后 `SHGetFolderPathA`，失败回落游戏工作目录。中文文件名与非 ANSI 路径不具备已证明支持。[文件名输入][input]、[桌面路径][desktop]
5. **导出同名编号耗尽存在覆盖边界。** `cm_export` 尝试原名及 ` (2)` 到 ` (99)`，循环耗尽后没有单独拒绝分支，仍将最后的路径交给 `CreateFileA(..., CREATE_ALWAYS, ...)`。据静态控制流，99 个候选均存在时可能覆盖最后一个文件；未执行复现，移植前应改为耗尽拒绝或继续唯一命名。写入失败后保留不完整 PNG 的清理也未实现。[导出创建及编号][exportc]、[文件创建 API][desktop]
6. **导出有规模和格式上限。** 宽高均不得超过 40,000，条带缓冲不得超过 120 MiB，只支持 RGB555/RGB565；主要城市绘制线程同步完成，未见进度或取消回调。对大城市的耗时、响应性以及重复绘制对游戏状态的影响仍需人工验收。[导出核心][exportc]、[调用时机][exportasm]
7. **地图、菜单、视频资源不是源码即可替代。** 世界地图 PNG 有指定比例与注册矩形；全屏图覆盖缩放会裁切；PNG 解码只支持 8 位 RGB/RGBA、非交错；视频仅检查基本 Bink 头和尺寸，再交给原 Bink DLL。资源缺失回退存在，但不能将回退视为完整视觉验收。[图片约束][images]、[地图约束][mapc]、[PNG 解析][png]

## 许可与资源来源事实

README 明确将 **`build/` 中源码**置于 GNU GPL v3.0，仓库包含对应 LICENSE。它没有在这一声明中把所有图片、地图、视频和第三方宽屏/动画资源统一列入该源码许可，也不能仅凭 LICENSE 中示例段的“or later”文字替项目扩展版本声明。[源码许可与致谢][licensefacts]、[LICENSE][license]

README 对 `artwork/load-screens` 的 12 张加载图、`artwork/registry` 的 2 张注册画面写了可自行使用的说明；目录树也确有这 14 个文件，本轮仅记录路径，没有下载、检查像素或各文件附带说明。README/BUILDING 仍另有“artwork/maps/video 不在仓库”的概括表述，与这部分已经公开的 artwork 状态不完全一致，不能把那句话扩大为整个仓库没有图片。完整发行 payload 资源、高清地图、视频的来源和许可需要另核对；当前源码声明不足以替代这些资产的来源记录。[artwork 说明][artwork]、[构建说明][building]、[本地树清单](../.scratch/zeus-qol-research/source-manifest.json)

宽屏数值来自 Gazatus 的第三方分辨率补丁；动画字节来自 Pecunia 的修复与 Jackfuste 的修补器。BUILDING 给出了其输入 SHA，却不是这些第三方项目的许可文本。本轮没有对外分发代码或资产，也没有把 GPL 源码复制进产品；选定直接复用、修改复用还是独立实现后，应把相应源码许可、来源署名与交付材料明确记录。[致谢][licensefacts]、[输入清单][building]

## 对照万能工具的接入建议

当前万能工具已提供固定分辨率、宽屏配套资源及组合动画修复，官中本体仍是只读支持范围；键位重映射、滚轮缩放、城市 PNG 导出不在当前公开功能中。以当前 [README](../README.md)、[目标状态](../src/ZeusTools/UnifiedInstallationModels.cs)和[功能导航](../src/ZeusTools/FeatureNavigationCatalog.cs)为准，不将旧版交接中的支持声明扩展到上游功能。

建议优先研究键位重映射，其次是城市缩放与城市 PNG 导出；游戏内分辨率切换涉及现有显示状态来源，另作范围决策。优先级只是建议，用户尚未指定要移植的项目。高清菜单、地图和视频的资源工作还须明确与独立 `ZeusHD/` 的职责边界，本轮未读取或修改该项目。

选定功能后，已有架构可以继续使用：C#/WinForms 负责选择、身份、事务与恢复，游戏侧 C/汇编作为固定原生载荷，Python 仍限于构建与离线处理。无需让玩家运行上游安装器或 Python。新增代码区的位置、重定位、钩子与数据归属必须由本工具统一登记，不能照搬 `.wpat` 的固定布局。[统一核心决策](adr/0001-unified-csharp-runtime.md)、[区域登记](../src/ZeusTools/ExecutableRegionRegistry.cs)

本地直接受影响的接缝如下，均为实施前的范围说明，本轮没有修改这些文件：

- `UnifiedExecutableCore.InspectCore/RenderInspected`：新增功能必须能从实际字节完整识别，并在汉化或显示重建时按语义重建；保留完整基准 SHA 和未知字节拒绝。[源码](../src/ZeusTools/UnifiedExecutableCore.cs)
- 目标状态、待执行修改与页面：明确功能是否属于显示/修复或玩法，接入单项开启、关闭和状态展示；这会决定“仅保留汉化与修复”的保留行为。[状态](../src/ZeusTools/UnifiedInstallationModels.cs)、[恢复](../src/ZeusTools/UnifiedRecoveryService.cs)
- `Zeus.keys`、`Zeus.res`：属于游戏运行时会变化的偏好文件，需明确是否由万能工具管理及关闭功能后的保留语义；不能当作永远固定 SHA 的载荷。当前完整使用前备份会校验文件集合精确相等，直接扩大 `ManagedPaths()` 会使旧清单校验失败，需在设计中处理历史集合兼容，不能用当前文件补造历史。[首次备份实现](../src/ZeusTools/BeforeUseSnapshotService.cs)
- 独立关闭、仅保留汉化与修复、还原原版、还原使用前状态和中断回滚继续区分；导出的玩家 PNG 不应因补丁卸载被当作安装资源清除。[当前恢复含义](../CONTEXT.md)

本轮最小检查已经完成源码快照身份、原版 SHA、41 个钩子原字节、已登记汉化区间的针对性对照；文档完成后只做相关链接和证据一致性检查。不为本轮研究运行产品构建、上游测试、Windows 同步或产物清理。

## 现有测试能说明什么

`test_mapcomp.py` 会在宿主平台编译 `mapcomp.c` 的 `HOST` 版本，以 ctypes 调用 PNG、缩放、地图合成、背景图、视频缩放、城市缩放和城市导出函数，对照 Python/Pillow 模型；有两项需要作者原图，缺图会跳过。它不是在 GOG 游戏里执行钩子，也不覆盖 Win32 消息、汉化文字、PE 共存、保存重载或真实 Bink 显示。本轮未运行该脚本，不能把源码中的测试或上游“ok”打印当成我方已通过。[测试入口][tests]、[构建说明][building]

用户选定功能后，最小实施检查应围绕其真实调用链开展：严格原版身份、所选钩子原字节、完整输入/绘制路径、必要边界、开启/关闭/恢复与本地直接交互；是否扩大回归按根 AGENTS 现行规则决定。未选择的高清资源、整包发布器和其他功能不应自动带入首轮范围。

[hooks]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/build_exe.py#L55-L104
[resdefs]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/build_exe.py#L32-L268
[layout]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/build_exe.py#L465-L568
[buildcore]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/build_exe.py#L349-L450
[extrawrites]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/build_exe.py#L570-L614
[applymode]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/stubs.s.tmpl#L296-L394
[topbar]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/build_exe.py#L311-L346
[mapc]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/cmod/mapcomp.c#L379-L510
[mapasm]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/stubs.s.tmpl#L1700-L1973
[images]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/cmod/mapcomp.c#L513-L598
[png]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/cmod/mapcomp.c#L258-L312
[zoomc]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/cmod/mapcomp.c#L632-L703
[zoom]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/stubs.s.tmpl#L2136-L2598
[keys]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/stubs.s.tmpl#L1007-L1214
[input]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/stubs.s.tmpl#L1216-L1453
[exportc]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/cmod/mapcomp.c#L705-L918
[exportasm]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/stubs.s.tmpl#L2285-L2416
[desktop]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/cmod/mapcomp.c#L727-L765
[vblit]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/cmod/mapcomp.c#L931-L971
[zdata]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/stubs.s.tmpl#L241-L268
[wheel]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/stubs.s.tmpl#L2600-L2792
[anim]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/build_exe.py#L287-L308
[clink]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/clink.py#L1-L84
[building]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/BUILDING.md
[patchercheck]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/patcher/ZeusPatcher.c#L149-L198
[patcherinstall]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/patcher/ZeusPatcher.c#L247-L304
[licensefacts]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/README.md#L95-L112
[license]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/LICENSE
[artwork]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/README.md#L52-L54
[tests]: https://github.com/andrehamon/zeus-qol/blob/d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/test_mapcomp.py
