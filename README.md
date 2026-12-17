![Reef](.identity/banner.webp)

<p align="center">
  <a href="LICENSE"><img src="https://shieldcn.dev/badge/license-EUPL--1.2-003399.svg?logo=europeanunion&logoColor=fff&variant=branded" alt="License: EUPL-1.2"></a>
  <img src="https://shieldcn.dev/badge/.NET-11-512BD4.svg?logo=dotnet&logoColor=fff&variant=branded&brand=dotnet" alt=".NET 11">
  <img src="https://shieldcn.dev/badge/database-SQLite-003B57.svg?logo=sqlite&logoColor=fff&variant=branded&brand=sqlite" alt="SQLite">
  <a href="https://github.com/melosso/reef/commits/main"><img src="https://shieldcn.dev/github/last-commit/melosso/reef.svg?label=last%20commit&variant=branded" alt="Last commit"></a>
  <a href="https://github.com/melosso/reef/releases"><img src="https://shieldcn.dev/github/release/melosso/reef.svg?label=release&variant=branded" alt="Latest release"></a>
  <a href="https://github.com/melosso/reef/stargazers"><img src="https://shieldcn.dev/github/stars/melosso/reef.svg?label=stars&variant=branded" alt="GitHub stars"></a>
</p>

# Reef

Meet Reef: a low-code web platform built to orchestrate your data workflows. Query databases, transform payloads, and deliver files to any destination from a single dashboard. Build workflows on a canvas: triggers, queries, transforms, loops and deliveries, with schedules and webhooks and no scripting required.

Reef automates data exports, integration pipelines, and background synchronizations all from an intuitive interface. Query databases using native SQL, transform outputs with optional Scriban templates, and generate raw data or formatted documents directly through your browser.

> **Warning!** Reef has not reached a stable release, yet. While stable for production use, expect breaking changes during updates.

![Reef workflow canvas with a query, transform and destination step](.github/images/screenshot.webp)

**Key Capabilities**

* **Database Connections**: Connect natively to PostgreSQL, MySQL, or SQL Server with reusable connections.
* **Formats & Documents**: Export directly to JSON, XML, CSV, or YAML, or generate paginated PDF and DOCX files for invoices and reports.
* **Destinations**: Deliver files to local storage, FTP/SFTP, AWS S3, Azure Blob, HTTP webhooks, SMB, or email.
* **Automation**: Trigger jobs via cron expressions, fixed time intervals, or incoming webhooks.
* **Security & Observability**: Includes credential encryption, JWT authentication, record validation, and complete execution history logging.

Set up low-code export workflows in minutes using standard database queries and clean, lightweight tools.

---

## Getting Started

The fastest way to get Reef running, is by using Docker:


### Docker Compose (Recommended)
```yaml
services:
  reef:
    container_name: reef
    image: ghcr.io/melosso/reef:latest
    ports:
      - "8085:8085"
    volumes:
      - reef_core:/app/.core
      - reef_logs:/app/log
      - reef_db:/app/data
      - ./exports:/app/exports
    environment:
      - ENCRYPTION_KEY=YourKeyHere
      - DATABASE_PATH=/app/data/Reef.db
      #- KNOWN_NETWORKS=172.16.0.0/12

volumes:
  reef_core:
  reef_logs:
  reef_db:
```
```bash
mkdir -p exports && docker compose up -d
```

Every setting under `Reef` in `appsettings.json` takes a short environment variable name, such as `DATABASE_PATH`, `JWT_SECRET_KEY` or `JOBS_MAX_CONCURRENT_JOBS`. A `REEF_` prefix (`REEF_DATABASE_PATH`) wins over the bare name, and lists such as `ALLOWED_ORIGINS` take comma separated values. `Reef__DatabasePath` style names still work and log a deprecation warning.

Behind a reverse proxy, set `KNOWN_PROXIES` (addresses) or `KNOWN_NETWORKS` (CIDR, such as `172.16.0.0/12` for Docker networks) so Reef reads the client address from `X-Forwarded-For`. Without them the header is ignored, which keeps sign-in throttling from being bypassed with a spoofed header.

Access at **http://localhost:8085**

The first start creates an admin account `admin-<random>@reef.local` with a one-time password (printed to the logs).

<summary>
<details>How to install on Windows</details>

**Windows Installation**

Download the latest release from Releases.

1. **Install .NET 11 Runtime:**
```powershell
   winget install --id Microsoft.DotNet.Runtime.10 -e
```

2. **Set encryption key:**
```powershell
   $bytes = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes); [Environment]::SetEnvironmentVariable("REEF_ENCRYPTION_KEY", [Convert]::ToBase64String($bytes), "Machine")
```

3. **Install service:**
```powershell
   .\Reef.bat install
   .\Reef.bat start
```

4. Open browser → **http://localhost:8085**

Sign in with the admin account from the first-start log. Reef asks for a new password at the first sign-in.

</summary>

---

## How It Works

Store database credentials once as a connection and reuse it in every workflow. A workflow starts from a manual, schedule or webhook trigger and runs its steps: query, fetch, parse, map, Smart Sync, split, template, if, switch, merge, loop, destination, email, write and command. Values in `{{ }}` read the current row and earlier steps, and in SQL they are sent as parameters.

<summary>
<details>Multiple destinations</details>

We support various destinations:

- **Local filesystem**: with date and workflow variables
- **FTP/SFTP**: with SSL and passive mode
- **Cloud storage**: AWS S3, Azure Blob
- **HTTP endpoints**: POST to REST APIs
- **SMB shares**: Windows network drives
- **E-mail**: various SMTP providers supported

</summary>

<summary>
<details>Custom Templates</details>

Use Scriban for advanced transformations. If you're interested in more examples, make sure to checkout our `Examples/` folder.

```scriban
{
  "export_date": "{{ date.now }}",
  "records": [
    {{~ for row in rows ~}}
    { "id": {{ row.ID }}, "name": "{{ row.Name }}" }
    {{~ end ~}}
  ]
}
```

</summary>

<summary>
<details>Document Generation</details>

Reef includes built-in document generation capabilities for creating professional PDF and DOCX documents directly from your query results:

**Features:**
- **PDF & DOCX Support**: Generate paginated documents with automatic page numbering
- **Multi-page Documents**: Headers and footers repeat on every page automatically
- **Scriban Data Binding**: Full template syntax support within documents
- **Flexible Layouts**: Control page size (A4/Letter/Legal), orientation, margins
- **Document Options**: Watermarks, custom page numbering formats

**Example Invoice Template:**

```liquid
{{! format: pdf }}
{{! pageSize: A4 }}
{{! orientation: Portrait }}

{{# header }}
<div style="text-align: center; font-weight: bold;">
  {{ .[0].company_name }}
</div>
{{/ header }}

{{# content }}
<h2>Invoice {{ .[0].invoice_number }}</h2>
<p>Date: {{ .[0].invoice_date }}</p>
<p>Customer: {{ .[0].customer_name }}</p>

<table>
  <tr><th>Description</th><th>Qty</th><th>Price</th><th>Total</th></tr>
  {{~ for line in . ~}}
  <tr>
    <td>{{ line.item_description }}</td>
    <td>{{ line.quantity }}</td>
    <td>{{ line.unit_price }}</td>
    <td>{{ line.line_total }}</td>
  </tr>
  {{~ end ~}}
</table>

<p><strong>Total: ${{ .[0].total_amount }}</strong></p>
{{/ content }}

{{# footer }}
<div style="text-align: center; font-size: 8pt;">
  Thank you for your business
</div>
{{/ footer }}
```

</summary>

<summary>
<details>Scheduling</details>

After creating a job, you can schedule it using various methods such as:

- **Cron:** `0 2 * * *` (daily at 02:00)
- **Interval:** Every 15 minutes
- **Webhooks:** Trigger via HTTP POST

</summary>

> [!IMPORTANT] 
> Since this application is built for local data orchistration, make sure to **never expose** Reef outside of your network. If you need to reach it from outside, expose only the `/api` routes and run them through Nginx or whatever reverse proxy you use. There's an IIS example in [web.config.md](web.config.md) if you need a starting point, though you'l likely have to tweak it for your setup.

## License

Please see the [license](LICENSE) file.

## Contributing

Contributions welcome! Please submit issues and pull requests, using the templates we provided.
