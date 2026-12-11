# Use Windows metadata already installed on Windows 10/11; no SDK is required.
foreach ($jarvisAssembly in @('System.Runtime', 'System.Runtime.InteropServices.WindowsRuntime')) {
    $jarvisReference = Get-ChildItem -LiteralPath (Join-Path $env:WINDIR ('Microsoft.NET\assembly\GAC_MSIL\' + $jarvisAssembly)) -Filter ($jarvisAssembly + '.dll') -Recurse | Select-Object -First 1 -ExpandProperty FullName
    if (-not $jarvisReference) { throw ('No se encontro ' + $jarvisAssembly + '. Activa .NET Framework 4.8.') }
    '/reference:' + $jarvisReference
}
foreach ($jarvisMetadata in @('Windows.Foundation', 'Windows.Globalization', 'Windows.Media', 'Windows.Storage')) {
    '/reference:' + (Join-Path $env:WINDIR ('System32\WinMetadata\' + $jarvisMetadata + '.winmd'))
}
