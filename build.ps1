$ErrorActionPreference = "Stop"

$fw = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$csc = "$fw\csc.exe"
$wpf = "$fw\WPF"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$outExe = Join-Path $root "DesktopStickyNotes.exe"
$icoPath = Join-Path $root "app.ico"
$manifestPath = Join-Path $root "app.manifest"

$sources = @(
    (Join-Path $root "src\Models.cs"),
    (Join-Path $root "src\UiStyles.cs"),
    (Join-Path $root "src\SoundService.cs"),
    (Join-Path $root "src\EdgeCapsuleQueueWindow.cs"),
    (Join-Path $root "src\CalendarWindow.cs"),
    (Join-Path $root "src\Win32Interop.cs"),
    (Join-Path $root "src\StorageService.cs"),
    (Join-Path $root "src\ReminderDialog.cs"),
    (Join-Path $root "src\NoteWindow.cs"),
    (Join-Path $root "src\MainBoardWindow.cs"),
    (Join-Path $root "src\AppController.cs"),
    (Join-Path $root "src\Program.cs")
)

$args = @(
    "/nologo",
    "/target:winexe",
    "/optimize+",
    "/utf8output",
    "/out:$outExe",
    "/r:$wpf\PresentationFramework.dll",
    "/r:$wpf\PresentationCore.dll",
    "/r:$wpf\WindowsBase.dll",
    "/r:$fw\System.Xaml.dll",
    "/r:$fw\System.Windows.Forms.dll",
    "/r:$fw\System.Drawing.dll",
    "/r:$fw\System.Runtime.Serialization.dll",
    "/r:$fw\System.Xml.dll"
)
if (Test-Path $icoPath) {
    $args += "/win32icon:$icoPath"
}
if (Test-Path $manifestPath) {
    $args += "/win32manifest:$manifestPath"
}
$args += $sources

Write-Host "Compiling DesktopStickyNotes.exe..."
& $csc @args
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

$info = Get-Item $outExe
Write-Host ("Build succeeded: {0} ({1:N1} KB)" -f $info.FullName, ($info.Length / 1KB))
