# QuickGloss 2.0 Beta

🎉Read more. Translate less.

**v2.0.0-beta1 · Windows 10 / 11 x64 · 中英互译**

读英文论文时，遇到一个词，划一下就能查。碰到绕口的长句，可以只翻这一段。想把图和图注一起印出来，选好页码就行。

**[下载 Windows 紧凑包](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta1/QuickGloss-2.0.0-beta1-Windows-Compact.exe)**　[完整 ZIP](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta1/QuickGloss-2.0.0-beta1-Windows.zip)　[图文指南](https://github.com/hongjunye/QuickGloss/blob/v2.0.0-beta1/docs/guide.md)　[离线指南](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta1/QuickGloss-2.0.0-beta1-Guide.html)　[English](https://github.com/hongjunye/QuickGloss/blob/v2.0.0-beta1/docs/guide.md#english)

![使用 ChatGPT 订阅读 PLOS Medicine 论文，同一术语在两侧高亮](https://raw.githubusercontent.com/hongjunye/QuickGloss/v2.0.0-beta1/docs/images/01-bilingual.png)

## 第一次用

紧凑包和 ZIP 选一个。解压到新文件夹，双击 **QuickGloss.exe**，保留旁边的 Resources。试着在浏览器里选中 **affinity**，点橙色图标。查词和极速翻译都不用登录。

从旧版升级，请先在托盘退出 QuickGloss，备份 `%LOCALAPPDATA%\QuickGloss`，原来的程序目录也先留着。用同一 Windows 账户打开新版，程序会沿用个人词典和收藏，把兼容的 1.x 设置另存到 2.0。如果之前用过 2.0，就接着用已有的设置。

## 这次能多做些什么？

- **读论文**　打开「对照阅读」，粘贴[这篇文章的网址](https://journals.plos.org/plosmedicine/article?id=10.1371/journal.pmed.1004841)或拖入[原始 PDF](https://journals.plos.org/plosmedicine/article/file?id=10.1371/journal.pmed.1004841&type=printable)。试试在第 3 页切换原版和分段对照，第 7 页看表格，第 11 页翻译图注。
- **接着上次读**　按 Ctrl+D 收藏网页，Ctrl+Shift+O 打开收藏夹。按 Ctrl+E 可以把已有译文和标记保存下来。
- **翻译几页或几份 PDF**　在「文档翻译」里按提示装好 BabelDOC，拖进文件，页码填 `3,7,11`。想翻全文就留空。默认输出双语 PDF，也可以只要译文。
- **给术语定个译名**　在用户词典里存一次，划词、阅读和全文翻译都能用。内置词典支持大陆常用译名和自定义排序。

![在 PDF 原页上查词，右侧同步阅读译文](https://raw.githubusercontent.com/hongjunye/QuickGloss/v2.0.0-beta1/docs/images/04-pdf-original.png)

## 模型在哪儿换？

主窗口管划词，默认用随程序安装的 Mozilla 极速翻译。对照阅读和文档翻译在「基础设置」里分开选，默认都用均衡。第一次用均衡需要下载 Hy-MT3 和 CPU 运行库。两个本地档装好后都能离线翻译。

「云端」里可以登录 ChatGPT 订阅，或使用 OpenAI、DeepSeek、自定义 API。**订阅用完会暂停，不会自动用付费 API。** 已经存过密钥，切到相应服务商，选模型再保存即可。橙色闪电代表快速模式。翻整份文档前，可以先看预计用量和费用。

## 下载前请留意

- 这版还没签名。请核对 [SHA-256](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta1/SHA256SUMS.txt)。发布页里的词典、Mozilla 和 bridge 分包供修复或构建使用，普通安装不用单独下载。
- 系统需要 .NET Framework 4.8。内置浏览器和阅读器导出 PDF 需要 WebView2。本版暂未启用 GPU 推理。
- 遇到复杂分栏、跨页表格、公式和扫描件，建议对照原件检查。云端翻译会发送待译文字和相关术语，保密文件请用本地模型。

[完整源码](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta1/QuickGloss-2.0.0-beta1-Source.zip) · [构建方法](https://github.com/hongjunye/QuickGloss/blob/v2.0.0-beta1/source/BUILD-OFFLINE.md) · [验证记录](https://github.com/hongjunye/QuickGloss/blob/v2.0.0-beta1/docs/verification.md) · [提交问题](https://github.com/hongjunye/QuickGloss/issues) · [第三方声明](https://github.com/hongjunye/QuickGloss/blob/v2.0.0-beta1/ThirdParty.txt)

论文示例取自 [González-Gay 等，PLOS Medicine，2025](https://doi.org/10.1371/journal.pmed.1004841)，© 2025 González-Gay et al.，[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)。截图节选原文并增加中文机译和标注。QuickGloss 自有代码保留 MITNC-1.0。第三方作品保留各自许可。[独立 PDF 适配器源码与 AGPL-3.0-only 许可](https://github.com/hongjunye/QuickGloss/tree/v2.0.0-beta1/source/bridge)。
