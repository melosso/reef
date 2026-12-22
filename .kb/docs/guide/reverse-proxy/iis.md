---
title: IIS reverse proxy
description: "Publish the Reef API and webhooks through IIS"
---

# IIS reverse proxy

Start with [the shared Reef settings](/guide/reverse-proxy#configure-reef). Use an administrator account and a dedicated IIS site with its own folder, such as `C:\Apps\Reef Proxy`.

## Install and enable ARR

Install [URL Rewrite](https://www.iis.net/downloads/microsoft/url-rewrite) and [Application Request Routing](https://www.iis.net/downloads/microsoft/application-request-routing). Run the following in elevated Windows PowerShell to enable proxying and allow the site rules to set the three forwarded headers. These permissions apply to the IIS server.

```powershell
Import-Module WebAdministration
$apphost = 'MACHINE/WEBROOT/APPHOST'
Set-WebConfigurationProperty -PSPath $apphost -Filter "system.webServer/proxy" -Name "enabled" -Value "True"

$filter = "system.webServer/rewrite/allowedServerVariables"
foreach ($name in 'HTTP_X_FORWARDED_HOST', 'HTTP_X_FORWARDED_FOR', 'HTTP_X_FORWARDED_PROTO') {
    if (-not (Get-WebConfigurationProperty -PSPath $apphost -Filter "$filter/add[@name='$name']" -Name "name")) {
        Add-WebConfigurationProperty -PSPath $apphost -Filter $filter -Name "." -Value @{ name = $name }
    }
}
```

## Configure the site

Bind a valid certificate to `reef.example.com` on port 443, enable **Require SSL** and remove the public HTTP binding. Save the following file in the site folder.

```xml [web.config]
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <system.webServer>
    <rewrite>
      <rules>
        <rule name="ProxyReef" stopProcessing="true">
          <match url="^(health|api(/.*)?|webhooks/workflows/.+)$" />
          <serverVariables>
            <set name="HTTP_X_FORWARDED_HOST" value="reef.example.com" />
            <set name="HTTP_X_FORWARDED_FOR" value="{REMOTE_ADDR}" />
            <set name="HTTP_X_FORWARDED_PROTO" value="https" />
          </serverVariables>
          <action type="Rewrite" url="http://127.0.0.1:8085/{R:0}" />
        </rule>
        <rule name="BlockOther" stopProcessing="true">
          <match url=".*" />
          <action type="CustomResponse" statusCode="404" statusReason="Not Found" statusDescription="Not Found" />
        </rule>
      </rules>
    </rewrite>
    <httpProtocol>
      <customHeaders>
        <remove name="X-Powered-By" />
        <remove name="X-Content-Type-Options" />
        <remove name="X-Frame-Options" />
        <remove name="Strict-Transport-Security" />
        <remove name="Referrer-Policy" />
        <remove name="Permissions-Policy" />
        <remove name="Content-Security-Policy" />
      </customHeaders>
    </httpProtocol>

  </system.webServer>
</configuration>
```

IIS matches paths without the leading slash. For webhooks alone, change the match expression to `^webhooks/workflows/.+$`. To allow [MCP clients](/integrations/mcp) on a trusted network, add `|mcp` before the final `)$` in the original expression.

## Verify IIS

Run the [Windows route checks](/guide/reverse-proxy#verify-the-routes). If IIS returns `500.19`, check that URL Rewrite is installed and the section is unlocked. For a server variable error, check the allowed variables at server level.

See Microsoft's [ARR and URL Rewrite guide](https://learn.microsoft.com/en-us/iis/extensions/url-rewrite-module/reverse-proxy-with-url-rewrite-v2-and-application-request-routing).
