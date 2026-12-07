# Deploy distribuído

O sistema roda em uma, duas ou três máquinas. A regra mais importante: **nunca use `localhost` entre máquinas diferentes**. Use sempre o IP ou DNS da máquina que hospeda cada serviço.

## Papéis e arquivos

| Papel | Arquivo | Serviços |
|---|---|---|
| middleware | `docker-compose.middleware.yml` | Apache Pulsar (broker + Admin API + Functions) |
| backend | `docker-compose.backend.yml` | Postgres, Mailpit, API, ingestor, cep-worker, notifier |
| frontend | `docker-compose.frontend.yml` | nginx (app + proxy de `/api` e `/hubs` para a API) |
| tudo | `docker-compose.yml` | todos os serviços, numa máquina só |

O navegador só fala com o frontend (mesma origem). O nginx encaminha `/api` e `/hubs` para a API; o navegador nunca fala com o Pulsar.

## Portas

| Máquina | Porta | Para quê | Quem acessa |
|---|---|---|---|
| middleware | 6650 | broker Pulsar | backend |
| middleware | 8080 | Admin REST API do Pulsar | backend |
| backend | 8000 | API HTTP | nginx do frontend |
| backend | 8025 | caixa de entrada do Mailpit | você |
| frontend | 3000 | interface | usuários |

Libere no firewall só o necessário (ex.: 6650/8080 apenas para a máquina do backend).

## Opção A: uma máquina

```powershell
docker compose up --build
```

Acesse http://localhost:3000 (interface) e http://localhost:8025 (e-mails). Só essas duas portas ficam expostas; Pulsar, Postgres e API ficam na rede interna (o `docker-compose.yml` explica como expor algo para depuração). Não precisa de `.env`.

Para parar: `docker compose down` (acrescente `-v` para apagar os dados).

## Opção B: duas máquinas

```text
Máquina A: frontend
Máquina B: middleware + backend
```

**Máquina B** — crie o `.env` (veja `.env.example`):

```text
PULSAR_ADVERTISED_ADDRESS=IP_DA_MAQUINA_B
PULSAR_URL=pulsar://IP_DA_MAQUINA_B:6650
PULSAR_ADMIN_URL=http://IP_DA_MAQUINA_B:8080
```

```powershell
docker compose --env-file .env -f docker-compose.middleware.yml up -d
docker compose --env-file .env -f docker-compose.backend.yml up --build -d
```

**Máquina A** — crie o `.env`:

```text
API_URL=http://IP_DA_MAQUINA_B:8000
```

```powershell
docker compose --env-file .env -f docker-compose.frontend.yml up --build -d
```

Acesse `http://IP_DA_MAQUINA_A:3000`.

## Opção C: três máquinas

```text
Máquina 1: middleware     Máquina 2: backend     Máquina 3: frontend
```

1. **Máquina 1** — `.env` com `PULSAR_ADVERTISED_ADDRESS=IP_DA_MAQUINA_1`; suba `docker-compose.middleware.yml`.
2. **Máquina 2** — `.env` com `PULSAR_URL=pulsar://IP_DA_MAQUINA_1:6650` e `PULSAR_ADMIN_URL=http://IP_DA_MAQUINA_1:8080` (e, de preferência, `POSTGRES_PASSWORD`); suba `docker-compose.backend.yml`.
3. **Máquina 3** — `.env` com `API_URL=http://IP_DA_MAQUINA_2:8000`; suba `docker-compose.frontend.yml`.

Acesse `http://IP_DA_MAQUINA_3:3000`. Os comandos são os mesmos das opções anteriores (`docker compose --env-file .env -f <arquivo> up --build -d`).

## Configuração por máquina

- **Retenção dos tópicos** (`PulsarTopics__*`): quem aplica é a API, então as variáveis vão no `.env` da máquina do **backend** (ou no único `.env`, na opção A). Os padrões já servem; o principal é `raw-opportunities` com 3 dias, para o preço anterior sobreviver ao fim de semana com a brapi (detalhes no README).
- **E-mail** (`SMTP_*`, `APP_URL`): vai no `.env` do **backend** (a API envia a confirmação; o notifier, os alertas). Sem `SMTP_*`, os e-mails ficam no Mailpit do backend (`http://IP_DA_MAQUINA_DO_BACKEND:8025`). `APP_URL` precisa ser o endereço da interface como o navegador a vê (`http://IP_DA_MAQUINA_DO_FRONTEND:3000`); com `localhost`, os links dos e-mails só funcionam na própria máquina.
- **`API_URL`** (frontend): só esquema, host e porta, sem `/` no fim (`http://IP_DA_MAQUINA_DO_BACKEND:8000`); pode ser IP ou nome. O nginx resolve o nome a cada requisição (cache de 10 s), então recriar ou mover a API não exige reiniciar o frontend.

## Por que o `advertisedAddress` importa

O cliente conecta em `PULSAR_URL`, mas o broker responde com o endereço que ele **anuncia**. Se anunciar `localhost` ou o nome interno do contêiner, outra máquina não consegue conectar. Por isso `PULSAR_ADVERTISED_ADDRESS` é obrigatório no compose do middleware. A imagem do Pulsar só lê essa variável através do `apply-config-from-env.py`, que o compose executa antes de iniciar o standalone (variáveis `PULSAR_PREFIX_*` são gravadas no `standalone.conf`).

## Verificação rápida

1. `docker compose ps` (ou `-f <arquivo> ps`): todos os serviços `healthy`.
2. Os logs de `ingestor`, `cep-worker` e `notifier` mostram `connected to Pulsar`; o do ingestor também mostra `Desired assets rebuilt` e, com assinaturas criadas, `Quote published`. Com alertas, o do notifier mostra uma linha por alerta (`Queued`, `EmailNotConfirmed`…) e `E-mail sent to user` a cada envio.
3. Abra o frontend: a tela "Entrar" aparece sem o aviso "A API ainda não respondeu" e, depois de entrar, o cabeçalho mostra "Ao vivo".
4. Teste de ponta a ponta pelo nginx (o mesmo caminho do navegador), com a pilha no ar:

   ```powershell
   ./scripts/e2e.ps1                                   # uma máquina
   ./scripts/e2e.ps1 -BaseUrl http://IP_DA_MAQUINA_DO_FRONTEND:3000
   ```

   O roteiro cadastra um usuário novo, cria uma assinatura de preço (`vale3.sa`, normalizado para VALE3, regra `gte` 70) e uma de padrão para VALE3. Depois simula 65, 75 e 76: só o 75 cruza o alvo e gera alerta. Por fim, confere o limite por usuário. Cada linha diz o resultado esperado. Acompanhe em paralelo com `docker compose logs -f ingestor cep-worker`: aparecem `Started polling VALE3`, as linhas `Quote published` e, quando o simulador faz 3 quedas seguidas, `CEP alert ... consecutive_drops`. Se o PowerShell bloquear o script, rode `powershell -ExecutionPolicy Bypass -File scripts/e2e.ps1`.

   Para os e-mails (com o SMTP no Mailpit, o padrão):

   ```powershell
   ./scripts/email-e2e.ps1                             # uma máquina
   ./scripts/email-e2e.ps1 -BaseUrl http://IP_DA_MAQUINA_DO_FRONTEND:3000 -MailUrl http://IP_DA_MAQUINA_DO_BACKEND:8025
   ```

   O roteiro cadastra um usuário novo, abre o link de confirmação que chegou no Mailpit, cria uma assinatura de preço (PETR4, `gte` 50), simula 45 e 55 e mostra o e-mail de alerta (texto e HTML). Os e-mails também aparecem em http://localhost:8025.
5. Veja os alertas de preço (um por assinatura que cruzou; Ctrl+C para sair) e os logs das Functions:

   ```powershell
   docker compose exec pulsar bin/pulsar-client consume -s inspect -m NonDurable -p Earliest -n 0 persistent://public/default/alerts-price
   docker compose exec pulsar bin/pulsar-client consume -s inspect -m NonDurable -p Earliest -n 0 persistent://public/default/function-logs
   docker compose exec pulsar curl -s localhost:8080/admin/v3/functions/public/default   # Functions implantadas
   ```

   Na opção de várias máquinas, rode esses comandos na máquina do middleware, com `-f docker-compose.middleware.yml`.

## Problemas comuns

- **Worker `unhealthy` ou sem conectar:** `PULSAR_URL` errado, porta 6650 bloqueada, ou `PULSAR_ADVERTISED_ADDRESS` apontando para `localhost`.
- **`set PULSAR_URL in .env`:** o compose do backend exige as variáveis; confira se passou `--env-file .env`.
- **Frontend mostra API indisponível:** confira `API_URL` e se a porta 8000 da máquina do backend está acessível a partir da máquina do frontend.
- **Assinatura de preço sem alerta:** confira se a Function está rodando (`.../functions/public/default/price-<id>/status`, campo `numRunning`) e procure `Price Functions` ou `Could not deploy` no log da API. Uma Function recém-criada leva alguns segundos para começar a ler cotações.
