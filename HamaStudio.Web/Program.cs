using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using HamaStudio.Helpers;
using HamaStudio.Infrastructure;
using HamaStudio.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

// Giữ nguyên định dạng tiền tệ / ngày giờ kiểu Việt Nam như bản ASP.NET MVC 5 chạy trên Windows
var viCulture = new CultureInfo("vi-VN");
CultureInfo.DefaultThreadCurrentCulture = viCulture;
CultureInfo.DefaultThreadCurrentUICulture = viCulture;
CultureInfo.CurrentCulture = viCulture;
CultureInfo.CurrentUICulture = viCulture;

var builder = WebApplication.CreateBuilder(args);
EnvConfig.Initialize(builder.Configuration, builder.Environment.ContentRootPath);

// ───────── MVC (giao diện Razor) + REST API ─────────
builder.Services.AddControllersWithViews();
builder.Services.AddHttpContextAccessor();

// ───────── Session cho giao diện web (thay thế Session của MVC 5) ─────────
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromMinutes(60);
    options.Cookie.Name = ".HamaStudio.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
});

// Lưu khóa mã hóa (antiforgery / cookie) ra thư mục bền vững để không mất khi container khởi động lại
string keysPath = EnvConfig.Get("DATA_PROTECTION_PATH");
if (string.IsNullOrWhiteSpace(keysPath))
{
    keysPath = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys");
}
try
{
    Directory.CreateDirectory(keysPath);
    builder.Services.AddDataProtection()
        .SetApplicationName("HamaStudio")
        .PersistKeysToFileSystem(new DirectoryInfo(keysPath));
}
catch (Exception ex)
{
    Console.WriteLine("[WARN] Không thể lưu DataProtection keys tại '" + keysPath + "': " + ex.Message);
}

// ───────── JWT cho REST API ─────────
string jwtSecret = EnvConfig.Get("JWT_SECRET");
if (string.IsNullOrWhiteSpace(jwtSecret) || jwtSecret.Length < 32)
{
    jwtSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
    Console.WriteLine("[WARN] JWT_SECRET chưa được cấu hình (hoặc ngắn hơn 32 ký tự) – dùng khóa ngẫu nhiên tạm thời; token sẽ mất hiệu lực khi khởi động lại.");
}
int jwtExpireMinutes = int.TryParse(EnvConfig.Get("JWT_EXPIRE_MINUTES"), out var m) && m > 0 ? m : 480;
JwtTokenService.Configure(jwtSecret, "HamaStudio", "HamaStudioClients", jwtExpireMinutes);

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = "HamaStudio",
            ValidateAudience = true,
            ValidAudience = "HamaStudioClients",
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = "name",
            RoleClaimType = "role"
        };
    });
builder.Services.AddAuthorization();

// ───────── Swagger / OpenAPI ─────────
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Hama Studio API",
        Version = "v1",
        Description =
            "REST API của Hama Studio (đặt lịch chụp ảnh, dịch vụ, portfolio, chat AI và quản trị).\n\n" +
            "**Cách dùng nhanh:** gọi `POST /api/auth/login` để lấy `token`, bấm nút **Authorize** ở góc phải và dán token " +
            "(không cần gõ chữ `Bearer`). Tài khoản mẫu có trong MongoDB (khách hàng hoặc quản trị viên).",
        Contact = new OpenApiContact { Name = "Hama Studio", Email = "hello@hamastudio.vn" }
    });

    // Chỉ đưa các controller trong namespace HamaStudio.Controllers.Api vào tài liệu (ẩn các action MVC/Razor)
    c.DocInclusionPredicate((docName, api) =>
        api.ActionDescriptor is ControllerActionDescriptor cad &&
        cad.ControllerTypeInfo.Namespace == "HamaStudio.Controllers.Api");

    c.CustomSchemaIds(t => t.FullName?.Replace("HamaStudio.", "").Replace("+", "."));

    var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
    if (File.Exists(xmlPath)) c.IncludeXmlComments(xmlPath, includeControllerXmlComments: true);

    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Dán JWT nhận được từ POST /api/auth/login (không cần tiền tố 'Bearer ')."
    });
    c.OperationFilter<AuthorizeOperationFilter>();
});

builder.Services.AddHealthChecks();

// Chạy phía sau reverse proxy / Docker: tôn trọng X-Forwarded-*
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    o.KnownNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}
else
{
    app.UseExceptionHandler(errorApp => errorApp.Run(async ctx =>
    {
        ctx.Response.StatusCode = 500;
        if (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Headers["Accept"].ToString().Contains("json"))
        {
            ctx.Response.ContentType = "application/json; charset=utf-8";
            await ctx.Response.WriteAsync("{\"success\":false,\"message\":\"Đã xảy ra lỗi hệ thống. Vui lòng thử lại sau.\"}");
        }
        else
        {
            ctx.Response.ContentType = "text/html; charset=utf-8";
            await ctx.Response.WriteAsync("<!DOCTYPE html><html lang=\"vi\"><head><meta charset=\"utf-8\"><title>Lỗi hệ thống</title></head>" +
                "<body style=\"font-family:sans-serif;text-align:center;padding:80px\"><h2>Đã xảy ra lỗi hệ thống</h2>" +
                "<p>Vui lòng thử lại sau hoặc <a href=\"/\">quay về trang chủ</a>.</p></body></html>");
        }
    }));
}

app.UseStaticFiles();
app.UseRouting();
app.UseSession();
app.UseAuthentication();
app.UseAuthorization();

bool swaggerEnabled = !string.Equals(EnvConfig.Get("SWAGGER_ENABLED"), "false", StringComparison.OrdinalIgnoreCase);
if (swaggerEnabled)
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Hama Studio API v1");
        c.DocumentTitle = "Hama Studio API – Swagger UI";
        c.DisplayRequestDuration();
        c.EnablePersistAuthorization();
    });
}

app.MapHealthChecks("/health");
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
