---
title: Branches and loops
description: Route each row by a field or process a set of rows in batches.
---

# Branches and loops

## Separate one owner's tasks

In the [first workflow](/guide/getting-started), replace the direct connection between **Fetch** and **Destination** with an **If** step.

1. Set **Column** to `userId`, **Operator** to **Equals** and **Value** to `1`.
2. Connect **true** to a CSV destination named `owner-1.csv` using **File name**.
3. Connect **false** to a second CSV destination with **File name** set to `others.csv`.
4. Save and run. Check both destinations' **Input**. Together they should account for all rows from **Fetch**.

Use **Switch** for several named cases. Connect **fallback** to handle values that match none of them. To create a file for every owner automatically, use [Split](/integrations/files).

## Process ten rows at a time

Use **Loop** when a downstream step needs smaller batches.

1. Connect the source to **Loop** and set **Batch size** to `10`.
2. Connect the **loop** output to the first step that processes each batch.
3. Connect the last step in that branch back to **Loop**.
4. Connect **done** to the step that needs all rows after the final batch.

With 23 input rows the branch receives 10, 10 and 3 rows. Put a single combined export on **done**. Writing every batch to the same file can overwrite earlier results.
