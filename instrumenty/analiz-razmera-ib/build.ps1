[Console]::OutputEncoding = [Text.Encoding]::UTF8
$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$v8 = "C:\Program Files\1cv8\8.5.1.1522\bin\1cv8.exe"
if (-not (Test-Path $v8)) {
    $v8 = (Get-ChildItem "C:\Program Files\1cv8\*\bin\1cv8.exe" | Sort-Object FullName -Descending | Select-Object -First 1).FullName
}
if (-not $v8) { throw "Не найден 1cv8.exe" }

$work = Join-Path $env:TEMP "build_analiz_razmera_ib"
Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $work | Out-Null

$tmpIb = Join-Path $work "tmp_ib"
$cfgXml = Join-Path $work "cfg_xml"
$outEpf = Join-Path $root "АнализИОчисткаРазмераИБ.epf"

# 1. Создаём пустую ИБ и ставим совместимость 8.3.10 (чтобы EPF открывался и в 8.3, и в 8.5)
$p = Start-Process -FilePath $v8 -ArgumentList "CREATEINFOBASE", "File=`"$tmpIb`"", "/DisableStartupDialogs", "/DisableStartupMessages", "/Out", "`"$work\create.log`"" -Wait -PassThru
if ($p.ExitCode -ne 0) { Get-Content "$work\create.log"; throw "Ошибка создания ИБ" }

New-Item -ItemType Directory -Force -Path $cfgXml | Out-Null
$p = Start-Process -FilePath $v8 -ArgumentList "DESIGNER", "/F", "`"$tmpIb`"", "/DisableStartupDialogs", "/DisableStartupMessages", "/DumpConfigToFiles", "`"$cfgXml`"", "/Out", "`"$work\cfg_dump.log`"" -Wait -PassThru
if ($p.ExitCode -ne 0) { Get-Content "$work\cfg_dump.log"; throw "Ошибка выгрузки конфигурации" }

$cfgFile = Join-Path $cfgXml "Configuration.xml"
$txt = Get-Content $cfgFile -Raw -Encoding UTF8
$txt = $txt -replace '<CompatibilityMode>.*?</CompatibilityMode>', '<CompatibilityMode>Version8_3_10</CompatibilityMode>'
$txt = $txt -replace '<ConfigurationExtensionCompatibilityMode>.*?</ConfigurationExtensionCompatibilityMode>', '<ConfigurationExtensionCompatibilityMode>Version8_3_10</ConfigurationExtensionCompatibilityMode>'
[IO.File]::WriteAllText($cfgFile, $txt, [Text.UTF8Encoding]::new($true))

$p = Start-Process -FilePath $v8 -ArgumentList "DESIGNER", "/F", "`"$tmpIb`"", "/DisableStartupDialogs", "/DisableStartupMessages", "/LoadConfigFromFiles", "`"$cfgXml`"", "/UpdateDBCfg", "/Out", "`"$work\cfg_load.log`"" -Wait -PassThru
if ($p.ExitCode -ne 0) { Get-Content "$work\cfg_load.log"; throw "Ошибка настройки совместимости 8.3.10" }

# 2. Собираем целевой EPF
$srcXml = Join-Path $root "src\АнализИОчисткаРазмераИБ.xml"
$p = Start-Process -FilePath $v8 -ArgumentList "DESIGNER", "/F", "`"$tmpIb`"", "/DisableStartupDialogs", "/DisableStartupMessages", "/LoadExternalDataProcessorOrReportFromFiles", "`"$srcXml`"", "`"$outEpf`"", "/Out", "`"$work\build.log`"" -Wait -PassThru
if ($p.ExitCode -ne 0) { Get-Content "$work\build.log"; throw "Ошибка сборки EPF" }
"EPF собран: $outEpf ($((Get-Item $outEpf).Length) байт)"

# 3. Проверка версии EPF (опционально, если есть v8unpack.py)
# 4. Проверочная сборка модуля формы в ObjectModule для 100% проверки компиляции
$chkDir = Join-Path $work "chk_xml"
Copy-Item -Recurse (Join-Path $root "src") $chkDir
$formCode = Get-Content (Join-Path $root "src\АнализИОчисткаРазмераИБ\Forms\Форма\Ext\Form\Module.bsl") -Raw -Encoding UTF8
$vars = @"
Перем Элементы, ИнфоОБазе, ПроверятьРегистрыСведений, ПроверятьСправочники, ПроверятьДокументы, ПроверятьРегистрыНакопления, ТолькоНепустые, ТолькоКандидатыНаОчистку, ТаблицаАнализа, Предпросмотр, ЦельВид, ЦельИмя, ЦельОписание, РежимОчистки, ДатаОчисткиДо, КопияСделана, ЛогОчистки, ТаблицаПлановОбмена, РежимДиалогаВопрос, КодВозвратаДиалога;
Процедура ПоказатьПредупреждение(Оповещение = Неопределено, Текст = "") КонецПроцедуры
Процедура ПоказатьВопрос(Оповещение, Текст, Кнопки, Таймаут = 0, КнопкаПоУмолчанию = Неопределено, Заголовок = "") КонецПроцедуры
Процедура Состояние(Текст) КонецПроцедуры
Функция ЗаглушкаОповещения(А = Неопределено, Б = Неопределено, В = Неопределено) Возврат Неопределено; КонецФункции
"@
$testCode = $vars + "`r`n" + ($formCode -replace '(?m)^\s*&На(Клиенте|Сервере|СервереБезКонтекста)\s*$', '')
$testCode = $testCode -replace 'Новый ОписаниеОповещения\(', 'ЗаглушкаОповещения('
$testCode = $testCode -replace '(?m)^Функция ПрочитатьФормат1CD\(Путь1CD, РазмерГБ\)', 'Функция ПрочитатьФормат1CD(Путь1CD, РазмерГБ) Экспорт'
[IO.File]::WriteAllText("$chkDir\АнализИОчисткаРазмераИБ\Ext\ObjectModule.bsl", $testCode, [Text.UTF8Encoding]::new($true))

$chkEpf = Join-Path $work "chk_form.epf"
$p = Start-Process -FilePath $v8 -ArgumentList "DESIGNER", "/F", "`"$tmpIb`"", "/DisableStartupDialogs", "/DisableStartupMessages", "/LoadExternalDataProcessorOrReportFromFiles", "`"$chkDir\АнализИОчисткаРазмераИБ.xml`"", "`"$chkEpf`"", "/Out", "`"$work\chk.log`"" -Wait -PassThru
if ($p.ExitCode -ne 0) { Get-Content "$work\chk.log"; throw "Ошибка сборки проверочного EPF" }

$js = @"
var conn = new ActiveXObject("V85.COMConnector");
var ib = conn.Connect('File="$($tmpIb.Replace('\','\\'))";');
var z = ib.NewObject("ОписаниеЗащитыОтОпасныхДействиях");
"@
# Исправляем имя типа ОписаниеЗащитыОтОпасныхДействий
$js = @"
var conn = new ActiveXObject("V85.COMConnector");
var ib = conn.Connect('File="$($tmpIb.Replace('\','\\'))";');
var z = ib.NewObject("ОписаниеЗащитыОтОпасныхДействий");
z.ПредупреждатьОбОпасныхДействиях = false;

var dd1 = ib.NewObject("ДвоичныеДанные", "$($outEpf.Replace('\','\\'))");
var addr1 = ib.ПоместитьВоВременноеХранилище(dd1);
var name1 = ib.ВнешниеОбработки.Подключить(addr1, "ТестОбъект", false, z);
var obj = ib.ВнешниеОбработки.Создать(name1);
var info = obj.СведенияОВнешнейОбработке();
WScript.Echo("OBJECT_OK:" + info.Вид + "|" + info.Версия + "|Cmds=" + info.Команды.Количество());

var dd2 = ib.NewObject("ДвоичныеДанные", "$($chkEpf.Replace('\','\\'))");
var addr2 = ib.ПоместитьВоВременноеХранилище(dd2);
var name2 = ib.ВнешниеОбработки.Подключить(addr2, "ТестФорма", false, z);
var chk = ib.ВнешниеОбработки.Создать(name2);
var fmt = chk.ПрочитатьФормат1CD("$($tmpIb.Replace('\','\\'))\\1Cv8.1CD", 17.5);
WScript.Echo("FORM_COMPILE_OK:" + fmt);
"@
$jsPath = Join-Path $work "verify.js"
$outPath = Join-Path $work "verify.out"
[IO.File]::WriteAllText($jsPath, $js, [Text.Encoding]::Unicode)
cmd /c "chcp 65001 >nul && cscript //Nologo `"$jsPath`" > `"$outPath`" 2>&1"
$resText = Get-Content $outPath -Raw -Encoding UTF8
$resText
if ($resText -notmatch "OBJECT_OK:" -or $resText -notmatch "FORM_COMPILE_OK:") {
    throw "Проверка компиляции модулей не прошла!"
}

Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
"Сборка и проверка успешно завершены."
