# Builds LastDictation.exe with the compiler that is part of Windows. Nothing is downloaded.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = Join-Path $root 'LastDictation.exe'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('last-dictation-' + [guid]::NewGuid())
New-Item -ItemType Directory $tmp | Out-Null
try {
    # C# description of Windows' accessibility interface, generated from Windows itself.
    Add-Type @'
using System; using System.IO; using System.Reflection; using System.Reflection.Emit; using System.Runtime.InteropServices;
public class LastDictationInterop : ITypeLibImporterNotifySink {
    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void LoadTypeLibEx(string file, int kind, [MarshalAs(UnmanagedType.Interface)] out object lib);
    public void ReportEvent(ImporterEventKind kind, int code, string msg) { }
    public Assembly ResolveRef(object lib) { return null; }
    public static void Make(string folder) {
        Environment.CurrentDirectory = folder;
        object lib;
        LoadTypeLibEx(Path.Combine(Environment.SystemDirectory, "UIAutomationCore.dll"), 2, out lib);
        AssemblyBuilder a = new TypeLibConverter().ConvertTypeLibToAssembly(lib, "UIA.dll", 0, new LastDictationInterop(), null, null, "UIA", null);
        a.Save("UIA.dll");
    }
}
'@
    [LastDictationInterop]::Make($tmp)
    $csc = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $common = @('/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/warn:4', "/link:$tmp\UIA.dll",
        '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', "/win32manifest:$root\src\app.manifest", "$root\src\*.cs")
    # Pass 1 draws the icon, pass 2 puts it in the exe.
    & $csc "/out:$tmp\first.exe" $common
    if ($LASTEXITCODE) { throw 'Build failed' }
    Start-Process "$tmp\first.exe" -ArgumentList '--make-icon', "`"$tmp\app.ico`"" -Wait
    & $csc "/out:$out" "/win32icon:$tmp\app.ico" $common
    if ($LASTEXITCODE) { throw 'Build failed. If the button is running, choose Quit in its right-click menu first.' }
    "Built $out"
} finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
