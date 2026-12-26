# QuickGloss 离线安装包

两个解压程序都是 x64 WinForms 应用，使用 .NET Framework 4.8。先在目标父目录内建临时子目录，写完并验证后再改名。保留已有文件夹和旧版程序。解压无需联网、管理员权限和系统服务，不会修改或复制个人资料。

## 生成和检查

在项目根运行 `source\Build.cmd` 和 `python source/Package.py`。下面假设已经生成便携 ZIP 和相邻的 `.sha256`。脚本拒绝覆盖已有安装包。试制其他版本时可以将 `Package.py --preview` 指向新目录，后续命令使用那个目录的 ZIP。

```powershell
$zip = '..\QuickGloss-2.0.0-beta1-Windows.zip'
$old = '..\QuickGloss-1.30.1-Windows-r15.zip'
python source/FilterChecks.py
python source/OcrChecks.py --round ocr-storage
python -m pip install numpy==2.3.5
python source/WeightChecks.py --round model-size
python source/DictionaryChecks.py --round dictionary-storage
python source/ProfileChecks.py $old $zip --round test-profile
python source/Compact.py $zip
python -m pip install bsdiff4==1.4.4
python source/Compact.py $zip --upgrade-from $old
python source/VerifyPackage.py $zip --upgrade-from $old --round verify-first
```

若要复核解压器，可运行 `FilterChecks.py`，它使用真实解码源文件，覆盖实际资源、重叠字节、截断和异常输入。没有旧版时，生成紧凑包后运行 `python source/VerifyPackage.py $zip --round verify-full`。检查内容包括文件一致性、英中和中英原生进程、SQLite 索引和初始偏好。测试在核对摘要后启动解压目录里的 QuickGloss.exe，双向各做一次批量翻译和单句重复，检查断开输入后是否正常退出。测试原文在 `ComponentTests.cs` 中，不读取个人配置。每个验证批次用独立的轮次名。

`ProfileChecks.py` 从已核对的旧版 ZIP 与本机构建的新版 ZIP 分别读取程序文件，在临时目录启动三个独立测试进程。仅调用程序集内与设置、个人术语及收藏有关的数据读写代码，所有密钥都是测试用的虚构值。只对自己信任的软件包运行此项测试。三阶段记录在 `source/lib/140/<轮次>/profile-roundtrip.json`。无旧版 ZIP 时可跳过该项。

## 静默解压参数

- 完整包使用 `--extract "D:\Apps\QuickGloss-full"`。
- 升级包使用 `--extract "D:\Apps\QuickGloss-new" --from "D:\Apps\QuickGloss-1.30.1-Windows-r15"`。第二个路径也可指向原始 r15 ZIP。
- 目标必须是尚未创建的本地文件夹。退出码 0 表示成功，1 表示提取或验证失败，2 表示参数无效。

## 完整包

- `Compact.py` 将同版 ZIP 中的词典还原为原始 SQLite 文件。直接使用只读索引，首次查词无需在个人目录再存一份数据库。
- `PackFilters.py` 对分词词表、词法短表、原生模块和 SQLite 叶页做可逆变换。词法短表按编号频次分组，保存逆映射、行长和分组差值。原生模块的相对分支地址按所在位置做可逆预处理，所有候选位置均跳过完整的操作数字节，避免重叠。数据库按列组织数据，词头记录共同前缀长度和 ASCII 大小写，词形按与词头的公共部分编码，释义和音标按字符频率建立码表。小于等于 8 MiB 的数据库可额外复用反向索引中逐字节相同的字段。仅允许回填到已读页，检查边界和待写区域。保留空闲区、溢出页、索引顺序和原始长度。`RestoreData.cs` 恢复原始字节。
- OCR 使用 Tesseract 的 [traineddata 分段信息](https://github.com/tesseract-ocr/tesseract/blob/5.2.0/src/ccutil/tessdatamanager.h)和[词图格式](https://github.com/tesseract-ocr/tesseract/blob/5.2.0/src/dict/dawg.h)。仅把 LSTM 词图中的字符、节点边界与链接分开存储。连续节点的链接由位置恢复，共用后缀的链接使用局部编号，其余边保留目标差值。其余文件段不变。不能无损变换或节约空间时保留普通 LZMA 压缩。`OcrChecks.py` 核对原文件摘要，再用安装程序的实际 C# 代码还原两个文件，并测试跨字节编号、截断和取消。
- `Weights.cs` 对已识别的量化字节矩阵按行列统计，用 rANS 无损编码。构建机器安装 NumPy 时，`WeightGroups.py` 会把大型嵌入矩阵中相似行的公共偏移量存成两到三张小表，另存每个位置的完整字节差值。构建时轮流调整各张表的偏移量和行号，共 12 轮。按剩余字节值的幅度给行和列加权，减少少数大幅度位置对分组的影响。稀疏分组的偏移量向 0 收缩。每个字节的最终差值另存，整数舍入只影响压缩率。解压只有整数加法，无需 NumPy。缺少 NumPy 时可跳过 `WeightChecks.py`，打包器自动使用未分组的无损编码。元数据和普通文件使用 LZMA。每个模型构建时做往返比对。只有编码程序定义 `QG_ENCODER`。不改动模型精度或推理参数。
- 每个数据段都有长度、压缩前后的 SHA-256 和解码方式。`Setup.cs` 恢复每个文件并校验。未知格式使用普通 LZMA。

## r15 升级包

编译升级包时通过 `QG_UPGRADE` 排除首次安装专用的模型、词表和数据库解压代码。升级包优先建议使用同级的 `QuickGloss-1.30.1-Windows-r15` 目录或原始 ZIP。可更改来源，也可以将 ZIP 拖进旧版路径框。原始 ZIP 的 SHA-256 为 `0922eb56ca8d267191136041d3b1d1f9c39f81c7dc00a453a627f972825fec7e`。

`SourceAssets.cs` 只读取指定的 33 个源文件，逐个核对长度与 SHA-256，绝不加载或运行旧版程序。直接复用 29 个 Mozilla、OCR、词典及许可和来源文件，词典从旧归档恢复为 SQLite。从 r15 程序、QuickGloss-quick.zip 里的 quick.db、README.txt 和 Resources/Notices/README.md 重建四个有变动的文件。升级包自带主程序许可和独立 PDF 过滤器许可。差异流将对应区间的逐字节差值、位置变动和新增字节分开存储，安装时检查所有读写边界，逐个验证完整的旧版摘要和新版摘要。其余说明与 PDF 过滤器源码由升级包提供。升级结果与紧凑完整包的 42 个文件逐字节一致。缺少原版文件时使用完整包。拒绝旧目录下的子目录、已有目标、符号链接或目录联接、网络路径、损坏数据和错误的 ZIP。

两种安装器都从已经校验的新程序中还原三个原样嵌入的说明与清单文件。仅读取编包时确认的字节区间，写出前还会单独校验文件摘要。

## 许可

仅制作升级包时需要 [bsdiff4 1.4.4](https://pypi.org/project/bsdiff4/1.4.4/) 做构建时字节对齐。该模块按 [BSD 条款](https://github.com/ilanschnell/bsdiff4/blob/master/LICENSE) 提供，安装器使用自己的 C# 解码实现，成品不含该模块或其源码。

安装器使用 Igor Pavlov 的 [7-Zip LZMA SDK 26.06](https://www.7-zip.org/sdk.html) 中的公有领域 C# 解码文件，保留上游注释。[官方发布档](https://github.com/ip7z/7zip/releases/download/26.06/lzma2606.7z) 的 SHA-256 为 `1d9da340870b12712e9068be178a4436fbad785486b62aed6e2aa88ea1e3bb65`。主程序、可选资源和 PDF 过滤器分别按各自许可处理。校验摘要用于检查文件内容。本次本地交付没有代码签名。
