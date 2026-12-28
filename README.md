<p align="center">
  <img src="docs/images/showcase/cover.webp" width="100%" alt="QuickGloss 2.0 Beta · Read more. Translate less. · Windows 划词翻译与双语阅读工具">
</p>

<p align="center">
  <a href="https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta5-windows/QuickGloss-2.0.0-beta5-Windows-Compact.exe"><img src="docs/images/showcase/download.png" width="386" alt="下载 QuickGloss 2.0 Beta 5 · Windows x64 自解压包（.exe，96.9 MiB）"></a>
</p>

<p align="center">
  <strong>可选择<a href="https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta5-windows/QuickGloss-2.0.0-beta5-Windows-Compact.exe">更新到 Beta 5</a>。</strong> 极速、均衡、云端分别缓存划词译文。切回原档时，命中缓存就不用重译。<br>
  缩短了极速划词的等待时间，修复了点击闪电按钮后残留边框的问题。
</p>

<p align="center">
  <a href="https://github.com/hongjunye/QuickGloss/releases/tag/v2.0.0-beta5-windows">发布说明</a>　·　<a href="docs/guide.md">图文指南</a>　·　<a href="#english">English</a>
</p>

**第一次用？** 下载上面这一个文件就够了。双击解压到新文件夹，打开里面的 **QuickGloss.exe**。在浏览器里选中一个英文单词，点旁边的橙色图标就能查词。词典和极速翻译都能离线用。

<details>
<summary>从旧版升级、系统要求和文件校验</summary>

如果还在用 Beta 1 或 Beta 2，建议更新到 Beta 5，以解决部分网页无法导入正文或需要重复登录的问题。

先在托盘退出旧版，保留旧程序目录，备份一份 `%LOCALAPPDATA%\QuickGloss`。用同一个 Windows 账户打开新版，词典、收藏和兼容的设置会沿用。新版请放在新目录里，保留 **QuickGloss.exe** 旁边的 **Resources** 文件夹。[升级步骤](docs/guide.md)

支持 Windows 10 / 11 x64，需要 .NET Framework 4.8。内置浏览器和阅读器导出 PDF 时会用到 Microsoft Edge WebView2。

[Windows 自解压包](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta5-windows/QuickGloss-2.0.0-beta5-Windows-Compact.exe) 尚未签名。可在 PowerShell 用 `Get-FileHash .\QuickGloss-2.0.0-beta5-Windows-Compact.exe` 核对 SHA-256。

```text
92de4b93ca4b6d992e3364e2dbb98af82022aa3c87d3c2aa15e2788212d10166
```

需要手动解压，可用[完整 ZIP](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta5/QuickGloss-2.0.0-beta5-Windows.zip)。两个包选一个即可。[所有文件的校验值](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta5/SHA256SUMS.txt)

</details>

## 对着图读论文

想知道图 4 最下面那一排蓝色代表什么？打开「对照阅读」，把[这篇论文](https://insight.jci.org/articles/view/195917)的 PDF 拖进去，翻到第 9 页。选「分段对照」，点图注旁的「译」。左边保留原图，右边看 **（C）** 就能找到答案。

![QuickGloss 打开 JCI Insight 论文第 9 页，左侧是图 4 的热图和显微图，右侧是 GPT-6.3 Astra 通过 ChatGPT 订阅翻译的图注](docs/images/v2/figure-4.png)

看网页也一样。把[这篇 PLOS Medicine 文章的网址](https://journals.plos.org/plosmedicine/article?id=10.1371/journal.pmed.1004841)粘进「对照阅读」，切到「双语对照」。只想看摘要，就点摘要旁边的「译」。选中一处术语，另一侧对应的文字也会亮起来。

![PLOS Medicine 网页摘要的英文原文和中文译文同时高亮，订阅模型为 GPT-6.3 Astra](docs/images/01-bilingual.png)

网页需要登录时，可以点「浏览器导入」，等正文显示出来再导入。按 **Ctrl+D** 收藏网页，下次按 **Ctrl+Shift+O** 打开收藏夹。

## 看到 affinity，查一下就接着读

在[这篇论文](https://doi.org/10.1080/07853890.2025.2606565)里选中 **affinity**，点一下旁边的橙色图标，就能看到「亲和力」等专业释义。

![在 Annals of Medicine 原文上查 affinity，默认精简卡片只展示专业释义](docs/images/showcase/word.webp)

单词和固定短语先查本地词典，命中就不再请求翻译模型。内置 ECDICT 基础版、QuickGloss 和 Wikidata 生物医学词典，以及 NAER 的医学、药学、生命科学和两岸医学词典。你可以调整顺序，或优先使用大陆常用译名。

比如实验室习惯把 **binding affinity** 译成「结合亲和力」，在「词典管理 → 用户词典」里存一次。以后划词、读网页、看 PDF 和翻译文档都能用到这个译名。

## 划词用本地，读论文用订阅

主窗口的三个档位管划词。打开「基础设置」，就能给对照阅读和文档翻译单独选模型。下面这套设置用内置词典和极速翻译查词，用 ChatGPT 订阅读论文，文档翻译选了 OpenAI 的快速模式。

![主界面和基础设置的场景选项，划词用极速，对照阅读和文档翻译分别选择订阅和 API](docs/images/showcase/models.webp)

| 档位 | 第一次使用 |
| --- | --- |
| 极速 | 划词默认用这一档。内置 Mozilla 增强版，装好就能断网翻译。长句、数字和表格容易漏译，阅读和文档翻译里默认关闭。 |
| 均衡 | 对照阅读和文档翻译默认用这一档。下载 Hy-MT3-1.8B Q4_K_M（约 1.35 GB）和 CPU 运行库（约 28 MB），之后可离线使用。此版暂未启用 GPU。 |
| 云端 | 在主窗口登录 ChatGPT 订阅，或选择 OpenAI、DeepSeek、自定义 API 并配置密钥。支持快速模式的模型旁有闪电，空心表示标准，橙色表示快速。 |

如果已经保存了密钥，手动选相应的服务商和模型，保存即可。只想换一段的模型，可以右键点这一段的「译」。

## 原版 PDF 和分段对照

打开[上面那篇 PLOS Medicine 论文的 PDF](https://journals.plos.org/plosmedicine/article/file?id=10.1371/journal.pmed.1004841&type=printable)，跳到第 3 页。要看原来的排版，点「查看原版」。核对长句时，切到「分段对照」，每段英文和中文就会排在一起。

![第 3 页的分段对照，采用 OpenAI GPT-6 Luna 快速模式](docs/images/05-pdf-paragraphs.png)

[图文指南](docs/guide.md)里还有第 7 页的表格、第 11 页的图注，以及收藏、标记和导出的步骤。

## 把译文打印出来

**保存读过的段落**　按 **Ctrl+E** 导出，已有译文会按 A4 重新排版。未翻译的段落不会自动补译。也可以存成 `.qgloss`，下次打开接着读。

**做一份双语 PDF**　打开「文档翻译」，按提示安装可选组件 BabelDOC。一次可以拖入几份文件。页码填 `1,3-5` 就只翻第 1、3、4、5 页，留空翻全文。选「双语对照」或只输出译文。翻好后打开生成的 PDF，按 **Ctrl+P** 打印。

<p align="center">
  <img src="docs/images/v2/queue.png" width="53%" alt="选择 PDF、引擎、页码和输出目录">
  <img src="docs/images/v2/cost.png" width="44%" alt="确认前查看预计用量和 API 费用">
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

[发布说明](https://github.com/hongjunye/QuickGloss/releases/tag/v2.0.0-beta5-windows) · [图文指南](docs/guide.md) · [随版离线指南](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta5/QuickGloss-2.0.0-beta5-Guide.html) · [验证记录](docs/verification.md) · [构建说明](source/BUILD-OFFLINE.md) · [原版源码包](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta5/QuickGloss-2.0.0-beta5-Source.zip)

QuickGloss 自有代码保留 [MITNC-1.0](LICENSE)。第三方代码和资源保留各自的许可及署名。请阅读[第三方声明](ThirdParty.txt)、[词典和模型来源](source/Resources.md)、[独立 PDF 适配器源码和许可](source/bridge)和[文档组件说明](source/Babel.notices.md)。

**论文示例**　[Annals of Medicine 划词选段](https://doi.org/10.1080/07853890.2025.2606565) © 2025 Miyuki Niisato et al.，[JCI Insight 图 4](https://doi.org/10.1172/jci.insight.195917) © 2026 Steve D. Guzman et al.，以及 [PLOS Medicine 论文](https://doi.org/10.1371/journal.pmed.1004841) © 2025 Miguel Á. González-Gay et al.，按 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) 节选、重排，添加机译或高亮。截图保留模型原始译文，账号和路径为演示数据。划词、主窗口和文档翻译示例使用程序的半透明界面，背景按展示尺寸重新排版并模拟了系统模糊效果。

## English

[Download QuickGloss for Windows x64](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta5-windows/QuickGloss-2.0.0-beta5-Windows-Compact.exe) · [English quick start](docs/guide.md#english) · [Build from source](source/BUILD-OFFLINE.md)

QuickGloss translates between English and Chinese on Windows. Select a word for an offline definition, read a paper with the translation next to each paragraph, or export a bilingual PDF. The download includes dictionaries and the fast offline engine. Choose a separate engine for each workflow.

Beta 5 is an optional update. QuickGloss now keeps a separate cache for each translation tier. Switching back to a cached translation avoids a repeat request. This release also reduces startup time for fast offline translations and removes the lingering outline after you click the lightning button.
