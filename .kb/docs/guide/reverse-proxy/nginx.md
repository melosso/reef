---
title: Nginx reverse proxy
description: Publish selected Reef routes from an HTTPS server block on Debian or Ubuntu.
---

# Nginx reverse proxy

Apply the [shared Reef settings](/guide/reverse-proxy#configure-reef) first. On Debian or Ubuntu, install Nginx and obtain a certificate for your hostname.

```sh
sudo apt update
sudo apt install nginx
```

## Configure the server

Replace the hostname and both certificate paths. The final location returns `404` for the editor and every path outside the allowed routes.

```nginx [/etc/nginx/sites-available/reef]
server {
    listen 443 ssl;
    server_name reef.example.com;

    ssl_certificate /etc/ssl/reef/fullchain.pem;
    ssl_certificate_key /etc/ssl/reef/privkey.pem;

    location ~ ^/(health|api(/.*)?|webhooks/workflows/.+)$ {
        proxy_set_header Host reef.example.com;
        proxy_set_header X-Forwarded-Host reef.example.com;
        proxy_set_header X-Forwarded-For $remote_addr;
        proxy_set_header X-Forwarded-Proto https;
        proxy_pass http://127.0.0.1:8085;
    }

    location / {
        return 404;
    }
}
```

## Enable and verify

```sh
sudo ln -s /etc/nginx/sites-available/reef /etc/nginx/sites-enabled/reef
sudo nginx -t && sudo systemctl reload nginx
```

Run the [route checks](/guide/reverse-proxy#verify-the-routes). For a `502`, run `curl -i http://127.0.0.1:8085/health` on the proxy host and inspect `/var/log/nginx/error.log`.

::: details Nginx rejects a webhook upload with 413
Check the request size against Nginx's [client_max_body_size](https://nginx.org/en/docs/http/ngx_http_core_module.html#client_max_body_size). Set a limit appropriate for the files you accept and retest the configuration.
:::

See the [Nginx proxy module reference](https://nginx.org/en/docs/http/ngx_http_proxy_module.html#proxy_pass) for upstream settings.
