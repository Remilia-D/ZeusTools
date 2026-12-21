param([Parameter(Mandatory=$true)][string]$InputExe,[Parameter(Mandatory=$true)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$r=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$t=Join-Path $r 'ZeusTools/.scratch/data-limits-v1/extractor'
New-Item -ItemType Directory -Force $t | Out-Null
$arguments=@('/nologo','/platform:x64','/r:System.Core.dll','/r:System.Web.Extensions.dll',('/out:'+(Join-Path $t 'ExtractLimits.exe')))
foreach($name in @('X86.cs','Dis.cs','Code.cs','Stack.cs','Limits.cs')) {$arguments+=(Get-Item (Join-Path $r ('third-party/zeus-limit-patcher-9a842fc/src/'+$name))).FullName}
$arguments+=(Join-Path $PSScriptRoot 'ExtractDataLimits.cs')
& 'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe' @arguments
if($LASTEXITCODE -ne 0){throw 'Extractor compile failed'}
& (Join-Path $t 'ExtractLimits.exe') $InputExe $OutputDirectory
if($LASTEXITCODE -ne 0){throw 'Extraction failed'}
