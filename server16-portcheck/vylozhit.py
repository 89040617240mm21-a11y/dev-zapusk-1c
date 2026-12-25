# -*- coding: utf-8 -*-
# Выложить службу PortCheck на 16: файлы server16-portcheck -> C:\Windows\Temp\portcheck, затем команда PowerShell.
#   python -I -X utf8 vylozhit.py                 только положить файлы
#   python -I -X utf8 vylozhit.py install         положить и поставить службу (install.ps1)
#   python -I -X utf8 vylozhit.py "<команда PS>"  положить и выполнить свою команду
import base64, pathlib, subprocess, sys
SRC = pathlib.Path(__file__).resolve().parent
TMP = 'C:\\Windows\\Temp\\portcheck'
BOM = bytes([0xEF, 0xBB, 0xBF])
lines = ["$ErrorActionPreference='Stop'", "[Console]::OutputEncoding=[Text.Encoding]::UTF8",
         "New-Item -ItemType Directory -Force '%s' | Out-Null" % TMP]
for f in sorted(SRC.iterdir()):
    if f.is_file() and f.suffix in ('.ps1', '.cs'):
        data = f.read_bytes()
        if not data.startswith(BOM):
            data = BOM + data   # PowerShell 5.1 и csc без BOM читают кириллицу криво
        lines.append("[IO.File]::WriteAllBytes('%s\\%s', [Convert]::FromBase64String('%s'))" % (TMP, f.name, base64.b64encode(data).decode()))
cmd = sys.argv[1] if len(sys.argv) > 1 else ''
if cmd == 'install':
    cmd = "& '%s\\install.ps1'" % TMP
if cmd:
    lines.append(cmd)
r = subprocess.run(['ssh', '-o', 'ConnectTimeout=15', '-l', 'Администратор', '80.242.61.122', 'powershell -NoProfile -ExecutionPolicy Bypass -Command -'],
                   input=('\r\n'.join(lines) + '\r\n').encode('ascii'), capture_output=True, timeout=600)
out = r.stdout.decode('utf-8', 'replace') + r.stderr.decode('cp866', 'replace')
print('\n'.join(l for l in out.splitlines() if 'post-quantum' not in l and 'store now' not in l and 'openssh.com/pq' not in l)[-4000:])
