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

Enter a query under **SQL query**.

```sql
SELECT OrderId, CustomerId, Status
FROM Orders
ORDER BY OrderId
```

Connect **Query** to a [CSV destination](/integrations/files) for a full export. To look up one record per incoming row, use a [query parameter](/workflows/data#use-a-value-in-sql).

## Export changes with Smart Sync

Insert **Smart Sync** between **Query** and **Destination**. Set **Unique id column** to `OrderId`. The value must be unique per row and must not change.

| Run | Output |
|---|---|
| First run | All orders |
| Unchanged data | No rows |
| One changed order | The changed order |

> [!WARNING]
> **Include deleted rows** requires a query that returns all IDs. With a filter, existing orders count as deleted.

A deleted row has the column `_ReefDeleted`.
