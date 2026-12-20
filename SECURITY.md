# Security policy

Reef is self-hosted and built for private networks. Do not expose it to the internet.

## Supported versions

Security fixes are released for the latest version only.

## Report a vulnerability

Do not open a public issue. Use [private vulnerability reporting](https://github.com/melosso/reef/security/advisories/new). Include the version, the steps to reproduce, the impact and the relevant settings without secrets.

Reports are answered on a best-effort basis.

## In scope

- Access to data or actions without the required sign-in or role
- Exposure of stored credentials, API keys or webhook tokens
- Injection through workflow values, webhook bodies or imported files
- Malicious code in the repository, a release or the container image

## Out of scope

- Attacks that require access to the server, the database or the encryption key
- Queries, commands and scripts that an authorized user adds to a workflow
- Instances exposed to the internet against the installation guide
- Malware or extensions in the browser of a user
