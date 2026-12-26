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

Replace the hostname and both certificate paths. Unmatched requests return `404`.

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

## Enable and verify

```sh
sudo a2ensite reef.conf
sudo apache2ctl configtest && sudo systemctl reload apache2
```

Run the [route checks](/guide/reverse-proxy#verify-the-routes). If another site answers, run `sudo apache2ctl -S` to list the virtual hosts. For a `503`, check that Reef runs and read `/var/log/apache2/error.log`.
