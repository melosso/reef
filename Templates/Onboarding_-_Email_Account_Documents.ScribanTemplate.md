This Scriban template sends a confirmed user the terms and conditions of their account. Attach the documents in the Send email step.

# Account Documents Email

## Example SQL

```sql
SELECT
    'Important documents' AS subject,
    'Noor' AS first_name,
    'noor.visser@example.com' AS email,
    'Munt' AS company,
    'Voorbeeldstraat 1, 8302 Emmeloord, Netherlands' AS company_address,
    'support@munt.example' AS support_email,
    '2026' AS year;
```

The logo is an inline SVG in the template. Gmail and Outlook do not show SVG, so replace it with a hosted PNG before you send to real customers.
