<p align="center"><img src="docs/images/logo.png" width="80" alt="QuickGloss"></p>

<h1 align="center">QuickGloss 2.0 Beta</h1>

<p align="center"><strong>🎉Read more. Translate less.</strong></p>

<p align="center">Windows 划词翻译 · PDF 与网页对照阅读 · 双语文档输出</p>

<p align="center">
  <a href="https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta1/QuickGloss-2.0.0-beta1-Windows-Compact.exe"><b>下载 Windows 紧凑包</b></a>　·　
  <a href="https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta1/QuickGloss-2.0.0-beta1-Windows.zip">完整 ZIP</a>　·　
  <a href="docs/guide.md">图文指南</a>　·　
  <a href="docs/guide.md#english">English</a>
</p>

QuickGloss 是给 Windows 用的中英翻译工具。读论文时，可以把原文留在左边，哪一段没看懂，就在右边翻哪一段。

![使用 Astra 6.3 订阅读真实论文，原文与译文同时高亮选中的术语](docs/images/01-bilingual.png)

想试试上面的效果？打开「对照阅读」，粘贴[这篇 PLOS Medicine 论文的网址](https://journals.plos.org/plosmedicine/article?id=10.1371/journal.pmed.1004841)，切到「双语对照」，点摘要旁的「译」。如果手头有 PDF，直接拖进去。

## 下载和升级

Windows 10 / 11 x64 用户下载[紧凑包](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta1/QuickGloss-2.0.0-beta1-Windows-Compact.exe)（约 96.8 MiB）或[完整 ZIP](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta1/QuickGloss-2.0.0-beta1-Windows.zip)（约 120.6 MiB）都可以。解压到新文件夹，双击 **QuickGloss.exe**。记得保留旁边的 **Resources** 文件夹。

从旧版升级，请先在托盘退出旧程序。保留原来的文件夹，再备份一份 `%LOCALAPPDATA%\QuickGloss`。用同一个 Windows 账户打开新版，原有词典、收藏和兼容的设置都能接着用。[图文指南](docs/guide.md)第 1 节有详细步骤。

本版未签名，下载后请核对 [SHA-256](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta1/SHA256SUMS.txt)。系统需要 .NET Framework 4.8。内置浏览器和阅读器导出 PDF 时会用到 Microsoft Edge WebView2。

## 先查一个词

选中 **affinity**，点选区旁的橙色图标。只看「亲和力」就够了，可以继续往下读。想知道怎么念，或者看看它在日常英语里还有哪些意思，点「展开」。

<p align="center">
  <img src="docs/images/v2/word.png" width="40%" alt="affinity 简明释义">
  <img src="docs/images/v2/expanded.png" width="40%" alt="展开后的专业释义、音标与通用释义">
</p>

单词和固定短语会先查本地词典，查到就不再请求模型。内置 ECDICT 基础版、QuickGloss 和 Wikidata 生物医学词典，以及 NAER 的医学、药学、生命科学和两岸医学词典。可以按自己的习惯调整顺序，或优先使用大陆常用译名。

比如想把 **binding affinity** 统一译成「结合亲和力」，到「词典管理 → 用户词典」里存一次。之后划词、读网页、看 PDF 和翻译文档都能用到。

## 划词用本地，读论文用订阅，怎么设？

| 场景 | 在哪里选 | 初始档位 |
| --- | --- | --- |
| 划词翻译 | 主界面 | 极速 |
| 对照阅读 | 基础设置 → 场景使用 | 均衡 |
| 文档翻译 | 基础设置 → 场景使用，也可在任务窗口设为默认 | 均衡 |

<p align="center">
  <img width="44%" src="docs/images/08-settings.png" alt="主界面三档">
  <img width="48%" src="docs/images/v2/scenes.png" alt="对照阅读用订阅，文档翻译用 API">
</p>

先到「云端」登录 ChatGPT。回主窗口选「极速」并保存，再到「基础设置」把「对照阅读」改成「云端 → ChatGPT 订阅」。只想临时换个模型，点划词浮窗底部的档位，或者右键点阅读器里这一段的「译」。

- **极速**用内置的 Mozilla 增强版，装好就能离线翻译。长句和表格容易漏译，所以默认只用来划词。
- **均衡**用 Hy-MT3-1.8B Q4_K_M，第一次需下载约 1.35 GB 的模型和约 28 MB 的 CPU 运行库。装好后能离线使用。本版暂未启用 GPU。
- **云端**可以选 ChatGPT 订阅、OpenAI、DeepSeek 或自定义 API。模型旁的空心闪电表示标准，橙色表示快速。**订阅额度用完会暂停，不会自动改用付费 API。** 已存过密钥，手动选相应服务商和模型，保存即可。

## 同一篇论文，两种读法

打开[原始 PDF](https://journals.plos.org/plosmedicine/article/file?id=10.1371/journal.pmed.1004841&type=printable) 的第 3 页。选「查看原版」，可以在原页上查词，也方便对着图表看译文。

![原版 PDF 保留版面，右侧是选中段落的译文](docs/images/04-pdf-original.png)

再切到「分段对照」。每段英文和中文排在同一行，核对长句方便些。往后翻到第 7 页可以查表，第 11 页可以单独翻译图注。

![同一篇 PDF 的分段视图，采用 OpenAI Luna 快速模式](docs/images/05-pdf-paragraphs.png)

网页版可以从目录跳到某个小节，按图号找插图。网站需要登录时，用「浏览器导入」，等正文显示出来再导入。按 **Ctrl+D** 收藏网页，**Ctrl+Shift+O** 打开收藏夹，下次接着读。

## 想要一份双语 PDF？

**已经译过的段落**，在阅读器里按 **Ctrl+E** 就能导出。文字会按 A4 重新排版，没译的段落不会自动补译。也可以存成 `.qgloss` 文件，留到下次打开。

**想保留原来的版面**，打开「文档翻译」，按提示安装 BabelDOC。可以一次拖入几份 PDF。页码填 `1,3-5` 就只翻第 1、3、4、5 页，留空翻全文。默认生成双语 PDF，也可以只要译文。

<p align="center">
  <img src="docs/images/v2/queue.png" width="54%" alt="加入 PDF，选择引擎、页码和输出目录">
  <img src="docs/images/v2/cost.png" width="43%" alt="确认前查看费用和更新价格">
</p>

用云端时，先点「预估用量」。确认前可以看订阅用量或 API 费用，OpenAI 和 DeepSeek 的参考价格也在这里更新。只有自定义 API 可以手填单价。

## 使用前请留意

- 翻译保密文件建议选本地模型。云端会收到待译文字、相关术语和必要的上下文。用本地档读网页时，原网站和插图仍需联网访问。
- 分享 `.qgloss` 文件前请检查内容，里面可能包含原始 PDF、元数据和个人词条。
- 扫描件、跨页表格、复杂分栏和个别图注可能识别有误。请对照原文核实数字、公式和结论。[反馈问题](https://github.com/hongjunye/QuickGloss/issues)时请遮住密钥、账户和私人信息。

## 贡献者

- [@hongjunye](https://github.com/hongjunye)　项目作者与维护者
- [@codex](https://github.com/codex)（[OpenAI](https://github.com/openai)）　协助编写代码、测试和使用指南

## 源码与许可

[发布说明](RELEASE-2.0.0-beta1.md) · [图文指南](docs/guide.md) · [离线 HTML](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta1/QuickGloss-2.0.0-beta1-Guide.html) · [验证记录](docs/verification.md) · [构建说明](source/BUILD-OFFLINE.md) · [完整源码包](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta1/QuickGloss-2.0.0-beta1-Source.zip)

QuickGloss 自有代码保留 [MITNC-1.0](LICENSE)。第三方代码和资源保留各自的许可及署名。请阅读[第三方声明](ThirdParty.txt)、[词典和模型来源](source/Resources.md)、[独立 PDF 适配器源码和许可](source/bridge)和[文档组件说明](source/Babel.notices.md)。

论文示例 © 2025 Miguel Á. González-Gay et al.，[PLOS Medicine 22(12), e1004841](https://doi.org/10.1371/journal.pmed.1004841)，依据 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) 节选、重排、添加翻译及高亮。示例译文来自实际模型，截图中的账户和路径为演示数据。

## English

QuickGloss is a Windows English–Chinese translator for reading papers, web articles and PDFs. Select a word for an offline definition, compare paragraphs side by side, or create a bilingual PDF. Each workflow can use its own engine. Local translation works offline after installation. A ChatGPT subscription and a paid API are separate choices. QuickGloss pauses when subscription usage runs out.

[Download the beta](https://github.com/hongjunye/QuickGloss/releases/tag/v2.0.0-beta1) · [English quick start](docs/guide.md#english) · [Build from source](source/BUILD-OFFLINE.md)
