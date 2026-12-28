# 在 Windows x64 构建和验证 QuickGloss 2.0.0-beta4

在新的项目目录中解压源码。以下命令从含有 `source` 的仓库根目录运行。在 Windows 10 x64、.NET Framework 4.8、Windows PowerShell 5.1、CPython 3.12.16 x64 上验证。WebView2 用于网页阅读和部分测试。完整包用户不需要安装 Python、编译器或模型工具。

## 从本次交付复建

如果要复建程序，下载[便携 ZIP](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta4/QuickGloss-2.0.0-beta4-Windows.zip) 和[对应的校验文件](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta4/QuickGloss-2.0.0-beta4-Windows.zip.sha256)。仅安装 QuickGloss 时，下载 [Windows 自解压包](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta4/QuickGloss-2.0.0-beta4-Windows-Compact.exe) 即可。程序恢复词库和 Mozilla 资源时会用到原始发布地址，移动主下载入口时应保留这些组件链接。

把同版 Windows 便携 ZIP 和对应的 `.zip.sha256` 放在源码目录的上一级。校验值应与可信的交付记录相符。恢复脚本只提取受支持的资源文件，检查词库、Mozilla 及文档适配器，拒绝覆盖不同的本地资源。首次编译需要下载固定的 NuGet 依赖。

```powershell
$env:PYTHONUTF8 = '1'
python source/RestoreOffline.py ..\QuickGloss-2.0.0-beta4-Windows.zip
.\source\Build.cmd
python source/Package.py --preview ..\rebuilt
```

- `Restore.cs` 按摘要校验 NuGet 包。`Build.cmd` 编译根目录的 `QuickGloss.exe`。可将这个程序和同版 `Resources` 放在一起运行。
- `Package.py` 核对清单、原生模型及 OCR 文件，按清单收录资源，在带中文和空格的临时路径检查双向进程。指定 `--preview` 时只在指定目录内生成本轮发布件。省略该参数时在项目上一级生成完整目录和 ZIP，并在 `packages/v200-beta4` 准备分项更新资源。试制新版本优先使用不同的输出目录。不要覆盖旧版本。
- `python source/SourceBundle.py --output ..\source-check --verify ..\QuickGloss-2.0.0-beta4-Windows.zip` 在临时目录解压源码、恢复资源、重新编译打包并比较文件。传统 .NET 编译器每次会生成新的时间戳及模块标识。脚本先定位 PE 时间戳、唯一的元数据 GUID 和引用该标识的编译器生成类型名，仅在内存副本中去掉这三个可变字段，再比较完整程序摘要。其他文件逐字节比较。不要用这个归一化摘要校验下载，下载校验使用同名 .sha256 中的文件原始摘要。
- [安装包构建及校验](Setup/README.md)包括独立完整包和从 1.30.1 r15 提取相同资源的小型升级包。`QuickGloss-Windows.zip` 用于旧更新器替换 EXE。资源缺失时使用完整包。分项下载依赖实际对外发布的版本资源。本地构建不会上传。

## 复核公开的 Beta

在[发布页](https://github.com/hongjunye/QuickGloss/releases/tag/v2.0.0-beta4)下载完整源码 ZIP、Windows ZIP 和该 ZIP 的同名 .sha256。请先核对每个下载和 SHA256SUMS.txt。复建时不要让编辑器改写资源、许可、解码器或项目源码的换行符。程序资源依赖字节摘要。

~~~powershell
$archive = '..\QuickGloss-2.0.0-beta4-Windows.zip'
Get-FileHash -Algorithm SHA256 $archive
python source/SourceBundle.py --output ..\source-check --verify $archive
python source/PublicGuide.py ..\QuickGloss-2.0.0-beta4-Guide.html
~~~

图文指南的 Markdown 也是截图清单。生成 HTML 时会内嵌全部截图，无需远程脚本、字体或图像。加上 `--text README.txt` 可同时生成 Windows 包内的精简文字帮助。独立恢复包的源数据与程序内置包相同，额外附带声明和许可。更新许可或资源说明时，请用 `python source/PublicAssets.py` 重新计算下载包的长度与摘要，再编译主程序。独立适配器用 `python source/BridgeAssets.py` 刷新。

安装器构建和校验详见 [Setup/README.md](Setup/README.md)。如保留了可信的旧版存档，还可以用合成数据检查加密配置从旧版读入、新版写入和旧版回读。`--stable-from` 是可选参数，接受原始 1.20.2 的 Windows ZIP。如需测试从已发布的 Beta 1、Beta 2 或 Beta 3 升级和回退，请在 ProfileChecks.py 的命令末尾加上 `--published-beta-from ..\QuickGloss-2.0.0-beta3-Windows.zip`。可重复使用该参数，分别指定各版原始 ZIP。各轮输出目录请使用新的名称。

~~~powershell
$old = '..\QuickGloss-1.30.1-Windows-r15.zip'
$stable = '..\QuickGloss-1.20.2-Windows.zip'
python source/ProfileChecks.py $old $archive --round check-profiles --stable-from $stable
python source/CheckBuild.py --round check-ui surfaces subscription library browser exports
~~~

窗口检查在隔离桌面运行，订阅及 API 使用本机模拟响应。组件、模型和专项语料相关的检查需要对应测试文件，未包含于基础安装。更多结果见[验证记录](../docs/verification.md)。历史开发脚本 BetaVerify.py 和 BetaReport.py 用于维护者的本地完整归档，公开版本不附带开发缓存、原始响应、私人文档或内部测试数据包。

## 从源数据重建资源

以下为维护词典和模型时的另一条路径，会改写 `BaseAssets.json`。需要重新下载源数据。使用新的工作目录，先阅读 [来源与分发要求](Resources.md)。

```powershell
python -m pip install --target source/lib/130/py opencc-python-reimplemented==0.1.7
python source/PrepareOffline.py
python source/OcrAssets.py
.\source\Build.cmd
python source/Package.py --preview ..\data-rebuild
```

`Offline.lock.json` 固定下载摘要。可变地址发生更新时需要同一快照，或经审阅后重新锁定。`PrepareOffline.py` 默认写入 `Resources`，可用 `QG_OFFLINE_DEST` 将其资源输出定向到独立目录。该选项不会重定向清单和构建缓存。SQLite、Python 和 zlib 版本会影响输出摘要。发布打包固定使用仓库根目录的 `Resources`。

- `Glossary.tsv` 是专业对照，`Expressions.tsv` 是双向习语和可选的英文改写。`RefreshWikidata.py --refresh` 只用于更新公开实体快照。`Wikidata.tsv` 和 `FDAproducts.tsv` 的摘要随构建检查。改动词库、提示词和翻译规则后同步检查 `PreferencesData.Fingerprint` 和测试基线。
- `Medicines.py` 从与 `FDAproducts.json` 相符的 `source/lib/130/drugsatfda.zip` 重建药品快照。`DrugNames.tsv`、`DrugTerms.tsv`、`PharmaCompanies.tsv`、`DrugBrands.tsv` 和 `ReferenceNames.tsv` 提供药名、成分、企业、品牌和参比制剂对照。按 `PharmaSources.json` 核对来源及限定信息。`python source/MedicineCoverage.py --details source/lib/130/ingredients.tsv` 可统计相同快照下成分的索引覆盖情况。
- `Catalog.json` 固定可选组件的大小、地址和摘要。`Babel.lock.json`、`Babel.notices.md` 及 `bridge/` 中的源码、声明和许可保留原始换行。修改这些文件后先执行 `python source/BridgeAssets.py`，核对清单再编译和打包。独立适配器使用 AGPL-3.0-only。公开分发前检查全部上游条款、源码交付和组合分发问题。

## 历史开发与专项测试手册

下文记录各阶段的开发工具，部分脚本依赖早期开发数据、旧版 TestData 或本地模型。复核本次 Beta 交付请只使用上面的命令。专项测试与旧报告不是本次复建步骤。

## 准备测试环境

以下操作需要数 GB 空间，首次执行需要联网。测试使用独立的词库、组件、进程和输出目录。`TestInputs.py` 不加参数只检查本机归档。`--download` 只获取缺失文件，`--seed` 在首次安装前复制已验证的输入，`--bench` 准备独立推理测试。可另加 `--gpu` 下载开发测试用的 Vulkan 运行库，发行版均衡档使用 CPU。

```powershell
python -m pip install reportlab pillow psutil numpy regex sacrebleu==2.5.1 lxml==6.1.1
python source/TestInputs.py --download --seed --bench --index source/lib/QuickGloss-2.0.0-beta4.qgsources
python source/CheckBuild.py --round install gethy getextra getdocs
python source/CheckBuild.py --round component-check components localparts directparts transfer transfer-python
python source/CheckBuild.py --round compatible-check compat-session
python source/CheckBuild.py --round compatible-pairs compat-dev compat-holdout
python source/CheckBuild.py --round net-docs fetch-document
python source/DocumentFixtures.py source/lib/140/pdf
python source/PaperFixtures.py
python source/ScanChecks.py --round scans-a
python source/ScanChecks.py --round scans-b --repeat-render 12
python source/bridge/check_order.py
python source/CheckBuild.py --round test-a --full
```

`compat-session` 需要在测试目录已装好的均衡组件。该套件只编译到测试程序，以一次性令牌连接本机回环端口，从真实 llama.cpp 服务读取模型列表，测试首段取消及后续三种翻译请求。测试传输层只接受指定的合成原文和模拟域名，不读取应用现有配置，不调用公网服务。正式程序仍要求自定义服务地址为 HTTPS。

`compat-dev` 和 `compat-holdout` 分别对 `CompatibleSamples.tsv` 中的 12 条开发样本、24 条独立验证样本做对照。用固定温度 0 和种子 14049 交替先后发送两种提示。每条 `TRIAL` 记录包括风格、文字方向、请求、流式返回、首段和总耗时。自定义服务只在来源明显为单一中文或英文、用户选择自动方向时明确指定目标语言。混排、未知文字和手动方向保留。

`CheckBuild.py` 每轮使用新的 `--round` 名。每个套件单独编译和记录，日志与 `suite.jsonl` 存在 `source/lib/140/<轮次>`。`--full` 包含 32 个套件，覆盖查词、双向推理、选区、阅读器、图表、导出、文档翻译和可控的 API 模拟。部分桌面测试在隔离桌面运行，桌面隔离失败即终止。不操纵用户当前的输入桌面。离屏测试不能验证全部前台鼠标、剪贴板、DPI、Office、Acrobat 及驱动行为。

```powershell
python source/CheckBuild.py --round startup --repeat 5 startup
python source/CheckBuild.py --round network fetch-components
python source/CheckBuild.py --round network-files wire-hy3 wire-extra wire-cpu
python source/DictionaryChecks.py --round dictionary-storage
python source/CheckBuild.py --round components components transfer
python source/CheckBuild.py --round performance readingperf switchfast cooldown cooldownhy soak
python source/CheckBuild.py --round document-speed --repeat 3 throughput throughput-local throughput-errors
python source/CheckBuild.py --round extended-stability soak-2h
python source/CheckBuild.py --round quality accuracy
python source/CheckBuild.py --round full-papers articlehyfull
python source/CheckBuild.py --round drawing-a patentpdf patenthy
python source/PairedFixtures.py --folder source/lib/140/paired --live
```

- wire-hy3、wire-extra、wire-cpu 均使用 HTTPS 下载公开组件，不访问翻译服务。第一项从本地已有 GGUF 复制前段，在临时目录下载末尾 11,900,000 字节并校验完整文件。其他两项始于空目录。报告仅收录实际运行的批次。可分别运行，失败记录保留在各自日志中。
- DictionaryChecks.py 比较旧编码与当前编码，使用安装程序实际的 C# 还原代码逐字节核对 7 个库和合成测试库。复测需要 Windows x64 和完整 Resources 文件夹。
- `fetch-components` 在 `download-test` 中验证真实 HTTPS 续传与安装，供稳定性等测试使用。`soak` 持续约一小时，每轮约 5 秒，至少需要 480 轮、触发主动取消、零翻译错误和零云端调用。测试中途待机可能导致采样不足。失败时保留原始记录，换一个轮次名重测。`cooldown` 和 `cooldownhy` 各等待真实空闲回收。`startup` 记录隔离的视图与索引初始化，未启动系统托盘和全局钩子。
- `throughput` 用隔离的阅读器、60 段合成文本和两页 28 段的 PDF 记录首段完成、请求次数、峰值并发量和端到端耗时。模拟服务固定延迟 150 毫秒，另测零延迟阅读和重复格式片段。PDF 测试包括分析、排版及两种文件落盘。结果不预测真实服务的速度。
- `throughput-local` 使用测试目录中已安装的均衡和极速引擎，输出推理次数、耗时和译文摘要值。比较同一组输入的多轮中位数和摘要值。两组文档测试需要先准备文档组件和测试 PDF。
- `throughput-errors` 用独立配置和模拟服务验证乱序响应、停止后重开、切换文档、重译保护、重复请求、服务限流和订阅额度中断。测试会验证付费继续仅处理尚未完成的段落，并检查公式、单位、断句、术语、引用链接和译文复核提示。
- `soak-2h` 在同一个测试进程内连续运行两小时。每轮记录内存、句柄和线程数，至少应完成 960 轮并覆盖主动取消、引擎切换和双向翻译。准备条件与 `soak` 相同。
- `readingperf` 向本轮临时 SQLite 目录写入 320 段自编译文并重复恢复五次。分别计量缓存恢复、读取前八段核对提示及读完全部提示，确认原有提示随重译更新。
- `PairedFixtures.py` 首次获取公开论文和对应页面，可去掉 `--live` 仅执行快照复查。页面发生变化时请复核图片与图注。`articlepdf` 与 `articlehyfull` 翻译公开论文。`docshy` 翻译原创样本的指定页。输出文件仅在测试缓存中。请勿随程序分发论文。
- `source/bridge/check_order.py` 需使用能导入 PyMuPDF 的 Python 环境。它在独立进程测试扫描译文的绘字顺序，不访问网络，不读取用户材料。`CopyChecks.py` 只用于本地报告制作，按相同专利和段落回查实际输出，比较文字提取、直接查找、字形位置及两种分辨率的渲染。
- `ScanChecks.py` 使用安装好的嵌入式解释器与锁定版本的文档组件，支持 `--runtime` 指定组件目录。先在 9 个混排页面上检查已有 OCR 层、绘图、遮盖、裁切、旋转和原件保护。再用固定回复处理 3 页 PDF，比较两种版式的实际渲染。固定回复仅测试排版。
- `patentpdf`、`patenthy` 处理 [US20190162215A1](https://patents.google.com/patent/US20190162215A1/en) 与 [US4869529A](https://patents.google.com/patent/US4869529A/en)。17 页包括双栏、原有隐藏文字层与附图。`PageChecks.py` 中的 `compare_pages` 检查各页 RGB 渲染、文字层数字和位图。`drawing_checks` 以固定灰度窗口检测整页重叠和大面积附图遮盖。两个函数接收 PyMuPDF 模块及对应文件路径，仅用于验收。
- 真实云端测试会发送固定样本并可能收费。常规套件没有授权读取账户密钥。`Build.cmd test offline` 后的 `live-opt-in`、`live-tier-opt-in`、`docslive` 是分开的显式在线测试入口。运行前检查测试模型、费率、请求数量、数据和账户授权。离线报告回放不会触发这些命令。

若要将公开 PDF 的逐片段原始译文保存在隔离测试目录，可在运行测试套件前设置 `$env:QG_PAPER_TRACE='1'`。`review.jsonl` 位于本轮日志指明的 `source/lib/140/results` 子目录。每行对应一次核对步骤，记录当时的输入、最终片段和首条提示或空值。`raw-model.jsonl` 另存本地模型每次请求及应用后处理前的回复。若本地断词修复生效，`wordbreaks.jsonl` 记录输入和修复文本。上述跟踪仅在测试版公开 PDF 套件启用。译文与来源只用于本机复核，发布包不收录。`PaperProfile.py articlehyfull <测试进程号>` 可在测试时以只读方式采集工作集和 CPU 时间，依赖 psutil，脚本只接受特定测试套件参数和仓库内的 QuickGloss 测试进程。采样每约十秒一次，随测试进程退出而停止。也可用 `python source/PaperProfile.py articlehyfull --run full-papers-2` 从测试开始同时记录片段和内存。此时采样写入对应轮次的子目录。合并的引文段保存在测试输出目录的 `citations.jsonl`，它们按原文保留。

## 复用本机组件归档

执行 `python source/TestInputs.py --index ../QuickGloss-2.0.0-beta4.qgsources` 会验证工作目录中 232 个归档和资源，生成一份指向它们的相对路径索引。它不会复制归档。目标目录需要存在且包含所有输入，已有同名文件内容不一致时会停止。文件的首行是 `QuickGloss local components 1`。后续行包含 64 位十六进制 SHA-256、一个制表符和用正斜杠分隔的相对路径。索引不含网址。

如需在另一台自己的离线电脑使用，可执行 `python source/TestInputs.py --media D:/QuickGlossParts --only balanced documents`，把均衡模型、CPU 推理库及文档组件复制到一个新目录，并重新校验。可选值为 `balanced`、`dictionary`、`documents`，省略 `--only` 则复制全部约 2 GB。加 `--download` 可先联网取得所选缺失文件。完成后复制整个目录，在组件安装窗口拖入其中的索引。不要单独复制索引。导出只包括官方组件清单内的文件和安装索引，不带用户的设置或资料。

启动软件不会搜索本机磁盘。打开安装窗口时，程序只在应用目录和上一级查找上述文件名，支持拖入其他目录中的 `.qgsources`。本机安装仅使用索引所在目录下的普通本地文件，拒绝网络路径、重解析点、上级目录、备用数据流和不匹配的文件。程序内的清单决定可安装的资源、版本、目标位置、长度及 SHA-256。校验成功后才替换原来的部分下载，安装失败不自动回退到网络。此索引适用于本机，另行复制原始归档前请先核对各组件的许可。

`localparts` 在隔离目录中禁用组件 URL，检查损坏、取消、安装、查询与卸载。默认读取 `source/lib/QuickGloss-2.0.0-beta4.qgsources`，可通过 `QG_LOCAL_SOURCE_INDEX` 指定其他绝对路径。`directparts` 在另一临时目录关闭联网地址，从 `lib/130/cpu.zip`、`lib/140/hy3.gguf` 和 `lib/130/ecd-extended.part`（拷贝成 ZIP 名称）单独安装，验证错误文件拒绝、暂停字节保留、分开补齐运行库和模型、扩展词典查询和卸载。原始文件位置由 `TestInputs.py` 准备。`transfer` 和 `transfer-python` 分别测试真实 HTTPS 运行库和嵌入式 Python 包的暂停、恢复和后台下载。`fetch-document` 使用独立的 `source/lib/140/network-document` 执行完整 BabelDOC 下载，重跑时会继续已完成的部分。

## 前台手动复测

退出旧的全局监听程序后，在已解锁的测试桌面运行以下两条构建命令。

```powershell
python source/FieldFixtures.py
.\source\Build.cmd field-app
```

打开 `source/lib/140/field/QuickGlossField.exe`，使用 Word 打开同目录的 RTF，Acrobat 打开 PDF，Chrome 或 Edge 打开 HTML。测试版只处理主窗口标题以 `QuickGloss-Field-140` 开头且符合测试文件名格式的指定进程。使用默认极速档，关闭网络翻译、自动复制、托盘、快捷键和设置。为便于观察图标，测试版延长了图标停留时间。

1. 选中 `affinity`，点击橙色图标，核对「亲和力」。
2. 反向拖选 `The study lasted 12 weeks.`，核对数字和方向。
3. 跨行选择两句并点击图标，检查选区完整且浮窗保留。测试窗口显示图标、激活和比对计数。仅记录应用名、时间、长度、方向和固定比对标记。
4. 在 Word 中单击第二句左侧的页边距，核对是否只取了第二句。普通插入点操作不应触发翻译。对跨行手势，请核对实际高亮的文字。
5. Acrobat 若不能通过系统读取选文，先确认 PDF 允许复制。仅在测试窗口勾选 `Acrobat fixture only` 后，重新拖选合成 PDF 的正文，出现图标后按 Ctrl+C 并触发图标。若显示正在取词且复制没有来源窗口，在同一选区再按一次 Ctrl+C。测试程序不会模拟按键。该步骤会替换当前剪贴板内容。
6. 结束后点击 `End test`。测试进程会在 30 分钟后自行退出。此专用程序不进入安装包。

如果无法单独点击图标，可在测试窗口勾选自动回调。约 800 毫秒后会再次检查前台应用和合成文件，再调用同一处理函数。日志单独记录回调事件。这一步无法验证真实点按。交付数据只收录事先登记摘要的本机记录，不会导入后来运行时产生的桌面日志。

## 固定 537 词复测

没有历史原文时可先使用项目内自编的 `Regression537.txt`。这个文件与两篇 CDC 的公开节选、用户以前测试的文章各自独立。按上文准备测试环境，至少完成均衡档的 `gethy` 及内置资源还原，即可在离线环境运行。

```powershell
python source/Replay537.py --round before
python source/Replay537.py --round after --against before
python source/ReplayChecks.py --round after
```

也可为两次运行各追加相同的 `--sample "D:\test\sample.txt"`，指定一份获准使用的本机 UTF-8 文本。以空白划分必须恰好有 537 词。脚本只去除文件头 BOM、首尾空白，统一换行为 LF。测试时核对这一输入的 SHA-256。比较时若内容不一致、前轮文件被改动或本轮名称已有记录，会停止并保留旧记录。请使用新的轮次名，或为另一篇文章另建基线。

两档分别预热，默认每档整篇翻译三次，可用 `--repeat 1` 至 `--repeat 7` 指定次数。预热、首次回传内容及热运行整篇耗时分别显示，使用原有翻译分段与内置词典，关闭个人和扩展词典。复测时应用层不使用结果缓存。保留 CPU、资源与源码摘要、温度和采样配置、未修改模型回复及最终译文。报告为 `source/lib/140/replay537-<轮次>/index.html`，原始数据见同目录的 `replay537.jsonl`。测试期间请勿修改程序、词库或引擎配置。此报告仅供本机比较，不等同于人工质量评估。

脚本不加载应用密钥，不发送原文。文本和原始结果会以明文留在本机，请勿将私有测试资料随程序发布。开发汇编只接纳编号及原文摘要均相符的自编样本，不从个人复测目录收集译文。

## 质量、提示词和盲评

避免同时跑多项速度测试。运行同名测试前备份 `source/lib/140` 中对应的 JSONL 及 `source/lib/130` 的结果表。`--round` 分离日志，部分逐条原始结果使用固定文件名。

```powershell
python source/BenchmarkHy.py --tests speed,prompts,verify --output local-exp-1.jsonl
python source/BenchmarkHy.py --tests prompts,verify --seed 17 --output local-exp-2.jsonl
python source/BenchmarkHy.py --tests temporal,speech,ratios,fractions,ids,ids-check,contrast,confirm,fixed --fixed source/Regression537.txt --output local-exp-3.jsonl
python source/BenchmarkHy.py --tests memory,long-memory --fixed source/Regression537.txt --output local-exp-4.jsonl
python source/CheckBuild.py --round blind-a engine-mozilla samples-mozilla samples-hy3 engine-hy3
python source/CompareSamples.py --output source/lib/140/blind-a/compare
```

`BenchmarkHy.py` 记录模型请求、原始响应、参数、计时和资源。`speed` 会尝试 CPU 和 Vulkan，未准备的 GPU 运行库无法产生 GPU 结果。`Regression537.txt` 是虚构的替代回归样本。历史 CDC 原文尚缺，不可直接比较两次速度。`CompareSamples.py` 对齐四组 300 条双向结果，按固定种子打乱各行，另存顺序表和自动统计。术语来自随附词库，只反映词典回归。评分前应单独保管答案顺序和对应表。

```powershell
python source/Flores.py --prepare
python source/CheckBuild.py --round external flores-mozilla flores-hy3
python source/Flores.py --score
```

[FLORES-200](https://github.com/facebookresearch/flores/tree/main/flores200) 公开基准使用英、简中 devtest，双向各 1,012 条。原始文件、参考译文及派生记录保留在 `source/lib/140/flores`，遵循 CC BY-SA 4.0。报告展示 chrF2++、计时和摘要。该分数不能代替逐条语义审阅。

## 统计量关系复测

在已准备测试引擎和离线资源的项目根目录运行。重新做开发对照时，先在基线工作树运行第一条，在改动中用第二条评估 48 条调试样本，固定方案后在定版工作树运行第三条。用同一份程序运行三次只能检查重复性。命令各自创建带时间的记录，日志的 Record 行给出文件名。

```powershell
python source/CheckBuild.py --round stats-before relations-base
python source/CheckBuild.py --round stats-tuning relations-dev
python source/CheckBuild.py --round stats-frozen relations-final
```

无需重跑模型即可复核交付记录。在项目根目录将测试数据 ZIP 解到一个新的临时目录，进入该目录，以下命令中的 `$src` 指向源码的 source 目录。

```powershell
$runs=Import-Csv -Delimiter ([char]9) -LiteralPath cases/StatRuns.tsv
$base=Join-Path raw $runs[0].file
$final=Join-Path raw $runs[-1].file
python "$src/RelationChecks.py" $base $final --mask validation
python "$src/RelationChecks.py" $base $final
```

遮蔽模式按同句内的固定顺序列出不同译文。可用 `--first 1 --last 12` 分批。正式复核用源码中已有的评分表检查译文摘要。重新运行产生不同译文时，需按原有口径另行评读并保留新旧两份记录。

### 后续轮次和混排样本

在上一步解压的目录中运行以下命令，可从逐次原始记录复核新增的 80、64、32 句和三组混排样本。不需要联网或启动应用。前三个脚本校验原文、输出、摘要和分组，复用原先的逐句评语。FormatChecks 重新统计间距、语言方向、空结果和指定标记。

```powershell
python "$src/TransferChecks.py" .
python "$src/FieldChecks.py" .
python "$src/SubjectChecks.py" .
python "$src/FormatChecks.py" .
```

回到项目根目录可以用当前程序独立重跑。在干净的 PowerShell 会话执行，每次选新的日志目录。前三组语义试验和三组混排试验的原始记录按 UTC 时间另存。单词测试用受控的个人词典，检查三档查词与句内提取，不访问外部 API。

```powershell
python source/CheckBuild.py --round more-a relations-check relations-retest
try {
    $env:QG_CONTEXT_SET = 'fields'
    python source/CheckBuild.py --round fields-a relations-check
    $env:QG_CONTEXT_SET = 'subjects'
    python source/CheckBuild.py --round subjects-a relations-check
} finally {
    Remove-Item Env:QG_CONTEXT_SET -ErrorAction SilentlyContinue
}
python source/CheckBuild.py --round punctuation-a punctuation
try {
    $env:QG_FORMAT_SET = 'independent'
    python source/CheckBuild.py --round mixed-a punctuation
    $env:QG_FORMAT_SET = 'labels'
    python source/CheckBuild.py --round labels-a punctuation
} finally {
    Remove-Item Env:QG_FORMAT_SET -ErrorAction SilentlyContinue
}
python source/CheckBuild.py --round forms-a wordforms
```

### 句内引文、上下文与核对提醒

以下命令在独立的测试目录读取固定样本。每次使用新的轮次名。术语场景依次运行极速和均衡。句内引文只测试极速。核对提醒测试读取给定的原文和候选译文，复用正文检查代码，无需推理或 API。

```powershell
try {
    $env:QG_CONTEXT_SET = 'senses'
    python source/CheckBuild.py --round senses-local relations-check
    $env:QG_CONTEXT_SET = 'freshsenses'
    python source/CheckBuild.py --round senses-other relations-check
} finally {
    Remove-Item Env:QG_CONTEXT_SET -ErrorAction SilentlyContinue
}
try {
    $env:QG_FORMAT_SET = 'references'
    python source/CheckBuild.py --round refs-local punctuation
    $env:QG_FORMAT_SET = 'crossnotes'
    python source/CheckBuild.py --round refs-other punctuation
    foreach ($set in 'diagnoses','diagnoses2','diagnoses3','diagnoses4','filenames','attachments') {
        $env:QG_FORMAT_SET = $set
        python source/CheckBuild.py --round "names-$set" punctuation
        if ($LASTEXITCODE) { throw "Text comparison failed $set" }
    }
} finally {
    Remove-Item Env:QG_FORMAT_SET -ErrorAction SilentlyContinue
}
python source/NotationChecks.py --prepare sample1
try {
    $env:QG_COMPARE_PASSAGES = 'sample1'
    python source/CheckBuild.py --round check-sample1 v140
} finally {
    Remove-Item Env:QG_COMPARE_PASSAGES -ErrorAction SilentlyContinue
}
python source/NotationChecks.py --check sample1
python source/MarkerChecks.py --prepare markers1
try {
    $env:QG_COMPARE_PASSAGES = 'markers1'
    python source/CheckBuild.py --round check-markers1 v140
} finally {
    Remove-Item Env:QG_COMPARE_PASSAGES -ErrorAction SilentlyContinue
}
python source/MarkerChecks.py --check markers1
```

四组病名试验各有 32 句中译英术语检查和 16 个普通对照。依次对应开发 D、转移 T、边界 V、留出 Z。统计时保留每次追加核对的输入与原始回复。另两组文件名测试各用 32 句核对 45 个名称，16 句普通对照用于确认小数、版本号和网址等内容没有随之改变。

以下脚本也能读取解压后的交付测试数据。用含有 `cases`、`raw` 和 `checks` 的目录作为参数。只校验记录时无需安装模型。公开论文的原始译文和提示保存在测试机上。第三方文档的复核只对交付的片段摘要和记录状态重算汇总。

```powershell
$results = '..\validation-data'
python source/InlineChecks.py $results
python source/ContextChecks.py $results
python source/NotationChecks.py $results
python source/MarkerChecks.py $results
python source/DiagnosisAudit.py $results
python source/FileAudit.py $results
```

## 临床双向留出集

```powershell
python -m pip install pyarrow==22.0.0 sacrebleu==2.5.1
python source/ClinicalPairs.py --prepare
python source/CheckBuild.py --round medical paired-mozilla paired-hy3
python source/ClinicalPairs.py --score
```

需要保留首轮输出和匿名评读时，用以下命令在单独的 `biowmt-repeat` 目录复测相同输入。重新运行请选择新的工作副本。测试拒绝覆盖已有译文。

```powershell
python source/ClinicalPairs.py --repeat --prepare
$env:QG_REPEAT_CLINICAL = '1'
python source/CheckBuild.py --round clinical-repeat paired-mozilla paired-hy3
Remove-Item Env:QG_REPEAT_CLINICAL
python source/ClinicalPairs.py --repeat --score
```

`Procedures.tsv` 另列 48 个自编辨析、扩展和非目标句。在更新专业词典前后，从对应的工作副本分别运行 `python source/CheckBuild.py --round proc-a procedures-before` 和 `python source/CheckBuild.py --round proc-b procedures`。两个入口使用同一批样本与翻译逻辑，只区分输出文件。首次结果需要扩充前的词库。同一版连续运行两个入口只能检验复现性。当前摘要可在交付数据包的 `checks/procedure-terms.json` 以及两批原始响应中查阅。`python source/DictionaryAudit.py` 复查 NAER，`DictionaryAudit.base_amendments` 另核验 ECDICT。

使用 [BioWMT20_zh2en 镜像](https://huggingface.co/datasets/higgood/BioWMT20_zh2en) 的固定提交，任务介绍见 [Bawden 等 2020](https://aclanthology.org/2020.wmt-1.76/)。先验证 Parquet 摘要，再按长度、临床和统计关键词筛选，排除实验操作相关词并去重。筛选代码和 127 个行号的校验值在 `ClinicalPairs.py`。按英文和中文分别生成输入，保持两个方向的原始行号对应。行分隔符是 LF，字段中的 Unicode 段落分隔符仍属于该条记录。翻译阶段不注入参考译文。语料的原方向为中译英，英译中为本项目增加的同样本反向评测。两个方向均不参与官方排名。

`source/lib/140/biowmt` 保留逐次模型输入、原始输出和按行结果。镜像未列明再分发许可。应用和报告包只携带复核代码、摘要、抽样行号与统计。chrF2++ 用完整语料计算，并以种子 140 对片段行号同步重采样 2,000 次，报告分差的中间 95% 范围。同篇文章可能出现多行，抽样范围只供观察。

### 发布前用相同语料复测

在已完成两组初测的工作副本内执行。先复制校验通过的语料，再选择发布前的独立输出目录。翻译环节按顺序运行，保持原有盲评不变。已有结果时，请另建工作副本。

```powershell
python source/ClinicalPairs.py --release --prepare
python source/Flores.py --release --prepare
try {
    $env:QG_RELEASE_SAMPLE = '1'
    python source/CheckBuild.py --round medical-release paired-mozilla paired-hy3
    python source/ClinicalPairs.py --release --score
    python source/CheckBuild.py --round general-release flores-mozilla flores-hy3
    python source/Flores.py --release --score
} finally {
    Remove-Item Env:QG_RELEASE_SAMPLE -ErrorAction SilentlyContinue
}
python source/CheckBuild.py --round endurance-release soak
```

上述第一轮的两份评分分别写入 `source/lib/140/biowmt-release` 和 `source/lib/140/flores-release`。最后一条运行约一小时。程序、词表或模型发生变化时，计时差不能单独归因于某一个改动。

以上为发布前的一轮复测。若需保留这一轮并再次测试，将准备和评分命令中的 `--release` 换成 `--final`，把 `QG_RELEASE_SAMPLE` 换成 `QG_FINAL_SAMPLE`，换用新的轮次名。再次测试使用 `biowmt-final` 及 `flores-final`，两次运行的输入和评分器需保持一致。

在已留存前几轮原始结果的机器上，`--latest` 和 `QG_LATEST_SAMPLE=1` 使用独立的 `biowmt-latest` 与 `flores-latest`。不要同时选用其他轮次变量。输入的语言、顺序和摘要与首轮一致。文件已存在时程序拒绝覆盖。

如要用最新程序重新核对两档双向语料，请在单独的终端运行以下命令。`--confirmed` 使用新的 `biowmt-confirmed` 和 `flores-confirmed` 目录，从已核对的首轮原文复制输入。请先确保其他重放变量为空。命令不会提交任何在线翻译请求。

```powershell
python source/ClinicalPairs.py --confirmed --prepare
python source/Flores.py --confirmed --prepare
$env:QG_CONFIRMED_SAMPLE="1"
python source/CheckBuild.py --round local-pair-check paired-mozilla paired-hy3
python source/ClinicalPairs.py --confirmed --score
python source/CheckBuild.py --round local-public-check flores-mozilla flores-hy3
python source/Flores.py --confirmed --score
Remove-Item Env:QG_CONFIRMED_SAMPLE
```

最终记录在每行的 `passageReview` 中保留段落核对提示。`fused` 表示中译英的紧贴词语检查命中。脚本单独保留之前计算的 `review`，便于与旧记录同口径比较。原机的 `--latest` 和 `--confirmed` 两组数据都保留时，报告使用后者评估译文，并逐项核对两轮差异。

### 专业称谓、方法名和译文中的指令

在测试配置中安装可选的均衡档，按上面的步骤准备内置资源，然后从项目根目录执行以下离线测试。该命令不读取用户术语。

```powershell
python source/CheckBuild.py --round wording-local01 scope-terms scope-check scope-counts scope-hy3
```

每组均有 48 条输入。前三组使用极速档，末组使用均衡档。测试用例在 `SpecialtyCases.tsv` 和 `SpecialtyCounts.tsv`，最后一列只用于评分。每条记录包含原文、发给本地模型的内容、每次原始回复、应用显示的译文和实际耗时。结果写到 `source/lib/140/wording-local01`。新运行请使用不同轮次名。核对已交付的多轮数据时，解压 TestData 包并指定其目录运行 `python source/SpecialtyAudit.py ..\testdata`。

### 匿名配对评读

运行 `python source/BlindClinical.py --prepare`，它按种子 140032 取 64 个不重复的句对，每个方向各 32 条。每个方向 A 和 B 各分配 16 次同一引擎，具体排列由系统随机数决定。新试验的顺序会变化。评读前只查看 `source/lib/140/biowmt/review/review.jsonl` 和 `rubric.json`。逐条在同目录以 UTF-8 写入 `notes.tsv`，四列分别是编号、A 等级、B 等级和简短评语，制表符分隔。

每份译文的前两位分别是语义和流畅度，各取 0、1、2，数字越大越好。后缀为量表中的可选错误标记。填完所有记录后再运行 `python source/BlindClinical.py --score`，导出评分和摘要。原始材料只在本机分析。交付的离线报告可直接回放已有评读结果。新评估请另用一份工作目录，避免覆盖原始样本和评分。

## 期刊摘要评阅

```powershell
python source/Journals.py --prepare
python source/CheckBuild.py --round journal-final journals
python source/Journals.py --blind
```

`JournalStudies.tsv` 固定了六个 PMID、DOI、规范化后的摘要长度与 SHA-256。`Journals.py` 从 Europe PMC 的 MED 记录读取摘要，需安装 lxml。还原常规文字、给上标形式的数字引文加方括号，统一空白。两档均预热一次，之后按同序翻译。原始模型调用和程序输出保存在 `source/lib/140/journals.jsonl`。全部只在本机使用。

评阅前只打开 `source/lib/140/journals/review/abstracts.jsonl`。每篇评估三项，在同一目录编辑 `review.tsv`。第二、三列分别填入 A、B 译文对应的三个数字，0 表示错漏，1 表示部分保留，2 表示明确保留。最后一列为简短评语。完成后运行 `python source/Journals.py --score` 揭晓对应档位并验证记录。评分阶段不读取云端接口。报告只收录来源链接、校验值、评分、计时和评语。

### 对比开启与关闭扩展词典

通过同版便携 ZIP 还原内置资源，另将 `Catalog.json` 中的 ECDICT 扩展版原始 ZIP 按原字节放到 `source/lib/130/ecd-extended.part`。程序核对文件大小和摘要。测试临时目录需有足够空间容纳压缩文件和解压后的 851 MB 数据库。运行时不使用个人词典或网络。

```powershell
python source/CheckBuild.py --round my-index01 indexperf
python source/IndexAudit.py --run my-index01
```

`IndexTrials.cs` 只编译进验收程序。查词顺序、首词、命中与计时范围见 `Evidence.md`。存档核对可在任意平台运行 `python source/IndexAudit.py ..\testdata` 并指定已解压的测试数据目录。此时只按原始计时重新计算统计，无需安装扩展词典。

### 词典来源与摘要复测

`python source/DictionaryAudit.py` 在本地检查四部 NAER 的文件摘要、同一中文释义在十行内重复而英文词形不同的情况，以及勘误所指的原始行和索引。候选仅供检查。名单由逐条核查产生，代码不会将所有同义词自动替换。需先按上文重建离线资源和各库的 SQLite 文件。

已有首轮 `journals.jsonl` 时，在单独的 PowerShell 测试进程内设 `$env:QG_JOURNALS_REPLAY='1'` 再运行 `python source/CheckBuild.py --round journal-checked journals`，将生成 `journals-checked.jsonl`。应用不会加载测试样本编号或盲评检查点。`Journals.replay()` 核对两次的输入、注入的术语及未涉及修改的译文。评分仍引用勘误前的首轮结果。若没有历史记录，交付的测试 ZIP 只提供统计和摘要，无法据此恢复受版权保护的原文或重建第一次盲评。

## 版面识别的耗时与内存

备好公开 PDF 和测试用的 BabelDOC 组件后运行。需要 Windows，模型和 PDF 均从本机固定目录读取。每个方案用新的进程，q 允许工作线程空闲时休眠，s 使用空转等待，数字 0 表示由 ONNX Runtime 自动分配。stock 使用原加载器，release 调用实际交付脚本。输出包括逐页检测框和独立计时。

```powershell
python source/LayoutPerf.py --mode panel --round layout-probe --trials stock q4 q6 q8 s6 s8 q0 s0 stock
python source/LayoutPerf.py --mode sample --background --round layout-low --trials stock q4 q6 s6 q8 s8 q0 s0 stock
python source/LayoutPerf.py --mode full --round layout-test --trials stock release release stock
```

## PDF 整栏引文

先按上面的测试步骤还原可选文档组件。然后在存放了测试输入的项目根目录运行以下命令。准备阶段只补齐缺失的公开 PDF，检查时不上传文件或调用任何翻译服务。

```powershell
python source/ReferenceChecks.py --prepare
python source/ReferenceChecks.py --round columns-a
python source/ReferenceOutput.py --inputs columns-a --round render-a
```

`ReferenceChecks.py` 读取固定摘要的四篇主样本与六篇补充论文，使用实际版面模型定位整栏引文。编号、间距、作者、年份和书目字段需同时满足条件。另检查 21 个合成的正反例。`ReferenceOutput.py` 对两篇补充样本的入选页面和一页纯参考文献单独生成纯译文与双语版。只为两个标题提供固定测试译文，其余原样回复。输出位于 `source/lib/140/<轮次>`。这项检查验证布局、标题转发和原位保留，不测语言质量。

整栏像素平均绝对差超过 1 时打印 `REVIEW`。需要查看原件与输出并检查对应字形。对非空白字符序列不同或任一对应字形的起点偏移至少半个排版点的栏，脚本另报错。请结合 `PageChecks.py` 中的 DOI、PMID、arXiv 逐页文字层指标复核。表面字符匹配不表示文献真实有效，也不保证复制、批注或链接均可使用。

## PDF 选页、书签和跳转

本机先按文档测试步骤准备 BabelDOC 及测试所用的 PyMuPDF。下面的额外依赖只供验收使用。在项目根目录运行以下命令，轮次名称应使用新的目录名。

```powershell
python -m pip install reportlab==4.4.10 pypdf==6.21.4
python source/NavigationChecks.py --round selected-a --controls-only
```

测试会通过独立进程处理 4 张不同大小的自制页面，分别选取全文、`1,3`、`2-3` 和 `4`。标题用固定内容替换。另一个解析器检查两种版式中的页码、坐标和链接类型。`bridge/check_navigation.py` 运行保护测试。结果在 `source/lib/140/selected-a/navigation-controls.json`，测试 PDF 在 `source/lib/140/tmp/pdfs/selected-a`。未调用模型或付费接口。

在保有历史输入和完整日志的开发机上，省略 `--controls-only` 还会复核两档各 4 篇论文。使用 `--fast` 和 `--balanced` 指定极速和均衡全文批次。脚本读取每篇论文的请求与答复记录，通过 `bridge/layout_only.py` 按相同输入重新排版，只关闭最后的导航恢复步骤。任何片段、页框、文字层或 100 dpi 渲染像素不一致都会导致失败。发布的测试数据不附论文与译文，记录见 `checks/navigation.json`。

## PDF 分数、上下标和单位

在上述测试环境中准备本地模型和文档组件。测试通过 ReportLab 使用本机 Times New Roman 字库制作样页，仅保存在本地。每次运行请改用新的目录名。在项目根目录执行以下命令。

```powershell
python source/CheckBuild.py --round sy-a scope-symbols
python source/CheckBuild.py --round sy-b scope-symbols-extra
python source/CheckBuild.py --round sy-c scope-symbols-replication
python source/SymbolChecks.py source/lib/140/sy-a initial
python source/SymbolChecks.py source/lib/140/sy-b extra
python source/SymbolChecks.py source/lib/140/sy-c replication
python source/CheckBuild.py --round unit-a scope-measure-split scope-measure
```

每批测试都依次调用极速和均衡，禁用个人和扩展词典。前三批生成原件、纯译文和双语 PDF，分别有 48、24 和 24 行。`SymbolChecks.py` 比对原文与双语左侧、纯译文与双语右侧，打印数量和不同的行。最后一批使用 `SymbolUnits.tsv`，在同版测试程序内先关闭再打开单数量句处理。每条 JSONL 记录包含请求、模型原始回复、应用结果和耗时。不要将模型请求中的临时数值用于分析实际文档。报告的历史快照需要保有各次输出的开发机。

## 阅读片段、标题与格式标记

运行 `python source/CheckBuild.py --round reading-replay fragments`。在同一套可选模型和词典下，两个引擎依次通过实际文档翻译适配器处理 `ReadingFragments.tsv`，不需要 BabelDOC 进程和网络。日志记录本轮唯一的 `fragments-日期-时间.jsonl`。`required` 列不进入推理。模型请求、重试和结果可逐一比对。要比较两个独立轮次，运行 `python source/FragmentEvidence.py --before 旧轮次 --after reading-replay --show all`。同版复测不能替代旧版性能比较。交付的测试数据包已提供两轮实测记录。

## 均衡档的行内公式

```powershell
python source/CheckBuild.py --round formula-local01 scope-formula
python source/FormulaAudit.py <TestData解压目录>
```

第一条命令使用已准备好的测试模型，分别开关均衡档的整句公式翻译，交替顺序运行 60 条自编输入。随后的 24 条网址和文件类型样本使用两个本地档，另有 24 条数学、时间与日常多义词句使用均衡档。测试在独立目录中执行，模拟联网通道并核对请求数为零。目录 `source/lib/140/formula-local01` 包含 120 行的 `formula.jsonl` 和 72 行的 `followup.jsonl`。第二条命令从验收包重算对比表，检查各批次摘要、译文、标记、文件名和评读对应关系。请用新批次名保留原有日志。自编样本不含真实论文原文。

## 扫描专利版式对照

运行 `python source/FormChecks.py --prepare` 按 `FormFixtures.json` 取得额外的 16 份公开 PDF，并逐份检查文件摘要。`python source/FormChecks.py --round forms-36` 用匹配的文档组件读取全部页面，逐项检查题名、摘要、独立图页、原图像素和七个有正文的反例，使用固定测试文字，不向云端发送内容。首轮结果与后续复测分列。`python source/ScanChecks.py --round scan-36` 的控制台输出另存为 `source/lib/140/scan-36.log`。重跑时换未使用的轮次名，报告收集参数为 `--forms` 和 `--scan`。

准备好上述扫描专利和 `PaperFixtures.json` 中的两份专利后，运行 `python source/ColumnChecks.py --round columns-replay`。脚本在已校验的独立文档环境中运行，按两种长度模拟中文回填并检查跨栏顺序、页眉与中央行号。报告使用 `--columns columns-replay`。两份真实专利的旧版 PDF 仅用于这台电脑上的版面回归，测试数据包中的 `checks/column-output.json` 保存文件摘要及对比结果。

## 新增真实研究和关键关系对照

```powershell
python source/Clinical.py --prepare
python source/CheckBuild.py --round independent clinical logicpairs dense-check amounts
python source/BenchmarkHy.py --tests dense --output hy-dense.jsonl
```

`Clinical.py` 从 [CDC MMWR 74(6) 新冠疫苗研究](https://www.cdc.gov/mmwr/volumes/74/wr/mm7406a1.htm)和[流感疫苗研究](https://www.cdc.gov/mmwr/volumes/74/wr/mm7406a2.htm)各提取连续的 537 词正文，按摘要校验。脚本省去小标题，归一化空白并保留段落。来源为美国疾病控制与预防中心。引用这些文章不表示 CDC、ATSDR、美国卫生与公众服务部或美国政府认可 QuickGloss 或这些结果。引擎输出未经 CDC 审核，仅供翻译软件测试。测试结果和原文留在本机。两篇均为新样本，不能代替缺失的历史原文进行同源比较。

`LogicPairs.tsv` 包含 15 对只改变一个关键语义关系的短句。独立读取第四列作为输入，最后一列判定要点仅用于结果复核。测试程序使用虚拟云端传输层，发现调用即报错。`clinical.jsonl` 与 `logicpairs.jsonl` 仅在文件不存在时创建。若要复测，请将前一轮结果和计时文件另存至独立目录。`dense-check` 与 `amounts` 分别用 `Dense.tsv` 和 `Amounts.tsv` 验证数值与单位，两项均不将判定依据传入模型。`BenchmarkHy.py --tests dense` 比较 4 种提示，仅在按摘要还原两篇 CDC 公开文章后运行。

在获得上述公开测试输入后，执行 `python source/CheckBuild.py --round references-a citations` 可检查合并引文识别是否造成误跳过。此测试不加载模型。另用不同轮次运行 `articlepdf` 和 `articlehyfull` 会在开启 `QG_PAPER_TRACE` 时将新增保留段写到隔离目录。重复测试前不用删除旧的 PDF 或输出记录。

完成 `Flores.py`、`ClinicalPairs.py`、`Journals.py` 和 `Clinical.py` 的公开输入准备后，可用 `python source/CheckBuild.py --round breaks-a wordbreaks` 复核断词还原。英文 dev 与 devtest 分别校验。模拟联网请求在进程内完成，不发送文本。用 `python source/CheckBuild.py --round blocks-a fragments` 检查自编的短标题、代号和统计句。如果已有修改前及修改后两轮的日志及其指向的 JSONL，可用 `python source/FragmentEvidence.py --before blocks-a --after blocks-b --show none` 对照结果。完整论文和专利的原始模型回复不进入此套件。

### 重放 CDC 与期刊摘要

完成前述两项输入准备后，可以指定新标签保留旧记录。例如下面两条会生成 `clinical-local01.jsonl` 和 `journals-local01.jsonl`。再次运行时同时更改标签和日志目录。不要同时设置 `QG_JOURNALS_REPLAY`。

```powershell
try {
    $env:QG_REPLAY_CASES = 'local01'
    python source/CheckBuild.py --round passages-local01 clinical
    python source/CheckBuild.py --round journal-local01 journals
} finally {
    Remove-Item Env:QG_REPLAY_CASES -ErrorAction SilentlyContinue
}
```

## 复核模型缓存

在独立目录解压交付的 TestData ZIP，下面以 `..\testdata` 为例。测试取 `evaluate-hy.jsonl` 中原来使用前缀复用的 78 条单请求，按正反两种顺序、开关两种状态分四个独立的进程执行。只改变 `cache_prompt`，四组均关闭历史快照。原始响应和采样参数写入 `source/lib/140`。比较前确认每组的编号集合相同。

```powershell
python source/BenchmarkHy.py --tests prefix --replay ..\testdata\raw\evaluate-hy.jsonl --output prefix-replay.jsonl
```

## 早期报告归档

`Report.py`、`VerifyDelivery.py`、`StartGuide.py`、`LocalReview.py`、`CloudAudit.py` 和 [Evidence.md](Evidence.md) 保留早期 1.40.0 开发阶段的工具与数据格式。其中的完整历史、盲评和本机长文抽查不在本次 Beta 数据包内。请勿将早期的全量测试步骤用于本次交付验证。

### 复现早期报告

```powershell
python source/Report.py --from-zip ..\QuickGloss-1.40.0-TestData.zip --output ..\replay
```

脚本验证数据清单后重建本版交互报告。无需模型、用户配置或网络。测试数据见 [Evidence.md](Evidence.md)。`--build` 用于汇编完整开发历史，包含早期基线和付费测试结果，单次回归不能还原这些历史记录。开发缓存、个人设置、密钥、用户文档及个人词典均不进入源码包。

完整交付目录在同一级放置未改动的 Windows 目录、两个自解压程序、便携 ZIP、原始源码 ZIP、报告 HTML、数据 ZIP 和各自的校验文件。使用 Python 3.11 或更高版本，在配套的原始源码目录执行 `python source/VerifyDelivery.py ..` 可只读核对文件与报告，并验证重放结果。附加 `--write-guide` 可写入中文交付清单。原测试环境中可再加 `--local-samples`，核对 6 份原文、两档的 24 份输出及其原始日志。另对照数据包，核验固定 537 词、自编抽查、CDC、期刊、通用和临床双向测试的记录，在清单中加入本机相对链接。链接依赖这台电脑上的测试目录，复制交付文件时可以单独省略这一选项。使用 `--local-kit` 指定交付根目录内的完整离线组件目录，可逐个检查所有归档并生成对应的本机索引链接。若同级已有原始缓存的本机索引，脚本也会复核对应路径和内容。自解压安装目录里的词库为展开的 SQLite 文件，校验时应选择随便携 ZIP 提供的原始目录。

### 本机使用指南

通过交付检查后，`VerifyDelivery.py --write-guide` 会在交付目录生成 `-交付清单.md` 和 `-Start.html`。网页使用同一份清单里的大小、相对路径和校验值。生成时核对文件存在且路径位于交付目录。页面不嵌脚本或网络资源，只有主动点击上游链接时才会离开本机。选择 `--local-samples` 后会出现指向本机测试记录与 PDF 样本的链接，移动后可能失效。保留这些材料用于本机复核。

### 核对同文云端回复

将 TestData 解压后，在项目根目录执行 `python source/CloudAudit.py <解压目录>`。程序只读压缩包中提供的记录，按编号和完整原文匹配两个本地引擎与 289 份 OpenAI 短句回复，核对提示、回复、时间和评语表中的摘要，再用 14 组内存副本检验缺失、重复、替换和错配。通过表示记录对应，不能证明 AI 对语义的判断准确。无需 API Key。

### 在本机逐句比较公开测试记录

在保有完整开发测试目录时，使用 `--write-guide --local-samples` 另生成仅供本机查看的逐句对照页。程序从验收记录中核验上轮和本轮样本、行号、提示与译文，在开发目录下创建 `source/lib/140/case-review-140/QuickGloss-1.40.0-LocalReview.html` 及校验文件。页面含来自第三方的测试文本，保留在原测试机。程序、源码和 TestData.zip 均不包含此页面。仅将生成器和空模板随源码提供。

可用与主报告相同的隔离浏览器验证复核页。使用明确的新轮次名避免覆盖日志。

```powershell
$env:QG_TEST_REPORT=(Get-Item -LiteralPath 'source/lib/140/case-review-140/QuickGloss-1.40.0-LocalReview.html').FullName
python source/CheckBuild.py --round local-view-01 report
Remove-Item Env:QG_TEST_REPORT
```
