---
title: Rows and expressions
description: Select fields, rename columns and use values from incoming rows.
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

## Create rows with a script

Add **Run command**, choose **Script** and turn on **Use the output as rows**. Each item in the printed JSON list becomes a row.

```js
console.log(JSON.stringify([{ region: 'EU' }, { region: 'US' }]));
```

## Use a value in SQL

In a **Query** step after the mapping, enable **Run once per row**.

```sql
SELECT TaskId, DueDate
FROM Tasks
WHERE TaskId = {{ json.task_id }}
```

Reef sends the value as a query parameter. Do not add quotes. 200 rows run 200 queries: use a SQL join if both tables are in one database.
