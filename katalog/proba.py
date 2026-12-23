# -*- coding: utf-8 -*-
# Живой ли адрес роутера: GET <адрес>/models без ключа. 200 - список открыт, 400/401/403 - адрес жив, просит ключ.
# Проверяем с двух мест: python proba.py (этот ПК) и ssh <сервер в РФ> python3 - < proba.py
import concurrent.futures as cf, json, re, ssl, sys, time, urllib.error, urllib.request
A = """openrouter https://openrouter.ai/api/v1
huggingface https://router.huggingface.co/v1
vercel-ai-gateway https://ai-gateway.vercel.sh/v1
opencode https://opencode.ai/zen/v1
kilo https://api.kilo.ai/api/gateway
requesty https://router.requesty.ai/v1
aimlapi https://api.aimlapi.com/v1
nanogpt https://nano-gpt.com/api/v1
llmgateway https://api.llmgateway.io/v1
poe https://api.poe.com/v1
glama https://glama.ai/api/gateway/openai/v1
pollinations https://gen.pollinations.ai/v1
llm7 https://api.llm7.io/v1
groq https://api.groq.com/openai/v1
cerebras https://api.cerebras.ai/v1
together https://api.together.ai/v1
fireworks https://api.fireworks.ai/inference/v1
deepinfra https://api.deepinfra.com/v1/openai
siliconflow https://api.siliconflow.com/v1
novita https://api.novita.ai/openai/v1
nebius https://api.tokenfactory.nebius.com/v1
hyperbolic https://api.hyperbolic.xyz/v1
sambanova https://api.sambanova.ai/v1
chutes https://llm.chutes.ai/v1
nvidia https://integrate.api.nvidia.com/v1
ovh https://oai.endpoints.kepler.ai.cloud.ovh.net/v1
scaleway https://api.scaleway.ai/v1
inferencenet https://api.inference.net/v1
parasail https://api.parasail.io/v1
featherless https://api.featherless.ai/v1
baseten https://inference.baseten.co/v1
githubmodels https://models.github.ai/inference
deepseek https://api.deepseek.com
openai https://api.openai.com/v1
google https://generativelanguage.googleapis.com/v1beta/openai
anthropic https://api.anthropic.com/v1
mistral https://api.mistral.ai/v1
xai https://api.x.ai/v1
cohere https://api.cohere.ai/compatibility/v1
moonshotai https://api.moonshot.ai/v1
zai https://api.z.ai/api/paas/v4
minimax https://api.minimax.io/v1
qwen https://dashscope-intl.aliyuncs.com/compatible-mode/v1
xiaomi https://api.xiaomimimo.com/v1
meta https://api.meta.ai/v1
inception https://api.inceptionlabs.ai/v1
ai21 https://api.ai21.com/studio/v1
yandex https://llm.api.cloud.yandex.net/v1
gigachat https://gigachat.devices.sberbank.ru/api/v1
cloudru https://foundation-models.api.cloud.ru/v1
vsegpt https://api.vsegpt.ru/v1
proxyapi https://api.proxyapi.ru/openai/v1
bothub https://bothub.chat/api/v2/openai/v1
aitunnel https://api.aitunnel.ru/v1
polza https://polza.ai/api/v1
routerai https://routerai.ru/api/v1
hydraai https://api.hydraai.ru/v1
mws https://api.gpt.mws.ru/v1"""
def odin(l):
    i, u = l.split(); t = time.time()
    def z(ctx=None):
        return urllib.request.urlopen(urllib.request.Request(u + "/models", headers={"User-Agent": "ii-agent/1.2", "Accept": "application/json"}), timeout=12, context=ctx)
    kod = 0; n = 0; osh = ""; tip = ""; im = []
    try:
        with z() as r: kod = r.status; tip = r.headers.get("Content-Type", ""); b = r.read(6000000)
    except urllib.error.HTTPError as e: kod = e.code; tip = e.headers.get("Content-Type", ""); b = e.read(400)
    except Exception as e: b = b""; osh = str(e)[:90]
    try:
        d = json.loads(b); L = d.get("data", d.get("models", [])) if isinstance(d, dict) else d; n = len(L) if kod == 200 else 0; im = [str(x.get("id")) for x in L if isinstance(x, dict)][:3] if n else []
    except Exception: pass
    return {"id": i, "url": u, "kod": kod, "json": "json" in tip, "modelej": n, "im": im, "sek": round(time.time() - t, 1), "osh": osh or ("" if kod == 200 else b[:80].decode("utf-8", "replace"))}
with cf.ThreadPoolExecutor(16) as ex: R = list(ex.map(odin, A.splitlines()))
print(json.dumps(R, ensure_ascii=False))
