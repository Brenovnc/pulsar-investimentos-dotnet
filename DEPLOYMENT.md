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

## Por que o `advertisedAddress` importa

O cliente conecta em `PULSAR_URL`, mas o broker responde com o endereço que ele **anuncia**. Se anunciar `localhost` ou o nome interno do contêiner, outra máquina não consegue conectar. Por isso `PULSAR_ADVERTISED_ADDRESS` é obrigatório no compose do middleware. A imagem do Pulsar só lê essa variável através do `apply-config-from-env.py`, que o compose executa antes de iniciar o standalone (variáveis `PULSAR_PREFIX_*` são gravadas no `standalone.conf`).

## Verificação rápida

1. `docker compose ps` (ou `-f <arquivo> ps`): todos os serviços `healthy`.
2. Os logs de `ingestor`, `cep-worker` e `notifier` mostram `connected to Pulsar`.
3. Abra o frontend: a página provisória mostra "API: online".
4. Cadastro e assinaturas pela API: veja o relatório da fase / README.

## Problemas comuns

- **Worker `unhealthy` ou sem conectar:** `PULSAR_URL` errado, porta 6650 bloqueada, ou `PULSAR_ADVERTISED_ADDRESS` apontando para `localhost`.
- **`set PULSAR_URL in .env`:** o compose do backend exige as variáveis; confira se passou `--env-file .env`.
- **Frontend mostra API indisponível:** confira `API_URL` e se a porta 8000 da máquina do backend está acessível a partir da máquina do frontend.
