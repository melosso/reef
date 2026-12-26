---
title: Rows and expressions
description: Select fields, rename columns and use values from incoming rows.
---

# Rows and expressions

Open **Fetch** in the [task list workflow](/guide/getting-started) and select **Output**. Each task is one row. The fields `id`, `userId`, `title` and `completed` are columns.

## Choose the columns in the CSV

1. Insert **Map columns** between **Fetch** and **Destination**. Remove the direct connection from **Fetch** to **Destination**.
2. Leave **Keep columns without a mapping** off.
3. Add these entries under **Columns**.

| Source | Target |
|---|---|
| `id` | `task_id` |
| `userId` | `owner_id` |
| `title` | `summary` |

Save and run. Check **Output** on **Map columns**. The row count stays the same. The CSV now has three columns. Use the new names in every downstream step.

## Read a nested value

For a row like `{"owner":{"name":"Sam"}}`, enter `owner.name` in **Source** and `owner_name` in **Target**. For a list inside a row, use [Split out](/integrations/http) first.

## Calculate a column

Add **Set fields** and enter a column name and a value. The other columns stay unless you turn off **Keep the other columns**.

| Column | Value | Result |
|---|---|---|
| `total` | `{{ json.price * json.quantity }}` | A number |
| `label` | `{{ json.name }} ({{ json.id }})` | Text |

Use **Sort** to put rows in order. Empty values come first, then numbers by value, then text. Rows with equal values stay in their original order.

## Create rows with a script

Add **Run command**, choose **Script** and turn on **Use the output as rows**. Each item in the printed JSON list becomes a row.

```js
console.log(JSON.stringify([{ region: 'EU' }, { region: 'US' }]));
```

## Use a value in SQL

In a **Query** step after the mapping, enable **Run once per row**. The expression `{{ json.task_id }}` reads the current row's task ID.

```sql
SELECT TaskId, DueDate
FROM Tasks
WHERE TaskId = {{ json.task_id }}
```

Reef passes the value as a query parameter. Leave the expression unquoted. Adapt the table and column names to [your database](/integrations/databases).

For 200 rows this runs 200 queries. If both tables live in one database, consider a single SQL join.
