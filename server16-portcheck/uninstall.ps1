# Полный откат службы PortCheck на сервере 16.
$ErrorActionPreference = 'SilentlyContinue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$Svc = 'PortCheck'; $Bin = 'C:\inetpub\portcheck'
Stop-Service $Svc -Force
& sc.exe delete $Svc | Out-Null
foreach ($u in 'http://16.oblako.tech:80/pc/', 'https://16.oblako.tech:443/pc/') { & netsh http delete urlacl url=$u | Out-Null }
Remove-Item $Bin -Recurse -Force
Remove-Item 'C:\ProgramData\PortCheck' -Recurse -Force
Write-Host 'PortCheck удалён'
