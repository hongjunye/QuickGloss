# QuickGloss 2.0 Beta 3

**已安装 Beta 1 或 Beta 2 的用户请更新到 Beta 3。** 本次修复了关闭「对照阅读」再打开后，Science 需要重新进行 CSTCloud 机构登录的问题。

[下载 Windows x64 自解压包](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta3-windows/QuickGloss-2.0.0-beta3-Windows-Compact.exe) · [完整 ZIP](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta3/QuickGloss-2.0.0-beta3-Windows.zip) · [文件校验值](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta3/SHA256SUMS.txt)

## 在 Science 连续阅读多篇文章

1. 在个人电脑上打开「对照阅读」，粘贴 Science 文章网址，点「打开网页」→「保留登录并打开」。
2. 首次使用时，选择 **CSTCloud ID** 完成机构验证。若仍显示摘要，点「返回原文」，确认看到全文后点「导入正文」。
3. 读完可以关闭「对照阅读」。让 QuickGloss 继续在托盘运行，下次打开文章时再选「保留登录并打开」，即可沿用有效的登录。

Beta 3 保留了 Beta 2 的登录和正文导入修复。临时会话由内置浏览器管理，关闭阅读窗口后不会保留原文章或登录页面在后台运行。网站决定登录有效期，必要时仍需重新验证。

## 隐私与退出

「私密打开」不会使用已保留的登录。退出 QuickGloss 或开启隐私模式会结束临时会话。要删除网站保存在本机的登录数据、密码和浏览记录，请在非隐私模式下选择「保留登录并打开」，再点「清除登录数据」并确认。此操作适用于内置浏览器中的所有网站，不影响系统浏览器。

## 从 Beta 1 或 Beta 2 升级

在托盘退出旧版，备份 `%LOCALAPPDATA%\QuickGloss`。下载上方任意一个 Windows 包，解压到新文件夹，用同一 Windows 账户运行里面的 **QuickGloss.exe**，即可沿用设置、词典和收藏。内置更新只检查正式版，请手动下载本次测试版。

[图文指南](https://github.com/hongjunye/QuickGloss/blob/v2.0.0-beta3/docs/guide.md) · [离线指南](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta3/QuickGloss-2.0.0-beta3-Guide.html) · [源码包](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta3/QuickGloss-2.0.0-beta3-Source.zip)
