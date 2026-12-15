#!/usr/bin/env bash
# Live demo: make random changes to a shop's items, rebuild only the affected sitemap files,
# then show on the running website that the sitemaps already reflect the changes.
#
#   scripts/demo-live-update.sh [zenplus|zenluxe] [number of changes, default 20]
#
# Needs: Postgres and the website running (docker compose up -d --build --wait), the shop seeded,
# and the .NET 10 SDK. Set SKIP_BUILD=1 to skip the build step on repeat runs.
set -euo pipefail

SHOP="${1:-zenplus}"
COUNT="${2:-20}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SEEDER="$ROOT/src/ZenShop.Seeder/bin/Release/net10.0/ZenShop.Seeder"
SITEMAPS="$ROOT/src/ZenShop.Sitemaps.XWebSitemap/bin/Release/net10.0/ZenShop.Sitemaps.XWebSitemap"
STATE="$ROOT/src/ZenShop.Web/wwwroot/sitemaps/.$SHOP-sitemap-state.json"
REPORT="$(mktemp)"; FOUND="$(mktemp)"
trap 'rm -f "$REPORT" "$FOUND"' EXIT
export TZ=Asia/Tokyo # sitemap lastmod is written in JST; the job refuses to run otherwise

bold() { printf '\n\033[1m%s\033[0m\n' "$*"; }
now() { date +%s.%N; }
secs() { awk -v a="$1" -v b="$2" 'BEGIN { printf "%.1f", b - a }'; }

if [[ "${SKIP_BUILD:-}" != 1 ]]; then
  echo "Preparing: building the tools..."
  dotnet build "$ROOT/ZenShop.SitemapPoc.sln" -c Release -v q -nologo | grep -E ' error |rror\(s\)' || true
fi
if [[ ! -f "$STATE" ]]; then
  bold "No sitemaps to update yet: running the full daily job once"
  "$SITEMAPS" generate --shop "$SHOP" | tail -2
fi

bold "Step 1: $COUNT random changes to $SHOP products (sales, delistings, price changes, new listings)"
t0=$(now)
"$SEEDER" changes --shop "$SHOP" --count "$COUNT" --report "$REPORT"
t1=$(now)

bold "Step 2: rebuild only the sitemap files that contain a changed product"
"$SITEMAPS" update --shop "$SHOP"
t2=$(now)

bold "Step 3: check on the live website"
first() { awk -v k="$1" '$1 == k { print $2; exit }' "$REPORT"; }
NEW="$(first new)"; SOLD="$(first sold)"; PRICE="$(first price)"
SITE="$(echo "${NEW:-${SOLD:-$PRICE}}" | sed -E 's#^(https?://[^/]+).*#\1#')"
INDEX="$SITE/sitemaps/sitemap-index.xml"
mapfile -t FILES < <(curl -sf "$INDEX" | grep -o '<loc>[^<]*' | sed 's/<loc>//')
# Download every sitemap file once, the way a crawler would (gzip streams can be concatenated),
# keeping only the entries (<loc> and the <lastmod> line after it) of the products we check. Entries are matched on
# their /p/{seller}:{sku} ending, which both formats share (basic: /product/p/..., localized: /en/{slug}/p/... and /hk/...).
t3=$(now)
curl -sf "${FILES[@]}" | gunzip -c | grep -A1 -F -f <(for u in $NEW $SOLD $PRICE; do echo "${u#*/product}</loc>"; done) >"$FOUND" || true
echo "  downloaded $INDEX and its ${#FILES[@]} sitemap files in $(secs "$t3" "$(now)") s"

status() { curl -s -o /dev/null -w '%{http_code}' "$1"; }
in_sitemaps() { grep -qF "${1#*/product}</loc>" "$FOUND" && echo "listed in the sitemaps" || echo "not in the sitemaps"; }
ok=1
check() { # url, expected HTTP status, expected sitemap presence, label
  local s p; s="$(status "$1")"; p="$(in_sitemaps "$1")"
  local mark="OK"; [[ "$s" == "$2" && "$p" == "$3" ]] || { mark="UNEXPECTED"; ok=0; }
  printf '  %-12s %s\n               page: HTTP %s, %s  [%s]\n' "$4" "$1" "$s" "$p" "$mark"
}
[[ -n "$NEW" ]] && check "$NEW" 200 "listed in the sitemaps" "new listing"
[[ -n "$SOLD" ]] && check "$SOLD" 410 "not in the sitemaps" "sold"
if [[ -n "$PRICE" ]]; then
  check "$PRICE" 200 "listed in the sitemaps" "price change"
  echo "               its sitemap entry now says: $(grep -A1 -F "${PRICE#*/product}</loc>" "$FOUND" | grep -o '<lastmod>[^<]*' | sed 's/<lastmod>//' | head -1) (lastmod = time of the change)"
fi

bold "Result"
echo "  changes made:        $(secs "$t0" "$t1") s"
echo "  sitemaps updated:    $(secs "$t1" "$t2") s"
echo "  change to live sitemap, total: $(secs "$t0" "$t2") s"
[[ $ok == 1 ]] && echo "  all checks passed" || { echo "  SOME CHECKS FAILED"; exit 1; }
