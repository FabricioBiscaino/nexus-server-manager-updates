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
& (Join-Path $PSScriptRoot 'Publicar-CanalPrivado.ps1') @PSBoundParameters