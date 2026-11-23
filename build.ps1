$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe not found: $csc" }

$root = $PSScriptRoot
$manifest = Join-Path $root 'app.manifest'

$refs = @(
    'System.dll',
    'System.Core.dll',
    'System.Windows.Forms.dll',
    'System.Drawing.dll',
    'System.Net.Http.dll',
    'System.Security.dll'
) | ForEach-Object { "/r:$_" }

function Build-App($outName, $sources, $main, $icon) {
    if (-not $icon) { $icon = 'app.ico' }
    $out = Join-Path $root $outName
    $args = @(
        '/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/utf8output',
        "/out:$out", "/win32manifest:$manifest", "/win32icon:$root\$icon",
        "/resource:$root\$icon,app.ico"
    ) + $refs + @("/main:$main") + $sources
    & $csc @args
    if ($LASTEXITCODE -ne 0) { throw "build failed: $outName (exit $LASTEXITCODE)" }
    Write-Host ("built: {0} ({1:N0} bytes)" -f $out, (Get-Item $out).Length)
}

# main app
Build-App 'cfip-client.exe' @((Join-Path $root 'cfip-client.cs')) 'CfipClient.Program'

# standalone GitHub proxy app (shares the same sources)
Build-App 'gh-proxy.exe' @((Join-Path $root 'cfip-client.cs'), (Join-Path $root 'gh-proxy.cs')) 'CfipClient.GhProxyProgram' 'gh.ico'
