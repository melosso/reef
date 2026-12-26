---
title: Branches and loops
description: Route each row by a field or process a set of rows in batches.
---

# Branches and loops

## Separate one owner's tasks

In the [first workflow](/guide/getting-started), insert an **If** step between **Fetch** and **Destination**.

1. Set **Column** to `userId`, **Operator** to **Equals** and **Value** to `1`.
2. Connect **true** to a CSV destination named `owner-1.csv` using **File name**.
3. Connect **false** to a second CSV destination with **File name** set to `others.csv`.

**Switch** has an output per case and **fallback** for all other values. To create a file for every owner, use [Split](/integrations/files#write-one-file-per-customer).

## Process ten rows at a time

1. Connect the source to **Loop** and set **Batch size** to `10`.
2. Connect the **loop** output to the first step that processes each batch.
3. Connect the last step in that branch back to **Loop**.
4. Connect **done** to the step that needs all rows after the final batch.

23 rows become batches of 10, 10 and 3. Connect a combined export to **done**: a file written in every batch is overwritten.
