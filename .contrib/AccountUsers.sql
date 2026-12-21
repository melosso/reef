WITH RECURSIVE
-- Fixed seeds keep every run the same, so Smart Sync sees a user again only after a status change
seq(n) AS (
    SELECT 1
    UNION ALL
    SELECT n + 1 FROM seq WHERE n < 24
),
first_names(id, name) AS (
    VALUES (0, 'Noor'), (1, 'Daan'), (2, 'Fenna'), (3, 'Sem'), (4, 'Zoë'), (5, 'Milan'), (6, 'Yasmin'), (7, 'Bram'), (8, 'Lotte'), (9, 'Jesse'), (10, 'Amira')
),
last_names(id, name, mailbox) AS (
    VALUES (0, 'Visser', 'visser'), (1, 'de Boer', 'deboer'), (2, 'Bakker', 'bakker'), (3, 'van Dijk', 'vandijk'), (4, 'Yılmaz', 'yilmaz'), (5, 'O''Brien', 'obrien'), (6, 'Hoekstra', 'hoekstra')
),
places(id, name) AS (
    VALUES (0, 'Emmeloord, 8302'), (1, 'Marknesse, 8316'), (2, 'Urk, 8321'), (3, 'Emmeloord, 8304'), (4, 'Lelystad, 8232')
),
devices(id, name) AS (
    VALUES (0, 'Apple, iPhone 15'), (1, 'Samsung, Galaxy S24'), (2, 'Google, Pixel 9'), (3, 'Apple, iPad Air')
),
users AS (
    SELECT
        1000 + n AS user_id,
        f.name AS first_name,
        l.name AS last_name,
        printf('user%d.%s@example.com', 1000 + n, l.mailbox) AS email,
        CASE WHEN n * 7919 % 10 < 6 THEN 'pending' ELSE 'confirmed' END AS status,
        printf('%d December 2026, %02d:%02d (CET)', 1 + n * 7919 % 20, 7 + n * 104729 % 15, n * 1299709 % 60) AS requested_at,
        'Netherlands, Flevoland, ' || p.name AS location,
        d.name AS device,
        printf('203.0.113.%d', 1 + n * 7919 % 254) AS ip_address,
        printf('%08x%08x', n * 2654435761 % 4294967296, n * 1597334677 % 4294967296) AS token
    FROM seq
    JOIN first_names f ON f.id = n * 7919 % 11
    JOIN last_names l ON l.id = n * 104729 % 7
    JOIN places p ON p.id = n * 7919 % 5
    JOIN devices d ON d.id = n * 1299709 % 4
)
SELECT
    user_id,
    substr(token, 1, 8) AS short_id,
    printf('%d-%s', user_id, status) AS event_id,
    CASE status WHEN 'pending' THEN 'confirm' ELSE 'documents' END AS email_kind,
    CASE status WHEN 'pending' THEN 'account.confirmation-sent' ELSE 'account.documents-sent' END AS topic,
    CASE status WHEN 'pending' THEN 'Please confirm your new account' ELSE 'Important documents' END AS subject,
    first_name,
    last_name,
    email,
    requested_at,
    location,
    device,
    ip_address,
    'https://munt.example/confirm?token=' || token AS confirm_url,
    'Munt' AS company,
    'Voorbeeldstraat 1, 8302 Emmeloord, Netherlands' AS company_address,
    'support@munt.example' AS support_email,
    '2026' AS year
FROM users
ORDER BY user_id
