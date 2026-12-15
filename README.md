# ZenShop sitemap proof of concept

This repository is a proof of concept (PoC) for product sitemaps on **ZenLuxe** and **ZenPlus**. It contains mock shop data, a minimal website and a daily sitemap job. The job uses [X.Web.Sitemap](https://github.com/a-gubskiy/X.Web.Sitemap). [PROJECT_DESCRIPTION.md](PROJECT_DESCRIPTION.md) gives the goals.

**All timestamps are JST (UTC+09:00).** This includes timestamps that have no offset.

## Results

Values are for ZenPlus on a laptop: 4.65M items (4M from the seed, plus 3 simulated days), about 2.9M of them Listed. ZenLuxe (about 150k Listed) needs about 3 s for a full build in each format.

| | Basic format | Localized format (live sites) |
|---|---|---|
| Content | 1 `<url>` per product | 1 `<url>` per product and language (`en`, `hk`), with hreflang alternates and the main image |
| URLs | 2.97M | 5.95M |
| Files, gzip size | 73 files, 45 MB | 168 files, 287 MB |
| Uncompressed size | 459 MB | 4.6 GB |
| **Full build** | **22 s** | **28 s** |
| Peak memory | 0.7 GB | 0.5–0.75 GB |

Incremental update, time from the change to the live sitemap (median of 3 runs):

| Changes | 1 | 20 | 200 | 2,000 | 20,000 |
|---|---|---|---|---|---|
| Basic format | 1.5 s | 5.5 s | 11.7 s | 12.0 s | 13.6 s |
| Localized format | 1.8 s | 7.4 s | 17.3 s | 14.9 s | 17.1 s |

- `verify` compared every URL with the database. No URL was missing, extra or incorrectly escaped. Every `lastmod` was correct in JST.
- The website gave the correct status for all sampled URLs. This includes SKUs with spaces, `#`, `/`, `%`, `+` and Japanese text.
- Each simulated day adds about 210k items and closes about 190k. Thus every sitemap file changes every day. Gzip keeps the daily crawler download small.

## Requirements for the production job

1. **Escape SKUs in URLs.** The tested libraries do not escape URLs. Without escaping, about 1% of URLs are invalid or point to the wrong product.
2. **Run the job in JST.** X.Web.Sitemap writes `lastmod` with the offset of the process time zone. On a UTC server, every `lastmod` is 9 hours late, and no error occurs.
3. **Read products in batches.** The X.Web.Sitemap generator holds all URLs in memory: about 2 GB for 3M URLs.
4. **Use a custom writer for the localized format.** X.Web.Sitemap cannot write hreflang alternates.
5. **Read main images by item ID with an index.** A join that scans the full image table makes each listing day 4× slower.
6. **Size the files for production URLs.** Production URLs are about 45% longer than the mock URLs. For the localized format, use 16,000 items per file (the PoC uses 20,000).

## Quick start

Prerequisites: .NET 10 SDK, Docker with Compose.

```sh
docker compose up -d --build --wait    # PostgreSQL and both websites
dotnet build -c Release
alias zs=src/ZenShop.Seeder/bin/Release/net10.0/ZenShop.Seeder
alias xws='TZ=Asia/Tokyo src/ZenShop.Sitemaps.XWebSitemap/bin/Release/net10.0/ZenShop.Sitemaps.XWebSitemap'

zs migrate                             # create the database and the schema
zs seed --shop zenluxe                 # 200k items, about 30 s
zs seed --shop zenplus                 # 4M items, about 150 s
xws generate --shop zenplus            # add --format localized for the live sites' format
xws verify --shop zenplus
scripts/demo-live-update.sh zenplus 20 # 20 random changes, then an incremental update
```

Open http://localhost:8180/robots.txt. Follow the `Sitemap:` line to the index, then to a `.xml.gz` file, then to a product.

To delete all data, run `docker compose down -v`.

## Local website (`src/ZenShop.Web`)

| Shop | Address | Port variable |
|---|---|---|
| ZenPlus | http://localhost:8180 | `ZENSHOP_ZENPLUS_PORT` |
| ZenLuxe | http://localhost:8181 | `ZENSHOP_ZENLUXE_PORT` |

- The ports listen on 127.0.0.1 only.
- Canonical tags, `robots.txt` and sitemap URLs use these addresses. If you change a port, give the job the same address with `--base-url`.
- The containers mount `src/ZenShop.Web/wwwroot/sitemaps`. Thus each job run is live immediately.
- After a change to the web app code, run `docker compose up -d --build` again.
- To debug without Docker, use a launch profile: `dotnet run --project src/ZenShop.Web --launch-profile zenplus` (port 5102) or `zenluxe` (port 5101).

| Route | Function |
|---|---|
| `GET /product/p/{sellerId}:{sku}` | Product page, basic URL. |
| `GET /{lang}/{slug}/p/{sellerId}:{sku}` | Product page, live-site URL. `lang` is `en` or `hk`. A wrong slug gives a 301 redirect to the correct URL. |
| `GET /sitemaps/{file}` | Sitemap files of the shop that the host name selects. |
| `GET /robots.txt` | Contains a `Sitemap:` line when the index exists. |

- A **Listed** item gives 200 with a canonical link. Live-site URLs also have hreflang links.
- A **Sold, Expired or Delisted** item gives 410.
- An unknown SKU, a wrong seller ID or an item of the other shop gives 404.
- The web app reads the SKU from the raw request target, because ASP.NET Core keeps `%2F` encoded in the path.
- The host name selects the shop (`Shops:<shop>:Hosts`). If no host matches, the `Shop` setting selects it.

## Data

One database (`zenshop`) holds both shops. The `shop` flag on `seller` (1 = ZenLuxe, 2 = ZenPlus) sets the shop of each product.

| Table | Contents |
|---|---|
| `seller` | `id` (used in URLs), `name`, `shop`. ZenLuxe IDs start at 1000, ZenPlus IDs at 10000. |
| `item` | `id` (increases with listing time), `seller_id`, `sku` (unique), `title`, `price`, `status` (1 Listed, 2 Sold, 3 Expired, 4 Delisted), `listed_at`, `updated_at` (the sitemap `lastmod`), `closed_at`. |
| `item_image` | `item_id`, `position` (0 = main image), `path`. The image file is `{path}-large.jpg`. 1 to 6 images per item: 14M rows for ZenPlus after the seed, 16M after 3 simulated days. |
| `shop_state` | Seeder data per shop: the simulated clock and the next SKU number. |

**Timestamps** are JST wall-clock values in `timestamp without time zone` columns. `ZenShop.Data.Jst` holds the conversions.

- Do not use the machine time zone, `DateTime.Now` or `DateTime.UtcNow` for business times. Use `Jst.Now()` and `Jst.Today()`.
- A timestamp without an offset is JST.
- A day starts and ends at JST midnight.

**SKUs** look like `AB12-XK9-0031`. About 1% contain characters that need URL escaping: space, `& # / + % ? '` and Japanese text, for example `C5CU/JX6-5018 トップス`. To change the share, use `--odd-sku-rate`.

**Seed data:**

- `listed_at` covers the last 21 days, with more items on recent days.
- The status mix is about 75% Listed, 17% Sold, 6% Expired and 2% Delisted. Items expire after 14 days.
- Titles look like the live sites' titles, for example "Seiko Mini Chronograph Watch EK15762 Black Plastic Women". About 2% contain Japanese words.
- Items per seller follow a Zipf curve. The largest ZenPlus seller has about 230k items.
- The seed is deterministic. "Now" is today 00:00 JST. To set it, use `--now 2026-12-01T00:00:00`.

## Seeder commands (`src/ZenShop.Seeder`)

| Command | Function |
|---|---|
| `migrate` | Creates the database and applies the EF Core migrations. |
| `seed --shop X` | Replaces the sellers, items and images of shop X. The other shop does not change. |
| `simulate-day --shop X [--days N]` | Moves the simulated clock N days forward. Each day expires old items, sells, delists and changes prices of random items, and adds new items. |
| `changes --shop X [--count N] [--report FILE]` | Makes N random changes now (default 20): 50% sold, 10% delisted, 25% price changes, 15% new items. `--report` writes the URLs of the changed items. |
| `read-listed --shop X` | Reads all Listed items in batches of 50,000 and shows the time. |
| `verify-web --shop X` | Requests sample URLs from the website and checks the status codes and canonical tags. |
| `stats [--shop X]` | Shows the item count per status and the simulated clock. |

All changes set `updated_at`. Thus an incremental job can select `updated_at > last run`. The simulated clock runs ahead of real time.

## Sitemap job (`src/ZenShop.Sitemaps.XWebSitemap`)

The job runs once a day and writes static files. The website only serves these files. The job does not generate sitemaps per request, because that would query the database at each crawler visit.

| Command | Function |
|---|---|
| `generate --shop X` | Writes all sitemap files and the index, then publishes them. |
| `update --shop X` | Writes only the files that contain items changed since the last run, then the index. |
| `verify --shop X` | Compares the published sitemaps with the database and the website. |

| Option | Function |
|---|---|
| `--format basic\|localized` | `basic` (default) or the live sites' format. `update` and `verify` use the format of the last `generate`. |
| `--layout daily\|id` | `daily` (default) or `id`. Only `daily` supports `update` and `localized`. |
| `--workers N` | `update`: number of files to build at the same time. Default: CPU cores / 4, maximum 3. |
| `--no-gzip` | Write `.xml` files, not `.xml.gz`. |
| `--base-url URL` | Public address in `<loc>`. Default: `Shops:<shop>:BaseUrl` in `appsettings.json`. |
| `--unescaped` | Write raw SKUs, to test the escaping. `verify` then fails. |

**The job must run in JST.** If the process time zone is not JST, `generate` and `update` stop before they write a file. On Linux and in containers, set `TZ=Asia/Tokyo`. On Windows, set the server to Tokyo Standard Time.

### Layout

The `daily` layout groups items by JST listing day: `sitemap-2026-12-15-1.xml.gz`, `-2`, and so on.

- Each day has parts of a fixed number of items: 50,000 (basic) or 20,000 (localized). The parts include closed items. Thus an item always stays in the same file.
- New items go only into the files of the newest day.
- When all items of a day are closed, the files of that day are deleted.
- The `lastmod` of a file in the index is the newest `updated_at` of its items.

The `id` layout puts 50,000 Listed items in each file, in ID order. It is the baseline for comparison. When an item closes, all later files change.

### Localized format

The localized format is the format of the live sites. Each product has one `<url>` per language. Each `<url>` has hreflang alternates for `en`, `zh-HK` and `x-default`, and the main image:

```xml
<url>
  <loc>http://localhost:8180/en/seiko-mini-chronograph-watch-sneakers-ek15762-black-plastic-women/p/27900:4G99-8YJ-7383</loc>
  <lastmod>2026-12-17T00:00:00+09:00</lastmod>
  <xhtml:link rel="alternate" hreflang="en" href="http://localhost:8180/en/seiko-.../p/27900:4G99-8YJ-7383" />
  <xhtml:link rel="alternate" hreflang="zh-HK" href="http://localhost:8180/hk/seiko-.../p/27900:4G99-8YJ-7383" />
  <xhtml:link rel="alternate" hreflang="x-default" href="http://localhost:8180/en/seiko-.../p/27900:4G99-8YJ-7383" />
  <image:image>
    <image:loc>https://static.zenplus.example/images/27900/1-4254190/05f0b0c4-a1f2-5c11-7aa1-a9d43e6781a6-large.jpg</image:loc>
  </image:image>
</url>
```

- `LocalizedSitemapWriter` writes these files with `XmlWriter`, directly into gzip. X.Web.Sitemap writes only the index.
- The slug is the lower-case ASCII words of the title, joined with `-`. The maximum length is 120 characters.
- Image URLs use a placeholder host (`ImageBaseUrl`). `verify` does not request them.
- The job reads the main images in a second query, by the item ID range of the day. A `LEFT JOIN` made PostgreSQL scan the full image table (16M rows, 2 GB) for each day: 0.9 s per day, against 0.2 s.

### Incremental update

1. `generate` saves a watermark: the newest `updated_at` that the files contain. The file is `wwwroot/sitemaps/.{shop}-sitemap-state.json`, outside the served folder.
2. `update` finds the items with `updated_at` after the watermark, and their listing days and parts.
3. `update` reads only these days and writes only these parts. It uses the same code as `generate`.
4. `update` writes a new index, deletes the files that have no Listed items, and saves the new watermark.

Each file is replaced with an atomic rename. Thus the website never serves a partly written file. After any number of updates, a full `generate` finds 0 changed files.

### Verification

`verify` does these checks:

- The index lists all sitemap files, and the folder has no other files.
- Each file has a maximum of 50,000 URLs and 50 MB uncompressed.
- Each `<loc>` is correctly percent-encoded.
- The URLs are exactly the Listed items of the shop: none missing, extra or duplicated.
- Each `<lastmod>` is equal to `updated_at` and has the `+09:00` offset.
- Localized format: each item has one URL per language, a valid slug, the correct hreflang alternates and a main image.
- If the website runs: the index, `robots.txt` and 40 sample product URLs give 200. To skip this, use `--http-samples 0`.

### Live update demo

`scripts/demo-live-update.sh [zenplus|zenluxe] [changes]` does these steps:

1. Makes random changes with `changes`.
2. Runs `update`.
3. Downloads the index and all sitemap files from the website, like a crawler.
4. Checks that a new item gives 200 and is in the sitemaps, and that a sold item gives 410 and is not in the sitemaps. It also checks that a changed price has a new `lastmod`.
5. Shows the time of each step.

To skip the build on repeated runs, set `SKIP_BUILD=1`.

## Performance tests

**Test conditions:**
- Hardware: AMD Ryzen 5 7640HS (6 cores, 12 threads), 21 GB RAM, Windows WSL2. PostgreSQL 18 and the website ran in Docker on the same computer.
- Software: Release build, server GC, 3 workers.
- Procedure: `SKIP_BUILD=1 scripts/demo-live-update.sh zenplus N`, 3 runs for each N. The tables show the median; the ranges show the minimum and maximum.
- All 30 runs passed the website checks. After the runs, a full `generate` found 0 changed files, and `verify` passed.

**Incremental update, ZenPlus:**

| Changes | Basic: files (of 74) | Basic: time | Basic: memory | Localized: files (of ~169) | Localized: time | Localized: memory |
|---|---|---|---|---|---|---|
| 1 | 1 | 1.5 s | 170 MB | 1 | 1.8 s (1.6–2.5) | 110 MB |
| 20 | 15 | 5.5 s (5.0–6.0) | 0.9 GB | 17 | 7.4 s (7.2–7.9) | 0.5 GB |
| 200 | 64 | 11.7 s (11.5–11.8) | 1.2 GB | 109 | 17.3 s (12.4–18.1) | 0.7 GB |
| 2,000 | 74 | 12.0 s (11.7–12.2) | 1.2 GB | 168 | 14.9 s (14.8–18.5) | 0.6 GB |
| 20,000 | 74 | 13.6 s (13.2–14.0) | 1.1 GB | 168 | 17.1 s (16.1–17.6) | 0.8 GB |

- The time depends on the number of files to write, not on the number of changes. Random changes go into different files. Thus 200 changes touch most files.
- One new item touches one file. About 1 s of the time is program start and the first database connection.
- An update of all files is faster than a full build, because `update` builds files in parallel.
- The localized format needs more time to read the days (titles and images): up to about 8 s.

**Workers and GC mode** (basic format, 2,000 changes, 1 run each):

| Workers | Server GC (default) | Workstation GC |
|---|---|---|
| 1 | 18.8 s, 0.7 GB | 20.4 s, 0.5 GB |
| 3 (default) | 11.4 s, 1.1 GB | 16.0 s, 1.0 GB |
| 6 | 9.5 s, 1.8 GB | 14.4 s, 2.2 GB |

- More workers use more memory. X.Web.Sitemap allocates about 140 MB for each 50,000-URL file, because it writes each file to one string.
- With workstation GC, more workers give almost no improvement.
- A heap limit (`DOTNET_GCHeapHardLimit`, 768 MB) caused an out-of-memory crash. After a crash, the published sitemaps stay valid, and the next run does the work again.

**Production size.** A live-site `<url>` is about 1.15 KB, against 0.8 KB in the PoC. Thus expect about 400 MB gzip and 40 s for a full ZenPlus build in the localized format.

## Library evaluation

### X.Web.Sitemap 3.0.0 (selected)

1. **It does not escape URLs.** It writes `<loc>` as given. With raw SKUs, ZenLuxe had 1,296 invalid URLs and 50 URLs to the wrong product.
2. **It always writes `<priority>`.** The default value is 0.0. The job sets 0.5. Search engines ignore this value.
3. **Its generator splits at 5,000 URLs by default** and holds all URLs in memory. The job does not use the generator. It builds one `Sitemap` per file.
4. **It writes each file to one string.** This allocates about 140 MB for each 50,000-URL file.
5. **It has no gzip, no incremental update and no hreflang.** The job adds them.
6. **`lastmod` uses the process time zone.** It is not possible to give an explicit offset. The job passes JST values as `DateTimeKind.Local` and stops if the process is not in JST.
7. **The index `lastmod` is a date only.** Thus two updates on the same day do not change it. This is satisfactory for a daily job.

### SimpleMvcSitemap.Core 4.4.0 (not selected)

The code is in `src/ZenShop.Sitemaps.SimpleMvcSitemap`. It has the same `generate` and `verify` commands.

- The library generates sitemaps per request in MVC actions. Its only output is an `ActionResult`. To write files, the tool executes each result against a stand-alone `HttpContext`.
- It does not escape URLs.
- For `DateTimeKind.Unspecified`, it writes `lastmod` without an offset. This is not a valid W3C datetime. Thus it also needs a JST process.
- It does not write `priority` and `changefreq` unless you set them.
- It has no gzip and no incremental update.

Comparison (ZenPlus, 2.93M URLs, 59 uncompressed files, before the daily layout and gzip):

| | X.Web.Sitemap | SimpleMvcSitemap.Core |
|---|---|---|
| Time, peak memory | 31 s, 370 MB | 10 s, 190 MB |
| Size | 459 MB (indented) | 339 MB (compact) |
| Writes files | Yes | Only with the `ActionResult` workaround |

X.Web.Sitemap was selected because it writes files directly.

## Configuration

- `src/ZenShop.Seeder/appsettings.json`: item and seller counts, random seeds, status mix, simulation rates.
- `src/ZenShop.Web/appsettings.json`: connection string, default shop, base URLs, host names.
- `src/ZenShop.Sitemaps.XWebSitemap/appsettings.json`: base URL and website URL per shop, `ImageBaseUrl`.
- To change the connection string, set `ConnectionStrings__ZenShop`. To change the PostgreSQL port, set `ZENSHOP_PG_PORT`.
- `docker-compose.yml` sets `synchronous_commit=off` for fast bulk loads. Use this setting for development only.

To change the schema:

```sh
dotnet tool restore
dotnet ef migrations add <Name> -p src/ZenShop.Data -s src/ZenShop.Data -o Migrations
zs migrate
```
