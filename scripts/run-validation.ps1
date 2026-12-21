param(
    [Parameter(Mandatory=$true)][string]$Candidate,
    [Parameter(Mandatory=$true)][string]$OutputDirectory,
    [string[]]$Phase = @('core','installer','catalog-smoke','catalog-full','ui'),
    [string]$CatalogSmokeReport,
    [string]$PayloadDirectory,
    [string]$FixtureRoot
)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$workspace = Split-Path -Parent $project
if (-not $FixtureRoot) { $FixtureRoot = Join-Path $project '.scratch/o1' }
if (-not $PayloadDirectory) { $PayloadDirectory = Join-Path $workspace 'dist/ZeusTools/0.1-beta/optimization-phase1/payload' }
$csc = 'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
function Build-Probe([string]$Name,[bool]$ReferenceProduct) {
    $exe = Join-Path $OutputDirectory ($Name+'.exe')
    $compile = @('/nologo','/target:exe','/codepage:65001','/reference:System.Core.dll','/reference:System.Web.Extensions.dll',('/out:'+$exe))
    if ($ReferenceProduct) { $compile += ('/reference:'+$Candidate) }
    $compile += (Join-Path $project ('tests/'+$Name+'.cs'))
    & $csc @compile
    if ($LASTEXITCODE -ne 0) { throw ($Name+' compilation failed') }
    return $exe
}
foreach ($part in $Phase) {
    if ($part -eq 'core' -or $part -eq 'core-smoke') {
        $exe = Build-Probe 'UnifiedCoreProbe' $false
        if ($part -eq 'core-smoke') {
            & $exe $Candidate (Join-Path $workspace 'dist/ZeusTools/0.1-beta/offline-inputs') (Join-Path $OutputDirectory 'core-check.json') 'smoke'
        } else {
            & $exe $Candidate (Join-Path $workspace 'dist/ZeusTools/0.1-beta/offline-inputs') (Join-Path $OutputDirectory 'core-check.json')
        }
    } elseif ($part -eq 'payload') {
        $exe = Build-Probe 'UnifiedPayloadProbe' $false
        & $exe $Candidate (Join-Path $PayloadDirectory 'unified-payload.json') (Join-Path $OutputDirectory 'payload-check.json')
    } elseif ($part -eq 'installer') {
        $exe = Build-Probe 'UnifiedInstallerProbe' $true
        # Assembly resolution uses the exact input assembly, without changing its bytes.
        $localAssembly = Join-Path $OutputDirectory ([IO.Path]::GetFileName($Candidate))
        if ([IO.Path]::GetFullPath($localAssembly) -ne [IO.Path]::GetFullPath($Candidate)) { Copy-Item -LiteralPath $Candidate -Destination $localAssembly -Force }
        & $exe (Join-Path $FixtureRoot ('installer-'+[Guid]::NewGuid().ToString('N').Substring(0,8))) (Join-Path $OutputDirectory 'installer-check.json')
    } elseif ($part -eq 'modifier') {
        $exe = Build-Probe 'UnifiedModifierResetProbe' $true
        $localAssembly = Join-Path $OutputDirectory ([IO.Path]::GetFileName($Candidate))
        if ([IO.Path]::GetFullPath($localAssembly) -ne [IO.Path]::GetFullPath($Candidate)) { Copy-Item -LiteralPath $Candidate -Destination $localAssembly -Force }
        & $exe (Join-Path $workspace 'dist/ZeusTools/0.1-beta/model-reference') (Join-Path $FixtureRoot ('modifier-'+[Guid]::NewGuid().ToString('N').Substring(0,8))) (Join-Path $OutputDirectory 'modifier-check.json') (Get-FileHash -LiteralPath $Candidate -Algorithm SHA256).Hash.ToLowerInvariant()
    } elseif ($part -eq 'catalog-smoke' -or $part -eq 'catalog-full') {
        $exe = Build-Probe 'UnifiedCatalogProbe' $false
        if ($part -eq 'catalog-smoke') {
            & $exe $Candidate (Join-Path $OutputDirectory 'catalog-smoke.json') 'smoke'
        } else {
            if (-not $CatalogSmokeReport) { $CatalogSmokeReport = Join-Path $OutputDirectory 'catalog-smoke.json' }
            & $exe $Candidate (Join-Path $OutputDirectory 'catalog-full.json') 'full' $CatalogSmokeReport
        }
    } elseif ($part -eq 'ui') {
        $fixture = Join-Path $FixtureRoot ('legacy-ui-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
        New-Item -ItemType Directory -Force -Path $fixture | Out-Null
        Copy-Item -LiteralPath (Join-Path $workspace 'dist/ZeusTools/0.1-beta/offline-inputs/gog.exe.bin') -Destination (Join-Path $fixture 'Zeus.exe') -Force
        Add-Type -Path (Join-Path $project '.scratch/unified-v1/ui-probe.cs') -ReferencedAssemblies System.Windows.Forms,System.Drawing,System.Core
        $message = [UnifiedUiProbe]::Run($Candidate,$fixture)
        $message | Set-Content -LiteralPath (Join-Path $OutputDirectory 'ui-check.txt') -Encoding UTF8
        Write-Output $message
    } else { throw ('Unknown validation phase '+$part) }
    if ($part -ne 'ui' -and $LASTEXITCODE -ne 0) { throw ($part+' checks failed') }
}
