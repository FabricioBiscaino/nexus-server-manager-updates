param(
    [string]$ProjectDirectory = (Join-Path (Split-Path $PSScriptRoot -Parent) 'NexusServerManager'),
    [string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$sourceRoot = Split-Path $PSScriptRoot -Parent
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $sourceRoot 'compilado' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$ProjectDirectory = [IO.Path]::GetFullPath($ProjectDirectory)
$msbuild = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe'
if (-not (Test-Path -LiteralPath $msbuild)) { throw '.NET Framework 4.x de 64 bits nao encontrado.' }
$interopFile = Join-Path $PSScriptRoot 'Interop.NetFwTypeLib.dll'
if (-not (Test-Path -LiteralPath $interopFile)) {
    & (Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe') -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'Generate-Interop.ps1') -OutputPath $interopFile
    if ($LASTEXITCODE -ne 0) { throw 'Falha ao gerar a referencia COM.' }
}
$projectFile = Join-Path $ProjectDirectory 'NexusServerManager.csproj'
[xml]$doc = Get-Content -LiteralPath $projectFile -Raw
$namespaceUri = $doc.DocumentElement.NamespaceURI
$ns = New-Object Xml.XmlNamespaceManager($doc.NameTable)
$ns.AddNamespace('m', $namespaceUri)
$doc.DocumentElement.SetAttribute('ToolsVersion', '4.0')
$comRef = $doc.SelectSingleNode('//m:COMReference', $ns)
$newRef = $doc.CreateElement('Reference', $namespaceUri)
$newRef.SetAttribute('Include', 'Interop.NetFwTypeLib')
foreach ($entry in @(@('HintPath', $interopFile), @('EmbedInteropTypes', 'True'))) {
    $element = $doc.CreateElement($entry[0], $namespaceUri)
    $element.InnerText = $entry[1]
    [void]$newRef.AppendChild($element)
}
[void]$comRef.ParentNode.ReplaceChild($newRef, $comRef)
# Este target apenas distribui o compilador Roslyn para projetos web.
# O programa ja possui o compilador embutido em Resources/roslyn.zip.
foreach ($node in $doc.SelectNodes('//m:Import[contains(@Project,"Microsoft.CodeDom.Providers.DotNetCompilerPlatform.targets")]', $ns)) {
    [void]$node.ParentNode.RemoveChild($node)
}
$localProject = Join-Path $ProjectDirectory 'NexusServerManager.Local.csproj'
$doc.Save($localProject)
$referenceRoot = Join-Path $PSScriptRoot 'net472\build'
$referenceFramework = Join-Path $referenceRoot '.NETFramework\v4.7.2'
$compiler = Join-Path (Split-Path $ProjectDirectory -Parent) 'packages\Microsoft.CodeDom.Providers.DotNetCompilerPlatform.3.6.0\tools\Roslyn472'
if (-not (Test-Path -LiteralPath (Join-Path $referenceFramework 'mscorlib.dll'))) { throw 'Assemblies de referencia .NET 4.7.2 ausentes.' }
if (-not (Test-Path -LiteralPath (Join-Path $compiler 'csc.exe'))) { throw 'Compilador Roslyn ausente.' }
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$buildArguments = @(
    $localProject, '/t:Rebuild', '/p:Configuration=Release',
    "/p:CscToolPath=$compiler", "/p:TargetFrameworkRootPath=$referenceRoot",
    "/p:FrameworkPathOverride=$referenceFramework", "/p:OutputPath=$OutputDirectory\",
    '/verbosity:minimal', '/nologo'
)
& $msbuild @buildArguments
if ($LASTEXITCODE -ne 0) { throw "Compilacao falhou (codigo $LASTEXITCODE)." }
Write-Host "Executavel gerado em: $(Join-Path $OutputDirectory 'NexusServerManager.exe')"
