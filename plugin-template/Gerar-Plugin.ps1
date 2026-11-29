param([string]$ConfigPath = (Join-Path $PSScriptRoot 'jogo.json'), [string]$OutputDirectory = (Join-Path $PSScriptRoot 'pronto'))
$ErrorActionPreference = 'Stop'
$config = [IO.File]::ReadAllText([IO.Path]::GetFullPath($ConfigPath)) | ConvertFrom-Json
if ($config.codigo -notmatch '^[A-Za-z][A-Za-z0-9_]{0,63}$') { throw 'codigo: use letras, numeros e sublinhado, comecando por letra.' }
if ([string]::IsNullOrWhiteSpace($config.nome)) { throw 'Preencha nome.' }
if ([string]::IsNullOrWhiteSpace($config.autor)) { throw 'Preencha autor.' }
if ($config.versao -notmatch '^\d+\.\d+\.\d+$') { throw 'versao deve ter o formato 1.0.0.' }
if ([string]$config.steamAppId -notmatch '^\d+$') { throw 'steamAppId deve conter somente numeros.' }
foreach ($field in @('porta','portaConsulta')) {
    if ([int]$config.$field -lt 1 -or [int]$config.$field -gt 65535) { throw "$field deve ficar entre 1 e 65535." }
}
if ([int]$config.maxJogadores -lt 1 -or [int]$config.maxJogadores -gt 100000) { throw 'maxJogadores invalido.' }
foreach ($field in @('loginAnonimo','capturarConsole')) {
    if ($config.$field -isnot [bool]) { throw "$field deve ser true ou false, sem aspas." }
}
$exe = [string]$config.executavel
if ([string]::IsNullOrWhiteSpace($exe) -or [IO.Path]::IsPathRooted($exe) -or $exe -match '[:*?"<>|]' -or $exe -notmatch '\.exe$') { throw 'executavel deve ser um caminho relativo para um arquivo .exe.' }
foreach ($part in ($exe -split '[/\\]')) {
    if ([string]::IsNullOrWhiteSpace($part) -or $part -in @('.','..') -or $part.EndsWith('.') -or $part.EndsWith(' ')) { throw 'Caminho do executavel invalido.' }
}
function Literal([object]$value) { return (ConvertTo-Json -InputObject ([string]$value) -Compress) }
$values = [ordered]@{
    '__CODIGO__'=[string]$config.codigo
    '__PLUGIN_NOME__'=(Literal ('Nexus.' + $config.codigo))
    '__AUTOR__'=(Literal $config.autor)
    '__VERSAO__'=(Literal $config.versao)
    '__APPID__'=(Literal $config.steamAppId)
    '__EXECUTAVEL__'=(Literal $config.executavel)
    '__ANONIMO__'=([string]$config.loginAnonimo).ToLowerInvariant()
    '__NOME__'=(Literal $config.nome)
    '__PORTA__'=(Literal $config.porta)
    '__CONSULTA__'=(Literal $config.portaConsulta)
    '__JOGADORES__'=(Literal $config.maxJogadores)
    '__MAPA__'=(Literal $config.mapa)
    '__PARAMETROS__'=(Literal $config.parametros)
    '__CONSOLE__'=([string]$config.capturarConsole).ToLowerInvariant()
    '__PARAR__'=(Literal $config.comandoParar)
}
$code = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Plugin.cs.modelo'))
foreach ($key in $values.Keys) { $code = $code.Replace($key,$values[$key]) }
$outputRoot = [IO.Path]::GetFullPath($OutputDirectory)
$pluginFolder = Join-Path $outputRoot ($config.codigo + '.cs')
New-Item -ItemType Directory -Path $pluginFolder -Force | Out-Null
$utf8 = New-Object Text.UTF8Encoding($false)
[IO.File]::WriteAllText((Join-Path $pluginFolder ($config.codigo + '.cs')),$code,$utf8)
$license = @"
MIT License

Copyright (c) $([DateTime]::Now.Year) $($config.autor)

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
"@
[IO.File]::WriteAllText((Join-Path $pluginFolder 'LICENSE.txt'),$license,$utf8)
$metadata = [ordered]@{
    Id=$config.codigo.ToLowerInvariant().Replace('_','-'); Name=$config.nome; Version=$config.versao
    MinimumNexusVersion='1.0.12'; EntryPoint=$config.codigo
    Description='Plugin personalizado criado para o Nexus Server Manager.'
    Notes='Preencha os dados reais do jogo. Modelo compilado; nenhum servidor de jogo foi instalado ou iniciado.'
    Author=$config.autor; Source='https://github.com/ElorinDev/nexus-server-manager'; License='MIT'
}
[IO.File]::WriteAllText((Join-Path $outputRoot 'metadata.json'),($metadata | ConvertTo-Json -Depth 5),$utf8)
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zipPath = Join-Path $outputRoot ('Nexus.' + $config.codigo + '-' + $config.versao + '.zip')
$temporaryZip = Join-Path $outputRoot ([guid]::NewGuid().ToString('N') + '.zip')
$zip = [IO.Compression.ZipFile]::Open($temporaryZip,[IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in Get-ChildItem -LiteralPath $pluginFolder -File) {
        $entryName = $config.codigo + '.cs/' + $file.Name
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file.FullName,$entryName,[IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $zip.Dispose() }
Copy-Item -LiteralPath $temporaryZip -Destination $zipPath -Force
Remove-Item -LiteralPath $temporaryZip -Force
Write-Output "Plugin: $pluginFolder"
Write-Output "ZIP para importar: $zipPath"
if ($config.steamAppId -eq '0') { Write-Warning 'Modelo gerado. Preencha steamAppId antes de instalar o servidor real.' }
