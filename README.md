<p align="center"><img src="docs/images/logo.png" alt="QuickGloss" width="84"></p>
<h1 align="center">QuickGloss</h1>
<p align="center">Windows 划词翻译 · PDF 与网页双语阅读</p>
<p align="center">
  <strong><a href="https://github.com/hongjunye/QuickGloss/releases/latest/download/QuickGloss-Windows.zip">直接下载 Windows 版（ZIP）</a></strong>
  · <a href="https://github.com/hongjunye/QuickGloss/releases/latest">v1.18.1 版本说明与校验文件</a>
  · <a href="README.txt">使用手册 / User guide</a>
</p>

选中一句话，点橙色图标查看译文。读整篇文章时，拖动中线即可调整原文与译文的比例，字号随栏宽变化。双击中线恢复等宽。

![Cell 网页的中英双语阅读与可调分栏](docs/images/01-bilingual.png)

## 开始使用

1. 在 Windows 10 / 11 上解压下载的 ZIP，运行 `QuickGloss.exe`。程序需要 .NET Framework 4.8，无需安装，当前版本未签名。
2. 点「预览」离线体验直译和意译。实际翻译需要自己的 API 密钥，选好服务商和模型后点「保存并启用」。
3. 在支持取词的应用里选中文字，点橙色图标。读文档时，从设置页打开「PDF 翻译器」，拖入 PDF、粘贴网址或导入复制的正文。

| 直译 | 意译 |
| --- | --- |
| ![直译预览](docs/images/02-literal.png) | ![意译预览](docs/images/03-extended.png) |

在浮窗中切换模式只影响当前选文。下次划词会使用设置里的默认模式。

## 更新 QuickGloss

在设置底部，点版本号右侧的「检查更新」。有新版时点「更新并重启」，程序会从 GitHub 下载对应版本的 Windows 包，校验 SHA-256 和程序版本，替换 EXE 并自动重启。请先保存设置，读完当前文档后关闭阅读器。

- **保留设置和已保存的 API 密钥**。更新不会改写当前 Windows 账户的加密配置。仅本次有效的密钥会在重启时清除。
- 只在你点击时检查。更新请求不携带密钥、文档或选文。更新需要程序目录可写，旧版会在该目录保留为 `.bak`。
- **从 v1.17 或更早版本升级**时，请先从托盘退出旧版，解压新版 ZIP 后运行 `QuickGloss.exe`。之后就可以在设置中更新。

## 读 PDF

左侧保留原页排版和插图，右侧显示译文。两边可以连续跨页滚动。关闭「同步滚动」后，可以把左侧的图和右侧的图注单独对齐。

![PDF 原版阅读，左侧第 6 页的图 2 与右侧图注译文](docs/images/04-pdf-original.png)

双击英文单词可划词，点「分段对照」可逐段核对。扫描件需先做 OCR，复杂分栏和表格可能影响提取顺序。

![PDF 分段对照，论文标题与摘要](docs/images/05-pdf-paragraphs.png)

## 读网页

打开网页后可单栏阅读，也可切到「双语对照」。图片右侧显示图注。英文图注点「译成中文」，中文图注点「译成英文」，再点一次即可切回原文。单独翻译图注不会改变正文布局。

![图注完整显示在图片右侧](docs/images/06-article.png)

「目录与插图」可以按章节或原图号跨页跳转。点击图片可放大，按 Esc 返回正文。

![浏览器导入后的图号导航和图注译文](docs/images/07-browser-import.png)

遇到登录或验证页面，请用「浏览器导入」，完成验证后再导入有权访问的正文。内置浏览器需要 Microsoft Edge WebView2 Runtime。已存在于网页中的折叠图注可直接读取。如果网站只在点击时才加载图注，请先展开再导入。

<sub>论文界面示例取自 Wang 等发表于 <i>Cell</i> 的<a href="https://www.cell.com/cell/fulltext/S0092-8674(26)01012-3">原文</a>及其 PDF，<a href="https://doi.org/10.1016/j.cell.2026.08.039">DOI 10.1016/j.cell.2026.08.039</a>。原文与图片权利归原权利人所有，不适用项目代码许可。截图中的译文用于界面演示，未调用在线翻译服务。</sub>

## 服务与隐私

| OpenAI 或 DeepSeek | 自定义接口 |
| --- | --- |
| ![选择翻译服务、语言方向和模型](docs/images/08-settings.png) | ![配置兼容 Chat Completions 的 HTTPS 接口](docs/images/09-custom.png) |

- PDF 在本机解析。打开网址会请求网页及其配图。开始翻译后，所选范围的文字会发给你配置的服务商，可能产生 API 费用。请勿提交敏感内容。
- 勾选「加密保存密钥」会使用当前 Windows 账户加密本地凭据。关闭后，密钥仅在当前会话中使用。
- 取词失败时的 Ctrl+C 备选方式会覆盖剪贴板，可在设置中关闭。

## 从源码构建

在 Windows 的 PowerShell 中，从仓库根目录运行以下命令。首次构建会从 NuGet 获取固定版本的依赖并校验 SHA-256。生成的单文件程序位于仓库根目录。

```powershell
.\source\Build.cmd
.\source\Build.cmd test
```

可选的 `test browser` 使用本地页面测试浏览器导入。`test gallery` 用项目自带的示例文章和插图生成 9 张测试截图，无需登录或调用翻译 API。论文原文件不随仓库分发。

```powershell
.\source\Build.cmd test browser
.\source\Build.cmd test gallery "$env:TEMP\QuickGloss-gallery"
```

发布正式版时，使用 `v主版本.次版本.修订号` 标签，与程序的前三段版本号一致。上传 `QuickGloss-Windows.zip` 和同名的 `.sha256` 文件。ZIP 根目录应包含 `QuickGloss.exe`。校验文件为一行十六进制 SHA-256、两个空格及文件名 `QuickGloss-Windows.zip`。运行 `.\source\Build.cmd test release` 可联网验证最新正式版的下载和校验，不安装或运行下载的文件。

## 许可

QuickGloss 源码按 [MIT + NO CLAUDE（MITNC-1.0）](LICENSE) 公开。该许可排除了 Anthropic 等条款中列明的主体，允许其他符合条件的使用者在遵守条款时商用。分发时须保留许可声明及排除条款。第三方依赖适用[各自的许可](ThirdParty.txt)。
