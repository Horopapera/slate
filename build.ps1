# Builds Slate with the C# compiler that ships with Visual Studio Build Tools and the .NET Framework already in Windows.
# No packages, nothing downloaded. Two compiler calls: Slate.exe, then SlateSetup.exe (the installer, with Slate.exe inside).
#
#   .\build.ps1             build bin\Slate.exe and bin\SlateSetup.exe
#   .\build.ps1 -Install    build, then install or update Slate on this PC (keeps your data and settings)
param([switch]$Install)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe'
if (-not (Test-Path $csc)) { throw "C# compiler not found at $csc" }
$fx = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$base = @(
  "$fx\mscorlib.dll", "$fx\System.dll", "$fx\System.Core.dll", "$fx\System.Xaml.dll", "$fx\Microsoft.CSharp.dll",
  "$fx\WPF\WindowsBase.dll", "$fx\WPF\PresentationCore.dll", "$fx\WPF\PresentationFramework.dll"
)
$slateOnly = @(
  "$fx\System.Drawing.dll", "$fx\System.Windows.Forms.dll", "$fx\System.Web.Extensions.dll", "$fx\System.Management.dll",
  # Windows' own composition layer (for real glass), described by metadata that ships inside Windows:
  "$env:WINDIR\System32\WinMetadata\Windows.UI.winmd", "$env:WINDIR\System32\WinMetadata\Windows.Foundation.winmd",
  # the media session (Media.cs) and the streams its album art comes in:
  "$env:WINDIR\System32\WinMetadata\Windows.Media.winmd", "$env:WINDIR\System32\WinMetadata\Windows.Storage.winmd",
  "$fx\System.Runtime.dll", "$fx\System.Runtime.WindowsRuntime.dll", "$fx\System.Runtime.InteropServices.WindowsRuntime.dll",
  "$fx\System.Numerics.dll",
  "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\System.Numerics.Vectors\v4.0_4.0.0.0__b03f5f7f11d50a3a\System.Numerics.Vectors.dll"
)
function Refs($list) { $list | ForEach-Object { "/reference:$_" } }
New-Item -ItemType Directory -Force "$here\bin", "$here\assets" | Out-Null
$out = "$here\bin\Slate.exe"
$ico = "$here\assets\Slate.ico"
$common = @('/nologo', '/noconfig', '/nostdlib+', '/target:winexe', '/platform:x64', '/optimize+', '/langversion:latest', '/nowarn:1701,1702')

function Build-Slate {
  $iconArg = @(); if (Test-Path $ico) { $iconArg = @("/win32icon:$ico") }
  # the animated group icons: each assets\icons\<name>.png is a sheet of frames, built in as Slate.Icon.<name>
  $icons = @(Get-ChildItem "$here\assets\icons\*.png" -ErrorAction SilentlyContinue | ForEach-Object { "/resource:$($_.FullName),Slate.Icon.$($_.BaseName)" })
  & $csc @common @iconArg "/out:$out" @icons @(Refs ($base + $slateOnly)) (Get-ChildItem "$here\src\*.cs" | ForEach-Object { $_.FullName })
  if ($LASTEXITCODE -ne 0) { throw "Build failed" }
}

Build-Slate
if (-not (Test-Path $ico)) {
  # First build on a fresh checkout: Slate draws its own icon, then is built once more with it.
  $p = Start-Process $out -ArgumentList '--make-icon', "`"$ico`"" -PassThru -Wait
  if ($p.ExitCode -eq 0 -and (Test-Path $ico)) { Build-Slate }
}
"Built $out"

$setup = "$here\bin\SlateSetup.exe"
$iconArg = @(); if (Test-Path $ico) { $iconArg = @("/win32icon:$ico") }
& $csc @common @iconArg "/out:$setup" "/resource:$out,Slate.Payload" @(Refs $base) "$here\setup\Setup.cs" "$here\src\Outside.cs"
if ($LASTEXITCODE -ne 0) { throw "Installer build failed" }
"Built $setup"

if ($Install) {
  # WaitForExit waits for the installer only. (Start-Process -Wait would also wait for Slate, which the installer starts.)
  $p = Start-Process $setup -ArgumentList '/quiet' -PassThru
  $null = $p.Handle   # keeps the exit code readable after the process ends
  $p.WaitForExit()
  if ($p.ExitCode -ne 0) { throw "Install failed (see $env:TEMP\SlateSetup.log)" }
  "Installed to $env:LOCALAPPDATA\Programs\Slate"
}
