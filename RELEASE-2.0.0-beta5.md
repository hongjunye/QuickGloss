# QuickGloss 2.0 Beta 5

Beta 5 是可选更新，主要改进了划词翻译。

- **切回原档，直接看已有译文。** 修复了划词切换档位后重复翻译的问题。极速、均衡和云端分别缓存，切回原档时，命中缓存就直接显示译文，也不会再次发送云端请求。
- **缩短极速划词的等待时间。** 优化了首次翻译和连续翻译长选文的响应速度。内存充足时，短暂切到均衡再切回极速，也能减少模型重复加载。
- **修复闪电按钮的残留边框。** 在主窗口和基础设置中，鼠标点击后不再留下圆框或虚线框。空心表示标准模式，橙色实心表示快速模式。

[下载 Windows x64 自解压包](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta5-windows/QuickGloss-2.0.0-beta5-Windows-Compact.exe) · [完整 ZIP](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta5/QuickGloss-2.0.0-beta5-Windows.zip) · [校验清单](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta5/SHA256SUMS.txt) · [源码包](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta5/QuickGloss-2.0.0-beta5-Source.zip)

[图文指南](https://github.com/hongjunye/QuickGloss/blob/main/docs/guide.md) · [离线指南](https://github.com/hongjunye/QuickGloss/releases/download/v2.0.0-beta5/QuickGloss-2.0.0-beta5-Guide.html)
