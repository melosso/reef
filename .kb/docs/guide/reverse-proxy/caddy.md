---
title: Caddy reverse proxy
description: Use automatic HTTPS for selected Reef routes with a Caddyfile.
---

# Caddy reverse proxy

Apply the [shared Reef settings](/guide/reverse-proxy#configure-reef). Point your public hostname at the server and allow inbound traffic on ports 80 and 443 for [automatic HTTPS](https://caddyserver.com/docs/automatic-https).

## Install Caddy

On Debian or Ubuntu, [add Caddy's package repository](https://caddyserver.com/docs/install#debian-ubuntu-raspbian) and install the service.

```sh
sudo apt install caddy
```

## Configure the site

Use this block for a dedicated site. If Caddy already serves other domains, keep their blocks. Replace `reef.example.com` with your hostname.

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

Caddy's [reverse proxy](https://caddyserver.com/docs/caddyfile/directives/reverse_proxy#defaults) supplies the three forwarded headers by default. Keep the path intact so Reef receives the full API or webhook URL.

## Validate and verify

```sh
sudo caddy validate --config /etc/caddy/Caddyfile && sudo systemctl reload caddy
```

Run the [route checks](/guide/reverse-proxy#verify-the-routes). If HTTPS fails, check `sudo journalctl -u caddy`. Confirm that DNS points to this host and that another web server has not claimed ports 80 or 443.
