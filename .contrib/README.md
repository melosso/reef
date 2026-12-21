# Demo data

Fills a demo database in `data/demo` with sample workflows. Needs ports 8085 and 8086 free, so stop Reef first. This requires internet access.

```bash
dotnet run .contrib/SeedWorkflows.cs              # reset the demo data
dotnet run .contrib/SeedWorkflows.cs -- --serve   # run the demo on http://127.0.0.1:8085
dotnet run .contrib/SeedWorkflows.cs -- --stress 3 # stress the workflows in a temp folder
```

Stress seeds a throwaway copy and uses port 8096, so it runs next to a demo server. Each round cuts the mock shop API off partway through a run, then runs again. It prints one JSON line with duplicate and missing order notes per error setting, and exits with 1 when Fail or ErrorOutput lost or repeated a note. Continue accepts lost notes, so its count is informational.

The other files here are part of the seed and are only invoked from said script.
