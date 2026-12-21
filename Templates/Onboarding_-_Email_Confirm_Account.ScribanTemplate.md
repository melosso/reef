This Scriban template asks a new user to confirm their account and shows when, where and on which device it was requested.

# Confirm Account Email

## Example SQL

```sql
SELECT
    'Please confirm your new account' AS subject,
    'Noor' AS first_name,
    'noor.visser@example.com' AS email,
    '20 December 2026, 09:44 (CET)' AS requested_at,
    'Netherlands, Flevoland, Emmeloord, 8302' AS location,
    'Apple, iPhone 15' AS device,
    '203.0.113.10' AS ip_address,
    'https://munt.example/confirm?token=example' AS confirm_url,
    'Munt' AS company,
    'Voorbeeldstraat 1, 8302 Emmeloord, Netherlands' AS company_address,
    'support@munt.example' AS support_email,
    '2026' AS year;
```

The logo is an inline SVG in the template. Gmail and Outlook do not show SVG, so replace it with a hosted PNG before you send to real customers.
