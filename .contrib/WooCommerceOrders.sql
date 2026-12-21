WITH RECURSIVE
seq(n) AS (
    SELECT 1
    UNION ALL
    SELECT n + 1 FROM seq WHERE n < 100
),
sizes(size_code, fit_default, price_delta_cents, sku_digit) AS (
    VALUES
        ('XS',  'Slim',    -100, 1),
        ('S',   'Regular',    0, 2),
        ('M',   'Regular',    0, 3),
        ('L',   'Boxy',       0, 4),
        ('XL',  'Relaxed',  200, 5),
        ('XXL', 'Relaxed',  400, 6)
),
styles(style_id, sku_prefix, product_name, color, fit_override, base_price_cents) AS (
    VALUES
        (1,  '111-222', 'Classic Crewneck T-Shirt',        'Black',        NULL,      2499),
        (2,  '111-333', 'Heavyweight Organic T-Shirt',     'Off-White',    'Boxy',    3499),
        (3,  '111-444', 'Pocket Jersey T-Shirt',           'Navy',         NULL,      2799),
        (4,  '111-555', 'Oversized Drop-Shoulder T-Shirt', 'Charcoal',     'Relaxed', 3999),
        (5,  '111-666', 'Ribbed Mock-Neck T-Shirt',        'Olive',        'Slim',    3299),
        (6,  '111-777', 'Athletic Raglan T-Shirt',         'Slate Blue',   'Athletic',2999),
        (7,  '111-888', 'Vintage Wash Graphic T-Shirt',    'Faded Black',  'Boxy',    4499),
        (8,  '111-999', 'Longline Hem T-Shirt',            'Sand',         'Tall',    3199),
        (9,  '222-333', 'Garment-Dyed Boxy T-Shirt',       'Washed Sage',  'Boxy',    3699),
        (10, '222-444', 'Pima Cotton Crewneck T-Shirt',    'Ivory',        'Regular', 4299),
        (11, '222-555', 'Heavy Pigment Tour T-Shirt',      'Coal',         'Boxy',    4799),
        (12, '222-666', 'Breathable Mesh Training T-Shirt','Cobalt',       'Athletic',2899),
        (13, '222-777', 'Henley 3-Button T-Shirt',         'Burgundy',     'Regular', 3599),
        (14, '222-888', 'Cropped Studio T-Shirt',          'Espresso',     'Cropped', 3199),
        (15, '222-999', 'Merino Wool Travel T-Shirt',      'Heather Grey', 'Regular', 6499),
        (16, '333-444', 'Double-Layer Cuff T-Shirt',       'Forest Green', 'Boxy',    3899)
),
catalog(variant_id, sku, product_name, attributes, unit_price_cents) AS (
    SELECT
        ROW_NUMBER() OVER (ORDER BY st.style_id, sz.sku_digit) AS variant_id,
        printf('%s-%d%d%d', st.sku_prefix, sz.sku_digit, ((st.style_id * 3 + sz.sku_digit) % 9) + 1, ((st.style_id + sz.sku_digit * 2) % 9) + 1) AS sku,
        st.product_name,
        printf('Size: %s, Color: %s, Fit: %s', sz.size_code, st.color, COALESCE(st.fit_override, sz.fit_default)) AS attributes,
        st.base_price_cents + sz.price_delta_cents AS unit_price_cents
    FROM styles st
    CROSS JOIN sizes sz
),
catalog_count(total_variants) AS (
    SELECT COUNT(*) FROM catalog
),
customers(cust_id, customer_name, customer_email, street, city, state, postal, country) AS (
    VALUES
        (1,  'Maria Müller',      'maria.mueller@example.de',      'Kaiserdamm 42',         'Berlin',    '', '14057', 'Germany'),
        (2,  'Lukas Weber',       'lukas.weber@example.de',       'Leopoldstraße 88',      'Munich',    '', '80802', 'Germany'),
        (3,  'Hannah Becker',     'hannah.becker@example.de',     'Mönckebergstraße 17',   'Hamburg',   '', '20095', 'Germany'),
        (4,  'Jonas Hoffmann',    'jonas.hoffmann@example.de',    'Zeil 65',               'Frankfurt', '', '60313', 'Germany'),
        (5,  'Sophie Richter',    'sophie.richter@example.de',    'Hohe Straße 31',        'Cologne',   '', '50667', 'Germany'),
        (6,  'Leon Klein',        'leon.klein@example.de',        'Königsallee 54',        'Düsseldorf','', '40212', 'Germany'),
        (7,  'Emma Wolf',         'emma.wolf@example.de',         'Königstraße 19',        'Stuttgart', '', '70173', 'Germany'),
        (8,  'Paul Schröder',     'paul.schroeder@example.de',    'Marktplatz 8',          'Leipzig',   '', '04109', 'Germany'),
        (9,  'Mia Neumann',       'mia.neumann@example.de',       'Altmarkt 22',           'Dresden',   '', '01067', 'Germany'),
        (10, 'Finn Schwarz',      'finn.schwarz@example.de',      'Obernstraße 61',        'Bremen',    '', '28195', 'Germany'),
        (11, 'Clara Zimmermann',  'clara.zimmermann@example.de',  'Bahnhofstraße 14',      'Hanover',   '', '30159', 'Germany'),
        (12, 'Noah Braun',        'noah.braun@example.de',        'Ludwigstraße 9',        'Nuremberg', '', '90402', 'Germany')
),
orders_base AS (
    SELECT
        s.n,
        88 + s.n AS order_id,
        printf('WOO-2026-%05d', 88 + s.n) AS order_number,
        date('2026-09-01', printf('+%d days', (s.n * 3) % 90)) AS order_iso_date,
        CASE (s.n % 7)
            WHEN 0 THEN 'REFUNDED'
            WHEN 1 THEN 'COMPLETED'
            WHEN 2 THEN 'COMPLETED'
            WHEN 3 THEN 'SHIPPED'
            WHEN 4 THEN 'PROCESSING'
            WHEN 5 THEN 'COMPLETED'
            ELSE 'DELIVERED'
        END AS order_status,
        c.customer_name,
        c.customer_email,
        json_object(
            'name', c.customer_name,
            'street', c.street,
            'city', c.city,
            'state', c.state,
            'postal', c.postal,
            'country', c.country
        ) AS address_json,
        -- 1 to 6 distinct t-shirt variants per order
        1 + ((s.n * 5) % 6) AS item_count,
        CASE
            WHEN s.n % 10 = 0 THEN 'BULK20'
            WHEN s.n % 5 = 0  THEN 'TEE15'
            WHEN s.n % 3 = 0  THEN 'WELCOME10'
            ELSE ''
        END AS promo_code,
        CASE
            WHEN s.n % 10 = 0 THEN 0.20
            WHEN s.n % 5 = 0  THEN 0.15
            WHEN s.n % 3 = 0  THEN 0.10
            ELSE 0.0
        END AS discount_rate
    FROM seq s
    JOIN customers c
        ON c.cust_id = 1 + ((s.n - 1) % 12)
),
order_lines AS (
    SELECT
        o.n,
        cat.sku,
        cat.product_name,
        cat.attributes,
        CASE ((o.n * 7 + idx.slot * 13) % 12)
            WHEN 0 THEN 1 + ((o.n * 19 + idx.slot * 29) % 99) -- bulk up to 99
            WHEN 1 THEN 10 + ((o.n * 11 + idx.slot * 7) % 40) -- team/event packs
            ELSE 1 + ((o.n * 3 + idx.slot * 5) % 6)
        END AS quantity,
        cat.unit_price_cents
    FROM orders_base o
    JOIN (
        SELECT 1 AS slot UNION ALL SELECT 2 UNION ALL SELECT 3
        UNION ALL SELECT 4 UNION ALL SELECT 5 UNION ALL SELECT 6
    ) idx
        ON idx.slot <= o.item_count
    CROSS JOIN catalog_count cc
    JOIN catalog cat
        ON cat.variant_id = 1 + (((o.n * 11 + idx.slot * 17) % cc.total_variants + cc.total_variants) % cc.total_variants)
),
order_totals AS (
    SELECT
        n,
        SUM(quantity * unit_price_cents) AS subtotal_cents,
        SUM(quantity) AS total_units,
        json_group_array(
            json_object(
                'product_name', product_name,
                'sku', sku,
                'attributes', attributes,
                'quantity', CAST(quantity AS TEXT),
                'unit_price', printf('%.2f', unit_price_cents / 100.0),
                'line_total', printf('%.2f', (quantity * unit_price_cents) / 100.0)
            )
        ) AS items_json
    FROM order_lines
    GROUP BY n
),
order_calc AS (
    SELECT
        o.*,
        t.subtotal_cents,
        t.total_units,
        t.items_json,
        CAST(ROUND(t.subtotal_cents * o.discount_rate) AS INTEGER) AS discount_cents,
        CASE
            WHEN t.subtotal_cents >= 15000 OR t.total_units >= 20 THEN 0
            ELSE 1599
        END AS shipping_cents
    FROM orders_base o
    JOIN order_totals t
        ON t.n = o.n
)
SELECT
    CASE order_status
        WHEN 'SHIPPED' THEN printf('Your order %s is on its way', order_number)
        ELSE printf('Your order %s is confirmed', order_number)
    END AS subject,
    order_id,
    order_number,
    printf('%s-%s', order_number, lower(order_status)) AS event_id,
    CASE order_status
        WHEN 'SHIPPED' THEN 'tracking'
        WHEN 'PROCESSING' THEN 'confirmation'
        WHEN 'COMPLETED' THEN 'confirmation'
        ELSE 'none'
    END AS email_kind,
    strftime('%B %d, %Y', order_iso_date) AS order_date,
    order_status,
    'DHL' AS carrier,
    printf('JD%010d', order_id * 7919) AS tracking_number,
    strftime('%B %d, %Y', date(order_iso_date, '+4 days')) AS estimated_delivery_date,
    customer_name,
    customer_email,
    'Your TeeStore' AS company,
    '__ASSETS__/logo.png' AS company_logo_url,
    'Kurfürstendamm 123, 10711 Berlin, Germany' AS company_address,
    'support@example.de' AS support_email,
    'The TeeStore Team' AS sender_name,
    'EUR' AS currency,
    '€' AS currency_symbol,
    2026 AS year,
    CASE order_status
        WHEN 'REFUNDED'  THEN 'Refund issued'
        WHEN 'DELIVERED' THEN 'Delivered'
        ELSE '3-5 business days'
    END AS estimated_delivery,
    printf('https://myaccount.example.de/orders/%d', order_id) AS account_url,
    printf('https://tracking.example.de/shipment/xyz%d', 700 + order_id) AS tracking_url,
    'https://example.de/unsubscribe' AS unsubscribe_url,
    address_json AS shipping_address_json,
    address_json AS billing_address_json,
    items_json,
    printf('%.2f', subtotal_cents / 100.0) AS subtotal,
    printf('%.2f', discount_cents / 100.0) AS discount,
    CASE
        WHEN promo_code = '' THEN ''
        ELSE printf('Promo (%s)', promo_code)
    END AS discount_label,
    printf('%.2f', shipping_cents / 100.0) AS shipping,
    printf('%.2f', ROUND(MAX(0, subtotal_cents - discount_cents + shipping_cents) * 0.19) / 100.0) AS tax,
    printf(
        '%.2f',
        (
            MAX(0, subtotal_cents - discount_cents + shipping_cents)
            + ROUND(MAX(0, subtotal_cents - discount_cents + shipping_cents) * 0.19)
        ) / 100.0
    ) AS total
FROM order_calc
ORDER BY n;
