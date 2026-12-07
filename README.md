# Pulsar Investimentos (.NET)

Sistema distribuído reativo, orientado a eventos sobre Apache Pulsar, que avisa cada usuário quando ativos da B3 atendem às regras dele: um alvo de preço (ex.: PETR4 subir até R$ 40) ou um padrão temporal (ex.: VALE3 com 3 quedas seguidas). Os alertas chegam na tela em tempo real e por e-mail.

[![CI](https://github.com/Brenovnc/pulsar-investimentos-dotnet/actions/workflows/ci.yml/badge.svg)](https://github.com/Brenovnc/pulsar-investimentos-dotnet/actions/workflows/ci.yml)

![Painel com os alvos de preço, os padrões temporais, as cotações ao vivo e os alertas recebidos](docs/img/painel.png)

**Stack:** C# / .NET 10 · ASP.NET Core · Angular 22 · Apache Pulsar · PostgreSQL · SignalR · Docker

## Como funciona

```mermaid
flowchart LR
    browser[Navegador] --> nginx[nginx] --> api[API]
    api --> db[(Postgres)]
    api -- "desired-assets<br/>cep-subscriptions" --> pulsar{{Apache Pulsar}}
    api -. "implanta Functions" .-> fn
    ingestor[Ingestor] -- raw-opportunities --> pulsar
    pulsar --> fn["Function<br/>(1 por alvo de preço)"]
    pulsar --> cep[cep-worker]
    fn -- alerts-price --> pulsar
    cep -- alerts-cep --> pulsar
    pulsar -- alertas --> api
    pulsar -- alertas --> notifier[notifier]
    api -- SignalR --> browser
    notifier --> mail[E-mail]
```

1. O usuário cria assinaturas na interface (Angular); a API grava no Postgres e publica nos tópicos `desired-assets` e `cep-subscriptions`. Para cada alvo de preço, ela também implanta uma Pulsar Function.
2. O **ingestor** consulta cada ativo uma vez só, para todos que o monitoram, e publica a cotação em `raw-opportunities`.
3. As **Functions** (alvos de preço) e o **cep-worker** (padrões) avaliam as cotações e publicam alertas.
4. A **API** consome os alertas, grava e avisa o dono pelo SignalR; o **notifier** envia o e-mail conforme a preferência dele (imediato, por hora ou diário).

O navegador nunca fala com o Pulsar: só a API, os workers e o próprio broker. Detalhes de cada serviço, variáveis, tópicos e endpoints: [docs/REFERENCIA.md](docs/REFERENCIA.md).

## Como rodar

```powershell
docker compose up --build
```

- Interface: http://localhost:3000
- E-mails (Mailpit): http://localhost:8025

Só essas duas portas ficam expostas; Pulsar, Postgres e API ficam na rede interna. Não precisa de `.env`. Para parar: `docker compose down` (com `-v`, apaga os dados). Para rodar em duas ou três máquinas: [DEPLOYMENT.md](DEPLOYMENT.md).

> **O Pulsar é pesado.** A documentação oficial pede pelo menos **4 GB de RAM livres** para rodá-lo no Docker ([Getting started with Docker](https://pulsar.apache.org/docs/4.0.x/getting-started-docker/)). Somando Postgres, a API e os workers, feche o que não precisa antes de subir; a primeira subida leva alguns minutos.

## Demonstração

- **Usuário demo (já confirmado, com 4 assinaturas):** `demo@pulsar.example` / `demo12345`. É criado uma vez ao subir a API, quando `SEED_DEMO=true` (ligado no `docker-compose.yml`; `SEED_DEMO=false` no `.env` desliga). Também dá para criar sua própria conta; o link de confirmação chega no Mailpit.
- **Mercado simulado (padrão):** o ingestor gera um passeio aleatório por ativo (PETR4, VALE3, ITUB4 e MGLU3 partem de preços conhecidos), com tendências ocasionais de quedas ou altas seguidas, para os padrões acontecerem. Uma cotação nova a cada 5 s.
- **Ver um alerta sem esperar:** em "Simular cotação", envie um preço abaixo e depois acima do alvo. O alerta aparece na hora no painel e, se o e-mail estiver ligado, no Mailpit. A cotação manual vale para todos os usuários que monitoram o ativo, então a função só vem ligada no uso local (`ENABLE_QUOTE_SIMULATION`; desligada no modo de várias máquinas).
- **Limite por usuário:** 10 alvos de preço e 20 padrões (`MAX_PRICE_SUBSCRIPTIONS`, `MAX_PATTERN_SUBSCRIPTIONS`); acima disso a API responde 409 e a interface mostra o uso ("7 de 10 alvos").
- **Mostrar a falha da fonte:** `SIMULATED_FAILURE_RATE=0.8` no `.env` (fração de 0 a 1 das consultas que falham) exibe a faixa "fonte falhando" e as novas tentativas.
- **Trocar para a brapi (preços reais da B3):** ponha `PRICE_SOURCE=brapi` no `.env` e rode `docker compose up -d ingestor`. PETR4, VALE3, ITUB4 e MGLU3 funcionam sem token; para outros ativos, crie um token gratuito em brapi.dev e ponha em `BRAPI_TOKEN` (só no `.env`). Por padrão consulta a cada 5 min e só no pregão (seg-sex, 10h-17h de Brasília; feriados não são considerados).
- **E-mails:** sem nenhuma configuração, tudo vai para o Mailpit local e nada sai da máquina. Para enviar de verdade, preencha `SMTP_*` e `APP_URL` no `.env` (veja o `.env.example`).

## Decisões técnicas

- **A Function continua em Python.** Pulsar Functions só suportam Java, Python e Go; a regra é pequena, sem estado e fácil de testar sozinha. Todo o resto é .NET. A Function e o cep-worker calculam o `alert_id` do mesmo jeito (um teste com o mesmo vetor nos dois lados garante).
- **Alerta no cruzamento.** O alerta de preço dispara quando o `previous_price` está do outro lado do alvo e o `price` atende à regra, e dispara de novo a cada novo cruzamento. Assim a Function não guarda estado: o ingestor manda o preço anterior em cada cotação. Acompanhar o preço continuamente é papel do preço ao vivo no card, não de alertas repetidos.
- **Entrega pelo menos uma vez, sem duplicar.** O Pulsar pode entregar uma mensagem de novo. Todo alerta tem `alert_id` determinístico (SHA-256 de assinatura + `quote_id`); o Postgres tem restrição única nele (`INSERT ... ON CONFLICT DO NOTHING`) e a mensagem só é confirmada depois de gravada. O notifier também tem restrição única por alerta, então a repetição não gera um segundo e-mail.
- **Estado nos tópicos compactados.** O Postgres é a fonte da verdade da API. O ingestor e o cep-worker não acessam o banco: ao subir, reconstroem o estado relendo do início `desired-assets` e `cep-subscriptions` (chave = id da assinatura; mensagem vazia = remoção). A API reconcilia esses tópicos e as Functions com o banco ao subir e periodicamente. O notifier é o único worker que lê o Postgres (usuários, preferências), para saber a quem e como enviar.
- **Retenção explícita.** A API define a política de cada tópico ao subir (valores configuráveis, tabela em [docs/REFERENCIA.md](docs/REFERENCIA.md#tópicos-retenção-e-compactação)). O principal: `raw-opportunities` guarda 3 dias, para o preço anterior sobreviver ao fim de semana com a brapi (sem isso, um cruzamento entre o fechamento de sexta e a abertura de segunda se perderia); os compactados não expiram; status e logs guardam 60 min.
- **Uma Function por assinatura de preço.** É a vitrine do modelo de Functions do Pulsar: cada alvo tem a sua, implantada e removida pela Admin REST API. O custo é real: cada Function é um processo Python no Pulsar (dezenas de MB) e recebe todas as cotações, descartando as de outros ativos. Serve bem para dezenas de assinaturas; com milhares, o caminho seria uma Function por ativo ou um worker único.
- **Key_Shared no worker de padrões.** O cep-worker consome `raw-opportunities` com assinatura Key_Shared e chave = ativo: todas as cotações de um ativo vão, em ordem, para a mesma instância, então dá para rodar várias (`docker compose up -d --scale cep-worker=2`).
- **Compactação de `raw-opportunities`.** O mesmo tópico serve de fluxo (as Functions e o cep-worker leem todas as cotações, em ordem) e de último valor por ativo (o ingestor e a API o releem com leitura compactada ao subir). Medido com 3 dias de cotações simuladas, a releitura ao subir caiu de 207.360 mensagens e ~24 s para 4 mensagens e ~3,5 s. Detalhes em [docs/REFERENCIA.md](docs/REFERENCIA.md#tópicos-retenção-e-compactação).
- **Falhas.** Novas tentativas com espera crescente (Polly) na fonte de preços e na Admin API, reconexão automática do cliente Pulsar e do SignalR; o ingestor publica o próprio estado em `system-status` e a interface mostra cotações atrasadas.

## Limitações conhecidas

- **Um ingestor por vez.** Duas instâncias consultariam cada ativo em duplicidade.
- **Uma instância da API.** O SignalR roda sem backplane, então os alertas ao vivo só chegam ao navegador conectado à instância que os recebeu.
- **Histórico do cep-worker só em memória.** Depois de reiniciar, ou se o Key_Shared redistribuir os ativos entre instâncias, o padrão só volta a valer com novas cotações.
- **"Simular cotação" afeta todos os usuários do ativo.** Por isso só existe no modo local.
- **Feriados da B3 são ignorados no modo brapi.** O ingestor consulta em dias úteis, dentro do horário do pregão.
- **Custo de uma Function por assinatura.** Cada uma é um processo no Pulsar; o limite por usuário (10 alvos de preço) mantém o total sob controle.

## Testes

```powershell
dotnet test                         # .NET (xUnit; Testcontainers sobe Postgres e Pulsar, precisa do Docker)
./scripts/test-function.ps1         # Pulsar Function (pytest num contêiner, sem Python local)
cd src/frontend; npm ci; npm test   # interface (Vitest)
```

Com a pilha no ar, testes de ponta a ponta: `./scripts/e2e.ps1` (assinaturas, cruzamento, alerta), `./scripts/email-e2e.ps1` (confirmação e e-mail de alerta) e, para o deploy em três máquinas simulado num único Docker, `./scripts/three-machines-e2e.ps1` (veja [DEPLOYMENT.md](DEPLOYMENT.md#testar-as-três-máquinas-num-só-docker)).

## Créditos

Este projeto evolui um trabalho acadêmico desenvolvido em grupo na disciplina de Sistemas Distribuídos da UNIFEI (2026): [pdrVenancio/pulsar-investimentos](https://github.com/pdrVenancio/pulsar-investimentos). Participei do projeto original na arquitetura orientada a eventos, no desenho dos tópicos e na implementação.

**O que foi reescrito nesta versão:**

| Original (Python e React) | Esta versão |
|---|---|
| API FastAPI com SQLite (usuários, sessões por token e assinaturas) e senhas com PBKDF2; sem confirmação de e-mail | API ASP.NET Core 10 com Postgres (EF Core), contas com ASP.NET Identity (cookie + CSRF) e confirmação de e-mail |
| Ingestor Python com yFinance (uma rotina por ativo, consulta a cada 60 s) | Ingestor .NET com fonte simulada (padrão) ou brapi, a mesma rotina compartilhada por ativo, estado de saúde em `system-status` |
| Um tópico de alertas por cliente (`alerts-{client_id}`) | Dois tópicos (`alerts-price`, `alerts-cep`) com `user_id` na mensagem, `alert_id` determinístico e consumidores idempotentes |
| Alerta em toda cotação que satisfaz a regra | Alerta só no cruzamento do alvo |
| Worker de padrões em Python (pasta `cep_flink`), máquina de estados em memória | cep-worker em .NET com regras puras e testadas, Key_Shared por ativo e estado reconstruído dos tópicos compactados |
| Sem notificação fora da tela | Notifier com e-mails imediato, por hora ou diário |
| Frontend React, ligado direto ao WebSocket do Pulsar no navegador | Angular 22 com alertas e preços ao vivo por SignalR; o navegador nunca fala com o Pulsar |
| Compose para uma máquina e três arquivos para até três máquinas | Mesma divisão, com testes automatizados (inclusive o deploy em três máquinas simulado) |

A Pulsar Function continua em Python, como no original.
