# -*- coding: utf-8 -*-
# Каталог роутеров для программы и сайта: таблица ниже + живая проверка адресов (proba.py с двух мест) -> katalog.json
# Добавить роутер: строка в R и адрес в proba.py, затем python proba.py > pk.json, то же с сервера в РФ > msk.json, python sobrat.py
import json, pathlib, datetime
H = pathlib.Path(__file__).resolve().parent
pk, ms = ({x["id"]: x for x in json.loads((H / f).read_text("utf-8"))} for f in ("pk.json", "msk.json"))
A, B, V, G, L = "Без ключа", "Роутеры: один ключ, много моделей", "Быстрые серверы открытых моделей", "Создатели моделей", "На вашем компьютере"
RU = "Российские, оплата в рублях"
OPLATA = "Платно, по расходу."
# id, имя, группа, кто это, что внутри, бесплатно ли, исходный код, сайт, где взять ключ
R = [
("ovh","OVHcloud",A,"OVHcloud, Франция: крупнейший хостинг Европы.","Qwen3.8-27B и другие открытые модели.","Без ключа: 2 коротких вопроса в минуту, до 700 знаков. С ключом всё, платно.","","https://www.ovhcloud.com/en/public-cloud/ai-endpoints/","https://www.ovhcloud.com/en/public-cloud/ai-endpoints/"),
("kilo","Kilo Gateway",A,"Kilo: авторы открытого ИИ-программиста Kilo Code.","Сотни моделей. Без ключа только те, где в имени есть free.","Без ключа: бесплатные модели. Вопросы могут записывать, личное не пишите.","https://github.com/Kilo-Org/kilocode","https://kilo.ai/","https://app.kilo.ai/"),
("openrouter","OpenRouter",B,"OpenRouter, США: самый известный роутер моделей.","Почти 500 моделей: GPT, Claude, Gemini, DeepSeek, Qwen.","Модели с free в имени: 50 вопросов в день.","","https://openrouter.ai/","https://openrouter.ai/settings/keys"),
("huggingface","Hugging Face Router",B,"Hugging Face: главный склад открытых моделей.","Больше 100 открытых моделей у разных поставщиков.",OPLATA,"https://github.com/huggingface/huggingface_hub","https://huggingface.co/docs/inference-providers","https://huggingface.co/settings/tokens"),
("vercel-ai-gateway","Vercel AI Gateway",B,"Vercel, США: хостинг сайтов, авторы Next.js.","Больше 500 моделей.",OPLATA,"https://github.com/vercel/ai","https://vercel.com/ai-gateway","https://vercel.com/ai-gateway"),
("opencode","OpenCode Zen",B,"Авторы открытого агента OpenCode.","Модели, отобранные для программирования.","Бесплатные модели работают только в самом OpenCode.","https://github.com/anomalyco/opencode","https://opencode.ai/zen","https://opencode.ai/auth"),
("llmgateway","LLM Gateway",B,"LLM Gateway: роутер с открытым кодом.","Больше 400 моделей.",OPLATA,"https://github.com/theopenco/llmgateway","https://llmgateway.io/","https://llmgateway.io/"),
("requesty","Requesty",B,"Requesty: роутер с запасными путями.","Больше 800 моделей.",OPLATA,"","https://www.requesty.ai/","https://app.requesty.ai/"),
("aimlapi","AI/ML API",B,"AIMLAPI: роутер текстовых и картиночных моделей.","Больше 1500 моделей.",OPLATA,"","https://aimlapi.com/","https://aimlapi.com/app/keys"),
("nanogpt","NanoGPT",B,"NanoGPT: оплата за каждый вопрос, без подписки.","Почти 600 моделей.",OPLATA,"","https://nano-gpt.com/","https://nano-gpt.com/api"),
("poe","Poe",B,"Poe: сервис компании Quora, США.","Около 300 моделей и ботов.","По подписке Poe.","","https://poe.com/","https://poe.com/api_key"),
("glama","Glama Gateway",B,"Glama: роутер и каталог MCP-серверов.","Больше 300 моделей.",OPLATA,"","https://glama.ai/","https://glama.ai/"),
("pollinations","Pollinations",B,"Pollinations, Германия: открытый проект.","Больше 500 моделей: текст, картинки, голос.",OPLATA,"https://github.com/pollinations/pollinations","https://pollinations.ai/","https://enter.pollinations.ai/"),
("llm7","LLM7",B,"LLM7: общий доступ к открытым моделям.","Больше 80 моделей.","Небольшой бесплатный запас, затем платно.","","https://llm7.io/","https://token.llm7.io/"),
("groq","Groq",V,"Groq, США: свои чипы для быстрых ответов. Не путать с Grok.","gpt-oss, Qwen и другие открытые модели.","Есть бесплатный план с дневным лимитом.","","https://groq.com/","https://console.groq.com/keys"),
("cerebras","Cerebras",V,"Cerebras, США: чипы размером с пластину.","Открытые модели, очень быстро.","Проба на 30 дней, нужна карта.","","https://www.cerebras.ai/","https://cloud.cerebras.ai/"),
("sambanova","SambaNova",V,"SambaNova, США: свои чипы.","gpt-oss-120b, GLM, MiniMax.","Без карты: 20 вопросов в день.","","https://sambanova.ai/","https://cloud.sambanova.ai/apis"),
("nvidia","NVIDIA NIM",V,"NVIDIA, США: производитель видеокарт.","Nemotron и другие открытые модели.","Условия смотрите на сайте.","","https://build.nvidia.com/","https://build.nvidia.com/settings/api-keys"),
("together","Together AI",V,"Together AI, США.","Открытые модели: DeepSeek, Qwen, GLM.",OPLATA,"","https://www.together.ai/","https://api.together.ai/settings/api-keys"),
("fireworks","Fireworks AI",V,"Fireworks AI, США.","Открытые модели, быстрый запуск.",OPLATA,"","https://fireworks.ai/","https://app.fireworks.ai/settings/users/api-keys"),
("deepinfra","DeepInfra",V,"DeepInfra, США: низкие цены.","Больше 160 открытых моделей.",OPLATA,"","https://deepinfra.com/","https://deepinfra.com/dash/api_keys"),
("siliconflow","SiliconFlow",V,"SiliconFlow, Китай.","Qwen, DeepSeek, GLM, Kimi.",OPLATA,"","https://www.siliconflow.com/","https://cloud.siliconflow.com/account/ak"),
("novita","Novita AI",V,"Novita AI, США.","DeepSeek, Qwen, GLM и другие.",OPLATA,"","https://novita.ai/","https://novita.ai/settings/key-management"),
("nebius","Nebius Token Factory",V,"Nebius, Нидерланды.","Открытые модели на серверах в Европе.",OPLATA,"","https://tokenfactory.nebius.com/","https://tokenfactory.nebius.com/"),
("hyperbolic","Hyperbolic",V,"Hyperbolic, США.","Открытые модели.",OPLATA,"","https://www.hyperbolic.ai/","https://app.hyperbolic.ai/"),
("chutes","Chutes",V,"Chutes: общая сеть видеокарт.","Открытые модели в защищённом режиме TEE.",OPLATA,"","https://chutes.ai/","https://chutes.ai/app"),
("scaleway","Scaleway",V,"Scaleway, Франция.","Открытые модели, данные в Европе.",OPLATA,"","https://www.scaleway.com/en/generative-apis/","https://console.scaleway.com/iam/api-keys"),
("featherless","Featherless",V,"Featherless, США.","Тысячи открытых моделей.","По подписке.","","https://featherless.ai/","https://featherless.ai/account/api-keys"),
("parasail","Parasail",V,"Parasail, США.","Открытые модели.",OPLATA,"","https://www.parasail.io/","https://www.saas.parasail.io/keys"),
("baseten","Baseten",V,"Baseten, США.","Открытые модели для рабочих задач.",OPLATA,"","https://www.baseten.co/","https://app.baseten.co/settings/api_keys"),
("deepseek","DeepSeek",G,"DeepSeek, Китай: авторы Harness и нашей основной модели.","DeepSeek V4.1 Flash и V4 Pro.","Платно, но дёшево.","https://github.com/deepseek-ai","https://www.deepseek.com/","https://platform.deepseek.com/api_keys"),
("google","Google Gemini",G,"Google, США.","Gemini.","Бесплатно 5 вопросов в минуту. Google учит на них свои модели.","","https://ai.google.dev/","https://aistudio.google.com/apikey"),
("openai","OpenAI",G,"OpenAI, США: авторы ChatGPT.","GPT.",OPLATA,"","https://openai.com/api/","https://platform.openai.com/api-keys"),
("anthropic","Anthropic Claude",G,"Anthropic, США: авторы Claude.","Claude Opus, Sonnet, Haiku.",OPLATA,"","https://www.anthropic.com/","https://console.anthropic.com/settings/keys"),
("mistral","Mistral",G,"Mistral AI, Франция.","Mistral, Devstral.","Условия смотрите на сайте.","","https://mistral.ai/","https://console.mistral.ai/api-keys"),
("xai","xAI Grok",G,"xAI, США: авторы Grok.","Grok.",OPLATA,"","https://x.ai/api","https://console.x.ai/"),
("cohere","Cohere",G,"Cohere, Канада.","Command.","Пробный ключ: 1000 вопросов в месяц.","","https://cohere.com/","https://dashboard.cohere.com/api-keys"),
("moonshotai","Moonshot Kimi",G,"Moonshot AI, Китай: авторы Kimi.","Kimi.",OPLATA,"https://github.com/MoonshotAI","https://platform.moonshot.ai/","https://platform.moonshot.ai/console/api-keys"),
("qwen","Alibaba Qwen",G,"Alibaba, Китай: авторы Qwen.","Qwen.",OPLATA,"https://github.com/QwenLM","https://www.alibabacloud.com/product/modelstudio","https://modelstudio.console.alibabacloud.com/"),
("zai","Z.AI GLM",G,"Z.AI (Zhipu), Китай: авторы GLM.","GLM.",OPLATA,"https://github.com/zai-org","https://z.ai/","https://z.ai/manage-apikey/apikey-list"),
("minimax","MiniMax",G,"MiniMax, Китай.","MiniMax M3.",OPLATA,"https://github.com/MiniMax-AI","https://www.minimax.io/","https://platform.minimax.io/user-center/basic-information/interface-key"),
("xiaomi","Xiaomi MiMo",G,"Xiaomi, Китай.","MiMo.",OPLATA,"https://github.com/XiaomiMiMo","https://platform.xiaomimimo.com/","https://platform.xiaomimimo.com/"),
("cloudru","Cloud.ru",RU,"Cloud.ru, Россия.","Больше 100 моделей, среди них GigaChat Сбера.","Условия смотрите на сайте.","","https://cloud.ru/products/evolution-foundation-models","https://console.cloud.ru/"),
("polza","Polza.ai",RU,"Polza.ai, Россия: роутер.","Почти 400 моделей: GPT, Claude, Gemini.","Платно. Карта РФ, СБП, счёт.","","https://polza.ai/","https://polza.ai/"),
("routerai","RouterAI",RU,"RouterAI, Россия: роутер.","Больше 600 моделей.","Платно. Карта РФ, СБП, счёт.","","https://routerai.ru/","https://routerai.ru/"),
("aitunnel","AITunnel",RU,"AITunnel, Россия: роутер.","Больше 400 моделей.","Платно, от 500 рублей. Карта РФ, СБП, счёт.","","https://aitunnel.ru/","https://aitunnel.ru/"),
("proxyapi","ProxyAPI",RU,"ProxyAPI, Россия: роутер.","GPT, Claude, Gemini, DeepSeek.","Платно. Карта РФ, счёт.","","https://proxyapi.ru/","https://console.proxyapi.ru/keys"),
("vsegpt","VseGPT",RU,"VseGPT, Россия: роутер.","Больше 400 моделей.","Условия смотрите на сайте.","","https://vsegpt.ru/","https://vsegpt.ru/User/API"),
("bothub","BotHub",RU,"BotHub: роутер и чат.","GPT, Claude, Gemini.","Условия смотрите на сайте.","","https://bothub.chat/","https://bothub.chat/"),
("mws","MWS GPT",RU,"MWS, Россия: облако МТС.","Открытые модели и модели МТС.","Условия смотрите на сайте.","","https://mws.ru/","https://mws.ru/"),
]
LOK = [
("ollama","Ollama","http://127.0.0.1:11434/v1","Самая простая программа для моделей на своём ПК.","https://github.com/ollama/ollama","https://ollama.com/download"),
("lmstudio","LM Studio","http://127.0.0.1:1234/v1","Модели на своём ПК, с удобным окном.","https://github.com/lmstudio-ai","https://lmstudio.ai/"),
("llamacpp","llama.cpp","http://127.0.0.1:8080/v1","Движок, на котором работают многие программы.","https://github.com/ggml-org/llama.cpp","https://github.com/ggml-org/llama.cpp"),
("jan","Jan","http://127.0.0.1:1337/v1","Открытая замена ChatGPT на своём ПК.","https://github.com/janhq/jan","https://jan.ai/"),
("koboldcpp","KoboldCpp","http://127.0.0.1:5001/v1","Один файл, без установки.","https://github.com/LostRuins/koboldcpp","https://github.com/LostRuins/koboldcpp"),
("vllm","vLLM","http://127.0.0.1:8000/v1","Быстрый движок для сервера с видеокартой.","https://github.com/vllm-project/vllm","https://docs.vllm.ai/"),
("omniroute","OmniRoute","http://127.0.0.1:20128/v1","Свой роутер: собирает много поставщиков в один адрес.","https://github.com/cheaper-inference/OmniRoute","https://github.com/cheaper-inference/OmniRoute"),
("9router","9Router","http://127.0.0.1:20128/v1","Свой роутер для ИИ-программистов.","https://github.com/decolua/9router","https://github.com/decolua/9router"),
("litellm","LiteLLM","http://127.0.0.1:4000/v1","Свой роутер, самый распространённый у компаний.","https://github.com/BerriAI/litellm","https://docs.litellm.ai/"),
("newapi","New API","http://127.0.0.1:3000/v1","Свой роутер с учётом расхода.","https://github.com/QuantumNous/new-api","https://github.com/QuantumNous/new-api"),
("oneapi","One API","http://127.0.0.1:3000/v1","Свой роутер, предок New API.","https://github.com/songquanpeng/one-api","https://github.com/songquanpeng/one-api"),
("bifrost","Bifrost","http://127.0.0.1:8080/v1","Свой быстрый роутер.","https://github.com/maximhq/bifrost","https://github.com/maximhq/bifrost"),
("svoj","Другой адрес","http://127.0.0.1:8000/v1","Любой сервис с протоколом OpenAI: впишите его адрес.","",""),
]
def rf(i):
    p, m = pk[i], ms[i]
    if i == "google": return "не открывается"  # адрес отвечает, но России нет в списке стран Gemini API
    if m["kod"] in (403, 451, 0): return "не открывается"
    if m["kod"] == 200 and p["modelej"] and not m["modelej"]: return "обрывается"
    return "открывается"
# Сила модели: Artificial Analysis Intelligence Index, лучший уровень усилия, снято 24.12.2026. У Flash, Solar и Super VL - индекс 5.1 с их сайта;
# V4 Pro, Qwen3.8 и Lightning они больше не меряют, это прошлый индекс 5.0 (копия на benchmarkalmanac.com), поэтому «около».
SILA = {"istochnik": "Artificial Analysis", "data": "24.12.2026", "luchshaya": 65, "luchshaya_imya": "Claude Opus 5.6", "modeli": {"DeepSeek V4.1 Flash": 40, "DeepSeek V4 Pro": 23, "Upstage Solar Mini 4.5": 23, "Qwen3.8 27B": 20, "NVIDIA Nemotron 3.5 Super VL": 13, "NVIDIA Nemotron 3.5 Lightning": 6}, "okolo": ["DeepSeek V4 Pro", "Qwen3.8 27B", "NVIDIA Nemotron 3.5 Lightning"]}
# Модели без ключа, которые программа показывает сразу. Каждой задали вопрос по 1С 24.12.2026.
GOTOVYE = {'ovh': [{'id': 'Qwen3.8-27B', 'imya': 'Qwen3.8 27B', 'okno': 4000}], 'kilo': [{'id': 'kilo-auto/free', 'imya': 'Авто: сам выбирает свободную', 'okno': 256000}, {'id': 'upstage/solar-mini-4-5-free', 'imya': 'Upstage Solar Mini 4.5', 'okno': 524288}, {'id': 'nvidia/nemotron-3.5-super-vl:free', 'imya': 'NVIDIA Nemotron 3.5 Super VL', 'okno': 1000000, 'kartinki': True}, {'id': 'nvidia/nemotron-3.5-lightning:free', 'imya': 'NVIDIA Nemotron 3.5 Lightning', 'okno': 1000000}]}
out = []
for i, im, g, kto, chto, b, git, s, k in R:
    d = {"id": i, "imya": im, "gruppa": g, "kto": kto, "chto": chto, "besplatno": b, "git": git, "sajt": s, "klyuch": k, "url": pk[i]["url"], "rf": rf(i), "bezklyucha": g == A}
    if i == "anthropic": d["api"] = "anthropic-messages"
    if g == A: d["bezklyucha_modeli"] = {"ovh": r"^Qwen3\.8-27B$", "kilo": r"free"}[i]; d["gotovye"] = GOTOVYE[i]
    out.append(d)
for i, im, u, chto, git, s in LOK:
    out.append({"id": i, "imya": im, "gruppa": L, "kto": chto, "chto": "Адрес: " + u, "besplatno": "Бесплатно, работает на вашем железе." if i not in ("svoj", "omniroute", "9router", "litellm", "newapi", "oneapi", "bifrost") else "Программа бесплатна, модели - как у поставщика." if i != "svoj" else "", "git": git, "sajt": s, "klyuch": "", "url": u, "rf": "открывается", "bezklyucha": True, "lokalnyj": True})
(H / "katalog.json").write_text(json.dumps({"obnovleno": datetime.date.today().strftime("%d.%m.%Y"), "sila": SILA, "routery": out}, ensure_ascii=False, indent=1) + "\n", "utf-8")
print(len(out)); [print(x["imya"], "|", x["rf"]) for x in out if not x.get("lokalnyj")]
