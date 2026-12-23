import concurrent.futures as cf, json, re, time, urllib.error, urllib.request
A={"llm7":"https://api.llm7.io/v1","ovh":"https://oai.endpoints.kepler.ai.cloud.ovh.net/v1","kilo":"https://api.kilo.ai/api/gateway","opencode":"https://opencode.ai/zen/v1","pollinations":"https://gen.pollinations.ai/v1","poll-old":"https://text.pollinations.ai/openai","chutes":"https://llm.chutes.ai/v1","sambanova":"https://api.sambanova.ai/v1"}
def g(u,d=None):
    rq=urllib.request.Request(u,json.dumps(d).encode() if d else None,{"User-Agent":"ii-agent/1.2","Content-Type":"application/json"})
    try:
        with urllib.request.urlopen(rq,timeout=20) as r: return r.status,r.read().decode("utf-8","replace")
    except urllib.error.HTTPError as e: return e.code,e.read(300).decode("utf-8","replace")
    except Exception as e: return 0,str(e)[:100]
def odin(i):
    u=A[i]; k,t=g(u+"/models"); im=[]
    try: d=json.loads(t); L=d.get("data",d) if isinstance(d,dict) else d; im=[x.get("id") or x.get("name") for x in L]
    except Exception: pass
    free=[x for x in im if x and re.search(r"free|qwen3|gpt-oss|big-pickle|openai|mistral|llama",x,re.I) and not re.search("tts|guard|embed|vl|image|whisper",x,re.I)]
    # сначала явно бесплатные
    free.sort(key=lambda x:not re.search("free|pickle",x,re.I)); o=[]
    for m in (free or im)[:4]:
        t0=time.time(); kk,tt=g(u+"/chat/completions",{"model":m,"messages":[{"role":"user","content":"Ответь одним словом: столица России?"}],"max_tokens":300}); 
        try: ot=json.loads(tt)["choices"][0]["message"]; ot=(ot.get("content") or "<мысли>")[:40]
        except Exception: ot=tt[:110]
        o.append("   %s -> %s %.1fс %s"%(m,kk,time.time()-t0,ot.replace("\n"," ")))
    return i+" "+str(k)+" "+str(len(im))+" бесплатные по имени: "+", ".join(x for x in im if x and re.search("free",x,re.I))[:400]+"\n"+"\n".join(o)
with cf.ThreadPoolExecutor(8) as ex:
    for x in ex.map(odin,A): print(x)
