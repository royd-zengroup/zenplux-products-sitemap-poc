using ZenShop.Data;
using ZenShop.Web;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("ZenShop") ?? ZenShopDb.DefaultConnectionString;
builder.Services.AddDbContextPool<ZenShopDbContext>(o => ZenShopDb.Configure(o, connectionString));
builder.Services.AddSingleton<ShopResolver>();

var app = builder.Build();

// /sitemaps/{file} is served from wwwroot/sitemaps/{shop}/{file}, written by the ZenShop.Sitemaps.* tools.
app.UseShopSitemaps();
app.UseStaticFiles();
app.MapRobotsTxt();

app.MapGet("/", (HttpRequest req, ShopResolver shops) => $"{shops.Resolve(req)} mock shop");
app.MapProductPages();

app.Run();
