#requires -Version 7
<#
.SYNOPSIS
    Baut nach ausgabe: SendHelp-Setup-<Version>.exe, SendHelp.exe und sendhelp-server-<Version>-linux-x64.tar.gz.
    Benötigt das .NET 10 SDK und Inno Setup 6.
.PARAMETER Version
    Sonst gilt die Version aus dem Projekt des Empfängers. Der Dienst bekommt dieselbe.
.PARAMETER IsccPath
    Pfad zur ISCC.exe, falls Inno Setup nicht am üblichen Ort liegt.
.PARAMETER Zertifikat
    Fingerabdruck des Signaturzertifikats im Speicher des Benutzers. Voreingestellt ist dasselbe wie bei GetHelp.
.PARAMETER Ausgabe
    Zielordner, etwa wenn SendHelp gerade aus dem üblichen läuft. Dann ist die Datei dort gesperrt.
.PARAMETER OhneSignatur
    Für einen Rechner ohne den Signaturschlüssel.
#>
param(
    [string]$Version,
    [string]$IsccPath,
    [string]$Zertifikat = '4E7966E84B52B39CEE5F07A9E4AF5DC159CD6A1B',
    [string]$Ausgabe = (Join-Path $PSScriptRoot 'ausgabe'),
    [switch]$OhneSignatur
)

$ErrorActionPreference = 'Stop'
$projekt = Join-Path $PSScriptRoot 'src\SendHelp.Empfaenger\SendHelp.Empfaenger.csproj'
if (-not $Version) { $Version = ([xml](Get-Content $projekt -Raw)).SelectSingleNode('//Version').InnerText }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Ungültige Version '$Version'. Erwartet wird die Form 1.0.0." }

$iscc = @(
    $IsccPath
    (Get-Command ISCC.exe -ErrorAction Ignore).Source
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    "$env:ProgramFiles\Inno Setup 7\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 fehlt. Bitte installieren oder -IsccPath angeben.' }

if (-not $OhneSignatur) {
    if (-not (Test-Path "Cert:\CurrentUser\My\$Zertifikat")) { throw "Das Signaturzertifikat $Zertifikat fehlt. Ohne Schlüssel: -OhneSignatur." }
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction Ignore |
        Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1 -ExpandProperty FullName
    if (-not $signtool) { throw 'signtool.exe aus dem Windows SDK fehlt.' }
    # Mit Zeitstempel bleibt die Signatur gültig, auch wenn das Zertifikat abgelaufen ist.
    $signieren = 'sign', '/q', '/fd', 'SHA256', '/tr', 'http://timestamp.digicert.com', '/td', 'SHA256', '/d', 'SendHelp', '/sha1', $Zertifikat
}

$ausgabe = (New-Item $Ausgabe -ItemType Directory -Force).FullName
$bau = Join-Path ([IO.Path]::GetTempPath()) "sendhelp-bau-$([guid]::NewGuid().ToString('n'))"
try {
    dotnet publish $projekt -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true -p:DebugType=none "-p:Version=$Version" -o "$bau\empfaenger" --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'Der Empfänger ließ sich nicht bauen.' }
    $daneben = Get-ChildItem "$bau\empfaenger" -File | Where-Object Name -ne 'SendHelp.exe'
    if ($daneben) { throw "Neben SendHelp.exe liegen unerwartete Dateien: $($daneben.Name -join ', ')" }
    $innoSignatur = @()
    if (-not $OhneSignatur) {
        & $signtool @signieren "$bau\empfaenger\SendHelp.exe"
        if ($LASTEXITCODE -ne 0) { throw 'SendHelp.exe ließ sich nicht signieren.' }
        # $q und $f ersetzt Inno Setup durch Anführungszeichen und Dateinamen.
        $innoSignatur = '/DSignieren', "/Ssignatur=`$q$signtool`$q $signieren `$f"
    }
    Copy-Item "$bau\empfaenger\SendHelp.exe" $ausgabe -Force
    & $iscc "/DAppVersion=$Version" "/DExe=$bau\empfaenger\SendHelp.exe" "/DZiel=$ausgabe" @innoSignatur /Qp (Join-Path $PSScriptRoot 'installer\SendHelp.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup ist gescheitert.' }
    $setup = Join-Path $ausgabe "SendHelp-Setup-$Version.exe"
    $signatur = Get-AuthenticodeSignature $setup
    if (-not $OhneSignatur -and ($signatur.SignerCertificate.Thumbprint -ne $Zertifikat -or -not $signatur.TimeStamperCertificate)) {
        throw 'Das Setup trägt nicht die erwartete Signatur mit Zeitstempel.'
    }

    dotnet publish (Join-Path $PSScriptRoot 'src\SendHelp.Server\SendHelp.Server.csproj') -c Release -r linux-x64 --self-contained true `
        "-p:Version=$Version" -o "$bau\programm" --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'Der Dienst ließ sich nicht bauen.' }

    # Windows kennt keine Linux-Rechte. Deshalb stehen sie hier ausdrücklich, sonst wäre nach dem Auspacken nichts ausführbar.
    $name = "sendhelp-server-$Version-linux-x64"
    $paket = Join-Path $ausgabe "$name.tar.gz"
    $ausfuehrbar = 'programm/sendhelp-server', 'programm/createdump', 'betrieb/verwalten', 'betrieb/sendhelp-tresor'
    $dateien = @(
        Get-ChildItem "$bau\programm" -File -Recurse | ForEach-Object { , ($_.FullName, "programm/$([IO.Path]::GetRelativePath("$bau\programm", $_.FullName).Replace('\', '/'))") }
        Get-ChildItem (Join-Path $PSScriptRoot 'betrieb') -File | ForEach-Object { , ($_.FullName, "betrieb/$($_.Name)") }
        , ((Join-Path $PSScriptRoot 'LICENSE'), 'LICENSE')
        , ((Join-Path $PSScriptRoot 'README.md'), 'README.md')
    )
    $strom = [IO.Compression.GZipStream]::new([IO.File]::Create($paket), [IO.Compression.CompressionLevel]::Optimal)
    try {
        $tar = [Formats.Tar.TarWriter]::new($strom)
        foreach ($d in $dateien) {
            $eintrag = [Formats.Tar.PaxTarEntry]::new([Formats.Tar.TarEntryType]::RegularFile, "$name/$($d[1])")
            $eintrag.Mode = [IO.UnixFileMode][Convert]::ToInt32($(if ($d[1] -in $ausfuehrbar) { '755' } else { '644' }), 8)
            $eintrag.ModificationTime = (Get-Item $d[0]).LastWriteTimeUtc
            $inhalt = [IO.File]::OpenRead($d[0])
            try { $eintrag.DataStream = $inhalt; $tar.WriteEntry($eintrag) } finally { $inhalt.Dispose() }
        }
        $tar.Dispose()
    } finally { $strom.Dispose() }
} finally {
    if (Test-Path $bau) { Remove-Item $bau -Recurse -Force }
}
Get-Item $setup, (Join-Path $ausgabe 'SendHelp.exe'), $paket | Select-Object FullName, Length
