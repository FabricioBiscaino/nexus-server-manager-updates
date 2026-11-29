param(
    [Parameter(Mandatory=$true)][string]$ProgramDirectory,
    [string]$Repository = 'ElorinDev/nexus-server-manager-updates',
    [string]$DownloadRepository = 'ElorinDev/nexus-server-manager',
    [string]$SoftwarePackage,
    [Parameter(Mandatory=$true)][string]$ReleaseNotesFile,
    [string]$OutputDirectory,
    [string[]]$AdditionalAssets = @(),
    [switch]$InitializePrivateChannel,
    [switch]$Publish
)
$ErrorActionPreference = 'Stop'
foreach ($repo in @($Repository,$DownloadRepository)) {
    if ($repo -notmatch '^[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_.-]+$') { throw 'Repositorio invalido.' }
}
if ($Repository -eq $DownloadRepository) { throw 'Use repositorios distintos para arquivo privado e download publico.' }
$ProgramDirectory = [IO.Path]::GetFullPath($ProgramDirectory)
$version = [version](Get-Item -LiteralPath (Join-Path $ProgramDirectory 'NexusServerManager.exe')).VersionInfo.FileVersion
$tag = 'v' + $version.ToString(3)
$packageName = 'Nexus-Server-Manager-' + $version.ToString(3)
if (-not $SoftwarePackage) { $SoftwarePackage = Join-Path (Split-Path $ProgramDirectory -Parent) ($packageName + '.zip') }
$SoftwarePackage = [IO.Path]::GetFullPath($SoftwarePackage)
if (-not (Test-Path -LiteralPath $SoftwarePackage -PathType Leaf)) { throw 'Gere primeiro o ZIP do software.' }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path (Split-Path $ProgramDirectory -Parent) ('publicacao-' + $tag) }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use uma pasta nova para os arquivos de publicacao.' }
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
$utf8 = New-Object Text.UTF8Encoding($false)
$entries = @()
$privateAssets = @()
$rootNames = @('NexusServerManager.exe','NexusServerManager.exe.config','LICENSE.txt','AVISOS.txt','LEIA-ME.txt')
foreach ($name in $rootNames) {
    $file = Get-Item -LiteralPath (Join-Path $ProgramDirectory $name)
    $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    $entries += [ordered]@{ path=$name; sha256=$hash; size=$file.Length }
}
# Verify that the public ZIP contains exactly the advertised application files.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($SoftwarePackage)
try {
    $seen = @{}
    foreach ($entry in $archive.Entries) {
        $entryName = $entry.FullName.Replace('\','/')
        if ($entryName -eq ($packageName + '/') -and $entry.Length -eq 0) { continue }
        $prefix = $packageName + '/'
        if (-not $entryName.StartsWith($prefix,[StringComparison]::Ordinal)) { throw 'Raiz do ZIP invalida.' }
        $relative = $entryName.Substring($prefix.Length)
        $expected = $entries | Where-Object { $_.path -ceq $relative }
        if (-not $expected -or $seen.ContainsKey($relative) -or $entry.Length -ne $expected.size) { throw 'Conteudo do ZIP invalido.' }
        $seen[$relative] = $true
        $stream = $entry.Open()
        $sha = [Security.Cryptography.SHA256]::Create()
        try { $actual = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','').ToLowerInvariant() }
        finally { $stream.Dispose(); $sha.Dispose() }
        if ($actual -ne $expected.sha256) { throw "Hash do ZIP diferente da compilacao: $relative" }
    }
    if ($seen.Count -ne $entries.Count) { throw 'ZIP incompleto.' }
} finally { $archive.Dispose() }
$packageHash = (Get-FileHash -LiteralPath $SoftwarePackage -Algorithm SHA256).Hash.ToLowerInvariant()
$feed = [ordered]@{
    schemaVersion=2; product='Nexus Server Manager'; version=$version.ToString()
    notes=[IO.File]::ReadAllText([IO.Path]::GetFullPath($ReleaseNotesFile))
    package=[ordered]@{ url="https://github.com/$DownloadRepository/releases/download/$tag/$packageName.zip"; sha256=$packageHash; size=(Get-Item -LiteralPath $SoftwarePackage).Length }
    files=$entries
}
$feedPath = Join-Path $OutputDirectory 'latest.json'
[IO.File]::WriteAllText($feedPath,($feed | ConvertTo-Json -Depth 8),$utf8)
Write-Output "Feed publico preparado: $feedPath. O codigo-fonte sera enviado somente ao arquivo privado."
if (-not $Publish) { return }
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'Autentique o GitHub CLI antes de publicar.' }
$publicVisibility = & gh repo view $DownloadRepository --json visibility --jq .visibility
if ($LASTEXITCODE -ne 0 -or $publicVisibility -ne 'PUBLIC') { throw 'O repositorio de downloads precisa ser publico.' }
$privateVisibility = & gh repo view $Repository --json visibility --jq .visibility
if ($LASTEXITCODE -ne 0) { throw 'Nao foi possivel consultar o arquivo tecnico.' }
if ($privateVisibility -ne 'PRIVATE' -and -not $InitializePrivateChannel) { throw 'O arquivo tecnico precisa ser privado. Use -InitializePrivateChannel na primeira migracao.' }
$existing = & gh release list --repo $DownloadRepository --limit 100 --json tagName --jq '.[].tagName'
if ($LASTEXITCODE -ne 0 -or $existing -contains $tag) { throw 'A versao ja existe ou nao foi possivel consultar as releases.' }

# Publish only the software ZIP, then expose the small feed. No private credential is shipped.
& gh release create $tag --repo $DownloadRepository --draft --title "Nexus Server Manager $($version.ToString(3))" --notes-file ([IO.Path]::GetFullPath($ReleaseNotesFile))
if ($LASTEXITCODE -ne 0) { throw 'Falha ao criar o download publico.' }
& gh release upload $tag ($SoftwarePackage + '#Baixar Nexus para Windows') --repo $DownloadRepository
if ($LASTEXITCODE -ne 0) { throw 'Falha no envio; o download permanece em rascunho.' }
& gh release edit $tag --repo $DownloadRepository --draft=false --latest
if ($LASTEXITCODE -ne 0) { throw 'Falha ao publicar o download.' }

$headers = @{ 'User-Agent'='Nexus-Publisher'; 'Accept'='application/vnd.github+json' }
$contentsUrl = "https://api.github.com/repos/$DownloadRepository/contents/updates/latest.json"
$old = $null
try { $old = Invoke-RestMethod -Uri $contentsUrl -Headers $headers }
catch { if ([int]$_.Exception.Response.StatusCode -ne 404) { throw } }
if ($old) {
    $oldFeed = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($old.content)) | ConvertFrom-Json
    if ([version]$oldFeed.version -ge $version) { throw 'O feed publico ja oferece esta versao ou uma versao superior.' }
}
$request = [ordered]@{ message="Publish Nexus $($version.ToString(3)) update feed"; content=[Convert]::ToBase64String([IO.File]::ReadAllBytes($feedPath)) }
if ($old) { $request.sha = $old.sha }
$requestPath = Join-Path $OutputDirectory 'feed-request.json'
[IO.File]::WriteAllText($requestPath,($request | ConvertTo-Json -Depth 8),$utf8)
& gh api --method PUT "repos/$DownloadRepository/contents/updates/latest.json" --input $requestPath --silent
if ($LASTEXITCODE -ne 0) { throw 'O ZIP foi publicado, mas falhou a atualizacao do feed publico.' }

# Verify the public download anonymously before changing the technical repository's visibility.
$verification = Join-Path $OutputDirectory 'software-verificado.zip'
Invoke-WebRequest -Uri $feed.package.url -OutFile $verification -Headers @{ 'User-Agent'='Nexus-Publisher' } -UseBasicParsing
if ((Get-FileHash -LiteralPath $verification -Algorithm SHA256).Hash.ToLowerInvariant() -ne $packageHash) { throw 'O download publico nao corresponde ao pacote.' }
if ($privateVisibility -ne 'PRIVATE') {
    & gh repo edit $Repository --visibility private --accept-visibility-change-consequences
    if ($LASTEXITCODE -ne 0) { throw 'O canal publico esta pronto, mas nao foi possivel tornar o arquivo tecnico privado.' }
}
$visibility = & gh repo view $Repository --json visibility --jq .visibility
if ($LASTEXITCODE -ne 0 -or $visibility -ne 'PRIVATE') { throw 'Privacidade do arquivo tecnico nao confirmada; fonte nao enviada.' }

# Source and audit files are uploaded only after private visibility has been confirmed.
$privateAssets = @($feedPath + '#Manifesto do canal publico')
foreach ($path in $AdditionalAssets) {
    $asset = [IO.Path]::GetFullPath($path)
    if ($asset -eq $SoftwarePackage) { continue }
    $privateAssets += $asset
}
$privateNotes = Join-Path $OutputDirectory 'private-notes.txt'
[IO.File]::WriteAllText($privateNotes,"Arquivo tecnico privado do Nexus $($version.ToString(3)).`nDownload publico: https://github.com/$DownloadRepository/releases/tag/$tag`n",$utf8)
& gh release create $tag --repo $Repository --draft --title "Nexus $($version.ToString(3)) - arquivo privado" --notes-file $privateNotes
if ($LASTEXITCODE -ne 0) { throw 'Falha ao criar o arquivo privado.' }
# GitHub may briefly return 404 for a new draft just after the visibility change.
for ($attempt = 1; $attempt -le 5; $attempt++) {
    & gh release upload $tag @privateAssets --repo $Repository --clobber
    if ($LASTEXITCODE -eq 0) { break }
    if ($attempt -lt 5) { Start-Sleep -Seconds 2 }
}
if ($LASTEXITCODE -ne 0) { throw 'Falha no envio privado; o download publico continua funcionando. O rascunho privado pode ser retomado com gh release upload.' }
& gh release edit $tag --repo $Repository --draft=false --latest
if ($LASTEXITCODE -ne 0) { throw 'Falha ao finalizar o arquivo privado.' }
Write-Output "Canal privado: https://github.com/$Repository"
Write-Output "Software publico: https://github.com/$DownloadRepository/releases/tag/$tag"
