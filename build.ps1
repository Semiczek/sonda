param([string]$OutDir=(Join-Path $PSScriptRoot 'bin'),[switch]$Test)
$ErrorActionPreference='Stop'
$fw=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath "$fw\csc.exe")) { throw 'Requires Windows and .NET Framework 4.8.' }
$OutDir=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDir)
[void][System.IO.Directory]::CreateDirectory($OutDir)
$compiler=Join-Path $fw 'csc.exe'
$flags=@('/nologo','/codepage:65001','/optimize+','/platform:anycpu',"/r:$fw\WPF\PresentationFramework.dll","/r:$fw\WPF\PresentationCore.dll","/r:$fw\WPF\WindowsBase.dll","/r:$fw\System.Xaml.dll","/resource:$PSScriptRoot\Shell.xaml,Sonda.Shell.xaml")
$flags+="/r:$fw\System.Management.dll"
$flags+="/r:$fw\System.Security.dll"
$src=@('Hardware.cs','Monitor.cs','Presentation.cs','App.cs','Energy.cs','EnergyView.cs','Metrics.cs','Profile.cs','Ultra.cs','PanelControl.cs','Notebook.cs','UiText.cs') | ForEach-Object {Join-Path $PSScriptRoot $_}
if (Test-Path -LiteralPath "$PSScriptRoot\Sonda.ico") { $flags+="/win32icon:$PSScriptRoot\Sonda.ico" }
if ($Test) {
  & $compiler @flags /target:exe /main:Sonda.Test "/out:$OutDir\Sonda.Test.exe" @src "$PSScriptRoot\Test.cs"
} else {
  & $compiler @flags /target:winexe "/out:$OutDir\Sonda-2.0.exe" @src
}
if ($LASTEXITCODE -ne 0) {throw 'Build failed.'}
