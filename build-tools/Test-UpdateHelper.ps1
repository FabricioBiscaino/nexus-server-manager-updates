param([Parameter(Mandatory=$true)][string]$HelperExecutable, [Parameter(Mandatory=$true)][string]$TestDirectory)
$ErrorActionPreference = 'Stop'
$TestDirectory = [IO.Path]::GetFullPath($TestDirectory)
if (Test-Path -LiteralPath $TestDirectory) { throw 'Use uma pasta de teste nova.' }
$stage = Join-Path $TestDirectory '.nexus-updates\staging\helper-test'
$backup = Join-Path $TestDirectory '.nexus-updates\history\helper-test'
New-Item -ItemType Directory -Path (Join-Path $stage 'payload') -Force | Out-Null
$fixtureCode = @'
using System;
using System.IO;
using System.Threading;
class Fixture {
    static void Main(string[] args) {
        string root = AppDomain.CurrentDomain.BaseDirectory;
        if (args.Length > 0) { Thread.Sleep(3000); File.WriteAllText(Path.Combine(root, "parent-exited.txt"), "done"); }
        else File.WriteAllText(Path.Combine(root, "restarted.txt"), "done");
    }
}
'@
$fixtureSource = Join-Path $TestDirectory 'Fixture.cs'
[IO.File]::WriteAllText($fixtureSource, $fixtureCode)
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /target:winexe "/out:$TestDirectory\NexusServerManager.exe" $fixtureSource
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar fixture.' }
[IO.File]::WriteAllText((Join-Path $TestDirectory 'Nexus.ico'), 'original icon')
$payload = Join-Path $stage 'payload\Nexus.ico'
[IO.File]::WriteAllText($payload, 'updated icon')
$helper = Join-Path $stage 'NexusUpdate.exe'
Copy-Item -LiteralPath $HelperExecutable -Destination $helper
$parent = Start-Process -FilePath (Join-Path $TestDirectory 'NexusServerManager.exe') -ArgumentList '--wait' -WindowStyle Hidden -PassThru
$plan = New-Object Xml.XmlDocument
$root = $plan.CreateElement('NexusUpdatePlan'); [void]$plan.AppendChild($root)
$values = [ordered]@{TargetDirectory=$TestDirectory; StageDirectory=$stage; BackupDirectory=$backup; Version='1.0.4.0'; PreviousVersion='1.0.3.0'; ParentPid=$parent.Id; ParentStartTicks=$parent.StartTime.ToUniversalTime().Ticks; Completed='false'}
foreach ($entry in $values.GetEnumerator()) { $element=$plan.CreateElement($entry.Key); $element.InnerText=[string]$entry.Value; [void]$root.AppendChild($element) }
$files=$plan.CreateElement('Files'); [void]$root.AppendChild($files)
$file=$plan.CreateElement('NexusUpdateFile'); [void]$files.AppendChild($file)
$values=[ordered]@{Path='Nexus.ico'; Sha256=(Get-FileHash -LiteralPath $payload -Algorithm SHA256).Hash.ToLowerInvariant(); Size=(Get-Item -LiteralPath $payload).Length; Remove='false'; Existed='false'; OriginalSize=0}
foreach ($entry in $values.GetEnumerator()) { $element=$plan.CreateElement($entry.Key); $element.InnerText=[string]$entry.Value; [void]$file.AppendChild($element) }
$planPath=Join-Path $stage 'plan.xml'; $plan.Save($planPath)
$process=Start-Process -FilePath $helper -ArgumentList @('--apply-update', ('"'+$planPath+'"')) -WorkingDirectory $stage -WindowStyle Hidden -PassThru
if (-not $process.WaitForExit(30000)) { throw 'O helper nao terminou em 30 segundos.' }
if ($process.ExitCode -ne 0) { throw "O helper terminou com codigo $($process.ExitCode)." }
for ($attempt=0; $attempt -lt 20 -and -not (Test-Path -LiteralPath (Join-Path $TestDirectory 'restarted.txt')); $attempt++) { Start-Sleep -Milliseconds 100 }
if (-not (Test-Path -LiteralPath (Join-Path $TestDirectory 'parent-exited.txt'))) { throw 'O helper nao aguardou o encerramento do processo anterior.' }
if (-not (Test-Path -LiteralPath (Join-Path $TestDirectory 'restarted.txt'))) { throw 'O aplicativo nao foi reaberto.' }
if ([IO.File]::ReadAllText((Join-Path $TestDirectory 'Nexus.ico')) -ne 'updated icon') { throw 'Atualizacao nao aplicada.' }
if ([IO.File]::ReadAllText((Join-Path $backup 'original\Nexus.ico')) -ne 'original icon') { throw 'Backup ausente.' }
Write-Output 'PASS detached helper: waited for parent, replaced file, saved backup and restarted application.'
