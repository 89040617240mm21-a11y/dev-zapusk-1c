---
name: issledovanie-routery-iz-rossii
description: Исследование - какие роутеры и поставщики моделей ИИ отвечают из России без VPN, где бесплатно, у кого открытый код. Включать, когда человек выбирает, какой ИИ или API подключить, или роутер не отвечает из России.
metadata:
  vid: issledovanie
  avtor: oblako.tech
---

# Роутеры ИИ: кто открывается из России

**Дата проверки:** 23.12.2026. **Как проверяли:** запрос списка моделей без ключа к 50 сервисам, одновременно с сервера в Москве и с компьютера за границей.

**Коротко:** из Москвы адрес отвечает у 26 сервисов, обрывается у 8, не открывается у 16.

- «Открывается» - адрес ответил: прислал список или попросил ключ. Работу с ключом у каждого сервиса мы не проверяли.
- «Обрывается» - ответ начался, но длинный список не дошёл до конца.
- «Не открывается» - отказ по стране или нет связи. У Google Gemini адрес отвечает, но России нет в списке стран.
- У другого провайдера картина может быть иной.

| Сервис | Кто это | Из Москвы | Бесплатно | Код |
|---|---|---|---|---|
| [AITunnel](https://aitunnel.ru/) | AITunnel, Россия: роутер. | открывается | Платно, от 500 рублей. Карта РФ, СБП, счёт. |  |
| [Alibaba Qwen](https://www.alibabacloud.com/product/modelstudio) | Alibaba, Китай: авторы Qwen. | открывается | Платно, по расходу. | [GitHub](https://github.com/QwenLM) |
| [BotHub](https://bothub.chat/) | BotHub: роутер и чат. | открывается | Условия смотрите на сайте. |  |
| [Chutes](https://chutes.ai/) | Chutes: общая сеть видеокарт. | открывается | Платно, по расходу. |  |
| [Cloud.ru](https://cloud.ru/products/evolution-foundation-models) | Cloud.ru, Россия. | открывается | Условия смотрите на сайте. |  |
| [DeepSeek](https://www.deepseek.com/) | DeepSeek, Китай: авторы Harness и нашей основной модели. | открывается | Платно, но дёшево. | [GitHub](https://github.com/deepseek-ai) |
| [Featherless](https://featherless.ai/) | Featherless, США. | открывается | По подписке. |  |
| [Hugging Face Router](https://huggingface.co/docs/inference-providers) | Hugging Face: главный склад открытых моделей. | открывается | Платно, по расходу. | [GitHub](https://github.com/huggingface/huggingface_hub) |
| [LLM Gateway](https://llmgateway.io/) | LLM Gateway: роутер с открытым кодом. | открывается | Платно, по расходу. | [GitHub](https://github.com/theopenco/llmgateway) |
| [MWS GPT](https://mws.ru/) | MWS, Россия: облако МТС. | открывается | Условия смотрите на сайте. |  |
| [MiniMax](https://www.minimax.io/) | MiniMax, Китай. | открывается | Платно, по расходу. | [GitHub](https://github.com/MiniMax-AI) |
| [Moonshot Kimi](https://platform.moonshot.ai/) | Moonshot AI, Китай: авторы Kimi. | открывается | Платно, по расходу. | [GitHub](https://github.com/MoonshotAI) |
| [OVHcloud](https://www.ovhcloud.com/en/public-cloud/ai-endpoints/) | OVHcloud, Франция: крупнейший хостинг Европы. | открывается | Без ключа: 2 вопроса в минуту. Со своим ключом 400 в минуту, платно. |  |
| [OpenCode Zen](https://opencode.ai/zen) | Авторы открытого агента OpenCode. | открывается | Бесплатные модели работают только в самом OpenCode. | [GitHub](https://github.com/anomalyco/opencode) |
| [Parasail](https://www.parasail.io/) | Parasail, США. | открывается | Платно, по расходу. |  |
| [Poe](https://poe.com/) | Poe: сервис компании Quora, США. | открывается | По подписке Poe. |  |
| [Pollinations](https://pollinations.ai/) | Pollinations, Германия: открытый проект. | открывается | Платно, по расходу. | [GitHub](https://github.com/pollinations/pollinations) |
| [Polza.ai](https://polza.ai/) | Polza.ai, Россия: роутер. | открывается | Платно. Карта РФ, СБП, счёт. |  |
| [ProxyAPI](https://proxyapi.ru/) | ProxyAPI, Россия: роутер. | открывается | Платно. Карта РФ, счёт. |  |
| [RouterAI](https://routerai.ru/) | RouterAI, Россия: роутер. | открывается | Платно. Карта РФ, СБП, счёт. |  |
| [SambaNova](https://sambanova.ai/) | SambaNova, США: свои чипы. | открывается | Без карты: 20 вопросов в день. |  |
| [Scaleway](https://www.scaleway.com/en/generative-apis/) | Scaleway, Франция. | открывается | Платно, по расходу. |  |
| [SiliconFlow](https://www.siliconflow.com/) | SiliconFlow, Китай. | открывается | Платно, по расходу. |  |
| [VseGPT](https://vsegpt.ru/) | VseGPT, Россия: роутер. | открывается | Условия смотрите на сайте. |  |
| [Xiaomi MiMo](https://platform.xiaomimimo.com/) | Xiaomi, Китай. | открывается | Платно, по расходу. | [GitHub](https://github.com/XiaomiMiMo) |
| [Z.AI GLM](https://z.ai/) | Z.AI (Zhipu), Китай: авторы GLM. | открывается | Платно, по расходу. | [GitHub](https://github.com/zai-org) |
| [AI/ML API](https://aimlapi.com/) | AIMLAPI: роутер текстовых и картиночных моделей. | обрывается | Платно, по расходу. |  |
| [DeepInfra](https://deepinfra.com/) | DeepInfra, США: низкие цены. | обрывается | Платно, по расходу. |  |
| [Glama Gateway](https://glama.ai/) | Glama: роутер и каталог MCP-серверов. | обрывается | Платно, по расходу. |  |
| [LLM7](https://llm7.io/) | LLM7: общий доступ к открытым моделям. | обрывается | Небольшой бесплатный запас, затем платно. |  |
| [NanoGPT](https://nano-gpt.com/) | NanoGPT: оплата за каждый вопрос, без подписки. | обрывается | Платно, по расходу. |  |
| [Novita AI](https://novita.ai/) | Novita AI, США. | обрывается | Платно, по расходу. |  |
| [Requesty](https://www.requesty.ai/) | Requesty: роутер с запасными путями. | обрывается | Платно, по расходу. |  |
| [Vercel AI Gateway](https://vercel.com/ai-gateway) | Vercel, США: хостинг сайтов, авторы Next.js. | обрывается | Платно, по расходу. | [GitHub](https://github.com/vercel/ai) |
| [Anthropic Claude](https://www.anthropic.com/) | Anthropic, США: авторы Claude. | не открывается | Платно, по расходу. |  |
| [Baseten](https://www.baseten.co/) | Baseten, США. | не открывается | Платно, по расходу. |  |
| [Cerebras](https://www.cerebras.ai/) | Cerebras, США: чипы размером с пластину. | не открывается | Проба на 30 дней, нужна карта. |  |
| [Cohere](https://cohere.com/) | Cohere, Канада. | не открывается | Пробный ключ: 1000 вопросов в месяц. |  |
| [Fireworks AI](https://fireworks.ai/) | Fireworks AI, США. | не открывается | Платно, по расходу. |  |
| [Google Gemini](https://ai.google.dev/) | Google, США. | не открывается | Есть бесплатный лимит. Бесплатные вопросы Google использует для обучения. |  |
| [Groq](https://groq.com/) | Groq, США: свои чипы для быстрых ответов. Не путать с Grok. | не открывается | Есть бесплатный план с дневным лимитом. |  |
| [Hyperbolic](https://www.hyperbolic.ai/) | Hyperbolic, США. | не открывается | Платно, по расходу. |  |
| [Kilo Gateway](https://kilo.ai/) | Kilo: авторы открытого ИИ-программиста Kilo Code. | не открывается | Без ключа: бесплатные модели. Вопросы могут записывать, личное не пишите. | [GitHub](https://github.com/Kilo-Org/kilocode) |
| [Mistral](https://mistral.ai/) | Mistral AI, Франция. | не открывается | Условия смотрите на сайте. |  |
| [NVIDIA NIM](https://build.nvidia.com/) | NVIDIA, США: производитель видеокарт. | не открывается | Условия смотрите на сайте. |  |
| [Nebius Token Factory](https://tokenfactory.nebius.com/) | Nebius, Нидерланды. | не открывается | Платно, по расходу. |  |
| [OpenAI](https://openai.com/api/) | OpenAI, США: авторы ChatGPT. | не открывается | Платно, по расходу. |  |
| [OpenRouter](https://openrouter.ai/) | OpenRouter, США: самый известный роутер моделей. | не открывается | Модели с free в имени: 50 вопросов в день. |  |
| [Together AI](https://www.together.ai/) | Together AI, США. | не открывается | Платно, по расходу. |  |
| [xAI Grok](https://x.ai/api) | xAI, США: авторы Grok. | не открывается | Платно, по расходу. |  |

## Без ключа

- **OVHcloud**: модель Qwen3.8-27B, 2 вопроса в минуту с одного адреса. Работает и из Москвы. Другие модели без ключа ответили по одному разу и закрылись.
- **Kilo Gateway**: модели со словом free. Из Москвы не открывается. Вопросы могут записывать.

Агенту, который делает много шагов, двух вопросов в минуту мало: берите свой ключ.

## Что проверить самому

Условия «бесплатно» сервисы меняют сами. Перед работой откройте страницу цен. Личные данные клиентов в бесплатные модели не отправляйте.
