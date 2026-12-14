using ZenShop.Data;
using ZenShop.Web;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("ZenShop") ?? ZenShopDb.DefaultConnectionString;
builder.Services.AddDbContextPool<ZenShopDbContext>(o => ZenShopDb.Configure(o, connectionString));
builder.Services.AddSingleton<ShopResolver>();

var app = builder.Build();

// Serves wwwroot/sitemaps/* (and anything else in wwwroot) when the files exist.
// /robots.txt and /sitemaps/* are deliberately left free for the sitemap phase.
app.UseStaticFiles();

app.MapGet("/", (HttpRequest req, ShopResolver shops) => $"{shops.Resolve(req)} mock shop");
app.MapProductPages();

app.Run();
