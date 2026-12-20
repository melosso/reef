![Reef](.identity/banner.webp)

<p align="center">
  <a href="LICENSE"><img src="https://shieldcn.dev/badge/license-EUPL--1.2-003399.svg?logo=europeanunion&logoColor=fff&variant=branded" alt="License: EUPL-1.2"></a>
  <img src="https://shieldcn.dev/badge/.NET-11-512BD4.svg?logo=dotnet&logoColor=fff&variant=branded&brand=dotnet" alt=".NET 11">
  <a href="https://github.com/melosso/reef/commits/main"><img src="https://shieldcn.dev/github/last-commit/melosso/reef.svg?label=last%20commit&variant=branded" alt="Last commit"></a>
  <a href="https://github.com/melosso/reef/releases"><img src="https://shieldcn.dev/github/release/melosso/reef.svg?label=release&variant=branded" alt="Latest release"></a>
</p>

Reef is a low-code, API-first integration platform. Build workflows on a canvas that read from databases, files and APIs, transform the rows, and deliver them to files, email, databases and HTTP endpoints.

- [Install](https://melosso.github.io/reef/guide/install/): Docker, Linux or Windows Server
- [First workflow](https://melosso.github.io/reef/guide/getting-started/): sign in and run a workflow

> [!WARNING]
> Reef has no stable release yet. While stable for production use, expect breaking changes during updates. Read [Migrations](https://melosso.github.io/reef/guide/migrations/) if you upgrade from v0.5 database.

## Example

This workflow selects the ERP orders in stock, writes one UBL despatch advice per customer, and updates the orders and stock.

![ERP order to despatch workflow in Reef](.github/images/example-erp.webp)

## License

Reef is licensed under the **EUPL 1.2**. Commercial use, modification and distribution are permitted. Distributed modifications are released under EUPL-compatible terms. See [LICENSE](LICENSE).

## Contributing

Submit issues and pull requests with the provided templates.
