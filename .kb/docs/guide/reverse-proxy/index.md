---
title: Reverse proxies
description: Publish selected Reef routes over HTTPS with IIS, Nginx, Caddy or Apache.
---

# Reverse proxies

Keep the Reef editor on your private network. Use a reverse proxy to receive HTTPS requests and forward selected paths to Reef on `127.0.0.1:8085`.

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

The examples use a dedicated hostname, `reef.example.com`. Replace it with your own hostname everywhere. The proxy runs on the Reef host and receives traffic directly from clients.

| Path | Behavior |
|---|---|
| `/health` | Returns Reef's health status |
| `/api` and `/api/…` | Forwards the entire API, including sign-in and admin routes |
| `/webhooks/workflows/…` | Accepts [workflow webhooks](/workflows/triggers#receive-a-webhook) |
| Everything else, including `/` and `/mcp` | Returns `404` |

> [!IMPORTANT]
> Remove unused paths before publishing. For a webhook-only site, keep just the webhook path. Anyone with a valid webhook URL can start that workflow. Keep tokens out of access logs and support tickets.

## Configure Reef

Keep port 8085 behind a firewall or use the loopback binding in the [Docker Compose guide](/guide/install/docker). Point DNS at the proxy and allow HTTPS on port 443.

For a native Reef process with a proxy on the same host, add the following setting and restart Reef.

```ini [.env]
KNOWN_PROXIES=127.0.0.1
```

For Docker or a separate host, use the proxy address **as Reef sees it**. A container may see a bridge gateway. Use `KNOWN_NETWORKS` only for a dedicated proxy network in CIDR notation. Recreate the container after changing its environment.

The proxy must replace incoming forwarding headers with values it knows.

| Header | Value |
|---|---|
| `X-Forwarded-For` | Client IP address |
| `X-Forwarded-Proto` | `https` |
| `X-Forwarded-Host` | Public hostname |

Reef ignores these headers from untrusted peers. If every request appears to come from the proxy, failed sign-ins from different clients can count toward the same lockout.

## Browser origins and HTTPS

Reef accepts its own origin when the forwarded scheme and host match. If a browser app calls Reef from another origin, add that app's exact origin to `CORS_ORIGIN`, for example `https://portal.example.com`. Separate multiple origins with commas. A server sending a webhook does not need a browser origin.

Reef sends HSTS for 30 days over HTTPS outside Development, excluding loopback hosts. Set `HSTS_ENABLED=false` if the proxy manages HSTS. Keep a single Content Security Policy on responses.

## Verify the routes

Run these checks against the public hostname. For the examples as written, expect a healthy response on the first request and `404` on the other two.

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

From a different machine, confirm that port 8085 is unreachable. If you publish the API, use a read-only key to [list workflows](/api/workflows).
