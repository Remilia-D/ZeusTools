param(
    [string]$OutputDirectory,
    [string]$PayloadDirectory,
    [switch]$Development,
    [switch]$CoreOnly,
    [string]$VerificationRecord
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$workspace = Split-Path -Parent $projectRoot
if (-not $PayloadDirectory) { $PayloadDirectory = Join-Path $workspace 'dist/ZeusTools/0.1-beta/optimization-phase1/payload' }
$PayloadDirectory = [IO.Path]::GetFullPath($PayloadDirectory)
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $workspace 'dist/ZeusTools/0.2-beta/world-map-optimization/Windows-build' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$product = '宙斯与波塞冬游戏工具0.2-beta'
$output = Join-Path $OutputDirectory $(if ($Development) { 'ZeusTools.Dev.dll' } else { $product + '.exe' })
if (-not $Development -and ((Test-Path -LiteralPath $output) -or (Test-Path -LiteralPath (Join-Path $OutputDirectory 'build-manifest.json')))) { throw 'Select a new candidate directory before building; existing build evidence is preserved' }
$resources = @(
    @('model-capabilities.json','ZeusTweaker.model-capabilities.json'),
    @('model-field-schema.json','ZeusTweaker.model-field-schema.json'),
    @('figure-field-schema.json','ZeusTweaker.figure-field-schema.json'),
    @('t20-version-identities.json','ZeusTweaker.version-identities.json'),
    @('model-bilingual-labels.json','ZeusTweaker.model-bilingual-labels.json'),
    @('entity-contract.json','ZeusTweaker.entity-contract.json'),
    @('retired-market-recovery.json.gz','ZeusTweaker.retired-market-recovery.json.gz'),
    @('model-schema-trees.bin.gz','ZeusTweaker.model-schema-trees.bin.gz'),
    @('retired-market-trees.bin.gz','ZeusTweaker.retired-market-trees.bin.gz'),
    @('Poseidon.ico','ZeusTweaker.Poseidon.ico')
)
$target = if ($Development) { '/target:library' } else { '/target:winexe' }
$arguments = @('/nologo',$target,'/platform:anycpu','/codepage:65001','/optimize+',('/out:'+$output),
    '/reference:System.dll','/reference:System.Core.dll','/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll','/reference:System.Web.Extensions.dll')
$inputPaths = @()
$resourceBindings = @()
foreach ($resource in $resources) {
    $sourcePath = Join-Path $projectRoot ('assets/' + $resource[0])
    $path = $sourcePath
    $decodedSource = $null
    if ($resource[0].EndsWith('.json')) {
        $path = Join-Path $PayloadDirectory ('text-resources/' + $resource[0] + '.gz')
        $decodedSource = $sourcePath
        $inputPaths += $sourcePath
    }
    if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf) -or -not (Test-Path -LiteralPath $path -PathType Leaf)) { throw ('Missing input: '+$path) }
    $arguments += ('/resource:'+$path+','+$resource[1]); $inputPaths += $path
    $resourceBindings += [ordered]@{ name=$resource[1];path=$path;decoded_source=$decodedSource }
}
foreach ($name in @('unified-payload.json','unified-payload.bin')) {
    $sourcePath = Join-Path $PayloadDirectory $name
    $path = $sourcePath
    $decodedSource = $null
    if ($name.EndsWith('.json')) {
        $path = $sourcePath + '.gz'
        $decodedSource = $sourcePath
        $inputPaths += $sourcePath
    }
    if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf) -or -not (Test-Path -LiteralPath $path -PathType Leaf)) { throw ('Missing input: '+$path) }
    $arguments += ('/resource:'+$path+',ZeusTools.'+$name); $inputPaths += $path
    $resourceBindings += [ordered]@{ name=('ZeusTools.'+$name);path=$path;decoded_source=$decodedSource }
}
$sharedPath = Join-Path $workspace 'dist/ZeusTools/0.2-beta/qol-ui-migration/assets/shared-mainmenu.jpg.gz'
if (-not (Test-Path -LiteralPath $sharedPath -PathType Leaf)) { throw 'Missing shared resolution materials' }
$arguments += ('/resource:'+$sharedPath+',ZeusTools.shared-mainmenu.jpg.gz'); $inputPaths += $sharedPath
$resourceBindings += [ordered]@{ name='ZeusTools.shared-mainmenu.jpg.gz';path=$sharedPath;decoded_source=$null }
$inputPaths += (Join-Path $PayloadDirectory 'compressed-text-resources.json')
$arguments += ('/win32icon:'+(Join-Path $projectRoot 'assets/Poseidon.ico'))
$nativePath = Join-Path $projectRoot 'src/ZeusTools.Native/MarketStockRuntime.c'
$nativeGenerated = Get-Content -LiteralPath (Join-Path $projectRoot 'src/ZeusTools/MarketRuntimePayload.Generated.cs') -Raw -Encoding UTF8
if ($nativeGenerated -notmatch 'SourceSha256="([a-f0-9]{64})"' -or
    $Matches[1] -ne (Get-FileHash -LiteralPath $nativePath).Hash.ToLowerInvariant()) { throw 'Native source differs from embedded payload' }
$inputPaths += $nativePath
$qolGenerated = Get-Content -LiteralPath (Join-Path $projectRoot 'src/ZeusTools/QolRuntimePayload.Generated.cs') -Raw -Encoding UTF8
if ($qolGenerated -notmatch 'BuildInputsJsonBase64="([A-Za-z0-9+/=]+)"') { throw 'Missing QOL native build identities' }
$qolInputs = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($Matches[1])) | ConvertFrom-Json
$qolPaths = @{}
foreach ($row in $qolInputs) {
    if ($row.path -notmatch '^ZeusTools/(src/ZeusTools.Native|scripts)/[A-Za-z0-9_.-]+$' -or $qolPaths.ContainsKey($row.path) -or $row.sha256 -notmatch '^[a-f0-9]{64}$') { throw 'Invalid QOL native source identity' }
    $qolPaths[$row.path] = $true
    $path = Join-Path $workspace $row.path
    if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant() -ne $row.sha256) { throw ('QOL native input differs from embedded payload: '+$row.path) }
    $inputPaths += $path
}
if ($qolPaths.Count -lt 8) { throw 'Incomplete QOL native source identities' }
$limitsGenerated = Get-Content -LiteralPath (Join-Path $projectRoot 'src/ZeusTools/DataLimitRecipe.Generated.cs') -Raw -Encoding UTF8
if ($limitsGenerated -notmatch 'BuildInputsJsonBase64="([A-Za-z0-9+/=]+)"') { throw 'Missing data-limits recipe identities' }
$limitsInputs = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($Matches[1])) | ConvertFrom-Json
foreach ($row in $limitsInputs) {
    $path = Join-Path $workspace $row.path
    if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -ne $row.bytes -or (Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant() -ne $row.sha256) { throw ('Data-limits input differs from embedded recipe: '+$row.path) }
    $inputPaths += $path
}
$sources = @(Get-ChildItem -LiteralPath (Join-Path $projectRoot 'src/ZeusTools') -Filter '*.cs' -File | Sort-Object Name)
if ($CoreOnly) {
    if (-not $Development) { throw 'CoreOnly is a development check' }
    $sources = @($sources | Where-Object { $_.Name -notlike 'MainForm*.cs' -and $_.Name -notin @('Program.cs','UnifiedLocalizationPage.cs') })
}
$inputPaths += @($sources | ForEach-Object FullName)
$inputPaths = @($inputPaths | ForEach-Object { [IO.Path]::GetFullPath($_) } | Select-Object -Unique)
$before = @($inputPaths | ForEach-Object { [ordered]@{ path=$_.Substring($workspace.Length+1).Replace('\','/');bytes=(Get-Item -LiteralPath $_).Length;sha256=(Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant() } })
$inputSnapshots = @{}
foreach ($row in $before) { $inputSnapshots[$row.path] = $row }
$embeddedResources = @($resourceBindings | ForEach-Object {
    $relative = $_.path.Substring($workspace.Length+1).Replace('\','/')
    $row = $inputSnapshots[$relative]
    $entry = [ordered]@{ name=$_.name;path=$relative;bytes=$row.bytes;sha256=$row.sha256;encoding='raw' }
    if ($_.decoded_source) {
        $decodedRelative = $_.decoded_source.Substring($workspace.Length+1).Replace('\','/')
        $decoded = $inputSnapshots[$decodedRelative]
        $entry.encoding = 'gzip-json'
        $entry.decoded_source = $decodedRelative
        $entry.decoded_bytes = $decoded.bytes
        $entry.decoded_sha256 = $decoded.sha256
    }
    $entry
})
if (-not $Development) {
    if (-not $VerificationRecord) { $VerificationRecord = Join-Path $projectRoot '.scratch/world-map-optimization/build-admission.json' }
    $verificationBytes = [IO.File]::ReadAllBytes($VerificationRecord)
    $verification = [Text.Encoding]::UTF8.GetString($verificationBytes).TrimStart([char]0xFEFF) | ConvertFrom-Json
    if ($verification.passed -ne $true -or $verification.product_version -ne '0.2-beta') { throw 'Verification report is not admitted for this product' }
    $requiredRoles = @('runtime','core','installer','ui','payload','review')
    $actualRoles = @($verification.reports | ForEach-Object role | Sort-Object)
    if (($actualRoles -join ',') -ne (($requiredRoles | Sort-Object) -join ',')) { throw 'Required verification evidence is incomplete or duplicated' }
    $verifiedInputs = @{};foreach ($row in $verification.inputs) { if ($verifiedInputs.ContainsKey($row.path)) { throw 'Duplicate verified input' };$verifiedInputs[$row.path]=$row }
    if ($verifiedInputs.Count -ne $before.Count) { throw 'Verification input set differs' }
    foreach ($row in $before) {
        $expected = $verifiedInputs[$row.path]
        if (-not $expected -or $expected.sha256 -ne $row.sha256 -or $expected.bytes -ne $row.bytes) { throw ('Unverified product input: '+$row.path) }
    }
    foreach ($report in $verification.reports) {
        $path = Join-Path $workspace $report.path
        $raw = [IO.File]::ReadAllBytes($path)
        $hash = [Security.Cryptography.SHA256]::Create()
        try { $digest = ([BitConverter]::ToString($hash.ComputeHash($raw))).Replace('-','').ToLowerInvariant() } finally { $hash.Dispose() }
        if ($raw.LongLength -ne $report.bytes -or $digest -ne $report.sha256) { throw ('Evidence identity differs: '+$report.path) }
        $text = [Text.Encoding]::UTF8.GetString($raw).TrimStart([char]0xFEFF)
        if ($report.kind -eq 'json') {
            $actual = $text | ConvertFrom-Json
            if ($actual.passed -ne $true) { throw ('Evidence did not pass: '+$report.path) }
        } elseif ($report.kind -eq 'ui-text') {
            if ($text.Trim() -ne 'PASS 34 hidden UI checks') { throw 'UI report is not a real passing result' }
        } else { throw 'Unknown evidence kind' }
    }
}
$arguments += @($sources | ForEach-Object FullName)
& 'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe' @arguments
if ($LASTEXITCODE -ne 0) { throw 'C# compilation failed' }
foreach ($record in $before) {
    if ((Get-FileHash -LiteralPath (Join-Path $workspace $record.path)).Hash.ToLowerInvariant() -ne $record.sha256) { throw 'Input changed while compiling' }
}
$sha = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash.ToLowerInvariant()
$record = [ordered]@{ product=$product;version='0.2-beta';development=[bool]$Development;executable=$output;executable_sha256=$sha;inputs=$before;embedded_resources=$embeddedResources;runtime='C# / .NET Framework; no Python or old tool process';scope='offline build; game and visible UI validation pending' }
if (-not $Development) {
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($output)
    if ($version.ProductVersion -ne '0.2-beta' -or $version.FileVersion -ne '0.2.0.0' -or $version.ProductName -ne $product) { throw 'Compiled product identity differs' }
    Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
    $zip = Join-Path $OutputDirectory ($product+'.zip')
    if (Test-Path -LiteralPath $zip) { throw 'Candidate ZIP already exists' }
    $archive = [IO.Compression.ZipFile]::Open($zip,[IO.Compression.ZipArchiveMode]::Create)
    try { [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$output,([IO.Path]::GetFileName($output)),[IO.Compression.CompressionLevel]::Optimal) | Out-Null }
    finally { $archive.Dispose() }
    $record.archive = $zip
    $record.archive_sha256 = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    $record.file_version = $version.FileVersion
}
$record | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'build-manifest.json') -Encoding UTF8
Write-Output ('Built '+$output+' SHA-256 '+$sha)
