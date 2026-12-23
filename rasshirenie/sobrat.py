# -*- coding: utf-8 -*-
"""Сборка расширения 1С «ИИ-Агент» из bsl-файлов этой папки. Нужна только платформа 1С 8.3.27 или новее.
  python -X utf8 sobrat.py [--platform "C:/Program Files/1cv8/8.3.27.2342"] [--odin]
Имя и роутеры берутся из ../brend.txt. Получаются 4 файла .cfe: по режиму интерфейса конфигурации. Рабочих баз не трогает."""
import argparse, os, pathlib, re, shutil, subprocess, sys, tempfile
H = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(H))
def brend():
    d = {}
    for l in (H.parent / "brend.txt").read_text("utf-8-sig").splitlines():
        if "=" in l and not l.startswith("#"): k, v = l.split("=", 1); d[k.strip()] = v.strip()
    return d
B = brend(); IMYA = B.get("imya", "ИИ-Агент для 1С").replace("&", "&amp;").replace("<", "&lt;"); VERSIYA = re.search(r'Nomer = "([\d.]+)"', (H.parent / "DevZapusk.cs").read_text("utf-8-sig"))[1]
NS = " ".join('xmlns%s="%s"' % x for x in [("", "http://v8.1c.ru/8.3/MDClasses"), (":app", "http://v8.1c.ru/8.2/managed-application/core"), (":cfg", "http://v8.1c.ru/8.1/data/enterprise/current-config"), (":v8", "http://v8.1c.ru/8.1/data/core"),
    (":xr", "http://v8.1c.ru/8.3/xcf/readable"), (":xs", "http://www.w3.org/2001/XMLSchema"), (":xsi", "http://www.w3.org/2001/XMLSchema-instance")])
P = "5d0c7b1e-8f42-4a6d-9c35-1e7a40768a"
U = lambda n: P + "%02d" % n
ru = lambda t: "<v8:item><v8:lang>ru</v8:lang><v8:content>%s</v8:content></v8:item>" % t
obol = lambda t: '<?xml version="1.0" encoding="UTF-8"?>\n<MetaDataObject %s version="2.20">\n%s\n</MetaDataObject>\n' % (NS, t)
VAR = {"Taxi": "Такси", "TaxiEnableVersion8_2": "ТаксиРазрешитьВерсия8_2", "Version8_2EnableTaxi": "Версия8_2РазрешитьТакси", "Version8_2": "Версия8_2"}

def forma():
    n = [0]
    def i(): n[0] += 1; return n[0]
    hv = lambda im: '<ContextMenu name="%sКонтекстноеМеню" id="%d"/><ExtendedTooltip name="%sРасширеннаяПодсказка" id="%d"/>' % (im, i(), im, i())
    def pole(im, zag, dop="", vid="InputField", mesto=""):
        return '<%s name="%s" id="%d"><DataPath>%s</DataPath>%s<Title>%s</Title>%s%s</%s>' % (vid, im, i(), im, "", ru(zag), ("<TitleLocation>%s</TitleLocation>" % mesto if mesto else "") + dop, hv(im), vid)
    def gruppa(im, det, kak="Horizontal"):
        return '<UsualGroup name="%s" id="%d"><HorizontalStretch>true</HorizontalStretch><Group>%s</Group><Representation>None</Representation><ShowTitle>false</ShowTitle><ExtendedTooltip name="%sРасширеннаяПодсказка" id="%d"/><ChildItems>%s</ChildItems></UsualGroup>' % (im, i(), kak, im, i(), det)
    def knopka(im, kom, gl=False): return '<Button name="%s" id="%d"><Type>UsualButton</Type><Width>16</Width><AutoMaxWidth>false</AutoMaxWidth>%s<CommandName>Form.Command.%s</CommandName><ExtendedTooltip name="%sРасширеннаяПодсказка" id="%d"/></Button>' % (im, i(), "<DefaultButton>true</DefaultButton>" if gl else "", kom, im, i())
    ryad = "<AutoMaxWidth>false</AutoMaxWidth><HorizontalStretch>true</HorizontalStretch>"
    vybor = '<ListChoiceMode>true</ListChoiceMode><ChoiceList>' + "".join('<xr:Item><xr:Presentation/><xr:CheckState>0</xr:CheckState><xr:Value xsi:type="FormChoiceListDesTimeValue"><Presentation/><Value xsi:type="xs:string">%s</Value></xr:Value></xr:Item>' % x for x in ("Общий вопрос по 1С", "Моя база")) + "</ChoiceList>"
    det = (gruppa("ГруппаВерх", pole("ГдеИскать", "Где искать", vybor) + pole("Штурм", "Мозговой штурм", "", "CheckBoxField", "Right") + pole("ОтправитьТаблицу", "Отправить таблицу ИИ для выводов", "", "CheckBoxField", "Right"))
        + pole("Вопрос", "Вопрос", "<Height>3</Height>" + ryad + "<MultiLine>true</MultiLine>", mesto="Top")
        + gruppa("ГруппаКнопки", knopka("КнопкаСпросить", "КомандаСпросить", True) + knopka("КнопкаФайл", "КомандаФайл"))
        + pole("Ответ", "Ответ", "<Height>9</Height>" + ryad + "<VerticalStretch>false</VerticalStretch><MultiLine>true</MultiLine>", mesto="Top").replace("<DataPath>Ответ</DataPath>", "<DataPath>Ответ</DataPath><ReadOnly>true</ReadOnly>")
        + '<SpreadSheetDocumentField name="Таблица" id="%d"><DataPath>Таблица</DataPath><TitleLocation>None</TitleLocation>%s</SpreadSheetDocumentField>' % (i(), "<Height>12</Height><VerticalStretch>true</VerticalStretch>" + hv("Таблица"))
        + pole("ТекстЗапроса", "Запрос, который выполнила база", "<Height>2</Height>" + ryad + "<MultiLine>true</MultiLine>", mesto="Top").replace("<DataPath>ТекстЗапроса</DataPath>", "<DataPath>ТекстЗапроса</DataPath><ReadOnly>true</ReadOnly>"))
    STR = "<v8:Type>xs:string</v8:Type><v8:StringQualifiers><v8:Length>0</v8:Length><v8:AllowedLength>Variable</v8:AllowedLength></v8:StringQualifiers>"
    rek = lambda im, t: '<Attribute name="%s" id="%d"><Title>%s</Title><Type>%s</Type></Attribute>' % (im, i(), ru(im), t)
    kom = lambda im, z, p: '<Command name="%s" id="%d"><Title>%s</Title><ToolTip>%s</ToolTip><Action>%s</Action></Command>' % (im, i(), ru(z), ru(p), im)
    at = '<Attribute name="Объект" id="%d"><Type><v8:Type>cfg:DataProcessorObject.ИИАгентОкно</v8:Type></Type><MainAttribute>true</MainAttribute></Attribute>' % i()
    at += "".join(rek(x, STR) for x in ("ГдеИскать", "Вопрос", "Ответ", "ТекстЗапроса", "ТекстФайла", "ИмяФайла")) + "".join(rek(x, "<v8:Type>xs:boolean</v8:Type>") for x in ("Штурм", "ОтправитьТаблицу", "Согласие")) + rek("Таблица", '<v8:Type xmlns:mxl="http://v8.1c.ru/8.2/data/spreadsheet">mxl:SpreadsheetDocument</v8:Type>')
    return ('<?xml version="1.0" encoding="UTF-8"?>\n<Form %s version="2.20">\n<Title>%s</Title><AutoTitle>false</AutoTitle><CommandBarLocation>None</CommandBarLocation><AutoCommandBar name="ФормаКоманднаяПанель" id="-1"><Autofill>false</Autofill></AutoCommandBar>'
        '<Events><Event name="OnCreateAtServer">ПриСозданииНаСервере</Event><Event name="OnOpen">ПриОткрытии</Event></Events>\n<ChildItems>%s</ChildItems>\n<Attributes>%s</Attributes>\n<Commands>%s</Commands>\n</Form>\n') % (
        NS.replace("8.3/MDClasses", "8.3/xcf/logform"), ru(IMYA), det, at, kom("КомандаСпросить", "Спросить", "ИИ ответит за 5-60 секунд") + kom("КомандаФайл", "Приложить файл...", "Текстовый файл: txt, csv, xml, log, json"))

def ishodniki(d, iface):
    def w(p, t): f = d / p; f.parent.mkdir(parents=True, exist_ok=True); f.write_text(t, "utf-8-sig", newline="\r\n")
    ids = ["9cd510cd-abfc-11d4-9434-004095e12fc7", "9fcd25a0-4822-11d4-9414-008048da11f9", "e3687481-0a87-462c-a166-9f34594f9bba", "9de14907-ec23-4a07-96f0-85521cb6b53b", "51f2d5d8-ea4d-4064-8892-82951750031e", "e68182ea-4237-4383-967f-90c1e3370bc7", "fb282519-d103-4dd3-bc12-cb271d631dfc"]
    w("Configuration.xml", obol('<Configuration uuid="%s"><InternalInfo>%s</InternalInfo><Properties><ObjectBelonging>Adopted</ObjectBelonging><Name>ИИАгент</Name><Synonym>%s</Synonym><Comment/><ConfigurationExtensionPurpose>AddOn</ConfigurationExtensionPurpose>'
        '<KeepMappingToExtendedConfigurationObjectsByIDs>false</KeepMappingToExtendedConfigurationObjectsByIDs><NamePrefix>ИИАгент</NamePrefix><ConfigurationExtensionCompatibilityMode>Version8_3_14</ConfigurationExtensionCompatibilityMode><DefaultRunMode>ManagedApplication</DefaultRunMode>'
        '<UsePurposes><v8:Value xsi:type="app:ApplicationUsePurpose">PlatformApplication</v8:Value></UsePurposes><ScriptVariant>Russian</ScriptVariant><DefaultRoles><xr:Item xsi:type="xr:MDObjectRef">Role.ИИАгент</xr:Item></DefaultRoles><Vendor>%s</Vendor><Version>%s</Version><DefaultLanguage>Language.Русский</DefaultLanguage><BriefInformation>%s</BriefInformation>'
        '<DetailedInformation/><Copyright/><VendorInformationAddress/><ConfigurationInformationAddress/><InterfaceCompatibilityMode>%s</InterfaceCompatibilityMode></Properties><ChildObjects><Language>Русский</Language><Subsystem>ИИАгент</Subsystem><Role>ИИАгент</Role><CommonModule>ИИАгентСервер</CommonModule><DataProcessor>ИИАгентОкно</DataProcessor></ChildObjects></Configuration>'
        % (U(1), "".join("<xr:ContainedObject><xr:ClassId>%s</xr:ClassId><xr:ObjectId>%s</xr:ObjectId></xr:ContainedObject>" % (c, U(40 + k)) for k, c in enumerate(ids)), ru(IMYA), IMYA, VERSIYA, ru("Бесплатный ИИ отвечает на вопросы по 1С и читает базу. Ничего не записывает"), iface)))
    w("Languages/Русский.xml", obol('<Language uuid="%s"><InternalInfo/><Properties><ObjectBelonging>Adopted</ObjectBelonging><Name>Русский</Name><Comment/><LanguageCode>ru</LanguageCode></Properties></Language>' % U(2)))
    w("CommonModules/ИИАгентСервер.xml", obol('<CommonModule uuid="%s"><Properties><Name>ИИАгентСервер</Name><Synonym/><Comment/><Global>false</Global><ClientManagedApplication>false</ClientManagedApplication><Server>true</Server><ExternalConnection>true</ExternalConnection><ClientOrdinaryApplication>false</ClientOrdinaryApplication><ServerCall>false</ServerCall><Privileged>false</Privileged><ReturnValuesReuse>DontUse</ReturnValuesReuse></Properties></CommonModule>' % U(3)))
    w("CommonModules/ИИАгентСервер/Ext/Module.bsl", (H / "ИИАгентСервер.bsl").read_text("utf-8-sig").replace("%РОУТЕРЫ%", B.get("routery", "").replace('"', "")))
    w("DataProcessors/ИИАгентОкно.xml", obol('<DataProcessor uuid="%s"><InternalInfo><xr:GeneratedType name="DataProcessorObject.ИИАгентОкно" category="Object"><xr:TypeId>%s</xr:TypeId><xr:ValueId>%s</xr:ValueId></xr:GeneratedType><xr:GeneratedType name="DataProcessorManager.ИИАгентОкно" category="Manager"><xr:TypeId>%s</xr:TypeId><xr:ValueId>%s</xr:ValueId></xr:GeneratedType></InternalInfo>'
        '<Properties><Name>ИИАгентОкно</Name><Synonym>%s</Synonym><Comment/><UseStandardCommands>true</UseStandardCommands><DefaultForm>DataProcessor.ИИАгентОкно.Form.Форма</DefaultForm><AuxiliaryForm/><IncludeHelpInContents>false</IncludeHelpInContents><ExtendedPresentation/><Explanation/></Properties><ChildObjects><Form>Форма</Form></ChildObjects></DataProcessor>' % (U(4), U(11), U(12), U(13), U(14), ru(IMYA))))
    w("DataProcessors/ИИАгентОкно/Forms/Форма.xml", obol('<Form uuid="%s"><Properties><Name>Форма</Name><Synonym/><Comment/><FormType>Managed</FormType><IncludeHelpInContents>false</IncludeHelpInContents><UsePurposes><v8:Value xsi:type="app:ApplicationUsePurpose">PlatformApplication</v8:Value></UsePurposes></Properties></Form>' % U(5)))
    w("DataProcessors/ИИАгентОкно/Forms/Форма/Ext/Form.xml", forma()); w("DataProcessors/ИИАгентОкно/Forms/Форма/Ext/Form/Module.bsl", (H / "Форма.bsl").read_text("utf-8-sig"))
    w("Subsystems/ИИАгент.xml", obol('<Subsystem uuid="%s"><Properties><Name>ИИАгент</Name><Synonym>%s</Synonym><Comment/><IncludeHelpInContents>false</IncludeHelpInContents><IncludeInCommandInterface>true</IncludeInCommandInterface><Explanation/><Picture/><Content><xr:Item xsi:type="xr:MDObjectRef">DataProcessor.ИИАгентОкно</xr:Item></Content></Properties><ChildObjects/></Subsystem>' % (U(6), ru("ИИ-Агент"))))
    w("Roles/ИИАгент.xml", obol('<Role uuid="%s"><Properties><Name>ИИАгент</Name><Synonym>%s</Synonym><Comment/></Properties></Role>' % (U(7), ru(IMYA))))
    w("Roles/ИИАгент/Ext/Rights.xml", '<?xml version="1.0" encoding="UTF-8"?>\n<Rights xmlns="http://v8.1c.ru/8.2/roles" xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:type="Rights" version="2.20"><setForNewObjects>false</setForNewObjects><setForAttributesByDefault>true</setForAttributesByDefault><independentRightsOfChildObjects>false</independentRightsOfChildObjects>'
        '<object><name>DataProcessor.ИИАгентОкно</name><right><name>Use</name><value>true</value></right><right><name>View</name><value>true</value></right></object><object><name>Subsystem.ИИАгент</name><right><name>View</name><value>true</value></right></object></Rights>\n')

def main():
    a = argparse.ArgumentParser(); a.add_argument("--platform", default=r"C:\Program Files\1cv8\8.3.27.2342"); a.add_argument("--odin", action="store_true"); a = a.parse_args()
    exe = str(pathlib.Path(a.platform) / "bin" / "1cv8.exe"); T = pathlib.Path(tempfile.mkdtemp(prefix="ii_cfe_")); baza = T / "b"; log = T / "log.txt"; gde = H / "gotovoe"; gde.mkdir(exist_ok=True)
    def run(shag, *x):
        log.unlink(missing_ok=True); r = subprocess.run([exe, *x, "/Out" + str(log), "/DisableStartupDialogs", "/DisableStartupMessages"], creationflags=0x08000000, timeout=280)
        t = log.read_bytes().decode("utf-8-sig", "replace").strip() if log.exists() else ""; print("==", shag, r.returncode, t[:3000], flush=True)
        if r.returncode: sys.exit("не прошёл шаг: " + shag)
    try:
        run("пустая база", "CREATEINFOBASE", "File=" + str(baza)); F = "/F" + str(baza)
        for v, im in list(VAR.items())[:1 if a.odin else 4]:
            s = T / ("src_" + v); ishodniki(s, v); run("загрузка " + im, "DESIGNER", F, "/LoadConfigFromFiles", str(s), "-Extension", "ИИАгент")
            if v == "Taxi": run("обновление", "DESIGNER", F, "/UpdateDBCfg", "-Extension", "ИИАгент"); run("проверка модулей", "DESIGNER", F, "/CheckModules", "-ThinClient", "-WebClient", "-Server", "-Extension", "ИИАгент")
            f = gde / ("ИИАгент_%s.cfe" % im); f.unlink(missing_ok=True); run("выгрузка", "DESIGNER", F, "/DumpCfg", str(f), "-Extension", "ИИАгент"); print(f, f.stat().st_size)
    finally: shutil.rmtree(T, ignore_errors=True)
if __name__ == "__main__": main()
