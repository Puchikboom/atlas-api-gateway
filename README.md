# Atlas API Gateway

An original local ASP.NET Core 8 and Redis 7 gateway prototype: fixed-route reverse proxy, distributed global request quota, bounded upstream response, typed JSON boundary, explicit failure responses.

```mermaid
flowchart LR
 A[Local client] --> B[ASP.NET Core gateway]
 B --> C[(Redis atomic quota)]
 C --> D[Fixed catalog route]
 D --> E[Local synthetic upstream]
 D --> F[502 / 504 on failure]
 C --> G[429 or 503]
```

## Run

Requires .NET 8 SDK, Python 3 and a dedicated local Redis instance on port 6379.

```bash
python tests/upstream.py
# second terminal
dotnet run --project backend/AtlasGateway.csproj
# third terminal (fresh Redis fixture)
python tests/integration.py
```

`GET http://127.0.0.1:5090/api/catalog` forwards to a fixed localhost service. Five requests per ten-second fixed window are shared by gateway instances using one Redis key. A Lua script atomically increments the counter and sets expiry. Subsequent requests receive 429 plus Retry-After; Redis errors fail closed with 503. No user-defined destination or forwarded credentials. Redirects are disabled.

CI provisions disposable Redis, compiles the gateway, starts a synthetic upstream and verifies concurrent quota enforcement and reset. It is not a throughput SLA.

## Scope

Local-only demo, not a production API gateway. Fixed window permits boundary bursts. Global quota is not user-specific. No authentication, authorization, TLS termination, Redis auth configuration, health dependency probes, caching, tracing or multi-route registry. Use a dedicated Redis instance; key namespace is shared by all running demo gateways. Gateway and fixture bind to loopback. Never expose the demo publicly.
