---
title: Reverse proxies
description: Publish selected Reef routes over HTTPS with IIS, Nginx, Caddy or Apache.
---

# Reverse proxies

A reverse proxy receives HTTPS requests and forwards selected paths to Reef on `127.0.0.1:8085`. Keep the editor on your private network.

::: cards 2
- [IIS](/guide/reverse-proxy/iis)
  Use URL Rewrite and Application Request Routing on Windows Server.
- [Nginx](/guide/reverse-proxy/nginx)
  Configure an HTTPS server block with an existing certificate.
- [Caddy](/guide/reverse-proxy/caddy)
  Let Caddy obtain and renew the certificate automatically.
- [Apache](/guide/reverse-proxy/apache)
  Route requests through a TLS virtual host with mod_proxy.
:::

## Choose what to publish

The examples use the hostname `reef.example.com` and a proxy on the Reef host.

| Path | Behavior |
|---|---|
| `/health` | Health status |
| `/api` and `/api/…` | The entire API, including sign-in and admin routes |
| `/webhooks/workflows/…` | [Workflow webhooks](/workflows/triggers#receive-a-webhook) |
| Everything else, including `/` and `/mcp` | Returns `404` |

> [!IMPORTANT]
> Remove the paths you do not use. Anyone with a webhook URL can start that workflow: keep these URLs out of access logs.

## Configure Reef

Block port 8085 in the firewall, or use the loopback binding from the [Docker Compose guide](/guide/install/docker). If the proxy runs on the same host, add this setting and restart Reef:

```ini [.env]
KNOWN_PROXIES=127.0.0.1
```

For Docker or a separate host, use the address from which the proxy connects to Reef. In Docker this can be the bridge gateway. `KNOWN_NETWORKS` accepts a network in CIDR notation.

The proxy must overwrite these headers. Reef ignores them from other addresses.

| Header | Value |
|---|---|
| `X-Forwarded-For` | Client IP address |
| `X-Forwarded-Proto` | `https` |
| `X-Forwarded-Host` | Public hostname |

Without a trusted proxy, all clients share one address and one sign-in lockout.

## Browser origins and HTTPS

If a browser app on another origin calls Reef, add that origin to `CORS_ORIGIN`, for example `https://portal.example.com`. Webhooks do not need this.

Reef sends HSTS over HTTPS. Set `HSTS_ENABLED=false` if the proxy sends it.

## Verify the routes

The first request returns the health status. The other two return `404`.

::: code-group
```sh [Linux and macOS]
curl -i https://reef.example.com/health
curl -i https://reef.example.com/
curl -i https://reef.example.com/mcp
```
```powershell [Windows]
curl.exe -i https://reef.example.com/health
curl.exe -i https://reef.example.com/
curl.exe -i https://reef.example.com/mcp
```
:::

Check from another machine that port 8085 is closed.
