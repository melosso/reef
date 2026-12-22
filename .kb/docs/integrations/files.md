---
title: Files
description: Read CSV files, deliver rows and split exports by a column.
---

# Files

::: info Connecting a file store?

1. In **Fetch**, choose **SFTP**, **S3**, **Azure Blob** or **Network share** under **From**.
2. Enter the storage credentials and choose the remote location.
3. Connect **Parse** to read the downloaded file as rows.
:::

## Read a local CSV

1. Connect **Manual** to **Fetch**. Choose **Local file** under **From**.
2. Set **Folder or file** to a CSV readable by the Reef process. In Docker, use the path inside the container, such as `/app/exports/tasks.csv` from the [first workflow](/guide/getting-started).
3. Add **Parse** and set **Format** to **CSV**. Save and run.
4. Open **Output** on **Parse** and check the column names before [mapping fields](/workflows/data).

::: details Reef cannot find a local file
Check the path from the machine or container running Reef. For the [Docker Compose installation](/guide/install/docker), a file saved as `./exports/tasks.csv` on the host appears as `/app/exports/tasks.csv` inside the container.
:::

## Write rows or forward a file

Connect **Destination** to the step producing the rows. Choose **Local Exports**, select **CSV** and use **Add option** to set **File name**. Check [EXPORTS_PATH](/guide/configuration) if the file is missing.

If **Fetch** or **Template** already produced the file you need, choose **Files from input** as the destination format.

## Write one file per customer

After the [orders query](/integrations/databases), add **Split**. Set **Split by column** to `CustomerId` and **File name** to `orders_{splitkey}_{timestamp}.{format}`. Connect **Split** to a CSV destination.

The split key is the customer ID. For three orders belonging to two customers, expect two files. Leave **Leave the split column out** off if the receiving system needs the ID in every row.
