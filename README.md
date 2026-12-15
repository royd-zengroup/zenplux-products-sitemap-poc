# ZenShop sitemap proof of concept: mock shop data

Mock data and a minimal website for **ZenLuxe** and **ZenPlus**, used to test XML sitemap generation tools at realistic scale. See [PROJECT_DESCRIPTION.md](PROJECT_DESCRIPTION.md) for the goals.

Tools tested so far: [X.Web.Sitemap](#xwebsitemap) and [SimpleMvcSitemap.Core](#simplemvcsitemapcore). [Comparison](#comparison).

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

**Sitemaps:** `/sitemaps/{file}` is served from `wwwroot/sitemaps/{shop}/{file}` for the shop the request resolves to, so each host only sees its own sitemaps. New files show up without a restart. `/robots.txt` allows everything and adds a `Sitemap:` line pointing to `{BaseUrl}/sitemaps/sitemap-index.xml` once that file exists.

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

## Sitemap tools

Sitemaps are produced by a **job that runs once a day** and writes static XML files; the web app only serves those files. Nothing is generated per request: with ~3M URLs, per-request generation would query the database on every crawler visit, for data that only changes daily.

Each tool under test gets its own console project, `src/ZenShop.Sitemaps.<Tool>/`, with the same two commands:

```sh
<tool> generate --shop zenplus   # write sitemaps + index to a staging folder, then swap it in
<tool> verify   --shop zenplus   # check the published sitemaps against the database and the web app
```

Shared pieces:

- `ZenShop.Data.Queries.ListedItemReader.ReadBatchesAsync(dataSource, shop, batchSize)` streams `(Id, SellerId, Sku, UpdatedAt)` for all Listed items of a shop in keyset order.
- `ZenShop.Data.ProductUrl.Absolute(baseUrl, sellerId, sku)` builds the same escaped URL the web app uses as its canonical.
- `ZenShop.Sitemaps.Common` holds:
  - command-line and configuration handling (`ToolContext`)
  - output paths (`SitemapPaths`), with files written to `src/ZenShop.Web/wwwroot/sitemaps/{shop}/`
  - atomic publishing from a staging folder (`SitemapPublisher`)
  - timing and memory reporting (`RunStats`)
  - the validator (`SitemapValidator`)

**What `verify` checks.** It does this the same way for every tool:

- The index lists every sitemap file, and there are no stray files.
- Each file has at most 50,000 URLs and is at most 50 MB.
- Every `<loc>` is correctly percent-encoded (RFC 3986 path characters only).
- The URLs decode to exactly the shop's Listed items: none missing, extra or duplicated.
- Every URL has a `<lastmod>`, and it equals `UpdatedAt` to the second.
- If the web app is running: the index, `robots.txt`, 20 random product URLs and 20 with escaped characters return 200. `--http-samples 0` skips this.

The tools' `appsettings.json` holds the public base URL per shop. It must match `Shops:<shop>:BaseUrl` in ZenShop.Web.

### X.Web.Sitemap

[X.Web.Sitemap](https://github.com/a-gubskiy/X.Web.Sitemap) 3.0.0, in `src/ZenShop.Sitemaps.XWebSitemap`.

```sh
dotnet build -c Release
alias xws=src/ZenShop.Sitemaps.XWebSitemap/bin/Release/net10.0/ZenShop.Sitemaps.XWebSitemap
xws generate --shop zenplus                    # batched mode (default)
xws generate --shop zenplus --mode generator   # the library's SitemapGenerator over all URLs
xws verify --shop zenplus
```

Modes:

- **`batched`** reads 50,000 Listed items at a time and saves each batch as one `Sitemap`, so memory stays flat. The index's `lastmod` per file is the newest `UpdatedAt` in it.
- **`generator`** passes all URLs to the library's `SitemapGenerator.GenerateSitemaps`, as its README suggests. The index's `lastmod` is the run time.

Results for ZenPlus: 2.93M Listed items, 59 files of up to 50,000 URLs each, 459 MB uncompressed.

| Mode | Time | Peak memory | `verify` |
|---|---|---|---|
| batched | 31 s | ~370 MB | passes |
| generator | 26 s | ~2.0 GB | passes |

ZenLuxe (150k URLs, 4 files) takes about 3-4 s in batched mode.

**Findings:**

1. **No URL escaping.** `<loc>` is written exactly as given and only XML-escaped (`&` → `&amp;`). With raw SKUs (`--unescaped`), ZenLuxe got:
   - 1,296 invalid URLs containing spaces, `#`, `?` and Japanese characters;
   - 50 URLs that are valid but point to the wrong product, where a SKU's `%B7` is read as an escape.

   Pass URLs that are already escaped; `ProductUrl.Absolute` does this.
2. **`<priority>0.0</priority>` by default.** `Url.Priority` is a non-nullable `double` that is always written. An object initializer that doesn't set it makes every URL claim the lowest priority. `Url.CreateUrl` defaults it to 0.5. We set 0.5 (the protocol default); it can't be left out.
3. **Default split of 5,000 URLs per file**, not the protocol's 50,000. Set `SitemapGenerator.MaxNumberOfUrlsPerSitemap`. Note that `Sitemap.Save` doesn't split.
4. **`SitemapGenerator` holds the full list in memory.** It took about 2 GB for 3M URLs. Building one `Sitemap` per batch avoids that.
5. **No gzip and no incremental updates.** Every run regenerates all files. 459 MB uncompressed for ZenPlus is large to write daily. Gzip would need our own post-processing step.
6. **Correct details:**
   - `lastmod` is W3C datetime in UTC, truncated to seconds.
   - Files are UTF-8 without a BOM.
   - The index has the right namespace, with harmless extra `xsi`/`xsd` declarations.

### SimpleMvcSitemap.Core

[SimpleMvcSitemap.Core](https://www.nuget.org/packages/SimpleMvcSitemap.Core) 4.4.0, in `src/ZenShop.Sitemaps.SimpleMvcSitemap`.

```sh
dotnet build -c Release
alias smvc=src/ZenShop.Sitemaps.SimpleMvcSitemap/bin/Release/net10.0/ZenShop.Sitemaps.SimpleMvcSitemap
smvc generate --shop zenplus
smvc verify --shop zenplus
```

The library is designed to build sitemaps per request inside MVC actions. Its only output is an `ActionResult`, and there is no serializer or file writer. To use it in a daily job, the tool executes each `ActionResult` against a stand-alone `HttpContext` whose response body is a file (`ActionResultFile`). Like the X.Web.Sitemap batched mode, it reads 50,000 Listed items at a time and writes one file per batch.

Results for ZenPlus: 2.93M Listed items, 59 files, 339 MB uncompressed (the XML isn't indented). Generation takes 10 s with ~190 MB peak memory, and `verify` passes. ZenLuxe takes about 2.5 s.

**Findings:**

1. **Built for per-request generation, not files.** File output needs the `ActionResult` workaround and a framework reference to ASP.NET Core in the job.
   - The paging helper (`DynamicSitemapIndexProvider`) pages an `IQueryable` with `Skip`/`Take`, i.e. OFFSET. It runs a count and an offset query on every request. Not used here.
   - `app.UseSitemap()` builds sitemaps of controller actions and Razor pages. It isn't relevant for product data.
2. **No URL escaping**, the same as X.Web.Sitemap. With raw SKUs (`--unescaped`), ZenLuxe got the same 1,296 invalid URLs and 50 wrong ones. Pass URLs that are already escaped.
3. **`lastmod` follows `DateTime.Kind`:**
   - UTC is written as `2026-12-14T13:45:07.123Z`, with full fractional seconds.
   - Local is written with an offset, e.g. `+09:00`.
   - Unspecified is written with no offset, e.g. `2026-12-14T13:45:07.123`. That isn't a valid W3C datetime when a time is included.

   Npgsql returns UTC for `timestamptz`, so our values are correct. The README's advice to call `ToLocalTime()` refers to an old Google issue with `Z`; UTC with `Z` is valid per the protocol.
4. **`priority` and `changefreq` are left out unless set.** That's better than X.Web.Sitemap's forced `0.0`.
5. **No gzip and no incremental updates**, the same as X.Web.Sitemap.
6. **Other details:**
   - Output is compact XML with no indentation, so files are about 25% smaller.
   - Relative URLs are resolved against an `IBaseUrlProvider`.
   - The package targets net6.0–net8.0, and runs fine on .NET 10.

### Comparison

ZenPlus: 2.93M URLs in 59 files.

| | X.Web.Sitemap 3.0.0 (batched) | SimpleMvcSitemap.Core 4.4.0 |
|---|---|---|
| Generation time | 31 s | 10 s |
| Peak memory | ~370 MB | ~190 MB |
| Output size | 459 MB (indented) | 339 MB (compact) |
| Writes files | yes | only through the `ActionResult` workaround |
| Escapes URLs | no | no |
| `priority` / `changefreq` | `priority` always written, default 0.0 | left out unless set |
| `lastmod` | UTC, whole seconds | depends on `DateTime.Kind`, fractional seconds |
| gzip / incremental | no / no | no / no |
| `verify` with pre-escaped URLs | passes | passes |

## Schema changes

```sh
dotnet tool restore
dotnet ef migrations add <Name> -p src/ZenShop.Data -s src/ZenShop.Data -o Migrations
dotnet run --project src/ZenShop.Seeder -- migrate
```
