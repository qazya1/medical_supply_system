using MedicationSystem.Client.Http;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options => { options.Cookie.HttpOnly = true; options.Cookie.IsEssential = true; options.Cookie.SameSite = SameSiteMode.Lax; options.IdleTimeout = TimeSpan.FromHours(4); });
var apiBase = builder.Configuration["ApiBaseUrl"] ?? "http://127.0.0.1:5100";
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<LocalStorageManager>();
builder.Services.AddTransient<SessionAuthHandler>();
builder.Services.AddHttpClient("api-raw", c => c.BaseAddress = new Uri(apiBase));
builder.Services.AddHttpClient<IApiClient, HttpApiClient>(c => c.BaseAddress = new Uri(apiBase))
    .AddHttpMessageHandler<SessionAuthHandler>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
}

app.UseRouting();
app.UseSession();

app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

app.Run();
