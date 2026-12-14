#requires -Version 5.1
[CmdletBinding()]
param([string]$LocalPackage)
$ErrorActionPreference = 'Stop'
if (-not [Environment]::Is64BitOperatingSystem -or -not $env:WINDIR) {throw 'Windows x64 required.'}
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {throw 'Missing .NET Framework C# compiler.'}
$src=Join-Path $PSScriptRoot 'src'
$out=Join-Path $PSScriptRoot 'bin\win-x64'
$cache=Join-Path $PSScriptRoot '.packages'
foreach ($folder in @($out,$cache)) {New-Item -ItemType Directory -Path $folder -Force | Out-Null}

$version='1.0.4370.26'
$packageName="microsoft.web.webview2.$version.nupkg"
$expectedHash='1C0DACAC84B70109B3FD42F90C53A0BA942ABC3A87590D7A4E0CCD86E4A06CF4'
if ($LocalPackage) {
    $package=(Resolve-Path -LiteralPath $LocalPackage).Path
} else {
    $package=Join-Path $cache $packageName
    if (-not (Test-Path -LiteralPath $package -PathType Leaf)) {
        $uri="https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$version/$packageName"
        $tls=[Net.ServicePointManager]::SecurityProtocol
        try {
            [Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
            Invoke-WebRequest -UseBasicParsing -Uri $uri -OutFile $package -TimeoutSec 90
        } finally {
            [Net.ServicePointManager]::SecurityProtocol=$tls
        }
    }
}
if ((Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash -ne $expectedHash) {
    throw 'Unexpected SHA-256 for the WebView2 package. Verify the version and source before continuing.'
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive=[IO.Compression.ZipFile]::OpenRead($package)
try {
    $files=@{
        'lib/net462/Microsoft.Web.WebView2.Core.dll'='Microsoft.Web.WebView2.Core.dll'
        'runtimes/win-x64/native/WebView2Loader.dll'='WebView2Loader.dll'
        'LICENSE.txt'='WebView2-LICENSE.txt'
    }
    foreach ($item in $files.GetEnumerator()) {
        $entry=$archive.GetEntry($item.Key)
        if (!$entry) { throw "Package missing $($item.Key)" }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,(Join-Path $out $item.Value),$true)
    }
} finally { $archive.Dispose() }
$files='Program.cs','Panel.cs','TrayGlyph.cs','Portal.cs','Probe.cs','Browser.cs','Monitor.cs','Updates.cs','Updater.cs' | ForEach-Object { Join-Path $src $_ }
$script=Join-Path $src 'form.js'
$icon=Join-Path $src 'app.ico'
$core=Join-Path $out 'Microsoft.Web.WebView2.Core.dll'
$exe=Join-Path $out '校园网助手.exe'
& $compiler /nologo /utf8output /codepage:65001 /platform:x64 /target:winexe /optimize+ "/win32icon:$icon" "/resource:$icon,app.ico" "/out:$exe" "/resource:$script,form.js" /r:System.IO.Compression.dll /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.Runtime.Serialization.dll /r:Microsoft.CSharp.dll "/r:$core" $files
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '使用说明.txt') -Destination $out -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LICENSE') -Destination $out -Force
Write-Output 'Build complete. Output is in bin\win-x64.'
