# Build the accompanying corresponding-source snapshot on Windows.
# This source-distribution helper does not certify a release or run a game.
param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$project=Join-Path $root 'ZeusTools'
if(-not $OutputDirectory){$OutputDirectory=Join-Path $root 'rebuilt'}
New-Item -ItemType Directory -Force -Path $OutputDirectory|Out-Null
$manifest=Get-Content -LiteralPath (Join-Path $root 'source-build-inputs.json') -Raw -Encoding UTF8|ConvertFrom-Json
$output=Join-Path $OutputDirectory '宙斯与波塞冬游戏工具0.2-beta.exe'
$arguments=@('/nologo','/target:winexe','/platform:anycpu','/codepage:65001','/optimize+',('/out:'+$output),'/reference:System.dll','/reference:System.Core.dll','/reference:System.Drawing.dll','/reference:System.Windows.Forms.dll','/reference:System.Web.Extensions.dll',('/win32icon:'+(Join-Path $project 'assets/Poseidon.ico')))
foreach($binding in $manifest.embedded_resources){$path=Join-Path $root $binding.path;if(-not(Test-Path -LiteralPath $path -PathType Leaf)){throw ('Missing resource '+$binding.path)};$arguments+=('/resource:'+$path+','+$binding.name)}
$arguments+=@(Get-ChildItem -LiteralPath (Join-Path $project 'src/ZeusTools') -Filter '*.cs' -File|Sort-Object Name|ForEach-Object FullName)
& 'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe' @arguments
if($LASTEXITCODE -ne 0){throw 'Compilation failed'}
Write-Output ('Rebuilt '+$output)
