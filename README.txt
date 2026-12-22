QuickGloss 1.20.2   |   Windows 10/11   |   English ⇄ 简体中文

检查更新
• 在设置底部点「检查更新」，有新版时点「更新并重启」。下载过程中可以取消。更新前请先保存设置、关闭阅读器。
• 仅在你点击时访问 GitHub Releases，不发送 API 密钥或选文。校验压缩包的 SHA-256、程序名称和版本后，自动替换 EXE 并重启。
• 已保存的配置和密钥保留在当前 Windows 账户中。未勾选「加密保存密钥」的密钥只在本次运行中有效。
• 请将程序放在有写入权限的目录，旧版会留在同目录的 .bak 文件中。要恢复时先从托盘退出，再将备份改名为另一个 .exe 文件运行。
• v1.17 及更早版本需要先从托盘退出，手动解压运行一次新版，之后就能在设置中更新。

PDF 翻译器和网页对照阅读
1. 启动 QuickGloss.exe，点设置顶部的「PDF 翻译器 ↗」。如果应用已在托盘中，单击托盘图标或再运行一次 EXE 即可打开设置。
   如果旧版正在运行，新版阅读器内仍可划词。要更新其他应用的划词功能，请先从托盘退出旧版，再启动新版。
   在网页正文、图注、PDF 原页和右侧译文中拖选文字，点选区旁的橙色图标即可翻译。划词不会改动整段译文或剪贴板。
   PDF 原页还可以双击英文单词。单击仍定位段落。请在一页内选择有文字层的内容，扫描图片需要先做 OCR。
2. 点击「打开文件」或拖入 PDF、QuickGloss 文件。打开网页时，粘贴网址并按回车。已复制文章时，点首页的「粘贴正文」。
   网页默认单栏阅读。鼠标移到段落上可翻译该段，开始翻译会自动切到双栏。用「双语对照」和「原文阅读」切换，已有译文会保留。
   「目录与插图」可分别按章节、图号跳转，支持跨页定位。单击图片放大，Ctrl + 滚轮缩放，Esc 返回。
   配图右侧显示图注。英文图注点「译成中文」，中文图注点「译成英文」。再次点击可切回原文，已翻译的内容可反复查看。
   单独翻译图注不会切换阅读模式。整页、全文翻译仍使用设置中的语言方向，已翻译的图注会跳过。
   可以读取网页中已提供的折叠图注。若图注要点击后才从网站加载，请在内置浏览器中展开它，再点「导入正文」。
   论文阅读时，标题下合并显示期刊、日期和作者。对于支持的论文页面，下载入口、推荐文章和文末参考资料会被过滤。
   需要参考文献、补充材料或原始排版时，点「原网页 ↗」用浏览器查看。一般网页连续阅读，超过 240 段时分批显示。
   「打开网页」直接向网站及图片服务器请求 HTML 和正文配图，不携带翻译服务密钥，不执行网页脚本，也不使用浏览器登录状态。
   每页前 20 张配图自动加载，其余点击加载。单张图片上限 10 MB。部分格式或受限图片可能无法显示。翻译时只发送文字。
   如果网站返回 HTTP 401、403 或验证页面，可以选择浏览器导入。遇到正文不全或需要脚本加载的网页，也可直接点「浏览器导入」。
   • 选择「打开内置浏览器」，核实窗口上方显示的网站地址，亲自在网站上完成验证或机构登录。订阅内容仍需相应权限。
     内置浏览器使用 WebView2 私密窗口，允许网站脚本运行，独立于常用浏览器。关闭后再次打开可能需要重新登录。
   • 确认正文已经显示，再点「导入正文」。浏览器会尝试加载延迟显示的插图，已加载的配图随正文保留。
     导入窗口只在内存中暂存图片响应，缓存总量上限 32 MB，跳转或关闭时清除。阅读器只保留正文配图，未取得的图片会再按原网址加载。
     遇到图片缺失时，在内置浏览器里滚到这张图，等图显示后再导入。站点未授权、格式不支持或图片过大时仍可能无法显示。
     需要保留图文时，等图片加载完成再点「按 PDF 导入」，使用网站的打印版式。网站可能会在打印时隐藏图片或改变布局。
   • 如果常用浏览器已经登录，或网站不支持内置浏览器，点「系统浏览器 ↗」。复制可阅读的正文，回到此处点「粘贴正文」。
     该选项仅导入纯文字，保留非空行。已经复制好正文时，不用填网址也可以点「浏览器导入」再粘贴。
     也可从常用浏览器下载 PDF 或打印并另存为 PDF，拖入翻译器。以上方式均需遵守网站的使用条件。
3. 点击右上角的齿轮，在「翻译设置」中选择服务商、模型、语言方向和直译或意译，保存后生效。打开文档不会自动请求翻译。
   选择「译」「翻译本页」或「翻译全文」。进度显示在工具栏中。所选范围内的文字会逐段发送到已保存的翻译服务，可能产生 API 费用。
   PDF 文件及页面图像留在本机。请只翻译有权发送的内容。
4. PDF 默认左侧显示原页和图片，右侧按标题和段落连续阅读。待翻译时显示重排的原文，翻译后原位显示译文。
   鼠标移到右侧段落上，点击「译」可单独翻译。悬停可高亮对应段落，点击原页中的文字可定位到译文。
   程序会尝试合并断行、断词和同一页内的跨栏续句。论文的页码、出版信息和部分署名信息只留在左侧原页。
   默认开启「同步滚动」。在任一侧往下滚动即可接着读下一页，往上滚动可回看上一页。两栏在同一位置跨页。
   译文比原页长时，左侧原页会放慢滚动。跨栏或图表特别密集时，段落位置可能有偏差。
   页码随阅读位置更新。「翻译本页」翻译点击时页码框所示的页面。单独点「译」只会翻译所点的那一段。
   程序会在本地预加载相邻页面，滚动本身不会请求翻译。快速拖动滚动条跳到远处时，原页图片可能需要片刻加载。
   取消勾选可以分别滚动。点「分段对照」可切换到两栏文字逐段对齐，点「查看原版」返回。长段落会分次请求并合并显示。
   点页码两旁的箭头或输入页码并回车可以跳页。Ctrl+O 选择 PDF，Ctrl+L 定位网址框，A− 和 A+ 调整文字大小。
   双栏阅读时，向右拖动中线可放大原文、缩小译文，向左拖动则相反。PDF 原页和图片随栏宽等比缩放。
   双击中线恢复等宽。也可以按 Tab 选中分隔条，用左右键微调，按回车复位。同一阅读窗口会记住栏宽比例。
5. 点击「停止」后再点本页或全文翻译会跳过已完成的段落。失败的段落可以单独重试。
   同一文档中，翻译设置相同且原文完全一致的段落或长段分片可复用已完成的译文，最多缓存 1,024 条。失败或停止后重试时可以接着翻译。
   独立的纯数字、网址和 DOI 可直接原样显示。句子中的数字、单位、网址和引文随正文一起翻译。
   PDF 和未收藏网页的译文只保留在当前窗口内存中，切换文档、关闭窗口或改变服务商、模型、语言方向或翻译模式会清除旧译文。
6. 支持不超过 160 MB 的未加密 PDF 和不超过 6 MB 的静态 HTML。复杂排版、跨页段落和表格的阅读顺序可能有偏差。
   纯扫描件请先进行 OCR。内置浏览器需要 Microsoft Edge WebView2 运行时，无法启动时仍可通过常用浏览器粘贴正文或打开本地 PDF。

收藏、最近访问和记号笔
• 点星标（Ctrl+D）收藏网页，可编辑标题、关键词和分类。点书签图标（Ctrl+Shift+O）按分类浏览、搜索或编辑。移除收藏时会删除本机保存的该篇译文和标记。
• 在收藏夹点「最近访问」。默认保留最近成功打开的 5 个网址，只记链接，重复打开移到最前面。输入 0 到 100，按回车或离开输入框生效。0 清空并停用记录。可逐条移除或全部清空。
• 收藏和历史记录保存在 %LOCALAPPDATA%\QuickGloss\Favorites，不加密。网址可能带有查询参数。旧版加密收藏仍可在原账户下读取，下次保存时使用新格式。已保存的 API 密钥仍单独使用 Windows 账户加密。
• 重开收藏会恢复正文、译文和标记，插图需联网加载。「翻译全文」只补缺段。点击 ↻ 会按当前设置重译已有译文的段落，可能计费。每段成功后才替换旧译文。
• 选词后点黄色记号笔。默认只标记选中侧。在字号旁勾选「智能匹配」后才同步标记，设置自动保存。相同术语和已配对词组优先本地匹配。其他情况可能会发送本段原文和译文给服务商，额外消耗 Token。选中已有标记可擦除。
• 智能匹配支持数量、修饰语和缩写，例如 150 多种 TCE 和 12 种已获批 TCE。开启后重开收藏，可在本机补配缺失的标记，收窄能确认边界的过长标记。仍有歧义时，选中未配对标记，点链接图标，再在同段另一侧选词并点链接图标。

导出与分享
• 点顶部导出按钮或按 Ctrl+E，选择 PDF 或 QuickGloss，再选择双语对照或仅原文。只导出当前已有结果，未翻译的段落不会发起请求。网页插图仅导出已加载部分。两种格式均保留已读取的图号和图注。旧收藏缺少图注时，请先展开图注再重新导入。仅原文会去掉 QuickGloss 译文和译文侧标记。
• PDF 导出的图号和图注统一使用浅灰底。用本版打开网页导出的 .qgloss，图片旁的图注也显示为浅灰底。
• PDF 使用 WebView2 在本地重新排版，保留选中文字和高亮。本地 PDF 按提取出的正文排版，不含原页图像。
• QuickGloss 分享文件（.qgloss）可在 1.20.0 或更高版本中通过「打开文件」或拖放打开。原文为 PDF 时，分享文件包含完整原 PDF 及其元数据。请只分享有权提供的内容，文件未加密。在分享文件上继续修改后，请重新导出保存。

PDF and web reader
• Click PDF 翻译器 in Settings. Drop a local PDF or paste an HTTP(S) address.
  Select one paragraph, the current page or the entire document for translation.
  The reader uses the provider, model, language and translation mode last saved in Settings.
  Only the requested text goes to your API provider, which may charge for use.
  PDF parsing and page previews run locally. Opening a URL requests HTML and inline
  figures from the site and its image hosts. Images are not sent for translation.
• Select text in a web paragraph, figure caption, PDF page or translation, then
  click the orange icon. This uses the popup and leaves the clipboard and
  document translations alone. On PDF originals, double-click an English word
  or drag across text on one page. A text layer is required.
• Drag the divider right to enlarge the source and reduce the translation, or left
  to do the reverse. PDF pages scale to fit. Double-click for equal widths. With
  the divider focused, use the arrow keys to adjust and Enter to reset. The split
  is kept until you close the reader.
• Web pages start in single-column reading mode. Translating a paragraph opens
  paired columns. Click 原文阅读 to switch back. Use 目录与插图 to jump to a
  section or figure, even on another page. Click an image to enlarge it. Esc returns.
  A figure's caption appears on the right. Translate it in place, from English
  to Chinese or Chinese to English, then switch back without a new request.
  Full-page translation uses the saved direction. Collapsed captions already in
  the page are included. If a website loads a caption only on demand, expand
  it in the built-in browser before importing the article.
  Some publishers' reference lists and site controls are omitted. Open 原网页 to see them.
• For HTTP 401, 403, verification or script-rendered pages, choose 浏览器导入.
  The embedded private WebView2 browser runs site scripts independently of your
  usual browser. Check the site address and complete verification or sign-in
  yourself. Only import articles you have permission to access and use.
  When the article is visible, choose 导入正文 for paragraphs or 按 PDF 导入 for
  the site's print layout. The import window temporarily caches image responses
  in memory (up to 32 MB per navigation). The reader keeps matching article
  figures after the browser closes. If a figure is missing, wait until it is
  visible in the private browser and import again.
  If your site requires a regular browser, copy the article and use 粘贴正文
  for plain text, or save a PDF and drop it into the reader.
• PDFs open with the original layout and images on the left. On the right, text
  is reflowed into paragraphs and replaced in place by translations. Hover over a
  paragraph and click 译 to translate it. Some author and publication details
  appear only on the original page. Click a paragraph in the PDF to locate it. Scroll either
  side to read continuously across page boundaries. The page number follows your
  reading position. 翻译本页 translates the page selected when you click it.
  Nearby pages load locally. Scrolling never starts translation.
  Clear 同步滚动 to scroll independently, or click 分段对照 for paired text.
  Stop and resume to skip completed rows. The reader reuses up to 1,024 completed
  text segments within the same document and translation settings. Standalone
  numbers, URLs and DOIs can pass through locally. Text within sentences stays intact.
  Unsaved results stay in memory until you close the reader, change documents
  or switch the translation settings.
• Star a web page (Ctrl+D) to edit its suggested title, folder and keywords.
  Open the bookmark library with Ctrl+Shift+O to filter, search, edit or remove it.
  Open 最近访问 to see recent links. Keep 0 to 100 URLs (default 5). A zero
  limit clears and disables history. History never caches translations.
  Favorites, marks and URLs are stored locally without encryption. Previously
  encrypted favorites can still be read and convert on the next save. Saved
  API keys remain separately protected by Windows. Images reload from their site.
  Regular translation fills gaps. The refresh icon retranslates completed
  paragraphs, replacing each previous result only after a successful response.
• Select words and click the yellow pen. Enable 智能匹配 beside the font controls
  to pair new highlights across columns. The switch persists. When local matching
  fails the app may send that paragraph and its translation to your provider,
  which can incur fees. Select the counterpart and click the link to pair manually.
  Local matching handles plural acronyms, counters and short modifiers. To pair an older
  highlight, select it and click the link before picking the counterpart.
• Press Ctrl+E to export bilingual or original text. PDF uses WebView2 to reflow
  selectable paragraphs and highlights. QuickGloss files (.qgloss) can be opened
  or dropped into version 1.20.0 or later. They carry loaded web images or the
  entire original PDF including its metadata. Shared files are unencrypted.
  Exported PDFs and shared web documents use light gray figure captions.
  Both formats retain extracted figure captions. Expand captions and reimport
  older pages if the text is missing. Original-only mode omits translated text
  and its marks. Export does not translate.
• Encrypted PDFs and OCR are unsupported. Complex columns and
  tables can affect reading order. PDFs are limited to 160 MB and HTML to 6 MB.
  Exit older instances and restart 1.20.2 to update selection in other apps.

Updates
Click 检查更新 in Settings to check the latest GitHub release. Save your changes
and close the reader before choosing 更新并重启. QuickGloss verifies the ZIP
checksum and the application name and version, then replaces the executable
and restarts. The old program stays in the same writable folder as a .bak file.
Saved keys and settings stay under the same Windows account. Session-only keys
expire on restart. Update requests contain no translation credentials or text.

Selection translation

1. Open QuickGloss.exe. Choose 默认模式 and click 预览 to compare the
   two translations of a built-in example offline.
   • Literal follows the source wording and structure closely.
   • Extended adapts idioms, dialogue and wordplay to the target language.
     It asks the model to preserve facts, technical terms, numbers and uncertainty.
   Click 保存设置 (or 保存并启用) to set the mode for each new selection.
   Existing installations start with Literal until you choose Extended.
2. Choose your provider, enter its key, choose a model and click 保存并启用.
   • OpenAI uses Responses. Get a key at https://platform.openai.com/api-keys
   • DeepSeek uses Chat Completions. Get a separate key at
     https://platform.deepseek.com/api_keys and choose deepseek-flash (default)
     or deepseek-v4-pro. Thinking is disabled for translation.
   • Custom accepts one HTTPS base URL for a trusted OpenAI-compatible
     Chat Completions API with Bearer keys, system messages and streaming.
     Include the version path when required, for example https://api.example.com/v1
     QuickGloss adds /chat/completions. Enter the model ID if 刷新 is unavailable.
   Each API provider bills your account separately. Changing tabs previews that
   provider's settings. 保存设置 activates the selected provider.
3. Highlight a word or sentence by dragging or double-clicking. Click the floating
   icon near the end of the selection. The translation appears as it streams.
   Switch between 直译 (literal) and 意译 (extended) in the header for just this passage.
   The app uses your original selection without copying again. Only the chosen
   mode is requested. Switching to an uncached mode starts another request.
   Switching while a response is streaming cancels it and discards partial text.
   Completed results are cached separately by text and mode for up to 10 minutes.
   Drag in either direction. For a whole sentence you can release just past
   the first word, including on wrapped lines.
   Drag the top bar (including the six dots), source line or empty border to
   move the translation while it streams. Each new selection opens nearby.
   Scroll smoothly with the wheel or use the slim orange thumb. Drag
   on the translated text to select it. Click Copy for the entire translation.
   Scrolling the document keeps the result open, including
   while text is streaming. Click elsewhere, close it, or switch apps to dismiss.
   The header shows click-to-first-text time, or 已缓存 for a repeat lookup.
4. In Adobe Acrobat or Reader, select text on the PDF page and click the icon.
   Leave "取词失败时使用 Ctrl+C" on. This lets Acrobat
   copy fragmented text after you click. The popup shows 正在取词…
   while the viewer prepares the text. If the icon is missing, press
   Ctrl+C in Acrobat and click the icon next to the pointer. The new copy
   stays on the clipboard. An image-only scan needs a text layer and the PDF
   must allow copying. Acrobat's protection settings remain unchanged.
5. Settings requests the selected provider's model list from /models using
   that provider's saved key. After entering a new key, click 刷新.
   The API model dropdown shows a check next to your selection. Use the wheel,
   rounded slider or arrow keys to browse models. You can also type the exact ID.
   Fast marks lightweight options. The list filters out common non-text models
   and duplicate dated snapshots. Model access depends on your account.

Test connection checks the selected endpoint with an empty request. It sends
no API key or text. To check model access, enter your key and click 刷新.
The app uses TLS 1.2 with Windows certificate validation and system proxy settings.
The settings window and translation popup use live desktop blur on supported
systems. Drag the settings title or an empty edge to move the window.
A light, warm background is used when blur is unavailable.
Click the QuickGloss tray icon to change settings, or open the EXE again.
The tray menu includes Pause, Clear memory cache and Exit. No installation,
administrator rights, browser extension, or auto-start entry is needed.

操作说明
在设置页选择默认模式，点「预览」可离线比较两种译法。
• Literal（直译）贴近原文的措辞、结构和意象。
• Extended（意译）根据上下文和文体处理口语、俚语、广告和双关。遇到专业内容时，要求模型保留术语、数字、单位、否定和不确定性。
在设置中选择服务，填入该服务的密钥并选好模型，首次使用点「保存并启用」，切换时点「保存设置」。各家 API 单独计费。
• OpenAI 沿用原来的密钥和模型。升级后可以继续使用。
• DeepSeek 点「获取密钥」 打开 https://platform.deepseek.com/api_keys ，在应用内粘贴密钥。默认用 deepseek-flash，也可选 deepseek-v4-pro。划词翻译关闭深度思考，逐段显示译文。
• 「自定义」支持兼容 OpenAI Chat Completions 的 HTTPS 流式接口。填写可信服务商的 API 基础地址（按需包含 /v1）、密钥和模型 ID。软件自动补上 /chat/completions，可保存一个自定义地址。
各家密钥独立保存。修改自定义地址时请重新输入对应密钥。「移除密钥」只清除所选服务的密钥。
点击图标后，选区内容会发给当前保存的服务商。只翻译获准发送的文字。
拖选文字或双击单词，点击浮动图标即可中英互译。点击「复制」可复制译文。
在翻译浮窗顶部切换「直译」和「意译」，只影响当前这段文字。下次划词会恢复设置中的默认模式。
两种译法都使用选中的原文，切换时不用重新划词。首次只请求当前模式。切到尚未缓存的模式会发起一次新请求，使用中的服务商可能计费。翻译过程中切换会取消旧请求。已完成的两种译文分别在内存中缓存最多 10 分钟。
从句尾往左拖到第一个单词前的空白处也能选中整句，支持跨行拖选。
按住浮窗顶部、六个圆点、原文行或空白边缘可移动窗口。译文生成时也能拖动，下次划词时浮窗会跟随新选区。
长译文和模型菜单支持滚轮平滑滚动，也可直接拖动右侧橙色滑块。拖选译文可复制其中一部分，点「复制」可复制全部译文。
滚动网页时可继续查看译文。标题显示从点击到收到首个译文片段的秒数，「已缓存」表示使用了上次的翻译结果。
单击系统托盘图标可修改设置，右键托盘图标可暂停、清空缓存或退出。
打开设置或切换选项时会用该服务已保存的密钥读取模型列表。换密钥后点「刷新」，再从「模型」下拉框选择。服务未提供模型列表时，可以手动输入模型 ID。
模型菜单中，勾号表示当前模型。可用滚轮、右侧的圆角滑块或方向键浏览列表。
Fast 标记适合快速翻译的候选模型。模型列表已过滤音频、图像等类型并合并重复的日期版本。
点击「测试连接」 可检查网络连通性。检查不携带密钥或选中的文字。
设置和翻译浮窗保留磨砂玻璃效果，按住设置窗口的标题或空白边缘即可拖动。连接沿用 Windows 代理设置。
部分软件需要模拟 Ctrl+C 或 Ctrl+Insert 读取选区，会覆盖剪贴板。可在设置中关闭此选项。
在 Adobe Acrobat 或 Reader 中用选择工具拖选正文，再点图标。请开启 “取词失败时使用 Ctrl+C”。若图标未出现，在 Acrobat 中按 Ctrl+C，然后点鼠标旁的图标。点击后会立即显示 正在取词…，读取选中的文字。若 Acrobat 复制的文字没有标明来源窗口，程序会在同一文档仍处于前台时再次复制，确认两次内容完全一致后才翻译。切换应用或再次复制会使旧图标失效。
纯扫描件需要先识别出文字，文档需要允许复制。若出现手动输入框，保留原选区按 Ctrl+C，点浮窗里的「粘贴」，确认原文后点「翻译」。

What happens to your text
• Selection detection runs locally. QuickGloss checks Windows accessibility
  selection metadata. A translation request starts on an icon click, a switch
  to an uncached translation mode, Retry, manual Translate or a reader translation button.
  The offline Preview uses a fixed sample and sends nothing.
• When the app cannot expose selection text, the optional Ctrl+C fallback may
  show the icon after a text-cursor gesture, a selection on a PDF page or
  a drag across web content. While this option is enabled the app also listens
  for clipboard updates. A manual copy in Acrobat can show the icon using only
  the source window, format and clipboard generation. Clicking the icon reads
  the text only while the viewer is active and the copy is still current.
  When Acrobat publishes text without an owner window, QuickGloss asks
  the same foreground viewer to copy again. Two separate clipboard updates
  must match exactly before the app proceeds. A mismatch opens manual input.
  For a selection the app needs to copy, clicking the icon copies the text
  and replaces your clipboard. QuickGloss checks for a fresh text copy from
  the foreground window or its embedded controls. If Ctrl+C leaves the
  clipboard unchanged, it tries Ctrl+Insert. Turn this option off to avoid
  automated copying and Acrobat clipboard notifications. If needed, copy manually,
  choose Paste in the popup, review it and click Translate.
  Some editors copy a whole line when a selection is lost. Click only while
  the intended selection is highlighted.
• Your selection and translation instructions go to the provider you saved.
  OpenAI uses the Responses API with store=false. DeepSeek and Custom use
  streaming Chat Completions. Provider retention policies apply. Send only text
  you have permission to share with that service. Up to 64 selection results are cached
  in memory for 10 minutes. Saving a change, pausing, clearing the cache or
  exiting clears the entries.
• Remember key encrypts the saved profiles for the current Windows user in
  %LOCALAPPDATA%\QuickGloss\preferences.dat. Uncheck it for session-only use.
  Forget key affects only the selected profile. Editing a custom address
  clears the key field. Use a separate key for each endpoint.

Compatibility
• Windows 10/11 with .NET Framework 4.8 or later. Single, selectable text
  ranges up to 3,000 UTF-16 units. Keyboard selection works in controls that
  report Windows text-selection events and range positions. Browser, PDF,
  and editor support depends on accessible text or standard Copy behavior.
  Images, scanned pages without a text layer, protected or elevated apps,
  and custom controls may be unavailable. There is no OCR.
• The floating icon disappears after 9 seconds away from it. If it doesn't
  show, reselect a short phrase or enable the Ctrl+C fallback. If your provider
  rejects the model, enter a streaming text model available to your API project
  in Settings. OpenAI defaults to gpt-5.4-mini. First lookup speed depends on
  the connection and API response time.
• The EXE is unsigned. To build from the included C# sources, exit QuickGloss,
  open the source folder, and run Build.cmd. It uses Microsoft's installed
  .NET Framework compiler. The first build downloads pinned NuGet packages into
  source\lib and verifies their SHA-256 hashes. Later builds can reuse those files.
  No extra DLLs are required next to QuickGloss.exe. See ThirdParty.txt for notices.
  Build.cmd test runs offline checks after dependencies are restored.
  Build.cmd test release downloads and verifies the latest public Windows build without installing it.
  Build.cmd test library runs offline reader, favorites and API fixture checks without showing windows.
  Build.cmd test pdf "path-to-file.pdf" prints local per-page segmentation counts.
  Build.cmd test pdfscroll "path-to-file.pdf" exercises continuous PDF navigation offline.
  Build.cmd test browser checks both import methods with a local fixture and the
  installed Microsoft Edge WebView2 Runtime. No live account or API key is used.
  Build.cmd test reader opens an isolated settings window with a sample PDF and
  simulated translations. Build.cmd test surfaces checks native windows and blur. An optional
  Build.cmd test desktop uses a temporary test window and a simulated response.
  The test document must be in the foreground. No actual API key is needed.
