---
title: Apache reverse proxy
description: Publish selected Reef routes with an Apache HTTP Server 2.4 virtual host.
---

# Apache reverse proxy

Apply the [shared Reef settings](/guide/reverse-proxy#configure-reef) and obtain a TLS certificate for the hostname. These commands use Debian or Ubuntu.

## Install Apache and enable the modules

```sh
sudo apt update
sudo apt install apache2
sudo a2enmod ssl headers rewrite proxy proxy_http
```

## Configure the virtual host

Replace the hostname and both certificate paths. The rewrite rule sends unmatched requests to a local `404`. Keep `ProxyRequests Off` to disable forward proxying.

```apache [/etc/apache2/sites-available/reef.conf]
<VirtualHost *:443>
    ServerName reef.example.com
    SSLEngine on
    SSLCertificateFile /etc/ssl/reef/fullchain.pem
    SSLCertificateKeyFile /etc/ssl/reef/privkey.pem

    ProxyRequests Off
    ProxyAddHeaders Off
    RequestHeader set X-Forwarded-Host "reef.example.com"
    RequestHeader set X-Forwarded-For "expr=%{REMOTE_ADDR}"
    RequestHeader set X-Forwarded-Proto "https"

    RewriteEngine On
    RewriteRule !^/(health|api(/.*)?|webhooks/workflows/.+)$ - [R=404,L]
    ProxyPass / http://127.0.0.1:8085/
    ProxyPassReverse / http://127.0.0.1:8085/
</VirtualHost>
```

[ProxyAddHeaders](https://httpd.apache.org/docs/2.4/mod/mod_proxy.html#proxyaddheaders) is off because [RequestHeader](https://httpd.apache.org/docs/2.4/mod/mod_headers.html#requestheader) already sets the forwarding headers.

## Enable and verify

```sh
sudo a2ensite reef.conf
sudo apache2ctl configtest && sudo systemctl reload apache2
```

Run the [route checks](/guide/reverse-proxy#verify-the-routes). If you see another site's page, run `sudo apache2ctl -S` to check which virtual host handles the hostname on port 443. For a `503`, check Reef's local health endpoint and `/var/log/apache2/error.log`.
