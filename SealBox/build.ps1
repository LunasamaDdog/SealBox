# Build SealBox.exe  (.NET Framework 4.x, single file, no external dependencies)
# Usage:  powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = 'Stop'

$root = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }

$srcDir = Join-Path $root 'src'
$outExe = Join-Path $root 'SealBox.exe'
$icon = Join-Path $srcDir 'app.ico'
$manifest = Join-Path $srcDir 'app.manifest'

Write-Host '=============================================='
Write-Host ' SealBox build'
Write-Host '=============================================='

# ---------------------------------------------------------------- 1. reference assemblies
$frameworkRoot = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework'
$refDir = $null
foreach ($version in @('v4.8', 'v4.7.2', 'v4.7.1', 'v4.7', 'v4.6.2', 'v4.6.1', 'v4.6', 'v4.5.2', 'v4.5.1', 'v4.5')) {
    $candidate = Join-Path $frameworkRoot $version
    if (Test-Path (Join-Path $candidate 'mscorlib.dll')) { $refDir = $candidate; break }
}
if (-not $refDir) {
    throw "Reference assemblies not found under $frameworkRoot. Install the .NET Framework targeting pack."
}
Write-Host ("reference assemblies : {0}" -f $refDir)

# ---------------------------------------------------------------- 2. compiler (Roslyn preferred)
$cscDll = $null
$sdkRoot = 'C:\Program Files\dotnet\sdk'
if (Test-Path $sdkRoot) {
    $sdks = Get-ChildItem $sdkRoot -Directory | Sort-Object Name -Descending
    foreach ($sdk in $sdks) {
        $candidate = Join-Path $sdk.FullName 'Roslyn\bincore\csc.dll'
        if (Test-Path $candidate) { $cscDll = $candidate; break }
    }
}

$legacyCsc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $legacyCsc)) { $legacyCsc = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe' }

# ---------------------------------------------------------------- 3. sources
$sources = Get-ChildItem -Path $srcDir -Recurse -Filter *.cs | Sort-Object FullName | ForEach-Object { $_.FullName }
if ($sources.Count -eq 0) { throw "No .cs files found under $srcDir" }
Write-Host ("source files         : {0}" -f $sources.Count)

$refs = @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Xml.dll')
$refArgs = @()
foreach ($r in $refs) {
    $path = Join-Path $refDir $r
    if (Test-Path $path) { $refArgs += ('/reference:"{0}"' -f $path) }
}

$commonArgs = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    '/codepage:65001',
    '/nostdlib+',
    '/langversion:latest',
    ('/out:"{0}"' -f $outExe)
)
if (Test-Path $icon) { $commonArgs += ('/win32icon:"{0}"' -f $icon) }
if (Test-Path $manifest) { $commonArgs += ('/win32manifest:"{0}"' -f $manifest) }
$commonArgs += $refArgs

$sourceArgs = $sources | ForEach-Object { '"{0}"' -f $_ }

# ---------------------------------------------------------------- 4. compile
if ($cscDll) {
    Write-Host ("compiler             : Roslyn ({0})" -f $cscDll)
    $arguments = @($cscDll) + $commonArgs + $sourceArgs
    & dotnet @arguments
    $exit = $LASTEXITCODE
} elseif (Test-Path $legacyCsc) {
    # 系统自带的 C# 编译器（任何 Windows 10/11 都有），自动引用常用程序集
    Write-Host ("compiler             : in-box csc.exe ({0})" -f $legacyCsc)
    $legacyArgs = @(
        '/nologo',
        '/target:winexe',
        '/optimize+',
        '/codepage:65001',
        ('/out:"{0}"' -f $outExe)
    )
    if (Test-Path $icon) { $legacyArgs += ('/win32icon:"{0}"' -f $icon) }
    if (Test-Path $manifest) { $legacyArgs += ('/win32manifest:"{0}"' -f $manifest) }
    $arguments = $legacyArgs + $sourceArgs
    & $legacyCsc @arguments
    $exit = $LASTEXITCODE
} else {
    throw 'No C# compiler found.'
}

if ($exit -ne 0) {
    Write-Host ''
    Write-Host ("BUILD FAILED (exit code {0})" -f $exit) -ForegroundColor Red
    exit $exit
}

if (-not (Test-Path $outExe)) { throw "Build reported success but $outExe is missing." }

$info = Get-Item $outExe
Write-Host ''
Write-Host ("OK -> {0}  ({1:N0} bytes)" -f $info.FullName, $info.Length) -ForegroundColor Green

# 输出 SHA-256 校验值，方便确认拷贝/传输过程没有损坏
$hash = (Get-FileHash -Path $outExe -Algorithm SHA256).Hash
$sumFile = Join-Path $root 'SHA256SUMS.txt'
Set-Content -Path $sumFile -Value ("{0}  SealBox.exe" -f $hash) -Encoding ASCII
Write-Host ("SHA-256 : {0}" -f $hash)
Write-Host ("saved   : {0}" -f $sumFile)
