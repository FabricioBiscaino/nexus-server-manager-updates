param([string]$TestDirectory)
$ErrorActionPreference = 'Stop'
$sourceRoot = Split-Path $PSScriptRoot -Parent
if (-not $TestDirectory) { $TestDirectory = Join-Path $sourceRoot 'test-results\plugins' }
$TestDirectory = [IO.Path]::GetFullPath($TestDirectory)
New-Item -ItemType Directory -Path $TestDirectory -Force | Out-Null
$compiler = Join-Path $sourceRoot 'packages\Microsoft.CodeDom.Providers.DotNetCompilerPlatform.3.6.0\tools\Roslyn472\csc.exe'
$referencesRoot = Join-Path $PSScriptRoot 'net472\build\.NETFramework\v4.7.2'
$json = Join-Path $sourceRoot 'packages\Newtonsoft.Json.13.0.2\lib\net45\Newtonsoft.Json.dll'
$references = @('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Net.Http.dll','System.IO.Compression.dll','PresentationFramework.dll','WindowsBase.dll') | ForEach-Object { '/reference:' + (Join-Path $referencesRoot $_) }
& $compiler /nologo /target:exe /nostdlib+ /out:"$TestDirectory\CatalogTests.exe" $references "/reference:$json" (Join-Path $PSScriptRoot 'Test-PluginCatalog.cs') (Join-Path $sourceRoot 'NexusServerManager\NexusUpdateEngine.cs') (Join-Path $sourceRoot 'NexusServerManager\NexusPluginCatalog.cs')
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar testes de plugins.' }
Copy-Item -LiteralPath $json -Destination $TestDirectory -Force
& (Join-Path $TestDirectory 'CatalogTests.exe') (Join-Path $TestDirectory ('fixtures-' + [guid]::NewGuid().ToString('N')))
if ($LASTEXITCODE -ne 0) { throw 'Falha nos testes do catalogo.' }
