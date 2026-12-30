<#
Skin Studio - ordenar pinceles / sort brushes

Arrastra archivos comprimidos (.zip, .rar, .7z) o carpetas sobre SortBrushes.bat. Abre cada uno (también los
comprimidos que hay dentro de otros), se queda solo con los pinceles (.abr, .brushset, .brush, .sut e imágenes) y los
deja en la carpeta "Brushes" junto a este script, en una subcarpeta por paquete. Luego, en Skin Studio:
pincel > punta Imagen > Pinceles... > Importar una carpeta > elige esa carpeta "Brushes": cada subcarpeta es un paquete.
Los RAR y 7z necesitan 7-Zip (https://www.7-zip.org) o el tar.exe de Windows 10/11.

Drag archives (.zip, .rar, .7z) or folders onto SortBrushes.bat. Each one is opened (archives inside archives too), only
the brushes are kept (.abr, .brushset, .brush, .sut and pictures), one subfolder per pack in the "Brushes" folder next to
this script. Then in Skin Studio: brush > Picture tip > Brushes... > Import a folder > pick that "Brushes" folder.
RAR and 7z need 7-Zip (https://www.7-zip.org) or Windows 10/11's tar.exe.

Options: -Output <folder> (where the packs go).
Skin Studio itself also imports .zip, .rar and .7z directly; this tool is for keeping your brush collection tidy.
#>
param(
    [string]$Output = '',
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$Paths
)

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $Output) { $Output = Join-Path $here 'Brushes' }

$brushExt = @('.abr', '.brushset', '.brush', '.sut')
$pictureExt = @('.png', '.jpg', '.jpeg', '.bmp', '.tga', '.webp', '.tif', '.tiff')
$archiveExt = @('.zip', '.rar', '.7z')

function Say([string]$es, [string]$en) { Write-Host "$es  /  $en" }

# ---- 7-Zip, or Windows' tar.exe (which also reads RAR and 7z)
$sevenZip = $null
foreach ($name in @('7z', '7zz', '7za')) {
    $cmd = Get-Command $name -ErrorAction SilentlyContinue
    if ($cmd) { $sevenZip = $cmd.Source; break }
}
if (-not $sevenZip) {
    foreach ($p in @("$env:ProgramFiles\7-Zip\7z.exe", "${env:ProgramFiles(x86)}\7-Zip\7z.exe")) {
        if ($p -and (Test-Path -LiteralPath $p)) { $sevenZip = $p; break }
    }
}
$tar = $null
if (-not $sevenZip -and $env:SystemRoot) {
    $t = Join-Path $env:SystemRoot 'System32\tar.exe'
    if (Test-Path -LiteralPath $t) { $tar = $t }
}
Add-Type -AssemblyName System.IO.Compression.FileSystem

# ---- names

function Clean-Name([string]$name) {
    # An upload prefix (8 hex digits and a dash), underscores as spaces, no characters a folder can't have.
    if ($name -match '^[0-9a-fA-F]{8}-(.+)$') { $name = $Matches[1] }
    $name = $name.Replace('_', ' ').Trim()
    foreach ($c in [IO.Path]::GetInvalidFileNameChars()) { $name = $name.Replace([string]$c, '') }
    # ".." would be the folder above.
    $name = $name.Trim('.', ' ')
    if (-not $name) { $name = 'Brushes' }
    return $name
}

function Is-Archive([string]$file) {
    $ext = [IO.Path]::GetExtension($file).ToLowerInvariant()
    if ($archiveExt -contains $ext) { return $true }
    if ($ext -ne '') { return $false }
    # No extension: told by its first bytes (zip, RAR, 7z).
    $fs = [IO.File]::OpenRead($file)
    try {
        $b = New-Object byte[] 4
        $n = $fs.Read($b, 0, 4)
    } finally { $fs.Dispose() }
    if ($n -lt 4) { return $false }
    return ($b[0] -eq 0x50 -and $b[1] -eq 0x4B -and $b[2] -eq 3 -and $b[3] -eq 4) -or
           ($b[0] -eq 0x52 -and $b[1] -eq 0x61 -and $b[2] -eq 0x72 -and $b[3] -eq 0x21) -or
           ($b[0] -eq 0x37 -and $b[1] -eq 0x7A -and $b[2] -eq 0xBC -and $b[3] -eq 0xAF)
}

function Is-Preview([string]$file) {
    $n = [IO.Path]::GetFileNameWithoutExtension($file).ToLowerInvariant()
    foreach ($w in @('thumbnail', 'preview', 'cover', 'readme', 'example', 'sample')) { if ($n.Contains($w)) { return $true } }
    return $false
}

function Is-Junk([string]$path) {
    return $path.Contains('__MACOSX') -or [IO.Path]::GetFileName($path).StartsWith('._')
}

# ---- extracting

function Expand-To([string]$archive, [string]$dest) {
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    if ($sevenZip) {
        & $sevenZip x -y -bso0 -bsp0 "-o$dest" -- $archive | Out-Null
        if ($LASTEXITCODE -gt 1) { throw "7-Zip: error $LASTEXITCODE" }
        return
    }
    $ext = [IO.Path]::GetExtension($archive).ToLowerInvariant()
    $isZip = $ext -eq '.zip' -or ($ext -eq '' -and [IO.File]::ReadAllBytes($archive)[0] -eq 0x50)
    if ($isZip) {
        [IO.Compression.ZipFile]::ExtractToDirectory($archive, $dest)
        return
    }
    if ($tar) {
        & $tar -xf $archive -C $dest 2>$null
        if ($LASTEXITCODE -ne 0) { throw 'tar.exe could not open it: install 7-Zip (https://www.7-zip.org)' }
        return
    }
    throw 'RAR/7z: install 7-Zip (https://www.7-zip.org)'
}

# ---- copying

$script:added = 0
$script:same = 0
$script:report = New-Object System.Collections.Generic.List[string]
$script:packs = @{}

function Put([string]$file, [string]$pack, [string]$newName = '') {
    $dir = Join-Path $Output $pack
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $name = if ($newName) { $newName } else { [IO.Path]::GetFileName($file) }
    $target = Join-Path $dir $name
    $i = 2
    while (Test-Path -LiteralPath $target) {
        # The same file already there: nothing to do.
        if ((Get-Item -LiteralPath $target).Length -eq (Get-Item -LiteralPath $file).Length -and
            (Get-FileHash -LiteralPath $target).Hash -eq (Get-FileHash -LiteralPath $file).Hash) {
            $script:same++
            return
        }
        $target = Join-Path $dir ("{0} ({1}){2}" -f [IO.Path]::GetFileNameWithoutExtension($name), $i, [IO.Path]::GetExtension($name))
        $i++
    }
    Copy-Item -LiteralPath $file -Destination $target
    $script:added++
    if (-not $script:packs.ContainsKey($pack)) { $script:packs[$pack] = 0 }
    $script:packs[$pack]++
}

# The brushes in an archive go to its pack; archives inside it are opened into the same pack.
function From-Archive([string]$archive, [string]$pack, [int]$depth) {
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ('skinstudio-' + [guid]::NewGuid().ToString('N'))
    try {
        Expand-To $archive $tmp
        $files = @(Get-ChildItem -LiteralPath $tmp -Recurse -File | Where-Object { -not (Is-Junk $_.FullName) })
        # A zip of Procreate brushes (a .brushset saved as .zip): kept whole, as a .brushset.
        if ($files | Where-Object { $_.Name -eq 'Brush.archive' }) {
            Put $archive $pack ((Clean-Name ([IO.Path]::GetFileNameWithoutExtension($archive))) + '.brushset')
            return
        }
        $hasBrushes = [bool]($files | Where-Object { $brushExt -contains $_.Extension.ToLowerInvariant() -or (Is-Archive $_.FullName) })
        foreach ($f in $files) {
            $ext = $f.Extension.ToLowerInvariant()
            if ($brushExt -contains $ext) { Put $f.FullName $pack }
            elseif ($pictureExt -contains $ext) {
                if (-not ($hasBrushes -and (Is-Preview $f.FullName))) { Put $f.FullName $pack }
            }
            elseif ((Is-Archive $f.FullName) -and $depth -lt 4) { From-Archive $f.FullName $pack ($depth + 1) }
        }
    }
    catch {
        $script:report.Add(("{0}: {1}" -f [IO.Path]::GetFileName($archive), $_.Exception.Message))
    }
    finally {
        if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
    }
}

function From-Path([string]$path) {
    if (Test-Path -LiteralPath $path -PathType Container) {
        # A folder: each archive in it is a pack; loose brushes belong to the folder they are in.
        foreach ($f in Get-ChildItem -LiteralPath $path -Recurse -File) {
            if (Is-Junk $f.FullName) { continue }
            $ext = $f.Extension.ToLowerInvariant()
            if (Is-Archive $f.FullName) { Say "Abriendo $($f.Name)" "Opening $($f.Name)"; From-Archive $f.FullName (Clean-Name $f.BaseName) 0 }
            # A Photoshop or Procreate set is a pack of its own; single brushes and pictures go with their folder.
            elseif ($ext -eq '.abr' -or $ext -eq '.brushset') { Put $f.FullName (Clean-Name $f.BaseName) }
            elseif ($brushExt -contains $ext -or $pictureExt -contains $ext) { Put $f.FullName (Clean-Name $f.Directory.Name) }
        }
        return
    }
    if (-not (Test-Path -LiteralPath $path)) { $script:report.Add("${path}: not found"); return }
    $item = Get-Item -LiteralPath $path
    $ext = $item.Extension.ToLowerInvariant()
    if (Is-Archive $item.FullName) { Say "Abriendo $($item.Name)" "Opening $($item.Name)"; From-Archive $item.FullName (Clean-Name $item.BaseName) 0 }
    elseif ($brushExt -contains $ext -or $pictureExt -contains $ext) { Put $item.FullName (Clean-Name $item.BaseName) }
    else { $script:report.Add("$($item.Name): not a brush or an archive") }
}

# ---- run

if (-not $Paths -or $Paths.Count -eq 0) {
    Say 'Arrastra comprimidos (.zip, .rar, .7z) o carpetas de pinceles sobre SortBrushes.bat.' 'Drag brush archives (.zip, .rar, .7z) or folders onto SortBrushes.bat.'
    exit 1
}
if (-not $sevenZip -and -not $tar) {
    Say 'Aviso: sin 7-Zip solo se abren los .zip (instala 7-Zip para RAR y 7z).' 'Note: without 7-Zip only .zip files open (install 7-Zip for RAR and 7z).'
}
New-Item -ItemType Directory -Force -Path $Output | Out-Null
foreach ($p in $Paths) { From-Path $p }

Write-Host ''
foreach ($k in ($script:packs.Keys | Sort-Object)) { Write-Host ("  {0,-50} {1}" -f $k, $script:packs[$k]) }
Write-Host ''
Say "$($script:added) archivos de pinceles en $Output ($($script:same) ya estaban)." "$($script:added) brush files in $Output ($($script:same) were already there)."
if ($script:report.Count -gt 0) {
    Say 'No se pudo:' 'Could not:'
    foreach ($r in $script:report) { Write-Host "  $r" }
}
Say 'En Skin Studio: Pinceles... > Importar una carpeta > esta carpeta.' 'In Skin Studio: Brushes... > Import a folder > this folder.'
if ($env:OS -eq 'Windows_NT' -and $script:added -gt 0) { Invoke-Item -LiteralPath $Output }
