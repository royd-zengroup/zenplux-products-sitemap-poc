# ZenShop sitemap proof of concept: mock shop data

Mock data and a minimal website for **ZenLuxe** and **ZenPlus**, used to test XML sitemap generation tools at realistic scale. Sitemap generation itself is the next phase. See [PROJECT_DESCRIPTION.md](PROJECT_DESCRIPTION.md) for the goals.

## Prerequisites

- .NET 10 SDK
- Docker with Compose

## Quick start

```sh
docker compose up -d --wait                                  # PostgreSQL 18 on localhost:5432
dotnet run --project src/ZenShop.Seeder -- migrate           # create database "zenshop" + schema

dotnet run --project src/ZenShop.Seeder -c Release -- seed --shop zenluxe   # ~200k items, a few seconds
dotnet run --project src/ZenShop.Seeder -c Release -- seed --shop zenplus   # ~4M items, about 1-2 minutes

dotnet run --project src/ZenShop.Web --launch-profile zenluxe   # http://localhost:5101
dotnet run --project src/ZenShop.Web --launch-profile zenplus   # http://localhost:5102
```

Use `-c Release` for seeding; Debug is noticeably slower. To save typing, build once and call the binary directly:

```sh
dotnet build -c Release
alias zs=src/ZenShop.Seeder/bin/Release/net10.0/ZenShop.Seeder
zs stats
```

To start from scratch: `docker compose down -v`.

## How the data is organised

There is **one database** (`zenshop`) holding both shops, as in production. Each `seller` has a `shop` flag (`1` = ZenLuxe, `2` = ZenPlus) that decides where its products are listed. Every command takes `--shop zenluxe|zenplus`.

| Table | Notes |
|---|---|
| `seller` | `id` (used in URLs), `name`, `shop`. ZenLuxe IDs start at 1000, ZenPlus IDs at 10000. |
| `item` | `id` (identity, follows listing time), `seller_id`, `sku` (unique), `title`, `price`, `status` (1 Listed, 2 Sold, 3 Expired, 4 Delisted), `listed_at`, `updated_at` (future `<lastmod>`), `closed_at`. Indexes: unique `sku`; `(status, id)`; `(status, listed_at)`; `updated_at`; `seller_id`. |
| `shop_state` | Seeder bookkeeping per shop: the simulated clock and the next SKU number. |

Because the shop flag lives on `seller`, "all Listed items of a shop" is a join. See `ListedItemReader` below.

### SKUs

SKUs look like `AB12-XK9-0031` and are unique by construction: a bijective mix of (shop, sequence number), so no lookups are needed.

About **1%** have characters that need URL escaping: space, `& # / + % ? '`, and Japanese text (`限定`, `トップス`, half-width `ｻｲｽﾞM`). Examples: `AHBG#596?0716`, `C5CU/JX6-5018 トップス`, `90Z9+RMB%9297`. Set the share with `--odd-sku-rate` or `Seed:OddSkuRate`; `0` turns them off.

## Seeder commands (`src/ZenShop.Seeder`)

| Command | What it does |
|---|---|
| `migrate` | Creates the database if needed and applies EF Core migrations. |
| `seed --shop X` | Replaces shop X's sellers and items (the other shop is kept), prints progress, total time and counts per status. Deterministic: same settings → same data. |
| `simulate-day --shop X [--days N]` | Moves shop X's simulated clock forward N days (default 1). Each day it expires listed items older than 14 days, sells and delists a random share, changes some prices, and adds new listings (about 1/14 of the listed count), then prints a summary. |
| `read-listed --shop X [--batch-size N]` | Reads all Listed items in keyset batches (default 50,000), as a sitemap generator would, and prints the timing. |
| `verify-web --shop X [--base-url URL] [--samples N]` | Requests random Listed, odd-SKU, Sold, Expired, Delisted, wrong-seller and other-shop URLs from the running web app. Expects 200 with a correct canonical tag, 410 and 404 respectively. Exits 1 on any failure. |
| `stats [--shop X]` | Counts per status and the simulated clock. |

### Seed data shape

- `listed_at` is spread over the last 21 days, weighted toward recent days. Item IDs increase with `listed_at`.
- The status mix is about 75% Listed, 17% Sold, 6% Expired, 2% Delisted. Expired items are always older than 14 days, and about 90% of items older than 14 days are closed.
- `updated_at` equals `listed_at`, except for closed items (set to `closed_at`) and 10% of listed items, which had a later price change.
- Items per seller follow a Zipf-like curve. In ZenPlus the median seller has about 60 items and the biggest about 230k.
- "Now" defaults to today 00:00 UTC. Pin it with `--now 2026-12-01T00:00:00Z` to get identical timestamps across days.

### Churn simulation

The simulated clock starts at the seed's "now" and moves one day per simulated day, so it runs ahead of real time. Everything changed during a simulated day has `updated_at` inside that day, `(previous now, now]`. An incremental sitemap job can therefore select `updated_at > last run`. New listings are spread over the day. Random choices are deterministic per day: `TABLESAMPLE ... REPEATABLE` in SQL, and a seeded `Random` for new items.

Daily rates are configurable (`Simulate:*` in appsettings, or `--sell-rate`, `--delist-rate`, `--price-change-rate`, `--new-item-rate`). Closed items are never deleted, so their share grows over time while the Listed count stays roughly steady.

## Web app (`src/ZenShop.Web`)

`GET /product/p/{sellerId}:{sku}`

- **Listed** → 200: a bare HTML page with title, price, seller and `<link rel="canonical">`. The canonical URL is absolute, and the SKU is escaped with `Uri.EscapeDataString`.
- **Sold / Expired / Delisted** → 410 Gone.
- Unknown SKU, wrong seller ID, or an item of the other shop → 404.

The SKU is parsed from the **raw request target**, because ASP.NET Core leaves `%2F` encoded in the decoded path. A `%3A` in place of the colon is also accepted.

**Choosing the shop:** the request's host name is matched against `Shops:<shop>:Hosts` (e.g. `zenplus.localhost`, `zenluxe.localhost`). Otherwise the `Shop` setting decides; the two launch profiles set it. Canonical URLs use `Shops:<shop>:BaseUrl` (`https://zenluxe.example` / `https://zenplus.example`). Leave `BaseUrl` empty to use the request's own scheme and host.

**Left free for the sitemap phase:** `/robots.txt` and `/sitemaps/*`. Static files in `src/ZenShop.Web/wwwroot/` are served, so generated files in `wwwroot/sitemaps/` show up at `/sitemaps/...` without a restart.

## Configuration

`src/ZenShop.Seeder/appsettings.json` holds the item and seller counts per shop, random seeds, seller ID ranges, the status mix, rates and batch size. `src/ZenShop.Web/appsettings.json` holds the connection string, default shop, base URLs and hosts.

Override the connection string anywhere with the environment variable `ConnectionStrings__ZenShop`. Override the host port of Postgres with `ZENSHOP_PG_PORT`, and change the connection strings to match.

## Measured on a dev machine (WSL2)

| Step | Time |
|---|---|
| `seed --shop zenluxe` (200k) | ~4-6 s |
| `seed --shop zenplus` (4M) | ~70 s |
| `read-listed --shop zenplus` (3.0M Listed, 50k batches) | ~4 s, slowest batch ~0.3 s |
| `simulate-day --shop zenplus` (one day) | ~12 s |

`docker-compose.yml` tunes Postgres for bulk loads, including `synchronous_commit=off`. These settings are for development only.

## For the sitemap phase

Add `src/ZenShop.Sitemaps.<Tool>/` projects that reference `ZenShop.Data`. Useful pieces:

- `ZenShop.Data.Queries.ListedItemReader.ReadBatchesAsync(dataSource, shop, batchSize)` streams `(Id, SellerId, Sku, UpdatedAt)` for all Listed items of a shop in keyset order.
- `ZenShop.Data.ProductUrl.Absolute(baseUrl, sellerId, sku)` builds the same escaped URL the web app uses as its canonical.
- `verify-web` checks that the web app still resolves URLs correctly.

## Schema changes

```sh
dotnet tool restore
dotnet ef migrations add <Name> -p src/ZenShop.Data -s src/ZenShop.Data -o Migrations
dotnet run --project src/ZenShop.Seeder -- migrate
```
