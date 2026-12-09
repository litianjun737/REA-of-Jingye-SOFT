param([switch]$Verify)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$common = @('/nologo','/optimize+','/codepage:65001','/reference:System.Xaml.dll',
    '/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll',
    "/reference:$framework\WPF\PresentationCore.dll",
    "/reference:$framework\WPF\PresentationFramework.dll",
    "/reference:$framework\WPF\WindowsBase.dll",
    '/resource:src\Main.xaml,Main.xaml','/resource:src\Editor.xaml,Editor.xaml',
    '/resource:src\Capture.xaml,Capture.xaml','/resource:src\Desk.xaml,Desk.xaml',
    '/resource:src\ReminderSettings.xaml,ReminderSettings.xaml',
    '/resource:src\DisplaySettings.xaml,DisplaySettings.xaml',
    '/resource:src\MonthCalendar.xaml,MonthCalendar.xaml',
    '/resource:src\WeekBar.xaml,WeekBar.xaml',
    '/resource:src\Timeline.xaml,Timeline.xaml')
# 源码按目录递归纳入，新增文件不必再登记到清单里。
$entry = Join-Path $PSScriptRoot 'src\App.cs'
$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Recurse -Filter '*.cs' |
    Where-Object { $_.FullName -ne $entry } | Sort-Object FullName | ForEach-Object { $_.FullName })
$output = Join-Path $PSScriptRoot 'dist'
$null = New-Item -ItemType Directory -Path $output -Force
& $compiler @common '/target:winexe' "/out:$output\Shixu.exe" @sources $entry
if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
if ($Verify) {
    $scratch = Join-Path ([IO.Path]::GetTempPath()) ('ShixuQA-' + [guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $scratch
    & $compiler @common '/target:exe' "/out:$scratch\Verify.exe" @sources 'tests\Verify.cs'
    if ($LASTEXITCODE -ne 0) { throw 'Verification build failed.' }
    & "$scratch\Verify.exe" $scratch $output
    if ($LASTEXITCODE -ne 0) { throw 'Verification failed.' }
    $artifact = Get-Item -LiteralPath $scratch
    if ($artifact.Parent.FullName.TrimEnd('\') -eq ([IO.Path]::GetTempPath()).TrimEnd('\') -and $artifact.Name -match '^ShixuQA-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $artifact.FullName -Recurse -Force
    }
}
