param(
    [Parameter(Mandatory=$true)][string]$CandidateDirectory,
    [string]$TestedDevelopmentAssembly,
    [switch]$IdentityOnly
)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$workspace = Split-Path -Parent $project
if (-not $TestedDevelopmentAssembly) {
    $TestedDevelopmentAssembly = Join-Path $workspace 'dist/ZeusTools/0.2-beta/world-map-optimization/dev/ZeusTools.Dev.dll'
}
$name = '宙斯与波塞冬游戏工具0.2-beta'
$candidate = Join-Path $CandidateDirectory ($name+'.exe')
$zip = Join-Path $CandidateDirectory ($name+'.zip')
# Exercise the final executable assembly on the six real boundary inputs only.
if (-not $IdentityOnly) {
    & (Join-Path $PSScriptRoot 'run-validation.ps1') -Candidate $candidate -OutputDirectory $CandidateDirectory -Phase @('core-smoke')
}
$probe = Join-Path $CandidateDirectory 'FinalPackageProbe.exe'
& 'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe' /nologo /target:exe /codepage:65001 /reference:System.Core.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll ('/out:'+$probe) (Join-Path $project 'tests/FinalPackageProbe.cs')
if ($LASTEXITCODE -ne 0) { throw 'Final package verifier compilation failed' }
& $probe $candidate $zip $TestedDevelopmentAssembly $workspace (Join-Path $CandidateDirectory 'final-package-check.json')
if ($LASTEXITCODE -ne 0) { throw 'Final package verification failed' }
