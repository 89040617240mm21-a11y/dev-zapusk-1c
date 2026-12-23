# -*- coding: utf-8 -*-
# Указания для вопросов к базе, выбора файлов и сжатия берём из router\router.py, чтобы они жили в одном месте -> rezhimy.json (вшит в программу).
import ast, json, pathlib
H = pathlib.Path(__file__).resolve().parent; T = ast.parse((H.parent / "router" / "router.py").read_text("utf-8"))
S = [n.value for n in ast.walk(T) if isinstance(n, ast.Constant) and isinstance(n.value, str)]
def s(nach):
    r = [x for x in S if x.startswith(nach)]; assert len(r) == 1, (nach, len(r)); return r[0]
o = {"slova": s("Ты программист 1С. Человек хочет"), "obekty": s("Ты программист 1С. Выбери из списка"), "fajly": s("Человек задал вопрос и показал"), "szhat": s("Перескажи разговор так"),
     "obyasnit": s("Ты помощник бухгалтера."), "zapros_do": "Ты опытный программист 1С. ", "zapros_posle": s(" Нельзя ответить по этим данным")}
o.update({"yazyk_" + k: v for k, v in next(ast.literal_eval(n.value) for n in T.body if isinstance(n, ast.Assign) and getattr(n.targets[0], "id", "") == "YAZYK").items()})
(H / "rezhimy.json").write_text(json.dumps(o, ensure_ascii=False, indent=1), "utf-8"); print({k: len(v) for k, v in o.items()})
