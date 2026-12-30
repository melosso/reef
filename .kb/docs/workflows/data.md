---
title: Rows and expressions
description: Select fields, rename columns, use values from incoming rows and change rows with JavaScript.
---

# Rows and expressions

The examples use the [task list workflow](/guide/getting-started). Each task is a row with the columns `id`, `userId`, `title` and `completed`.

## Choose the columns in the CSV

1. Insert **Map columns** between **Fetch** and **Destination**.
2. Leave **Keep columns without a mapping** off.
3. Add these entries under **Columns**.

| Source | Target |
|---|---|
| `id` | `task_id` |
| `userId` | `owner_id` |
| `title` | `summary` |

The CSV has three columns. Later steps use the new names.

## Read a nested value

For a row like `{"owner":{"name":"Sam"}}`, enter `owner.name` in **Source** and `owner_name` in **Target**. For a list inside a row, use [Split out](/integrations/http#extract-a-nested-list) first.

## Calculate a column

Add **Set fields** and enter a column name and a value. The other columns stay unless you turn off **Keep the other columns**.

| Column | Value | Result |
|---|---|---|
| `total` | `{{ json.price * json.quantity }}` | A number |
| `label` | `{{ json.name }} ({{ json.id }})` | Text |

## Sort rows

**Sort** puts empty values first, then numbers, then text.

## Change rows with JavaScript

Add **Code** and enter a function body. `items` is the list of input rows and `item.json` contains the columns of a row. Return a list of rows.

```js
return items
  .filter((item) => item.json.price > 10)
  .map((item) => ({ json: { ...item.json, region: 'EU' } }));
```

- Without input rows, the step runs once. `return [{ region: 'EU' }, { region: 'US' }]` creates two rows.
- With **Run once per row**, `$json` contains the columns of the current row.
- The code has no access to files, the network or packages. Use **Fetch** for API calls.
- The memory limit is 512 MB. The default time limit is 30 seconds.
- With 2 GB of memory, Reef runs one **Code** step at a time. With more memory, it runs up to 4. Other **Code** steps wait.
- Whole numbers above 9007199254740991 and decimals with more than about 15 digits are text in the code. Every digit is kept.
- **Test step** uses at most 20 input rows of the last run. Totals in a test can be lower than in a run.
- Only administrators can add or change code. An administrator can also [allow it for MCP clients](/integrations/mcp#choose-permissions).

## Use a value in SQL

In a **Query** step after the mapping, enable **Run once per row**.

```sql
SELECT TaskId, DueDate
FROM Tasks
WHERE TaskId = {{ json.task_id }}
```

Reef sends the value as a query parameter. Do not add quotes. 200 rows run 200 queries: use a SQL join if both tables are in one database.
