> **STATUS: ZASTARJELO / ARHIVSKI DOKUMENT.**  
> Ovaj šablon za nezavisne mikroservise po poddomenama (`*.biztools.ba`) je **zamijenjen** novom **BizTools OS** arhitekturom (modularni monolit na jedinstvenoj domeni `https://biztools.ba/<modul>`).  
> Za sav novi razvoj koristiti isključivo:
> - [`00_Specifikacija_BizTools_OS.md`](./00_Specifikacija_BizTools_OS.md)
> - [`01_Roadmap.md`](./01_Roadmap.md)
> - [`02_Pravila_Programiranja.md`](./02_Pravila_Programiranja.md)
> - [`SKILL.md`](./SKILL.md)

---

# Šablon za dodavanje novog nezavisnog alata (`*.biztools.ba`)

Ovaj vodič opisuje standardnu strukturu za svaki budući samostalni mikro-servis u BizTools ekosistemu (npr. `bilans.biztools.ba`, `erp.biztools.ba`).

---

## 1. Struktura direktorija na serveru i u repozitoriju

- Repozitorij: zaseban repo (npr. `biztools-bilans`, `biztools-erp`)
- Putanja na Contabo serveru: `/opt/biztools/<naziv-alata>` (npr. `/opt/biztools/bilans`)
- Mreža: isključivo eksterna Docker mreža `web_proxy` (bez mapiranja portova na host!)

---

## 2. Multi-stage non-root `Dockerfile`

Primjer za statičku / frontend aplikaciju (Node build + `nginx-unprivileged`):

```dockerfile
# Stage 1: Build
FROM node:22-alpine AS builder
WORKDIR /app
COPY package*.json ./
RUN npm ci --no-audit --no-fund
COPY . .
RUN npm run build

# Stage 2: Runtime (non-root)
FROM nginxinc/nginx-unprivileged:1.27-alpine
COPY --chown=101:101 nginx.conf /etc/nginx/conf.d/default.conf
COPY --chown=101:101 --from=builder /app/dist /usr/share/nginx/html

USER 101
EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=3s --start-period=5s --retries=3 \
  CMD wget -qO- http://127.0.0.1:8080/health || exit 1
```

> Za backend servise (npr. Python/FastAPI ili Node.js API): koristite namjenski non-root korisnik (`USER 1001` / `adduser -D -u 1001 appuser`), eksplicitni `EXPOSE`, i obaveznu `/health` rutu koja vraća HTTP `200`.

---

## 3. `docker-compose.yml` (bez host portova na `web_proxy`)

```yaml
services:
  biztools-bilans:
    build: .
    container_name: biztools-bilans
    restart: unless-stopped
    env_file:
      - .env
    networks:
      - web_proxy

networks:
  web_proxy:
    external: true
```

---

## 4. `/health` ruta u `nginx.conf` (ili backend aplikaciji)

```nginx
server {
    listen 8080;
    server_name _;
    server_tokens off;

    add_header X-Content-Type-Options "nosniff" always;
    add_header X-Frame-Options "SAMEORIGIN" always;
    add_header Referrer-Policy "strict-origin-when-cross-origin" always;

    location = /health {
        access_log off;
        default_type text/plain;
        return 200 "OK\n";
    }

    location / {
        root /usr/share/nginx/html;
        index index.html;
        try_files $uri $uri/ /index.html;
    }
}
```

---

## 5. Caddy blok i reload bez downtime-a

Dodajte blok u Caddyfile (`/opt/caddy/Caddyfile` ili konfiguraciju koju koristi `caddy-proxy`):

```caddyfile
bilans.biztools.ba {
    encode gzip zstd
    reverse_proxy biztools-bilans:8080
}
```

Zatim primijenite izmjenu bez prekida rada ostalih servisa:

```bash
docker exec -w /etc/caddy caddy-proxy caddy validate --config /etc/caddy/Caddyfile
docker exec -w /etc/caddy caddy-proxy caddy reload
```

---

## 6. Git-to-Server CI/CD (`.github/workflows/deploy.yml`)

```yaml
name: Deploy Tool

on:
  push:
    branches:
      - main
  workflow_dispatch:

jobs:
  deploy:
    runs-on: ubuntu-latest
    steps:
      - name: Deploy to Contabo via SSH
        env:
          CONTABO_HOST: ${{ secrets.CONTABO_HOST }}
          CONTABO_USER: ${{ secrets.CONTABO_USER }}
          CONTABO_SSH_KEY: ${{ secrets.CONTABO_SSH_KEY }}
        run: |
          set -euo pipefail
          mkdir -p ~/.ssh
          chmod 700 ~/.ssh
          printf '%s\n' "$CONTABO_SSH_KEY" > ~/.ssh/contabo_deploy
          chmod 600 ~/.ssh/contabo_deploy
          ssh-keyscan -H "$CONTABO_HOST" >> ~/.ssh/known_hosts

          ssh -i ~/.ssh/contabo_deploy -o BatchMode=yes "$CONTABO_USER@$CONTABO_HOST" bash -s <<'EOF'
            set -euo pipefail
            cd /opt/biztools/bilans
            git pull --ff-only origin main
            docker compose up -d --build
            docker image prune -f
          EOF

      - name: Verify live endpoints
        run: |
          set -euo pipefail
          sleep 5
          curl -fsS https://bilans.biztools.ba/health
          curl -fsS -o /dev/null https://bilans.biztools.ba/
```
