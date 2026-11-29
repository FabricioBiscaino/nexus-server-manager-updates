param([Parameter(Mandatory=$true)][string]$OutputPath)
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

public sealed class ImportNotify : ITypeLibImporterNotifySink {
    public void ReportEvent(ImporterEventKind kind, int code, string message) {
        Console.WriteLine(message);
    }
    public Assembly ResolveRef(object typeLib) {
        throw new InvalidOperationException("Unexpected type library dependency");
    }
}
public static class TypeLibBuild {
    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void LoadTypeLibEx(string file, int kind, out ITypeLib typeLib);
    public static void Generate(string source, string destination) {
        ITypeLib lib;
        LoadTypeLibEx(source, 2, out lib);
        try {
            var converter = new TypeLibConverter();
            var assembly = converter.ConvertTypeLibToAssembly(lib, destination,
                TypeLibImporterFlags.None, new ImportNotify(), null, null,
                "NetFwTypeLib", new Version(1, 0, 0, 0));
            assembly.Save(System.IO.Path.GetFileName(destination));
        } finally { Marshal.ReleaseComObject(lib); }
    }
}
'@
$OutputPath = [IO.Path]::GetFullPath($OutputPath)
$typeLibKey = 'Registry::HKEY_CLASSES_ROOT\TypeLib\{58FBCF7C-E7A9-467C-80B3-FC65E8FCCA08}\1.0\0\win64'
$source = (Get-ItemProperty -LiteralPath $typeLibKey).'(default)'
if (-not $source) { throw 'Biblioteca de tipos do Firewall do Windows ausente.' }
[TypeLibBuild]::Generate($source, $OutputPath)
