# Project: ZenShop sitemap proof of concept: mock shop data

## Purpose

We run two C# / .NET shop websites, **ZenLuxe** and **ZenPlus**. Their product pages have no XML sitemaps. We want to test sitemap generation tools (e.g. X.Web.Sitemap, SimpleMvcSitemap.Core, Sidio.Sitemap.Core) at realistic scale before touching production. They are effectively one
system, but feeding 2 websites. There is a flag on sellers which decides if their products
should be listed on ZenPlus or ZenLuxe.

This project builds **only the mock data and a minimal website** for those tests. Keep it simple: no images, no real descriptions, no auth, no UI beyond a bare product page. Sitemap generation comes in a later phase, so leave room for it but don't build it now.

## Key facts about the real system (mirror these)

- Most items are **one-offs**: listed, many are then sold or expired within about 2 weeks. Many also stay around longer. The catalogue churns constantly.
- Every item has a **unique SKU**.
- **All timestamps are JST (UTC+09:00)**, including ones stored or written without an offset. The company is Japan-based. The database stores JST wall-clock values without a zone.
- Product URL format: `/product/p/{sellerId}:{sku}`, e.g. `https://zenplus.example/product/p/10482:AB12-XK9-0031`.
- Scale:
  - **ZenLuxe: ~200,000 items**
  - **ZenPlus: ~4,000,000 items**
  - Make both counts configurable.

## Tech stack

- **.NET 10** (LTS), C#. *(Change to match production if it differs.)*
- **PostgreSQL** via Docker (`docker-compose.yml` included).

## Solution layout

```
ZenShop.SitemapPoc.sln
├─ src/
│  ├─ ZenShop.Data/       # Entities, DbContext, migrations; shared by everything
│  ├─ ZenShop.Seeder/     # Console app: create DB, seed, simulate churn
│  └─ ZenShop.Web/        # Minimal ASP.NET Core app serving product pages
├─ docker-compose.yml     # PostgreSQL
└─ README.md              # How to run everything
```

Later we'll add `ZenShop.Sitemaps.*` projects for each tool under test, so keep `ZenShop.Data` reusable.

**One database** (`zenshop`) holds both shops, as in the real setup. The `Shop` flag on each seller decides which website lists its products. Every tool takes a `--shop zenluxe|zenplus` argument to pick one.

## Data model

**Seller**
| Column | Type | Notes |
|---|---|---|
| Id | int, PK | Seller ID used in the URL |
| Name | varchar(100) | e.g. "Seller 10482" |
| Shop | smallint | `ZenLuxe` = 1, `ZenPlus` = 2; decides which website lists the seller's products |

Use roughly 2,000 ZenLuxe sellers and 20,000 ZenPlus sellers, with a skewed distribution: a few big sellers and many small ones.

**Item**
| Column | Type | Notes |
|---|---|---|
| Id | bigint, PK, identity | Internal ID; used for keyset pagination |
| SellerId | int, FK → Seller | |
| Sku | varchar(64), **unique** | See SKU rules below |
| Title | varchar(200) | Simple, e.g. "Item AB12-XK9-0031" |
| Price | numeric(18,2) | Random but plausible |
| Status | smallint | `Listed`, `Sold`, `Expired`, `Delisted` |
| ListedAt | timestamp (JST, no zone) | |
| UpdatedAt | timestamp (JST, no zone) | ≥ ListedAt; becomes the sitemap `<lastmod>`, written as `+09:00` |
| ClosedAt | timestamp (JST, no zone), nullable | Set when sold, expired or delisted |

**Indexes:** unique on `Sku`; `(Status, Id)` for keyset reads of listed items; `(Status, ListedAt)` for date-partitioned sitemaps; `UpdatedAt`.

### SKU rules
- Mostly alphanumerics with dashes (e.g. `AB12-XK9-0031`).
- Make **about 1% of SKUs contain characters that need URL escaping** (space, `&`, `#`, `/`, `+`, `%`, a few Japanese characters). The real SKU format isn't confirmed, and we want to test escaping in the sitemap tools. Make the proportion configurable, and allow setting it to 0.

## Seeding (`ZenShop.Seeder seed`)

- Deterministic: a fixed random seed gives the same data on every run.
- `ListedAt` spread over the **last 21 days**, slightly weighted toward recent days.
- Status mix (configurable): about **75% Listed, 17% Sold, 6% Expired, 2% Delisted**. Items listed more than 14 days ago should mostly be closed.
- `UpdatedAt`: equal to `ListedAt` for most items, later for some (price changes).
- Insert in batches (e.g. 50k rows per binary `COPY`) and show progress.
- Print the total time and the final counts per status at the end.
- Targets: ZenLuxe seeds in under 1 minute and ZenPlus in under 10 minutes on a normal dev machine. These are guides, not hard requirements.

## Churn simulation (`ZenShop.Seeder simulate-day`)

Simulates one day of activity so we can test daily and incremental sitemap regeneration:
- Add new listed items (default: about 1/14 of the listed count) with `ListedAt` spread over the simulated day.
- Every change made for a simulated day gets an `UpdatedAt` inside that day, so incremental regeneration can select "changed since the last run".
- Mark a share of listed items as Sold, and expire items older than 14 days.
- Change prices on a small share of items (update `UpdatedAt`).
- Option `--days N` simulates several days in a row, moving the simulated clock forward.
- Print a summary: added, sold, expired, updated.

## Minimal website (`ZenShop.Web`)

The sitemap tests need URLs that really resolve.
- One app that serves either shop, chosen by config or the host name (two launch profiles are fine).
- `GET /product/p/{sellerId}:{sku}` (the route must accept the `sellerId:sku` segment and URL-decoded SKUs):
  - **Listed** → 200 with a bare HTML page: title, price, seller, plus `<link rel="canonical">` with the absolute, correctly escaped URL.
  - **Sold / Expired / Delisted** → **410 Gone**.
  - Not found, or seller ID doesn't match → 404.
- Leave `/robots.txt` and `/sitemaps/*` free for later. Static files from a `wwwroot/sitemaps` folder should be served when they exist.
- No layout, CSS or JavaScript needed.

## Out of scope (for now)

- Sitemap generation itself (next phase)
- Images, descriptions, categories, search, cart, accounts
- Deployment, CI, production hardening

## Done when

1. `docker compose up` plus one command creates the database with the schema.
2. `seed --shop zenluxe` and `seed --shop zenplus` load ~200k and ~4M items with the distributions above.
3. `simulate-day` runs against either shop and changes the data as described.
4. A query of all Listed items, read in 50k keyset batches, completes quickly for ZenPlus. Print the timing.
5. Picking random Listed, Sold and odd-character-SKU items and requesting their URLs returns 200, 410 and 200 respectively, with a correct canonical tag.
6. The README explains setup, seeding, churn simulation and running the web app.