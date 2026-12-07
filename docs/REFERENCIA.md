# Referência técnica

Detalhes de cada serviço: variáveis de configuração, regras, tópicos, endpoints e políticas. Para uma visão geral e como rodar, veja o [README](../README.md); para várias máquinas, o [DEPLOYMENT.md](../DEPLOYMENT.md).

## Interface (Angular)

App Angular 22 em [src/frontend](../src/frontend) (standalone, signals, zoneless, Signal Forms, rotas lazy, Tailwind v4), compilado na imagem do `frontend` e servido pelo nginx, que também faz proxy de `/api` e `/hubs` para a API: para o navegador tudo é a mesma origem, e o cookie de sessão e o CSRF (cookie `XSRF-TOKEN` ecoado no cabeçalho `X-XSRF-TOKEN` pelo `HttpClient`) funcionam sem CORS.

| Tela | Rota | O que tem |
|---|---|---|
| Entrar / Criar conta | `/entrar`, `/criar-conta` | Resultado do link de confirmação (`?emailConfirmed=`) |
| Painel | `/` | Cards de preço (preço ao vivo, distância até o alvo, fonte, "última cotação há X", "Sem cotações recentes" quando passa do dobro do intervalo da fonte, aviso de regra já atendida), cards de padrão com gráfico das últimas cotações e alertas recentes em tempo real |
| Nova assinatura | `/assinaturas/nova` (`?tipo=padrao`) | Formulários de alvo de preço e de padrão, com validação e explicação de cada padrão |
| Simular cotação | `/simular` (`?ativo=`) | Envio de cotação manual, com ajustes rápidos e atalhos para cruzar cada alvo |
| Histórico | `/alertas` (`?assinatura=&pagina=`) | Todos os alertas, paginados, com filtro por assinatura |
| Configurações | `/configuracoes` | E-mail ligado/desligado e frequência |

O menu tem Painel, Histórico e Configurações; "Nova assinatura" e "Simular cotação" (só com `ENABLE_QUOTE_SIMULATION` ligado) ficam nos botões do painel e dos cards. O cabeçalho cabe numa linha a partir de 320 px (em telas estreitas, menu só com ícones e e-mail/Sair num menu da conta) e mostra o estado do tempo real ("Ao vivo" ou "Reconectando…"). Uma faixa no topo aparece quando a fonte de preços está falhando para algum ativo do usuário (veja `SIMULATED_FAILURE_RATE` para demonstrar); usuários sem e-mail confirmado veem um aviso com "Reenviar e-mail". O contador de "novos" do painel é o total de alertas não lidos (`/api/alerts/unread-count`), atualizado ao chegar alerta e ao marcar como lido.

**API fora do ar:** com a página aberta, o app mantém a tela, mostra "Reconectando…" e tenta de novo sozinho (espera crescente até 15 s); ao voltar, recarrega cotações, alertas e contador. Só vai para "Entrar" quando a API responde 401 e `/api/auth/me` confirma que a sessão acabou. Abrir ou recarregar a página com a API parada leva a "Entrar", com o aviso "A API ainda não respondeu".

Para desenvolver com recarga automática: exponha a API na porta 8000 (veja o comentário no topo do `docker-compose.yml`) e rode `npm start` em `src/frontend` (http://localhost:4200, com proxy de `/api` e `/hubs` para `localhost:8000`).

## Dados de demonstração (`SEED_DEMO`)

Com `SEED_DEMO=true`, a API cria ao subir (depois das migrations e antes da primeira reconciliação) o usuário `demo@pulsar.example`, senha `demo12345`, com o e-mail já confirmado e quatro assinaturas: PETR4 ≥ R$ 40, VALE3 ≤ R$ 58, VALE3 com 3 quedas seguidas e PETR4 com queda de 1,5% em 5 min. O seed grava só no Postgres; as Functions e os tópicos são ajustados pela reconciliação que a API já faz ao subir, como para qualquer assinatura cujo passo no Pulsar ficou para trás.

Cria uma vez: se o usuário já existe, nada muda (o que ele apagou não volta). Padrão: ligado em `docker-compose.yml` (uma máquina), desligado em `docker-compose.backend.yml`; `SEED_DEMO=false` no `.env` desliga. É uma conta pública de demonstração: não ligue fora de uma demo.

## Ingestor e fontes de preço

O ingestor mantém uma única rotina de consulta por ativo monitorado, compartilhada por todas as assinaturas (de preço ou de padrão) daquele ativo. Ele reconstrói essa demanda ao subir lendo do início o tópico compactado `desired-assets`, então reiniciá-lo não perde nada.

Cada cotação vai para `raw-opportunities` com `quote_id`, `asset`, `price`, `previous_price` (a última cotação publicada do ativo, de qualquer fonte, inclusive "Simular cotação"; nula só na primeira), `timestamp` (UTC) e `source`.

| Variável | Padrão | Descrição |
|---|---|---|
| `PRICE_SOURCE` | `simulated` | `simulated` ou `brapi` |
| `SIMULATED_INTERVAL_SECONDS` | `5` | Intervalo entre cotações simuladas de um ativo |
| `SIMULATED_SEED` | (vazio) | Semente que torna a sequência simulada reproduzível |
| `SIMULATED_FAILURE_RATE` | `0` | Só para demonstração: fração (0 a 1) das consultas ao simulador que falham (veja **Falhas**) |
| `BRAPI_TOKEN` | (vazio) | Token da brapi.dev (opcional: PETR4, VALE3, ITUB4 e MGLU3 funcionam sem token). Só no `.env` |
| `BRAPI_INTERVAL_SECONDS` | `300` | Intervalo entre consultas à brapi por ativo |
| `BRAPI_MARKET_HOURS_ONLY` | `true` | Consulta a brapi só no pregão da B3 |
| `BRAPI_MARKET_OPEN` / `BRAPI_MARKET_CLOSE` | `10:00` / `17:00` | Horário do pregão (hora de Brasília, seg-sex; feriados não são considerados) |

**Simulador:** parte de um preço base (PETR4 38,50; VALE3 61,20; ITUB4 35,80; MGLU3 9,40; outros tickers recebem um preço derivado do nome, sempre o mesmo) e faz um passeio aleatório de até ±0,4% por passo. De vez em quando (8% dos passos) começa uma tendência de 3 a 6 quedas ou altas seguidas de 0,2% a 0,8% cada, para os padrões do CEP acontecerem. O preço fica entre 50% e 150% do preço base.

**Falhas:** falhas temporárias da fonte (rede, HTTP 5xx/429, tempo esgotado) são repetidas até 3 vezes com espera crescente (cerca de 1 s, 2 s e 4 s). Se continuar falhando, o ativo fica como `failing` e a rotina tenta de novo no próximo intervalo, sem afetar os outros ativos. O estado de cada ativo (`starting`, `ok`, `failing` com "falhando desde" e último erro, `market_closed`, `stopped`) é publicado em `system-status` quando muda e a cada minuto, junto com `interval_seconds` (o intervalo de consulta da fonte), que a interface usa para marcar cotações atrasadas.

**Demonstração de falhas:** com `SIMULATED_FAILURE_RATE` (0 a 1) no `.env`, cada consulta ao simulador falha com essa probabilidade, de forma independente (a falha é temporária, então entra nas novas tentativas). Uma rodada só termina em `failing` quando a consulta e as 3 novas tentativas falham: com taxa `r`, isso acontece em `r⁴` das rodadas. Com `0.8`, cerca de 4 em cada 10 rodadas falham e a faixa "A fonte de preços está falhando" aparece e some na interface; com `1`, o ativo fica `failing` o tempo todo. No log do ingestor aparecem as linhas `Price source failed for ... simulated failure`, e em `system-status`, as mudanças de estado com o último erro. Uma consulta que falha não avança o passeio aleatório.

```powershell
$env:SIMULATED_FAILURE_RATE="0.8"; docker compose up -d ingestor   # ou ponha no .env
```

**Simular cotação:** `POST /api/quotes/simulate` com `{ "asset": "PETR4", "price": 41.5 }` publica uma cotação `source: manual` para um ativo que o usuário monitora. Limite: `RateLimit__SimulateQuotePermitLimit` envios por minuto e por usuário (padrão 6).

A cotação manual **não é isolada por usuário**: ela entra em `raw-opportunities` como qualquer outra, então as Functions e o cep-worker de todos que monitoram o ativo a avaliam (podem gerar alertas para eles), e ela vira o `previous_price` da próxima cotação real. Por isso a função é uma chave, `ENABLE_QUOTE_SIMULATION` (padrão no código: desligada; ligada em `docker-compose.yml`, desligada em `docker-compose.backend.yml`). Desligada, `POST /api/quotes/simulate` responde 404 e a interface esconde os botões "Simular", os links e a página `/simular` (a rota volta ao painel). A interface descobre o valor em `GET /api/config`, público, que responde `{ "quoteSimulationEnabled": true, "limits": { "priceSubscriptions": 10, "patternSubscriptions": 20 } }`.

## Limite de assinaturas por usuário

`MAX_PRICE_SUBSCRIPTIONS` (padrão 10) e `MAX_PATTERN_SUBSCRIPTIONS` (padrão 20), na API. Cada alvo de preço é uma Pulsar Function, então o limite protege o broker. Acima dele, `POST /api/subscriptions/price` ou `/pattern` responde **409** com `{ "title": "Price target limit reached: 10 of 10. Delete one to create another.", "kind": "price", "used": 10, "limit": 10 }` e nada é criado, implantado nem publicado. A interface mostra "Você usa 7 de 10 alvos de preço" no formulário e no painel, bloqueia o botão quando está cheio e traduz o 409. A contagem e a inserção rodam numa transação sob um lock consultivo do Postgres por usuário (`pg_advisory_xact_lock`), então duas criações simultâneas não passam do limite; usuários diferentes não esperam um pelo outro.

## IP do cliente e limite de tentativas

O limite de tentativas de login e cadastro é por IP. O IP real vem de `X-Forwarded-For` (nginx), mas só de remetentes confiáveis: `TRUSTED_PROXY_NETWORKS` (CIDR; padrão `172.16.0.0/12`, as redes do Docker) e `TRUSTED_PROXY_IPS` (IPs avulsos; a máquina do frontend no modo de várias máquinas). De qualquer outro remetente o cabeçalho é ignorado, então quem acessa a porta da API diretamente não consegue forjar o IP. Veja [DEPLOYMENT.md](../DEPLOYMENT.md#quem-pode-informar-o-ip-do-cliente).

## Alertas de preço (Pulsar Function)

Cada assinatura de preço tem a sua Pulsar Function (`price-<id da assinatura>`), escrita em Python em [pulsar_function/alert_function.py](../pulsar_function/alert_function.py), a única parte fora do .NET (Pulsar Functions só suportam Java, Python e Go). Ela lê `raw-opportunities`, ignora os outros ativos e publica em `alerts-price`.

**Regra do cruzamento:** o alerta dispara só quando o preço cruza o alvo.

| Regra | Dispara quando |
|---|---|
| `gte` | `previous_price` < alvo <= `price` |
| `lte` | `previous_price` > alvo >= `price` |

Sem `previous_price` (primeira cotação do ativo) não dispara. Uma assinatura criada quando o preço já satisfaz a regra também não dispara; dispara no próximo cruzamento, e de novo a cada novo cruzamento. A Function não guarda estado: o ingestor manda o preço anterior em cada cotação. Os logs dela vão para `function-logs`: uma linha por cotação do ativo e uma linha `ALERT` por alerta.

**Deploy:** ao criar uma assinatura de preço, a API registra a Function pela Admin REST API do Pulsar (o código Python vai embutido na API). Ao remover, apaga a Function e a assinatura dela em `raw-opportunities`. Erros transitórios (rede, HTTP 5xx/408/429, tempo esgotado) são repetidos até 4 vezes com espera crescente. Se mesmo assim falhar, a assinatura continua gravada e a reconciliação corrige depois. Uma Function nova começa na cotação mais recente; leva alguns segundos até a instância estar rodando.

**Reconciliação:** ao subir e a cada `PulsarTopics__ReconcileIntervalMinutes`, a API compara as assinaturas de preço do banco com as Functions `price-*` existentes. Ela cria as que faltam, apaga as órfãs e atualiza as que estão com configuração ou código desatualizado (o `userConfig` guarda um hash do código, então mudar o Python atualiza todas as Functions no próximo início). Esse é o único lugar que reimplanta Functions; listar assinaturas não implanta nada.

**Custo:** cada Function é um processo Python no Pulsar (algumas dezenas de MB de memória), e cada uma recebe todas as cotações e descarta as dos outros ativos. Funciona bem para uma vitrine com dezenas de assinaturas; com milhares, o caminho seria uma Function por ativo ou um worker único.

## Padrões (cep-worker)

O cep-worker detecta três padrões em sequência de cotações, implementados como funções puras ([PatternRules.cs](../src/CepWorker/Patterns/PatternRules.cs)):

| Padrão | Parâmetros | Condição |
|---|---|---|
| `consecutive_drops` | `count` (2 a 20) | As últimas `count` variações são quedas estritas (3 quedas = 4 preços, cada um menor que o anterior). Preço repetido interrompe |
| `consecutive_rises` | `count` (2 a 20) | O mesmo, com altas |
| `percent_drop` | `pct`, `windowSecs` (10 a 86400) | Queda de pelo menos `pct`% entre a cotação mais antiga dentro da janela (que termina na cotação atual) e a atual |

**Regra de não repetir:** um padrão dispara só na cotação que o torna verdadeiro, ou seja, quando vale agora e não valia na cotação anterior. Enquanto a sequência continua (uma 4ª queda depois de "3 quedas", ou o preço seguindo abaixo na janela), não dispara de novo. Volta a poder disparar depois de uma cotação que interrompe a sequência: uma alta ou preço igual (quedas seguidas), uma queda ou preço igual (altas seguidas), ou a queda na janela ficando abaixo de `pct`.

**Estado e escala:** as assinaturas de padrão chegam pelo tópico compactado `cep-subscriptions` (chave = id da assinatura; mensagem vazia = remoção), que a API publica e reconcilia com o banco como faz com `desired-assets`. Cada instância lê esse tópico do início ao subir. As cotações chegam por uma assinatura Key_Shared (`cep-worker`) com chave = ativo: todas as cotações de um ativo vão para a mesma instância, em ordem, então dá para rodar várias (`docker compose up -d --scale cep-worker=2`). O histórico de preços fica em memória (até 24 h por ativo); depois de reiniciar, ou se o Pulsar redistribuir os ativos entre instâncias, a contagem recomeça, e uma sequência já alertada pode alertar de novo. Uma cotação entregue duas vezes não entra duas vezes no histórico: ela é avaliada de novo na posição original e gera o mesmo alerta, com o mesmo id.

## Garantia de não duplicar

O Pulsar entrega pelo menos uma vez, então uma cotação pode ser processada de novo. Todo alerta tem `alert_id` = SHA-256 de `<id da assinatura>:<quote_id>`, calculado igual em Python (Function) e em C# (cep-worker). Assim, a mesma cotação gera sempre o mesmo id e quem consome descarta a repetição.

Formato base dos alertas (JSON, snake_case): `alert_id`, `user_id`, `subscription_id`, `asset`, `price`, `quote_id`, `timestamp` (da cotação), `source` (da cotação). `alerts-price` acrescenta `rule`, `target_price` e `previous_price`. `alerts-cep` acrescenta `pattern`, `count`, `pct`, `window_secs`, `prices` (os preços que formaram o padrão) e `drop_pct`.

## Tempo real (SignalR)

O navegador nunca fala com o Pulsar: a API consome os tópicos e repassa pelo hub SignalR `/hubs/market`, autenticado pelo mesmo cookie de sessão. O hub só aceita conexões cuja origem (`Origin`) seja o próprio endereço da página.

| Tópico | Assinatura da API no Pulsar | O que a API faz |
|---|---|---|
| `alerts-price`, `alerts-cep` | `api`, durável, Failover, desde o início | Grava o alerta no Postgres (restrição única em `alert_id`; repetido é ignorado e não é reenviado), confirma a mensagem no Pulsar só depois de gravar e envia o evento `alert` apenas às conexões do dono. Um alerta cuja assinatura não existe mais para aquele usuário é descartado |
| `raw-opportunities` | Leitor a partir da mensagem mais nova | Evento `price` para o grupo do ativo (os usuários que o monitoram) |
| `system-status` | Leitor desde o início da retenção | Evento `systemStatus` para o grupo do ativo, como o preço (mandar a todos revelaria quais ativos os outros usuários monitoram); ao entrar no grupo de um ativo (ao conectar ou ao assinar), a conexão recebe também o último estado dele. O ingestor só publica estado por ativo, então não há status global |

**Grupos:** ao conectar, a conexão entra no grupo de cada ativo que o usuário monitora; ao criar ou remover uma assinatura, todas as conexões abertas dele entram ou saem do grupo na hora. Depois disso o hub envia `ready` (`{ assets }`): a partir daí nada se perde, e é o momento de o cliente carregar os dados iniciais. O cliente reconecta sozinho (espera crescente) e recebe `ready` de novo a cada reconexão.

**Endpoints:**

| Método e rota | Descrição |
|---|---|
| `GET /api/alerts?page=1&pageSize=20&subscriptionId=` | Histórico de alertas do usuário, do mais novo para o mais antigo (`pageSize` até 100), opcionalmente de uma assinatura. Resposta: `{ items, page, pageSize, total }` |
| `GET /api/alerts/unread-count` | `{ count }`: total de alertas não lidos do usuário (o contador do painel) |
| `POST /api/alerts/{id}/read` | Marca como lido (idempotente; mantém a primeira data de leitura) |
| `GET /api/quotes/latest` | Última cotação conhecida de cada ativo monitorado, para preencher a tela antes do primeiro evento ao vivo |
| `GET /api/quotes/recent` | Últimas 30 cotações de cada ativo monitorado (`[{ asset, prices: [{ price, timestamp }] }]`), para os gráficos dos cards de padrão. Ficam em memória na API, alimentadas pelo mesmo leitor do preço ao vivo: depois de reiniciar a API, voltam a encher conforme as cotações chegam |

**Uma instância da API:** o SignalR roda sem backplane, então cada navegador precisa estar conectado à instância que consome os alertas. A assinatura Failover deixa uma segunda instância apenas de reserva.

## E-mails (confirmação de cadastro e alertas)

**Envio:** a API (confirmação de cadastro) e o notifier (alertas) usam o mesmo envio SMTP ([EmailSender.cs](../src/Shared/Email/EmailSender.cs), com MailKit). Sem nada no `.env`, tudo vai para o Mailpit do Compose: nada sai da máquina e as mensagens aparecem em http://localhost:8025. Para enviar de verdade, preencha as variáveis abaixo no `.env` (veja o `.env.example`). Todo e-mail tem versão HTML e texto puro, em português, com link para abrir o sistema.

| Variável | Padrão no Compose | Descrição |
|---|---|---|
| `SMTP_HOST` / `SMTP_PORT` | `mailpit` / `1025` | Servidor SMTP |
| `SMTP_TLS` | `none` | `none`, `starttls` (porta 587) ou `ssl` (porta 465) |
| `SMTP_USER` / `SMTP_PASSWORD` | (vazio) | Autenticação; sem usuário, não autentica. Só no `.env` |
| `SMTP_FROM` | `Pulsar Investimentos <nao-responda@pulsar.local>` | Remetente |
| `APP_URL` | `http://localhost:3000` | Endereço da interface usado nos links dos e-mails (em várias máquinas, o da máquina do frontend) |
| `NOTIFIER_DAILY_TIME` | `08:00` | Horário do resumo diário (Brasília) |
| `NOTIFIER_POLL_SECONDS` | `5` | Intervalo em que o notifier procura e-mails a enviar (o atraso máximo de um e-mail imediato) |
| `NOTIFIER_IMMEDIATE_MAX_AGE_MINUTES` | `60` | Alerta mais antigo que isso (pela hora da cotação) não gera e-mail imediato |
| `NOTIFIER_RETRY_LIMIT_HOURS` | `24` | Por quanto tempo, a partir da primeira falha, um envio que falha continua sendo tentado |

**Confirmação de cadastro:** ao se cadastrar com e-mail e senha, o usuário recebe um link de confirmação (token do ASP.NET Identity, válido por 24 h). Sem confirmar, ele entra, cria assinaturas e vê os alertas na tela, mas não recebe alertas por e-mail, e a interface mostra um aviso com "Reenviar e-mail". Se o envio falhar no cadastro, a conta é criada assim mesmo e o aviso permite reenviar.

| Método e rota | Descrição |
|---|---|
| `GET /api/auth/me` | Inclui `emailConfirmed` (lido do banco, então muda assim que o link é aberto) |
| `GET /api/auth/confirm-email?userId=&code=` | O link do e-mail. Redireciona para `/?emailConfirmed=ok` ou `/?emailConfirmed=invalid` |
| `POST /api/auth/resend-confirmation` | Reenvia o link: 204; 409 se já confirmado; 503 se o SMTP não aceitar agora. Mesmo limite por IP do login |
| `GET /api/preferences/email` | `{ enabled, frequency }`; sem nada salvo: `true`, `immediate` |
| `PUT /api/preferences/email` | `{ enabled, frequency }` com `frequency` = `immediate`, `hourly` ou `daily`. Vale para os alertas que chegarem depois |

**Notifier:** consome `alerts-price` e `alerts-cep` com a assinatura `notifier` (durável, Failover), independente da assinatura `api`. A assinatura `notifier` é criada no fim do tópico (posição inicial Latest), para a primeira subida não enviar e-mails de alertas antigos; por ser durável, depois de criada ela guarda o que chegar com o notifier parado. Já a assinatura `api` começa do início, porque só preenche o histórico. Para cada alerta o notifier lê no Postgres o usuário (e-mail e confirmação), a assinatura e as preferências:

| Situação | O que acontece |
|---|---|
| Assinatura removida (ou usuário inexistente) | Ignorado, como faz a API |
| E-mail não confirmado | Sem e-mail (o alerta continua no histórico e na tela) |
| E-mails desligados | Sem e-mail |
| Imediato | Um e-mail por alerta, em até `NOTIFIER_POLL_SECONDS`; alerta mais antigo que `NOTIFIER_IMMEDIATE_MAX_AGE_MINUTES` não gera e-mail |
| Por hora | Guardado até a próxima hora cheia; sai um resumo com os alertas pendentes, agrupados por ativo. Só entram alertas do período do resumo (o de 15h, os de 14h a 15h) |
| Diário | O mesmo, às `NOTIFIER_DAILY_TIME` (Brasília), com os alertas das 24 h anteriores |

Um alerta antigo demais (por exemplo, acumulado no tópico enquanto o notifier estava parado) aparece no log como `TooOld` e continua no histórico da interface. Um alerta que chega segundos depois de fechado o período do seu resumo também fica de fora, porque aquele resumo já pode ter saído.

Um único BackgroundService com relógio ([NotificationDispatcher.cs](../src/Notifier/Notifications/NotificationDispatcher.cs)) envia o que está vencido: notificações imediatas uma a uma e, para resumos, um e-mail por usuário. Desligar os e-mails antes da hora do resumo cancela os pendentes.

**Sem repetir e sem perder:** cada alerta vira no máximo uma linha da tabela `Notifications`, que tem restrição única em `alert_id` (`INSERT ... ON CONFLICT DO NOTHING`): um alerta entregue de novo pelo Pulsar não gera um segundo e-mail. A mensagem só é confirmada no Pulsar depois de gravada; com o Postgres fora do ar, o notifier espera e tenta de novo. Uma falha de envio mantém a notificação pendente e tenta de novo com espera crescente (15 s, 30 s, 1 min… até 30 min entre tentativas), até `NOTIFIER_RETRY_LIMIT_HOURS` depois da primeira falha (`FirstFailedAt`); a última tentativa cai exatamente nesse prazo e, se falhar, a notificação fica `Failed` e não é mais tentada. O último erro fica em `LastError`. O resultado é gravado logo depois de cada envio; só se o processo cair exatamente entre o envio e a gravação o mesmo e-mail pode sair duas vezes. Uma trava do Postgres (advisory lock) faz com que só uma instância do notifier envie por vez.

**Acesso ao banco:** o notifier é o único worker que acessa o Postgres (lê usuários, assinaturas e preferências; grava notificações). A API continua dona do esquema e das migrations, e o Compose só sobe o notifier depois que a API está saudável.

**Chaves de Data Protection:** as chaves que assinam o cookie de sessão e os tokens de confirmação ficam no Postgres (tabela `DataProtectionKeys`), com nome de aplicação fixo (`pulsar-investimentos`). Recriar o contêiner da API não encerra sessões nem invalida links de confirmação.

## Tópicos: retenção e compactação

A API aplica estas políticas (por tópico, via Admin REST) ao subir, sempre com os mesmos valores (idempotente), e tenta de novo, com espera crescente, enquanto o Pulsar não responde. Cada política aplicada aparece no log da API (`Topic raw-opportunities: retention and TTL 4320 min`). Nenhum tópico é apagado por inatividade.

Para mudar um valor, ponha a variável no `.env` (ex.: `PulsarTopics__AlertsRetentionMinutes=1440`); os arquivos Compose repassam todas as `PulsarTopics__*` para a API e, sem elas no `.env`, valem os padrões abaixo.

| Tópico | Política | Configuração (variável de ambiente da API) |
|---|---|---|
| `desired-assets`, `cep-subscriptions` | Compactados (chave = id da assinatura; mensagem vazia = remoção), retenção ilimitada | `PulsarTopics__CompactionThresholdBytes` (padrão 102400) |
| `raw-opportunities` | Retenção e TTL de 3 dias; compactado por ativo (chave = ativo) | `PulsarTopics__RawOpportunitiesRetentionMinutes` (4320), `PulsarTopics__RawOpportunitiesCompactionThresholdBytes` (1048576) |
| `system-status` | Retenção e TTL de 60 min | `PulsarTopics__SystemStatusRetentionMinutes` (60) |
| `function-logs` | Retenção e TTL de 60 min | `PulsarTopics__FunctionLogsRetentionMinutes` (60) |
| `alerts-price`, `alerts-cep` | Retenção de 7 dias | `PulsarTopics__AlertsRetentionMinutes` (10080) |

Por que retenção ilimitada nos compactados: os leitores (ingestor, cep-worker, reconciliação) não são assinaturas duráveis, então sem retenção o broker poderia descartar mensagens antes da compactação. Esses tópicos são pequenos (uma mensagem por mudança de assinatura), e a compactação os mantém com uma mensagem por assinatura ativa.

Por que 3 dias em `raw-opportunities`: o `previous_price` vem da última cotação do ativo guardada no tópico (o ingestor e a API a releem ao subir). Com a brapi, o mercado fica fechado do fim da tarde de sexta à manhã de segunda; com uma retenção menor, a última cotação de sexta sumiria e um cruzamento entre o fechamento e a abertura seguinte se perderia (a primeira cotação de segunda sairia sem `previous_price` e não dispararia alerta). O mesmo vale para um reinício: o preço anterior sobrevive se a última cotação tiver menos de 3 dias.

**Um tópico, duas leituras.** `raw-opportunities` serve ao mesmo tempo de fluxo de cotações e de "último valor por ativo":

- **Fluxo:** as Functions e o cep-worker leem por assinaturas normais e recebem todas as cotações, em ordem. A compactação não muda nada para elas.
- **Último valor por ativo:** o ingestor (para o `previous_price` e para o simulador continuar do último preço) e a API ("Simular cotação") releem o tópico ao subir com leitura compactada (`ReadCompacted`). O broker compacta sozinho quando o trecho ainda não compactado passa de `PulsarTopics__RawOpportunitiesCompactionThresholdBytes` (verificação a cada minuto) e guarda só a cotação mais recente de cada ativo. A leitura compactada entrega essa cotação por ativo e depois todas as cotações publicadas após a última compactação.

A compactação não muda a retenção: as mensagens originais continuam no tópico por 3 dias, e o Pulsar não entrega pela leitura compactada uma cotação que a retenção já apagou.

Efeito na subida, medido com 3 dias de cotações simuladas (4 ativos, uma cotação a cada 5 s: 207.360 mensagens, cerca de 38 MB): o ingestor levava cerca de 24 s do início do contêiner até terminar de reler o tópico. Depois da compactação automática, leva cerca de 3,5 s e lê 4 mensagens. Na prática, a releitura fica limitada a uma cotação por ativo mais, no máximo, cerca de 1 MiB de cotações recentes.

O TTL também descarta o que um consumidor parado deixou acumulado: em `raw-opportunities`, no máximo 3 dias de cotações; em `system-status` e `function-logs`, que não precisam de histórico, 60 min.

O Postgres é a fonte da verdade: a API publica em `desired-assets` e `cep-subscriptions` depois de gravar. Ao subir e a cada `PulsarTopics__ReconcileIntervalMinutes` (padrão 10), ela compara esses tópicos e as Functions com o banco e corrige as diferenças (por exemplo, uma publicação perdida com o broker fora do ar).

## Testes

```powershell
dotnet test                        # .NET (xUnit)
./scripts/test-function.ps1        # Pulsar Function (pytest, num contêiner Python 3.14: não precisa de Python local)
cd src/frontend; npm ci; npm test  # Interface (Vitest): formatação e formulários
```

Os testes de integração usam Testcontainers (Postgres e Pulsar), então precisam do Docker rodando.
