# Demo data

Fills a demo database in `data/demo` with sample workflows. Needs ports 8085 and 8086 free, so stop Reef first. This requires internet access.

```bash
dotnet run .contrib/SeedWorkflows.cs              # reset the demo data
dotnet run .contrib/SeedWorkflows.cs -- --serve   # run the demo on http://127.0.0.1:8085
```

The other files here are part of the seed and are only invoked from said script.
