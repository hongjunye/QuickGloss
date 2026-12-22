# QuickGloss

Windows 桌面划词翻译和中英对照阅读器。选中一句话，点橙色图标查看译文。读整篇文章时，可以把原文拉宽，保留更小的译文栏作参考。

**Windows 10 / 11** · .NET Framework 4.8 · [使用手册 / User guide](README.txt) · [MITNC-1.0](LICENSE)

![网页双语阅读，原文占约三分之二，译文逐段对应](docs/images/01-bilingual.png)

## 开始使用

1. 解压 Windows 版压缩包，运行 `QuickGloss.exe`。程序无需安装，当前版本未签名。也可以[从源码构建](#从源码构建)。
2. 点「预览」离线体验直译和意译。实际翻译需要自己的 API 密钥，选好服务商和模型后点「保存并启用」。
3. 在支持取词的应用里选中文字，点橙色图标。读文档时，从设置页打开「PDF 翻译器」，拖入 PDF、粘贴网址或导入复制的正文。

| 直译 | 意译 |
| --- | --- |
| ![直译预览](docs/images/02-literal.png) | ![意译预览](docs/images/03-extended.png) |

在浮窗中切换模式只影响当前选文。下次划词会使用设置里的默认模式。

## 读 PDF

原版视图保留图片和排版。滚动任意一栏都能连续跨页，点击原文段落可定位译文，双击英文单词可划词。关闭「同步滚动」即可分别浏览。

![PDF 原版保留插图和图注，选中 distant 后显示橙色划词图标](docs/images/04-pdf-original.png)

需要逐句核对时，点「分段对照」。拖动中线可调整栏宽和字号，双击恢复等宽。扫描件需先做 OCR，复杂分栏和表格可能影响提取顺序。

![同一份 PDF 切换到分段对照](docs/images/05-pdf-paragraphs.png)

## 读网页

网页默认单栏显示。悬停在段落上点「译」即可对照阅读。若网站需要登录或验证，请在「浏览器导入」中自行完成，再导入有权访问的正文或打印版 PDF。内置浏览器需要 Microsoft Edge WebView2 Runtime。

| 原文阅读 | 浏览器导入 |
| --- | --- |
| ![网页原文阅读及目录入口](docs/images/06-article.png) | ![内置浏览器、系统浏览器和粘贴正文入口](docs/images/07-browser-import.png) |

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

可选的 `test browser` 使用本地页面测试浏览器导入。`test gallery` 可重新生成上面的 9 张界面截图，使用项目自带的示例文章、插图和译文，无需登录或调用翻译 API。

```powershell
.\source\Build.cmd test browser
.\source\Build.cmd test gallery ..\docs\images
```

## 许可

QuickGloss 源码按 [MIT + NO CLAUDE（MITNC-1.0）](LICENSE) 公开。该许可排除了 Anthropic 等条款中列明的主体，允许其他符合条件的使用者在遵守条款时商用。分发时须保留许可声明及排除条款。第三方依赖适用[各自的许可](ThirdParty.txt)。
