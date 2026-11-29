param([Parameter(Mandatory=$true)][string]$Executable,[Parameter(Mandatory=$true)][string]$GeneratedPlugin,[string]$TestDirectory)
$ErrorActionPreference = 'Stop'
$sourceRoot = Split-Path $PSScriptRoot -Parent
if (-not $TestDirectory) { $TestDirectory = Join-Path $sourceRoot 'test-results\sdk' }
$TestDirectory = [IO.Path]::GetFullPath($TestDirectory)
New-Item -ItemType Directory -Path (Join-Path $TestDirectory 'bin') -Force | Out-Null
$Executable = [IO.Path]::GetFullPath($Executable)
$compiler = Join-Path $sourceRoot 'packages\Microsoft.CodeDom.Providers.DotNetCompilerPlatform.3.6.0\tools\Roslyn472\csc.exe'
$referenceRoot = Join-Path $PSScriptRoot 'net472\build\.NETFramework\v4.7.2'
$json = Join-Path $sourceRoot 'packages\Newtonsoft.Json.13.0.2\lib\net45\Newtonsoft.Json.dll'
$refs = @('mscorlib.dll','System.dll','System.Core.dll','System.Runtime.Serialization.dll','PresentationFramework.dll','WindowsBase.dll','PresentationCore.dll','System.Xaml.dll') | ForEach-Object { '/reference:' + (Join-Path $referenceRoot $_) }
& $compiler /nologo /target:exe /nostdlib+ "/out:$TestDirectory\PluginSdkTests.exe" $refs "/reference:$Executable" (Join-Path $PSScriptRoot 'Test-PluginSdk.cs')
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar os testes do SDK.' }
Copy-Item -LiteralPath $Executable -Destination (Join-Path $TestDirectory 'NexusServerManager.exe') -Force
Copy-Item -LiteralPath ($Executable + '.config') -Destination (Join-Path $TestDirectory 'PluginSdkTests.exe.config') -Force
Copy-Item -LiteralPath (Join-Path $sourceRoot 'packages\MahApps.Metro.2.1.1\lib\net47\MahApps.Metro.dll') -Destination $TestDirectory -Force
Copy-Item -LiteralPath $json -Destination (Join-Path $TestDirectory 'bin\Newtonsoft.Json.dll') -Force
$env:ROSLYN_COMPILER_LOCATION = Split-Path $compiler -Parent
& (Join-Path $TestDirectory 'PluginSdkTests.exe') (Join-Path $TestDirectory 'fixtures') ([IO.Path]::GetFullPath($GeneratedPlugin)) (Join-Path $sourceRoot 'catalog\plugins\sources\rsdragonwilds\RSDragonwilds.cs')
if ($LASTEXITCODE -ne 0) { throw 'Falha nos testes de compatibilidade de plugins.' }
