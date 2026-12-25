# Сборка «ibsrv Запуск 1С»: значок + exe. Запуск: powershell -File build.ps1
$ErrorActionPreference = 'Stop'
$dir = $PSScriptRoot
Add-Type -AssemblyName System.Drawing
$ico = Join-Path $dir 'DevZapusk.ico'
if (-not (Test-Path $ico)) {
    $bmp = New-Object System.Drawing.Bitmap 256, 256
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $r = 56; $path.AddArc(8,8,$r,$r,180,90); $path.AddArc(192,8,$r,$r,270,90); $path.AddArc(192,192,$r,$r,0,90); $path.AddArc(8,192,$r,$r,90,90); $path.CloseFigure()
    $br = New-Object System.Drawing.Drawing2D.LinearGradientBrush((New-Object System.Drawing.Point 0,0),(New-Object System.Drawing.Point 256,256),[System.Drawing.Color]::FromArgb(167,119,227),[System.Drawing.Color]::FromArgb(110,60,170))
    $g.FillPath($br, $path)
    $f = New-Object System.Drawing.Font('Segoe UI', 92, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $sf = New-Object System.Drawing.StringFormat; $sf.Alignment = 'Center'; $sf.LineAlignment = 'Center'
    $g.DrawString('</>', $f, [System.Drawing.Brushes]::White, (New-Object System.Drawing.RectangleF 0,0,256,256), $sf)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream; $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $png = $ms.ToArray()
    $out = New-Object System.IO.MemoryStream; $w = New-Object System.IO.BinaryWriter $out
    $w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]1)
    $w.Write([byte]0); $w.Write([byte]0); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$png.Length); $w.Write([UInt32]22); $w.Write($png); $w.Flush()
    [IO.File]::WriteAllBytes($ico, $out.ToArray())
}
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

# --- Инструменты обслуживания базы: собрать и упаковать в zip-ресурсы exe ---
Add-Type -AssemblyName System.IO.Compression.FileSystem
$inst = Join-Path $dir 'instrumenty'
$ztmp = Join-Path $env:TEMP ('ztools_' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $ztmp | Out-Null
# Конвертер «1С Мастер БД» + обработка очистки (MIT)
$kv = Join-Path $ztmp 'konverter'; New-Item -ItemType Directory -Force $kv | Out-Null
& $csc /nologo /codepage:65001 /utf8output /target:winexe /optimize+ /platform:anycpu "/out:$kv\1CD-Converter.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Data.dll "$inst\konverter-1cd\src\Program.cs"
if ($LASTEXITCODE -ne 0) { throw 'Инструмент: конвертер не собрался' }
Copy-Item "$inst\analiz-razmera-ib\АнализИОчисткаРазмераИБ.epf" $kv -Force
# Смена пароля (GPL-3.0, без подбора)
$pv = Join-Path $ztmp 'parol'; New-Item -ItemType Directory -Force $pv | Out-Null
$ps = Join-Path $inst 'smena-parolya\src'
& $csc /nologo /target:winexe "/out:$pv\smena-parolya-1c.exe" "$ps\Program.cs" "$ps\PgApi.cs" /r:System.dll /r:System.Core.dll /r:System.Data.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll "/r:$ps\libs\Npgsql.dll" "/r:$ps\libs\System.Threading.Tasks.Extensions.dll"
if ($LASTEXITCODE -ne 0) { throw 'Инструмент: смена пароля не собралась' }
Copy-Item "$ps\libs\Npgsql.dll","$ps\libs\System.Threading.Tasks.Extensions.dll","$ps\libs\System.Runtime.CompilerServices.Unsafe.dll" $pv -Force
Copy-Item "$ps\libs\PasswordChanger1C-big.exe.config" "$pv\smena-parolya-1c.exe.config" -Force
$zk = Join-Path $ztmp 'konverter.zip'; $zp = Join-Path $ztmp 'parol.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($kv, $zk)
[IO.Compression.ZipFile]::CreateFromDirectory($pv, $zp)
"Инструменты упакованы: konverter.zip $((Get-Item $zk).Length) б, parol.zip $((Get-Item $zp).Length) б"
# Служебные пары входа логин<TAB>пароль в exe НЕ вшиваются (наш Администратор1 - с правами админа, в открытый доступ нельзя).
# Программа читает их из внешнего файла ii-vhod-parol.txt рядом с exe или в %LOCALAPPDATA%\DevZapusk1C - его кладут только на наши и клиентские машины.

& $csc /nologo /target:winexe /codepage:65001 /optimize+ "/win32icon:$ico" "/resource:$zk,konverter.zip" "/resource:$zp,parol.zip" "/resource:$(Join-Path $dir 'komponent.png'),komponent.png" "/resource:$(Join-Path $dir 'skachat.png'),skachat.png" "/resource:$(Join-Path $dir 'dalee.png'),dalee.png" "/resource:$(Join-Path $dir 'izmenit.png'),izmenit.png" "/resource:$(Join-Path $dir 'maskot.png'),maskot.png" "/resource:$(Join-Path $dir 'brend.txt'),brend.txt" "/resource:$(Join-Path $dir 'katalog\katalog.json'),katalog.json" "/resource:$(Join-Path $dir 'katalog\rezhimy.json'),rezhimy.json" "/resource:$(Join-Path $dir 'agenty.md'),agenty.md" "/out:$(Join-Path $dir 'DevZapusk.exe')" `
    /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:Microsoft.CSharp.dll /reference:System.Core.dll /reference:System.Security.dll (Join-Path $dir 'DevZapusk.cs') /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll (Join-Path $dir 'IiBaza.cs') (Join-Path $dir 'Ii.cs') (Join-Path $dir 'IiOkno.cs') (Join-Path $dir 'Kopiya.cs') (Join-Path $dir 'Routery.cs') (Join-Path $dir 'Dirizher.cs') (Join-Path $dir 'Navyki.cs')
if ($LASTEXITCODE -ne 0) { throw "Сборка не прошла" }
"Собрано: $(Join-Path $dir 'DevZapusk.exe')"
