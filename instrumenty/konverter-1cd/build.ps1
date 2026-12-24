[Console]::OutputEncoding = [Text.Encoding]::UTF8
$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    $csc = (Get-ChildItem "C:\Windows\Microsoft.NET\Framework*\v4.0*\csc.exe" | Select-Object -First 1).FullName
}
if (-not $csc) { throw "Не найден компилятор csc.exe (.NET Framework 4)" }

$src = Join-Path $root "src\Program.cs"
$outExe = Join-Path $root "1CD-Converter.exe"

# Гарантируем UTF-8 с BOM и /codepage:65001, чтобы русские строки в EXE никогда не превращались в кракозябры
$srcText = [IO.File]::ReadAllText($src, [Text.Encoding]::UTF8)
[IO.File]::WriteAllText($src, $srcText, [Text.UTF8Encoding]::new($true))

& $csc /nologo /codepage:65001 /utf8output /target:winexe /optimize+ /platform:anycpu "/out:$outExe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Data.dll "$src"
if ($LASTEXITCODE -ne 0) { throw "Ошибка компиляции csc.exe" }
"EXE собран: $outExe ($((Get-Item $outExe).Length) байт)"

# Копируем EPF-обработку рядом с EXE, чтобы комплект работал на любом ПК
$epfSrc = "$(Join-Path (Split-Path -Parent $root) "1c-analiz-razmera-ib\АнализИОчисткаРазмераИБ.epf")"
if (Test-Path $epfSrc) {
    Copy-Item -LiteralPath $epfSrc -Destination (Join-Path $root "АнализИОчисткаРазмераИБ.epf") -Force
    "Обработка скопирована рядом с EXE."
}

# Самотест на временной копии 1Cv8.1CD
$testDir = Join-Path $env:TEMP "test_1cd_conv"
Remove-Item -Recurse -Force $testDir -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $testDir | Out-Null

$sample1cd = ""
if (-not $sample1cd -or -not (Test-Path $sample1cd)) {
    $v8 = (Get-ChildItem "C:\Program Files\1cv8\*\bin\1cv8.exe" | Sort-Object FullName -Descending | Select-Object -First 1).FullName
    if (-not $v8) { throw "Не найден образец 1CD и 1cv8.exe для теста" }
    $p = Start-Process -FilePath $v8 -ArgumentList "CREATEINFOBASE", "File=`"$testDir`"", "/DisableStartupDialogs", "/DisableStartupMessages" -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "Не удалось создать тестовую ИБ" }
} else {
    Copy-Item -LiteralPath $sample1cd -Destination (Join-Path $testDir "1Cv8.1CD") -Force
}

$test1cd = Join-Path $testDir "1Cv8.1CD"
$logFile = Join-Path $testDir "selftest.log"
$proc = Start-Process -FilePath $outExe -ArgumentList "--selftest", "`"$test1cd`"", "`"$logFile`"" -Wait -PassThru
$logText = Get-Content $logFile -Raw -Encoding UTF8
$logText

if ($proc.ExitCode -ne 0 -or $logText -notmatch "SELFTEST_OK") {
    throw "Самотест EXE не прошёл (код $($proc.ExitCode))"
}

# Самотест read-only на реальной базе 2.1 ГБ (расшифровка имён 1С из DBNames + CONFIG)
$real1cd = ""
if ($real1cd -and (Test-Path $real1cd)) {
    $roLog = Join-Path $testDir "selftest_ro.log"
    $pRo = Start-Process -FilePath $outExe -ArgumentList "--selftest-readonly", "`"$real1cd`"", "`"$roLog`"" -Wait -PassThru
    $roText = Get-Content $roLog -Raw -Encoding UTF8
    "=== Тест расшифровки на $real1cd ==="
    $roText
    if ($pRo.ExitCode -ne 0 -or $roText -notmatch "READONLY_OK:") {
        throw "Тест расшифровки на реальной базе не прошёл!"
    }
}

Remove-Item -Recurse -Force $testDir -ErrorAction SilentlyContinue
"Сборка и самотест успешно завершены."
