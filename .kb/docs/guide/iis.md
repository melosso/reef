---
title: IIS reverse proxy
description: "Publish the Reef API and webhooks through IIS"
---

# IIS reverse proxy

This setup publishes `/api`, `/health` and `/webhooks/workflows`. Every other path, including the web UI and `/mcp`, returns an error.

You need IIS with the URL Rewrite and Static Content features, and administrator rights. Create an IIS site with its own folder, such as `C:\Apps\Reef Proxy`, and run the scripts in that folder.

## 1. Install ARR

```powershell
$arrUrl = "https://download.microsoft.com/download/E/9/8/E9849D6A-020E-47E4-9FD0-A023E99B54EB/requestRouter_amd64.msi"
$arrInstaller = "$env:TEMP\arr_installer.msi"

Invoke-WebRequest -Uri $arrUrl -OutFile $arrInstaller
Start-Process msiexec.exe -ArgumentList "/i", $arrInstaller, "/quiet", "/norestart" -Wait
iisreset
```

See [Application Request Routing](https://www.iis.net/downloads/microsoft/application-request-routing) for other versions.

## 2. Enable the proxy

```powershell
Import-Module WebAdministration
$apphost = 'MACHINE/WEBROOT/APPHOST'
Set-WebConfigurationProperty -PSPath $apphost -Filter "system.webServer/proxy" -Name "enabled" -Value "True"

$filter = "system.webServer/rewrite/allowedServerVariables"
foreach ($name in 'HTTP_X_ORIGINAL_HOST', 'HTTP_X_FORWARDED_FOR', 'HTTP_X_FORWARDED_PROTO') {
    if (-not (Get-WebConfigurationProperty -PSPath $apphost -Filter "$filter/add[@name='$name']" -Name "name")) {
        Add-WebConfigurationProperty -PSPath $apphost -Filter $filter -Name "." -Value @{ name = $name }
    }
}
```

## 3. Create the error response

```powershell
'{"error":"Authentication required","success":false}' | Out-File -Encoding ascii error401.json
```

## 4. Create web.config

Save the following as `web.config` in the same folder:

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <system.webServer>

    <!-- Enable ARR proxy -->
    <proxy enabled="true" preserveHostHeader="true" reverseRewriteHostInResponseHeaders="false" />

    <rewrite>
      <rewriteMaps>
        <rewriteMap name="ForwardedProto" defaultValue="http">
          <add key="on" value="https" />
        </rewriteMap>
      </rewriteMaps>

      <rules>

        <!-- Optional: redirect /api to /api/ -->
        <rule name="ForceAPITrailingSlash" stopProcessing="true">
          <match url="^api$" />
          <action type="Redirect" url="/api/" redirectType="Permanent" />
        </rule>

        <!-- Proxy /health -->
        <rule name="ProxyHealth" stopProcessing="true">
          <match url="^health$" />
          <action type="Rewrite" url="http://localhost:8085/health" />
          <serverVariables>
            <set name="HTTP_X_ORIGINAL_HOST" value="{HTTP_HOST}" />
            <set name="HTTP_X_FORWARDED_FOR" value="{REMOTE_ADDR}" />
            <set name="HTTP_X_FORWARDED_PROTO" value="{ForwardedProto:{HTTPS}}" />
          </serverVariables>
        </rule>

        <!-- Proxy /api and /api/... -->
        <rule name="ProxyAPI" stopProcessing="true">
          <match url="^api(/.*)?$" />
          <action type="Rewrite" url="http://localhost:8085/api{R:1}" />
          <serverVariables>
            <set name="HTTP_X_ORIGINAL_HOST" value="{HTTP_HOST}" />
            <set name="HTTP_X_FORWARDED_FOR" value="{REMOTE_ADDR}" />
            <set name="HTTP_X_FORWARDED_PROTO" value="{ForwardedProto:{HTTPS}}" />
          </serverVariables>
        </rule>

        <!-- Proxy workflow webhooks, the token in the URL grants access -->
        <rule name="ProxyWebhooks" stopProcessing="true">
          <match url="^webhooks/workflows/.+$" />
          <action type="Rewrite" url="http://localhost:8085/{R:0}" />
          <serverVariables>
            <set name="HTTP_X_ORIGINAL_HOST" value="{HTTP_HOST}" />
            <set name="HTTP_X_FORWARDED_FOR" value="{REMOTE_ADDR}" />
            <set name="HTTP_X_FORWARDED_PROTO" value="{ForwardedProto:{HTTPS}}" />
          </serverVariables>
        </rule>

        <!-- Block all other requests and serve JSON -->
        <rule name="BlockOther" stopProcessing="true">
          <match url=".*" />
          <conditions>
            <add input="{REQUEST_URI}" pattern="^/health" negate="true" />
            <add input="{REQUEST_URI}" pattern="^/api" negate="true" />
            <add input="{REQUEST_URI}" pattern="^/webhooks/workflows/" negate="true" />
          </conditions>
          <action type="Rewrite" url="/error401.json" />
        </rule>

      </rules>
    </rewrite>

    <!-- Security headers -->
    <httpProtocol>
      <customHeaders>
        <remove name="X-Powered-By" />
        <remove name="X-Content-Type-Options" />
        <remove name="X-Frame-Options" />
        <remove name="Strict-Transport-Security" />
        <remove name="Referrer-Policy" />
        <remove name="Permissions-Policy" />
        <remove name="Content-Security-Policy" />

        <add name="X-Content-Type-Options" value="nosniff" />
        <add name="X-Frame-Options" value="DENY" />
        <add name="Strict-Transport-Security" value="max-age=31536000; includeSubDomains; preload" />
        <add name="Referrer-Policy" value="strict-origin-when-cross-origin" />
        <add name="Permissions-Policy" value="geolocation=(), camera=(), microphone=(), payment=()" />
        <add name="Content-Security-Policy" 
             value="default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'; img-src 'self'; script-src 'self'; style-src 'self'; connect-src 'self' http://localhost:8085; manifest-src 'self'; font-src 'self';" />
      </customHeaders>
    </httpProtocol>

  </system.webServer>
</configuration>
```

> [!IMPORTANT]
> Anyone with the URL of a workflow webhook can start that workflow. Remove the `ProxyWebhooks` rule if you do not use webhooks from outside your network.

To publish the MCP server, copy the `ProxyWebhooks` rule, give it a new name and set its pattern to `^mcp(/.*)?$`. Add `^/mcp` to the conditions of the `BlockOther` rule.

## 5. Configure Reef

Add the proxy address to `.env` and restart Reef. For IIS on the same server:

```ini
KNOWN_PROXIES=127.0.0.1,::1
```

See [Configuration](/guide/configuration) for the other proxy settings.

## 6. Test

```powershell
Invoke-WebRequest https://reef.example.com/health
Invoke-WebRequest https://reef.example.com/other
```

The first request returns the status of Reef. The second returns `error401.json`.
