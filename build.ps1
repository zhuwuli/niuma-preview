# 编译 牛马脱敏器.exe（只需要 Windows 自带的 .NET Framework 4.x，无需安装任何东西）
param([string]$OutputPath, [switch]$Tests)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
if (-not (Test-Path "$fw\csc.exe")) { $fw = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319" }
$wpf = "$fw\WPF"
$name = if ($Tests) { 'PreviewTests.exe' } else { 'NiuMaPreview.exe' }
$out = if ($OutputPath) { [IO.Path]::GetFullPath($OutputPath) } else { Join-Path $root $name }

$refs = @(
  "$wpf\PresentationFramework.dll", "$wpf\PresentationCore.dll", "$wpf\WindowsBase.dll",
  "$fw\System.Xaml.dll", "$fw\System.dll", "$fw\System.Core.dll",
  "$fw\System.Drawing.dll", "$fw\System.Windows.Forms.dll"
) | ForEach-Object { "/r:$_" }

$srcs = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
$target = if ($Tests) { @('/target:exe', '/main:PreviewTests', (Join-Path $root 'tests\PreviewTests.cs')) } else { @('/target:winexe') }

$arguments = @(
  '/nologo', '/optimize+', '/codepage:65001', '/platform:anycpu', '/utf8output',
  "/out:$out", "/win32icon:$root\src\app.ico", "/win32manifest:$root\src\app.manifest",
  "/resource:$root\beij.png,NiuMa.beij.png", "/resource:$root\src\app.ico,NiuMa.app.ico", "/resource:$root\LICENSE,NiuMa.LICENSE"
) + @($target) + @($refs) + @($srcs)
& "$fw\csc.exe" @arguments
if ($LASTEXITCODE -ne 0) { throw "编译失败" }
Write-Host "已生成 $out"
