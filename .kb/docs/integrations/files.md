---
title: Files
description: Read CSV files, deliver rows and split exports by a column.
---

# Files

::: info Connecting a file store?

1. In **Fetch**, choose **SFTP**, **S3**, **Azure Blob** or **Network share** under **From**.
2. Enter the storage credentials and choose the remote location.
3. Connect **Parse** to read the file as rows.
:::

## Read a local CSV

1. Connect **Manual** to **Fetch**. Choose **Local file** under **From**.
2. Set **Folder or file** to the path on the Reef server. In Docker, use the path inside the container: `./exports/tasks.csv` on the host is `/app/exports/tasks.csv`.
3. Add **Parse** and set **Format** to **CSV**.

## Write rows or forward a file

Connect **Destination** to the step that has the rows. Choose **Local Exports** and **CSV**, and set **File name** under **Add option**. `EXPORTS_PATH` sets the folder.

To deliver a file from **Fetch** or **Template**, choose the format **Files from input**.

## Write one file per customer

After the [orders query](/integrations/databases), add **Split**. Set **Split by column** to `CustomerId` and **File name** to `orders_{splitkey}_{timestamp}.{format}`. Connect **Split** to a CSV destination.

Three orders of two customers become two files. **Leave the split column out** removes the ID from the rows.
