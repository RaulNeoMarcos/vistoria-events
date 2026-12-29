# Vistoria Events

[![Integration](https://github.com/RaulNeoMarcos/vistoria-events/actions/workflows/integration.yml/badge.svg)](https://github.com/RaulNeoMarcos/vistoria-events/actions/workflows/integration.yml)

**Como impedir que uma entrega repetida altere a data de conclusão de uma vistoria?** Este laboratório independente usa dois processos .NET 10, uma fila durável do RabbitMQ e uma gravação condicional no Redis. Os identificadores são fictícios. Não há dependência do Chave Viva.

```mermaid
flowchart LR
  A[API] -->|Publica ID| Q[RabbitMQ]
  Q -->|Entrega| W[Worker]
  W -->|SET NX| R[(Redis)]
  A -->|Consulta| R
```

## Experimente em dois minutos após o build

Com Docker Compose v2, na raiz do repositório, execute em Bash:

```bash
docker compose up -d --build
docker compose logs -f worker
```

Quando o worker estiver pronto, abra outro terminal na mesma pasta. Envie a mesma conclusão duas vezes.

```bash
url=http://localhost:5080/inspections/173aa378-41ca-4964-b6e0-7bd839e120bf
curl -i -X POST "$url/complete"
curl -i -X POST "$url/complete"
curl -i "$url"
```

Cada POST válido retorna **202** depois da confirmação do broker. O GET pode retornar **404** até o processamento, ou se o ID nunca existiu. Após a gravação, retorna **200** com o ID e o horário UTC da primeira gravação. No log, procure por `created` e `duplicate`. Use outro GUID para repetir com uma chave nova.

## Teste de integração

Em Linux ou WSL, rode `bash test.sh` com os serviços ativos. O teste gera um GUID, verifica a ausência inicial, rejeita o GUID vazio e verifica duas publicações, uma criação e uma duplicata. O [workflow](.github/workflows/integration.yml) executa o mesmo cenário em um ambiente descartável. Encerre com `docker compose down`. Os volumes preservam o estado.

## Decisões e limites

- **Falha entre escrita e confirmação.** O consumidor confirma a mensagem somente depois do Redis. Se cair nesse intervalo, uma nova entrega encontra a chave existente. A operação atômica evita a corrida entre consultar e gravar.
- **Unidade de idempotência.** Uma conclusão por vistoria, sem expiração. Para reabertura, seria preciso versionar a vistoria. Se a chave for perdida, perde-se também a deduplicação.
- **Indisponibilidade.** Em erro do Redis, o worker espera dois segundos e devolve a mensagem à fila. A repetição é ilimitada. IDs inválidos são descartados. Em produção, caberiam tentativas limitadas, fila de falhas e alertas.
- **Escala.** Um canal serializa as publicações por processo. Experimente `docker compose up -d --scale worker=2` e repita o teste. O Redis arbitra a escrita entre consumidores.
- **Escopo.** Demonstração local sem autenticação, com credenciais de desenvolvimento. A API escuta no loopback do host. Não há garantia de execução única de efeitos externos, como envio de e-mail.

[Implementação](Program.cs) · [Infraestrutura](compose.yaml) · [Teste](test.sh)
