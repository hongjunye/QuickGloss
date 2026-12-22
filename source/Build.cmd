@echo off
setlocal
pushd "%~dp0"
set "FX=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FX%\csc.exe" set "FX=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%FX%\csc.exe" (echo Install .NET Framework 4.8 first. & exit /b 1)
:choosefolder
set "BUILD=%TEMP%\QuickGloss-%RANDOM%-%RANDOM%"
if exist "%BUILD%" goto choosefolder
mkdir "%BUILD%" || exit /b 1
set "REFS=/r:System.IO.Compression.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Net.Http.dll /r:System.Security.dll /r:System.Xaml.dll /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:UIAutomationClient.dll /r:UIAutomationTypes.dll"
"%FX%\csc.exe" /nologo /codepage:65001 /r:System.Drawing.dll /out:"%BUILD%\Mark.exe" Mark.cs || exit /b 1
"%BUILD%\Mark.exe" "%BUILD%\QuickGloss.ico" "%BUILD%\QuickGloss.png" || exit /b 1
"%FX%\csc.exe" /nologo /codepage:65001 /r:System.IO.Compression.dll /out:"%BUILD%\Restore.exe" Restore.cs || exit /b 1
"%BUILD%\Restore.exe" "%BUILD%\reader.rsp" || exit /b 1
set "REFS=%REFS% /r:System.Runtime.dll /r:System.Runtime.WindowsRuntime.dll /r:System.Runtime.InteropServices.WindowsRuntime.dll /res:Reader.xaml,Reader.xaml /res:..\ThirdParty.txt,ThirdParty.txt @"%BUILD%\reader.rsp""
set "FILES=Core.cs Models.cs Windows.cs Acrobat.cs Glass.cs Selection.cs Views.cs Updates.cs QuickGloss.cs Reader.cs ReaderSplit.cs Documents.cs PdfReader.cs PdfLayout.cs Article.cs ArticleView.cs BrowserImport.cs PdfSync.cs PdfSheet.cs ReaderSelection.cs Favorites.cs FavoriteView.cs Marking.cs ReaderMarks.cs ReadingHistory.cs ReadingFile.cs ExportView.cs PdfExport.cs"
set "REFS=%REFS% /res:Browser.xaml,Browser.xaml /res:VisibleArticle.js,VisibleArticle.js"
set "OPT=/nologo /optimize+ /platform:anycpu /codepage:65001 /win32manifest:app.manifest /res:Settings.xaml,Settings.xaml /res:Popup.xaml,Popup.xaml /res:Scroll.xaml,Scroll.xaml"
if /i "%~1"=="test" goto tests
"%FX%\csc.exe" %OPT% /lib:"%FX%\WPF" %REFS% /win32icon:"%BUILD%\QuickGloss.ico" /res:"%BUILD%\QuickGloss.png",QuickGloss.png /target:winexe /out:"..\QuickGloss.exe" %FILES% || exit /b 1
echo Built QuickGloss.exe
goto done
:tests
"%FX%\csc.exe" %OPT% /lib:"%FX%\WPF" %REFS% /win32icon:"%BUILD%\QuickGloss.ico" /res:"%BUILD%\QuickGloss.png",QuickGloss.png /target:exe /main:QuickGloss.Tests /out:"%BUILD%\QuickGloss.exe" %FILES% Tests.cs UpdateTests.cs ProviderTests.cs WindowTests.cs ModeTests.cs ReaderTests.cs FavoriteTests.cs ExportTests.cs Gallery.cs || exit /b 1
"%BUILD%\QuickGloss.exe" %2 %3 || exit /b 1
:done
popd
endlocal

