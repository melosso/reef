---
title: HTTP APIs
description: Fetch JSON, extract nested lists and read multiple pages from an external API.
---

# HTTP APIs

Use **Fetch** to call another service. To let a service call Reef, use a [webhook](/workflows/triggers).

::: info Connecting an external API?

1. Add **Fetch** and choose **HTTP API** under **From**.
2. Paste the endpoint into **URL** and select the request **Method**.
3. Choose **Authentication**, then save and run. Check **Output** before adding more steps.
:::

## Inspect a response

1. Connect **Manual** to **Fetch**. Set **From** to **HTTP API** and **Method** to **GET**.
2. Enter `https://jsonplaceholder.typicode.com/todos` as the **URL**. This sample needs no credentials.
3. Save and run. Open **Output**. With **Response** set to **Autodetect**, a JSON array becomes rows.

For a private endpoint, select the appropriate **Authentication** method. If you choose a saved secret, its host must match the request host.

## Extract a nested list

Suppose your endpoint returns one object with an array inside it.

```json
{"data":{"items":[{"id":7},{"id":8}]}}
```

Add **Split out** after **Fetch**. Set **Field to split out** to `data.items`. Run again and check for two rows. Use **Include** to keep any parent fields you need.

## Read more than one page

Match **Pagination** to the service's response and request parameters.

| Service convention | Pagination | Fields |
|---|---|---|
| `?page=1&limit=100` | Page number | Set **Page or offset parameter** to `page` and **Page size parameter** to `limit`. |
| `?offset=0&limit=100` | Offset | Use `offset` and `limit` for the parameter names. |
| Response contains a token | Cursor | Set **Cursor at path** to the response field, such as `meta.next_cursor`, and **Cursor parameter** to the request parameter. |
| Response contains a URL | Next page URL | Set **Next URL at path** to a field such as `links.next`. Leave it empty for the HTTP `Link` header. |

Start with **Max pages** set to 2. Check that the second page adds different IDs. Raise the limit before using the result as a complete dataset.
