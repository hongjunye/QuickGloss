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
set "REFS=/res:DictionaryErrata.tsv,DictionaryErrata.tsv /res:Mainland.tsv,Mainland.tsv /res:Expressions.tsv,Expressions.tsv /res:WordSenses.tsv,WordSenses.tsv /res:Catalog.json,Catalog.json /res:BaseAssets.json,BaseAssets.json /res:Babel.lock.json,Babel.lock.json /r:System.Speech.dll /r:System.IO.Compression.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Net.Http.dll /r:System.Security.dll /r:System.Xaml.dll /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:UIAutomationClient.dll /r:UIAutomationTypes.dll"
"%FX%\csc.exe" /nologo /codepage:65001 /r:System.Drawing.dll /out:"%BUILD%\Mark.exe" Mark.cs || exit /b 1
"%BUILD%\Mark.exe" "%BUILD%\QuickGloss.ico" "%BUILD%\QuickGloss.png" || exit /b 1
"%FX%\csc.exe" /nologo /codepage:65001 /r:System.IO.Compression.dll /out:"%BUILD%\Restore.exe" Restore.cs || exit /b 1
"%BUILD%\Restore.exe" "%BUILD%\reader.rsp" || exit /b 1
set "REFS=%REFS% /r:System.Runtime.dll /r:System.Runtime.WindowsRuntime.dll /r:System.Runtime.InteropServices.WindowsRuntime.dll /res:Reader.xaml,Reader.xaml /res:..\ThirdParty.txt,ThirdParty.txt @"%BUILD%\reader.rsp""
set "FILES=Dialog.cs CloudSpeed.cs PriceBook.cs Scenes.cs SceneSettings.cs SceneSwitch.cs ChildProcesses.cs TranslationAudit.cs CompoundName.cs StatisticalValues.cs DenseNotation.cs Magnitude.cs CloudTranslation.cs BabelRuntime.cs DocumentBatch.cs DocumentWorkspace.cs DocumentWindow.cs PdfShell.cs LocalComponents.cs Transfers.cs Expressions.cs ReadingMemory.cs ReadingLanguage.cs ReadingFormat.cs ResourcePages.cs Offline.cs DictionaryIndex.cs Lexicon.cs ContextTerms.cs LocalEngine.cs HyTranslation.cs PlanAccess.cs PlanLogin.cs PlanSettings.cs Core.cs Models.cs Windows.cs Acrobat.cs Glass.cs Selection.cs Views.cs Updates.cs QuickGloss.cs Reader.cs ReaderSplit.cs Documents.cs PdfReader.cs PdfLayout.cs PdfFigures.cs PdfPlates.cs PdfArtwork.cs PdfTables.cs PdfMatrix.cs PdfFrames.cs TableOcr.cs TableJoin.cs TableDesk.cs WebImages.cs Article.cs WebMath.cs ArticleView.cs BrowserImport.cs PdfSync.cs PdfSheet.cs PageFlow.cs ReaderSelection.cs Favorites.cs FavoriteView.cs Marking.cs ReaderMarks.cs ReadingHistory.cs ReadingFile.cs ExportView.cs PdfExport.cs"
set "REFS=%REFS% /res:Browser.xaml,Browser.xaml /res:VisibleArticle.js,VisibleArticle.js"
set "OPT=/nologo /optimize+ /platform:anycpu /codepage:65001 /win32manifest:app.manifest /res:Settings.xaml,Settings.xaml /res:DocumentWindow.xaml,DocumentWindow.xaml /res:Popup.xaml,Popup.xaml /res:Scroll.xaml,Scroll.xaml"
if /i "%~1"=="field-app" goto fieldapp
if /i "%~1"=="test" goto tests
"%FX%\csc.exe" %OPT% /lib:"%FX%\WPF" %REFS% /win32icon:"%BUILD%\QuickGloss.ico" /res:"%BUILD%\QuickGloss.png",QuickGloss.png /target:winexe /out:"..\QuickGloss.exe" %FILES% || exit /b 1
echo Built QuickGloss.exe
goto done
:fieldapp
if not exist "lib\140\field" mkdir "lib\140\field"
"%FX%\csc.exe" %OPT% /lib:"%FX%\WPF" %REFS% /win32icon:"%BUILD%\QuickGloss.ico" /res:"%BUILD%\QuickGloss.png",QuickGloss.png /target:winexe /define:QUICKGLOSS_FIELD /main:QuickGloss.QuickGlossApp /out:"lib\140\field\QuickGlossField.exe" %FILES% FieldAcceptance.cs || exit /b 1
echo Built the isolated field test. Launch it manually, then open a QuickGloss-Field-140 fixture.
goto done
:tests
"%FX%\csc.exe" %OPT% /lib:"%FX%\WPF" %REFS% /win32icon:"%BUILD%\QuickGloss.ico" /res:"%BUILD%\QuickGloss.png",QuickGloss.png /target:exe /define:QUICKGLOSS_TEST /main:QuickGloss.Tests /out:"%BUILD%\QuickGloss.exe" %FILES% Tests.cs PlanTests.cs SceneTests.cs RevisionTests.cs ValidationViewTests.cs DeliveryTests.cs StabilityTests.cs ComponentTests.cs IndexTrials.cs CompatibleTests.cs CloudTests.cs DocumentCloudTests.cs Flores.cs SpecialtyTrials.cs PublisherTests.cs ReaderReplay.cs PaperTrials.cs FormulaTrials.cs NumericSymbols.cs BenchmarkApp.cs ThroughputTests.cs V140Tests.cs QuietTests.cs FieldTests.cs OfflineTests.cs UpdateTests.cs ProviderTests.cs WindowTests.cs ModeTests.cs ReaderTests.cs FigureTests.cs TableTests.cs PairedTests.cs FavoriteTests.cs ExportTests.cs Gallery.cs || exit /b 1
set "QG_TEST_ROOT=%CD%\.."
"%BUILD%\QuickGloss.exe" %2 %3 || exit /b 1
:done
popd
endlocal

