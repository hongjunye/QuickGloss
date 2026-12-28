# QuickGloss 2.0 Beta

🎉Read more. Translate less.

**Windows 10 / 11 x64　·　中英互译　·　v2.0.0-beta5**

在浏览器里选中 **affinity**，点一下旁边的橙色图标，就能看到「亲和力」。不用登录，也不用填密钥。

想试试对照阅读，打开[这篇 PLOS Medicine 文章](https://journals.plos.org/plosmedicine/article?id=10.1371/journal.pmed.1004841)就行。下面用它演示怎么读网页和 PDF。

[下载 Windows 版（.exe）](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta5-windows/QuickGloss-2.0.0-beta5-Windows-Compact.exe)　[English](#english)

## 01　安装和升级

双击下载好的 **QuickGloss-2.0.0-beta5-Windows-Compact.exe**，选一个新的文件夹。解压完成后，打开里面的 **QuickGloss.exe**。旁边的 **Resources** 也要留着。

只需下载上面这一个文件，词库和极速翻译都在里面。需要手动解压时，也可以选[完整 ZIP](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta5/QuickGloss-2.0.0-beta5-Windows.zip)。两个版本选一个就够了。

关掉主窗口后，QuickGloss 还在运行。要改设置或者退出，到任务栏右下角找橙色图标。习惯用快捷键的话，可以在「基础设置」启用 **Ctrl+Alt+Q**，随时打开翻译设置。

<img src="images/08-settings.png" alt="主窗口。刚装好时默认选中「极速」。" width="438">

### 旧版用得好好的，怎么换新版？

Beta 5 是可选更新。划词翻译现在按档位分别缓存，切回原档时可复用已有译文。新版还缩短了极速划词的等待时间，修复了点击闪电按钮后残留边框的问题。

1. 在托盘里退出旧版。建议先备份 `%LOCALAPPDATA%\QuickGloss`，里面有设置、词典和收藏。
2. 新版解压到另一个文件夹。旧目录先留着，以后想换回去，退出新版再开旧版即可。
3. 用原来的 Windows 账户启动。第一次从 1.20.2 或 1.30.1 升级时，程序会复制旧设置，另存为 `preferences-v2.dat`。先前用过 2.0 Beta 的，沿用已有的 2.0 设置。

从 1.20.2 升级后，划词默认走本地。想接着用原来的 API，选「云端」，点原来的服务商，选好模型再保存。旧版没勾选保存的密钥要重新填。

两个版本各自保存设置。个人词典和收藏仍放在同一个地方，换回旧程序不会把它们退回到升级前。

### 运行前

这个 Beta 还没签名。请从项目发布页下载，核对 [SHA-256](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta5/SHA256SUMS.txt)。以紧凑包为例，在下载目录打开 PowerShell，运行 `Get-FileHash .\QuickGloss-2.0.0-beta5-Windows-Compact.exe`。

系统需要 .NET Framework 4.8。用内置浏览器或从阅读器导出 PDF，还需要 Microsoft Edge WebView2。

## 02　查词和译句

查一个词，默认只显示几条释义。想多看一点，点左下角的「展开」。如果没有专业释义，会直接显示通用释义。

<img src="images/v2/word.png" alt="选中 affinity 后，默认显示精简释义" width="588">

想每次都看音标，在主窗口勾选「音标」即可。「发音」和「通用释义」也可以单独勾选。朗读用的是电脑上安装的语音。

选一个词或固定短语，先查本地词典。查到了就不再请求模型。没查到，或选的是一整句，就按当前档位翻译。能读到前后文时，词卡上还会有结合原句翻译的选项。

<img src="images/v2/sentence.png" alt="划词翻译论文中的一句话" width="378"> <img src="images/v2/starred.png" alt="点 ☆ 收藏，回主窗口左下角找「划词收藏」" width="448">

想比较译文，点浮窗底部的档位。比如先用极速翻译，再切到均衡，切回极速时就能看到刚才的译文。这次切换只影响当前选文。

极速、均衡和云端各自缓存译文。命中缓存时，浮窗会显示「已缓存」，也不会重复发送云端请求。换了模型、翻译方向或风格，或者缓存已过期，就需要重新翻译。退出程序会清空划词缓存。

浮窗可以拖动，文字可以选中、复制，长段落用滚轮往下看。

想先看看直译和意译的区别，点主窗口里的「预览」，切换同一句英文的两种译法。

<img src="images/02-literal.png" alt="直译" width="352"> <img src="images/03-extended.png" alt="意译" width="352">

## 03　分开选模型

平时查词用极速，读论文用 ChatGPT 订阅，翻整份 PDF 用 OpenAI API。要这样搭配，一共改三处。

1. 在主窗口的「云端」里登录订阅、保存 API 密钥。怎么登录见第 6 节。
2. 回主窗口选「极速」，点「保存设置」。以后划词就用极速。
3. 打开「基础设置」，把「对照阅读」设为「云端 → ChatGPT 订阅」，把「文档翻译」设为「云端 → OpenAI」，分别选好模型。
4. 点「完成」，回主窗口点「保存设置」。如果是从对照阅读或文档翻译里进来的，直接点「保存设置」即可。保存后窗口会留在原处。

<img src="images/v2/basic.png" alt="默认都用均衡" width="416"> <img src="images/v2/scenes.png" alt="对照阅读选订阅，文档翻译选 API" width="416">

### 三档怎么选？

- **极速**随程序安装，使用 Mozilla 增强版。平时边读边查就用它。
- **均衡**是本地的 Hy-MT3-1.8B Q4_K_M。第一次需要下载约 1.35 GB 的模型和 28 MB 的 CPU 运行库，装好就能断网用。本版暂未启用 GPU 加速。
- **云端**需要联网。可以选 ChatGPT 订阅、OpenAI、DeepSeek 或自定义 API。

### 为什么读论文时看不到「极速」？

长句、数字、表格和术语容易漏译。对照阅读和文档翻译默认都用均衡。确实想试，在「基础设置」勾选「允许在对照阅读和文档翻译中选择极速翻译」。确认后再给相应场景选极速。取消勾选，原先用极速的场景会回到均衡。

<img src="images/v2/risk.png" alt="勾选后才会出现这条提醒" width="440">

## 04　把常用译名存下来

如果希望 binding affinity 每次都译成「结合亲和力」，打开「词典管理」，点「用户词典」旁的「编辑」。填好原词和译名，点「保存词条」。划词、读网页和翻译 PDF 都能用到这条记录。

<img src="images/v2/dictionaries.png" alt="拖动词典或点箭头调整顺序" width="430"> <img src="images/v2/personal.png" alt="在用户词典里指定译名" width="430">

自己的词条排第一。其他词典可以取消勾选或调整顺序，改完回主窗口保存。习惯大陆用词的话，保留「优先使用大陆常用译名」。

内置词典有 ECDICT 基础版、QuickGloss 生物医学、Wikidata 生物医学，以及 NAER 两岸医学、医学、药学和生命科学四套词典。

有现成的词表，可以导入 UTF-8 格式的 TSV。每行一个词，原文和译名之间按一次 Tab。建议先导出一份备份。要看新译名的效果，已经翻过的段落点 ↻ 重译。

## 05　可选组件

只查词、用极速翻译、打开网页和 PDF，装好主程序就够了。其他几项在「组件管理」里按需下载。

- 选「均衡」时安装 Hy-MT3 和 CPU 运行库。
- 想多查些词，可以装 ECDICT 扩展版，约 217 MB，收录约 340 万词条。
- 要把原 PDF 翻译成一份新 PDF，装 BabelDOC，约 407 MB。

<img src="images/v2/components.png" alt="在组件管理里下载、更新或移除" width="460"> <img src="images/v2/download.png" alt="已经下过原文件，可点「选择文件…」" width="400">

下载可以转到后台，暂停后能继续。手头已有对应版本的文件，可以直接拖进安装窗口。程序会检查大小和 SHA-256，缺少的文件再补下。模型用到时才加载，空闲后会释放内存。

## 06　用订阅或 API

### 已经订阅了 ChatGPT

在主窗口选「云端 → ChatGPT 订阅」，点 **Continue with ChatGPT**。浏览器打开后，登录平时用的账户，选工作区，按提示授权。回到 QuickGloss，选账户和模型，点「保存设置」。

<img src="images/v2/login.png" alt="点这里登录 ChatGPT" width="407"> <img src="images/v2/subscription.png" alt="登录后，在模型列表里选 GPT-6.3-Astra" width="407">

登录成功却选不到模型？先点「刷新」。如果浏览器里刚才只确认了身份，还得允许 QuickGloss 使用订阅。不同账户和工作区能选的模型可能不一样。

点「管理用量」可以查看已用额度。切换账号或模型后，点「保存设置」。

<img src="images/v2/limit.png" alt="暂时不想换模型，点「稍后再试」" width="450">

### 订阅和密钥都有，怎么换成 API？

不用退出 ChatGPT。比如划词想改用 OpenAI，在「云端」里点 **OpenAI**，确认密钥框显示「已保存」，再选好模型，点「保存设置」。读论文和翻 PDF 用哪个模型，另外在「基础设置」里选。

第一次用 API，先选服务商，把密钥填进「API 密钥」，点「刷新」获取模型列表。选好后保存，还可以点「测试连接」检查配置。只想这次用，取消勾选「加密保存密钥」，退出程序后就得再填一次。

<img src="images/v2/openai.png" alt="OpenAI 已经保存了密钥，Luna 开着快速模式" width="407"> <img src="images/v2/deepseek.png" alt="DeepSeek 可以在这里测试连接" width="407">

接其他服务，选「自定义 API」。填兼容 Chat Completions 的接口地址和服务商给的模型 ID。地址一般形如 `https://api.example.com/v1`。密钥单独填，别拼进网址里。

<img src="images/09-custom.png" alt="把示例地址和模型 ID 换成自己的" width="411">

### 提示请求过于频繁怎么办？

先稍等再手动继续。服务商可能限制每分钟能处理的请求或文字量。QuickGloss 不会因为这条提示自动重发译文请求。

云端对照阅读和 PDF 输出合计最多同时发送 4 个翻译请求，给划词留出连接。遇到临时限流，手动重试时受影响的模型会暂时逐段处理。服务商指定的时限一过，就恢复正常速度。未指定时按 1 分钟计算。若提示额度不足，请先检查账户用量。

### PDF 翻到一半断网了怎么办？

云端只返回结束标记时，独立的短字段会保留原文并标为建议核对。这种情况有时出现在表格的变量名上。

连接中断或段落没有收到可用译文时，文档翻译窗口可能会出现“重试未完成段落”。请检查连接，在 5 分钟内点击按钮。本次任务已完成的段落会保留，只重试未完成的段落。服务商可能已处理过部分请求，重试可能重复计费或消耗额度。取消、超时未确认或退出后，已生成的文件保留，未完成文件需要重新翻译。

### 模型旁的闪电

空心闪电表示标准模式，橙色实心闪电表示快速模式。点击闪电，确认启用后保存设置。再点一次并保存即可切回标准模式。只有部分订阅和 OpenAI 模型能选。开快速可能更费额度，API 单价也可能更高。划词、对照阅读、文档翻译可以各选各的。

<img src="images/v2/fast-confirm.png" alt="启用快速模式时会先提醒你" width="428">

## 07　读一篇网页论文

打开「对照阅读」，把[这篇论文的网址](https://journals.plos.org/plosmedicine/article?id=10.1371/journal.pmed.1004841)复制到地址栏，点「打开网页」。手边只有一段文字的话，也可以直接粘贴正文。

<img src="images/v2/welcome.png" alt="打开网址、拖入 PDF 或粘贴正文都从这里开始" width="1000">

先看英文摘要。只想查个词，像平时一样划一下就行。

<img src="images/06-article.png" alt="先读原文" width="1080">

点「双语对照」，在摘要第一段旁边点「译」。左右两栏宽度可以拖动中间的分隔线来调。字号用 A− 和 A+ 调。

<img src="images/01-bilingual.png" alt="在摘要里标出 systemic lupus erythematosus，右边也能找到「系统性红斑狼疮」" width="1120">

- 想换个模型看看这段怎么译，右键点这段的「译」或 ↻。鼠标停在 ↻ 上可以查看这次用了哪个模型。
- 打算从头读到尾，点「翻译全文」。云端翻译会消耗额度或产生费用，后台自动预译相邻段落只用本地模型。

### 如何导入需要登录的网页？

点「浏览器导入」，按网站提示登录。若仍只显示摘要，点「返回原文」。看到全文后，选择「导入正文」或「按 PDF 导入」。

<img src="images/07-browser-import.png" alt="网页加载不全时，试试浏览器导入" width="958">

在个人电脑上，可选「保留登录并打开」。内置浏览器会在本机保存网站数据和浏览记录。公用电脑建议选「私密打开」。

QuickGloss 在托盘运行时，重新打开「对照阅读」可沿用有效的登录。退出程序或开启隐私模式会结束临时会话。登录有效期由网站决定。

### 直接跳到结果或某张图

打开「目录与插图」，在目录里选想读的小节。只记得图号的话，切到插图列表找。点图可以放大，按 Esc 返回。图注也能单独翻译，随时可以切回英文。

<img src="images/v2/chapters.png" alt="从目录跳到论文的小节" width="1060">

<img src="images/v2/figures-list.png" alt="按图号或表号找" width="1060">

## 08　PDF 对照阅读

把[同一篇论文的 PDF](https://journals.plos.org/plosmedicine/article/file?id=10.1371/journal.pmed.1004841&type=printable)下载到电脑上，拖进「对照阅读」。这里用不到 BabelDOC。

### 第 3 页，读引言

页码框输入 **3**，按回车。选「查看原版」，左边就是 PDF 原页。双击英文单词，或者拖选后点橙色图标，都可以查词。对着右边的译文，想往前翻几页找出处，先关掉「同步滚动」。

<img src="images/04-pdf-original.png" alt="左边看原页，右边读译文" width="1120">

切换到「分段对照」，同一段的中英文就排在一起了。可以只翻一段、这一页或者全文。下次读到同一段，程序会按模型、翻译方向、风格和词典版本查找已有译文。

<img src="images/05-pdf-paragraphs.png" alt="还是第 3 页。这次用 GPT-6 Luna 快速模式翻译引言" width="1120">

### 第 7 页，查表里的数值

「翻译全文」默认跳过表格单元格。有文字的表格可以展开「表格文字」，点「翻译表格」。一张表分了几页，表号、表头和列能对上时，可以点「合看整表」。

<img src="images/v2/table.png" alt="第 7 页的表格，可以放大看原图" width="1000">

表格是一张图片的话，点「识表」或「表格识别…」，按提示启用本地 OCR。框好表格，点「确认识别选区」。先看列有没有串，再核对小数点和单位。识别在本机完成，发到云端逐格翻译要另行确认。识表和合看窗口里临时改过的内容不会写回 PDF，也不会跟着导出。

### 第 11 页，读图 2 的图注

先看原页上的图和标注，再切到「分段对照」看中文图注。要是图的边缘被裁掉了，点开原图，或者切回原页。

<img src="images/v2/plot.png" alt="图 2 在原 PDF 中的样子" width="1090">

<img src="images/11-figure-legend.png" alt="分段对照里，图旁边是 GPT-6.3 Astra 翻译的图注" width="1090">

### 一张图有好几个小图，怎么看？

打开 [JCI Insight 的这篇文章](https://insight.jci.org/articles/view/195917)，下载 PDF，拖到「对照阅读」。跳到第 9 页，选「分段对照」，找图 4，点图注旁的「译」。想知道最下面那排蓝色代表什么，直接看右边 **（C）** 这一句。点「英文原文」可以核对原句。

<img src="images/v2/figure-4.png" alt="JCI Insight 第 9 页，图 4 的热图、网络图和显微图在左，中文图注在右" width="1090">

[另一篇文章](https://www.thno.org/v15p10028.htm)的图 3 在 PDF 第 5 页。左侧小图里有不少英文标记，右边翻译的是图注，图里的字仍然保留原样。

<img src="images/v2/figure-3.png" alt="Theranostics 第 5 页，左侧保留图 3 的图像与坐标轴，右侧列出 A、B、C 对应的中文说明" width="1090">

## 09　下次接着读

### 做标记

选中文字，点黄色记号笔。默认只标选中的一侧。想让「系统性红斑狼疮」和英文一起亮起来，可以打开「智能匹配」。在本地和云端之间切换后，需要重新开启。

本地匹配不用联网。云端匹配有时会把这一段的原文和译文一起发给服务商，可能额外消耗额度。

### 收藏网页

按 **Ctrl+D** 或点地址栏的星标。标题可以改短一点，再加个关键词，方便以后查找。点「保存」。

<img src="images/v2/organize.png" alt="给论文换个好记的标题，放进自己的文件夹" width="1040">

按 **Ctrl+Shift+O** 打开网页收藏夹。下次从这里打开，已保存的正文、译文和高亮还在。在线图片有时需要重新从原网站加载。

<img src="images/v2/favorites.png" alt="在收藏夹里按文件夹或关键词找文章" width="1040">

忘了收藏，可以翻翻「最近访问」。默认记住最近打开的 5 个网址，最多 100 个。改成 0 会清空记录，也不再新增。收藏的网页会保留。

<img src="images/v2/recent.png" alt="最近访问的条数可以自己定" width="1040">

### 导出读过的内容

按 **Ctrl+E**，选「双语对照」或仅原文。导出只用已有内容。没译的段落不会自动补译，也不会因为点了导出就产生翻译费。

- **PDF** 适合打印或做笔记。按阅读器里的段落重新排成 A4，文字能选中。网页里还没加载出来的图不会进 PDF。
- **QuickGloss 文件**（`.qgloss`）适合留到下次接着读。导出本地 PDF 时，文件里会包含整份原 PDF 和元数据。默认不带个人词条，可以勾选附上文中用到的词条。发给别人前，请检查文件内容和分享权限。

<img src="images/10-export.png" alt="想保留论文原来的分栏和图表位置，改用下一节的「文档翻译」" width="1050">

## 10　把译文打印出来

要给组会印几页双语材料，打开「文档翻译」。主窗口和托盘里都有这个入口。习惯右键打开文件，也可以在「基础设置」里打开 PDF 右键菜单。

1. 把 PDF 拖进来。一次可以放好几份。第一次用，按提示装好 BabelDOC。
2. 选翻译引擎、方向和输出文件夹。默认出一份双语对照 PDF，也可以只要译文，或两份都要。
3. 在「页码」里填 `1,3-5`，就会翻译第 1、3、4、5 页。留空会翻译全文。放了多个文件时，每份都按这个范围处理。
4. 用本地模型，点「开始翻译」。用云端，先点「预估用量」，看过页数、模型和用量再确认。

<img src="images/v2/queue.png" alt="页码填 1,3-5，导出第 1、3、4、5 页的双语 PDF" width="605">

在这里换模型，只对当前窗口生效。以后也想用它，点右下方的「设为默认模型」。

<img src="images/v2/pin.png" alt="点「设为默认模型」，下次打开就用它" width="542">

翻译时可以让任务在后台跑，也可以中途取消。已发出的云端请求仍可能计费。完成后点开文件或输出文件夹。原 PDF 不会被覆盖，重名时新文件会加序号。

### 费用是怎么算的？

订阅看预计用量，API 看预计费用。比如这里选了整篇论文，一共 16 页。点到这一步只在本机估算，**确认后才发送文字**。做这个示例时只翻译了几段，没有把整篇发出去。

<img src="images/v2/allowance.png" alt="用 ChatGPT 订阅，先看预计用量" width="419"> <img src="images/v2/cost.png" alt="用 OpenAI，可以在这里点「更新价格」" width="419">

OpenAI 和 DeepSeek 的参考单价由程序读取。默认每 7 天更新一次，也可以在确认费用时点「更新价格」。查询价格用不到你的密钥和文档。更新失败就沿用上次的价格或内置参考价。

只有「自定义 API」可以手填单价。看清服务商给的单位，界面里填的是**每百万 Tokens 的美元价**。提示词、缓存和实际生成的长度都会影响费用，最后以账单为准。

<img src="images/v2/custom-cost.png" alt="自定义 API 的示例报价，请按实际服务商的价格填写" width="446">

### 打印前，点一下「核对」

原文写的是「从 24% 降到 12%」，译文却只剩「下降了 12%」。另一个例子里，median 被译成了「平均值」。这两处错误是特意放进去的，方便演示核对窗口。

<img src="images/v2/review.png" alt="按提示回到原句，检查漏掉的数字和统计量" width="559">

程序能提示一部分可疑的地方，也可能把意思相同的写法标出来。打印前最好再看一眼分栏、公式、图注和跨页表格。扫描件会尝试在本机识别，小数点、上下标和生僻符号尤其容易读错。加密、损坏或扫描质量很差的 PDF 可能打不开。

核对后打开生成的 PDF，在阅读器里按 **Ctrl+P** 打印。

## 11　常见问题

### 划了词，怎么没有图标？

先在普通网页里选一个能复制的英文单词，看看托盘里有没有暂停取词。扫描页和图片上的字通常没法直接选。主窗口有个「取词失败时自动使用 Ctrl+C」选项，打开后会覆盖剪贴板。

### 选了均衡，为什么用不了？

到「组件管理」里看看 Hy-MT3 模型和 CPU 运行库是不是都装好了。下载中断可以继续。模型装好后，第一次翻译还要等它载入。

### 刚换了模型，怎么还是上次的译文？

已经打开或收藏的文章会保留原来的译文。把鼠标放在 ↻ 上看看上次用的模型，想重译哪一段就点哪一段。用云端重译会重新计量。

### 本地翻译会把论文传出去吗？

用极速或均衡翻译本机 PDF，文字留在这台电脑上。打开网页、加载插图、登录、下载组件、检查更新和查询价格仍会联网。

选云端后，服务商会收到待译的文字、相关术语和需要的上下文。文档翻译会把 PDF 原件留在电脑上，但提取出来的文字可能含有隐藏内容。有保密要求的资料，建议留在本机翻译。

### 怎么关掉记录？

在「基础设置」里勾选「隐私模式」，程序会停止新增翻译记忆和最近访问。旧记录要另外清。划词缓存只放在内存里，退出就清空，时长填 0 可以关掉。清空翻译记忆不会删掉自己的词条和收藏。

开启隐私模式后，内置浏览器只能「私密打开」。要删除过去保留的网站数据，请在非隐私模式下选「保留登录并打开」，点窗口右下角的「清除登录数据」并确认。这会清除内置浏览器中所有网站的登录数据、保存的密码、浏览记录和缓存。系统浏览器和 QuickGloss 收藏不受影响。

设置和个人数据放在 `%LOCALAPPDATA%\QuickGloss`。加密保存的密钥和订阅凭据受当前 Windows 账户保护。收藏、高亮、缓存和导出的文件可能直接含有原文。请别把整个数据目录发给别人。

### 发现一篇排版有问题的论文

欢迎在 [GitHub Issues](https://github.com/hongjunye/QuickGloss/issues) 留下公开链接、页码、复现步骤、QuickGloss 和 Windows 版本。发截图前请遮住账号、密钥、授权网址、私人路径和患者信息。手稿或内部资料请换成能复现问题的公开样本。

## 12　示例和署名

划词示例选自 Miyuki Niisato 等人的 [Annals of Medicine 论文](https://doi.org/10.1080/07853890.2025.2606565)（© 2025 作者），依 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) 节选、重排并高亮。划词、主窗口和文档翻译的示意图使用程序本身的半透明界面，叠在论文背景上。毛玻璃效果会随 Windows 设置而变。

网页和 PDF 分段示例用的是 Miguel Á. González-Gay 等人发表于 PLOS Medicine 的[系统性红斑狼疮研究](https://doi.org/10.1371/journal.pmed.1004841)。可以直接读[出版社网页](https://journals.plos.org/plosmedicine/article?id=10.1371/journal.pmed.1004841)，下载[原始 PDF](https://journals.plos.org/plosmedicine/article/file?id=10.1371/journal.pmed.1004841&type=printable)，或查阅 [PubMed Central 存档](https://pmc.ncbi.nlm.nih.gov/articles/PMC12680241/)。

论文 © 2025 González-Gay et al.，依 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) 节选、重排，添加中文机译和高亮。网页摘要和图注用 ChatGPT 订阅的 GPT-6.3 Astra，PDF 分段引言用 OpenAI API 的 GPT-6 Luna 快速模式。两个模型翻译了同一批选段，图里保留了原始译文。中文翻译仅供演示，未经作者和期刊审定。账号、密钥状态、路径和部分提示用了演示数据。

另外两幅图分别出自 Steve D. Guzman 等人的 [JCI Insight 论文，图 4](https://doi.org/10.1172/jci.insight.195917)（© 2026 Guzman et al.）和 Sua Bae 等人的 [Theranostics 论文，图 3](https://doi.org/10.7150/thno.98098)（© 2025 作者）。两图按 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) 节选并重排，图注由 ChatGPT 订阅的 GPT-6.3 Astra 翻译。

QuickGloss 由 [@hongjunye](https://github.com/hongjunye) 开发，[OpenAI](https://github.com/openai) 的 [@codex](https://github.com/codex) 协助编写代码、测试和这份指南。

项目自有代码沿用 [MITNC-1.0](https://github.com/hongjunye/QuickGloss/blob/v2.0.0-beta5/LICENSE)。第三方代码、数据、字体和模型保留各自的许可。独立 PDF 适配脚本按 [AGPL-3.0-only](https://github.com/hongjunye/QuickGloss/tree/v2.0.0-beta5/source/bridge) 提供源码。另见[第三方声明](https://github.com/hongjunye/QuickGloss/blob/v2.0.0-beta5/ThirdParty.txt)和[资源清单](https://github.com/hongjunye/QuickGloss/blob/v2.0.0-beta5/source/Resources.md)。

## English

Beta 5 is an optional update. QuickGloss now keeps a separate cache for each translation tier. Switching back to a cached translation avoids a repeat request. This release also reduces startup time for fast offline translations and removes the lingering outline after you click the lightning button.

### Try it with one word

Download [QuickGloss for Windows x64](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta5-windows/QuickGloss-2.0.0-beta5-Windows-Compact.exe). The .exe includes the offline dictionaries and the fast translation engine. Check the SHA-256 hash, extract everything into a new folder and run **QuickGloss.exe**. Select **affinity** in a browser and click the orange icon. A Chinese definition should appear, even offline.

This unsigned beta runs on Windows 10 or 11 x64 with .NET Framework 4.8. The built-in browser and PDF export from the reader use Microsoft Edge WebView2. If you’re upgrading, exit the old copy from the tray first. Keep the old folder and back up `%LOCALAPPDATA%\QuickGloss`. Use the same Windows account so QuickGloss can import your saved settings.

### Read a paper

Open **对照阅读** and paste the [article URL](https://journals.plos.org/plosmedicine/article?id=10.1371/journal.pmed.1004841) or drag in the PDF. Click **译** beside a paragraph. Right-click the same button to try another model on just that passage. In the PDF, turn to page 3 for the introduction, page 7 for a table and page 11 for Figure 2.

Press **Ctrl+D** to bookmark a web article, **Ctrl+Shift+O** to find it again or **Ctrl+E** to export what you’ve already translated. A `.qgloss` file can include the entire original PDF and its metadata.

To make a bilingual PDF that keeps the original layout, open **文档翻译** and install BabelDOC when prompted. Try `3,7,11` in the page field before translating the entire paper. Check the result against the original, especially numbers and equations.

### Choose an engine

The main window sets the default for selected text. In **基础设置**, pick separate defaults for the reader and PDF translation. Both start on Balanced, which uses the optional Hy-MT3 model on your CPU.

Under **云端**, choose your ChatGPT subscription, OpenAI, DeepSeek or a custom API. An orange lightning bolt means Fast mode is on. Cloud requests include the text and relevant terms. Use a local model for confidential files.

The reader and PDF export share up to four cloud requests at a time, leaving room for selected text. If the provider reports too many requests, wait before retrying. QuickGloss does not resubmit automatically. On manual retry, the affected model handles one document request at a time until the provider’s interval ends, or for one minute if none was given.

If a cloud reply contains only the end marker for a short, isolated field such as a variable name, QuickGloss keeps the original text and flags it for review.

If the connection drops or the provider returns no usable translation for a passage, the PDF window may offer a retry. Check the connection and click the retry button within five minutes. Completed paragraphs stay in the current job. Resending unfinished paragraphs may use additional credit or incur another charge. Once the job ends, saved files remain available and unfinished documents need to be restarted.

Screenshots show excerpts from [Niisato et al., Annals of Medicine (2025)](https://doi.org/10.1080/07853890.2025.2606565), [González-Gay et al., PLOS Medicine (2025)](https://doi.org/10.1371/journal.pmed.1004841), [Guzman et al., JCI Insight, Fig. 4](https://doi.org/10.1172/jci.insight.195917) and [Bae et al., Theranostics, Fig. 3](https://doi.org/10.7150/thno.98098) under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), with translations and highlights added.
