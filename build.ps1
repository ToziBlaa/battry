# Compile le widget puis l'installeur avec le compilateur C# livré avec Windows.
# La version vient du fichier VERSION.
param([string]$Version, [string]$Dist)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$build = Join-Path $root 'build'
if (-not $Dist) { $Dist = Join-Path $root 'dist' }
if (-not $Version) { $Version = (Get-Content (Join-Path $root 'VERSION') -TotalCount 1).Trim() }
New-Item -ItemType Directory -Force $build, $Dist, (Join-Path $root 'assets') | Out-Null

# Icône : dessinée une seule fois à partir du même tracé que le widget.
$ico = Join-Path $root 'assets\battry.ico'
if (-not (Test-Path $ico)) {
    Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition (Get-Content -Raw (Join-Path $root 'src\Glyph.cs'))
    Add-Type -AssemblyName System.Drawing
    $sizes = 16, 24, 32, 48, 256
    $images = foreach ($size in $sizes) {
        $bitmap = New-Object System.Drawing.Bitmap $size, $size
        $g = [System.Drawing.Graphics]::FromImage($bitmap)
        $g.SmoothingMode = 'AntiAlias'
        $back = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(32, 32, 32))
        $g.FillEllipse($back, 0, 0, ($size - 1), ($size - 1))
        $w = $size * 0.72
        [BatterieWidget.Glyph]::Gamepad($g, ($size - $w) / 2, ($size - $w * 0.7) / 2, $w, [System.Drawing.Color]::White)
        $stream = New-Object System.IO.MemoryStream
        $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
        $g.Dispose(); $bitmap.Dispose()
        , $stream.ToArray()
    }
    $out = New-Object System.IO.MemoryStream
    $writer = New-Object System.IO.BinaryWriter $out
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $dim = [byte]($sizes[$i] % 256)
        $writer.Write($dim); $writer.Write($dim); $writer.Write([byte]0); $writer.Write([byte]0)
        $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([uint32]$images[$i].Length); $writer.Write([uint32]$offset)
        $offset += $images[$i].Length
    }
    foreach ($image in $images) { $writer.Write([byte[]]$image) }
    [System.IO.File]::WriteAllBytes($ico, $out.ToArray())
}

Set-Content "$build\Version.cs" "[assembly: System.Reflection.AssemblyVersion(`"$Version.0`")]"
$common = '/nologo', '/codepage:65001', '/target:winexe', '/optimize+', "/win32icon:$ico"

& $csc @common "/out:$build\battry.exe" "$root\src\Widget.cs" "$root\src\Devices.cs" "$root\src\Glyph.cs" "$root\src\Updater.cs" "$build\Version.cs"
if ($LASTEXITCODE -ne 0) { throw 'Compilation du widget en échec' }

& $csc @common "/out:$Dist\battry-setup.exe" "/resource:$build\battry.exe,battry.exe" "$root\src\Setup.cs" "$build\Version.cs"
if ($LASTEXITCODE -ne 0) { throw "Compilation de l'installeur en échec" }

Get-Item "$Dist\battry-setup.exe" | ForEach-Object { "OK : $($_.FullName) ($([math]::Round($_.Length / 1KB)) Ko)" }
