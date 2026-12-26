---
title: Caddy reverse proxy
description: Use automatic HTTPS for selected Reef routes with a Caddyfile.
---

# Caddy reverse proxy

Apply the [shared Reef settings](/guide/reverse-proxy#configure-reef). Set the DNS record of the hostname to this server and open ports 80 and 443 for [automatic HTTPS](https://caddyserver.com/docs/automatic-https).

## Install Caddy

On Debian or Ubuntu, [add Caddy's package repository](https://caddyserver.com/docs/install#debian-ubuntu-raspbian) and install the service.

```sh
sudo apt install caddy
```

## Configure the site

Add this block and replace the hostname.

```caddyfile [/etc/caddy/Caddyfile]
reef.example.com {
    @reef path_regexp routes ^/(health|api(/.*)?|webhooks/workflows/.+)$
    handle @reef {
        reverse_proxy 127.0.0.1:8085
    }
    handle {
        respond 404
    }
}
```

Caddy sets the three forwarded headers by default.

## Validate and verify

```sh
sudo caddy validate --config /etc/caddy/Caddyfile && sudo systemctl reload caddy
```

Run the [route checks](/guide/reverse-proxy#verify-the-routes). If HTTPS fails, read `sudo journalctl -u caddy` and check the DNS record and ports 80 and 443.
