# Demo data

Fills a demo database in `data/demo` with sample workflows. Requires internet access and free ports 8085 and 8086.

```bash
dotnet run .contrib/SeedWorkflows.cs              # reset the demo data
dotnet run .contrib/SeedWorkflows.cs -- --serve   # run the demo on http://127.0.0.1:8085
dotnet run .contrib/SeedWorkflows.cs -- --stress 3 # stress the workflows in a temp folder
```

`--stress` uses a temporary copy and port 8096. Each round interrupts the sample shop API during a run and runs again. It prints the duplicate and missing order notes per error setting and exits with 1 if **Fail** or **ErrorOutput** lost or repeated a note.
