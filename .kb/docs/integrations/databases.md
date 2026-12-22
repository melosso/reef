---
title: Databases
description: Read a table with SQL and export only new or changed records.
---

# Databases

::: info Connecting your first database?

1. Open **Connections** on the overview and add your database.
2. Test the connection and save it.
3. Connect **Manual** to **Query** and select the saved **Connection**.
:::

## Export a table

Enter a read-only query under **SQL query**. Adapt the names to your schema.

```sql
SELECT OrderId, CustomerId, Status
FROM Orders
ORDER BY OrderId
```

Save and run. Check **Output** for the three columns. Connect **Query** to a [CSV destination](/integrations/files) for a full export. To look up one record per incoming row, use a [query parameter](/workflows/data).

## Export changes with Smart Sync

Insert **Smart Sync** between **Query** and **Destination**. Set **Unique id column** to `OrderId`. Each order needs a stable, distinct ID. A customer ID would group multiple orders under the same key.

| Test | Expected Smart Sync output |
|---|---|
| First successful run with a fresh history | All orders |
| Repeat with identical data | No rows |
| Change one test order's status and repeat | The changed order |

> [!WARNING]
> Enable **Pass deleted rows** only when each run reads the full set of IDs. A filter or incomplete page can make existing orders look deleted.

With deletion tracking enabled, a missing ID produces a row marked `_ReefDeleted`. Decide how the receiving system should handle that marker before enabling the schedule.
