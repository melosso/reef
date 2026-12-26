---
title: Windows Server
description: Install and start the Reef Windows service.
---

# Windows Server

Download `Reef-<tag>-win-x64.zip` or `Reef-<tag>-win-arm64.zip` for your processor from [Releases](https://github.com/melosso/reef/releases) and extract it. Open PowerShell as Administrator in the Reef folder.

## Install the ASP.NET Core 11 runtime

```powershell
winget install --id Microsoft.DotNet.AspNetCore.11 -e
```

## Set the encryption key

Run this once for a new installation. Back up the value.

```powershell
if ([Environment]::GetEnvironmentVariable("REEF_ENCRYPTION_KEY", "Machine")) { throw "REEF_ENCRYPTION_KEY already exists" }
$bytes = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
[Environment]::SetEnvironmentVariable("REEF_ENCRYPTION_KEY", [Convert]::ToBase64String($bytes), "Machine")
```

## Install and start the service

```powershell
.\Reef.bat install
.\Reef.bat start
.\Reef.bat status
```

Open `http://localhost:8085` on the server and sign in with the credentials in `Reef.db.bootstrap`. The file requires an administrator account.

Next: [first workflow](/guide/getting-started) or [configuration](/guide/configuration).
