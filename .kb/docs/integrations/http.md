---
title: HTTP APIs
description: Fetch JSON, extract nested lists and read multiple pages from an external API.
---

# HTTP APIs

**Fetch** calls another service. To receive requests, use a [webhook](/workflows/triggers#receive-a-webhook).

::: info Connecting an external API?

1. Add **Fetch** and choose **HTTP API** under **From**.
2. Paste the endpoint into **URL** and select the request **Method**.
3. Choose **Authentication**. The host of a saved secret must match the host of the URL.
4. Save and run. A JSON list becomes rows.
:::

## Extract a nested list

A response can contain a list inside an object:

```json
{"data":{"items":[{"id":7},{"id":8}]}}
```

Add **Split out** after **Fetch**. Set **Field to split out** to `data.items`. The result is two rows. **Include** keeps fields of the parent.

## Read more than one page

| Service convention | Pagination | Fields |
|---|---|---|
| `?page=1&limit=100` | Page number | Set **Page or offset parameter** to `page` and **Page size parameter** to `limit`. |
| `?offset=0&limit=100` | Offset | Use `offset` and `limit` for the parameter names. |
| Response contains a token | Cursor | Set **Cursor at path** to the response field, such as `meta.next_cursor`, and **Cursor parameter** to the request parameter. |
| Response contains a URL | Next page URL | Set **Next URL at path** to a field such as `links.next`. Leave it empty for the HTTP `Link` header. |

Fetch stops at **Max pages**. Test with 2 pages, then raise the limit.
