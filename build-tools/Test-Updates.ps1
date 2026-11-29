param([Parameter(Mandatory=$true)][string]$Executable, [string]$TestDirectory, [switch]$CompileOnly)
$ErrorActionPreference = 'Stop'
$sourceRoot = Split-Path $PSScriptRoot -Parent
if (-not $TestDirectory) { $TestDirectory = Join-Path $sourceRoot 'test-results' }
$TestDirectory = [IO.Path]::GetFullPath($TestDirectory)
New-Item -ItemType Directory -Path $TestDirectory -Force | Out-Null
$compiler = Join-Path $sourceRoot 'packages\Microsoft.CodeDom.Providers.DotNetCompilerPlatform.3.6.0\tools\Roslyn472\csc.exe'
$referenceRoot = Join-Path $PSScriptRoot 'net472\build\.NETFramework\v4.7.2'
$json = Join-Path $sourceRoot 'packages\Newtonsoft.Json.13.0.2\lib\net45\Newtonsoft.Json.dll'
$references = @('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Net.Http.dll','System.IO.Compression.dll','PresentationFramework.dll','WindowsBase.dll','System.Xaml.dll') | ForEach-Object { '/reference:' + (Join-Path $referenceRoot $_) }
& $compiler /nologo /target:exe /nostdlib+ /out:"$TestDirectory\UpdateTests.exe" $references "/reference:$json" (Join-Path $PSScriptRoot 'Test-Updates.cs') (Join-Path $sourceRoot 'NexusServerManager\NexusUpdateEngine.cs') (Join-Path $sourceRoot 'NexusServerManager\NexusUpdater.cs')
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar testes do atualizador.' }
Copy-Item -LiteralPath $json -Destination (Join-Path $TestDirectory 'Newtonsoft.Json.dll') -Force
if ($CompileOnly) { return }
& (Join-Path $TestDirectory 'UpdateTests.exe') (Join-Path $TestDirectory 'fixtures') ([IO.Path]::GetFullPath($Executable))
if ($LASTEXITCODE -ne 0) { throw 'Falha nos testes do atualizador.' }
