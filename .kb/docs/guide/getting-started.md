---
title: First workflow
description: "Build a workflow that saves data from a web API as a CSV file, in 5 minutes"
---

# First workflow

In 5 minutes you build a workflow that gets a list of tasks from a public web API and saves it as a CSV file. You only need a running Reef, see [Install](/guide/install), with internet access.

## 1. Sign in

Open `http://localhost:8085`. The first start creates the account `admin-<random>@reef.local` and writes the username and one-time password to a restricted file beside the database. Reef removes it after the first password change.

::: code-group
```sh [Docker Compose icon:docker]
docker compose exec reef cat /app/data/Reef.db.bootstrap
```
```sh [Linux package]
sudo cat /opt/reef/Reef.db.bootstrap
```
```powershell [Windows icon:windows]
Get-Content .\Reef.db.bootstrap
```
:::

For a standalone archive, open `Reef.db.bootstrap` in the installation folder. If you changed `DATABASE_PATH`, append `.bootstrap` to that path. The [local demo](/) uses its own demo account.

Reef asks for a new password. Then sign in again with the new one.

## 2. Create a workflow

Select **New workflow** and name it `Task list`. It starts with one step, **Manual**: the workflow runs when you tell it to.

## 3. Get the data

1. Select the **+** next to **Manual**, then **Fetch**.
2. Set **From** to **HTTP API**.
3. Set **URL** to `https://jsonplaceholder.typicode.com/todos`, a public API with sample data.

![The Fetch step with From set to HTTP API and the sample URL filled in](/images/first-fetch.webp)

## 4. Save it as a file

1. Close the panel. Select the **+** next to **Fetch**, then **Destination**.
2. Set **Destination** to **Local Exports**.
3. Set **Format** to **CSV**.
4. In **Add option**, choose **File name** and enter `tasks.csv`.

![The Destination step with Local Exports, the CSV format and the file name tasks.csv](/images/first-destination.webp)

> [!TIP]
> Steps run only when a line connects them. The **+** next to a step draws that line for you. To draw one yourself, drag from the dot on the right of a step to the next step.

## 5. Run it

Select **Save**, then **Run workflow**. Both steps show **200 rows**. Select a step and open **Output** to see its rows.

![The Output tab of the Fetch step with a table of tasks](/images/first-output.webp)

Your file is `tasks.csv` in the `exports` folder:

- Docker Compose: next to `docker-compose.yml`
- Local demo: run `docker cp reef-demo:/app/exports/tasks.csv .` in a second terminal before stopping the container
- Linux package: `/opt/reef/exports`
- Windows and standalone archives: in the Reef folder

## Run it every morning

1. Select **Add step**, then **Schedule**.
2. Set **Cron expression** to `0 6 * * *`, every day at 06:00 UTC.
3. Set **Connect to** to **Fetch**.
4. Select **Save** and switch the workflow to **Active**.

## Use your own database

1. On the overview, open **Connections**, add your database and test it.
2. In a workflow, add a **Query** step in place of **Fetch**.
3. Select the connection and enter your SQL.

Continue with [How Reef works](/guide/how-it-works) or [choose the columns in your CSV](/workflows/data).
