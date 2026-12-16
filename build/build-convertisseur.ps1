<#
  Convertisseur : téléchargement des moteurs (versions et empreintes SHA-256 épinglées), compilation (Roslyn),
  test réel sous Windows, installateur NSIS et zip portable.
  Développé by alex.b
  Usage : pwsh -File build/build-convertisseur.ps1 -IaEngine <upscayl-bin.exe> [-Tests]   -> exe + moteurs, test
          pwsh -File build/build-convertisseur.ps1 -Package                              -> Setup + zip portable dans out/
  La release signe Convertisseur.exe et upscayl-bin.exe entre ces deux appels, puis le Setup.
#>
[CmdletBinding()]
param(
    [string]$IaEngine,
    [switch]$Tests,
    [switch]$Package,
    [string]$Out = (Join-Path (Split-Path $PSScriptRoot -Parent) 'out')
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path $PSScriptRoot -Parent
$app = Join-Path $root 'suite\Convertisseur'
$eng = Join-Path $app 'engines'
$cache = Join-Path $root 'obj-convertisseur'
New-Item -ItemType Directory -Force -Path $Out, $cache, (Join-Path $eng 'ia\models'), (Join-Path $app 'build') | Out-Null
$version = ([regex]::Match((Get-Content -Raw -Encoding UTF8 (Join-Path $app 'installer\Convertisseur.nsi')), '!define VERSION\s+"([^"]+)"')).Groups[1].Value
if (-not $version) { throw 'Version introuvable dans Convertisseur.nsi' }

# ------------------------------------------------------------------ moteurs tiers (empreintes vérifiées : aucun binaire modifié accepté)
$pins = @(
    @{ Name = 'imageio_ffmpeg-0.8.2-py3-none-win_amd64.whl'; Sha = 'c5d528e1daa9c17c71d7a600c31e1a0983ca739a20dd014159b2b7431b0b1ea7'; PyPI = 'imageio-ffmpeg/0.8.2' },
    @{ Name = 'realesrgan_ncnn_py-2.0.0-cp312-none-win_amd64.whl'; Sha = 'd8500f321271cfab07785f8a4ed8538337357d3d1332fd5cd8bfb4fdc0a9ae5a'; PyPI = 'realesrgan-ncnn-py/2.0.0' },
    @{ Name = 'magick.net-q8-x64.15.1.2.nupkg'; Sha = '94a8d738ffe52971ba7cdcd972fbc6837febd3cf99e81cf56b15fc60e5616673'; Url = 'https://api.nuget.org/v3-flatcontainer/magick.net-q8-x64/15.1.2/magick.net-q8-x64.15.1.2.nupkg' },
    @{ Name = 'magick.net.core.15.1.2.nupkg'; Sha = 'f2d1086dfd8a58088ce33bc1efc2c94878e4ecccf4972228c133fd46f5c1dd6b'; Url = 'https://api.nuget.org/v3-flatcontainer/magick.net.core/15.1.2/magick.net.core.15.1.2.nupkg' },
    @{ Name = 'bblanchon.pdfium.win32.161.0.8206.nupkg'; Sha = '8d933401192a82ea7d26400f0db38d8c18e73022112c5f11bd22aa3d67c0131c'; Url = 'https://api.nuget.org/v3-flatcontainer/bblanchon.pdfium.win32/161.0.8206/bblanchon.pdfium.win32.161.0.8206.nupkg' }
)

Add-Type -AssemblyName System.IO.Compression.FileSystem
function Get-Pinned($p) {
    $file = Join-Path $cache $p.Name
    if (-not (Test-Path $file) -or (Get-FileHash $file -Algorithm SHA256).Hash -ne $p.Sha.ToUpperInvariant()) {
        $url = $p.Url
        if ($p.PyPI) {
            $meta = Invoke-RestMethod "https://pypi.org/pypi/$($p.PyPI)/json"
            $url = ($meta.urls | Where-Object filename -EQ $p.Name).url
            if (-not $url) { throw "Paquet PyPI introuvable : $($p.Name)" }
        }
        Invoke-WebRequest -Uri $url -OutFile $file -UseBasicParsing
    }
    $h = (Get-FileHash $file -Algorithm SHA256).Hash
    if ($h -ne $p.Sha.ToUpperInvariant()) { Remove-Item $file -Force; throw "Empreinte SHA-256 inattendue pour $($p.Name) : $h" }
    $dir = Join-Path $cache ($p.Name + '.x')
    if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
    [IO.Compression.ZipFile]::ExtractToDirectory($file, $dir)
    $dir
}

if (-not $Package) {
    $x = @{}
    foreach ($p in $pins) { $x[$p.Name] = Get-Pinned $p; Write-Host "OK  $($p.Name)" }
    Copy-Item (Get-ChildItem (Join-Path $x[$pins[0].Name] 'imageio_ffmpeg\binaries') -Filter 'ffmpeg-win-x86_64-*.exe' | Select-Object -First 1).FullName (Join-Path $eng 'ffmpeg.exe') -Force
    Copy-Item (Join-Path $x[$pins[1].Name] 'realesrgan_ncnn_py\models\realesrgan-x4plus.param'), (Join-Path $x[$pins[1].Name] 'realesrgan_ncnn_py\models\realesrgan-x4plus.bin') (Join-Path $eng 'ia\models') -Force
    Copy-Item (Join-Path $x[$pins[2].Name] 'lib\netstandard20\Magick.NET-Q8-x64.dll'), (Join-Path $x[$pins[2].Name] 'runtimes\win-x64\native\Magick.Native-Q8-x64.dll') $eng -Force
    Copy-Item (Join-Path $x[$pins[3].Name] 'lib\netstandard20\Magick.NET.Core.dll') $eng -Force
    Copy-Item (Join-Path $x[$pins[4].Name] 'runtimes\win-x64\native\pdfium.dll') $eng -Force
    if (-not $IaEngine -or -not (Test-Path $IaEngine)) { throw 'Moteur IA introuvable : passer -IaEngine <upscayl-bin.exe> (compilé par suite/Convertisseur/build-ia-engine.sh)' }
    Copy-Item $IaEngine (Join-Path $eng 'ia\upscayl-bin.exe') -Force

    # -------------------------------------------------------------- compilation (Roslyn, .NET Framework 4.8, x64 : moteurs 64 bits)
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $csc = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\Roslyn\csc.exe' | Select-Object -First 1
    if (-not $csc) { throw 'csc.exe (Roslyn) introuvable.' }
    $fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    # Magick.NET cible .NET Standard 2.0 : façade netstandard.dll (incluse dans .NET Framework 4.7.1 et plus)
    $ns = @(
        (Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\Facades\netstandard.dll'),
        (Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2\Facades\netstandard.dll'),
        (Join-Path $fw 'netstandard.dll')
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $ns) { $ns = Get-ChildItem (Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL\netstandard') -Recurse -Filter netstandard.dll | Select-Object -First 1 -ExpandProperty FullName }
    if (-not $ns) { throw 'netstandard.dll introuvable.' }
    $refs = @('mscorlib', 'System', 'System.Core', 'System.Drawing', 'System.Windows.Forms' | ForEach-Object { "/r:$(Join-Path $fw "$_.dll")" }) +
            @("/r:$ns", "/r:$(Join-Path $eng 'Magick.NET-Q8-x64.dll')", "/r:$(Join-Path $eng 'Magick.NET.Core.dll')")
    $common = Join-Path $root 'suite\common\Cyber.cs'
    $src = (Get-ChildItem (Join-Path $app 'src') -Filter *.cs).FullName
    $base = @('/nologo', '/noconfig', '/nostdlib+', '/platform:x64', '/optimize+', '/langversion:7.3', '/codepage:65001', '/nowarn:649,414,169,219', "/win32icon:$(Join-Path $app 'build\app.ico')")
    & $csc @base '/target:winexe' "/out:$(Join-Path $app 'build\Convertisseur.exe')" @refs $common @src
    if ($LASTEXITCODE -ne 0) { throw 'Échec de compilation : Convertisseur' }
    Write-Host "OK  Convertisseur.exe $version"

    if ($Tests) {
        # banc placé à côté de engines\ (même disposition que l'installation)
        $smoke = Join-Path $app 'ConvSmoke.exe'
        & $csc @base '/target:exe' '/main:Convertisseur.Smoke' "/out:$smoke" @refs $common @src (Join-Path $app 'tests\ConvSmoke.cs')
        if ($LASTEXITCODE -ne 0) { throw 'Échec de compilation : ConvSmoke' }
        & $smoke | Tee-Object -FilePath (Join-Path $Out 'convertisseur-smoke.txt')
        if ($LASTEXITCODE -ne 0) { throw 'Test réel du Convertisseur KO (voir convertisseur-smoke.txt)' }
    }
}
else {
    # -------------------------------------------------------------- installateur NSIS + zip portable (exe déjà signés par la release)
    $nsis = (Get-Command makensis -ErrorAction SilentlyContinue).Source
    if (-not $nsis) { $nsis = @("${env:ProgramFiles(x86)}\NSIS\makensis.exe", "$env:ProgramFiles\NSIS\makensis.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1 }
    if (-not $nsis) { choco install nsis -y --no-progress | Out-Null; $nsis = "${env:ProgramFiles(x86)}\NSIS\makensis.exe" }
    New-Item -ItemType Directory -Force -Path (Join-Path $app 'dist') | Out-Null
    Push-Location (Join-Path $app 'installer')
    try { & $nsis /INPUTCHARSET UTF8 /V2 Convertisseur.nsi; if ($LASTEXITCODE -ne 0) { throw 'Échec makensis' } } finally { Pop-Location }
    Copy-Item (Join-Path $app "dist\Convertisseur-Setup-$version.exe") $Out -Force

    $stage = Join-Path $cache 'portable\Convertisseur'
    if (Test-Path (Split-Path $stage)) { Remove-Item (Split-Path $stage) -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    Copy-Item (Join-Path $app 'build\Convertisseur.exe') $stage
    Copy-Item $eng $stage -Recurse
    (Get-Content -Raw -Encoding UTF8 (Join-Path $app 'LISEZMOI.txt')).Replace('{VERSION}', $version) | Set-Content (Join-Path $stage 'LISEZMOI.txt') -Encoding utf8
    $zip = Join-Path $Out "Convertisseur-portable-$version.zip"
    if (Test-Path $zip) { Remove-Item $zip -Force }
    [IO.Compression.ZipFile]::CreateFromDirectory((Split-Path $stage), $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
    Write-Host "OK  Convertisseur-Setup-$version.exe + Convertisseur-portable-$version.zip"
}
