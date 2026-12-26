# QuickGloss 2.0 Beta 2

**已安装 Beta 1 的用户请更新到 Beta 2。** 本次修复了隐私保护导致 Science 机构登录失效、无法获取文章正文的问题。

[下载 Windows x64 自解压包](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta2-windows/QuickGloss-2.0.0-beta2-Windows-Compact.exe) · [完整 ZIP](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta2/QuickGloss-2.0.0-beta2-Windows.zip) · [文件校验值](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta2/SHA256SUMS.txt)

## 在 Science 登录并获取正文

Beta 1 的内置浏览器使用私密会话。通过 CSTCloud 验证后，回到原文可能仍然只看到摘要，重新打开网页还要再次输入账号和密码。

1. 在「对照阅读」粘贴 Science 文章网址，点「打开网页」，在个人电脑上选择「保留登录并打开」。
2. 在 Science 的机构登录中选择 **CSTCloud ID**，完成验证。如果跳到了首页或仍然显示摘要，点「返回原文」，用当前登录状态重新加载文章。
3. 确认网页已显示全文，再点「导入正文」或「按 PDF 导入」。能否访问全文取决于所在机构的订阅范围。

「保留登录并打开」会在本机保留网站数据。浏览器提示保存密码时，可自行选择是否保存。公用电脑请选「私密打开」。开启全局隐私模式后，内置浏览器只允许私密打开。

## 从 Beta 1 升级

在托盘退出 QuickGloss，备份 `%LOCALAPPDATA%\QuickGloss`。下载上方任意一个 Windows 包，解压到新文件夹，用同一 Windows 账户运行里面的 **QuickGloss.exe**，即可沿用原有的设置、词典和收藏。内置更新只检查正式版，请手动下载本次测试版。

[图文指南](https://github.com/hongjunye/QuickGloss/blob/v2.0.0-beta2/docs/guide.md) · [离线指南](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta2/QuickGloss-2.0.0-beta2-Guide.html) · [源码包](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta2/QuickGloss-2.0.0-beta2-Source.zip)
