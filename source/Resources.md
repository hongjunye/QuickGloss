# QuickGloss 离线资源说明

QuickGloss 自有代码沿用 MITNC-1.0。第三方代码、模型、词典、字体、数据和其他资源各自保留原许可证及署名要求。MITNC-1.0 的附加限制不适用于第三方作品。独立的 BabelDOC 适配脚本遵循其随附的 AGPL-3.0-only。在线服务受各服务商条款约束。

ChatGPT 订阅登录采用 [OpenAI 本机授权流程](https://developers.openai.com/siwc/token-sharing-open-source)。专业词条的肿瘤分期用语参考[国内诊疗规范](https://xhyxzz.pumch.cn/cn/article/doi/10.12290/xhyxzz.2023-0315)与 [NCI 分期说明](https://www.cancer.gov/types/colorectal/hp/colon-treatment-pdq)。

QuickGloss 原创代码遵循 MITNC-1.0。下列第三方资源分别遵循原作者的条款。sources.json 记录取得资源的地址与校验值。

- [Mozilla Firefox Translations 公开模型](https://github.com/mozilla/translations) 采用 MPL 2.0。英中及中英两组模型、词表与词汇短名单由 Mozilla 发布。本版使用的原始压缩文件地址及 SHA-256 见 `sources.json`。可按该表获取并解压核对。
- [BergamotTranslatorSharp 0.7.0](https://www.nuget.org/packages/BergamotTranslatorSharp/0.7.0) 由 Freeesia 发布。QuickGloss 使用其 Windows x64 原生库。MPL 2.0 正文见 `mpl.txt`。可从 [NuGet 元数据记录的源码提交](https://github.com/Freeesia/BergamotTranslatorSharp/tree/e084db279f0d4314b31c7730cfc61ab03f235604) 获取对应源码及构建说明。获取源码时按该提交递归检出 [bergamot-translator 子模块](https://github.com/browsermt/bergamot-translator) 及其依赖。
- ECDICT 基础数据由 Linwei 等贡献，采用 MIT，见 ecdict.license。https://github.com/skywind3000/ECDICT
- 國家教育研究院（NAER）四套术语表的署名和来源见下方「國家教育研究院資料顯名聲明」。
- Wikidata 社区贡献的结构化实体标签，采用 [CC0 1.0](https://www.wikidata.org/wiki/Wikidata:Licensing)。通过 [Wikidata Query Service](https://www.wikidata.org/wiki/Wikidata:Data_access) 按疾病、解剖、细胞、基因、蛋白质和药物相关标识筛选。使用实体自身的英文和中文标签，未抓取关联数据库中的定义。保留原有种子，补充 [WHO 国际非专利名称属性](https://www.wikidata.org/wiki/Property:P2275) 和 [ATC 编码属性](https://www.wikidata.org/wiki/Property:P267) 对应实体，经简繁转换、部分地区用语映射及同名同译合并，13,473 个实体整理为 13,461 条。来源中保留 Q 编号，可在 https://www.wikidata.org/wiki/Q8285 等页面核对。筛选范围、查询模板和原表校验值见 Wikidata.snapshot.json。这些标签未逐项经医学专家校订。
- [Drugs@FDA 数据文件](https://www.fda.gov/drugs/drug-approvals-and-databases/drugsfda-data-files) 的产品名称、活性成分和申请号用于名称识别。按申请号、产品编号关联 Products 和 MarketingStatus，取状态 1 和 2。数据文件日期 2026-12-21，匹配 27,034 组编号，另有 3 组未能关联。归一化后得到 4,583 个产品名，排除部分歧义词后添加到索引。快照参数及校验值见 FDAproducts.json。未收录说明书或剂量建议。
- QuickGloss 维护 163 条基础通用名、1,054 条项目对照、35 条补充核心名关联、184 条商品名、325 条中英制剂名和 507 条药企名（含别名）。新增药企条目中有 161 条直接采用或简化自 Wikidata 的中英文标签，来源中保留 Q 编号。以 [倍利妥的中文公告](https://www.prnasia.com/story/301732-1.shtml) 为例，商品名和通用名分开显示。中文对照属于翻译词表，不能代表 FDA 官方译名或某一市场的上市许可。名称与商标归相应权利人所有。
- 项目对照中 245 条使用[《中国药典》2025 年版二、三部目录](https://yjj.sh.gov.cn/qtgzwj/20250325/5006e28fe749459a8f63d47e1eb0c140.html)核对中文写法，61 条对照[参比制剂目录](https://mpa.shaanxi.gov.cn/ztzl/ypzcgl/fzyyzxpj/)中的中英文名称，12 条与 Wikidata 同一实体中英文标签一致，其余 736 条由项目整理。另从上述目录核对 325 组制剂名称及 37 组商品名称（其中 3 条与既有商品名重叠），只保留名称及批次编号。中文拼写符合目录不能证明英译对应。来源页号、批次与链接见 PharmaSources.json。FDA 申请号仅关联美国原始记录。项目译名未经逐条药学审校，请保留英文原名核对。
- 构建用 OpenCC 词表及 opencc-python-reimplemented 0.1.7，Apache 2.0，参见 opencc.txt 和 https://github.com/BYVoid/OpenCC 。
- 可选模型与 llama.cpp CPU 运行库单独获取，各自的版本、许可及来源见模型管理页。模型下载与使用受各自条款约束。

名称索引对部分盐型和带四字母后缀的生物制品补充关联信息。此类结果保留完整英文名称，标出盐型或核心名。保留后缀的原因可参见 [FDA 生物制品命名指南](https://www.fda.gov/regulatory-information/search-fda-guidance-documents/nonproprietary-naming-biological-products-guidance-industry)。同一核心名不能用于推断商品名、药品等效性或可互换性。对于复方和多配方记录，按原数据分别列出各成分。

## 國家教育研究院資料顯名聲明

下列四項開放資料由國家教育研究院依[政府資料開放授權條款第 1 版（Open Government Data License）](https://data.gov.tw/license)向公眾釋出。使用者得在遵守該條款各項規定的前提下利用這些資料。資料來源不表示提供機關推薦本產品或認可其譯名。

| 提供機關 | 首次上架日期 | 開放資料名稱與來源 | 2026 年使用的資料快照及 SHA-256 前 16 碼 |
| --- | --- | --- | --- |
| 國家教育研究院 | 2015-05-28 | [國家教育研究院-醫學學術名詞](https://data.gov.tw/dataset/15460) | `medicine.csv` · `513771c58cdf1be1` |
| 國家教育研究院 | 2015-05-28 | [國家教育研究院-藥學學術名詞](https://data.gov.tw/dataset/15462) | `pharma.csv` · `d860186c98646246` |
| 國家教育研究院 | 2015-05-11 | [國家教育研究院-生命科學學術名詞](https://data.gov.tw/dataset/15213) | `life.csv` · `d8d00e504e1e5fee` |
| 國家教育研究院 | 2015-07-07 | [國家教育研究院-兩岸對照名詞-醫學學術名詞](https://data.gov.tw/dataset/15314) | `cross.csv` · `242feb13d93913eb` |

日期依各資料集的上架紀錄。資料頁未列單獨的發行版號，因此以檔案摘要識別版本。各筆快照的原始下載位置和完整校驗值見 `sources.json`。源碼包對應文件為 `source/Offline.lock.json`。

QuickGloss 对结果做了简繁转换、地区术语映射和索引整理，原始名称可在来源中核对。另对医学表第 3251、3252、3255、4792、5933、10573、30500 条的简体释义加了本地勘误，词卡来源显示勘误标记与记录号。勘误由 QuickGloss 维护，未改动上游文件。

### 大陆常用译名和语境选择

默认启用「优先使用大陆常用译名」。个人词条先于内置词典，手动排序仍然有效。新配置先查 QuickGloss 专业词典和 NAER 两岸医学对照，再查 NAER 医学、药学、生命科学与 Wikidata 生物医学精选，最后查 ECDICT。两岸对照的 885 条记录采用原表的「中國大陸譯名」字段。

其他词库使用本地对照表 `Mainland.tsv`。每次生成时以来源、英文原词和简化后的原释义为条件，避免把单个字的替换扩大到不相关的词义。1,849 条匹配规则涉及 1,702 个不区分大小写的英文索引词，其中 NAER 医学 1,352 条、生命科学 168 条、药学 121 条，Wikidata 208 条。词卡详情保留原始来源与用语。关闭该选项后，局部地区用词映射停用，独立勘误和用户词条仍保留。

- enzyme、hemoglobin 和 gene expression 默认显示为酶、血红蛋白和基因表达。疾病与免疫系统名称可对照[国家卫健委的诊断标准](https://www.nhc.gov.cn/wjw/s9493/201901/2cabb8783e58455181756d3bb70f6924/files/1739782064864_24274.pdf#page=4)和[湖南省卫健委的专业用语](https://wjw.hunan.gov.cn/xxgk/gzdt/dfxx/202207/t20220725_27566506.html)。
- 肿瘤分期中的 N 按区域淋巴结理解。用语对照 [NCI 的 TNM 定义](https://www.cancer.gov/publications/dictionaries/cancer-terms/def/tnm-staging-system)与[国家卫健委的分期资料](https://www.nhc.gov.cn/yzygj/c100068/202204/0c1f7d3aca0545abbeb02030ce255930/files/1732863054755_83603.pdf#page=70)。血栓炎症的中文写法见[中华脑血管病杂志综述](https://zhnxgbzz.cma-cmc.com.cn/CN/10.11817/j.issn.1673-9248.2023.06.001)。
- prevalence 在疾病语境中常指患病率。涉及[快餐摄入调查](https://pmc.ncbi.nlm.nih.gov/articles/PMC12809606/)及[吸烟行为指标](https://www.chinacdc.cn/jksj/jksj04/202506/P020250616403576918910.pdf#page=3)时，可根据限定词表达为比例或吸烟率等，另见[中国疾控中心周报的英文研究](https://weekly.chinacdc.cn/en/article/doi/10.46234/ccdcw2025.124)。其他参考资料包括[低出生体重率的定义](https://www.nhc.gov.cn/ewebeditor/uploadfile/2018/05/20180510155541214.pdf#page=10)和[世卫组织对亲密伴侣暴力调查的表述](https://www.who.int/zh/news-room/fact-sheets/detail/violence-against-women)。
- [Andiroba 油的来源](https://pmc.ncbi.nlm.nih.gov/articles/PMC5954914/)与[印楝](https://lyj.hunan.gov.cn/tslm_71206/lykp/syjs/201512/t20151227_2617410.html)不同。词典保留 Andiroba 这个名称，neem oil 译作印楝油。

以上资料用于辨析词义。项目维护的是短词条和适用条件，未将参考网页或论文全文作为词库分发。语境判断可能有误，特别是多义缩写或同一段中出现多种含义时，请核对原文。

### 医学词条的本地校订

英译中时，QuickGloss 将 risk ratio 和 relative risk 译为“相对风险”，hazard ratio 译为“风险比”，odds ratio 译为“比值比”。这样能在同一张表里区分 RR、HR 和 OR。参见 [Cochrane 系统综述手册第 6 章](https://www.cochrane.org/authors/handbooks-and-manuals/handbook/current/chapter-06) 对累计风险与事件瞬时发生风险的说明。中文文献对“风险比”的用法有差异，反向翻译时不会仅凭这个词强制选用 RR 或 HR。个人词典中的译法优先。

科室、职称和具名方法的译名由项目按英语的常见等义写法整理。词典收录 330 条科室和人员名称及 160 条统计、测量和分析用语。科室名称用于通用译法，不能替代具体机构公布的全名。科室与专科的区别参考[福州市外办的医疗卫生双语用语](https://fzwb.fuzhou.gov.cn/zwgk/zcwj/202407/P020250106539938522698.pdf#page=143)。统计检验名称可对照 [NIST 的正态性检验说明](https://www.itl.nist.gov/div898/handbook/prc/section2/prc213.htm)，一致性界限可对照 [Bland 与 Altman 的方法比较论文](https://pubmed.ncbi.nlm.nih.gov/10501650/)。未将网页、论文段落或外部表格打包为词库。

本版给 QuickGloss 专业词典补充了 120 条手术与检查名称，覆盖切开、切除、造口、内镜检查、活检和移植等。词条及中文表达由项目整理。构词参考 [MedlinePlus 的手术与诊断词根](https://medlineplus.gov/appendixa.html)，部分近似概念对照 [NCI 的 laparotomy](https://www.cancer.gov/publications/dictionaries/cancer-terms/def/laparotomy)、[laparoscopy](https://www.cancer.gov/publications/dictionaries/cancer-terms/def/laparoscopy)、[pneumonectomy](https://www.cancer.gov/publications/dictionaries/cancer-terms/def/pneumonectomy) 和 [MSD 诊疗手册的中文用法](https://www.msdmanuals.cn/professional/Gynecology-and-Obstetrics/Approach-to-the-Gynecologic-Patient/Gynecologic-Diagnostic-Tests-and-Procedures)。仅保留名称，未复制定义。各词条未逐一经过专业译审。

ECDICT 两处勘误按基础版 CSV 去掉表头后的记录号列出。扩展版出现相同原词和原释义时也会使用修正，保留来源。第 538821 条 pneumotomy 对照[魁北克法语办公室术语库](https://vitrinelinguistique.oqlf.gouv.qc.ca/fiche-gdt/fiche/26529522/pneumotomie)修正为肺切开术。第 709901 条 trabeculectomy 依[国际眼科杂志的双语对照](https://gjyk.ijournals.cn/gjykcn/article/abstract/201302003?st=article_issue)和 [MSD 眼科学](https://www.msdmanuals.cn/professional/eye-disorders/glaucoma/primary-open-angle-glaucoma)修正为小梁切除术。ECDICT 使用英文索引，反向查词由其他支持中文索引的词库提供。

仅当词典来源、英文原词和原索引释义同时一致时，程序才使用 `DictionaryErrata.tsv` 中的本地译名。原词典、用户词条及其他来源的同义词不变。NAER 原始文件的链接及 SHA-256 可在 `sources.json` 查到。NAER 勘误适用于两个方向的查词，并应用于英译中相关词组。以下资料用于辨析术语，未将网页内容收入词典。

- 3251、3252 原释义与相邻的结核词条相同。按[中耳上鼓室及隐窝解剖](https://www.imaios.cn/cn/e-anatomy/anatomical-structures/cavitas-tympani-1557901296)及[耳科文献的用法](https://pmc.ncbi.nlm.nih.gov/articles/PMC5829304/)，分别采用上鼓室粘连、上鼓室疾病。
- 3255 采用摩擦杂音。[Pschyrembel 术语对照](https://www.pschyrembel.de/Reibeger%C3%A4usch/K0JLF)。
- 4792 的“緩衡溶液”按[教育百科的中英术语对照](https://pedia.cloud.edu.tw/Entry/Detail/?search=%E6%B6%B2&title=%E7%B7%A9%E8%A1%9D%E6%BA%B6%E6%B6%B2)和 ECDICT 采用“缓冲溶液”。
- 5933 采用脑脊液，30500 采用体重减轻。参考《默沙东诊疗手册》的[脑](https://www.msdmanuals.cn/home/brain-spinal-cord-and-nerve-disorders/biology-of-the-nervous-system/brain)及[非自愿的体重减轻](https://www.msdmanuals.cn/home/special-subjects/nonspecific-symptoms/involuntary-weight-loss)。
- 10573 采用睑赘皮，与内眦赘皮分列。参考 [EyeWiki](https://eyewiki.aao.org/Epiblepharon) 和[两种情况并存时的眼科研究](https://pmc.ncbi.nlm.nih.gov/articles/PMC8956697/)。

## 单独下载的资源

- llama.cpp CPU b13638，MIT，https://github.com/ggml-org/llama.cpp/releases/tag/b13638 。运行库包自带 LICENSE 文件。
- [腾讯 Hy-MT3-1.8B-GGUF](https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF) 使用官方 Q4_K_M 文件。[许可证](https://github.com/Tencent-Hunyuan/Hy-MT3/blob/main/LICENSE.txt) 为 Apache 2.0。来源、镜像、长度和 SHA-256 在 Catalog.json 中。下载时保留原文件，未再次量化。
- ECDICT 扩展版来自 [1.0.28 SQLite 发布包](https://github.com/skywind3000/ECDICT/releases/tag/1.0.28)。按 [仓库许可](https://github.com/skywind3000/ECDICT/blob/master/LICENSE) 保留版权声明和 MIT 正文。原始发布包、解压后的索引分别做 SHA-256 校验。词典可能涉及第三方汇编内容，不据此对所有原始释义的单独商业许可作保证。
- 文档组件从各上游取回 229 个锁定文件。详见 [Babel.notices.md](Babel.notices.md) 和 [Babel.lock.json](Babel.lock.json)。主程序安装包提供独立过滤脚本的可编辑源码、协议与 [AGPL 3.0 正文](bridge/LICENSE)，不含 Python、BabelDOC、MuPDF、布局权重或字体包。
- 紧凑安装器用 [7-Zip LZMA SDK](https://www.7-zip.org/sdk.html) 26.06 的 C# 公有领域解码器。其来源和 SHA-256 见源码包的 source/Setup/README.md。

### 分发核对

QuickGloss 主程序保留仓库原有的 MITNC-1.0 许可。目录内有独立权利声明的资源不因与主程序同包而改用该许可。MPL 组件的源文件由上游提供，见上述版本和下载记录，QuickGloss 未改动原生库。提交再分发前应保留源代码获取方式、原许可及署名。NAER 数据注明提供机关和简繁、地区用词等加工情况。Wikidata 的 CC0 仅涵盖所取结构化标签。药品名称、品牌及原始公开资料的权利归属按各自来源处理。

独立进程和 JSON 管道用于隔离依赖及文本传递，不能单凭这一设计认定组合分发符合 AGPL。主程序的附加许可限制不能覆盖 AGPL 程序。公开再分发或提供网络服务前应核定作品边界、对应源码提供义务及商业许可需求。本版提供[适配器源码与许可](https://github.com/hongjunye/QuickGloss/tree/v2.0.0-beta1/source/bridge)和[完整源码包](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta1/QuickGloss-2.0.0-beta1-Source.zip)。

## 图片表格识别

完整包的 Resources/Ocr 目录包含 Tesseract 5 和 Leptonica 1.82.0 的 x64 运行库，以及 tessdata_fast 4.1.0 的英文及简体中文数据和许可。资源不可用时尝试已安装的 Windows 本地 OCR。应用不会在识别时下载组件或上传图片。

开发环境可执行 `python source/OcrAssets.py` 恢复资源。构建完整包时也会逐项验证 SHA-256 并补齐缺少的文件。源码内的 OcrAssets.py 列出了下载地址和校验值。
