# Служба PortCheck на сервере 16: проверка «виден ли порт из интернета» для окна публикации.
#   install.ps1            собрать, (пере)поставить службу, urlacl только на /pc/
#   install.ps1 -Rollback  вернуть прошлую версию exe (.bak)
# Откат целиком: uninstall.ps1
# Порт наружу НЕ открываем: 80 и 443 на 16 уже слушаются, берём только префикс /pc/ через http.sys.
param([string]$From = 'C:\Windows\Temp\portcheck', [switch]$Rollback)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$Bin  = 'C:\inetpub\portcheck'
$Svc  = 'PortCheck'
$Acct = "NT SERVICE\$Svc"
$Urls = 'http://16.oblako.tech:80/pc/', 'https://16.oblako.tech:443/pc/'

if ($Rollback) {
    Stop-Service $Svc -Force
    Copy-Item "$Bin\PortCheck.exe.bak" "$Bin\PortCheck.exe" -Force
    Start-Service $Svc; Get-Service $Svc | Format-Table -AutoSize Name, Status; exit 0
}

& 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe' /nologo /target:exe "/out:$From\PortCheck.exe" /r:System.ServiceProcess.dll "$From\PortCheck.cs"
if ($LASTEXITCODE -ne 0) { throw "сборка не прошла, код $LASTEXITCODE" }

New-Item -ItemType Directory -Force $Bin | Out-Null
$svcObj = Get-Service $Svc -ErrorAction SilentlyContinue
if ($svcObj) { Stop-Service $Svc -Force; if (Test-Path "$Bin\PortCheck.exe") { Copy-Item "$Bin\PortCheck.exe" "$Bin\PortCheck.exe.bak" -Force } }
Copy-Item "$From\PortCheck.exe", "$From\PortCheck.cs" $Bin -Force
if (-not $svcObj) {
    New-Service -Name $Svc -BinaryPathName "`"$Bin\PortCheck.exe`"" -DisplayName 'Проверка портов из интернета (ИИ-Агент)' -Description 'Отвечает окну публикации: виден ли порт базы 1С из интернета. 16.oblako.tech/pc/' -StartupType Automatic | Out-Null
    & sc.exe config $Svc obj= $Acct | Out-Null
    & sc.exe failure $Svc reset= 86400 actions= restart/60000/restart/60000/restart/600000 | Out-Null
}
foreach ($u in $Urls) {
    $have = (& netsh http show urlacl url=$u) -join ' '
    if ($have -notmatch [regex]::Escape($u)) { & netsh http add urlacl url=$u user=$Acct | Out-Null }
}
Start-Service $Svc
Start-Sleep 2
Get-Service $Svc | Format-Table -AutoSize Name, Status, StartType
if (Test-Path 'C:\ProgramData\PortCheck\log.txt') { Get-Content 'C:\ProgramData\PortCheck\log.txt' -Tail 1 -Encoding UTF8 }
