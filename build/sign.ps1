<#
  Signature Authenticode (SHA-256 + horodatage DigiCert) avec le certificat d'alex.b fourni par les secrets GitHub :
  SIGN_PFX_BASE64 (le .pfx en base64) et, si le .pfx en a un, SIGN_PFX_PASSWORD.
  Sans certificat : rien n'est signé (le script s'arrête sans erreur).
  Développé by alex.b
  Usage : pwsh -File build/sign.ps1 -Path fichier1.exe, fichier2.exe
#>
[CmdletBinding()]
param([Parameter(Mandatory)][string[]]$Path)
$ErrorActionPreference = 'Stop'
if (-not $env:SIGN_PFX_BASE64) { Write-Output 'Pas de certificat : fichiers non signés.'; exit 0 }
$pfx = Join-Path ([IO.Path]::GetTempPath()) ('sign-' + [guid]::NewGuid().ToString('N') + '.pfx')
try {
    [IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String($env:SIGN_PFX_BASE64))
    # mot de passe éventuel converti caractère par caractère (jamais de chaîne en clair passée à ConvertTo-SecureString)
    $sec = New-Object System.Security.SecureString
    foreach ($c in ([string]$env:SIGN_PFX_PASSWORD).ToCharArray()) { $sec.AppendChar($c) }
    $cert = Get-PfxCertificate -FilePath $pfx -Password $sec
    if (-not $cert.HasPrivateKey) { throw 'Le certificat ne contient pas de clé privée.' }
    foreach ($f in $Path) {
        $s = Set-AuthenticodeSignature -FilePath $f -Certificate $cert -TimestampServer 'http://timestamp.digicert.com' -HashAlgorithm SHA256
        # UnknownError : certificat auto-signé non approuvé sur la machine de build, signature tout de même apposée
        if ($s.Status -ne 'Valid' -and $s.Status -ne 'UnknownError') { throw "Signature échouée : $f ($($s.Status))" }
        Write-Output ("Signé : {0} ({1})" -f (Split-Path $f -Leaf), $cert.Thumbprint)
    }
}
finally { if (Test-Path $pfx) { Remove-Item $pfx -Force } }
