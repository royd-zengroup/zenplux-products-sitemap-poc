# Product page sitemaps: proof of concept results

2026-12-15

## Summary

Sitemaps for all our product pages can be produced by one simple daily job. On a full-size test copy of ZenPlus, with about 3 million live products, the job rebuilt every sitemap in about 20 seconds. Every link was checked and correct. Changes such as a new listing or a sale can also reach the sitemaps within seconds, without a full rebuild.

I recommend asking the IT team to build this job for ZenLuxe and ZenPlus.

## Why it matters

Our product pages have no XML sitemaps today, so search engines only find new listings by following links. Most items are one-offs that sell or expire within about two weeks. A listing that search engines find late may already be gone.

A sitemap lists every live product page and when it last changed. That helps search engines pick up new items sooner and notice sold ones.

## What was tested

I built a full-size stand-in for both shops, with made-up data that behaves like the real catalogue. No production data or systems were used.

- **Scale:** ZenPlus with 4 million items from 20,000 sellers, ZenLuxe with 200,000 items from 2,000 sellers.
- **Daily churn:** on ZenPlus, about 210,000 new listings and 190,000 sales, expiries and delistings per simulated day.
- **Hard cases:** 1% of product codes contain spaces, symbols or Japanese text, and all times are in JST.
- **Checks:** a minimal website serves each product page. A checker compares every sitemap entry with the database and opens a sample of the links.

Two free sitemap libraries were compared. X.Web.Sitemap was chosen because it writes sitemap files directly.

## Results

The daily job rebuilds every sitemap in under half a minute, and every check passed. Measured on a normal laptop:

| | ZenPlus | ZenLuxe |
| --- | --- | --- |
| Live products in the sitemaps | 2.95 million | 150,000 |
| Time to rebuild all sitemaps | about 20 seconds | 3 seconds |
| Time for 20 changes to reach the sitemaps | about 5 seconds | about 2.5 seconds |
| Time for 20,000 changes to reach the sitemaps | about 14 seconds | not measured |
| Memory used | about 700 MB | about 200 MB |
| Sitemap files (compressed) | 45 MB in 72 files | 2.3 MB in 14 files |
| Checks | all passed | all passed |

- **Correct and complete:** every live product appeared exactly once, and no sold or expired product was listed. Every "last changed" time matched the database. Every sampled link opened the right page.
- **The sites' full format works too:** an English and a Hong Kong entry for every product, linked to each other, with the product photo. That's twice the entries and ten times the data, yet ZenPlus still takes about 28 seconds, and every check passed.
- **Quick updates:** only the files that contain a changed product are rebuilt. A single new listing appears in the sitemaps in about 1.5 seconds; even 20,000 changes take about 14 seconds on ZenPlus.
- **Every file changes daily:** so many items sell each day that search engines will download all 45 MB of files daily. Compression keeps that small; uncompressed it would be 459 MB.

## What the real build must get right

The test found three problems that would silently break the sitemaps if missed. The prototype handles all three and checks them on every run.

1. **Make product codes safe for links.** Neither library does this. Without it, about 1 in 100 links are broken or point to the wrong product: those whose codes contain spaces, symbols or Japanese text.
2. **Run the job in the JST time zone.** The library stamps "last changed" times with the server's time zone. On a server set to UTC, every time would be 9 hours off, with no error.
3. **Read products in batches.** Handing all 3 million products to the library at once used about 2 GB of memory. Batches keep it to about 700 MB.

## Next step

Ask the IT team to build a daily sitemap job for ZenLuxe and ZenPlus, starting from this prototype. The real job needs:

- read access to the product database, once a day;
- a place to put the files where both websites can serve them, plus one line in robots.txt pointing to them;
- the sitemaps registered in Google Search Console.

The prototype runs on a laptop with test data. IT would connect it to the real database and decide where it runs. Its code, measurements and test tools are ready to hand over.
