========================================
              REEF
========================================

Low-code, API-first integration platform for .NET 11.

PREREQUISITES
=============

** REQUIRED: .NET 11.0 Runtime **
Download from: https://dotnet.microsoft.com/download/dotnet/11.0
Install "ASP.NET Core Runtime 11.0.x" for your Windows architecture

CONFIGURATION
=============

Required setting, in a .env file next to Reef.exe:

  ENCRYPTION_KEY      Encrypts stored secrets. Reef does not start without it.

Optional:

  LISTEN_PORT         Port of the web UI and API (default: 8085)
  DATABASE_PATH       SQLite database file (default: Reef.db)

Environment variables with the same names take precedence over .env.

QUICK START
===========

1. TEST MODE (Recommended First)
   Run: Reef.bat test
   Open: http://localhost:8085
   Stop: Press Ctrl+C

2. INSTALL AS WINDOWS SERVICE
   Run as Administrator: Reef.bat install
   Start service: Reef.bat start

3. SIGN IN
   Open Reef.db.bootstrap as Administrator for the username and password.
   If DATABASE_PATH is set, append .bootstrap to that path.
   Reef removes the file when you change the password.

SERVICE MANAGEMENT
==================

Reef.bat commands:
  install   - Install Windows service (requires Admin)
  start     - Start the service
  stop      - Stop the service
  restart   - Restart the service
  status    - Show status and recent logs
  uninstall - Remove Windows service (requires Admin)
  test      - Run in console mode

FOLDER STRUCTURE
================

exports/     - Exported files
log/         - Application logs
.core/       - Encryption keys (DO NOT DELETE)
license/     - License information
Reef.db      - SQLite database (default)

TROUBLESHOOTING
===============

Service won't start:
1. Run: Reef.bat test (check console errors)
2. Check logs in: log/
3. Ensure ENCRYPTION_KEY is set and port 8085 is available

SECURITY NOTES
==============

- Do not expose Reef to the internet
- Use HTTPS in production (reverse proxy recommended)
- Back up Reef.db, the .core/ folder and the encryption key

DOCUMENTATION
=============

https://melosso.github.io/reef/

LICENSE
=======

EUPL 1.2
See license/LICENSE.txt

SUPPORT
=======

Issues: https://github.com/melosso/reef/issues
