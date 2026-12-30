#!/usr/bin/env bash
set -euo pipefail

# Requires python3.
# Usage: ./seed.sh [--reset] [--export] [admin-username]   Settings: REEF_URL, REEF_USER, REEF_PASSWORD, REEF_APP_DIR
# --export adds a SQL Server demo and needs Docker. It writes orders to a file, runs Smart Sync over the file and
# updates the orders with a stored procedure. Settings: REEF_SQL_CONTAINER, REEF_SQL_PORT, REEF_SQL_PASSWORD, REEF_SQL_ROWS
# Agent demo: runs if REEF_MODEL is set, for example qwen3. Settings: REEF_MODEL_URL (default http://localhost:11434), REEF_MODEL_KEY
# SSH demo: runs if REEF_SSH_HOST is set, for example server.example.com:22. Settings: REEF_SSH_USER, REEF_SSH_PASSWORD

for tool in python3 curl; do
    if ! command -v "$tool" &>/dev/null; then
        echo "ERROR: $tool is not installed or not in PATH" >&2
        exit 1
    fi
done

export REEF_RESET=0 REEF_EXPORT=0
while [[ "${1:-}" == --* ]]; do
    case "$1" in
        --reset) REEF_RESET=1 ;;
        --export) REEF_EXPORT=1 ;;
        *) echo "ERROR: unknown option $1" >&2; exit 1 ;;
    esac
    shift
done

SCRIPT_DIR=$(cd "$(dirname "$0")" && pwd)
export REEF_URL="${REEF_URL:-http://localhost:8085}"
export REEF_APP_DIR="${REEF_APP_DIR:-$SCRIPT_DIR/bin/Debug/net11.0}"
export REEF_USER="${1:-${REEF_USER:-admin@reef.local}}"

if ! curl -sf -o /dev/null "$REEF_URL/health"; then
    echo "ERROR: Reef is not reachable at $REEF_URL. Start it with: dotnet run --project $SCRIPT_DIR" >&2
    exit 1
fi

if [ -z "${REEF_PASSWORD:-}" ]; then
    read -rsp "Password for $REEF_USER: " REEF_PASSWORD
    echo
fi
export REEF_PASSWORD

if [ "$REEF_EXPORT" = 1 ]; then
    command -v docker &>/dev/null || { echo "ERROR: --export needs Docker" >&2; exit 1; }
    export REEF_SQL_CONTAINER="${REEF_SQL_CONTAINER:-reef-demo-sql}" REEF_SQL_PORT="${REEF_SQL_PORT:-14330}"
    export REEF_SQL_PASSWORD="${REEF_SQL_PASSWORD:-Reef-Demo-123}" REEF_SQL_ROWS="${REEF_SQL_ROWS:-500}"
    [[ "$REEF_SQL_ROWS" =~ ^[0-9]+$ ]] || { echo "ERROR: REEF_SQL_ROWS must be a number" >&2; exit 1; }
    if ! docker container inspect "$REEF_SQL_CONTAINER" &>/dev/null; then
        docker run -d --name "$REEF_SQL_CONTAINER" -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD="$REEF_SQL_PASSWORD" -e MSSQL_MEMORY_LIMIT_MB=2048 \
            -p "127.0.0.1:$REEF_SQL_PORT:1433" mcr.microsoft.com/mssql/server:2022-latest >/dev/null
    fi
    docker start "$REEF_SQL_CONTAINER" >/dev/null
    sql() { docker exec -i -e SQLCMDPASSWORD="$REEF_SQL_PASSWORD" "$REEF_SQL_CONTAINER" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -b "$@"; }
    for _ in $(seq 1 60); do sql -Q "SELECT 1" &>/dev/null && ready=1 && break; sleep 1; done
    [ "${ready:-}" = 1 ] || { echo "ERROR: SQL Server in $REEF_SQL_CONTAINER did not start" >&2; exit 1; }
    sql -Q "IF DB_ID('ReefDemo') IS NULL CREATE DATABASE ReefDemo"
    sql -d ReefDemo -I -v rows="$REEF_SQL_ROWS" reset="$REEF_RESET" <"$SCRIPT_DIR/seed-export.sql"
fi

echo "=== Reef - Demo Seed ($REEF_URL) ==="
python3 -I - <<'PY'
import base64, hashlib, json, os, random, sqlite3, sys, urllib.request, urllib.error
from datetime import datetime, timedelta

BASE = os.environ["REEF_URL"].rstrip("/")
APP_DIR = os.environ["REEF_APP_DIR"]
USER, PASSWORD = os.environ["REEF_USER"], os.environ["REEF_PASSWORD"]
DEMO = os.path.join(APP_DIR, "demo")
SHOP = os.path.join(DEMO, "shop.db")
INBOX = os.path.join(DEMO, "inbox")


def call(method, path, body=None, token=None):
    req = urllib.request.Request(BASE + path, data=json.dumps(body).encode() if body is not None else None, method=method)
    req.add_header("Content-Type", "application/json")
    if token:
        req.add_header("Authorization", f"Bearer {token}")
    try:
        with urllib.request.urlopen(req, timeout=120) as r:
            text = r.read().decode()
            return r.status, json.loads(text) if text else None
    except urllib.error.HTTPError as e:
        text = e.read().decode()
        try:
            return e.code, json.loads(text)
        except Exception:
            return e.code, text


def must(result, what):
    status, body = result
    if status not in (200, 201):
        sys.exit(f"{what} failed: {status} {body}")
    print(f"ok  {what}")
    return body


def get_list(path, token, key="data"):
    status, body = call("GET", path, token=token)
    if status not in (200, 201):
        sys.exit(f"GET {path} failed: {status} {body}")
    if isinstance(body, list):
        return body
    if isinstance(body, dict) and isinstance(body.get(key), list):
        return body[key]
    sys.exit(f"GET {path} returned unexpected payload ({status}): {body}")


DEMO_TABLES = {"customers", "products", "orders", "order_lines", "price_list"}


def build_shop():
    os.makedirs(INBOX, exist_ok=True)
    if os.path.exists(SHOP):
        with sqlite3.connect(f"file:{SHOP}?mode=ro", uri=True) as existing:
            tables = {r[0] for r in existing.execute("SELECT name FROM sqlite_master WHERE type = 'table'")}
        if not DEMO_TABLES <= tables:
            sys.exit(f"{SHOP} exists and is not a Reef demo database. Nothing was changed.")
        if os.environ.get("REEF_RESET") != "1":
            print(f"skip demo shop database exists ({SHOP}), use --reset to rebuild it")
            write_price_list()
            return
    random.seed(7)
    db = sqlite3.connect(SHOP)
    db.executescript("""
        DROP TABLE IF EXISTS order_lines; DROP TABLE IF EXISTS orders; DROP TABLE IF EXISTS products; DROP TABLE IF EXISTS customers;
        DROP TABLE IF EXISTS price_list;
        CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT, email TEXT, city TEXT, country TEXT, created_at TEXT);
        CREATE TABLE products (sku TEXT PRIMARY KEY, name TEXT, category TEXT, price REAL);
        CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER, order_date TEXT, status TEXT, total REAL);
        CREATE TABLE order_lines (order_id INTEGER, sku TEXT, quantity INTEGER, line_total REAL);
        CREATE TABLE price_list (sku TEXT PRIMARY KEY, price REAL, currency TEXT, valid_from TEXT);
    """)
    customers = [
        ("Noordzee Visgroothandel", "Rotterdam", "NL"), ("Bakkerij De Molen", "Utrecht", "NL"), ("Café Brandstof", "Amsterdam", "NL"),
        ("Smith & Sons Ltd", "Leeds", "GB"), ("Müller Werkzeuge GmbH", "Köln", "DE"), ("Atelier Lumière", "Lyon", "FR"),
        ("Fjord Supplies AS", "Bergen", "NO"), ("Tapas & Vino", "Sevilla", "ES"), ("Green Leaf Market", "Antwerpen", "BE"),
        ("Polder Fietsen", "Groningen", "NL"), ("Hollandse Kaasmakerij", "Gouda", "NL"), ("Alpine Outfitters", "Innsbruck", "AT"),
    ]
    for i, (name, city, country) in enumerate(customers, 1):
        email = "info@" + "".join(c for c in name.lower() if c.isalnum())[:14] + ".example"
        db.execute("INSERT INTO customers VALUES (?,?,?,?,?,?)", (i, name, email, city, country, f"2026-0{1 + i % 9}-1{i % 9}"))
    products = [("SKU-1001", "Espresso beans 1kg", "Coffee", 24.95), ("SKU-1002", "Oat milk 6-pack", "Dairy", 13.50),
                ("SKU-1003", "Stroopwafels tin", "Bakery", 8.75), ("SKU-1004", "Gouda wheel 4kg", "Cheese", 59.00),
                ("SKU-1005", "Herring fillets 2kg", "Fish", 31.20), ("SKU-1006", "Bike bell chrome", "Bikes", 6.40)]
    db.executemany("INSERT INTO products VALUES (?,?,?,?)", products)
    statuses = ["completed"] * 6 + ["processing", "on-hold", "cancelled"]
    start = datetime.now() - timedelta(days=30)
    for order_id in range(1, 61):
        lines = random.sample(products, random.randint(1, 3))
        total = 0
        for sku, _, _, price in lines:
            qty = random.randint(1, 5)
            total += qty * price
            db.execute("INSERT INTO order_lines VALUES (?,?,?,?)", (order_id, sku, qty, round(qty * price, 2)))
        day = start + timedelta(days=order_id / 2, hours=random.randint(8, 18))
        db.execute("INSERT INTO orders VALUES (?,?,?,?,?)",
                   (order_id, random.randint(1, len(customers)), day.strftime("%Y-%m-%d %H:%M"), random.choice(statuses), round(total, 2)))
    db.commit()
    db.close()
    print(f"ok  demo shop database {SHOP}")
    write_price_list()


def write_price_list():
    path = os.path.join(INBOX, "price_list.csv")
    if os.path.exists(path):
        return
    with sqlite3.connect(SHOP) as db:
        products = db.execute("SELECT sku, price FROM products ORDER BY sku").fetchall()
    with open(path, "w") as f:
        f.write("sku,price,currency,valid_from\n")
        for sku, price in products:
            f.write(f"{sku},{round(price * 1.04, 2)},EUR,{datetime.now():%Y-%m-%d}\n")
    print(f"ok  inbox file {path}")


def node(node_id, kind, config=None, x=0, y=120, label=None, note=None):
    n = {"id": node_id, "type": kind, "x": x, "y": y, "config": config or {}}
    if label:
        n["name"] = label
    if note:
        n["note"] = note
    return n


def edge(source, target, port="main", target_port="main"):
    return {"from": source, "fromPort": port, "to": target, "toPort": target_port}


def chain(*ids):
    return [edge(a, b) for a, b in zip(ids, ids[1:])]


def solve_challenge():
    _, c = call("GET", "/api/auth/altcha")
    for number in range(c.get("maxnumber", c.get("maxNumber", 0)) + 1):
        if hashlib.sha256(f"{c['salt']}{number}".encode()).hexdigest() == c["challenge"]:
            answer = {k: c[k] for k in ("algorithm", "challenge", "salt", "signature")} | {"number": number}
            return base64.b64encode(json.dumps(answer).encode()).decode()
    sys.exit("The sign-in challenge has no answer")


build_shop()
_, login = call("POST", "/api/auth/login", {"username": USER, "password": PASSWORD, "altcha": solve_challenge()})
if not login or "token" not in login:
    sys.exit(f"sign-in failed: {login}")
token = login["token"]

conn = {c["name"]: c for c in get_list("/api/connections", token)}.get("Demo shop (SQLite)")
if conn:
    print("skip connection Demo shop (SQLite) exists")
conn = conn or must(call("POST", "/api/connections", {
    "name": "Demo shop (SQLite)", "type": "Sqlite", "connectionString": f"Data Source={SHOP}", "tags": "demo", "isActive": True, "hash": ""}, token), "connection Demo shop (SQLite)")

local = next(d for d in get_list("/api/destinations", token) if d.get("type") == "Local")

templates = {t["name"]: t for t in get_list("/api/templates", token)}
xml_template = """<?xml version="1.0" encoding="utf-8"?>
<Orders generated="{{ date.now | date.to_string '%Y-%m-%dT%H:%M:%S' }}">
{{~ for row in rows ~}}
  <Order id="{{ row.order_id | html.escape }}" status="{{ row.status | html.escape }}">
    <Customer>{{ row.customer | html.escape }}</Customer>
    <City>{{ row.city | html.escape }}</City>
    <Date>{{ row.order_date | html.escape }}</Date>
    <Total currency="EUR">{{ row.total | math.format '0.00' }}</Total>
  </Order>
{{~ end ~}}
</Orders>"""
if "Demo orders XML" in templates:
    print("skip template Demo orders XML exists")
template = templates.get("Demo orders XML") or must(call("POST", "/api/templates", {
    "name": "Demo orders XML", "description": "Orders with customer and total", "type": "ScribanTemplate",
    "template": xml_template, "outputFormat": "XML", "isActive": True, "tags": "demo"}, token), "template Demo orders XML")

db = {"ConnectionId": conn["id"]}
orders_query = """SELECT o.id AS order_id, c.name AS customer, c.city, c.country, o.order_date, o.status, o.total
FROM orders o JOIN customers c ON c.id = o.customer_id ORDER BY o.order_date DESC"""


def save_to(fmt, name):
    return {"DestinationId": local["id"], "Format": fmt, "FileName": f"demo/{name}"}


with sqlite3.connect(SHOP) as shop:
    shop.execute("CREATE TABLE IF NOT EXISTS webhook_orders (reference TEXT PRIMARY KEY, customer TEXT, amount REAL)")
    shop.execute("CREATE TABLE IF NOT EXISTS batch_log (batch INTEGER, rows INTEGER, logged_at TEXT DEFAULT CURRENT_TIMESTAMP)")

revenue_code = """const totals = {};
for (const { json } of items) {
  if (json.status !== 'completed') continue;
  const row = totals[json.country] ??= { country: json.country, orders: 0, revenue: 0 };
  row.orders += 1;
  row.revenue += json.total;
}
return Object.values(totals)
  .map(row => ({ ...row, revenue: Math.round(row.revenue * 100) / 100 }))
  .sort((a, b) => b.revenue - a.revenue);"""
nested_query = """SELECT order_id, json_group_array(json_object('sku', sku, 'quantity', quantity, 'line_total', line_total)) AS lines
FROM order_lines GROUP BY order_id ORDER BY order_id"""
lines_code = """return items.flatMap(({ json, pairedItem }) =>
  JSON.parse(json.lines).map((line, index) => ({
    json: { order_id: json.order_id, line: index + 1, ...line, unit_price: Math.round(line.line_total / line.quantity * 100) / 100 },
    pairedItem,
  })));"""

model_secret = {s["name"]: s for s in get_list("/api/secrets", token)}.get("Demo model")
if model_secret:
    print("skip secret Demo model exists")
model_secret = model_secret or must(call("POST", "/api/secrets", {
    "name": "Demo model", "type": "Bearer", "value": os.environ.get("REEF_MODEL_KEY") or "local",
    "host": os.environ.get("REEF_MODEL_URL") or "http://localhost:11434"}, token), "secret Demo model")
revenue_query = """SELECT c.country, COUNT(*) AS orders, ROUND(SUM(o.total), 2) AS revenue
FROM orders o JOIN customers c ON c.id = o.customer_id WHERE o.status = 'completed' GROUP BY c.country ORDER BY revenue DESC"""
customers_query = """SELECT c.name, c.city, ROUND(SUM(o.total), 2) AS revenue
FROM orders o JOIN customers c ON c.id = o.customer_id WHERE o.status = 'completed' AND c.country = {{ json.country }}
GROUP BY c.id ORDER BY revenue DESC"""
agent_name = "Demo sales question (agent)"

ssh_secret = {s["name"]: s for s in get_list("/api/secrets", token)}.get("Demo server")
if ssh_secret:
    print("skip secret Demo server exists")
ssh_secret = ssh_secret or must(call("POST", "/api/secrets", {
    "name": "Demo server", "type": "SshPassword", "value": os.environ.get("REEF_SSH_PASSWORD") or "local",
    "keyName": os.environ.get("REEF_SSH_USER") or "reef", "host": os.environ.get("REEF_SSH_HOST") or "localhost"}, token), "secret Demo server")
ssh_name = "Demo host check (SSH)"
# 192.0.2.10 is a documentation address and never replies
hosts_code = "return [{ host: '127.0.0.1' }, { host: '192.0.2.10' }];"

workflows = [
    ("Demo orders CSV", True,
     [node("daily", "schedule", {"Repeat": "Cron", "Cron": "0 6 * * *"}, 40, label="Every morning"),
      node("orders", "query", {**db, "Query": orders_query}, 320, label="Orders"),
      node("save", "destination", save_to("CSV", "orders_{date}.{format}"), 600, label="Orders CSV")],
     chain("daily", "orders", "save")),
    ("Demo customers JSON (Smart Sync)", False,
     [node("start", "manual", x=40),
      node("customers", "query", {**db, "Query": "SELECT id, name, email, city, country, created_at FROM customers ORDER BY id"}, 320, label="Customers"),
      node("changes", "deltasync", {"IdColumn": "id", "HashAlgorithm": "SHA256", "TrackDeletes": True}, 600, label="Changed customers"),
      node("save", "destination", save_to("JSON", "customers_{timestamp}.{format}"), 880, label="Customers JSON")],
     chain("start", "customers", "changes", "save")),
    ("Demo order lines (Smart Sync by composite key)", False,
     [node("start", "manual", x=40),
      node("lines", "query", {**db, "Query": "SELECT order_id, sku, quantity, line_total FROM order_lines ORDER BY order_id, sku"}, 320, label="Order lines"),
      node("changes", "deltasync", {"MatchMode": "Key", "IdColumn": "order_id, sku", "TrackDeletes": True}, 600, label="Match order and SKU"),
      node("save", "destination", save_to("JSON", "line_changes_{timestamp}.{format}"), 880, label="Line changes JSON")],
     chain("start", "lines", "changes", "save")),
    ("Demo delivery cities (Smart Sync by entire row)", False,
     [node("start", "manual", x=40),
      node("cities", "query", {**db, "Query": "SELECT DISTINCT city, country FROM customers ORDER BY country, city"}, 320, label="Delivery cities"),
      node("changes", "deltasync", {"MatchMode": "EntireRow", "TrackDeletes": True}, 600, label="Match entire row"),
      node("save", "destination", save_to("JSON", "city_changes_{timestamp}.{format}"), 880, label="City changes JSON")],
     chain("start", "cities", "changes", "save")),
    ("Demo orders XML (template)", False,
     [node("start", "manual", x=40),
      node("orders", "query", {**db, "Query": orders_query}, 320, label="Orders"),
      node("xml", "template", {"TemplateId": template["id"]}, 600, label="Orders XML"),
      node("save", "destination", save_to("XML", "orders_{date}.{format}"), 880, label="Save XML")],
     chain("start", "orders", "xml", "save")),
    ("Demo price list import", False,
     [node("start", "manual", x=40),
      node("inbox", "fetch", {"From": "Local", "Path": INBOX, "Pattern": "*.csv", "Pick": "Latest"}, 320, label="Price list file"),
      node("parse", "parse", {"Format": "CSV"}, 600, label="Read CSV"),
      node("map", "mapping", {"Columns": [
          {"sourceColumn": "sku", "targetColumn": "sku", "isKeyColumn": True}, {"sourceColumn": "price", "targetColumn": "price"},
          {"sourceColumn": "currency", "targetColumn": "currency"}, {"sourceColumn": "valid_from", "targetColumn": "valid_from"}]}, 880, label="Price columns"),
      node("write", "write", {"To": "Database", **db, "Table": "price_list", "Load": "Upsert", "KeyColumns": "sku"}, 1160, label="Update prices")],
     chain("start", "inbox", "parse", "map", "write")),
    ("Demo order routing", False,
     [node("start", "manual", x=40),
      node("orders", "query", {**db, "Query": orders_query}, 320, label="Orders"),
      node("status", "switch", {"Column": "status", "Cases": [{"Value": "completed"}, {"Value": "processing"}, {"Value": "cancelled"}]}, 600, label="By status"),
      node("large", "if", {"Column": "total", "Operator": "greaterThan", "Value": "150"}, 880, 40, label="Above 150"),
      node("vip", "destination", save_to("CSV", "routing/large_completed_{date}.{format}"), 1160, 0, label="Large orders"),
      node("done", "destination", save_to("CSV", "routing/completed_{date}.{format}"), 1160, 120, label="Other completed"),
      node("open", "destination", save_to("JSON", "routing/processing_{date}.{format}"), 880, 200, label="Processing"),
      node("void", "destination", save_to("CSV", "routing/cancelled_{date}.{format}"), 880, 320, label="Cancelled"),
      node("rest", "destination", save_to("CSV", "routing/other_{date}.{format}"), 880, 440, label="Other status")],
     chain("start", "orders", "status") + [
         edge("status", "large", "completed"), edge("large", "vip", "true"), edge("large", "done", "false"),
         edge("status", "open", "processing"), edge("status", "void", "cancelled"), edge("status", "rest", "fallback")]),
    ("Demo orders per country", False,
     [node("start", "manual", x=40),
      node("orders", "query", {**db, "Query": orders_query}, 320, label="Orders"),
      node("split", "split", {"Column": "country", "FileName": "demo/countries/orders_{splitkey}_{date}.{format}"}, 600, label="One file per country"),
      node("save", "destination", save_to("CSV", "countries/orders_{date}.{format}"), 880, label="Country files")],
     chain("start", "orders", "split", "save")),
    ("Demo customer revenue (merge)", False,
     [node("start", "manual", x=40),
      node("customers", "query", {**db, "Query": "SELECT id AS customer_id, name, country FROM customers"}, 320, 40, label="Customers"),
      node("revenue", "query", {**db, "Query": "SELECT customer_id, COUNT(*) AS orders, ROUND(SUM(total), 2) AS revenue FROM orders WHERE status = 'completed' GROUP BY customer_id"}, 320, 240, label="Revenue"),
      node("join", "merge", {"Mode": "join", "JoinColumn": "customer_id"}, 600, 120, label="Join on customer"),
      node("save", "destination", save_to("JSON", "customer_revenue_{date}.{format}"), 880, 120, label="Revenue JSON")],
     [edge("start", "customers"), edge("start", "revenue"), edge("customers", "join", target_port="input1"),
      edge("revenue", "join", target_port="input2"), edge("join", "save")]),
    ("Demo batch loop", False,
     [node("start", "manual", x=40),
      node("lines", "query", {**db, "Query": "SELECT order_id, sku, quantity FROM order_lines"}, 320, label="Order lines"),
      node("batch", "loop", {"BatchSize": 25}, 600, label="25 at a time"),
      node("log", "command", {**db, "Runs": "Query", "Command": "INSERT INTO batch_log (batch, rows) VALUES ({{ run_index }}, {rowcount})"}, 880, 0, label="Log batch"),
      node("save", "destination", save_to("CSV", "order_lines_{date}.{format}"), 880, 240, label="All lines")],
     chain("start", "lines", "batch") + [edge("batch", "log", "loop"), edge("log", "batch"), edge("batch", "save", "done")]),
    ("Demo revenue per country (code)", False,
     [node("start", "manual", x=40),
      node("orders", "query", {**db, "Query": orders_query}, 320, label="Orders"),
      node("totals", "code", {"Code": revenue_code}, 600, label="Total per country"),
      node("save", "destination", save_to("JSON", "revenue_per_country_{date}.{format}"), 880, label="Revenue JSON")],
     chain("start", "orders", "totals", "save")),
    ("Demo nested order lines (code)", False,
     [node("start", "manual", x=40),
      node("orders", "query", {**db, "Query": nested_query}, 320, label="Orders with a JSON list"),
      node("lines", "code", {"Code": lines_code}, 600, label="One row per line"),
      node("save", "destination", save_to("JSON", "nested_order_lines_{date}.{format}"), 880, label="Order lines JSON")],
     chain("start", "orders", "lines", "save")),
    (agent_name, False,
     [node("start", "manual", x=40),
      node("agent", "agent", {"SecretId": model_secret["id"], "Model": os.environ.get("REEF_MODEL") or "qwen3",
          "Prompt": "Which country has the highest revenue, and who are its two largest customers?",
          "Instructions": "Use the tools for every number. Answer in two sentences. Amounts are in EUR.", "IncludeSteps": True}, 320, label="Sales question"),
      node("revenue", "query", {**db, "Query": revenue_query}, 600, 280, label="Revenue per country",
           note="Returns the number of completed orders and the revenue per country, highest revenue first"),
      node("customers", "query", {**db, "Query": customers_query}, 600, 440, label="Customers in a country",
           note="Returns the customers in one country with their revenue, highest first. country is a two-letter code, such as NL"),
      node("save", "destination", save_to("JSON", "sales_answer_{timestamp}.{format}"), 600, label="Answer JSON")],
     chain("start", "agent", "save") + [edge("agent", "revenue", "tools"), edge("agent", "customers", "tools")]),
    (ssh_name, False,
     [node("start", "manual", x=40),
      node("hosts", "code", {"Code": hosts_code}, 320, label="Hosts"),
      node("ping", "ssh", {"SecretId": ssh_secret["id"], "Operation": "Command", "Command": "ping -c 1 -W 2 {{ json.host }}", "RunPerRow": True}, 600, label="Ping"),
      node("status", "set", {"Fields": [{"name": "host", "value": "{{ node.hosts.item.host }}"}, {"name": "status", "value": "{{ json.exitCode == 0 ? 'online' : json.stderr == '' ? 'offline' : 'error' }}"}]}, 880, label="Host status"),
      node("save", "destination", save_to("JSON", "host_status_{timestamp}.{format}"), 1160, label="Status JSON")],
     chain("start", "hosts", "ping", "status", "save")),
    ("Demo webhook intake", True,
     [node("hook", "webhook", x=40, label="Order webhook"),
      node("map", "mapping", {"Columns": [
          {"sourceColumn": "reference", "targetColumn": "reference", "isKeyColumn": True},
          {"sourceColumn": "customer", "targetColumn": "customer"}, {"sourceColumn": "amount", "targetColumn": "amount"}]}, 320, label="Order fields"),
      node("write", "write", {"To": "Database", **db, "Table": "webhook_orders", "Load": "Upsert", "KeyColumns": "reference"}, 600, label="Save order")],
     chain("hook", "map", "write")),
]

if os.environ["REEF_EXPORT"] == "1":
    sql_name = "Demo orders (SQL Server)"
    sql_conn = {c["name"]: c for c in get_list("/api/connections", token)}.get(sql_name) or must(call("POST", "/api/connections", {
        "name": sql_name, "type": "SqlServer", "tags": "demo", "isActive": True, "hash": "",
        "connectionString": f"Server=127.0.0.1,{os.environ['REEF_SQL_PORT']};Database=ReefDemo;User ID=sa;Password={os.environ['REEF_SQL_PASSWORD']};TrustServerCertificate=True"},
        token), f"connection {sql_name}")
    sql_db = {"ConnectionId": sql_conn["id"]}
    workflows.append(("Demo order export (stored procedure)", False,
        [node("start", "manual", x=40),
         node("orders", "query", {**sql_db, "Query": "SELECT id, customer, note, CONVERT(varchar(20), total) AS total FROM dbo.orders ORDER BY id"}, 320, label="Orders"),
         node("file", "destination", save_to("CSV", "export/orders.{format}"), 600, label="Orders file"),
         node("read", "parse", {"Format": "CSV"}, 880, label="Read the file"),
         node("changes", "deltasync", {"IdColumn": "id"}, 1160, label="Changed orders"),
         node("batch", "loop", {"BatchSize": 500}, 1440, label="500 at a time"),
         node("mark", "command", {**sql_db, "Runs": "StoredProcedure", "TimeoutSeconds": 30,
              "Command": "dbo.mark_exported @rows = {{ node.batch.items | object.to_json }}"}, 1720, label="Mark as exported")],
        chain("start", "orders", "file", "read", "changes", "batch") + [edge("batch", "mark", "loop"), edge("mark", "batch")]))

existing = {w["name"]: w for w in get_list("/api/workflows?pageSize=200", token)}
created = []
for name, active, nodes, edges in workflows:
    if name in existing:
        print(f"skip {name} exists")
        continue
    saved = must(call("POST", "/api/workflows", {"name": name, "active": active, "nodes": nodes, "edges": edges}, token), f"workflow {name}")
    created.append((name, saved["id"], nodes[0]))

# Only new workflows run. Reruns add no runs or output files.
for name, wid, trigger in created:
    if name == agent_name and not os.environ.get("REEF_MODEL"):
        print(f"skip run {name}: REEF_MODEL is not set")
        continue
    if name == ssh_name and not os.environ.get("REEF_SSH_HOST"):
        print(f"skip run {name}: REEF_SSH_HOST is not set")
        continue
    if trigger["type"] == "webhook":
        hook = must(call("POST", f"/api/workflows/{wid}/webhooks/{trigger['id']}/token", {}, token), f"webhook token {name}")
        status, run = call("POST", hook["url"], [{"reference": "WEB-1001", "customer": "Polder Fietsen", "amount": 129.5}])
        ok = status == 200 and isinstance(run, dict) and run.get("status") == "Success"
        print(f"{'ok ' if ok else 'FAILED'} run {name} through {BASE}{hook['url']}" + ("" if ok else f": {status} {run}"))
        continue
    status, run = call("POST", f"/api/workflows/{wid}/run?trigger={trigger['id']}", {}, token)
    ok = status == 200 and isinstance(run, dict) and run.get("status") == "Success"
    print(f"{'ok ' if ok else 'FAILED'} run {name}" + ("" if ok else f": {status} {run.get('errorMessage') if isinstance(run, dict) else run}"))
if not created:
    print("skip runs, all demo workflows existed")
print("\nDone. Output files are written to the Local destination folder under demo/.")
PY
