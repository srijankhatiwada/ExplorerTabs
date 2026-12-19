# Builds dist\ExplorerTabs.exe and dist\ExplorerTabsSetup.exe (the setup has the app embedded).
# Needs only Windows: it uses the C# compiler that ships with .NET Framework 4.x.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs = '/r:Microsoft.CSharp.dll', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Core.dll'
$wpf = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\WPF'
$appRefs = $refs + "/r:$wpf\UIAutomationClient.dll", "/r:$wpf\UIAutomationTypes.dll" # UI Automation: switching tabs
New-Item -ItemType Directory -Force dist | Out-Null

& $csc /nologo /target:winexe /optimize /out:dist\ExplorerTabs.exe @appRefs ExplorerTabs.cs
if ($LASTEXITCODE) { throw 'ExplorerTabs.exe failed to build' }

& $csc /nologo /target:winexe /optimize /out:dist\ExplorerTabsSetup.exe '/resource:dist\ExplorerTabs.exe,ExplorerTabs.exe' @refs Setup.cs
if ($LASTEXITCODE) { throw 'ExplorerTabsSetup.exe failed to build' }

# The same setup file, named so that it uninstalls when double-clicked.
Copy-Item dist\ExplorerTabsSetup.exe dist\ExplorerTabsUninstall.exe -Force

Get-ChildItem dist\*.exe | ForEach-Object { '{0,-22} {1,7:N0} bytes  v{2}' -f $_.Name, $_.Length, $_.VersionInfo.FileVersion }
